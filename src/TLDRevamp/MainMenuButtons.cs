using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TLDRevamp
{
    /// Mods on the game's main menu: a full row of its own between Settings and Exit (asked for 2026-11-20; it was a
    /// small button against Settings' right edge), cloned from the game's own Settings button (same sprite, size, font
    /// and sound). It opens the mod browser over the menu. The column keeps Exit where it was and grows upwards into the
    /// free space under the language box, one even step per button. (The Revamp settings are in Settings, so there is
    /// no Revamp button here.) A menu without a Settings button is left as it is.
    [HarmonyPatch]
    public static class MainMenuButtons
    {
        public const string ModsName = "ButtonRevampMods";

        public static string Last = "not built";

        [HarmonyPatch(typeof(menuhandler), "Start")]
        [HarmonyPostfix]
        private static void AfterStart(menuhandler __instance) => TryBuild(__instance);

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.LoadMainMenu))]
        [HarmonyPostfix]
        private static void AfterLoadMainMenu(menuhandler __instance) => TryBuild(__instance);

        /// The menu shows the main menu's buttons or the pause menu's (the game switches them in its Update). Each set
        /// has its own fixed spots (Tighten); the shared buttons go to them in the frame the shown set changes, just
        /// before it is drawn. (It was a 0.2 s check from menuhandler.Update, which could draw a set on the other set's
        /// spots for a few frames first: 2026-12-01 "its there for only a few frames and then it switches".) Each frame
        /// costs one pass over the column's few buttons.
        private static bool _hooked;
        private static menuhandler _cachedFor;
        private static readonly List<RectTransform> _cached = new List<RectTransform>();
        private static int _lastShown = -1;

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Canvas.willRenderCanvases += BeforeDraw;
        }

        /// START, Load, Main Menu: the game flags the next scene (mainmenu) at once, then takes a few frames to load it.
        /// Meanwhile its Update shows the other set of buttons on this menu's spots (2026-12-01: pause buttons on the
        /// main menu for a few frames after START). From the load request until the new scene replaces this menu, the
        /// menu keeps the buttons it had.
        private static menuhandler _leaving;
        private static readonly List<KeyValuePair<GameObject, bool>> _leavingSets = new List<KeyValuePair<GameObject, bool>>();

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.LoadScene))]
        [HarmonyPrefix]
        private static void BeforeLoadScene(menuhandler __instance)
        {
            if (__instance == null || _leaving == __instance) return;
            _leaving = __instance;
            _leavingSets.Clear();
            foreach (var list in new[] { __instance.menuInGame, __instance.menuMainMenu })
                if (list != null) foreach (var g in list) if (g != null) _leavingSets.Add(new KeyValuePair<GameObject, bool>(g, g.activeSelf));
        }

        [HarmonyPatch(typeof(menuhandler), "Update")]
        [HarmonyPostfix]
        private static void AfterUpdate(menuhandler __instance) { if (__instance == _leaving) KeepLeavingSets(); }

        private static void KeepLeavingSets()
        {
            foreach (var kv in _leavingSets) if (kv.Key != null && kv.Key.activeSelf != kv.Value) kv.Key.SetActive(kv.Value);
        }

        private static void BeforeDraw()
        {
            var m = menuhandler.s;
            if (m == null || m.Menu == null || !m.Menu.activeInHierarchy || DataFromMenuScript.s == null) { _lastShown = -1; return; }
            try
            {
                if (m == _leaving) { KeepLeavingSets(); return; }
                // the frame the pause menu opens, the game may not have switched its two button sets yet (it does that
                // in its own Update, which can run before the menu is opened that frame): switch them as it will
                if (mainscript.s != null && mainscript.s.pauseMenuOpen)
                {
                    bool main = DataFromMenuScript.s.mainmenu;
                    if (m.menuInGame != null) foreach (var g in m.menuInGame) if (g != null && g.activeSelf == main) g.SetActive(!main);
                    if (m.menuMainMenu != null) foreach (var g in m.menuMainMenu) if (g != null && g.activeSelf != main) g.SetActive(main);
                }
                if (_cachedFor != m || _cached.Exists(t => t == null)) Cache(m);
                int shown = Paused ? 1 : 0;
                for (int i = 0; i < _cached.Count; i++) if (Shows(_cached[i], m.transform)) shown |= 2 << i;
                if (shown == _lastShown) return;
                _lastShown = shown;
                var settings = Find(m.transform, "ButtonSettings");
                if (settings != null && settings.parent != null && settings.parent.Find(ModsName) != null) Tighten(m.transform, settings);
            }
            catch (System.Exception e) { Diagnostics.QuietErrors.Once("MainMenuButtons.BeforeDraw", e); }
        }

        /// The column as it shows now, top down, "name@y" (for the bridge: `get TLDRevamp.MainMenuButtons.ShowingNow`).
        public static string ShowingNow
        {
            get
            {
                var m = menuhandler.s;
                if (m == null) return "";
                if (_cachedFor != m || _cached.Exists(t => t == null)) Cache(m);
                var rows = new List<RectTransform>();
                foreach (var t in _cached) if (Shows(t, m.transform)) rows.Add(t);
                rows.Sort((a, b) => Bottom(b).CompareTo(Bottom(a)));
                return string.Join(" ", rows.ConvertAll(t => t.name.Replace("Button", "") + "@" + Bottom(t).ToString("F0")).ToArray());
            }
        }

        /// Every object named like a column button (there are two Continue buttons, one per set), found once per menu.
        private static void Cache(menuhandler m)
        {
            _cachedFor = m;
            _cached.Clear();
            _lastShown = -1;
            foreach (var t in m.GetComponentsInChildren<RectTransform>(true))
                if (System.Array.IndexOf(Column, t.name) >= 0 || System.Array.IndexOf(PauseColumn, t.name) >= 0) _cached.Add(t);
            if (_cached.Count > 29) _cached.RemoveRange(29, _cached.Count - 29);   // the bit mask holds 29 buttons
        }

        public static void TryBuild(menuhandler menu)
        {
            if (menu == null || menu == _leaving) return;   // a menu on its way out keeps its spots (BeforeLoadScene)
            Hook();
            try
            {
                var settings = Find(menu.transform, "ButtonSettings");
                if (settings == null || settings.parent == null) { Last = "the main menu has no Settings button: left as it is"; return; }
                // the row: a copy of Settings, put in its place in the column by Tighten
                bool made = false;
                if (!(settings.parent.Find(ModsName) is RectTransform))
                {
                    Clone(settings, ModsName, "Mods", () => Net.ModsScreen.Open(null));
                    made = true;
                    _cachedFor = null;   // the column has a new button: find them again
                }
                Tighten(menu.transform, settings);
                Last = "built: Mods row between Settings and Exit";
                if (made) Plugin.Log.LogInfo("MainMenuButtons: " + Last);
            }
            catch (System.Exception e) { Last = "failed: " + e.Message; Plugin.Log.LogWarning("MainMenuButtons: " + e.Message); }
        }

        private static void Clone(RectTransform template, string name, string text, System.Action click)
        {
            var go = Object.Instantiate(template.gameObject, template.parent, false);
            go.name = name;
            foreach (var c in go.GetComponentsInChildren<languagetext>(true))
            {
                if (ls.l != null) { ls.l.texts.Remove(c); ls.l.tmps.Remove(c); }
                Object.DestroyImmediate(c);
            }
            // the same size, font and colour as Settings: only the word changes
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) t.text = text;
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = text;
            var b = go.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();   // the Settings button's own listener goes with the clone
            b.onClick.AddListener(() => { try { click(); } catch (System.Exception e) { Plugin.Log.LogWarning("MainMenuButtons: " + e.Message); } });
        }

        /// The menu's column one even step apart (asked for 2026-11-11: "spaced out too far"; the game had 130 to 150
        /// between buttons 90 high; 2026-11-20 with the Mods row: "closer together and lower", 10 px between buttons).
        /// The menu has two sets of buttons on one column: the main menu's (Continue, START, Load) and the pause menu's
        /// (its own Continue, Save/Load), with Multiplayer, Settings, Mods and Exit shared; the shared ones go where the
        /// set showing needs them ("in game the menus don't make sense" when only the main menu's order was laid out).
        /// Only the buttons that show are in the column (Multiplayer hides without Steam). The lowest (Exit) stays on the
        /// game's own spot by the bottom of the screen and the rest go up from it, so each menu has its own fixed spots;
        /// the shared buttons go to the other menu's spots in the frame the game switches sets (BeforeDraw). The buttons
        /// sit under several parents, so this works in world space; the column is the buttons with Settings' left edge.
        public static float Step = 100f;
        public static readonly string[] Column = { "ButtonContinue", "ButtonMultiplayer", "ButtonStart", "ButtonLoad", "ButtonSettings", ModsName, "ButtonExit" };
        public static readonly string[] PauseColumn = { "ButtonContinue", "ButtonSave", "ButtonMultiplayer", "ButtonSettings", ModsName, "ButtonExit" };
        internal static bool Paused => DataFromMenuScript.s != null && !DataFromMenuScript.s.mainmenu;

        internal static void Tighten(Transform root, RectTransform settings)
        {
            if (Step <= 0f) return;
            var found = new System.Collections.Generic.List<RectTransform>();
            float x = settings.position.x, scale = settings.lossyScale.y;
            var all = root.GetComponentsInChildren<RectTransform>(true);
            foreach (var name in Paused ? PauseColumn : Column)
                foreach (var t in all)
                    if (t.name == name && Shows(t, root) && Mathf.Abs(t.position.x - x) < 2f * Mathf.Max(scale, 0.0001f)) { found.Add(t); break; }
            if (found.Count < 3 || found[found.Count - 1].name != "ButtonExit") return;
            // already laid out: every button one step under the last
            bool even = true;
            for (int i = 1; i < found.Count && even; i++) even = Mathf.Abs(Bottom(found[i - 1]) - Bottom(found[i]) - Step * scale) < scale;
            if (even) return;
            // the lowest button (Exit) keeps the game's own spot; the rest go up from it one step each
            float step = Step * scale;
            float bottom = Bottom(found[found.Count - 1]);
            float first = bottom + (found.Count - 1) * step;   // the top button's bottom edge
            for (int i = 0; i < found.Count; i++)
            {
                var t = found[i];
                t.position += new Vector3(0f, first - i * step - Bottom(t), 0f);
            }
        }

        /// Shows when the menu does: it and every parent up to the menu are on (the menu itself may be closed now).
        private static bool Shows(Transform t, Transform root)
        {
            for (var p = t; p != null && p != root; p = p.parent) if (!p.gameObject.activeSelf) return false;
            return true;
        }
        private static float Bottom(RectTransform t)
        {
            var c = new Vector3[4]; t.GetWorldCorners(c); return c[0].y;
        }

        private static RectTransform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<RectTransform>(true)) if (t.name == name) return t;
            return null;
        }

    }
}
