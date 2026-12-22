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
                Touch(StoreFile(bepinex, kv.Value.Sha256));
                if (UpdateSwap.Sha256(dest) != kv.Value.Sha256) throw new InvalidDataException("a copied file's hash differs: " + kv.Key);
            }
            UpdateSwap.WriteAtomic(Path.Combine(building, "set.txt"), "host " + (hostName ?? "").Replace("\n", " ") + "\nbuilt " +
                DateTime.UtcNow.ToString("o") + "\nmods " + host.Mods.Count + "\n");
            if (Directory.Exists(dir)) Directory.Move(dir, dir + ".old-" + DateTime.UtcNow.Ticks);   // incomplete: keep what was there aside
            Directory.Move(building, dir);
            return name;
        }

        // ------------------------------------------------------------------ keeping it small

        internal const long StoreLimit = 512L << 20;
        internal const int MaxServerSets = 8;

        /// Removes the oldest downloads while the store is over StoreLimit, and the least recently used server sets beyond
        /// MaxServerSets (never the live or pending one), plus half-built leftovers. A line for the player, or null.
        internal static string Trim(string bepinex)
        {
            string dir = Dir(bepinex);
            int setsGone = 0, filesGone = 0; long freed = 0;
            string live = Active(bepinex), pending = File.Exists(Path.Combine(dir, "pending.txt")) ? File.ReadAllText(Path.Combine(dir, "pending.txt")).Trim() : null;
            string setsDir = Path.Combine(dir, "sets");
            if (Directory.Exists(setsDir))
            {
                var sets = new List<KeyValuePair<DateTime, string>>();
                foreach (var d in Directory.GetDirectories(setsDir))
                {
                    string n = Path.GetFileName(d);
                    if (n.EndsWith(".building", StringComparison.Ordinal) || n.Contains(".old-")) { TryDelete(d); continue; }
                    if (!n.StartsWith("s-", StringComparison.Ordinal) || !ValidName(n) || n == live || n == pending) continue;
                    string meta = Path.Combine(d, "set.txt");
                    sets.Add(new KeyValuePair<DateTime, string>(File.Exists(meta) ? File.GetLastWriteTimeUtc(meta) : DateTime.MinValue, d));
                }
                sets.Sort((a, b) => b.Key.CompareTo(a.Key));   // newest first
                for (int i = MaxServerSets - (live != Mine ? 1 : 0); i < sets.Count; i++) if (TryDelete(sets[i].Value)) setsGone++;
            }
            string store = Path.Combine(dir, "store");
            if (Directory.Exists(store))
            {
                var files = new List<FileInfo>();
                long total = 0;
                foreach (var f in new DirectoryInfo(store).GetFiles()) { files.Add(f); total += f.Length; }
                files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));   // oldest first
                foreach (var f in files)
                {
                    if (total <= StoreLimit) break;
                    try { long n = f.Length; f.Delete(); total -= n; freed += n; filesGone++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            if (setsGone == 0 && filesGone == 0) return null;
            var parts = new List<string>();
            if (filesGone > 0) parts.Add(filesGone + " old mod download" + (filesGone == 1 ? "" : "s") + " (" + ModSync.Words.Size(freed) + ")");
            if (setsGone > 0) parts.Add(setsGone + " old server mod set" + (setsGone == 1 ? "" : "s"));
            return "Removed " + string.Join(" and ", parts) + " to keep mod downloads under " + ModSync.Words.Size(StoreLimit) + ".";
        }

        static bool TryDelete(string d) { try { Directory.Delete(d, true); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } }

        /// The store file was used again: the oldest-used ones go first when it is trimmed.
        static void Touch(string file) { try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        // ------------------------------------------------------------------ joining that friend again after the restart

        internal const int RejoinMinutes = 30;

        /// Written after the download: whom to join at the next start (a Steam ID or an address), for which set, until
        /// when. Never the password: a host with one asks for it again. A join by code keeps the code's ticket, which the
        /// host's next session no longer takes.
        internal static void WriteRejoin(string bepinex, string set, ulong steamId, string address, DateTime utcNow, string ticket = null)
        {
            if (!ValidName(set) || (steamId == 0) == string.IsNullOrEmpty(address)) throw new ArgumentException("rejoin: one target and a set");
            if (address != null && (address.Length > 300 || address.IndexOfAny(new[] { '\n', '\r' }) >= 0)) throw new ArgumentException("rejoin: bad address");
            UpdateSwap.WriteAtomic(Path.Combine(Dir(bepinex), "rejoin.txt"), "set " + set + "\n" + (steamId != 0 ? "steam " + steamId : "address " + address) +
                "\nuntil " + utcNow.AddMinutes(RejoinMinutes).Ticks + "\n" + (ValidTicket(ticket) ? "ticket " + ticket + "\n" : ""));
        }

        /// The rejoin target, once (the file is gone afterwards), only in the start that runs its set and before it expires.
        internal static bool TakeRejoin(string bepinex, DateTime utcNow, out ulong steamId, out string address) =>
            TakeRejoin(bepinex, utcNow, out steamId, out address, out _);

        static bool ValidTicket(string t) => JoinCode.IsTicket(t) && t.Length <= 40 && t.IndexOfAny(new[] { '\n', '\r' }) < 0;

        internal static bool TakeRejoin(string bepinex, DateTime utcNow, out ulong steamId, out string address, out string ticket)
        {
            steamId = 0; address = null; ticket = null;
            string f = Path.Combine(Dir(bepinex), "rejoin.txt");
            if (!File.Exists(f)) return false;
            string set = null; long until = 0;
            try
            {
                foreach (var line in File.ReadAllLines(f))
                {
                    if (line.StartsWith("set ", StringComparison.Ordinal)) set = line.Substring(4).Trim();
                    else if (line.StartsWith("steam ", StringComparison.Ordinal)) ulong.TryParse(line.Substring(6), out steamId);
                    else if (line.StartsWith("address ", StringComparison.Ordinal)) address = line.Substring(8).Trim();
                    else if (line.StartsWith("ticket ", StringComparison.Ordinal)) ticket = line.Substring(7).Trim();
                    else if (line.StartsWith("until ", StringComparison.Ordinal)) long.TryParse(line.Substring(6), out until);
                }
            }
            finally { try { File.Delete(f); } catch (IOException) { } }
            bool ok = set != null && set == Active(bepinex) && set != Mine && utcNow.Ticks < until && (steamId != 0 || !string.IsNullOrEmpty(address));
            if (!ValidTicket(ticket)) ticket = null;
            if (!ok) { steamId = 0; address = ticket = null; }
            return ok;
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
