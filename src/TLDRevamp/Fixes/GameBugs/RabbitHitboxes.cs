using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A car that runs into a living rabbit from behind stops dead, and the rabbit runs on unhurt (a player, 2026-12-14:
    /// "they never get hit, they just stop my car").
    ///
    /// A living rabbit (itemdatabase "Nyul": aiscript + ragdollactivatescript) has two solid hitboxes, the ragdoll's
    /// animColliders "HeadCollider" and "BodyCollider". They sit on ragdoll limbs (picsafej, picsahat) that stay
    /// kinematic until it dies, moved by the run animation. To PhysX a kinematic body is an immovable wall, so a car that
    /// meets one loses its speed in one physics step. The touch also goes to that limb, not to the breakablescript on the
    /// rabbit's root, so the game's hit rule (relative speed at least health, 8-10 m/s) never runs.
    /// Head-on, a car meets the rabbit's own body first: the root's MainCollider and FeetCollider, on a dynamic rigidbody
    /// of 0.6-0.8 kg. From behind, the body hitbox reaches out past it.
    /// Measured on the bench, with a car from behind at 60, 70 and 90 km/h and a rabbit fleeing at 30-44 km/h: the car
    /// dropped to 0-11 km/h in one step and the rabbit lived in 4 of 5 runs. The same happens without TLD RevaMP (the
    /// bare game: 60 and 70 km/h fell to 1.6 and 0.7 km/h on the BodyCollider): the colliders come from the game's prefab.
    /// With this fix, in the same build: 60, 80 and 90 km/h kept 59.6, 79.2 and 88.8 km/h a quarter second after the
    /// touch and the rabbit was killed by the game's own rule each time; switched off, 60 and 90 km/h fell to 1.9 and 3.1.
    ///
    /// So a living creature's solid hitboxes ignore the colliders of every car near it (Physics.IgnoreCollision per pair,
    /// given before the car gets there). A car then meets the rabbit's own body, and the game's rule decides: a hit at
    /// health or more kills it; a softer one shoves the 0.6 kg rabbit aside without slowing the car. Raycasts (shots, the
    /// player's look, the creatures' eyes) still hit the hitboxes: IgnoreCollision changes contacts only. A dead rabbit's
    /// hitboxes are switched off by the game, and its ragdoll limbs collide with cars as before.
    public static class RabbitHitboxes
    {
        public static bool Enabled = true;
        public static long Tracked, Passes, Repaired, Scans;
        internal const float ReachM = 60f;     // a car this near a living creature gets its pass: 0.2 s ahead even at 300 m/s
        internal const float EveryS = 0.2f;
        internal const float RecountS = 2f;     // a near car's colliders are counted again this often (a part put on)
        internal const int MaxPasses = 4096;    // forgotten all at once beyond this (destroyed cars' entries); given again when near

        private sealed class Creature { public aiscript Ai; public Collider[] Boxes; }
        private struct Pass { public int Count; public Collider First; public float CountedAt; }

        private static readonly List<Creature> Living = new List<Creature>();
        private static readonly Dictionary<long, Pass> Given = new Dictionary<long, Pass>();
        private static readonly List<Collider> Solid = new List<Collider>();
        private static float _next;

        internal static int LivingCount => Living.Count;

        /// A creature that has hitboxes on kinematic limbs while it lives (the rabbit).
        internal static void Track(aiscript ai)
        {
            if (ai == null || ai.ragdoll == null || ai.ragdoll.animColliders == null) return;
            var boxes = new List<Collider>();
            foreach (var c in ai.ragdoll.animColliders) if (c != null && !c.isTrigger) boxes.Add(c);
            if (boxes.Count == 0) return;
            Living.Add(new Creature { Ai = ai, Boxes = boxes.ToArray() });
            Tracked++;
        }

        internal static void Tick()
        {
            if (!Enabled || Time.time < _next) return;
            _next = Time.time + EveryS;
            Scans++;
            var cars = mainscript.s != null ? mainscript.s.Cars : null;
            if (Given.Count > MaxPasses) Given.Clear();
            for (int i = Living.Count - 1; i >= 0; i--)
            {
                var c = Living[i];
                if (c.Ai == null || !c.Ai.alive) { Living.RemoveAt(i); continue; }
                if (cars == null) continue;
                var at = c.Ai.transform.position;
                foreach (var car in cars)
                {
                    if (car == null) continue;
                    if ((car.transform.position - at).sqrMagnitude > ReachM * ReachM) continue;
                    var root = car.transform.root;
                    foreach (var box in c.Boxes) if (box != null) Give(box, root);
                }
            }
        }

        /// The hitbox ignores every solid collider of this car, unless it already does (counted again now and then: a
        /// part put on brings new colliders; a pass lost - a collider switched off and on - is given again).
        private static void Give(Collider box, Transform car)
        {
            long key = ((long)box.GetInstanceID() << 32) ^ (uint)car.GetInstanceID();
            bool had = Given.TryGetValue(key, out var p);
            bool holds = had && p.First != null && Physics.GetIgnoreCollision(box, p.First);
            if (holds && Time.time - p.CountedAt < RecountS) return;
            Solid.Clear();
            foreach (var col in car.GetComponentsInChildren<Collider>(false)) if (col != null && col.enabled && !col.isTrigger) Solid.Add(col);
            if (holds && Solid.Count == p.Count) { p.CountedAt = Time.time; Given[key] = p; return; }
            foreach (var col in Solid) Physics.IgnoreCollision(box, col, true);
            Given[key] = new Pass { Count = Solid.Count, First = Solid.Count > 0 ? Solid[0] : null, CountedAt = Time.time };
            if (had) Repaired++; else Passes++;
        }

        internal static string Stats() =>
            "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"living\":" + Living.Count + ",\"tracked\":" + Tracked + ",\"passes\":" + Passes +
            ",\"repaired\":" + Repaired + ",\"scans\":" + Scans + "}";

        [HarmonyPatch(typeof(aiscript), "Start")]
        private static class StartPatch
        {
            [HarmonyPostfix]
            private static void Postfix(aiscript __instance) => Track(__instance);
        }
    }
}
