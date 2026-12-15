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
        /// When a catalog mod is Official (docs/plans/MOD-SYNC-PLAN.md, "Official RevaMP or Third party"): "https" = the
        /// catalog read from the built-in address over HTTPS (certificate errors fatal: no certificate handler anywhere,
        /// never http, never an address a host names), the trust today's Mods screen already installs with; decided
        /// 2026-12-15 so M3 can download before the catalog is signed.
        /// TODO(mod sync, updater M5 "catalog signing"): "signed" once mods.json.sig exists, i.e. require
        /// ModCatalog.Trust == CatalogTrust.Signed (the updater's maintainer keys) in CatalogTrusted below.
        internal const string CatalogTrust = "https";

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

        internal static bool CatalogTrusted => CatalogTrust == "https" && ModCatalog.Current != null && !ModCatalog.CatalogUnavailable &&
            ModCatalog.Url != null && ModCatalog.CatalogAddress(ModCatalog.Url.Value) == ModCatalog.DefaultUrl;

        /// The host's list arrived with a refusal: ask on the main menu (after the live catalog is read).
        internal static void Show(ModSync.HostList host, string hostName, ulong steamId, string address)
        {
            if (_busy) return;
            _host = host; HostName = string.IsNullOrEmpty(hostName) ? "the host" : hostName; _steam = steamId; _address = address;
            if (!ModCatalog.Busy) ModCatalog.Refresh();   // a host may use a release just added to the live catalog
            _showWhenReady = true; Status = "reading the mod list";
        }

        /// The main menu's line in a start that runs a server's set (ModSyncRunner draws it), else null.
        internal static string MenuLine;
        static bool _lineChecked;

        /// Every main-menu frame (ModSyncMenu).
        internal static void MainMenu()
        {
            if (!_lineChecked)
            {
                _lineChecked = true;
                string set = ModSets.Active(Bep);
                if (set != ModSets.Mine)
                {
                    MenuLine = "Playing with " + (ModSets.HostOf(Bep, set) ?? "a friend") + "'s mods for this start. Your own mods are back at the next start.";
                    Runner();
                }
            }
            if (!_rejoinChecked && Time.timeSinceLevelLoad > 3f) { _rejoinChecked = true; Rejoin(); }
            if (_question != null && ModsScreen.AskOverMenu(_question, _choices)) _question = null;
            if (_showWhenReady && !ModCatalog.Busy) { _showWhenReady = false; Ask(); }
        }

        /// The next question; the Mods screen's own status line under the card is cleared (it would still say what the
        /// screen did last, e.g. "Download cancelled.", under mod sync's question).
        static void Say(string question, params (string, Color, Action)[] choices) { _question = question; _choices = choices; ModCatalog.Message = ""; }

        // ------------------------------------------------------------------ the question

        static void Ask()
        {
            var p = Current = ModSync.PlanFor(_host, LocalMods(), ModSets.StoredHashes(Bep), ModCatalog.Current, CatalogTrusted);
            if (p.Rows.Count == 0)
            {
                Status = "nothing to download";
                Say("You have every mod " + HostName + " plays with. Start the game again with them to join.", ("OK", Grey, null));
                return;
            }
            // the header and intro follow the join errors' catalog (MP-MODS); the rows keep mod sync's own words
            var header = JoinErrors.ModsHeader(HostName, p.Rows.Count);
            var lines = new List<string> { header.Title, header.What, "" };
            var blocked = new List<string>();
            foreach (var r in p.Rows)
            {
                lines.Add(ModSync.Words.Row(r) + "   " + ModSync.Words.Size(r.Bytes) + "   " + ModSync.Words.LabelText(r.Mod));
                if (r.Mod.Label == ModSync.Label.Unavailable) blocked.Add(ModSync.Words.Blocked(r, HostName));
                else if (r.Mod.Label == ModSync.Label.ThirdParty)   // M4 downloads from mirrors; until then such a mod can't come
                    blocked.Add(r.Mod.Name + " " + r.Mod.Mod.Version + " comes from " + r.Mod.Domain + ": downloads from other sites come in a later RevaMP version.");
            }
            lines.Add("");
            if (blocked.Count > 0)
            {
                lines.AddRange(blocked);
                Status = "blocked";
                Say(string.Join("\n", lines), ("Copy list", Grey, () => GUIUtility.systemCopyBuffer = string.Join("\n", lines)), ("Cancel", Grey, null));
                return;
            }
            if (p.TooBig) { lines.Add(ModSync.Words.TooBig(p.Bytes)); Status = "too big"; Say(string.Join("\n", lines), ("OK", Grey, null)); return; }
            lines.Add(ModSync.Words.Legend(HostName));
            if (p.AnyThirdParty) lines.Add(ModSync.Words.Warning(HostName));
            lines.Add(ModSync.Words.Set(HostName));
            lines.Add(ModSync.Words.Size(p.Bytes) + " to download.");
            Status = "asked";
            Say(string.Join("\n", lines), ("Download & quit", Green, Download), ("Cancel", Grey, () => Status = "cancelled"));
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
            Say("Downloading " + p.Rows.Count + (p.Rows.Count == 1 ? " mod" : " mods") + " (" + ModSync.Words.Size(p.Bytes) + ")...", ("Cancel", Grey, () => _cancel = true));
            yield return null; yield return null;   // the card shows (MainMenu asks it on the next frame)
            var stored = ModSets.StoredHashes(Bep);
            int i = 0;
            foreach (var r in p.Rows)
            {
                i++;
                var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in r.Mod.Mod.Files) if (!stored.Contains(f.Sha256)) wanted.Add(f.Sha256);
                if (wanted.Count == 0) continue;
                ModsScreen.Retext("Downloading " + r.Mod.Name + " (" + i + " of " + p.Rows.Count + ")...");
                byte[] data = null; string err = null;
                var release = r.Mod.Release;   // Official: the joiner's own catalog says where (third-party mirrors: M4)
                yield return Get(release.Url, (int)Math.Min(release.Size, ModSync.MaxModBytes), (b, e) => { data = b; err = e; });
                if (_cancel) break;
                if (data == null) { failure = r.Mod.Name + " couldn't be downloaded (" + err + "). Nothing was installed."; break; }
                try
                {
                    // each file must match the host's hash AND the catalog's: the label promised it, checked again here
                    var catalogHashes = ModSync.HashesOf(release);
                    foreach (var h in wanted) if (!catalogHashes.Contains(h)) throw new InvalidDataException("the host's file " + h + " is not in the catalog's release");
                    if (data.LongLength != release.Size) throw new InvalidDataException("size " + data.LongLength + ", the catalog says " + release.Size);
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
            try
            {
                string trimmed = ModSets.Trim(Bep);
                string set = ModSets.Build(Bep, _host, HostName);
                ModSets.Pend(Bep, set);
                if (_steam != 0 || !string.IsNullOrEmpty(_address)) ModSets.WriteRejoin(Bep, set, _steam, _steam != 0 ? null : _address, DateTime.UtcNow);
                Status = "ready " + set;
                Plugin.Log.LogInfo("mod sync: " + p.Rows.Count + " mods ready in set " + set + (trimmed != null ? "; " + trimmed : ""));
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

        /// The downloads stay in the store (a later join is instant); the next start is the player's own mods.
        static void NotNow()
        {
            Status = "not now";
            foreach (var f in new[] { "pending.txt", "rejoin.txt" })
                try { File.Delete(Path.Combine(ModSets.Dir(Bep), f)); } catch (IOException) { }
        }

        /// One download, redirects followed by hand: the first address must be a GitHub release asset (the catalog's
        /// rule), every later one passes ModSync.RedirectProblem. Plain GET: no cookies, ids or query of ours.
        static IEnumerator Get(string url, int limit, Action<byte[], string> done)
        {
            if (!ModCatalog.ReleaseUrl(url)) { done(null, "not a release address"); yield break; }
            for (int hop = 0; hop < 4; hop++)
            {
                var dl = new ModCatalog.LimitedDownload(limit);
                using (var req = new UnityWebRequest(url, "GET", dl, null) { timeout = 45, redirectLimit = 0 })
                {
                    yield return req.SendWebRequest();
                    long code = req.responseCode;   // with redirects off, `result` says ConnectionError on a 302: read the code
                    if (code >= 300 && code < 400)
                    {
                        string loc = req.GetResponseHeader("Location");
                        if (loc != null && Uri.TryCreate(new Uri(url), loc, out var abs)) loc = abs.AbsoluteUri;
                        string why = ModSync.RedirectProblem(loc);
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

        static void Rejoin()
        {
            try
            {
                if (!ModSets.TakeRejoin(Bep, DateTime.UtcNow, out ulong sid, out string addr)) return;
                string host = ModSets.HostOf(Bep, ModSets.Active(Bep)) ?? "the host";
                Plugin.Log.LogInfo("mod sync: rejoining " + host + " with their mods");   // no ids or addresses in the log
                Status = "rejoining";
                if (sid != 0) { Session.LastJoinSteamId = sid; Session.LastJoinAddress = null; Mp.JoinFriend(sid); }
                else { Session.LastJoinAddress = addr; Session.LastJoinSteamId = 0; Mp.Join(addr); }
            }
            catch (Exception e) { Status = "rejoin failed: " + e.Message; Plugin.Log.LogWarning("mod sync: rejoin: " + e.Message); }
        }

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
