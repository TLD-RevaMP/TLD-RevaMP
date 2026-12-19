using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// A save made sitting in a car loaded at times with the player standing beside it (issue #54: "has a chance to result
    /// in the player standing instead"). The game seats the player once, in the world's first frame
    /// (mapSettingScript.UpdInstant → savedatascript.LoadPlayerStuff → save_player.LoadSit), and only if the car is placed
    /// by then (savedatascript.items has it). The game's own pass just before places every item around the player at
    /// once; RevaMP spreads that placing over frames (FarItemLookup.Spread, a few items a frame), so whether the car was
    /// among the first ones placed decided whether the player sat. The inventory, loaded in the same call, was never
    /// affected: it places what it needs itself (itemPlaceRemoveScript.GetOne).
    ///
    /// Now everything the streamer has queued is placed before the player's things load, as the game does: the world's
    /// first frame is a load frame anyway (LoadFreeze holds everything for seconds after it).
    /// A/B: Enabled false = before.
    [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.LoadPlayerStuff))]
    public static class SeatedLoad
    {
        public static bool Enabled = true;
        public static long Flushes, SeatsPlaced;

        [HarmonyPrefix]
        private static void Prefix(savedatascript __instance)
        {
            if (!Enabled) return;
            FarItemLookup.Flush();
            Flushes++;
            // the car itself, whatever the queue held (a seat's car the streamer didn't select: the game's own lookup)
            var p = __instance != null && __instance.data != null ? __instance.data.player : null;
            if (p == null || !p.sit || p.sitPoi || itemPlaceRemoveScript.s == null || __instance.items == null) return;
            if (!__instance.items.ContainsKey(p.sitMainObj) && itemPlaceRemoveScript.s.GetOne(p.sitMainObj, out _)) SeatsPlaced++;
        }

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"flushes\":" + Flushes + ",\"seatsPlaced\":" + SeatsPlaced + "}";
    }
}
