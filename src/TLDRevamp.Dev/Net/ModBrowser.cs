using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Bootstrap;
using TLDRevamp.Multiplayer;
using static TLDRevamp.Net.ModBrowser;

namespace TLDRevamp.Net
{
    internal static class ModBrowserTools
    {
        private static string Needed(string arg)
        {
            var list = ModsScreen.RequiredList;
            if (list == null) return "{\"open\":false}";
            if (arg == "needed all") ModsScreen.InstallNeededAll();
            else if (arg == "needed copy") ModsScreen.CopyNeeded();
            else if (arg == "needed close") { ModsScreen.Close(); return "{\"open\":false}"; }
            else if (arg.StartsWith("needed enable ", StringComparison.Ordinal))
                ModsScreen.NeededEnable(list.Mods.FindIndex(m => m.Id == arg.Substring(14)));
            else if (arg.StartsWith("needed install ", StringComparison.Ordinal))
                ModsScreen.NeededAction(list.Mods.FindIndex(m => m.Id == arg.Substring(15)));
            var rows = new List<string>();
            foreach (var need in list.Mods)
            {
                var row = ModsScreen.NeededRow(need);
                rows.Add("{\"id\":" + Json.Str(need.Id) + ",\"text\":" + Json.Str(row.Text) + ",\"action\":" + Json.Str(row.Do.ToString()) + "}");
            }
            foreach (var problem in list.Problems) rows.Add("{\"text\":" + Json.Str(ModsNeeded.Problem(problem).Text) + ",\"action\":\"None\"}");
            return "{\"open\":true,\"host\":" + Json.Str(list.Host) + ",\"busy\":" + (ModCatalog.Busy ? "true" : "false") +
                ",\"message\":" + Json.Str(ModsScreen.NeededStatus()) + ",\"rows\":["+ string.Join(",", rows) + "],\"copy\":" + Json.Str(ModsNeeded.Copy(list, ModCatalog.Current)) + "}";
        }

