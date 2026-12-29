using HarmonyLib;

namespace TLDRevamp.Fixes
{
    /// An emptied cigarette pack came back full after a load or after streaming in. The game saves an item's ammo only if
    /// there is some (save_ammo.NeedsSave), and an item without a record keeps what its prefab has. It is the same as
    /// EmptyTankLoad's bug with tanks. Guns and magazines come empty from the prefab, so they were right by luck.
    ///
    /// Now "none left" is saved too. Items emptied in a save made before this have no record and still come back full once.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.EmptyAmmoSave.Enabled
    [HarmonyPatch(typeof(save_ammo), nameof(save_ammo.NeedsSave))]
    public static class EmptyAmmoSave
    {
        public static bool Enabled = true;

        [HarmonyPostfix]
        private static void Postfix(ref bool __result) { if (Enabled) __result = true; }
    }
}
