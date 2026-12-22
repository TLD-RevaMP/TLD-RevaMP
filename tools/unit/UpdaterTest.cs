using System; using System.Collections.Generic; using System.IO; using System.Text; using TLDRevamp.Updater;
// offline test of the updater (docs/plans/AUTO-UPDATE-PLAN.md): the manifest's rules, and the preloader's start-up pass on a
// stand-in game folder: the swap, a crash at every move of its journal, the trial and its rollback.
static class P {
  static int fails = 0;
  static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
  const string PluginNew = "new plugin bytes\n", PreloaderNew = "new preloader bytes\n";
  const string Manifest = "{\"format\":1,\"seq\":7,\"issued\":\"2026-12-15T12:00:00Z\",\"release\":{\"version\":\"0.69.6\",\"protocol\":64,\"savesChanged\":false," +
    "\"zip\":\"https://github.com/TLD-RevaMP/TLD-RevaMP/releases/download/v0.69.6/TLD-RevaMP-0.69.6.zip\",\"size\":1000," +
    "\"sha256\":\"0000000000000000000000000000000000000000000000000000000000000000\",\"files\":[{\"path\":\"BepInEx/plugins/TLDRevamp/TLDRevamp.dll\",\"sha256\":\"28a6fd723cb8facc1e795bba97d361c74025e2b8375d149d807f7852ae601cdc\"}," +
    "{\"path\":\"BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll\",\"sha256\":\"ed80df0ea590f05d502e60a68958f40da5359b57a37bc77de72719a1b8a9ec4e\"}],\"notes\":\"Fixes for the unit test.\"},\"withdrawn\":[]}\n";
  const string Plugin = "BepInEx/plugins/TLDRevamp/TLDRevamp.dll", Preloader = "BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll";

