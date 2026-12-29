using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// For an action on a controller's trigger or stick, "let go" was tested like "pressed": inputscript.oneKey.GetU asks
    /// for the axis going up over 0.25, not down under it. Crouch stayed on, and a thing was dropped on the press.
    ///
    /// The mouse wheel has no moment of letting go, so it keeps the game's test.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.AxisRelease.Enabled
    [HarmonyPatch(typeof(inputscript.oneKey), nameof(inputscript.oneKey.GetU))]
    public static class AxisRelease
    {
        public static bool Enabled = true;

        [HarmonyPrefix]
        private static bool Prefix(inputscript.oneKey __instance, ref float ___lastFu, ref bool __result)
        {
            if (!Enabled || !__instance.axis || __instance.inputAxis == "Mouse ScrollWheel") return true;
            float now = Input.GetAxis(__instance.inputAxis);
            if (__instance.invertAxis) now = -now;
            __result = Released(___lastFu, now);
            ___lastFu = now;
            return false;
        }

        public static bool Released(float before, float now) => before >= 0.25f && now < 0.25f;
    }
}
