using System;
using System.Collections.Generic;
using System.IO;
using TLDRevamp.Multiplayer;
using UnityEngine.Networking;

namespace TLDRevamp.Net
{
    public static partial class ModCatalog
    {
        internal static BepInEx.Configuration.ConfigEntry<string> Url;
        /// The Versions list's Unverified switch (Mods.ShowUnverified): newer GitHub releases nobody has checked.
        internal static BepInEx.Configuration.ConfigEntry<bool> ShowUnverified;
        /// [Mods] RequireSignedCatalog: use only a catalog signed by a RevaMP maintainer (off until the maintainers' keys exist).
        internal static BepInEx.Configuration.ConfigEntry<bool> RequireSigned;
        internal static bool Unverified => ShowUnverified != null && ShowUnverified.Value;
        internal static Catalog Current;
        internal static bool CatalogUnavailable;
        internal static string Message = "";
        internal static bool RestartRequired;
        /// The start-up check: fetch the catalog once when the main menu first shows and offer the updates (RevampSettings).
        internal static bool CheckAtStart = true;
        private static bool _background;
        private static readonly Queue<KeyValuePair<Mod, Release>> Updates = new Queue<KeyValuePair<Mod, Release>>();
        private static readonly List<string> Updated = new List<string>(), NotUpdated = new List<string>();
        private static bool _updating;
        private static UnityWebRequest _request;
        private static LimitedDownload _download;
        private static Mod _mod;
        private static Release _release;
        private static bool _keep;
        /// the catalog's second step: its .sig (the catalog's bytes and address held until the signature is in)
        private static bool _sigStage;
        private static string _url, _catalogUrl;
        private static byte[] _catalogBytes;
        private static Catalog _parsed;
        internal static bool Busy => _request != null;
        /// The mod being downloaded now (its row says Cancel), or null.
        internal static string DownloadingId => Busy ? _mod?.Id : null;
        internal static string Progress => Busy ? (_mod == null ? "Fetching catalog" : "Downloading " + _mod.Name) +
            " (" + ModInstall.Size(_download.Length) + ", " + (_request.downloadProgress * 100f).ToString("F0") + "%)" : Message;

        internal static string Reason(Mod m, Release v) => ApprovalReason(m, v, ModInstall.MaxBytes, MpApi.ValidId, Plugin.BaseVersion);
        // Catalog order is newest first; an invalid version never hides a valid older one.
        internal static Release Offered(Mod m) => Offered(m, ModInstall.MaxBytes, MpApi.ValidId, Plugin.BaseVersion);

        /// background: the start-up check, which runs with no screen open and says nothing when it fails.
        internal static void Refresh(bool background = false)
        {
            if (Busy) return;
            CatalogUnavailable = false;
            // The list fetched before (the start-up check, or the last open) stays on screen until the new one is in:
            // clearing it first showed only the installed mods ("Mods 1/1") for the second the download took.
            // A failed fetch keeps it too; the screen says the catalog couldn't be reached.
            string url = CatalogAddress(Url?.Value ?? DefaultUrl);
            if (!SourceUrl(url) && !(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile))
            { Current = null; Trust = CatalogTrust.None; CatalogUnavailable = true; Message = "Catalog URL must use HTTPS (or a file URI for local testing)."; return; }
            Start(url, MaxCatalogBytes, null, null);
            _background = background && Busy;
        }

        /// Downloads the given updates one after another; Message sums them up at the end.
        internal static void UpdateAll(List<KeyValuePair<Mod, Release>> updates)
        {
            if (Busy) return;
            Updates.Clear(); Updated.Clear(); NotUpdated.Clear();
            foreach (var u in updates) Updates.Enqueue(u);
            _updating = true;
            NextUpdate();
        }

        private static void NextUpdate()
        {
            while (Updates.Count > 0 && !Busy)
            {
                var u = Updates.Dequeue();
                Download(u.Key, u.Value);
                if (!Busy) NotUpdated.Add(u.Key.Name + " (" + Message + ")");
            }
            if (Busy) return;
            _updating = false;
            Message = (Updated.Count > 0 ? "Updated " + string.Join(", ", Updated) + ". Restart the game to use " + (Updated.Count == 1 ? "it" : "them") + "." : "") +
                (NotUpdated.Count > 0 ? (Updated.Count > 0 ? " " : "") + "Not updated: " + string.Join("; ", NotUpdated) + "." : "");
        }

