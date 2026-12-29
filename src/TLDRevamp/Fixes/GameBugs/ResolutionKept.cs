using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// With a window size that isn't one of the monitor's resolutions, the resolution list showed its first entry, the
    /// smallest, and changing any graphics setting then saved and applied that one (dropdownsetting.FStart selects nothing
    /// when no entry fits).
    ///
    /// The nearest entry is selected instead.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.ResolutionKept.Enabled
    [HarmonyPatch(typeof(dropdownsetting), nameof(dropdownsetting.FStart))]
    public static class ResolutionKept
    {
        public static bool Enabled = true;

        [HarmonyPostfix]
        private static void Postfix(dropdownsetting __instance, int ___resSelected)
        {
            if (!Enabled || __instance.dtype != dropdownsetting.dropdowntype.resolution || ___resSelected != -1) return;
            int nearest = Nearest(Screen.resolutions, Screen.width, Screen.height, Screen.currentResolution.refreshRate);
            if (nearest >= 0) __instance.dropdown.SetValueWithoutNotify(nearest);
        }

        /// By size, then by refresh rate; -1: no list.
        public static int Nearest(Resolution[] all, int width, int height, int rate)
        {
            int best = -1;
            long bestOff = long.MaxValue;
            for (int i = 0; i < all.Length; i++)
            {
                long off = (Mathf.Abs(all[i].width - width) + Mathf.Abs(all[i].height - height)) * 1000L + Mathf.Abs(all[i].refreshRate - rate);
                if (off < bestOff) { bestOff = off; best = i; }
            }
            return best;
        }
    }
}
