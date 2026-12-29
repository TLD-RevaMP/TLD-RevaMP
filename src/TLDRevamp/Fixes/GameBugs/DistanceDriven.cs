using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// The distance driven (the save list's and the main menu's) went wrong with many kilometres: mainscript.DistanceWrite
    /// adds each frame's few centimetres to a float, which is too coarse for them past a few thousand km. At 5000 km, 1 km driven in
    /// steps of 10 cm added nothing at all. It also wrote the total to the settings store twice a frame.
    ///
    /// The steps are now collected and added every 10 m.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.DistanceDriven.Enabled
    [HarmonyPatch(typeof(mainscript), nameof(mainscript.DistanceWrite))]
    public static class DistanceDriven
    {
        public static bool Enabled = true;
        private const float StepKm = 0.01f;
        private static float _collected;

        [HarmonyPrefix]
        private static bool Prefix(ref float p)
        {
            if (!Enabled) return true;
            _collected += p;
            if (_collected < StepKm) return false;
            p = _collected;
            _collected = 0f;
            return true;
        }
    }
}
