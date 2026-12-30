using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// While the custom radio had no song playing (one still loading, an empty folder), custommusicscript.LoadRandomSong ran
    /// every frame, and each time it read the music folder and all folders in it from the disk.
    ///
    /// It now runs once in 5 seconds at most until a new song is in the station. A call after that is not a repeat (the song's
    /// end, the F10 key, a mod's "next song" key) and goes through at once.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.CustomRadioScan.Enabled
    [HarmonyPatch(typeof(custommusicscript), nameof(custommusicscript.LoadRandomSong))]
    public static class CustomRadioScan
    {
        public static bool Enabled = true;
        public static float EveryS = 5f;
        public static long Skipped;
        private static float _next;
        private static AudioClip _song;   // the station's song when the folder was last read

        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (!Enabled) return true;
            var stations = mainscript.s != null ? mainscript.s.radioChsAM : null;
            var song = stations != null && stations.Count > 2 ? stations[2].currentClip : null;   // the station LoadOneSong fills
            if (Time.realtimeSinceStartup < _next && ReferenceEquals(song, _song)) { Skipped++; return false; }
            _next = Time.realtimeSinceStartup + EveryS;
            _song = song;
            return true;
        }
    }
}
