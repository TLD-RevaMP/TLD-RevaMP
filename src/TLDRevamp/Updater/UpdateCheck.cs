using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using BepInEx.Configuration;
using HarmonyLib;
using TLDRevamp.Net;
using UnityEngine;
using UnityEngine.Networking;

namespace TLDRevamp.Updater
{
    /// The updater's in-game half (docs/plans/AUTO-UPDATE-PLAN.md): read the signed manifest once per start, and when it
    /// names a newer RevaMP, ask the player on the main menu: Update, Later or Skip this version. Nothing is downloaded
    /// before Update; then the release zip is checked against the manifest and RevaMP's own files are staged for the
    /// preloader (UpdaterPatcher), which puts them in place at the next start. Off by default ([Updates] Enabled): it
    /// stays off for players until the first updater release.
    internal static class UpdateCheck
    {
        internal const string DefaultUrl = "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/update.json";
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> Url;
        /// what the check found or did, for the log and the bridge (tools/updater_test.py)
        internal static string Status = "off";
        internal static string Timings = "";

        static MonoBehaviour _host;
        static string _upd;
        static UpdateManifest _offer;
        static byte[] _offerJson;
        static string _offerSig;
        static bool _offerFromFile, _asked, _menuSeen, _busy;
        static string _notice, _done;
        /// the version a host plays that the player asked to update to ("Update to join" on the join-error panel)
        static string _hostWants;
        /// this version was withdrawn and the one before it is kept: the question offers to go back
        static UpdateSwap.Previous _withdrawn;
        static DateTime _lastCheck;
        /// the player pressed "Check for an update now": the newest release is offered even if it was skipped
        static bool _manual;
        static readonly Stopwatch Clock = Stopwatch.StartNew();

        internal static void Awake(ConfigFile cfg)
        {
            Enabled = cfg.Bind("Updates", "Enabled", false,
                "Check for RevaMP updates once the main menu shows, and ask before installing one (off until the first release with " +
                "the updater). Check for an update now in Settings > Revamp > Updates works either way.");
            Url = cfg.Bind("Updates", "ManifestUrl", DefaultUrl,
                "Where the signed update manifest is read (HTTPS, or a file URI for local testing). Only releases signed by a RevaMP maintainer are offered.");
            try
            {
                _upd = UpdateSwap.Dir(BepInEx.Paths.GameRootPath);
                JoinErrors.ExtraAction = JoinErrorAction;   // "Update to join" on the join-error panel, the switch on or off (it only asks)
                // nothing to do at all unless the check at start is on or an update is under way (on trial, a notice, staged)
                _active = Enabled.Value || Directory.Exists(_upd);
                if (!_active) { Status = "off"; return; }
                Prepare();
                Status = Enabled.Value ? "waiting for the main menu" : "the check at start is off";
                // a dedicated server never shows the main menu or asks: it checks now and only says so in its log
                if (DedicatedServer.Enabled && Enabled.Value) Check();
            }
            catch (Exception e) { Status = "error: " + e.Message; Plugin.Log.LogWarning("updates: " + e); }
        }

        /// whether the main-menu work runs at all (UpdateMenu): the check at start is on, an update is under way, or the
        /// player asked for a check
        internal static bool Active => _active;
        static bool _active, _prepared;

        /// The coroutines' own object, the update folder (the preloader acts only when it exists) and a waiting notice.
        static void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            // the coroutines run on an object of our own: the game disables or destroys BepInEx's manager object during
            // loading, which stopped them there (the first in-game run: every check stuck at "checking")
            var go = new GameObject("TLDRevampUpdater") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _host = go.AddComponent<CoroutineHost>();
            Directory.CreateDirectory(_upd);
            if (UpdateKeys.HasTestKey) Plugin.Log.LogWarning("updates: this build trusts a TEST key (a test build, never a release)");
            string notice = Path.Combine(_upd, "notice.txt");
            if (File.Exists(notice)) { _notice = File.ReadAllText(notice).Trim(); File.Delete(notice); }
        }

