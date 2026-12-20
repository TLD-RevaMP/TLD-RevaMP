using System;
using System.Collections.Generic;
using System.Linq;
using TLDRevamp.Fixes;
using UnityEngine;

/// Fixes/Features/JoinedBodies.cs against stand-ins for Unity's physics: which bodies hang on a car by joints. The game
/// hitches a trailer with a joint from its drawbar to the car and one from the trailer to its drawbar; a joint names
/// only the body it is joined to, so the bodies around are looked at. Everything joined, however far down a chain, is
/// found; loose cargo and another car's trailer are not.
static class JoinedBodiesTest
{
    static int checks;
    static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception(why); }

    static Rigidbody Body(string name, float z) { var rb = new Rigidbody { name = name, at = new Vector3(0, 0, z) }; Physics.World.Add(rb); return rb; }
    static void JoinTo(Rigidbody from, Rigidbody to) => from.joints.Add(new Joint { connectedBody = to });
    static List<Rigidbody> Of(Rigidbody car) { Time.unscaledTime += 1f; return new List<Rigidbody>(JoinedBodies.Of(car)); }   // past the rescan time

    static int Main()
    {
        var car = Body("car", 0);
        Check(Of(car).Count == 0, "a car alone: nothing joined");
        Check(Of(null).Count == 0, "no car: nothing");

        var door = Body("door", 1); JoinTo(door, car);
        var got = Of(car);
        Check(got.Count == 1 && got[0] == door, "a door on its hinge (its joint names the car)");

        // the game's hitch: drawbar -> car (attachablescript.Attach), trailer -> drawbar (attachgripscript.J)
        var bar = Body("drawbar", -3); JoinTo(bar, car);
        var trailer = Body("trailer", -6); JoinTo(trailer, bar);
        got = Of(car);
        Check(got.Contains(bar) && got.Contains(trailer) && got.IndexOf(bar) < got.IndexOf(trailer), "a hitched trailer: drawbar, then the trailer on it");

        // a second trailer behind the first, out of reach of the car itself (8 m): found from the first trailer
        var bar2 = Body("drawbar 2", -10); JoinTo(bar2, trailer);
        var trailer2 = Body("trailer 2", -13); JoinTo(trailer2, bar2);
        got = Of(car);
        Check(got.Contains(bar2) && got.Contains(trailer2), "a trailer behind the trailer, 13 m back: joined too");

        // the car's own joint to something (a tow line it holds), and a car on that line
        var line = Body("tow line", 4); JoinTo(car, line);
        var towed = Body("towed car", 9); JoinTo(towed, line);
        got = Of(car);
        Check(got.Contains(line) && got.Contains(towed), "the car's own joint names the line; the towed car hangs on the line");

        // not joined: loose cargo in the bed, a joint with no body, another car with its own trailer right next to ours
        var box = Body("box", -1);
        var loose = Body("loose", 2); loose.joints.Add(new Joint { connectedBody = null });
        var other = Body("other car", 3); var otherBar = Body("other drawbar", 2.5f); JoinTo(otherBar, other);
        got = Of(car);
        Check(!got.Contains(box) && !got.Contains(loose) && !got.Contains(other) && !got.Contains(otherBar), "loose cargo and another car's trailer are not ours");
        Check(!got.Contains(car), "never the car itself");
        Check(got.Count == got.Distinct().Count(), "each body once");
        Check(Of(other).SequenceEqual(new[] { otherBar }), "the other car has its own");

        // kept between scans; a body destroyed meanwhile drops out at once; unhitched shows at the next scan
        int scans = (int)JoinedBodies.Scans;
        JoinedBodies.Of(car); Time.unscaledTime += 0.1f; var kept = new List<Rigidbody>(JoinedBodies.Of(car));
        Check(JoinedBodies.Scans == scans + 1 && kept.Contains(trailer2), "asked again within the rescan time: the kept list, no new scan");
        door.destroyed = true; Physics.World.Remove(door);
        Check(!JoinedBodies.Of(car).Contains(door), "a destroyed body drops out without a scan");
        bar.joints.Clear();   // unhitched at the tow ball
        Check(JoinedBodies.Of(car).Contains(trailer), "unhitched within the rescan time: still kept");
        got = Of(car);
        Check(!got.Contains(bar) && !got.Contains(trailer) && !got.Contains(trailer2), "at the next scan: the trailers are gone, both");
        Check(got.Contains(line) && got.Contains(towed), "the tow line stays");

        // a ring (two bodies joined to each other) and a huge pile: no endless walk, no more than MaxBodies
        var a = Body("a", 5); var b = Body("b", 6); JoinTo(a, b); JoinTo(b, a); JoinTo(a, car);
        Check(Of(car).Count(x => x == a || x == b) == 2, "a ring of joints: each once");
        Rigidbody prev = car;
        for (int i = 0; i < 100; i++) { var c = Body("chain " + i, 0.5f * i); JoinTo(c, prev); prev = c; }
        got = Of(car);
        Check(got.Count == JoinedBodies.MaxBodies - 1, "capped at MaxBodies (with the car): " + got.Count);

        JoinedBodies.Reset(); Physics.Queries = 0;
        JoinedBodies.Of(car); int q = Physics.Queries; JoinedBodies.Of(car);
        Check(Physics.Queries == q, "kept: no physics query until the rescan time");

        Console.WriteLine("ALL PASS (" + checks + " joined body checks)");
        return 0;
    }
}

// ---- stand-ins for Unity (test stubs, not game code)
namespace UnityEngine
{
    public struct Vector3   // test stub, not game code
    {
        public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static float Distance(Vector3 a, Vector3 b) => (float)Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y) + (a.z - b.z) * (a.z - b.z));
    }
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }
    public static class Time { public static float unscaledTime = 100f; }   // test stub, not game code
    public class Object   // test stub, not game code
    {
        public bool destroyed; public string name = "";
        public static bool operator ==(Object x, Object y) => ReferenceEquals(x, null) ? ReferenceEquals(y, null) || y.destroyed : ReferenceEquals(y, null) ? x.destroyed : ReferenceEquals(x, y);
        public static bool operator !=(Object x, Object y) => !(x == y);
        public override string ToString() => name;
    }
    public class Component : Object { }   // test stub, not game code
    public class Joint : Component { public Rigidbody connectedBody; }   // test stub, not game code
    public class Collider : Component { public Rigidbody attachedRigidbody; }   // test stub, not game code
    public class Rigidbody : Component   // test stub, not game code
    {
        public Vector3 at; public readonly List<Joint> joints = new List<Joint>(); public readonly Collider collider;
        public Rigidbody() { collider = new Collider { attachedRigidbody = this }; }
        public Vector3 worldCenterOfMass => at;
        public void GetComponents(List<Joint> into) { into.Clear(); into.AddRange(joints); }
    }
    public static class Physics   // test stub, not game code
    {
        public static readonly List<Rigidbody> World = new List<Rigidbody>();
        public static int Queries;
        public static int OverlapSphereNonAlloc(Vector3 c, float r, Collider[] hits, int mask, QueryTriggerInteraction q)
        {
            Queries++; int n = 0;
            foreach (var rb in World) if (!rb.destroyed && Vector3.Distance(rb.at, c) <= r && n < hits.Length) hits[n++] = rb.collider;
            return n;
        }
    }
}
