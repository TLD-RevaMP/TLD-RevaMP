using HarmonyLib;
using UnityEngine;
using Ent = TLDRevamp.Net.Entities.Ent;

namespace TLDRevamp.Net
{
    /// The siphon hose (Leszivocso, item 61) is six bodies in a chain of joints, every one a root object: LeszivocsoB0…B5.
    /// The item is B2 (its tosaveitemscript and ragdollchildpos: the other five are its limbs, all six its pickupables,
    /// each with B2 as its tosave); the ends B0 and B5 each carry a tankcapscript. Mounted on an open cap (the mount key,
    /// tubescript.TryAttach), an end is put on the cap and held there by a ConfigurableJoint to the cap's body (collisions
    /// between the two off). Both ends on: the fuel runs to the lower one (tubescript.Fill). One end on, the other in the
    /// hand: the left button drains through the loose end's own cap (tubescript.JustDrain, tankcapscript.Update). It is
    /// shared like a dead body (Entities.Ragdoll): the limbs' poses ride in its states.
    ///
    /// Playtest 2026-11-29: as the host the hose did nothing; drawing it from the inventory could take it out of the
    /// hands; set up by a joiner, the car or the can it filled flew off. What the session did to it:
    ///  - Stored, it was loose. The game's PickedUp counts the pickupable in the hand, IsStored looked at B2's own: a hose
    ///    stored by an end was neither held nor stored in its states, so the server granted the claim of a player walking
    ///    past (BodyNear), and the hose left the inventory for their hands; drawn, the hand held an end of a copy chained
    ///    to the claimer's pose (a host and a player bot, `mp pbot take`, 2026-11-29). Any of its pickupables in the
    ///    inventory counts now.
    ///  - A copy collided: kinematic bodies at the owner's poses, the ends on the caps with no joint here to keep them out
    ///    of the cap's body (the owner's joint does that), so the car or can under them was pushed out every physics step.
    ///    The copy's B2 also stood on the B0 end: a dead body's states carry its first limb's pose (Entities.RagdollFrame).
    ///  - Touch claims (a player, a car or a moving item coming near: Entities.Cargo, BodyPush, ItemPush) took it from the
    ///    player using it. There it became a copy with its ends still joined to their car and can; on the claimer's machine
    ///    it had never been mounted and fell off.
    ///  - Grabbing an end of a copy claimed it only once that copy's limbs were tracked (a limb is no item's root).
    ///  - Draining another player's tank through it took nothing out of that tank: a copy's own fluid losses don't run
    ///    (Entities.CopyFluids), and the can filled from nothing.
    /// Now: a copy is kinematic, limbs included, and its colliders are triggers (rays still find it, to look at and grab); its
    /// states carry B2's own pose; only a pickup or the server's hand-off gives it to someone else, and a pickup of any
    /// segment claims it; becoming a copy here lets go of its caps, becoming ours again mounts each end shown on an open
    /// cap; a drain out of another player's tank is an edit to that player, like a pour.
    internal static class EntityHoses
    {
        /// A/B: false = hoses as before (2026-11-29).
        internal static bool Rules = true;
        /// An end whose joint anchor is shown this close to an open cap is taken to be on it when the hose becomes ours (on
        /// the owner's machine a mounted end's anchor sits within millimetres of its cap).
        internal static float MountedM = 0.15f;
        public static long EndsLetGo, EndsMounted, SegmentClaims, TouchClaimsSkipped, DrainEdits, LimbsUnfrozen;

        /// The hose's middle body (B2), when `it` is a siphon hose: its T1/T2 are the two ends.
        internal static tubescript MainOf(tosaveitemscript it) =>
            Rules && !ReferenceEquals(it, null) && it != null && it.ragdollPos != null ? it.GetComponent<tubescript>() : null;

        internal static bool Is(Ent e) => e != null && MainOf(e.Root) != null;

        /// A copy of a hose touches nothing here: every segment's collider a trigger. Rays still find a trigger
        /// (Physics.queriesHitTriggers is on), so it can be looked at and grabbed; with detectCollisions off, as a held
        /// copy has it, the pickup ray missed it (a test copy, 2026-11-29: "hit nothing"), and no layer is both in the
        /// pickup ray's mask and clear of the items' and cars' layers (0 and 23 only, both collide with everything).
        internal static void Quiet(Ent e, bool quiet)
        {
            var main = MainOf(e.Root);
            if (main == null) return;
            foreach (var q in e.Root.ragdollPos.ps)
            {
                var t = q != null ? q.tube : null;
                if (t != null && t.C != null && t.C.isTrigger != quiet) t.C.isTrigger = quiet;
            }
        }

