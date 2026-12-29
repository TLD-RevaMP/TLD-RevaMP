using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// While the custom radio had no song playing (one still loading, an empty folder), custommusicscript.LoadRandomSong ran
    /// every frame, and each time it read the music folder and all folders in it from the disk.
    ///
    /// It now runs once in 5 seconds at most.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.CustomRadioScan.Enabled
    [HarmonyPatch(typeof(custommusicscript), nameof(custommusicscript.LoadRandomSong))]
    public static class CustomRadioScan
    {
        public static bool Enabled = true;
        public static float EveryS = 5f;
        public static long Skipped;
        private static float _next;

        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (!Enabled) return true;
            if (Time.realtimeSinceStartup < _next) { Skipped++; return false; }
            _next = Time.realtimeSinceStartup + EveryS;
            return true;
        }
    }
}
