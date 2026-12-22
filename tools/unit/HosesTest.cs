using System;
using System.Reflection;
using TLDRevamp.Net;
using UnityEngine;

// The siphon hose's rules in a session (src/TLDRevamp/Net/Entities.Hoses.cs), on the production file with stub game types.
static class HosesTest
{
    static int fails;
    static void Check(bool ok, string name) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    sealed class Hose
    {
        public tosaveitemscript Item; public tubescript Main; public tubescript[] Segs = new tubescript[6]; public pickupable[] Ps = new pickupable[6];
        public Entities.Ent E;
    }

    /// LeszivocsoB0…B5 as the game has them: six root objects, B2 the item, B0 and B5 the ends with a cap each; B5's joint
    /// anchor 0.17 m from its origin (its connectAnchor on a scaled body).
    static Hose MakeHose(uint net)
    {
        var h = new Hose();
        for (int i = 0; i < 6; i++)
        {
            var t = Component.Make<tubescript>("LeszivocsoB" + i);
            t.transform.position = new Vector3(i * 0.17f, 1f, 0f);
            t.C = t.Add<CapsuleCollider>();
            t.Add<Rigidbody>();
            var p = t.Add<pickupable>(); p.tube = t; t.p = p; p.disableThisWhenStored = t.transform;
            h.Segs[i] = t; h.Ps[i] = p;
        }
        h.Main = h.Segs[2];
        h.Item = h.Main.Add<tosaveitemscript>();
        h.Item.RB = h.Main.GetComponent<Rigidbody>();
        h.Item.ragdollPos = h.Main.Add<ragdollchildpos>();
        h.Item.ragdollPos.childs = new[] { h.Segs[0].transform, h.Segs[1].transform, h.Segs[3].transform, h.Segs[4].transform, h.Segs[5].transform };
        h.Item.ragdollPos.ps = h.Ps;
        foreach (var p in h.Ps) p.tosave = h.Item;
        foreach (var s in h.Segs) { s.T1 = h.Segs[0]; s.T2 = h.Segs[5]; }
        h.Segs[0].owncap = Component.Make<tankcapscript>("TankCap", h.Segs[0].transform);
        h.Segs[5].owncap = Component.Make<tankcapscript>("TankCap (1)", h.Segs[5].transform);
        h.Segs[5].connectAnchor = new Vector3(0f, 0.002f, 0f); h.Segs[5].transform.scale = new Vector3(84f, 84f, 84f);
        h.Main.Graphic = new GameObject { name = "LeszivocsoModel" };
        h.E = new Entities.Ent { NetId = net, OwnerId = 1, Root = h.Item };
        Entities.Table.Add(h.E);
        return h;
    }

    static tankcapscript MakeCap(string name, Vector3 at, float valve, bool body = true)
    {
        var root = Component.Make<Transform>(name);
        if (body) root.Add<Rigidbody>();
        var cap = Component.Make<tankcapscript>(name + "/TankCap", root);
        cap.transform.position = at; cap.valve = valve; cap.Tank = cap.Add<tankscript>();
        return cap;
    }

    static object PatchCall(string type, string method, object[] args)
    {
        var t = typeof(EntityHoses).GetNestedType(type, BindingFlags.NonPublic);
        var m = t.GetMethod(method, Static);
        m.Invoke(null, args);
        return args.Length > 1 ? args[1] : null;
    }

