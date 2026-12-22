using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A world's first frame (mapSettingScript.UpdInstant, behind the loading screen) spawns the buildings around the
    /// player, but their contents (poiScript.SpawnStuff: its items and its fixed spawn, the start car in a new game's
    /// start building) only come on the next poiGenScript.Upd that finds the player within the item spawn distance. In a
    /// new game the player is teleported into the start building during that first frame, after the generator took its
    /// positions, so the contents came in the first frame after the player could move: one frame of 0.85-1.0 s, with or
    /// without other mods (2026-12-20 on the bench, seed 12345: poiScript.FixedSpawn 553-570 ms, most of it the start
    /// car's Instantiate and fixedSpawnScript.FStart, which can't be split without changing the game's Awake/Start order).
    ///
    /// Right after UpdInstant, this makes the same SpawnStuff calls the next Upd would make: for every spawned, active
    /// building within the item spawn distance of the player whose contents aren't made yet, in the generator's own
    /// order. Upd then finds them done and skips them, as it does any building it handled before. The freeze moves into
    /// the load, before the player can move. Measured 2026-12-20 (desktop, plain game, seed 12345, three runs each):
    /// the worst frame after the player can move 531-606 -> 177-211 ms; first usable 1.46-1.50 -> 1.79-1.85 s. What the
    /// start building holds (Census) matched within 3 cm, apart from what the game rolls at random (the start bike, small
    /// parts, animals) and differs between two runs with the switch off too.
    ///
    /// Host and single player only (a joiner gets the host's contents; the game's SpawnStuff only sets the flags there).
    /// Runtime switch (bridge `set`): TLDRevamp.Fixes.SpawnStuffAtLoad.Enabled.
    [HarmonyPatch]
    public static class SpawnStuffAtLoad
    {
        public static bool Enabled = true;

        public static long Runs, Buildings, Errors;
        public static double LastMs;
        public static string LastError = "";

        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.UpdInstant))]
        [HarmonyPostfix]
        private static void AfterUpdInstant(mapSettingScript __instance)
        {
            if (!Enabled || __instance == null || __instance.poiGens == null) return;
            if (Net.Mp.Client != null || !syncScript.IsHostOrSingle()) return;
            if (mainscript.s == null || mainscript.s.player == null || itemPlaceRemoveScript.s == null) return;
            long t0 = Stopwatch.GetTimestamp();
            Runs++;
            try
            {
                var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                double reach = itemPlaceRemoveScript.s.itemSpawnDist;
                foreach (var gen in __instance.poiGens)
                {
                    if (gen == null || !gen.isActiveAndEnabled || gen.chunks == null) continue;
                    foreach (var chunk in gen.chunks)
                        foreach (var kv in chunk.Value.pois)
                        {
                            var poi = kv.Value;
                            if (poi == null || poi.pobj == null || !poi.pobj.gameObject.activeSelf) continue;
                            if (poi.spawnedItems && poi.spawnedFixed) continue;
                            var d = poi.pos - me;
                            d.y = 0.0;
                            if (d.magnitude >= reach || d.magnitude >= gen.removeDistance) continue;
                            poi.pobj.SpawnStuff(poi);
                            Buildings++;
                        }
                }
            }
            catch (Exception e)
            {
                Errors++;
                LastError = e.GetType().Name + ": " + e.Message;
                if (Errors <= 3) Plugin.Log.LogWarning("SpawnStuffAtLoad: " + LastError);
            }
            LastMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        public static string Stats =>
            "{\"enabled\":" + (Enabled ? "true" : "false") + ",\"runs\":" + Runs + ",\"buildings\":" + Buildings +
            ",\"errors\":" + Errors + ",\"lastMs\":" + LastMs.ToString("F1", CultureInfo.InvariantCulture) + "}";

        /// Tests (the identical-results check): every saved object and part slot within r m of the player, one line each:
        /// its name, item id, place (cm) and, for a slot, the part in it; the save key apart (it follows the order things
        /// are made in). Written to BepInEx/tldrevamp-evidence/stuffcensus-<name>.txt. Compare runs with the switch on and
        /// off against a pair with the same setting (random items roll Unity's unseeded Random in the game itself).
        public static string Census(string name, float r)
        {
            if (mainscript.s == null || mainscript.s.player == null) return "no player";
            var me = mainscript.s.player.transform.position;
            var lines = new List<string>();
            foreach (var t in UnityEngine.Object.FindObjectsOfType<tosaveitemscript>())
            {
                var p = t.transform.position;
                if ((p - me).magnitude > r) continue;
                var g = mainscript.GlobalFromUnityPos(p);
                lines.Add("item " + Clean(t.name) + " id " + t.id + " at " + Cm(g.x) + " " + Cm(g.y) + " " + Cm(g.z) + " key " + t.idInSave);
            }
            foreach (var s in UnityEngine.Object.FindObjectsOfType<partslotscript>())
            {
                var p = s.transform.position;
                if ((p - me).magnitude > r) continue;
                var g = mainscript.GlobalFromUnityPos(p);
                var part = s.hasPart() ? s.part() : null;
                lines.Add("slot " + Clean(s.name) + " at " + Cm(g.x) + " " + Cm(g.y) + " " + Cm(g.z) + " part " + (part != null ? Clean(part.name) : "-"));
            }
            lines.Sort(StringComparer.Ordinal);
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "tldrevamp-evidence");
            System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, "stuffcensus-" + name + ".txt");
            System.IO.File.WriteAllLines(file, lines);
            return lines.Count + " lines -> " + file;
        }

        private static string Clean(string n) => n == null ? "?" : n.Replace("(Clone)", "").Replace(' ', '_');
        private static string Cm(double v) => Math.Round(v * 100).ToString(CultureInfo.InvariantCulture);
    }
}
