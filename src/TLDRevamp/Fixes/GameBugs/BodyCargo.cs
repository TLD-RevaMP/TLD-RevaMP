using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A body carried in a car stayed part of the car after it was taken out. mountStuff.Store runs once for each limb and
    /// each time notes the parent of all of them as the place to go back to. From the second limb on that parent is the car.
    ///
    /// A limb that is in the container already keeps what was noted first.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.BodyCargo.Enabled
    [HarmonyPatch(typeof(mountStuff), nameof(mountStuff.Store))]
    public static class BodyCargo
    {
        public static bool Enabled = true;

        [HarmonyPrefix]
        private static void Prefix(mountStuff __instance, pickupable _p, out List<(pickupable Limb, Transform Parent)> __state)
        {
            __state = null;
            if (!Enabled || _p == null || _p.tosave == null || _p.tosave.ragdollPos == null) return;
            foreach (var limb in _p.tosave.ragdollPos.ps)
                if (limb != null && limb.transform.parent == __instance.transform)
                    (__state ??= new List<(pickupable, Transform)>()).Add((limb, limb.parentBeforeMount));
        }

        [HarmonyPostfix]
        private static void Postfix(List<(pickupable Limb, Transform Parent)> __state)
        {
            if (__state != null) foreach (var (limb, parent) in __state) limb.parentBeforeMount = parent;
        }
    }
}
