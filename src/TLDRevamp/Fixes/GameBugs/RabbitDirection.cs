using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Rabbits hardly moved along one axis of the world and were thrown along it when they fell: movecreaturescript.Move
    /// starts from (velocity.x, 0, velocity.y), the falling speed where the sideways one belongs.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.RabbitDirection.Enabled
    [HarmonyPatch(typeof(movecreaturescript), nameof(movecreaturescript.Move))]
    public static class RabbitDirection
    {
        public static bool Enabled = true;
        public static int Patched;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            new GamePatch(nameof(RabbitDirection), instructions)
                .Loads(GameLookups.Field(typeof(Vector3), nameof(Vector3.y)), GameLookups.Method(typeof(RabbitDirection), nameof(Sideways)), 1)
                .Result(ref Patched);

        public static float Sideways(Vector3 velocity) => Enabled ? velocity.z : velocity.y;
    }
}
