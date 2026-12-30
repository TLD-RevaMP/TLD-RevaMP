using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The revolver jammed for good when it was put away while its cylinder turned: Unity ends a coroutine without a word
    /// when its object is switched off, so revolverScript.DoRotate never took back its "is turning" mark, and Update starts
    /// no other turn while that is set.
    ///
    /// A turn that is still marked half a second after it had to end is over: the cylinder goes where it was turning to.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.RevolverCylinder.Enabled
    [HarmonyPatch]
    public static class RevolverCylinder
    {
        private const float GraceS = 0.5f;
        private const int Frames = 3;   // seen overdue in as many: after a hitch the turn itself still ends in the first

        public static bool Enabled = true;
        public static long Freed;

        private sealed class Turn { public float Started; public int Overdue; }
        private static readonly ConditionalWeakTable<revolverScript, Turn> Turns = new ConditionalWeakTable<revolverScript, Turn>();

        [HarmonyPatch(typeof(revolverScript), "DoRotate"), HarmonyPostfix]
        private static void Starts(revolverScript __instance)
        {
            var turn = Turns.GetOrCreateValue(__instance);
            turn.Started = Time.time;
            turn.Overdue = 0;
        }

        [HarmonyPatch(typeof(revolverScript), "Update"), HarmonyPrefix]
        private static void Before(revolverScript __instance, ref bool ___isRotating)
        {
            if (!Enabled || !___isRotating || !Turns.TryGetValue(__instance, out var turn)) return;
            if (Time.time - turn.Started < __instance.duration + GraceS || ++turn.Overdue < Frames) return;
            ___isRotating = false;
            __instance.RotateTo(__instance.CylinderRotated);
            __instance.Refresh();
            Freed++;
        }
    }
}
