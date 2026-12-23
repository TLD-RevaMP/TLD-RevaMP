// Test stubs (not game code): the Unity, Harmony and game members src/TLDRevamp/Net/Entities.Hoses.cs touches, and the
// kernel members it calls. Only what HosesTest needs.
using System;
using System.Collections.Generic;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string method) { } }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPostfix : Attribute { }
}

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
    }

    public class Object
    {
        public string name = "";
        internal static readonly List<Object> Scene = new List<Object>();
        public static T[] FindObjectsOfType<T>() where T : Object
        {
            var l = new List<T>();
            foreach (var o in Scene) if (o is T t && (!(o is Component c) || c.gameObject.activeInHierarchy)) l.Add(t);
            return l.ToArray();
        }
    }

    public class GameObject : Object
    {
        public bool activeSelf = true;
        public GameObject parentGo;
        public bool activeInHierarchy => activeSelf && (parentGo == null || parentGo.activeInHierarchy);
        public void SetActive(bool on) { activeSelf = on; }
        public readonly List<Component> Components = new List<Component>();
        public T GetComponent<T>() where T : Component { foreach (var c in Components) if (c is T t) return t; return null; }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.GetComponent<Transform>();
        public T GetComponent<T>() where T : Component => gameObject.GetComponent<T>();
        /// A new object of its own with this component (and a Transform), in the scene.
        public static T Make<T>(string name, Transform parent = null) where T : Component, new()
        {
            var go = new GameObject { name = name };
            var t = typeof(T) == typeof(Transform) ? null : new Transform { gameObject = go, name = name };
            if (t != null) { go.Components.Add(t); t.parent = parent; if (parent != null) go.parentGo = parent.gameObject; }
            var c = new T { gameObject = go, name = name };
            go.Components.Add(c);
            if (c is Transform ct) { ct.parent = parent; if (parent != null) go.parentGo = parent.gameObject; }
            Scene.Add(c);
            return c;
        }
        public T Add<T>() where T : Component, new() { var c = new T { gameObject = gameObject, name = name }; gameObject.Components.Add(c); Scene.Add(c); return c; }
    }

    public class Transform : Component
    {
        public Vector3 position;
        public Transform parent;
        public Vector3 scale = new Vector3(1, 1, 1);   // a test's scaled body: TransformPoint without rotation
        public Transform root { get { var t = this; while (t.parent != null) t = t.parent; return t; } }
        public Vector3 TransformPoint(Vector3 p) => new Vector3(position.x + p.x * scale.x, position.y + p.y * scale.y, position.z + p.z * scale.z);
    }

    public static class Time { public static float realtimeSinceStartup = 1000f; }
    public class Rigidbody : Component { public bool isKinematic; }
    public class Collider : Component { public bool isTrigger; }
    public class CapsuleCollider : Collider { }
}

namespace TLDRevamp
{
    public static class Plugin
    {
        public sealed class Logger { public readonly List<string> Lines = new List<string>(); public void LogInfo(string s) => Lines.Add(s); }
        public static readonly Logger Log = new Logger();
    }
}

namespace TLDRevamp.Net
{
    public static partial class Entities
    {
        public sealed class Ent
        {
            public uint NetId; public int OwnerId; public bool Proxy, Stored; public float LetGoAt = -100f;
            public tosaveitemscript Root;
            public readonly List<UnityEngine.Rigidbody> MadeKinematic = new List<UnityEngine.Rigidbody>();
        }
        internal enum ClaimReason : byte
        {
            Driver = 1, DriverRetry, Pickup, CargoNear, CargoContact, CargoRelease, Contents, ContentsPlaced,
            CarCargo, RabbitNear, RabbitContact, RabbitObjectNear, RabbitObjectContact, PushGrip, Wear, BodyNear, BodyContact, Debug, ItemNear, ItemContact
        }
        internal static bool InSession;
        internal static readonly HashSet<UnityEngine.GameObject> Copies = new HashSet<UnityEngine.GameObject>();
        internal static bool IsProxy(UnityEngine.Component c) => c != null && (Copies.Contains(c.gameObject) || Copies.Contains(c.transform.root.gameObject));
        internal static readonly List<Ent> Table = new List<Ent>();
        internal static Ent OwnEntity(tosaveitemscript it) { foreach (var e in Table) if (e.Root == it) return e; return null; }
        internal static readonly List<tankscript> Poured = new List<tankscript>();
        private static void PouredHere(tankscript t) => Poured.Add(t);
    }

    internal static partial class EntityRagdolls
    {
        internal static readonly List<Entities.Ent> Followed = new List<Entities.Ent>();
        internal static void FollowRoot(Entities.Ent e) => Followed.Add(e);
    }
}

public class mainscript   // test stub, not game code
{
    public class fluidcontainer { public float amount; public float GetAmount() => amount; }
}
public class tankscript : UnityEngine.Component { public mainscript.fluidcontainer F = new mainscript.fluidcontainer(); }
public class mountStuff { }
public class tankcapscript : UnityEngine.Component { public bool canttube, tube; public float valve; public tankscript Tank; }
public class pickupable : UnityEngine.Component
{
    public tubescript tube; public UnityEngine.Transform disableThisWhenStored; public bool inRightHand, pickedUp; public mountStuff physlock; public tosaveitemscript tosave;
    internal static readonly List<pickupable> Inventory = new List<pickupable>();
    public int inInventory() => Inventory.IndexOf(this) + 1;
}
public class ragdollchildpos : UnityEngine.Component { public UnityEngine.Transform[] childs; public pickupable[] ps; public bool freezed; }
public class tosaveitemscript : UnityEngine.Component   // test stub, not game code
{
    public ragdollchildpos ragdollPos; public UnityEngine.Rigidbody RB;
    public void DistUnFreezeRB() { }
}
public class tubescript : UnityEngine.Component
{
    public bool isMain; public pickupable p; public tubescript T1, T2; public tankcapscript owncap, cap; public bool isAttached; public UnityEngine.GameObject Graphic;
    public UnityEngine.Collider C; public UnityEngine.Vector3 connectAnchor;
    public readonly List<string> Calls = new List<string>();
    public void Detach() { Calls.Add("detach"); cap = null; isAttached = false; }
    public void Attach(tankcapscript pcap) { Calls.Add("attach " + pcap.name); cap = pcap; isAttached = true; }
}
