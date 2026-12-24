using System;
using System.Collections.Generic;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace TLDRevamp.WorldGen
{
    /// Puts an add-on mod's landscape (TerrainApi.Current, a TerrainSource) into the game's terrain, the way the old 2023
    /// terrain is put in (Old2023/OldTerrain): terrainGenSettings.Height / Biome / GetBiomeInt of the loaded map, and
    /// RevaMP's worker-thread copies of them (Fixes.AsyncTerrain, ParallelRoadGen), ask the source.
    ///
    /// Two heights: the game's Height(position) with no road or building list is what the road generator and building
    /// placement read (the source's Road layer); Height(position, roads, buildings) is the ground the terrain tiles and
    /// the scenery stand on (the source's Ground, blended to buildings and roads the way the game blends its own, the
    /// road blend scaled by the source's RoadBlend).
    public static class AddonTerrain
    {
        private static volatile TerrainSource _source;
        private static volatile terrainGenSettings[] _owners = new terrainGenSettings[0];
        public static long Grounds, Roads, Colors;

        public static TerrainSource Source => _source;
        public static bool Active => _source != null;

        /// The add-on landscape's answer (TerrainSource.LinkReady) for the road from dot a to dot b: true when no add-on
        /// landscape runs, it gives no answer, or the answer throws.
        internal static bool LinkReady(Vector3d a, Vector3d b)
        {
            var src = _source;
            if (src == null || src.LinkReady == null) return true;
            try { return src.LinkReady(a.x, a.z, b.x, b.z); }
            catch (Exception e) { Plugin.Log.LogWarning("terrain: LinkReady threw: " + e.Message); return true; }
        }

        /// The add-on landscape lays (some of) its roads itself.
        internal static bool HasCourses => _source != null && _source.LinkCourse != null;

        /// Its course for the road from dot a to dot b (TerrainSource.LinkCourse), null: the game's own. Worker threads.
        internal static double[] LinkCourse(double ax, double az, double bx, double bz)
        {
            var src = _source;
            if (src == null || src.LinkCourse == null) return null;
            var p = src.LinkCourse(ax, az, bx, bz);
            return p != null && p.Length >= 4 && p.Length % 2 == 0 ? p : null;
        }

        /// From the map's FStart prefix (main thread, before any generator starts): the source for this world, or null.
        public static void Set(mapSettingScript ms, TerrainSource source)
        {
            if (source == null || ms == null || ms.terrainGenSettings == null || ms.terrainGenSettings.Count == 0 || ms.imageMapLoad != null)
            {
                if (_source != null) Plugin.Log.LogInfo("terrain: the add-on landscape is off for this world");
                _source = null;
                _owners = new terrainGenSettings[0];
                return;
            }
            _owners = ms.terrainGenSettings.ToArray();
            Grounds = Roads = Colors = 0;
            _source = source;
            Plugin.Log.LogInfo("terrain: the add-on landscape '" + source.Id + "' on " + _owners.Length + " terrain setting(s)");
        }

        private static TerrainSource For(terrainGenSettings s)
        {
            var src = _source;
            if (src == null) return null;
            foreach (var o in _owners) if (ReferenceEquals(o, s)) return src;
            return null;
        }

        /// The ground with buildings and roads blended in, as the game blends its own height.
        private static double Ground(TerrainSource src, Vector3d gpos, List<roadGenScript.roadClass> roads, List<poiGenScript.poiClass> pois)
        {
            System.Threading.Interlocked.Increment(ref Grounds);
            double h = src.Ground(gpos.x, gpos.z);
            if (pois != null && pois.Count > 0)
            {
                var align = poiGenScript.TerrainAlignsValue(gpos, pois);
                if (align != null && align.lerp != 0.0) h = Mathd.Lerp(h, align.height, align.lerp);
            }
            if (roads != null && roads.Count > 0)
            {
                var road = roadGenScript.NearestPointOnRoadBone(gpos, roads, out var onRoad);
                if (road != null)
                {
                    Vector3d flat = onRoad;
                    flat.y = gpos.y;
                    double d = (flat - gpos).magnitude;
                    if (d != 0.0 && d != double.MaxValue)
                    {
                        double t = Mathd.InverseLerp(-1.0, 1.0, Mathd.Sin(Mathd.Lerp(-90.0, 90.0, Mathd.InverseLerp(road.terrainAlignMaxDist, road.terrainAlignMinDist, d)) * 0.01745329));
                        if (src.RoadBlend != null) t *= Mathd.Clamp01(src.RoadBlend(gpos.x, gpos.z));
                        h = Mathd.Lerp(h, onRoad.y, t);
                    }
                }
            }
            return h;
        }

        private static double Road(TerrainSource src, Vector3d gpos)
        {
            System.Threading.Interlocked.Increment(ref Roads);
            return src.Road != null ? src.Road(gpos.x, gpos.z) : src.Ground(gpos.x, gpos.z);
        }

        private static Color Colour(TerrainSource src, Vector3d gpos, double height)
        {
            System.Threading.Interlocked.Increment(ref Colors);
            return src.Colour(gpos.x, gpos.z, height);
        }

        /// RevaMP's worker-thread copies (AsyncTerrain, ParallelRoadGen) ask here first.
        internal static bool TryHeight(terrainGenSettings s, Vector3d gpos, List<roadGenScript.roadClass> roads, List<poiGenScript.poiClass> pois, out double height)
        {
            height = 0;
            var src = For(s);
            if (src == null) return false;
            height = Ground(src, gpos, roads, pois);
            return true;
        }

        internal static bool TryRoadHeight(terrainGenSettings s, Vector3d gpos, out double height)
        {
            height = 0;
            var src = For(s);
            if (src == null) return false;
            height = Road(src, gpos);
            return true;
        }

        internal static bool TryBiome(terrainGenSettings s, Vector3d gpos, double height, out Color color)
        {
            color = default;
            var src = For(s);
            if (src == null) return false;
            color = Colour(src, gpos, height);
            return true;
        }

        public static string Stats =>
            "{\"active\":" + (Active ? "true" : "false") + ",\"id\":" + Json.Str(_source?.Id) + ",\"owners\":" + _owners.Length +
            ",\"grounds\":" + Grounds + ",\"roads\":" + Roads + ",\"colors\":" + Colors + "}";

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.Height), new[] { typeof(Vector3d) })]
        private static class GameRoadHeight
        {
            [HarmonyPrefix]
            private static bool Prefix(terrainGenSettings __instance, Vector3d _gpos, ref double __result)
            {
                var src = For(__instance);
                if (src == null) return true;
                __result = Road(src, _gpos);
                return false;
            }
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.Height), new[] { typeof(Vector3d), typeof(List<roadGenScript.roadClass>), typeof(List<poiGenScript.poiClass>) })]
        private static class GameHeight
        {
            [HarmonyPrefix]
            private static bool Prefix(terrainGenSettings __instance, Vector3d _gpos, List<roadGenScript.roadClass> _roadlist, List<poiGenScript.poiClass> _poiList, ref double __result)
            {
                var src = For(__instance);
                if (src == null) return true;
                __result = Ground(src, _gpos, _roadlist, _poiList);
                return false;
            }
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.Biome), new[] { typeof(Vector3d), typeof(double) })]
        private static class GameBiome
        {
            [HarmonyPrefix]
            private static bool Prefix(terrainGenSettings __instance, Vector3d _gpos, double _height, ref Color __result)
            {
                var src = For(__instance);
                if (src == null) return true;
                __result = Colour(src, _gpos, _height);
                return false;
            }
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.GetBiomeInt), new[] { typeof(Color) })]
        private static class GameBiomeInt
        {
            [HarmonyPrefix]
            private static bool Prefix(terrainGenSettings __instance, Color _color, ref int __result)
            {
                var src = For(__instance);
                if (src == null || src.BiomeNumber == null) return true;
                __result = src.BiomeNumber(_color);
                return false;
            }
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.GetBiomeIntNoSnow), new[] { typeof(Color) })]
        private static class GameBiomeIntNoSnow
        {
            [HarmonyPrefix]
            private static bool Prefix(terrainGenSettings __instance, Color _color, ref int __result)
            {
                var src = For(__instance);
                if (src == null || src.BiomeNumberNoSnow == null) return true;
                __result = src.BiomeNumberNoSnow(_color);
                return false;
            }
        }
    }
}
