using System;
using System.Collections.Generic;
using System.Linq;
using TLDRevamp.Fixes;
using UnityEngine;

/// BallHitchRiders against stand-ins for Unity and the game's storage types: which bodies carried on a trailer deck are
/// moved with it when BallHitch corrects a stretched ball joint. Cars in mountStuff.storedcars (on the trailer's
/// physLocks or under it), their attached parts (separate bodies in slots), and stored pickupables; never the trailer,
/// the tow car, kinematic copies, unrelated cars, or a body already in the FixedJoint group twice.
static class BallHitchRidersTest
{
    static int checks;
    static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception(why); }

    static GameObject Go(string name) => new GameObject(name);
    static T Add<T>(GameObject go, string name) where T : Component, new() { var c = go.Add<T>(); c.name = string.IsNullOrEmpty(go.name) ? name : go.name; return c; }
    static Rigidbody Body(GameObject go) => Add<Rigidbody>(go, go.name);
    static void Child(GameObject parent, GameObject child) => child.transform.SetParent(parent.transform);

    static int Main()
    {
        var ownGo = Go("trailer"); var own = Body(ownGo);
        var towGo = Go("tow car"); var tow = Body(towGo);
        var group = new List<Rigidbody> { own };
        var seen = new HashSet<Rigidbody> { own };

        var n = BallHitchRiders.Gather(own, tow, group, seen, null, out int riders);
        Check(n == 0 && riders == 0 && group.Count == 1, "an empty trailer moves only itself");

        // the trailer's car area: storedcars holds the loaded car; its wheel and rim are separate bodies jointed through slots
        var trailerSave = Add<tosaveitemscript>(ownGo, "trailerSave");
        var mountGo = Go("CarMount"); Child(ownGo, mountGo);
        var mount = Add<mountStuff>(mountGo, "CarMount");
        trailerSave.physLocks = new List<mountStuff> { mount };
        var carGo = Go("Car01"); var car = Add<carscript>(carGo, "Car01"); var carRb = Body(carGo); car.RB = carRb;
        var carSave = Add<tosaveitemscript>(carGo, "carSave"); car.tosave = carSave;
        mount.storedcars.Add(car);
        var slotGo = Go("WheelSlot"); Child(carGo, slotGo); var wheelSlot = Add<partslotscript>(slotGo, "WheelSlot");
        wheelSlot.tosaveitem = carSave; carSave.partslotscripts.Add(wheelSlot);
        var wheelGo = Go("wheel"); var wheel = Add<attachablescript>(wheelGo, "wheel"); var wheelRb = Body(wheelGo); wheel.RB = wheelRb;
        var wheelSave = Add<tosaveitemscript>(wheelGo, "wheelSave"); wheel.tosave = wheelSave;
        wheelSlot.parts.Add(wheel);
        var rimSlotGo = Go("RimSlot"); Child(wheelGo, rimSlotGo); var rimSlot = Add<partslotscript>(rimSlotGo, "RimSlot");
        rimSlot.tosaveitem = wheelSave; wheelSave.partslotscripts.Add(rimSlot);
        var rimGo = Go("rim"); var rim = Add<attachablescript>(rimGo, "rim"); var rimRb = Body(rimGo); rim.RB = rimRb;
        rim.tosave = Add<tosaveitemscript>(rimGo, "rimSave"); rimSlot.parts.Add(rim);
        var seatGo = Go("seat body"); var seatRb = Body(seatGo); Child(carGo, seatGo);

        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        var names = new List<string>();
        n = BallHitchRiders.Gather(own, tow, group, seen, names, out riders);
        Check(riders == 4 && n == 4, "loaded car, its wheel, its rim part and its child body: four riders");
        Check(group.Contains(carRb) && group.Contains(wheelRb) && group.Contains(rimRb) && group.Contains(seatRb), "all carried bodies are added to the group");
        Check(!group.Contains(own) || group.Count(x => x == own) == 1, "trailer itself once");
        Check(!group.Contains(tow), "tow car not moved");
        Check(names.SequenceEqual(new[] { "Car01", "seat body", "wheel", "rim" }), "rider names reported: " + string.Join(",", names));

        // kinematic copies and parts are skipped; a dynamic part of a kinematic car still follows that part's own body
        var kinGo = Go("kin car"); var kin = Add<carscript>(kinGo, "kin car"); var kinRb = Body(kinGo); kinRb.isKinematic = true; kin.RB = kinRb;
        mount.storedcars.Add(kin);
        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(riders == 4 && !group.Contains(kinRb), "kinematic car skipped");

        // a stored pickupable with a body and a nested dynamic child; a kinematic pickupable is skipped
        var boxGo = Go("box"); var box = Add<pickupable>(boxGo, "box"); var boxRb = Body(boxGo); box.RB = boxRb; Child(mountGo, boxGo);
        var lidGo = Go("lid"); var lidRb = Body(lidGo); Child(boxGo, lidGo);
        mount.stored.Add(box);
        var kinBoxGo = Go("kin box"); var kinBox = Add<pickupable>(kinBoxGo, "kin box"); var kinBoxRb = Body(kinBoxGo); kinBoxRb.isKinematic = true; kinBox.RB = kinBoxRb; Child(mountGo, kinBoxGo);
        mount.stored.Add(kinBox);
        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(riders == 6 && group.Contains(boxRb) && group.Contains(lidRb) && !group.Contains(kinBoxRb), "stored item body and its child follow, kinematic item skipped");

        // a second mount under the trailer lists the same car: each body once
        var mount2Go = Go("CarMount2"); Child(ownGo, mount2Go); var mount2 = Add<mountStuff>(mount2Go, "CarMount2");
        mount2.storedcars.Add(car); mount2.storedcars.Add(car);
        var trailerSave2 = Add<tosaveitemscript>(mount2Go, "mount save"); trailerSave2.physLocks = new List<mountStuff> { mount2 };
        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(riders == 6 && group.Count == 7 && group.Distinct().Count() == group.Count, "duplicate mount/car entries add each body once");

        // a body already in the FixedJoint group (a car tied to the trailer) is a rider but not added twice
        group = new List<Rigidbody> { own, carRb }; seen = new HashSet<Rigidbody> { own, carRb };
        n = BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(riders == 6 && n == 5 && group.Count == 7 && group.Count(x => x == carRb) == 1, "fixed-joint body reported once and not added twice");

        // the tow car is never a rider, even if a storage list names it
        mount2.storedcars.Add(Add<carscript>(towGo, "tow carscript")); towGo.GetComponent<carscript>().RB = tow;
        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(riders == 6 && !group.Contains(tow), "tow car excluded");

        // an unrelated car not in any storage area is not collected
        var otherGo = Go("other car"); var other = Add<carscript>(otherGo, "other car"); var otherRb = Body(otherGo); other.RB = otherRb;
        group = new List<Rigidbody> { own }; seen = new HashSet<Rigidbody> { own };
        BallHitchRiders.Gather(own, tow, group, seen, null, out riders);
        Check(!group.Contains(otherRb), "unrelated car not moved");

        // a trailer with no tosaveitemscript: its mountStuff under the hierarchy still supplies the car
        var plainGo = Go("plain trailer"); var plain = Body(plainGo); var pmGo = Go("mount"); Child(plainGo, pmGo); var pm = Add<mountStuff>(pmGo, "mount");
        var cargoGo = Go("cargo"); var cargo = Add<carscript>(cargoGo, "cargo"); var cargoRb = Body(cargoGo); cargo.RB = cargoRb; pm.storedcars.Add(cargo);
        group = new List<Rigidbody> { plain }; seen = new HashSet<Rigidbody> { plain };
        BallHitchRiders.Gather(plain, tow, group, seen, null, out riders);
        Check(riders == 1 && group.Contains(cargoRb), "hierarchy mount without a save still found");

        Console.WriteLine("ALL PASS (" + checks + " ball hitch rider checks)");
        return 0;
    }
}