        /// One of the hose's own pickupables (B0…B5).
        internal static bool SegmentOf(Ent e, pickupable p)
        {
            var rp = Is(e) ? e.Root.ragdollPos : null;
            if (rp == null || rp.ps == null || p == null) return false;
            foreach (var q in rp.ps) if (q == p) return true;
            return false;
        }

        /// Any of an item's pickupables stored in the local player's inventory (a hose is stored by the end in the hand).
        internal static bool AnyStored(tosaveitemscript it)
        {
            var rp = Rules && it != null ? it.ragdollPos : null;
            if (rp == null || rp.ps == null) return false;
            foreach (var q in rp.ps)
                if (q != null && q.disableThisWhenStored != null && !q.disableThisWhenStored.gameObject.activeSelf && q.inInventory() > 0) return true;
            return false;
        }

        /// A copy shown stored: every segment and the hose's mesh (its own root object) hidden, as the game's inventory hides
        /// the one in the hand with the others parented under it (tubescript.Store).
        internal static void ShowStored(Ent e, bool stored)
        {
            var main = MainOf(e.Root);
            if (main == null) return;
            foreach (var q in e.Root.ragdollPos.ps)
                if (q != null && q.disableThisWhenStored != null && q.disableThisWhenStored.gameObject.activeSelf == stored) q.disableThisWhenStored.gameObject.SetActive(!stored);
            if (main.Graphic != null && main.Graphic.activeSelf == stored) main.Graphic.SetActive(!stored);
        }

        /// A copy: its limbs kinematic with the rest of it (ApplyProxyBodies holds only the bodies under the item's root,
        /// and none of a hose's limbs is), moving with B2 until the owner's limb poses come in (EntityRagdolls.FollowRoot).
        /// Before, they hung on their joints from the kinematic B2: pressed against what lay under them with no give, and
        /// the end in a player's hand could not leave it.
        internal static void CopyLimbs(Ent e)
        {
            if (!Is(e)) return;
            foreach (var l in e.Root.ragdollPos.childs)
            {
                var rb = l != null ? l.GetComponent<Rigidbody>() : null;
                if (rb != null && !rb.isKinematic) { rb.isKinematic = true; if (!e.MadeKinematic.Contains(rb)) e.MadeKinematic.Add(rb); }
            }
            EntityRagdolls.FollowRoot(e);
        }

        /// Becoming a copy here: its ends let go of their caps. Kept, an end of a kinematic copy stayed joined to our car or
        /// can (a locked joint on a kinematic body: the car or can goes where the new owner's poses put the hose).
        internal static void CopyNow(Ent e)
        {
            var main = MainOf(e.Root);
            if (main == null) return;
            LetGo(main.T1, e); LetGo(main.T2, e);
        }

        private static void LetGo(tubescript end, Ent e)
        {
            if (end == null || !end.isAttached) return;
            end.Detach();
            EndsLetGo++;
            Plugin.Log.LogInfo($"hose {e.NetId}: {end.name} let go of its cap (a copy here now, owner {e.OwnerId})");
        }

        /// Ours again (a pickup, the hand-off, a player leaving): each end its owner had on a cap is mounted here too, as the
        /// copy showed it. The game keeps no record of a mounted end (tubescript is not saved), so this is all there is.
        internal static void OwnedNow(Ent e)
        {
            var main = MainOf(e.Root);
            if (main == null || e.Stored || !e.Root.gameObject.activeInHierarchy) return;
            Mount(main.T1, main, e); Mount(main.T2, main, e);
        }

        private static void Mount(tubescript end, tubescript main, Ent e)
        {
            if (end == null || end.isAttached || !end.gameObject.activeInHierarchy) return;
            // the end's joint anchor is what sits on the cap (tubescript.AddJoint): B5's is 0.17 m from its origin
            var cap = CapAt(end.transform.TransformPoint(end.connectAnchor), main);
            if (cap == null) return;
            end.Attach(cap);
            EndsMounted++;
            Plugin.Log.LogInfo($"hose {e.NetId}: {end.name} mounted on {cap.transform.root.name}'s cap, as it was shown");
        }

