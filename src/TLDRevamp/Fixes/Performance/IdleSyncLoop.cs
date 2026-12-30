using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The loop of the game's own unfinished multiplayer (syncScript.SyncStuff) misses a `continue`: not connected, it
    /// waits and then walks every item in the world all the same, and from the first item again for each batch (found by
    /// the TLDDejank mod).
    ///
    /// It is only moved on while that multiplayer is connected. RevaMP's own doesn't use it.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.IdleSyncLoop.Enabled
    [HarmonyPatch(typeof(syncScript), nameof(syncScript.SyncStuff))]
    public static class IdleSyncLoop
    {
        public static bool Enabled = true;

        [HarmonyPostfix]
        private static void Postfix(ref IEnumerator __result) => __result = WhenConnected(__result);

        private static IEnumerator WhenConnected(IEnumerator game)
        {
            var second = new WaitForSeconds(1f);
            while (true)
            {
                while (Enabled && !syncScript.IsConnected()) yield return second;
                if (!game.MoveNext()) yield break;
                yield return game.Current;
            }
        }
    }
}
