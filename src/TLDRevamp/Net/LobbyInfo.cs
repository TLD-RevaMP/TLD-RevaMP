using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TLDRevamp.Net
{
    /// Who can find and join a hosted game (asked 2026-12-22). A join code always works, whichever is chosen.
    public enum Visibility : byte
    {
        Private = 0,       // listed nowhere: only with the join code
        FriendsOnly = 1,   // Steam friends see it and get in; others only with the join code
        Public = 2,        // in everybody's game browser
    }

    /// One line of the game browser: what a public host writes to its Steam lobby and what a browser reads from it.
    /// Everything read here was written by a stranger's game: lengths, numbers and names are checked, and a listing that
    /// doesn't add up is dropped. No game, Unity or Steam types: tools/unit/LobbyInfoTest.cs runs it offline.
    public sealed class LobbyInfo
    {
        /// Only lobbies with this key are RevaMP games; the game's own lobbies share the same Steam list.
        public const string Key = "tldrevamp", KeyValue = "1";
        public const int MaxName = 32, MaxVersion = 40, MaxPlace = 512, MaxPlayersEver = 250;

        public ulong HostId;
        public string HostName = "", Version = "", Mode = "", Place = "";
        public string GameVersion = "";   // only for the game's own list; never read back
        public int Players, Max, Protocol, Mods;
        public bool Locked, Hardcore;

        // the browser's own knowledge, never read from the lobby
        public bool Friend;
        public int PingMs = -1;   // Steam's estimate, -1 unknown

        public bool Full => Players >= Max;

        public Dictionary<string, string> Write() => new Dictionary<string, string>
        {
            [Key] = KeyValue,
            ["rv_host"] = HostId.ToString(CultureInfo.InvariantCulture),
            ["rv_name"] = CleanName(HostName),
            ["rv_version"] = Clip(Version, MaxVersion),
            ["rv_protocol"] = Num(Protocol),
            ["rv_players"] = Num(Players),
            ["rv_max"] = Num(Max),
            ["rv_locked"] = Locked ? "1" : "0",
            ["rv_hardcore"] = Hardcore ? "1" : "0",
            ["rv_mode"] = Clip(Mode, 16),
            ["rv_mods"] = Num(Mods),
            ["rv_place"] = Clip(Place, MaxPlace),
            // the game's own lobby list shows these to players without RevaMP, who can't get in: its map column says why
            // before they click (asked 2026-12-22: the games stay visible there). The lock asks before it lets them try.
            ["name"] = "[RevaMP] " + CleanName(HostName),
            ["map"] = "Needs RevaMP",
            ["version"] = Clip(GameVersion, MaxVersion),   // the game's, as in every other line there: it is the same game
            ["password"] = "1",
        };

        /// Null: not a RevaMP game, or a listing that makes no sense.
        public static LobbyInfo Read(Func<string, string> get)
        {
            if (get(Key) != KeyValue) return null;
            if (!ulong.TryParse(get("rv_host"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong host) || !JoinCode.Joinable(host)) return null;
            if (!Int(get("rv_protocol"), 1, ushort.MaxValue, out int protocol) || !Int(get("rv_players"), 1, MaxPlayersEver, out int players) ||
                !Int(get("rv_max"), 1, MaxPlayersEver, out int max) || players > max) return null;
            string version = get("rv_version") ?? "";
            if (version.Length == 0 || version.Length > MaxVersion || !Plain(version)) return null;
            string mode = get("rv_mode") ?? "", place = get("rv_place") ?? "";
            string name = CleanName(get("rv_name"));
            return new LobbyInfo
            {
                HostId = host, HostName = name.Length > 0 ? name : "Player", Version = version, Protocol = protocol, Players = players, Max = max,
                Locked = get("rv_locked") == "1", Hardcore = get("rv_hardcore") == "1", Mode = mode.Length <= 16 && Plain(mode) ? mode : "",
                Mods = Int(get("rv_mods"), 0, 999, out int mods) ? mods : 0, Place = place.Length <= MaxPlace && Plain(place) ? place : "",
            };
        }

        /// One host once (a lobby left by a crash can still be listed beside the new one: the last one read counts), the ones this game can
        /// join first, friends before strangers, then by ping, then the fuller game. The search looks at names.
        public static List<LobbyInfo> Arrange(IEnumerable<LobbyInfo> all, int myProtocol, string myVersion, ulong me, string search = null, bool onlyJoinable = false)
        {
            var byHost = new Dictionary<ulong, LobbyInfo>();
            foreach (var l in all) if (l != null && l.HostId != me) byHost[l.HostId] = l;
            var list = new List<LobbyInfo>();
            search = (search ?? "").Trim();
            foreach (var l in byHost.Values)
            {
                if (search.Length > 0 && l.HostName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (onlyJoinable && !l.Joinable(myProtocol, myVersion)) continue;
                list.Add(l);
            }
            list.Sort((a, b) =>
            {
                int c = b.Joinable(myProtocol, myVersion).CompareTo(a.Joinable(myProtocol, myVersion));
                if (c == 0) c = b.Friend.CompareTo(a.Friend);
                if (c == 0) c = (a.PingMs < 0 ? int.MaxValue : a.PingMs).CompareTo(b.PingMs < 0 ? int.MaxValue : b.PingMs);
                if (c == 0) c = b.Players.CompareTo(a.Players);
                if (c == 0) c = string.Compare(a.HostName, b.HostName, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : a.HostId.CompareTo(b.HostId);
            });
            return list;
        }

        public bool Compatible(int myProtocol, string myVersion) => JoinChecks.LobbyCompatible(Protocol, Version, myProtocol, myVersion);
        public bool Joinable(int myProtocol, string myVersion) => !Full && Compatible(myProtocol, myVersion);

        /// May this account in without the join code? A public game takes everyone, a friends-only one the host's Steam
        /// friends. byAddress: joined by IP (LAN, dedicated servers), where knowing the address has always been the key;
        /// a private game still asks for the code.
        public static bool LetsIn(Visibility v, bool isFriend, bool byAddress) =>
            v == Visibility.Public || v == Visibility.FriendsOnly && (isFriend || byAddress);

        /// A name from outside: one line, no rich text, no control or direction characters, at most MaxName.
        public static string CleanName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (sb.Length >= MaxName) break;
                var k = char.GetUnicodeCategory(c);
                if (k == UnicodeCategory.Control || k == UnicodeCategory.Format || k == UnicodeCategory.LineSeparator || k == UnicodeCategory.ParagraphSeparator) continue;
                sb.Append(c == '<' ? '‹' : c == '>' ? '›' : c);
            }
            if (sb.Length > 0 && char.IsHighSurrogate(sb[sb.Length - 1])) sb.Length--;
            return sb.ToString().Trim();
        }

        static bool Plain(string s) { foreach (char c in s) if (c < ' ' || c > '~' || c == '<' || c == '>') return false; return true; }
        static string Clip(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n);
        static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
        static bool Int(string s, int min, int max, out int n) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= min && n <= max;
    }
}
