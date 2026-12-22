using System;
using System.Collections.Generic;
using System.IO;
using TLDRevamp.Updater;

namespace TLDRevamp.Net
{
    /// Mod sync M2 (docs/plans/MOD-SYNC-PLAN.md, "Version mismatches and per-server mod sets"): the player's own mods
    /// ("mine") and one set per modded server, switched by the preloader for one start only, before BepInEx loads any
    /// plugin. Shared with the preloader (ModActions) and tools/unit/ModSetsTest; no BepInEx or Unity here.
    ///
    /// BepInEx/revamp-mods/:
    ///   store/&lt;sha256&gt;            every downloaded file, once, by its hash (a friend joined again: nothing to fetch)
    ///   sets/&lt;name&gt;/set.txt        a server set: its host's name, fingerprint and when it was built
    ///   sets/&lt;name&gt;/plugins/...    an inactive set's files, TLDLoaderMods/... likewise; "mine" sits here while a
    ///                              server set is live. What a set's mods wrote while running moves with it.
    ///   pending.txt               the set for the NEXT start only (the plugin writes it after a join's download)
    ///   active.txt                the set now in BepInEx/plugins and BepInEx/TLDLoaderMods ("mine" when absent)
    ///   switching.txt, journal.txt  a switch under way: its target, then every file move (UpdateSwap's journal)
    ///
    /// RevaMP's own folder (plugins/TLDRevamp) is never in a set; neither are patchers (BepInEx has loaded them before any
    /// patcher runs, so a player's own patchers still run in a server set's start: a limit, said in the plan).
    internal static partial class ModSets
    {
        internal const string Folder = "revamp-mods", Mine = "mine";
        internal static readonly string[] Roots = { "plugins", "TLDLoaderMods" };
        /// Top folders of plugins/ that never move and that no server set may write into: RevaMP, and the mod browser's
        /// managed folder (ModActions works on it; it belongs to "mine").
        internal static readonly string[] Reserved = { "TLDRevamp", "TLDRevampMods" };

        internal static string Dir(string bepinex) => Path.Combine(bepinex, Folder);
        internal static string SetDir(string bepinex, string set) => Path.Combine(Dir(bepinex), "sets", set);

        /// A set's name: "mine", or "s-" and 16 hex digits (ModSets.Build makes them from the set's own content).
        internal static bool ValidName(string s)
        {
            if (s == Mine) return true;
            if (s == null || s.Length != 18 || !s.StartsWith("s-", StringComparison.Ordinal)) return false;
            for (int i = 2; i < s.Length; i++) if (!Uri.IsHexDigit(s[i]) || char.IsUpper(s[i])) return false;
            return true;
        }

