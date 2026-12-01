using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace TLDRevamp
{
    /// Settings → Revamp → Keys: every RevaMP key, the game's own F1 developer menu and its other Dev Mode keys
    /// (DevModeKeys, unbound by default), rebound in game. Click a key, then
    /// press the new one: a chord with Ctrl, Shift or Alt held counts (Ctrl+Insert); a modifier pressed and let go alone is
    /// the key itself (Right Shift); Escape or Backspace unbinds, a second click cancels. A key used twice says which other action has it.
    /// The values are the BepInEx config's (tldrevamp.core.cfg, [Keys]), saved as soon as they change.
    internal static class KeyBindings
    {
        internal sealed class Bind { public string Name, Help; public ConfigEntry<KeyboardShortcut> Entry; public RevampSettings.Entry Row; }
        private static readonly List<Bind> All = new List<Bind>();
        internal static System.Collections.Generic.IReadOnlyList<TLDRevamp.KeyBindings.Bind> ObservedAll => All;
        /// Every bound key by its name in the Keys section (PlayerEdition unbinds the developer ones).
        internal static Dictionary<string, ConfigEntry<KeyboardShortcut>> ByName()
        {
            var d = new Dictionary<string, ConfigEntry<KeyboardShortcut>>();
            foreach (var b in All) d[b.Name] = b.Entry;
            return d;
        }
        /// Every key's entry, in the Keys section's order (Plugin.KeyDown's chord check).
        internal static IEnumerable<ConfigEntry<KeyboardShortcut>> Entries() { foreach (var b in All) yield return b.Entry; }
        private static Bind _capturing;
        internal static Bind ObservedCapturing => _capturing;
        private static KeyCode _modifierAlone = KeyCode.None;
        private static int _swallowFrame = -1;
        internal static bool Capturing => _capturing != null;
        /// The frame a key was captured on: no action fires for it (the new key would trigger at once).
        internal static bool Swallowed => _capturing != null || Time.frameCount == _swallowFrame;

        private static readonly KeyCode[] Modifiers = { KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftAlt, KeyCode.RightAlt };
        private static KeyCode[] _keys;

        /// Plugin, after binding its keys: the Keys section of the Revamp tab.
        private const string HowTo = "Click a key, then press the new one. Hold Ctrl, Shift or Alt for a chord (Ctrl+Insert); a modifier pressed and let go " +
                                     "on its own is the key itself (Right Shift). Escape or Backspace unbinds; click the key again to cancel. A key used twice shows which other action has it. " +
                                     "Saved in BepInEx/config/tldrevamp.core.cfg, [Keys].";
        internal static void Register(params (string Name, ConfigEntry<KeyboardShortcut> Entry)[] binds)
        {
            All.Clear();
            AddSection("Keys", HowTo, binds);
        }

        internal static void Contribute(params (string Name, ConfigEntry<KeyboardShortcut> Entry)[] binds)
        {
            int first = RevampSettings.Entries.Count;
            AddSection("Keys", HowTo, binds);
            var rows = RevampSettings.Entries.GetRange(first + 1, RevampSettings.Entries.Count - first - 1);
            RevampSettings.Entries.RemoveRange(first, RevampSettings.Entries.Count - first);
            foreach (var row in rows)
            {
                int at = RevampSettings.Entries.FindIndex(e => e.Kind == RevampSettings.Kind.Button && e.Label == "Cinematic camera");
                RevampSettings.Entries.Insert(at < 0 ? RevampSettings.Entries.Count : at, row);
            }
        }

        /// The Revamp tab's Reset: every key back to its default too (they live in the BepInEx config, not in the settings
        /// file the settings' reset writes). The Reset left a key the player had bound where it was (issue 49: Bug report
        /// on Page Down, its default Ctrl+Insert). A key being captured is let go. With rows (a section page's Reset): only
        /// the keys on that page.
        internal static void ResetToDefaults(ICollection<RevampSettings.Entry> only = null)
        {
            _capturing = null;
            foreach (var b in All)
                if (b.Entry != null && (only == null || only.Contains(b.Row)) && b.Entry.DefaultValue is KeyboardShortcut d && !b.Entry.Value.Equals(d)) b.Entry.Value = d;
        }

        /// One more section of keys after Register's (Dev Mode keys: the game's own, on a page of their own).
        internal static void AddSection(string header, string help, params (string Name, ConfigEntry<KeyboardShortcut> Entry)[] binds)
        {
            RevampSettings.Entries.Add(new RevampSettings.Entry { Kind = RevampSettings.Kind.Header, Label = header, Help = help });
            foreach (var (name, entry) in binds)
            {
                if (entry == null) continue;
                var b = new Bind { Name = name, Entry = entry, Help = entry.Description?.Description ?? "" };
                All.Add(b);
                b.Row = new RevampSettings.Entry { Kind = RevampSettings.Kind.Button, Label = name, Help = b.Help,
                    Text = () => Show(b), Click = () => { _capturing = _capturing == b ? null : b; _modifierAlone = KeyCode.None; } };
                RevampSettings.Entries.Add(b.Row);
            }
        }

        internal static string Show(Bind b)
        {
            if (_capturing == b) return "Press a key…";
            var k = b.Entry.Value;
            string text = k.MainKey == KeyCode.None ? "unbound" : Plugin.KeyName(b.Entry);
            foreach (var o in All)
                if (o != b && k.MainKey != KeyCode.None && o.Entry.Value.MainKey == k.MainKey && SameModifiers(o.Entry.Value, k)) { text += "  (also " + o.Name + ")"; break; }
            return text;
        }
        private static bool SameModifiers(KeyboardShortcut a, KeyboardShortcut b)
        {
            var x = new HashSet<KeyCode>(a.Modifiers); return x.SetEquals(b.Modifiers);
        }

        /// Plugin.Update, before any key action: a key being captured.
        internal static void Tick()
        {
            if (_capturing == null) return;
            if (_keys == null) _keys = (KeyCode[])Enum.GetValues(typeof(KeyCode));
            // a modifier let go with nothing else pressed: that modifier is the key
            if (_modifierAlone != KeyCode.None && Input.GetKeyUp(_modifierAlone)) { Set(new KeyboardShortcut(_modifierAlone)); return; }
            if (!Input.anyKeyDown) return;
            foreach (var k in _keys)
            {
                if (k == KeyCode.None || k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6 || k >= KeyCode.JoystickButton0 || !Input.GetKeyDown(k)) continue;
                // Escape or Backspace unbinds (players reached for Escape to clear a key, 2026-12-01); a second click on the
                // key cancels
                if (k == KeyCode.Escape || k == KeyCode.Backspace) { Set(new KeyboardShortcut(KeyCode.None)); return; }
                if (Array.IndexOf(Modifiers, k) >= 0) { if (_modifierAlone == KeyCode.None) _modifierAlone = k; continue; }
                var held = new List<KeyCode>();
                foreach (var m in Modifiers) if (Input.GetKey(m)) held.Add(m);
                Set(new KeyboardShortcut(k, held.ToArray()));
                return;
            }
        }
        private static void Set(KeyboardShortcut key)
        {
            _capturing.Entry.Value = key;   // BepInEx saves the config file on set
            _capturing = null; _modifierAlone = KeyCode.None; _swallowFrame = Time.frameCount;
            RevampMenu.RefreshOpen();
        }

        // ---------------------------------------------------------------- the game's F1 developer menu
        /// kaposztaleves.Upd opens its developer menu on Input.GetKeyDown(KeyCode.F1): that one check becomes the DevMenu key.
        [HarmonyPatch(typeof(kaposztaleves), nameof(kaposztaleves.Upd))]
        internal static class DevMenuKey
        {
            internal static bool Patched;
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
            {
                var getKeyDown = GameLookups.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
                var list = new List<CodeInstruction>(code);
                for (int i = 0; i + 1 < list.Count; i++)
                {
                    if (!list[i].LoadsConstant((int)KeyCode.F1) || !list[i + 1].Calls(getKeyDown)) continue;
                    list[i].opcode = OpCodes.Nop; list[i].operand = null;
                    list[i + 1] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DevMenuKey), nameof(Down))).MoveLabelsFrom(list[i + 1]);
                    Patched = true; break;
                }
                if (!Patched) Plugin.Log.LogWarning("KeyBindings: the F1 check not found in kaposztaleves.Upd; the developer menu stays on F1");
                return list;
            }
            private static bool Down() => Plugin.KeyDevMenu == null ? Input.GetKeyDown(KeyCode.F1) : Plugin.KeyDown(Plugin.KeyDevMenu);
        }
    }
}
