using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx.Bootstrap;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;
using UnityEngine.Networking;

namespace TLDRevamp.Net
{
    /// Mod sync M3 (docs/plans/MOD-SYNC-PLAN.md, "The joiner's prompt" and "Install flow"): the joiner's one question on
    /// the main menu's question card, the download of every missing file from its stated source into the store (each
    /// redirect checked, every file checked against the host's hash), the server's set built and pended for the next
    /// start, the rejoin marker, and at that next start the rejoin. The join hands the host's list to Show (M3 part 2,
    /// with the wire); until then only the dev bridge's `mods sync test` does.
    internal static class ModSyncPrompt
    {
        internal static string Status = "idle";
        internal static ModSync.Plan Current;
        internal static string HostName;
        static ModSync.HostList _host;
        static ulong _steam; static string _address;
        static bool _showWhenReady, _busy, _cancel, _rejoinChecked;
        static string _question; static (string Label, Color Colour, Action Act)[] _choices;
        static MonoBehaviour _runner;
        static readonly Color Green = new Color32(0x4F, 0xB8, 0x1E, 0xFF), Grey = new Color32(0x82, 0x82, 0x82, 0xFF), Orange = new Color32(0xFF, 0x64, 0x00, 0xFF);

        static string Bep => BepInEx.Paths.BepInExRootPath;

        /// Tests only (the dev bridge's `mods sync test ... third`): no catalog mod counts as Official, so RevaMP's own
        /// catalog can stand in for a third-party mirror list.
        internal static bool TestCatalogUntrusted;

        /// May the current catalog make a mod Official (ModSync.CatalogOfficial: read over HTTPS from the built-in address)?
        internal static bool CatalogTrusted => !TestCatalogUntrusted && ModCatalog.Current != null && !ModCatalog.CatalogUnavailable &&
            ModSync.CatalogOfficial(ModCatalog.Trust, ModCatalog.Url != null && ModCatalog.CatalogAddress(ModCatalog.Url.Value) == ModCatalog.DefaultUrl);

        /// The host's list arrived with a refusal: ask on the main menu (after the live catalog is read).
        static string _ticket;   // joined by code: what lets the rejoin in again (JoinCode)

        internal static void Show(ModSync.HostList host, string hostName, ulong steamId, string address, string ticket = null)
        {
            if (_busy) return;
            _ticket = ticket;
            _host = host; HostName = string.IsNullOrEmpty(hostName) ? "the host" : hostName; _steam = steamId; _address = address;
            // a host may use a release just added to the live catalog. In the background: a fetch for the Mods screen is
            // cancelled while that screen is closed, as it is here, and a game that had no catalog yet labelled every mod
            // "Not available" (2026-12-19, two Steam accounts; the bench's own runs had always fetched one first)
            if (!ModCatalog.Busy) ModCatalog.Refresh(true);
            _showWhenReady = true; _refetched = false; Status = "reading the mod list";
            // refused in the player's own world: that world's menu is not where to ask (it goes with the world)
            _worldMenu = DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu ? menuhandler.s : null;
        }

        /// The main menu's line in a start that runs a server's set (ModSyncRunner draws it), else null.
        internal static string MenuLine;
        static bool _refetched;
        static menuhandler _worldMenu;
        static bool _lineChecked;