        /// keep: the player chose this (older) version in the Versions list; the start-up check leaves it alone.
        internal static void Download(Mod m, Release v, bool keep = false)
        {
            if (Busy) return;
            if (Current == null || !Current.Mods.Contains(m)) { Message = "Release is not in the mod list."; return; }
            if (v != null && v.Unverified)
            {
                // a newer GitHub release of a listed mod, offered only with the Unverified switch on (ModUnverified)
                if (!Unverified) { Message = "Unverified versions are switched off."; return; }
                if (!MpApi.ValidId(m.Id) || !ModFiles.SafeVersion(v.Version) || !ReleaseUrl(v.Url) || v.Size <= 0 || v.Size > ModInstall.MaxBytes)
                { Message = "Unverified release refused."; return; }
                Start(v.Url, (int)v.Size, m, v);
                _keep = false;
                return;
            }
            if (!m.Versions.Contains(v)) { Message = "Release is not in the mod list."; return; }
            string reason = Reason(m, v);
            if (reason != null) { Message = reason; return; }
            Start(v.Url, (int)Math.Min(v.Size, ModInstall.MaxBytes), m, v);
            _keep = keep && Busy;
        }

        /// <paramref name="sig"/>: the catalog's .sig. The catalog and its .sig follow no redirects (Unity doesn't say where one
        /// ended, so a redirected fetch could never be called Https); mod downloads do (GitHub's release assets redirect).
        private static void Start(string url, int limit, Mod m, Release v, bool sig = false)
        {
            Message = ""; _mod = m; _release = v; _url = url; _sigStage = sig;
            try
            {
                _download = new LimitedDownload(limit);
                _request = new UnityWebRequest(url, "GET", _download, null) { timeout = 45, redirectLimit = m == null ? 0 : 8 };
                _request.SendWebRequest();
            }
            catch (Exception e) { if (m == null) Unavailable(); Message = "Download could not start: " + e.Message; Dispose(); }
        }

        /// Are these catalog bytes signed by a RevaMP maintainer (the keys compiled in, Updater.UpdateKeys)?
        internal static bool SignedBy(byte[] json, string sigHex) => SignedBy(json, sigHex, Updater.UpdateKeys.Trusted());

        /// No catalog: Current goes, and its trust with it (a Signed must never outlive its catalog).
        private static void Unavailable() { Current = null; Trust = CatalogTrust.None; CatalogUnavailable = true; _parsed = null; _catalogBytes = null; }

        /// The catalog's .sig is in (or not: none, an error): the catalog is used with its trust, or refused.
        private static void FinishCatalog(byte[] sig, bool background)
        {
            var parsed = _parsed; var bytes = _catalogBytes; string url = _catalogUrl;
            _parsed = null; _catalogBytes = null;
            if (parsed == null) return;
            string sigHex = sig == null ? null : System.Text.Encoding.ASCII.GetString(sig);
            var trust = TrustOf(url, bytes, sigHex, Updater.UpdateKeys.Trusted());
            if (!Accepted(trust, RequireSigned != null && RequireSigned.Value))
            {
                Unavailable();
                string why = "The mod catalog isn't signed by a RevaMP maintainer (RequireSignedCatalog is on).";
                Plugin.Log.LogWarning("Mods: " + why);
                Message = background ? "" : why;
                return;
            }
            Current = parsed; Trust = trust;
            Plugin.Log.LogInfo("Mods: catalog " + trust + " (" + parsed.Mods.Count + " mods)");
            Message = Current.Mods.Count == 0 ? "No mods in this catalog." : "";
        }

        internal static void Cancel()
        {
            if (!Busy) return;
            _request.Abort(); Dispose(); Message = "Download cancelled.";
            if (_updating) { _updating = false; Updates.Clear(); if (Updated.Count > 0) Message += " Updated " + string.Join(", ", Updated) + ": restart the game to use them."; }
        }

