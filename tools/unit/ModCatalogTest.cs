using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using TLDRevamp.Net;

static class ModCatalogTest
{
    static int fails;
    static readonly byte[] Dll = Encoding.UTF8.GetBytes("Synthetic mod bytes, never executable");
    static readonly Func<string, bool> ValidId = id => id == "test.mod";
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static void Refused(string name, Action action)
    {
        try { action(); Check(name, false); }
        catch (InvalidDataException) { Check(name, true); }
    }
    static ModCatalog.Mod Mod() => new ModCatalog.Mod { Id = "test.mod", Name = "Test", Versions = new List<ModCatalog.Release>() };
    static ModCatalog.Release Release(byte[] data, string file = null) => new ModCatalog.Release {
        Version = "1.0.0", Url = "https://github.com/owner/repo/releases/download/v1/mod.dll", File = file,
        Size = data.Length, Hash = ModCatalog.Sha256(Dll)
    };
    static byte[] Zip(params (string name, byte[] bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var e in entries) { using var s = zip.CreateEntry(e.name).Open(); s.Write(e.bytes); }
        return stream.ToArray();
    }
    static byte[] Verify(byte[] data, string file = null, int limit = 1024 * 1024) =>
        ModCatalog.Verify(Mod(), Release(data, file), data, limit, ValidId);

