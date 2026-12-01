using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace TLDRevamp.Fixes
{
    /// A sandstorm's wind, the same pushes for less work. Measured 2026-11-30 (tools/StormProbe, revamp-notes/
    /// sandstorm-lag-2026-11-30.md): with 1000 items and 15 cars near a storm, frames went 5.7 -> 17 ms; Wind() alone was
    /// 4-5 ms every frame and WindScan 14-21 ms once a second.
    ///
    /// sandstormscript.Wind (every frame): for each body the storm found, for each car/building interior collider
    /// (mainscript.interiorCols), `interiorCols[j].bounds.Contains(body position)` and the two roots: a native bounds call
    /// per body per interior per frame. Here the interiors' bounds and roots are read once per call (the loop moves
    /// nothing, so they are the same values the game reads) and the test is the same inclusive box test on them.
    /// Same order of random numbers, the same force expression in the same float order, the same bodies pushed.
    /// While the player is outside the storm (distanceLerp 0) every force is exactly zero: no body is visited then.
    ///
    /// sandstormscript.WindScan (once a second): OverlapSphere(radius 750 m) and List.Contains/IndexOf per collider
    /// (quadratic in bodies). Here the same query into a reused buffer and a dictionary from body to its row: the same
    /// bodies, in the same order (first collider seen), the same summed sizes in the same float order.
    ///
    /// Enabled false: the game's own Wind, and the game's scan algorithm (GameScan); both follow the switch at once, also
    /// for storms already up. Verify: every call also works out the game's answer and counts differences (WindMismatches,
    /// ScanMismatches); the scan timing (ScanMs*) leaves the check out.
    [HarmonyPatch]
    public static class StormWind
    {
        public static bool Enabled = true, Verify;
        public static long WindCalls, WindIdle, WindFallbacks, WindMismatches, Scans, ScanMismatches;
        public static double ScanMsTotal, ScanMsMax;
        public static string LastScanDiff = "";   // Verify: how the last differing scan differed

        private static readonly AccessTools.FieldRef<sandstormscript, float> NextWindTime =
            GameLookups.FieldRefAccess<sandstormscript, float>(typeof(sandstormscript), "nextWindTime");

        private static Vector3[] _min = new Vector3[64], _max = new Vector3[64];
        private static Transform[] _root = new Transform[64];
        private static Collider[] _hits = new Collider[1024];
        private static readonly Dictionary<Rigidbody, int> _row = new Dictionary<Rigidbody, int>();

        [HarmonyPatch(typeof(sandstormscript), "Wind")]
        [HarmonyPrefix]
        private static bool Wind(sandstormscript __instance)
        {
            if (!Enabled || mainscript.s == null) return true;
            var st = __instance;
            var cols = mainscript.s.interiorCols;
            int n = cols.Count;
            // a destroyed interior would make the game's loop throw: let the game's own code do exactly that
            for (int j = 0; j < n; j++) if (cols[j] == null) { WindFallbacks++; return true; }
            WindCalls++;

            if (Time.time > NextWindTime(st))
            {
                NextWindTime(st) = Time.time + Random.Range(0.1f, 1.5f);
                st.nextForce = Random.insideUnitSphere;
            }
            st.currentForce = Vector3.Lerp(st.currentForce, st.nextForce, Time.deltaTime);
            if (st.distanceLerp == 0f && !Verify) { WindIdle++; return false; }

            if (_min.Length < n) { int m = Mathf.NextPowerOfTwo(n); _min = new Vector3[m]; _max = new Vector3[m]; _root = new Transform[m]; }
            for (int j = 0; j < n; j++)
            {
                var b = cols[j].bounds;
                _min[j] = b.min; _max[j] = b.max; _root[j] = cols[j].transform.root;
            }
            var rbs = st.windRbs; var ext = st.windExtends;
            for (int i = 0; i < rbs.Count; i++)
            {
                var rb = rbs[i];
                if (rb == null) continue;
                var t = rb.transform;
                var p = t.position;
                Transform root = null;
                bool inside = false;
                for (int j = 0; j < n; j++)
                {
                    if (p.x < _min[j].x || p.y < _min[j].y || p.z < _min[j].z || p.x > _max[j].x || p.y > _max[j].y || p.z > _max[j].z) continue;
                    if (root == null) root = t.root;
                    if (_root[j] != root) { inside = true; break; }
                }
                if (Verify && inside != GameInside(cols, rb)) WindMismatches++;
                if (!inside && st.distanceLerp != 0f)
                    rb.AddForce(st.currentForce * st.windForce * Time.deltaTime * Mathf.Clamp(ext[i], 1f, 30f) * st.distanceLerp);
            }
            System.Array.Clear(_root, 0, n);   // no references to interiors kept between calls
            return false;
        }

        /// the game's own test for one body
        private static bool GameInside(List<Collider> cols, Rigidbody rb)
        {
            for (int j = 0; j < cols.Count; j++)
                if (cols[j].bounds.Contains(rb.transform.position) && cols[j].transform.root != rb.transform.root) return true;
            return false;
        }

        [HarmonyPatch(typeof(sandstormscript), "WindScan")]
        [HarmonyPrefix]
        private static bool WindScan(sandstormscript __instance, ref IEnumerator __result)
        {
            __result = Scan(__instance);
            return false;
        }

        /// The game's loop (scan, wait 1 s, while the storm is enabled); each pass reads Enabled, so the switch takes
        /// effect on running storms too (off: the game's own algorithm, copied as GameScan).
        private static IEnumerator Scan(sandstormscript st)
        {
            while (st.enabled)
            {
                if (!Enabled) { GameScan(st, st.windRbs, st.windExtends); yield return new WaitForSeconds(1f); continue; }
                long t0 = Stopwatch.GetTimestamp();
                st.windRbs.Clear();
                st.windExtends.Clear();
                int n;
                while ((n = Physics.OverlapSphereNonAlloc(st.transform.position, st.radius, _hits, st.windLm)) == _hits.Length)
                    _hits = new Collider[_hits.Length * 2];
                for (int k = 0; k < n; k++)
                {
                    var c = _hits[k];
                    var rb = c.attachedRigidbody;
                    if (rb == null) continue;
                    var b = c.bounds;
                    // the game's expressions as its IL has them, the sum never stored in a float local: Mono keeps
                    // intermediates wider than float, so a stored partial sum can round differently in the last bit
                    if (_row.TryGetValue(rb, out int row)) st.windExtends[row] = st.windExtends[row] + (b.size.x + b.size.y + b.size.z);
                    else { _row[rb] = st.windRbs.Count; st.windRbs.Add(rb); st.windExtends.Add(b.size.x + b.size.y + b.size.z); }
                }
                System.Array.Clear(_hits, 0, n);
                _row.Clear();   // no references to bodies kept between scans
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                Scans++; ScanMsTotal += ms; if (ms > ScanMsMax) ScanMsMax = ms;
                if (Verify && !SameAsGame(st)) ScanMismatches++;   // after the timing: the check's own scan isn't counted
                yield return new WaitForSeconds(1f);
            }
        }

        /// sandstormscript.WindScan's body, as the game has it: OverlapSphere, List.Contains / IndexOf
        private static void GameScan(sandstormscript st, List<Rigidbody> rbs, List<float> ext)
        {
            rbs.Clear();
            ext.Clear();
            foreach (var c in Physics.OverlapSphere(st.transform.position, st.radius, st.windLm))
            {
                if (c.attachedRigidbody == null) continue;
                var b = c.bounds;
                if (!rbs.Contains(c.attachedRigidbody)) { rbs.Add(c.attachedRigidbody); ext.Add(b.size.x + b.size.y + b.size.z); }
                else { int i = rbs.IndexOf(c.attachedRigidbody); ext[i] = ext[i] + (b.size.x + b.size.y + b.size.z); }
            }
        }

        /// the game's own scan, compared row by row
        private static bool SameAsGame(sandstormscript st)
        {
            var rbs = new List<Rigidbody>(); var ext = new List<float>();
            GameScan(st, rbs, ext);
            int order = 0, size = 0, missing = 0; float worst = 0f;
            var mine = new Dictionary<Rigidbody, int>();
            for (int i = 0; i < st.windRbs.Count; i++) if (st.windRbs[i] != null) mine[st.windRbs[i]] = i;
            for (int i = 0; i < rbs.Count; i++)
            {
                if (!mine.TryGetValue(rbs[i], out int j)) { missing++; continue; }
                if (j != i) order++;
                float d = Mathf.Abs(ext[i] - st.windExtends[j]);
                if (d != 0f) { size++; if (d > worst) worst = d; }
            }
            bool same = rbs.Count == st.windRbs.Count && order == 0 && size == 0 && missing == 0;
            if (!same)
                LastScanDiff = "game " + rbs.Count + " mine " + st.windRbs.Count + " missing " + missing + " order " + order + " size " + size + " worst " + worst.ToString("R");
            return same;
        }
    }
}