        internal static void Tick()
        {
            if (!Busy) return;
            if (!ModsScreen.IsVisible && !_background) { ModsScreen.Close(); return; }
            if (_download.Exceeded) _request.Abort();
            if (!_request.isDone) return;
            if (_sigStage)
            {
                // a missing or failed .sig is no error: the catalog is then judged without a signature
                byte[] sig = !_download.Exceeded && _request.result == UnityWebRequest.Result.Success ? _download.Bytes : null;
                bool bg = _background;
                Dispose();
                FinishCatalog(sig, bg);
                return;
            }
            bool sigNext = false, bgKeep = _background;
            try
            {
                if (_download.Exceeded) throw new InvalidDataException("Download exceeds the size limit.");
                if (_request.result != UnityWebRequest.Result.Success) throw new IOException(_request.error ?? "Request failed");
                var bytes = _download.Bytes;
                if (_mod == null) { _parsed = Parse(bytes, _request.url); _catalogBytes = bytes; _catalogUrl = _url; sigNext = true; }
                else
                {
                    var dll = _release.Unverified ? ModUnverified.Extract(_release, bytes, ModInstall.MaxBytes)
                        : Verify(_mod, _release, bytes, ModInstall.MaxBytes, MpApi.ValidId);
                    string hash = _release.Unverified ? Sha256(dll) : _release.Hash;
                    if (_release.Unverified) Plugin.Log.LogInfo("Mods: unverified " + _mod.Id + " " + _release.Version + " from " + _release.Url + ", DLL sha256 " + hash);
                    string error = ModInstall.Install(_mod.Id, _mod.Name, _release.Version, hash, dll);
                    // Install can report that the DLL was saved but an older copy could not be moved.
                    RestartRequired |= ModInstall.ManagedFiles(_mod.Id).Count > 0;
                    if (error == null) ModInstall.Keep(_mod.Id, _keep ? _release.Version : null);
                    Message = error ?? "Installed " + _mod.Name + " " + _release.Version + (_release.Unverified ? " (unverified)" : "") + (_keep ? " (kept: no update offered at start)" : "") + ".";
                    if (_updating) { if (error == null) Updated.Add(_mod.Name + " " + _release.Version); else NotUpdated.Add(_mod.Name + " (" + error + ")"); }
                }
            }
            catch (Exception e)
            {
                if (_mod == null) Unavailable();
                if (_mod == null && _background) { Plugin.Log.LogInfo("Mod update check: catalog unavailable: " + e.Message); Message = ""; }
                else Message = (_mod == null ? "Offline or catalog unavailable: " : "Mod refused: ") + e.Message;
                if (_mod != null && _updating) NotUpdated.Add(_mod.Name + " (" + e.Message + ")");
            }
            finally { Dispose(); }
            if (sigNext)
            {
                Start(_catalogUrl + ".sig", 1024, null, null, sig: true);   // always next to the address read, never named by a host
                _background = bgKeep && Busy;
                if (!Busy) FinishCatalog(null, bgKeep);
                return;
            }
            if (_updating) NextUpdate();
        }

        private static void Dispose()
        {
            _request?.Dispose(); _request = null; _download = null; _mod = null; _release = null; _background = false; _keep = false; _sigStage = false;
        }

        // Refuse a large Content-Length before buffering, and bound every chunk (including chunked responses).
        internal sealed class LimitedDownload : DownloadHandlerScript
        {
            private readonly LimitedBuffer _data;
            internal bool Exceeded => _data.Exceeded;
            internal long Length => _data.Length;
            internal byte[] Bytes => _data.Bytes;
            internal LimitedDownload(int limit) : base(new byte[8192]) { _data = new LimitedBuffer(limit); }
            protected override void ReceiveContentLengthHeader(ulong length) => _data.ContentLength(length);
            protected override bool ReceiveData(byte[] data, int length) => _data.Add(data, length);
            public override void Dispose() { _data.Dispose(); base.Dispose(); }
        }
    }
}
