using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TLDRevamp.Net;

// Mod sync M2 (docs/plans/MOD-SYNC-PLAN.md): the content store, a server's set built from it, and the preloader's switch
// (for one start only, journalled), on a stand-in BepInEx folder. A crash is tried after every single move, both ways.
static class ModSetsTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static readonly List<string> Log = new List<string>();

    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    static string Sha(string s) => ModCatalog.Sha256(B(s));
    static void Write(string root, string rel, string text)
    {
        string f = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text);
    }

    /// Every file under the live folders (or a set's), relative path and content: what a start would load.
    static string Snap(string dir)
    {
        if (!Directory.Exists(dir)) return "";
        return string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => f.Substring(dir.Length + 1).Replace('\\', '/') + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));
    }
    static string Live(string bep) => Snap(Path.Combine(bep, "plugins")) + "\n--\n" + Snap(Path.Combine(bep, "TLDLoaderMods"));

    /// A player's game: RevaMP, own plugins (one with a data file), the mod browser's managed folder, a loose DLL, a
    /// TLD Loader mod and what it wrote.
    static string Game()
    {
        string bep = Path.Combine(Path.GetTempPath(), "modsets-" + Guid.NewGuid().ToString("N"), "BepInEx");
        Write(bep, "plugins/TLDRevamp/TLDRevamp.dll", "revamp");
        Write(bep, "plugins/Mine1/Mine1.dll", "mine1");
        Write(bep, "plugins/Mine1/settings.json", "{}");
        Write(bep, "plugins/TLDRevampMods/managed-1.0.dll", "managed");
        Write(bep, "plugins/loose.dll", "loose");
        Write(bep, "TLDLoaderMods/Own.dll", "own");
        Write(bep, "TLDLoaderMods/Logs/own.log", "log");
        Directory.CreateDirectory(ModSets.Dir(bep));
        return bep;
    }

    static ModSync.HostList Host()
    {
        var h = new ModSync.HostList { Host = "Client 1" };
        var a = new ModSync.Mod { Id = "example.moda", Name = "Mod A", Version = "1.2.0", Source = ModSync.FromCatalog };
        a.Files.Add(new ModSync.File { Path = "ModA/ModA.dll", Sha256 = Sha("moda"), Size = 4 });
        a.Files.Add(new ModSync.File { Path = "ModA/moda.bundle", Sha256 = Sha("art"), Size = 3 });
        var b = new ModSync.Mod { Id = "ModB", Name = "Mod B", Version = "0.4.1", Kind = ModSync.Kind.Loader, Source = "https://mods.example.net/m.json" };
        b.Files.Add(new ModSync.File { Path = "ModB.dll", Sha256 = Sha("modb"), Size = 4 });
        h.Mods.Add(a); h.Mods.Add(b);
        return h;
    }

    static void Store(string bep) { foreach (var s in new[] { "moda", "art", "modb" }) ModSets.Put(bep, Sha(s), B(s)); }

    static int Main()
    {
        // ---- nothing to do without the folder
        string bare = Path.Combine(Path.GetTempPath(), "modsets-" + Guid.NewGuid().ToString("N"), "BepInEx");
        Write(bare, "plugins/Mine1/Mine1.dll", "mine1");
        var r0 = ModSets.Startup(bare, Log.Add);
        Check("no revamp-mods folder: nothing moves", r0.Moves == 0 && r0.From == null && File.Exists(Path.Combine(bare, "plugins/Mine1/Mine1.dll")));

        // ---- the store
        string bep = Game();
        string mine = Live(bep);
        bool threw = false; try { ModSets.Put(bep, Sha("moda"), B("tampered")); } catch (InvalidDataException) { threw = true; }
        Check("bytes that don't match the host's hash are never stored", threw && !ModSets.Stored(bep, Sha("moda")));
        Store(bep);
        Check("stored under their hashes", ModSets.StoredHashes(bep).SetEquals(new[] { Sha("moda"), Sha("art"), Sha("modb") }));
        ModSets.Put(bep, Sha("moda"), B("moda"));
        Check("storing again is harmless", ModSets.StoredHashes(bep).Count == 3);

        // ---- building a set
        var host = Host();
        string name = ModSets.Build(bep, host, "Client 1");
        Check("set named from its content", ModSets.ValidName(name) && name.StartsWith("s-"));
        Check("the same mods in another order: the same set", ModSets.NameOf(new ModSync.HostList { Host = "x", Mods = { host.Mods[1], host.Mods[0] } }) == name);
        var other = Host(); other.Mods[0].Files[0].Sha256 = Sha("other");
        Check("other bytes: another set", ModSets.NameOf(other) != name);
        Check("the set holds every file, in plugins/ and TLDLoaderMods/", Snap(ModSets.SetDir(bep, name)).Contains("plugins/ModA/moda.bundle=art") &&
            Snap(ModSets.SetDir(bep, name)).Contains("TLDLoaderMods/ModB.dll=modb") && ModSets.HostOf(bep, name) == "Client 1");
        Check("built again: reused, nothing left building", ModSets.Build(bep, host, "Client 1") == name && !Directory.Exists(ModSets.SetDir(bep, name) + ".building"));
        Check("building leaves the live mods alone", Live(bep) == mine);
        var missing = Host(); missing.Mods[0].Files[1].Sha256 = Sha("not stored");
        string why = ""; try { ModSets.Build(bep, missing, "Client 1"); } catch (InvalidDataException e) { why = e.Message; }
        Check("a file not downloaded yet: refused, naming the mod", why.Contains("Mod A") && why.Contains("moda.bundle"));
        foreach (var bad in new[] { "TLDRevamp/TLDRevamp.dll", "TLDRevampMods/x.dll", "tldrevamp/x.dll" })
        {
            var evil = Host(); evil.Mods[0].Files[0].Path = bad; ModSets.Put(bep, evil.Mods[0].Files[0].Sha256, B("moda"));
            bool refused = false; try { ModSets.Build(bep, evil, "Client 1"); } catch (InvalidDataException) { refused = true; }
            Check("a server's mod can't go in RevaMP's own folders: " + bad, refused);
        }

        // ---- the switch: the server's set for one start, then the player's own again
        ModSets.Pend(bep, name);
        var r1 = ModSets.Startup(bep, Log.Add);
        string server = Live(bep);
        Check("pending set in place, RevaMP untouched", r1.From == ModSets.Mine && r1.To == name && ModSets.Active(bep) == name &&
            server == "ModA/ModA.dll=moda\nModA/moda.bundle=art\nTLDRevamp/TLDRevamp.dll=revamp\n--\nModB.dll=modb");
        Check("the player's own mods wait in sets/mine, with what they wrote", Snap(ModSets.SetDir(bep, "mine")).Contains("TLDLoaderMods/Logs/own.log=log") &&
            Snap(ModSets.SetDir(bep, "mine")).Contains("plugins/TLDRevampMods/managed-1.0.dll=managed"));
        Check("pending is used once", !File.Exists(Path.Combine(ModSets.Dir(bep), "pending.txt")));
        Write(bep, "plugins/ModA/runtime.log", "wrote while running");   // the host's mod writes a file while it runs
        var r2 = ModSets.Startup(bep, Log.Add);
        Check("the next start: the player's own mods, exactly as before", r2.To == ModSets.Mine && ModSets.Active(bep) == ModSets.Mine && Live(bep) == mine);
        Check("what the server's mod wrote stays with its set", Snap(ModSets.SetDir(bep, name)).Contains("plugins/ModA/runtime.log=wrote while running"));
        var r3 = ModSets.Startup(bep, Log.Add);
        Check("a start with nothing pending changes nothing", r3.Moves == 0 && Live(bep) == mine);
        ModSets.Pend(bep, name); ModSets.Startup(bep, Log.Add);
        Check("joining the same friend again reuses the set, with its file", Snap(Path.Combine(bep, "plugins")).Contains("ModA/runtime.log=wrote while running"));
        ModSets.Startup(bep, Log.Add);
        Check("and back again", Live(bep) == mine);

        // ---- a crash after every single move, both ways: the next start finishes the switch
        int total = ModSets.Startup(Fresh(out string probe, out string pname), Log.Add).Moves;   // count the moves of one switch
        Check("a switch is journalled file by file: 6 of the player's files out, 3 of the host's in (" + total + " moves)", total == 9);
        for (int k = 0; k < total; k++)
        {
            string g = Fresh(out string ownLive, out string n);
            var crashed = ModSets.Startup(g, Log.Add, stopAfter: k);
            Check($"switch in, crash after {k}: journal kept, pending kept", File.Exists(Path.Combine(ModSets.Dir(g), "journal.txt")) && File.Exists(Path.Combine(ModSets.Dir(g), "pending.txt")));
            var after = ModSets.Startup(g, Log.Add);
            bool inOk = after.Replayed && ModSets.Active(g) == n && Snap(Path.Combine(g, "plugins")).Contains("ModA/ModA.dll=moda") && !Snap(Path.Combine(g, "plugins")).Contains("Mine1");
            var back = ModSets.Startup(g, Log.Add, stopAfter: k);
            var done = ModSets.Startup(g, Log.Add);
            Check($"crash after move {k}: the next start finishes it, and the way back survives one too", inOk && ModSets.Active(g) == ModSets.Mine && Live(g) == ownLive);
        }

        // ---- leftovers and refusals
        string g2 = Fresh(out string own2, out string n2);
        ModSets.Startup(g2, Log.Add);                                   // the server's set is live
        Write(ModSets.SetDir(g2, n2), "plugins/stray.dll", "stray");    // a hand edit leaves a file where its files go back
        ModSets.Startup(g2, Log.Add);
        Check("leftovers never block the way back to the player's own mods", ModSets.Active(g2) == ModSets.Mine && Live(g2) == own2 &&
            Directory.GetDirectories(ModSets.SetDir(g2, n2)).Any(d => d.Contains("plugins.stale-")));
        File.WriteAllText(Path.Combine(ModSets.Dir(g2), "pending.txt"), "s-0123456789abcdef");
        var r4 = ModSets.Startup(g2, Log.Add);
        Check("a pending set that doesn't exist: the player's own mods, said in the log", r4.Moves == 0 && Live(g2) == own2 && Log.Exists(l => l.Contains("not found")));
        File.WriteAllText(Path.Combine(ModSets.Dir(g2), "pending.txt"), "../../evil");
        Check("a pending name that isn't a set name is ignored", ModSets.Startup(g2, Log.Add).Moves == 0 && Live(g2) == own2);
        string g3 = Fresh(out string own3, out string n3);
        Write(ModSets.SetDir(g3, n3), "plugins/TLDRevamp/TLDRevamp.dll", "replaced");   // a hand-made set that would replace RevaMP
        var r5 = ModSets.Startup(g3, Log.Add);
        Check("a set that would overwrite RevaMP is refused, nothing moved", r5.Refused != null && r5.Moves == 0 && Live(g3) == own3 &&
            File.ReadAllText(Path.Combine(g3, "plugins/TLDRevamp/TLDRevamp.dll")) == "revamp");
        Check("a refused set isn't tried at every start", !File.Exists(Path.Combine(ModSets.Dir(g3), "pending.txt")));

        // ---- keeping it small: old downloads and old server sets go, the live and pending ones never
        string g4 = Game(); Store(g4);
        var now = DateTime.UtcNow;
        string big = new string('x', 1000);
        for (int i = 0; i < 3; i++)   // three big downloads, oldest first, made to look over the limit by their dates only
        {
            string sha = Sha(big + i); ModSets.Put(g4, sha, B(big + i));
            File.SetLastWriteTimeUtc(ModSets.StoreFile(g4, sha), now.AddDays(-10 + i));
        }
        Check("a store under the limit is left alone", ModSets.Trim(g4) == null && ModSets.StoredHashes(g4).Count == 6);
        var names = new List<string>();
        for (int i = 0; i < ModSets.MaxServerSets + 3; i++)
        {
            var h = Host(); h.Mods[0].Files[1].Sha256 = Sha("art" + i); ModSets.Put(g4, Sha("art" + i), B("art" + i));
            string n = ModSets.Build(g4, h, "Client " + i); names.Add(n);
            File.SetLastWriteTimeUtc(Path.Combine(ModSets.SetDir(g4, n), "set.txt"), now.AddHours(-100 + i));
        }
        ModSets.Pend(g4, names[0]);                          // the oldest one is pending for the next start: it stays
        Directory.CreateDirectory(ModSets.SetDir(g4, "s-1111111111111111") + ".building");
        string line = ModSets.Trim(g4);
        var left = Directory.GetDirectories(Path.Combine(ModSets.Dir(g4), "sets")).Select(Path.GetFileName).ToList();
        Check("at most " + ModSets.MaxServerSets + " server sets plus the pending one, the newest kept", left.Count(n => n.StartsWith("s-")) == ModSets.MaxServerSets + 1 &&
            left.Contains(names[0]) && left.Contains(names.Last()) && !left.Contains(names[1]));
        Check("half-built leftovers go", !left.Any(n => n.EndsWith(".building")));
        Check("the player is told in one plain line", line != null && line.StartsWith("Removed ") && line.Contains("server mod set") && line.EndsWith("."));

        // ---- the rejoin marker: once, only in the set's own start, before it expires, never a password
        string g5 = Fresh(out string own5, out string n5);
        ModSets.WriteRejoin(g5, n5, 76561190000000001UL, null, now);
        Check("the marker holds no password", !File.ReadAllText(Path.Combine(ModSets.Dir(g5), "rejoin.txt")).Contains("pass"));
        Check("read in the player's own start: not used, and gone", !ModSets.TakeRejoin(g5, now, out _, out _) && !File.Exists(Path.Combine(ModSets.Dir(g5), "rejoin.txt")));
        ModSets.WriteRejoin(g5, n5, 76561190000000001UL, null, now);
        ModSets.Startup(g5, Log.Add);                         // the server's set is live now
        Check("read in the set's start: the host to join", ModSets.TakeRejoin(g5, now.AddMinutes(5), out ulong sid, out string addr) && sid == 76561190000000001UL && addr == null);
        Check("only once", !ModSets.TakeRejoin(g5, now.AddMinutes(5), out _, out _));
        ModSets.WriteRejoin(g5, n5, 0, "mods.example.net:27070", now);
        Check("too late: not used", !ModSets.TakeRejoin(g5, now.AddMinutes(ModSets.RejoinMinutes + 1), out _, out _));
        ModSets.WriteRejoin(g5, n5, 76561190000000001UL, null, now, "join-code:1a0b1");
        Check("joined by code: the ticket comes back with the host", ModSets.TakeRejoin(g5, now, out sid, out _, out string ticket) && sid == 76561190000000001UL && ticket == "join-code:1a0b1");
        ModSets.WriteRejoin(g5, n5, 76561190000000001UL, null, now, "hunter2");
        Check("a password is never written", !File.ReadAllText(Path.Combine(ModSets.Dir(g5), "rejoin.txt")).Contains("hunter2") && ModSets.TakeRejoin(g5, now, out _, out _, out ticket) && ticket == null);
        bool smuggled = true; try { ModSets.WriteRejoin(g5, n5, 0, "a\nsteam 1", now); } catch (ArgumentException) { smuggled = false; }
        Check("an address can't smuggle a second line", !smuggled);

        return fails == 0 ? 0 : 1;
    }

    /// A player's game with the host's set built and pending.
    static string Fresh(out string ownLive, out string name)
    {
        string g = Game(); ownLive = Live(g); Store(g);
        name = ModSets.Build(g, Host(), "Client 1"); ModSets.Pend(g, name);
        return g;
    }
}
