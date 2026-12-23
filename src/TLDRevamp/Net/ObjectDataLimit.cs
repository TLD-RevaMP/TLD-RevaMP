using System;
using System.Collections.Generic;
using TLDRevamp.Multiplayer;

namespace TLDRevamp.Net
{
    /// The rules every keeper of mods' object data shares (ObjectData): at most MaxModsPerItem mods on one item, and the
    /// world file's format. No Unity or game types here, so the offline tests run them (ObjectDataLimitTest).
    ///
    /// The limit holds in every place that keeps data, not only where a mod sets it: the server, every machine that gets
    /// data, and the world file. A server that refused a mod's data but still passed it on gave the players in the game
    /// data a later player never got, and a host that kept a 17th mod wrote a world file that whole failed to load.
    public static class ObjectDataLimit
    {
        public const int MaxModsPerItem = 16;

        /// Keeps one mod's data in one item's table (null clears it). False when the item already has data from
        /// MaxModsPerItem other mods: nothing changed, and nothing should be passed on.
        public static bool Keep(Dictionary<string, byte[]> mods, string mod, byte[] data)
        {
            if (data == null) { mods.Remove(mod); return true; }
            if (!mods.ContainsKey(mod) && mods.Count >= MaxModsPerItem) return false;
            mods[mod] = data;
            return true;
        }

        /// The data for the item stored here under save id `id`: the group member whose stored id (`idAt`: net, member -> save
        /// id, 0 none) that is. A part that left its group can still be listed at its old place, whose data was cleared:
        /// a place with data wins. False when no member with data has the id. The table only holds members a mod keeps
        /// data on, so this is a short walk, and it runs only while the game builds an item.
        public static bool FindStored(Dictionary<(uint Net, int Member), Dictionary<string, byte[]>> byAddress, Func<uint, int, uint> idAt, uint id,
            out (uint Net, int Member) at, out Dictionary<string, byte[]> mods)
        {
            at = default; mods = null;
            if (id == 0) return false;
            foreach (var kv in byAddress)
                if (kv.Value.Count > 0 && idAt(kv.Key.Net, kv.Key.Member) == id) { at = kv.Key; mods = kv.Value; return true; }
            return false;
        }

        public const uint FileMagic = 0x3144444D;   // "MDD1"

        /// `<save>.moddata`: magic, varint items, per item: u32 save id, varint mods, per mod: str id, varint n, n bytes.
        public static void WriteFile(NetWriter w, Dictionary<uint, Dictionary<string, byte[]>> saved)
        {
            w.Reset(); w.U32(FileMagic); w.VarU32((uint)saved.Count);
            foreach (var kv in saved)
            {
                w.U32(kv.Key); w.VarU32((uint)kv.Value.Count);
                foreach (var m in kv.Value) { w.Str(m.Key); w.VarU32((uint)m.Value.Length); w.Bytes(m.Value, 0, m.Value.Length); }
            }
        }

        /// The world file's items. An item with more than MaxModsPerItem mods keeps the first ones and the rest are counted
        /// in `dropped`: one item over the limit never costs the other items their data. Throws on a file that isn't one
        /// or is cut short.
        public static Dictionary<uint, Dictionary<string, byte[]>> ReadFile(byte[] bytes, out int dropped)
        {
            dropped = 0;
            var r = new NetReader(); r.Load(bytes.Length); Buffer.BlockCopy(bytes, 0, r.Buf, 0, bytes.Length);
            if (r.U32() != FileMagic) throw new Exception("not a mod data file");
            var outp = new Dictionary<uint, Dictionary<string, byte[]>>();
            int items = (int)r.VarU32();
            if (items < 0 || items > r.Remaining) r.Bad = true;
            for (int i = 0; i < items && !r.Bad; i++)
            {
                uint id = r.U32(); int mods = (int)r.VarU32();
                if (mods < 0 || mods > r.Remaining) { r.Bad = true; break; }   // each mod takes at least two bytes
                var d = new Dictionary<string, byte[]>();
                for (int k = 0; k < mods && !r.Bad; k++)
                {
                    string mod = r.Str(); int n = (int)r.VarU32();
                    if (!MpApi.ValidId(mod) || n < 0 || n > MpApi.MaxObjectDataBytes || n > r.Remaining) { r.Bad = true; break; }
                    var b = new byte[n]; Buffer.BlockCopy(r.Buf, r.Pos, b, 0, n); r.Pos += n;
                    if (!Keep(d, mod, b)) dropped++;
                }
                if (d.Count > 0) outp[id] = d;
            }
            if (r.Bad) throw new Exception("cut short");
            return outp;
        }
    }
}
