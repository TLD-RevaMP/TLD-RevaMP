#pragma warning disable CS0649, CS8981
global using tosaveitemscript = TeleportFakes.Item;
global using mainscript = TeleportFakes.Main;
using System;
using System.Collections.Generic;
using System.Reflection;
using TLDRevamp.Net;
using UnityEngine;

static class TeleportPlacementTest
{
    static int checks;
    static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception(why); }
    static RaycastHit Hit(Collider c, float y, float normal = 1) => new RaycastHit { collider = c, point = new Vector3(0, y, 0), normal = new Vector3(0, normal, 0) };
    static void Main()
    {
        var terrain = new TerrainCollider(); var floor = new Collider();
        Physics.Hits = p => new[] { Hit(terrain, 10, .4f), Hit(floor, 5) };
        Check(TpaPlacement.StandHit(0, 0, null) == null, "steep terrain still excludes buried static floors");
        var item = new tosaveitemscript(); var body = new Rigidbody { transform = item.transform };
        var top = new Collider { attachedRigidbody = body, transform = item.transform };
        Physics.Hits = p => new[] { Hit(top, 3), Hit(terrain, 0) };
        Check(TpaPlacement.StandHit(0, 0, 4, true).Value.point.y == 0, "loose rigidbody tops are not vehicle floors");
        item.car = new object();
        Check(TpaPlacement.StandHit(0, 0, 4, true).Value.point.y == 3, "parked vehicle roof accepted");
        Check(TpaPlacement.StandHit(0, 0, null).Value.point.y == 0, "vehicle roof cannot end static ground wait");
        body.velocity = new Vector3(1, 0, 0);
        Check(TpaPlacement.StandHit(0, 0, 4, true).Value.point.y == 0, "moving vehicle roof rejected");
        body.velocity = default; item.car = null; item.attachable = new attachablescript { utanfuto = new object() };
        Check(TpaPlacement.StandHit(0, 0, 4, true).Value.point.y == 3, "parked trailer bed accepted");
        item.ProxyReady = false;
        Check(TpaPlacement.StandHit(0, 0, 4, true).Value.point.y == 0, "just placed proxy vehicle cannot be a floor");
        Physics.Capsule = (p, buf) => { buf[0] = top; return 1; };
        Check(!TpaPlacement.Room(default, null), "room rejects a vehicle body");
        Check(TpaPlacement.StandHit(0, 0, 4, true) == null, "blocked candidate cannot land");
        Physics.Capsule = (p, buf) => 0;
        Check(TpaPlacement.StandHit(0, 0, 4, true, false).HasValue, "strict selection can inspect candidate room separately");

        // batch13 settled gaps: the old body-minus-1.1 probe cut through the supporting floor.
        Physics.Hits = p => new[] { Hit(terrain, 0) };
        Physics.Capsule = (p, buf) => { if (p.y < .3f) { buf[0] = terrain; return 1; } return 0; };
        foreach (float gap in new[] { .888f, .928f })
        {
            var settled = new Vector3(0, gap, 0);
            Check(!TpaPlacement.Room(settled - Vector3.up * 1.1f, null), "old settled probe intersects support");
            Check(TpaPlacement.Landing(settled, null, out bool clear).HasValue && clear, "seated-car/indoor arrival checks clearance above measured floor");
            Check(Physics.LastRayTrigger == QueryTriggerInteraction.Ignore && Physics.LastCapsuleTrigger == QueryTriggerInteraction.Ignore,
                "landing ignores car interior triggers in both support and clearance queries");
        }
        var own = new Collider();
        Physics.Capsule = (p, buf) => { buf[0] = own; return 1; };
        Check(TpaPlacement.Landing(new Vector3(0, .888f, 0), own.transform.root, out bool selfClear).HasValue && selfClear,
            "landing ignores player's own colliders");
        foreach (var obstruction in new[] { floor, top })
        {
            Physics.Capsule = (p, buf) => { buf[0] = obstruction; return 1; };
            Check(TpaPlacement.Landing(new Vector3(0, .928f, 0), own.transform.root, out bool clear).HasValue && !clear,
                "landing still reports real wall/furniture/vehicle body beside a valid floor");
        }
        Physics.Hits = p => Array.Empty<RaycastHit>();
        Check(!TpaPlacement.Landing(new Vector3(0, .928f, 0), null, out bool noFloor).HasValue && !noFloor, "no support does not certify landing clearance");
        Physics.Capsule = (p, buf) => 0;

        var foot = new fpscontroller(); mainscript.s = new mainscript { player = foot };
        Time.realtimeSinceStartup = 0; Tpa.Go(0, 0, 0, 0);
        foot.transform.position = new Vector3(2, .114f, 0);
        Time.realtimeSinceStartup = .6f; Tpa.Tick();
        Time.realtimeSinceStartup = 5.7f; Tpa.Tick();
        Check(TLDRevamp.SessionLog.LastArrival == "within landing area; objects applied" && TLDRevamp.SessionLog.Failures == 0,
            "actual on-foot arrival tick accepts batch13 indoor ring instead of logging arrival failed");
        Tpa.ResetTelemetry(); TLDRevamp.SessionLog.Arrivals = 0;

        Physics.Capsule = (p, buf) => 0;
        Physics.Hits = p => new[] { Hit(terrain, -2.1f) };
        foot.transform.position = new Vector3(0, -1, 0);
        Time.realtimeSinceStartup = 0; TLDRevamp.GroundPlacement.Placements = 0; Tpa.Go(0, 0, 0, 0);
        for (int i = 1; i <= 60; i++) { Time.realtimeSinceStartup = i * .5f; Tpa.Tick(); }
        Check(TLDRevamp.GroundPlacement.Placements == 1, "actual TPA tick never reapplies valid seated-target fallback for 30 seconds");
        Tpa.ResetTelemetry();
        Physics.Hits = p => new[] { Hit(terrain, -7.1f) };
        foot.transform.position = new Vector3(0, -6, 0);
        Time.realtimeSinceStartup = 0; TLDRevamp.GroundPlacement.Placements = 0; Tpa.Go(0, 0, 0, 0);
        Time.realtimeSinceStartup = 10; Tpa.Tick();
        Check(TLDRevamp.GroundPlacement.Placements == 1, "unchanged low fallback is observed without another teleport");
        Physics.Hits = p => new[] { Hit(terrain, -1) };
        Time.realtimeSinceStartup = 11; Tpa.Tick();
        Check(TLDRevamp.GroundPlacement.Placements == 2, "new higher support triggers actual TPA placement after strict window");
        foot.transform.position = new Vector3(0, .1f, 0);
        Time.realtimeSinceStartup = 12; Tpa.Tick();
        Check(TLDRevamp.GroundPlacement.Placements == 2, "improved landing is not applied repeatedly");
        Physics.Hits = p => new[] { Hit(terrain, p.x == 0 && p.z == 0 ? -1.6f : -.4f) };
        Check(!TpaPlacement.HigherFloor(default, new Vector3(0, -.5f, 0)), "retry probes the floor placement would choose, not a higher unselected ring");
        Tpa.ResetTelemetry(); TLDRevamp.SessionLog.Arrivals = TLDRevamp.SessionLog.Failures = 0;

        // Exercise the real Go/CarTo/CarFloor/Release and DistUnFreezeRB prefix, including a repeated TPA.
        var car = new tosaveitemscript { car = new object() };
        var rb = new Rigidbody { transform = car.transform };
        car.RB = rb; car.transform.Bodies.Add(rb);
        car.transform.Colliders.Add(new Collider { transform = car.transform, attachedRigidbody = rb });
        var pl = new fpscontroller { Bsitting = true, seat = new seatscript { tosave = car } };
        mainscript.s = new mainscript { player = pl };
        Physics.Hits = p => Array.Empty<RaycastHit>();
        Time.realtimeSinceStartup = 0; Tpa.Go(0, 10, 0, 0);
        Check(rb.isKinematic && Tpa.Holding(rb), "moved car is held");
        Check(TpaPlacement.StandHit(0, 0, 30, true) == null, "empty destination does not invent a floor");
        Physics.Hits = p => new[] { Hit(car.transform.Colliders[0], 14) };
        Check(TpaPlacement.StandHit(0, 0, 30, true) == null, "moving asker group is excluded as a landing floor");
        Physics.Hits = p => Array.Empty<RaycastHit>();
        Time.realtimeSinceStartup = 31; Tpa.Tick();
        Check(Tpa.Holding(rb) && rb.isKinematic && Tpa.CarsGaveUp == 1, "no floor at deadline remains physically held with failure event");
        bool unfreeze = (bool)typeof(TLDRevamp.Fixes.UnfreezeOnGround).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { car, true });
        Check(!unfreeze, "game streamer cannot drop a held owned car");
        Time.realtimeSinceStartup = 37; Tpa.Tick();
        Check(!Tpa.RefreshingObjects && TLDRevamp.SessionLog.Arrivals == 1, "held failure completes arrival telemetry instead of staying pending forever");
        Tpa.Go(0, 10, 0, 0);
        Check(rb.isKinematic && Tpa.Holding(rb), "re-TPA re-holds after restoring original body mode");
        Physics.Hits = p => new[] { new RaycastHit { collider = terrain, point = new Vector3(p.x, 0, p.z), normal = Vector3.up } };
        Physics.Box = (p, e) => Math.Abs(p.x) < 4 && Math.Abs(p.z) < 4 ? new[] { floor } : Array.Empty<Collider>();
        Time.realtimeSinceStartup = 68; Tpa.Tick();
        Check(!Tpa.Holding(rb) && !rb.isKinematic, "re-TPA car restores dynamic mode after clear ring landing");
        Check(Math.Abs(car.transform.position.x) >= 4 || Math.Abs(car.transform.position.z) >= 4, "car searches beyond blocked pivot and small rings");
        Check(Math.Abs(car.transform.position.y - 1.4f) < .001, "car lowered to its floor before release");
        var prefix = typeof(TLDRevamp.Fixes.UnfreezeOnGround).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
        var pickup = new tosaveitemscript { car = new object() };
        pickup.RB = new Rigidbody { transform = pickup.transform, isKinematic = true };
        var trailer = new tosaveitemscript();
        trailer.RB = new Rigidbody { transform = trailer.transform, isKinematic = true };
        trailer.transform.position = new Vector3(0, 0, -6);
        trailer.attachable = new attachablescript { utanfuto = new object(), attached = true, point = pickup.transform };
        trailer.Unfrozen = () => trailer.RB.isKinematic = false;
        TLDRevamp.Fixes.TrailerGrip.All.Add(new attachgripscript { Grip = new object(), tosaveitem = trailer });
        var ground = new Collider();
        Physics.Hits = p => p.z > -3 ? new[] { new RaycastHit { collider = ground, point = new Vector3(0, 0, 0), distance = .5f } } : Array.Empty<RaycastHit>();
        Check(!(bool)prefix.Invoke(null, new object[] { pickup, true }) && pickup.RB.isKinematic, "a car waits for the trailer hitched to it");
        Check(!(bool)prefix.Invoke(null, new object[] { trailer, true }) && trailer.RB.isKinematic, "the trailer waits for its own ground");
        Physics.Hits = p => new[] { new RaycastHit { collider = ground, point = new Vector3(0, 0, 0), distance = .5f } };
        Check((bool)prefix.Invoke(null, new object[] { pickup, true }) && !trailer.RB.isKinematic, "the car's unfreeze lets its trailer go in the same call");
        TLDRevamp.Fixes.UnfreezeOnGround.HitchPairs = false;
        trailer.RB.isKinematic = true; pickup.RB.isKinematic = true;
        Physics.Hits = p => p.z > -3 ? new[] { new RaycastHit { collider = ground, point = new Vector3(0, 0, 0), distance = .5f } } : Array.Empty<RaycastHit>();
        Check((bool)prefix.Invoke(null, new object[] { pickup, true }) && trailer.RB.isKinematic, "A/B: HitchPairs off lets the car go alone (before)");
        TLDRevamp.Fixes.UnfreezeOnGround.HitchPairs = true;
        TLDRevamp.Fixes.LoadFreeze.Holding = true; pickup.RB.isKinematic = true;
        Physics.Hits = p => new[] { new RaycastHit { collider = ground, point = new Vector3(0, 0, 0), distance = .5f } };
        Check(!(bool)prefix.Invoke(null, new object[] { pickup, true }), "nothing is let go while a world is loading");
        TLDRevamp.Fixes.LoadFreeze.Holding = false;

        // A plank across a repair pit (big world gas station, 2026-11-11): the ray from its middle finds the pit's floor 4 m
        // down, its ends lie on the edges. Held in the air for 2 minutes before; carried by what is under its footprint now.
        // A floor not there yet is under none of it: still held.
        Func<tosaveitemscript> plank = () =>
        {
            var it = new tosaveitemscript(); it.RB = new Rigidbody { transform = it.transform, isKinematic = true };
            it.transform.position = new Vector3(20, 3, 20);
            it.transform.Colliders.Add(new Collider { transform = it.transform });
            it.Unfrozen = () => it.RB.isKinematic = false;
            return it;
        };
        var edge = new Collider();
        Physics.Hits = p => new[] { new RaycastHit { collider = ground, point = new Vector3(p.x, -1, p.z), distance = 4.5f } };
        Physics.Box = (p, e) => new[] { edge };
        TLDRevamp.Fixes.UnfreezeOnGround.Footprint = false;
        var p1 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p1, true }) && p1.RB.isKinematic, "A/B: Footprint off holds a plank over a pit (before)");
        TLDRevamp.Fixes.UnfreezeOnGround.Footprint = true;
        var p2 = plank();
        Check((bool)prefix.Invoke(null, new object[] { p2, true }), "a plank over a pit is carried by its ends");
        Physics.Box = (p, e) => Array.Empty<Collider>();
        var p3 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p3, true }) && p3.RB.isKinematic, "nothing under any of it (a floor still to come): held");
        Physics.Box = (p, e) => new[] { p3.transform.Colliders[0] };
        Check(!(bool)prefix.Invoke(null, new object[] { p3, true }), "its own collider doesn't carry it");
        // over its building, the building loaded: spawned in the air above a floor, let go as the game would
        var house = new Collider(); house.transform.Item = new poiScript();
        Physics.Hits = p => new[] { new RaycastHit { collider = house, point = new Vector3(p.x, -1, p.z), distance = 4.5f } };
        Physics.Box = (p, e) => Array.Empty<Collider>();
        var p4 = plank();
        Check((bool)prefix.Invoke(null, new object[] { p4, true }), "over its loaded building: let go");
        TLDRevamp.Fixes.UnfreezeOnGround.BuildingUnder = false;
        var p5 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p5, true }) && p5.RB.isKinematic, "A/B: BuildingUnder off holds it (before)");
        TLDRevamp.Fixes.UnfreezeOnGround.BuildingUnder = true;
        // ground there (terrain under it, out of reach), no building coming at that place: let go as the game does
        var terrainUnder = new Collider();
        Physics.Hits = p => new[] { new RaycastHit { collider = terrainUnder, point = new Vector3(p.x, -1, p.z), distance = 4.5f } };
        var hold = typeof(TLDRevamp.Fixes.UnfreezeOnGround).GetField("BuildingComingAt", BindingFlags.Static | BindingFlags.NonPublic);
        hold.SetValue(null, (Func<Vector3, bool>)(at => false));
        var p6 = plank();
        Check((bool)prefix.Invoke(null, new object[] { p6, true }), "ground there, no building coming: let go");
        hold.SetValue(null, (Func<Vector3, bool>)(at => true));
        var p7 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p7, true }) && p7.RB.isKinematic, "a building still coming there: held");
        hold.SetValue(null, (Func<Vector3, bool>)(at => false));
        TLDRevamp.Fixes.UnfreezeOnGround.GroundThere = false;
        var p8 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p8, true }) && p8.RB.isKinematic, "A/B: GroundThere off holds it (before)");
        TLDRevamp.Fixes.UnfreezeOnGround.GroundThere = true;
        Physics.Hits = p => Array.Empty<RaycastHit>();
        var p9 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p9, true }) && p9.RB.isKinematic, "nothing under it at all (terrain not made yet): held");
        hold.SetValue(null, null);
        // on another item that is still frozen (a sausage in a fridge waiting for its well): held until that item is let go
        var fridge = new tosaveitemscript(); fridge.RB = new Rigidbody { transform = fridge.transform, isKinematic = true };
        var shelf = new Collider { transform = fridge.transform, attachedRigidbody = fridge.RB };
        Physics.Hits = p => new[] { new RaycastHit { collider = shelf, point = new Vector3(p.x, 2.9f, p.z), distance = 0.4f } };
        Physics.Box = (p, e) => new[] { shelf };
        var p10 = plank();
        Check(!(bool)prefix.Invoke(null, new object[] { p10, true }) && p10.RB.isKinematic, "on a frozen item: held");
        fridge.RB.isKinematic = false;
        Check((bool)prefix.Invoke(null, new object[] { p10, true }), "that item let go: let go too");
        fridge.RB.isKinematic = true; fridge.buried = true;
        var p11 = plank();
        Check((bool)prefix.Invoke(null, new object[] { p11, true }), "a buried item (frozen for good) is ground");
        fridge.buried = false;
        TLDRevamp.Fixes.UnfreezeOnGround.FrozenNotGround = false;
        var p12 = plank();
        Check((bool)prefix.Invoke(null, new object[] { p12, true }), "A/B: FrozenNotGround off, a frozen item is ground (before)");
        TLDRevamp.Fixes.UnfreezeOnGround.FrozenNotGround = true;
        Console.WriteLine($"Teleport placement: {checks} checks passed");
    }
}

