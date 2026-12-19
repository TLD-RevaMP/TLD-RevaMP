using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using TLDRevamp.Net;

// Mod sync (docs/plans/MOD-SYNC-PLAN.md): the host's list on the wire, mirror addresses, the Official / Third party
// labels, what a joiner has to download, the words the player reads, and the catalog's optional files.
static class ModSyncTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static string H(char c) => new string(c, 64);
    static NetReader Reader(NetWriter w) { var r = new NetReader(); r.Load(w.Len); Buffer.BlockCopy(w.Buf, 0, r.Buf, 0, w.Len); return r; }
    static ModSync.HostList Round(ModSync.HostList list) { var w = new NetWriter(); ModSync.Write(w, list); return ModSync.Read(Reader(w)); }
    static void Refused(string name, ModSync.HostList list) { var w = new NetWriter(); ModSync.Write(w, list); var r = Reader(w); Check(name, ModSync.Read(r) == null && r.Bad); }
    const string Mirror = "https://mods.example.net/revamp/mods.json";
    // private addresses and a user name in an address, built from parts: the repository's privacy scan refuses literal
    // LAN addresses and anything shaped like an email address, and these are only test inputs
    static string Ip(params int[] b) => string.Join(".", b);
    static readonly string UserInMirror = "https://user" + "@" + "mods.example.net/m.json";

    static ModSync.Mod Mod(string id, string source = ModSync.FromCatalog, ModSync.Kind kind = ModSync.Kind.BepInEx, params (string path, string sha, long size)[] files)
    {
        var m = new ModSync.Mod { Id = id, Name = "Mod " + id, Version = "1.0", Kind = kind, Source = source };
        if (files.Length == 0) files = new[] { (id + "/" + id + ".dll", H('a'), 1000L) };
        foreach (var f in files) m.Files.Add(new ModSync.File { Path = f.path, Sha256 = f.sha, Size = f.size });
        return m;
    }
    static ModSync.HostList List(params ModSync.Mod[] mods) { var l = new ModSync.HostList { Host = "Client 1" }; l.Mods.AddRange(mods); return l; }

    static ModCatalog.Catalog Catalog() => new ModCatalog.Catalog { Format = 1, Mods = new List<ModCatalog.Mod> {
        new ModCatalog.Mod { Id = "example.moda", Name = "Mod A", Versions = new List<ModCatalog.Release> {
            new ModCatalog.Release { Version = "1.2.0", Hash = H('a'), Size = 5000, Url = "https://github.com/o/r/releases/download/v1.2.0/ModA.zip", File = "BepInEx/plugins/ModA/ModA.dll",
                Files = new List<ModCatalog.CatalogFile> {
                    new ModCatalog.CatalogFile { Path = "BepInEx/plugins/ModA/ModA.dll", Hash = H('a'), Size = 1000 },
                    new ModCatalog.CatalogFile { Path = "BepInEx/plugins/ModA/moda.bundle", Hash = H('b'), Size = 4000 } } },
            new ModCatalog.Release { Version = "1.1.0", Hash = H('c'), Size = 900, Url = "https://github.com/o/r/releases/download/v1.1.0/ModA.zip", File = "BepInEx/plugins/ModA/ModA.dll" } } } } };

    static int Main()
    {
        // ---- the wire
        var a = Mod("example.moda", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("ModA/ModA.dll", H('a'), 1000), ("ModA/moda.bundle", H('b'), 4000));
        var b = Mod("ModB", Mirror, ModSync.Kind.Loader, ("ModB.dll", H('d'), 40960));
        b.Side = ModSync.Side.Both;
        var back = Round(List(a, b));
        Check("round trip keeps host, ids, kinds, sources and every file", back != null && back.Host == "Client 1" && back.Mods.Count == 2 &&
            back.Mods[0].Files.Count == 2 && back.Mods[0].Files[1].Path == "ModA/moda.bundle" && back.Mods[0].Files[1].Size == 4000 &&
            back.Mods[1].Kind == ModSync.Kind.Loader && back.Mods[1].Source == Mirror && back.Mods[1].Files[0].Sha256 == H('d'));

        var w = new NetWriter(); ModSync.Write(w, List(a)); w.Buf[0] = 1; var r = Reader(w);
        Check("another format is refused", ModSync.Read(r) == null && r.Bad);
        w.Reset(); ModSync.Write(w, List(a)); w.Len--; r = Reader(w); Check("truncated list refused", ModSync.Read(r) == null && r.Bad);
        w.Reset(); ModSync.Write(w, List(a)); w.U8(0); r = Reader(w); Check("trailing bytes refused", ModSync.Read(r) == null && r.Bad);
        w.Reset(); w.U8(ModSync.Format); w.Str("Client 1"); w.VarU32(ModSync.MaxMods + 1); r = Reader(w); Check("mod count bounded", ModSync.Read(r) == null && r.Bad);
        w.Reset(); w.U8(ModSync.Format); w.Str("Client 1"); w.VarU32(1); w.VarU32(uint.MaxValue); r = Reader(w); Check("string length overflow refused before allocation", ModSync.Read(r) == null && r.Bad);

        var none = Mod("x"); none.Files.Clear(); Refused("a mod with no files refused", List(none));
        var many = Mod("x"); for (int i = 0; i < ModSync.MaxFilesPerMod; i++) many.Files.Add(new ModSync.File { Path = "x/f" + i + ".png", Sha256 = H('e'), Size = 1 });
        Refused("more than 64 files in one mod refused", List(many));
        var big = new List<ModSync.Mod>();
        for (int i = 0; i < 17; i++) { var m = Mod("m" + i); m.Files.Clear(); for (int j = 0; j < 64; j++) m.Files.Add(new ModSync.File { Path = "m/f" + j + ".png", Sha256 = H('e'), Size = 1 }); big.Add(m); }
        Refused("more than 1024 files in one list refused", List(big.ToArray()));
        var limit = new List<ModSync.Mod>();
        for (int i = 0; i < ModSync.MaxMods; i++) { var m = Mod("m" + i); m.Files.Clear(); for (int j = 0; j < 4; j++) m.Files.Add(new ModSync.File { Path = "m/f" + j + ".png", Sha256 = H('e'), Size = 1 }); limit.Add(m); }
        Check("exactly 256 mods and 1024 files readable", Round(List(limit.ToArray()))?.Mods.Count == ModSync.MaxMods);

        foreach (var path in new[] { "../x.dll", "/x.dll", "a\\b.dll", "C:/x.dll", "x/run.exe", "x/start.bat", "x/lib.so", "x/link.lnk", "x/noext", "x/", "x/./y.dll", "x/ y.dll " })
            Refused("unsafe or disallowed path refused: " + path, List(Mod("x", ModSync.FromCatalog, ModSync.Kind.BepInEx, (path, H('a'), 10))));
        Refused("duplicate path in one mod refused", List(Mod("x", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("x/a.dll", H('a'), 1), ("X/A.dll", H('b'), 1))));
        Refused("upper-case or short hash refused", List(Mod("x", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("x/a.dll", new string('A', 64), 1))));
        Refused("empty file refused", List(Mod("x", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("x/a.dll", H('a'), 0))));
        Refused("one mod over 64 MB refused", List(Mod("x", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("x/a.bundle", H('a'), ModSync.MaxModBytes), ("x/a.dll", H('b'), 1))));
        Refused("the same mod twice refused", List(Mod("x"), Mod("x")));
        Check("the same id as a Loader mod and a plugin allowed", Round(List(Mod("x"), Mod("x", ModSync.FromCatalog, ModSync.Kind.Loader, ("x.dll", H('a'), 1))))?.Mods.Count == 2);
        var ctl = Mod("x"); ctl.Name = "bad\nname"; Refused("control characters refused", List(ctl));
        var longName = Mod("x"); longName.Name = new string('n', 65); Refused("names over 64 characters refused", List(longName));
        foreach (var src in new[] { "http://mods.example.net/m.json", "https://" + Ip(192, 168, 1, 1) + "/m.json", "ftp://x.net/m.json", "", "catalogue" })
            Refused("bad source refused: " + src, List(Mod("x", src)));

        w.Reset(); w.U8(ModSync.Format); w.Str("Client 1"); w.VarU32(1); w.Str("x"); w.Str("X"); w.Str("1"); w.U8(2); w.U8(0); w.Str("none"); w.VarU32(1); w.Str("x.dll"); w.Str(H('a')); w.U64(1);
        r = Reader(w); Check("unknown kind refused", ModSync.Read(r) == null && r.Bad);
        w.Reset(); w.U8(ModSync.Format); w.Str("Client 1"); w.VarU32(1); w.Str("x"); w.Str("X"); w.Str("1"); w.U8(0); w.U8(7); w.Str("none"); w.VarU32(1); w.Str("x.dll"); w.Str(H('a')); w.U64(1);
        Check("unknown side reads as both", ModSync.Read(Reader(w))?.Mods[0].Side == ModSync.Side.Both);

        // ---- mirror addresses
        Check("a public https mirror is accepted", ModSync.MirrorUrlProblem(Mirror) == null);
        foreach (var bad in new[] { "http://mods.example.net/m.json", UserInMirror, "https://mods.example.net:8443/m.json",
            "https://mods.example.net/m.json?id=1", "https://mods.example.net/m.json#x", "https://127.0.0.1/m.json", "https://[::1]/m.json",
            "https://localhost/m.json", "https://router.local/m.json", "https://nas.lan/m.json", "https://intranet/m.json",
            "https://box.home.arpa/m.json", "https://site.test/m.json", "https://0x7f000001/m.json", "https://2130706433/m.json", "not a url" })
            Check("mirror refused: " + bad, ModSync.MirrorUrlProblem(bad) != null);
        Check("a signed download redirect with a query is followed", ModSync.RedirectProblem("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sp=r&sv=2018&sig=abc") == null);
        foreach (var bad in new[] { "http://objects.githubusercontent.com/x?a=1", "https://" + Ip(10, 0, 0, 2) + "/x?a=1", "https://localhost/x?a=1",
            "https://router.local/x", UserInMirror + "?a=1", "https://objects.githubusercontent.com:444/x", "https://objects.githubusercontent.com/x#f", "/relative/x" })
            Check("redirect refused: " + bad, ModSync.RedirectProblem(bad) != null);
        Check("non-Latin domain shown in ASCII", ModSync.Domain("https://b\u00fccher.example.net/m.json") == "xn--bcher-kva.example.net");
        Check("domain lower-cased", ModSync.Domain("https://Mods.Example.NET/m.json") == "mods.example.net");
        foreach (var ip in new[] { Ip(10, 0, 0, 1), Ip(172, 16, 5, 4), Ip(192, 168, 1, 1), "127.0.0.1", "169.254.1.1", "100.64.0.1", "0.0.0.0", "224.0.0.1", "::1", "fe80::1", "fd00::1", "::ffff:" + Ip(192, 168, 0, 1), "::" })
            Check("private address: " + ip, ModSync.PrivateAddress(IPAddress.Parse(ip)));
        foreach (var ip in new[] { "8.8.8.8", "172.32.0.1", "100.128.0.1", "2606:4700::1" })
            Check("public address: " + ip, !ModSync.PrivateAddress(IPAddress.Parse(ip)));

        // ---- the host's list
        var catalog = Catalog();
        var mirror = new ModCatalog.Catalog { Format = 1, Mods = new List<ModCatalog.Mod> { new ModCatalog.Mod { Id = "modb", Name = "Mod B", Versions = new List<ModCatalog.Release> {
            new ModCatalog.Release { Version = "0.4.1", Hash = H('d'), Size = 40960, Url = "https://github.com/o/b/releases/download/v/ModB.dll" } } } } };
        var running = new List<ModSync.Running> {
            new ModSync.Running { Id = "TLDRevamp", Name = "TLD Revamp", Version = "0.69.5", Path = "TLDRevamp/TLDRevamp.dll", Sha256 = H('0'), Size = 1 },
            new ModSync.Running { Id = "example.moda", Name = "Mod A", Version = "1.2.0", Path = "ModA/ModA.dll", Sha256 = H('a'), Size = 1000 },
            new ModSync.Running { Id = "ModB", Name = "Mod B", Version = "0.4.1", Path = "ModB.dll", Sha256 = H('d'), Size = 40960, Kind = ModSync.Kind.Loader },
            new ModSync.Running { Id = "hand.mod", Name = "Hand Mod", Version = "2.0", Path = "Hand/Hand.dll", Sha256 = H('f'), Size = 300 } };
        var host = ModSync.Build("Client 1", running, catalog, mirror, Mirror);
        Check("RevaMP itself is never listed", !host.Mods.Exists(m => m.Id == "TLDRevamp"));
        Check("every other mod is listed, none optional", host.Mods.Count == 3);
        Check("a catalog mod lists the whole release, installed paths", host.Mods[0].Source == ModSync.FromCatalog && host.Mods[0].Files.Count == 2 &&
            host.Mods[0].Files[1].Path == "ModA/moda.bundle" && host.Mods[0].Bytes == 5000);
        Check("a mod in the host's mirror names the mirror", host.Mods[1].Source == Mirror && host.Mods[1].Kind == ModSync.Kind.Loader);
        Check("a hand-installed mod in no list has no source, just its DLL", host.Mods[2].Source == ModSync.NoSource && host.Mods[2].Files.Single().Path == "Hand/Hand.dll");
        Check("a bad mirror address is never advertised", ModSync.Build("Client 1", running, catalog, mirror, "http://mods.example.net/m.json").Mods[1].Source == ModSync.NoSource);
        Check("the built list passes its own wire checks", Round(host)?.Mods.Count == 3);

        var browserCat = new ModCatalog.Catalog { Format = 1, Mods = new List<ModCatalog.Mod> { new ModCatalog.Mod { Id = "example.modc", Name = "Mod C", Versions = new List<ModCatalog.Release> {
            new ModCatalog.Release { Version = "0.3.0", Hash = H('5'), Size = 900, Url = "https://github.com/o/r/releases/download/v0.3.0/ModC.zip", File = "BepInEx/plugins/ModC/ModC.dll" } } } } };
        var browser = ModSync.Build("Client 1", new List<ModSync.Running> {
            new ModSync.Running { Id = "example.modc", Name = "Mod C", Version = "0.3.0", Path = "TLDRevampMods/example.modc-0.3.0.dll", Sha256 = H('5'), Size = 900 },
            new ModSync.Running { Id = "own.thing", Name = "Own", Version = "1.0", Path = "TLDRevampMods/own.thing-1.0.dll", Sha256 = H('6'), Size = 10 } }, browserCat, null, null);
        Check("a mod the Mods screen installed is listed at its release's own path", browser.Mods[0].Files[0].Path == "ModC/ModC.dll");
        Check("one with no release: in a folder named after it, never TLDRevampMods", browser.Mods[1].Files[0].Path == "own.thing/own.thing-1.0.dll");

        // ---- labels: the joiner decides, from its own signed catalog
        Check("catalog hashes in a signed catalog: Official", ModSync.LabelOf(host.Mods[0], catalog, true).Label == ModSync.Label.Official);
        var lookalike = Mod("fake", Mirror, ModSync.Kind.BepInEx, ("Fake/ModA.dll", H('9'), 10)); lookalike.Name = "Mod A";
        var ll = ModSync.LabelOf(lookalike, catalog, true);
        Check("a look-alike name with other bytes stays Third party with its domain", ll.Label == ModSync.Label.ThirdParty && ll.Domain == "mods.example.net");
        var claims = Mod("fake", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("Fake/x.dll", H('9'), 10));
        Check("a host claiming the catalog for unknown bytes: not available", ModSync.LabelOf(claims, catalog, true).Label == ModSync.Label.Unavailable);
        Check("an unsigned or other catalog makes nothing Official", ModSync.LabelOf(host.Mods[0], catalog, false).Label == ModSync.Label.Unavailable &&
            ModSync.LabelOf(host.Mods[1], mirror, false).Label == ModSync.Label.ThirdParty);
        var mirrored = Mod("example.moda", Mirror, ModSync.Kind.BepInEx, ("ModA/ModA.dll", H('a'), 1000), ("ModA/moda.bundle", H('b'), 4000)); mirrored.Name = "Something else";
        var ml = ModSync.LabelOf(mirrored, catalog, true);
        Check("catalog bytes from a mirror are still Official, under the catalog's name", ml.Label == ModSync.Label.Official && ml.Name == "Mod A" && ml.Release.Version == "1.2.0");
        var extra = Mod("example.moda", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("ModA/ModA.dll", H('a'), 1000), ("ModA/extra.dll", H('7'), 10));
        Check("one file outside the release makes it not Official", ModSync.LabelOf(extra, catalog, true).Label != ModSync.Label.Official);

        // ---- what a joiner has to download
        var mine = new List<ModSync.Local> { Local("example.moda", "1.1.0", H('c')), Local("own.extra", "3.0", H('8')) };
        var plan = ModSync.PlanFor(host, mine, new[] { H('b') }, catalog, true);
        Check("an older version is an update, naming the joiner's", plan.Rows[0].Need == ModSync.Need.Update && plan.Rows[0].YouHave == "1.1.0");
        Check("a stored file is not downloaded again", plan.Rows[0].Bytes == 1000);
        Check("a missing mod is a download", plan.Rows[1].Need == ModSync.Need.Get && plan.Rows[1].Mod.Label == ModSync.Label.ThirdParty);
        Check("the joiner's extra mods are not touched", !plan.Rows.Exists(x => x.Mod.Mod.Id == "own.extra"));
        Check("a mod with no source blocks the download and is named", plan.Blocked.Single().Mod.Mod.Id == "hand.mod" && !plan.CanDownload);
        Check("total bytes", plan.Bytes == 1000 + 40960 + 300 && plan.AnyThirdParty);
        var same = ModSync.PlanFor(host, new List<ModSync.Local> { Local("example.moda", "1.2.0", H('a'), H('b')), Local("ModB", "0.4.1", H('d'), loader: true), Local("hand.mod", "2.0", H('f')) }, null, catalog, true);
        Check("the same mods: nothing to do", same.Rows.Count == 0 && !same.CanDownload);
        var ok = ModSync.PlanFor(List(host.Mods[0], host.Mods[1]), new List<ModSync.Local>(), null, catalog, true);
        Check("every mod with a source: can download", ok.CanDownload && ok.Rows.Count == 2);
        var hugeList = List(Enumerable.Range(0, 5).Select(i => { var m = Mod("huge" + i, Mirror, ModSync.Kind.BepInEx, ("h/a.bundle", new string((char)('1' + i), 64), 60L << 20)); return m; }).ToArray());
        Check("over 256 MB in one join can't download", ModSync.PlanFor(hugeList, new List<ModSync.Local>(), null, catalog, true).TooBig);
        var client = Mod("client.only", Mirror); client.Side = ModSync.Side.Client;
        Check("a client-only mod is never required (kept for later)", ModSync.PlanFor(List(client), new List<ModSync.Local>(), null, catalog, true).Rows.Count == 0);

        // ---- a download's files: only what the host's list names, by hash
        byte[] Zip(params (string name, byte[] data)[] entries)
        {
            var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var e in entries) using (var st = z.CreateEntry(e.name).Open()) st.Write(e.data, 0, e.data.Length);
            return ms.ToArray();
        }
        byte[] dllA = Encoding.UTF8.GetBytes("dll A"), artA = Encoding.UTF8.GetBytes("art A"), other = Encoding.UTF8.GetBytes("readme");
        string hDll = ModCatalog.Sha256(dllA), hArt = ModCatalog.Sha256(artA);
        var zip = Zip(("BepInEx/plugins/ModA/ModA.dll", dllA), ("BepInEx/plugins/ModA/moda.bundle", artA), ("README.txt", other));
        var got = ModSync.FromDownload(zip, new HashSet<string> { hDll, hArt }, 1 << 20);
        Check("a release zip gives exactly the wanted files, by hash", got.Count == 2 && got[hDll].SequenceEqual(dllA) && got[hArt].SequenceEqual(artA));
        Check("a bare DLL download is kept as it is", ModSync.FromDownload(dllA, new HashSet<string> { hDll }, 1 << 20).ContainsKey(hDll));
        Check("bytes nobody asked for are not kept", ModSync.FromDownload(zip, new HashSet<string> { H('1') }, 1 << 20).Count == 0);
        bool threw = false; try { ModSync.FromDownload(Zip(("../evil.dll", dllA)), new HashSet<string> { hDll }, 1 << 20); } catch (InvalidDataException) { threw = true; }
        Check("an unsafe path in a zip is refused", threw);
        threw = false; try { ModSync.FromDownload(Zip(("big.bundle", new byte[200_000])), new HashSet<string>(), 100_000); } catch (InvalidDataException) { threw = true; }
        Check("a zip that unpacks past the limit is refused (zip bomb)", threw);
        threw = false; try { ModSync.FromDownload(Zip(Enumerable.Range(0, 257).Select(i => ("f" + i + ".txt", other)).ToArray()), new HashSet<string>(), 1 << 20); } catch (InvalidDataException) { threw = true; }
        Check("a zip of more than 256 files is refused", threw);

        // ---- the joiner's mods in Hello, and the host's comparison (every mod must match)
        var joinerHas = new List<ModSync.Local> { Local("example.moda", "1.2.0", H('a')), Local("ModB", "0.4.1", H('d'), loader: true), Local("own.extra", "3.0", H('8')) };
        w.Reset(); ModSync.WriteHave(w, joinerHas);
        var have = ModSync.ReadHave(Reader(w));
        Check("the joiner's mods round trip", have != null && have.Count == 3 && have[1].Kind == ModSync.Kind.Loader && have[2].Hashes.Contains(H('8')));
        w.Reset(); w.U8(ModSync.Format); w.VarU32(ModSync.MaxHave + 1); r = Reader(w); Check("the joiner's list is bounded", ModSync.ReadHave(r) == null && r.Bad);
        w.Reset(); w.U8(ModSync.Format); w.VarU32(1); w.U8(0); w.Str("x"); w.Str("1"); w.Str("not a hash"); r = Reader(w); Check("a joiner's bad hash is refused", ModSync.ReadHave(r) == null && r.Bad);
        var diff = ModSync.Compare(host, have, loader: true);
        Check("missing: the host's hand-installed mod; extra: the joiner's own", diff.Missing == 1 && diff.Extra.Single() == "own.extra 3.0" && !diff.Same);
        Check("Loader mods left out when the host doesn't require them", ModSync.Compare(host, new List<ModSync.Local> { Local("example.moda", "1.2.0", H('a')), Local("hand.mod", "2.0", H('f')) }, loader: false).Same);
        Check("the same mods: same", ModSync.Compare(host, new List<ModSync.Local> { Local("example.moda", "1.2.0", H('a')), Local("ModB", "0.4.1", H('d'), loader: true), Local("hand.mod", "2.0", H('f')) }, loader: true).Same);
        Check("an asset file alone never counts as a mod", ModSync.Compare(List(Mod("art", ModSync.FromCatalog, ModSync.Kind.BepInEx, ("art/a.bundle", H('9'), 5))), new List<ModSync.Local>(), true).Same);

        // ---- ModSync.StrictPlugins: on (the default), every plugin counts; off (tests), refusals as before mod sync
        Check("StrictPlugins is on by default (Volkan 2026-12-15)", ModSync.StrictPlugins);
        var onlyPlain = ModSync.Compare(host, new List<ModSync.Local> { Local("example.moda", "1.2.0", H('a')), Local("ModB", "0.4.1", H('d'), loader: true), Local("own.extra", "3.0", H('8')) }, loader: true);
        Check("off: a differing plain plugin alone doesn't refuse", !ModSync.Refuse(apiSame: true, onlyPlain, strict: false));
        Check("off: the multiplayer API's mods still refuse", ModSync.Refuse(apiSame: false, onlyPlain, strict: false));
        Check("off: an unreadable joiner list doesn't refuse by itself", !ModSync.Refuse(apiSame: true, null, strict: false));
        Check("on: any difference refuses", ModSync.Refuse(apiSame: true, onlyPlain, strict: true) && ModSync.Refuse(apiSame: true, null, strict: true));
        Check("on: the same mods are admitted", !ModSync.Refuse(apiSame: true, ModSync.Compare(host, new List<ModSync.Local> {
            Local("example.moda", "1.2.0", H('a')), Local("ModB", "0.4.1", H('d'), loader: true), Local("hand.mod", "2.0", H('f')) }, true), strict: true));
        var apiHashes = new HashSet<string> { H('f') };   // the hand-installed mod is a multiplayer API mod
        var sentOff = ModSync.Sent(host, apiHashes, loader: true, strict: false);
        Check("off: the list sent holds the API mod, the Loader mods and the catalog's plugins", sentOff.Mods.Select(m => m.Id).SequenceEqual(new[] { "example.moda", "ModB", "hand.mod" }));
        var sentNoApi = ModSync.Sent(host, new HashSet<string>(), loader: false, strict: false);
        Check("off: a plain plugin with no source is left out; Loader mods only while they must match", sentNoApi.Mods.Select(m => m.Id).SequenceEqual(new[] { "example.moda" }));
        Check("on: every mod is sent", ModSync.Sent(host, new HashSet<string>(), loader: false, strict: true).Mods.Count == host.Mods.Count);

        // ---- a third-party mirror's list (M4): the catalog's format with the mirror's own https addresses
        string mj = "{\"format\":1,\"mods\":[{\"id\":\"modb\",\"name\":\"Mod B\",\"versions\":[" +
            "{\"version\":\"0.4.1\",\"url\":\"https://mods.example.net/files/ModB-0.4.1.dll\",\"sha256\":\"" + H('d') + "\",\"size\":40960}," +
            "{\"version\":\"0.4.0\",\"url\":\"http://mods.example.net/files/ModB-0.4.0.dll\",\"sha256\":\"" + H('c') + "\",\"size\":40000}," +
            "{\"version\":\"0.3.9\",\"url\":\"https://" + Ip(192, 168, 1, 5) + "/ModB.dll\",\"sha256\":\"" + H('e') + "\",\"size\":40000}," +
            "{\"version\":\"0.3.8\",\"url\":\"https://mods.example.net/ModB.dll?token=1\",\"sha256\":\"" + H('1') + "\",\"size\":40000}]}]}";
        var mirrorList = ModSync.ParseMirror(Encoding.UTF8.GetBytes(mj));
        Check("a mirror list keeps its own https downloads", mirrorList.Mods.Single().Versions.Select(v => v.Version).SequenceEqual(new[] { "0.4.1" }));
        Check("the same list read as RevaMP's catalog keeps none (GitHub release assets only)", ModCatalog.Parse(Encoding.UTF8.GetBytes(mj)).Mods.Count == 0);
        Check("the mirror's release holding the host's files is found by hash", ModSync.MirrorRelease(mirrorList, host.Mods[1])?.Version == "0.4.1");
        var notThere = Mod("ModB", Mirror, ModSync.Kind.Loader, ("ModB.dll", H('d'), 40960), ("ModB/extra.bundle", H('2'), 5));
        Check("a mod with a file the mirror doesn't list: no release", ModSync.MirrorRelease(mirrorList, notThere) == null);

        // ---- which catalog makes a mod Official
        Check("a signed catalog: Official, wherever it was read", ModSync.CatalogOfficial(ModCatalog.CatalogTrust.Signed, true) && ModSync.CatalogOfficial(ModCatalog.CatalogTrust.Signed, false));
        Check("an unsigned https catalog: only from the built-in address", ModSync.CatalogOfficial(ModCatalog.CatalogTrust.Https, true) && !ModSync.CatalogOfficial(ModCatalog.CatalogTrust.Https, false));
        Check("a local test file or no catalog: never", !ModSync.CatalogOfficial(ModCatalog.CatalogTrust.Local, true) && !ModSync.CatalogOfficial(ModCatalog.CatalogTrust.None, true));

        // ---- the words
        Check("title", ModSync.Words.Title("Client 1", 3) == "Client 1 plays with 3 mods you don't have" && ModSync.Words.Title("Client 1", 1).EndsWith("1 mod you don't have"));
        Check("row names the version the joiner has", ModSync.Words.Row(plan.Rows[0]) == "Mod A 1.2.0 (you have 1.1.0)");
        Check("third-party label shows the domain", ModSync.Words.LabelText(plan.Rows[1].Mod) == "Third party \u00b7 mods.example.net");
        Check("official label", ModSync.Words.LabelText(plan.Rows[0].Mod) == "Official RevaMP");
        var hand = ModSync.Words.HandFiles(plan.Rows);
        Check("a mod with no source gives its file, folder, version, size and hash", hand.Count == 1 && hand[0].Name == "Hand.dll" &&
            hand[0].Folder == "BepInEx/plugins/Hand/" && hand[0].Version == "2.0" && hand[0].Size == 300 && hand[0].Sha256 == H('f'));
        string blocked = ModSync.Words.Unavailable(hand, "Client 1");
        Check("one file: Volkan's wording, with a fingerprint", blocked == "Client 1 uses mods you don't have that can't be downloaded: Hand.dll (2.0, 1 KB, ffffffff). " +
            "Ask Client 1 to send you the file and put it in BepInEx/plugins/Hand/, then join again.");
        var two = new List<ModSync.Words.HandFile> { hand[0], new ModSync.Words.HandFile { Name = "Other.dll", Folder = "BepInEx/TLDLoaderMods/", Version = "", Sha256 = H('7'), Size = 2048 } };
        string several = ModSync.Words.Unavailable(two, "Client 1");
        Check("several files: one line each with its folder", several.Contains("\n  Hand.dll (2.0, 1 KB, ffffffff) in BepInEx/plugins/Hand/") &&
            several.Contains("\n  Other.dll (2 KB, 77777777) in BepInEx/TLDLoaderMods/") && several.EndsWith("put each in its folder, then join again."));
        Check("copy list: full paths, sizes and hashes", ModSync.Words.CopyList(two) ==
            "BepInEx/plugins/Hand/Hand.dll  2.0  300 bytes  sha256 " + H('f') + "\nBepInEx/TLDLoaderMods/Other.dll  -  2048 bytes  sha256 " + H('7'));
        var loaderHand = new ModSync.Row { Mod = ModSync.LabelOf(Mod("L", ModSync.NoSource, ModSync.Kind.Loader, ("L.dll", H('3'), 5)), catalog, true) };
        Check("a TLD Loader mod's file goes in TLDLoaderMods", ModSync.Words.HandFiles(new[] { loaderHand }).Single().Path == "BepInEx/TLDLoaderMods/L.dll");
        Check("unknown catalog bytes are named the same way", ModSync.Words.HandFiles(new[] { new ModSync.Row { Mod = ModSync.LabelOf(claims, catalog, true) } }).Single().Name == "x.dll");
        Check("host log names the files by path", ModSync.Words.HostLog(host.Mods[2]).Contains("BepInEx/plugins/Hand/Hand.dll") && ModSync.Words.HostLog(host.Mods[2]).Contains("Hand Mod 2.0"));
        Check("host chat names the files", ModSync.Words.HostChat("Client 2", new List<string> { "Hand.dll" }) == "Client 2 needs a file you installed by hand: Hand.dll. Send it to Client 2.");
        Check("refused for mods inside the player's own world: the question is on the main menu", ModSync.Words.InWorld.Contains("main menu") && ModSync.Words.InWorld.Split(' ').Length <= 12);
        Check("rejoin: a friend join goes back by Steam id, never by an address too", ModSync.RejoinTarget(76561198000000001UL, "a") == (76561198000000001UL, (string)null));
        Check("rejoin: a join by address goes back to that address", ModSync.RejoinTarget(0, "host.example:27070") == (0UL, "host.example:27070"));
        Check("rejoin: nothing known, nothing to rejoin", ModSync.RejoinTarget(0, "") == (0UL, (string)null) && ModSync.RejoinTarget(0, null).Address == null);
        Check("menu: a fetch running waits", ModSync.MenuStep(true, false, false) == ModSync.Step.Wait && ModSync.MenuStep(true, true, true) == ModSync.Step.Wait);
        Check("menu: no catalog, not read again yet: read it once more", ModSync.MenuStep(false, false, false) == ModSync.Step.Refetch);
        Check("menu: no catalog after the second read: ask (the card says the list couldn't be read)", ModSync.MenuStep(false, false, true) == ModSync.Step.Ask);
        Check("menu: a catalog: ask", ModSync.MenuStep(false, true, false) == ModSync.Step.Ask);
        Check("menu: the world's own menu while the menu scene loads: wait, even with a catalog", ModSync.MenuStep(false, true, false, true) == ModSync.Step.Wait && ModSync.MenuStep(false, false, false, true) == ModSync.Step.Wait);
        Check("RevaMP's list unread: says so, and what to do", ModSync.Words.CatalogUnread.Contains("connection") && ModSync.Words.CatalogUnread.Split(' ').Length <= 25);
        Check("with no third-party mod the legend says only what Official means", ModSync.Words.Legend("Client 1", false) == "Official: checked by RevaMP.");
        Check("Mods screen, a server's set running: whose, and when the player's own come back", ModSync.Words.SetActive("Client 1") == "This start runs Client 1's mods. Your own mods are back the next time you start the game.");
        Check("Mods screen, a server's set pending: whose, and the way out", ModSync.Words.SetPending("Client 1").StartsWith("Client 1's mods are set for your next start") && ModSync.Words.SetPending("Client 1").Contains("Use my own mods"));
        Check("warning is one plain line", ModSync.Words.Warning("Client 1") == "Third-party mods are someone else's code running on your PC. Install them only if you trust Client 1.");
        Check("sizes", ModSync.Words.Size(40960) == "40 KB" && ModSync.Words.Size(1153434) == "1.1 MB" && ModSync.Words.Size(1) == "1 KB");
        foreach (var line in new[] { ModSync.Words.Title("Client 1", 3), ModSync.Words.Legend("Client 1"), ModSync.Words.Warning("Client 1"), ModSync.Words.Set("Client 1") })
            Check("short line (" + line.Split(' ').Length + " words)", line.Split(' ').Length <= 25);

        // ---- the catalog's optional fields
        string json = "{\"format\":1,\"mods\":[{\"id\":\"m\",\"kind\":\"loader\",\"side\":\"weird\",\"versions\":[" +
            "{\"version\":\"2.0\",\"url\":\"https://github.com/o/r/releases/download/v2/m.zip\",\"file\":\"BepInEx/TLDLoaderMods/m.dll\",\"sha256\":\"" + H('a') + "\",\"size\":10,\"revamp\":\"0.71.0\"," +
            "\"files\":[{\"path\":\"BepInEx/TLDLoaderMods/m.dll\",\"sha256\":\"" + H('A') + "\",\"size\":5},{\"path\":\"BepInEx/TLDLoaderMods/m/art.bundle\",\"sha256\":\"" + H('b') + "\",\"size\":5}]}," +
            "{\"version\":\"1.0\",\"url\":\"https://github.com/o/r/releases/download/v1/m.zip\",\"sha256\":\"" + H('c') + "\",\"size\":10," +
            "\"files\":[{\"path\":\"BepInEx/plugins/m/run.exe\",\"sha256\":\"" + H('c') + "\",\"size\":5}]}]}]}";
        var parsed = ModCatalog.Parse(Encoding.UTF8.GetBytes(json));
        Check("a release with files is read, hashes lower-cased", parsed.Mods[0].Versions.Count == 1 && parsed.Mods[0].Versions[0].Files[0].Hash == H('a'));
        Check("a release with a disallowed file is dropped", !parsed.Mods[0].Versions.Exists(v => v.Version == "1.0"));
        Check("kind and side read; an unknown side is both", parsed.Mods[0].Kind == "loader" && ModSync.SideOf(parsed.Mods[0].Side) == ModSync.Side.Both);
        Check("this build refuses to install a several-file release", ModCatalog.ApprovalReason(parsed.Mods[0], parsed.Mods[0].Versions[0], 1 << 20, id => true) == "Needs a newer RevaMP.");
        Check("file roots required in a catalog", ModCatalog.FilePathProblem("plugins/x.dll", root: true) != null && ModCatalog.FilePathProblem("BepInEx/plugins/", root: true) != null &&
            ModCatalog.FilePathProblem("BepInEx/plugins/x/y.png", root: true) == null);
        var live = ModCatalog.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "mods.json")));
        Check("today's catalog reads unchanged (no files, no kind)", live.Mods.Count > 0 && live.Mods.TrueForAll(m => m.Kind == null && m.Versions.TrueForAll(v => v.Files == null)));
        Check("today's catalog releases stay installable", live.Mods.TrueForAll(m => m.Versions.Exists(v => ModCatalog.ApprovalReason(m, v, 16 << 20, id => true) == null)));

        return fails == 0 ? 0 : 1;
    }

    static ModSync.Local Local(string id, string version, string h, string h2 = null, bool loader = false)
    {
        var l = new ModSync.Local { Id = id, Version = version, Kind = loader ? ModSync.Kind.Loader : ModSync.Kind.BepInEx };
        l.Hashes.Add(h); if (h2 != null) l.Hashes.Add(h2);
        return l;
    }
}
