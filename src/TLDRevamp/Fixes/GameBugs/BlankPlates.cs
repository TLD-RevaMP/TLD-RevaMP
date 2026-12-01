using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A plate rolls its number in its own Start (rendszamscript: three letters, three digits) unless a save gave it one
    /// first (save_rendszam.Load → Same: that number, and Start leaves it). A plate saved before its Start ran is saved
    /// with no number, and loaded, that empty number was set and Start never rolled one: a plate with no text for good
    /// (a player: "some license plates spawn with no text", 2026-11-29: a starter car's rear plate, a loose plate in a
    /// mansion). RevaMP made that likely: ItemSpawnSpread spawns a building's queued items inside the save itself (before
    /// SaveToData) and before a building is removed (PoiItemsStore then stores them), both in the frame they are made.
    ///
    /// Saved: a plate with no number yet rolls it then (as its Start would) and keeps it (Same: its Start leaves it, its
    /// pair gets it too), so a save never holds an empty plate. Loaded: an empty number from an older save is not set,
    /// and the plate rolls one as a new plate does. Not plates: a house's thermometers show their temperature through the
    /// same script, with no item of their own. A/B: false = before 2026-11-29.
    [HarmonyPatch]
    public static class BlankPlates
    {
        public static bool Enabled = true;
        /// Plates numbered as they were saved, and empty saved numbers not loaded (bridge: get TLDRevamp.Fixes.BlankPlates.Rolled / .Skipped).
        public static long Rolled, Skipped;

        [HarmonyPatch(typeof(save_rendszam), nameof(save_rendszam.Save), new[] { typeof(rendszamscript), typeof(uint) })]
        [HarmonyPrefix]
        private static void BeforeSave(rendszamscript _script)
        {
            if (!Enabled || _script == null || _script.tosave == null || !string.IsNullOrEmpty(_script.S)) return;
            _script.Same(Number());
            Rolled++;
        }

        [HarmonyPatch(typeof(save_rendszam), nameof(save_rendszam.Load), new[] { typeof(rendszamscript) })]
        [HarmonyPrefix]
        private static bool BeforeLoad(save_rendszam __instance, rendszamscript _script)
        {
            if (!Enabled || _script == null || _script.tosave == null || !string.IsNullOrEmpty(__instance.S)) return true;
            Skipped++;
            return false;
        }

        /// As rendszamscript.Start rolls it: three letters A-Z, a dash, three digits.
        private static string Number()
        {
            var c = new char[7];
            for (int i = 0; i < 3; i++) c[i] = (char)Random.Range(65, 91);
            c[3] = '-';
            for (int i = 4; i < 7; i++) c[i] = (char)Random.Range(48, 58);
            return new string(c);
        }
    }
}
