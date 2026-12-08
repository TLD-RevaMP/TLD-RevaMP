using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using TLDRevamp.Net;

/// Unverified versions (ModUnverified): which GitHub releases count as a mod's newer versions, and what a downloaded one
/// must look like. Synthetic data shaped like GitHub's releases JSON; no network.
static class ModUnverifiedTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static void Refused(string name, Action action)
    {
        try { action(); Check(name, false); }
        catch (InvalidDataException) { Check(name, true); }
    }
    static string Asset(string repo, string tag, string file, long size = 9000) =>
        $"{{\"name\":\"{file}\",\"size\":{size},\"browser_download_url\":\"https://github.com/{repo}/releases/download/{tag}/{file}\"}}";
    static string Rel(string tag, bool draft, bool pre, params string[] assets) =>
        $"{{\"tag_name\":\"{tag}\",\"draft\":{(draft ? "true" : "false")},\"prerelease\":{(pre ? "true" : "false")},\"published_at\":\"2026-12-08T09:25:41Z\",\"assets\":[{string.Join(",", assets)}]}}";
    static byte[] Json(params string[] releases) => Encoding.UTF8.GetBytes("[" + string.Join(",", releases) + "]");
    static ModCatalog.Mod Mod(string repo, string tag, string file, string version) => new ModCatalog.Mod
    {
        Id = "test.mod", Name = "Test",
        Versions = new List<ModCatalog.Release> { new ModCatalog.Release { Version = version, Url = $"https://github.com/{repo}/releases/download/{tag}/{file}",
            File = "BepInEx/plugins/Test/Test.dll", Size = 100, Hash = new string('a', 64) } }
    };
    static byte[] Zip(params (string name, byte[] bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var e in entries) { using var s = zip.CreateEntry(e.name).Open(); s.Write(e.bytes); }
        return stream.ToArray();
    }

    static int Main()
    {
        // a mod in its own repository: tags v<version>, assets <Name>-<version>.zip
        var own = Mod("kei/More", "v0.1.0", "More-0.1.0.zip", "0.1.0");
        var c = ModUnverified.Candidates(own, Json(
            Rel("v0.3.0", false, true, Asset("kei/More", "v0.3.0", "More-0.3.0.zip")),
            Rel("v0.2.0", false, false, Asset("kei/More", "v0.2.0", "More-0.2.0.zip"), Asset("kei/More", "v0.2.0", "source.tar.gz")),
            Rel("v0.2.5", true, false, Asset("kei/More", "v0.2.5", "More-0.2.5.zip")),
            Rel("v0.1.0", false, false, Asset("kei/More", "v0.1.0", "More-0.1.0.zip"))), 16 << 20);
        Check("own repository: the newer releases, newest first", c.Select(x => x.Release.Version).SequenceEqual(new[] { "0.3.0", "0.2.0" }));
        Check("a draft is never offered", c.All(x => x.Release.Version != "0.2.5"));
        Check("the catalog's own version is not offered again", c.All(x => x.Release.Version != "0.1.0"));
        Check("a pre-release says so", c[0].Prerelease && !c[1].Prerelease);
        Check("an unverified release is marked, has no hash, keeps the catalog's DLL path",
            c.All(x => x.Release.Unverified && x.Release.Hash == null && x.Release.File == "BepInEx/plugins/Test/Test.dll"));
        Check("only the zip named like the mod's, not the source archive", c[1].Release.Url.EndsWith("/More-0.2.0.zip"));

        // a shared repository (TLD-Mods): only this mod's tags
        var shared = Mod("org/TLD-Mods", "headunit-v0.4.0", "HeadUnit-0.4.0.zip", "0.4.0");
        c = ModUnverified.Candidates(shared, Json(
            Rel("headunit-v0.5.0", false, false, Asset("org/TLD-Mods", "headunit-v0.5.0", "HeadUnit-0.5.0.zip")),
            Rel("cartrailer-v0.5.0", false, false, Asset("org/TLD-Mods", "cartrailer-v0.5.0", "CarTrailer-0.5.0.zip")),
            Rel("headunit-v0.6.0", false, false, Asset("org/TLD-Mods", "headunit-v0.6.0", "CarTrailer-0.6.0.zip"))), 16 << 20);
        Check("shared repository: another mod's release is never offered as this one", c.Count == 1 && c[0].Release.Version == "0.5.0");

        // what is refused
        c = ModUnverified.Candidates(own, Json(
            Rel("v0.4.0", false, false, Asset("stranger/More", "v0.4.0", "More-0.4.0.zip")),
            Rel("v0.5.0", false, false, Asset("kei/More", "v0.5.0", "More-0.5.0.zip", 0)),
            Rel("v0.6.0", false, false, Asset("kei/More", "v0.6.0", "More-0.6.0.zip", 64 << 20)),
            Rel("v../0.7", false, false, Asset("kei/More", "v../0.7", "More-../0.7.zip")),
            Rel("vfoo", false, false, Asset("kei/More", "vfoo", "More-foo.zip"))), 16 << 20);
        Check("refused: another repository, no size, too big, a path in the version, no version", c.Count == 0);
        Check("no candidates from broken JSON", ModUnverified.Candidates(own, Encoding.UTF8.GetBytes("{not json"), 16 << 20).Count == 0);
        Check("no candidates when the catalog's names don't carry the version",
            ModUnverified.Candidates(Mod("kei/More", "latest", "More.zip", "0.1.0"), Json(Rel("v0.2.0", false, false, Asset("kei/More", "v0.2.0", "More-0.2.0.zip"))), 16 << 20).Count == 0);

        // the download
        var dll = Encoding.UTF8.GetBytes("synthetic mod bytes");
        ModCatalog.Release R(byte[] data, string file = "BepInEx/plugins/Test/Test.dll") => new ModCatalog.Release
            { Version = "0.2.0", Url = "https://github.com/kei/More/releases/download/v0.2.0/More-0.2.0.zip", Size = data.Length, File = file, Unverified = true };
        var good = Zip(("BepInEx/plugins/Test/Test.dll", dll), ("BepInEx/plugins/Test/README.md", Encoding.UTF8.GetBytes("readme")));
        Check("the mod's DLL comes out of its zip", ModUnverified.Extract(R(good), good, 1 << 20).SequenceEqual(dll));
        var moved = Zip(("Test.dll", dll));
        Check("no catalog path: the zip's only DLL", ModUnverified.Extract(R(moved, null), moved, 1 << 20).SequenceEqual(dll));
        Refused("refused: the DLL somewhere else than the catalog's path", () => ModUnverified.Extract(R(moved), moved, 1 << 20));
        var two = Zip(("BepInEx/plugins/Test/Test.dll", dll), ("BepInEx/plugins/Other/Other.dll", dll));
        Refused("refused: a second DLL in the zip", () => ModUnverified.Extract(R(two), two, 1 << 20));
        var unsafeZip = Zip(("../Test.dll", dll));
        Refused("refused: an unsafe path in the zip", () => ModUnverified.Extract(R(unsafeZip, null), unsafeZip, 1 << 20));
        Refused("refused: a size other than GitHub's", () => ModUnverified.Extract(R(good), good.Concat(new byte[1]).ToArray(), 1 << 20));
        Refused("refused: bigger than the limit", () => ModUnverified.Extract(R(good), good, 16));
        var catalogRelease = R(good); catalogRelease.Unverified = false;
        Refused("refused: a catalog release never goes this way (it must match its hash)", () => ModUnverified.Extract(catalogRelease, good, 1 << 20));
        var notGithub = R(good); notGithub.Url = "https://example.com/More-0.2.0.zip";
        Refused("refused: not a GitHub release asset", () => ModUnverified.Extract(notGithub, good, 1 << 20));

        Console.WriteLine(fails == 0 ? "ModUnverifiedTest: all passed" : $"ModUnverifiedTest: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
