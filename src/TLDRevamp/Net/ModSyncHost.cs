using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Bootstrap;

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

        /// The host's list: every mod it runs, its source the catalog when the catalog has it (third-party mirrors: M4).
        internal static ModSync.HostList List() => ModSync.Build(Session.MyName(), Running(), ModCatalog.Current, null, null);
    }
}
