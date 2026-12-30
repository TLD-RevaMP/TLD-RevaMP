using System.Collections.Generic;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// Something this machine simulates that fell through the world comes back up. Parts thrown off a car in a crash pass
    /// through the terrain's thin collider in one physics step at 60 m/s (DevTest 11-10: a rim came off at 223 km/h and lay
    /// 266 m under the ground 7 s later), and an engine sank through the ground on a player's machine (cause not found:
    /// itemchaos aud-regrab doesn't reproduce it); the black box only recorded them, and the things were gone for good.
    ///
    /// Once a second, an object loose in the world (a save item with its own body, not frozen, not in a hand) that is
    /// falling, more than UnderM under the ground's surface where it is, with nothing under it to land on, is put back on
    /// that surface with no speed. Copies of other players' objects are frozen here: their owner rescues them.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.FallRescue.Enabled (A/B: false = they keep falling, as before)
    public static class FallRescue
    {
        internal static int ObservedGroundMask => _groundMask;
        public static bool Enabled = true;
        public static float UnderM = 5f, FallingMs = 5f, EveryS = 1f, AboveM = 0.5f;
        public static long Rescued, Checked;
        public static string Last = "";
        private static float _next;
        private static int _groundMask = -1;
        private static readonly List<Collider> _cols = new List<Collider>();

        internal static void Tick()
        {
            if (!Enabled || savedatascript.s == null || savedatascript.s.items == null || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + EveryS;
            if (_groundMask < 0) _groundMask = LayerMask.GetMask(Net.EntityGround.GroundLayers.Split(','));
            if (_groundMask == 0) return;
            foreach (var it in savedatascript.s.items.Values)
            {
                // cheap tests first: a big world has thousands of items placed
                if (it == null || it.RB == null || it.RB.isKinematic || it.transform.parent != null || it.RB.velocity.y > -FallingMs) continue;
                if (it.P != null && (it.P.pickedUp || it.P.inRightHand || it.P.physlock != null)) continue;   // a locked one follows its container
                Checked++;
                var p = it.transform.position;
                if (!Physics.Raycast(new Vector3(p.x, p.y + 1000f, p.z), Vector3.down, out var top, 2000f, _groundMask, QueryTriggerInteraction.Ignore)) continue;
                if (p.y > top.point.y - UnderM || Below(it, p)) continue;
                Rescue(it, p, top.point.y);
            }
        }

        /// What an earlier session lost: a thing that fell through the ground was frozen by the game when it was far enough
        /// away and saved down there (real saves have some, 200-234 m under the desert), and every load kept it
        /// there. Once per load, when the ground around is made and before anything is let go (LoadFreeze): what the save has
        /// more than DeepM under the surface with no floor, cave or cellar under it comes back up. The game places a saved
        /// thing only within itemSpawnDist of the player, the depth counted too, so what lies deeper than that never came
        /// back at all, not even for a player standing right above it: PlaceDeep places those first.
        public static float DeepM = 20f;
        public static long SavedRescued;
        internal static void RescueSaved()
        {
            if (!Enabled || savedatascript.s == null || savedatascript.s.items == null) return;
            if (_groundMask < 0) _groundMask = LayerMask.GetMask(Net.EntityGround.GroundLayers.Split(','));
            if (_groundMask == 0) return;
            PlaceDeep();
            foreach (var it in savedatascript.s.items.Values)
            {
                if (it == null || it.RB == null || it.buried || it.transform.parent != null) continue;
                if (it.P != null && (it.P.pickedUp || it.P.inRightHand || it.P.physlock != null)) continue;
                var p = it.transform.position;
                if (!Physics.Raycast(new Vector3(p.x, p.y + 1000f, p.z), Vector3.down, out var top, 2000f, _groundMask, QueryTriggerInteraction.Ignore)) continue;
                if (p.y > top.point.y - DeepM) continue;
                bool floor = false;
                foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 300f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (h.collider != null && h.collider.attachedRigidbody == null && h.collider.transform.root != it.transform.root) { floor = true; break; }
                if (floor) continue;
                Rescue(it, p, top.point.y); SavedRescued++;
            }
        }

        public static long DeepPlaced;
        private static void PlaceDeep()
        {
            var spawner = itemPlaceRemoveScript.s; var player = mainscript.s != null ? mainscript.s.player : null;
            var saved = savedatascript.s.data != null ? savedatascript.s.data.itemData : null;
            if (spawner == null || player == null || saved == null || saved.items == null || Net.Mp.Client != null) return;
            var me = mainscript.GlobalFromUnityPos(player.transform.position); double r = spawner.itemSpawnDist;
            List<uint> deep = null;
            foreach (var si in saved.items)
            {
                var g = si.transform.pos; double dx = g.x - me.x, dy = g.y - me.y, dz = g.z - me.z;
                if (si.buried || dy > -DeepM || dx * dx + dz * dz >= r * r || dx * dx + dy * dy + dz * dz < r * r || savedatascript.s.items.ContainsKey(si.id)) continue;
                var p = mainscript.UnityPosFromGlobal(g);
                if (Physics.Raycast(new Vector3(p.x, player.transform.position.y + 1000f, p.z), Vector3.down, out var top, 2000f, _groundMask, QueryTriggerInteraction.Ignore) && p.y < top.point.y - DeepM)
                    (deep = deep ?? new List<uint>()).Add(si.id);
            }
            if (deep == null) return;
            foreach (uint id in deep) if (spawner.GetOne(id, out _)) DeepPlaced++;
            Physics.SyncTransforms();
        }

        /// Anything under it (not itself) within 300 m to land on: a cave, a cellar, a building's floor. Not something falling
        /// too: two rubber dolls a generated house put over a gap in its well fell side by side, each found the other "under"
        /// it, and neither came back up; they fell until the game froze them 200 m away (-192 m, 2026-11-29).
        /// A/B: FallingNotBelow false = anything counts (before 2026-11-29).
        public static bool FallingNotBelow = true;
        public static long FallingSkipped;
        private static bool Below(tosaveitemscript it, Vector3 p)
        {
            var root = it.transform.root;
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 300f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider.transform.root == root) continue;
                var rb = h.collider.attachedRigidbody;
                if (FallingNotBelow && rb != null && !rb.isKinematic && rb.velocity.y < -FallingMs) { FallingSkipped++; continue; }
                return true;
            }
            return false;
        }

        private static void Rescue(tosaveitemscript it, Vector3 p, float ground)
        {
            // its lowest point AboveM over the surface
            _cols.Clear(); it.transform.GetComponentsInChildren(false, _cols);
            float bottom = p.y;
            foreach (var c in _cols) if (c != null && c.enabled && !c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
            var to = new Vector3(p.x, ground + AboveM + (p.y - bottom), p.z);
            float depth = ground - p.y, speed = it.RB.velocity.magnitude;
            it.RB.velocity = Vector3.zero; it.RB.angularVelocity = Vector3.zero;
            it.RB.position = to; it.transform.position = to;
            Rescued++;
            Last = $"{it.name.Replace("(Clone)", "")} {depth:F0} m under the ground at {speed:F0} m/s";
            Plugin.Log.LogWarning($"fell through the world: {Last}, put back on the surface at {mainscript.GlobalFromUnityPos(to)}");
            if (Net.Entities.InSession) { var e = Net.Entities.PlacedOf(it); SessionLog.Event("fall-rescued", e != null ? e.NetId : 0, result: Last); }
        }
    }
}
