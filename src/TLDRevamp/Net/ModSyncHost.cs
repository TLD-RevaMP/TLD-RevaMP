using System;
using System.Collections.Generic;
using System.IO;
using System.Collections;
using BepInEx.Bootstrap;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Mod sync on the wire (protocol 65, docs/PROTOCOL.md): the joiner's mods for Hello, and the host's list it sends in
    /// ModsNeeded when they differ. RevaMP's own folder (plugins/TLDRevamp) is never in either: BuildCheck compares RevaMP.
    internal static class ModSyncHost
    {
        static string Plugins => Path.GetFullPath(BepInEx.Paths.PluginPath);

        /// A plugin file's path under plugins/ with '/', or null for RevaMP's own folder and anything outside plugins/.
        static string Rel(string file)
        {
            string full = Path.GetFullPath(file), root = Plugins.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            string rel = full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
            return rel.StartsWith("TLDRevamp/", StringComparison.OrdinalIgnoreCase) ? null : rel;
        }

        /// Every mod this game runs but RevaMP: its BepInEx plugins and TLD Loader mods, each with its DLL's hash.
        internal static List<ModSync.Running> Running()
        {
            var list = new List<ModSync.Running>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Chainloader.PluginInfos.Values)
                try
                {
                    if (p?.Location == null || !File.Exists(p.Location)) continue;
                    string rel = Rel(p.Location);
                    if (rel == null || !seen.Add(rel)) continue;   // RevaMP's own, or a second plugin in the same DLL
                    var info = new FileInfo(p.Location);
                    list.Add(new ModSync.Running { Id = p.Metadata.GUID, Name = p.Metadata.Name, Version = p.Metadata.Version.ToString(), Path = rel,
                        Sha256 = ModSyncPrompt.HashOf(p.Location), Size = info.Length, Kind = ModSync.Kind.BepInEx });
                }
                catch (Exception e) { Plugin.Log.LogWarning("mod sync: " + p?.Metadata.GUID + ": " + e.Message); }
            list.AddRange(ModHost.SyncList());
            return list;
        }

        /// The joiner's Hello: what it runs (one entry per DLL).
        internal static List<ModSync.Local> Have()
        {
            var list = new List<ModSync.Local>();
            foreach (var m in Running())
            {
                var l = new ModSync.Local { Id = m.Id, Version = m.Version, Kind = m.Kind };
                l.Hashes.Add(m.Sha256); list.Add(l);
            }
            return list;
        }

        /// The host's list: every mod it runs; its source the catalog when the catalog has it, else this host's mirror
        /// when the mirror's list has it, else none (the joiner is told the file names).
        internal static ModSync.HostList List()
        {
            ModSyncPrompt.EnsureRunner();   // a dedicated server never sees the main menu: the mirror is read from here on
            string url = Mirror;
            return ModSync.Build(Session.MyName(), Running(), ModCatalog.Current, url != null && url == _mirrorFor ? _mirror : null, url);
        }

        // ------------------------------------------------------------------ this host's third-party mirror (M4)

        /// [Mods] MirrorUrl: an https address of this host's mod list (the catalog's format) for mods the catalog doesn't
        /// have. Empty (the default): no mirror. Any host may set one; joiners see its domain and a warning.
        internal static BepInEx.Configuration.ConfigEntry<string> MirrorUrl;
        internal static string MirrorStatus = "off";
        static ModCatalog.Catalog _mirror; static string _mirrorFor; static float _mirrorAt = -1e9f; static bool _fetching;
        const float MirrorEveryS = 600f;

        /// The mirror address in use, or null (none, or refused: MirrorStatus says why).
        static string Mirror
        {
            get
            {
                string url = MirrorUrl?.Value?.Trim() ?? "";
                if (url.Length == 0) { MirrorStatus = "off"; return null; }
                string why = ModSync.MirrorUrlProblem(url);
                if (why != null) { MirrorStatus = "refused: " + why; return null; }
                return url;
            }
        }

        /// Every frame (ModSyncRunner): while hosting, read the mirror's list, again every 10 minutes.
        internal static void Tick(MonoBehaviour runner)
        {
            if (Mp.Server == null || _fetching) return;
            string url = Mirror;
            if (url == null || url == _mirrorFor && Time.realtimeSinceStartup - _mirrorAt < MirrorEveryS) return;
            _fetching = true;
            runner.StartCoroutine(Read(url));
        }

        static IEnumerator Read(string url)
        {
            byte[] data = null; string err = null;
            yield return ModSyncPrompt.Get(url, ModCatalog.MaxCatalogBytes, ModSync.MirrorUrlProblem, (b, e) => { data = b; err = e; });
            try
            {
                if (data == null) throw new System.IO.IOException(err);
                _mirror = ModSync.ParseMirror(data);
                MirrorStatus = "read: " + _mirror.Mods.Count + " mods from " + ModSync.Domain(url);
                Plugin.Log.LogInfo("mod sync: mirror " + MirrorStatus);
            }
            catch (Exception e)
            {
                MirrorStatus = "couldn't be read: " + e.Message;
                Plugin.Log.LogWarning("mod sync: the mod mirror " + ModSync.Domain(url) + " " + MirrorStatus);
            }
            _mirrorFor = url; _mirrorAt = Time.realtimeSinceStartup; _fetching = false;
        }
    }
}