        /// The join-error panel's "Update to join" (JoinErrors.ExtraAction): for a failure whose remedy is updating RevaMP to
        /// a newer version the host plays. The same version as ours (another build) is nothing a release can fix: no button.
        internal static KeyValuePair<string, Action>? JoinErrorAction(JoinError e)
        {
            if (e == null || e.Remedy != JoinErrors.Remedy.UpdateRevamp || DedicatedServer.Enabled || _upd == null) return null;
            string host = e.Arg("host");
            if (!UpdateManifest.Newer(host, Plugin.Version)) return null;
            return new KeyValuePair<string, Action>("Update to join", () => HostNeeds(host));
        }

        /// The player wants to join a host on RevaMP <paramref name="host"/> ("Update to join"): read the manifest and ask
        /// about that version (even if it was skipped), in place of the multiplayer screen.
        internal static void HostNeeds(string host)
        {
            try
            {
                // a join the player tried: asked about whether or not the check at start is on (it only asks)
                if (_upd == null || DedicatedServer.Enabled) return;
                if (host == null || !UpdateManifest.Newer(host, Plugin.Version)) return;
                _active = true; Prepare();
                _hostWants = host; _asked = false;
                Plugin.Log.LogInfo("updates: the host plays RevaMP " + host + ": checking for it");
                if (!_busy) Check();
            }
            catch (Exception e) { Plugin.Log.LogWarning("updates: " + e.Message); }
        }

        /// "Update to join" was pressed and the newest release couldn't be read: the player is told rather than left waiting.
        static void HostCouldNot()
        {
            if (_hostWants == null) return;
            _done = "Couldn't check for RevaMP " + _hostWants + " right now (" + Status + "). Try again later, or install it by hand.";
            _hostWants = null;
        }

        static void RequestGoBack(bool on)
        {
            try { UpdateSwap.RequestGoBack(BepInEx.Paths.GameRootPath, on); Status = on ? "going back at the next start" : "staying on " + Plugin.Version; }
            catch (Exception e) { Status = "go back: " + e.Message; }
        }

        /// Settings > Revamp > Updates (RevampSettings): shown only while updates are on ([Updates] Enabled in
        /// tldrevamp.core.cfg; off for players until the first updater release).
        internal static void SettingsRows()
        {
            var rows = RevampSettings.Entries;
            RevampSettings.Header("Updates", "RevaMP's own updates. Nothing is downloaded before you say Update; a new version installs " +
                "the next time you start the game, and the one before it is kept.");
            RevampSettings.ConfigToggle("updatesEnabled", "Check for updates at start", 0, () => Enabled,
                "When the main menu shows, read which RevaMP release is the newest (from GitHub, signed by a RevaMP maintainer) and " +
                "ask whether to install it: Update, Later or Skip this version. Nothing is sent but the request itself.\n\n" +
                "Off: no check at start. Check for an update now still works. Takes effect at the next start.");
            rows.Add(new RevampSettings.Entry { Kind = RevampSettings.Kind.Button, Label = "Check for an update now",
                Help = "Read the newest release now and offer it, even a version you skipped before. The question shows on the main menu.",
                Text = () => _busy ? "Downloading" : Status.StartsWith("checking") ? "Checking"
                    : Status.StartsWith("offer") || Status.StartsWith("asked") ? (_offer != null ? _offer.Newest.Version + " available" : "Available")
                    : Status.StartsWith("later ") ? Status.Substring(6) + " available"
                    : Status.StartsWith("skipped ") ? Status.Substring(8) + " skipped"
                    : Status.StartsWith("staged ") ? Status.Substring(7) + " at next start"
                    : Status.StartsWith("withdrawn") ? "This version was withdrawn"
                    : _lastCheck == default ? "Check now" : "Up to date, " + _lastCheck.ToString("HH:mm"),
                Click = CheckByPlayer });
            rows.Add(new RevampSettings.Entry { Kind = RevampSettings.Kind.Button, Label = "Go back to the previous version",
                Help = "Put the RevaMP version you had before the last update back, the next time you start the game. The version " +
                    "you leave won't be offered again. Not possible when the update changed the save format.",
                Visible = () => CanGoBack() != null,
                Text = () => UpdateSwap.GoBackRequested(BepInEx.Paths.GameRootPath) ? "At next start (undo)" : "Go back to " + (CanGoBack()?.Version ?? ""),
                Click = () => RequestGoBack(!UpdateSwap.GoBackRequested(BepInEx.Paths.GameRootPath)) });
        }

