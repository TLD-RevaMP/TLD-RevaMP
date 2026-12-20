using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TLDRevamp.Net;

// A mod's settings card (src/TLDRevamp/Net/ModsScreen.Settings.cs): the mod's own order, a slider's numbers, one file
// write per drag (ModSettingsRules.cs), and the card's source: ranged numbers and colours drawn as sliders, the config
// followed while the card is open, and the names add-ons patch or read kept. Run from the checkout root (or pass it).
sealed class RoField { public bool ReadOnly; }
sealed class RoProp { public bool ReadOnly { get; set; } }
sealed class RoNullable { public bool? ReadOnly; }
sealed class RoThrows { public bool ReadOnly => throw new InvalidOperationException("no"); }

static class ModSettingsCardTest
{
    static int fails;
    static void Check(string name, bool ok, string detail = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok || detail == "" ? "" : "  (" + detail + ")")); if (!ok) fails++; }

    /// A config file as HeldSave sees it: its save-on-set switch and its saves.
    sealed class FakeConfig
    {
        internal bool Auto = true; internal int Saves; internal readonly List<bool> AutoAtSet = new List<bool>();
        internal HeldSave Saver() => new HeldSave(() => Auto, on => Auto = on, () => Saves++);
        internal Action Set() => () => AutoAtSet.Add(Auto);
    }

    static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();

        // ---- read-only rows: BepInEx ConfigurationManager's ReadOnly tag (field or property, bool or bool?)
        Check("read-only: a tag with ReadOnly = true", ModSettingsRules.ReadOnly(new object[] { "x", new RoField { ReadOnly = true } }));
        Check("read-only: a property, and a nullable", ModSettingsRules.ReadOnly(new object[] { new RoProp { ReadOnly = true } }) && ModSettingsRules.ReadOnly(new object[] { new RoNullable { ReadOnly = true } }));
        Check("read-only: false, null, missing or none", !ModSettingsRules.ReadOnly(new object[] { new RoField { ReadOnly = false }, new RoNullable(), null, 3 }) && !ModSettingsRules.ReadOnly(null) && !ModSettingsRules.ReadOnly(new object[0]));
        Check("read-only: a throwing tag doesn't break the card", !ModSettingsRules.ReadOnly(new object[] { new RoThrows() }));
        Check("read-only text: a string as it is, not escaped for the file", ModSettingsRules.ReadOnlyText("ready (Homebrew Radio's ffmpeg) \\ \"x\"", () => "escaped") == "ready (Homebrew Radio's ffmpeg) \\ \"x\"");
        Check("read-only text: anything else as the file writes it", ModSettingsRules.ReadOnlyText(3, () => "3") == "3" && ModSettingsRules.ReadOnlyText(null, () => null) == "");

        // ---- order: the mod's own (Bind order), each section where it first appears
        var bound = new[] { ("Streetlight", "Enabled"), ("Streetlight", "Red"), ("Streetlight", "Green"), ("Streetlight", "Blue") };
        string Keys(IEnumerable<(string s, string k)> l) => string.Join(",", l.Select(x => x.k));
        Check("Red, Green, Blue stay in their Bind order (not Blue, Green, Red)", Keys(ModSettingsRules.Ordered(bound, x => x.Item1)) == "Enabled,Red,Green,Blue");
        var mixed = new[] { ("Zoom", "In"), ("Audio", "Volume"), ("Zoom", "Out"), ("Audio", "Mute"), ("Misc", "Z"), ("Misc", "A") };
        var ordered = ModSettingsRules.Ordered(mixed, x => x.Item1);
        Check("sections in order of first appearance, keys kept together in Bind order",
            string.Join(",", ordered.Select(x => x.Item1 + "." + x.Item2)) == "Zoom.In,Zoom.Out,Audio.Volume,Audio.Mute,Misc.Z,Misc.A");
        Check("a null section is a section of its own", ModSettingsRules.Ordered(new[] { ((string)null, "A"), ("S", "B"), (null, "C") }, x => x.Item1).Select(x => x.Item2).SequenceEqual(new[] { "A", "C", "B" }));
        Check("nothing bound: nothing shown", ModSettingsRules.Ordered(new (string, string)[0], x => x.Item1).Count == 0);

        // ---- a slider's numbers
        Check("int slider: whole numbers, clamped", ModSettingsRules.Snap(41.6, 0, 100, true) == 42 && ModSettingsRules.Snap(-3, 0, 100, true) == 0 && ModSettingsRules.Snap(250, 0, 255, true) == 250 && ModSettingsRules.Snap(300, 0, 255, true) == 255);
        Check("small float range: two decimals", ModSettingsRules.Snap(0.3456, 0, 1, false) == 0.35 && ModSettingsRules.Snap(1.7, 0, 1, false) == 1);
        Check("wide float range: one decimal", ModSettingsRules.Snap(12.345, 0, 50, false) == 12.3);
        Check("readouts: int whole, small range 0.00, wide range 0.#",
            ModSettingsRules.Readout(42, 0, 100, true) == "42" && ModSettingsRules.Readout(0.5, 0, 1, false) == "0.50" && ModSettingsRules.Readout(12.3, 0, 50, false) == "12.3" && ModSettingsRules.Readout(12, 0, 50, false) == "12",
            ModSettingsRules.Readout(0.5, 0, 1, false) + " " + ModSettingsRules.Readout(12.3, 0, 50, false));

        Check("readouts show a typed value's extra digits (0.123, 12.345), none added", ModSettingsRules.Readout(0.123, 0, 1, false) == "0.123" && ModSettingsRules.Readout(12.345, 0, 50, false) == "12.345" && ModSettingsRules.Readout(0.1f, 0, 1, false) == "0.10",
            ModSettingsRules.Readout(0.123, 0, 1, false) + " " + ModSettingsRules.Readout(12.345, 0, 50, false) + " " + ModSettingsRules.Readout(0.1f, 0, 1, false));

        // ---- a typed value (the slider's number clicked)
        double Typed(string t, double lo, double hi, bool whole) => ModSettingsRules.Typed(t, lo, hi, whole, out double v) ? v : double.NaN;
        Check("typed float: taken as typed, not snapped to the slider's 0.01", Typed("0.123", 0, 1, false) == 0.123 && Typed(" 0.5 ", 0, 1, false) == 0.5);
        Check("typed float on a wide range: not snapped to 0.1 (1234.567 of 0-10000)", Typed("1234.567", 0, 10000, false) == 1234.567);
        Check("typed int: a whole number (7.6 -> 8, 7.4 -> 7)", Typed("7.6", 0, 10, true) == 8 && Typed("7.4", 0, 10, true) == 7 && Typed("7", 0, 10, true) == 7);
        Check("typed values are clamped to the range", Typed("12", 0, 10, true) == 10 && Typed("-3", 0, 10, true) == 0 && Typed("2.5", 0, 1, false) == 1 && Typed("-0.5", -1, 1, false) == -0.5);
        Check("a comma decimal is taken (0,25)", Typed("0,25", 0, 1, false) == 0.25);
        Check("exponents are numbers too (1e3 of 0-10000)", Typed("1e3", 0, 10000, false) == 1000);
        Check("not a number: refused (text, empty, NaN, infinity, 1,000.5)", new[] { "abc", "", "   ", null, "NaN", "Infinity", "1,000.5", "1.2.3" }.All(t => double.IsNaN(Typed(t, 0, 10000, false))));
        Check("RGB numbers: 0-255 whole, clamped", Typed("300", 0, 255, true) == 255 && Typed("127.5", 0, 255, true) == 128 && Typed("-1", 0, 255, true) == 0);

        // ---- colours
        Check("channel: 0..1 as 0..255, clamped", ModSettingsRules.Channel(231 / 255f) == 231 && ModSettingsRules.Channel(0f) == 0 && ModSettingsRules.Channel(1f) == 255 && ModSettingsRules.Channel(1.5f) == 255 && ModSettingsRules.Channel(-1f) == 0);
        Check("every 0-255 value comes back the same through a float", Enumerable.Range(0, 256).All(i => ModSettingsRules.Channel(i / 255f) == i));
        Check("hex: #RRGGBB, upper case", ModSettingsRules.Hex(231, 217, 171) == "#E7D9AB" && ModSettingsRules.Hex(0, 9, 255) == "#0009FF");

        // ---- one save per drag
        var c = new FakeConfig(); var s = c.Saver();
        s.Write(c.Set(), false);
        Check("a click (no drag): saved at once, once", c.Saves == 1 && !s.Dirty);
        Check("each write is made with save-on-set off, and it is put back", c.AutoAtSet.All(a => !a) && c.Auto);

        c = new FakeConfig(); s = c.Saver();
        s.Held = true;
        for (int i = 0; i < 20; i++) s.Write(c.Set(), true);
        Check("a drag: 20 steps, the file not written", c.Saves == 0 && s.Dirty && c.Auto && c.AutoAtSet.Count == 20 && c.AutoAtSet.All(a => !a));
        s.End();
        Check("the drag's end writes it once", c.Saves == 1 && !s.Held && !s.Dirty);
        s.End();
        Check("a second end (pointer up, then the card closing) writes nothing more", c.Saves == 1);

        c = new FakeConfig(); s = c.Saver();
        s.Write(c.Set(), true);
        Check("pointer down before the slider knew it (held by the mouse alone): not written yet", c.Saves == 0 && s.Dirty);
        s.End();
        Check("...and written once at the end", c.Saves == 1);

        c = new FakeConfig(); s = c.Saver();
        s.Held = true; s.Write(c.Set(), true); s.Write(c.Set(), true);
        s.End();   // what SliderHold.OnDisable does when the card is closed mid-drag
        Check("a drag cut short by closing the card still saves", c.Saves == 1);

        c = new FakeConfig(); s = c.Saver(); s.Held = true; s.End();
        Check("a press that changed nothing writes nothing", c.Saves == 0);

        c = new FakeConfig { Auto = false }; s = c.Saver();
        s.Write(c.Set(), false); s.Held = true; s.Write(c.Set(), true); s.End();
        Check("a mod that turned save-on-set off itself: never saved for, and it stays off", c.Saves == 0 && !c.Auto);

        c = new FakeConfig(); s = c.Saver();
        bool threw = false;
        try { s.Write(() => throw new InvalidOperationException("mod's handler"), false); } catch (InvalidOperationException) { threw = true; }
        Check("a write that throws still puts save-on-set back", threw && c.Auto);

        // ---- the card's source
        string path = Path.Combine(root, "src", "TLDRevamp", "Net", "ModsScreen.Settings.cs");
        string src = File.ReadAllText(path).Replace("\r\n", "\n");
        string Block(string from, string to)
        {
            int a = src.IndexOf(from, StringComparison.Ordinal); if (a < 0) return "";
            int b = src.IndexOf(to, a + from.Length, StringComparison.Ordinal); return b < 0 ? src.Substring(a) : src.Substring(a, b - a);
        }
        string open = Block("internal static void OpenModSettings(", "internal static void CloseModSettings(");
        string close = Block("internal static void CloseModSettings(", "private static void Watch(");
        string control = Block("private static void Control(", "internal static string SettingsView(");
        string ranged = Block("&& range != null && Range(range, out double min, out double max))", "if (type == typeof(Color))");
        string colour = Block("if (type == typeof(Color))", "if (type == typeof(string)");

        // names Streetlight Color 0.2.0 (a catalog add-on) patches or reads
        Check("Control(rt, e, w) keeps its name and parameters", src.Contains("private static void Control(RectTransform rt, ConfigEntryBase e, float w)"));
        Check("OpenModSettings(ModCatalog.Mod m) and CloseModSettings() keep their names", src.Contains("internal static void OpenModSettings(ModCatalog.Mod m)") && src.Contains("internal static void CloseModSettings()"));
        Check("_modSettingsRows and _modSettingsTitle keep their names and types",
            src.Contains("private static RectTransform _modSettingsRows;") && src.Contains("private static TextMeshProUGUI _modSettingsTitle;"));
        Check("rows are \"Section <name>\" and \"Setting <key>\" with \"Label\" and \"Value\" children",
            src.Contains("new GameObject(\"Section \" + section") && src.Contains("new GameObject(\"Setting \" + e.Definition.Key") &&
            src.Contains("TextAlignmentOptions.MidlineLeft, \"Label\")") && Regex.Matches(control, "\"Value\"").Count >= 4);
        Check("SettingRow still hands each row to Control(rt, e, controlW)", src.Contains("Control(rt, e, controlW);"));

        // order
        Check("OpenModSettings keeps the mod's order (no alphabetical sort)",
            open.Contains("ModSettingsRules.Ordered(") && !open.Contains(".Sort(") && !open.Contains("CompareOrdinal"));

        // ranged numbers
        Check("a ranged number is a slider over its range, whole numbers for an int",
            ranged.Contains("NewSlider(rt, \"Slider\", (float)min, (float)max, whole,") && ranged.Contains("bool whole = type == typeof(int);"));
        Check("no -/+ stepper left", !control.Contains("NewButton(rt, \"−\"") && !control.Contains("NewButton(rt, \"+\""));
        Check("the slider writes through the drag saver", ranged.Contains("save.Write(") && ranged.Contains("Input.GetMouseButton(0)"));
        Check("a value changed elsewhere moves the slider (Show in the refresh list, no notify)",
            ranged.Contains("ModSettingsRefresh.Add(Show)") && ranged.Contains("slider.SetValueWithoutNotify("));

        Check("a ranged number's value can be clicked and typed exactly (ModSettingsRules.Typed, saved once with a plain set)",
            ranged.Contains("TypeOver(rt, value, whole,") && ranged.Contains("ModSettingsRules.Typed(text, min, max, whole, out double d)") && ranged.Contains("e.BoxedValue = boxed;"));
        string typeOver = Block("private static void TypeOver(", "private sealed class NumberClick");
        Check("the typed field is a new \"Edit\" child; the number keeps its \"Value\" name and comes back after",
            typeOver.Contains("field.name = \"Edit\"") && typeOver.Contains("shown.enabled = false") && typeOver.Contains("shown.enabled = true; show();") && !typeOver.Contains(".name = \"Value\""));
        Check("text that is not a number: the text rows' \"not taken\" warning, the number as it was",
            typeOver.Contains("not taken (not a number)") && typeOver.Contains("Plugin.Log.LogWarning"));
        Check("the game takes no keys while a card field is typed in", src.Contains("internal static bool SettingsTyping") &&
            File.ReadAllText(Path.Combine(root, "src", "TLDRevamp", "Net", "ModsScreen.List.cs")).Contains("|| SettingsTyping) __result = true;"));

        // colours
        Check("R, G, B numbers can be typed too (0-255)", colour.Contains("TypeOver(rt, numbers[i], true,") && colour.Contains("ModSettingsRules.Typed(text, 0, 255, true, out double d)"));
        Check("a Color setting gets R, G, B sliders 0-255, a swatch and its hex",
            colour.Contains("\"R\", \"G\", \"B\"") && colour.Contains("NewSlider(rt, \"Slider \" + names[i], 0f, 255f, true,") &&
            colour.Contains("\"Swatch\"") && colour.Contains("ModSettingsRules.Hex(") && colour.Contains("ModSettingsRefresh.Add(Show)"));
        Check("a colour change keeps the stored alpha (only the moved channel is set)", colour.Contains("c[ch] = to / 255f;") && !colour.Contains(".a ="));
        Check("colour rows are tall enough for three sliders", src.Contains("e.SettingType == typeof(Color) ? Math.Max(h, 156f)"));
        Check("a colour is no longer sent to BepInEx/config", !Block("// a kind the card can't change", "}").Contains("colour"));

        // saving and following the config
        Check("the saver switches BepInEx's SaveOnConfigSet and saves the file once", src.Contains("cfg.SaveOnConfigSet = on") && src.Contains("cfg.Save()"));
        Check("a drag ends on pointer up, and on the card closing mid-drag (OnDisable)",
            src.Contains("public void OnPointerUp(PointerEventData _) => Save?.End();") && src.Contains("private void OnDisable() => Save?.End();"));
        Check("the open card follows its config's SettingChanged; closing stops it",
            open.Contains("Watch(cfg);") && close.Contains("Watch(null);") && src.Contains("cfg.SettingChanged += ConfigChanged") && src.Contains("_modSettingsCfg.SettingChanged -= ConfigChanged"));
        Check("a refresh doesn't overwrite a text field being typed in", src.Contains("if (!field.isFocused) Put();"));

        // the bridge can move a slider as a player would
        string bridge = File.ReadAllText(Path.Combine(root, "src", "TLDRevamp.Dev", "Net", "ModBrowser.cs"));
        Check("bridge `mods settings <plugin id>` doesn't take the card's one-word commands (press=, slide=, type=, open=, close)",
            bridge.Contains("parts[0] == \"settings\" && parts[1].IndexOf('=') < 0 && parts[1] != \"close\""));
        Check("bridge `mods settings slide=` and `type=` reach SettingsView", bridge.Contains("slide = p.Substring(6)") && bridge.Contains("typed = p.Substring(5)") && bridge.Contains("ModsScreen.SettingsView(press, slide, typed)"));

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
