using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The Grass setting off did not take the grass off grassland. A terrain tile in a pure grass biome is drawn with two
    /// materials, the terrain's and the grass shader's (newTerrainTileScript.UpdMaterial: sharedMaterials = { material,
    /// grassMaterial }). With grass off the game sets sharedMaterial = material, which in Unity replaces only the first
    /// of the two: the grass material stayed, and every grassland tile kept drawing its grass (players, long known;
    /// Volkan 2026-12-06). The grass objects and the grass camera did switch off, so only the ground grass stayed.
    ///
    /// Now a tile whose grass should be off is drawn with its own material alone, as a tile outside grassland is. That
    /// is the case for every tile when the setting changes (mainscript.SettingsRefreshed walks them all) and for each
    /// new tile as it is made. A/B: false = before 2026-12-06.
    [HarmonyPatch(typeof(newTerrainTileScript), nameof(newTerrainTileScript.UpdMaterial))]
    public static class TerrainGrassOff
    {
        public static bool Enabled = true;
        /// Tiles given their own material back (bridge: get TLDRevamp.Fixes.TerrainGrassOff.Cleared).
        public static long Cleared;

        [HarmonyPostfix]
        private static void Postfix(newTerrainTileScript __instance, bool _grassEnabled)
        {
            if (!Enabled || __instance == null) return;
            var mr = __instance.mr;
            var own = __instance.material;
            var grass = __instance.grassMaterial;
            if (mr == null || own == null || grass == null) return;
            if (_grassEnabled && __instance.Grass()) return;                   // grass wanted: the game's two materials
            var mats = mr.sharedMaterials;
            if (mats.Length == 1 && mats[0] == own) return;                     // already its own material alone
            if (System.Array.IndexOf(mats, grass) < 0) return;                  // no grass on it: nothing of ours to undo
            mr.sharedMaterials = new[] { own };
            Cleared++;
        }
    }
}