        /// The kept previous version when going back is possible now, or null.
        static UpdateSwap.Previous CanGoBack()
        {
            if (_upd == null) return null;
            var p = UpdateSwap.ReadPrevious(_upd);
            return p != null && !p.SavesChanged && p.Replacement == Plugin.Version && UpdateSwap.ReadTrial(_upd) == null &&
                   !Directory.Exists(Path.Combine(_upd, "staged")) ? p : null;
        }

        /// "Check for an update now" in Settings > Revamp > Updates: the newest release is offered even if it was skipped.
        internal static void CheckByPlayer()
        {
            if (_busy || _upd == null) return;
            _active = true; Prepare();
            _asked = false; _manual = true; Check();
        }

        /// For the bridge: read the manifest again now (a second request in the same run, for timings).
        internal static void CheckNow() { if (_host != null && !_busy) { _asked = false; Check(); } }

        static void Check() { Status = "checking"; _host.StartCoroutine(Fetch()); }

        static IEnumerator Get(string url, int limit, Action<byte[], string> done)
        {
            double startedAt = Clock.Elapsed.TotalSeconds;
            var t = Stopwatch.StartNew();
            var dl = new ModCatalog.LimitedDownload(limit);
            using (var req = new UnityWebRequest(url, "GET", dl, null) { timeout = 30, redirectLimit = 8 })
            {
                yield return req.SendWebRequest();
                string err = dl.Exceeded ? "too large" : req.result != UnityWebRequest.Result.Success ? req.result + ": " + req.error : null;
                string what = Path.GetFileName(new Uri(url).AbsolutePath);
                Timings += what + " " + t.Elapsed.TotalMilliseconds.ToString("F0") + " ms (asked " + startedAt.ToString("F1") + " s after load" +
                           (err != null ? ", " + err : "") + "); ";
                Plugin.Log.LogInfo("updates: " + what + " in " + t.Elapsed.TotalMilliseconds.ToString("F0") + " ms" + (err != null ? " (" + err + ")" : ""));
                done(err == null ? dl.Bytes : null, err);
            }
        }

        static IEnumerator Fetch()
        {
            string url = Url.Value ?? "";
            bool file = url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
            if (!file && !url.StartsWith("https://", StringComparison.Ordinal)) { Status = "manifest URL must be HTTPS"; yield break; }
            byte[] json = null, sig = null; string err = null;
            yield return Get(url, UpdateManifest.MaxBytes, (b, e) => { json = b; err = e; });
            if (json == null) { Status = "manifest unavailable: " + err; HostCouldNot(); yield break; }
            yield return Get(url + ".sig", 1024, (b, e) => { sig = b; err = e; });
            if (sig == null) { Status = "signature unavailable: " + err; HostCouldNot(); yield break; }
            try
            {
                string sigHex = System.Text.Encoding.ASCII.GetString(sig);
                if (!UpdateManifest.Signed(json, sigHex, UpdateKeys.Trusted())) { Status = "manifest not signed by a maintainer: ignored"; yield break; }
                var m = UpdateManifest.Parse(json, allowFileZip: file);
                var state = UpdateSwap.ReadState(_upd);
                if (m.Seq < state.Seq) { Status = "an older manifest than one seen before: ignored"; yield break; }
                if (m.Seq > state.Seq) { state.Seq = m.Seq; UpdateSwap.WriteState(_upd, state); }
                _lastCheck = DateTime.Now;
                string v = m.Newest.Version;
                bool newer = UpdateManifest.Newer(v, Plugin.Version) && !m.Withdrawn.Contains(v);
                if (_hostWants != null && (v != _hostWants || !newer))
                {
                    _done = "The host plays RevaMP " + _hostWants + ", which isn't the newest release" + (newer ? " (" + v + ")" : "") +
                            ". Both of you need the same version: ask the host which one to install.";
                    _hostWants = null;
                }
                if (DedicatedServer.Enabled)
                {
                    Status = newer ? "server: RevaMP " + v + " is available" : "server: up to date";
                    if (newer) Plugin.Log.LogWarning("updates: RevaMP " + v + " is available (this server runs " + Plugin.Version +
                        "). A dedicated server is not updated by itself: install the release by hand. Players on " + v + " can't join until then.");
                    yield break;
                }
                if (!newer && m.Withdrawn.Contains(Plugin.Version))
                {
                    var prev = UpdateSwap.ReadPrevious(_upd);
                    bool canGoBack = prev != null && !prev.SavesChanged && prev.Replacement == Plugin.Version && !UpdateSwap.GoBackRequested(BepInEx.Paths.GameRootPath);
                    if (canGoBack) _withdrawn = prev;
                    Status = "withdrawn " + Plugin.Version + (canGoBack ? ": asking to go back" : ": no previous version kept");
                    Plugin.Log.LogWarning("updates: RevaMP " + Plugin.Version + " was withdrawn by its maintainers");
                    yield break;
                }
                if (!newer) { Status = "up to date (" + Plugin.Version + ", newest " + v + ")"; yield break; }
                // skips only quiet the check at start: a version the host needs, or a check the player asked for, offers it anyway
                if (state.Skipped.Contains(v) && v != _hostWants && !_manual) { Status = "skipped " + v; yield break; }
                if (UpdateSwap.ReadTrial(_upd) != null || Directory.Exists(Path.Combine(_upd, "staged"))) { Status = "an update is already waiting for the next start"; yield break; }
                _offer = m; _offerJson = json; _offerSig = sigHex; _offerFromFile = file;
                Status = "offer " + v;
                Plugin.Log.LogInfo("updates: RevaMP " + v + " is available (running " + Plugin.Version + ")");
            }
            catch (Exception e) { Status = "manifest refused: " + e.Message; Plugin.Log.LogWarning("updates: " + Status); }
        }