    static int Main()
    {
        var plain = new tosaveitemscript { gameObject = new GameObject() };
        Check(EntityHoses.MainOf(plain) == null && !EntityHoses.Is(new Entities.Ent { Root = plain }), "an item without limbs or a tube is no hose");

        // ---- stored by the end in the hand
        var h = MakeHose(10);
        Check(EntityHoses.MainOf(h.Item) == h.Main && EntityHoses.Is(h.E), "B2 with its limbs and tube is the hose, B0/B5 its ends");
        Check(!EntityHoses.AnyStored(h.Item), "lying about: not stored");
        pickupable.Inventory.Add(h.Ps[0]);
        Check(!EntityHoses.AnyStored(h.Item), "in an inventory slot but still out (in the hand): not stored");
        h.Segs[0].gameObject.SetActive(false);
        Check(EntityHoses.AnyStored(h.Item), "stored by B0 (the item B2 not in the inventory itself): stored");
        EntityHoses.Rules = false;
        Check(!EntityHoses.AnyStored(h.Item) && EntityHoses.MainOf(h.Item) == null, "A/B off: as before, no hose rules");
        EntityHoses.Rules = true;
        pickupable.Inventory.Clear(); h.Segs[0].gameObject.SetActive(true);

        // ---- a copy shown stored hides every segment and the mesh
        EntityHoses.ShowStored(h.E, true);
        bool allHidden = !h.Main.Graphic.activeSelf; foreach (var s in h.Segs) allHidden &= !s.gameObject.activeSelf;
        Check(allHidden, "a copy stored by its owner: every segment and the mesh hidden");
        EntityHoses.ShowStored(h.E, false);
        bool allShown = h.Main.Graphic.activeSelf; foreach (var s in h.Segs) allShown &= s.gameObject.activeSelf;
        Check(allShown, "taken out again: all shown");

        // ---- touch claims
        foreach (Entities.ClaimReason r in Enum.GetValues(typeof(Entities.ClaimReason)))
        {
            bool touch = r == Entities.ClaimReason.CargoNear || r == Entities.ClaimReason.CargoContact || r == Entities.ClaimReason.BodyNear || r == Entities.ClaimReason.BodyContact ||
                         r == Entities.ClaimReason.ItemNear || r == Entities.ClaimReason.ItemContact || r == Entities.ClaimReason.RabbitObjectNear || r == Entities.ClaimReason.RabbitObjectContact;
            Check(EntityHoses.SkipTouchClaim(h.E, r) == touch, "a hose's " + r + " claim " + (touch ? "skipped" : "kept"));
        }
        Check(!EntityHoses.SkipTouchClaim(new Entities.Ent { Root = plain }, Entities.ClaimReason.BodyNear), "other items keep their touch claims");

        // ---- segments, and the pickup lookup
        Check(EntityHoses.SegmentOf(h.E, h.Ps[0]) && EntityHoses.SegmentOf(h.E, h.Ps[5]) && !EntityHoses.SegmentOf(h.E, new pickupable()), "its six pickupables are its segments");
        Check(Entities.HoseCopyOf(h.Ps[0]) == null, "grabbing a segment of our own hose: nothing to claim");
        h.E.Proxy = true;
        Check(Entities.HoseCopyOf(h.Ps[0]) == h.E && Entities.HoseCopyOf(h.Ps[4]) == h.E, "grabbing any segment of a copy: the hose (its limbs are no item's root)");

        // ---- becoming a copy: limbs kinematic and following, quiet, ends off their caps
        var barrel = MakeCap("BARREL", new Vector3(0f, 1f, 0f), 1f);
        h.Segs[0].isAttached = true; h.Segs[0].cap = barrel;
        EntityHoses.CopyNow(h.E);
        Check(!h.Segs[0].isAttached && h.Segs[0].Calls.Contains("detach") && h.Segs[5].Calls.Count == 0, "a copy here: its mounted end lets go, the free one is left alone");
        EntityHoses.CopyLimbs(h.E);
        bool limbsKin = true; foreach (var l in h.Item.ragdollPos.childs) limbsKin &= l.GetComponent<Rigidbody>().isKinematic;
        Check(limbsKin && h.E.MadeKinematic.Count == 5 && EntityRagdolls.Followed.Contains(h.E), "its five limbs kinematic (restored with the copy's bodies) and following B2");
        EntityHoses.Quiet(h.E, true);
        bool triggers = true; foreach (var s in h.Segs) triggers &= s.C.isTrigger;
        Check(triggers, "a copy's segments are triggers: nothing pushed, still found by the pickup ray");
        EntityHoses.Quiet(h.E, false);
        bool solid = true; foreach (var s in h.Segs) solid &= !s.C.isTrigger;
        Check(solid, "ours again: solid");

        // ---- becoming ours again: each end shown on an open cap goes on it
        h.E.Proxy = false;
        foreach (var s in h.Segs) s.Calls.Clear();
        var can = MakeCap("Can", new Vector3(5f * 0.17f, 1f + 0.168f, 0f), 1f);   // B5's anchor point, 0.17 m above its origin
        EntityHoses.OwnedNow(h.E);
        Check(h.Segs[0].Calls.Contains("attach BARREL/TankCap") && h.Segs[5].Calls.Contains("attach Can/TankCap"), "both ends mounted on the caps their anchors are shown on");
        h.Segs[0].Detach(); h.Segs[5].Detach(); foreach (var s in h.Segs) s.Calls.Clear();
        can.valve = 0f; barrel.transform.position = new Vector3(0f, 1.3f, 0f);
        EntityHoses.OwnedNow(h.E);
        Check(h.Segs[0].Calls.Count == 0 && h.Segs[5].Calls.Count == 0, "a closed cap, or one 0.3 m off: not mounted");
        can.valve = 1f; h.E.Stored = true;
        EntityHoses.OwnedNow(h.E);
        Check(h.Segs[5].Calls.Count == 0, "stored: nothing mounted");
        h.E.Stored = false;
        var noBody = MakeCap("Building", h.Segs[0].transform.position, 1f, body: false);
        EntityHoses.OwnedNow(h.E);
        Check(h.Segs[0].Calls.Count == 0 && h.Segs[5].Calls.Contains("attach Can/TankCap"), "a cap with no body to join is skipped (tubescript.AddJoint needs one)");

        // ---- lying in another player's car: theirs, but not while its user has it on a cap or has just let go of it
        var lying = new[] { Entities.ClaimReason.CargoRelease, Entities.ClaimReason.Contents, Entities.ClaimReason.ContentsPlaced };
        h.Segs[5].Detach();   // as every copy (CopyNow): its ends are only shown on their caps
        bool kept = true, taken = true;
        foreach (var r in lying) kept &= EntityHoses.SkipTouchClaim(h.E, r);   // B5's anchor is on the can's open cap
        Check(kept, "an end on an open cap: the car's owner doesn't take the hose");
        EntityHoses.KeepInUse = false;
        foreach (var r in lying) taken &= !EntityHoses.SkipTouchClaim(h.E, r);
        EntityHoses.KeepInUse = true;
        Check(taken, "A/B off: taken, as before");
        can.valve = 0f; noBody.valve = 0f; taken = true;
        foreach (var r in lying) taken &= !EntityHoses.SkipTouchClaim(h.E, r);
        Check(taken, "no end on a cap: it only lies there, the car's owner takes it");
        h.E.LetGoAt = Time.realtimeSinceStartup - 0.5f;
        Check(EntityHoses.SkipTouchClaim(h.E, Entities.ClaimReason.CargoRelease), "let go half a second ago: wait for its poses (mounting an end lets go first)");
        h.E.LetGoAt = Time.realtimeSinceStartup - EntityHoses.SettleS - 0.1f;
        Check(!EntityHoses.SkipTouchClaim(h.E, Entities.ClaimReason.Contents), "and taken after that");
        can.valve = 1f;

        // ---- the loose end's valve with nobody holding the hose
        var running = h.Segs[0]; running.isMain = true;   // not B2, the item's body
        h.Segs[0].owncap.valve = 0.7f;
        h.Ps[0].pickedUp = true;
        PatchCall("NobodyDrains", "Postfix", new object[] { running });
        Check(h.Segs[0].owncap.valve == 0.7f, "held: the hand moves the valve");
        h.Ps[0].pickedUp = false;
        Entities.InSession = true; Entities.Copies.Add(h.Main.gameObject);
        PatchCall("NobodyDrains", "Postfix", new object[] { running });
        Check(h.Segs[0].owncap.valve == 0.7f, "another player's copy: left as its owner has it");
        Entities.Copies.Clear(); Entities.InSession = false;
        PatchCall("NobodyDrains", "Postfix", new object[] { running });
        Check(h.Segs[0].owncap.valve == 0f && EntityHoses.ValvesClosed == 1, "let go: the valve closes, the tank keeps its fuel (single player too)");

        // ---- draining another player's tank through the loose end's cap
        var tank = can.Tank; tank.F.amount = 20f;
        var drainCap = h.Segs[0].owncap; drainCap.Tank = tank; drainCap.valve = 1f;
        Entities.InSession = true; Entities.Copies.Add(can.transform.root.gameObject);
        var args = new object[] { drainCap, 0f };
        PatchCall("DrainOutOfCopy", "Prefix", args);
        Check((float)args[1] == 20f && EntityHoses.Draining(tank.F), "out of a copy's tank: its loss lets through (CopyFluids)");
        tank.F.amount = 19.5f;
        PatchCall("DrainOutOfCopy", "Postfix", new object[] { drainCap, (float)args[1] });
        Check(!EntityHoses.Draining(tank.F) && Entities.Poured.Contains(tank) && EntityHoses.DrainEdits == 1, "what left it goes to its owner as an edit");
        Entities.Copies.Clear(); Entities.Poured.Clear();
        PatchCall("DrainOutOfCopy", "Prefix", args);
        Check((float)args[1] < 0f && !EntityHoses.Draining(tank.F), "out of our own tank: the game's own loss");
        Entities.Copies.Add(can.transform.root.gameObject);
        var barrelCap = MakeCap("Barrel2", new Vector3(9f, 0f, 0f), 1f); barrelCap.Tank = tank;
        PatchCall("DrainOutOfCopy", "Prefix", new object[] { barrelCap, 0f });
        Check(!EntityHoses.Draining(tank.F), "a cap not on a hose: CopyFluids keeps the copy's losses off");
        Entities.Copies.Clear(); Entities.InSession = false;

        // ---- a building's hose: frozen limbs go with B2
        var f = MakeHose(11);
        foreach (var l in f.Item.ragdollPos.childs) l.GetComponent<Rigidbody>().isKinematic = true;
        f.Item.RB.isKinematic = true;
        PatchCall("LimbsGoWithTheHose", "Postfix", new object[] { f.Item });
        Check(f.Item.ragdollPos.childs[0].GetComponent<Rigidbody>().isKinematic, "B2 still frozen (nothing under it yet): its limbs too");
        f.Item.RB.isKinematic = false; f.Ps[4].physlock = new mountStuff();
        PatchCall("LimbsGoWithTheHose", "Postfix", new object[] { f.Item });
        int free = 0; foreach (var l in f.Item.ragdollPos.childs) if (!l.GetComponent<Rigidbody>().isKinematic) free++;
        Check(free == 4 && f.Ps[4].GetComponent<Rigidbody>().isKinematic, "B2 let go: its limbs too, but not one locked in a container");
        var g = MakeHose(12);
        foreach (var l in g.Item.ragdollPos.childs) l.GetComponent<Rigidbody>().isKinematic = true;
        Entities.InSession = true; Entities.Copies.Add(g.Main.gameObject);
        PatchCall("LimbsGoWithTheHose", "Postfix", new object[] { g.Item });
        Check(g.Item.ragdollPos.childs[0].GetComponent<Rigidbody>().isKinematic, "another player's copy: its limbs stay as the copy has them");
        Entities.InSession = false;

        Console.WriteLine(fails == 0 ? "all hose checks passed" : fails + " hose check(s) failed");
        return fails == 0 ? 0 : 1;
    }
}
