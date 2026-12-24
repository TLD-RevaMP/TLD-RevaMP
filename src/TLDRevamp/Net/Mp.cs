using System;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Milestone 1 of the mod's multiplayer (docs/MULTIPLAYER-ARCHITECTURE.md §10): handshake, players visible and
    /// moving. Listen server = the host's game; clients connect by IP (LAN/tests) or Steam P2P. Bots are clients inside
    /// the host's own process (real sockets over loopback), each moving like a player — the 10–16-player protocol test
    /// without 16 game copies.
    ///
    /// Bridge: `mp host [port]`, `mp join <ip:port>`, `mp bots <n> [radius] [speed]`, `mp status`, `mp stop`.
    public static class Mp
    {
        public static MpServer Server;
        public static MpClient Client;

        /// The game's built-in multiplayer is on (its lobby): a RevaMP session would sync the same world a second time.
        private static void NotWithGameMultiplayer()
        {
            if (MpScreen.GameMultiplayerOn) throw new InvalidOperationException("The game's own multiplayer is on: leave its lobby first");
        }

        public static string Host(ushort port, string password = "")
        {
            NotWithGameMultiplayer();
            Stop();
            // a port another program holds: Steam would host on it anyway, and joiners would reach the other one
            if (JoinChecks.PortTaken(port))
            {
                Plugin.Log.LogWarning("Not hosting: " + JoinChecks.PortTakenReason(port));
                throw new InvalidOperationException(JoinChecks.PortTakenReason(port));
            }
            Session.Lines.Clear();   // a new session: the last one's chat and notices are gone
            Server = new MpServer(port) { Password = SessionSettingsRules.CleanPassword(password) };
            var sid = new byte[8];
            using (var random = System.Security.Cryptography.RandomNumberGenerator.Create()) random.GetBytes(sid);
            SessionLog.Sid = BitConverter.ToString(sid).Replace("-", "").ToLowerInvariant();
            SessionLog.SessionDate = TelemetryPrivacy.UtcDate();
            SessionSettingsDefaults.ResetSessionPolicy();
            Server.BeginSessionSettings();
            // a rehost starts with no death state: no anchor from the last session, and the anchor that follows
            // belongs to this session only
            SessionRules.DeathSession = SessionRules.NextSessionId();
            SessionRules.DeathReset();
            MpServer.LoadBans(); AdminConsole.Reset();
            Entities.ResetCounters();
            Entities.HostStarted();   // the host's world becomes the session's: its buildings are done, its items shared
            WorldCheck.SessionBegins(host: true);
            SteamOfflineNotice();
            return Status();
        }

        /// Hosting while this machine's Steam is signed out of Steam's servers (another sign-in of the same account
        /// elsewhere ends it: "Logged In Elsewhere"): joining by Steam then times out for everyone, with no word why
        /// here. Said at once.
        private static void SteamOfflineNotice()
        {
            bool online;
            try { online = Steamworks.SteamUser.BLoggedOn(); } catch { return; }
            if (online) return;
            Plugin.Log.LogWarning("Hosting while Steam is offline on this computer: nobody can join by Steam until it is online again");
            Session.Show(1, "", "Steam is offline on this computer: nobody can join until Steam is online again (Steam's window says why).");
        }

        /// What stops a join before it starts, said at once (a join with Steam offline used to wait ~10 s for Steam's
        /// "5005 Cert failure: We're not logged into Steam"). Checked before Stop: a failed join doesn't end a session.
        private static void JoinCanStart(string address)
        {
            if (MpScreen.GameMultiplayerOn) throw new JoinErrorException(JoinErrors.Make(JoinErrors.GameLobby));
            if (!SteamTransport.SteamReady) throw new JoinErrorException(JoinErrors.Make(JoinErrors.SteamMissing, new Dictionary<string, string> { ["details"] = "Steamworks isn't initialised in this game." }));
            bool online = true;
            try { online = SteamUser.BLoggedOn(); } catch { /* unknown: let Steam's own answer decide */ }
            if (!online) throw new JoinErrorException(JoinErrors.Make(JoinErrors.SteamOffline, new Dictionary<string, string> { ["details"] = "Steam says this computer isn't logged on to its servers (SteamUser.BLoggedOn false)." }));
            if (address != null && !SteamTransport.ValidAddress(address))
                throw new JoinErrorException(JoinErrors.Make(JoinErrors.BadAddress, new Dictionary<string, string> { ["address"] = address }));
        }

        public static string Join(string address, string password = "")
        {
            JoinCanStart(address ?? "");
            Stop();
            SessionRules.DeathSession = SessionRules.NextSessionId();   // the anchor belongs to this session only
            SessionRules.DeathReset();
            Entities.ResetCounters();
            Session.EndReason = null; Session.EndCode = 0; Session.Lines.Clear();   // a new try: the last one's ending and chat no longer apply
            Session.PendingError = null; MpScreen.CloseJoinError();
            SessionLog.BeginLoad("join");
            JoinLoading.Begin();
            try { Client = new MpClient(SteamTransport.ConnectIP(address), null) { Password = password ?? "", JoinAddress = address }; }
            catch { JoinLoading.End("error"); throw; }
            return Status();
        }

        public static string JoinFriend(ulong steamId, string password = "")
        {
            JoinCanStart(null);
            Stop();
            SessionRules.DeathSession = SessionRules.NextSessionId();   // the anchor belongs to this session only
            SessionRules.DeathReset();
            Entities.ResetCounters();
            Session.EndReason = null; Session.EndCode = 0; Session.Lines.Clear();   // a new try: the last one's ending and chat no longer apply
            Session.PendingError = null; MpScreen.CloseJoinError();
            SessionLog.BeginLoad("join");
            JoinLoading.Begin();
            try { Client = new MpClient(SteamTransport.ConnectP2P(steamId, P2PPort), null) { Password = password ?? "", HostSteamId = steamId }; }
            catch { JoinLoading.End("error"); throw; }
            return Status();
        }

        /// Join by a host's code. False: it is no code (or has a typo), and nothing was started.
        public static bool JoinByCode(string code)
        {
            if (!JoinCode.TryRead(code, out ulong host, out uint secret)) return false;
            Session.LastJoinSteamId = host; Session.LastJoinAddress = null;
            JoinFriend(host, JoinCode.Ticket(secret));
            return true;
        }

        /// The client's connection route (bridge `net route`): relay datacenter, ping — proves a relay test really is one.
        public static string Route() => Client != null && Client.T.Connections.Count > 0 ? SteamCompat.Route(Client.T.Connections[0]) : "{\"error\":\"not connected as a client\"}";

        // ---- the overlay's network line (the performance overlay, while in a session): ping, loss, download/upload, route
        private static long _nlIn, _nlOut; private static float _nlAt, _nlRouteAt; private static string _nlRates = "", _nlRoute = "";

        /// One line for the overlay, or null outside a session. Rates over >= 1 s so they don't flicker.
        public static string NetStatsLine()
        {
            SteamTransport t = Client != null ? Client.T : Server != null ? Server.T : null;
            if (t == null) return null;
            float now = Time.realtimeSinceStartup;
            if (now - _nlAt >= 1f)
            {
                float dt = _nlAt > 0 ? now - _nlAt : 0f;
                if (dt > 0 && dt < 10f) _nlRates = $"down {(t.BytesIn - _nlIn) / 1024f / dt:F1} KB/s  up {(t.BytesOut - _nlOut) / 1024f / dt:F1} KB/s";
                _nlIn = t.BytesIn; _nlOut = t.BytesOut; _nlAt = now;
            }
            if (Client != null)
            {
                if (t.Connections.Count == 0) return "MP  connecting…";
                var q = t.Status(t.Connections[0]);
                if (now - _nlRouteAt >= 2f)
                {
                    _nlRouteAt = now;
                    try { var r = SteamCompat.Route(t.Connections[0]); _nlRoute = r.Contains("\"relayed\":true") ? "relay " + Between(r, "\"popRelay\":\"", "\"") : "direct"; }
                    catch { _nlRoute = ""; }
                }
                float loss = Mathf.Clamp01(1f - q.QualityLocal) * 100f;
                return $"MP  <b>ping {q.Ping} ms</b>  loss {loss:F0}%  {_nlRates}  {_nlRoute}";
            }
            int n = 0, sum = 0, max = 0;
            foreach (var c in t.Connections) { int pg = t.Status(c).Ping; if (pg >= 0) { n++; sum += pg; if (pg > max) max = pg; } }
            return $"MP host  {n} player{(n == 1 ? "" : "s")}  <b>ping {(n > 0 ? sum / n : 0)} ms</b> (worst {max})  {_nlRates}";
        }

        /// Round trip to the server (client) or the worst player's (host), ms; 0 without a session.
        public static int PingMs()
        {
            SteamTransport t = Client != null ? Client.T : Server != null ? Server.T : null;
            if (t == null) return 0;
            int max = 0;
            foreach (var c in t.Connections) { int p = t.Status(c).Ping; if (p > max) max = p; }
            return max;
        }

        /// Bridge `net stats`: the transport's totals and each connection's Steam status (ping, quality, queues) — the
        /// relay test samples it to see latency build up behind a send queue, not just the ping.
        public static string NetStats()
        {
            SteamTransport t = Client != null ? Client.T : Server != null ? Server.T : null;
            if (t == null) return "{\"error\":\"no session\"}";
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            var rows = new List<string>();
            foreach (var c in t.Connections)
            {
                var q = t.Status(c);
                rows.Add("{\"ping\":" + q.Ping + ",\"qualityLocal\":" + q.QualityLocal.ToString("F3", ic) + ",\"qualityRemote\":" + q.QualityRemote.ToString("F3", ic) +
                         ",\"outBps\":" + q.OutBytesPerSec.ToString("F0", ic) + ",\"inBps\":" + q.InBytesPerSec.ToString("F0", ic) + ",\"sendRate\":" + q.SendRateBytesPerSecond +
                         ",\"pendingUnreliable\":" + q.PendingUnreliable + ",\"pendingReliable\":" + q.PendingReliable + ",\"unackedReliable\":" + q.SentUnackedReliable +
                         ",\"queueUs\":" + q.QueueTimeUsec + "}");
            }
            return "{\"role\":" + Json.Str(Client != null ? "client" : "host") + ",\"bytesIn\":" + t.BytesIn + ",\"bytesOut\":" + t.BytesOut + ",\"msgIn\":" + t.MessagesIn +
                   ",\"msgOut\":" + t.MessagesOut + ",\"sendErrors\":" + t.SendErrors + ",\"sendQueued\":" + t.Outbox.Queued + ",\"sendFlushed\":" + t.Outbox.Flushed + ",\"line\":" + Json.Str(NetStatsLine() ?? "") + ",\"conns\":[" + string.Join(",", rows) + "]}";
        }

        private static string Between(string s, string a, string b)
        {
            int i = s.IndexOf(a); if (i < 0) return "";
            i += a.Length; int j = s.IndexOf(b, i); return j < 0 ? "" : s.Substring(i, j - i);
        }

        public const int P2PPort = 0;

        public static string Stop(bool fromSceneLoad = false)
        {
            JoinLoading.End(Session.EndReason ?? "stopped");
            bool wasHost = Server != null, hadSession = Server != null || Client != null;
            DevHooks.SessionStopped?.Invoke();
            if (Client != null) { TestSafety.InHostWorld = false; GameMode.RestoreOwn(); }   // leaving the host's world: the player's own saving rules and game mode again (a test's block stays)
            // and the player's own terrain for the next world: the host's mode was only for its world
            // (ClearHost was documented as called here but never was: a later own new game kept the host's mode)
            if (Client != null) WorldGen.TerrainHooks.ClearHost();
            if (Client != null) TLDRevamp.Multiplayer.TerrainApi.ClearHost();   // and the host's add-on landscape (protocol 66)
            if (Client != null) { try { if (!fromSceneLoad) PlayerSave.ClientLeaving(); Client.Leave(); } catch (Exception e) { Plugin.Log.LogWarning("player save on leave: " + e.Message); } }
            if (Server != null) { try { var ps = new List<Session.Player>(); Server.Players(ps); PlayerSave.ServerStopping(ps); } catch (Exception e) { Plugin.Log.LogWarning("player save on stop: " + e.Message); } }
            Client?.Dispose(); Client = null;
            Server?.Dispose(); Server = null;
            PlayerSave.ClientSessionEnded();
            DeveloperAccess.ResetClient();
            SessionSettingsSnapshot.UnbindHost();   // no host to trust any more
            SessionSettingsDefaults.ResetSessionPolicy();
            // The death anchor and the record budget belong to the session that ended. Without this a death that
            // never respawned would keep the anchor, and the next session's death would drop its things where the
            // last one fell.
            SessionRules.DeathAbandoned();   // the death screen is given up: the periodic record resumes
            SessionRules.DeathReset();
            RemotePlayers.Clear();
            Entities.Reset(wasHost);
            // The session is over: the game gets its own far-mesh heights back (the horizon correction edited
            // the game's mesh, and the correction must not outlive the session that made it).
            try { Fixes.TerrainHorizon.RestoreFarMeshes(); } catch { /* best effort: terrain meshes may already be destroyed during teardown */ }
            ModObjects.Reset(wasHost, hadSession);
            WorldCheck.SessionEnds();
            Reports.Reset();
            Session.Reset();
            // the server owns the save: a host that ends a session keeps the tail (lease-spawned buildings, client
            // edits — all of it lives in the host's world). Vanilla has no final save on quit, so it would lose
            // everything since the last autosave. Skipped for scene loads (vanilla loses that tail too, and saving
            // mid-transition risks writing half-reset state).
            if (wasHost && !fromSceneLoad && !(DevHooks.SaveVeto?.Invoke() ?? false)) SaveTail(sessionEnd: true);
            TelemetryHooks.DrainSaves(); SessionLog.EndWorld(fromSceneLoad); SessionLog.Sid = null;
            ModObjects.ResetClock(); TelemetryMarks.Reset();
            return "{\"stopped\":true}";
        }

        /// One vanilla save rotation, right now, SYNCHRONOUS. The host's session state lives in its world, so this is
        /// what makes the world survive a restart. AutoSave() itself writes async — a host that stops right after
        /// (or a test that restores the save folder) would lose the file, so we call the game's Save with _async: false.
        public static float LastSaveMs; public static int LastSaveItems;
        // togglable diagnostics: `set TLDRevamp.Net.Mp.RemoteTrace True` (bridge) — logs remote-player lifecycle
        public static bool RemoteTrace;
        public static long SaveTailSkipped;
        internal static bool AutoSaving;

        public static string SaveTail(bool sessionEnd = false, bool automatic = false)
        {
            bool previous = AutoSaving; AutoSaving = sessionEnd || automatic;
            try
            {
                // ending a session is an autosave: only if the player has autosave on (it overwrote autosave1 for players
                // who had turned it off); `mp save` is an explicit save
                bool autosaveOn = !(DevHooks.AutosaveOff?.Invoke() ?? false) && (settingsscript.s == null || settingsscript.s.S == null || settingsscript.s.S.BAutoSave);
                if (sessionEnd && !autosaveOn) { SaveTailSkipped++; Plugin.Log.LogInfo("session end: no save (the player's autosave is off)"); return "{\"saved\":false,\"why\":\"autosave off\"}"; }
                var scr = savedatascript.s != null ? savedatascript.s.saveScreen : null;
                if (scr == null) scr = UnityEngine.Object.FindObjectOfType<newSaveScreenScript>(true);
                if (scr == null) return "{\"error\":\"no save screen\"}";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int items = savedatascript.s.items.Count;
                // the game's autosave rotation first (autosave1 -> 2 -> 3, newSaveScreenScript.AutoSave), lease tables with
                // them: written straight over autosave1, the previous one was lost instead of becoming autosave2
                bool rotated = RotateAutosaves();
                scr.Save(new savedata(savedatascript.s.data), mainscript.s.menuBackGroundSaveSprite, pathscript.autosaveName1, _async: false);
                sw.Stop();
                LastSaveMs = (float)sw.Elapsed.TotalMilliseconds; LastSaveItems = items;
                EntityWorldLeases.SaveLeases();
                return "{\"saved\":true,\"sync\":true,\"rotated\":" + (rotated ? "true" : "false") + ",\"items\":" + items + ",\"ms\":" + LastSaveMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "}";
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("save tail: " + e.Message);
                return "{\"error\":" + Json.Str(e.Message) + "}";
            }
            finally { AutoSaving = previous; }
        }
        private static bool RotateAutosaves()
        {
            string d1 = pathscript.SaveDataName(pathscript.autosaveName1), p1 = pathscript.SavePropertiesName(pathscript.autosaveName1), t1 = pathscript.SaveThumbnailName(pathscript.autosaveName1);
            string d2 = pathscript.SaveDataName(pathscript.autosaveName2), p2 = pathscript.SavePropertiesName(pathscript.autosaveName2), t2 = pathscript.SaveThumbnailName(pathscript.autosaveName2);
            string d3 = pathscript.SaveDataName(pathscript.autosaveName3), p3 = pathscript.SavePropertiesName(pathscript.autosaveName3), t3 = pathscript.SaveThumbnailName(pathscript.autosaveName3);
            if (!System.IO.File.Exists(d1)) return false;
            EntityWorldLeases.RotateLeaseFiles();   // before the saves move: it decides by the same files
            if (System.IO.File.Exists(d3) && System.IO.File.Exists(d2)) { System.IO.File.Delete(d3); pathscript.Delete(p3); pathscript.Delete(t3); }
            if (System.IO.File.Exists(d2) && System.IO.File.Exists(d1)) { System.IO.File.Move(d2, d3); pathscript.Move(p2, p3); pathscript.Move(t2, t3); }
            if (System.IO.File.Exists(d1)) { System.IO.File.Move(d1, d2); pathscript.Move(p1, p2); pathscript.Move(t1, t2); }
            return true;
        }

        /// A session belongs to the world it was started in. Any other scene load — back to the menu, a new game, loading a
        /// save — ends it; left running, the next world would come up empty (building contents wait for leases from a
        /// session that isn't there). The one exception is the client loading the host's world on Welcome.
        internal static bool HostWorldLoad;
        internal static bool PendingSceneStop;
        internal static bool SceneTearingDown;

        [HarmonyLib.HarmonyPatch(typeof(menuhandler), nameof(menuhandler.LoadScene))]
        private static class EndSessionOnSceneLoad
        {
            [HarmonyLib.HarmonyPrefix]
            private static void Prefix()
            {
                SceneTearingDown = true;   // the unload destroys everything: no RemoveItem echoes
                if (HostWorldLoad) { HostWorldLoad = false; return; }
                if (Server != null || Client != null)
                {
                    // a joiner going back to the menu: its last player record while its world still stands
                    try { if (Client != null) PlayerSave.ClientLeaving(); } catch (Exception e) { Plugin.Log.LogWarning("player save on leave: " + e.Message); }
                    Plugin.Log.LogInfo("Scene load: ending the MP session (deferred)");
                    PendingSceneStop = true;   // not inside the load: teardown touches Steamworks and scene objects
                }
            }
        }

        /// The deferred scene-load stop: teardown out of the game's call, contained — a throw here must never
        /// wedge the scene load (a wedged load = no ground = the player falls through the world).
        private static void StopIfScenePending()
        {
            if (!PendingSceneStop) return;
            PendingSceneStop = false;
            SceneTearingDown = false;
            try { Stop(fromSceneLoad: true); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Scene-load session stop failed, forcing: " + e);
                bool wasHost = Server != null;   // asked after Server = null it was always false: a host got the client's reset
                try { Client?.Dispose(); } catch { /* best effort: forced teardown follows an already logged stop failure */ }
                try { Server?.Dispose(); } catch { /* best effort: forced teardown follows an already logged stop failure */ }
                Client = null; Server = null;
                try { RemotePlayers.Clear(); } catch { /* best effort: forced teardown follows an already logged stop failure */ }
                try { Entities.Reset(wasHost); } catch { /* best effort: forced teardown follows an already logged stop failure */ }
                try { ModObjects.Reset(wasHost); } catch { /* best effort: forced teardown follows an already logged stop failure */ }
            }
        }

        /// Runner, once per frame.
        public static void Tick()
        {
            StopIfScenePending();
            // the teardown guard must not outlive the teardown: once the new world stands (host or client),
            // lifecycle hooks (spawn-share, deletion) go back to work
            if (SceneTearingDown && DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu
                && mainscript.s != null && mainscript.s.player != null)
                SceneTearingDown = false;
            // each part on its own: one throw (a null somewhere in one object's frame) used to end the whole session for
            // everyone (Stop, since the v0.36 skeleton). Now it is logged and the rest of the frame runs; only a part
            // that fails every frame for StopAfterFaultsS ends the session — broken, not unlucky.
            Guard(0, "server", () => { Server?.Tick(); if (Server != null) GuestSave.Tick(Server); });
            Guard(1, "client", () => Client?.Tick());
            Guard(2, "session", Session.Tick);
            Guard(3, "bots", () => { DevHooks.BotsTick?.Invoke(); });
            Guard(4, "players", RemotePlayers.Tick);
            Guard(5, "entities", Entities.Tick);
            Guard(7, "mods", () => { ModObjects.Tick(); });
            Guard(6, "flush", () => Server?.FlushBatches());   // everything relayed this frame (players' states, the host's own) in one message per peer
        }

        public static float StopAfterFaultsS = 5f;
        public static long TickFaults;
        private static readonly float[] _faultSince = new float[8];
        private static readonly int[] _faultLogs = new int[8];
        private static readonly float[] _faultLogAt = new float[8];
        /// Test (`mp fault <part> <s>`): that part throws every frame for s seconds.
        public static int FaultPart = -1; public static float FaultUntil;
        private static void Guard(int part, string name, Action a)
        {
            try
            {
                if (part == FaultPart && Time.realtimeSinceStartup < FaultUntil) throw new InvalidOperationException("test fault (mp fault)");
                a(); _faultSince[part] = 0f;
            }
            catch (Exception e)
            {
                TickFaults++;
                float now = Time.realtimeSinceStartup;
                if (_faultSince[part] == 0f) _faultSince[part] = now;
                // the first 20, then one every 10 s (a later, different error must still show in the log)
                if (_faultLogs[part] < 20 || now - _faultLogAt[part] > 10f) { _faultLogs[part]++; _faultLogAt[part] = now; Plugin.Log.LogError($"Mp.Tick {name}: " + e); }
                if (now - _faultSince[part] > StopAfterFaultsS && (Server != null || Client != null))
                {
                    Plugin.Log.LogError($"Mp.Tick {name}: failing every frame for {StopAfterFaultsS:F0} s — the session stops");
                    _faultSince[part] = 0f;
                    Stop();
                    try { Session.Show(1, "", "Multiplayer stopped: an error kept repeating (see the log)"); } catch { /* best effort: the tick failure and stop reason are already logged */ }
                }
            }
        }

        public static string Status()
        {
            var parts = new List<string>();
            if (Server != null) parts.Add("\"server\":" + Server.StatusJson());
            if (Client != null) parts.Add("\"client\":" + Client.StatusJson());
            string bots = DevHooks.BotStatus?.Invoke();
            if (bots != null) parts.Add(bots);
            parts.Add("\"remotePlayers\":" + RemotePlayers.Count);
            return "{" + string.Join(",", parts) + "}";
        }

        internal static Vector3d LocalGlobal() =>
            mainscript.s != null && mainscript.s.player != null ? mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position) : new Vector3d(0, 0, 0);

        /// Body facing, as the official MP sends it (BodyRot), not the camera.
        internal static float LocalYaw() =>
            mainscript.s == null || mainscript.s.player == null ? 0f
            : mainscript.s.player.BodyRot != null ? mainscript.s.player.BodyRot.eulerAngles.y : mainscript.s.player.transform.eulerAngles.y;

        internal static int Seed() => menuhandler.s != null && menuhandler.s.currentMainMap != null ? menuhandler.s.currentMainMap.seed : 0;

        /// A map type as the game mode screen names it (the game's own enum names).
        internal static string MapTypeName(int tip)
        {
            try
            {
                var type = gamemodesettingsscript.s != null && gamemodesettingsscript.s.S != null ? gamemodesettingsscript.s.S.map.map.tip.GetType() : null;
                return type != null && type.IsEnum ? System.Enum.GetName(type, tip) ?? tip.ToString() : tip.ToString();
            }
            catch { return tip.ToString(); }
        }
        internal static int MapType() => gamemodesettingsscript.s != null && gamemodesettingsscript.s.S != null ? (int)gamemodesettingsscript.s.S.map.map.tip : 0; // standard/image/custom map type (custom map names not compared yet)

        internal static ulong MySteamId() => SteamTransport.SteamReady ? SteamUser.GetSteamID().m_SteamID : 0;
    }

    public sealed partial class MpServer : IDisposable
    {
        internal static Action<MpServer, int, byte, NetReader> DiagnosticMessage;
        internal static Action<MpServer, int> DiagnosticPeerLeft;
        internal IEnumerable<int> DiagnosticPlayers() { foreach (var p in _peers.Values) if (p.Ready) yield return p.Id; }
        private sealed class Peer
        {
            public HSteamNetConnection Conn;
            public int Id;
            public ulong SteamId;   // as Steam authenticated the connection (Identify); the claimed one only without that
            public bool Saved;      // has a player save (an authenticated Steam account other than the host's own)
            public ulong SaveId => Saved ? SteamId : 0;
            public ulong ReportAccount;  // authenticated even for same-account test copies without player saves
            public string Name;
            public bool Ready;
            public bool HasPos;
            public Vector3d Pos;
            public float Yaw;
            public ushort Seq; public double Stamp;
            public byte[] Outfit;   // latest outfit payload, for newcomers
            public string GameBuild = "";   // Plugin.GameBuild of the player's game (Hello)
            public string BuildHash = "";   // Plugin.BuildIdentity of the player's TLD Revamp, "" from a build before BuildCheck (Hello)
            public readonly Queue<float> ChatTimes = new Queue<float>();   // flood limit (Session.cs)
            public uint SeatNet; public int SeatIdx; public Protocol.Footing Foot;
            public float HeardAt; public bool SilentTaken;   // last message from them (realtime); their moving things taken (Entities.ServerTakeSilent)
            public readonly NetWriter Batch = new NetWriter(); public int BatchN, FirstOff, FirstLen;   // unreliable messages waiting for this peer
            public readonly Dictionary<uint, float> LastCarState = new Dictionary<uint, float>();   // car states: when this peer last got one, per car
        }

        public readonly ushort Port;
        public readonly SteamTransport T;
        private readonly Dictionary<uint, Peer> _peers = new Dictionary<uint, Peer>();
        private readonly NetWriter _w = new NetWriter();
        private int _nextId = 1;           // 0 = the host's own player
        private float _sendAcc;
        private ushort _seq;
        private int _tick;
        private int _hostOutfitHash;
        private float _outfitCheck;
        private readonly NetWriter _pose = new NetWriter();
        public long StatesRelayed, StatesSkipped, Rejected, PosesRelayed, GameBuildMismatches, BuildMismatches, BuildRefused;
        public long[] TierSends = new long[3];

        /// What the host takes from one player in a frame (SteamTransport.Poll): the rest the next frame.
        public static int PollMsgsPerPlayer = 512, PollBytesPerPlayer = 1 << 20;
        public MpServer(ushort port)
        {
            HitCheck.Clear();
            PlayerSave.ServerStart(); Plausibility.Reset();
            Port = port;
            T = SteamTransport.ListenIP(port);
            T.AddListenP2P(Mp.P2PPort);
            NewCode();
            T.MaxMsgsPerConnFrame = PollMsgsPerPlayer; T.MaxBytesPerConnFrame = PollBytesPerPlayer;
            T.Message = OnMessage;
            T.Disconnected = OnDisconnected;
        }

        private void OnMessage(HSteamNetConnection c, NetReader r)
        {
            byte type = r.U8();
            _peers.TryGetValue(c.m_HSteamNetConnection, out var p);
            if (p != null)
            {
                p.HeardAt = Time.realtimeSinceStartup;
                if (p.SilentTaken) { p.SilentTaken = false; Plugin.Log.LogInfo($"player {p.Id} heard again after going silent"); }
            }
            switch (type)
            {
                case Protocol.Hello: MessageHello(c, p, r); return;
                case Protocol.SpotReq: MessageSpotReq(c, p); return;
                case Protocol.Ready: MessageReady(c, p, r); return;
                case Protocol.State: MessageState(p, r); return;
                case Protocol.Pose: MessagePose(p, r); return;
                case Entities.Share: case Entities.State: case Entities.CompactState: case Entities.Claim: case Entities.PartOff: case Entities.Resync: case Entities.Edit: case Entities.ShotgunIn: case Entities.PushIn:
                case Entities.RemoveItem: case Entities.SleepSync: case Entities.ContactImpulse: case Entities.DetachReq: case Entities.AttachSync: case Entities.HitchRequest: case Entities.HitchCommand: case Entities.HitchFreeze: case Entities.HitchFrozen: case Entities.HitchResult: case Entities.AttachReq: case Entities.CensusRepair: case Entities.CensusAsk: case Entities.CensusReply: case Entities.DetachSync: case PlayerCombat.PlayerDamage: case Entities.ShotFx: case Entities.ExplodeReq: case Entities.ExplosionFx: case Entities.PlayerSound: case Entities.BreakHit: case Entities.BreakFx: case Entities.CarTune: case Entities.ModData: case Entities.WorldBreak: case Entities.AiState: case Entities.AiSound: case Entities.PoiUsable:
                case Protocol.LiveUsable: case Entities.RabbitState: case Entities.RabbitFx: case Entities.IgnitionKey:
                case Entities.CrashClaim: case Entities.CrashRelease: case Entities.Refetch: case Entities.HandoverState: case Entities.PoiCensus: case Entities.Worn: case Entities.MemberGone: MessageEntities(p, type, r); return;
                case ModObjects.ModShare: case ModObjects.ModRecord: case ModObjects.ModEdit: case ModObjects.ModRemove: case ModObjects.ModPose:
                case ModObjects.ModEvent: case ModObjects.ModClaim: case ModObjects.ModClock: case ModObjects.ModState: case ModObjects.ModEdited: case ModObjects.ModResync: MessageModObjects(p, type, r); return;
                case Entities.LeaseReq: case Entities.LeaseDone: MessageLeases(p, type, r); return;
                case Protocol.Chat: MessageChat(p, r); return;
                case PlayerSave.Record: MessagePlayerSaveRecord(p, r); return;
                case Reports.ShareState: MessageReportsShareState(p, r); return;
                case Reports.ReportChunk: MessageReportsReportChunk(p, r); return;
                case TelemetryMarks.Message: MessageTelemetryMarksMessage(p, r); return;
                case Reports.MarkRename: MessageReportsMarkRename(p, r); return;
                // Object comparison keeps its wire ids reserved when the optional handler is absent.
                case 105:
                case 107: MessageDiagnostic(p, type, r); return;
                case Protocol.Voice: MessageVoice(p, r); return;
                case Protocol.Outfit: MessageOutfit(p, r); return;
            }
        }

        private void MessageHello(HSteamNetConnection c, Peer p, NetReader r)
        {
            ushort ver = r.U16(); string mod = r.Str(); ulong sid = r.U64(); string name = r.Str();
            var refusal = JoinErrors.FromHello(r.Bad, ver, mod, Protocol.Version, Plugin.Version, sourceIdentity: true);
            if (refusal != null)
            {
                Plugin.Log.LogWarning($"[anomaly] join refused: {Session.CleanName(name)}: {refusal.Details}");
                Reject(c, refusal, Protocol.RejectOther, name);
                return;
            }
            string pw = r.Remaining > 0 ? r.Str() : "";
            string gameBuild = r.Remaining > 0 ? r.Str() : "";
            var mods = ModObjects.CheckModList(r);
            string build = BuildCheck.Read(r);   // after the mod list: older hosts never read it
            WorldCheckRules.Read(r, out string gameData, out string genPatches);
            var loaderMods = LoaderModCheck.Read(r);
            var have = ModSync.ReadHave(r);   // protocol 65: every mod the joiner runs (null: unreadable)
            if (!Identify(c, p, sid, name, out ulong steamId, out bool saved)) return;
            if (!Admit(c, p, steamId, pw, name)) return;
            // every mod must match (mod sync, protocol 65): no mod is optional. The host sends its list (hashes and
            // download sources, never files) and refuses; the joiner's prompt downloads what it lacks from the stated
            // sources only (ModSyncPrompt). The multiplayer API's own check (shared types' versions) still counts.
            // Every plain plugin counts only with ModSync.StrictPlugins (off until mirrors and a two-player run): off,
            // refusals are as before and a differing plain plugin is only logged.
            var hostList = ModSyncHost.List();
            var diff = have == null ? null : ModSync.Compare(hostList, have, ModHost.MustMatch);
            bool strict = ModSync.StrictPlugins;
            if (!strict && diff != null && !diff.Same && mods.Same)
                Plugin.Log.LogInfo($"mod sync: {Session.CleanName(name)} has other plugins ({diff.Missing} of the host's missing" +
                    (diff.Extra.Count > 0 ? "; extra: " + string.Join(", ", diff.Extra) : "") + "); admitted (StrictPlugins off)");
            if (ModSync.Refuse(mods.Same, diff, strict))
            {
                var apiHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var m in TLDRevamp.Multiplayer.MpApi.Mods) if (!string.IsNullOrEmpty(m.Hash)) apiHashes.Add(m.Hash);
                hostList = ModSync.Sent(hostList, apiHashes, ModHost.MustMatch, strict);
                string details = diff == null ? "The joiner's mod list couldn't be read." :
                    (mods.Same ? "" : mods.Describe() + " ") + (strict && diff.Extra.Count > 0 ? "Not on the host: " + string.Join(", ", diff.Extra) + "." : "");
                Plugin.Log.LogWarning($"[anomaly] mods differ: {Session.CleanName(name)} refused: {details}");
                if (have != null)
                {
                    var theirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var l in have) theirs.UnionWith(l.Hashes);
                    var handFiles = new List<string>();
                    foreach (var m in hostList.Mods)
                        if (m.Source == ModSync.NoSource && !m.Files.TrueForAll(f => theirs.Contains(f.Sha256)))
                        {
                            Plugin.Log.LogWarning(ModSync.Words.HostLog(m));
                            foreach (var f in m.Files) handFiles.Add(f.Path.Substring(f.Path.LastIndexOf('/') + 1));
                        }
                    if (handFiles.Count > 0) Notice(ModSync.Words.HostChat(Session.CleanName(name), handFiles));   // the host can send them
                }
                _w.Reset(); _w.U8(Protocol.ModsNeeded);
                ModSync.Write(_w, hostList);
                T.Send(c, _w, SteamTransport.SendReliable);
                Reject(c, JoinErrors.ModsHeader(Session.MyName(), Math.Max(1, strict ? diff?.Missing ?? 0 : mods.Needed.Count), details), Protocol.RejectOther, name);
                return;
            }
            // same version and protocol, other code: the records it decodes can differ (BuildCheck). No mod
            // download fixes that, so it is checked before entering the world.
            var bc = BuildCheck.Compare(build, Plugin.BuildIdentity);
            if (bc == BuildCheck.Result.Differs)
            {
                BuildRefused++;
                Plugin.Log.LogWarning(BuildCheck.AnomalyLine(Session.CleanName(name), bc, build, Plugin.BuildIdentity) + " - refused");
                Reject(c, JoinErrors.Make(JoinErrors.Build, new Dictionary<string, string> { ["host"] = Plugin.Version, ["you"] = mod, ["details"] = BuildCheck.Refusal(Plugin.Version, build, Plugin.BuildIdentity) }), Protocol.RejectOther, name);
                return;
            }
            if (BuildCheck.RefuseUnknown(bc, mod, Plugin.Version))
            {
                BuildRefused++;
                Plugin.Log.LogWarning(BuildCheck.AnomalyLine(Session.CleanName(name), bc, build, Plugin.BuildIdentity) + " - other version, refused");
                Reject(c, JoinErrors.FromHello(false, ver, mod, Protocol.Version, Plugin.Version, sourceIdentity: false), Protocol.RejectOther, name);
                return;
            }
            // TLD Loader mods: their items are shared as game items, right only when both have the same mods.
            // Before the world check: a mod patching the generators is named here, not as "other generator patches".
            string loader = LoaderModCheck.Refusal(loaderMods == null ? null : LoaderModCheck.Differences(ModHost.JoinList(), loaderMods));
            if (loader != null)
            {
                if (ModHost.MustMatch)
                {
                    ModHost.JoinsRefused++;
                    Plugin.Log.LogWarning($"[anomaly] TLD Loader mods differ: {Session.CleanName(name)} refused: {loader}");
                    Reject(c, JoinErrors.Make(JoinErrors.LoaderMods, new Dictionary<string, string> { ["details"] = loader }), Protocol.RejectOther, name);
                    return;
                }
                ModHost.JoinsAdmittedDiffering++;
                Plugin.Log.LogWarning($"[anomaly] TLD Loader mods differ: {Session.CleanName(name)} admitted (Mods.LoaderModsMustMatch off): {loader}");
            }
            // every machine generates the world itself: another game, or other mods patching the generators, give
            // another world. The patches only once the API mods match: a missing mod is listed first.
            string world = WorldCheck.Check(gameBuild, gameData, genPatches, comparePatches: mods.Same);
            if (world != null)
            {
                Reject(c, JoinErrors.FromLegacy(world, Protocol.RejectOther), Protocol.RejectOther, name);   // WorldCheckRules' texts: the game's version, its files, world mods
                return;
            }
            if (p == null) { p = new Peer { Conn = c, Id = _nextId++ }; _peers[c.m_HSteamNetConnection] = p; }
            TelemetryPrivacy.Identity(steamId);
            if (SteamTransport.SteamReady && steamId != 0) Session.Persona(new Steamworks.CSteamID(steamId));
            p.SteamId = steamId; p.Saved = saved; p.Name = Session.CleanName(name); p.Ready = false; p.GameBuild = gameBuild; p.BuildHash = build;
            p.ReportAccount = SteamCompat.RemoteSteamId(c, out _);
            // the client now loads the host's world (seed + start car + map) and sends Ready when it stands in it
            if (!DedicatedServer.Enabled) Joined(c, 0, Mp.MySteamId(), Session.MyName());
            _w.Reset(); _w.U8(Protocol.Welcome); _w.VarU32((uint)p.Id); _w.I32(Mp.Seed()); _w.U16(Protocol.StateHz);
            _w.I32((int)mainscript.s.StartCar); _w.I32(Mp.MapType());
            _w.F32(mainscript.s != null ? mainscript.s.GetCurrentT() : 0f);   // world time: a joiner must not land at dawn in the host's dusk
            _w.F32(savedatascript.s.data.sandstormLastTime); _w.F32(savedatascript.s.data.sandstormNextTime);   // E5: the storm schedule rides along
            GameMode.Write(_w);   // the host's game mode: the joiner plays by it (GameMode)
            _w.Str(SessionLog.Sid); _w.F64(Time.realtimeSinceStartupAsDouble); _w.Str(SessionLog.SessionDate);
            SessionSettings.Write(_w);
            // The host's terrain mode is the LAST byte of Welcome, so the protocol 50 settings snapshot
            // keeps its exact place in the message (protocol 51).
            _w.U8(TerrainModeSync.HostModeFor(WorldGen.TerrainChoice.Active));
            // and after it the add-on landscape of the host's world, "" for none (protocol 66): the joiner needs it
            // before its world generates (TerrainApi.HostSource)
            _w.Str(TLDRevamp.Multiplayer.TerrainApi.Current?.Id ?? "");
            // and what that landscape's world was made with (protocol 67): the joiner makes the same land from it
            string options = null;
            try { options = TLDRevamp.Multiplayer.TerrainApi.CurrentOptions(); }
            catch (Exception e) { Plugin.Log.LogError("the landscape's world options couldn't be read, a joiner's land may differ: " + e.Message); }
            _w.Str(options);
            T.Send(c, _w, SteamTransport.SendReliable);
        }

        private void MessageSpotReq(HSteamNetConnection c, Peer p)
        {
            // a joiner whose world is loaded asks where to stand: next to the host (4 m to its right), not at the
            // world's start — the host may be 50 km down the road (v0.65.35). Off, or a dedicated server: the start.
            if (p == null) return;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            bool back = PlayerSave.ServerSpot(p.SaveId, out double bx, out double bz);   // a returning player: where they left
            bool has = back || (JoinAtHost && !DedicatedServer.Enabled && pl != null);
            _w.Reset(); _w.U8(Protocol.JoinSpot); _w.U8((byte)(has ? 1 : 0));
            if (back) { _w.F64(bx); _w.F64(bz); }
            else if (has)
            {
                var hg = Mp.LocalGlobal(); float yaw = Mp.LocalYaw() * Mathf.Deg2Rad;
                _w.F64(hg.x + Math.Cos(yaw) * 4.0); _w.F64(hg.z - Math.Sin(yaw) * 4.0);
            }
            T.Send(c, _w, SteamTransport.SendReliable);
            PlayerSave.ServerSendRestore(p.Id, p.SaveId, w => T.Send(c, w, SteamTransport.SendReliable));
        }

        private void MessageReady(HSteamNetConnection c, Peer p, NetReader r)
        {
            if (p == null || p.Ready) return;
            // The joiner was admitted before it was ready: a settings change published while it was loading
            // its world never reached it. It gets the current snapshot now, before it starts playing.
            SendSessionSettingsTo(p);
            p.Ready = true;
            // the newcomer learns about everyone (host = id 0), everyone learns about the newcomer.
            // Dedicated server: the phantom is not a player — no announcement, no ghost in the list.
            if (!DedicatedServer.Enabled) Joined(c, 0, Mp.MySteamId(), Session.MyName());
            foreach (var o in _peers.Values) if (o != p && o.Ready) Joined(c, o.Id, o.SteamId, o.Name);
            foreach (var o in _peers.Values) if (o != p && o.Ready) Joined(o.Conn, p.Id, p.SteamId, p.Name);
            RemotePlayers.Joined(p.Id, p.Name, p.SteamId);
            Entities.ServerOnJoin(p.Id);
            if (r.Remaining > 0 && r.U8() == 1)
            {
                var at = Protocol.ReadPos(r);
                if (!r.Bad) Entities.ServerJoinLoading(p.Id, at);
            }
            ModObjects.ServerOnJoin(p.Id);
            Notice(p.Name + " joined the game");
            if (p.GameBuild != Plugin.GameBuild)
            {
                // older joiners may not have supplied a world hash: the worlds can differ (buildings)
                GameBuildMismatches++;
                Plugin.Log.LogWarning($"[anomaly] game build differs: {p.Name} has The Long Drive {(p.GameBuild.Length > 0 ? p.GameBuild : "(unknown)")}, the host {Plugin.GameBuild}");
                Notice(p.Name + " has a different version of The Long Drive than the host. Buildings and other parts of the world can differ between you; update the game on both (Steam beta branch).");
            }
            var bres = BuildCheck.Compare(p.BuildHash, Plugin.BuildIdentity);
            if (bres != BuildCheck.Result.Same)
            {
                // a joiner from before the check (no hash), or a different build let in with BuildCheck.Refuse off
                BuildMismatches++;
                Plugin.Log.LogWarning(BuildCheck.AnomalyLine(p.Name, bres, p.BuildHash, Plugin.BuildIdentity));
                Notice(BuildCheck.Announcement(p.Name, bres));
            }
            // what everyone looks like
            if (PlayerLook.LocalOutfit(out int sel, out var en, out var col))
            {
                _w.Reset(); _w.U8(Protocol.OtherOutfit); _w.VarU32(0); PlayerLook.WriteOutfit(_w, sel, en, col);
                T.Send(c, _w, SteamTransport.SendReliable);
            }
            foreach (var o in _peers.Values)
                if (o != p && o.Ready && o.Outfit != null)
                {
                    _w.Reset(); _w.U8(Protocol.OtherOutfit); _w.VarU32((uint)o.Id); _w.Bytes(o.Outfit, 0, o.Outfit.Length);
                    T.Send(c, _w, SteamTransport.SendReliable);
                }
        }

        private void MessageState(Peer p, NetReader r)
        {
            if (p == null || !p.Ready) return;
            ushort seq = r.U16(); double stamp = Protocol.ReadStamp(r); var pos = Protocol.ReadPos(r); float yaw = Protocol.ReadYaw(r);
            Protocol.ReadSeat(r, out uint seatNet, out int seatIdx, out var foot);
            if (r.Bad) return;
            if (!Plausibility.PlayerState(p.Id, p.Name, pos, seatNet != 0, foot.Net != 0)) return;
            p.Pos = pos; p.Yaw = yaw; p.Seq = seq; p.Stamp = stamp; p.HasPos = true; p.SeatNet = seatNet; p.SeatIdx = seatIdx; p.Foot = foot;
            HitCheck.Record(p.Id, pos);
            RemotePlayers.State(p.Id, seq, pos, yaw, seatNet, seatIdx, stamp, foot);
            // relayed in Tick by interest tier
        }

        private void MessagePose(Peer p, NetReader r)
        {
            if (p == null || !p.Ready || !p.HasPos) return;
            int start = r.Pos, len = r.Remaining;
            var pose = PlayerLook.ReadPose(r);
            if (pose == null) return;
            RemotePlayers.Pose(p.Id, pose);
            // limbs only matter to players who can see them
            _w.Reset(); _w.U8(Protocol.OtherPose); _w.VarU32((uint)p.Id); _w.Bytes(r.Buf, start, len);
            var host = Mp.LocalGlobal();
            foreach (var o in _peers.Values)
            {
                if (o == p || !o.Ready) continue;
                var v = o.HasPos ? o.Pos : host;
                double dx = v.x - p.Pos.x, dz = v.z - p.Pos.z;
                if (dx * dx + dz * dz > PlayerLook.PoseRangeM * PlayerLook.PoseRangeM) continue;
                Queue(o, _w);
                PosesRelayed++;
            }
        }

        private void MessageEntities(Peer p, byte type, NetReader r)
        {
            // one path for everything from players: the host's own messages enter ServerReceive directly
            if (p != null && p.Ready) { r.Pos = 0; r.U8(); Entities.ServerReceive(p.Id, type, r); }
        }

        private void MessageModObjects(Peer p, byte type, NetReader r)
        {
            if (p != null && (p.Ready || type == ModObjects.ModClock && p.Id > 0)) ModObjects.ServerReceive(p.Id, type, r);
        }

        private void MessageLeases(Peer p, byte type, NetReader r)
        {
            // lease traffic is valid before Ready: the gate fires while the client's world is still loading
            // (it asked then, was dropped, and its LeaseAsked set would keep it from ever asking again)
            if (p != null) { r.Pos = 0; r.U8(); Entities.ServerReceive(p.Id, type, r); }
        }

        private void MessageChat(Peer p, NetReader r)
        {
            if (p != null && p.Ready) ChatFrom(p, r);
        }

        private void MessagePlayerSaveRecord(Peer p, NetReader r)
        {
            if (p != null && p.Ready) PlayerSave.ServerRecord(p.Id, p.SaveId, p.Name, r);
        }

        private void MessageReportsShareState(Peer p, NetReader r)
        {
            if (p != null && p.Ready) Reports.ServerConsent(p.Id, r);
        }

        private void MessageReportsReportChunk(Peer p, NetReader r)
        {
            if (p != null && p.Ready) Reports.ServerChunk(p.Id, p.ReportAccount, p.Name, r);
        }

        private void MessageTelemetryMarksMessage(Peer p, NetReader r)
        {
            if (p != null && p.Ready) MarkRequest(p.Id, p.SaveId, r);
        }

        private void MessageReportsMarkRename(Peer p, NetReader r)
        {
            if (p != null && p.Ready) Reports.ServerRename(p.Id, r);
        }

        private void MessageDiagnostic(Peer p, byte type, NetReader r)
        {
            if (p != null && p.Ready) DiagnosticMessage?.Invoke(this, p.Id, type, r);
        }

        private void MessageVoice(Peer p, NetReader r)
        {
            if (p != null && p.Ready) VoiceFrom(p, r);
        }

        private void MessageOutfit(Peer p, NetReader r)
        {
            if (p == null || !p.Ready) return;
            int start = r.Pos, len = r.Remaining;
            if (!PlayerLook.ReadOutfit(r, out int sel, out var en, out var col)) return;
            p.Outfit = new byte[len];
            Buffer.BlockCopy(r.Buf, start, p.Outfit, 0, len);
            RemotePlayers.Outfit(p.Id, sel, en, col);
            _w.Reset(); _w.U8(Protocol.OtherOutfit); _w.VarU32((uint)p.Id); _w.Bytes(p.Outfit, 0, len);
            foreach (var o in _peers.Values) if (o != p && o.Ready) T.Send(o.Conn, _w, SteamTransport.SendReliable);
        }

        private void Joined(HSteamNetConnection to, int id, ulong sid, string name)
        {
            _w.Reset(); _w.U8(Protocol.PlayerJoined); _w.VarU32((uint)id); _w.U64(sid); _w.Str(name);
            T.Send(to, _w, SteamTransport.SendReliable);
        }

        /// A player whose game stops answering (a crash, a hang, the cable pulled) is only dropped when Steam's connection
        /// times out — 12.5 s over the relay (tools/crashleave.py). Until then their car, stopped getting states, stood
        /// frozen mid-road on every other screen, then rolled off driverless. After SilentTakeoverS of total silence (they
        /// send their pose 20 times a second) the host takes over what of theirs is moving; if they were only hitching,
        /// a driver claims their car back (Entities.DriveClaimTick, every 1.5 s).
        /// The host's setting: joiners appear next to the host (true) or at the world's start (false).
        public static bool JoinAtHost = true;

        private void SilentTick()
        {
            if (Entities.SilentTakeoverS <= 0f) return;
            float now = Time.realtimeSinceStartup;
            foreach (var p in _peers.Values)
            {
                if (!p.Ready || p.SilentTaken || p.HeardAt <= 0f || now - p.HeardAt < Entities.SilentTakeoverS) continue;
                p.SilentTaken = true;
                int n = Entities.ServerTakeSilent(p.Id);
                Plugin.Log.LogInfo($"player {p.Id} silent for {now - p.HeardAt:F1}s: took over {n} moving object(s)");
            }
        }

        private void OnDisconnected(HSteamNetConnection c)
        {
            if (!_peers.TryGetValue(c.m_HSteamNetConnection, out var p)) return;
            _peers.Remove(c.m_HSteamNetConnection);
            DiagnosticPeerLeft?.Invoke(this, p.Id);
            RemotePlayers.Left(p.Id);
            HitCheck.Forget(p.Id);
            PlayerSave.ServerOnLeave(p.Id, p.SaveId);   // before the hand-over: their pocket leaves the world with them
            Entities.ServerOnLeave(p.Id);
            Plausibility.Forget(p.Id);
            ModObjects.ServerOnLeave(p.Id);
            Reports.ServerLeft(p.Id);
            _w.Reset(); _w.U8(Protocol.PlayerLeft); _w.VarU32((uint)p.Id);
            foreach (var o in _peers.Values) if (o.Ready) T.Send(o.Conn, _w, SteamTransport.SendReliable);
            if (p.Ready) Notice(p.Name + (_kickedNow == p ? " was kicked" : " left the game"));
        }

        public void Tick()
        {
            T.Poll();
            SessionTick();
            SilentTick();
            _sendAcc += Time.unscaledDeltaTime;
            if (_sendAcc < 1f / Protocol.StateHz) return;
            _sendAcc -= 1f / Protocol.StateHz;
            if (_sendAcc > 1f / Protocol.StateHz) _sendAcc = 0; // don't burst after a long frame
            var host = Mp.LocalGlobal();
            if (!DedicatedServer.Enabled) HitCheck.Record(0, host);
            float hostYaw = Mp.LocalYaw();
            double hostStamp = Time.realtimeSinceStartupAsDouble;
            EntitySeats.LocalSeat(out uint hostSeatNet, out int hostSeatIdx);
            Entities.LocalFooting(out var hostFoot);
            _seq++;
            _tick++;
            // the host's own look: pose to everyone near, outfit when it changes.
            // Dedicated server: the phantom player is suppressed — clients see nobody at the spawn.
            if (!DedicatedServer.Enabled)
            {
                _pose.Reset(); _pose.U8(Protocol.OtherPose); _pose.VarU32(0);
                if (PlayerLook.WriteLocalPose(_pose))
                    foreach (var o in _peers.Values)
                    {
                        if (!o.Ready || !o.HasPos) continue;
                        double dx = o.Pos.x - host.x, dz = o.Pos.z - host.z;
                        if (dx * dx + dz * dz <= PlayerLook.PoseRangeM * PlayerLook.PoseRangeM) { Queue(o, _pose); PosesRelayed++; }
                    }
                _outfitCheck += 1f / Protocol.StateHz;
                if (_outfitCheck >= 2f && PlayerLook.LocalOutfit(out int hsel, out var hen, out var hcol))
                {
                    _outfitCheck = 0;
                    int hh = PlayerLook.OutfitHash(hsel, hen, hcol);
                    if (hh != _hostOutfitHash)
                    {
                        _hostOutfitHash = hh;
                        _w.Reset(); _w.U8(Protocol.OtherOutfit); _w.VarU32(0); PlayerLook.WriteOutfit(_w, hsel, hen, hcol);
                        foreach (var o in _peers.Values) if (o.Ready) T.Send(o.Conn, _w, SteamTransport.SendReliable);
                    }
                }
            }
            // every ready peer gets every other player (and the host, id 0) at the rate of their distance tier.
            // Dedicated server: no id-0 relay — the phantom is not a player.
            foreach (var to in _peers.Values)
            {
                if (!to.Ready) continue;
                Vector3d viewer = to.HasPos ? to.Pos : host;
                if (!DedicatedServer.Enabled)
                {
                    Relay(to, 0, host, hostYaw, _seq, hostSeatNet, hostSeatIdx, viewer, hostStamp, hostFoot);
                    if (Mp.RemoteTrace && (_tick % 40) == 0)
                        Plugin.Log.LogInfo($"RemoteTrace: relay id 0 seq {_seq} pos {host.x:F0},{host.z:F0} seat {hostSeatNet}/{hostSeatIdx} to {to.Id}");
                }
                foreach (var from in _peers.Values)
                    if (from != to && from.Ready && from.HasPos) Relay(to, from.Id, from.Pos, from.Yaw, from.Seq, from.SeatNet, from.SeatIdx, viewer, from.Stamp, from.Foot);
            }
        }

        private void Relay(Peer to, int id, Vector3d pos, float yaw, ushort seq, uint seatNet, int seatIdx, Vector3d viewer, double stamp, Protocol.Footing foot = default)
        {
            double dx = pos.x - viewer.x, dz = pos.z - viewer.z, d = Math.Sqrt(dx * dx + dz * dz);
            int tier = d < Protocol.NearM ? 0 : d < Protocol.MidM ? 1 : 2;
            float hz = tier == 0 ? Protocol.NearHz : tier == 1 ? Protocol.MidHz : Protocol.FarHz;
            // every k-th server tick, phased by player id so far players don't all go out on the same tick
            int k = Mathf.Max(1, Mathf.RoundToInt(Protocol.StateHz / hz));
            // seated: the body rides the seat of its car's copy (the car's own state moves it) — the position only keeps
            // the seat reference fresh: 2 Hz (at 16 players these were ~1/3 of all the host's messages)
            if (seatNet != 0) k = Mathf.Max(k, Mathf.RoundToInt(Protocol.StateHz / SeatedHz));
            if ((_tick + id) % k != 0) { StatesSkipped++; return; }
            _w.Reset(); _w.U8(Protocol.OtherState); _w.VarU32((uint)id); _w.U16(seq); Protocol.WriteStamp(_w, stamp); Protocol.WritePos(_w, pos); Protocol.WriteYaw(_w, yaw);
            Protocol.WriteSeat(_w, seatNet, seatIdx, foot);
            Queue(to, _w);
            StatesRelayed++;
            TierSends[tier]++;
        }

        /// Ready players, with their position if known (Entities.RelayInterest).
        internal struct PeerSpot { public int Id; public bool HasPos; public Vector3d Pos; }
        internal void ReadySpots(List<PeerSpot> into)
        {
            into.Clear();
            foreach (var o in _peers.Values) if (o.Ready) into.Add(new PeerSpot { Id = o.Id, HasPos = o.HasPos, Pos = o.Pos });
        }

        /// The player on a connection (NetMeter), -1 if none.
        internal int PlayerOfConn(uint conn) => _peers.TryGetValue(conn, out var p) ? p.Id : -1;

        internal bool SendToPlayer(int id, NetWriter w, bool reliable)
        {
            foreach (var o in _peers.Values)
                if (o.Id == id && o.Ready) { if (reliable) return T.Send(o.Conn, w, SteamTransport.SendReliable); Queue(o, w); return true; }
            return false;
        }

        internal bool SendReport(int id, NetWriter w)
        {
            foreach (var p in _peers.Values) if (p.Id == id && p.Ready) return T.SendBackground(p.Conn, w);
            return false;
        }

        /// To every ready player except `except`; with `near`, only players within `range` metres of it.
        internal void SendToAll(NetWriter w, bool reliable, int except, Vector3d? near, double range)
        {
            foreach (var o in _peers.Values)
            {
                if (!o.Ready || o.Id == except) continue;
                if (near.HasValue && o.HasPos)
                {
                    double dx = o.Pos.x - near.Value.x, dz = o.Pos.z - near.Value.z;
                    if (dx * dx + dz * dz > range * range) continue;
                }
                if (reliable) T.Send(o.Conn, w, SteamTransport.SendReliable); else Queue(o, w);
            }
        }

        /// Unreliable traffic to a peer goes out as one Batch message per tick (FlushBatches), not one Steam message each:
        /// at 16 players the host made ~11,000 sends a second. A batch stays within one UDP packet (an unreliable message
        /// split over packets is lost whole when one part is).
        public const int BatchMax = 1100;
        public const float SeatedHz = 2f;
        public long BatchesSent, BatchedMsgs;
        private void Queue(Peer to, NetWriter w)
        {
            if (to.BatchN > 0 && to.Batch.Len + w.Len + 3 > BatchMax) FlushPeer(to);
            if (w.Len + 4 > BatchMax) { T.Send(to.Conn, w, SteamTransport.SendUnreliable); return; }   // too big to share a packet
            if (to.BatchN == 0) { to.Batch.Reset(); to.Batch.U8(Protocol.Batch); }
            to.Batch.VarU32((uint)w.Len);
            if (to.BatchN == 0) { to.FirstOff = to.Batch.Len; to.FirstLen = w.Len; }
            to.Batch.Bytes(w.Buf, 0, w.Len);
            to.BatchN++; BatchedMsgs++;
        }

        private void FlushPeer(Peer p)
        {
            if (p.BatchN == 0) return;
            if (p.BatchN == 1)   // a batch of one: send it as itself
            {
                _single.Reset(); _single.Bytes(p.Batch.Buf, p.FirstOff, p.FirstLen);
                T.Send(p.Conn, _single, SteamTransport.SendUnreliable);
            }
            else T.Send(p.Conn, p.Batch, SteamTransport.SendUnreliable);
            BatchesSent++;
            p.BatchN = 0; p.Batch.Reset();
        }
        private readonly NetWriter _single = new NetWriter();

        public void FlushBatches() { foreach (var p in _peers.Values) FlushPeer(p); }

        /// Ready players with a known position (from their player states): id, global position.
        /// A ready player's last position (its pose), if it has sent one.
        internal bool PeerPos(int id, out Vector3d pos)
        {
            foreach (var o in _peers.Values) if (o.Id == id && o.Ready && o.HasPos) { pos = o.Pos; return true; }
            pos = default; return false;
        }

        /// Ready players seated in shared object `net` (from their player states): id, seat index.
        internal void SeatedIn(uint net, List<KeyValuePair<int, int>> into)
        {
            into.Clear();
            foreach (var o in _peers.Values) if (o.Ready && o.HasPos && o.SeatNet == net) into.Add(new KeyValuePair<int, int>(o.Id, o.SeatIdx));
        }

        internal void ReadyPeers(List<KeyValuePair<int, Vector3d>> into)
        {
            into.Clear();
            foreach (var o in _peers.Values) if (o.Ready && o.HasPos) into.Add(new KeyValuePair<int, Vector3d>(o.Id, o.Pos));
        }

        /// Car/item states by distance between the viewer and the car (the owner sends 20 Hz while it moves):
        ///   < CarNearM      every state — crashes, physical copies (12 m), collider LOD (40/50 m), close look
        ///   < CarMidM       10 Hz          < CarFarM  4 Hz          beyond: every CarBeyondInterval (stored copies)
        /// `force`: always sent (the last state when it comes to rest, a driver change) — a thinned stream must not drop
        /// the state a copy ends on. Copies interpolate over the spacing they actually receive (PoseInterpolator).
        public static double CarNearM = 150, CarMidM = 400, CarFarM = 2000;
        public static float CarMidInterval = 0.1f, CarFarInterval = 0.25f;
        /// Beyond CarFarM: a state every 5 s (plus rest states and driver changes). Nothing at all (≤ v0.57.94) left
        /// every far player's stored copy where the car was when it last came near them: arriving there showed a parked
        /// ghost of a car that was 50 km away, and their save kept it there. ~60 bytes per car per 5 s per player.
        public static float CarBeyondInterval = 5f;
        public long CarStatesSent, CarStatesThinned;
        public readonly long[] CarTierSends = new long[4];
        internal void SendCreatureState(NetWriter w, int except, uint net, Vector3d pos)
        {
            foreach (var o in _peers.Values)
                if (o.Ready && o.Id != except && Entities.CreatureVisible(o.Id, net, o.HasPos, o.Pos, pos)) Queue(o, w);
        }

        internal void SendCarState(NetWriter w, int except, uint net, Vector3d pos, bool force, bool reliable = false, bool fullRate = false)
        {
            float now = Time.realtimeSinceStartup;
            foreach (var o in _peers.Values)
            {
                if (!o.Ready || o.Id == except) continue;
                if (!Entities.PoseReceiverDue(o.Id, net, o.HasPos, o.Pos, pos, force, now,
                    o.LastCarState.TryGetValue(net, out float sent) ? sent : double.NegativeInfinity)) continue;
                int tier = 0;
                if (o.HasPos)
                {
                    double dx = o.Pos.x - pos.x, dz = o.Pos.z - pos.z, d2 = dx * dx + dz * dz;
                    tier = d2 < CarNearM * CarNearM ? 0 : d2 < CarMidM * CarMidM ? 1 : d2 < CarFarM * CarFarM ? 2 : 3;
                }
                // Compact animals and limb-only movement kept every pose before interest filtering.
                // Preserve that cadence for relevant viewers; it is not a far-store maintenance requirement.
                bool forceHere = force || fullRate && (tier < 3);
                if (tier == 3 && false && !forceHere) continue;   // A/B: the old cut-off
                if (tier > 0 && !forceHere)
                {
                    float iv = tier == 1 ? CarMidInterval : tier == 2 ? CarFarInterval : CarBeyondInterval;
                    // states arrive ~50 ms apart with jitter: due a little early rather than a whole state late
                    if (o.LastCarState.TryGetValue(net, out float last) && now - last < iv - 0.025f) { CarStatesThinned++; continue; }
                }
                o.LastCarState[net] = now;
                if (reliable) T.Send(o.Conn, w, SteamTransport.SendReliable);
                else Queue(o, w);
                CarStatesSent++; CarTierSends[tier]++;
            }
        }

        public IEnumerable<string> PlayerNames()
        {
            foreach (var p in _peers.Values) if (p.Ready) yield return p.Name + " (#" + p.Id + ")";
        }

        public string StatusJson()
        {
            int ready = 0;
            foreach (var p in _peers.Values) if (p.Ready) ready++;
            return "{\"port\":" + Port + ",\"peers\":" + _peers.Count + ",\"ready\":" + ready + ",\"statesRelayed\":" + StatesRelayed +
                   ",\"posesRelayed\":" + PosesRelayed + ",\"batches\":" + BatchesSent + ",\"batchedMsgs\":" + BatchedMsgs +
                   ",\"skipped\":" + StatesSkipped + ",\"tiers\":[" + TierSends[0] + "," + TierSends[1] + "," + TierSends[2] + "]" +
                   ",\"carStatesSent\":" + CarStatesSent + ",\"carStatesThinned\":" + CarStatesThinned + ",\"carTiers\":[" + CarTierSends[0] + "," + CarTierSends[1] + "," + CarTierSends[2] + "," + CarTierSends[3] + "]" +
                   ",\"rejected\":" + Rejected + ",\"bytesIn\":" + T.BytesIn + ",\"bytesOut\":" + T.BytesOut + ",\"msgIn\":" + T.MessagesIn +
                   ",\"msgOut\":" + T.MessagesOut + ",\"sendErrors\":" + T.SendErrors + ",\"sendQueued\":" + T.Outbox.Queued + ",\"sendFlushed\":" + T.Outbox.Flushed + ",\"last\":" + Json.Str(T.LastEvent) + "}";
        }

        public void Dispose() => T.Dispose();
    }

    public sealed partial class MpClient : IDisposable
    {
        internal static Action<byte, NetReader> DiagnosticMessage;
        public readonly SteamTransport T;
        internal interface IClientController
        {
            string Name { get; }
            bool Silent { get; }
            Vector3d Position { get; }
            float Yaw { get; }
            uint SeatNet { get; }
            int SeatIndex { get; }
            bool Wants(byte type);
            void Receive(byte type, NetReader reader);
            void Tick(int myId);
        }
        internal Action ControllerStateSent;
        internal IClientController Player;       // a player bot (PlayerBotCore): its own moves, seat and claims instead of Bot's circle
        internal string JoinAddress;     // joined by IP: where (a player bot made in this game joins the same way)
        public int MyId = -1;
        public int ServerSeed;
        public string RejectReason;
        public byte RejectCode;
        /// Why this join or session ended, as the player reads it (JoinErrors): set with RejectReason.
        public JoinError Error;
        private string _password = "";

        /// The password sent to the host. Cleaned on the way in, so every route into it behaves the same
        /// (the panel, the join-by-address path, the join-by-friend path and the dedicated server).
        public string Password
        {
            get { return _password; }
            set { _password = SessionSettingsRules.CleanPassword(value); }
        }

        public ulong HostSteamId;
        internal string HostName;
        public bool Lost;   // the connection closed (host left, kicked, network)
        public static float ServerWorldTime = -1f;
        public static float StormLast = -1f, StormNext = -1f;
        public long StatesIn;
        private readonly NetWriter _w = new NetWriter();
        private HSteamNetConnection _conn;
        private bool _helloSent;
        private float _sendAcc;
        private ushort _seq;
        private int _outfitHash;
        private float _outfitCheck;
        public long PosesIn;
        private bool _readySent;
        private float _loadStarted = -1f, _worldSeenAt = -1f;
        private int _spotState; private float _spotAt;   // 0 ask, 1 asked, 2 placing, 3 done (Ready may go)
        public static long JoinPlaced; public static string JoinSpotLast = "";
        private readonly NetWriter W2 = new NetWriter();
        public bool Ready => _readySent;
        internal bool ConnectedToHost => _helloSent;
        internal bool SpotPlaced => _spotState == 3;
        internal bool WorldLoaded => _loadStarted >= 0 && !Mp.HostWorldLoad && DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu && !DataFromMenuScript.s.load && mainscript.s != null && mainscript.s.player != null && mainscript.s.player.loadedmove && menuhandler.s != null && menuhandler.s.currentMainMap != null && menuhandler.s.currentMainMap.firstRun && Mp.Seed() == ServerSeed;

        internal MpClient(SteamTransport transport, IClientController controller)
        {
            Player = controller;
            T = transport;
            _conn = T.Connections[0];
            T.Connected = _ => { if (Player == null) SessionLog.JoinStage("connect"); SendHello(); };
            T.Message = OnTransport;
            T.Disconnected = _ =>
            {
                Lost = true;
                if (RejectReason != null) return;
                Error = JoinErrors.FromSteamEnd(T.LastEndCode, T.LastEndText, T.LastEndUnreached, JoinAddress != null, JoinAddress, HostLabel(), Ready);
                RejectReason = Error.Text;
            };
        }

        /// Who the joiner is joining, for its messages: the host's name once known, else the friend picked.
        private string HostLabel()
        {
            if (!string.IsNullOrEmpty(HostName)) return HostName;
            try { return HostSteamId != 0 && SteamTransport.SteamReady ? Session.Persona(new Steamworks.CSteamID(HostSteamId)) : null; } catch { return null; }
        }

        /// A refusal found here, on the joiner's side (the host's Welcome): ends the join like the host's Reject.
        private void RefuseHere(JoinError e, string reason = null)
        {
            Error = e;
            RejectReason = reason ?? e.Text;
            RejectCode = Protocol.RejectOther;
            Plugin.Log.LogWarning("join refused: " + e.Code + ": " + RejectReason + (e.Details.Length > 0 ? " | " + e.Details : ""));
        }

        /// Tests (tools/oct17.py): the Hello claims this Steam ID instead of this machine's own (a forged identity).


        private void SendHello()
        {
            if (_helloSent) return;
            _helloSent = true;
            _w.Reset(); _w.U8(Protocol.Hello); _w.U16(Protocol.Version); _w.Str(Plugin.Version); _w.U64((DevHooks.ClaimSteamId?.Invoke() ?? 0) is ulong claimed && claimed != 0 ? claimed : Mp.MySteamId());
            _w.Str(Player != null ? Player.Name : Session.MyName());
            // The password goes on the wire cleaned, whatever route it took to get here: the host's side is
            // cleaned when it is stored, so a raw value here would never match and the joiner would be told
            // the password is wrong for typing exactly what the host set.
            _w.Str(SessionSettingsRules.CleanPassword(Password));
            _w.Str(Plugin.GameBuild);   // the game's own build: compared by the host (a mismatch is announced, not refused)
            ModObjects.WriteModList(_w);   // mods using the multiplayer API: must match the host's (ids, versions, file hashes)
            _w.Str(Plugin.BuildIdentity);   // this DLL's own build: other code under the same version is refused (BuildCheck)
            WorldCheck.Write(_w);   // what the world is generated from here: the game's data files, other mods' generator patches
            LoaderModCheck.Write(_w, ModHost.JoinList());   // TLD Loader mods: must match the host's (ids, versions, DLL hashes)
            ModSync.WriteHave(_w, ModSyncHost.Have());   // protocol 65: every mod this game runs, for mod sync's check
            T.Send(_conn, _w, SteamTransport.SendReliable);
        }

        // The host gone quiet: Steam drops the connection only after ~12 s (tools/hostcrash.py: 15 s); until then the
        // host's world just froze here with no word why. The host sends at least the roster every 2 s to every ready
        // player: 5 s of nothing at all and the player is told; told again when it answers.
        private float _heardAt; private bool _silentShown;
        public static float HostSilentNoticeS = 5f;
        private void SilenceCheck()
        {
            if (Player != null || !Ready || _heardAt <= 0f || _silentShown || HostSilentNoticeS <= 0f) return;
            if (Time.realtimeSinceStartup - _heardAt < HostSilentNoticeS) return;
            _silentShown = true;
            Session.Show(1, "", "The host isn't responding...");
        }

        private void OnTransport(HSteamNetConnection connection, NetReader reader)
        {
            if (DevHooks.ClientMessage?.Invoke(this, reader) ?? false) return;
            OnMessage(connection, reader);
        }
        internal void DeliverObservedMessage(NetReader reader) => OnMessage(_conn, reader);
        private readonly NetReader _sub = new NetReader();
        public static long BatchSubErrors;
        private void OnMessage(HSteamNetConnection c, NetReader r)
        {
            _heardAt = Time.realtimeSinceStartup;
            if (_silentShown) { _silentShown = false; Session.Show(1, "", "The host is back."); }
            byte type = r.U8();
            if (Player != null && Player.Wants(type)) { Player.Receive(type, r); return; }
            if (type == Protocol.Batch)
            {
                // the server's per-tick bundle: each message as if it came alone (a message's handler may read to its end)
                while (r.Remaining > 0 && !r.Bad)
                {
                    int at = r.Pos;
                    int n = (int)r.VarU32();
                    if (r.Bad || n <= 0 || n > r.Remaining) break;
                    _sub.Load(n); System.Buffer.BlockCopy(r.Buf, r.Pos, _sub.Buf, 0, n); r.Pos += n;
                    if (_sub.Buf[0] == Protocol.Batch) continue;   // never nested
                    byte subType = _sub.Buf[0]; long t0 = NetMeter.Now();
                    // one bad message is dropped, not the rest of the bundle (the transport's own guard is per Steam message)
                    try { OnMessage(c, _sub); }
                    catch (Exception e) { BatchSubErrors++; if (BatchSubErrors <= 20) Plugin.Log.LogError($"net message handler (in a batch, {BatchSubErrors} so far): " + e); }
                    NetMeter.Received(subType, r.Buf, r.Pos - n, n, r.Pos - at, c.m_HSteamNetConnection, t0, T.ServerSide);
                }
                return;
            }
            switch (type)
            {
                case Protocol.Welcome: MessageWelcome(r); return;
                case Protocol.JoinLoading: MessageJoinLoading(r); return;
                case Protocol.SessionSettings: MessageSessionSettings(r); return;
                case Protocol.JoinSpot: MessageJoinSpot(r); return;
                case Protocol.Reject: MessageReject(r); return;
                case Protocol.Chat: MessageChat(r); return;
                case PlayerSave.Restore: PlayerSave.ClientRestoreIn(r); break;
                case Tpa.GoMsg: MessageTpaGoMsg(r); return;
                case Reports.SharedChunk: MessageReportsSharedChunk(r); return;
                case Reports.ReportAsk: MessageReportsReportAsk(r); return;
                case TelemetryMarks.Message: MessageTelemetryMarksMessage(r); return;
                case Reports.MarkRename: MessageReportsMarkRename(r); return;
                // The developer plugin supplies these diagnostic replies; normal clients need no handler.
                case 106:
                case 108:
                case 109: MessageDiagnostic(type, r); return;
                case Protocol.Roster: MessageRoster(r); return;
                case Protocol.Voice: MessageVoice(r); return;
                case Protocol.PlayerJoined: MessagePlayerJoined(r); return;
                case Protocol.OtherPose: MessageOtherPose(r); return;
                case Entities.HandoverState:
                case Entities.WorldClock: case Entities.RadioSync: case Entities.PhysLockSync: case Entities.StormSync: case Entities.Assigned: case Entities.Add: case Entities.RemoveItem: case Entities.SleepSync: case Entities.ContactImpulse: case Entities.DetachReq: case Entities.State: case Entities.CompactState: case Entities.Owner: case Entities.PartDetached: case Entities.LeaseGrant: case Entities.LeaseTaken: case Entities.LeaseFreed: case Entities.Resync: case Entities.Edit: case Entities.ShotgunIn: case Entities.PushIn: case Entities.AttachSync: case Entities.HitchRequest: case Entities.HitchCommand: case Entities.HitchFreeze: case Entities.HitchFrozen: case Entities.HitchResult: case Entities.AttachReq: case Entities.CensusRepair: case Entities.CensusAsk: case Entities.CensusReply: case Entities.DetachSync: case PlayerCombat.PlayerDamage: case Entities.ShotFx: case Entities.ExplodeReq: case Entities.ExplosionFx: case Entities.PlayerSound: case Entities.BreakHit: case Entities.BreakFx: case Entities.CarTune: case Entities.ModData: case Entities.WorldBreak: case Entities.AiState: case Entities.AiSound: case Entities.PoiUsable:
                case Protocol.LiveUsable: case Entities.RabbitState: case Entities.RabbitFx: case Entities.Worn: case Entities.MemberGone: case Entities.IgnitionKey: MessageEntities(type, r); return;
                case Protocol.OtherOutfit: MessageOtherOutfit(r); return;
                case Protocol.ModsNeeded: if (MyId <= 0 && NeededMods == null) NeededMods = ModSync.Read(r); break;   // null: unreadable
                case ModObjects.ModAssigned: case ModObjects.ModAdd: case ModObjects.ModRecord: case ModObjects.ModEdit: case ModObjects.ModOwner:
                case ModObjects.ModRemove: case ModObjects.ModPose: case ModObjects.ModEvent: case ModObjects.ModClock:
                case ModObjects.ModState: case ModObjects.ModStore: case ModObjects.ModSetting: case ModObjects.ModEdited: case ModObjects.ModResync: MessageModObjects(type, r); return;
                case Protocol.PlayerLeft: MessagePlayerLeft(r); return;
                case Protocol.OtherState: MessageOtherState(r); return;
            }
        }

        private void MessageWelcome(NetReader r)
        {
            MyId = (int)r.VarU32(); ServerSeed = r.I32(); r.U16(); int car = r.I32(), map = r.I32();
            ServerWorldTime = !r.Bad ? r.F32() : -1f;   // -1: an old server without the field
            StormLast = !r.Bad ? r.F32() : -1f; StormNext = !r.Bad ? r.F32() : -1f;
            if (!EntityNumbers.Finite(ServerWorldTime)) ServerWorldTime = -1f;   // infinity passed the `>= 0` checks
            if (!EntityNumbers.Finite(StormLast) || !EntityNumbers.Finite(StormNext)) StormLast = StormNext = -1f;
            var hostMode = !r.Bad && r.Remaining >= 16 ? GameMode.Read(r) : default;
            string telemetrySid = r.Str(); double hostClock = r.F64(); string telemetryDate = r.Str();
            // an unreadable Welcome: another build of the mod. It returned with no word, and the join hung on "Connecting".
            if (r.Bad || !MarkFiles.Date(telemetryDate) || telemetrySid == null || telemetrySid.Length != 16 || !ulong.TryParse(telemetrySid, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out _) || double.IsNaN(hostClock) || double.IsInfinity(hostClock))
            { RefuseHere(JoinErrors.Make(JoinErrors.HostData, new Dictionary<string, string> { ["details"] = "The host's Welcome message couldn't be read (session id, date or clock)." })); return; }
            if (!SessionSettingsSnapshot.TryRead(r, out var hostSettings))
            {
                // A malformed session-settings snapshot is REFUSED, and the join ends with a REASON the
                // joiner can see. It used to `return` silently: the join then hung with no message at
                // all (the joiner's "Connecting to the host" never ended and nothing said why).
                RejectReason = SessionSettingsPolicy.MalformedSnapshotReason();
                RejectCode = Protocol.RejectOther;
                RefuseHere(JoinErrors.Make(JoinErrors.HostData, new Dictionary<string, string> { ["details"] = RejectReason }), RejectReason);
                return;
            }
            // the host's terrain mode (protocol 51): an old host sends none, then the joiner keeps the game's own terrain
            bool hasTerrain = TerrainModeSync.Read(r, out var hostTerrain);
            string hostSource = hasTerrain && r.Remaining > 0 ? r.Str() : null;   // protocol 65: the host's add-on landscape
            string hostOptions = hostSource != null && r.Remaining > 0 ? r.Str() : null;   // protocol 67: what its world was made with
            if (r.Bad || r.Remaining != 0) { RefuseHere(JoinErrors.Make(JoinErrors.HostData, new Dictionary<string, string> { ["details"] = r.Bad ? "The host's Welcome message ends early." : "The host's Welcome message has " + r.Remaining + " unread bytes." })); return; }
            // The 2023 world is made on every machine by the 2023 build's own code: without its files here the
            // joiner would build a different world, so the join ends with how to get them
            string oldRefusal = hasTerrain ? WorldGen.Old2023.OldBuildFiles.JoinRefusal(hostTerrain, WorldGen.Old2023.OldBuild.Available) : null;
            if (oldRefusal != null)
            {
                RejectReason = oldRefusal;
                RejectCode = Protocol.RejectOther;
                RefuseHere(JoinErrors.Make(JoinErrors.OldTerrain, new Dictionary<string, string> { ["command"] = WorldGen.Old2023.OldBuildFiles.DownloadCommand, ["details"] = oldRefusal }));
                return;
            }
            // The client is now bound to this host's session token: a later snapshot that carries a
            // different token did not come from this session's host and is refused.
            SessionSettingsSnapshot.BindToHost(hostSettings.SessionToken);
            DeveloperAccess.ApplyClientSnapshot(hostSettings, true);
            if (hasTerrain) WorldGen.TerrainHooks.TakeHost(hostTerrain);
            TLDRevamp.Multiplayer.TerrainApi.TakeHost(hostSource, hostOptions);
            if (Player == null) WorldCheck.SessionBegins(host: false);   // before the host's world loads here
            if (Player == null)
            {
                SessionLog.Sid = telemetrySid;
                SessionLog.SessionDate = telemetryDate;
                ModObjects.ResetClock(hostClock - Time.realtimeSinceStartupAsDouble);
                SessionLog.JoinStage("worldData");
            }
            _outfitCheck = 99f;
            if (Player != null) { _readySent = true; W2.Reset(); W2.U8(Protocol.Ready); T.Send(_conn, W2, SteamTransport.SendReliable); return; }
            if (map != Mp.MapType()) { RefuseHere(JoinErrors.Make(JoinErrors.MapType, new Dictionary<string, string> { ["host"] = Mp.MapTypeName(map), ["you"] = Mp.MapTypeName(Mp.MapType()) })); return; }
            // load the host's world: a fresh game with its seed and start car (the connection survives the scene
            // load); the host owns the save, so this world never autosaves
            TestSafety.InHostWorld = true;
            GameMode.TakeHost(hostMode);   // before the world loads: survival, enemies, biome as the host has them
            RemotePlayers.Clear();
            Entities.ClientWorldReload();
            DataFromMenuScript.s.seed = ServerSeed;
            DataFromMenuScript.s.startcar = (itemdatabase.CarType)car;
            _loadStarted = Time.realtimeSinceStartup;
            Mp.HostWorldLoad = true;
            if (DataFromMenuScript.s.mainmenu) menuhandler.s.PressedStart(); else menuhandler.s.PressedRestart();
        }

        private void MessageJoinLoading(NetReader r)
        {
            if (Player == null) JoinLoading.Manifest(r);
        }

        private void MessageSessionSettings(NetReader r)
        {
            if (SessionSettingsSnapshot.TryRead(r, out var updated) && r.Remaining == 0 && Player == null &&
                SessionSettingsSnapshot.AcceptFromBoundHost(updated))
            {
                DeveloperAccess.ApplyClientSnapshot(updated, false);
                // The panel's rows are filled on every refresh now, but the host may have changed a
                // setting while this client's panel was closed: the rows are refreshed here so the
                // panel never shows a stale value.
                MpScreen.RefreshSessionRows();
            }
        }

        private void MessageJoinSpot(NetReader r)
        {
            bool has = r.U8() == 1; double gx = has ? r.F64() : 0, gz = has ? r.F64() : 0;
            if (r.Bad || _spotState != 1) return;
            if (!has) { _spotState = 3; JoinSpotLast = "start"; return; }
            GroundPlacement.PlaceAt(gx, gz); JoinPlaced++;
            JoinSpotLast = gx.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "," + gz.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            _spotState = 2; _spotAt = Time.realtimeSinceStartup;
        }

        internal ModSync.HostList NeededMods;

        private void MessageReject(NetReader r)
        {
            RejectReason = r.Str(); RejectCode = r.Remaining > 0 ? r.U8() : Protocol.RejectOther;
            // the code and its facts after them (protocol 65); an older host's text is read back into the catalog
            Error = JoinErrors.Read(r, RejectReason) ?? JoinErrors.FromLegacy(RejectReason, RejectCode);
            if (RejectReason == null) RejectReason = Error.Text;
            Plugin.Log.LogInfo("join refused by the host: " + Error.Code + ": " + RejectReason);
            // a newer host: the error panel's "Update to join" (JoinErrors.ExtraAction, set by Updater.UpdateCheck) asks
        }

        private void MessageChat(NetReader r)
        {
            if (Player == null) Session.ChatIn(r);
        }

        private void MessageTpaGoMsg(NetReader r)
        {
            if (Player == null) Tpa.GoIn(r);
        }

        private void MessageReportsSharedChunk(NetReader r)
        {
            if (Player == null) Reports.ClientChunk(r);
        }

        private void MessageReportsReportAsk(NetReader r)
        {
            if (Player == null) Reports.ClientAsk(r);
        }

        private void MessageTelemetryMarksMessage(NetReader r)
        {
            if (Player == null) TelemetryMarks.Client(r);
        }

        private void MessageReportsMarkRename(NetReader r)
        {
            if (Player == null) Reports.ClientRename(r);
        }

        private void MessageDiagnostic(byte type, NetReader r)
        {
            if (Player == null) DiagnosticMessage?.Invoke(type, r);
        }

        private void MessageRoster(NetReader r)
        {
            if (Player == null) Session.RosterIn(r);
        }

        private void MessageVoice(NetReader r)
        {
            if (Player == null) Voice.In(r);
        }

        private void MessagePlayerJoined(NetReader r)
        {
 int id = (int)r.VarU32(); ulong sid = r.U64(); string name = Session.CleanName(r.Str()); if (id == 0) HostName = name; if (Player == null) RemotePlayers.Joined(id, name, sid);
        }

        private void MessageOtherPose(NetReader r)
        {
            int id = (int)r.VarU32(); var pose = PlayerLook.ReadPose(r);
            if (pose == null) return;
            PosesIn++;
            if (Player == null) RemotePlayers.Pose(id, pose);
        }

        private void MessageEntities(byte type, NetReader r)
        {
            if (Player == null) Entities.ClientReceive(type, r);
        }

        private void MessageOtherOutfit(NetReader r)
        {
            int id = (int)r.VarU32();
            if (PlayerLook.ReadOutfit(r, out int sel, out var en, out var col) && Player == null) RemotePlayers.Outfit(id, sel, en, col);
        }

        private void MessageModObjects(byte type, NetReader r)
        {
            if (Player == null) ModObjects.ClientReceive(type, r);
        }

        private void MessagePlayerLeft(NetReader r)
        {
 int id = (int)r.VarU32(); if (Player == null) RemotePlayers.Left(id);
        }

        private void MessageOtherState(NetReader r)
        {
            int id = (int)r.VarU32(); ushort seq = r.U16(); double stamp = Protocol.ReadStamp(r); var pos = Protocol.ReadPos(r); float yaw = Protocol.ReadYaw(r);
            Protocol.ReadSeat(r, out uint seatNet, out int seatIdx, out var foot);
            if (r.Bad) return;
            StatesIn++;
            if (Player == null) SessionLog.JoinStage("firstState");
            if (Player == null) RemotePlayers.State(id, seq, pos, yaw, seatNet, seatIdx, stamp, foot);
        }

        public void Tick()
        {
            if (Player != null && Player.Silent) return;   // a crashed player bot: nothing read, nothing sent
            DevHooks.ClientTick?.Invoke(this);
            T.MaxPollMs = Player == null && Fixes.StreamReceiveBudget.Enabled ? Fixes.StreamReceiveBudget.BudgetMs : 0;
            T.Poll();
            if (MyId <= 0) return;
            SilenceCheck();
            if (!_readySent)
            {
                // Ready once the host's world stands here: not in the menu, our player exists, same seed, a few seconds in
                bool inWorld = DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu && mainscript.s != null && mainscript.s.player != null
                               && Mp.Seed() == ServerSeed && Time.realtimeSinceStartup - _loadStarted > 3f;
                if (!inWorld) { _worldSeenAt = -1f; return; }
                if (_worldSeenAt < 0) _worldSeenAt = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - _worldSeenAt < 3f) return;
                TestSafety.InHostWorld = true;
                if (ServerWorldTime >= 0f) { try { EntityWorldClock.ApplyWorldTime(ServerWorldTime, true); } catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("Mp.ApplyJoinWorldTime", quietError); } ServerWorldTime = -1f; }   // relative shift (SetStartTime is for before the clock starts); the Ready reply corrects the load time
                if (StormLast >= 0f && StormNext >= 0f && mainscript.s.sandStormSpawn != null)
                {
                    try
                    {
                        mainscript.s.sandStormSpawn.lastTime = Time.time + StormLast;   // the same conversion the world load uses
                        mainscript.s.sandStormSpawn.nextTime = StormNext;
                    }
                    catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("Mp.ApplyJoinStorm", quietError); }
                    StormLast = StormNext = -1f;
                }
                // where to stand: asked of the host, placed on the ground there (held until it is generated), then Ready —
                // so "ready" means standing where the player will play (tests teleport the moment they see it)
                float nowS = Time.realtimeSinceStartup;
                if (_spotState == 0) { W2.Reset(); W2.U8(Protocol.SpotReq); T.Send(_conn, W2, SteamTransport.SendReliable); _spotState = 1; _spotAt = nowS; return; }
                if (_spotState == 1) { if (JoinLoading.Visible || nowS - _spotAt < 6f) return; _spotState = 3; JoinSpotLast = "no answer"; }
                if (_spotState == 2) { if (GroundPlacement.TpBusy && (JoinLoading.Visible || nowS - _spotAt < 30f)) return; _spotState = 3; }
                if (JoinLoading.Visible && !JoinLoading.GeometryReady) return;
                W2.Reset(); W2.U8(Protocol.Ready);
                W2.U8((byte)(JoinLoading.Visible ? 1 : 0));
                if (JoinLoading.Visible) Protocol.WritePos(W2, Mp.LocalGlobal());
                T.Send(_conn, W2, SteamTransport.SendReliable);
                _readySent = true; _heardAt = Time.realtimeSinceStartup;   // silence counts from here: the world load before it was long (a false notice at every join)
                PlayerSave.ClientReady();
                return;
            }
            _sendAcc += Time.unscaledDeltaTime;
            Player?.Tick(MyId);
            if (_sendAcc < 1f / Protocol.StateHz) return;
            _sendAcc -= 1f / Protocol.StateHz;
            if (_sendAcc > 1f / Protocol.StateHz) _sendAcc = 0;
            var g = Player != null ? Player.Position : Mp.LocalGlobal();
            float yaw = Player != null ? Player.Yaw : Mp.LocalYaw();
            _w.Reset(); _w.U8(Protocol.State); _w.U16(++_seq); Protocol.WriteStamp(_w, Time.realtimeSinceStartupAsDouble); Protocol.WritePos(_w, g); Protocol.WriteYaw(_w, yaw);
            uint sNet = 0; int sIdx = 0; var foot = default(Protocol.Footing);
            if (Player == null) { EntitySeats.LocalSeat(out sNet, out sIdx); Entities.LocalFooting(out foot); }
            else if (Player != null) { sNet = Player.SeatNet; sIdx = Player.SeatIndex; }
            Protocol.WriteSeat(_w, sNet, sIdx, foot);
            T.Send(_conn, _w, SteamTransport.SendUnreliable);
            if (Player != null) { ControllerStateSent?.Invoke(); return; }
            _w.Reset(); _w.U8(Protocol.Pose);
            if (PlayerLook.WriteLocalPose(_w)) T.Send(_conn, _w, SteamTransport.SendUnreliable);
            _outfitCheck += 1f / Protocol.StateHz;
            if (_outfitCheck >= 2f && PlayerLook.LocalOutfit(out int sel, out var en, out var col))
            {
                _outfitCheck = 0;
                int h = PlayerLook.OutfitHash(sel, en, col);
                if (h != _outfitHash)
                {
                    _outfitHash = h;
                    _w.Reset(); _w.U8(Protocol.Outfit); PlayerLook.WriteOutfit(_w, sel, en, col);
                    T.Send(_conn, _w, SteamTransport.SendReliable);
                }
            }
        }

        internal void SendRaw(NetWriter w, int flags) => T.Send(_conn, w, flags);
        internal bool SendReport(NetWriter w) => T.SendBackground(_conn, w);
        internal bool SendReportState(NetWriter w) => T.Send(_conn, w, SteamTransport.SendReliable);
        /// Leaving: close with linger, so what was just sent (the last player record) still goes out.
        internal void Leave() => T.Close(_conn, "left");

        public string StatusJson() =>
            "{\"id\":" + MyId + ",\"name\":" + Json.Str(Session.MyName()) + ",\"ready\":" + (_readySent ? "true" : "false") + ",\"serverSeed\":" + ServerSeed + ",\"mySeed\":" + Mp.Seed() + ",\"reject\":" + Json.Str(RejectReason) +
            ",\"statesIn\":" + StatesIn + ",\"posesIn\":" + PosesIn + ",\"bytesIn\":" + T.BytesIn + ",\"bytesOut\":" + T.BytesOut + ",\"last\":" + Json.Str(T.LastEvent) +
            ",\"ping\":" + (T.Connections.Count > 0 ? T.Status(T.Connections[0]).Ping : -1) + ",\"lag\":" + Json.Str(DevHooks.LagInfo?.Invoke() ?? "off") + "}";

        public void Dispose() => T.Dispose();
    }

    /// Other players, shown with the game's own character model (syncScript.playerPrefab, as the official MP spawns
    /// it: IK started, multiplayer outfit, name tag) — without the official MP's world-generation centre per player
    /// and without its dynamic rigidbody (docs §4c). Placed from global coordinates through this machine's own
    /// floating origin; limbs from PlayerLook poses, clothes from outfits. Capsule only if the prefab is missing.
    public static partial class RemotePlayers
    {
        internal readonly struct ReproObservation
        {
            internal readonly bool Has;
            internal readonly Vector3d Target;
            internal readonly uint SeatNet;
            internal readonly int SeatIdx;
            internal ReproObservation(bool has, Vector3d target, uint net, int seat) { Has = has; Target = target; SeatNet = net; SeatIdx = seat; }
        }
        internal static IReadOnlyList<ReproObservation> ObservedReproPlayers
        {
            get
            {
                var rows = new List<ReproObservation>();
                foreach (var p in All.Values) rows.Add(new ReproObservation(p.Has, p.Target, p.SeatNet, p.SeatIdx));
                return rows;
            }
        }
        private sealed class Rp
        {
            public int Id; public GameObject Go; public mpplayerscript Mp; public playermodeloutfitscript Look;
            public Collider[] Cols; public CharacterController[] Ccs;   // mpplayerscript.Start() re-enables colliders 3 s after spawn — keep them dead
            public Vector3d Target; public float Yaw; public ushort Seq; public bool Has; public string Name; public ulong SteamId;
            public uint SeatNet; public int SeatIdx; public Transform SeatedOn;
            public double TelemetryStamp = -1;
            public uint CachedSeatNet; public int CachedSeatIdx; public Transform CachedCarRoot, CachedSeat;   // SeatTransformCached
            public bool FarHidden;   // seated in a car not loaded here, far away: hidden with it (RemotePlayers.Tick)
            /// The player is dead (the host learned it from the player's own record: the record's dead flag). The
            /// remote body is hidden while it is dead: the corpse that is shared stands there instead, so the other
            /// machines do not see a body standing upright next to its own corpse.
            public bool Dead;
            public PoseInterpolator Ip; public double LastStamp = -1; public Vector3d LastPos;   // walking: played back from the sender's clock
            public Protocol.Footing Foot; public PoseInterpolator FootIp; public double FootLastStamp = -1; public Vector3 FootLast;   // standing on a shared object: in its frame
            public readonly Queue<PlayerLook.Pose> PoseQ = new Queue<PlayerLook.Pose>(); public bool PosePlaying; public float PoseNext, LastPoseAt;
            public readonly RidingPose Riding = new RidingPose();
            public readonly PlayerLook.Pose RidingSample = new PlayerLook.Pose();
            public int RidingShownFrame = -1;
            // a driver's hands placed here (RemotePlayers.DriverHands): current target, glide start, the last drawn pose
            public readonly object[] HandId = new object[2]; public readonly float[] HandSince = new float[2]; public readonly int[] HandShownFrame = new int[2];
            public readonly Vector3[] HandFromPos = new Vector3[2], HandShownPos = new Vector3[2];
            public readonly Quaternion[] HandFromRot = new Quaternion[2], HandShownRot = new Quaternion[2];
            public Transform ReachTo; public float ReachUntil; public int ReachHand;
            public double RidingShownClock;
            public readonly float[] PoseGaps = new float[60]; public int PoseGapN;   // ms between poses handed to the game (diagnostics)
            public readonly float[] Speeds = new float[240]; public int SpeedN; public Vector3d LastShown; public bool HasShown;   // body speed per frame (diagnostics: smoothness)
        }
        /// Last outfit per player: a body re-created (its model went with a car it sat in) gets it back — the prefab's
        /// default shows BOTH characters' renderers (male and female in each other) until an outfit is applied.
        private sealed class Look { public int Sel; public bool[] En; public Color[] Col; }
        private static readonly Dictionary<int, Look> Looks = new Dictionary<int, Look>();
        public static long OutfitsReapplied;
        internal static void ObserveRiders(Action<Transform, int, uint, bool, Transform> observe)
        {
            foreach (var rp in All.Values)
                if (rp.Go != null && rp.Go.activeInHierarchy)
                    observe(rp.Go.transform, rp.Id, rp.SeatNet != 0 ? rp.SeatNet : rp.Foot.Net, rp.SeatNet != 0, rp.SeatedOn);
        }
        private static readonly Dictionary<int, Rp> All = new Dictionary<int, Rp>();
        /// Test (mp relplayers): every remote body shown here.
        public static IEnumerable<KeyValuePair<int, Transform>> ShownBodies()
        {
            foreach (var kv in All) if (kv.Value.Go != null && kv.Value.Go.activeInHierarchy) yield return new KeyValuePair<int, Transform>(kv.Key, kv.Value.Go.transform);
        }
        public static int Count => All.Count;

        /// The host learned that a player died (its own per-player record says so). The remote body is hidden: the
        /// corpse that is shared is what the other machines see where the player fell.
        public static void SetDead(int id, bool dead)
        {
            if (!All.TryGetValue(id, out var rp)) return;
            if (rp.Dead == dead) return;
            rp.Dead = dead;
            DeadStates++;
            if (rp.Go != null) rp.Go.SetActive(!dead);
        }

        /// How many times a remote body's dead state changed (the host's view of the other players' deaths).
        public static long DeadStates;
        // Use received global positions, including hidden seated players and players without a model.
        // Start the owner's live stream in the add range, before a viewer reaches the pose range.
        internal static bool EntityViewerNear(Vector3d at, double range)
        {
            foreach (var rp in All.Values)
                if (InterestRules.Within(rp.Has, rp.Target.x - at.x, rp.Target.z - at.z, range)) return true;
            return false;
        }
        internal static void CaptureTelemetry(TelemetryState s)
        {
            foreach (var rp in All.Values)
            {
                TelemetryPrivacy.Name(rp.Name);
                s.Add(new StatePlayer { Id = rp.Id, Name = rp.Name, HasPos = rp.Has, X = rp.Target.x, Y = rp.Target.y, Z = rp.Target.z, St = s.St, PoseSt = rp.TelemetryStamp >= 0 ? rp.TelemetryStamp : double.NaN, Net = rp.SeatNet, Seat = rp.SeatIdx });
            }
        }
        public static long StatesDropped, Poses, Outfits;

        public static void Joined(int id, string name, ulong steamId = 0)
        {
            TelemetryPrivacy.Name(name); TelemetryPrivacy.Identity(steamId);
            if (SteamTransport.SteamReady && steamId != 0) Session.Persona(new Steamworks.CSteamID(steamId));
            if (All.TryGetValue(id, out var existing))
            {
                if (name != "?") { existing.Name = name; SetName(existing); }
                if (steamId != 0) existing.SteamId = steamId;
                return;
            }
            var rp = new Rp { Id = id, Name = name, SteamId = steamId };
            SessionLog.Event("join", from: id);
            var prefab = syncScript.s != null ? syncScript.s.playerPrefab : null;
            if (prefab != null)
            {
                rp.Go = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.Euler(0f, -90f, 0f));
                foreach (var ik in rp.Go.GetComponentsInChildren<IKscript>()) ik.FStart();
                rp.Look = rp.Go.GetComponent<playermodeloutfitscript>();
                if (rp.Look != null)
                {
                    rp.Look.isMultiplayer = true;
                    if (Looks.TryGetValue(id, out var lk)) { ApplyLook(rp, lk.Sel, lk.En, lk.Col); OutfitsReapplied++; }
                    else rp.Look.Refresh(fromMultiplayer: true);   // one character shown until theirs arrives
                }
                rp.Mp = rp.Go.GetComponent<mpplayerscript>();
                if (rp.Mp != null) { rp.Mp.steamID = steamId; rp.Mp.nameText = rp.Go.GetComponentInChildren<helptextscript>(); Bodies.Add(rp.Mp); }
                foreach (var rb in rp.Go.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
                // display-only: the prefab's CharacterController and colliders PUSH real physics — a seated remote
                // body inside a car depenetrated the car every frame (the rolling/freak-out bug). The prefab's own
                // mpplayerscript.Start() re-enables its colliders 3 s after spawn, so this is not a one-time strip:
                // Tick() re-disables them forever (rp.Cols/rp.Ccs).
                rp.Ccs = rp.Go.GetComponentsInChildren<CharacterController>(true);
                foreach (var cc in rp.Ccs) cc.enabled = false;
                rp.Cols = rp.Go.GetComponentsInChildren<Collider>(true);
                foreach (var col in rp.Cols) col.enabled = false;
                AddStimulus(rp);   // after the strip: it is not one of the killed colliders
                SetName(rp);
            }
            else
            {
                rp.Go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                UnityEngine.Object.Destroy(rp.Go.GetComponent<Collider>());
            }
            rp.Go.name = "TLDRevampRemotePlayer" + id;
            rp.Go.AddComponent<RidingRender>().Player = id;
            rp.Go.SetActive(false);
            All[id] = rp;
            ModObjects.OnPlayerJoined(id, name);
        }
        public static long StimuliAdded;
        private static void AddStimulus(Rp rp)
        {
            if (rp.Mp == null) return;
            var head = rp.Mp.anim != null && rp.Mp.anim.HHTarget != null ? rp.Mp.anim.HHTarget : rp.Mp.THead;
            var src = FindLocalStimulus();
            if (head == null || src == null) return;
            var go = new GameObject("TLDRevampStimul") { layer = src.gameObject.layer };
            go.transform.SetParent(head, false);
            var sc = go.AddComponent<SphereCollider>();
            var ssc = src.GetComponent<SphereCollider>();
            sc.radius = ssc != null ? ssc.radius : 0.2f;
            var st = go.AddComponent<stimulscript>();
            st.visible = true; st.sound = false; st.smell = src.smell;
            st.DontStartCheckingAudioSources = true; st.audioSources = new AudioSource[0];
            st.stimuls = new List<stimul>();
            foreach (var x in src.stimuls) st.stimuls.Add(new stimul(x.pos, x.tipus, x.value));
            StimuliAdded++;
        }

        private static stimulscript FindLocalStimulus()
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null) return null;
            foreach (var st in pl.GetComponentsInChildren<stimulscript>(true))
                if (st.visible && st.stimuls != null && st.stimuls.Count > 0 && st.GetComponent<Collider>() != null && !st.GetComponent<Collider>().isTrigger) return st;
            return null;
        }

        /// Our remote bodies. mpplayerscript turns its colliders back on by itself — 3 s after Start and 1 s after
        /// standing up (EnableCollidersWithDelay) — and a live collider inside a car's real body pushes the car.
        /// EnableColliders is where every such call lands: for these bodies it can only switch them off.
        internal static readonly HashSet<mpplayerscript> Bodies = new HashSet<mpplayerscript>();
        public static long CollidersBlocked;

        [HarmonyLib.HarmonyPatch(typeof(mpplayerscript), nameof(mpplayerscript.EnableColliders))]
        private static class NoRemoteColliders
        {
            [HarmonyLib.HarmonyPrefix]
            private static void Prefix(mpplayerscript __instance, ref bool _enable)
            {
                if (_enable && Bodies.Contains(__instance)) { _enable = false; CollidersBlocked++; }
            }
        }

        private static void SetName(Rp rp)
        {
            if (rp.Mp != null && rp.Mp.nameText != null) rp.Mp.nameText.Text = new[] { rp.Name };
        }

        /// Players who left this session (ids are never reused: MpServer._nextId). A state or outfit for an unknown id makes
        /// a new body ("?") — one arriving after PlayerLeft (unreliable, overtaken on the wire by the reliable PlayerLeft)
        /// brought the leaver back as a nameless body standing where they were, for good.
        private static readonly HashSet<int> Gone = new HashSet<int>();
        public static long LateForGone;

        /// Ids and names of the other players (the modding API's player list).
        internal static IEnumerable<KeyValuePair<int, string>> Names()
        {
            foreach (var kv in All) yield return new KeyValuePair<int, string>(kv.Key, kv.Value.Name);
        }

        public static void Left(int id)
        {
            SessionLog.Event("leave", from: id);
            if (All.TryGetValue(id, out var leaving)) ModObjects.OnPlayerLeft(id, leaving.Name);
            Gone.Add(id);
            if (RemoteTrace && All.ContainsKey(id)) Plugin.Log.LogInfo($"RemoteTrace: Left(id {id}) — All.Count {All.Count}");
            if (!All.TryGetValue(id, out var rp)) return;
            if (rp.Mp != null) Bodies.Remove(rp.Mp);
            if (rp.Go != null) UnityEngine.Object.Destroy(rp.Go);
            All.Remove(id); Looks.Remove(id);
        }

        public static void State(int id, ushort seq, Vector3d global, float yaw, uint seatNet = 0, int seatIdx = 0, double stamp = -1, Protocol.Footing foot = default)
        {
            if (Gone.Contains(id)) { LateForGone++; return; }
            if (All.TryGetValue(id, out var dead) && dead.Go == null)
            {
                // the model went with a car that was streamed out (it was sitting in it): make a new one
                if (RemoteTrace) Plugin.Log.LogInfo($"RemoteTrace: id {id} Go destroyed (seatedOn {(dead.SeatedOn != null ? "car" : "none")}, parent {(dead.Go != null && dead.Go.transform.parent != null ? dead.Go.transform.parent.name : "none")}) — recreating");
                All.Remove(id); Joined(id, dead.Name, dead.SteamId);
            }
            if (!All.TryGetValue(id, out var rp)) { Joined(id, "?"); rp = All[id]; }
            // unreliable: drop anything older than what we have (sequence wraps at 65536)
            if (rp.Has && (short)(seq - rp.Seq) <= 0) { StatesDropped++; return; }
            if (rp.SeatNet != seatNet || rp.SeatIdx != seatIdx)
            {
                if (rp.SeatNet != 0) SessionLog.Event("seat-leave", rp.SeatNet, slot: rp.SeatIdx, from: id);
                if (seatNet != 0) SessionLog.Event("seat-enter", seatNet, slot: seatIdx, from: id);
            }
            rp.TelemetryStamp = stamp;
            rp.Seq = seq; rp.Target = global; rp.Yaw = yaw; rp.SeatNet = seatNet; rp.SeatIdx = seatIdx;
            // standing on a shared object: its own interpolator in that object's frame (a fresh one per object)
            if (foot.Net != rp.Foot.Net) { rp.FootIp = null; rp.FootLastStamp = -1; }
            rp.Foot = foot;
            if (foot.Net != 0 && stamp >= 0 && stamp > rp.FootLastStamp)
            {
                if (rp.FootIp == null) rp.FootIp = new PoseInterpolator();
                var lv = Vector3.zero;
                if (rp.FootLastStamp >= 0 && stamp - rp.FootLastStamp < 1.0) lv = (foot.Local - rp.FootLast) / (float)(stamp - rp.FootLastStamp);
                rp.FootIp.Add(new PoseInterpolator.Sample { T = stamp, Pos = new Vector3d(foot.Local.x, foot.Local.y, foot.Local.z), Rot = Quaternion.Euler(0f, foot.Yaw, 0f), Vel = lv }, Time.realtimeSinceStartupAsDouble);
                rp.FootLastStamp = stamp; rp.FootLast = foot.Local;
            }
            // walking: into the body's interpolator (seated, the seat carries the body; states then come at 2 Hz and would
            // teach it a long delay — it starts afresh on standing up)
            if (seatNet != 0 || stamp < 0) { rp.Ip = null; rp.LastStamp = -1; }
            else if (stamp > rp.LastStamp)
            {
                if (rp.Ip == null) rp.Ip = new PoseInterpolator();
                var vel = Vector3.zero;
                if (rp.LastStamp >= 0 && stamp - rp.LastStamp < 1.0)
                {
                    double dts = stamp - rp.LastStamp;
                    vel = new Vector3((float)((global.x - rp.LastPos.x) / dts), (float)((global.y - rp.LastPos.y) / dts), (float)((global.z - rp.LastPos.z) / dts));
                }
                rp.Ip.Add(new PoseInterpolator.Sample { T = stamp, Pos = global, Rot = Quaternion.Euler(0f, yaw, 0f), Vel = vel }, Time.realtimeSinceStartupAsDouble);
                rp.LastStamp = stamp; rp.LastPos = global;
            }
            if (!rp.Has)
            {
                rp.Has = true;
                rp.Go.SetActive(true);
                rp.Go.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(global), Quaternion.Euler(0f, yaw, 0f));
            }
        }

        public static void Pose(int id, PlayerLook.Pose pose)
        {
            if (!All.TryGetValue(id, out var rp) || rp.Mp == null || !rp.Has) return;
            var last = rp.Riding.Latest;
            if (last != null && pose.Stamp <= last.Stamp) return;
            rp.Riding.Add(pose);
            if (last != null && (last.Net != pose.Net || last.Epoch != pose.Epoch || last.Seat != pose.Seat)) { rp.PoseQ.Clear(); rp.PosePlaying = false; }
            if (pose.Net != 0)
            {
                PlayerActs.Apply(rp.Mp, pose.Acts);
                if (rp.Mp.GMenus != null) mainscript.s.SetMenus(pose.Menus, rp.Mp.GMenus);
                Poses++;
                return;
            }
            rp.PoseQ.Enqueue(pose);
            while (rp.PoseQ.Count > 12) rp.PoseQ.Dequeue();
        }
        private static void PaceTick(Rp rp)
        {
            if (rp.PoseQ.Count == 0) return;
            float now = Time.unscaledTime, step = 1f / Protocol.StateHz;
            int depth = rp.Ip != null && rp.Ip.Ready ? Mathf.Clamp(Mathf.RoundToInt(rp.Ip.DelayMs / (step * 1000f)), 1, 8) : 1;
            if (!rp.PosePlaying)
            {
                if (rp.PoseQ.Count < depth) return;
                rp.PosePlaying = true; rp.PoseNext = now;
            }
            if (now < rp.PoseNext) return;
            if (rp.PoseQ.Count > depth + 3) while (rp.PoseQ.Count > depth) rp.PoseQ.Dequeue();   // fallen behind: catch up
            ApplyPose(rp, rp.PoseQ.Dequeue());
            rp.PoseNext = Mathf.Max(rp.PoseNext + step, now - step);
            if (rp.PoseQ.Count == 0) rp.PosePlaying = false;   // ran dry: fill up again
        }

        private static void ApplyPose(Rp rp, PlayerLook.Pose pose)
        {
            PlayerLook.Apply(rp.Mp, pose);
            float now = Time.unscaledTime;
            if (rp.LastPoseAt > 0f && now - rp.LastPoseAt < 1f) rp.PoseGaps[rp.PoseGapN++ % rp.PoseGaps.Length] = (now - rp.LastPoseAt) * 1000f;
            rp.LastPoseAt = now;
            Poses++;
        }

        private static string PoseGapStats(Rp rp)
        {
            int n = Math.Min(rp.PoseGapN, rp.PoseGaps.Length);
            if (n < 10) return "null";
            var a = new float[n]; Array.Copy(rp.PoseGaps, a, n); Array.Sort(a);
            return "{\"p10\":" + a[n / 10].ToString("F0") + ",\"p50\":" + a[n / 2].ToString("F0") + ",\"p90\":" + a[n * 9 / 10].ToString("F0") + "}";
        }

        public static void Outfit(int id, int selected, bool[] enabled, Color[] colors)
        {
            if (Gone.Contains(id)) { LateForGone++; return; }
            Looks[id] = new Look { Sel = selected, En = enabled, Col = colors };
            if (!All.TryGetValue(id, out var rp)) { Joined(id, "?"); rp = All[id]; }
            if (rp.Look == null) return;
            ApplyLook(rp, selected, enabled, colors);
            Outfits++;
        }

        private static void ApplyLook(Rp rp, int selected, bool[] enabled, Color[] colors)
        {
            rp.Look.SetData(selected, enabled, colors);
            rp.Look.steamID = new CSteamID(rp.SteamId);
            rp.Look.Refresh(fromMultiplayer: true);
        }

        public static void Tick()
        {
            float k = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
            _traceTick++;
            foreach (var rp in All.Values)
            {
                if (Mp.RemoteTrace && (_traceTick % 300) == 0)
                    Plugin.Log.LogInfo("RemoteTrace: All.Count " + All.Count + " ids[" + string.Join(",", All.Keys) + "] has[" + string.Join(",", All.Values.Select(v => v.Has.ToString())) + "]");
                if (!rp.Has || rp.Go == null) continue;
                var t = rp.Go.transform;
                // seated in a shared car: sit in this machine's copy of that seat (their global position comes from
                // their own, delayed copy of the car — following it would leave them metres behind at speed)
                if (rp.CachedSeatNet != rp.SeatNet || rp.CachedSeatIdx != rp.SeatIdx) { rp.CachedSeatNet = rp.SeatNet; rp.CachedSeatIdx = rp.SeatIdx; rp.CachedSeat = null; }
                var seat = rp.SeatNet != 0 ? EntitySeats.SeatTransformCached(rp.SeatNet, rp.SeatIdx, ref rp.CachedCarRoot, ref rp.CachedSeat) : null;
                if ((_traceTick % 15) == 0)
                {
                    if (rp.Cols != null) foreach (var col in rp.Cols) if (col.enabled) { col.enabled = false; Plugin.Log.LogWarning("RemoteTrace: re-killed a live collider on the remote body " + rp.Go.name); }
                    if (rp.Ccs != null) foreach (var cc in rp.Ccs) if (cc.enabled) cc.enabled = false;
                }
                if (rp.SeatedOn != seat && SeatFlickerTraces < 8)
                {
                    SeatFlickerTraces++;
                    var why = rp.SeatNet == 0 ? "seatNet 0" : Json.Str(EntitySeats.SeatWhy(rp.SeatNet, rp.SeatIdx));
                    Plugin.Log.LogInfo($"seat flicker: {rp.SeatedOn != null} -> {seat != null} {why}");
                }
                if (seat != null)
                {
                    if (rp.SeatedOn != seat) { t.SetParent(seat, false); rp.SeatedOn = seat; }
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.identity;
                }
                else
                {
                    if (rp.SeatedOn != null || t.parent != null) { t.SetParent(null, true); rp.SeatedOn = null; }
                    var ground = rp.Foot.Net != 0 && rp.FootIp != null && rp.FootIp.Ready ? Entities.FootRootOf(rp.Foot.Net) : null;
                    if (ground != null)
                    {
                        // standing on a shared car: in this machine's view of it. From world positions the body came from
                        // the stander's own late view of the car, then late again here: 3 m behind the roof at 30 km/h,
                        // hanging in the air (standride.py, 2026-10-08)
                        rp.FootIp.Evaluate(Time.realtimeSinceStartupAsDouble, Time.unscaledDeltaTime, out var lp, out var lr);
                        t.position = ground.TransformPoint((Vector3)lp);
                        t.rotation = ground.rotation * lr;
                        FootShownFrames++;
                    }
                    else if (rp.Ip != null && rp.Ip.Ready)
                    {
                        // from the sender's clock, through an adaptive delay — states that come in clumps (a laptop on
                        // power-saving Wi-Fi: ~300 ms bursts) no longer make the body stop and lurch (tools/walkmotion.py)
                        rp.Ip.Evaluate(Time.realtimeSinceStartupAsDouble, Time.unscaledDeltaTime, out var gp, out var gr);
                        var target = mainscript.UnityPosFromGlobal(gp);
                        t.position = target; t.rotation = gr;
                    }
                    else
                    {
                        var target = mainscript.UnityPosFromGlobal(rp.Target);
                        // a floating-origin shift moves the target by kilometres in Unity space: snap instead of sliding there
                        t.position = (t.position - target).sqrMagnitude > 100f * 100f ? target : Vector3.Lerp(t.position, target, k);
                        t.rotation = Quaternion.Slerp(t.rotation, Quaternion.Euler(0f, rp.Yaw, 0f), k);
                    }
                }
                // Seated in a car this machine doesn't have loaded — the game removes every item beyond 300 m of the
                // player (itemPlaceRemoveScript.itemRemoveDist; single player shows no car out there either): the body
                // alone went on gliding through the air, sitting, at the car's speed (tools/joindrive.py: a friend
                // driving away). Far away it goes with its car; near, a missing car would be a bug: left visible.
                bool farGone = rp.SeatNet != 0 && seat == null && FarCarGone(rp);
                if (farGone != rp.FarHidden) { rp.FarHidden = farGone; rp.Go.SetActive(!farGone); FarHiddenChanges++; }
                if (rp.FarHidden) continue;
                if (rp.Mp != null) { try { PaceTick(rp); } catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("RemotePlayers.PaceTick", quietError); } }
                if (rp.Mp != null) { try { rp.Mp.Upd(); Voice.Lips(rp.Id, rp.Mp); } catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("RemotePlayers.UpdateAndLips", quietError); } }
                if (seat == null && Time.unscaledDeltaTime > 0f)
                {
                    var g = mainscript.GlobalFromUnityPos(t.position);
                    if (rp.HasShown) { double dx = g.x - rp.LastShown.x, dz = g.z - rp.LastShown.z; rp.Speeds[rp.SpeedN++ % rp.Speeds.Length] = (float)Math.Sqrt(dx * dx + dz * dz) / Time.unscaledDeltaTime; }
                    rp.LastShown = g; rp.HasShown = true;
                }
            }
        }

        /// The body's horizontal speed as shown here over the last 240 frames: mean, 10th and 90th percentile (m/s).
        private static string Motion(Rp rp)
        {
            int n = Math.Min(rp.SpeedN, rp.Speeds.Length);
            if (n < 10) return "null";
            var a = new float[n]; Array.Copy(rp.Speeds, a, n); Array.Sort(a);
            float mean = 0f; foreach (var v in a) mean += v; mean /= n;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"mean\":" + mean.ToString("F2", ic) + ",\"p10\":" + a[n / 10].ToString("F2", ic) + ",\"p50\":" + a[n / 2].ToString("F2", ic) + ",\"p90\":" + a[n * 9 / 10].ToString("F2", ic) + ",\"n\":" + n + "}";
        }

        public static long FootShownFrames;
        public static long FarHiddenChanges;
        private static bool FarCarGone(Rp rp)
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            var ip = itemPlaceRemoveScript.s;
            if (pl == null || ip == null) return false;
            return (mainscript.UnityPosFromGlobal(rp.Target) - pl.transform.position).magnitude > ip.itemSpawnDist;
        }

        /// Everyone shown here: id, name, Steam id (the session's player list).
        public static IEnumerable<(int id, string name, ulong steamId)> Each()
        {
            foreach (var rp in All.Values) yield return (rp.Id, rp.Name, rp.SteamId);
        }

        /// Where a player's voice comes from: the body's head (null while there is no body).
        internal static Transform Head(int id)
        {
            if (!All.TryGetValue(id, out var rp) || rp.Go == null) return null;
            return rp.Mp != null && rp.Mp.Th != null ? rp.Mp.Th : rp.Go.transform;
        }

        internal static string NameOf(int id) => All.TryGetValue(id, out var rp) ? rp.Name : null;

        /// Test (mp worn): player `id`'s body here, while shown.
        internal static Transform BodyOf(int id) => All.TryGetValue(id, out var rp) && rp.Go != null && rp.Go.activeInHierarchy ? rp.Go.transform : null;

        /// Where a worn item sits on player `id`'s body here (Entities.Worn): the head target their poses drive, as the
        /// wearer's own game measures it. Null while no body is shown for them.
        internal static Transform WearAnchor(int id)
        {
            if (!All.TryGetValue(id, out var rp) || rp.Go == null || !rp.Has || rp.FarHidden || !rp.Go.activeInHierarchy || rp.Mp == null) return null;
            return rp.Mp.anim != null && rp.Mp.anim.HHTarget != null ? rp.Mp.anim.HHTarget : rp.Mp.THead;
        }
        internal static ulong SteamIdOf(int id) => All.TryGetValue(id, out var rp) ? rp.SteamId : 0;
        /// The car (net id) a remote player sits in here, 0 = none.
        internal static uint SeatNetOf(int id) => All.TryGetValue(id, out var rp) ? rp.SeatNet : 0;
        internal static int SeatIdxOf(int id) => All.TryGetValue(id, out var rp) ? rp.SeatIdx : -1;

        /// Every remote player's body as a feet→head segment (THead follows their pose: crouching, prone, seated).
        /// Other players standing or walking (not seated in a car — the car is what an autopilot sees then).
        internal static List<Vector3> OnFootPositions()
        {
            var list = new List<Vector3>();
            foreach (var kv in All)
            {
                var rp = kv.Value;
                if (!rp.Has || rp.Go == null || !rp.Go.activeInHierarchy || rp.SeatNet != 0) continue;
                list.Add(rp.Go.transform.position);
            }
            return list;
        }

        /// Where a ray meets player `id`'s body: its hit boxes (the prefab's colliders — kept disabled so they can't push
        /// cars) are switched on for this one test and off again, with no physics step between, so nothing is pushed.
        /// The body part hit (its index in the prefab's colliders: the same on every machine), the point and normal.
        internal static bool BodyHit(int id, Ray ray, float maxDist, out int part, out RaycastHit hit)
        {
            part = -1; hit = default;
            if (!All.TryGetValue(id, out var rp) || rp.Cols == null || rp.Go == null || !rp.Go.activeInHierarchy) return false;
            float best = maxDist;
            for (int i = 0; i < rp.Cols.Length; i++)
            {
                var c = rp.Cols[i];
                if (c == null || c is CharacterController) continue;
                c.enabled = true;
                if (c.Raycast(ray, out var h, best)) { best = h.distance; hit = h; part = i; }
                c.enabled = false;
            }
            return part >= 0;
        }

        /// Test (`mp headh`): head height — the animation's head target above the body's origin — of the local player
        /// and of each remote body as shown here (crouching, lying down: the other machine must show the same).
        internal static string HeadHeights()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            string me = pl != null && pl.anim != null && pl.anim.HHTarget != null
                ? (pl.anim.HHTarget.position.y - (pl.anim.T != null ? pl.anim.T : pl.anim.transform).position.y).ToString("F3", ci) : "null";
            var sb = new System.Text.StringBuilder("{\"me\":" + me + ",\"duck\":" + (pl != null ? pl.duckValue.ToString("F2", ci) : "null") + ",\"remote\":{");
            int n = 0;
            foreach (var kv in All)
            {
                var a = kv.Value.Mp != null ? kv.Value.Mp.anim : null;
                if (a == null || a.HHTarget == null) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append("\"" + kv.Key + "\":" + (a.HHTarget.position.y - (a.T != null ? a.T : a.transform).position.y).ToString("F3", ci));
            }
            return sb.Append("}}").ToString();
        }

        /// Test (`mp stimuli`): what the game's animals sense of each player (stimulscript on a collider: sensoryscript.Scan
        /// overlaps them) — the local player's and each remote body's.
        internal static string Stimuli()
        {
            var sb = new System.Text.StringBuilder("{");
            void Dump(string key, GameObject root)
            {
                sb.Append("\"" + key + "\":[");
                int n = 0;
                if (root != null)
                    foreach (var st in root.GetComponentsInChildren<stimulscript>(true))
                    {
                        var c = st.GetComponent<Collider>();
                        if (n++ > 0) sb.Append(',');
                        string ts = "";
                        if (st.stimuls != null) foreach (var x in st.stimuls) ts += x.tipus + ":" + x.value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ";
                        string path = ""; for (var t = st.transform; t != null && t != root.transform; t = t.parent) path = t.name + "/" + path;
                        var sc = c as SphereCollider;
                        sb.Append(Json.Str(path + " r " + (sc != null ? sc.radius.ToString("F2") : "-") + " at " + root.transform.InverseTransformPoint(st.transform.position).ToString("F2") + " layer " + st.gameObject.layer + " active " + st.gameObject.activeInHierarchy + " col " + (c == null ? "none" : c.GetType().Name + (c.enabled ? " on" : " off") + (c.isTrigger ? " trig" : "")) +
                                           " vis " + st.visible + " snd " + st.sound + " [" + ts.Trim() + "]"));
                    }
                sb.Append("]");
            }
            Dump("me", mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.gameObject : null);
            string hits = ""; for (int l = 0; l < 32; l++) if (!Physics.GetIgnoreLayerCollision(25, l)) hits += l + " ";
            sb.Append(",\"layer25CollidesWith\":" + Json.Str(hits.Trim()) + ",\"layerNames\":" + Json.Str(string.Join(",", System.Linq.Enumerable.Select(hits.Trim().Split(' '), x => x + "=" + LayerMask.LayerToName(int.Parse(x))))));
            foreach (var kv in All) { sb.Append(','); Dump("p" + kv.Key, kv.Value.Go); }
            return sb.Append("}").ToString();
        }

        /// Test (`mp lookplayer <id>`): the camera turns to a remote player's head.
        internal static string LookAtPlayer(int id)
        {
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (p == null || !All.TryGetValue(id, out var rp) || rp.Go == null) return "{\"error\":\"no player\"}";
            var at = rp.Mp != null && rp.Mp.anim != null && rp.Mp.anim.HHTarget != null ? rp.Mp.anim.HHTarget.position - Vector3.up * 0.5f : rp.Go.transform.position;
            var d = at - p.mainCam.transform.position;
            var flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-4f) p.BodyRot.rotation = Quaternion.LookRotation(flat);
            p.FyRot = -Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg;
            if (!mainscript.IsVR()) p.Th.localEulerAngles = new Vector3(p.FyRot, 0f, 0f);
            return "{\"dist\":" + d.magnitude.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "}";
        }

        /// Body part `part` of player `id` (see BodyHit), or null.
        internal static Transform BodyPart(int id, int part) =>
            All.TryGetValue(id, out var rp) && rp.Cols != null && part >= 0 && part < rp.Cols.Length && rp.Cols[part] != null ? rp.Cols[part].transform : null;

        /// Remote players as targets for the game's creatures (Entities.Ai): body, head transform (what a creature's
        /// target follows), the body capsule and the Steam id.
        /// Every remote player's last known place (global).
        internal static IEnumerable<Vector3d> GlobalPositions()
        {
            foreach (var kv in All) if (kv.Value.Has) yield return kv.Value.Target;
        }

        /// A remote player's body as the game builds it (mpplayerscript.UpdCollider, its CBody): from the prone-head point
        /// (TProneHeadPos — about 0.2 m over the ground when standing) up to the head's height above it. It was taken from
        /// the model's root — the player's pivot, 0.89 m up — to the head: only the top ~0.45 m of a standing player
        /// existed for creatures' eyes (one machine's creatures never saw another player: remoteSeen 0 all handoff run,
        /// their eye rays passed over it), bullets and melee (legs and hips could not be hit). Pose readout: mp rpose.
        public static bool OldBody;   // test A/B (rposetest): the root-to-head segment of before v0.65.12
        private static bool BodySegment(Rp rp, out Vector3 bottom, out Vector3 top)
        {
            bottom = top = default;
            if (rp.Go == null) return false;
            var root = rp.Go.transform.position;
            var head = rp.Mp != null && rp.Mp.THead != null ? rp.Mp.THead.position : root + Vector3.up * 0.65f;
            if (OldBody) { bottom = root + (head - root).normalized * 0.2f; top = head; return true; }   // A/B: before v0.65.12
            bottom = rp.Mp != null && rp.Mp.TProneHeadPos != null ? rp.Mp.TProneHeadPos.position : root - Vector3.up * 0.69f;
            top = new Vector3(bottom.x, head.y, bottom.z);
            if (top.y - bottom.y < 0.3f) top = bottom + Vector3.up * 0.3f;   // prone: a low body, never a point
            return true;
        }

        internal static IEnumerable<(int id, Transform body, Transform head, Vector3 feet, Vector3 top, ulong steam)> AiTargets()
        {
            foreach (var kv in All)
            {
                var rp = kv.Value;
                if (!rp.Has || rp.Go == null || !rp.Go.activeInHierarchy || rp.Mp == null || rp.Mp.THead == null) continue;
                BodySegment(rp, out var feet, out var top);
                yield return (kv.Key, rp.Go.transform, rp.Mp.THead, feet, top, rp.SteamId);
            }
        }

        /// Test readout (bridge `mp rpose`): how each remote player's model stands here — its root (taken as the feet), the
        /// head bone (THead), the prone head point, the head's height over the root and its sideways offset.
        internal static string PoseJson()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture; var rows = new List<string>();
            foreach (var kv in All)
            {
                var rp = kv.Value;
                if (rp.Go == null) continue;
                var root = rp.Go.transform.position;
                var head = rp.Mp != null && rp.Mp.THead != null ? rp.Mp.THead.position : root;
                var prone = rp.Mp != null && rp.Mp.TProneHeadPos != null ? rp.Mp.TProneHeadPos.position : root;
                var flat = head - root; flat.y = 0f;
                RaycastHit gh; float ground = Physics.Raycast(root + Vector3.up * 2f, Vector3.down, out gh, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? gh.point.y : float.NaN;
                rows.Add("{\"id\":" + kv.Key + ",\"has\":" + (rp.Has ? "true" : "false") + ",\"active\":" + (rp.Go.activeInHierarchy ? "true" : "false") + ",\"seat\":" + rp.SeatNet +
                         ",\"rootY\":" + root.y.ToString("F2", ci) + ",\"groundY\":" + ground.ToString("F2", ci) + ",\"headUp\":" + (head.y - root.y).ToString("F2", ci) +
                         ",\"headSide\":" + flat.magnitude.ToString("F2", ci) + ",\"proneUp\":" + (prone.y - root.y).ToString("F2", ci) + ",\"headBone\":" + Json.Str(rp.Mp != null && rp.Mp.THead != null ? rp.Mp.THead.name : "") + "}");
            }
            return "{\"remotes\":[" + string.Join(",", rows) + "]}";
        }

        internal static IEnumerable<(int id, Vector3 feet, Vector3 head)> BodyCapsules()
        {
            foreach (var kv in All)
            {
                var rp = kv.Value;
                if (!rp.Has || rp.Go == null || !rp.Go.activeInHierarchy) continue;
                BodySegment(rp, out var feet, out var head);
                yield return (kv.Key, feet, head);
            }
        }

        /// Is one of OUR remote players bound to this seat? (vanilla's inUseMulti is stale in our session —
        /// the seat-reservation messages of the old MP never flow; decide occupancy from our own bindings.)
        internal static bool AnyRemoteInSeat(seatscript st)
        {
            foreach (var rp in All.Values)
            {
                if (rp.SeatedOn == null || st == null) continue;
                if (rp.SeatedOn == st.transform || (st.sitPos != null && rp.SeatedOn == st.sitPos)) return true;
            }
            return false;
        }

        /// Remote players with the global position this machine shows them at (bridge `mp players`).
        public static string List()
        {
            var rows = new List<string>();
            foreach (var kv in All)
            {
                var rp = kv.Value;
                var shown = rp.Go != null ? mainscript.GlobalFromUnityPos(rp.Go.transform.position) : new Vector3d(0, 0, 0);
                // seated: the body's distance to the root of the car it's seated in here, the same frame (twocars SEAT;
                // two bridge calls apart, a car at 80 km/h moved metres between them)
                float seatCar = -1f;
                if (rp.Go != null && rp.SeatNet != 0 && rp.CachedCarRoot != null) seatCar = (rp.Go.transform.position - rp.CachedCarRoot.position).magnitude;
                rows.Add("{\"id\":" + kv.Key + ",\"name\":" + Json.Str(rp.Name) + ",\"has\":" + (rp.Has ? "true" : "false") +
                         ",\"seated\":" + (rp.SeatedOn != null ? "true" : "false") + ",\"seatNet\":" + rp.SeatNet + ",\"seatIdx\":" + rp.SeatIdx +
                         ",\"hidden\":" + (rp.FarHidden ? "true" : "false") + ",\"visible\":" + (rp.Go != null && rp.Go.activeInHierarchy ? "true" : "false") +
                         ",\"motion\":" + Motion(rp) + ",\"poseGapMs\":" + PoseGapStats(rp) + ",\"poseQ\":" + rp.PoseQ.Count +
                         ",\"seatCarDist\":" + seatCar.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                         ",\"target\":[" + rp.Target.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + rp.Target.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + rp.Target.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "]" +
                         ",\"shown\":[" + shown.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + shown.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + shown.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "]}");
            }
            var me = Mp.LocalGlobal();
            return "{\"me\":[" + me.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + me.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + me.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "],\"players\":[" + string.Join(",", rows) + "]}";
        }

        public static long SeatFlickerTraces;
        private static int _traceTick;
        public static bool RemoteTrace
        {
            get => _remoteTrace;
            set { _remoteTrace = value; Mp.RemoteTrace = value; }
        }
        private static bool _remoteTrace;   // togglable: `set TLDRevamp.Net.Mp.RemoteTrace True` — wait, this is RemotePlayers'


        public static void Clear()
        {
            if (All.Count > 0) Plugin.Log.LogInfo("RemoteTrace: RemotePlayers.Clear() wiping " + All.Count + " entries\n" + System.Environment.StackTrace);
            foreach (var rp in All.Values) if (rp.Go != null) UnityEngine.Object.Destroy(rp.Go);
            All.Clear();
            Bodies.Clear();
            Looks.Clear();
            Gone.Clear();
        }
    }
}