        /// Every frame on the main menu (UpdateMenu): the trial's ok mark, then any notice, then the question.
        internal static void MainMenu()
        {
            if (_upd == null) return;
            if (!_menuSeen)
            {
                _menuSeen = true;
                try { UpdateSwap.MarkOk(BepInEx.Paths.GameRootPath, Plugin.Version); } catch (Exception e) { Plugin.Log.LogWarning("updates: ok mark: " + e.Message); }
                // the manifest is read now, not from Awake: started while the game loads, the first HTTPS request took
                // 12 s under Proton (0.4 s from the main menu, tools/updater_test.py start 10); the question shows here anyway
                if (!DedicatedServer.Enabled && Enabled.Value) Check();
            }
            if (DedicatedServer.Enabled) return;
            // a refused join to a newer host: the question replaces the multiplayer screen, which only shows the refusal
            if (_offer != null && !_asked && _offer.Newest.Version == _hostWants && MpScreen.IsOpen) MpScreen.Close();
            if (_notice != null) { if (ModsScreen.AskOverMenu(_notice, ("OK", Grey, null))) _notice = null; return; }
            if (_done != null) { if (ModsScreen.AskOverMenu(_done, ("Quit now", Orange, Application.Quit), ("OK", Grey, null))) _done = null; return; }
            if (_withdrawn != null && !_busy)
            {
                var p = _withdrawn;
                string to = p.Version.Length > 0 ? "RevaMP " + p.Version : "the previous version";
                if (ModsScreen.AskOverMenu("RevaMP " + Plugin.Version + " was withdrawn by its maintainers. Go back to " + to + "? It happens the next time you start the game.",
                        ("Go back", Orange, () => { RequestGoBack(true); _done = "RevaMP goes back to " + to + " the next time you start the game."; }), ("Later", Grey, null)))
                    _withdrawn = null;
                return;
            }
            if (_offer == null || _asked || _busy) return;
            var r = _offer.Newest;
            string notes = string.IsNullOrEmpty(r.Notes) ? "" : "\n" + r.Notes.Trim() + "\n";
            string saves = r.SavesChanged ? "\nIt changes the save format: going back to " + Plugin.Version + " afterwards won't work." : "";
            bool forHost = r.Version == _hostWants;
            string q = (forHost ? "The host plays RevaMP " + r.Version + "; you have " + Plugin.Version + ". Update to join?"
                                : "RevaMP " + r.Version + " is available (you have " + Plugin.Version + ").") + notes + saves +
                       "\nUpdate downloads it now; it installs the next time you start the game.";
            bool shown = forHost ? ModsScreen.AskOverMenu(q, ("Update", Green, StartDownload), ("Later", Grey, Later))
                                 : ModsScreen.AskOverMenu(q, ("Update", Green, StartDownload), ("Later", Grey, Later), ("Skip this version", Orange, Skip));
            if (shown) { _asked = true; Status = "asked " + r.Version + (forHost ? " (for the host)" : ""); }
        }

