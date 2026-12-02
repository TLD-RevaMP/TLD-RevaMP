using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game's "toggle collision" for a carried glueable item (R: fpscontroller sets attachablescript.SetCollider every
    /// frame from attachableColliderDisableToggle) switches the item's pickup colliders (pickupable.cols) only. A fuel or
    /// oil cap has its own collider on the tankcap layer, outside those: with collision off the cap still hit everything
    /// (a player: "when you hold a large fuel tank with collision turned off, the fuel cap still has collision"; in game
    /// every capped item: engines, coolant tanks, barrels, every can and car fuel tank, 2026-11-29). Now the caps of the
    /// item go off with it there, and come back with its colliders (that toggle on, a drop, or a glue: pickupable.SetCollider
    /// true), only the ones this switched off: a cap that keeps its own collider off (tankcapscript.disableCollider) stays so.
    /// Not when a part is fitted into a slot (partslotscript turns the pickup colliders off through pickupable.SetCollider):
    /// an engine's oil cap in a car must stay openable. A/B: false = before 2026-11-29 (caps keep their collision).
    [HarmonyPatch]
    public static class HeldCapCollision
    {
        public static bool Enabled = true;
        public static long Off, Back;
        private static readonly HashSet<Collider> _off = new HashSet<Collider>();
        private static readonly List<tankcapscript> _caps = new List<tankcapscript>();
        private static readonly List<Collider> _cols = new List<Collider>();

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.SetCollider))]
        [HarmonyPostfix]
        private static void Toggled(attachablescript __instance, bool _enable)
        {
            if (!Enabled || __instance == null || __instance.tosave == null || __instance.tosave.P == null) return;
            if (_enable) Restore(__instance.tosave.P);
            else SwitchOff(__instance.tosave.P);
        }

        [HarmonyPatch(typeof(pickupable), nameof(pickupable.SetCollider))]
        [HarmonyPostfix]
        private static void PickupCollidersOn(pickupable __instance, bool _enabled)
        {
            if (Enabled && _enabled && __instance != null && _off.Count > 0) Restore(__instance);
        }

        private static void SwitchOff(pickupable p)
        {
            p.GetComponentsInChildren(true, _caps);
            foreach (var cap in _caps)
            {
                if (cap == null || cap.GetComponentInParent<pickupable>() != p) continue;   // a cap of another item in it
                cap.GetComponentsInChildren(true, _cols);
                foreach (var c in _cols)
                    if (c != null && !c.isTrigger && c.enabled) { c.enabled = false; _off.Add(c); Off++; }
            }
        }

        private static void Restore(pickupable p)
        {
            if (_off.Count == 0) return;
            p.GetComponentsInChildren(true, _cols);
            foreach (var c in _cols)
                if (c != null && _off.Remove(c)) { c.enabled = true; Back++; }
            if (_off.Count > 256) _off.RemoveWhere(c => c == null);
        }
    }
}
