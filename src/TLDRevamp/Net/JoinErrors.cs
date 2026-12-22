using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TLDRevamp.Net
{
    /// One join failure as a player reads it: a short title, what happened and why, what they can do, and a code for
    /// bug reports. The technical part (Steam's end reason, build hashes, mod lists) is in Details and the log, never
    /// in the main text. HostLine is what the host's chat says about the refused joiner.
    public sealed class JoinError
    {
        public string Code = JoinErrors.Refused, Title = "", What = "", Fix = "", Details = "", HostLine = "";
        /// What a button on the error screen could do about it (JoinErrors.ExtraAction: the updater's
        /// "update to join" for UpdateRevamp, with Args["host"] the version to update to).
        public JoinErrors.Remedy Remedy;
        /// The player was in the host's world (kicked, the connection lost): the session ended rather than the join.
        public bool WasPlaying;
        public readonly Dictionary<string, string> Args = new Dictionary<string, string>();

        public string Arg(string key) => Args.TryGetValue(key, out var v) ? v ?? "" : "";

        /// The whole message as one text: what an older joiner reads (the Reject's reason), the chat line and the log.
        public string Text => JoinErrors.Sentence(Title) + " " + What + (Fix.Length > 0 ? " " + Fix : "") + " (" + Code + ")";

        public override string ToString() => Text;
    }

    /// A join that can't start (Steam offline, a bad address, the game's own lobby on): the screen shows its Error.
    public sealed class JoinErrorException : InvalidOperationException
    {
        public readonly JoinError Error;
        public JoinErrorException(JoinError e) : base(e.Text) { Error = e; }
    }

    /// The join-failure catalog: every way a join can fail or end, mapped to a JoinError. The wording rules for every
    /// multiplayer error screen (the mod download prompt's included): a title of a few words; one or two plain
    /// sentences on what happened; exactly what to do, with the versions and names filled in; the code last. No
    /// jargon in the main text; others' mods are named only as data from the player's own or the host's list.
    /// No game, Unity or Steam types: tools/unit/JoinErrorsTest.cs runs it offline.
    public static class JoinErrors
    {
        public enum Remedy : byte { None, UpdateRevamp, UpdateGame, VerifyGame, Mods, Password, Retry }

        // ---- the codes (stable: they go into bug reports, and from the host to the joiner)
        public const string Version = "MP-VERSION", Build = "MP-BUILD", Request = "MP-REQUEST",
            PasswordNeeded = "MP-PASSWORD", PasswordWrong = "MP-PASSWORD-WRONG", CodeOld = "MP-CODE-OLD", FriendsOnly = "MP-FRIENDS-ONLY", Full = "MP-FULL",
            Kicked = "MP-KICKED", Banned = "MP-BANNED", Identity = "MP-IDENTITY", AlreadyIn = "MP-ALREADY-IN",
            Mods = "MP-MODS", LoaderMods = "MP-LOADER-MODS",
            GameVersion = "MP-GAME-VERSION", GameFiles = "MP-GAME-FILES", WorldMods = "MP-WORLD-MODS",
            Unreached = "MP-UNREACHED", UnreachedAddress = "MP-NO-ANSWER", Blocked = "MP-BLOCKED",
            SteamOffline = "MP-STEAM-OFFLINE", SteamMissing = "MP-STEAM-MISSING", BadAddress = "MP-BAD-ADDRESS",
            GameLobby = "MP-GAME-LOBBY", HostLeft = "MP-HOST-LEFT", Lost = "MP-LOST", LostInGame = "MP-LOST-GAME",
            LoadFailed = "MP-LOAD-FAILED", MapType = "MP-MAP-TYPE", HostData = "MP-HOST-DATA",
            OldTerrain = "MP-OLD-TERRAIN", TerrainMissing = "MP-TERRAIN-MISSING", Refused = "MP-REFUSED";

        /// Every code the catalog knows, for the tests and the docs.
        public static readonly string[] All =
        {
            Version, Build, Request, PasswordNeeded, PasswordWrong, CodeOld, FriendsOnly, Full, Kicked, Banned, Identity, AlreadyIn, Mods, LoaderMods,
            GameVersion, GameFiles, WorldMods, Unreached, UnreachedAddress, Blocked, SteamOffline, SteamMissing, BadAddress,
            GameLobby, HostLeft, Lost, LostInGame, LoadFailed, MapType, HostData, OldTerrain, TerrainMissing, Refused,
        };

        public const int MaxArgs = 16, MaxArgText = 2048;

        /// One more button on the error screen for a failure, or null: its label and what it does. The updater sets it
        /// to offer "Update to join" for Remedy.UpdateRevamp (the version to update to: Args["host"]).
        public static Func<JoinError, KeyValuePair<string, Action>?> ExtraAction;

        /// The message for a code and its facts. An unknown code (a newer host's) keeps the host's own text.
        public static JoinError Make(string code, IDictionary<string, string> args = null, string hostText = null)
        {
            var e = new JoinError { Code = code ?? Refused };
            if (args != null) foreach (var kv in args) if (kv.Key != null) e.Args[kv.Key] = kv.Value ?? "";
            string host = e.Arg("host"), you = e.Arg("you"), hostName = Or(e.Arg("hostName"), "The host"), name = Or(e.Arg("name"), "A player");
            string details = e.Arg("details");
            switch (e.Code)
            {
                case Version:
                {
                    int order = CompareVersions(you, host);
                    e.Title = "Different TLD Revamp version";
                    e.What = "The host plays TLD Revamp " + Or(host, "(unknown)") + ", you have " + Or(you, "(unknown)") + ". Players can only join each other with the same version.";
                    e.Fix = order < 0 ? "Update TLD Revamp to " + host + ", then join again."
                          : order > 0 ? "Ask the host to update TLD Revamp to " + you + ", or install " + host + " yourself. Then join again."
                          : "Both install the same TLD Revamp version, then join again.";
                    e.Remedy = order < 0 ? Remedy.UpdateRevamp : Remedy.None;
                    e.HostLine = name + " couldn't join: different TLD Revamp version (they have " + Or(you, "?") + ", you " + Or(host, "?") + ").";
                    e.Details = details;
                    break;
                }
                case Build:
                    e.Title = "Different TLD Revamp build";
                    e.What = "You both have TLD Revamp " + Or(BaseVersion(host), "of the same version") + ", but different builds of it (a test build and the release, say). Different builds can't play together.";
                    e.Fix = "Both install the same download of TLD Revamp (the same release, or the same test build), then join again.";
                    e.Remedy = Remedy.UpdateRevamp;
                    e.HostLine = name + " couldn't join: another build of TLD Revamp " + Or(BaseVersion(host), "") + ".";
                    e.Details = details;
                    break;
                case Request:
                    e.Title = "Join request not understood";
                    e.What = "The host's game couldn't read your join request. That happens when the two games have very different TLD Revamp builds.";
                    e.Fix = "Both install the same TLD Revamp release" + (host.Length > 0 ? " (the host has " + host + ")" : "") + ", then join again.";
                    e.HostLine = name + "'s join request couldn't be read (another TLD Revamp build).";
                    e.Details = details;
                    break;
                case PasswordNeeded:
                    e.Title = "Password needed";
                    e.What = "This game is protected with a password.";
                    e.Fix = "Type the host's password in the password field, then press Join.";
                    e.Remedy = Remedy.Password;
                    e.HostLine = name + " tried to join without the password.";
                    break;
                case PasswordWrong:
                    e.Title = "Wrong password";
                    e.What = "The password you typed isn't the host's.";
                    e.Fix = "Check it with the host and type it again.";
                    e.Remedy = Remedy.Password;
                    e.HostLine = name + " couldn't join: wrong password.";
                    break;
                case CodeOld:
                    e.Title = "Join code no longer works";
                    e.What = "The host is playing, but this isn't their current join code. They get a new one each time they host.";
                    e.Fix = "Ask the host for the code they have now, then join again.";
                    e.HostLine = name + " couldn't join: an old join code.";
                    break;
                case FriendsOnly:
                    e.Title = "Join code needed";
                    e.What = "The host doesn't let everyone in: this game is private, or only for the host's Steam friends.";
                    e.Fix = "Ask the host for their join code, then press Join by code.";
                    e.HostLine = name + " couldn't join: your game isn't public. They need your join code.";
                    break;
                case Full:
                    e.Title = "Game is full";
                    e.What = "The host's game already has " + Or(e.Arg("max"), "the most") + " players, the most it allows.";
                    e.Fix = "Try again when someone has left.";
                    e.Remedy = Remedy.Retry;
                    e.HostLine = name + " couldn't join: the game is full.";
                    break;
                case Kicked:
                {
                    string why = e.Arg("reason");
                    e.Title = "Kicked from the game";
                    e.What = "The host removed you from this game." + (why.Length > 0 ? " Their message: \"" + why + "\"" : "");
                    e.Fix = "You can join again when the host starts a new session.";
                    e.HostLine = name + " was kicked earlier this session and can't rejoin.";
                    break;
                }
                case Banned:
                    e.Title = "Banned from this server";
                    e.What = "The host has banned you from this server.";
                    e.Fix = "Only the host can lift a ban.";
                    e.HostLine = name + " is banned and was turned away.";
                    break;
                case Identity:
                {
                    e.Title = "Steam couldn't confirm you";
                    string why = e.Arg("why");   // the host's plain reason ("Your Steam ID changed.")
                    e.What = "The host couldn't check who you are on Steam" + (why.Length > 0 ? ": " + LowerFirst(why.TrimEnd('.')) : "") + ".";
                    e.Fix = "Restart Steam and the game, make sure you are signed in, then join again.";
                    e.HostLine = name + " couldn't join: their Steam identity couldn't be checked.";
                    e.Details = details;
                    break;
                }
                case AlreadyIn:
                    e.Title = "Already in this game";
                    e.What = "Your Steam account is already playing in this game: another copy of the game, or a join that hasn't ended yet.";
                    e.Fix = "Close the other copy, or wait a few seconds, then join again.";
                    e.Remedy = Remedy.Retry;
                    e.HostLine = name + " couldn't join: their Steam account is already in the game.";
                    break;
                case Mods:
                {
                    int.TryParse(e.Arg("count"), out int count);
                    e.Title = "Mods don't match";
                    e.What = count > 0
                        ? hostName + " plays with " + count + (count == 1 ? " mod" : " mods") + " you don't have in the same version. Everyone in the game needs the same ones."
                        : hostName + " plays with mods that everyone in the game must have in the same version, and yours differ.";
                    e.Fix = "Install, update or remove the mods listed under Details (the Mods screen installs listed ones), then join again.";
                    e.Remedy = Remedy.Mods;
                    e.HostLine = name + " couldn't join: their mods differ from yours.";
                    e.Details = details;
                    break;
                }
                case LoaderMods:
                    e.Title = "TLD Loader mods don't match";
                    e.What = "The mods in your BepInEx/TLDLoaderMods folder differ from the host's. Their items only work when everyone has the same ones.";
                    e.Fix = "Install, update or remove the mods listed under Details by hand, restart the game, then join again.";
                    e.HostLine = name + " couldn't join: their TLD Loader mods differ from yours.";
                    e.Details = details;
                    break;
                case GameVersion:
                    e.Title = "Different game version";
                    e.What = "You and the host have different versions of The Long Drive, so the world would come out differently for each of you.";
                    e.Fix = "Both update the game in Steam and pick the same beta branch (game Properties, Betas), then join again.";
                    e.Remedy = Remedy.UpdateGame;
                    e.HostLine = name + " couldn't join: another version of The Long Drive.";
                    e.Details = details;
                    break;
                case GameFiles:
                    e.Title = "Game files differ";
                    e.What = "You have the same version of The Long Drive, but some of its data files differ, so the world would come out differently.";
                    e.Fix = "Both verify the game files in Steam (game Properties, Installed Files, Verify), then join again.";
                    e.Remedy = Remedy.VerifyGame;
                    e.HostLine = name + " couldn't join: their game files differ from yours.";
                    e.Details = details;
                    break;
                case WorldMods:
                    e.Title = "World mods don't match";
                    e.What = "Mods that change how the world is made differ between you and the host, so you would each see another world.";
                    e.Fix = "Both use the same ones (listed under Details), then join again.";
                    e.Remedy = Remedy.Mods;
                    e.HostLine = name + " couldn't join: mods that change the world differ.";
                    e.Details = details;
                    break;
                case Unreached:
                    e.Title = "Couldn't reach the host";
                    e.What = "Steam couldn't connect you to " + (hostName == "The host" ? "the host" : hostName) + ". They may have stopped hosting, or one of you is offline in Steam.";
                    e.Fix = "Check that they are still hosting and that both of you are online in Steam, then try again.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case UnreachedAddress:
                {
                    string addr = Or(e.Arg("address"), "that address"), port = PortOf(e.Arg("address"));
                    e.Title = "No answer from that address";
                    e.What = "Nothing answered at " + addr + ". Either no one hosts there now, or a router or firewall blocks the connection.";
                    e.Fix = "Check the address and port with the host. The host must forward UDP port " + Or(port, "27070") + " on their router and let the game through their firewall. Joining a Steam friend from the list needs neither.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                }
                case Blocked:
                    e.Title = "Network blocked the connection";
                    e.What = "Steam found the host but couldn't open a connection between you, usually because of a router, VPN or firewall.";
                    e.Fix = "Try again in a minute. If it keeps happening, turn off a VPN, or let the game through the firewall on both PCs.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case SteamOffline:
                    e.Title = "Steam is offline";
                    e.What = "Your Steam isn't connected to Steam's servers, so it can't connect you to other players.";
                    e.Fix = "Open Steam, make sure you are signed in and not in offline mode, then try again.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case SteamMissing:
                    e.Title = "Steam isn't running";
                    e.What = "Multiplayer runs through Steam, and the game couldn't reach it.";
                    e.Fix = "Start Steam and sign in, restart the game, then try again.";
                    e.Details = details;
                    break;
                case BadAddress:
                    e.Title = "That address isn't valid";
                    e.What = "\"" + e.Arg("address") + "\" isn't an address the game can connect to.";
                    e.Fix = "Type the host's IP address and port, for example 203.0.113.5:27070. Names such as myserver.com don't work here.";
                    break;
                case GameLobby:
                    e.Title = "Game's own multiplayer is on";
                    e.What = "You are in the game's built-in multiplayer lobby, and the two can't run at once.";
                    e.Fix = "Leave the game's lobby first, then join again.";
                    break;
                case HostLeft:
                    e.Title = "The host stopped";
                    e.What = (hostName == "The host" ? "The host" : hostName) + " stopped hosting or closed the game while you were joining.";
                    e.Fix = "Join again when they host again.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case Lost:
                    e.Title = "Connection lost while joining";
                    e.What = "The connection to the host dropped while their world was loading.";
                    e.Fix = "Check your internet connection, then join again.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case LostInGame:
                    e.Title = "Lost connection to the host";
                    e.What = "The connection to the host dropped. The host may have closed the game, or one of your connections failed.";
                    e.Fix = "Join again when the host is back. Your things are kept with the host.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case LoadFailed:
                    e.Title = "Joining failed while loading";
                    e.What = "Something went wrong in TLD Revamp while it loaded the host's world.";
                    e.Fix = "Join again. If it happens again, send a bug report (Ctrl+Insert) with this code.";
                    e.Remedy = Remedy.Retry;
                    e.Details = details;
                    break;
                case MapType:
                    e.Title = "Different map type";
                    e.What = "The host plays map type " + Or(host, "?") + ", you " + Or(you, "?") + ".";
                    e.Fix = "Pick the host's map type in the game mode settings, then join again.";
                    break;
                case HostData:
                    e.Title = "Host's world couldn't be read";
                    e.What = "The host's game sent world settings this copy can't read: the two games have different TLD Revamp builds.";
                    e.Fix = "Both install the same TLD Revamp release, then join again.";
                    e.Remedy = Remedy.UpdateRevamp;
                    e.Details = details;
                    break;
                case OldTerrain:
                    e.Title = "2023 terrain files needed";
                    e.What = "The host plays the old 2023 terrain, which needs the 2023 game files on your PC too.";
                    e.Fix = "Open Steam's console (steam://open/console), run " + Or(e.Arg("command"), "the download command") + ", restart the game, then join again.";
                    e.Details = details;
                    break;
                case TerrainMissing:
                {
                    string mod = Or(e.Arg("mod"), "a mod");
                    e.Title = "Host's landscape is missing";
                    e.What = "The host's world uses the landscape from " + mod + ", which you don't have.";
                    e.Fix = "Install " + mod + " (Mods screen), restart the game, then join again.";
                    e.Remedy = Remedy.Mods;
                    e.HostLine = name + " couldn't join: they don't have the landscape mod " + mod + ".";
                    e.Details = details;
                    break;
                }
                default:
                    e.Code = Refused.Equals(e.Code) || string.IsNullOrEmpty(e.Code) ? Refused : e.Code;
                    e.Title = "The host refused the join";
                    e.What = string.IsNullOrEmpty(hostText) ? "The host's game turned the join down and gave no reason." : Sentence(hostText.Trim());
                    e.Fix = "";
                    e.HostLine = name + " couldn't join.";
                    e.Details = details;
                    break;
            }
            return e;
        }

        // ---- how the failures are found

        /// The mod download prompt's header and intro (the mod-sync prompt, MP-MODS): host's name and how many mods the
        /// joiner lacks or has in another version. The prompt's own rows keep their words (ModSync.Words).
        public static JoinError ModsHeader(string host, int count, string details = null) =>
            Make(JoinErrors.Mods, new Dictionary<string, string> { ["hostName"] = host ?? "", ["count"] = count.ToString(CultureInfo.InvariantCulture), ["details"] = details ?? "" });

        /// The host's Hello check (JoinChecks.HelloRefusal's order): the version first, then the protocol, then a
        /// message it couldn't read. Null: no refusal here.
        public static JoinError FromHello(bool bad, ushort protocol, string mod, ushort hostProtocol, string hostVersion, bool sourceIdentity = true)
        {
            string text = JoinChecks.HelloRefusal(bad, protocol, mod, hostProtocol, hostVersion, sourceIdentity);
            if (text == null) return null;
            var a = new Dictionary<string, string> { ["host"] = hostVersion ?? "", ["you"] = mod ?? "" };
            // another release: Version; the same release under another label (a dev build at a release host): Build
            if (mod != null && JoinChecks.BaseVersionOf(mod) != JoinChecks.BaseVersionOf(hostVersion))
                return With(Make(Version, a), text);
            if (mod != null && !sourceIdentity && mod != hostVersion)
            {
                a["details"] = "TLD Revamp: host " + hostVersion + ", you " + mod + ".";
                return With(Make(Build, a), text);
            }
            if (mod != null && protocol != hostProtocol)
            {
                a["details"] = "Network protocol: host " + hostProtocol + ", you " + protocol + ".";
                return With(Make(Build, a), text);
            }
            return With(Make(Request, a), text);
        }

        /// Steam closed the connection. steamCode: Steam's end reason (ESteamNetConnectionEnd); unreached: it never
        /// connected; byAddress: an IP join (address) rather than a Steam friend; inGame: the joiner was playing already.
        public static JoinError FromSteamEnd(int steamCode, string steamText, bool unreached, bool byAddress, string address, string hostName, bool inGame)
        {
            string steam = steamCode > 0 ? "Steam end reason " + steamCode + (string.IsNullOrEmpty(steamText) ? "" : ": " + steamText) : (steamText ?? "");
            var a = new Dictionary<string, string> { ["details"] = steam, ["address"] = address ?? "", ["hostName"] = hostName ?? "" };
            string code;
            if (steamCode == 5005 || steamCode == 3001 || (steamText ?? "").IndexOf("not logged into Steam", StringComparison.OrdinalIgnoreCase) >= 0) code = SteamOffline;
            else if (steamCode == 5008 || steamCode == 5009 || steamCode == 3006 || steamCode == 4007 || steamCode == 3002 || steamCode == 3004 || steamCode == 5006) code = Blocked;
            else if (unreached) code = byAddress ? UnreachedAddress : Unreached;
            else if (inGame) code = LostInGame;
            else if (steamCode >= 1000 && steamCode < 2000) code = HostLeft;   // the host's game closed it (stopped hosting, quit)
            else code = Lost;
            return Make(code, a);
        }

        /// A Reject from a host before this catalog (str reason, u8 code only): its known texts, so a newer joiner
        /// still gets a full message from an older host. Anything else keeps the host's text as it is.
        public static JoinError FromLegacy(string reason, byte rejectCode)
        {
            reason = reason ?? "";
            var a = new Dictionary<string, string> { ["details"] = "The host said: " + reason };
            if (rejectCode == 1) return With(Make(reason.StartsWith("This game has a password", StringComparison.Ordinal) ? PasswordNeeded : PasswordWrong, a), reason);
            if (rejectCode == 3)
            {
                int i = reason.IndexOf('('), j = reason.IndexOf(" players", StringComparison.Ordinal);
                if (i >= 0 && j > i) a["max"] = reason.Substring(i + 1, j - i - 1);
                return With(Make(Full, a), reason);
            }
            if (rejectCode == 2)
            {
                if (reason.IndexOf("banned", StringComparison.OrdinalIgnoreCase) >= 0) return With(Make(Banned, a), reason);
                if (reason != "You were kicked from this game." && reason != "You were kicked by the host.") a["reason"] = reason;
                return With(Make(Kicked, a), reason);
            }
            if (Between(reason, "The host plays TLD Revamp ", ", you ", out string hv) && reason.Contains("Both need the same version"))
            {
                Between(reason, ", you ", ". Both", out string yv);
                a["host"] = hv; a["you"] = yv;
                return With(Make(Version, a), reason);
            }
            if (reason.Contains("different builds of the same version") || reason.StartsWith("The host plays TLD Revamp ", StringComparison.Ordinal) && reason.Contains("same clean commit"))
            {
                Between(reason, "The host plays TLD Revamp ", " ", out string hv2); a["host"] = hv2;
                return With(Make(Build, a), reason);
            }
            if (reason.StartsWith("The host couldn't read your join request", StringComparison.Ordinal)) return With(Make(Request, a), reason);
            if (reason.StartsWith("Your mods differ", StringComparison.Ordinal)) return With(Make(Mods, a), reason);
            if (reason.StartsWith("Your TLD Loader mods", StringComparison.Ordinal) || reason.StartsWith("The host couldn't read your list of TLD Loader mods", StringComparison.Ordinal)) return With(Make(LoaderMods, a), reason);
            if (reason.StartsWith("You and the host have different versions of The Long Drive", StringComparison.Ordinal)) return With(Make(GameVersion, a), reason);
            if (reason.StartsWith("Your game files differ", StringComparison.Ordinal)) return With(Make(GameFiles, a), reason);
            if (reason.StartsWith("Mods that change how the world is generated", StringComparison.Ordinal)) return With(Make(WorldMods, a), reason);
            if (reason == "Your Steam account is already in this game.") return With(Make(AlreadyIn, a), reason);
            if (reason.StartsWith("Your Steam ID", StringComparison.Ordinal) || reason.StartsWith("Your game sent no Steam ID", StringComparison.Ordinal))
            { a["why"] = reason; return With(Make(Identity, a), reason); }
            return With(Make(Refused, a, reason), reason);
        }

        private static JoinError With(JoinError e, string original)
        {
            if (!string.IsNullOrEmpty(original) && e.Details.IndexOf(original, StringComparison.Ordinal) < 0)
                e.Details = (e.Details.Length > 0 ? e.Details + "\n" : "") + "The host said: " + original;
            return e;
        }

        // ---- the wire: appended to the Reject (protocol 65). Older joiners read the reason and the code and stop there.

        public static void Write(NetWriter w, JoinError e)
        {
            w.Str(e.Code);
            int n = 0; foreach (var kv in e.Args) if (n < MaxArgs) n++;
            w.VarU32((uint)n);
            int i = 0;
            foreach (var kv in e.Args)
            {
                if (i++ >= MaxArgs) break;
                w.Str(kv.Key); w.Str(Clip(kv.Value));
            }
        }

        /// The joiner: the Reject's appended part, after its reason and code. Null from an older host (nothing
        /// appended) or a part that can't be read; the caller falls back to FromLegacy.
        public static JoinError Read(NetReader r, string reason)
        {
            if (r == null || r.Bad || r.Remaining <= 0) return null;
            string code = r.Str();
            uint n = r.VarU32();
            if (r.Bad || code == null || code.Length > 40 || n > MaxArgs) return null;
            var a = new Dictionary<string, string>();
            for (uint i = 0; i < n; i++)
            {
                string k = r.Str(), v = r.Str();
                if (r.Bad || k == null || k.Length > 32) return null;
                a[k] = Clean(v);
            }
            if (r.Bad) return null;
            code = Clean(code);
            var e = Make(Array.IndexOf(All, code) >= 0 ? code : Refused, a, reason);
            if (Array.IndexOf(All, code) < 0) e.Code = code.Length > 0 ? code : Refused;   // a newer host's code: kept for the report
            return e;
        }

        // ---- helpers

        /// -1: a older than b, 1: newer, 0: the same or not comparable. "0.69.5-dev.abc" counts as 0.69.5.
        public static int CompareVersions(string a, string b)
        {
            var x = Numbers(BaseVersion(a)); var y = Numbers(BaseVersion(b));
            if (x == null || y == null) return 0;
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
                if (p != q) return p < q ? -1 : 1;
            }
            return 0;
        }

        internal static string BaseVersion(string v) => JoinChecks.BaseVersionOf(v);

        private static int[] Numbers(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var parts = v.Split('.');
            var r = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out r[i])) return null;
            return r;
        }

        /// The port of "IP:port" ("" without one).
        internal static string PortOf(string address)
        {
            if (string.IsNullOrEmpty(address)) return "";
            int c = address.LastIndexOf(':');
            return c >= 0 && c < address.Length - 1 && address.IndexOf(']') < c && ushort.TryParse(address.Substring(c + 1), out _) ? address.Substring(c + 1) : "";
        }

        /// A title as the start of a sentence: "Wrong password." for the one-line text.
        internal static string Sentence(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            char last = s[s.Length - 1];
            return last == '.' || last == '!' || last == '?' || last == '"' ? s : s + ".";
        }

        /// Text from the network: no control characters except new lines, at most MaxArgText.
        internal static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(Math.Min(s.Length, MaxArgText));
            foreach (char ch in s)
            {
                if (sb.Length >= MaxArgText) break;
                sb.Append(ch == '\n' ? '\n' : char.IsControl(ch) ? ' ' : ch);
            }
            return sb.ToString();
        }

        private static string Clip(string s) => s == null ? "" : s.Length <= MaxArgText ? s : s.Substring(0, MaxArgText);
        private static string LowerFirst(string s) => string.IsNullOrEmpty(s) || s.StartsWith("Steam", StringComparison.Ordinal) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
        private static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;

        private static bool Between(string s, string a, string b, out string value)
        {
            value = "";
            int i = s.IndexOf(a, StringComparison.Ordinal); if (i < 0) return false;
            i += a.Length; int j = s.IndexOf(b, i, StringComparison.Ordinal); if (j < 0) return false;
            value = s.Substring(i, j - i); return true;
        }
    }
}