        /// The game's Save/Load screen and the open Mods screen as a tree: each object's name, rect, image (sprite, colour,
        /// type) and text (font, size, colour), to build the Mods screen in the game's own style.
        private static string UiDump()
        {
            var sb = new StringBuilder();
            void Walk(UnityEngine.Transform t, int depth)
            {
                if (depth > 6) return;
                var rt = t as UnityEngine.RectTransform;
                sb.Append(new string(' ', depth * 2)).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)");
                if (rt != null) sb.Append(" pos ").Append(rt.anchoredPosition.ToString("F0")).Append(" size ").Append(rt.sizeDelta.ToString("F0"))
                    .Append(" anchors ").Append(rt.anchorMin.ToString("F2")).Append(rt.anchorMax.ToString("F2"));
                var img = t.GetComponent<UnityEngine.UI.Image>();
                if (img != null) sb.Append(" | image ").Append(img.sprite ? img.sprite.name + " " + img.sprite.rect.size.ToString("F0") + " border " + img.sprite.border.ToString("F0") : "none")
                    .Append(" colour #").Append(UnityEngine.ColorUtility.ToHtmlStringRGBA(img.color)).Append(" ").Append(img.type)
                    .Append(" on ").Append(img.enabled).Append(" depth ").Append(img.canvasRenderer.absoluteDepth).Append(" mat ").Append(img.materialForRendering ? img.materialForRendering.name + "/" + img.materialForRendering.shader.name : "none").Append(" crcolour ").Append(img.canvasRenderer.GetColor()).Append(" cull ").Append(img.canvasRenderer.cull);
                var raw = t.GetComponent<UnityEngine.UI.RawImage>();
                if (raw != null) sb.Append(" | raw ").Append(raw.texture ? raw.texture.name : "none");
                var tx = t.GetComponent<TMPro.TextMeshProUGUI>();
                if (tx != null) sb.Append(" | text ").Append(tx.font ? tx.font.name : "none").Append(" ").Append(tx.fontSize.ToString("F0"))
                    .Append(" #").Append(UnityEngine.ColorUtility.ToHtmlStringRGBA(tx.color)).Append(" ").Append(tx.fontStyle).Append(" \"")
                    .Append((tx.text ?? "").Replace('\n', ' ').Substring(0, Math.Min(40, (tx.text ?? "").Length))).Append('"');
                if (t.GetComponent<UnityEngine.UI.Button>() != null) sb.Append(" | button");
                sb.AppendLine();
                for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1);
            }
            var mh = menuhandler.s;
            if (mh == null) return "{\"error\":\"no menu\"}";
            if (mh.SaveLoadObject != null) { sb.Append("== canvas ").Append(mh.SaveLoadObject.transform.parent.name).AppendLine(); Walk(mh.SaveLoadObject.transform, 0); }
            if (mh.Menu != null) { sb.AppendLine("== menu"); Walk(mh.Menu.transform, 0); }
            var list = mh.SaveLoadObject != null ? mh.SaveLoadObject.transform.parent.Find("TLDRevampModList") : null;
            if (list != null)
            {
                sb.AppendLine("== mods list (layer " + list.gameObject.layer + ", siblings " + list.parent.childCount + ", at " + list.GetSiblingIndex() + ")");
                for (int i = 0; i < list.parent.childCount; i++) sb.AppendLine("  sibling " + i + " " + list.parent.GetChild(i).name + " layer " + list.parent.GetChild(i).gameObject.layer + " canvas " + (list.parent.GetChild(i).GetComponent<UnityEngine.Canvas>() != null));
                var c = list.GetComponentInParent<UnityEngine.Canvas>();
                sb.AppendLine("  canvas " + (c ? c.name + " mode " + c.renderMode + " camera " + (c.worldCamera ? c.worldCamera.name + " mask " + c.worldCamera.cullingMask : "none") : "none"));
                var cr = list.GetComponent<UnityEngine.CanvasRenderer>();
                sb.AppendLine("  renderer alpha " + (cr ? cr.GetAlpha().ToString("F2") + " cull " + cr.cull : "none"));
                Walk(list, 0);
            }
            return "{\"ui\":" + Json.Str(sb.ToString()) + "}";
        }

        /// Mod sync (tests, single player): `mods sync` reports the prompt; `mods sync test <catalog id> <dll bytes> [hand]
        /// [rejoin]` raises it for a made-up host that runs that catalog mod (with hand, also one installed by hand that has
        /// no download source; with rejoin, a rejoin marker for an address nobody hosts on); `mods sync download` and
        /// `mods sync cancel` press its buttons.
        static string Sync(string arg)
        {
            var parts = arg.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4 && parts[1] == "test")
            {
                var m = ModCatalog.Current?.Mods.Find(x => x.Id == parts[2]);
                if (m == null) return "{\"error\":\"not in the catalog (open the Mods screen once to read it)\"}";
                var v = ModCatalog.Offered(m);
                var host = new ModSync.HostList { Host = "Bridge test host" };
                var mod = new ModSync.Mod { Id = m.Id, Name = m.Name, Version = v.Version, Source = ModSync.FromCatalog, Kind = m.Kind == "loader" ? ModSync.Kind.Loader : ModSync.Kind.BepInEx };
                if (v.Files != null && v.Files.Count > 0) foreach (var f in v.Files) mod.Files.Add(new ModSync.File { Path = ModSync.InstallPath(f.Path), Sha256 = f.Hash, Size = f.Size });
                else mod.Files.Add(new ModSync.File { Path = string.IsNullOrEmpty(v.File) ? m.Id + "/" + m.Id + ".dll" : ModSync.InstallPath(v.File), Sha256 = v.Hash, Size = long.Parse(parts[3]) });
                // third: the mod comes from a "third-party mirror", RevaMP's own catalog address standing in for one (a
                // public https list in the right format), and the catalog counts as untrusted for this test; thirdmissing:
                // the host's file is one that list doesn't have
                bool third = Array.IndexOf(parts, "third") > 3, missing = Array.IndexOf(parts, "thirdmissing") > 3;
                ModSyncPrompt.TestCatalogUntrusted = third || missing;
                if (third || missing) mod.Source = ModCatalog.DefaultUrl;
                if (missing) mod.Files[0].Sha256 = new string('e', 64);
                host.Mods.Add(mod);
                if (Array.IndexOf(parts, "hand") > 3)
                {
                    var hand = new ModSync.Mod { Id = "test.handmod", Name = "Hand Mod", Version = "2.0", Source = ModSync.NoSource };
                    hand.Files.Add(new ModSync.File { Path = "HandMod/HandMod.dll", Sha256 = new string('f', 64), Size = 300 });
                    host.Mods.Add(hand);
                }
                // local <path under plugins>: the host also runs that file, installed by hand; this game has it on disk
                int local = Array.IndexOf(parts, "local");
                if (local > 3 && local + 1 < parts.Length)
                {
                    string file = System.IO.Path.Combine(BepInEx.Paths.PluginPath, parts[local + 1].Replace('/', System.IO.Path.DirectorySeparatorChar));
                    var own = new ModSync.Mod { Id = "test.local", Name = "Local Mod", Version = "1.0", Source = ModSync.NoSource };
                    own.Files.Add(new ModSync.File { Path = parts[local + 1], Sha256 = ModSyncPrompt.HashOf(file), Size = new System.IO.FileInfo(file).Length });
                    host.Mods.Add(own);
                }
                ModSyncPrompt.Show(host, host.Host, 0, Array.IndexOf(parts, "rejoin") > 3 ? "127.0.0.1:27999" : null);
            }
            else if (parts.Length == 2 && parts[1] == "download") ModsScreen.AnswerChoice(0);
            else if (parts.Length == 2 && (parts[1] == "cancel" || parts[1] == "copy"))
            {
                // press the button with that label (the card has two or three: Download, Copy list, Cancel)
                string want = parts[1] == "cancel" ? "Cancel" : "Copy list";
                var buttons = ModsScreen.CardButtons();
                int at = buttons.FindIndex(b => b.Shown && b.Label == want);
                if (at >= 0) ModsScreen.AnswerChoice(at);
            }
            var p = ModSyncPrompt.Current;
            var rows = new List<string>(); var blocked = new List<string>();
            if (p != null)
            {
                foreach (var r in p.Rows)
                    rows.Add("{\"id\":" + Json.Str(r.Mod.Mod.Id) + ",\"text\":" + Json.Str(ModSync.Words.Row(r)) + ",\"label\":" + Json.Str(ModSync.Words.LabelText(r.Mod)) +
                             ",\"size\":" + r.Bytes + ",\"need\":" + Json.Str(r.Need.ToString()) + "}");
                foreach (var f in ModSync.Words.HandFiles(p.Rows)) blocked.Add(Json.Str(f.Path + "  " + ModSync.Words.HandLine(f)));
            }
            string bep = BepInEx.Paths.BepInExRootPath, pending = System.IO.Path.Combine(ModSets.Dir(bep), "pending.txt");
            return "{\"status\":" + Json.Str(ModSyncPrompt.Status) + ",\"open\":" + (ModsScreen.Question != null ? "true" : "false") + ",\"question\":" + Json.Str(ModsScreen.Question ?? "") +
                   ",\"rows\":[" + string.Join(",", rows) + "],\"blocked\":[" + string.Join(",", blocked) + "],\"canDownload\":" + (p != null && p.CanDownload ? "true" : "false") +
                   ",\"bytes\":" + (p?.Bytes ?? 0) + ",\"active\":" + Json.Str(ModSets.Active(bep)) + ",\"pending\":" + Json.Str(System.IO.File.Exists(pending) ? System.IO.File.ReadAllText(pending).Trim() : "") +
                   ",\"stored\":" + ModSets.StoredHashes(bep).Count + ",\"menuLine\":" + Json.Str(ModSyncPrompt.MenuLine ?? "") + ",\"clipboard\":" + Json.Str(UnityEngine.GUIUtility.systemCopyBuffer ?? "") + "}";
        }

        internal static string CardAnswer = "";
        static string Card()
        {
            var rows = new List<string>();
            foreach (var (label, shown, x) in ModsScreen.CardButtons())
                rows.Add("{\"label\":" + Json.Str(label) + ",\"shown\":" + (shown ? "true" : "false") + ",\"x\":" + x.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "}");
            return "{\"listOpen\":" + (ModsScreen.ListOpen ? "true" : "false") + ",\"question\":" + Json.Str(ModsScreen.Question ?? "") +
                   ",\"answered\":" + Json.Str(CardAnswer) + ",\"buttons\":[" + string.Join(",", rows) + "]}";
        }

        internal static string Bridge(string arg)
        {
            // `mods needed demo` (tests): the required-mods screen for a made-up host that needs Head Unit
            if (arg.Trim() == "needed demo")
            {
                var list = new ModsNeeded.List { Host = "Bridge test host" };
                list.Mods.Add(new ModsNeeded.Entry { Id = "tldrevamp.headunit", Name = "Head Unit", Version = "0.4.0", Hash = new string('0', 64) });
                return "{\"open\":" + (ModsScreen.OpenNeeded(list) ? "true" : "false") + "}";
            }
            if (arg.Trim() == "needed" || arg.StartsWith("needed ", StringComparison.Ordinal)) return Needed(arg.Trim());
            if (arg.Trim() == "sync" || arg.StartsWith("sync ", StringComparison.Ordinal)) return Sync(arg.Trim());
            var parts = arg.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && (parts[0] == "enable" || parts[0] == "disable" || parts[0] == "remove"))
            {
                Action(parts[1], parts[0] == "enable" ? "enabled" : parts[0] == "disable" ? "disabled" : "removed");
                return "{\"ok\":true}";
            }
            if (arg.Trim() == "check") { ModsScreen.CheckNow(); return "{\"ok\":true}"; }
            // the question card, for tests: `mods ask yesno|three` raises one (the list's own Yes/No, or the updater's three
            // buttons), `mods card` reports it, `mods answer <i>` presses button i
            if (parts.Length == 2 && parts[0] == "ask")
            {
                if (!ModsScreen.ListOpen) ModsScreen.Open(null, false);
                CardAnswer = "";
                if (parts[1] == "yesno") ModsScreen.Ask("Bridge test: a Yes/No question?", () => CardAnswer = "yes", () => CardAnswer = "no");
                else ModsScreen.AskChoice("Bridge test: three answers?", ("One", UnityEngine.Color.green, () => CardAnswer = "one"),
                    ("Two", UnityEngine.Color.grey, () => CardAnswer = "two"), ("Three", UnityEngine.Color.red, () => CardAnswer = "three"));
                return Card();
            }
            if (arg.Trim() == "card") return Card();
            if (parts.Length == 2 && parts[0] == "answer") { ModsScreen.AnswerChoice(int.Parse(parts[1])); return Card(); }
            if (arg.Trim() == "open") { ModsScreen.Open(null); return "{\"open\":" + (ModsScreen.IsOpen ? "true" : "false") + "}"; }
            if (arg.Trim() == "close") { ModsScreen.Close(); return "{\"open\":false}"; }
            if (parts.Length == 2 && parts[0] == "settings" && parts[1].IndexOf('=') < 0 && parts[1] != "close")
            {
                // mods settings <plugin id>: the Mods list, then that mod's settings card, as its Settings button opens it
                // (a catalog mod's settings UI drawn into the card is checked this way). A word with = (press=, slide=,
                // type=, open=) or close is the card's own command below.
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(parts[1], out var info) || info == null) return "{\"error\":\"no plugin " + parts[1] + "\"}";
                if (!ModsScreen.ListOpen) ModsScreen.Open(null);
                ModsScreen.OpenModSettings(new ModCatalog.Mod { Id = parts[1], Name = info.Metadata.Name });
                return "{\"open\":" + (ModsScreen.ModSettingsOpen ? "true" : "false") + "}";
            }
            if (arg.Trim() == "ui") return UiDump();
            if (arg.Trim() == "menu")
            {
                // build the main menu's column again (as on every return to the menu) and report where each button is
                TLDRevamp.MainMenuButtons.TryBuild(menuhandler.s);
                var rows = new List<string>();
                foreach (var name in TLDRevamp.MainMenuButtons.Column)
                    foreach (var t in menuhandler.s.GetComponentsInChildren<UnityEngine.RectTransform>(true))
                        if (t.name == name) { var c = new UnityEngine.Vector3[4]; t.GetWorldCorners(c); rows.Add(Json.Str(name + " " + c[0].y.ToString("F1") + ".." + c[1].y.ToString("F1"))); break; }
                return "{\"last\":" + Json.Str(TLDRevamp.MainMenuButtons.Last) + ",\"column\":[" + string.Join(",", rows) + "]}";
            }
            if (arg.StartsWith("sprite ", StringComparison.Ordinal))
            {
                // mods sprite <name>: a UI sprite's whole texture as a PNG in the game folder (to pick a part of it)
                string name = arg.Substring(7).Trim();
                foreach (var sp in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Sprite>())
                {
                    if (sp.name != name || sp.texture == null) continue;
                    var tex = sp.texture;
                    var rt = UnityEngine.RenderTexture.GetTemporary(tex.width, tex.height, 0);
                    UnityEngine.Graphics.Blit(tex, rt);
                    var prev = UnityEngine.RenderTexture.active; UnityEngine.RenderTexture.active = rt;
                    var copy = new UnityEngine.Texture2D(tex.width, tex.height, UnityEngine.TextureFormat.RGBA32, false);
                    copy.ReadPixels(new UnityEngine.Rect(0, 0, tex.width, tex.height), 0, 0); copy.Apply();
                    UnityEngine.RenderTexture.active = prev; UnityEngine.RenderTexture.ReleaseTemporary(rt);
                    string path = Path.Combine(Path.GetDirectoryName(UnityEngine.Application.dataPath), "sprite-" + name + ".png");
                    File.WriteAllBytes(path, UnityEngine.ImageConversion.EncodeToPNG(copy));
                    return "{\"path\":" + Json.Str(path) + ",\"texture\":" + Json.Str(tex.width + "x" + tex.height) + ",\"rect\":" + Json.Str(sp.rect.ToString()) + ",\"border\":" + Json.Str(sp.border.ToString()) + "}";
                }
                return "{\"error\":\"no such sprite\"}";
            }
            if (arg.StartsWith("images", StringComparison.Ordinal))
            {
                // mods images [slow=<seconds>]: the Mods list's picture textures alive now (none once the list is closed),
                // and a test delay on every picture fetch (0: none), as on a slow connection
                // mods images [bench=<kept file>] [reset]: the old main-thread decode of that file timed, and the loader's
                // own main-thread time since the last reset
                foreach (var p in arg.Substring(6).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (p.StartsWith("slow=", StringComparison.Ordinal) && float.TryParse(p.Substring(5), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float d))
                        ModsScreen.ModImages.TestDelay = Math.Max(0f, d);
                string bench = null; bool reset = false;
                foreach (var p in arg.Substring(6).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (p.StartsWith("bench=", StringComparison.Ordinal)) bench = p.Substring(6);
                    else if (p == "reset") reset = true;
                }
                if (bench != null || reset) return "{\"images\":" + Json.Str(ModsScreen.ModImages.Bench(bench, reset)) + "}";
                return "{\"images\":" + Json.Str(ModsScreen.ModImages.Live() + " | open: " + ModsScreen.IsOpen + " | test delay " + ModsScreen.ModImages.TestDelay + " s") + "}";
            }
            if (arg.StartsWith("view", StringComparison.Ordinal))
            {
                // mods view [search=<text>|-] [tab=all|installed] [sort=0|1|2] [press=<id>:<label>] [pick=<version>|close|unverified]
                //           [answer=yes|no]   (pick=unverified flips the Versions card's Unverified switch; answer: the open question)
                //           [detail=<id>|close] [gallery=next|prev|<n>|enlarge|shrink|esc|primary] [rowshots=on|off]
                //           (a mod's card and its pictures, ModsScreen.Detail.cs; rowshots: look option B)
                string search = null, tab = null, ask = null, press = null, pick = null, answer = null, detail = null, gallery = null, rowShots = null;
                int sort = -1; float scroll = -1f;
                foreach (var p in arg.Substring(4).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (p.StartsWith("search=", StringComparison.Ordinal)) search = p.Substring(7).Replace('+', ' ');
                    else if (p.StartsWith("tab=", StringComparison.Ordinal)) tab = p.Substring(4);
                    else if (p.StartsWith("sort=", StringComparison.Ordinal)) int.TryParse(p.Substring(5), out sort);
                    else if (p.StartsWith("scroll=", StringComparison.Ordinal)) float.TryParse(p.Substring(7), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scroll);
                    else if (p.StartsWith("ask=", StringComparison.Ordinal)) ask = p.Substring(4).Replace('+', ' ');
                    else if (p.StartsWith("press=", StringComparison.Ordinal)) press = p.Substring(6).Replace('+', ' ');
                    else if (p.StartsWith("pick=", StringComparison.Ordinal)) pick = p.Substring(5);
                    else if (p.StartsWith("answer=", StringComparison.Ordinal)) answer = p.Substring(7);
                    else if (p.StartsWith("detail=", StringComparison.Ordinal)) detail = p.Substring(7);
                    else if (p.StartsWith("gallery=", StringComparison.Ordinal)) gallery = p.Substring(8);
                    else if (p.StartsWith("rowshots=", StringComparison.Ordinal)) rowShots = p.Substring(9);
                }
                var v = ModsScreen.ListView(search, tab, sort, scroll, ask, press, pick, answer, detail, gallery, rowShots);
                return v == null ? "{\"open\":false}" : "{\"view\":" + Json.Str(v) + "}";
            }
            if (arg.StartsWith("settings", StringComparison.Ordinal))
            {
                // mods settings [open=<mod id>] [press=<key>:<label>] [slide=<key>[.R|.G|.B]:<value>[:held]|<key>:end]
                // [type=<key>[.R|.G|.B]:<text>[:open]] [close]:
                // a mod's settings card (ModsScreen.Settings.cs); open= also takes a loaded plugin the catalog doesn't list
                string press = null, slide = null, typed = null;
                foreach (var p in arg.Substring(8).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (p.StartsWith("open=", StringComparison.Ordinal))
                    {
                        string id = p.Substring(5);
                        var m = ModCatalog.Current?.Mods?.Find(x => x.Id == id)
                            ?? (ModsScreen.ModConfig(id) != null ? new ModCatalog.Mod { Id = id, Name = id } : null);
                        if (m == null) return "{\"error\":\"not in the catalog\"}";
                        ModsScreen.OpenModSettings(m);
                    }
                    else if (p.StartsWith("press=", StringComparison.Ordinal)) press = p.Substring(6).Replace('_', ' ');   // + is a label here (-/+)
                    else if (p.StartsWith("slide=", StringComparison.Ordinal)) slide = p.Substring(6);
                    else if (p.StartsWith("type=", StringComparison.Ordinal)) typed = p.Substring(5);   // a slider's number typed
                    else if (p == "close") ModsScreen.CloseModSettings();
                }
                var v = ModsScreen.SettingsView(press, slide, typed);
                return v == null ? "{\"open\":false}" : "{\"view\":" + Json.Str(v) + "}";
            }
            if (arg.Trim() == "updates")
            {
                var hand = new List<string>(); var ups = ModsScreen.Updates(hand); var names = new List<string>();
                foreach (var u in ups) names.Add(Json.Str(u.Key.Id + " " + u.Value.Version));
                foreach (var h in hand) names.Add(Json.Str("by hand: " + h));
                return "{\"busy\":" + (ModCatalog.Busy ? "true" : "false") + ",\"catalog\":" + (ModCatalog.Current != null ? "true" : "false") +
                    ",\"open\":" + (ModsScreen.IsOpen ? "true" : "false") + ",\"question\":" + (ModsScreen.Question == null ? "null" : Json.Str(ModsScreen.Question)) +
                    ",\"message\":" + Json.Str(ModCatalog.Message) + ",\"updates\":[" + string.Join(",", names) + "]}";
            }
            if (arg.Trim() == "yes" || arg.Trim() == "no") { ModsScreen.Answer(arg.Trim() == "yes"); return "{\"ok\":true}"; }
            if (arg.Trim() != "list") return "{\"error\":\"mods list | open | close | view ... | ui | sprite <name> | check | updates | yes | no | enable|disable|remove <id>\"}";
            var sb = new StringBuilder("{\"mods\":["); bool comma = false;
            foreach (var m in Items())
            {
                if (comma) sb.Append(','); comma = true;
                bool core = ModActivation.Core(m.Id), loaded = false, registered = false;
                string version = null;
                foreach (var p in Chainloader.PluginInfos.Values)
                    if (p.Metadata.GUID == m.Id)
                    {
                        loaded = true; version = p.Metadata.Version.ToString();
                        foreach (var api in ModObjects.ObservedMods)
                            if (!string.IsNullOrEmpty(api.File) && ModFiles.PathEq(p.Location, api.File)) registered = true;
                    }
                var files = core ? new List<string>() : ModActivation.Files(ModInstall.InstallDir, m.Id);
                foreach (var p in ModObjects.ObservedMods)
                    if (p.Id == m.Id || !string.IsNullOrEmpty(p.File) && files.Exists(f => ModFiles.PathEq(f, p.File))) registered = true;
                foreach (string file in files) version = Version(file, m.Id);
                string desired = core ? "enabled" : ModActivation.Desired(ModInstall.InstallDir, m.Id);
                bool installed = files.Count > 0 || loaded;
                bool pending = !core && Pending(m.Id);
                sb.Append("{\"id\":").Append(Json.Str(m.Id)).Append(",\"version\":").Append(Json.Str(version))
                    .Append(",\"installed\":").Append(installed ? "true" : "false")
                    .Append(",\"enabled\":").Append(installed && desired == "enabled" ? "true" : "false")
                    .Append(",\"loaded\":").Append(loaded ? "true" : "false")
                    .Append(",\"registered\":").Append(registered ? "true" : "false")
                    .Append(",\"pending\":").Append(pending ? Json.Str(desired) : "null")   // null when nothing is queued (Json.Str would write "")
                    .Append(",\"state\":").Append(Json.Str(core ? "Protected core" : files.Count == 0 && loaded ? "Enabled (installed by hand)" : State(m.Id))).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
