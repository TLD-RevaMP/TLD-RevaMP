using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The game's item streaming (itemPlaceRemoveScript, once a second) places stored items within itemSpawnDist and
    /// unfreezes every item within itemUnFreezeDist (tosaveitemscript.DistUnFreezeRB: isKinematic = false) — with no
    /// check that anything is under it yet. Arriving faster than the world generates (a teleport, a join at another
    /// player, a slow machine), items are dropped before the building's floor or the terrain collider exists: they fall
    /// through and are gone (farworld run 4: 242 m; run 10: a building's items 245 m down, on the host arriving).
    ///
    /// An item about to be unfrozen first looks straight down (1 km, solid colliders only, not its own): nothing there →
    /// it stays frozen this second and is asked again the next. Already unfrozen items are not checked again.
    ///
    /// Anything within 1 km was enough before: inside a building whose floor isn't there yet (the game places a building
    /// once the roads around it are done, its items stream in by distance) the ray found the terrain far under the floor,
    /// and the items fell (Volkan, 2026-11-10: "items in building fall under the ground since the buildings ground only
    /// loads later"; his autosave held a car, a bus front and ~30 items 320-410 m under the gas station). Now what it
    /// stands on must be within reach (NearM): the item's lowest collider to the nearest hit below. Out of reach it is held
    /// too, at most HoldMaxS, then let go as before.
    ///
    /// A car and the trailer hitched to it are let go together, when both have ground (HitchPairs): one let go alone
    /// while the other stays frozen is dragged by the joint. While a world loads nothing is let go (LoadFreeze).
    ///
    [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.DistUnFreezeRB))]
    public static class UnfreezeOnGround
    {
        public static float RayM = 1000f, NearM = 1.5f, HoldMaxS = 120f;
        public static long Held, Released, HeldFar, TimedOut;
        private static readonly RaycastHit[] _hits = new RaycastHit[16];
        private static readonly System.Collections.Generic.Dictionary<int, float> _held = new System.Collections.Generic.Dictionary<int, float>();
        private static readonly System.Collections.Generic.List<Collider> _cols = new System.Collections.Generic.List<Collider>();

        /// This item is being kept frozen here (nothing within reach under it yet): kinematic on purpose (health checks).
        internal static bool Holding(tosaveitemscript t) => t != null && _held.ContainsKey(t.GetInstanceID());

        /// Let go elsewhere (Entities.FreeOwnedCarAtWheel): no longer waited for.
        internal static void Forget(tosaveitemscript t) { if (t == null) return; int id = t.GetInstanceID(); _held.Remove(id); _reach.Remove(id); }

        [HarmonyPrefix, HarmonyPriority(Priority.Low)]
        private static bool Prefix(tosaveitemscript __instance, bool __runOriginal)
        {
            // an earlier prefix refused (Entities: a network copy): Harmony runs this one anyway. It raycast for every copy
            // in range each second, and could let a copy's hitch partner go against that refusal
            if (!__runOriginal) return false;
            if (Net.Tpa.Holding(__instance.RB) || LoadFreeze.Holding) return false;
            if (WaitForPlacing && __instance.RB != null && __instance.RB.isKinematic && PlacingQueued()) { HeldForPlacing++; return false; }
            if (__instance.RB == null || !__instance.RB.isKinematic || __instance.buried) return true;
            if (FlyersFree && __instance.GetComponent<randomFlyer>() != null) { FlyersLetGo++; return true; }
            if (_partnerCall) return true;   // let go with its hitch partner: both were checked there
            int id = __instance.GetInstanceID();
            var p = __instance.transform.position;
            bool ok = OnGround(__instance, id, out float nearest);
            bool something = nearest < float.MaxValue, partner = false;
            // a car and the trailer hitched to it go together: one let go while the other stays frozen drags it on the
            // joint (the frozen one doesn't give), and the one let go is thrown
            if (ok && HitchPairs && Hitchable(__instance))
                foreach (var q in Partners(__instance))
                    if (q.RB != null && q.RB.isKinematic && !q.buried && !OnGround(q, q.GetInstanceID(), out _)) { ok = false; partner = true; break; }
            if (ok)
            {
                if (_held.Remove(id)) Released++;
                _reach.Remove(id);
                if (HitchPairs && Hitchable(__instance)) LetPartnersGo(__instance);
                return true;
            }
            if (_held.Count > 4096) _held.Clear();   // ids of items long gone
            float now = Time.realtimeSinceStartup;
            if (!_held.TryGetValue(id, out float since))
            {
                _held[id] = now;
                Held++; if (something) HeldFar++; if (partner) HeldForPartner++;
                if (Held <= 10) Plugin.Log.LogWarning($"unfreeze held ({(partner ? "what it is hitched to has nothing under it" : something ? $"what is under it is {nearest:F1} m down" : "nothing under it")} yet): {__instance.name} at global {mainscript.GlobalFromUnityPos(p).ToString()}");
            }
            else if (now - since > HoldMaxS)
            {
                // still out of reach, or still nothing under it: what it stood on may be gone for good, or it was saved a
                // little into the ground (a car's pivot under the terrain: the ray starts under a one-sided collider and
                // never finds it, and the car stayed frozen for good); let go as before
                _held.Remove(id); _reach.Remove(id); TimedOut++;
                if (HitchPairs && Hitchable(__instance)) LetPartnersGo(__instance);
                return true;
            }
            return false;
        }

        /// Something solid under the item within its reach (loose items), or anything under it within RayM (items in or on
        /// something). nearest: how far down the first solid thing is (MaxValue: none).
        internal static bool OnGround(tosaveitemscript it, int id, out float nearest)
        {
            var root = it.transform.root;
            var p = it.transform.position;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 0.5f, Vector3.down, _hits, RayM, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            nearest = float.MaxValue;   // the hits come in no order
            Collider under = null;
            for (int i = 0; i < n; i++)
            {
                var c = _hits[i].collider;
                if (c == null || c.transform.root == root || NotGroundYet(c)) continue;
                if (_hits[i].distance < nearest) { nearest = _hits[i].distance; under = c; }
            }
            // the reach rule for loose items only: one in something (a car's trunk, bolted on) has that something as its
            // root, and its whole hierarchy's colliders (a car's ~200) were measured for each such item every second —
            // the streamer's once-a-second hitch grew from ~120 to ~300 ms (DevTest, 2026-11-10)
            bool loose = it.transform.parent == null;
            if (nearest < float.MaxValue && (!loose || nearest <= Reach(it, id, p) + NearM)) return true;
            if (nearest < float.MaxValue && loose && BuildingUnder && under.GetComponentInParent<poiScript>() != null) { BuildingCarried++; return true; }
            if (nearest < float.MaxValue && loose && GroundThere && !BuildingComing(p)) { GroundThereCarried++; return true; }
            return nearest < float.MaxValue && loose && Footprint && Supported(it);
        }

        /// What waits for a floor is an item over the terrain (or over nothing) whose building isn't there yet. An item
        /// over its building, the building loaded, is in the air where the game spawned it: a generated house puts some of
        /// its items metres up (a compass and a biscuit 3.4 and 7.9 m over the floors under them, OldHouse, 2026-11-29),
        /// and the game lets them fall at once. Held, they floated the whole HoldMaxS (a player: "floating items in
        /// buildings that are generated"). Now the first solid thing under the item being part of a building lets it go.
        /// A/B: false = before 2026-11-29 (held as any item out of reach).
        public static bool BuildingUnder = true;
        public static long BuildingCarried;

        /// A bat (randomFlyer: a generated house spawns a few around it) flies: nothing is ever under it. Held, it hung
        /// frozen 14-19 m over the terrain the whole HoldMaxS (OldHouse, 2026-11-29). A/B: false = held as any item.
        public static bool FlyersFree = true;
        public static long FlyersLetGo;

        /// The hold is for an item whose ground isn't there yet: a building whose floor comes later (the gas station's items
        /// over terrain 5-10 m under its floor, 2026-11-10). Anything out of reach under it was held the same, though, ground
        /// that was there included: a truck the game set down a little high over a field hung in the air (a player,
        /// 2026-11-29), up to HoldMaxS each time someone came near, and if they left sooner it was stored in the air and hung
        /// there at the next visit too; at a load the whole world waited for it (LoadFreeze). Now something under it, and no
        /// building still to come there (PendingBuildings: its chunk not made yet, a building near it waiting to be placed
        /// or not shown), lets it go as the game does. Nothing under it at all (terrain not made yet) still waits.
        /// A/B: false = before 2026-11-29 (out of reach waits, whatever is under it).
        /// Another item still frozen is no ground yet: what it stands on may be missing too. A sausage in a fridge in a
        /// generated house's well (2026-11-29) was let go at a load onto the fridge's shelf while the fridge itself still
        /// waited for the well; it had been saved 4 cm into the shelf, was pushed out downward, and fell ~220 m (the fridge,
        /// let go 3 s later, stayed). Now such an item counts once it is let go itself (a stack comes down from the bottom,
        /// a pass each). A network copy (its owner moves it) and a buried item (frozen for good) are ground as before.
        /// A/B: false = before 2026-11-29 (anything but the item itself is ground).
        public static bool FrozenNotGround = true;
        public static long FrozenSkipped;
        /// Set by the plugin (Net.Entities.IsPresentationCopy); unset (the unit tests), no item is a copy.
        internal static System.Func<Component, bool> IsCopy;
        internal static bool NotGroundYet(Collider c)
        {
            if (!FrozenNotGround) return false;
            var rb = c.attachedRigidbody;
            if (rb == null || !rb.isKinematic) return false;
            var t = c.GetComponentInParent<tosaveitemscript>();
            if (t == null || t.buried || (IsCopy != null && IsCopy(t))) return false;
            FrozenSkipped++;
            return true;
        }

        public static bool GroundThere = true;
        public static long GroundThereCarried;
        /// Set by the plugin (PendingBuildings.At); unset (the unit tests), a building is always taken to be coming.
        internal static System.Func<Vector3, bool> BuildingComingAt;
        private static bool BuildingComing(Vector3 p) => BuildingComingAt == null || BuildingComingAt(p);

        /// The ray goes down from the item's middle: a plank lying across a repair pit, or a trailer standing over one, has
        /// the pit's floor 3 m under its middle and its ends or wheels on the edges. Held for HoldMaxS (2 minutes in the
        /// air, then dropped), as if the floor were still to come (big world gas station: 3 planks held the whole 2 minutes,
        /// a trailer seen floating, YujiroX2 2026-11-11). Anything solid within NearM under the item's lowest point, anywhere
        /// under its footprint, carries it. A floor that isn't there yet is under none of it.
        /// A/B: Footprint false = the middle's ray only (before v0.69.2).
        public static bool Footprint = true;
        public static long FootprintCarried;
        private static readonly Collider[] _over = new Collider[32];
        private static bool Supported(tosaveitemscript it)
        {
            _cols.Clear(); it.transform.GetComponentsInChildren(false, _cols);
            var b = new Bounds(); bool any = false;
            foreach (var c in _cols)
            {
                if (c == null || !c.enabled || c.isTrigger || c is WheelCollider) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any) return false;
            const float up = 0.2f;   // what it rests on touches its lowest point
            var half = new Vector3(b.extents.x, (NearM + up) * 0.5f, b.extents.z);
            var centre = new Vector3(b.center.x, b.min.y + up - half.y, b.center.z);
            int n = Physics.OverlapBoxNonAlloc(centre, half, _over, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var root = it.transform.root;
            for (int i = 0; i < n; i++)
                if (_over[i] != null && _over[i].transform.root != root && !NotGroundYet(_over[i])) { FootprintCarried++; return true; }
            return false;
        }

        /// RevaMP places stored items a few per frame (FarItemLookup.Spread), so the streamer's once-a-second pass could let a
        /// car go before its wheels, doors and load were placed (they came 2-3 s later and the car jumped 22 cm, Volkan's
        /// 12-18 world), or a basket's contents before the basket took them (SpreadContainers). While placements are still
        /// queued nothing frozen is let go; the queue normally empties within the second. Past PlacingHoldS of a queue that
        /// never empties (driving through a dense area), the pass goes on as before.
        /// A/B: WaitForPlacing false = before.
        public static bool WaitForPlacing = true;
        public static float PlacingHoldS = 5f;
        public static long HeldForPlacing;
        /// Set by the plugin: since when FarItemLookup's queue has held placements without emptying (realtime, -1: empty);
        /// unset (the unit tests), never.
        internal static System.Func<float> PlacingQueuedSince;
        internal static bool PlacingQueued()
        {
            float since = PlacingQueuedSince != null ? PlacingQueuedSince() : -1f;
            return since >= 0 && Time.realtimeSinceStartup - since < PlacingHoldS;
        }

        /// Hitched cars and trailers (A/B: HitchPairs false = each on its own, as before).
        public static bool HitchPairs = true;
        public static long HeldForPartner, PartnersLetGo;
        private static bool _partnerCall;
        private static readonly System.Collections.Generic.List<tosaveitemscript> _partners = new System.Collections.Generic.List<tosaveitemscript>();

        /// A car or a trailer (the trailer's record points at its grip's part script, which knows the trailer).
        internal static bool Hitchable(tosaveitemscript it) => it.car != null || (it.attachable != null && it.attachable.utanfuto != null);

        /// The trailers hitched to this car, or the car this trailer is hitched to.
        internal static System.Collections.Generic.List<tosaveitemscript> Partners(tosaveitemscript it)
        {
            _partners.Clear();
            var root = it.transform.root;
            foreach (var g in TrailerGrip.All)
            {
                if (g == null || g.Grip == null || g.tosaveitem == null) continue;
                var at = g.tosaveitem.attachable;
                if (at == null || !at.attached || at.point == null) continue;
                var car = at.point.root;
                if (g.tosaveitem.transform.root == root) { var c = car.GetComponent<tosaveitemscript>(); if (c != null && c != it) _partners.Add(c); }
                else if (car == root && g.tosaveitem != it) _partners.Add(g.tosaveitem);
            }
            return _partners;
        }

        private static void LetPartnersGo(tosaveitemscript it)
        {
            var list = new System.Collections.Generic.List<tosaveitemscript>(Partners(it));
            _partnerCall = true;
            try
            {
                foreach (var q in list)
                {
                    if (q.RB == null || !q.RB.isKinematic) continue;
                    _held.Remove(q.GetInstanceID());
                    q.DistUnFreezeRB();
                    if (!q.RB.isKinematic) PartnersLetGo++;
                }
            }
            finally { _partnerCall = false; }
        }

        /// From the ray's start (0.5 m above the item's position) down to the item's lowest solid collider. A frozen item
        /// doesn't move: measured once while it waits.
        private static readonly System.Collections.Generic.Dictionary<int, float> _reach = new System.Collections.Generic.Dictionary<int, float>();
        private static float Reach(tosaveitemscript it, int id, Vector3 p)
        {
            if (_reach.TryGetValue(id, out float r)) return r;
            _cols.Clear(); it.transform.GetComponentsInChildren(false, _cols);
            float bottom = float.MaxValue;
            foreach (var c in _cols) if (c != null && c.enabled && !c.isTrigger && !(c is WheelCollider)) bottom = System.Math.Min(bottom, c.bounds.min.y);
            r = bottom == float.MaxValue ? 0.5f : System.Math.Max(0f, p.y + 0.5f - bottom);
            if (_reach.Count > 4096) _reach.Clear();
            _reach[id] = r;
            return r;
        }

        public static string Stats => "{\"enabled\":" + ("true") + ",\"held\":" + Held + ",\"heldFar\":" + HeldFar +
                                      ",\"released\":" + Released + ",\"timedOut\":" + TimedOut + ",\"waiting\":" + _held.Count +
                                      ",\"footprint\":" + (Footprint ? "true" : "false") + ",\"footprintCarried\":" + FootprintCarried + ",\"buildingUnder\":" + (BuildingUnder ? "true" : "false") + ",\"buildingCarried\":" + BuildingCarried + ",\"flyersLetGo\":" + FlyersLetGo + ",\"groundThere\":" + (GroundThere ? "true" : "false") + ",\"groundThereCarried\":" + GroundThereCarried + ",\"frozenNotGround\":" + (FrozenNotGround ? "true" : "false") + ",\"frozenSkipped\":" + FrozenSkipped + ",\"heldForPlacing\":" + HeldForPlacing + ",\"hitchPairs\":" + (HitchPairs ? "true" : "false") + ",\"heldForPartner\":" + HeldForPartner + ",\"partnersLetGo\":" + PartnersLetGo + "}";
    }
}
