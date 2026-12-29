using System.Collections.Generic;
using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// The steering wheel settings show a bar for each pedal, and settingsscript.Update compared all four with the gas
    /// pedal's maximum: brake, clutch and handbrake looked wrong as soon as theirs was another one. Driving uses the right
    /// ones (inputscript.DriveStuff), so only the bars change.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.PedalPreview.Enabled
    [HarmonyPatch(typeof(settingsscript), "Update")]
    public static class PedalPreview
    {
        public static bool Enabled = true;
        public static int Patched;
        private static int _read;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch(nameof(PedalPreview), instructions)
                .Loads(GameLookups.Field(typeof(settingsscript.setting), nameof(settingsscript.setting.CFGasMax)), GameLookups.Method(typeof(PedalPreview), nameof(Max)), 4)
                .Result(ref Patched);

        [HarmonyPrefix]
        private static void Prefix() => _read = 0;

        /// The four reads come in this order, each once in a frame that shows the bars.
        public static float Max(settingsscript.setting s)
        {
            int pedal = _read++;
            return !Enabled ? s.CFGasMax : pedal == 1 ? s.CFBrakeMax : pedal == 2 ? s.CFClutchMax : pedal == 3 ? s.CFHandBrakeMax : s.CFGasMax;
        }
    }
}