    /// The catalog's pictures (docs/plans/MOD-MENU-IMAGES.md): icon hash, screenshots, relative addresses, the mirror.
    static void Pictures()
    {
        string h1 = new string('a', 64), h2 = new string('b', 64), h3 = new string('c', 64);
        const string rel = "{\"version\":\"1\",\"url\":\"https://github.com/o/r/releases/download/v/m.dll\"}";
        string Entry(string id, string extra) => "{\"id\":\"" + id + "\"," + extra + ",\"versions\":[" + rel + "]}";
        string Shot(string url, string hash, long size) => "{\"url\":\"" + url + "\",\"sha256\":\"" + hash + "\",\"size\":" + size + "}";
        string json = "{\"format\":1,\"imageMirror\":\"https://tldrevamp.com/mod-images/\",\"mods\":[" +
            Entry("hashed", "\"icon\":\"https://raw.githubusercontent.com/o/i/main/hashed/icon.png\",\"iconSha256\":\"" + h1.ToUpperInvariant() + "\",\"iconSize\":1000") + "," +
            Entry("badhash", "\"icon\":\"https://example.com/i.png\",\"iconSha256\":\"xyz\",\"iconSize\":1000") + "," +
            Entry("toobig", "\"icon\":\"https://example.com/i.png\",\"iconSha256\":\"" + h1 + "\",\"iconSize\":" + (ModCatalog.MaxIconBytes + 1)) + "," +
            Entry("relative", "\"icon\":\"pics/relative/icon.png\",\"screenshots\":[{\"url\":\"pics/relative/1.jpg\",\"sha256\":\"" + h1 + "\",\"size\":5000,\"caption\":\"  At   the\\n gas station  \"}]") + "," +
            Entry("shots", "\"screenshots\":[" +
                Shot("https://example.com/1.jpg", h1, 10) + "," +
                "{\"url\":\"https://example.com/nohash.jpg\",\"size\":10}," +
                "{\"url\":\"https://example.com/nosize.jpg\",\"sha256\":\"" + h2 + "\"}," +
                Shot("https://example.com/big.jpg", h2, ModCatalog.MaxScreenshotBytes + 1) + "," +
                Shot("https://example.com/q.jpg?user=42", h2, 10) + "," +
                Shot("https://example.com/f.jpg#x", h2, 10) + "," +
                Shot("http://example.com/plain.jpg", h2, 10) + "," +
                Shot("https://user:pw\u0040example.com/u.jpg", h2, 10) + "," +
                Shot("https://example.com:8443/p.jpg", h2, 10) + "," +
                Shot("../up.jpg", h2, 10) + "," +
                Shot("https://example.com/again.jpg", h1, 10) + "," +
                "null," +
                "{\"url\":\"https://example.com/2.jpg\",\"sha256\":\"" + h2 + "\",\"size\":10,\"caption\":\"" + new string('x', 200) + "\"}," +
                Shot("https://example.com/3.jpg", h3, 10) + "," +
                Shot("https://example.com/4.jpg", new string('d', 64), 10) + "," +
                Shot("https://example.com/5.jpg", new string('e', 64), 10) + "," +
                Shot("https://example.com/6.jpg", new string('f', 64), 10) + "," +
                Shot("https://example.com/7.jpg", new string('0', 64), 10) + "]") + "," +
            Entry("none", "\"description\":\"no pictures\"") + "]}";
        var https = ModCatalog.Parse(Encoding.UTF8.GetBytes(json), "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/mods.json");
        ModCatalog.Mod M(ModCatalog.Catalog c, string id) => c.Mods.Find(x => x.Id == id);
        var hashed = M(https, "hashed");
        Check("an icon with a good hash and size keeps them (hash lower-cased)", hashed.IconHash == h1 && hashed.IconSize == 1000);
        Check("an icon with a bad hash or too large a size is kept unhashed", M(https, "badhash").Icon != null && M(https, "badhash").IconHash == null &&
            M(https, "badhash").IconSize == 0 && M(https, "toobig").IconHash == null);
        var relative = M(https, "relative");
        Check("a relative icon reads against the catalog's address", relative.Icon == "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/pics/relative/icon.png");
        Check("a relative screenshot too, its caption's spaces folded", relative.Screenshots.Count == 1 &&
            relative.Screenshots[0].Url == "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/pics/relative/1.jpg" &&
            relative.Screenshots[0].Caption == "At the gas station");
        var shots = M(https, "shots").Screenshots;
        Check("screenshots without hash/size, too large, with a query, fragment, user, port, http, a way up, or seen before are dropped; at most six",
            shots.Count == ModCatalog.MaxScreenshots && shots[0].Url == "https://example.com/1.jpg" && shots[1].Url == "https://example.com/2.jpg" &&
            shots[5].Url == "https://example.com/6.jpg");
        Check("a long caption is cut", shots[1].Caption.Length == ModCatalog.MaxCaption);
        Check("a mod with no pictures has an empty list, not null", M(https, "none").Screenshots != null && M(https, "none").Screenshots.Count == 0 && M(https, "none").Icon == null);
        Check("the mirror is kept, and gives a picture's address by its hash", https.ImageMirror == "https://tldrevamp.com/mod-images/" &&
            ModCatalog.MirrorUrl(https.ImageMirror, h1.ToUpperInvariant()) == "https://tldrevamp.com/mod-images/" + h1 && ModCatalog.MirrorUrl(null, h1) == null &&
            ModCatalog.MirrorUrl(https.ImageMirror, "nothex") == null);
        var noAddress = ModCatalog.Parse(Encoding.UTF8.GetBytes(json));
        Check("without the catalog's address a relative picture is dropped", M(noAddress, "relative").Icon == null && M(noAddress, "relative").Screenshots.Count == 0);
        var file = ModCatalog.Parse(Encoding.UTF8.GetBytes(json), "file:///C:/test/catalog/mods.json");
        Check("a file catalog's relative pictures are files beside it", M(file, "relative").Icon == "file:///C:/test/catalog/pics/relative/icon.png");
        Check("an absolute file picture is refused even in a file catalog", ModCatalog.ImageUrl("file:///etc/passwd", "file:///C:/test/mods.json") == null);
        foreach (string mirror in new[] { "http://tldrevamp.com/m/", "https://tldrevamp.com/m", "https://tldrevamp.com/m/?id=1", "https://user:pw\u0040tldrevamp.com/m/" })
        {
            var c = ModCatalog.Parse(Encoding.UTF8.GetBytes("{\"format\":1,\"imageMirror\":\"" + mirror + "\",\"mods\":[]}"));
            Check("mirror refused: " + mirror, c.ImageMirror == null);
        }
        // imageBase: the one place that says where the pictures are kept (a repository of their own, or a folder of this one)
        string Based(string b) => "{\"format\":1,\"imageBase\":\"" + b + "\",\"mods\":[" + Entry("relative", "\"icon\":\"pics/relative/icon.png\",\"iconSha256\":\"" + h1 + "\",\"iconSize\":5," +
            "\"screenshots\":[" + Shot("pics/relative/1.jpg", h2, 10) + "]") + "]}";
        const string cat = "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/mods.json";
        var repo = ModCatalog.Parse(Encoding.UTF8.GetBytes(Based("https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/")), cat);
        Check("imageBase https: relative pictures read against it", repo.ImageBase == "https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/" &&
            M(repo, "relative").Icon == "https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/pics/relative/icon.png" &&
            M(repo, "relative").Screenshots[0].Url == "https://raw.githubusercontent.com/TLD-RevaMP/mod-images/main/pics/relative/1.jpg");
        var folder = ModCatalog.Parse(Encoding.UTF8.GetBytes(Based("mod-images/")), cat);
        Check("imageBase relative: a folder beside the catalog", M(folder, "relative").Icon == "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/mod-images/pics/relative/icon.png");
        var local = ModCatalog.Parse(Encoding.UTF8.GetBytes(Based("mod-images/")), "file:///C:/test/catalog/mods.json");
        Check("imageBase relative in a file catalog: files beside it", M(local, "relative").Screenshots[0].Url == "file:///C:/test/catalog/mod-images/pics/relative/1.jpg");
        foreach (string bad in new[] { "http://example.com/i/", "https://example.com/i", "https://example.com/i/?x=1", "../up/", "/abs/", "https://user:pw\u0040example.com/i/" })
        {
            var c = ModCatalog.Parse(Encoding.UTF8.GetBytes(Based(bad)), cat);
            Check("imageBase refused, its relative pictures dropped: " + bad, c.ImageBase == null && M(c, "relative").Icon == null && M(c, "relative").Screenshots.Count == 0);
        }
        Check("hashes: 64 hex only", ModCatalog.HashOf(" " + h1 + " ") == h1 && ModCatalog.HashOf(h1 + "0") == null && ModCatalog.HashOf(null) == null);
    }

