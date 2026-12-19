using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A new save key without walking the whole world each time.
    ///
    /// savedatascript.GetNewKey gives every new item its save key: it walks every live item and every saved far item to
    /// find the highest key, then takes the next one. A car and each of its parts take one key each when the car spawns
    /// (tosaveitemscript.FStart), and so does every item a joiner receives. Measured 2026-12-19 on the test bench, in a
    /// player's 12-18 world (193 live items, 23,788 saved far items): 0.5 ms a key, so a whole car's start took 44 ms, 26
    /// of it in 42 new keys. In a new world a key costs 0.006 ms: the cost grows with the world.
    ///
    /// The walk can only raise the highest key when a key above it got into one of the two collections. So after a walk,
    /// as long as neither collection has changed (their own change counters) and nobody else wrote lastID, the walk would
    /// find nothing new and is skipped; the rest of GetNewKey is done as the game does it. The one change the game makes
    /// right after a new key, adding that key to the live items (savedatascript.AddNew), keeps that true and is followed.
    /// Any other change, and every new frame, walks again: at most one walk a frame where the game made one per key.
    /// The keys given out are the same ones the game gives out.
    ///
    /// Runtime switches (bridge `set`): TLDRevamp.Fixes.SaveKeyCache.Enabled. Stats: `get TLDRevamp.Fixes.SaveKeyCache.Stats`.
    [HarmonyPatch]
    public static class SaveKeyCache
    {
        public static bool Enabled = true;
        public static long Walks, Skipped;

        private static savedata _data;
        private static Dictionary<uint, tosaveitemscript> _items;
        private static List<save_item> _far;
        private static int _itemsVersion, _farVersion, _frame = -1;
        private static uint _last;
        private static bool _valid;

        // The collections' change counters (Mono and .NET name them differently); without them the fix stays off.
        private static readonly AccessTools.FieldRef<Dictionary<uint, tosaveitemscript>, int> ItemsVersion = VersionOf<Dictionary<uint, tosaveitemscript>>();
        private static readonly AccessTools.FieldRef<List<save_item>, int> FarVersion = VersionOf<List<save_item>>();

        private static AccessTools.FieldRef<T, int> VersionOf<T>()
        {
            foreach (var name in new[] { "_version", "version" })
            {
                var f = AccessTools.Field(typeof(T), name);
                if (f != null && f.FieldType == typeof(int)) return AccessTools.FieldRefAccess<T, int>(f);
            }
            return null;
        }

        public static bool Available => ItemsVersion != null && FarVersion != null;

        private static bool Unchanged(savedatascript s)
        {
            var data = s.data;
            var far = data != null && data.itemData != null ? data.itemData.items : null;
            return _valid && _frame == Time.frameCount && far != null && s.items != null
                && ReferenceEquals(data, _data) && ReferenceEquals(s.items, _items) && ReferenceEquals(far, _far)
                && ItemsVersion(s.items) == _itemsVersion && FarVersion(far) == _farVersion && data.lastID == _last;
        }

        private static void Remember(savedatascript s)
        {
            var data = s.data;
            var far = data != null && data.itemData != null ? data.itemData.items : null;
            _valid = Available && far != null && s.items != null;
            if (!_valid) return;
            _data = data; _items = s.items; _far = far;
            _itemsVersion = ItemsVersion(s.items); _farVersion = FarVersion(far);
            _last = data.lastID; _frame = Time.frameCount;
        }

        [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.GetNewKey))]
        [HarmonyPrefix]
        private static bool GetNewKeyPrefix(savedatascript __instance, ref uint __result, out bool __state)
        {
            __state = false;
            if (!Enabled || !Available || __instance.ignoringSave) return true;   // the "ignore save" keys: the game's own way
            if (!Unchanged(__instance)) { Walks++; __state = true; return true; }
            // the game's GetNewKey with the two walks left out (they would change nothing: every key is <= lastID)
            var data = __instance.data;
            if (data.lastID == 0) data.lastID = 1u;
            if (data.lastID < __instance.ignoreSaveLastID) data.lastID = __instance.ignoreSaveLastID + 1;
            data.lastID++;
            __result = data.lastID;
            _last = data.lastID;
            Skipped++;
            return false;
        }

        [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.GetNewKey))]
        [HarmonyPostfix]
        private static void GetNewKeyPostfix(savedatascript __instance, bool __state)
        {
            if (__state) Remember(__instance);   // a walk just ran: every key is now <= lastID
        }

        /// AddNew(item): a new key, then that key added to the live items: one change, by the key just given out.
        [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.AddNew), typeof(tosaveitemscript))]
        [HarmonyPostfix]
        private static void AddNewPostfix(savedatascript __instance)
        {
            if (!_valid || !Available || __instance.items == null || !ReferenceEquals(__instance.items, _items)) return;
            if (ItemsVersion(__instance.items) == _itemsVersion + 1 && __instance.items.ContainsKey(_last))
                _itemsVersion = ItemsVersion(__instance.items);
            else _valid = false;
        }

        public static string Stats =>
            "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"available\":" + (Available ? "true" : "false") +
            ",\"walks\":" + Walks + ",\"skipped\":" + Skipped + "}";
    }
}
