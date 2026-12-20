using System;
using System.Collections.Generic;
using System.Globalization;

namespace TLDRevamp.Net
{
    /// The mod settings card's rules that need no game (ModsScreen.Settings.cs; tools/unit/ModSettingsCardTest).
    internal static class ModSettingsRules
    {
        /// The mod's own order: its config's (Config.Bind order), each section where it first appears.
        internal static List<T> Ordered<T>(IEnumerable<T> entries, Func<T, string> section)
        {
            var sections = new List<string>(); var by = new Dictionary<string, List<T>>();
            foreach (var e in entries)
            {
                string s = section(e) ?? "";
                if (!by.TryGetValue(s, out var l)) { by[s] = l = new List<T>(); sections.Add(s); }
                l.Add(e);
            }
            var all = new List<T>();
            foreach (var s in sections) all.AddRange(by[s]);
            return all;
        }

        /// A setting shown, not changed: one of its tags has a public bool ReadOnly (field or property) that is true. That is
        /// BepInEx ConfigurationManager's convention (a ConfigurationManagerAttributes class the mod declares itself), so
        /// mods mark status lines the same way for both. Never throws on a strange tag.
        internal static bool ReadOnly(object[] tags)
        {
            if (tags == null) return false;
            foreach (var t in tags)
            {
                if (t == null) continue;
                try
                {
                    var ty = t.GetType();
                    var f = ty.GetField("ReadOnly");
                    if (f != null && f.FieldType == typeof(bool?) ? (bool?)f.GetValue(t) == true : f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(t)) return true;
                    var p = ty.GetProperty("ReadOnly");
                    if (p != null && p.GetIndexParameters().Length == 0 && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(bool?)) && (p.GetValue(t) as bool?) == true) return true;
                }
                catch { }
            }
            return false;
        }

        /// What a read-only row shows: a text setting's own words (its serialized form escapes them for the file: "Radio\'s"),
        /// anything else as the file writes it.
        internal static string ReadOnlyText(object value, Func<string> serialized) => value is string s ? s : serialized() ?? "";

        /// A slider's position as the setting keeps it: in its range, whole for an int, else to the readout's digits.
        internal static double Snap(double v, double min, double max, bool whole)
        {
            v = Math.Max(min, Math.Min(max, v));
            return whole ? Math.Round(v, MidpointRounding.AwayFromZero) : Math.Round(v, max - min <= 2.0 ? 2 : 1, MidpointRounding.AwayFromZero);
        }

        /// The number next to a slider: the slider's digits, more when a typed value has them (0.123, 12.345).
        internal static string Readout(double v, double min, double max, bool whole) =>
            whole ? ((long)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)
            : max - min <= 2.0 ? v.ToString("0.00##", CultureInfo.InvariantCulture) : v.ToString("0.###", CultureInfo.InvariantCulture);

        /// A typed value for a ranged number: clamped to the range, whole for an int, else as typed (not to the slider's
        /// steps). "0,5" is 0.5 too. False for anything that is not a finite number.
        internal static bool Typed(string text, double min, double max, bool whole, out double v)
        {
            v = 0;
            string t = (text ?? "").Trim();
            if (t.IndexOf('.') < 0) t = t.Replace(',', '.');
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v) || double.IsInfinity(v)) return false;
            v = Math.Max(min, Math.Min(max, v));
            if (whole) v = Math.Max(min, Math.Min(max, Math.Round(v, MidpointRounding.AwayFromZero)));
            return true;
        }

        /// A colour channel (0..1) as 0..255.
        internal static int Channel(float c) => (int)Math.Round(Math.Max(0f, Math.Min(1f, c)) * 255.0, MidpointRounding.AwayFromZero);

        internal static string Hex(int r, int g, int b) => "#" + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");
    }

    /// A slider's writes without the config file written on every step of a drag: BepInEx's save-on-set is off for
    /// each write, and the file is saved once when the drag ends (or the card closes in the middle of one). A mod that
    /// turned save-on-set off itself keeps it off and is not saved for.
    internal sealed class HeldSave
    {
        private readonly Func<bool> _auto; private readonly Action<bool> _setAuto; private readonly Action _save;
        private bool _dirty;
        /// A drag is going on (the pointer went down on a slider).
        internal bool Held;
        /// Written since the last save.
        internal bool Dirty => _dirty;

        internal HeldSave(Func<bool> auto, Action<bool> setAuto, Action save) { _auto = auto; _setAuto = setAuto; _save = save; }

        /// One write; `held`: the pointer is down now. Not held: saved at once, as any other row's change.
        internal void Write(Action set, bool held)
        {
            bool auto = _auto(); _setAuto(false);
            try { set(); } finally { _setAuto(auto); }
            _dirty = true;
            if (!Held && !held) End();
        }

        /// The drag's end: the file written once, if anything changed.
        internal void End()
        {
            Held = false;
            if (!_dirty) return;
            _dirty = false;
            if (_auto()) _save();
        }
    }
}
