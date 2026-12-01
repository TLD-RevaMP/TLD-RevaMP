using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// A rigid mount (attachablescript.parentAtAttach: parented into what it is on) gives its item's body back when it is
    /// taken off, from the copy it made when it was put on (rbStore = new RBStore(RB) in Attach). Taken off without
    /// having been put on, there is no copy: Detach threw (rbStore.AddRB on null). The game's own rigid mounts are only
    /// taken off once on, but a finished food takes every mount it has off before it is destroyed (ediblescript.UpdParts:
    /// destroyOnEnd), and a mount mod gives the item in the player's hands one (MountAnything; workshop mods do the same):
    /// the throw came first, the food was never destroyed, and every further bite counted on with nothing left to eat
    /// (a player: bread "never gets consumed and he keeps eating"; 462 exceptions for six foods, 2026-11-29). With no
    /// copy, taking it off now leaves the item's body as it is (there is nothing to give back) and only unparents it if it
    /// was on something. A/B: false = before 2026-11-29 (Detach throws).
    [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Detach))]
    public static class DetachUnattached
    {
        public static bool Enabled = true;
        /// Detaches that had no body copy to give back (bridge: get TLDRevamp.Fixes.DetachUnattached.Skipped).
        public static long Skipped;

        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(attachablescript __instance, out bool __state)
        {
            __state = false;
            if (!Enabled || __instance == null || !__instance.parentAtAttach || __instance.rbStore != null) return;
            if (__instance.attached && __instance.transform.parent != null) __instance.transform.SetParent(null);
            __instance.parentAtAttach = false;   // Detach skips the body copy; put back in the finalizer
            __state = true;
            Skipped++;
        }

        [HarmonyFinalizer]
        private static void Finalizer(attachablescript __instance, bool __state)
        {
            if (__state && __instance != null) __instance.parentAtAttach = true;
        }
    }
}
