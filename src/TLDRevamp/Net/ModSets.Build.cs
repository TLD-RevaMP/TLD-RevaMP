using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TLDRevamp.Updater;

namespace TLDRevamp.Net
{
    /// The game's half of the mod sets (not the preloader's): the content store of downloaded files and building a
    /// server's set from it. tools/unit/ModSetsTest runs it on a stand-in game folder.
    internal static partial class ModSets
    {
        // ------------------------------------------------------------------ the content store

        internal static string StoreFile(string bepinex, string sha256) => Path.Combine(Dir(bepinex), "store", sha256);

        internal static bool Stored(string bepinex, string sha256) => ModCatalog.Sha256Hex(sha256) && File.Exists(StoreFile(bepinex, sha256));

        /// The hashes in the store (ModSync.PlanFor: never fetched again).
        internal static HashSet<string> StoredHashes(string bepinex)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string d = Path.Combine(Dir(bepinex), "store");
            if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d)) { string n = Path.GetFileName(f); if (ModCatalog.Sha256Hex(n)) set.Add(n); }
            return set;
        }

        /// Keeps a downloaded file under its hash. The bytes must hash to it; a file that doesn't is never written.
        internal static void Put(string bepinex, string sha256, byte[] data)
        {
            if (!ModCatalog.Sha256Hex(sha256)) throw new ArgumentException("not a sha256: " + sha256);
            if (ModCatalog.Sha256(data) != sha256) throw new InvalidDataException("the download's hash differs from the host's list; not kept");
            string file = StoreFile(bepinex, sha256);
            if (File.Exists(file)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            File.WriteAllBytes(tmp, data);
            try { File.Move(tmp, file); } catch (IOException) when (File.Exists(file)) { File.Delete(tmp); }
        }

        // ------------------------------------------------------------------ building a server's set

        /// The folder a mod's files go under: plugins, or TLDLoaderMods for a TLD Loader mod.
        internal static string RootOf(ModSync.Kind k) => k == ModSync.Kind.Loader ? "TLDLoaderMods" : "plugins";

        /// A set's name from its content: the same host mods give the same set (a friend joined again reuses it), other
        /// mods another. Nothing about the host or the player is in it.
        internal static string NameOf(ModSync.HostList host)
        {
            var lines = new List<string>();
            foreach (var m in host.Mods)
                if (m.Side == ModSync.Side.Both)
                    foreach (var f in m.Files) lines.Add(RootOf(m.Kind) + "/" + f.Path + "|" + f.Sha256);
            lines.Sort(StringComparer.Ordinal);
            string sha = ModCatalog.Sha256(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
            return "s-" + sha.Substring(0, 16);
        }

        /// Builds the host's set from the store (every file must be there, under its hash), checks every copy, and
        /// returns its name. An existing complete set of the same name is reused as it is, with what its mods wrote.
        /// The set is built in a .building folder and renamed when whole, so a crash never leaves half a set.
        internal static string Build(string bepinex, ModSync.HostList host, string hostName)
        {
            string name = NameOf(host), dir = SetDir(bepinex, name);
            var files = new List<KeyValuePair<string, ModSync.File>>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            foreach (var m in host.Mods)
            {
                if (m.Side != ModSync.Side.Both) continue;
                foreach (var f in m.Files)
                {
                    string rel = RootOf(m.Kind) + "/" + f.Path;
                    string top = f.Path.Split('/')[0];
                    if (m.Kind == ModSync.Kind.BepInEx && IsReserved(top)) throw new InvalidDataException("a server's mod can't go in RevaMP's own folders: " + f.Path);
                    if (ModCatalog.FilePathProblem(f.Path) != null) throw new InvalidDataException("unsafe path: " + f.Path);
                    if (!paths.Add(rel)) throw new InvalidDataException("two of the host's files want the same place: " + rel);
                    if (!Stored(bepinex, f.Sha256)) missing.Add(m.Name + ": " + f.Path);
                    files.Add(new KeyValuePair<string, ModSync.File>(rel, f));
                }
            }
            if (missing.Count > 0) throw new InvalidDataException("not downloaded yet: " + string.Join(", ", missing));
            if (Complete(dir, files) || ModSets.Active(bepinex) == name) return name;   // live now: its files are in plugins/
            string building = dir + ".building";
            if (Directory.Exists(building)) Directory.Delete(building, true);
            foreach (var kv in files)
            {
                string dest = UpdateSwap.Local(building, kv.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(StoreFile(bepinex, kv.Value.Sha256), dest);
                if (UpdateSwap.Sha256(dest) != kv.Value.Sha256) throw new InvalidDataException("a copied file's hash differs: " + kv.Key);
            }
            UpdateSwap.WriteAtomic(Path.Combine(building, "set.txt"), "host " + (hostName ?? "").Replace("\n", " ") + "\nbuilt " +
                DateTime.UtcNow.ToString("o") + "\nmods " + host.Mods.Count + "\n");
            if (Directory.Exists(dir)) Directory.Move(dir, dir + ".old-" + DateTime.UtcNow.Ticks);   // incomplete: keep what was there aside
            Directory.Move(building, dir);
            return name;
        }

        /// The set's folder has set.txt and every one of the host's files with its hash (extra files its mods wrote are fine).
        static bool Complete(string dir, List<KeyValuePair<string, ModSync.File>> files)
        {
            if (!File.Exists(Path.Combine(dir, "set.txt"))) return false;
            foreach (var kv in files)
            {
                string f = UpdateSwap.Local(dir, kv.Key);
                if (!File.Exists(f) || new FileInfo(f).Length != kv.Value.Size || UpdateSwap.Sha256(f) != kv.Value.Sha256) return false;
            }
            return true;
        }
    }
}