// ---- stand-ins for Unity and the game's storage types (test stubs, not game code)
namespace UnityEngine
{
    public class Object { public string name = ""; }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject != null ? gameObject.transform : null;
        public T GetComponent<T>() where T : class => gameObject != null ? gameObject.Get<T>() : null;
        public T GetComponentInParent<T>() where T : class
        {
            for (var t = transform; t != null; t = t.parent) { var c = t.gameObject != null ? t.gameObject.Get<T>() : null; if (c != null) return c; }
            return null;
        }
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : class
        {
            var list = new List<T>();
            void Walk(Transform t)
            {
                if (t == null || t.gameObject == null) return;
                foreach (var c in t.gameObject.components) if (c is T x) list.Add(x);
                foreach (var ch in t.children) Walk(ch);
            }
            Walk(transform);
            return list.ToArray();
        }
    }
    public class Behaviour : Component { }
    public class MonoBehaviour : Behaviour { }
    public class Transform : Component
    {
        public Transform parent;
        public readonly List<Transform> children = new List<Transform>();
        public void SetParent(Transform p)
        {
            if (parent != null) parent.children.Remove(this);
            parent = p;
            if (p != null) p.children.Add(this);
        }
    }
    public class GameObject : Object
    {
        public readonly Transform transform;
        public readonly List<Component> components = new List<Component>();
        public GameObject(string name = "")
        {
            this.name = name;
            transform = new Transform { gameObject = this, name = name };
            components.Add(transform);
        }
        public T Add<T>() where T : Component, new()
        {
            var c = new T { gameObject = this, name = name };
            components.Add(c);
            return c;
        }
        public T Get<T>() where T : class
        {
            foreach (var c in components) if (c is T t) return t;
            return null;
        }
        public T GetComponent<T>() where T : class => Get<T>();
    }
    public class Rigidbody : Component { public bool isKinematic; }
}

public class tosaveitemscript : MonoBehaviour   // test stub, not game code
{
    public List<mountStuff> physLocks;
    public List<partslotscript> partslotscripts = new List<partslotscript>();
}
public class mountStuff : MonoBehaviour   // test stub, not game code
{
    public List<carscript> storedcars = new List<carscript>();
    public List<pickupable> stored = new List<pickupable>();
}
public class carscript : MonoBehaviour   // test stub, not game code
{
    public Rigidbody RB;
    public tosaveitemscript tosave;
}
public class pickupable : MonoBehaviour   // test stub, not game code
{
    public Rigidbody RB;
    public tosaveitemscript tosave;
}
public class attachablescript : MonoBehaviour   // test stub, not game code
{
    public Rigidbody RB;
    public tosaveitemscript tosave;
}
public class partslotscript : MonoBehaviour   // test stub, not game code
{
    public tosaveitemscript tosaveitem;
    public List<attachablescript> parts = new List<attachablescript>();
}