    static int Main()
    {
        var catalog = ModCatalog.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "mods.json")));
        Check("real catalog includes World Map, Trailer Hitches, TV Browser, Road End, RayTrace, Car Editor, More Strength, Streetlight Color, Info Display, Car 11 Fix and Roadkill (Rossa88 withdrawn)", catalog.Mods.Count == 16 &&
            catalog.Mods[0].Versions[0].Version == "0.4.0" && catalog.Mods[1].Versions[0].Version == "0.1.2" &&
            catalog.Mods[2].Id == "anonymoustld.busgut" && catalog.Mods[3].Id == "anonymoustld.mountanything" && catalog.Mods[4].Id == "anonymoustld.terrainchoice" && catalog.Mods[5].Id == "tldrevamp.worldmap" && catalog.Mods[6].Id == "tldrevamp.trailerhitches" && catalog.Mods[7].Id == "tldrevamp.tvbrowser" && catalog.Mods[8].Id == "tldrevamp.roadend" && catalog.Mods[9].Id == "tldrevamp.raytrace" && catalog.Mods[10].Id == "anonymoustld.careditor" && catalog.Mods[11].Id == "keijqk.morestrength" && catalog.Mods[12].Id == "keijqk.streetlightcolor" && catalog.Mods[13].Id == "keijqk.infodisplay" && catalog.Mods[14].Id == "anonymoustld.lamborghinifixes" && catalog.Mods[15].Id == "tldrevamp.roadkill" && !catalog.Mods.Exists(m => m.Id == "anonymoustld.rossa88"));
        Check("HeadUnit valid in catalog", ModCatalog.ApprovalReason(catalog.Mods[0], catalog.Mods[0].Versions[0], 16 << 20, _ => true) == null);
        Check("CarTrailer released DLL valid in catalog", ModCatalog.ApprovalReason(catalog.Mods[1], catalog.Mods[1].Versions[0], 16 << 20, _ => true) == null);
        for (int i = 2; i < catalog.Mods.Count; i++)
            Check(catalog.Mods[i].Id + " released DLL valid in catalog", ModCatalog.ApprovalReason(catalog.Mods[i], catalog.Mods[i].Versions[0], 16 << 20, _ => true) == null);
        Check("real catalog offers Head Unit 0.2.0 an update to 0.4.0", ModCatalog.UpdateTo(catalog.Mods[0], "0.2.0", 16 << 20, _ => true)?.Version == "0.4.0");
        // Older versions remain installable for hosts still using them.
        foreach (var m in catalog.Mods)
            foreach (var v in m.Versions)
                Check(m.Id + " " + v.Version + " valid in catalog", ModCatalog.ApprovalReason(m, v, 16 << 20, _ => true) == null);
        // a release whose "revamp" is newer than this RevaMP needs that RevaMP's API: held back, and never hides an older one
        var needsNewer = new ModCatalog.Mod { Id = "test.api", Versions = new List<ModCatalog.Release> {
            new ModCatalog.Release { Version = "2.0.0", Url = "https://github.com/o/r/releases/download/v2/m.zip", Size = 10, Hash = new string('a', 64), Revamp = "0.70.0" },
            new ModCatalog.Release { Version = "1.0.0", Url = "https://github.com/o/r/releases/download/v1/m.zip", Size = 10, Hash = new string('b', 64), Revamp = "0.69.1" } } };
        Check("a release needing a newer RevaMP is held back", ModCatalog.ApprovalReason(needsNewer, needsNewer.Versions[0], 16 << 20, _ => true, "0.69.1") == "Needs RevaMP 0.70.0.");
        Check("the same release is fine on that RevaMP", ModCatalog.ApprovalReason(needsNewer, needsNewer.Versions[0], 16 << 20, _ => true, "0.70.0") == null);
        Check("the older release that works is offered instead", ModCatalog.Offered(needsNewer, 16 << 20, _ => true, "0.69.1").Version == "1.0.0");
        Check("no update to a release this RevaMP can't use", ModCatalog.UpdateTo(needsNewer, "1.0.0", 16 << 20, _ => true, "0.69.1") == null);
        var carEditor = catalog.Mods[10];
        Check("Car Editor needs RevaMP 0.69.5 (object data): held back on 0.69.4, offered on 0.69.5",
            ModCatalog.ApprovalReason(carEditor, carEditor.Versions[0], 16 << 20, _ => true, "0.69.4") == "Needs RevaMP 0.69.5." &&
            ModCatalog.ApprovalReason(carEditor, carEditor.Versions[0], 16 << 20, _ => true, "0.69.5") == null);
        string json = "{\"format\":1,\"future\":{\"a\":[1,true]},\"mods\":[{\"id\":\"test.mod\",\"future\":42,\"versions\":[{\"version\":\"1\",\"url\":\"https://github.com/o/r/releases/download/v/m.dll\",\"future\":\"ok\"},{\"url\":\"https://example.com/evil.dll\"}]}]}";
        var parsed = ModCatalog.Parse(Encoding.UTF8.GetBytes(json));
        Check("unknown fields ignored, bad URL removed", parsed.Mods.Count == 1 && parsed.Mods[0].Versions.Count == 1);
        var icons = ModCatalog.Parse(Encoding.UTF8.GetBytes("{\"format\":1,\"mods\":[{\"id\":\"a\",\"icon\":\"https://example.com/a.png\",\"versions\":[{\"version\":\"1\",\"url\":\"https://github.com/o/r/releases/download/v/m.dll\"}]}," +
            "{\"id\":\"b\",\"icon\":\"http://example.com/b.png\",\"versions\":[{\"version\":\"1\",\"url\":\"https://github.com/o/r/releases/download/v/m.dll\"}]}]}"));
        Check("an https icon is kept, any other is dropped", icons.Mods[0].Icon == "https://example.com/a.png" && icons.Mods[1].Icon == null);
        Pictures();
        foreach (string url in new[] { "http://github.com/o/r/releases/download/v/m.dll", "https://github.com.evil/o/r/releases/download/v/m.dll", "https://github.com@evil/o/r/releases/download/v/m.dll", "https://github.com/o/r/raw/main/mod.dll", "https://github.com/o/r/releases/download/v/m.dll?x=1", "file:///mod.dll" })
            Check("URL refused: " + url, !ModCatalog.ReleaseUrl(url));
        Check("URL dot segments refused before normalization", !ModCatalog.ReleaseUrl("https://github.com/o/r/releases/download/v/../m.dll") && !ModCatalog.ReleaseUrl("https://github.com/o/r/releases/download/v/%2e%2e"));
        Refused("unknown catalog format", () => ModCatalog.Parse(Encoding.UTF8.GetBytes("{\"format\":2,\"mods\":[]}")));
        Refused("catalog size bound", () => ModCatalog.Parse(new byte[ModCatalog.MaxCatalogBytes + 1]));
        Check("bare DLL verified", Verify(Dll).SequenceEqual(Dll));
        var choices = Mod(); var newer = Release(Dll); newer.Version = "2.0.0"; var older = Release(Dll);
        choices.Versions.Add(newer); choices.Versions.Add(older);
        Check("new catalog version is available without a RevaMP release", ModCatalog.Offered(choices, 1024, ValidId) == newer);
        newer.Hash = "invalid";
        Check("invalid newest entry does not hide a valid older release", ModCatalog.Offered(choices, 1024, ValidId) == older);
        newer.Hash = ModCatalog.Sha256(Dll);
        // the start-up update check: only a catalog version newer than the installed one
        Check("update offered to an older install", ModCatalog.UpdateTo(choices, "0.9.0", 1024, ValidId) == newer);
        Check("no update when the catalog version is installed", ModCatalog.UpdateTo(choices, "2.0.0", 1024, ValidId) == null);
        Check("no update to an older catalog version", ModCatalog.UpdateTo(choices, "2.2.0", 1024, ValidId) == null);
        Check("no update when not installed", ModCatalog.UpdateTo(choices, null, 1024, ValidId) == null);
        // the Versions list: an older version chosen there is kept, and the start-up check leaves it alone
        Check("choosing an older version keeps it", ModCatalog.KeepsOlder(choices, older, 1024, ValidId));
        Check("choosing the newest version keeps nothing", !ModCatalog.KeepsOlder(choices, newer, 1024, ValidId));
        Check("no update offered while the kept version is installed", ModCatalog.UpdateTo(choices, older.Version, 1024, ValidId, null, older.Version) == null);
        Check("update offered again once another version is installed", ModCatalog.UpdateTo(choices, "0.9.0", 1024, ValidId, null, older.Version) == newer);
        Check("a release this RevaMP can't use doesn't make the older one 'kept'", !ModCatalog.KeepsOlder(needsNewer, needsNewer.Versions[1], 16 << 20, _ => true, "0.69.1"));
        Check("versions compare as numbers", ModCatalog.Newer("0.10.0", "0.9.0") && !ModCatalog.Newer("0.9.0", "0.10.0"));
        var tampered = (byte[])Dll.Clone(); tampered[0] ^= 1;
        Refused("tampered DLL refused", () => Verify(tampered));
        var badHash = Release(Dll); badHash.Hash = "bad";
        Refused("invalid catalog hash refused", () => ModCatalog.Verify(Mod(), badHash, Dll, 1024, ValidId));
        Refused("invalid id validator refuses", () => ModCatalog.Verify(Mod(), Release(Dll), Dll, 1024, _ => false));
        Refused("advertised oversize refused", () => Verify(Dll, limit: Dll.Length - 1));
        var wrongSize = Release(Dll); wrongSize.Size--;
        Refused("actual size must match catalog", () => ModCatalog.Verify(Mod(), wrongSize, Dll, 1024, ValidId));
        byte[] zip = Zip(("BepInEx/plugins/Test.dll", Dll), ("README.txt", new byte[1]));
        Check("exact ZIP entry verified", Verify(zip, "BepInEx/plugins/Test.dll").SequenceEqual(Dll));
        Refused("tampered zipped DLL refused", () => Verify(Zip(("Test.dll", tampered)), "Test.dll"));
        foreach (string path in new[] { "../evil.txt", "/evil.txt", "a/../../evil.txt", "C:/evil.txt", "a\\evil.txt", "a/./evil.txt", "a/.. /evil.txt", "Other.dll " })
            Refused("ZIP path escape refused: " + path, () => Verify(Zip(("Test.dll", Dll), (path, new byte[1])), "Test.dll"));
        Refused("second DLL refused", () => Verify(Zip(("Test.dll", Dll), ("Other.DLL", Dll)), "Test.dll"));
        Refused("duplicate selected DLL refused", () => Verify(Zip(("Test.dll", Dll), ("Test.dll", Dll)), "Test.dll"));
        Refused("missing selected DLL refused", () => Verify(zip, "Missing.dll"));
        Refused("uncompressed oversize refused", () => Verify(Zip(("Test.dll", new byte[8192])), "Test.dll", 1024));
        Refused("extra uncompressed data oversize refused", () => Verify(Zip(("Test.dll", Dll), ("large.txt", new byte[8192])), "Test.dll", 1024));
        using (var b = new ModCatalog.LimitedBuffer(4))
        {
            b.ContentLength(5); Check("oversize Content-Length refused before buffering", !b.Add(new byte[1], 1) && b.Length == 0);
        }
        using (var b = new ModCatalog.LimitedBuffer(4))
        {
            b.ContentLength(0);
            Check("chunked response bounded during receipt", b.Add(new byte[3], 3) && !b.Add(new byte[2], 2) && b.Length == 3 && b.Exceeded);
        }
        using (var b = new ModCatalog.LimitedBuffer(4)) Check("exact limit accepted", b.Add(new byte[4], 4) && b.Bytes.Length == 4);

        string dir = Path.Combine(Path.GetTempPath(), "revamp-mod-test-" + Guid.NewGuid().ToString("N"));
        string root = dir; dir = Path.Combine(root, "BepInEx", "plugins", "TLDRevampMods"); Directory.CreateDirectory(dir);
        try
        {
            string old = ModFiles.Target(dir, "test.mod", "1.0.0"), next = ModFiles.Target(dir, "test.mod", "2.0.0");
            File.WriteAllBytes(old, Dll);
            Check("pending installed file discovered without loaded plugin", ModActivation.Files(dir, "test.mod").Single() == old);
            Check("update succeeds", ModFiles.Install(dir, "test.mod", "2.0.0", Dll, new[] { old }) == null);
            Check("update sets old aside", !File.Exists(old) && File.ReadAllBytes(old + ".replaced").SequenceEqual(Dll) && File.ReadAllBytes(next).SequenceEqual(Dll));
            Check("reinstall same target succeeds", ModFiles.Install(dir, "test.mod", "2.0.0", Dll, new[] { next }) == null && !File.Exists(next + ".part"));
            ModFiles.Remove(dir, next);
            Check("remove renames without deleting bytes", !File.Exists(next) && File.ReadAllBytes(next + ".removed").SequenceEqual(Dll));
            ModFiles.Install(dir, "test.mod", "2.0.0", Dll, Array.Empty<string>()); ModFiles.Remove(dir, next);
            Check("repeat removal preserves both backups", File.Exists(next + ".removed") && File.Exists(next + ".1.removed") && !File.Exists(next));
            File.WriteAllBytes(old, Dll);
            Check("repeated update succeeds without overwriting earlier backup", ModFiles.Install(dir, "test.mod", "2.0.0", Dll, new[] { old }) == null && File.Exists(old + ".1.replaced"));
            string other = Path.Combine(dir, "hand"); Directory.CreateDirectory(other); string hand = Path.Combine(other, "hand.dll"); File.WriteAllBytes(hand, Dll);
            bool refused = false; try { ModFiles.Remove(dir, hand); } catch (IOException) { refused = true; }
            Check("remove refuses unmanaged file", refused && File.Exists(hand));
            Check("remove refuses backups", !ModFiles.Managed(dir, next + ".removed"));
        }
        finally { Directory.Delete(root, true); }
        // every default an older RevaMP saved into the cfg reads today's address; other addresses stay
        foreach (var old in ModCatalog.OldDefaultUrls)
            Check("old default " + old + " reads today's address", ModCatalog.CatalogAddress(old) == ModCatalog.DefaultUrl);
        Check("0.69.1's own default is among them", Array.IndexOf(ModCatalog.OldDefaultUrls, "https://raw.githubusercontent.com/Normal99/TLD-RevaMP/dev/packaging/mods.json") >= 0);
        Check("today's default stays", ModCatalog.CatalogAddress(ModCatalog.DefaultUrl) == ModCatalog.DefaultUrl);
        Check("a test catalog stays", ModCatalog.CatalogAddress("file:///C:/catalog/mods.json") == "file:///C:/catalog/mods.json");
        Check("no address stays none", ModCatalog.CatalogAddress(null) == null);
        // the signed catalog (RFC 8032 test key 1, signed by tools/updatesign.py): trust levels and the switch
        const string Cat = "{\"format\":1,\"mods\":[{\"id\":\"x.test\",\"name\":\"Test\",\"author\":\"a\",\"description\":\"d\",\"source\":\"https://github.com/a/b\",\"versions\":[{\"version\":\"1.0.0\",\"url\":\"https://github.com/a/b/releases/download/v1/x.zip\",\"file\":\"x.dll\",\"sha256\":\"" + "0000000000000000000000000000000000000000000000000000000000000000" + "\",\"size\":10}]}]}\n";
        const string CatSig = "3da1fe7a3fea9eb650e114d67bdce885eb77ad182705b7767973786bff1a1f28d89d6bac1b13e67d35c5aabd2a9d9b5650a6858303b0a4ad1267c19ca9cc280a";
        var key1 = new System.Collections.Generic.List<byte[]> { TLDRevamp.Updater.Ed25519.Hex("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a") };
        var key2 = new System.Collections.Generic.List<byte[]> { TLDRevamp.Updater.Ed25519.Hex("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c") };
        byte[] cat = System.Text.Encoding.UTF8.GetBytes(Cat);
        Check("signed catalog: parses", ModCatalog.Parse(cat).Mods.Count == 1);
        Check("signed by the key: Signed, from any address", ModCatalog.TrustOf(ModCatalog.DefaultUrl, cat, CatSig, key1) == ModCatalog.CatalogTrust.Signed &&
              ModCatalog.TrustOf("file:///tmp/mods.json", cat, CatSig, key1) == ModCatalog.CatalogTrust.Signed);
        Check("another key: not Signed, the address decides (Https)", ModCatalog.TrustOf(ModCatalog.DefaultUrl, cat, CatSig, key2) == ModCatalog.CatalogTrust.Https);
        Check("no keys compiled in: never Signed", ModCatalog.TrustOf(ModCatalog.DefaultUrl, cat, CatSig, new System.Collections.Generic.List<byte[]>()) == ModCatalog.CatalogTrust.Https);
        var changed = (byte[])cat.Clone(); changed[20] ^= 1;
        Check("one byte changed after signing: not Signed", ModCatalog.TrustOf(ModCatalog.DefaultUrl, changed, CatSig, key1) == ModCatalog.CatalogTrust.Https);
        Check("no .sig (404) or not hex: not Signed, no throw", ModCatalog.TrustOf(ModCatalog.DefaultUrl, cat, null, key1) == ModCatalog.CatalogTrust.Https &&
              ModCatalog.TrustOf(ModCatalog.DefaultUrl, cat, "<html>404</html>", key1) == ModCatalog.CatalogTrust.Https);
        Check("unsigned file address: Local", ModCatalog.TrustOf("file:///tmp/mods.json", cat, null, key1) == ModCatalog.CatalogTrust.Local);
        Check("http or nothing: None", ModCatalog.TrustOf("http://example.com/mods.json", cat, null, key1) == ModCatalog.CatalogTrust.None &&
              ModCatalog.TrustOf(null, cat, null, key1) == ModCatalog.CatalogTrust.None);
        Check("switch off: Https and Local used, None never", ModCatalog.Accepted(ModCatalog.CatalogTrust.Https, false) && ModCatalog.Accepted(ModCatalog.CatalogTrust.Local, false) &&
              !ModCatalog.Accepted(ModCatalog.CatalogTrust.None, false));
        Check("RequireSignedCatalog on: only Signed", ModCatalog.Accepted(ModCatalog.CatalogTrust.Signed, true) && !ModCatalog.Accepted(ModCatalog.CatalogTrust.Https, true) &&
              !ModCatalog.Accepted(ModCatalog.CatalogTrust.Local, true));
        Check("a catalog over the size limit is never Signed", !ModCatalog.SignedBy(new byte[ModCatalog.MaxCatalogBytes + 1], CatSig, key1));
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
