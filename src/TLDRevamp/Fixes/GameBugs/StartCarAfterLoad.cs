using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// After loading a save, the next new game had no random start car: menuhandler.Load writes the save's last driven car
    /// into the choice the new game screen uses (DataFromMenuScript.startcar), and it stayed there.
    ///
    /// The loaded world has its cars by then, so the choice goes back to random.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.StartCarAfterLoad.Enabled
    [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.Load))]
    public static class StartCarAfterLoad
    {
        public static bool Enabled = true;

        [HarmonyPostfix]
        private static void Postfix() { if (Enabled) DataFromMenuScript.s.startcar = itemdatabase.CarType.random; }
    }
}
