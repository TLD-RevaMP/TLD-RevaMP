using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// What a player gets when a world loads: when they can first move, what was still missing then, and what lay
    /// differently afterwards than it was saved. Read with the bridge: `call TLDRevamp.Fixes.LoadTimeline.Read`.
    [HarmonyPatch(typeof(fpscontroller), "Update")]
    public static class LoadTimeline
    {
        private static mapSettingScript _map;
        private static float _t0, _free = -1, _worldDone = -1, _lastItem = -1, _look;
        private static int _leftAtFree, _itemsAtFree, _queueAtFree, _items;
        private static readonly StringBuilder Curve = new StringBuilder();
        private static int _curveAt, _frame0;
        private static readonly Dictionary<uint, Vector3d> First = new Dictionary<uint, Vector3d>();

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(fpscontroller __instance)
        {
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map != _map) { _map = map; _t0 = Time.realtimeSinceStartup; _free = _worldDone = _lastItem = -1; _items = 0; _look = 0; First.Clear(); Curve.Clear(); _curveAt = 0; _frame0 = Time.frameCount; }
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (map == null || pl == null || __instance != pl || savedatascript.s == null) return;
            float t = Time.realtimeSinceStartup - _t0;
            if (t > 180f) return;
            if (_free < 0 && map.firstRun && !LoadScreen.Showing && pl.loadedmove && pl.RB != null && (!pl.RB.isKinematic || pl.Bsitting))
            {
                _free = t; _leftAtFree = LoadScreen.WorldLeft(pl.transform.position); _itemsAtFree = savedatascript.s.items.Count; _queueAtFree = FarItemLookup.PendingCount;
            }
            if (t < _look) return;
            _look = t + 0.1f;
            if (_worldDone < 0 && t >= _curveAt)
            {
                _curveAt = (int)t + 1;
                var g = Net.JoinLoading.CountGeometry();
                Curve.Append($"{t:F1}s f{Time.frameCount - _frame0} ground {g.TerrainDone}/{g.TerrainNeeded} road {g.RoadsDone}/{g.RoadsNeeded} buildings {PendingBuildings.Left(pl.transform.position, LoadScreen.BuildingsM)} queue {FarItemLookup.PendingCount}{Poi(pl.transform.position)}; ");
            }
            if (_worldDone < 0 && map.firstRun && LoadScreen.WorldLeft(pl.transform.position) == 0) _worldDone = t;
            if (savedatascript.s.items.Count != _items) { _items = savedatascript.s.items.Count; _lastItem = t; }
            foreach (var kv in savedatascript.s.items)
                if (kv.Value != null && !First.ContainsKey(kv.Key)) First[kv.Key] = mainscript.GlobalFromUnityPos(kv.Value.transform.position);
        }

        /// Every placed save item: id, name, place, what holds it (before saving and after loading: the same list).
        public static string Places()
        {
            var ic = CultureInfo.InvariantCulture; var b = new StringBuilder();
            foreach (var kv in savedatascript.s.items)
            {
                var it = kv.Value; if (it == null) continue;
                var g = mainscript.GlobalFromUnityPos(it.transform.position);
                b.Append(kv.Key).Append(',').Append(it.name.Replace("(Clone)", "").Replace(",", " ")).Append(',').Append(g.x.ToString("F3", ic)).Append(',').Append(g.y.ToString("F3", ic)).Append(',').Append(g.z.ToString("F3", ic))
                    .Append(',').Append(it.transform.parent != null ? "in " + it.transform.root.name.Replace("(Clone)", "") : it.P != null && it.P.physlock != null ? "locked" : "loose").Append(';');
            }
            return b.ToString();
        }

        /// Every building generator's plan: chunks, buildings waiting for a place, known, standing.
        private static string Poi(Vector3 at)
        {
            var b = new StringBuilder();
            foreach (var g in _map.poiGens)
            {
                if (g == null || g.chunks == null) continue;
                int wait = 0, known = 0, there = 0;
                foreach (var ch in g.chunks.Values) { wait += ch.poiToPlace?.Count ?? 0; known += ch.pois.Count; foreach (var p in ch.pois.Values) if (p.pobj != null) there++; }
                b.Append($" [{g.name} {g.chunks.Count}: {wait} wait, {there}/{known}]");
            }
            return b.ToString();
        }

        /// Loose things that are now lower than where the save put them, and whether solid ground is over them.
        /// What the loading picture still waits for, piece by piece.
        public static string Pending()
        {
            var sb = new System.Text.StringBuilder(); var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            var pl = mainscript.s != null ? mainscript.s.player : null; if (map == null || pl == null) return "no world";
            var at = mainscript.GlobalFromUnityPos(pl.transform.position);
            foreach (var g in map.terrainGen)
                if (g != null && g.coordsNeeded != null) foreach (var k in g.coordsNeeded)
                    if (!g.terrains.TryGetValue(k, out var tile) || tile == null || tile.mf == null || tile.mf.sharedMesh == null || (g.hasCollider && (tile.mc == null || tile.mc.sharedMesh == null)))
                        sb.Append("tile of ").Append(g.terrainName).Append(' ').Append(k).Append(" known ").Append(tile != null).Append("; ");
            foreach (var g in map.roadGens) if (g != null) foreach (var k in g.chunksNeeded) if (!g.ChunkDone(k)) sb.Append("road ").Append(k).Append("; ");
            foreach (var g in map.poiGens)
            {
                if (g == null || !g.isActiveAndEnabled) continue;
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++)
                {
                    if (!g.chunks.TryGetValue(mainscript.GetChunkPos(at, x, y, g.chunkSize), out var ch) || ch == null) { if (x == 0 && y == 0) sb.Append("chunk of ").Append(g.name).Append("; "); continue; }
                    if (ch.poiToPlace != null) foreach (var t in ch.poiToPlace) if ((t.pos - at).magnitude < g.lodDistance + 200) sb.Append(g.name).Append(" to place at ").Append(t.pos).Append(" roads done ").Append(g.roadgen == null || g.roadgen.RoadsDoneAtPlace(t.pos)).Append("; ");
                    foreach (var o in ch.pois.Values) if ((o.pos - at).magnitude < g.lodDistance && (o.pobj == null || !o.pobj.gameObject.activeInHierarchy)) sb.Append(g.name).Append(" not shown ").Append(o.poiName).Append(" at ").Append(o.pos).Append(" object ").Append(o.pobj != null).Append(" lod ").Append(g.lodDistance).Append("; ");
                }
            }
            return sb.Append("item queue ").Append(ItemSpawnSpread.PendingCount).Append(", player ").Append(at).ToString();
        }
        public static string Read()
        {
            var ic = CultureInfo.InvariantCulture; int sunk = 0, under = 0, gone = 0; var rows = new List<string>(); var low = new List<string>();
            foreach (var kv in First)
            {
                if (!savedatascript.s.items.TryGetValue(kv.Key, out var it) || it == null) { gone++; continue; }
                var now = mainscript.GlobalFromUnityPos(it.transform.position);
                if (it.name.StartsWith("Nyul") || it.name.StartsWith("RandomBat") || it.name.StartsWith("tumbleweed")) continue;   // alive or rolling by itself
                double dy = now.y - kv.Value.y;
                bool below = UnderTerrain(it.transform.position, out float over);
                if (dy > -1.0 && !below) continue;
                if (dy <= -1.0) sunk++;
                if (below) under++;
                var into = dy <= -1.0 ? rows : low;
                if (into.Count < 14) into.Add(it.name.Replace("(Clone)", "") + " dy " + dy.ToString("F1", ic) + (below ? " UNDER " + over.ToString("F1", ic) + " m" : "") + (it.buried ? " buried" : "") + (it.RB != null && it.RB.isKinematic ? " frozen" : ""));
            }
            rows.AddRange(low.GetRange(0, System.Math.Min(low.Count, 5)));
            return new StringBuilder("{\"free\":").Append(_free.ToString("F1", ic)).Append(",\"worldDone\":").Append(_worldDone.ToString("F1", ic)).Append(",\"lastItem\":").Append(_lastItem.ToString("F1", ic))
                .Append(",\"leftAtFree\":").Append(_leftAtFree).Append(",\"itemsAtFree\":").Append(_itemsAtFree).Append(",\"queueAtFree\":").Append(_queueAtFree).Append(",\"items\":").Append(_items)
                .Append(",\"gone\":").Append(gone).Append(",\"sunk\":").Append(sunk).Append(",\"under\":").Append(under).Append(",\"rows\":").Append(Json.Str(string.Join("; ", rows)))
                .Append(",\"curve\":").Append(Json.Str(Curve.ToString())).Append(",\"freeze\":").Append(Json.Str(LoadFreeze.Last)).Append('}').ToString();
        }

        /// Terrain above the place: a ray from high up meets the ground tile before it gets there.
        private static bool UnderTerrain(Vector3 at, out float over)
        {
            over = 0;
            foreach (var h in Physics.RaycastAll(new Vector3(at.x, at.y + 600f, at.z), Vector3.down, 600f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider.GetComponentInParent<terrainscript>() == null && !h.collider.transform.root.name.Contains("errain")) continue;
                float d = h.point.y - at.y;
                if (d > 0.4f && d > over) over = d;
            }
            return over > 0;
        }
    }
}
