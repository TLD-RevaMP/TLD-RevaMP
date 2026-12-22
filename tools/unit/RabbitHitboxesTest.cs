using System;
using System.Collections.Generic;
using TLDRevamp.Fixes;
using UnityEngine;

static class RabbitHitboxesTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static void Tick(float dt = 0.25f) { Time.time += dt; RabbitHitboxes.Tick(); }

    static int Main()
    {
        // a rabbit: two solid hitboxes and their two trigger twins on the ragdoll's animated limbs
        var head = new Collider("HeadCollider"); var body = new Collider("BodyCollider");
        var headTrig = new Collider("HeadCollider", trigger: true); var bodyTrig = new Collider("BodyCollider", trigger: true);
        var ai = new aiscript { alive = true, transform = new Transform(Vector3.zero), ragdoll = new ragdollactivatescript { animColliders = new[] { head, headTrig, body, bodyTrig } } };
        // a car 30 m off: a body, a bumper, a door, and its wash trigger
        var carRoot = new Transform(new Vector3(30, 0, 0));
        var bodyCol = new Collider("Body"); var bumper = new Collider("Bumper"); var door = new Collider("Door"); var wash = new Collider("WashTrigger", trigger: true);
        carRoot.Colliders.AddRange(new[] { bodyCol, bumper, door, wash });
        var car = new carscript { transform = carRoot };
        var far = new Transform(new Vector3(500, 0, 0)); var farCol = new Collider("FarBody"); far.Colliders.Add(farCol);
        mainscript.s = new mainscript { Cars = new List<carscript> { car, new carscript { transform = far }, null } };

        RabbitHitboxes.Track(ai);
        Check("a rabbit with solid hitboxes is tracked", RabbitHitboxes.LivingCount == 1);
        RabbitHitboxes.Track(new aiscript { alive = true, transform = new Transform(Vector3.zero), ragdoll = new ragdollactivatescript { animColliders = new[] { new Collider("t", trigger: true) } } });
        Check("a creature with only trigger hitboxes is not", RabbitHitboxes.LivingCount == 1);
        RabbitHitboxes.Track(null);
        RabbitHitboxes.Track(new aiscript { alive = true, transform = new Transform(Vector3.zero) });
        Check("no creature or no ragdoll: nothing", RabbitHitboxes.LivingCount == 1);

        Tick();
        Check("both solid hitboxes ignore the near car's solid colliders",
              Physics.Ignored(head, bodyCol) && Physics.Ignored(head, bumper) && Physics.Ignored(head, door) &&
              Physics.Ignored(body, bodyCol) && Physics.Ignored(body, bumper) && Physics.Ignored(body, door));
        Check("the car's triggers keep their touches (wash trigger)", !Physics.Ignored(head, wash) && !Physics.Ignored(body, wash));
        Check("the trigger hitboxes are left alone", !Physics.Ignored(headTrig, bodyCol) && !Physics.Ignored(bodyTrig, bodyCol));
        Check("a car beyond reach gets no pass", !Physics.Ignored(head, farCol));
        Check("two passes given", RabbitHitboxes.Passes == 2);

        int calls = Physics.Calls;
        Tick(0.05f);
        Check("no scan within the interval", Physics.Calls == calls);
        Tick();
        Check("a held pass costs one check, not a new pass", RabbitHitboxes.Passes == 2 && Physics.Calls == calls);

        var newPart = new Collider("Spoiler"); carRoot.Colliders.Add(newPart);
        Tick(0.25f);
        Check("a part put on is not seen before the recount", !Physics.Ignored(body, newPart));
        Tick(RabbitHitboxes.RecountS);
        Check("after the recount the new part is ignored too", Physics.Ignored(body, newPart) && Physics.Ignored(head, newPart));

        Physics.Forget(head);   // the pass lost (a collider switched off and on)
        Tick();
        Check("a lost pass is given again", Physics.Ignored(head, bodyCol) && RabbitHitboxes.Repaired >= 1);

        far.Position = new Vector3(20, 0, 0);
        Tick();
        Check("a car driving near gets its pass", Physics.Ignored(head, farCol) && Physics.Ignored(body, farCol));

        var off = new Collider("Off") { enabled = false }; carRoot.Colliders.Add(off);
        Tick(RabbitHitboxes.RecountS);
        Check("a switched-off collider is not paired", !Physics.Ignored(head, off));

        ai.alive = false;
        Tick();
        Check("a dead rabbit is dropped", RabbitHitboxes.LivingCount == 0);
        var late = new Collider("Late"); carRoot.Colliders.Add(late);
        Tick(RabbitHitboxes.RecountS);
        Check("and gets no more passes (its ragdoll limbs collide as before)", !Physics.Ignored(head, late));

        var ai2 = new aiscript { alive = true, transform = new Transform(new Vector3(30, 0, 5)), ragdoll = new ragdollactivatescript { animColliders = new[] { new Collider("B2") } } };
        RabbitHitboxes.Track(ai2);
        RabbitHitboxes.Enabled = false;
        Tick();
        Check("switched off: nothing is given", !Physics.Ignored(ai2.ragdoll.animColliders[0], bodyCol));
        RabbitHitboxes.Enabled = true;
        mainscript.s.Cars = null;
        Tick();
        Check("no car list: no throw, nothing given", !Physics.Ignored(ai2.ragdoll.animColliders[0], bodyCol));
        mainscript.s = null;
        Tick();
        Check("no world: no throw", true);
        Check("stats read", RabbitHitboxes.Stats().Contains("\"living\":1"));

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}

// Minimal doubles of the game's and Unity's types; the game's implementation is never copied into the repository.
public sealed class aiscript { public bool alive; public Transform transform; public ragdollactivatescript ragdoll; }
public sealed class ragdollactivatescript { public Collider[] animColliders; }
public sealed class carscript { public Transform transform; } // test stub, not game code
public sealed class mainscript { public static mainscript s; public List<carscript> Cars; } // test stub, not game code
namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
    }
    public static class Time { public static float time; }
    public class Object
    {
        static int _ids;
        readonly int _id = ++_ids;
        public int GetInstanceID() => _id;
    }
    public sealed class Collider : Object
    {
        public readonly string name; public bool isTrigger, enabled = true;
        public Collider(string name, bool trigger = false) { this.name = name; isTrigger = trigger; }
    }
    public sealed class Transform : Object
    {
        public Vector3 Position; public readonly List<Collider> Colliders = new List<Collider>();
        public Transform(Vector3 p) { Position = p; }
        public Vector3 position => Position;
        public Transform root => this;
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : class
        {
            var r = new List<T>(); foreach (var c in Colliders) r.Add(c as T); return r.ToArray();
        }
    }
    public static class Physics
    {
        static readonly HashSet<(int, int)> Pairs = new HashSet<(int, int)>();
        public static int Calls;
        public static void IgnoreCollision(Collider a, Collider b, bool ignore) { Calls++; if (ignore) Pairs.Add((a.GetInstanceID(), b.GetInstanceID())); }
        public static bool GetIgnoreCollision(Collider a, Collider b) => Pairs.Contains((a.GetInstanceID(), b.GetInstanceID()));
        public static bool Ignored(Collider a, Collider b) => GetIgnoreCollision(a, b);
        public static void Forget(Collider a) => Pairs.RemoveWhere(p => p.Item1 == a.GetInstanceID());
    }
}
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string method) { } }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPostfix : Attribute { }
}
