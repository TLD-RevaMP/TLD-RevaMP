namespace TLDRevamp.Net
{
    /// Tests of the game browser (bridge `call TLDRevamp.Net.LobbyTools.Samples`): made-up games in the list, for its look.
    public static class LobbyTools
    {
        /// A listing that names one of this account's Steam friends as its host. Says "friend, lines with the Friend mark, lines with
        /// the faked name".
        public static string FakeFriend()
        {
            var id = Steamworks.SteamFriends.GetFriendByIndex(0, Steamworks.EFriendFlags.k_EFriendFlagImmediate).m_SteamID;
            LobbyDirectory.Found.Clear();
            LobbyDirectory.Found.Add(new LobbyInfo { HostId = id, HostName = "Not your friend", Players = 1, Max = 16, PingMs = 5, Version = Plugin.Version, Protocol = Protocol.Version, Friend = true });
            MpScreen.Refresh();
            return id != 0 ? "friend" : "no friend";
        }

        public static string Samples()
        {
            void Add(ulong n, string name, int players, int max, int ping, int mods, bool locked = false, bool hardcore = false, string version = null, bool friend = false) =>
                LobbyDirectory.Found.Add(new LobbyInfo
                {
                    HostId = 76561197960265728UL + n, HostName = LobbyInfo.CleanName(name), Players = players, Max = max, PingMs = ping, Mods = mods, Locked = locked, Hardcore = hardcore,
                    Version = version ?? Plugin.Version, Protocol = Protocol.Version, Friend = friend,
                });
            Add(1, "Desert Bus", 3, 16, 24, 14); Add(2, "Sunday drivers", 2, 8, 41, 0, locked: true); Add(3, "5000 km or bust", 6, 16, 58, 3, hardcore: true);
            Add(4, "A very long host name that never", 1, 16, 133, 126, true, true); Add(5, "Full house", 16, 16, 30, 5); Add(6, "Old version", 2, 16, 45, 1, version: "0.69.5");
            Add(7, "<size=90>Big</size>", 1, 4, -1, 1); Add(8, "Rust & Dust", 4, 16, 77, 9); Add(9, "Night shift", 1, 2, 90, 0);
            MpScreen.Refresh();
            return LobbyDirectory.Found.Count.ToString();
        }
    }
}
