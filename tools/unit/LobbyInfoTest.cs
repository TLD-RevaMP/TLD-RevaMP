using System;
using System.Collections.Generic;
using System.Linq;
using TLDRevamp.Net;

/// The game browser offline: a listing written and read back, listings from strangers that lie, the order, who gets in.
static class LobbyInfoTest
{
    static int _pass, _fail;
    static void Check(string what, bool ok) { if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL  " + what); } }
    const ulong Base = 76561197960265728UL;
    static LobbyInfo Host(ulong n, string name = "client 1", int players = 2, int max = 16, string version = "0.71.0", int protocol = 66, int ping = -1, bool friend = false) =>
        new LobbyInfo { HostId = Base + n, HostName = name, Version = version, Protocol = protocol, Players = players, Max = max, PingMs = ping, Friend = friend };
    static LobbyInfo Back(Dictionary<string, string> d) => LobbyInfo.Read(k => d.TryGetValue(k, out var v) ? v : "");
    static LobbyInfo With(string key, string value) { var d = Host(5).Write(); d[key] = value; return Back(d); }

    static int Main()
    {
        var full = Host(5); full.Locked = true; full.Hardcore = true; full.Mode = "1,0,2"; full.Mods = 14; full.Place = "fra=12+1,ams=20+2";
        var b = Back(full.Write());
        Check("everything comes back", b != null && b.HostId == full.HostId && b.HostName == "client 1" && b.Version == "0.71.0" && b.Protocol == 66 && b.Players == 2 && b.Max == 16
            && b.Locked && b.Hardcore && b.Mode == "1,0,2" && b.Mods == 14 && b.Place == full.Place);
        Check("what the browser finds out itself isn't read", b != null && !b.Friend && b.PingMs == -1);
        Check("the game's own list says what it is", full.Write()["name"] == "[RevaMP] client 1");

        Check("a lobby of the game's own multiplayer: not listed", LobbyInfo.Read(k => k == "name" ? "someone's lobby" : k == "version" ? "2024" : "") == null);
        foreach (var (k, v) in new[] { ("rv_host", "0"), ("rv_host", "-5"), ("rv_host", "abc"), ("rv_host", ""), ("rv_players", "0"), ("rv_players", "99"), ("rv_players", "x"), ("rv_max", "9999"),
                                       ("rv_protocol", ""), ("rv_protocol", "70000"), ("rv_version", ""), ("rv_version", new string('9', 41)), ("rv_version", "<size=90>1") })
            Check("dropped: " + k + "=" + v, With(k, v) == null);
        Check("a bad mod count or place only loses that", With("rv_mods", "-1")?.Mods == 0 && With("rv_place", new string('a', 600))?.Place == "" && With("rv_mode", "<b>")?.Mode == "");

        Check("no rich text in a name", With("rv_name", "<size=99><color=red>me")?.HostName == "‹size=99›‹color=red›me");
        Check("a name is one line, without direction marks", With("rv_name", "a\nb\u202Ec\u200B")?.HostName == "abc");
        Check("a long name is cut", With("rv_name", new string('x', 500))?.HostName.Length == LobbyInfo.MaxName);
        Check("an emoji at the cut isn't halved", !char.IsHighSurrogate(LobbyInfo.CleanName(new string('x', 31) + "😀").Last()));
        Check("the game's own list says what it needs", new LobbyInfo { HostName = "a<b>" }.Write()["map"] == "Needs RevaMP" && new LobbyInfo { HostName = "a<b>" }.Write()["name"] == "[RevaMP] a‹b›");
        Check("the game's own list shows the game's version, not RevaMP's", new LobbyInfo { Version = "0.70.2", GameVersion = "2024.11.26b_test" }.Write()["version"] == "2024.11.26b_test");
        Check("no name: Player", With("rv_name", " \n ")?.HostName == "Player");

        string Order(IEnumerable<LobbyInfo> l, string search = null, bool only = false) => string.Join(" ", LobbyInfo.Arrange(l, 66, "0.71.0", Base + 1, search, only).Select(x => x.HostName));
        var all = new[] { Host(1, "me"), Host(2, "far", ping: 200), Host(3, "near", ping: 20), Host(4, "friend", ping: 300, friend: true), Host(6, "unknown"),
                          Host(7, "full", 16, 16, ping: 5), Host(8, "old", version: "0.70.0", ping: 5) };
        Check("friends, then by ping, unknown ping, then those you can't join; never your own: " + Order(all), Order(all) == "friend near far unknown full old" || Order(all) == "friend near far unknown old full");
        Check("only the ones you can join", Order(all, only: true) == "friend near far unknown");
        Check("search by name, any case", Order(all, " NEA ") == "near" && Order(all, "zzz") == "");
        Check("one host is listed once, with the newer entry", LobbyInfo.Arrange(new[] { Host(9, "x", 1), Host(9, "x", 5) }, 66, "0.71.0", 0).Single().Players == 5);
        Check("a test build of the same release isn't refused here", Host(2, version: "0.71.0-dev.abc").Joinable(66, "0.71.0"));

        Check("public: everyone", LobbyInfo.LetsIn(Visibility.Public, false, false));
        Check("friends only: friends, and by address", LobbyInfo.LetsIn(Visibility.FriendsOnly, true, false) && LobbyInfo.LetsIn(Visibility.FriendsOnly, false, true) && !LobbyInfo.LetsIn(Visibility.FriendsOnly, false, false));
        Check("private: nobody without the code", !LobbyInfo.LetsIn(Visibility.Private, true, false) && !LobbyInfo.LetsIn(Visibility.Private, true, true));

        Console.WriteLine($"LobbyInfoTest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
