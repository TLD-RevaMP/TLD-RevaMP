using System;
using System.Collections.Generic;
using GeneszSteamP2PBase;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Steam's lobby list as RevaMP's game directory: a public host keeps one lobby that only describes its game, and the
    /// browser reads those descriptions. Nobody ever enters a lobby: joining goes to the host's Steam account like a join
    /// from the friends list. The lobby is gone when the host stops, leaves the public setting, quits or crashes.
    ///
    /// The game's own multiplayer listens to every lobby event of this process and takes a lobby made here for its own
    /// (it would think it hosts); the patches at the end keep RevaMP's lobbies away from it.
    [HarmonyPatch]
    public static class LobbyDirectory
    {
        public const float UpdateEveryS = 5f, RetryS = 30f, RequestTimeoutS = 15f;

        // ---- the host's own listing
        private static CSteamID _mine; private static bool _creating; private static float _checkAt, _createdAskAt = -RetryS;
        private static CallResult<LobbyCreated_t> _created;
        private static readonly Dictionary<string, string> _written = new Dictionary<string, string>();

        public static bool Listed => _mine.IsValid();
        /// The last thing that went wrong, for the screen ("" when fine).
        public static string HostProblem = "";

        /// Every frame, cheap: makes, updates or closes the host's listing.
        internal static void Tick()
        {
            if (Time.realtimeSinceStartup < _checkAt) return;
            _checkAt = Time.realtimeSinceStartup + 1f;
            bool want = Mp.Server != null && Mp.Server.Visibility == Visibility.Public && SteamTransport.SteamReady;
            if (!want) { Close(); HostProblem = ""; return; }
            if (_mine.IsValid()) { _checkAt += UpdateEveryS - 1f; Write(); return; }
            if (_creating || Time.realtimeSinceStartup - _createdAskAt < RetryS) return;
            _creating = true; _createdAskAt = Time.realtimeSinceStartup;
            _created = _created ?? CallResult<LobbyCreated_t>.Create(OnCreated);
            // Nobody enters it (players join the game). Steam leaves full lobbies out of the list, so there is room for
            // whoever wanders in from the game's own multiplayer, whose list shows this number as the player limit.
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, Math.Min(250, Math.Max(16, Mp.Server.Describe().Max))));
        }

        private static void OnCreated(LobbyCreated_t r, bool ioFailure)
        {
            _creating = false;
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                HostProblem = "Steam didn't list your game. Trying again.";
                Plugin.Log.LogWarning("game browser: Steam made no lobby: " + (ioFailure ? "no answer" : r.m_eResult.ToString()));
                return;
            }
            _mine = new CSteamID(r.m_ulSteamIDLobby); _written.Clear(); HostProblem = "";
            if (Mp.Server == null || Mp.Server.Visibility != Visibility.Public) { Close(); return; }   // changed while Steam answered
            Write();
            Plugin.Log.LogInfo("game browser: this game is listed");
        }

        private static void Write()
        {
            foreach (var kv in Mp.Server.Describe().Write())
            {
                if (_written.TryGetValue(kv.Key, out var old) && old == kv.Value) continue;
                if (SteamMatchmaking.SetLobbyData(_mine, kv.Key, kv.Value)) _written[kv.Key] = kv.Value;
            }
        }

        internal static void Close()
        {
            if (!_mine.IsValid()) return;
            try { SteamMatchmaking.LeaveLobby(_mine); } catch (Exception e) { Diagnostics.QuietErrors.Once("LobbyDirectory.Close", e); }
            _mine = default; _written.Clear();
        }

        // ---- the browser's request
        private static CallResult<LobbyMatchList_t> _list;
        private static float _askedAt = -RequestTimeoutS;
        public static readonly List<LobbyInfo> Found = new List<LobbyInfo>();
        public static bool Busy { get; private set; }
        public static string Problem = "";
        /// Counts answers, so a screen knows when to draw again.
        public static int Answers { get; private set; }

        const int MaxAsked = 200;

        public static void Request()
        {
            if (Busy && Time.realtimeSinceStartup - _askedAt < RequestTimeoutS) return;
            if (!SteamTransport.SteamReady) { Problem = "Steam isn't running."; Answers++; return; }
            Busy = true; Problem = ""; _askedAt = Time.realtimeSinceStartup;
            _list = _list ?? CallResult<LobbyMatchList_t>.Create(OnList);
            SteamNetworkingUtils.InitRelayNetworkAccess();   // the ping estimates need this machine's own place
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyInfo.Key, LobbyInfo.KeyValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(MaxAsked);   // without it Steam stops at 50
            _list.Set(SteamMatchmaking.RequestLobbyList());
        }

        /// A request Steam never answered ends too.
        internal static void CheckTimeout()
        {
            if (!Busy || Time.realtimeSinceStartup - _askedAt < RequestTimeoutS) return;
            Busy = false; Problem = "Steam didn't answer. Try Refresh."; Answers++;
        }

        private static void OnList(LobbyMatchList_t r, bool ioFailure)
        {
            Busy = false; Answers++;
            if (ioFailure) { Problem = "Steam didn't answer. Try Refresh."; return; }
            Found.Clear();
            for (int i = 0; i < r.m_nLobbiesMatching; i++)
            {
                var id = SteamMatchmaking.GetLobbyByIndex(i);
                var l = LobbyInfo.Read(k => SteamMatchmaking.GetLobbyData(id, k));
                if (l == null) continue;
                l.Friend = IsFriend(l.HostId); l.PingMs = Ping(l.Place);
                Found.Add(l);
            }
        }

        public static bool IsFriend(ulong steamId)
        {
            try { return steamId != 0 && SteamFriends.HasFriend(new CSteamID(steamId), EFriendFlags.k_EFriendFlagImmediate); } catch { return false; }
        }

        private static int Ping(string place)
        {
            if (place.Length == 0) return -1;
            try { return SteamNetworkingUtils.ParsePingLocationString(place, out var there) ? SteamNetworkingUtils.EstimatePingTimeFromLocalHost(ref there) : -1; }
            catch (Exception e) { Diagnostics.QuietErrors.Once("LobbyDirectory.Ping", e); return -1; }
        }

        /// Where this machine is in Steam's network (relay distances, no address), "" until Steam knows.
        internal static string MyPlace()
        {
            try
            {
                if (SteamNetworkingUtils.GetLocalPingLocation(out var here) < 0f) return "";
                SteamNetworkingUtils.ConvertPingLocationToString(ref here, out string s, LobbyInfo.MaxPlace);
                return s ?? "";
            }
            catch (Exception e) { Diagnostics.QuietErrors.Once("LobbyDirectory.MyPlace", e); return ""; }
        }

        // ---- the game's own multiplayer doesn't hear of these lobbies
        private static bool Ours(ulong lobby) => _creating || _mine.IsValid() && _mine.m_SteamID == lobby;

        [HarmonyPatch(typeof(SteamP2PNetworkingUnderTheHoodScript), "OnCreatedLobby"), HarmonyPrefix]
        private static bool GameCreated(LobbyCreated_t lobby) => !Ours(lobby.m_ulSteamIDLobby);
        [HarmonyPatch(typeof(SteamP2PNetworkingUnderTheHoodScript), "OnLobbyEnter"), HarmonyPrefix]
        private static bool GameEntered(LobbyEnter_t _enter) => !Ours(_enter.m_ulSteamIDLobby);
        [HarmonyPatch(typeof(SteamP2PNetworkingUnderTheHoodScript), "OnLobbyChange"), HarmonyPrefix]
        private static bool GameChanged(LobbyChatUpdate_t _upd) => !Ours(_upd.m_ulSteamIDLobby);
        [HarmonyPatch(typeof(SteamP2PNetworkingUnderTheHoodScript), "OnLobbyDataUpdate"), HarmonyPrefix]
        private static bool GameData(LobbyDataUpdate_t _data) => !Ours(_data.m_ulSteamIDLobby);
        /// The answer to a list the game's own screen didn't ask for.
        [HarmonyPatch(typeof(SteamP2PNetworkingUnderTheHoodScript), "OnListedLobbies"), HarmonyPrefix]
        private static bool GameListed(SteamP2PNetworkingUnderTheHoodScript __instance) => __instance.pressedRefresh;
    }
}
