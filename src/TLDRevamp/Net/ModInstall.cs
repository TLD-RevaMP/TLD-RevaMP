using System;
using System.Collections.Generic;
using System.IO;
using TLDRevamp.Multiplayer;

namespace TLDRevamp.Net
{
    /// Verified catalog files are installed only in the managed mod folder.
    public static class ModInstall
    {
        public static int MaxBytes = 64 << 20;   // a catalog zip (as ModCatalog.MaxReleaseBytes for its files; 16 MB kept Biomes, 20 MB with its trees, out)
        public static long Installed;
        public static string InstallDir => Path.Combine(BepInEx.Paths.PluginPath, "TLDRevampMods");
        public static string Stats() => "{\"installed\":" + Installed + ",\"installDir\":" + Json.Str(InstallDir) + "}";
        internal static string Sha256(byte[] data) => ModCatalog.Sha256(data);
        internal static string Size(long n) => n >= 1 << 20 ? (n / 1048576.0).ToString("F1") + " MB" : Math.Max(1, n / 1024) + " KB";
        private sealed class Package { internal string Id, Name, Version, Hash; internal byte[] Data; }

        /// Write a verified file into BepInEx/plugins/TLDRevampMods and set aside an older copy of the same mod (it
        /// would load next to the new one). Returns null, or what went wrong.
        private static string Install(Package o)
        {
            try
            {
                string id = ModActivation.Resolve(InstallDir, o.Id);
                foreach (var m in MpApi.Mods)
                    if (m.Id == o.Id && ModFiles.Managed(InstallDir, m.File))
                        foreach (var p in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                            if (ModFiles.PathEq(p.Location, m.File)) id = p.Metadata.GUID;
                var old = ManagedFiles(id);
                foreach (var m in MpApi.Mods)
                    if (m.Id == o.Id && ModFiles.Managed(InstallDir, m.File) && !old.Contains(m.File)) old.Add(m.File);
                // a copy installed by hand is set aside too, after the new one is saved (else both would load)
                var hand = HandFiles(o.Id);
                if (hand == null) return o.Name + " is installed by hand in a DLL that also holds other mods: update it yourself.";
                string error = ModFiles.Install(InstallDir, id, o.Version, o.Data, old);
                if (error != null) return o.Name + " " + o.Version + ": " + error;
                Installed++;
                Plugin.Log.LogInfo($"mods: installed {o.Name} {o.Version} (sha256 {MpApi.Short(o.Hash)})");
                foreach (string file in hand)
                {
                    try { ModFiles.SetAsideHand(BepInEx.Paths.PluginPath, InstallDir, file); Plugin.Log.LogInfo("mods: set aside the hand-installed " + file + " as .replaced"); }
                    catch (Exception e) { return "Installed, but your own copy (" + file + ") couldn't be set aside (" + e.Message + "): move it out of BepInEx/plugins before you start the game again"; }
                }
                return null;
            }
            catch (Exception e) { return $"{o.Name} could not be saved: {e.Message}"; }
        }

        internal static string Install(string id, string name, string version, string hash, byte[] bytes) =>
            Install(new Package { Id = id, Name = name, Version = version, Hash = hash, Data = bytes });

        /// The DLLs a mod was installed by hand from (outside TLDRevampMods), which an install from the Mods list sets
        /// aside (asked 2026-11-26: "no matter how they obtained it, it should have the update button"). Empty: none.
        /// Null: one can't be set aside safely - it holds another BepInEx plugin too, or it's a link or outside
        /// BepInEx/plugins - so the mod stays "By hand".
        internal static List<string> HandFiles(string id)
        {
            if (!ModActivation.Allowed(id)) return null;
            var files = new List<string>();
            void Add(string f) { if (!string.IsNullOrEmpty(f) && File.Exists(f) && !ModFiles.Managed(InstallDir, f, id) && !files.Exists(x => ModFiles.PathEq(x, f))) files.Add(f); }
            foreach (var p in BepInEx.Bootstrap.Chainloader.PluginInfos.Values) if (p.Metadata.GUID == id) Add(p.Location);
            foreach (var m in MpApi.Mods) if (m.Id == id) Add(m.File);
            foreach (string f in files)
            {
                if (!ModFiles.HandReplaceable(BepInEx.Paths.PluginPath, InstallDir, f)) return null;
                foreach (var p in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                    if (p.Metadata.GUID != id && File.Exists(p.Location) && ModFiles.PathEq(p.Location, f)) return null;
            }
            return files;
        }

        internal static List<string> ManagedFiles(string id)
        {
            if (ModActivation.Core(id)) return new List<string>();
            return ModActivation.Files(InstallDir, id);
        }

        internal static void Remove(string file) => ModFiles.Remove(InstallDir, file);

        /// The older version a player chose to stay on (the Versions list), so the start-up check doesn't offer the
        /// newer one again: BepInEx/disabled-mods/<id>.keep beside the mod's .state. Any other install clears it.
        private static string KeepFile(string id) => Path.Combine(ModActivation.Store(InstallDir), id + ".keep");
        internal static string Kept(string id)
        {
            try
            {
                if (!ModActivation.Allowed(id)) return null;
                string file = KeepFile(id); ModActivation.Safe(file);
                if (!File.Exists(file)) return null;
                string v = File.ReadAllText(file).Trim();
                return ModFiles.SafeVersion(v) ? v : null;
            }
            catch (Exception e) { Diagnostics.QuietErrors.Once("ModInstall.Kept", e); return null; }
        }
        internal static void Keep(string id, string version)
        {
            try
            {
                if (!ModActivation.Allowed(id)) return;
                string file = KeepFile(id); ModActivation.Safe(file);
                if (version == null) { if (File.Exists(file)) File.Delete(file); return; }
                if (!ModFiles.SafeVersion(version)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, version);
            }
            catch (Exception e) { Plugin.Log.LogWarning("mods: could not note the kept version of " + id + ": " + e.Message); }
        }
    }
}
