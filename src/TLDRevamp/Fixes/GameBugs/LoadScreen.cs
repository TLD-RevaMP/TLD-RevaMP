using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game takes its loading picture (menuhandler.GLoadText: the "Loading" text over a full background) away when the
    /// new scene comes, and makes the ground, the roads, the buildings and a save's things over the next seconds. The
    /// player could already walk around in that half-made world (reported 2026-12-30: "the game basically loads while
    /// you're still playing").
    ///
    /// After a new game or a load here (solo or to host; a player joining has Net.JoinLoading) the game's own picture
    /// stays up until LoadFreeze has let everything go and it has settled. Until then:
    ///  - the player is held and takes no damage, the controls do nothing, the pause menu doesn't open;
    ///  - sound is paused;
    ///  - LoadFreeze also waits for the ground, the roads and the buildings around (WorldLeft), as long as they keep
    ///    coming (LoadWait).
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.LoadScreen.Enabled (false = the picture goes with the scene change)
    public static class LoadScreen
    {
        public static bool Enabled = true;
        /// Buildings this near the player are waited for (or as far as the game shows them, when that is less).
        public static float BuildingsM = 250f;
        public static long Shown;
        public static float LastS = -1f;
        public static string Last = "";
        internal static bool Showing { get; private set; }
        private static menuhandler _menu;
        private static float _since;
        private static bool _wasPaused;
        private static UnityEngine.UI.Graphic _back;
        private static Color _backColour;

        /// The new scene's menu handler has made (or loaded) the world: before its first frame is drawn.
        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.FStart))]
        private static class WorldMade
        {
            [HarmonyPostfix]
            private static void Postfix(menuhandler __instance)
            {
                if (Showing && _menu == __instance) return;
                if (Showing) Hide("another world");
                if (Wanted(__instance)) Show(__instance);
            }
        }

        private static bool Wanted(menuhandler menu)
        {
            var data = DataFromMenuScript.s;
            if (!Enabled || Application.isBatchMode || menu.GLoadText == null || menu.currentMainMap == null || data == null || data.mainmenu) return false;
            if (Net.Mp.Client != null || Net.JoinLoading.Showing) return false;
            return !syncScript.IsConnected() || syncScript.IsHost();
        }

        private static void Show(menuhandler menu)
        {
            _menu = menu; _since = Time.realtimeSinceStartup; Showing = true; Shown++;
            _wasPaused = AudioListener.pause; AudioListener.pause = true;
            menu.GLoadText.transform.SetAsLastSibling();
            // its black background is see-through (59 %): solid here, or the half-made world shows behind the text
            var back = menu.GLoadText.transform.Find("LoadTextBackGround");
            _back = back != null ? back.GetComponent<UnityEngine.UI.Graphic>() : null;
            if (_back != null) { _backColour = _back.color; _back.color = Color.black; }
            menu.GLoadText.SetActive(true);
        }

        /// Every frame (the plugin's runner).
        internal static void Tick()
        {
            if (!Showing) return;
            if (_menu == null || _menu != menuhandler.s || _menu.currentMainMap == null) { Hide("the world is gone"); return; }
            if (!Enabled || Net.Mp.Client != null || Net.JoinLoading.Showing) { Hide("switched off or joining"); return; }
            if (!_menu.GLoadText.activeSelf) _menu.GLoadText.SetActive(true);
            AudioListener.pause = true;
            if (!_menu.currentMainMap.firstRun) return;
            float t = Time.realtimeSinceStartup - _since;
            if (LoadFreeze.Done) Hide("loaded");
            else if (t > LoadWait.MaxS + 10f) Hide("timed out");   // LoadFreeze never ran: the player gets the game back
        }

        internal static void Hide(string why)
        {
            if (!Showing) return;
            Showing = false; LastS = Time.realtimeSinceStartup - _since;
            AudioListener.pause = _wasPaused;
            if (_menu != null && _menu.GLoadText != null) _menu.GLoadText.SetActive(false);
            if (_back != null) _back.color = _backColour;
            _back = null;
            _menu = null;
            Last = $"{why} after {LastS:F1} s";
            Plugin.Log.LogInfo("load screen: " + Last);
        }

        /// What of the world around the player is still to be made: terrain tiles, road pieces, buildings, what new
        /// buildings have in them.
        internal static int WorldLeft(Vector3 player)
        {
            var g = Net.JoinLoading.CountGeometry();
            return (g.TerrainNeeded == 0 ? 1 : 0) + g.Pending + PendingBuildings.Left(player, BuildingsM) + ItemSpawnSpread.PendingCount;
        }

        /// The game makes one building a frame once the world runs, the ones far away among them: the one at the player's
        /// feet could be the 200th. All that are wanted at once instead, as the game itself does in a world's first frame.
        [HarmonyPatch(typeof(poiGenScript), nameof(poiGenScript.Upd))]
        private static class AllBuildings
        {
            [HarmonyPrefix] private static void Prefix(ref bool _moreFrame) { if (Showing) _moreFrame = false; }
        }

        /// The game lets the player go in every Update once the world has had its first frame.
        [HarmonyPatch(typeof(fpscontroller), "Update")]
        private static class HoldPlayer
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            private static void Postfix(fpscontroller __instance)
            {
                if (!Showing || mainscript.s == null || __instance != mainscript.s.player) return;
                __instance.godModeTillGrounded = true;
                if (__instance.RB != null && !__instance.Bsitting) __instance.RB.isKinematic = true;
            }
        }

        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.Move))]
        private static class NoMove
        {
            [HarmonyPrefix] private static bool Prefix() => !Showing;
        }

        /// No look, walk, use, drive: the game's own "nothing pressed".
        [HarmonyPatch(typeof(inputscript), "Update")]
        private static class NoInput
        {
            [HarmonyPrefix]
            private static bool Prefix(inputscript __instance)
            {
                if (!Showing) return true;
                __instance.ResetStuff(); __instance.ResetDriveStuff(); __instance.ResetDriveStuff2();
                return false;
            }
        }

        [HarmonyPatch(typeof(mainscript), nameof(mainscript.PressedEscape))]
        private static class NoPauseMenu
        {
            [HarmonyPrefix] private static bool Prefix(bool _mainMenu) => !Showing || _mainMenu;
        }

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"showing\":" + (Showing ? "true" : "false") + ",\"shown\":" + Shown +
                                      ",\"lastS\":" + LastS.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ",\"last\":" + Json.Str(Last) + "}";
    }
}
