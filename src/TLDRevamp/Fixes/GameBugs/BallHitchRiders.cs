using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Finds the bodies carried on a trailer so BallHitch can move them with the trailer when it snaps back onto the
    /// tow ball. The game stores a car on a trailer deck in mountStuff.storedcars (the trailer's tosaveitemscript.physLocks
    /// and the mountStuff components under it); attached parts of that car (wheel items, rims) can be separate bodies
    /// jointed to the car, not children of it. Stored pickupables are listed in mountStuff.stored. A kinematic body (a
    /// copy moved by another machine) is left alone, the tow car is never moved, and a body already in the caller's
    /// group (the trailer itself and its FixedJoint bodies) is reported as a rider but not added twice.
    internal static class BallHitchRiders
    {
        private const int MaxPartDepth = 8;

        /// Fills group with every non-kinematic body carried on `own` not already in `seen`, and returns how many were
        /// added. `riders` is the count of all distinct carried bodies found (including any already in the group), and
        /// `names` receives their names for test diagnostics.
        internal static int Gather(Rigidbody own, Rigidbody tow, List<Rigidbody> group, HashSet<Rigidbody> seen, List<string> names, out int riders)
        {
            var candidates = new List<Rigidbody>();
            var found = new HashSet<Rigidbody>();
            int added = 0;
            if (own != null)
            {
                var mounts = new List<mountStuff>();
                foreach (var m in own.GetComponentsInChildren<mountStuff>(true)) AddMount(mounts, m);
                foreach (var save in own.GetComponentsInChildren<tosaveitemscript>(true)) AddLocks(mounts, save);
                var parentSave = own.GetComponentInParent<tosaveitemscript>();
                if (parentSave != null) AddLocks(mounts, parentSave);
                foreach (var m in mounts)
                {
                    if (m == null) continue;
                    if (m.storedcars != null)
                        foreach (var car in m.storedcars)
                            AddCar(car, own, tow, found, candidates, names, group, seen, ref added);
                    if (m.stored != null)
                        foreach (var p in m.stored)
                            AddStored(p, own, tow, found, candidates, names, group, seen, ref added);
                }
            }
            riders = candidates.Count;
            return added;
        }

        private static void AddMount(List<mountStuff> mounts, mountStuff m)
        {
            if (m != null && !mounts.Contains(m)) mounts.Add(m);
        }

        private static void AddLocks(List<mountStuff> mounts, tosaveitemscript save)
        {
            if (save == null || save.physLocks == null) return;
            foreach (var m in save.physLocks) AddMount(mounts, m);
        }

        private static void AddCar(carscript car, Rigidbody own, Rigidbody tow, HashSet<Rigidbody> found, List<Rigidbody> candidates, List<string> names,
                                   List<Rigidbody> group, HashSet<Rigidbody> seen, ref int added)
        {
            if (car == null) return;
            var rb = car.RB != null ? car.RB : car.GetComponent<Rigidbody>();
            Add(rb, own, tow, found, candidates, names, group, seen, ref added);
            AddHierarchy(car.transform, own, tow, found, candidates, names, group, seen, ref added);
            var save = car.tosave != null ? car.tosave : car.GetComponent<tosaveitemscript>();
            AddParts(save, 0, own, tow, found, candidates, names, group, seen, ref added);
        }

        private static void AddStored(pickupable p, Rigidbody own, Rigidbody tow, HashSet<Rigidbody> found, List<Rigidbody> candidates, List<string> names,
                                      List<Rigidbody> group, HashSet<Rigidbody> seen, ref int added)
        {
            if (p == null) return;
            var rb = p.RB != null ? p.RB : p.GetComponent<Rigidbody>();
            Add(rb, own, tow, found, candidates, names, group, seen, ref added);
            AddHierarchy(p.transform, own, tow, found, candidates, names, group, seen, ref added);
            var save = p.tosave != null ? p.tosave : p.GetComponent<tosaveitemscript>();
            AddParts(save, 0, own, tow, found, candidates, names, group, seen, ref added);
        }

        private static void AddParts(tosaveitemscript save, int depth, Rigidbody own, Rigidbody tow, HashSet<Rigidbody> found, List<Rigidbody> candidates,
                                     List<string> names, List<Rigidbody> group, HashSet<Rigidbody> seen, ref int added)
        {
            if (save == null || depth > MaxPartDepth || save.partslotscripts == null) return;
            foreach (var slot in save.partslotscripts)
            {
                if (slot == null || slot.parts == null) continue;
                foreach (var part in slot.parts)
                {
                    if (part == null) continue;
                    var rb = part.GetComponent<Rigidbody>();
                    if (rb == null) rb = part.RB;
                    Add(rb, own, tow, found, candidates, names, group, seen, ref added);
                    AddHierarchy(part.transform, own, tow, found, candidates, names, group, seen, ref added);
                    var save2 = part.tosave != null ? part.tosave : part.GetComponent<tosaveitemscript>();
                    AddParts(save2, depth + 1, own, tow, found, candidates, names, group, seen, ref added);
                }
            }
        }

        private static void AddHierarchy(Transform t, Rigidbody own, Rigidbody tow, HashSet<Rigidbody> found, List<Rigidbody> candidates, List<string> names,
                                         List<Rigidbody> group, HashSet<Rigidbody> seen, ref int added)
        {
            if (t == null) return;
            foreach (var rb in t.GetComponentsInChildren<Rigidbody>(true))
                Add(rb, own, tow, found, candidates, names, group, seen, ref added);
        }

        private static void Add(Rigidbody rb, Rigidbody own, Rigidbody tow, HashSet<Rigidbody> found, List<Rigidbody> candidates, List<string> names,
                                List<Rigidbody> group, HashSet<Rigidbody> seen, ref int added)
        {
            if (rb == null || rb == own || rb == tow || rb.isKinematic || !found.Add(rb)) return;
            candidates.Add(rb);
            if (names != null) names.Add(rb.name);
            if (seen.Add(rb)) { group.Add(rb); added++; }
        }
    }
}
