using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TLDRevamp
{
    /// A "Revamp" tab inside the game's own settings menu, built by cloning the game's Misc tab, tab button, toggles and
    /// dropdowns (same sprites, fonts, sounds, layout), so it looks and behaves like a vanilla tab. The clones' game hooks
    /// (languagetext, togglesetting, dropdownsetting, persistent listeners into settingsscript) are removed and replaced
    /// with listeners that change RevampSettings. Hovering a row shows its explanation in a paper panel next to the tab;
    /// the text stays after the pointer leaves the row, and a long one scrolls inside the panel.
    [HarmonyPatch]
    public static class RevampMenu
    {
        private static string MenuPath(Transform t)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (; t != null; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
        public const int TabIndex = 90;
        // Per settings menu instance (the game can have more than one: main menu scene, game scene)
        private sealed class Ui { public GameObject Tab, LedOn; public TextMeshProUGUI Info; public ScrollRect InfoScroll; public readonly List<System.Action> Refreshers = new List<System.Action>();
            public readonly List<Row> Rows = new List<Row>(); public RectTransform Content; public float RowsTop;
            /// The section shown (its header's label), or null: the main page - the buttons on top, one button per section
            /// in two columns, and the sections of a single setting in full (like Minecraft's options, 2026-11-11).
            public string Page; public TextMeshProUGUI Title; public GameObject Back;
            public readonly List<GameObject> MainOnly = new List<GameObject>();
            public readonly List<KeyValuePair<string, GameObject>> SectionButtons = new List<KeyValuePair<string, GameObject>>(); }
        /// A settings row and where it goes: rows an entry hides (RevampSettings.Entry.Visible: Debugging Legacy or V2)
        /// leave no gap — Layout places the shown ones top to bottom again after every change.
        private sealed class Row { public GameObject Go; public RevampSettings.Entry Entry; public float X, Before, After; public bool Header, Button, Inline; public string Section; }
        /// A section of at most this many settings stays on the main page instead of getting a button of its own.
        public static int InlineMax = 1;
        private static readonly List<Ui> Built = new List<Ui>();
        /// After a change made outside the tab (a key captured): every built Revamp tab shows the new values.
        internal static void RefreshOpen() { foreach (var ui in Built) if (ui.Tab != null) Refresh(ui); }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<settingsscript, Ui> Uis =
            new System.Runtime.CompilerServices.ConditionalWeakTable<settingsscript, Ui>();
        private const string DefaultInfo = "<b>TLD Revamp</b>\n\nHover over a setting to see what it does.\n\nSettings are saved by the mod, separately from the game's own settings.";

        [HarmonyPatch(typeof(settingsscript), "Start")]
        [HarmonyPostfix]
        private static void AfterStart(settingsscript __instance)
        {
            try { Build(__instance); }
            catch (System.Exception e) { Plugin.Log.LogError("RevampMenu build failed: " + e); }
        }

        [HarmonyPatch(typeof(settingsscript), nameof(settingsscript.PressedTab))]
        [HarmonyPostfix]
        private static void AfterPressedTab(settingsscript __instance, int _i)
        {
            if (!Uis.TryGetValue(__instance, out var ui) || ui.Tab == null)
            {
                try { Build(__instance); } catch (System.Exception e) { Plugin.Log.LogError("RevampMenu build failed: " + e); }
                if (!Uis.TryGetValue(__instance, out ui) || ui.Tab == null) return;
            }
            bool open = _i == TabIndex;
            if (open)
            {
                ui.Page = null;   // a fresh tab opens on its main page
                Refresh(ui);
                var sr = ui.Tab.GetComponentInChildren<ScrollRect>(true);
                if (sr != null) sr.verticalNormalizedPosition = 1f; // open at the top, like a fresh tab
            }
            ui.Tab.SetActive(open);
            if (ui.LedOn != null) ui.LedOn.SetActive(open);
            SetInfo(ui, DefaultInfo);
        }

        private static void Build(settingsscript s)
        {
            var root = s.transform.Find("NewSettings");
            if (root == null || root.Find("TabRevamp") != null) return;
            var ui = new Ui();
            Uis.Remove(s);
            Uis.Add(s, ui);
            var miscTab = root.Find("TabMisc");
            var miscButton = root.Find("ButtonMisc");
            if (miscTab == null || miscButton == null) { Plugin.Log.LogWarning("RevampMenu: settings layout not recognised"); return; }

            // --- tab button (between Player and Back)
            var button = Object.Instantiate(miscButton.gameObject, root);
            button.name = "ButtonRevamp";
            StripGameHooks(button);
            ((RectTransform)button.transform).anchoredPosition = new Vector2(-870f, 150f);
            EvenTabs(root, (RectTransform)button.transform);
            button.GetComponentInChildren<TextMeshProUGUI>().text = "Revamp";
            var b = button.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(() => s.PressedTab(TabIndex));
            var led = button.transform.Find("ImageLedOff/ImageLedOn");
            ui.LedOn = led != null ? led.gameObject : null;
            if (ui.LedOn != null) ui.LedOn.SetActive(false);

            // --- tab panel (clone of Misc: paper background, title, scroll list, Reset button)
            ui.Tab = Object.Instantiate(miscTab.gameObject, root);
            ui.Tab.name = "TabRevamp";
            ui.Tab.SetActive(false);
            var bg = ui.Tab.transform.Find("BG");
            var content = bg.Find("Scroll/Viewport/Content");
            var toggleTpl = content.Find("ToggleAutoSave").gameObject;
            var choiceTpl = content.Find("DropdownLUT").gameObject;
            StripGameHooks(ui.Tab);
            ui.Title = bg.Find("Text (TMP)").GetComponent<TextMeshProUGUI>();
            ui.Title.text = "Revamp";
            var reset = bg.Find("ButtonReset");
            if (reset != null)
            {
                var rb = reset.GetComponent<Button>();
                rb.onClick = new Button.ButtonClickedEvent();
                rb.onClick.AddListener(() => { Reset(ui); Refresh(ui); });
                var rt = reset.GetComponentInChildren<TextMeshProUGUI>();
                if (rt != null) rt.text = "Reset";
                AddHover(ui, reset.gameObject, () => ResetHelp(ui));
            }
            toggleTpl.transform.SetParent(null, false);
            choiceTpl.transform.SetParent(null, false);
            for (int i = content.childCount - 1; i >= 0; i--) Object.DestroyImmediate(content.GetChild(i).gameObject);

            // --- explanation panel: same paper as the tab, under the Reset button. The text sits in a clone of the tab's
            // (now empty) scroll list, so a long explanation scrolls with a vanilla scrollbar instead of running off the paper.
            var infoGo = new GameObject("RevampInfo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            infoGo.transform.SetParent(bg, false);
            var bgImg = bg.GetComponent<Image>();
            var infoImg = infoGo.GetComponent<Image>();
            infoImg.sprite = bgImg.sprite; infoImg.type = bgImg.type; infoImg.color = bgImg.color; infoImg.raycastTarget = false;
            var irt = (RectTransform)infoGo.transform;
            irt.anchorMin = irt.anchorMax = new Vector2(0f, 1f); irt.pivot = new Vector2(0f, 1f);
            irt.anchoredPosition = new Vector2(1050f, -130f); irt.sizeDelta = new Vector2(380f, 700f);
            var title = bg.Find("Text (TMP)").GetComponent<TextMeshProUGUI>();
            var scrollGo = Object.Instantiate(bg.Find("Scroll").gameObject, infoGo.transform, false);
            scrollGo.name = "Scroll";
            var srt = (RectTransform)scrollGo.transform;
            srt.anchorMin = Vector2.zero; srt.anchorMax = Vector2.one; srt.pivot = new Vector2(0.5f, 0.5f);
            srt.anchoredPosition = Vector2.zero; srt.offsetMin = new Vector2(24f, 24f); srt.offsetMax = new Vector2(-12f, -24f);
            var isr = ui.InfoScroll = scrollGo.GetComponent<ScrollRect>();
            var oldContent = isr.content;
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(ContentSizeFitter));
            textGo.transform.SetParent(isr.viewport != null ? isr.viewport : srt, false);
            if (oldContent != null) Object.DestroyImmediate(oldContent.gameObject);
            var info = ui.Info = textGo.GetComponent<TextMeshProUGUI>();
            info.font = title.font; info.fontSharedMaterial = title.fontSharedMaterial;
            info.fontSize = 28f; info.color = new Color32(0x40, 0x40, 0x40, 0xFF);
            info.alignment = TextAlignmentOptions.TopLeft; info.enableWordWrapping = true; info.richText = true; info.raycastTarget = false;
            var trt = (RectTransform)textGo.transform;
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = Vector2.one; trt.pivot = new Vector2(0.5f, 1f);
            trt.anchoredPosition = Vector2.zero; trt.sizeDelta = new Vector2(isr.verticalScrollbar != null ? -40f : -12f, 0f);
            textGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            isr.content = trt; isr.horizontal = false; isr.vertical = true;
            if (isr.verticalScrollbar != null) isr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            SetInfo(ui, DefaultInfo);

            // --- rows (the mod browser is on the main menu, next to Settings; session marks and bug reports have their keys)
            // a section page's way back, where the buttons on top are on the main page
            var back = ui.Back = Object.Instantiate(reset.gameObject, content);
            back.name = "ButtonBack"; Place(back, 0f, -40f, 900f, 80f);
            back.GetComponentInChildren<TextMeshProUGUI>().text = "Back";
            var backButton = back.GetComponent<Button>(); backButton.onClick = new Button.ButtonClickedEvent();
            backButton.onClick.AddListener(() => ShowPage(ui, null));
            AddHover(ui, back, "<b>Back</b>\n\nTo the Revamp tab's main page and its sections.");
            back.SetActive(false);
            // how many settings each section has: one button per section with more than InlineMax
            var sizes = new Dictionary<string, int>();
            string counting = "";
            foreach (var e in RevampSettings.Entries)
                if (e.Kind == RevampSettings.Kind.Header) { counting = e.Label; sizes[counting] = 0; }
                else if (sizes.ContainsKey(counting)) sizes[counting]++;
            foreach (var e in RevampSettings.Entries)
            {
                if (e.Kind != RevampSettings.Kind.Header || sizes[e.Label] <= InlineMax) continue;
                var sb = Object.Instantiate(reset.gameObject, content);
                sb.name = "Section_" + e.Label;
                sb.GetComponentInChildren<TextMeshProUGUI>().text = e.Label;
                var sbb = sb.GetComponent<Button>(); sbb.onClick = new Button.ButtonClickedEvent();
                string page = e.Label;
                sbb.onClick.AddListener(() => ShowPage(ui, page));
                AddHover(ui, sb, "<b>" + e.Label + "</b>\n\n" + e.Help);
                ui.SectionButtons.Add(new KeyValuePair<string, GameObject>(page, sb));
            }
            float y = -40f;   // the section buttons from the top
            ui.Content = (RectTransform)content; ui.RowsTop = y;
            string section = "";
            Built.RemoveAll(u => u.Tab == null); Built.Add(ui);
            var toggleLabel = toggleTpl.transform.Find("ToggleBackground/ToggleLabel").GetComponent<TextMeshProUGUI>();
            foreach (var e in RevampSettings.Entries)
            {
                switch (e.Kind)
                {
                    case RevampSettings.Kind.Header:
                        section = e.Label;
                        y -= 30f;
                        var h = new GameObject("Header", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                        h.transform.SetParent(content, false);
                        var ht = h.GetComponent<TextMeshProUGUI>();
                        ht.font = title.font; ht.fontSharedMaterial = title.fontSharedMaterial; ht.fontSize = 48f; ht.fontStyle = FontStyles.Bold;
                        ht.color = title.color; ht.alignment = TextAlignmentOptions.Left; ht.text = e.Label; ht.raycastTarget = true;
                        Place(h, 0f, y, 900f, 70f);
                        AddHover(ui, h, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        y -= 100f;
                        ui.Rows.Add(new Row { Go = h, Entry = e, X = 0f, Before = 30f, After = 100f, Header = true, Section = section, Inline = !sizes.ContainsKey(section) || sizes[section] <= InlineMax });
                        break;
                    case RevampSettings.Kind.Toggle:
                        var t = Object.Instantiate(toggleTpl, content);
                        t.name = "Toggle_" + e.Key;
                        ((RectTransform)t.transform).anchoredPosition = new Vector2(0f, y);
                        var label = t.transform.Find("ToggleBackground/ToggleLabel");
                        var lrt = (RectTransform)label;
                        lrt.sizeDelta = new Vector2(lrt.sizeDelta.x + 450f, lrt.sizeDelta.y);
                        label.GetComponent<TextMeshProUGUI>().text = e.Label;
                        var tg = t.GetComponent<Toggle>();
                        tg.onValueChanged = new Toggle.ToggleEvent();
                        var te = e;
                        tg.onValueChanged.AddListener(on => { te.Set(on ? 1 : 0); RevampSettings.Save(); if (te.RuntimeOnly) Refresh(ui); else Layout(ui); });
                        ui.Refreshers.Add(() => tg.SetIsOnWithoutNotify(te.Get() == 1));
                        AddHover(ui, t, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        y -= 100f;
                        ui.Rows.Add(new Row { Go = t, Entry = e, X = 0f, Before = 0f, After = 100f, Section = section, Inline = !sizes.ContainsKey(section) || sizes[section] <= InlineMax });
                        break;
                    case RevampSettings.Kind.Choice:
                        var c = Object.Instantiate(choiceTpl, content);
                        c.name = "Choice_" + e.Key;
                        ((RectTransform)c.transform).anchoredPosition = new Vector2(500f, y);
                        c.transform.Find("Label").GetComponent<TextMeshProUGUI>().text = e.Label;
                        var dd = c.GetComponent<TMP_Dropdown>();
                        dd.onValueChanged = new TMP_Dropdown.DropdownEvent();
                        dd.ClearOptions();
                        dd.AddOptions(new List<string>(e.Options));
                        var ce = e;
                        dd.onValueChanged.AddListener(v => { ce.Set(v); RevampSettings.Save(); if (ce.RuntimeOnly) Refresh(ui); else Layout(ui); });
                        ui.Refreshers.Add(() => { dd.SetValueWithoutNotify(ce.Get()); dd.RefreshShownValue(); });
                        AddHover(ui, c, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        y -= 100f;
                        ui.Rows.Add(new Row { Go = c, Entry = e, X = 500f, Before = 0f, After = 100f, Section = section, Inline = !sizes.ContainsKey(section) || sizes[section] <= InlineMax });
                        break;
                    case RevampSettings.Kind.Button:
                        // a label on the left, a button on the right that says its value (KeyBindings: the key)
                        var row = new GameObject("Button_" + e.Label, typeof(RectTransform));
                        row.transform.SetParent(content, false);
                        var rl = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                        rl.transform.SetParent(row.transform, false);
                        var rlt = rl.GetComponent<TextMeshProUGUI>();
                        rlt.font = toggleLabel.font; rlt.fontSharedMaterial = toggleLabel.fontSharedMaterial; rlt.fontSize = toggleLabel.fontSize; rlt.color = toggleLabel.color;
                        rlt.alignment = TextAlignmentOptions.Left; rlt.text = e.Label; rlt.raycastTarget = true; Fit(rlt);
                        Place(rl, 0f, 0f, 480f, 80f);
                        var btn = Object.Instantiate(reset.gameObject, row.transform);
                        btn.name = "Value"; StripGameHooks(btn);
                        Place(btn, 500f, 0f, 400f, 80f);
                        var bt = btn.GetComponentInChildren<TextMeshProUGUI>(); bt.enableAutoSizing = true; bt.fontSizeMin = 18f;
                        var bb = btn.GetComponent<Button>(); bb.onClick = new Button.ButtonClickedEvent();
                        var be = e;
                        bb.onClick.AddListener(() => { be.Click?.Invoke(); Refresh(ui); });
                        ui.Refreshers.Add(() => bt.text = be.Text != null ? be.Text() : "");
                        AddHover(ui, rl, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        AddHover(ui, btn, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        Place(row, 0f, y, 900f, 80f);
                        y -= 100f;
                        ui.Rows.Add(new Row { Go = row, Entry = e, X = 0f, Before = 0f, After = 100f, Header = true, Section = section, Inline = !sizes.ContainsKey(section) || sizes[section] <= InlineMax });
                        break;
                    case RevampSettings.Kind.Text:
                    {
                        // a label on the left, a typed value on the right (the mod catalog address), in a copy of the
                        // game's own save-name field; taken when the typing ends (Enter, or a click elsewhere)
                        var trow = new GameObject("Text_" + e.Key, typeof(RectTransform));
                        trow.transform.SetParent(content, false);
                        var tl = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                        tl.transform.SetParent(trow.transform, false);
                        var tlt = tl.GetComponent<TextMeshProUGUI>();
                        tlt.font = toggleLabel.font; tlt.fontSharedMaterial = toggleLabel.fontSharedMaterial; tlt.fontSize = toggleLabel.fontSize; tlt.color = toggleLabel.color;
                        tlt.alignment = TextAlignmentOptions.Left; tlt.text = e.Label; tlt.raycastTarget = true; Fit(tlt);
                        Place(tl, 0f, 0f, 480f, 80f);
                        AddHover(ui, tl, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        var te2 = e;
                        var fieldTpl = menuhandler.s != null && menuhandler.s.SaveLoadObject != null ? menuhandler.s.SaveLoadObject.transform.Find("TMP_IF_SaveName") : null;
                        if (fieldTpl != null)
                        {
                            var fgo = Object.Instantiate(fieldTpl.gameObject, trow.transform, false);
                            fgo.name = "Value"; StripGameHooks(fgo);
                            if (!fgo.activeSelf) fgo.SetActive(true);
                            var f = fgo.GetComponent<TMP_InputField>();
                            f.onValueChanged = new TMP_InputField.OnChangeEvent(); f.onEndEdit = new TMP_InputField.SubmitEvent();
                            f.onSubmit = new TMP_InputField.SubmitEvent(); f.onSelect = new TMP_InputField.SelectionEvent();
                            f.onDeselect = new TMP_InputField.SelectionEvent();
                            f.characterLimit = 400; f.contentType = TMP_InputField.ContentType.Standard; f.lineType = TMP_InputField.LineType.SingleLine;
                            if (f.placeholder is TMP_Text ph) ph.text = te2.DefaultText ?? "";
                            if (f.textComponent != null) { f.textComponent.enableAutoSizing = true; f.textComponent.fontSizeMin = 14f; f.textComponent.fontSizeMax = 30f; }
                            Place(fgo, 500f, 0f, 400f, 80f);
                            f.onEndEdit.AddListener(text => { te2.SetText?.Invoke(text); RevampSettings.Save(); Refresh(ui); });
                            ui.Refreshers.Add(() => { if (!f.isFocused) f.SetTextWithoutNotify(te2.GetText != null ? te2.GetText() : ""); });
                            AddHover(ui, fgo, "<b>" + e.Label + "</b>\n\n" + e.Help);
                        }
                        else
                        {
                            // no save screen to copy the field from: the value, read only
                            var tv = Object.Instantiate(tl, trow.transform, false);
                            tv.name = "Value";
                            var tvt = tv.GetComponent<TextMeshProUGUI>(); tvt.enableAutoSizing = true; tvt.fontSizeMin = 14f; tvt.fontSizeMax = toggleLabel.fontSize;
                            Place(tv, 500f, 0f, 400f, 80f);
                            ui.Refreshers.Add(() => tvt.text = te2.GetText != null ? te2.GetText() : "");
                        }
                        Place(trow, 0f, y, 900f, 80f);
                        y -= 100f;
                        ui.Rows.Add(new Row { Go = trow, Entry = e, X = 0f, Before = 0f, After = 100f, Header = true, Section = section, Inline = !sizes.ContainsKey(section) || sizes[section] <= InlineMax });
                        break;
                    }
                }
            }
            var crt = (RectTransform)content;
            crt.sizeDelta = new Vector2(crt.sizeDelta.x, -y + 40f);
            Object.Destroy(toggleTpl);
            Object.Destroy(choiceTpl);
            Refresh(ui);
            Plugin.Log.LogInfo("RevampMenu: Revamp tab added to " + MenuPath(s.transform) + " in scene " + s.gameObject.scene.name + " — to the settings menu (" + RevampSettings.Entries.Count + " rows)");
        }

        /// Show an explanation from its top (a new text never opens scrolled halfway down the previous one).
        private static void SetInfo(Ui ui, string text)
        {
            if (ui.Info == null) return;
            ui.Info.text = text;
            if (ui.InfoScroll != null) { ui.InfoScroll.StopMovement(); ui.InfoScroll.content.anchoredPosition = Vector2.zero; }
        }

        private static void Refresh(Ui ui)
        {
            foreach (var r in ui.Refreshers) { try { r(); } catch (System.Exception quietError) { Diagnostics.QuietErrors.Once("RevampMenu.Refresh", quietError); } }
            Layout(ui);
        }

        /// The tab buttons one step apart (asked for 2026-11-11): the game leaves a wider gap above Player than between the
        /// others, and Revamp goes under Player. The step is the game's own (Graphics to Controls); Back stays where it is.
        internal static void EvenTabs(Transform root, RectTransform revamp)
        {
            var order = new List<RectTransform>();
            foreach (var n in new[] { "ButtonGraphics", "ButtonControls", "ButtonSteeringWheel", "ButtonMisc", "ButtonPlayer" })
            { var t = root.Find(n) as RectTransform; if (t != null) order.Add(t); }
            if (order.Count < 2) return;
            order.Add(revamp);
            float top = order[0].anchoredPosition.y, step = order[0].anchoredPosition.y - order[1].anchoredPosition.y;
            if (step <= 0f) return;
            for (int i = 1; i < order.Count; i++) order[i].anchoredPosition = new Vector2(order[i].anchoredPosition.x, top - i * step);
        }

        /// Reset is the page's (2026-12-01): a player on the Keys page took it for the keys' reset and lost every other
        /// Revamp setting. It resets only the rows of the page shown - a section page's own, or on the main page the
        /// settings listed there; the section pages behind its buttons keep theirs.
        private static void Reset(Ui ui)
        {
            var rows = new List<RevampSettings.Entry>();
            foreach (var row in ui.Rows)
                if (row.Entry.Kind != RevampSettings.Kind.Header && (ui.Page == null ? row.Inline : row.Section == ui.Page)) rows.Add(row.Entry);
            RevampSettings.ResetToDefaults(rows);
            KeyBindings.ResetToDefaults(rows);
        }

        private static string ResetHelp(Ui ui) => ui.Page != null
            ? "<b>Reset</b>\n\nPut the settings on this page (" + ui.Page + ") back to their recommended defaults. Other pages keep theirs."
            : "<b>Reset</b>\n\nPut the settings on this page back to their recommended defaults. The sections behind the buttons above " +
              "keep theirs: each has a Reset of its own.";

        /// The Mods list's Settings button on TLD Revamp's own row (2026-12-14, Volkan: RevaMP's settings belong in one
        /// place): the game's Settings, on the Revamp tab, at its Mods page. The menu showing (main or pause menu) has a
        /// Settings button; a click on it opens the game's settings as the player's own would. False: none showing.
        /// A section is shown unless its header row hides it (RevampSettings.Entry.Visible: Updates, while updates are off).
        static bool SectionShown(string label)
        {
            var h = RevampSettings.Entries.Find(e => e.Kind == RevampSettings.Kind.Header && e.Label == label);
            return h == null || h.Visible == null || h.Visible();
        }

        internal static bool OpenModsPage() => OpenPage("Mods");

        /// Settings > Revamp > <paramref name="section"/> (the Mods list's Settings button; the bridge, for tests).
        internal static bool OpenPage(string section)
        {
            Button settingsButton = null;
            foreach (var b in Object.FindObjectsOfType<Button>())
                if (b.name == "ButtonSettings" && b.gameObject.activeInHierarchy && b.interactable) { settingsButton = b; break; }
            if (settingsButton == null) return false;
            settingsButton.onClick.Invoke();
            var s = settingsscript.s;
            if (s == null) return false;
            s.PressedTab(TabIndex);
            if (Uis.TryGetValue(s, out var ui) && ui.Tab != null && ui.SectionButtons.Exists(kv => kv.Key == section)) ShowPage(ui, section);
            return true;
        }

        private static void ShowPage(Ui ui, string page)
        {
            ui.Page = page;
            SetInfo(ui, page == null ? DefaultInfo : "<b>" + page + "</b>\n\nHover over a setting to see what it does. Back returns to the Revamp tab's main page.");
            Layout(ui);
            var sr = ui.Tab != null ? ui.Tab.GetComponentInChildren<ScrollRect>(true) : null;
            if (sr != null) sr.verticalNormalizedPosition = 1f;   // a page opens at its top
        }

        private static void Layout(Ui ui)
        {
            if (ui.Content == null || ui.Rows.Count == 0) return;
            bool main = ui.Page == null;
            foreach (var go in ui.MainOnly) if (go != null && go.activeSelf != main) go.SetActive(main);
            if (ui.Back != null && ui.Back.activeSelf == main) ui.Back.SetActive(!main);
            if (ui.Title != null) ui.Title.text = main ? "Revamp" : ui.Page;            float y = main ? ui.RowsTop : -150f;
            // the main page: one button per section, two to a row
            int n = 0;
            foreach (var kv in ui.SectionButtons)
            {
                if (kv.Value == null) continue;
                bool show = main && SectionShown(kv.Key);
                if (kv.Value.activeSelf != show) kv.Value.SetActive(show);
                if (!show) continue;
                Place(kv.Value, (n % 2) * 460f, y - (n / 2) * 100f, 440f, 80f);
                n++;
            }
            if (n > 0) y -= ((n + 1) / 2) * 100f + 20f;
            foreach (var row in ui.Rows)
            {
                if (row.Go == null) continue;
                bool onPage = main ? row.Inline : row.Section == ui.Page && row.Entry.Kind != RevampSettings.Kind.Header;   // the page's title names it
                bool shown = onPage && (row.Entry.Visible == null || row.Entry.Visible());
                if (row.Go.activeSelf != shown) row.Go.SetActive(shown);
                if (!shown) continue;
                y -= row.Before;
                if (row.Header) Place(row.Go, 0f, y, 900f, 70f);
                else ((RectTransform)row.Go.transform).anchoredPosition = new Vector2(row.X, y);
                y -= row.After;
            }
            ui.Content.sizeDelta = new Vector2(ui.Content.sizeDelta.x, -y + 40f);
        }

        /// One line, smaller when it is too long for its place (it ran into the control beside it).
        private static void Fit(TextMeshProUGUI t)
        {
            t.enableWordWrapping = false; t.fontSizeMax = t.fontSize; t.fontSizeMin = 24f; t.enableAutoSizing = true;
        }

        private static void Place(GameObject go, float x, float y, float w, float h)
        {
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y); rt.sizeDelta = new Vector2(w, h);
        }

        /// Remove the game's own behaviour from cloned UI: language texts (would overwrite our labels), setting scripts
        /// (would write into the game's settings) and persistent listeners (replaced per control above).
        private static void StripGameHooks(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<languagetext>(true)) Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<togglesetting>(true)) Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<slidersettingscript>(true)) Object.DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<dropdownsetting>(true)) Object.DestroyImmediate(c);
        }

        private static bool UnderTemplate(Transform t, Transform stop)
        {
            for (; t != null && t != stop; t = t.parent) if (t.name == "Template") return true;
            return false;
        }

        /// Hover explanation: an invisible hit area over the whole row (so the label counts too) + pointer enter. No reset on
        /// exit: the text stays so the pointer can move to the panel and scroll a long one. The wheel and drags pass through
        /// to the list.
        private static void AddHover(Ui ui, GameObject row, string text) => AddHover(ui, row, () => text);

        /// A hover whose text is worked out when the pointer arrives (Reset: what it resets depends on the page shown).
        private static void AddHover(Ui ui, GameObject row, System.Func<string> text)
        {
            var rrt = (RectTransform)row.transform;
            // union of the row's own rect and its children, in the row's local space
            var min = rrt.rect.min; var max = rrt.rect.max;
            foreach (var child in row.GetComponentsInChildren<RectTransform>(false))
            {
                if (child == rrt || UnderTemplate(child, rrt)) continue; // dropdown list template isn't part of the row
                var corners = new Vector3[4];
                child.GetWorldCorners(corners);
                for (int i = 0; i < 4; i++)
                {
                    var p = rrt.InverseTransformPoint(corners[i]);
                    min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                }
            }
            var hit = new GameObject("HoverArea", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            hit.transform.SetParent(row.transform, false);
            hit.transform.SetAsFirstSibling();
            hit.GetComponent<Image>().color = new Color(0, 0, 0, 0);
            var hrt = (RectTransform)hit.transform;
            hrt.anchorMin = hrt.anchorMax = rrt.pivot; hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = (min + max) * 0.5f; // local point relative to the pivot (anchors placed at the pivot)
            hrt.sizeDelta = (max - min) + new Vector2(20f, 10f);

            row.AddComponent<RowHover>().Enter = () => { string t = text(); if (ui.Info == null || ui.Info.text == t) return; SetInfo(ui, t); };
        }

        /// Pointer enter only. An EventTrigger implements every pointer interface, so on each row it also took the mouse
        /// wheel and drags, and the list under the rows only scrolled from the thin gaps between them.
        private sealed class RowHover : MonoBehaviour, IPointerEnterHandler
        {
            public System.Action Enter;
            public void OnPointerEnter(PointerEventData eventData) => Enter?.Invoke();
        }
    }
}