        /// Every main-menu frame (ModSyncMenu).
        internal static void MainMenu()
        {
            if (!_lineChecked)
            {
                _lineChecked = true;
                Runner();   // also reads a host's mod mirror while it hosts (ModSyncHost.Tick)
                string set = ModSets.Active(Bep);
                if (set != ModSets.Mine)
                {
                    MenuLine = "Playing with " + (ModSets.HostOf(Bep, set) ?? "a friend") + "'s mods for this start. Your own mods are back at the next start.";
                    Runner();
                }
            }
            // the rejoin waits for Steam (under Proton it can still be logging on seconds after the menu is in): a join
            // tried before that throws, and the set lasts this one start only (2026-12-18: a friend's rejoin failed
            // unseen, he restarted to get back in and was on his own mods again)
            if (!_rejoinChecked && Time.timeSinceLevelLoad > 3f && (ReadyToJoin() || Time.timeSinceLevelLoad > RejoinWaitSeconds)) { _rejoinChecked = true; Rejoin(); }
            bool worldMenu = _worldMenu != null && ReferenceEquals(menuhandler.s, _worldMenu);   // the menu scene isn't in yet
            if (_question != null && !worldMenu)
            {
                // the card's text may shrink further for mod sync's lists; any other question gets the usual floor back
                var asked = _choices;
                var fit = new (string, Color, Action)[asked.Length];
                for (int i = 0; i < asked.Length; i++) { var act = asked[i].Act; fit[i] = (asked[i].Label, asked[i].Colour, () => { ModsScreen.FitLong(false); act?.Invoke(); }); }
                if (ModsScreen.AskOverMenu(_question, fit)) { _question = null; ModsScreen.FitLong(true); }
            }
            if (_showWhenReady)
                switch (ModSync.MenuStep(ModCatalog.Busy, ModCatalog.Current != null, _refetched, worldMenu))
                {
                    case ModSync.Step.Refetch: _refetched = true; ModCatalog.Refresh(true); break;   // a failed start: Ask next frame
                    case ModSync.Step.Ask: _showWhenReady = false; Ask(); break;
                }
        }

        /// The next question; the Mods screen's own status line under the card is cleared (it would still say what the
        /// screen did last, e.g. "Download cancelled.", under mod sync's question).
        static void Say(string question, params (string, Color, Action)[] choices) { _question = question; _choices = choices; ModCatalog.Message = ""; }

        // ------------------------------------------------------------------ the question

        static List<ModSync.Words.HandFile> _hand = new List<ModSync.Words.HandFile>();

        static void Ask()
        {
            // files already here count as had: in the store, or anywhere in the player's own plugins and TLD Loader mods
            // (a file the host sent by hand, put where the refusal said, even before a restart loads it)
            var have = ModSets.StoredHashes(Bep);
            have.UnionWith(DiskFiles().Keys);
            var p = Current = ModSync.PlanFor(_host, LocalMods(), have, ModCatalog.Current, CatalogTrusted);
            if (p.Rows.Count == 0) { Status = "nothing to download"; Finish(p); return; }   // e.g. only extra mods differed: the host's set from what is here
            _hand = ModSync.Words.HandFiles(p.Rows);
            var third = p.Rows.FindAll(r => r.Mod.Label == ModSync.Label.ThirdParty);
            var fetch = p.Rows.FindAll(r => r.Mod.Label != ModSync.Label.Unavailable);
            // the header and intro follow the join errors' catalog (MP-MODS); the rows keep mod sync's own words
            var header = JoinErrors.ModsHeader(HostName, p.Rows.Count);
            var lines = new List<string> { header.Title, header.What, "" };
            const int shown = 8;   // a long list: the first 8 rows, then how many more (the card has room for so much)
            for (int i = 0; i < p.Rows.Count && i < shown; i++) { var r = p.Rows[i]; lines.Add(ModSync.Words.Row(r) + "   " + ModSync.Words.Size(r.Bytes) + "   " + ModSync.Words.LabelText(r.Mod)); }
            if (p.Rows.Count > shown) lines.Add("and " + (p.Rows.Count - shown) + " more");
            lines.Add("");
            if (!CatalogTrusted) lines.Add(ModSync.Words.CatalogUnread);   // offline: "Not available" isn't the host's doing
            if (_hand.Count > 0) lines.Add(ModSync.Words.Unavailable(_hand, HostName));
            long bytes = 0; foreach (var r in fetch) bytes += r.Bytes;
            if (bytes > ModSync.MaxJoinBytes) { lines.Add(ModSync.Words.TooBig(bytes)); Status = "too big"; Say(string.Join("\n", lines), ("OK", Grey, null)); return; }
            var copy = ("Copy list", Grey, (Action)(() => GUIUtility.systemCopyBuffer = ModSync.Words.CopyList(_hand)));
            if (fetch.Count == 0)
            {
                Status = "blocked";
                if (_hand.Count > 0) Say(string.Join("\n", lines), copy, ("OK", Grey, null));
                else Say(string.Join("\n", lines), ("OK", Grey, null));
                return;
            }
            lines.Add(ModSync.Words.Legend(HostName, third.Count > 0));
            if (third.Count > 0) lines.Add(ModSync.Words.Warning(HostName));
            lines.Add(ModSync.Words.Set(HostName));
            lines.Add(ModSync.Words.Size(bytes) + " to download.");
            bool complete = _hand.Count == 0;
            Status = complete ? "asked" : "asked, files by hand too";
            if (complete) Say(string.Join("\n", lines), ("Download & quit", Green, Download), ("Cancel", Grey, () => Status = "cancelled"));
            else if (_hand.Count > 0) Say(string.Join("\n", lines), ("Download", Green, Download), copy, ("Cancel", Grey, () => Status = "cancelled"));
            else Say(string.Join("\n", lines), ("Download", Green, Download), ("Cancel", Grey, () => Status = "cancelled"));
        }

