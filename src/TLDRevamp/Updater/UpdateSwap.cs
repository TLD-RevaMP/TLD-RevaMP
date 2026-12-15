using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TLDRevamp.Updater
{
    /// The updater's second half (docs/plans/AUTO-UPDATE-PLAN.md, "Safety"): at game start, in the preloader, before any
    /// RevaMP plugin DLL is loaded. Shared with the preloader and tools/unit/UpdaterTest; no BepInEx or Unity here.
    ///
    /// BepInEx/revamp-update/:
    ///   staged/update.json(.sig), staged/files/&lt;path&gt;   a downloaded release, staged by the plugin after the player's Update
    ///   journal.txt          the moves of a swap or rollback, written before the first one; replayed after a crash
    ///   trial.txt            a swapped version not yet seen to reach the main menu: its files and failed starts
    ///   ok.txt               written by the plugin when the main menu shows (the version that reached it)
    ///   previous/&lt;name&gt;/    the files a swap replaced (one version kept), and info.txt: the version they were, whether
    ///                        the release that replaced them changes the save format, and that release's files
    ///   goback.txt           the player asked to go back to the previous version (at the next start)
    ///   failed/&lt;version&gt;/   the files a rollback took out
    ///   state.txt            "seq N" (the newest manifest seen) and "skip &lt;version&gt;" lines
    ///   notice.txt           a line for the player, shown once on the main menu
    ///   refused/&lt;time&gt;/     a staged set that failed its checks, set aside untouched
    internal static class UpdateSwap
    {
        internal const string Folder = "revamp-update";
        static readonly string[] Roots = { "BepInEx/plugins/TLDRevamp/", "BepInEx/patchers/TLDRevamp/" };
        /// starts a new version may fail to reach the main menu before the previous one comes back
        internal const int TrialStarts = 2;

        /// Only RevaMP's own DLLs, by a plain relative path: no rooted paths, backslashes, dot segments or other folders.
        internal static bool Allowed(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Contains("\\") || path.Contains(":") || path.StartsWith("/")) return false;
            if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var r in Roots)
            {
                if (!path.StartsWith(r, StringComparison.Ordinal)) continue;
                string name = path.Substring(r.Length);   // a file directly in that folder, nothing deeper
                return name.Length > 4 && name.IndexOf('/') < 0 && name[0] != '.' && !name.EndsWith(" ");
            }
            return false;
        }

        internal static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        internal static string Local(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
        internal static string Dir(string gameRoot) => Path.Combine(gameRoot, "BepInEx", Folder);

        /// A small file, written whole or not at all.
        internal static void WriteAtomic(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            using (var s = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                var b = Encoding.UTF8.GetBytes(text); s.Write(b, 0, b.Length); s.Flush(true);
            }
            if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
        }

        // ------------------------------------------------------------------ state: the newest manifest seen, skipped versions

        internal sealed class State { public long Seq; public readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.Ordinal); }

        internal static State ReadState(string upd)
        {
            var s = new State();
            string f = Path.Combine(upd, "state.txt");
            if (!File.Exists(f)) return s;
            foreach (var line in File.ReadAllLines(f))
            {
                if (line.StartsWith("seq ", StringComparison.Ordinal) && long.TryParse(line.Substring(4), out var n)) s.Seq = Math.Max(s.Seq, n);
                else if (line.StartsWith("skip ", StringComparison.Ordinal)) s.Skipped.Add(line.Substring(5).Trim());
            }
            return s;
        }

        internal static void WriteState(string upd, State s)
        {
            var sb = new StringBuilder("seq " + s.Seq + "\n");
            foreach (var v in s.Skipped) sb.Append("skip ").Append(v).Append('\n');
            WriteAtomic(Path.Combine(upd, "state.txt"), sb.ToString());
        }

        // ------------------------------------------------------------------ the journal

        /// Writes every move first, then makes them. A move is a same-volume rename into a place that was empty when the
        /// journal was written (the caller clears previous/ and failed/ first), so after a crash a move whose destination
        /// exists is done and one whose source exists is not: Replay finishes the rest. <paramref name="stopAfter"/>: tests only.
        internal static List<string> Run(string upd, List<KeyValuePair<string, string>> moves, Action<string> log, int stopAfter = int.MaxValue)
        {
            var sb = new StringBuilder();
            foreach (var m in moves) sb.Append(m.Key).Append('|').Append(m.Value).Append('\n');
            WriteAtomic(Path.Combine(upd, "journal.txt"), sb.ToString());
            return Replay(upd, log, stopAfter);
        }

        /// Finishes the journal's moves in order; removes it when all are done. Returns the moves that failed.
        internal static List<string> Replay(string upd, Action<string> log, int stopAfter = int.MaxValue)
        {
            var failed = new List<string>();
            string journal = Path.Combine(upd, "journal.txt");
            if (!File.Exists(journal)) return failed;
            int done = 0;
            foreach (var line in File.ReadAllLines(journal))
            {
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                if (done++ >= stopAfter) return failed;   // a test's crash: the journal stays
                string from = line.Substring(0, bar), to = line.Substring(bar + 1);
                // done before the crash: the destination is there (even when the source is again, as a live file put back
                // by a later move); nothing to do: no source (e.g. a file the old version didn't have)
                if (File.Exists(to) || !File.Exists(from)) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Move(from, to);
                }
                catch (Exception e) { failed.Add(from + " -> " + to + ": " + e.GetType().Name + ": " + e.Message); log?.Invoke("update move failed: " + failed[failed.Count - 1]); }
            }
            if (failed.Count == 0) File.Delete(journal);
            return failed;
        }

        // ------------------------------------------------------------------ the trial

        internal sealed class Trial { public string Version, Previous; public int Attempts; public readonly List<string> Files = new List<string>(); }

        internal static Trial ReadTrial(string upd)
        {
            string f = Path.Combine(upd, "trial.txt");
            if (!File.Exists(f)) return null;
            var t = new Trial();
            foreach (var line in File.ReadAllLines(f))
            {
                if (line.StartsWith("version ", StringComparison.Ordinal)) t.Version = line.Substring(8).Trim();
                else if (line.StartsWith("previous ", StringComparison.Ordinal)) t.Previous = line.Substring(9).Trim();
                else if (line.StartsWith("attempts ", StringComparison.Ordinal)) int.TryParse(line.Substring(9), out t.Attempts);
                else if (line.StartsWith("file ", StringComparison.Ordinal) && Allowed(line.Substring(5).Trim())) t.Files.Add(line.Substring(5).Trim());
            }
            return t.Version == null ? null : t;
        }

        static void WriteTrial(string upd, Trial t)
        {
            var sb = new StringBuilder("version " + t.Version + "\nprevious " + t.Previous + "\nattempts " + t.Attempts + "\n");
            foreach (var f in t.Files) sb.Append("file ").Append(f).Append('\n');
            WriteAtomic(Path.Combine(upd, "trial.txt"), sb.ToString());
        }

        /// The plugin, when the main menu shows: this version made it (the trial ends at the next start).
        internal static void MarkOk(string gameRoot, string version)
        {
            string upd = Dir(gameRoot);
            var t = ReadTrial(upd);
            if (t != null && t.Version == version) WriteAtomic(Path.Combine(upd, "ok.txt"), version);
        }

        // ------------------------------------------------------------------ the preloader's pass

        internal sealed class Result
        {
            public bool Replayed, TrialPassed, RolledBack, Applied, WentBack;
            public string TrialVersion, Refused, Version, BackTo, GoBackRefused;
            public int TrialAttempt;
            public readonly List<string> Failed = new List<string>();
        }

        /// Everything the preloader does at start, in order: finish an interrupted journal, end or count the trial (and
        /// roll back after TrialStarts failed starts), then put a staged release in place. Never throws.
        internal static Result Startup(string gameRoot, IList<byte[]> keys, string self, Action<string> log)
        {
            var res = new Result();
            string upd = Dir(gameRoot);
            if (!Directory.Exists(upd)) return res;
            try
            {
                if (File.Exists(Path.Combine(upd, "journal.txt"))) { res.Replayed = true; res.Failed.AddRange(Replay(upd, log)); }
                var trial = ReadTrial(upd);
                if (trial != null)
                {
                    res.TrialVersion = trial.Version;
                    string ok = Path.Combine(upd, "ok.txt");
                    if (File.Exists(ok) && File.ReadAllText(ok).Trim() == trial.Version)
                    {
                        res.TrialPassed = true;
                        File.Delete(Path.Combine(upd, "trial.txt")); File.Delete(ok);
                    }
                    else if (trial.Attempts >= TrialStarts) { Rollback(gameRoot, trial, log, res); }
                    else { trial.Attempts++; res.TrialAttempt = trial.Attempts; WriteTrial(upd, trial); }
                }
                if (File.Exists(Path.Combine(upd, "goback.txt")) && ReadTrial(upd) == null) GoBack(gameRoot, log, res);
                if (!res.WentBack && File.Exists(Path.Combine(upd, "staged", "update.json"))) Apply(gameRoot, keys, self, log, res);
            }
            catch (Exception e) { res.Failed.Add(e.GetType().Name + ": " + e.Message); log?.Invoke("updater: " + e); }
            return res;
        }

        static void Apply(string gameRoot, IList<byte[]> keys, string self, Action<string> log, Result res)
        {
            string upd = Dir(gameRoot), staged = Path.Combine(upd, "staged"), files = Path.Combine(staged, "files");
            UpdateManifest m;
            try
            {
                byte[] data = File.ReadAllBytes(Path.Combine(staged, "update.json"));
                string sigFile = Path.Combine(staged, "update.json.sig");
                if (!UpdateManifest.Signed(data, File.Exists(sigFile) ? File.ReadAllText(sigFile) : null, keys))
                    throw new InvalidDataException("signature does not match a maintainer's key");
                m = UpdateManifest.Parse(data, allowFileZip: true);   // the zip was the plugin's business; only the files matter here
                foreach (var f in m.Newest.Files)
                {
                    string file = Local(files, f.Path);
                    if (!File.Exists(file)) throw new InvalidDataException("staged file missing: " + f.Path);
                    if (Sha256(file) != f.Sha256) throw new InvalidDataException("staged file hash differs: " + f.Path);
                }
                if (ReadTrial(upd) != null) throw new InvalidDataException("another version is still on trial");
            }
            catch (Exception e)
            {
                res.Refused = e.Message;
                SetAside(upd, staged, log);
                return;
            }
            res.Version = m.Newest.Version;
            // one previous version is kept: the one this release replaces
            string prevName = "before-" + m.Newest.Version, prev = Path.Combine(upd, "previous", prevName);
            // the journal needs empty destinations: an old previous/ that can't go leaves the release staged for the next start
            try { if (Directory.Exists(Path.Combine(upd, "previous"))) Directory.Delete(Path.Combine(upd, "previous"), true); }
            catch (Exception e) { res.Failed.Add("old previous/ not removed: " + e.Message); return; }
            string selfFull = self == null ? null : Path.GetFullPath(self);
            var list = new List<UpdateManifest.FileEntry>(m.Newest.Files);
            // the preloader's own DLL last: everything else is in place whether or not its rename is allowed
            list.Sort((a, b) => IsSelf(gameRoot, a.Path, selfFull).CompareTo(IsSelf(gameRoot, b.Path, selfFull)));
            var moves = new List<KeyValuePair<string, string>>();
            var trial = new Trial { Version = m.Newest.Version, Previous = prevName, Attempts = 1 };
            foreach (var f in list)
            {
                string live = Local(gameRoot, f.Path);
                moves.Add(new KeyValuePair<string, string>(live, Local(prev, f.Path)));
                moves.Add(new KeyValuePair<string, string>(Local(files, f.Path), live));
                trial.Files.Add(f.Path);
            }
            // the trial before the first move: a start that dies half-way still counts against this version
            WriteTrial(upd, trial);
            File.Delete(Path.Combine(upd, "ok.txt"));
            res.Failed.AddRange(Run(upd, moves, log));
            res.Applied = true;
            // what the previous version was (the plugin wrote it into staged/from.txt) and what replaced it: Go back needs both
            try
            {
                string from = Path.Combine(staged, "from.txt");
                var info = new StringBuilder("version " + (File.Exists(from) ? File.ReadAllText(from).Trim() : "") + "\nsavesChanged " + (m.Newest.SavesChanged ? "true" : "false") + "\n");
                foreach (var f in m.Newest.Files) info.Append("file ").Append(f.Path).Append('\n');
                WriteAtomic(Path.Combine(prev, "info.txt"), info.ToString());
            }
            catch (Exception e) { log?.Invoke("previous/info.txt not written: " + e.Message); }
            res.TrialVersion = trial.Version; res.TrialAttempt = 1;
            if (res.Failed.Count == 0) try { Directory.Delete(staged, true); } catch (Exception e) { log?.Invoke("staged folder not removed: " + e.Message); }
        }

        /// The version on trial never reached the main menu: its files go to failed/, the previous ones come back, and the
        /// version is skipped (offered again only if a newer manifest names it after a fix).
        static void Rollback(string gameRoot, Trial t, Action<string> log, Result res)
        {
            string upd = Dir(gameRoot), prev = Path.Combine(upd, "previous", t.Previous ?? ""), failed = Path.Combine(upd, "failed", t.Version);
            try { if (Directory.Exists(failed)) Directory.Delete(failed, true); }
            catch (Exception e) { failed = Path.Combine(upd, "failed", t.Version + "-" + DateTime.UtcNow.Ticks); log?.Invoke("old failed/ kept: " + e.Message); }
            var moves = new List<KeyValuePair<string, string>>();
            foreach (var f in t.Files)
            {
                string live = Local(gameRoot, f), keep = Local(prev, f);
                moves.Add(new KeyValuePair<string, string>(live, Local(failed, f)));
                if (File.Exists(keep)) moves.Add(new KeyValuePair<string, string>(keep, live));
            }
            res.Failed.AddRange(Run(upd, moves, log));
            res.RolledBack = true;
            var state = ReadState(upd); state.Skipped.Add(t.Version); WriteState(upd, state);
            WriteAtomic(Path.Combine(upd, "notice.txt"),
                "RevaMP " + t.Version + " did not reach the main menu in " + TrialStarts + " starts, so the version before it is back. " +
                t.Version + " won't be offered again.");
            File.Delete(Path.Combine(upd, "trial.txt"));
            File.Delete(Path.Combine(upd, "ok.txt"));
        }

        // ------------------------------------------------------------------ going back to the previous version

        internal sealed class Previous { public string Name, Version, Replacement; public bool SavesChanged; public readonly List<string> Files = new List<string>(); }

        /// The kept previous version, or null. Version: what it was (empty when unknown); Replacement: the release that replaced it.
        internal static Previous ReadPrevious(string upd)
        {
            string root = Path.Combine(upd, "previous");
            if (!Directory.Exists(root)) return null;
            foreach (var d in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(d);
                if (!name.StartsWith("before-", StringComparison.Ordinal)) continue;
                var p = new Previous { Name = name, Replacement = name.Substring(7), Version = "" };
                string info = Path.Combine(d, "info.txt");
                if (File.Exists(info))
                    foreach (var line in File.ReadAllLines(info))
                    {
                        if (line.StartsWith("version ", StringComparison.Ordinal)) p.Version = line.Substring(8).Trim();
                        else if (line.StartsWith("savesChanged ", StringComparison.Ordinal)) p.SavesChanged = line.Substring(13).Trim() == "true";
                        else if (line.StartsWith("file ", StringComparison.Ordinal) && Allowed(line.Substring(5).Trim())) p.Files.Add(line.Substring(5).Trim());
                    }
                return p;
            }
            return null;
        }

        /// The plugin: go back to the previous version at the next start (on), or not after all (off).
        internal static void RequestGoBack(string gameRoot, bool on)
        {
            string f = Path.Combine(Dir(gameRoot), "goback.txt");
            if (on) WriteAtomic(f, "go back\n"); else if (File.Exists(f)) File.Delete(f);
        }

        internal static bool GoBackRequested(string gameRoot) => File.Exists(Path.Combine(Dir(gameRoot), "goback.txt"));

        /// The player asked to go back (Settings, or a withdrawn release): the kept files come back, the release that
        /// replaced them goes to failed/ and is skipped. Refused when that release changed the save format.
        static void GoBack(string gameRoot, Action<string> log, Result res)
        {
            string upd = Dir(gameRoot);
            File.Delete(Path.Combine(upd, "goback.txt"));
            var p = ReadPrevious(upd);
            if (p == null) { res.GoBackRefused = "no previous version is kept"; return; }
            if (p.SavesChanged) { res.GoBackRefused = "RevaMP " + p.Replacement + " changed the save format"; return; }
            string prev = Path.Combine(upd, "previous", p.Name), failed = Path.Combine(upd, "failed", p.Replacement);
            try { if (Directory.Exists(failed)) Directory.Delete(failed, true); }
            catch (Exception e) { failed = Path.Combine(upd, "failed", p.Replacement + "-" + DateTime.UtcNow.Ticks); log?.Invoke("old failed/ kept: " + e.Message); }
            var files = new List<string>(p.Files);
            foreach (var f in Directory.GetFiles(prev, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(prev.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                if (Allowed(rel) && !files.Contains(rel)) files.Add(rel);
            }
            var moves = new List<KeyValuePair<string, string>>();
            foreach (var f in files)
            {
                string live = Local(gameRoot, f), keep = Local(prev, f);
                moves.Add(new KeyValuePair<string, string>(live, Local(failed, f)));
                if (File.Exists(keep)) moves.Add(new KeyValuePair<string, string>(keep, live));
            }
            var bad = Run(upd, moves, log);
            res.Failed.AddRange(bad);
            res.WentBack = true; res.BackTo = p.Version; res.Version = p.Replacement;
            var state = ReadState(upd); state.Skipped.Add(p.Replacement); WriteState(upd, state);
            WriteAtomic(Path.Combine(upd, "notice.txt"), "You are back on RevaMP" + (p.Version.Length > 0 ? " " + p.Version : "'s previous version") +
                ". " + p.Replacement + " won't be offered again.");
            if (bad.Count == 0) try { Directory.Delete(prev, true); } catch (Exception e) { log?.Invoke("previous/ not removed: " + e.Message); }
            try { if (Directory.Exists(Path.Combine(upd, "staged"))) SetAside(upd, Path.Combine(upd, "staged"), log); } catch (Exception) { }
        }

        static int IsSelf(string root, string path, string self) =>
            self != null && string.Equals(Path.GetFullPath(Local(root, path)), self, StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        static void SetAside(string upd, string staged, Action<string> log)
        {
            try
            {
                string dest = Path.Combine(upd, "refused", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Directory.Move(staged, dest);
            }
            catch (Exception e) { log?.Invoke("refused staged set not moved aside: " + e.Message); }
        }
    }
}
