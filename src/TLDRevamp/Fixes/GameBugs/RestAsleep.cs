using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A body comes back from a save awake: what lay still when it was saved (asleep, as PhysX keeps a body that has
    /// stopped) starts to move again when the game lets it go (tosaveitemscript.DistUnFreezeRB). A barrel lying on a slope
    /// only stays put asleep: Volkan's 12-18 world has 20 barrels resting on the terrain (their lowest point 0-3 cm into
    /// it when let go) that rolled 0.5-2.2 m at every load, the same in the game without RevaMP.
    ///
    /// Only at a load: while LoadFreeze holds and WindowS after (the release pass, and what the streamer lets go as its
    /// ground comes), never what is let go in normal play.
    ///
    /// Now a loose item let go with something solid touching its underside (a thin slab at its lowest point, under most of
    /// its footprint) goes back to sleep, as it was saved: it moves as soon as anything touches or pushes it. Not a car or
    /// anything on wheels or joints (its suspension and joints have to settle, and a sleeping car must not ignore the
    /// throttle), nor a network copy, nor what rests on another frozen saved item (it may still drop:
    /// UnfreezeOnGround.NotGroundYet). Something saved in the air falls as before.
    ///
    /// A/B: Enabled false = before.
    [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.DistUnFreezeRB))]
    public static class RestAsleep
    {
        public static bool Enabled = true;
        public static float RestM = 0.05f;   // how far under its lowest point what it rests on may be
        public static float WindowS = 10f;
        public static long Slept, Awake;
        private static readonly List<Collider> _cols = new List<Collider>();
        private static readonly Collider[] _over = new Collider[32];

        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(tosaveitemscript __instance, out bool __state) => __state = Enabled && __instance.RB != null && __instance.RB.isKinematic && LoadFreeze.InLoad(WindowS);

        [HarmonyPostfix]
        private static void Postfix(tosaveitemscript __instance, bool __state)
        {
            if (!__state) return;
            var rb = __instance.RB;
            if (rb == null || rb.isKinematic || __instance.transform.parent != null || __instance.car != null) return;
            if (UnfreezeOnGround.IsCopy != null && UnfreezeOnGround.IsCopy(__instance)) return;
            if (__instance.GetComponentInChildren<WheelCollider>() != null || __instance.GetComponentInChildren<Joint>() != null) return;
            if (!Resting(__instance)) { Awake++; return; }
            rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.Sleep();
            Slept++;
        }

        private static bool Resting(tosaveitemscript it)
        {
            _cols.Clear(); it.transform.GetComponentsInChildren(false, _cols);
            var b = new Bounds(); bool any = false;
            foreach (var c in _cols)
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any) return false;
            const float into = 0.05f;   // what it rests on reaches a little above its lowest point (contact offset, a slope)
            var half = new Vector3(b.extents.x * 0.8f, (RestM + into) * 0.5f, b.extents.z * 0.8f);
            var centre = new Vector3(b.center.x, b.min.y + into - half.y, b.center.z);
            int n = Physics.OverlapBoxNonAlloc(centre, half, _over, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var root = it.transform.root;
            for (int i = 0; i < n; i++)
                if (_over[i] != null && _over[i].transform.root != root && !UnfreezeOnGround.NotGroundYet(_over[i])) return true;
            return false;
        }

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"slept\":" + Slept + ",\"awake\":" + Awake + "}";
    }
}
