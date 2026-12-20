using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The bodies joined to a car: everything that hangs on it by a physics joint, and what hangs on those in turn. The
    /// game joins with Joint components (attachablescript.Attach: a ConfigurableJoint from a part to the car's body; a
    /// trailer's drawbar on the tow ball, the trailer on its drawbar (attachgripscript.J); a fuel hose on a tank cap
    /// (tubescript)), so a trailer, a trailer behind a trailer, a car on a tow line or a door on its hinge are all found
    /// the same way. A part parented to the car needs nothing: it is drawn with the car's transform.
    /// A joint names only the body it is joined to (Joint.connectedBody), so finding what hangs on a body means looking at
    /// the bodies near it: a sphere of Reach metres around each body found so far, out along a chain. Done when asked for
    /// another car and then every RescanS seconds; in between the list is kept (bodies destroyed since are left out).
    internal static class JoinedBodies
    {
        public static float Reach = 8f, RescanS = 0.5f;
        /// bodies in one car's group at most (a car, its doors and parts, two trailers and theirs)
        public const int MaxBodies = 64;
        public static long Scans;

        private static readonly List<Rigidbody> _bodies = new List<Rigidbody>();
        private static readonly HashSet<Rigidbody> _set = new HashSet<Rigidbody>(), _near = new HashSet<Rigidbody>();
        private static readonly List<Rigidbody> _frontier = new List<Rigidbody>(), _added = new List<Rigidbody>(), _check = new List<Rigidbody>();
        private static readonly List<Joint> _joints = new List<Joint>();
        private static readonly Collider[] _hits = new Collider[512];
        private static Rigidbody _car;
        private static float _next = float.NegativeInfinity;

        /// The bodies joined to this car body, nearest links first; never the car itself. The list is reused.
        internal static List<Rigidbody> Of(Rigidbody car)
        {
            if (car == null) { _car = null; _bodies.Clear(); return _bodies; }
            if (car == _car && Time.unscaledTime < _next)
            {
                for (int i = _bodies.Count - 1; i >= 0; i--) if (_bodies[i] == null) _bodies.RemoveAt(i);
                return _bodies;
            }
            _car = car; _next = Time.unscaledTime + RescanS; Scans++;
            Walk(car);
            return _bodies;
        }

        /// Forget the kept list: the next Of looks again.
        internal static void Reset() { _car = null; _next = float.NegativeInfinity; _bodies.Clear(); }

        private static void Walk(Rigidbody car)
        {
            _bodies.Clear(); _set.Clear(); _near.Clear(); _frontier.Clear();
            _set.Add(car); _frontier.Add(car);
            while (_frontier.Count > 0 && _set.Count < MaxBodies)
            {
                _added.Clear();
                foreach (var m in _frontier)
                {
                    // what this body hangs on (its own joints)
                    m.GetComponents(_joints);
                    foreach (var j in _joints) Join(j != null ? j.connectedBody : null);
                    // what may hang on it: the bodies around it
                    int n = Physics.OverlapSphereNonAlloc(m.worldCenterOfMass, Reach, _hits, ~0, QueryTriggerInteraction.Collide);
                    for (int i = 0; i < n; i++)
                    {
                        var rb = _hits[i] != null ? _hits[i].attachedRigidbody : null;
                        if (rb != null && !_set.Contains(rb)) _near.Add(rb);
                    }
                }
                // the bodies around joined to one in the group, until no more join (a drawbar before its trailer)
                bool more = true;
                while (more && _set.Count < MaxBodies)
                {
                    more = false;
                    _check.Clear(); _check.AddRange(_near);
                    foreach (var rb in _check)
                    {
                        if (_set.Contains(rb)) { _near.Remove(rb); continue; }
                        rb.GetComponents(_joints);
                        foreach (var j in _joints)
                            if (j != null && j.connectedBody != null && _set.Contains(j.connectedBody)) { Join(rb); _near.Remove(rb); more = true; break; }
                    }
                }
                _frontier.Clear(); _frontier.AddRange(_added);
            }
        }

        private static void Join(Rigidbody rb)
        {
            if (rb == null || _set.Count >= MaxBodies || !_set.Add(rb)) return;
            _bodies.Add(rb); _added.Add(rb);
        }
    }
}
