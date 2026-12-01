using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text.RegularExpressions;
// docs/FIXES.md and src/TLDRevamp/Fixes/ match: every fix file is listed once, under the section of the folder it is in,
// every listed file exists, nothing but GamePatch.cs sits at the top of Fixes/, and every fix keeps the namespace
// TLDRevamp.Fixes (bridge paths and Switches.cs don't depend on the folder). Run from the checkout root (or pass it).
static class P {
  static int fails = 0;
  static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
  static string Few(IEnumerable<string> items) => string.Join(", ", items.Take(10));
  static int Main(string[] args) {
    string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
    string fixes = Path.Combine(root, "src", "TLDRevamp", "Fixes");
    string doc = File.ReadAllText(Path.Combine(root, "docs", "FIXES.md")).Replace("\r\n", "\n");

    var top = Directory.GetFiles(fixes, "*.cs").Select(Path.GetFileName).ToList();
    Check("only GamePatch.cs at the top of Fixes/" + (top.Count != 1 ? ": " + Few(top) : ""), top.SequenceEqual(new[] { "GamePatch.cs" }));

    var onDisk = Directory.GetDirectories(fixes)
      .Where(d => Path.GetFileName(d) != "bin" && Path.GetFileName(d) != "obj")
      .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(fixes, f).Replace('\\', '/')))
      .OrderBy(x => x, StringComparer.Ordinal).ToList();
    Check("the folders have fixes", onDisk.Count > 90);
    var nested = onDisk.Where(f => f.Count(c => c == '/') != 1).ToList();
    Check("fixes are one folder deep" + (nested.Count > 0 ? ": " + Few(nested) : ""), nested.Count == 0);

    // Each "## <Folder>" section's links: (../src/TLDRevamp/Fixes/<Folder>/<File>.cs)
    var listed = new List<string>(); var misplaced = new List<string>();
    var sections = Regex.Matches(doc, @"(?m)^## (\w+)\n(.*?)(?=^## |\z)", RegexOptions.Singleline);
    foreach (Match s in sections) {
      string folder = s.Groups[1].Value;
      foreach (Match l in Regex.Matches(s.Groups[2].Value, @"\(\.\./src/TLDRevamp/Fixes/([^)]+\.cs)\)")) {
        string rel = l.Groups[1].Value;
        listed.Add(rel);
        if (!rel.StartsWith(folder + "/", StringComparison.Ordinal)) misplaced.Add(rel + " under ## " + folder);
      }
    }
    var folders = onDisk.Select(f => f.Substring(0, f.IndexOf('/'))).Distinct().ToList();
    var noSection = folders.Where(f => !sections.Cast<Match>().Any(s => s.Groups[1].Value == f)).ToList();
    Check("every folder has a section" + (noSection.Count > 0 ? ": " + Few(noSection) : ""), noSection.Count == 0);
    Check("each file listed under its own folder's section" + (misplaced.Count > 0 ? ": " + Few(misplaced) : ""), misplaced.Count == 0);
    var twice = listed.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    Check("each file listed once" + (twice.Count > 0 ? ": " + Few(twice) : ""), twice.Count == 0);
    var unlisted = onDisk.Except(listed).ToList();
    Check("every fix file is listed" + (unlisted.Count > 0 ? ": " + Few(unlisted) : ""), unlisted.Count == 0);
    var gone = listed.Except(onDisk).ToList();
    Check("every listed file exists" + (gone.Count > 0 ? ": " + Few(gone) : ""), gone.Count == 0);

    var otherNs = onDisk.Concat(top).Where(f => {
      string code = File.ReadAllText(Path.Combine(fixes, f));
      var ns = Regex.Matches(code, @"(?m)^\s*namespace\s+([\w.]+)").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
      return ns.Count == 0 || ns.Any(n => n != "TLDRevamp.Fixes");
    }).ToList();
    Check("every fix is in namespace TLDRevamp.Fixes" + (otherNs.Count > 0 ? ": " + Few(otherNs) : ""), otherNs.Count == 0);

    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }
}