  static string L(string root, string rel) => UpdateSwap.Local(root, rel);
  static string Read(string f) => File.Exists(f) ? File.ReadAllText(f) : null;
  static void Put(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text); }
  static string Upd(string root) => UpdateSwap.Dir(root);
  static string Game() {
    string root = Path.Combine(Path.GetTempPath(), "tld-updater-test-" + Guid.NewGuid().ToString("N"));
    Put(L(root, Plugin), "old plugin"); Put(L(root, Preloader), "old preloader");
    Directory.CreateDirectory(Upd(root));
    return root;
  }
  static void Stage(string root, string pluginBytes = PluginNew) {
    string staged = Path.Combine(Upd(root), "staged");
    Put(Path.Combine(staged, "update.json"), Manifest);
    Put(L(Path.Combine(staged, "files"), Plugin), pluginBytes); Put(L(Path.Combine(staged, "files"), Preloader), PreloaderNew);
  }
  static bool Old(string g) => Read(L(g, Plugin)) == "old plugin" && Read(L(g, Preloader)) == "old preloader";
  static bool New(string g) => Read(L(g, Plugin)) == PluginNew && Read(L(g, Preloader)) == PreloaderNew;
  static bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } }
  static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

  static int Main() {
    // ---- paths
    Check("plugin and preloader dll allowed", UpdateSwap.Allowed(Plugin) && UpdateSwap.Allowed(Preloader));
    foreach (var bad in new[] { "BepInEx/plugins/Other/x.dll", "BepInEx/plugins/TLDRevamp/../../../winhttp.dll", "BepInEx/plugins/TLDRevamp/sub/x.dll",
                                "/BepInEx/plugins/TLDRevamp/x.dll", "BepInEx\\plugins\\TLDRevamp\\x.dll", "BepInEx/plugins/TLDRevamp/x.txt",
                                "BepInEx/core/BepInEx.dll", "winhttp.dll", "C:/BepInEx/plugins/TLDRevamp/x.dll", "BepInEx/plugins/TLDRevamp/.dll" })
      Check("not allowed: " + bad, !UpdateSwap.Allowed(bad));

    // ---- the manifest
    var m = UpdateManifest.Parse(B(Manifest));
    Check("parse: version, seq, two files, notes", m.Newest.Version == "0.69.6" && m.Seq == 7 && m.Newest.Files.Count == 2 && m.Newest.Notes == "Fixes for the unit test.");
    Check("a field older builds don't know (a later second source) is ignored", !Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"withdrawn\":[]", "\"withdrawn\":[],\"sources\":[\"https://example.com/update.json\"]")))));
    Check("refused: format 2", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"format\":1", "\"format\":2")))));
    Check("refused: a version with a suffix", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"0.69.6\"", "\"0.69.6-dev\"")))));
    Check("refused: a zip off GitHub releases", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("https://github.com/", "https://example.com/")))));
    Check("refused: a release zip of another repository", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("github.com/TLD-RevaMP/TLD-RevaMP/", "github.com/someone/TLD-RevaMP/")))) &&
          Throws(() => UpdateManifest.Parse(B(Manifest.Replace("github.com/TLD-RevaMP/TLD-RevaMP/", "github.com/TLD-RevaMP/TLD-Mods/")))) &&
          Throws(() => UpdateManifest.Parse(B(Manifest.Replace("github.com/TLD-RevaMP/TLD-RevaMP/", "github.com.example.com/TLD-RevaMP/TLD-RevaMP/")))));
    Check("refused: a file zip outside tests", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("https://github.com/TLD-RevaMP/TLD-RevaMP/releases/download/v0.69.6/TLD-RevaMP-0.69.6.zip", "file:///tmp/x.zip")))));
    Check("allowed: a file zip in a test manifest", !Throws(() => UpdateManifest.Parse(B(Manifest.Replace("https://github.com/TLD-RevaMP/TLD-RevaMP/releases/download/v0.69.6/TLD-RevaMP-0.69.6.zip", "file:///tmp/x.zip")), allowFileZip: true)));
    Check("refused: a file outside RevaMP's folders", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("BepInEx/plugins/TLDRevamp/TLDRevamp.dll", "BepInEx/core/BepInEx.dll")))));
    Check("refused: the same file twice", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll", "BepInEx/plugins/TLDRevamp/TLDRevamp.dll")))));
    Check("refused: a bad hash", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("28a6fd72", "zza6fd72")))));
    Check("refused: seq 0", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"seq\":7", "\"seq\":0")))));
    Check("newer: 0.69.6 > 0.69.5", UpdateManifest.Newer("0.69.6", "0.69.5"));
    Check("newer: 0.70.0 > 0.69.9", UpdateManifest.Newer("0.70.0", "0.69.9"));
    Check("not newer: same numbers as a dev build", !UpdateManifest.Newer("0.69.5", "0.69.5-dev.abc1234"));
    Check("not newer: older", !UpdateManifest.Newer("0.69.4", "0.69.5"));
    Check("not newer: unreadable", !UpdateManifest.Newer("x", "0.69.5") && !UpdateManifest.Newer("0.69.6", "?"));

    // ---- start-up pass: the swap and a passed trial
    string g = Game(); Stage(g);
    var r = UpdateSwap.Startup(g, L(g, Preloader), null);
    Check("swap: applied, new files in place", r.Applied && r.Refused == null && r.Failed.Count == 0 && New(g));
    string prev = Path.Combine(Upd(g), "previous", "before-0.69.6");
    Check("swap: old files kept in previous/", Read(L(prev, Plugin)) == "old plugin" && Read(L(prev, Preloader)) == "old preloader");
    Check("swap: staged and journal gone", !Directory.Exists(Path.Combine(Upd(g), "staged")) && !File.Exists(Path.Combine(Upd(g), "journal.txt")));
    var t = UpdateSwap.ReadTrial(Upd(g));
    Check("swap: on trial, start 1, both files listed", t != null && t.Version == "0.69.6" && t.Attempts == 1 && t.Files.Count == 2);
    UpdateSwap.MarkOk(g, "0.69.5");
    Check("ok mark from another version is ignored", !File.Exists(Path.Combine(Upd(g), "ok.txt")));
    UpdateSwap.MarkOk(g, "0.69.6");
    r = UpdateSwap.Startup(g, null, null);
    Check("next start after the main menu: trial passed and over", r.TrialPassed && UpdateSwap.ReadTrial(Upd(g)) == null && New(g));
    Check("previous version still kept after the trial", Read(L(prev, Plugin)) == "old plugin");
    Directory.Delete(g, true);

    // ---- a version that never reaches the main menu: rollback after two starts
    g = Game(); Stage(g);
    UpdateSwap.Startup(g, null, null);                     // start 1: swapped, trial 1
    r = UpdateSwap.Startup(g, null, null);                 // start 2: no ok, trial 2
    Check("no ok: second trial start counted, still new", r.TrialAttempt == 2 && !r.RolledBack && New(g));
    r = UpdateSwap.Startup(g, null, null);                 // start 3: rollback
    Check("two failed starts: rolled back, old files back", r.RolledBack && Old(g) && r.Failed.Count == 0);
    Check("rollback: the failed files kept in failed/", Read(L(Path.Combine(Upd(g), "failed", "0.69.6"), Plugin)) == PluginNew);
    Check("rollback: version skipped, notice written, trial gone",
          UpdateSwap.ReadState(Upd(g)).Skipped.Contains("0.69.6") && File.Exists(Path.Combine(Upd(g), "notice.txt")) && UpdateSwap.ReadTrial(Upd(g)) == null);
    r = UpdateSwap.Startup(g, null, null);
    Check("the start after: nothing to do", !r.RolledBack && !r.Applied && r.TrialVersion == null && Old(g));
    Directory.Delete(g, true);

    // ---- going back to the previous version (Settings, or a withdrawn release)
    g = Game(); Stage(g); Put(Path.Combine(Upd(g), "staged", "from.txt"), "0.69.5");
    UpdateSwap.Startup(g, null, null);                      // 0.69.6 in place, on trial
    var kept = UpdateSwap.ReadPrevious(Upd(g));
    Check("previous: knows it was 0.69.5, replaced by 0.69.6, and the release's files", kept != null && kept.Version == "0.69.5" && kept.Replacement == "0.69.6" && kept.Files.Count == 2 && !kept.SavesChanged);
    UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, null, null);                  // still on trial: going back waits
    Check("go back waits while the new version is on trial", !r.WentBack && r.TrialAttempt == 2 && UpdateSwap.GoBackRequested(g) && New(g));
    UpdateSwap.MarkOk(g, "0.69.6"); UpdateSwap.Startup(g, null, null);   // the trial passes; the waiting go back runs in that same start
    Check("after the trial: went back to 0.69.5, old files in place", Old(g) && !UpdateSwap.GoBackRequested(g));
    Check("went back: 0.69.6 skipped, notice names 0.69.5, previous gone", UpdateSwap.ReadState(Upd(g)).Skipped.Contains("0.69.6") &&
          (Read(Path.Combine(Upd(g), "notice.txt")) ?? "").Contains("0.69.5") && UpdateSwap.ReadPrevious(Upd(g)) == null);
    Check("went back: the left version kept in failed/", Read(L(Path.Combine(Upd(g), "failed", "0.69.6"), Plugin)) == PluginNew);
    Directory.Delete(g, true);
    g = Game(); Stage(g);
    UpdateSwap.Startup(g, null, null); UpdateSwap.MarkOk(g, "0.69.6"); UpdateSwap.Startup(g, null, null);
    string info = Path.Combine(Upd(g), "previous", "before-0.69.6", "info.txt");
    File.WriteAllText(info, File.ReadAllText(info).Replace("savesChanged false", "savesChanged true"));
    UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, null, null);
    Check("go back refused after a release that changed the save format", !r.WentBack && r.GoBackRefused != null && r.GoBackRefused.Contains("save format") && New(g) && !UpdateSwap.GoBackRequested(g));
    Directory.Delete(g, true);
    g = Game(); UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, null, null);
    Check("go back with nothing kept: refused, nothing changed", !r.WentBack && r.GoBackRefused != null && Old(g));
    Directory.Delete(g, true);

    // ---- refusals
    g = Game(); Stage(g, pluginBytes: "changed after the release\n");
    r = UpdateSwap.Startup(g, null, null);
    Check("a staged file that isn't the release's: refused by its hash, nothing changed, set aside", r.Refused != null && r.Refused.Contains("hash") && !r.Applied && Old(g) &&
          !Directory.Exists(Path.Combine(Upd(g), "staged")) && Directory.GetDirectories(Path.Combine(Upd(g), "refused")).Length == 1);
    Check("refused: no trial", UpdateSwap.ReadTrial(Upd(g)) == null);
    Directory.Delete(g, true);
    g = Game();
    r = UpdateSwap.Startup(g, null, null);
    Check("nothing staged: nothing done", !r.Applied && r.Refused == null && r.TrialVersion == null && Old(g));
    Directory.Delete(g, true);
    r = UpdateSwap.Startup(Path.Combine(Path.GetTempPath(), "tld-updater-none-" + Guid.NewGuid().ToString("N")), null, null);
    Check("no update folder at all: nothing done, no throw", !r.Applied && r.Failed.Count == 0);

    // ---- a crash at every move of the swap's journal, then the next start finishes it
    for (int k = 0; k <= 4; k++) {
      g = Game();
      string upd = Upd(g), staged = Path.Combine(upd, "staged", "files"), pv = Path.Combine(upd, "previous", "before-0.69.6");
      Put(L(staged, Plugin), PluginNew); Put(L(staged, Preloader), PreloaderNew);
      var moves = new List<KeyValuePair<string, string>> {
        new KeyValuePair<string, string>(L(g, Plugin), L(pv, Plugin)), new KeyValuePair<string, string>(L(staged, Plugin), L(g, Plugin)),
        new KeyValuePair<string, string>(L(g, Preloader), L(pv, Preloader)), new KeyValuePair<string, string>(L(staged, Preloader), L(g, Preloader)) };
      UpdateSwap.Run(upd, moves, null, stopAfter: k);
      Check("crash after " + k + " of 4 moves: journal left for the next start", k == 4 ? !File.Exists(Path.Combine(upd, "journal.txt")) : File.Exists(Path.Combine(upd, "journal.txt")));
      UpdateSwap.Replay(upd, null);
      Check("crash after " + k + " of 4 moves: replay ends with the new files and the old ones kept",
            New(g) && Read(L(pv, Plugin)) == "old plugin" && Read(L(pv, Preloader)) == "old preloader" && !File.Exists(Path.Combine(upd, "journal.txt")));
      Directory.Delete(g, true);
    }
    // the journal still there after every move was made (a crash right before it was deleted): replay changes nothing
    g = Game(); Stage(g);
    UpdateSwap.Startup(g, null, null);
    string j = Path.Combine(Upd(g), "journal.txt"), pv2 = Path.Combine(Upd(g), "previous", "before-0.69.6"), st2 = Path.Combine(Upd(g), "staged", "files");
    File.WriteAllText(j, L(g, Plugin) + "|" + L(pv2, Plugin) + "\n" + L(st2, Plugin) + "|" + L(g, Plugin) + "\n");
    UpdateSwap.Replay(Upd(g), null);
    Check("a journal whose moves were all made: replay leaves the new files in place", New(g) && Read(L(pv2, Plugin)) == "old plugin");
    Directory.Delete(g, true);

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }
}
