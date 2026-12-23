using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace TLDRevamp.Net
{
    /// Mods' own bytes on the game's objects (MpApi.SetObjectData, API 7): a car editor's added axles on a car, its tune on
    /// an engine. The game's save records have no room for them, so they live beside the item, everywhere it goes:
    ///  - this machine: per item (tosaveitemscript), per mod. The machine that simulates the item sets them.
    ///  - the world: `<save>.moddata`, keyed by the item's save id, written with every save by single player or the host,
    ///    rotated with the autosaves (Leases SideFiles), read when a save is read.
    ///  - the session: an item is member `m` of a shared group `net` (Entities.Ent.Items; a part taken off becomes the
    ///    root of a group of its own). The owner sends (net, m, mod, bytes) when the data changes or the item's place
    ///    changes (ObjectData = 116); the server keeps it per group member and sends it to a later player BEFORE the
    ///    group's Add; every machine keeps what it got per (net, m) and hands it to the mod when the game builds that
    ///    member, before the game numbers the item's part slots (tosaveitemscript.IDForMulti): a mod that adds slots
    ///    adds them there, so saved and shared parts find them on every machine.
    public static class ObjectData
    {
        public const int MaxModsPerItem = ObjectDataLimit.MaxModsPerItem;
        public static long Sent, Received, Refused, Built, BuiltStored, Applied, FilesRead, FilesWritten;
        public static float TickEveryS = 0.5f, ResendS = 30f;

        private sealed class Here
        {
            public tosaveitemscript Item;
            public readonly Dictionary<string, byte[]> Mods = new Dictionary<string, byte[]>();
            public uint SentNet; public int SentMember = -1; public bool Dirty = true; public float SentAt = -1000f;
        }

        /// What this machine knows per item.
        private static readonly Dictionary<tosaveitemscript, Here> _items = new Dictionary<tosaveitemscript, Here>();
        /// Received per group member, kept for when the member is built here (again: the far store, away and back).
        private static readonly Dictionary<(uint Net, int Member), Dictionary<string, byte[]>> _byAddress = new Dictionary<(uint, int), Dictionary<string, byte[]>>();
        /// The world's data by save id (single player and the host): read with the save, written with it.
        private static readonly Dictionary<uint, Dictionary<string, byte[]>> _saved = new Dictionary<uint, Dictionary<string, byte[]>>();
        private static bool _worldRead;
        private static float _tickAt;
        private static readonly NetWriter W = new NetWriter();
        private static readonly List<tosaveitemscript> _gone = new List<tosaveitemscript>();

        /// While a session copy is built (Entities.ClientAdd -> ItemSnapshot.SpawnGroup): its group and the record built.
        internal static uint SpawningNet;
        internal static int SpawningMember = -1;
        internal static uint SpawningItemId;

        private static bool OwnsWorld => Mp.Client == null;   // single player or the host

        // ------------------------------------------------------------------ the mods' calls

        private static tosaveitemscript ItemOf(GameObject go) => go != null ? go.GetComponentInParent<tosaveitemscript>() : null;

        internal static bool Set(string mod, GameObject go, byte[] data)
        {
            var it = ItemOf(go);
            if (it == null) return false;
            if (Entities.InSession && !EntityModApi.SimulatedHere(it.gameObject)) return false;
            var h = HereOf(it, true);
            if (data == null) { if (!h.Mods.Remove(mod)) return true; }
            else if (!ObjectDataLimit.Keep(h.Mods, mod, data)) return false;
            KeepSaved(it, h);
            Entities.ObjectDataChanged(it);
            if (Entities.InSession) Send(h, mod); else h.Dirty = true;
            return true;
        }

        internal static byte[] Get(string mod, GameObject go)
        {
            var it = ItemOf(go);
            return it != null && _items.TryGetValue(it, out var h) && h.Mods.TryGetValue(mod, out var d) ? d : null;
        }

        private static Here HereOf(tosaveitemscript it, bool make)
        {
            if (_items.TryGetValue(it, out var h)) return h;
            if (!make) return null;
            h = new Here { Item = it }; _items[it] = h;
            return h;
        }

        private static void KeepSaved(tosaveitemscript it, Here h)
        {
            if (!OwnsWorld || it.idInSave == 0) return;
            if (h.Mods.Count == 0) { _saved.Remove(it.idInSave); return; }
            _saved[it.idInSave] = new Dictionary<string, byte[]>(h.Mods);
        }

        /// The host: data of objects that are only stored here (found or changed by a guest far away) goes to the world too.
        /// Called with every save, and when a session ends while the groups are still known.
        internal static void KeepStoredSaved()
        {
            EnsureWorld();   // the file is read once: read later, it would put back what it had
            foreach (var kv in _byAddress)
            {
                if (kv.Value.Count == 0 || Entities.ObjectDataItem(kv.Key.Net, kv.Key.Member) != null) continue;
                uint id = StoredIdAt(kv.Key.Net, kv.Key.Member);
                if (id != 0) _saved[id] = new Dictionary<string, byte[]>(kv.Value);
            }
        }

        // ------------------------------------------------------------------ building: before the game numbers the slots

        /// The save id a group's member has in this machine's store (0: none, or the group isn't known here).
        private static uint StoredIdAt(uint net, int member) => Entities.ObjectDataStoredId(net, member);

        /// The data for an item the game is building here: a session copy's from its group member, else the world's.
        internal static void Building(tosaveitemscript it)
        {
            if (it == null) return;
            // set while the game was still making the item (a found part gets its save id only now): into the world's data with
            // that id, or it is gone when the item is streamed out before the next save
            if (_items.TryGetValue(it, out var known)) { KeepSaved(it, known); return; }
            Dictionary<string, byte[]> mods = null; (uint Net, int Member) at = default; bool stored = false;
            if (SpawningNet != 0 && SpawningMember >= 0 && it.idInSave == SpawningItemId) _byAddress.TryGetValue((SpawningNet, SpawningMember), out mods);
            else
            {
                // a shared object the game builds from this machine's own store (it arrived while we were far away, or was
                // streamed out and comes back): what its owner sent for that member is newer than the world's file
                stored = it.idInSave != 0 && ObjectDataLimit.FindStored(_byAddress, StoredIdAt, it.idInSave, out at, out mods);
                if (!stored && OwnsWorld)
                {
                    EnsureWorld();
                    if (it.idInSave != 0) _saved.TryGetValue(it.idInSave, out mods);
                }
            }
            if (mods == null || mods.Count == 0) return;
            var h = HereOf(it, true);
            foreach (var kv in mods) h.Mods[kv.Key] = kv.Value;
            h.Dirty = true;
            if (SpawningNet != 0) { h.SentNet = SpawningNet; h.SentMember = SpawningMember; h.Dirty = false; h.SentAt = Time.realtimeSinceStartup; }
            else if (stored) { h.SentNet = at.Net; h.SentMember = at.Member; h.Dirty = false; h.SentAt = Time.realtimeSinceStartup; BuiltStored++; }
            KeepSaved(it, h);
            Built++;
            foreach (var kv in mods) MpApi.DeliverObjectData(kv.Key, it.gameObject, kv.Value, true);
        }

        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.IDForMulti))]
        private static class BeforeSlotsNumbered
        {
            [HarmonyPrefix]
            private static void Prefix(tosaveitemscript __instance)
            {
                try { Building(__instance); }
                catch (Exception e) { Plugin.Log.LogWarning("object data: building " + (__instance != null ? __instance.name : "?") + ": " + e); }
            }
        }

        // ------------------------------------------------------------------ the session

        /// The owner: data whose item changed or moved to another group goes out (and a resend now and then, for one the
        /// server refused while a claim was still provisional).
        internal static void Tick()
        {
            if (!Entities.InSession || Time.realtimeSinceStartup < _tickAt) return;
            _tickAt = Time.realtimeSinceStartup + TickEveryS;
            _gone.Clear();
            foreach (var kv in _items)
            {
                if (kv.Key == null) { _gone.Add(kv.Key); continue; }
                var h = kv.Value;
                if (h.Mods.Count == 0 || !EntityModApi.SimulatedHere(h.Item.gameObject)) continue;
                if (!Entities.ObjectDataAddress(h.Item, out uint net, out int member)) continue;
                bool moved = net != h.SentNet || member != h.SentMember;
                if (!moved && !h.Dirty && Time.realtimeSinceStartup - h.SentAt < ResendS) continue;
                if (moved && h.SentNet != 0) foreach (var mod in h.Mods.Keys) SendOne(h.SentNet, h.SentMember, mod, null);   // its old place forgets it
                foreach (var m in h.Mods) SendOne(net, member, m.Key, m.Value);
                h.SentNet = net; h.SentMember = member; h.Dirty = false; h.SentAt = Time.realtimeSinceStartup;
            }
            foreach (var g in _gone) _items.Remove(g);
        }

        private static void Send(Here h, string mod)
        {
            if (!Entities.ObjectDataAddress(h.Item, out uint net, out int member)) { h.Dirty = true; return; }   // not shared yet: the tick sends it once it is
            if (net != h.SentNet || member != h.SentMember) { h.Dirty = true; return; }                        // new place: the tick sends all of it
            SendOne(net, member, mod, h.Mods.TryGetValue(mod, out var d) ? d : null);
            h.SentAt = Time.realtimeSinceStartup;
        }

        private static void SendOne(uint net, int member, string mod, byte[] data)
        {
            Write(W, net, member, mod, data);
            Entities.SendToServer(W, true);
            Sent++;
            // kept here too: the server passes it to the others only, and a guest has no world file to find it in when its
            // own object is streamed out and comes back
            if (!_byAddress.TryGetValue((net, member), out var mods)) { if (data == null) return; _byAddress[(net, member)] = mods = new Dictionary<string, byte[]>(); }
            ObjectDataLimit.Keep(mods, mod, data);
        }

        internal static void Write(NetWriter w, uint net, int member, string mod, byte[] data)
        {
            w.Reset(); w.U8(Entities.ModData); w.U32(net); w.VarU32((uint)member); w.Str(mod);
            int n = data != null ? data.Length : 0;
            w.VarU32((uint)n); if (n > 0) w.Bytes(data, 0, n);
        }

        /// u32 net, varint member, str mod, varint n, n bytes. null: unreadable or out of range.
        internal static bool Read(NetReader r, out uint net, out int member, out string mod, out byte[] data)
        {
            net = r.U32(); member = (int)r.VarU32(); mod = r.Str(); int n = (int)r.VarU32(); data = null;
            if (r.Bad || member < 0 || member > 4096 || !MpApi.ValidId(mod) || n < 0 || n > MpApi.MaxObjectDataBytes || n > r.Remaining) return false;
            if (n > 0) { data = new byte[n]; Buffer.BlockCopy(r.Buf, r.Pos, data, 0, n); r.Pos += n; }
            return !r.Bad;
        }

        /// Any machine: data from the owner (or replayed with a group): kept for the member, applied if it is here.
        internal static void Apply(NetReader r)
        {
            if (!Read(r, out uint net, out int member, out string mod, out byte[] data)) { Refused++; return; }
            if (!_byAddress.TryGetValue((net, member), out var mods)) _byAddress[(net, member)] = mods = new Dictionary<string, byte[]>();
            // the limit here too: a server that passes on more than it keeps (an older or modified one) must not make
            // this machine keep, and save, more mods on an item than the world file takes
            if (!ObjectDataLimit.Keep(mods, mod, data)) { Refused++; return; }
            Received++;
            var it = Entities.ObjectDataItem(net, member);
            if (it == null) return;   // built later: Building hands it over
            var h = HereOf(it, true);
            bool same = h.Mods.TryGetValue(mod, out var had) ? data != null && Same(had, data) : data == null;
            // no second limit here: the address's table (the server's view) already held it, and this item's own table
            // can still have a mod the server refused (set during a claim that fell through), which must not take the
            // place of the owner's data. Its overflow is bounded by that limit and Set's; the world file keeps 16.
            if (data == null) h.Mods.Remove(mod); else h.Mods[mod] = data;
            h.SentNet = net; h.SentMember = member; h.Dirty = false;
            KeepSaved(it, h);
            if (same) return;
            Applied++;
            MpApi.DeliverObjectData(mod, it.gameObject, data, false);
            Entities.ObjectDataChanged(it);
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// The host's own data on an item (for the server's SendObject before the owner's tick has sent it).
        internal static Dictionary<string, byte[]> LocalMods(tosaveitemscript it) =>
            it != null && _items.TryGetValue(it, out var h) && h.Mods.Count > 0 ? h.Mods : null;

        internal static void SessionEnded() { _byAddress.Clear(); foreach (var h in _items.Values) { h.SentNet = 0; h.SentMember = -1; h.Dirty = true; } }

        // ------------------------------------------------------------------ the world file

        [HarmonyPatch(typeof(DataFromMenuScript), nameof(DataFromMenuScript.ResetStuff))]
        private static class NewWorld
        {
            [HarmonyPostfix] private static void Postfix() { _items.Clear(); _saved.Clear(); _byAddress.Clear(); _worldRead = false; }
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        private static class WorldFromReadSave
        {
            [HarmonyPostfix] private static void Postfix() { _saved.Clear(); _worldRead = false; }
        }

        private static void EnsureWorld()
        {
            if (_worldRead) return;
            _worldRead = true;
            var save = EntityWorldLeases.WorldSaveFile;
            if (save == null) return;
            var f = ReadFile(save + ".moddata");
            if (f == null) return;
            foreach (var kv in f) _saved[kv.Key] = kv.Value;
            FilesRead++;
            Plugin.Log.LogInfo($"object data: {_saved.Count} item(s) with mod data loaded with {Path.GetFileName(save)}");
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save))]
        private static class WithSave
        {
            [HarmonyPostfix]
            private static void Postfix(savedata _data, string _text, bool __runOriginal)
            {
                if (!__runOriginal || !OwnsWorld) return;
                try
                {
                    EnsureWorld();
                    foreach (var kv in _items) if (kv.Key != null) KeepSaved(kv.Key, kv.Value);
                    KeepStoredSaved();
                    // only items the save still has: a destroyed one's id may be given to a new item later
                    if (_data != null && _data.itemData != null && _data.itemData.items != null && _data.itemData.items.Count > 0)
                    {
                        var ids = new HashSet<uint>(); foreach (var it in _data.itemData.items) if (it != null) ids.Add(it.id);
                        var drop = new List<uint>(); foreach (var id in _saved.Keys) if (!ids.Contains(id)) drop.Add(id);
                        foreach (var id in drop) _saved.Remove(id);
                    }
                    var path = pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(_text)) + ".moddata";
                    if (_saved.Count > 0) WriteFile(path);
                    else if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception e) { Plugin.Log.LogWarning("object data: not saved: " + e.Message); }
            }
        }

        private static Dictionary<uint, Dictionary<string, byte[]>> ReadFile(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var outp = ObjectDataLimit.ReadFile(File.ReadAllBytes(path), out int dropped);
                if (dropped > 0) Plugin.Log.LogWarning($"object data: {Path.GetFileName(path)}: {dropped} mod(s) over the limit of {MaxModsPerItem} per item left out");
                return outp;
            }
            catch (Exception e) { Plugin.Log.LogWarning("object data: " + Path.GetFileName(path) + " not readable: " + e.Message); return null; }
        }

        private static void WriteFile(string path)
        {
            var w = new NetWriter();
            ObjectDataLimit.WriteFile(w, _saved);
            using (var fs = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write)) fs.Write(w.Buf, 0, w.Len);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
            FilesWritten++;
        }

        public static string Stats() => "{\"items\":" + _items.Count + ",\"saved\":" + _saved.Count + ",\"addresses\":" + _byAddress.Count +
                                        ",\"sent\":" + Sent + ",\"received\":" + Received + ",\"refused\":" + Refused + ",\"built\":" + Built + ",\"builtStored\":" + BuiltStored +
                                        ",\"applied\":" + Applied + ",\"read\":" + FilesRead + ",\"written\":" + FilesWritten + "}";
    }

    public static partial class Entities
    {
        public const byte ModData = 116;   // both: u32 net, varint member, str mod, varint n, bytes (ObjectData)

        private sealed partial class SEnt { public Dictionary<int, Dictionary<string, byte[]>> ModData; }

        /// The shared group and member index an item is in here, if it is in one.
        internal static bool ObjectDataAddress(tosaveitemscript it, out uint net, out int member)
        {
            foreach (var e in ByNet.Values)
            {
                if (e.Items == null) continue;
                int i = e.Items.IndexOf(it);
                if (i >= 0) { net = e.NetId; member = i; return true; }
            }
            net = 0; member = -1; return false;
        }

        internal static uint ObjectDataStoredId(uint net, int member) =>
            ByNet.TryGetValue(net, out var e) && e.ItemIds != null && member >= 0 && member < e.ItemIds.Count ? e.ItemIds[member] : 0;

        internal static tosaveitemscript ObjectDataItem(uint net, int member) =>
            ByNet.TryGetValue(net, out var e) && e.Items != null && member >= 0 && member < e.Items.Count ? e.Items[member] : null;

        /// A mod changed an item's data (it may have added wheels): the car's wheel list is read again.
        internal static void ObjectDataChanged(tosaveitemscript it)
        {
            var root = it != null ? it.transform.root : null;
            if (root == null) return;
            foreach (var e in ByNet.Values)
            {
                if (e.Root == null || e.Root.transform.root != root) continue;
                if (e.Proxy) RefreshProxyMaps(e);   // a copy draws its wheels by index: the new ones too
                else e.Wheels = null;               // the owner sends them by index: read again
            }
        }

        /// Server: only the group's owner sets its members' data; kept per member for later players, then passed on.
        internal static bool ServerKeepObjectData(int from, NetReader r)
        {
            int at = r.Pos;
            if (!ObjectData.Read(r, out uint net, out int member, out string mod, out byte[] data) || !Server.TryGetValue(net, out var se) || se.OwnerId != from)
            {
                ObjectData.Refused++;
                SessionLog.Event("objdata-refused", net, from: from);
                return false;
            }
            if (se.ModData == null) se.ModData = new Dictionary<int, Dictionary<string, byte[]>>();
            if (!se.ModData.TryGetValue(member, out var mods)) se.ModData[member] = mods = new Dictionary<string, byte[]>();
            // refused data is not passed on either: the players here would have it and a later player would not
            bool kept = ObjectDataLimit.Keep(mods, mod, data);
            if (mods.Count == 0) se.ModData.Remove(member);
            if (!kept)
            {
                ObjectData.Refused++;
                SessionLog.Event("objdata-refused", net, from: from);
                return false;
            }
            r.Pos = at;
            return true;
        }

        /// Server: a group's members' data, to one player, before the group itself (SendObject).
        /// What the owner sent wins; a member the owner hasn't sent yet goes with the host's own data on it, when the host
        /// has the group here (its saved cars are shared when hosting starts, a joiner may get one before the next tick).
        private static void SendObjectDataTo(int playerId, SEnt se)
        {
            if (se.ModData != null)
                foreach (var m in se.ModData)
                    foreach (var kv in m.Value)
                    {
                        ObjectData.Write(W, se.NetId, m.Key, kv.Key, kv.Value);
                        ServerSendTo(playerId, W, true);
                    }
            if (!ByNet.TryGetValue(se.NetId, out var e) || e.Items == null) return;
            for (int i = 0; i < e.Items.Count; i++)
            {
                if (se.ModData != null && se.ModData.ContainsKey(i)) continue;
                var mods = ObjectData.LocalMods(e.Items[i]);
                if (mods == null) continue;
                foreach (var kv in mods) { ObjectData.Write(W, se.NetId, i, kv.Key, kv.Value); ServerSendTo(playerId, W, true); }
            }
        }

        /// Server: a member a mod keeps data on may have part slots its prefab doesn't (a car editor's added axles).
        private static bool HasObjectData(SEnt se, int member) => se.ModData != null && se.ModData.ContainsKey(member);
    }
}
