using System.Collections;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Two coroutines were started again every frame while the first one still ran, so hundreds ran side by side doing the
    /// same: aiscript.stopFleeing (a fleeing animal) and poiScript.DoConnectRope (a building whose power lines find no pole;
    /// each of them searches all ropes twice a second, 50 times).
    ///
    /// One runs for each animal and building; the others end at once. Unity ends coroutines without a word when their object
    /// is switched off, so "still running" means it was seen moving a moment ago, not a mark that could stay set.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.RepeatedCoroutines.Enabled
    [HarmonyPatch]
    public static class RepeatedCoroutines
    {
        public static bool Enabled = true;
        public static long Dropped;

        private sealed class Beat { public float At = float.NegativeInfinity; }
        private static readonly ConditionalWeakTable<object, Beat> Beats = new ConditionalWeakTable<object, Beat>();

        [HarmonyPatch(typeof(aiscript), "stopFleeing"), HarmonyPostfix]
        private static void Fleeing(aiscript __instance, ref IEnumerator __result) => __result = One(__instance, __result, 0.5f);

        [HarmonyPatch(typeof(poiScript), "DoConnectRope"), HarmonyPostfix]
        private static void PowerLines(poiScript __instance, ref IEnumerator __result) => __result = One(__instance, __result, 1.5f);   // it waits 0.5 s between tries

        private static IEnumerator One(object owner, IEnumerator game, float quietS)
        {
            if (!Enabled) return game;
            var beat = Beats.GetOrCreateValue(owner);
            if (Time.time - beat.At < quietS) { Dropped++; return Nothing(); }
            beat.At = Time.time;
            return Run(beat, game);
        }

        private static IEnumerator Run(Beat beat, IEnumerator game)
        {
            while (game.MoveNext())
            {
                beat.At = Time.time;
                yield return game.Current;
            }
            beat.At = float.NegativeInfinity;
        }

        private static IEnumerator Nothing() { yield break; }
    }
}
