using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// The share of a fluid in an empty tank was 0/0, not a number (mainscript.fluidcontainer.GetPercent). An engine run
    /// fully dry of oil made that its output, which went on to the wheels. It is 0 now.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.EmptyTankPercent.Enabled
    [HarmonyPatch(typeof(mainscript.fluidcontainer), nameof(mainscript.fluidcontainer.GetPercent))]
    public static class EmptyTankPercent
    {
        public static bool Enabled = true;

        [HarmonyPostfix]
        private static void Postfix(ref float __result) { if (Enabled && float.IsNaN(__result)) __result = 0f; }
    }
}
