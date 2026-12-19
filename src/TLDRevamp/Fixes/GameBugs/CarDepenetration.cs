using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A body overlapping a car pushes the car out of it at up to the car's maxDepenetrationVelocity, in one physics step.
    /// That was the launch in a playtest (2026-12-18/19): a loose speedometer lying inside the dashboard threw a
    /// Car06P 270 m up (crash causes of 154 and 170 km/h at a 0.2 m/s touch), and a corpse whose limbs sat 4 cm inside
    /// the car as the driver got in jolted it 94 km/h and killed him (CrashJolt now keeps such a jolt out of the crash
    /// damage; this keeps it out of the car's motion). A car body's maxDepenetrationVelocity is held at CapMs or lower:
    /// what overlaps it is pushed out (light bodies move, a car barely), and the car comes off something it sank into
    /// gently. Collisions themselves are untouched (contacts, not depenetration). Only ever lowers the value, so LoadFreeze's
    /// settle (lower still, then its own restore) keeps working; this lowers it again at its next pass. A copy (a kinematic
    /// car) gets it too, so taking a car over meets it already capped. A/B: Enabled false = the game's value.
    public static class CarDepenetration
    {
        public static bool Enabled = true;
        public static float CapMs = 2f;
        public static float ScanEveryS = 1f;
        public static long Capped;
        private static float _scanAt = -1f;
        private static readonly List<Rigidbody> _cars = new List<Rigidbody>();

        /// Runner.FixedUpdate: a scan for cars every ScanEveryS, and their value held down every physics step.
        internal static void FixedTick()
        {
            if (!Enabled) return;
            float now = Time.realtimeSinceStartup;
            if (now - _scanAt >= ScanEveryS || now < _scanAt)
            {
                _scanAt = now;
                _cars.Clear();
                foreach (var car in Object.FindObjectsOfType<carscript>())
                {
                    var rb = car != null ? car.RB : null;
                    if (rb == null) rb = car != null ? car.GetComponent<Rigidbody>() : null;
                    if (rb != null) _cars.Add(rb);
                }
            }
            for (int i = 0; i < _cars.Count; i++)
            {
                var rb = _cars[i];
                if (rb == null || !(rb.maxDepenetrationVelocity > CapMs)) continue;
                rb.maxDepenetrationVelocity = CapMs;
                Capped++;
            }
        }
    }
}
