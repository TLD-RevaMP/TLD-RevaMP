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
    static void JoinTo(Rigidbody from, Rigidbody to) { from.joints.Add(new Joint { body = from, connectedBody = to }); JoinedBodies.Invalidate(); }
    static void JoinRaw(Rigidbody from, Rigidbody to) => from.joints.Add(new Joint { body = from, connectedBody = to });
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

        // kept until a joint changes; a body destroyed meanwhile drops out at once; unhitched after the detach event
        int scans = (int)JoinedBodies.Scans;
        JoinedBodies.Of(car); Time.unscaledTime += 0.1f; var kept = new List<Rigidbody>(JoinedBodies.Of(car));
        Check(JoinedBodies.Scans == scans + 1 && kept.Contains(trailer2), "asked again: the kept list, no new walk");
        door.destroyed = true; Physics.World.Remove(door);
        Check(!JoinedBodies.Of(car).Contains(door), "a destroyed body drops out without a walk");
        bar.joints.Clear();   // unhitched at the tow ball; the game's Detach hook invalidates
        Check(JoinedBodies.Of(car).Contains(trailer), "unhitched without the detach event: the kept list until it");
        JoinedBodies.Invalidate();
        got = Of(car);
        Check(!got.Contains(bar) && !got.Contains(trailer) && !got.Contains(trailer2), "after the detach event: the trailers are gone, both");
        Check(got.Contains(line) && got.Contains(towed), "the tow line stays");
        // a joint added on a body already in the group joins what it holds even before the event walk
        var lamp = Body("lamp", 0.5f); JoinRaw(car, lamp);
        scans = (int)JoinedBodies.Scans;
        got = JoinedBodies.Of(car);
        Check(JoinedBodies.Scans == scans && got.Contains(lamp), "a joint on a body in the group joins at once, no full walk");
        var lampJoint = car.joints.First(j => j.connectedBody == lamp);
        lampJoint.destroyed = true;   // Unity drops a Destroy()ed component at the end of the frame
        got = JoinedBodies.Of(car);
        Check(!got.Contains(lamp), "a destroyed joint drops what it held at the next call, even before Invalidate");
        car.joints.RemoveAll(j => j.connectedBody == lamp); JoinedBodies.Invalidate(); got = Of(car);
        Check(!got.Contains(lamp), "and its removal after the event");

        // a ring (two bodies joined to each other) and a huge pile: no endless walk, no more than MaxBodies
        var a = Body("a", 5); var b = Body("b", 6); JoinTo(a, b); JoinTo(b, a); JoinTo(a, car);
        Check(Of(car).Count(x => x == a || x == b) == 2, "a ring of joints: each once");
        Rigidbody prev = car;
        for (int i = 0; i < 100; i++) { var c = Body("chain " + i, 0.5f * i); JoinTo(c, prev); prev = c; }
        got = Of(car);
        Check(got.Count == JoinedBodies.MaxBodies - 1, "capped at MaxBodies (with the car): " + got.Count);

        JoinedBodies.Reset(); Physics.Queries = 0;
        int finds = UnityEngine.Object.FindCalls;
        JoinedBodies.Of(car); int q = Physics.Queries, f = UnityEngine.Object.FindCalls;
        Time.unscaledTime += 100f; JoinedBodies.Of(car);
        Check(Physics.Queries == q && UnityEngine.Object.FindCalls == f, "kept: no scene or physics query while nothing changes (no periodic rescan)");
        JoinedBodies.Invalidate(); JoinedBodies.Of(car);
        Check(UnityEngine.Object.FindCalls == f + 1, "invalidated: one joint walk");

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
    public static class Time { public static float unscaledTime = 100f; public static int frameCount; }   // test stub, not game code
    public class Object   // test stub, not game code
    {
        public static int FindCalls;
        public static T[] FindObjectsOfType<T>() where T : class   // test stub, not game code
        {
            FindCalls++; var list = new List<T>();
            if (typeof(T) == typeof(Joint))
                foreach (var j in Joint.All) if (j != null && j.body != null && !j.body.destroyed && j.body.joints.Contains(j)) list.Add(j as T);
            return list.ToArray();
        }
        public bool destroyed; public string name = "";
        public static bool operator ==(Object x, Object y) => ReferenceEquals(x, null) ? ReferenceEquals(y, null) || y.destroyed : ReferenceEquals(y, null) ? x.destroyed : ReferenceEquals(x, y);
        public static bool operator !=(Object x, Object y) => !(x == y);
        public override string ToString() => name;
    }
    public class Component : Object { }   // test stub, not game code
    public class Joint : Component   // test stub, not game code
    {
        public static readonly List<Joint> All = new List<Joint>();
        public Rigidbody body, connectedBody;
        public Joint() { All.Add(this); }
        public T GetComponent<T>() where T : class => body as T;
    }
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

namespace HarmonyLib
{
    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method, AllowMultiple = true)]
    public sealed class HarmonyPatch : System.Attribute   // test stub, not game code
    {
        public HarmonyPatch(System.Type t, string m) { }
        public HarmonyPatch(System.Type t, string m, System.Type[] p) { }
    }
    [System.AttributeUsage(System.AttributeTargets.Method)] public sealed class HarmonyPrefix : System.Attribute { }   // test stub, not game code
}
// The patched game scripts, as stand-ins (the hooks only call JoinedBodies.Invalidate)
public class attachablescript { public void Attach(UnityEngine.Transform t) { } public void Detach() { } }   // test stub, not game code
public class attachgripscript { public void FStart() { } }   // test stub, not game code
public class tankcapscript { }   // test stub, not game code
public class tubescript { public void Attach(tankcapscript p) { } public void Detach() { } }   // test stub, not game code
namespace UnityEngine
{
    public class Transform : Component { }   // test stub, not game code
}
