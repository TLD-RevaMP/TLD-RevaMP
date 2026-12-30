using HarmonyLib;
using UnityEngine.Rendering.PostProcessing;

namespace TLDRevamp.Fixes
{
    /// The game turns motion blur's strength (its shutter angle) up with the speed. Below about 20 km/h it is under 6 of 360
    /// degrees: the smear is at most a sixtieth of one frame's movement, under a pixel for whatever moves less than 60
    /// pixels a frame. A very fast turn of the view moves far more, and there a visible smear is lost. Below that speed the
    /// whole effect still ran; it is skipped and comes back as the car gets faster. The extra pass that records movement is
    /// off only until the blur (or TAA, FSR) first asks for it: the post-processing stack never takes that request back
    /// from the camera.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.InvisibleMotionBlur.Enabled
    [HarmonyPatch(typeof(MotionBlur), nameof(MotionBlur.IsEnabledAndSupported))]
    public static class InvisibleMotionBlur
    {
        public static bool Enabled = true;
        public static float LeastDegrees = 6f;

        [HarmonyPostfix]
        private static void Postfix(MotionBlur __instance, ref bool __result)
        {
            if (Enabled && __result && __instance.shutterAngle.value < LeastDegrees) __result = false;
        }
    }
}
