using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// The ground's shader (TerrainBiome) mixes dirt, grass, sand and snow by the colours at a tile's corners, and reads the
    /// textures of all of them at every pixel, also where a tile is nothing but sand. In the desert that is nearly every
    /// tile (349 of 367 in the tested world).
    ///
    /// A tile gets a copy of its material in which the ones that count for exactly zero at all its corners (and so
    /// everywhere between them) are a 1x1 picture. The shader still reads them and multiplies them by zero: the same
    /// result, without fetching them from memory. Tiles with the same material and the same unused ones share a copy.
    ///
    /// The game and RevaMP change the original materials while playing (draw distance), so twice a second a copy whose
    /// original changed is made to follow. Tiles with another shader are left alone.
    ///
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.PlainGround.Enabled (for tiles made from then on; `call
    /// TLDRevamp.Fixes.PlainGround.Again` for the ones there are)
    [HarmonyPatch]
    public static class PlainGround
    {
        public static bool Enabled = true;
        public static long Tiles;

        private const string ShaderName = "TerrainBiome", CopyMark = " (plain)";
        private const float FollowEveryS = 0.5f;
        private const int Dirt = 1, Grass = 2, Sand = 4, Snow = 8;
        private static readonly string[] Names = { "Dirt", "Grass", "Sand", "Snow" };

        private sealed class Copy { public Material From, Made; public int Unused, Seen; }
        private static readonly Dictionary<(Material, int), Copy> Copies = new Dictionary<(Material, int), Copy>();
        private static readonly List<(Material, int)> Gone = new List<(Material, int)>();
        private static readonly List<Color> Colours = new List<Color>();
        private static Texture2D _dot;
        private static float _next;

        [HarmonyPatch(typeof(newTerrainTileScript), nameof(newTerrainTileScript.UpdMaterial)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Painted(newTerrainTileScript __instance) => Choose(__instance);

        [HarmonyPatch(typeof(newTerrainTileScript), nameof(newTerrainTileScript.UpdMesh)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Shaped(newTerrainTileScript __instance) => Choose(__instance);

        public static string Again()
        {
            var tiles = Object.FindObjectsOfType<newTerrainTileScript>();
            foreach (var tile in tiles) Choose(tile);
            return tiles.Length + " tiles, " + Copies.Count + " copies";
        }

        private static void Choose(newTerrainTileScript tile)
        {
            if (tile == null || tile.mr == null || tile.mf == null || tile.material == null || tile.material.shader.name != ShaderName) return;
            var now = tile.mr.sharedMaterials;
            if (now.Length == 0 || now[0] == null || now[0].shader != tile.material.shader) return;
            int unused = Enabled ? Unused(tile.mf.sharedMesh) : 0;
            var wanted = unused == 0 ? tile.material : CopyOf(tile.material, unused);
            if (now[0] == wanted) return;
            now[0] = wanted;   // a second one is the grassland's grass
            tile.mr.sharedMaterials = now;
            Tiles++;
        }

        /// What counts for zero at every corner, as the shader mixes them: dirt to grass by green, over sand by red, over
        /// snow by blue.
        private static int Unused(Mesh mesh)
        {
            if (mesh == null) return 0;
            mesh.GetColors(Colours);
            if (Colours.Count == 0) return 0;
            bool r0 = true, r1 = true, g0 = true, g1 = true, b0 = true, b1 = true;
            foreach (var c in Colours)
            {
                if (c.r < 0f || c.r > 1f || c.g < 0f || c.g > 1f || c.b < 0f || c.b > 1f) return 0;
                r0 &= c.r == 0f; r1 &= c.r == 1f;
                g0 &= c.g == 0f; g1 &= c.g == 1f;
                b0 &= c.b == 0f; b1 &= c.b == 1f;
            }
            return (r1 || g1 || b1 ? Dirt : 0) | (g0 || r1 || b1 ? Grass : 0) | (r0 || b1 ? Sand : 0) | (b0 ? Snow : 0);
        }

        private static Material CopyOf(Material from, int unused)
        {
            if (Copies.TryGetValue((from, unused), out var copy) && copy.Made != null) return copy.Made;
            copy = new Copy { From = from, Unused = unused, Seen = from.ComputeCRC(), Made = new Material(from) { name = from.name + CopyMark } };
            Trim(copy);
            Copies[(from, unused)] = copy;
            return copy.Made;
        }

        private static void Trim(Copy copy)
        {
            if (_dot == null)
            {
                _dot = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "TLDRevamp dot", hideFlags = HideFlags.DontUnloadUnusedAsset };
                _dot.SetPixel(0, 0, Color.gray);
                _dot.Apply(false, true);
            }
            for (int i = 0; i < Names.Length; i++)
            {
                if ((copy.Unused & 1 << i) == 0) continue;
                copy.Made.SetTexture("_" + Names[i] + "Texture", _dot);
                copy.Made.SetTexture("_" + Names[i] + "Normal", _dot);
            }
        }

        [HarmonyPatch(typeof(mainscript), "Update"), HarmonyPostfix]
        private static void Follow()
        {
            if (Copies.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + FollowEveryS;
            foreach (var entry in Copies)
            {
                var copy = entry.Value;
                if (copy.From == null || copy.Made == null) { Gone.Add(entry.Key); continue; }   // the world it was in is gone
                int now = copy.From.ComputeCRC();
                if (now == copy.Seen) continue;
                copy.Seen = now;
                copy.Made.CopyPropertiesFromMaterial(copy.From);
                Trim(copy);
            }
            foreach (var key in Gone)
            {
                if (Copies[key].Made != null) Object.Destroy(Copies[key].Made);
                Copies.Remove(key);
            }
            Gone.Clear();
        }
    }
}
