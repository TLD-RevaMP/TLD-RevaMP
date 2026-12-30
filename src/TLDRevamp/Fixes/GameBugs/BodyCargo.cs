using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A body carried in a car stayed part of the car after it was taken out. mountStuff.Store runs once for each limb and
    /// each time notes the parent of all of them as the place to go back to. From the second limb on that parent is the car.
    ///
    /// A limb that is in a container already (this one, or another of the car's) keeps what was noted first.
    ///
    /// Taking the body out by one limb (pickupable.UnPhysicsLock) then moves all of them out, but only that limb let go of
    /// the container: the others' locks are dropped too, or the body is still saved and sent as lying in the car.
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
                if (limb != null && limb.transform.parent != null && limb.transform.parent.GetComponent<mountStuff>() != null)
                    (__state ??= new List<(pickupable, Transform)>()).Add((limb, limb.parentBeforeMount));
        }

        [HarmonyPostfix]
        private static void Postfix(List<(pickupable Limb, Transform Parent)> __state)
        {
            if (__state != null) foreach (var (limb, parent) in __state) limb.parentBeforeMount = parent;
        }

        [HarmonyPatch(typeof(pickupable), nameof(pickupable.UnPhysicsLock)), HarmonyPostfix]
        private static void TakenOut(pickupable __instance)
        {
            if (!Enabled || __instance.tosave == null || __instance.tosave.ragdollPos == null) return;
            foreach (var limb in __instance.tosave.ragdollPos.ps)
                if (limb != null && limb.physlock != null && limb.transform.parent != limb.physlock.transform) limb.JustUnPhysicsLock();
        }
    }
}
