using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// A trailer saved hitched loaded as if it weren't: the save hitches it while it is made, and its own Start, which
    /// Unity runs a frame later, then set it to unhitched again (utanfutoscript.Start: RefreshCenterOffMass(false)). It
    /// stayed on the car, with no lights and the centre of mass of a parked trailer.
    ///
    /// Start now leaves a trailer alone that is already hitched. (TrailerCreep's part of Start runs either way.)
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.HitchedTrailerStart.Enabled
    [HarmonyPatch(typeof(utanfutoscript), "Start")]
    public static class HitchedTrailerStart
    {
        public static bool Enabled = true;
        public static long Kept;

        [HarmonyPrefix]
        private static bool Prefix(utanfutoscript __instance)
        {
            if (!Enabled || !__instance.attached) return true;
            Kept++;
            return false;
        }
    }
}
