using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Three pushes grew with the frame rate. The game adds them once a frame at their full strength, and Unity adds up
    /// what comes before a physics step: at 144 fps a bike gets 2.4 times the balancing torque it gets at 60, at 30 fps
    /// half of it. The three are a bike's balance (carscript.Balance; first described by the TLDDejank mod), pushing a
    /// vehicle by its push grip (fpscontroller.Move: bikes and cars alike) and the sled's drive (szankoScript.Update).
    ///
    /// Each is now scaled to what 60 fps gives. A long frame counts as 15 fps at most, so a hitch isn't one huge push.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.FrameRateForces.Enabled
    [HarmonyPatch]
    public static class FrameRateForces
    {
        public static bool Enabled = true;
        public static int PatchedBalance, PatchedHandlebars, PatchedSled;

        private static float Scale => !Enabled || Time.inFixedTimeStep ? 1f : ScaleFor(Time.deltaTime);
        public static float ScaleFor(float deltaTime) => Mathf.Min(deltaTime * 60f, 4f);

        [HarmonyPatch(typeof(carscript), nameof(carscript.Balance)), HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Balance(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch("FrameRateForces.Balance", instructions)
                .Calls(GameLookups.Method(typeof(Rigidbody), nameof(Rigidbody.AddRelativeTorque), new[] { typeof(Vector3) }), GameLookups.Method(typeof(FrameRateForces), nameof(Torque)), 1)
                .Result(ref PatchedBalance);

        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.Move)), HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Handlebars(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch("FrameRateForces.Handlebars", instructions)
                .Calls(GameLookups.Method(typeof(Rigidbody), nameof(Rigidbody.AddForceAtPosition), new[] { typeof(Vector3), typeof(Vector3) }), GameLookups.Method(typeof(FrameRateForces), nameof(ForceAt)), 1)
                .Result(ref PatchedHandlebars);

        [HarmonyPatch(typeof(szankoScript), "Update"), HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Sled(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch("FrameRateForces.Sled", instructions)
                .Calls(GameLookups.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3) }), GameLookups.Method(typeof(FrameRateForces), nameof(Force)), 1)
                .Result(ref PatchedSled);

        public static void Torque(Rigidbody body, Vector3 torque) => body.AddRelativeTorque(torque * Scale);
        public static void ForceAt(Rigidbody body, Vector3 force, Vector3 position) => body.AddForceAtPosition(force * Scale, position);
        public static void Force(Rigidbody body, Vector3 force) => body.AddForce(force * Scale);
    }
}
