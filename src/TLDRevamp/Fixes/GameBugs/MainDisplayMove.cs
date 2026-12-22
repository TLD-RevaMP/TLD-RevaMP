using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Settings → Graphics → Main display didn't move the game. The game kept its window where it was and drew on a second
    /// Unity window instead: displaycameratestscript.Upd calls Display.displays[n].Activate() (opens a borderless
    /// full-screen window on monitor n) and sets every main camera's and menu canvas's targetDisplay to n. The real window
    /// stayed open with nothing drawn into it (black), and the menus on the new window took no clicks: the mouse and the
    /// keyboard belong to the real window. A Unity display opened by Activate() can't be closed again until the game quits,
    /// and the game also ran the same code at every start (settingsscript.FStart → RefreshInMain), so a chosen monitor
    /// broke every session after it.
    ///
    /// Here everything stays on the one real window (display 0) and that window is moved to the chosen monitor with
    /// Screen.MoveMainWindowTo (Unity 2022.3), keeping its full-screen mode; a window that isn't full screen is centred.
    /// The dropdown lists the monitors by name and size, in the order Screen.GetDisplayLayout gives them, which is the
    /// order the move uses, so the number picked is the monitor that gets the game. The game still writes the choice to
    /// PlayerPrefs "UnitySelectMonitor" (Unity opens the window there on the next start); Unity counts monitors in its own
    /// order, so the window may open elsewhere, and the first RefreshInMain moves it.
    ///
    /// The hidden-camera display (Settings → Misc) still opens its own window on another monitor, as the game does: that
    /// one only shows a camera and takes no input. When it is set to the same monitor as the game, it now draws into the
    /// game's window (the game's MainRect) instead of a window of its own. Not in VR: the game's own code runs there.
    ///
    public static class MainDisplayMove
    {
        private static readonly List<DisplayInfo> Layout = new List<DisplayInfo>();
        private static AsyncOperation _moving;
        private static int _movingTo = -1;
        public static int Moves;
        public static string LastMove = "", Labels = "";

        private static bool Applies(settingsscript.setting s) => s != null && !s.BVR;

        /// The monitor the game's window should be on, or -1 for "leave it": no such monitor, or already there.
        internal static int Wanted(int chosen, int count, int current) =>
            chosen < 0 || chosen >= count || chosen == current ? -1 : chosen;

        /// Where the window's top-left corner goes on a monitor of the given size: 0,0 when full screen, centred otherwise.
        internal static Vector2Int Corner(bool fullScreen, int monitorW, int monitorH, int windowW, int windowH) =>
            fullScreen ? Vector2Int.zero : new Vector2Int(Mathf.Max(0, (monitorW - windowW) / 2), Mathf.Max(0, (monitorH - windowH) / 2));

        private static int CurrentIndex()
        {
            var cur = Screen.mainWindowDisplayInfo;
            for (int i = 0; i < Layout.Count; i++)
                if (Layout[i].Equals(cur)) return i;
            return -1;
        }

        internal static void MoveTo(int chosen)
        {
            if (_moving != null && !_moving.isDone) return;
            Layout.Clear();
            Screen.GetDisplayLayout(Layout);
            int to = Wanted(chosen, Layout.Count, CurrentIndex());
            if (to < 0) return;
            var d = Layout[to];
            bool full = Screen.fullScreenMode != FullScreenMode.Windowed;
            var corner = Corner(full, d.width, d.height, Screen.width, Screen.height);
            _movingTo = to;
            _moving = Screen.MoveMainWindowTo(d, corner);
            Moves++;
            LastMove = $"{to + 1}: {d.name} {d.width}x{d.height} at {corner.x},{corner.y} ({Screen.fullScreenMode})";
            Plugin.Log.LogInfo("Main display: moving the game's window to monitor " + LastMove);
        }

        [HarmonyPatch(typeof(displaycameratestscript), nameof(displaycameratestscript.Upd), typeof(settingsscript.setting))]
        public static class CanvasesStay
        {
            [HarmonyPrefix]
            private static bool Prefix(displaycameratestscript __instance, settingsscript.setting _settings)
            {
                if (!__instance.isCanvas || !Applies(_settings)) return true;
                if (__instance.canv != null)
                    foreach (var c in __instance.canv)
                        if (c != null) c.targetDisplay = 0;
                return false;
            }
        }

        [HarmonyPatch(typeof(displaycameratestscript), nameof(displaycameratestscript.Upd), typeof(int), typeof(settingsscript.setting))]
        public static class CamerasStay
        {
            [HarmonyPrefix]
            private static bool Prefix(displaycameratestscript __instance, int _i, settingsscript.setting _settings)
            {
                if (!Applies(_settings)) return true;
                var cams = __instance.cam;
                if (cams == null || _i < 0 || _i >= cams.Length || cams[_i] == null) return false;
                if (__instance.mainCam)
                {
                    cams[_i].targetDisplay = 0;
                    return false;
                }
                if (_settings.IHiddenCamDisplay != _settings.IMainDisplay) return true;   // its own monitor: the game's way
                cams[_i].targetDisplay = 0;
                if (__instance.useRect) cams[_i].rect = __instance.MainRect;
                return false;
            }
        }

        [HarmonyPatch(typeof(settingsscript), "RefreshInMain")]
        public static class MoveWindow
        {
            [HarmonyPostfix]
            private static void Postfix(settingsscript __instance)
            {
                var s = __instance.S;
                if (!Applies(s) || Application.isEditor) return;
                try { MoveTo(s.IMainDisplay); }
                catch (System.Exception e) { Diagnostics.QuietErrors.Once("MainDisplayMove.MoveTo", e); }
            }
        }

        /// The Main display dropdown: the monitors by name and size instead of bare numbers.
        [HarmonyPatch(typeof(dropdownsetting), nameof(dropdownsetting.FStart))]
        public static class MonitorNames
        {
            [HarmonyPostfix]
            private static void Postfix(dropdownsetting __instance)
            {
                if (__instance.dtype != dropdownsetting.dropdowntype.screen || Application.isEditor) return;
                var st = settingsscript.s;
                var main = st != null && st.tabGraphics != null && st.tabGraphics.dropdrops != null && st.tabGraphics.dropdrops.Length > 2
                    ? st.tabGraphics.dropdrops[2] : null;
                if (main != __instance || __instance.dropdown == null) return;
                var layout = new List<DisplayInfo>();
                Screen.GetDisplayLayout(layout);
                if (layout.Count == 0) return;
                var dd = __instance.dropdown;
                int value = dd.value;
                dd.ClearOptions();
                var names = new List<string>(layout.Count);
                for (int i = 0; i < layout.Count; i++)
                    names.Add($"{i + 1}: {(string.IsNullOrEmpty(layout[i].name) ? "Monitor" : layout[i].name)} ({layout[i].width}x{layout[i].height})");
                dd.AddOptions(names);
                Labels = string.Join(" | ", names);
                dd.SetValueWithoutNotify(Mathf.Clamp(value, 0, names.Count - 1));
            }
        }
    }
}
