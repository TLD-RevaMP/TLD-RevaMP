using System;
using System.Collections.Generic;
using TLDRevamp.Fixes;
using UnityEngine;

/// Fixes/Features/SmoothMotion.cs against stand-ins for the game: which bodies are drawn between physics steps. The item
/// the player drags is drawn like the view (playtest 2026-12-18: a wheel carried while walking jittered against the hand
/// because the body was interpolated and the wheel was not), its own setting comes back when it is let go, and nothing
/// that isn't ours to draw (a copy, a kinematic item, a right-hand item) is touched. A trailer hitched to the car we sit
/// in (anything joined to that car) is drawn like the car (playtest 2026-12-20: it jittered behind the car).
static class SmoothMotionTest
{
    static int checks;
    static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception(why); }
    static int Main()
    {
        var pl = new fpscontroller { RB = new Rigidbody { name = "player" } };
        mainscript.s = new mainscript { player = pl };
        var wheel = new pickupable { RB = new Rigidbody { name = "wheel" } };

        Check(!SmoothMotion.Enabled, "off until the player switches it on");
        SmoothMotion.Tick();
        Check(pl.RB.interpolation == RigidbodyInterpolation.None, "off: our body is drawn as in the original");
        SmoothMotion.Enabled = true;

        SmoothMotion.Tick();
        Check(pl.RB.interpolation == RigidbodyInterpolation.Interpolate, "on foot: our body is interpolated");

        pl.pickedUp = wheel; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "the dragged wheel is drawn like the view");
        Check(SmoothMotion.Status().Contains("\"held\":\"wheel Interpolate\""), "status names the dragged body");

        pl.pickedUp = null; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.None, "let go: back to the game's own setting");

        var own = new pickupable { RB = new Rigidbody { name = "already", interpolation = RigidbodyInterpolation.Extrapolate } };
        pl.pickedUp = own; SmoothMotion.Tick();
        Check(own.RB.interpolation == RigidbodyInterpolation.Interpolate, "an item with its own setting is drawn like the view while dragged");
        pl.pickedUp = wheel; SmoothMotion.Tick();
        Check(own.RB.interpolation == RigidbodyInterpolation.Extrapolate, "switching items gives the first one its own setting back");
        Check(wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "and takes the new one");
        pl.pickedUp = null; SmoothMotion.Tick();

        var copy = new pickupable { RB = new Rigidbody { name = "copy" } };
        TLDRevamp.Net.Entities.Copies.Add(copy.RB.transform.root);
        pl.pickedUp = copy; SmoothMotion.Tick();
        Check(copy.RB.interpolation == RigidbodyInterpolation.None, "another player's copy is left to the network code");

        var kin = new pickupable { RB = new Rigidbody { name = "kin", isKinematic = true } };
        pl.pickedUp = kin; SmoothMotion.Tick();
        Check(kin.RB.interpolation == RigidbodyInterpolation.None, "a kinematic item is placed, not simulated: untouched");

        pl.pickedUp = wheel; pl.inHandP = wheel; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.None, "a right-hand item rides the hand: untouched");
        pl.inHandP = null;

        // the view not interpolated (smooth motion off, nothing else interpolating the player): the original, nothing changes
        SmoothMotion.Enabled = false; pl.pickedUp = wheel; SmoothMotion.Tick();
        Check(pl.RB.interpolation == RigidbodyInterpolation.None && wheel.RB.interpolation == RigidbodyInterpolation.None, "off: drawn at physics steps, item too");
        // ... but a body interpolated by someone else (standing on another player's car): the item follows the view
        pl.RB.interpolation = RigidbodyInterpolation.Interpolate; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "view interpolated by the network code: the item follows it");
        pl.RB.interpolation = RigidbodyInterpolation.None; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.None, "and stops with it");
        SmoothMotion.Enabled = true; SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "on again");

        // seated in our own car: the car is interpolated, so is what we drag from the seat
        var car = new Rigidbody { name = "car" };
        pl.Bsitting = true; pl.seat = new seatscript(); pl.seat.transform.parentBody = car; SmoothMotion.Tick();
        Check(car.interpolation == RigidbodyInterpolation.Interpolate && wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "seated: car and dragged item");
        // dragging the very car we sit in (a pickupable car body) is never counted twice
        var carPick = new pickupable { RB = car }; pl.pickedUp = carPick; SmoothMotion.Tick();
        Check(car.interpolation == RigidbodyInterpolation.Interpolate && wheel.RB.interpolation == RigidbodyInterpolation.None, "the seat's car is the car, not a held item; the wheel let go");
        pl.pickedUp = wheel; pl.Bsitting = false; pl.seat = null; SmoothMotion.Tick();
        Check(car.interpolation == RigidbodyInterpolation.None, "left the car: given back");

        // a floating-origin shift: everything drawn at the physics pose until the next step, then interpolated again
        mainscript.s.visszarakva = new Vector3d(0, 0, 0);
        SmoothMotionShift();
        Check(pl.RB.interpolation == RigidbodyInterpolation.None && wheel.RB.interpolation == RigidbodyInterpolation.None, "shift: no interpolation from the old origin");
        SmoothMotion.Tick();
        Check(wheel.RB.interpolation == RigidbodyInterpolation.None, "still held off in the same physics step");
        Time.fixedTime += 0.02f; SmoothMotion.Tick();
        Check(pl.RB.interpolation == RigidbodyInterpolation.Interpolate && wheel.RB.interpolation == RigidbodyInterpolation.Interpolate, "next step: interpolated again");

        // a trailer hitched to the car we sit in, and its drawbar: drawn like the car
        var car2 = new Rigidbody { name = "car2" }; var trailer = new Rigidbody { name = "trailer" }; var drawbar = new Rigidbody { name = "drawbar" };
        pl.pickedUp = null; TLDRevamp.Fixes.JoinedBodies.Bodies.AddRange(new[] { trailer, drawbar });
        Time.fixedTime += 0.02f; SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.None, "on foot: a trailer is not ours to draw");
        pl.Bsitting = true; pl.seat = new seatscript(); pl.seat.transform.parentBody = car2; SmoothMotion.Tick();
        Check(TLDRevamp.Fixes.JoinedBodies.AskedFor == car2, "asks for the seat's car");
        Check(car2.interpolation == RigidbodyInterpolation.Interpolate && trailer.interpolation == RigidbodyInterpolation.Interpolate
            && drawbar.interpolation == RigidbodyInterpolation.Interpolate, "seated: car, trailer and drawbar drawn the same way");
        Check(SmoothMotion.Status().Contains("\"joined\":2"), "status counts the towed bodies");
        SmoothMotion.JoinedFollowsView = false; SmoothMotion.Tick();
        Check(car2.interpolation == RigidbodyInterpolation.Interpolate && trailer.interpolation == RigidbodyInterpolation.None
            && drawbar.interpolation == RigidbodyInterpolation.None, "switch off: the trailer at its physics steps (the old behaviour)");
        SmoothMotion.JoinedFollowsView = true; SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.Interpolate, "switch on again");
        trailer.isKinematic = true; SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.None && drawbar.interpolation == RigidbodyInterpolation.Interpolate, "a frozen (kinematic) trailer is not simulated: given back");
        trailer.isKinematic = false; TLDRevamp.Net.Entities.Copies.Add(trailer.transform); SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.None, "another player's copy is not ours to draw");
        TLDRevamp.Net.Entities.Copies.Remove(trailer.transform); SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.Interpolate, "ours again: drawn with the car");
        TLDRevamp.Net.Entities.Copies.Add(trailer.transform); SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.Interpolate && SmoothMotion.Status().Contains("\"joined\":1"),
            "became a copy while drawn with the car: dropped, but its drawing left to the network code (not reset)");
        TLDRevamp.Net.Entities.Copies.Remove(trailer.transform); SmoothMotion.Tick();
        // the trailer dragged by its drawbar from the seat is drawn once, as towed; let go, it stays towed
        var barPick = new pickupable { RB = drawbar }; pl.pickedUp = barPick; SmoothMotion.Tick();
        pl.pickedUp = null; SmoothMotion.Tick();
        Check(drawbar.interpolation == RigidbodyInterpolation.Interpolate, "the drawbar let go from the hand stays drawn as towed");
        mainscript.s.visszarakva = new Vector3d(0, 0, 0); SmoothMotionShift();
        Check(trailer.interpolation == RigidbodyInterpolation.None && drawbar.interpolation == RigidbodyInterpolation.None, "shift: the trailer too at its physics pose");
        Time.fixedTime += 0.02f; SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.Interpolate, "next step: interpolated again");
        TLDRevamp.Fixes.JoinedBodies.Bodies.Remove(trailer); SmoothMotion.Tick();
        Check(trailer.interpolation == RigidbodyInterpolation.None && drawbar.interpolation == RigidbodyInterpolation.Interpolate, "unhitched: given back");
        SmoothMotion.Enabled = false; SmoothMotion.Tick();
        Check(car2.interpolation == RigidbodyInterpolation.None && drawbar.interpolation == RigidbodyInterpolation.None, "Smooth motion off: car and trailer at physics steps");
        SmoothMotion.Enabled = true; pl.Bsitting = false; pl.seat = null; SmoothMotion.Tick();
        Check(drawbar.interpolation == RigidbodyInterpolation.None && car2.interpolation == RigidbodyInterpolation.None, "left the car: nothing towed is ours to draw");

        Console.WriteLine("ALL PASS (" + checks + " smooth motion checks)");
        return 0;
    }

    static void SmoothMotionShift()
    {
        // the Harmony postfix as the game would run it: VisszaRakas moved the origin
        var t = typeof(SmoothMotion).GetNestedType("AfterShift", System.Reflection.BindingFlags.NonPublic);
        var pre = t.GetMethod("Pre", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var post = t.GetMethod("Post", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var args = new object[] { mainscript.s, null };
        pre.Invoke(null, args);
        mainscript.s.visszarakva = new Vector3d(0, 0, 4000);
        post.Invoke(null, new object[] { mainscript.s, args[1] });
    }
}

// ---- stand-ins for the game and Unity (test stubs, not game code)
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)] public sealed class HarmonyPatch : Attribute { public HarmonyPatch(Type t, string m) { } }   // test stub, not game code
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPrefix : Attribute { }   // test stub, not game code
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPostfix : Attribute { }   // test stub, not game code
}
namespace UnityEngine
{
    public enum RigidbodyInterpolation { None, Interpolate, Extrapolate }
    public static class Time { public static float fixedTime = 1f; }   // test stub, not game code
    public class Transform   // test stub, not game code
    {
        public Rigidbody parentBody;
        public Transform root => this;
        public T GetComponentInParent<T>() where T : class => parentBody as T;
    }
    public class Component { public Transform transform = new Transform(); public string name = ""; }   // test stub, not game code
    public class Rigidbody : Component { public RigidbodyInterpolation interpolation; public bool isKinematic; }   // test stub, not game code
}
public struct Vector3d { public double x, y, z; public Vector3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; } }   // test stub, not game code
public class pickupable : UnityEngine.Component { public UnityEngine.Rigidbody RB; }   // test stub, not game code
public class seatscript : UnityEngine.Component { public T GetComponentInParent<T>() where T : class => transform.GetComponentInParent<T>(); }   // test stub, not game code
public class fpscontroller : UnityEngine.Component   // test stub, not game code
{
    public UnityEngine.Rigidbody RB; public bool Bsitting; public seatscript seat; public pickupable pickedUp, inHandP;
}
public class mainscript   // test stub, not game code
{
    public static mainscript s; public fpscontroller player; public Vector3d visszarakva;
    public static UnityEngine.RigidbodyInterpolation RBI() => UnityEngine.RigidbodyInterpolation.None;
    public void VisszaRakas() { }
}
namespace TLDRevamp.Fixes
{
    internal static class JoinedBodies   // test stub, not game code (the real one walks the joints: JoinedBodiesTest)
    {
        internal static readonly List<UnityEngine.Rigidbody> Bodies = new List<UnityEngine.Rigidbody>();
        internal static UnityEngine.Rigidbody AskedFor;
        internal static long Scans; internal static int LastBodies; internal static double LastWalkMs, MaxWalkMs, TotalWalkMs;
        internal static List<UnityEngine.Rigidbody> Of(UnityEngine.Rigidbody car) { AskedFor = car; return Bodies; }
    }
}
namespace TLDRevamp.Net
{
    internal static class Entities   // test stub, not game code
    {
        internal static readonly HashSet<UnityEngine.Transform> Copies = new HashSet<UnityEngine.Transform>();
        internal static object ProxyOf(UnityEngine.Transform root) => Copies.Contains(root) ? new object() : null;
    }
}