        static readonly Color Green = new Color32(0x4F, 0xB8, 0x1E, 0xFF), Grey = new Color32(0x82, 0x82, 0x82, 0xFF), Orange = new Color32(0xFF, 0x64, 0x00, 0xFF);

        static void Later() { Status = "later " + _offer?.Newest.Version; Plugin.Log.LogInfo("updates: " + Status); }

        static void Skip()
        {
            if (_offer == null) return;
            var state = UpdateSwap.ReadState(_upd); state.Skipped.Add(_offer.Newest.Version); UpdateSwap.WriteState(_upd, state);
            Status = "skipped " + _offer.Newest.Version; Plugin.Log.LogInfo("updates: " + Status);
            _offer = null;
        }

        static void StartDownload() { if (_offer != null && !_busy) { _busy = true; Status = "downloading " + _offer.Newest.Version; _host.StartCoroutine(Download()); } }

        static IEnumerator Download()
        {
            var r = _offer.Newest;
            byte[] zip = null; string err = null;
            yield return Get(r.Zip, (int)Math.Min(r.Size, UpdateManifest.MaxZip), (b, e) => { zip = b; err = e; });
            try
            {
                if (zip == null) throw new IOException(err);
                if (zip.LongLength != r.Size || ModCatalog.Sha256(zip) != r.Sha256) throw new InvalidDataException("the download differs from the signed manifest");
                Stage(zip);
                Status = "staged " + r.Version;
                _done = "RevaMP " + r.Version + " is ready. It installs the next time you start the game.";
                Plugin.Log.LogInfo("updates: " + Status);
            }
            catch (Exception e)
            {
                Status = "download failed: " + e.Message;
                _done = "RevaMP " + r.Version + " couldn't be downloaded (" + e.Message + "). It will be offered again at the next start.";
                Plugin.Log.LogWarning("updates: " + Status);
            }
            _busy = false; _offer = null;
        }

        /// RevaMP's own files out of the release zip, each checked against the manifest, into staged/ with the signed
        /// manifest; the folder is renamed into place last, so the preloader sees all of it or none.
        static void Stage(byte[] zip)
        {
            string part = Path.Combine(_upd, "staged.part"), staged = Path.Combine(_upd, "staged");
            if (Directory.Exists(part)) Directory.Delete(part, true);
            using (var z = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read))
                foreach (var f in _offer.Newest.Files)
                {
                    var entry = z.GetEntry(f.Path) ?? throw new InvalidDataException("the release zip has no " + f.Path);
                    if (entry.Length <= 0 || entry.Length > UpdateManifest.MaxZip) throw new InvalidDataException("bad size: " + f.Path);
                    var bytes = new byte[entry.Length];
                    using (var s = entry.Open()) { int got = 0, n; while (got < bytes.Length && (n = s.Read(bytes, got, bytes.Length - got)) > 0) got += n; if (got != bytes.Length) throw new InvalidDataException("truncated: " + f.Path); }
                    if (ModCatalog.Sha256(bytes) != f.Sha256) throw new InvalidDataException("hash differs from the manifest: " + f.Path);
                    string to = UpdateSwap.Local(Path.Combine(part, "files"), f.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.WriteAllBytes(to, bytes);
                }
            File.WriteAllText(Path.Combine(part, "from.txt"), Plugin.Version);   // the version Go back returns to
            File.WriteAllBytes(Path.Combine(part, "update.json"), _offerJson);
            File.WriteAllText(Path.Combine(part, "update.json.sig"), _offerSig);
            if (Directory.Exists(staged)) Directory.Delete(staged, true);
            Directory.Move(part, staged);
        }
    }

    /// runs UpdateCheck's coroutines (a hidden object that lives across scenes)
    internal sealed class CoroutineHost : MonoBehaviour { }

    [HarmonyPatch(typeof(menuhandler), "Update")]
    internal static class UpdateMenu
    {
        [HarmonyPostfix]
        static void Postfix(menuhandler __instance)
        {
            if (!UpdateCheck.Active) return;
            if (__instance == menuhandler.s && DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu && Time.timeSinceLevelLoad > 1f)
                UpdateCheck.MainMenu();
        }
    }
}
