using UnityEngine;

namespace TLDRevamp.Net
{
    /// The pose an owner sends for an object: where its body was at the last physics step. A state's stamp is that step's
    /// time (Entities.TickOwnedState), and the copies play the states back on that clock. A body drawn interpolated (our
    /// own car with Smooth motion on, an item we drag: Fixes.SmoothMotion) has its transform up to one physics step behind
    /// its body, by an amount that changes every frame: read from the transform, every state was off by 0-20 ms of the
    /// object's motion — up to 50 cm per state at 90 km/h, at random, and every copy of the car corrected at every state
    /// (playtest 2026-12-18: the host drove, the passenger "experiencing heavy lag on the car"). The body's own pose is the
    /// one that belongs to the stamp. Frames of the same state (a car carrying an item) are read the same way, so the two
    /// never mix a drawn pose with a physics one.
    /// Only for a body that is simulated here (not kinematic) and interpolated; anything else is drawn where its body is.
    /// A body farther than MaxGapM from its transform is not trusted (the transform was moved this frame, a floating-origin
    /// shift not yet synced into physics): the transform is read then, as before.
    internal static class OwnerPose
    {
        /// A/B: false = poses are read from the transforms (before 2026-12-19).
        public static bool FromBody = true;
        public static float MaxGapM = 25f;
        public static long BodyReads, GapRefused;

        internal static bool UseBody(bool kinematic, bool interpolated, float gapSqr)
        {
            if (!FromBody || kinematic || !interpolated) return false;
            if (gapSqr > MaxGapM * MaxGapM) { GapRefused++; return false; }
            return true;
        }

        /// `body` is the rigidbody on `t` itself (none: the transform's pose).
        internal static void Read(Transform t, Rigidbody body, out Vector3 pos, out Quaternion rot)
        {
            pos = t.position; rot = t.rotation;
            if (body == null) return;
            var bp = body.position;
            if (!UseBody(body.isKinematic, body.interpolation != RigidbodyInterpolation.None, (bp - pos).sqrMagnitude)) return;
            pos = bp; rot = body.rotation; BodyReads++;
        }

        /// The frame of a car (or anything that carries): a point and a rotation in it, from the same pose Read gives.
        internal static void InFrame(Transform frame, Vector3 pos, Quaternion rot, out Vector3 lp, out Quaternion lq)
        {
            Read(frame, frame.GetComponent<Rigidbody>(), out var fp, out var fq);
            var inv = Quaternion.Inverse(fq);
            lp = inv * (pos - fp);
            lp = new Vector3(lp.x / frame.lossyScale.x, lp.y / frame.lossyScale.y, lp.z / frame.lossyScale.z);
            lq = inv * rot;
        }
    }
}
