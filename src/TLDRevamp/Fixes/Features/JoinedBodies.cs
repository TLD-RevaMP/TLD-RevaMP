using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The bodies joined to a car: everything that hangs on it by a physics joint, and what hangs on those in turn. The
    /// game joins with Joint components (attachablescript.Attach: a ConfigurableJoint from a part to the car's body; a
    /// trailer's drawbar on the tow ball, the trailer on its drawbar (attachgripscript.J); a fuel hose on a tank cap
    /// (tubescript)), so a trailer, a trailer behind a trailer, a car on a tow line or a door on its hinge are all found
    /// the same way. A part parented to the car needs nothing: it is drawn with the car's transform.
    /// A joint names only the body it is joined to (Joint.connectedBody), so finding what hangs on a body means walking
    /// the joints: a Joint with either side in the group joins the other. The scene's joints are listed only when asked
    /// for another car or when the game makes or breaks a joint (the attach/detach hooks call Invalidate), not
    /// periodically: the old 0.5 s walk ran a physics overlap around every body in the group twice a second, up to 512
    /// colliders a body. Every frame the group is walked over that kept list of joints (no scene or physics query), so a
    /// joint destroyed with a deferred Destroy drops its bodies as soon as Unity drops it, and a joint added on a body
    /// already in the group joins what it holds at once.
    internal static class JoinedBodies
    {
        /// bodies in one car's group at most (a car, its doors and parts, two trailers and theirs)
        public const int MaxBodies = 64;
        public static long Scans;
        public static int LastBodies, LastScanFrame;
        public static double LastWalkMs, MaxWalkMs, TotalWalkMs;

        private static readonly List<Rigidbody> _bodies = new List<Rigidbody>();
        private static readonly HashSet<Rigidbody> _set = new HashSet<Rigidbody>();
        private static readonly List<Rigidbody> _check = new List<Rigidbody>();
        private static readonly List<Joint> _joints = new List<Joint>();
        // The scene's joints as endpoints, listed on Invalidate; each walked every Of so a destroyed one drops its side.
        private static readonly List<Joint> _edgeJoint = new List<Joint>();
        private static readonly List<Rigidbody> _edgeA = new List<Rigidbody>(), _edgeB = new List<Rigidbody>();
        private static Rigidbody _car;
        private static bool _dirty = true;

        /// The bodies joined to this car body, walked out from the car along its joints; never the car itself. The list is reused.
        internal static List<Rigidbody> Of(Rigidbody car)
        {
            if (car == null) { _car = null; _bodies.Clear(); _set.Clear(); LastBodies = 0; return _bodies; }
            if (car != _car) { _car = car; _dirty = true; }
            if (_dirty)
            {
                _dirty = false; Scans++; LastScanFrame = Time.frameCount;
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                ListJoints();
                Walk(car);
                LastWalkMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                TotalWalkMs += LastWalkMs;
                if (LastWalkMs > MaxWalkMs) MaxWalkMs = LastWalkMs;
            }
            else
            {
                Walk(car);
            }
            LastBodies = _bodies.Count;
            return _bodies;
        }

        /// Forget the kept list: the next Of looks again.
        internal static void Reset() { _car = null; _dirty = true; _bodies.Clear(); _set.Clear(); _edgeJoint.Clear(); _edgeA.Clear(); _edgeB.Clear(); }

        /// A joint was made or broken: the next Of lists the scene's joints again.
        internal static void Invalidate() { _dirty = true; }

        /// One scene search: the joints of the scene as (rigidbody, connected body) edges.
        private static void ListJoints()
        {
            _edgeJoint.Clear(); _edgeA.Clear(); _edgeB.Clear();
            var all = Object.FindObjectsOfType<Joint>();
            for (int i = 0; i < all.Length; i++)
            {
                var j = all[i];
                if (j == null) continue;
                var a = j.GetComponent<Rigidbody>();
                var b = j.connectedBody;
                if (a == null || b == null || a == b) continue;
                _edgeJoint.Add(j); _edgeA.Add(a); _edgeB.Add(b);
            }
        }

        /// The connected component of the car, in breadth-first order, using the kept edges and the joints on the
        /// bodies already in the group (a joint added on the car joins its part with no scene search).
        private static void Walk(Rigidbody car)
        {
            _bodies.Clear(); _set.Clear();
            _set.Add(car);
            bool more = true;
            while (more && _set.Count < MaxBodies)
            {
                more = false;
                _check.Clear(); _check.Add(car); _check.AddRange(_bodies);
                for (int k = 0; k < _check.Count; k++)
                {
                    var m = _check[k];
                    if (m == null) continue;
                    m.GetComponents(_joints);
                    for (int i = 0; i < _joints.Count; i++)
                    {
                        var j = _joints[i];
                        var other = j != null ? j.connectedBody : null;
                        if (other == null || other == m || _set.Contains(other)) continue;
                        if (Join(other)) more = true;
                    }
                }
                for (int i = 0; i < _edgeJoint.Count; i++)
                {
                    if (_edgeJoint[i] == null) continue;
                    var a = _edgeA[i]; var b = _edgeB[i];
                    if (a == null || b == null) continue;
                    bool ina = _set.Contains(a), inb = _set.Contains(b);
                    if (ina == inb) continue;
                    if (ina ? Join(b) : Join(a)) more = true;
                }
            }
            // drop destroyed bodies (Join skips them; this is only for the returned list's order)
            for (int i = _bodies.Count - 1; i >= 0; i--) if (_bodies[i] == null) _bodies.RemoveAt(i);
        }

        private static bool Join(Rigidbody rb)
        {
            if (rb == null || _set.Count >= MaxBodies || !_set.Add(rb)) return false;
            _bodies.Add(rb);
            return true;
        }

        /// attachablescript.Attach creates the game's part/hitch joints (all overloads go through Attach(Transform)).
        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Attach), new[] { typeof(Transform) })]
        private static class AttachHook
        {
            [HarmonyPrefix] private static void Prefix() => Invalidate();
        }

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Detach))]
        private static class DetachHook
        {
            [HarmonyPrefix] private static void Prefix() => Invalidate();
        }

        /// attachgripscript.FStart connects a trailer to its drawbar.
        [HarmonyPatch(typeof(attachgripscript), nameof(attachgripscript.FStart))]
        private static class GripHook
        {
            [HarmonyPrefix] private static void Prefix() => Invalidate();
        }

        /// tubescript connects a hose end to a tank cap with a joint of its own.
        [HarmonyPatch(typeof(tubescript), nameof(tubescript.Attach))]
        private static class HoseAttachHook
        {
            [HarmonyPrefix] private static void Prefix() => Invalidate();
        }

        [HarmonyPatch(typeof(tubescript), nameof(tubescript.Detach))]
        private static class HoseDetachHook
        {
            [HarmonyPrefix] private static void Prefix() => Invalidate();
        }
    }
}
