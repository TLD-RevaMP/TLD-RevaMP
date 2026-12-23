using System;
using System.Collections.Generic;
using TLDRevamp.Net;

/// Mods' object data: the 16-mods-per-item limit every keeper shares, and the world file (Net/ObjectDataLimit.cs).
/// The server used to refuse a 17th mod's data but pass it on anyway, so a host could keep 17 and write a world file
/// that then failed to load whole: every item's data lost.
static class ObjectDataLimitTest
{
    static int checks, failures;
    static void Check(string name, bool ok)
    {
        checks++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) failures++;
    }

    static byte[] B(params byte[] b) => b;

    static int Main()
    {
        int max = ObjectDataLimit.MaxModsPerItem;
        Check("the limit is 16 mods per item", max == 16);

        // ---- keeping
        var mods = new Dictionary<string, byte[]>();
        bool all = true;
        for (int i = 0; i < max; i++) all &= ObjectDataLimit.Keep(mods, "mod" + i, B((byte)i));
        Check("16 mods are kept", all && mods.Count == max);
        Check("a 17th mod is refused and changes nothing", !ObjectDataLimit.Keep(mods, "mod16", B(1)) && mods.Count == max && !mods.ContainsKey("mod16"));
        Check("a mod already on the item still updates at the limit", ObjectDataLimit.Keep(mods, "mod3", B(42)) && mods["mod3"][0] == 42 && mods.Count == max);
        Check("clearing at the limit works", ObjectDataLimit.Keep(mods, "mod0", null) && !mods.ContainsKey("mod0") && mods.Count == max - 1);
        Check("after a clear a new mod fits again", ObjectDataLimit.Keep(mods, "mod16", B(7)) && mods.Count == max);
        Check("clearing a mod that has nothing is fine", ObjectDataLimit.Keep(new Dictionary<string, byte[]>(), "none", null));
        Check("empty data is data, not a clear", ObjectDataLimit.Keep(mods, "mod5", new byte[0]) && mods["mod5"].Length == 0);

        // ---- an object built from this machine's store (it arrived while the player was far away)
        var table = new Dictionary<(uint Net, int Member), Dictionary<string, byte[]>>
        {
            [(5, 2)] = new Dictionary<string, byte[]>(),                                  // a radiator's old place in a car: cleared
            [(9, 0)] = new Dictionary<string, byte[]> { ["tuner"] = B(2) },               // it is a group of its own now
            [(7, 1)] = new Dictionary<string, byte[]> { ["tuner"] = B(1) },
        };
        Func<uint, int, uint> idAt = (net, m) => (net == 5 && m == 2) || (net == 9 && m == 0) ? 900u : net == 7 && m == 1 ? 700u : 0u;
        Check("a stored member's data is found by its save id", ObjectDataLimit.FindStored(table, idAt, 700, out var at, out var found) && at.Net == 7 && at.Member == 1 && found["tuner"][0] == 1);
        Check("a part that left its group gets the data of its new place", ObjectDataLimit.FindStored(table, idAt, 900, out at, out found) && at.Net == 9 && found["tuner"][0] == 2);
        Check("an item no member has gets nothing", !ObjectDataLimit.FindStored(table, idAt, 123, out _, out found) && found == null);
        Check("id 0 (a place that is gone) matches nothing", !ObjectDataLimit.FindStored(table, (n, m) => 0u, 0, out _, out _));

        // ---- the world file
        var w = new NetWriter();
        var saved = new Dictionary<uint, Dictionary<string, byte[]>>
        {
            [101] = new Dictionary<string, byte[]> { ["careditor"] = B(1, 2, 3), ["tuner"] = B(4) },
            [202] = new Dictionary<string, byte[]>(mods),
        };
        ObjectDataLimit.WriteFile(w, saved);
        var back = ObjectDataLimit.ReadFile(Bytes(w), out int dropped);
        Check("a world file reads back what was written", dropped == 0 && back.Count == 2 && back[101]["careditor"][2] == 3 && back[101]["tuner"][0] == 4
              && back[202].Count == max && back[202]["mod3"][0] == 42 && back[202]["mod5"].Length == 0);

        // a file from a host that kept too many (before this fix): 20 mods on one item, two other items
        var over = new Dictionary<string, byte[]>();
        for (int i = 0; i < 20; i++) over["extra" + i] = B((byte)i);
        var bad = new Dictionary<uint, Dictionary<string, byte[]>>
        {
            [1] = new Dictionary<string, byte[]> { ["careditor"] = B(9) },
            [2] = over,
            [3] = new Dictionary<string, byte[]> { ["careditor"] = B(8) },
        };
        ObjectDataLimit.WriteFile(w, bad);
        Dictionary<uint, Dictionary<string, byte[]>> kept = null;
        try { kept = ObjectDataLimit.ReadFile(Bytes(w), out dropped); } catch (Exception) { }
        Check("an item over the limit no longer fails the whole file", kept != null);
        Check("the items around it keep their data", kept != null && kept[1]["careditor"][0] == 9 && kept[3]["careditor"][0] == 8);
        Check("the item over the limit keeps 16 and 4 are counted as left out",
              kept != null && kept[2].Count == max && dropped == 4 && kept[2].ContainsKey("extra0") && !kept[2].ContainsKey("extra19"));

        // broken files still fail (the caller logs it and loads none)
        ObjectDataLimit.WriteFile(w, saved);
        var cut = Bytes(w); Array.Resize(ref cut, cut.Length - 2);
        Check("a file cut short is refused", Throws(() => ObjectDataLimit.ReadFile(cut, out _)));
        Check("a file that isn't one is refused", Throws(() => ObjectDataLimit.ReadFile(B(1, 2, 3, 4, 0), out _)));
        var huge = new NetWriter(); huge.U32(ObjectDataLimit.FileMagic); huge.VarU32(1); huge.U32(5); huge.VarU32(2000000000);
        Check("an absurd mod count is refused without reading on", Throws(() => ObjectDataLimit.ReadFile(Bytes(huge), out _)));
        var many = new NetWriter(); many.U32(ObjectDataLimit.FileMagic); many.VarU32(2000000000);
        Check("an absurd item count is refused without reading on", Throws(() => ObjectDataLimit.ReadFile(Bytes(many), out _)));
        var badId = new NetWriter(); badId.U32(ObjectDataLimit.FileMagic); badId.VarU32(1); badId.U32(5); badId.VarU32(1); badId.Str("bad id!"); badId.VarU32(1); badId.U8(1);
        Check("a mod id that isn't valid is refused", Throws(() => ObjectDataLimit.ReadFile(Bytes(badId), out _)));

        Console.WriteLine($"{checks - failures}/{checks} checks passed");
        return failures == 0 ? 0 : 1;
    }

    static byte[] Bytes(NetWriter w) { var b = new byte[w.Len]; Buffer.BlockCopy(w.Buf, 0, b, 0, w.Len); return b; }

    static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }
}

namespace TLDRevamp.Multiplayer
{
    /// What ObjectDataLimit uses of MpApi (the real one needs Unity): its id rule and the data size cap.
    static class MpApi
    {
        public const int MaxObjectDataBytes = 4096;
        internal static bool ValidId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 64) return false;
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_' || c == '.')) return false;
            return true;
        }
    }
}
