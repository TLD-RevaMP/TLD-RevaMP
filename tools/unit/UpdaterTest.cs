using System; using System.Collections.Generic; using System.IO; using System.Text; using TLDRevamp.Updater;
// offline test of the updater (docs/plans/AUTO-UPDATE-PLAN.md): Ed25519 verify on the RFC 8032 vectors, the signed
// manifest's rules, and the preloader's start-up pass on a stand-in game folder: the swap, a crash at every move of its
// journal, the trial and its rollback. The manifest is signed with RFC 8032 test key 1 (its secret is published in the
// RFC), by tools/updatesign.py.
static class P {
  static int fails = 0;
  static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
  static byte[] H(string hex) => Ed25519.Hex(hex);
  static readonly string[][] Vectors = {
    new[] { "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", "",
      "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b" },
    new[] { "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c", "72",
      "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00" },
    new[] { "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025", "af82",
      "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a" },
  };
  const string PluginNew = "new plugin bytes\n", PreloaderNew = "new preloader bytes\n";
  const string Manifest = "{\"format\":1,\"seq\":7,\"issued\":\"2026-12-15T12:00:00Z\",\"release\":{\"version\":\"0.69.6\",\"protocol\":64,\"savesChanged\":false," +
    "\"zip\":\"https://github.com/TLD-RevaMP/TLD-RevaMP/releases/download/v0.69.6/TLD-RevaMP-0.69.6.zip\",\"size\":1000," +
    "\"sha256\":\"0000000000000000000000000000000000000000000000000000000000000000\",\"files\":[{\"path\":\"BepInEx/plugins/TLDRevamp/TLDRevamp.dll\",\"sha256\":\"28a6fd723cb8facc1e795bba97d361c74025e2b8375d149d807f7852ae601cdc\"}," +
    "{\"path\":\"BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll\",\"sha256\":\"ed80df0ea590f05d502e60a68958f40da5359b57a37bc77de72719a1b8a9ec4e\"}],\"notes\":\"Fixes for the unit test.\"},\"withdrawn\":[]}\n";
  const string ManifestSig = "9bd852a515ba2badef1b4c095fdf4e2ee2427f404da68513eb1dd4c23f6a61abb285dbdb540e7460db62b6f6512d94d4413eca37d3a8079b26be57c04d4fd603";
  const string Plugin = "BepInEx/plugins/TLDRevamp/TLDRevamp.dll", Preloader = "BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll";
  static List<byte[]> Keys => new List<byte[]> { H(Vectors[0][0]) };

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
  static void Stage(string root, string sig = ManifestSig, string pluginBytes = PluginNew) {
    string staged = Path.Combine(Upd(root), "staged");
    Put(Path.Combine(staged, "update.json"), Manifest); Put(Path.Combine(staged, "update.json.sig"), sig);
    Put(L(Path.Combine(staged, "files"), Plugin), pluginBytes); Put(L(Path.Combine(staged, "files"), Preloader), PreloaderNew);
  }
  static bool Old(string g) => Read(L(g, Plugin)) == "old plugin" && Read(L(g, Preloader)) == "old preloader";
  static bool New(string g) => Read(L(g, Plugin)) == PluginNew && Read(L(g, Preloader)) == PreloaderNew;
  static bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } }
  static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

  static int Main() {
    // ---- Ed25519
    for (int i = 0; i < Vectors.Length; i++) {
      byte[] pk = H(Vectors[i][0]), msg = Vectors[i][1].Length == 0 ? new byte[0] : H(Vectors[i][1]), sig = H(Vectors[i][2]);
      Check("RFC 8032 vector " + (i + 1) + " verifies", Ed25519.Verify(pk, msg, sig));
      var bad = (byte[])sig.Clone(); bad[0] ^= 1;
      Check("vector " + (i + 1) + ": changed R refused", !Ed25519.Verify(pk, msg, bad));
      bad = (byte[])sig.Clone(); bad[40] ^= 1;
      Check("vector " + (i + 1) + ": changed S refused", !Ed25519.Verify(pk, msg, bad));
      var longer = new byte[msg.Length + 1]; Array.Copy(msg, longer, msg.Length);
      Check("vector " + (i + 1) + ": changed message refused", !Ed25519.Verify(pk, longer, sig));
      Check("vector " + (i + 1) + ": another key refused", !Ed25519.Verify(H(Vectors[(i + 1) % 3][0]), msg, sig));
    }
    byte[] pk1 = H(Vectors[0][0]), sig1 = H(Vectors[0][2]);
    var big = (byte[])sig1.Clone(); big[63] |= 0xf0;   // S >= the group order
    Check("S out of range refused", !Ed25519.Verify(pk1, new byte[0], big));
    Check("short signature refused", !Ed25519.Verify(pk1, new byte[0], new byte[63]));
    Check("null key refused, no throw", !Ed25519.Verify(null, new byte[0], sig1));
    Check("all-ones key refused, no throw", !Ed25519.Verify(H(new string('f', 64)), new byte[0], sig1));
    Check("hex: not hex is null", Ed25519.Hex("zz") == null && Ed25519.Hex("abc") == null && Ed25519.Hex("") == null);

    // ---- the maintainers' keys compiled in (docs/RELEASE-KEYS.md): each a valid public key, none twice
    var seenKeys = new HashSet<string>();
    foreach (var mk in UpdateKeys.Maintainers)
      Check("compiled-in key of " + mk[0] + " is a valid Ed25519 public key, listed once", mk.Length == 2 && Ed25519.ValidPublicKey(H(mk[1])) && seenKeys.Add(mk[1].ToLowerInvariant()));
    Check("valid key: RFC vector 1's public key", Ed25519.ValidPublicKey(H(Vectors[0][0])));
    Check("not a key: wrong length, not on the curve", !Ed25519.ValidPublicKey(new byte[31]) && !Ed25519.ValidPublicKey(H("0200000000000000000000000000000000000000000000000000000000000000")));

    // ---- paths
    Check("plugin and preloader dll allowed", UpdateSwap.Allowed(Plugin) && UpdateSwap.Allowed(Preloader));
    foreach (var bad in new[] { "BepInEx/plugins/Other/x.dll", "BepInEx/plugins/TLDRevamp/../../../winhttp.dll", "BepInEx/plugins/TLDRevamp/sub/x.dll",
                                "/BepInEx/plugins/TLDRevamp/x.dll", "BepInEx\\plugins\\TLDRevamp\\x.dll", "BepInEx/plugins/TLDRevamp/x.txt",
                                "BepInEx/core/BepInEx.dll", "winhttp.dll", "C:/BepInEx/plugins/TLDRevamp/x.dll", "BepInEx/plugins/TLDRevamp/.dll" })
      Check("not allowed: " + bad, !UpdateSwap.Allowed(bad));

    // ---- the manifest
    Check("the test manifest is signed by test key 1", UpdateManifest.Signed(B(Manifest), ManifestSig, Keys));
    Check("not by another key", !UpdateManifest.Signed(B(Manifest), ManifestSig, new List<byte[]> { H(Vectors[1][0]) }));
    Check("no trusted keys: nothing is signed", !UpdateManifest.Signed(B(Manifest), ManifestSig, new List<byte[]>()));
    Check("one changed byte: not signed", !UpdateManifest.Signed(B(Manifest.Replace("\"seq\":7", "\"seq\":8")), ManifestSig, Keys));
    Check("bad signature text: not signed, no throw", !UpdateManifest.Signed(B(Manifest), "not hex", Keys));
    var m = UpdateManifest.Parse(B(Manifest));
    Check("parse: version, seq, two files, notes", m.Newest.Version == "0.69.6" && m.Seq == 7 && m.Newest.Files.Count == 2 && m.Newest.Notes == "Fixes for the unit test.");
    Check("a field older builds don't know (a later second source) is ignored", !Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"withdrawn\":[]", "\"withdrawn\":[],\"sources\":[\"https://example.com/update.json\"]")))));
    Check("refused: format 2", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"format\":1", "\"format\":2")))));
    Check("refused: a version with a suffix", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("\"0.69.6\"", "\"0.69.6-dev\"")))));
    Check("refused: a zip off GitHub releases", Throws(() => UpdateManifest.Parse(B(Manifest.Replace("https://github.com/", "https://example.com/")))));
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
    var r = UpdateSwap.Startup(g, Keys, L(g, Preloader), null);
    Check("swap: applied, new files in place", r.Applied && r.Refused == null && r.Failed.Count == 0 && New(g));
    string prev = Path.Combine(Upd(g), "previous", "before-0.69.6");
    Check("swap: old files kept in previous/", Read(L(prev, Plugin)) == "old plugin" && Read(L(prev, Preloader)) == "old preloader");
    Check("swap: staged and journal gone", !Directory.Exists(Path.Combine(Upd(g), "staged")) && !File.Exists(Path.Combine(Upd(g), "journal.txt")));
    var t = UpdateSwap.ReadTrial(Upd(g));
    Check("swap: on trial, start 1, both files listed", t != null && t.Version == "0.69.6" && t.Attempts == 1 && t.Files.Count == 2);
    UpdateSwap.MarkOk(g, "0.69.5");
    Check("ok mark from another version is ignored", !File.Exists(Path.Combine(Upd(g), "ok.txt")));
    UpdateSwap.MarkOk(g, "0.69.6");
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("next start after the main menu: trial passed and over", r.TrialPassed && UpdateSwap.ReadTrial(Upd(g)) == null && New(g));
    Check("previous version still kept after the trial", Read(L(prev, Plugin)) == "old plugin");
    Directory.Delete(g, true);

    // ---- a version that never reaches the main menu: rollback after two starts
    g = Game(); Stage(g);
    UpdateSwap.Startup(g, Keys, null, null);                     // start 1: swapped, trial 1
    r = UpdateSwap.Startup(g, Keys, null, null);                 // start 2: no ok, trial 2
    Check("no ok: second trial start counted, still new", r.TrialAttempt == 2 && !r.RolledBack && New(g));
    r = UpdateSwap.Startup(g, Keys, null, null);                 // start 3: rollback
    Check("two failed starts: rolled back, old files back", r.RolledBack && Old(g) && r.Failed.Count == 0);
    Check("rollback: the failed files kept in failed/", Read(L(Path.Combine(Upd(g), "failed", "0.69.6"), Plugin)) == PluginNew);
    Check("rollback: version skipped, notice written, trial gone",
          UpdateSwap.ReadState(Upd(g)).Skipped.Contains("0.69.6") && File.Exists(Path.Combine(Upd(g), "notice.txt")) && UpdateSwap.ReadTrial(Upd(g)) == null);
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("the start after: nothing to do", !r.RolledBack && !r.Applied && r.TrialVersion == null && Old(g));
    Directory.Delete(g, true);

    // ---- going back to the previous version (Settings, or a withdrawn release)
    g = Game(); Stage(g); Put(Path.Combine(Upd(g), "staged", "from.txt"), "0.69.5");
    UpdateSwap.Startup(g, Keys, null, null);                      // 0.69.6 in place, on trial
    var kept = UpdateSwap.ReadPrevious(Upd(g));
    Check("previous: knows it was 0.69.5, replaced by 0.69.6, and the release's files", kept != null && kept.Version == "0.69.5" && kept.Replacement == "0.69.6" && kept.Files.Count == 2 && !kept.SavesChanged);
    UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, Keys, null, null);                  // still on trial: going back waits
    Check("go back waits while the new version is on trial", !r.WentBack && r.TrialAttempt == 2 && UpdateSwap.GoBackRequested(g) && New(g));
    UpdateSwap.MarkOk(g, "0.69.6"); UpdateSwap.Startup(g, Keys, null, null);   // the trial passes; the waiting go back runs in that same start
    Check("after the trial: went back to 0.69.5, old files in place", Old(g) && !UpdateSwap.GoBackRequested(g));
    Check("went back: 0.69.6 skipped, notice names 0.69.5, previous gone", UpdateSwap.ReadState(Upd(g)).Skipped.Contains("0.69.6") &&
          (Read(Path.Combine(Upd(g), "notice.txt")) ?? "").Contains("0.69.5") && UpdateSwap.ReadPrevious(Upd(g)) == null);
    Check("went back: the left version kept in failed/", Read(L(Path.Combine(Upd(g), "failed", "0.69.6"), Plugin)) == PluginNew);
    Directory.Delete(g, true);
    g = Game(); Stage(g);
    UpdateSwap.Startup(g, Keys, null, null); UpdateSwap.MarkOk(g, "0.69.6"); UpdateSwap.Startup(g, Keys, null, null);
    string info = Path.Combine(Upd(g), "previous", "before-0.69.6", "info.txt");
    File.WriteAllText(info, File.ReadAllText(info).Replace("savesChanged false", "savesChanged true"));
    UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("go back refused after a release that changed the save format", !r.WentBack && r.GoBackRefused != null && r.GoBackRefused.Contains("save format") && New(g) && !UpdateSwap.GoBackRequested(g));
    Directory.Delete(g, true);
    g = Game(); UpdateSwap.RequestGoBack(g, true);
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("go back with nothing kept: refused, nothing changed", !r.WentBack && r.GoBackRefused != null && Old(g));
    Directory.Delete(g, true);

    // ---- refusals
    g = Game(); Stage(g, sig: Vectors[1][2]);
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("wrong signature: refused, nothing changed, set aside", r.Refused != null && !r.Applied && Old(g) &&
          !Directory.Exists(Path.Combine(Upd(g), "staged")) && Directory.GetDirectories(Path.Combine(Upd(g), "refused")).Length == 1);
    Check("refused: no trial", UpdateSwap.ReadTrial(Upd(g)) == null);
    Directory.Delete(g, true);
    g = Game(); Stage(g);
    r = UpdateSwap.Startup(g, new List<byte[]>(), null, null);
    Check("no trusted key compiled in: refused", r.Refused != null && Old(g));
    Directory.Delete(g, true);
    g = Game(); Stage(g, pluginBytes: "changed after signing\n");
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("file changed after signing: refused by its hash", r.Refused != null && r.Refused.Contains("hash") && Old(g));
    Directory.Delete(g, true);
    g = Game();
    r = UpdateSwap.Startup(g, Keys, null, null);
    Check("nothing staged: nothing done", !r.Applied && r.Refused == null && r.TrialVersion == null && Old(g));
    Directory.Delete(g, true);
    r = UpdateSwap.Startup(Path.Combine(Path.GetTempPath(), "tld-updater-none-" + Guid.NewGuid().ToString("N")), Keys, null, null);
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
    UpdateSwap.Startup(g, Keys, null, null);
    string j = Path.Combine(Upd(g), "journal.txt"), pv2 = Path.Combine(Upd(g), "previous", "before-0.69.6"), st2 = Path.Combine(Upd(g), "staged", "files");
    File.WriteAllText(j, L(g, Plugin) + "|" + L(pv2, Plugin) + "\n" + L(st2, Plugin) + "|" + L(g, Plugin) + "\n");
    UpdateSwap.Replay(Upd(g), null);
    Check("a journal whose moves were all made: replay leaves the new files in place", New(g) && Read(L(pv2, Plugin)) == "old plugin");
    Directory.Delete(g, true);

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }
}