        /// The open cap nearest `at` within MountedM that the game would let an end go on (fpscontroller: not canttube, not
        /// a tube's, valve open), not one of this hose's own; its object needs a body (tubescript.AddJoint joins it).
        internal static tankcapscript CapAt(Vector3 at, tubescript main)
        {
            tankcapscript best = null; float bestD = MountedM * MountedM;
            foreach (var c in Object.FindObjectsOfType<tankcapscript>())
            {
                if (c == null || c.canttube || c.tube || c.valve <= 0f || c.Tank == null) continue;
                if (c == main.T1.owncap || c == main.T2.owncap || c == main.T1.cap || c == main.T2.cap) continue;
                if (c.transform.root.GetComponent<Rigidbody>() == null) continue;
                float d = (c.transform.position - at).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        /// The touch claims (near or contact, by a player, a car, an item, a rabbit): not for a hose. It is too light to
        /// shove anything, a copy of it collides with nothing, and a touch took it from the player using it.
        internal static bool ByTouch(Entities.ClaimReason reason) =>
            reason == Entities.ClaimReason.CargoNear || reason == Entities.ClaimReason.CargoContact ||
            reason == Entities.ClaimReason.BodyNear || reason == Entities.ClaimReason.BodyContact ||
            reason == Entities.ClaimReason.ItemNear || reason == Entities.ClaimReason.ItemContact ||
            reason == Entities.ClaimReason.RabbitObjectNear || reason == Entities.ClaimReason.RabbitObjectContact;

        /// What a car's owner takes over because it lies in the car. Mounting an end is letting go of it (fpscontroller: Drop,
        /// then TryAttach): the owner of the car took the hose from the player using it before their game had shown the end
        /// on the cap, and there it fell off (two games, 2026-12-01). So a hose with an end on a cap stays with its user, and
        /// one just let go is left alone until its poses have come in; one that only lies there is taken a moment later.
        private static bool ByLying(Entities.ClaimReason reason) =>
            reason == Entities.ClaimReason.CargoRelease || reason == Entities.ClaimReason.Contents || reason == Entities.ClaimReason.ContentsPlaced;
        internal const float SettleS = 2f;
        /// A/B: false = taken at once, as before 2026-12-22.
        internal static bool KeepInUse = true;
        public static long InUseKept;

        private static bool InUse(Ent e)
        {
            if (Time.realtimeSinceStartup - e.LetGoAt < SettleS) return true;
            var main = MainOf(e.Root);
            return OnCap(main.T1, main) || OnCap(main.T2, main);
        }
        private static bool OnCap(tubescript end, tubescript main) => end != null && CapAt(end.transform.TransformPoint(end.connectAnchor), main) != null;

        internal static bool SkipTouchClaim(Ent e, Entities.ClaimReason reason)
        {
            if (!Is(e)) return false;
            if (ByLying(reason)) { if (!KeepInUse || !InUse(e)) return false; InUseKept++; return true; }
            if (!ByTouch(reason)) return false;
            TouchClaimsSkipped++;
            return true;
        }

        // ---- draining another player's tank: the loose end's cap pours out of the mounted end's tank

        private static mainscript.fluidcontainer _draining;

        /// The fluid the hose is pouring out of right now (tankcapscript.Update of its loose end): a loss CopyFluids lets run.
        internal static bool Draining(mainscript.fluidcontainer f) => f != null && ReferenceEquals(f, _draining);

        [HarmonyPatch(typeof(tankcapscript), "Update")]
        private static class DrainOutOfCopy
        {
            [HarmonyPrefix]
            private static void Prefix(tankcapscript __instance, out float __state)
            {
                __state = -1f;
                if (!Rules || __instance.Tank == null || __instance.valve <= 0f || !Entities.InSession) return;
                // a cap of ours pouring out of a copy's tank: only a hose's end has a tank that isn't its own object's
                if (!Entities.IsProxy(__instance.Tank) || Entities.IsProxy(__instance)) return;
                var seg = __instance.transform.parent;
                if (seg == null || seg.GetComponent<tubescript>() == null || __instance.Tank.F == null) return;
                __state = __instance.Tank.F.GetAmount();
                _draining = __instance.Tank.F;
            }

            [HarmonyPostfix]
            private static void Postfix(tankcapscript __instance, float __state)
            {
                if (__state < 0f) return;
                _draining = null;
                if (__instance.Tank == null || __instance.Tank.F == null || __instance.Tank.F.GetAmount() >= __state) return;
                DrainEdits++;
                Entities.HoseDrained(__instance.Tank);
            }
        }

        // ---- the loose end's valve, open with nobody holding it

        public static long ValvesClosed;

        /// Only the hand that holds the hose moves the loose end's valve (tubescript.JustDrain, from fpscontroller). Let go
        /// while draining, or handed to another player with an end on a cap, it stayed open and the tank ran out onto the
        /// ground. In single player too.
        [HarmonyPatch(typeof(tubescript), "Update")]
        private static class NobodyDrains
        {
            [HarmonyPostfix]
            private static void Postfix(tubescript __instance)
            {
                if (!Rules || !__instance.isMain || !(Open(__instance.T1) || Open(__instance.T2))) return;
                var it = __instance.p != null ? __instance.p.tosave : null;   // isMain is not the body the item is on (B2)
                if (MainOf(it) == null || it.ragdollPos.ps == null || Entities.InSession && Entities.IsProxy(it)) return;
                foreach (var q in it.ragdollPos.ps) if (q != null && q.pickedUp) return;
                if (Open(__instance.T1)) __instance.T1.owncap.valve = 0f;
                if (Open(__instance.T2)) __instance.T2.owncap.valve = 0f;
                ValvesClosed++;
            }
            private static bool Open(tubescript end) => end != null && end.owncap != null && end.owncap.valve > 0f;
        }

        // ---- a hose from a building's fixed set: its limbs frozen for good

        /// fixedSpawnScript.FStart makes every body of a building's fixed set kinematic and the item streamer lets each item
        /// go by its own body (tosaveitemscript.DistUnFreezeRB). A hose's five limbs are no item's body: they stayed frozen
        /// until the world was saved and loaded again, and an end in the hand could not leave B1 (the start house's hose,
        /// single player and the host alike; the hose a joiner took worked, its copy's limbs came from the record). Now they
        /// go with B2.
        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.DistUnFreezeRB))]
        private static class LimbsGoWithTheHose
        {
            [HarmonyPostfix]
            private static void Postfix(tosaveitemscript __instance)
            {
                var main = MainOf(__instance);
                if (main == null || __instance.RB == null || __instance.RB.isKinematic || __instance.ragdollPos.freezed) return;
                if (Entities.InSession && Entities.IsProxy(__instance)) return;
                foreach (var l in __instance.ragdollPos.childs)
                {
                    var rb = l != null ? l.GetComponent<Rigidbody>() : null;
                    if (rb == null || !rb.isKinematic) continue;
                    var p = l.GetComponent<pickupable>();
                    if (p != null && (p.inRightHand || p.physlock != null)) continue;
                    rb.isKinematic = false;
                    LimbsUnfrozen++;
                }
            }
        }

        internal static string Stats => "{\"rules\":" + (Rules ? "true" : "false") + ",\"endsLetGo\":" + EndsLetGo + ",\"endsMounted\":" + EndsMounted +
            ",\"segmentClaims\":" + SegmentClaims + ",\"touchClaimsSkipped\":" + TouchClaimsSkipped + ",\"drainEdits\":" + DrainEdits + ",\"limbsUnfrozen\":" + LimbsUnfrozen + ",\"inUseKept\":" + InUseKept + ",\"valvesClosed\":" + ValvesClosed + "}";
    }

    public static partial class Entities
    {
        /// A hose drained this tank, another player's copy: their edit (a pour).
        internal static void HoseDrained(tankscript t) => PouredHere(t);

        /// Picking up a segment of a hose copy: the hose (its limbs are not under the item, Entities.Leases' lookup misses them).
        internal static Ent HoseCopyOf(pickupable p)
        {
            var it = p != null ? p.tosave : null;
            if (EntityHoses.MainOf(it) == null) return null;
            var e = OwnEntity(it);
            return e != null && e.Proxy && EntityHoses.SegmentOf(e, p) ? e : null;
        }
    }
}
