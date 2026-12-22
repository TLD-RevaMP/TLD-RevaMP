using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TLDRevamp.Net
{
    /// A mod's own settings in the mods list (playtest 2026-11-27: "mods need their own settings using a settings button
    /// on each mod"). They are the ones the mod keeps in its BepInEx config (Config.Bind, BepInEx/config/<id>.cfg), so
    /// every BepInEx mod has them without doing anything for it: the list's Settings button opens them on a paper card,
    /// one row per setting in the mod's own order, with the mod's own description under it. On/off, choices (an enum, a
    /// list of values), a number in its range (a slider), a colour (R, G, B sliders and a swatch), a key (pressed to
    /// set), text. A change is the config's own (saved at once; a slider's when it is let go); whether the mod takes it at
    /// once or at its next start is the mod's, so the card says so. A setting of a kind the card can't change shows its
    /// value and points at the file. Names add-ons patch or read stay as they are: Control(rt, e, w), OpenModSettings,
    /// _modSettingsRows, _modSettingsTitle, rows "Section <name>" / "Setting <key>" with "Label" and "Value" children
    /// (Streetlight Color 0.2.0 draws its own sliders through them).
    public static partial class ModsScreen
    {
        private static GameObject _modSettings;
        private static RectTransform _modSettingsRows;
        private static ScrollRect _modSettingsScroll;
        private static TextMeshProUGUI _modSettingsTitle;
        /// The open card's rows shown again: after a key is pressed, and whenever the config changes (the mod, a file
        /// reload, another row).
        private static readonly List<Action> ModSettingsRefresh = new List<Action>();
        private static ConfigFile _modSettingsCfg;
        /// The key row waiting for a key (KeyCapture), and its button.
        private static ConfigEntryBase _capturing;
        private static Button _captureButton;

        /// A loaded mod's settings: its plugin's config, when it has any (the catalog's id is the plugin's BepInEx GUID).
        internal static ConfigFile ModConfig(string id)
        {
            // a plain reference test: the game destroys BepInEx's manager object, plugins included, so Unity's == null says
            // every plugin is gone; its Config (a plain C# object) is still there and still saves
            if (string.IsNullOrEmpty(id) || !Chainloader.PluginInfos.TryGetValue(id, out var info) || info == null || ReferenceEquals(info.Instance, null)) return null;
            var cfg = info.Instance.Config;
            return cfg != null && cfg.Count > 0 ? cfg : null;
        }

        internal static bool ModSettingsOpen => _modSettings != null && _modSettings.activeSelf;

        private static void BuildModSettings()
        {
            _modSettings = new GameObject("ModSettings", typeof(RectTransform));
            _modSettings.transform.SetParent(_list.transform, false); Stretch(_modSettings.transform);
            Backdrop(_modSettings.transform, new Color(0f, 0f, 0f, .55f));
            _modSettings.AddComponent<KeyCapture>();
            var card = (RectTransform)new GameObject("Card", typeof(RectTransform), typeof(Image)).transform;
            card.SetParent(_modSettings.transform, false); card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
            card.sizeDelta = new Vector2(1400f, 940f);
            var cImg = card.GetComponent<Image>(); cImg.sprite = _paper; cImg.type = Image.Type.Sliced; cImg.color = Paper;

            _modSettingsTitle = NewText(card, _paperStyle, 50f, Ink, TextAlignmentOptions.MidlineLeft, "Title");
            Band(_modSettingsTitle.rectTransform, 50f, 50f, 24f, 70f); _modSettingsTitle.fontStyle = FontStyles.Bold;

            var listGo = new GameObject("List", typeof(RectTransform));
            var listRt = (RectTransform)listGo.transform; listRt.SetParent(card, false);
            listRt.anchorMin = Vector2.zero; listRt.anchorMax = Vector2.one; listRt.offsetMin = new Vector2(40f, 150f); listRt.offsetMax = new Vector2(-40f, -110f);
            var viewport = (RectTransform)new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D)).transform;
            viewport.SetParent(listRt, false); viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero; viewport.offsetMax = Vector2.zero;
            viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);   // catches the wheel between rows
            _modSettingsRows = (RectTransform)new GameObject("Rows", typeof(RectTransform)).transform;
            _modSettingsRows.SetParent(viewport, false);
            _modSettingsRows.anchorMin = new Vector2(0f, 1f); _modSettingsRows.anchorMax = new Vector2(1f, 1f); _modSettingsRows.pivot = new Vector2(.5f, 1f);
            _modSettingsRows.offsetMin = Vector2.zero; _modSettingsRows.offsetMax = Vector2.zero;
            var column = _modSettingsRows.gameObject.AddComponent<VerticalLayoutGroup>(); column.spacing = 6f;
            column.childControlWidth = true; column.childControlHeight = true; column.childForceExpandWidth = true; column.childForceExpandHeight = false;
            _modSettingsRows.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _modSettingsScroll = listGo.AddComponent<ScrollRect>();
            _modSettingsScroll.viewport = viewport; _modSettingsScroll.content = _modSettingsRows; _modSettingsScroll.horizontal = false;
            _modSettingsScroll.movementType = ScrollRect.MovementType.Clamped; _modSettingsScroll.scrollSensitivity = 60f; _modSettingsScroll.inertia = false;

            var foot = NewText(card, _paperStyle, 26f, Faded, TextAlignmentOptions.MidlineLeft, "Foot");
            var fr = foot.rectTransform; fr.anchorMin = fr.anchorMax = fr.pivot = Vector2.zero;
            fr.anchoredPosition = new Vector2(50f, 40f); fr.sizeDelta = new Vector2(940f, 80f); foot.enableWordWrapping = true;
            foot.text = "Saved at once. Some settings take effect at the mod's next start: restart the game if one doesn't.";
            var close = NewButton(card, "Close", ButtonGrey, 50f, CloseModSettings);
            var cr = (RectTransform)close.transform; cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(1f, 0f);
            cr.anchoredPosition = new Vector2(-50f, 36f); cr.sizeDelta = new Vector2(300f, 88f);
            _modSettings.SetActive(false);
        }

        private static string _firstSection;   // the section OpenModSettings shows on top (null: the mod's own order)

        internal static void OpenModSettings(ModCatalog.Mod m)
        {
            var cfg = ModConfig(m.Id);
            if (cfg == null || _list == null) return;
            if (_modSettings == null) BuildModSettings();
            _capturing = null; _captureButton = null;
            foreach (Transform c in _modSettingsRows) UnityEngine.Object.Destroy(c.gameObject);
            ModSettingsRefresh.Clear();
            _modSettingsTitle.text = Esc(m.Name ?? m.Id) + "  <size=30><color=#" + ColorUtility.ToHtmlStringRGB(Faded) + ">settings</color></size>";
            var bound = new List<ConfigEntryBase>();
            foreach (var kv in cfg) if (kv.Value != null) bound.Add(kv.Value);
            // the mod's order, not the alphabet's (Red, Green, Blue; not Blue, Green, Red)
            var entries = ModSettingsRules.Ordered(bound, x => x.Definition.Section);
            if (_firstSection != null)
            {
                string first = _firstSection;
                var top = entries.FindAll(e => e.Definition.Section == first);
                entries.RemoveAll(e => e.Definition.Section == first); entries.InsertRange(0, top);
            }
            Watch(cfg);
            string section = null;
            foreach (var e in entries)
            {
                if (e.Definition.Section != section) { section = e.Definition.Section; SectionRow(section); }
                SettingRow(e);
            }
            _modSettings.SetActive(true);
            _modSettings.transform.SetAsLastSibling();
            Canvas.ForceUpdateCanvases(); _modSettingsScroll.verticalNormalizedPosition = 1f;
        }

        /// A mod's settings alone over the main menu, without the Mods screen behind them (the new-game screen's gear).
        internal static bool OpenSettingsOverMenu(string id, string name)
        {
            if (IsOpen || MpScreen.IsOpen || ModConfig(id) == null) return false;
            Open(null, false);
            if (!ListOpen) return false;
            CardAlone(true);
            _firstSection = "World";   // what counts for the world about to be made
            try { OpenModSettings(new ModCatalog.Mod { Id = id, Name = name }); }
            finally { _firstSection = null; }
            _settingsOverMenu = true;
            return true;
        }
        private static bool _settingsOverMenu;
        internal static bool HasModSettings(string id) => ModConfig(id) != null;

        internal static void CloseModSettings()
        {
            if (_settingsOverMenu) { _settingsOverMenu = false; Close(); }
            _capturing = null; _captureButton = null;
            Watch(null);
            if (_modSettings != null) _modSettings.SetActive(false);   // a slider held now saves as it goes (SliderHold)
        }

        /// The open card follows its config: a value changed elsewhere moves its slider, button or text.
        private static void Watch(ConfigFile cfg)
        {
            if (_modSettingsCfg != null) _modSettingsCfg.SettingChanged -= ConfigChanged;
            _modSettingsCfg = cfg;
            if (cfg != null) cfg.SettingChanged += ConfigChanged;
        }

        private static void ConfigChanged(object sender, SettingChangedEventArgs a)
        {
            if (!ModSettingsOpen) return;
            try { foreach (var r in ModSettingsRefresh.ToArray()) r(); }
            catch (Exception ex) { Plugin.Log.LogWarning("mod settings: card not refreshed (" + ex.Message + ")"); }
        }

        private static void SectionRow(string section)
        {
            var row = new GameObject("Section " + section, typeof(RectTransform), typeof(LayoutElement));
            row.transform.SetParent(_modSettingsRows, false);
            row.GetComponent<LayoutElement>().preferredHeight = 64f;
            var t = NewText(row.transform, _paperStyle, 34f, Faded, TextAlignmentOptions.BottomLeft, "Text");
            Stretch(t.transform); t.margin = new Vector4(10f, 0f, 0f, 6f); t.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            t.text = Esc(Words(section));
        }

        private static void SettingRow(ConfigEntryBase e)
        {
            // the card's font has no arrow: "Settings → Revamp" showed as boxes (2026-12-14); ">" would become Esc's "›"
            string help = (e.Description?.Description ?? "").Replace(" → ", " / ").Replace("→", "/");
            var row = new GameObject("Setting " + e.Definition.Key, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            row.transform.SetParent(_modSettingsRows, false);
            var img = row.GetComponent<Image>(); img.color = new Color(0f, 0f, 0f, .05f); img.raycastTarget = false;
            bool readOnly = ModSettingsRules.ReadOnly(e.Description?.Tags);
            float h = string.IsNullOrEmpty(help) ? 86f : help.Length > 95 ? 150f : 118f;
            if (readOnly) h = string.IsNullOrEmpty(help) ? 150f : 190f;   // the value wraps under the label, full width
            row.GetComponent<LayoutElement>().preferredHeight = e.SettingType == typeof(Color) ? Math.Max(h, 156f) : h;   // three sliders
            var rt = (RectTransform)row.transform;
            const float controlW = 420f;

            var label = NewText(rt, _paperStyle, 34f, Ink, TextAlignmentOptions.MidlineLeft, "Label");
            Band(label.rectTransform, 16f, controlW + 40f, 8f, 50f); label.text = Esc(Words(e.Definition.Key)); label.fontStyle = FontStyles.Bold;
            if (readOnly)
            {
                // a status line the mod writes: its value as plain text, wrapped across the row, its help under it
                var v = NewText(rt, _paperStyle, 28f, Ink, TextAlignmentOptions.TopLeft, "Value");
                Band(v.rectTransform, 16f, 16f, 58f, 80f); v.enableWordWrapping = true; v.maxVisibleLines = 2;
                void Put() => v.text = Esc(ModSettingsRules.ReadOnlyText(e.BoxedValue, e.GetSerializedValue));
                Put(); ModSettingsRefresh.Add(Put);
                if (!string.IsNullOrEmpty(help))
                {
                    var d = NewText(rt, _paperStyle, 23f, Body, TextAlignmentOptions.TopLeft, "Help");
                    Band(d.rectTransform, 16f, 16f, 140f, 40f); d.enableWordWrapping = true; d.maxVisibleLines = 1;
                    d.text = Esc(help.Replace('\n', ' '));
                }
                return;
            }
            if (!string.IsNullOrEmpty(help))
            {
                var d = NewText(rt, _paperStyle, 23f, Body, TextAlignmentOptions.TopLeft, "Help");
                Band(d.rectTransform, 16f, controlW + 40f, 58f, 88f); d.enableWordWrapping = true; d.maxVisibleLines = 3;
                d.text = Esc(help.Replace('\n', ' '));
            }
            Control(rt, e, controlW);
        }

        /// The row's control at its right edge, by the setting's type.
        private static void Control(RectTransform rt, ConfigEntryBase e, float w)
        {
            var type = e.SettingType;
            var range = e.Description?.AcceptableValues;
            Button Wide(Action click)
            {
                var b = NewButton(rt, "", ButtonGrey, 34f, click);
                TopRight((RectTransform)b.transform, 16f, 14f, w, 64f); return b;
            }
            if (type == typeof(bool))
            {
                Button b = null; b = Wide(() => { e.BoxedValue = !(bool)e.BoxedValue; Show(); });
                void Show() { bool on = (bool)e.BoxedValue; SetButton(b, on ? "On" : "Off", on ? ButtonGreen : ButtonGrey, true); }
                Show(); ModSettingsRefresh.Add(Show); return;
            }
            if (type == typeof(KeyCode) || type == typeof(KeyboardShortcut))
            {
                Button b = null; b = Wide(() =>
                {
                    foreach (var r in ModSettingsRefresh) r();   // a row that was waiting shows its key again: only one waits
                    _capturing = e; _captureButton = b; SetButton(b, "Press a key…", ButtonOrange, true);
                });
                void Show() { SetButton(b, KeyName(e), ButtonGrey, true); }
                Show(); ModSettingsRefresh.Add(Show); return;
            }
            var choices = Choices(e, range);
            if (choices != null && choices.Count > 0)
            {
                Button b = null; b = Wide(() =>
                {
                    int i = choices.FindIndex(c => Equals(c, e.BoxedValue));
                    e.BoxedValue = choices[(i + 1) % choices.Count]; Show();
                });
                void Show() { SetButton(b, Esc(Words(Convert.ToString(e.BoxedValue, CultureInfo.InvariantCulture))), ButtonGrey, true); }
                Show(); ModSettingsRefresh.Add(Show); return;
            }
            if ((type == typeof(int) || type == typeof(float) || type == typeof(double)) && range != null && Range(range, out double min, out double max))
            {
                // a slider over the range, the value next to it (whole numbers for an int)
                bool whole = type == typeof(int);
                var value = NewText(rt, _paperStyle, 34f, Ink, TextAlignmentOptions.MidlineRight, "Value");
                TopRight(value.rectTransform, 16f, 14f, 104f, 64f); value.fontStyle = FontStyles.Bold;
                var save = Saver(e);
                var slider = NewSlider(rt, "Slider", (float)min, (float)max, whole, Faded, save);
                TopRight((RectTransform)slider.transform, 16f + 116f, 14f, w - 116f, 64f);
                double Now() => Convert.ToDouble(e.BoxedValue, CultureInfo.InvariantCulture);
                slider.onValueChanged.AddListener(v =>
                {
                    double d = ModSettingsRules.Snap(v, min, max, whole);
                    object boxed = whole ? (object)(int)d : type == typeof(float) ? (object)(float)d : d;
                    if (!Equals(boxed, e.BoxedValue)) save.Write(() => e.BoxedValue = boxed, Input.GetMouseButton(0));
                    value.text = ModSettingsRules.Readout(Now(), min, max, whole);
                });
                void Show() { double v = Now(); slider.SetValueWithoutNotify((float)v); value.text = ModSettingsRules.Readout(v, min, max, whole); }
                // the number clicked: typed exactly (clamped; not to the slider's steps), saved once
                TypeOver(rt, value, whole, () => e.GetSerializedValue(), text =>
                {
                    if (!ModSettingsRules.Typed(text, min, max, whole, out double d)) return false;
                    object boxed = whole ? (object)(int)d : type == typeof(float) ? (object)(float)d : d;
                    if (!Equals(boxed, e.BoxedValue)) e.BoxedValue = boxed;
                    return true;
                }, e, Show);
                Show(); ModSettingsRefresh.Add(Show); return;
            }
            if (type == typeof(Color))
            {
                // R, G, B sliders (0-255), a swatch and its hex; the stored alpha is kept
                var save = Saver(e);
                var frame = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
                frame.transform.SetParent(rt, false); frame.GetComponent<Image>().color = Ink; frame.GetComponent<Image>().raycastTarget = false;
                TopRight((RectTransform)frame.transform, 16f + w - 76f, 16f, 76f, 76f);
                var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                fill.transform.SetParent(frame.transform, false); Stretch(fill.transform); fill.raycastTarget = false;
                ((RectTransform)fill.transform).offsetMin = new Vector2(3f, 3f); ((RectTransform)fill.transform).offsetMax = new Vector2(-3f, -3f);
                var hex = NewText(rt, _paperStyle, 22f, Faded, TextAlignmentOptions.Center, "Value");
                TopRight(hex.rectTransform, 16f + w - 90f, 96f, 104f, 32f);
                var sliders = new Slider[3]; var numbers = new TextMeshProUGUI[3];
                string[] names = { "R", "G", "B" };
                Color[] tints = { ButtonRed, ButtonGreen, new Color32(0x4F, 0x7F, 0xC8, 0xFF) };
                for (int i = 0; i < 3; i++)
                {
                    int ch = i; float top = 8f + i * 46f;
                    var n = NewText(rt, _paperStyle, 26f, Faded, TextAlignmentOptions.MidlineLeft, "Label " + names[i]);
                    TopRight(n.rectTransform, 16f + w - 128f, top, 30f, 42f); n.fontStyle = FontStyles.Bold; n.text = names[i];
                    sliders[i] = NewSlider(rt, "Slider " + names[i], 0f, 255f, true, tints[i], save);
                    TopRight((RectTransform)sliders[i].transform, 16f + 64f, top, w - 64f - 136f, 42f);
                    numbers[i] = NewText(rt, _paperStyle, 26f, Ink, TextAlignmentOptions.MidlineRight, "Number " + names[i]);
                    TopRight(numbers[i].rectTransform, 16f, top, 56f, 42f);
                    sliders[i].onValueChanged.AddListener(v =>
                    {
                        var c = (Color)e.BoxedValue; int now = ModSettingsRules.Channel(c[ch]), to = (int)Math.Round(v);
                        if (now != to) { c[ch] = to / 255f; save.Write(() => e.BoxedValue = c, Input.GetMouseButton(0)); }
                        Show();
                    });
                    TypeOver(rt, numbers[i], true, () => numbers[ch].text, text =>
                    {
                        if (!ModSettingsRules.Typed(text, 0, 255, true, out double d)) return false;
                        var c = (Color)e.BoxedValue;
                        if (ModSettingsRules.Channel(c[ch]) != (int)d) { c[ch] = (float)d / 255f; e.BoxedValue = c; }
                        return true;
                    }, e, () => Show());
                }
                void Show()
                {
                    var c = (Color)e.BoxedValue; var rgb = new int[3];
                    for (int i = 0; i < 3; i++)
                    {
                        rgb[i] = ModSettingsRules.Channel(c[i]);
                        sliders[i].SetValueWithoutNotify(rgb[i]); numbers[i].text = rgb[i].ToString(CultureInfo.InvariantCulture);
                    }
                    fill.color = new Color(c.r, c.g, c.b, 1f); hex.text = ModSettingsRules.Hex(rgb[0], rgb[1], rgb[2]);
                }
                Show(); ModSettingsRefresh.Add(Show); return;
            }
            if (type == typeof(string) || type == typeof(int) || type == typeof(float) || type == typeof(double))
            {
                var field = UnityEngine.Object.Instantiate(_search.gameObject, rt, false).GetComponent<TMP_InputField>();
                field.name = "Value"; Quiet(field.gameObject);
                field.onValueChanged = new TMP_InputField.OnChangeEvent(); field.onEndEdit = new TMP_InputField.SubmitEvent();
                field.onSubmit = new TMP_InputField.SubmitEvent(); field.onSelect = new TMP_InputField.SelectionEvent();
                field.onDeselect = new TMP_InputField.SelectionEvent();
                field.characterLimit = 300;
                if (field.placeholder is TMP_Text ph) ph.text = "";
                TopRight((RectTransform)field.transform, 16f, 14f, w, 64f);
                void Put() => field.SetTextWithoutNotify(e.GetSerializedValue());
                field.onEndEdit.AddListener(text =>
                {
                    try { e.SetSerializedValue(text); }
                    catch (Exception ex) { Plugin.Log.LogWarning($"mod settings: {e.Definition}: '{text}' not taken ({ex.Message})"); }
                    Put();
                });
                Put(); ModSettingsRefresh.Add(() => { if (!field.isFocused) Put(); });   // a change elsewhere, not under the typing
                return;
            }
            // a kind the card can't change (a vector, a mod's own type): its value, and where to change it
            var shown = NewText(rt, _paperStyle, 26f, Faded, TextAlignmentOptions.MidlineRight, "Value");
            TopRight(shown.rectTransform, 16f, 14f, w, 64f);
            shown.text = Esc(e.GetSerializedValue()) + "\n<size=20>change it in BepInEx/config</size>";
        }

        /// Test (bridge `mods settings [press=<key>:<label>] [slide=<key>[.R|.G|.B]:<value>[:held]] [type=<key>[.R|.G|.B]:<text>[:open]]`):
        /// the open card's rows (label = control's text), after pressing a row's button, moving its slider (held: a drag
        /// still going on, ended by a later slide=<key>:end) or clicking a slider's number and typing into it (Enter; open:
        /// left being typed in) as a player would. Null when the card is closed.
        internal static string SettingsView(string press, string slide = null, string typed = null)
        {
            if (!ModSettingsOpen) return null;
            if (typed != null)
            {
                var p = typed.Split(':');
                string key = p[0], which = "Value";
                int dot = key.LastIndexOf('.');
                if (dot > 0) { which = "Number " + key.Substring(dot + 1); key = key.Substring(0, dot); }
                var row = p.Length >= 2 ? _modSettingsRows.Find("Setting " + key) : null;
                var click = row != null ? row.Find(which)?.GetComponent<NumberClick>() : null;
                if (click == null) return "no number to type into " + typed;
                click.OnPointerClick(null);
                var field = row.Find("Edit")?.GetComponent<TMP_InputField>();
                if (field == null) return "no field after the click " + typed;
                field.text = p[1];
                if (!(p.Length > 2 && p[2] == "open")) field.onEndEdit.Invoke(field.text);
            }
            if (slide != null)
            {
                var p = slide.Split(':');
                string key = p[0], which = "Slider";
                int dot = key.LastIndexOf('.');
                if (dot > 0) { which = "Slider " + key.Substring(dot + 1); key = key.Substring(0, dot); }
                var s = p.Length >= 2 ? _modSettingsRows.Find("Setting " + key + "/" + which)?.GetComponent<Slider>() : null;
                if (s == null) return "no slider " + slide;
                var hold = s.GetComponent<SliderHold>();
                if (p[1] == "end") hold.OnPointerUp(null);
                else if (float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float to))
                {
                    if (p.Length > 2 && p[2] == "held") hold.OnPointerDown(null);
                    s.value = to;
                }
                else return "not a number " + slide;
            }
            if (press != null)
            {
                int at = press.LastIndexOf(':');
                var row = at > 0 ? _modSettingsRows.Find("Setting " + press.Substring(0, at)) : null;
                Button hit = null;
                if (row != null)
                    foreach (var b in row.GetComponentsInChildren<Button>(true))
                        if (b.GetComponentInChildren<TextMeshProUGUI>(true).text == press.Substring(at + 1)) hit = b;
                if (hit == null) return "no button " + press;
                if (!hit.interactable) return "button " + press + " can't be pressed now";
                hit.onClick.Invoke();
            }
            var rows = new List<string> { _modSettingsTitle.text };
            for (int i = 0; i < _modSettingsRows.childCount; i++)
            {
                var r = _modSettingsRows.GetChild(i);
                var parts = new List<string>();
                foreach (var t in r.GetComponentsInChildren<TextMeshProUGUI>(true))
                    if (t.gameObject.activeInHierarchy && t.enabled && !string.IsNullOrEmpty(t.text) && t.name != "Help") parts.Add(t.text);
                foreach (var f in r.GetComponentsInChildren<TMP_InputField>(true)) if (f.gameObject.activeInHierarchy) parts.Add("[" + f.text + "]");
                rows.Add(r.name + " :: " + string.Join(" | ", parts));
            }
            return string.Join("\n", rows);
        }

        /// The values a choice setting cycles through: an enum's, or the setting's list of acceptable values.
        private static List<object> Choices(ConfigEntryBase e, AcceptableValueBase range)
        {
            if (range != null)
            {
                var p = range.GetType().GetProperty("AcceptableValues");
                if (p?.GetValue(range) is Array values) { var l = new List<object>(); foreach (var v in values) l.Add(v); return l; }
            }
            if (e.SettingType.IsEnum && !e.SettingType.IsDefined(typeof(FlagsAttribute), false))
            {
                var l = new List<object>(); foreach (var v in Enum.GetValues(e.SettingType)) if (!l.Contains(v)) l.Add(v); return l;
            }
            return null;
        }

        /// A slider on the paper: a track, its filled part in `tint`, an ink handle. Its writes go through `save`.
        private static Slider NewSlider(Transform parent, string name, float min, float max, bool whole, Color tint, HeldSave save)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<SliderHold>().Save = save;
            RectTransform Part(Transform under, string n, Color c, bool hits)
            {
                var p = new GameObject(n, typeof(RectTransform), typeof(Image));
                p.transform.SetParent(under, false);
                var img = p.GetComponent<Image>(); img.color = c; img.raycastTarget = hits;
                return (RectTransform)p.transform;
            }
            RectTransform Area(string n, float inset)
            {
                var a = (RectTransform)new GameObject(n, typeof(RectTransform)).transform;
                a.SetParent(go.transform, false); a.anchorMin = new Vector2(0f, .5f); a.anchorMax = new Vector2(1f, .5f);
                a.offsetMin = new Vector2(10f, -inset); a.offsetMax = new Vector2(-10f, inset); return a;
            }
            Stretch(Part(go.transform, "Track", new Color(0f, 0f, 0f, 0.001f), true));   // the whole height takes the click
            var groove = Part(go.transform, "Groove", new Color(0f, 0f, 0f, .16f), false);
            groove.anchorMin = new Vector2(0f, .5f); groove.anchorMax = new Vector2(1f, .5f); groove.offsetMin = new Vector2(0f, -6f); groove.offsetMax = new Vector2(0f, 6f);
            var fill = Part(Area("Fill Area", 6f), "Fill", tint, false);
            fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(0f, 1f); fill.offsetMin = new Vector2(-10f, 0f); fill.offsetMax = Vector2.zero;
            var handle = Part(Area("Handle Slide Area", 18f), "Handle", Ink, true);
            handle.anchorMin = Vector2.zero; handle.anchorMax = new Vector2(0f, 1f); handle.sizeDelta = new Vector2(16f, 0f);
            var s = go.AddComponent<Slider>();
            s.fillRect = fill; s.handleRect = handle; s.targetGraphic = handle.GetComponent<Image>();
            s.direction = Slider.Direction.LeftToRight; s.navigation = new Navigation { mode = Navigation.Mode.None };
            s.minValue = min; s.maxValue = max; s.wholeNumbers = whole;
            return s;
        }

        /// A slider's number that can be typed: a click puts a field over it ("Edit"; the number keeps its name), Enter or a
        /// click elsewhere hands the text to `take` (false: not a number, a warning, the number as it was). Underlined
        /// under the pointer, so it shows it can be clicked.
        private static void TypeOver(RectTransform rt, TextMeshProUGUI shown, bool whole, Func<string> start, Func<string, bool> take, ConfigEntryBase e, Action show)
        {
            shown.raycastTarget = true;
            var click = shown.gameObject.AddComponent<NumberClick>();
            click.Hover = on => shown.fontStyle = on ? shown.fontStyle | FontStyles.Underline : shown.fontStyle & ~FontStyles.Underline;
            click.Do = () =>
            {
                if (rt.Find("Edit") != null) return;
                var field = UnityEngine.Object.Instantiate(_search.gameObject, rt, false).GetComponent<TMP_InputField>();
                field.name = "Edit"; Quiet(field.gameObject);
                field.onValueChanged = new TMP_InputField.OnChangeEvent(); field.onEndEdit = new TMP_InputField.SubmitEvent();
                field.onSubmit = new TMP_InputField.SubmitEvent(); field.onSelect = new TMP_InputField.SelectionEvent();
                field.onDeselect = new TMP_InputField.SelectionEvent();
                field.characterLimit = 24; field.contentType = whole ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.DecimalNumber;
                if (field.placeholder is TMP_Text ph) ph.text = "";
                var r = (RectTransform)field.transform; var s = shown.rectTransform;
                r.anchorMin = s.anchorMin; r.anchorMax = s.anchorMax; r.pivot = s.pivot; r.anchoredPosition = s.anchoredPosition; r.sizeDelta = s.sizeDelta + new Vector2(16f, 0f);
                if (field.textComponent != null) { field.textComponent.enableAutoSizing = false; field.textComponent.fontSize = Math.Min(shown.fontSize, s.sizeDelta.y * .55f); field.textComponent.alignment = TextAlignmentOptions.MidlineRight; }
                field.SetTextWithoutNotify(start());
                shown.enabled = false;
                bool done = false;
                field.onEndEdit.AddListener(text =>
                {
                    if (done) return; done = true;
                    try { if (!take(text)) Plugin.Log.LogWarning($"mod settings: {e.Definition}: '{text}' not taken (not a number)"); }
                    catch (Exception ex) { Plugin.Log.LogWarning($"mod settings: {e.Definition}: '{text}' not taken ({ex.Message})"); }
                    shown.enabled = true; show();
                    field.name = "Edit (closed)";   // gone at the frame's end; a click before then opens a new one
                    field.gameObject.SetActive(false); UnityEngine.Object.Destroy(field.gameObject);
                });
                field.Select(); field.ActivateInputField();
            };
        }

        /// A click on a slider's number (TypeOver), and the pointer over it.
        private sealed class NumberClick : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            internal Action Do; internal Action<bool> Hover;
            public void OnPointerClick(PointerEventData _) => Do?.Invoke();
            public void OnPointerEnter(PointerEventData _) => Hover?.Invoke(true);
            public void OnPointerExit(PointerEventData _) => Hover?.Invoke(false);
        }

        /// A field on the open card being typed in: the game takes no keys then (ModsScreen.List.cs SearchTyping).
        internal static bool SettingsTyping
        {
            get
            {
                if (!ModSettingsOpen || EventSystem.current == null) return false;
                var go = EventSystem.current.currentSelectedGameObject;
                var f = go != null ? go.GetComponent<TMP_InputField>() : null;
                return f != null && f.isFocused && f.transform.IsChildOf(_modSettings.transform);
            }
        }

        /// One row's slider saving: BepInEx's save-on-set off during a drag, the file saved once at its end.
        private static HeldSave Saver(ConfigEntryBase e)
        {
            var cfg = e.ConfigFile;
            return new HeldSave(() => cfg.SaveOnConfigSet, on => cfg.SaveOnConfigSet = on, () =>
            {
                try { cfg.Save(); } catch (Exception ex) { Plugin.Log.LogWarning($"mod settings: {e.Definition}: not saved ({ex.Message})"); }
            });
        }

        /// A slider's drag: the pointer down holds its writes, up saves them; a card closed (or made again) in the middle
        /// of a drag saves too, and so does anything written with no pointer down.
        private sealed class SliderHold : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
        {
            internal HeldSave Save;
            public void OnPointerDown(PointerEventData _) { if (Save != null) Save.Held = true; }
            public void OnPointerUp(PointerEventData _) => Save?.End();
            private void LateUpdate() { if (Save != null && Save.Dirty && !Save.Held && !Input.GetMouseButton(0)) Save.End(); }
            private void OnDisable() => Save?.End();
        }

        /// A setting's range (AcceptableValueRange<T>: MinValue and MaxValue).
        private static bool Range(AcceptableValueBase range, out double min, out double max)
        {
            min = max = 0;
            var t = range.GetType();
            var lo = t.GetProperty("MinValue")?.GetValue(range); var hi = t.GetProperty("MaxValue")?.GetValue(range);
            if (lo == null || hi == null) return false;
            min = Convert.ToDouble(lo, CultureInfo.InvariantCulture); max = Convert.ToDouble(hi, CultureInfo.InvariantCulture);
            return max > min;
        }

        private static string KeyName(ConfigEntryBase e)
        {
            if (e.BoxedValue is KeyboardShortcut s) return s.MainKey == KeyCode.None ? "None" : s.ToString();
            var k = (KeyCode)e.BoxedValue;
            return k == KeyCode.None ? "None" : k == KeyCode.Equals ? "=" : k == KeyCode.Minus ? "-" : Words(k.ToString());
        }

        /// "ZoomIn" -> "Zoom in", "MaxHeight" -> "Max height", "PhosphorPicture" -> "Phosphor picture" (a key is words run together).
        internal static string Words(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            var w = Regex.Replace(s.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
            var parts = w.Split(' ');
            for (int i = 1; i < parts.Length; i++)
                if (parts[i].Length > 1 && char.IsUpper(parts[i][0]) && !char.IsUpper(parts[i][1])) parts[i] = char.ToLowerInvariant(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }

        /// Waits for the key a key row asks for: the next key pressed (Escape: leave it as it was; Backspace: none).
        private sealed class KeyCapture : MonoBehaviour
        {
            private void Update()
            {
                if (_capturing == null || !Input.anyKeyDown) return;
                var e = _capturing;
                KeyCode got = KeyCode.None; bool any = false;
                foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
                {
                    if (k == KeyCode.None || k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) continue;   // the click that asked
                    if (Input.GetKeyDown(k)) { got = k; any = true; break; }
                }
                if (!any) return;
                _capturing = null;
                if (got != KeyCode.Escape)
                {
                    if (got == KeyCode.Backspace) got = KeyCode.None;
                    if (e.SettingType == typeof(KeyboardShortcut)) e.BoxedValue = new KeyboardShortcut(got);
                    else e.BoxedValue = got;
                }
                _captureButton = null;
                foreach (var r in ModSettingsRefresh) r();
            }
        }
    }
}