        /// The player's own mod files by hash (plugins/ but RevaMP's folder, and TLDLoaderMods): what a server's set can
        /// take from here instead of downloading it.
        internal static Dictionary<string, string> DiskFiles()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in new[] { BepInEx.Paths.PluginPath, Path.Combine(Bep, "TLDLoaderMods") })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    try
                    {
                        string rel = f.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, '/');
                        if (rel.StartsWith("TLDRevamp" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        if (Array.IndexOf(ModCatalog.FileTypes, Path.GetExtension(f).ToLowerInvariant()) < 0 || new FileInfo(f).Length > ModSync.MaxModBytes) continue;
                        map[HashOf(f)] = f;
                    }
                    catch (Exception e) { Plugin.Log.LogWarning("mod sync: " + Path.GetFileName(f) + ": " + e.Message); }
            }
            return map;
        }

        // ------------------------------------------------------------------ the download

        static void Download()
        {
            if (_busy || Current == null) return;
            _busy = true; _cancel = false; Status = "downloading";
            Runner().StartCoroutine(Fetch(Current));
        }

        static IEnumerator Fetch(ModSync.Plan p)
        {
            string failure = null;
            Say("Downloading " + p.Rows.FindAll(r => r.Mod.Label != ModSync.Label.Unavailable).Count + " mod(s)...", ("Cancel", Grey, () => _cancel = true));
            yield return null; yield return null;   // the card shows (MainMenu asks it on the next frame)
            var stored = ModSets.StoredHashes(Bep);
            int i = 0;
            var rows = p.Rows.FindAll(r => r.Mod.Label != ModSync.Label.Unavailable);
            var lists = new Dictionary<string, ModCatalog.Catalog>(StringComparer.Ordinal);   // each mirror's list, read once
            foreach (var r in rows)
            {
                i++;
                var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in r.Mod.Mod.Files) if (!stored.Contains(f.Sha256)) wanted.Add(f.Sha256);
                if (wanted.Count == 0) continue;
                ModsScreen.Retext("Downloading " + r.Mod.Name + " (" + i + " of " + rows.Count + ")...");
                byte[] data = null; string err = null;
                ModCatalog.Release release = r.Mod.Release;   // Official: the joiner's own catalog says where
                Func<string, string> first = u => ModCatalog.ReleaseUrl(u) ? null : "not a release address";
                if (r.Mod.Label == ModSync.Label.ThirdParty)
                {
                    // the host's mirror: its list first (once per mirror), then the release in it holding the host's files
                    string src = r.Mod.Mod.Source;
                    if (!lists.TryGetValue(src, out var list))
                    {
                        byte[] lb = null; string le = null;
                        yield return Get(src, ModCatalog.MaxCatalogBytes, ModSync.MirrorUrlProblem, (b, e) => { lb = b; le = e; });
                        try { list = lb == null ? null : ModSync.ParseMirror(lb); } catch (Exception e) { le = e.Message; list = null; }
                        if (list == null) { failure = r.Mod.Domain + " could not be read (" + le + "). Try again later or ask " + HostName + "."; break; }
                        lists[src] = list;
                    }
                    release = ModSync.MirrorRelease(list, r.Mod.Mod);
                    if (release == null) { failure = r.Mod.Domain + "'s list doesn't have " + r.Mod.Name + " " + r.Mod.Mod.Version + ". Ask " + HostName + " to update their mod mirror."; break; }
                    first = ModSync.MirrorUrlProblem;
                }
                yield return Get(release.Url, (int)Math.Min(release.Size, ModSync.MaxModBytes), first, (b, e) => { data = b; err = e; });
                if (_cancel) break;
                if (data == null) { failure = r.Mod.Name + " couldn't be downloaded (" + err + "). Nothing was installed."; break; }
                try
                {
                    // each file must match the host's hash AND the list's (the catalog's, or the mirror's): checked again here
                    var catalogHashes = ModSync.HashesOf(release);
                    foreach (var h in wanted) if (!catalogHashes.Contains(h)) throw new InvalidDataException("the host's file " + h + " is not in the list's release");
                    if (data.LongLength != release.Size) throw new InvalidDataException("size " + data.LongLength + ", the list says " + release.Size);
                    var got = ModSync.FromDownload(data, wanted, ModSync.MaxModBytes);
                    foreach (var h in wanted) if (!got.ContainsKey(h)) throw new InvalidDataException("no file with hash " + h);
                    foreach (var kv in got) ModSets.Put(Bep, kv.Key, kv.Value);
                }
                catch (Exception e)
                {
                    failure = r.Mod.Name + " didn't match what " + HostName + " runs, so nothing was installed.";
                    Plugin.Log.LogWarning("[anomaly] mod sync: " + r.Mod.Name + " " + r.Mod.Mod.Version + " refused: " + e.Message);
                    break;
                }
            }
            _busy = false;
            ModsScreen.AnswerChoice(-1);   // the progress card goes (no button pressed)
            if (_cancel) { Status = "cancelled"; yield break; }
            if (failure != null) { Status = "failed: " + failure; Say(failure, ("OK", Grey, null)); yield break; }
            if (_hand.Count > 0)
            {
                // the rest can't be downloaded: what came is kept (the next join takes it from the store)
                Status = "downloaded, files by hand still missing";
                Say("Downloaded what could be downloaded. Now get the other files from " + HostName + ":\n" + ModSync.Words.Unavailable(_hand, HostName),
                    ("Copy list", Grey, () => GUIUtility.systemCopyBuffer = ModSync.Words.CopyList(_hand)), ("OK", Grey, null));
                yield break;
            }
            Finish(p);
        }

        /// Every file of the host's is here: the player's own copies go to the store too, then the set is built,
        /// pended for the next start, and the rejoin marker written.
        static void Finish(ModSync.Plan p)
        {
            try
            {
                var stored = ModSets.StoredHashes(Bep);
                var disk = DiskFiles();
                foreach (var m in _host.Mods)
                    foreach (var f in m.Files)
                        if (!stored.Contains(f.Sha256) && disk.TryGetValue(f.Sha256, out var file)) ModSets.Put(Bep, f.Sha256, File.ReadAllBytes(file));
                string trimmed = ModSets.Trim(Bep);
                string set = ModSets.Build(Bep, _host, HostName);
                ModSets.Pend(Bep, set);
                if (_steam != 0 || !string.IsNullOrEmpty(_address)) ModSets.WriteRejoin(Bep, set, _steam, _steam != 0 ? null : _address, DateTime.UtcNow, _ticket);
                Status = "ready " + set;
                Plugin.Log.LogInfo("mod sync: " + _host.Mods.Count + " mods ready in set " + set + (trimmed != null ? "; " + trimmed : ""));
                Say("Ready. Quit the game and start it again: you'll join " + HostName + " with their mods." + (trimmed != null ? "\n" + trimmed : ""),
                    ("Quit now", Orange, Application.Quit), ("Not now", Grey, NotNow));
            }
            catch (Exception e)
            {
                Status = "failed: " + e.Message;
                Plugin.Log.LogWarning("mod sync: the set wasn't built: " + e);
                Say("The mods couldn't be set up (" + e.Message + "). Nothing was installed.", ("OK", Grey, null));
            }
        }

        /// The player opened the Mods screen: in a start that runs a server's set, or with one pending for the next
        /// start, the card says so and offers the way back (BepInEx loads plugins once per start: "back" is the next start).
        internal static void ModsScreenOpened()
        {
            try
            {
                if (ModsScreen.Question != null || _busy) return;
                string active = ModSets.Active(Bep);
                if (active != ModSets.Mine)
                {
                    ModsScreen.AskChoice(ModSync.Words.SetActive(ModSets.HostOf(Bep, active) ?? "a friend"), ("Quit now", Orange, Application.Quit), ("OK", Grey, null));
                    return;
                }
                string f = Path.Combine(ModSets.Dir(Bep), "pending.txt");
                string pending = File.Exists(f) ? File.ReadAllText(f).Trim() : null;
                if (pending != null && pending != ModSets.Mine && ModSets.ValidName(pending))
                    ModsScreen.AskChoice(ModSync.Words.SetPending(ModSets.HostOf(Bep, pending) ?? "a friend"), ("Keep", Grey, null), ("Use my own mods", Orange, NotNow));
            }
            catch (Exception e) { Plugin.Log.LogWarning("mod sync: " + e.Message); }
        }

        /// The downloads stay in the store (a later join is instant); the next start is the player's own mods.
        static void NotNow()
        {
            Status = "not now";
            foreach (var f in new[] { "pending.txt", "rejoin.txt" })
                try { File.Delete(Path.Combine(ModSets.Dir(Bep), f)); } catch (IOException) { }
        }

        /// One download, redirects followed by hand: the first address passes `first` (the catalog's rule: a GitHub
        /// release asset; a mirror's: ModSync.MirrorUrlProblem), every later one ModSync.RedirectProblem, and no hop's name
        /// may resolve to a private address (a host can't aim this game at a router). Plain GET: no cookies, ids or query
        /// of ours.
        internal static IEnumerator Get(string url, int limit, Func<string, string> first, Action<byte[], string> done)
        {
            string why = first(url);
            if (why != null) { done(null, why); yield break; }
            for (int hop = 0; hop < 4; hop++)
            {
                string host = new Uri(url).IdnHost;
                var dns = System.Threading.Tasks.Task.Run(() => System.Net.Dns.GetHostAddresses(host));
                while (!dns.IsCompleted) yield return null;
                if (dns.IsFaulted || dns.Result.Length == 0) { done(null, host + " can't be found"); yield break; }
                foreach (var a in dns.Result) if (ModSync.PrivateAddress(a)) { done(null, host + " points into a private network"); yield break; }
                var dl = new ModCatalog.LimitedDownload(limit);
                using (var req = new UnityWebRequest(url, "GET", dl, null) { timeout = 45, redirectLimit = 0 })
                {
                    yield return req.SendWebRequest();
                    long code = req.responseCode;   // with redirects off, `result` says ConnectionError on a 302: read the code
                    if (code >= 300 && code < 400)
                    {
                        string loc = req.GetResponseHeader("Location");
                        if (loc != null && Uri.TryCreate(new Uri(url), loc, out var abs)) loc = abs.AbsoluteUri;
                        why = ModSync.RedirectProblem(loc);
                        if (why != null) { done(null, "redirect refused: " + why); yield break; }
                        url = loc;
                        continue;
                    }
                    if (dl.Exceeded) { done(null, "larger than it should be"); yield break; }
                    if (code != 200) { done(null, req.error ?? "HTTP " + code); yield break; }
                    done(dl.Bytes, null);
                    yield break;
                }
            }
            done(null, "too many redirects");
        }

        // ------------------------------------------------------------------ the next start: rejoin

        /// How long the rejoin waits for Steam to be logged on before it tries anyway; a join that can't start is then
        /// shown as a join error and on the menu line (the set still runs for this start: joining from Multiplayer works).
        internal const float RejoinWaitSeconds = 60f;

        /// Steam is up and logged on, and the game's own lobby isn't on: a join can start (Mp.JoinCanStart's checks).
        static bool ReadyToJoin()
        {
            try { return SteamTransport.SteamReady && Steamworks.SteamUser.BLoggedOn() && !MpScreen.GameMultiplayerOn; }
            catch { return false; }
        }

        static void Rejoin()
        {
            string host = "the host";
            try
            {
                if (!ModSets.TakeRejoin(Bep, DateTime.UtcNow, out ulong sid, out string addr, out string ticket)) return;
                host = ModSets.HostOf(Bep, ModSets.Active(Bep)) ?? host;
                Plugin.Log.LogInfo("mod sync: rejoining " + host + " with their mods after " + Time.timeSinceLevelLoad.ToString("F0") + " s");   // no ids or addresses in the log
                Status = "rejoining";
                if (sid != 0) { Session.LastJoinSteamId = sid; Session.LastJoinAddress = null; Mp.JoinFriend(sid, ticket ?? ""); }
                else { Session.LastJoinAddress = addr; Session.LastJoinSteamId = 0; Mp.Join(addr, ticket ?? ""); }
            }
            catch (JoinErrorException je)
            {
                // shown like any join that can't start, not only logged: this start still runs the host's mods, so a
                // join from the Multiplayer screen now gets in; a restart would bring the player's own mods back
                Status = "rejoin failed: " + je.Error.Code;
                Plugin.Log.LogWarning("mod sync: rejoin can't start: " + je.Error.Code);
                MenuLine = RejoinFailedLine(host);
                Session.Failed(je.Error);
            }
            catch (Exception e)
            {
                Status = "rejoin failed: " + e.Message;
                Plugin.Log.LogWarning("mod sync: rejoin: " + e);
                MenuLine = RejoinFailedLine(host);
            }
        }

        static string RejoinFailedLine(string host) =>
            "Playing with " + host + "'s mods for this start, but joining them again didn't start. Join them from Multiplayer now: " +
            "restarting the game brings your own mods back.";

        // ------------------------------------------------------------------ what this game has

        static readonly Dictionary<string, (long Length, DateTime Written, string Hash)> Hashes =
            new Dictionary<string, (long, DateTime, string)>(StringComparer.OrdinalIgnoreCase);

        internal static string HashOf(string file)
        {
            var info = new FileInfo(file);
            if (Hashes.TryGetValue(file, out var c) && c.Length == info.Length && c.Written == info.LastWriteTimeUtc) return c.Hash;
            string h = ModCatalog.Sha256(File.ReadAllBytes(file));
            Hashes[file] = (info.Length, info.LastWriteTimeUtc, h);
            return h;
        }

        /// Every mod this game runs now, with its DLL's hash: BepInEx plugins, the multiplayer API's mods, TLD Loader mods.
        internal static List<ModSync.Local> LocalMods()
        {
            var list = new List<ModSync.Local>();
            foreach (var p in Chainloader.PluginInfos.Values)
                try
                {
                    if (p?.Location == null || !File.Exists(p.Location)) continue;
                    var l = new ModSync.Local { Id = p.Metadata.GUID, Version = p.Metadata.Version.ToString(), Kind = ModSync.Kind.BepInEx };
                    l.Hashes.Add(HashOf(p.Location)); list.Add(l);
                }
                catch (Exception e) { Plugin.Log.LogWarning("mod sync: " + p?.Metadata.GUID + ": " + e.Message); }
            foreach (var m in MpApi.Mods)
            {
                var l = new ModSync.Local { Id = m.Id, Version = m.Version, Kind = ModSync.Kind.BepInEx };
                if (!string.IsNullOrEmpty(m.Hash)) l.Hashes.Add(m.Hash);
                list.Add(l);
            }
            foreach (var e in ModHost.JoinList())
            {
                var l = new ModSync.Local { Id = e.Id, Version = e.Version, Kind = ModSync.Kind.Loader };
                if (!string.IsNullOrEmpty(e.Hash)) l.Hashes.Add(e.Hash);
                list.Add(l);
            }
            return list;
        }

        internal static void EnsureRunner() => Runner();

        static MonoBehaviour Runner()
        {
            if (_runner != null) return _runner;
            var go = new GameObject("TLDRevampModSync");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            return _runner = go.AddComponent<ModSyncRunner>();
        }
    }

    /// Saves guard (docs/plans/MOD-SYNC-PLAN.md, "Version mismatches and per-server mod sets"): in a start that runs a
    /// server's set, starting a single-player world asks first, because a friend's mods could change the player's own
    /// save. A join's own world load (Mp.MessageWelcome presses Start too) and a dedicated server are never stopped.
    [HarmonyPatch]
    internal static class ModSyncSavesGuard
    {
        static bool _allowed;
        static readonly Color Grey = new Color32(0x82, 0x82, 0x82, 0xFF), Orange = new Color32(0xFF, 0x64, 0x00, 0xFF);

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.PressedStart)), HarmonyPrefix]
        static bool Start(menuhandler __instance) => Ask(() => __instance.PressedStart());
        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.PressedNewStart)), HarmonyPrefix]
        static bool NewStart(menuhandler __instance) => Ask(() => __instance.PressedNewStart());
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Load)), HarmonyPrefix]
        static bool LoadSave(newSaveScreenScript __instance, string _name) => Ask(() => __instance.Load(_name));

        /// true: go on as the game would.
        static bool Ask(Action again)
        {
            try
            {
                if (_allowed || Mp.Client != null || DedicatedServer.Enabled) return true;
                string bep = BepInEx.Paths.BepInExRootPath, set = ModSets.Active(bep);
                if (set == ModSets.Mine) return true;
                string host = ModSets.HostOf(bep, set) ?? "a friend";
                bool asked = ModsScreen.AskOverMenu("This start runs " + host + "'s mods. Your own saves are safest with your own mods: quit and start the game again first.",
                    ("Quit", Orange, Application.Quit), ("Play anyway", Grey, () => { _allowed = true; again(); }), ("Cancel", Grey, null));
                return !asked;   // no card could show (another screen is up): never block the player on it
            }
            catch (Exception e) { Plugin.Log.LogWarning("mod sync: saves guard: " + e.Message); return true; }
        }
    }

    /// runs ModSyncPrompt's download (a hidden object that lives across scenes: a plugin's own coroutines never run here)
    internal sealed class ModSyncRunner : MonoBehaviour
    {
        static GUIStyle _style;

        void Update() { try { ModSyncHost.Tick(this); } catch (Exception e) { Diagnostics.QuietErrors.Once("ModSyncHost.Tick", e); } }
        static readonly Color Shadow = new Color32(20, 12, 6, 230);

        /// The main menu's line: lower left, white with a soft shadow like RevaMP's other marks, only on the main menu.
        void OnGUI()
        {
            string line = ModSyncPrompt.MenuLine;
            if (line == null || DataFromMenuScript.s == null || !DataFromMenuScript.s.mainmenu || Event.current.type != EventType.Repaint) return;
            float size = Mathf.Max(13f, 20f * Screen.height / 1080f), margin = 12f * Screen.height / 1080f;
            if (_style == null || _style.fontSize != (int)size) _style = new GUIStyle(GUI.skin.label) { fontSize = (int)size, fontStyle = FontStyle.Bold, wordWrap = false };
            var r = new Rect(margin, Screen.height - margin - size * 1.6f, Screen.width - 2 * margin, size * 1.6f);
            Color old = GUI.color;
            _style.normal.textColor = Shadow; GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), line, _style);
            _style.normal.textColor = Color.white; GUI.Label(r, line, _style);
            GUI.color = old;
        }
    }

    [HarmonyPatch(typeof(menuhandler), "Update")]
    internal static class ModSyncMenu
    {
        [HarmonyPostfix]
        static void Postfix(menuhandler __instance)
        {
            if (DedicatedServer.Enabled) return;
            if (__instance == menuhandler.s && DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu && Time.timeSinceLevelLoad > 1f)
                ModSyncPrompt.MainMenu();
        }
    }
}
