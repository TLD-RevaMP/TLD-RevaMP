using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game ran out of physics materials and crashed: `[Physics.PhysX] PxPhysics::createMaterial: limit of 64K materials
    /// reached.` then `Crash!!!` (2026-11-30, a test world with ~1,300 items and a sandstorm smashing crates into gibs).
    ///
    /// layerScript.FStart (every collider of every item, crate loot and gib, as it starts) keeps the collider's material
    /// to put back later (pickupable.ResetMaterial, after ChangeMaterial set the slide material): `dpm = col.material`.
    /// Unity's Collider.material GETTER makes a new copy of the material for that collider, and the copy is not destroyed
    /// with the item. PhysX allows 65,535. Measured: a new world 503 materials, +100 crates 1,058, a 2-minute storm over
    /// them 2,341 while the items fell 336 -> 172; the count never went down.
    ///
    /// Here FStart reads col.sharedMaterial (the same material, not copied). Nothing in the game or RevaMP changes a
    /// collider's material values, only swaps the whole material (ChangeMaterial / ResetMaterial), so friction and bounce
    /// are the same. A collider with no material keeps none (the game's copy of the default has the default values).
    ///
    /// Enabled false: the game's getter (a copy per collider).
    [HarmonyPatch(typeof(layerScript), nameof(layerScript.FStart))]
    public static class SharedPhysicMaterials
    {
        public static bool Enabled = true;
        public static long Shared, Copied;
        public static int Patched;

        private static readonly MethodInfo Getter = GameLookups.PropertyGetter(typeof(Collider), nameof(Collider.material));
        private static readonly MethodInfo MaterialM = new System.Func<Collider, PhysicMaterial>(Material).Method;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            Patched = 0;
            foreach (var ins in instructions)
            {
                if (ins.Calls(Getter)) { ins.opcode = OpCodes.Call; ins.operand = MaterialM; Patched++; }
                yield return ins;
            }
            if (Patched != 1) Plugin.Log.LogWarning("SharedPhysicMaterials: patched " + Patched + " of 1 material reads in layerScript.FStart");
        }

        private static PhysicMaterial Material(Collider col)
        {
            if (!Enabled) { Copied++; return col.material; }
            Shared++;
            return col.sharedMaterial;
        }
    }
}
