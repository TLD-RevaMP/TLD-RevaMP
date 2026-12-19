using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A container with the physics lock (a basket, a glovebox, a rack: mountStuff) takes in what lies in it when it is
    /// placed: tosaveitemscript.IDForMulti → mountStuff.SetID → StartFreeze, three frames of QuickFreeze. After that it
    /// only looks once a second (mountStuff.Update), and stores only what it saw in two looks in a row. The game places
    /// a save's items in one pass, so a container and what is in it come in the same frame and every item is stored
    /// before anything is let go. RevaMP spreads the placing over frames (FarItemLookup.Spread, 3 ms a frame): what lies
    /// in a basket can come seconds after the basket, past its three frames. Such an item lay loose in the basket,
    /// frozen until the streamer let it go, then settled or was pushed out of whatever it touched (saved overlapping,
    /// as stored items are: they have no body) until the basket took it again 1-2 s later, somewhere else. Issue #53:
    /// "Loading save causes the items in the basket move out of place".
    ///
    /// Now an item placed by the spread queue gets what the game gives it in its own pass: the containers near it look
    /// again (their own QuickFreeze, the game's store) in the same frame. Before a world's load hold ends every container
    /// looks once more (LoadFreeze). A container that doesn't store now (physics-lock setting) is left alone: its
    /// QuickFreeze would empty it.
    ///
    /// A/B: Enabled false = before (the container's own three frames and its once-a-second look).
    [HarmonyPatch]
    public static class SpreadContainers
    {
        public static bool Enabled = true;
        public static float NearM = 1.5f;   // how far outside a container's box a placed item still makes it look
        public static long Looks, Stored, Placings;
        private static readonly List<mountStuff> _all = new List<mountStuff>();
        private static readonly List<tosaveitemscript> _placed = new List<tosaveitemscript>();

        /// Every container the game started (mountStuff.FStart: its box is set up from then on).
        [HarmonyPatch(typeof(mountStuff), nameof(mountStuff.FStart)), HarmonyPostfix]
        private static void Started(mountStuff __instance) { if (__instance != null && !_all.Contains(__instance)) _all.Add(__instance); }

        /// FarItemLookup placed this item from its queue.
        internal static void Placed(tosaveitemscript it)
        {
            if (Enabled && it != null) _placed.Add(it);
        }

        /// After a drain of the queue: the containers near what was placed look now.
        internal static void AfterPlacing()
        {
            if (_placed.Count == 0) return;
            if (!Enabled) { _placed.Clear(); return; }
            Placings += _placed.Count;
            bool synced = false;
            Prune();
            foreach (var m in _all)
            {
                if (!Usable(m)) continue;
                Box(m, out var centre, out var half, out var rot);
                var inv = Quaternion.Inverse(rot);
                bool near = false;
                foreach (var it in _placed)
                {
                    if (it == null || it.transform.root == m.transform.root) continue;
                    var d = inv * (it.transform.position - centre);
                    if (Mathf.Abs(d.x) <= half.x + NearM && Mathf.Abs(d.y) <= half.y + NearM && Mathf.Abs(d.z) <= half.z + NearM) { near = true; break; }
                }
                if (!near) continue;
                if (!synced) { Physics.SyncTransforms(); synced = true; }
                Look(m);
            }
            _placed.Clear();
        }

        /// Every container looks (the load hold's end).
        internal static int LookAll()
        {
            if (!Enabled) return 0;
            Prune();
            Physics.SyncTransforms();
            int n = 0;
            foreach (var m in _all) if (Usable(m)) { Look(m); n++; }
            return n;
        }

        /// The box the container stores from, as its scan (mountStuff.Scan) places it: its collider is switched off, so the
        /// collider's own bounds are empty.
        internal static void Box(mountStuff m, out Vector3 centre, out Vector3 half, out Quaternion rot)
        {
            var c = m.col; var cp = c.transform.parent;
            centre = cp.position + cp.TransformDirection(c.transform.localPosition + c.center);
            var ls = c.transform.localScale;
            half = new Vector3(c.size.x * ls.x, c.size.y * ls.y, c.size.z * ls.z) * 0.5f;
            rot = c.transform.rotation;
        }

        private static bool Usable(mountStuff m) => m != null && m.isActiveAndEnabled && m.col != null && m.col.transform.parent != null;

        private static void Look(mountStuff m)
        {
            try
            {
                if (!m.CanStore()) return;   // QuickFreeze would take everything out
                int before = m.stored.Count;
                m.QuickFreeze(_prescan: true);
                Looks++;
                if (m.stored.Count > before) Stored += m.stored.Count - before;
            }
            catch (System.Exception e) { Diagnostics.QuietErrors.Once("SpreadContainers.Look", e); }
        }

        private static void Prune()
        {
            for (int i = _all.Count - 1; i >= 0; i--) if (_all[i] == null) _all.RemoveAt(i);
        }

        public static string Stats => "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"containers\":" + _all.Count + ",\"placings\":" + Placings + ",\"looks\":" + Looks + ",\"stored\":" + Stored + "}";
    }
}