namespace UnityEngine
{
    public class Component
    {
        public Transform transform;
        public string name = "fixture";
        public T GetComponent<T>() where T : class => transform.GetComponent<T>();
        public T GetComponentInParent<T>() where T : class => GetComponent<T>();
        public T[] GetComponentsInChildren<T>() => transform.GetComponentsInChildren<T>();
        public int GetInstanceID() => GetHashCode();
    }
    public class Transform : Component
    {
        public Transform() { transform = this; }
        public object Item;
        public Transform parent;
        public Transform root => this;
        public bool IsChildOf(Transform t) => t == this;
        public Vector3 position, lossyScale = Vector3.one;
        public Quaternion rotation;
        public Vector3 right => Vector3.right;
        public Vector3 up => Vector3.up;
        public Vector3 forward => Vector3.forward;
        public List<Rigidbody> Bodies = new List<Rigidbody>();
        public List<Collider> Colliders = new List<Collider>();
        public new T GetComponent<T>() where T : class => Item as T;
        public new T[] GetComponentsInChildren<T>() => typeof(T) == typeof(Rigidbody) ? (T[])(object)Bodies.ToArray() : (T[])(object)Colliders.ToArray();
        public void GetComponentsInChildren<T>(bool inactive, List<T> into) { into.Clear(); into.AddRange(GetComponentsInChildren<T>()); }
        public T GetComponentInChildren<T>() where T : class => Item as T;
        public Vector3 TransformPoint(Vector3 p) => position + p;
        public Vector3 InverseTransformPoint(Vector3 p) => p - position;
    }
    public class Rigidbody : Component { public bool isKinematic; public Vector3 velocity, angularVelocity, position; }
    public class Collider : Component
    {
        public Collider() { transform = new Transform(); }
        public bool isTrigger, enabled = true;
        public Rigidbody attachedRigidbody;
        public Bounds bounds => new Bounds(transform.position, new Vector3(2, 2, 2));
    }
    public class TerrainCollider : Collider { }
    public class WheelCollider : Collider { }
    public struct RaycastHit { public Collider collider; public Vector3 point, normal; public float distance; }
    public struct Bounds
    {
        public Vector3 center, size;
        public Bounds(Vector3 c, Vector3 s) { center = c; size = s; }
        public Vector3 extents => size * .5f;
        public Vector3 min => center - extents;
        public Vector3 max => center + extents;
        public void Encapsulate(Bounds b) { Encapsulate(b.min); Encapsulate(b.max); }
        public void Encapsulate(Vector3 p)
        {
            var lo = min; var hi = max;
            lo = new Vector3(MathF.Min(lo.x,p.x),MathF.Min(lo.y,p.y),MathF.Min(lo.z,p.z));
            hi = new Vector3(MathF.Max(hi.x,p.x),MathF.Max(hi.y,p.y),MathF.Max(hi.z,p.z));
            center = (lo + hi) * .5f; size = hi - lo;
        }
    }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float a,float b,float c) { x=a;y=b;z=c; }
        public static Vector3 zero => default;
        public static Vector3 one => new Vector3(1,1,1);
        public static Vector3 right => new Vector3(1,0,0);
        public static Vector3 up => new Vector3(0,1,0);
        public static Vector3 forward => new Vector3(0,0,1);
        public static Vector3 down => new Vector3(0,-1,0);
        public float sqrMagnitude => x*x+y*y+z*z;
        public static Vector3 Scale(Vector3 a,Vector3 b) => new Vector3(a.x*b.x,a.y*b.y,a.z*b.z);
        public static Vector3 operator +(Vector3 a,Vector3 b) => new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b) => new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator *(Vector3 a,float b) => new Vector3(a.x*b,a.y*b,a.z*b);
    }
    public struct Quaternion { public static Quaternion identity => default; }
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }
    public static class Physics
    {
        public const int DefaultRaycastLayers = 0;
        public static Func<Vector3,RaycastHit[]> Hits = p => Array.Empty<RaycastHit>();
        public static Func<Vector3,Collider[],int> Capsule = (p,b) => 0;
        public static Func<Vector3,Vector3,Collider[]> Box = (p,e) => Array.Empty<Collider>();
        public static QueryTriggerInteraction LastRayTrigger, LastCapsuleTrigger;
        public static RaycastHit[] RaycastAll(Vector3 p, Vector3 dir, float dist, int layers, QueryTriggerInteraction trigger) { LastRayTrigger = trigger; return Hits(p); }
        public static int RaycastNonAlloc(Vector3 p,Vector3 dir,RaycastHit[] buf,float dist,int layers,QueryTriggerInteraction trigger) { var h=Hits(p); Array.Copy(h,buf,Math.Min(h.Length,buf.Length)); return Math.Min(h.Length,buf.Length); }
        public static int OverlapCapsuleNonAlloc(Vector3 a,Vector3 b,float radius,Collider[] buf,int layers,QueryTriggerInteraction trigger) { LastCapsuleTrigger = trigger; return Capsule(a,buf); }
        public static Collider[] OverlapBox(Vector3 p,Vector3 ext,Quaternion q,int layers,QueryTriggerInteraction trigger) => Box(p,ext);
        public static int OverlapBoxNonAlloc(Vector3 p,Vector3 ext,Collider[] buf,Quaternion q,int layers,QueryTriggerInteraction trigger) { var h=Box(p,ext); Array.Copy(h,buf,Math.Min(h.Length,buf.Length)); return Math.Min(h.Length,buf.Length); }
    }
    public static class Time { public static float realtimeSinceStartup; public static double realtimeSinceStartupAsDouble => realtimeSinceStartup; }
    public static class Mathf
    {
        public const float PI = MathF.PI, Deg2Rad = PI/180;
        public static float Abs(float v) => MathF.Abs(v);
        public static float Sin(float v) => MathF.Sin(v);
        public static float Cos(float v) => MathF.Cos(v);
        public static int CeilToInt(float v) => (int)MathF.Ceiling(v);
    }
}
namespace TeleportFakes
{
public class Item : Component
{
    public Item() { transform = new Transform { Item = this }; }
    public object car; public attachablescript attachable; public Rigidbody RB; public bool buried, ProxyReady = true;
    public Action Unfrozen;   // what the game's DistUnFreezeRB does, where a check needs it
    public void DistUnFreezeRB() { Unfrozen?.Invoke(); }
}
}
public class attachablescript { public object utanfuto; public bool attached; public UnityEngine.Transform point; }
public class attachgripscript { public object Grip; public tosaveitemscript tosaveitem; }
public class seatscript : Component { public tosaveitemscript tosave; }
public class pickupable : Component { }
public class poiScript : Component { }
public class randomFlyer : Component { }
public class fpscontroller : Component
{
    public fpscontroller() { transform = new Transform(); }
    public bool Bsitting; public seatscript seat; public pickupable pickedUp, inHandP;
    public void GetOut(Vector3 p,bool force) { Bsitting = false; }
}
namespace TeleportFakes
{
public class Main
{
    public static mainscript s; public fpscontroller player;
    public static Vector3 UnityPosFromGlobal(Vector3d p) => new Vector3((float)p.x,(float)p.y,(float)p.z);
    public static Vector3d GlobalFromUnityPos(Vector3 p) => new Vector3d(p.x,p.y,p.z);
}
}
public struct Vector3d
{
    public double x,y,z; public Vector3d(double a,double b,double c) { x=a;y=b;z=c; }
    public double magnitude => Math.Sqrt(x*x+y*y+z*z);
    public static Vector3d operator -(Vector3d a,Vector3d b) => new Vector3d(a.x-b.x,a.y-b.y,a.z-b.z);
}
namespace HarmonyLib
{
    public class HarmonyPatch : Attribute { public HarmonyPatch(Type t,string method) { } }
    public class HarmonyPrefix : Attribute { }
    public class HarmonyPriority : Attribute { public HarmonyPriority(int p) { } }
    public static class Priority { public const int Low = 0; }
}
namespace TLDRevamp
{
    public static class GroundPlacement
    {
        public static bool TpBusy => false;
        public static int Placements;
        public static void PlaceTpa(double x,double z,double y,bool retry = false) { Placements++; }
        public static void PlaceAt(double x,double z) { }
        public static void TpSettle(fpscontroller p) { }
        public static bool TpaWorldReady(double x,double y,double z) => false;
        public static RaycastHit? StandHit(float x,float z,float? below) => TpaPlacement.StandHit(x,z,below);
    }
    public static class SessionLog { public static int Arrivals, Failures; public static string LastArrival; public static void Event(string kind,int from=-1,int to=-1,float value=0,int count=0,float dx=0,float dy=0,float dz=0,string result="ok") { if (kind == "tpa-arrived") { Arrivals++; LastArrival = result; } if (kind == "tpa-failure") Failures++; } }
    // Panel history is covered by TeleportTest; placement runs with panels off.
    internal static class ObjectPanelEvents { internal static void TpaObject(uint net, bool sent, int player, double now) { } }
    public static class RevampSettings { public static void Save() { } }
    public static class Json { public static string Str(string s) => s; }
    public static class Plugin { public static Logger Log = new Logger(); public class Logger { public void LogWarning(string s) { } } }
}
namespace TLDRevamp.Fixes
{
    public static class LoadFreeze { internal static bool Holding; }
    public static class TrailerGrip { public static readonly List<attachgripscript> All = new List<attachgripscript>(); }
}
namespace TLDRevamp.Net
{
    public static class Entities
    {
        public const int MyId=1;
        public static bool RootNetOf(tosaveitemscript it,out uint net) { net=1;return true; }
        public static void ServerTpaTick() { }
        public static void ServerTpaBegin(int player,Vector3d pos) { }
    }
    internal static partial class EntityNumbers
    {
        internal static bool Finite(double d) => double.IsFinite(d);
    }


