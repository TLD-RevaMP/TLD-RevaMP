// SaveKeyCache gives out exactly the keys the game's GetNewKey gives out. The game's GetNewKey is copied into a stub
// savedatascript below; every key the fix gives is compared with the game's walk computed just before. Random mixes of
// what the game and mods do to the two collections: new items (AddNew), keys taken alone, items removed, far items added
// (some above every key), far ids rewritten in place (a frame later, as the fix assumes), lastID written, the "ignore
// save" mode, the far list replaced, new frames.
using System;
using System.Collections.Generic;
using System.Reflection;

static class SaveKeyCacheTest
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }

    static readonly Type Fix = typeof(TLDRevamp.Fixes.SaveKeyCache);
    static readonly MethodInfo Pre = Fix.GetMethod("GetNewKeyPrefix", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly MethodInfo Post = Fix.GetMethod("GetNewKeyPostfix", BindingFlags.NonPublic | BindingFlags.Static);
    static readonly MethodInfo AddPost = Fix.GetMethod("AddNewPostfix", BindingFlags.NonPublic | BindingFlags.Static);

    // the game's walk, without side effects
    static uint Expected(savedatascript s)
    {
        if (s.ignoringSave)
        {
            uint g = s.ignoreSaveLastID == 0 ? 1u : s.ignoreSaveLastID;
            foreach (var kv in s.items) if (g <= kv.Key) g = kv.Key;
            return g + 1;
        }
        uint e = s.data.lastID == 0 ? 1u : s.data.lastID;
        if (e < s.ignoreSaveLastID) e = s.ignoreSaveLastID + 1;
        foreach (var kv in s.items) if (e <= kv.Key) e = kv.Key;
        foreach (var it in s.data.itemData.items) if (e <= it.id) e = it.id;
        return e + 1;
    }

    // GetNewKey as Harmony runs it with the fix: prefix, the game's method unless skipped, postfix
    static uint Key(savedatascript s)
    {
        var args = new object[] { s, 0u, false };
        bool run = (bool)Pre.Invoke(null, args);
        uint r = run ? s.GetNewKey() : (uint)args[1];
        Post.Invoke(null, new object[] { s, (bool)args[2] });
        return r;
    }

    static long checkedKeys, differ;
    static uint CheckedKey(savedatascript s)
    {
        uint want = Expected(s);
        uint got = Key(s);
        checkedKeys++;
        if (got != want) differ++;
        return got;
    }

    static void AddNew(savedatascript s, tosaveitemscript t)
    {
        uint k = CheckedKey(s);
        s.items.Add(k, t); t.idInSave = k;
        AddPost.Invoke(null, new object[] { s });
    }

    static int Main()
    {
        Check(TLDRevamp.Fixes.SaveKeyCache.Available, "the collections' change counters are found");
        var rnd = new Random(12345);
        for (int world = 0; world < 20; world++)
        {
            var s = new savedatascript();
            for (int i = 0; i < rnd.Next(0, 3000); i++) s.data.itemData.items.Add(new save_item { id = (uint)rnd.Next(1, 50000) });
            s.data.lastID = (uint)rnd.Next(0, 3);
            for (int step = 0; step < 20000; step++)
            {
                int op = rnd.Next(100);
                if (op < 55) AddNew(s, new tosaveitemscript());
                else if (op < 65) CheckedKey(s);
                else if (op < 72 && s.items.Count > 0) { var keys = new List<uint>(s.items.Keys); s.items.Remove(keys[rnd.Next(keys.Count)]); }
                else if (op < 78) s.data.itemData.items.Add(new save_item { id = (uint)rnd.Next(1, (int)Math.Min(int.MaxValue, s.data.lastID + 500)) });
                else if (op < 80 && s.data.itemData.items.Count > 0) { s.data.itemData.items[rnd.Next(s.data.itemData.items.Count)].id = s.data.lastID + (uint)rnd.Next(0, 50); UnityEngine.Time.frameCount++; }
                else if (op < 82) s.data.lastID = (uint)Math.Max(0, (long)s.data.lastID + rnd.Next(-20, 20));
                else if (op < 84) s.ignoringSave = !s.ignoringSave;
                else if (op < 85) s.ignoreSaveLastID = s.data.lastID + (uint)rnd.Next(0, 30);
                else if (op < 86) s.data.itemData.items = new List<save_item>(s.data.itemData.items);
                else if (op < 87) { s.data = new savedata { lastID = s.data.lastID, itemData = s.data.itemData }; }
                else if (op < 95) UnityEngine.Time.frameCount++;
                // else: several keys in one frame
            }
        }
        Check(differ == 0, "every key equals the game's (" + checkedKeys + " keys, " + differ + " differ)");
        Check(TLDRevamp.Fixes.SaveKeyCache.Skipped > checkedKeys / 3, "most walks are skipped (" + TLDRevamp.Fixes.SaveKeyCache.Skipped + " skipped, " + TLDRevamp.Fixes.SaveKeyCache.Walks + " walks)");

        // a car: 42 keys in one frame, each added to the live items: one walk
        var w = new savedatascript();
        for (int i = 0; i < 20000; i++) w.data.itemData.items.Add(new save_item { id = (uint)(i * 3 + 1) });
        UnityEngine.Time.frameCount++;
        long walks0 = TLDRevamp.Fixes.SaveKeyCache.Walks;
        differ = 0;
        for (int i = 0; i < 42; i++) AddNew(w, new tosaveitemscript());
        Check(differ == 0 && TLDRevamp.Fixes.SaveKeyCache.Walks - walks0 == 1, "a car's 42 keys in a big world: one walk (" + (TLDRevamp.Fixes.SaveKeyCache.Walks - walks0) + "), same keys");

        // off: always the game's walk
        TLDRevamp.Fixes.SaveKeyCache.Enabled = false;
        walks0 = TLDRevamp.Fixes.SaveKeyCache.Walks; long skipped0 = TLDRevamp.Fixes.SaveKeyCache.Skipped;
        for (int i = 0; i < 10; i++) AddNew(w, new tosaveitemscript());
        Check(differ == 0 && TLDRevamp.Fixes.SaveKeyCache.Skipped == skipped0, "switched off: the game's own walk every time");
        TLDRevamp.Fixes.SaveKeyCache.Enabled = true;

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}

public partial class save_item { public uint id; }
public partial class itemDataClass { public List<save_item> items = new List<save_item>(); }
public partial class savedata { public uint lastID; public itemDataClass itemData = new itemDataClass(); }
public partial class tosaveitemscript { public uint idInSave; }

// the game's savedatascript: GetNewKey copied as the game has it (2026-12-19)
public sealed class savedatascript
{
    public savedata data = new savedata();
    public Dictionary<uint, tosaveitemscript> items = new Dictionary<uint, tosaveitemscript>();
    public bool ignoringSave;
    public uint ignoreSaveLastID;

    public uint GetNewKey()
    {
        if (ignoringSave) return GetNewKeyIgnoreSave();
        if (data.lastID == 0) data.lastID = 1u;
        if (data.lastID < ignoreSaveLastID) data.lastID = ignoreSaveLastID + 1;
        foreach (KeyValuePair<uint, tosaveitemscript> item in items) if (data.lastID <= item.Key) data.lastID = item.Key;
        foreach (save_item item2 in data.itemData.items) if (data.lastID <= item2.id) data.lastID = item2.id;
        data.lastID++;
        return data.lastID;
    }

    public uint GetNewKeyIgnoreSave()
    {
        if (ignoreSaveLastID == 0) ignoreSaveLastID = 1u;
        foreach (KeyValuePair<uint, tosaveitemscript> item in items) if (ignoreSaveLastID <= item.Key) ignoreSaveLastID = item.Key;
        ignoreSaveLastID++;
        return ignoreSaveLastID;
    }

    public void AddNew(tosaveitemscript _tosave) { }
}

namespace UnityEngine { public static class Time { public static int frameCount = 1; } }

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch() { }
        public HarmonyPatch(Type t, string m) { }
        public HarmonyPatch(Type t, string m, params Type[] a) { }
    }
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPostfix : Attribute { }
    public static class AccessTools
    {
        public delegate ref F FieldRef<in T, F>(T instance);
        public static FieldInfo Field(Type t, string name) => t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        sealed class Box<F> { public F Value; }
        public static FieldRef<T, F> FieldRefAccess<T, F>(FieldInfo f)
        {
            var box = new Box<F>();
            return o => { box.Value = (F)f.GetValue(o); return ref box.Value; };
        }
    }
}
