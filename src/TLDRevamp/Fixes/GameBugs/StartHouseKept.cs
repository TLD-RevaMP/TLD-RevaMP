using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// Game bug: a new world's first frame places the start house, makes it and puts the player in it
    /// (poiGenScript.StartHouseStart), then, in the same pass, removes every building too far from the player - measured
    /// from where the player was before (the map's middle: mapSettingScript.genAround.upos is read once a frame). The
    /// house stands on the main road nearest the middle, up to ~1.5 km from it: with a short draw distance (removeDistance
    /// ~800 m; a new install starts there) it was removed the moment it was made, made again a frame later, and the items
    /// that belong to it stored and placed again. One of them stayed half removed, and the load waited for it
    /// (LoadFreeze): everything hung still for 30 s, the start car in the air (playtest 2026-12-23).
    ///
    /// Fix: when the player was put that far away, the pass goes on from where the player is now. Otherwise untouched
    /// (the areas asked for in the first frame stay the game's).
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.StartHouseKept.Enabled
    [HarmonyPatch(typeof(poiGenScript), nameof(poiGenScript.StartHouseStart))]
    public static class StartHouseKept
    {
        public static bool Enabled = true;
        public static long Moved;

        [HarmonyPrefix]
        private static void Before(poiGenScript __instance, out bool __state) => __state = !__instance.startHouseStarted;

        [HarmonyPostfix]
        private static void After(poiGenScript __instance, bool __state)
        {
            if (!Enabled || !__state || __instance.mapSetting == null || __instance.mapSetting.genArounds == null) return;
            foreach (var g in __instance.mapSetting.genArounds)
            {
                // (100 m: the player's place in the house against the house's own)
                if (g == null || g.t == null || (g.t.position - g.upos).magnitude < __instance.removeDistance - 100f) continue;
                g.upos = g.t.position; Moved++;
            }
        }
    }
}