    internal static partial class EntityProxyPresentation
    {
        internal static bool TpaFloorReady(tosaveitemscript it) => it == null || it.ProxyReady;
    }


    internal static partial class EntityTeleportRefresh
    {
        internal static void DrainTpaInbox() { }
        internal static bool TpaInboxEmpty => true;
        internal static void BeginTpaRefresh() { }
    }

    public static class ItemSnapshot { public static List<tosaveitemscript> Group(tosaveitemscript car) => new List<tosaveitemscript> { car }; }
    public static class Mp
    {
        public static MpServer Server;
        public static ulong MySteamId() => 0;
        public static Vector3d LocalGlobal() => default;
        public static float LocalYaw() => 0;
    }
    public sealed partial class MpServer
    {
        internal sealed class Peer { internal int Id,Conn; internal bool Ready,HasPos; internal string Name; internal ulong SteamId; internal Vector3d Pos; internal float Yaw; internal uint SeatNet; }
        readonly Dictionary<int,Peer> _peers = new Dictionary<int,Peer>();
        readonly NetWriter _w = new NetWriter();
        readonly Transport T = new Transport();
    }
    public class Transport { public bool Send(int conn,NetWriter w,int flags) => true; }
    public static class SteamTransport { public const int SendReliable=1; }
    public static class Session { public static void Show(int k,string name,string text) { } public static string MyName() => "fixture"; }
    public static class Protocol { public const byte Chat=1; }
    public static class Plausibility { public static void Grace(int p) { } }
    public static class DedicatedServer { public static bool Enabled; }
}