        internal static bool IsReserved(string top)
        {
            foreach (var r in Reserved) if (string.Equals(top, r, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string ReadLine(string file) => File.Exists(file) ? File.ReadAllText(file).Trim() : null;

        /// The set now live ("mine" when none was ever switched in).
        internal static string Active(string bepinex)
        {
            string a = ReadLine(Path.Combine(Dir(bepinex), "active.txt"));
            return ValidName(a) ? a : Mine;
        }

        /// A server set's host name as its set.txt keeps it, or null.
        internal static string HostOf(string bepinex, string set)
        {
            string f = Path.Combine(SetDir(bepinex, set), "set.txt");
            if (!File.Exists(f)) return null;
            foreach (var line in File.ReadAllLines(f)) if (line.StartsWith("host ", StringComparison.Ordinal)) return line.Substring(5);
            return null;
        }

        /// The plugin, after a join's files are in a built set: use it for the next start only.
        internal static void Pend(string bepinex, string set)
        {
            if (!ValidName(set) || set != Mine && !File.Exists(Path.Combine(SetDir(bepinex, set), "set.txt"))) throw new ArgumentException("no such mod set: " + set);
            UpdateSwap.WriteAtomic(Path.Combine(Dir(bepinex), "pending.txt"), set);
            if (set != Mine) try { File.SetLastWriteTimeUtc(Path.Combine(SetDir(bepinex, set), "set.txt"), DateTime.UtcNow); } catch (IOException) { }   // used: kept longest
        }

        // ------------------------------------------------------------------ the preloader's pass

        internal sealed class Result
        {
            public bool Replayed;
            public string From, To, Refused;
            public int Moves;
            public readonly List<string> Failed = new List<string>();
        }

        /// At every start, before BepInEx loads plugins: finish an interrupted switch, then put in place the set pending
        /// for this start, or "mine" when none is. Never throws. stopAfter: tests only (a crash after that many moves).
        internal static Result Startup(string bepinex, Action<string> log, int stopAfter = int.MaxValue)
        {
            var res = new Result();
            string dir = Dir(bepinex);
            if (!Directory.Exists(dir)) return res;
            try
            {
                string switching = Path.Combine(dir, "switching.txt");
                if (File.Exists(Path.Combine(dir, "journal.txt")))
                {
                    res.Replayed = true;
                    res.Failed.AddRange(UpdateSwap.Replay(dir, log, stopAfter));
                    if (res.Failed.Count > 0 || File.Exists(Path.Combine(dir, "journal.txt"))) return res;   // next start tries again
                }
                string target = ReadLine(switching);
                if (target != null) { Finish(bepinex, ValidName(target) ? target : Mine); }
                string active = Active(bepinex);
                string pending = ReadLine(Path.Combine(dir, "pending.txt"));
                string want = Mine;
                if (ValidName(pending) && (pending == Mine || File.Exists(Path.Combine(SetDir(bepinex, pending), "set.txt")))) want = pending;
                else if (pending != null) log?.Invoke("mod sets: pending set '" + pending + "' not found; starting with your own mods");
                res.From = active; res.To = want;
                if (want != active) Switch(bepinex, active, want, log, res, stopAfter);
                // for one start only: gone once that start has its set (or the set was refused); kept while a switch is
                // unfinished, so the start after a crash still gets the set it was meant to have
                if (!File.Exists(Path.Combine(dir, "journal.txt")) && res.Failed.Count == 0) File.Delete(Path.Combine(dir, "pending.txt"));
            }
            catch (Exception e) { res.Failed.Add(e.GetType().Name + ": " + e.Message); log?.Invoke("mod sets: " + e); }
            return res;
        }

        static void Switch(string bepinex, string from, string to, Action<string> log, Result res, int stopAfter)
        {
            string dir = Dir(bepinex);
            var moves = new List<KeyValuePair<string, string>>();
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // out: everything live (but RevaMP's own) into the set it belongs to. That set's folder is empty while it is
            // live; anything found there (a bug, a hand edit) is set aside first, so going back to "mine" never fails on it
            foreach (var root in Roots)
            {
                string back = Path.Combine(SetDir(bepinex, from), root);
                if (Directory.Exists(back) && Directory.GetFiles(back, "*", SearchOption.AllDirectories).Length > 0)
                {
                    Directory.Move(back, back + ".stale-" + DateTime.UtcNow.Ticks);
                    log?.Invoke("mod sets: leftover files in set '" + from + "' set aside");
                }
            }
            foreach (var root in Roots)
            {
                string live = Path.Combine(bepinex, root);
                if (!Directory.Exists(live)) continue;
                foreach (var entry in Directory.GetFileSystemEntries(live))
                {
                    // RevaMP's own folder stays; everything else (the mod browser's TLDRevampMods too) is the live set's
                    if (root == "plugins" && string.Equals(Path.GetFileName(entry), "TLDRevamp", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var f in Files(entry))
                    {
                        string dest = Path.Combine(SetDir(bepinex, from), root, Rel(live, f));
                        moves.Add(new KeyValuePair<string, string>(f, dest)); sources.Add(f);
                    }
                }
            }
            // in: the target set's files into the live folders
            foreach (var root in Roots)
            {
                string src = Path.Combine(SetDir(bepinex, to), root);
                if (!Directory.Exists(src)) continue;
                foreach (var f in Files(src)) moves.Add(new KeyValuePair<string, string>(f, Path.Combine(bepinex, root, Rel(src, f))));
            }
            // every destination must be free when the journal is written (or freed by an earlier move in it): that is
            // what lets a replay tell a done move from one still to do
            foreach (var m in moves)
                if (File.Exists(m.Value) && !sources.Contains(m.Value))
                {
                    res.Refused = "a file is already where a mod set's file goes: " + m.Value;
                    log?.Invoke("mod sets: switch to '" + to + "' refused, " + res.Refused);
                    return;
                }
            UpdateSwap.WriteAtomic(Path.Combine(dir, "switching.txt"), to);
            res.Moves = moves.Count;
            res.Failed.AddRange(UpdateSwap.Run(dir, moves, log, stopAfter));
            if (res.Failed.Count == 0 && !File.Exists(Path.Combine(dir, "journal.txt"))) Finish(bepinex, to);
        }

        /// A switch's moves are all done: record the set now live and sweep the folders the moves emptied.
        static void Finish(string bepinex, string to)
        {
            string dir = Dir(bepinex);
            UpdateSwap.WriteAtomic(Path.Combine(dir, "active.txt"), to);
            File.Delete(Path.Combine(dir, "switching.txt"));
            foreach (var root in Roots)
            {
                SweepEmpty(Path.Combine(bepinex, root), keepTop: true);
                SweepEmpty(Path.Combine(SetDir(bepinex, to), root), keepTop: false);
            }
        }

        static IEnumerable<string> Files(string entry)
        {
            if (File.Exists(entry)) { yield return entry; yield break; }
            if (!Directory.Exists(entry)) yield break;
            foreach (var f in Directory.GetFiles(entry, "*", SearchOption.AllDirectories)) yield return f;
        }

        static string Rel(string root, string file) => file.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1);

        /// Removes folders left empty (best effort; an empty folder is harmless to BepInEx).
        static void SweepEmpty(string dir, bool keepTop)
        {
            if (!Directory.Exists(dir)) return;
            try
            {
                foreach (var d in Directory.GetDirectories(dir)) SweepEmpty(d, keepTop: false);
                if (!keepTop && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
