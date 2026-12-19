using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace TLDRevamp.Diagnostics
{
    /// Where the time of one spawn point goes (tests; nothing is patched until On is called).
    ///
    /// A spawn point (newRandomStuffSpawnScript.Spawn) makes its object and then, inside the same call, runs every
    /// spawn point that object carries: a car makes its doors, wheels, engine and their parts this way. ItemSpawnSpread
    /// spreads a building's spawn points over frames, but one point is one call: a whole car was 21-48 ms in one frame
    /// on the test bench (2026-12-15). This splits such a call into its own work and the spawn points under it, and
    /// the time in the item's start (tosaveitemscript.FStart) and its random state (RandomSpawned).
    ///
    /// Bridge: `call TLDRevamp.Diagnostics.SpawnProbe.On`, `.Off`, `.Report` (the slowest top-level points).
    /// On-demand tests (each patches only while it runs): CarTest (making a car: copy vs Awake/OnEnable), StartTest
    /// (its start and new save keys), StartProfile (own time of the start's methods), AwakeTimes, KeyTest, VerifyKeys
    /// (every new key against the game's own walk). Findings 2026-12-19: see Fixes/Performance/SaveKeyCache.cs.
    public static class SpawnProbe
    {
        private sealed class Frame { public long T0, Nested, Start, Random; public int Count; }
        private sealed class Row
        {
            public string Name; public double Ms, NestedMs, StartMs, RandomMs; public int Points, Depth; public int FrameNo;
            public List<string> Parts;
        }

        private static Harmony _harmony;
        private static readonly List<Frame> Stack = new List<Frame>();
        private static readonly List<Row> Rows = new List<Row>();
        private static int _maxDepth, _startDepth;
        private static long _startT0, _randomT0;
        private static List<string> _parts;
        private static readonly FieldInfo Selected = GameLookups.Field(typeof(newRandomStuffSpawnScript), "selectedi");

        public static string On()
        {
            if (_harmony != null) return "already on";
            _harmony = new Harmony(Plugin.Guid + ".spawnprobe");
            var me = typeof(SpawnProbe);
            _harmony.Patch(GameLookups.Method(typeof(newRandomStuffSpawnScript), nameof(newRandomStuffSpawnScript.Spawn)),
                prefix: new HarmonyMethod(me, nameof(SpawnPre)), finalizer: new HarmonyMethod(me, nameof(SpawnEnd)));
            _harmony.Patch(GameLookups.Method(typeof(tosaveitemscript), nameof(tosaveitemscript.FStart), Type.EmptyTypes),
                prefix: new HarmonyMethod(me, nameof(StartPre)), finalizer: new HarmonyMethod(me, nameof(StartEnd)));
            _harmony.Patch(GameLookups.Method(typeof(tosaveitemscript), nameof(tosaveitemscript.RandomSpawned), new[] { typeof(newRandomStuffSpawnScript.item) }),
                prefix: new HarmonyMethod(me, nameof(RandomPre)), finalizer: new HarmonyMethod(me, nameof(RandomEnd)));
            Rows.Clear(); Stack.Clear();
            return "on";
        }

        public static string Off()
        {
            if (_harmony == null) return "already off";
            _harmony.UnpatchSelf(); _harmony = null; Stack.Clear();
            return "off";
        }

        private static void SpawnPre()
        {
            if (Stack.Count == 0) { _maxDepth = 0; _parts = new List<string>(); }
            Stack.Add(new Frame { T0 = Stopwatch.GetTimestamp() });
            if (Stack.Count > _maxDepth) _maxDepth = Stack.Count;
        }

        private static Exception SpawnEnd(newRandomStuffSpawnScript __instance, Exception __exception)
        {
            if (Stack.Count == 0) return __exception;
            var f = Stack[Stack.Count - 1]; Stack.RemoveAt(Stack.Count - 1);
            long dt = Stopwatch.GetTimestamp() - f.T0;
            string name = null;
            try { name = Selected != null ? Selected.GetValue(__instance) as string : null; } catch { }
            if (Stack.Count > 0)
            {
                var up = Stack[Stack.Count - 1];
                up.Nested += dt; up.Count += 1 + f.Count;
                if (_parts != null && _parts.Count < 80) _parts.Add(Stack.Count + ":" + (name ?? "?") + ":" + Ms(dt).ToString("0.0", CultureInfo.InvariantCulture));
                return __exception;
            }
            double ms = Ms(dt);
            if (ms < 0.5) return __exception;   // a point that made nothing, or something tiny
            Rows.Add(new Row
            {
                Name = name ?? "?", Ms = ms, NestedMs = Ms(f.Nested), StartMs = Ms(f.Start), RandomMs = Ms(f.Random),
                Points = f.Count, Depth = _maxDepth, FrameNo = UnityEngine.Time.frameCount, Parts = _parts,
            });
            if (Rows.Count > 400) Rows.RemoveAt(0);
            return __exception;
        }

        // the item's start and random state, counted for the spawn point that called them directly (a part's start
        // inside its car's start is the car's time)
        private static void StartPre() { if (_startDepth++ == 0) _startT0 = Stopwatch.GetTimestamp(); }
        private static Exception StartEnd(Exception __exception)
        {
            if (--_startDepth == 0 && Stack.Count > 0) Stack[Stack.Count - 1].Start += Stopwatch.GetTimestamp() - _startT0;
            if (_startDepth < 0) _startDepth = 0;
            return __exception;
        }
        private static void RandomPre() { _randomT0 = Stopwatch.GetTimestamp(); }
        private static Exception RandomEnd(Exception __exception)
        {
            if (Stack.Count > 0) Stack[Stack.Count - 1].Random += Stopwatch.GetTimestamp() - _randomT0;
            return __exception;
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        /// The slowest top-level spawn points since On: total ms, of it the spawn points under it, the item's own
        /// start and random state; own = the rest (making the object itself).
        public static string Report()
        {
            var rows = new List<Row>(Rows);
            rows.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            var sb = new StringBuilder();
            sb.Append("points ").Append(Rows.Count).Append('\n');
            for (int i = 0; i < rows.Count && i < 25; i++)
            {
                var r = rows[i];
                sb.Append(r.Name).Append(" frame ").Append(r.FrameNo).Append(" ms ").Append(F(r.Ms)).Append(" under ").Append(F(r.NestedMs)).Append(" (").Append(r.Points)
                  .Append(" points, depth ").Append(r.Depth).Append(") start ").Append(F(r.StartMs)).Append(" random ").Append(F(r.RandomMs))
                  .Append(" own ").Append(F(r.Ms - r.NestedMs - r.StartMs - r.RandomMs));
                if (i < 6 && r.Parts != null && r.Parts.Count > 0) sb.Append(" parts ").Append(string.Join(" ", r.Parts));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// Tests: one spawn point's object made n times in front of the player, two ways, then thrown away (nothing is
        /// registered or saved): as the game does it (one Instantiate: copying the prefab, then Awake and OnEnable of
        /// everything in it), and under an inactive holder (the copy only), then moved out of it (Awake and OnEnable).
        /// `call TLDRevamp.Diagnostics.SpawnProbe.CarTest carfull 3`
        public static string CarTest(string category, int n)
        {
            int id = newRandomStuffSpawnScript.SelectItem(category, false);
            var prefab = itemdatabase.s.items[id];
            var p = mainscript.s.player.transform;
            var at = p.position + p.forward * 40f + UnityEngine.Vector3.up * 60f;
            var sb = new StringBuilder(category + " -> " + prefab.name);
            int comps = prefab.GetComponentsInChildren<UnityEngine.Component>(true).Length, behaviours = prefab.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Length,
                rends = prefab.GetComponentsInChildren<UnityEngine.Renderer>(true).Length, cols = prefab.GetComponentsInChildren<UnityEngine.Collider>(true).Length,
                bodies = prefab.GetComponentsInChildren<UnityEngine.Rigidbody>(true).Length, joints = prefab.GetComponentsInChildren<UnityEngine.Joint>(true).Length,
                objs = prefab.GetComponentsInChildren<UnityEngine.Transform>(true).Length;
            sb.Append(": ").Append(objs).Append(" objects, ").Append(comps).Append(" components (").Append(behaviours).Append(" scripts, ").Append(rends).Append(" renderers, ")
              .Append(cols).Append(" colliders, ").Append(bodies).Append(" bodies, ").Append(joints).Append(" joints)");
            var made = new List<UnityEngine.GameObject>();
            var holder = new UnityEngine.GameObject("spawnprobe holder"); holder.SetActive(false);
            try
            {
                for (int i = 0; i < n; i++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    var a = UnityEngine.Object.Instantiate(prefab, at + UnityEngine.Vector3.right * (12f * i), UnityEngine.Quaternion.identity);
                    long t1 = Stopwatch.GetTimestamp();
                    made.Add(a);
                    var b = UnityEngine.Object.Instantiate(prefab, at + UnityEngine.Vector3.right * (12f * i) + UnityEngine.Vector3.forward * 12f, UnityEngine.Quaternion.identity, holder.transform);
                    long t2 = Stopwatch.GetTimestamp();
                    made.Add(b);
                    b.transform.SetParent(null, true);
                    long t3 = Stopwatch.GetTimestamp();
                    sb.Append("\n  run ").Append(i).Append(": whole ").Append(F(Ms(t1 - t0))).Append(" ms; copy only ").Append(F(Ms(t2 - t1)))
                      .Append(" + awake/enable ").Append(F(Ms(t3 - t2)));
                }
            }
            finally
            {
                foreach (var g in made) if (g != null) UnityEngine.Object.Destroy(g);
                UnityEngine.Object.Destroy(holder);
            }
            return sb.ToString();
        }

        /// Tests: n new save keys taken in a row (each one walks every live item and every saved far item), their
        /// average cost, and how many items each walk covers. Uses up n key numbers (harmless: keys only need to be unique).
        public static string KeyTest(int n)
        {
            var sd = savedatascript.s;
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) sd.GetNewKey();
            double ms = Ms(Stopwatch.GetTimestamp() - t0);
            return "GetNewKey x" + n + ": " + (ms / n).ToString("0.000", CultureInfo.InvariantCulture) + " ms each; live items " + sd.items.Count +
                   ", saved far items " + (sd.data != null && sd.data.itemData != null && sd.data.itemData.items != null ? sd.data.itemData.items.Count : -1);
        }

        private static int _keyCalls; private static long _keyTicks, _keyT0;
        private static void KeyPre() { _keyT0 = Stopwatch.GetTimestamp(); }
        private static void KeyPost() { _keyCalls++; _keyTicks += Stopwatch.GetTimestamp() - _keyT0; }

        /// Tests: a spawn point's object made n times (whole, kinematic, as the game leaves a spawned car) and started the
        /// way the game starts it (tosaveitemscript.FStart: registered in the save, a new key for it and each of its parts),
        /// timed, then destroyed again (its OnDestroy takes it out of the save). How much of the start is new keys.
        public static string StartTest(string category, int n)
        {
            int id = newRandomStuffSpawnScript.SelectItem(category, false);
            var prefab = itemdatabase.s.items[id];
            var p = mainscript.s.player.transform;
            var at = p.position + p.forward * 40f + UnityEngine.Vector3.up * 60f;
            var h = new Harmony(Plugin.Guid + ".starttest");
            h.Patch(GameLookups.Method(typeof(savedatascript), nameof(savedatascript.GetNewKey)), prefix: new HarmonyMethod(typeof(SpawnProbe), nameof(KeyPre)), postfix: new HarmonyMethod(typeof(SpawnProbe), nameof(KeyPost)));
            var sb = new StringBuilder(category + " -> " + prefab.name + " (live items " + savedatascript.s.items.Count + ", saved far items " + savedatascript.s.data.itemData.items.Count + ")");
            var made = new List<UnityEngine.GameObject>();
            try
            {
                for (int i = 0; i < n; i++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    var g = UnityEngine.Object.Instantiate(prefab, at + UnityEngine.Vector3.right * (12f * i), UnityEngine.Quaternion.identity);
                    long t1 = Stopwatch.GetTimestamp();
                    made.Add(g);
                    var rb = g.GetComponent<UnityEngine.Rigidbody>(); if (rb != null) rb.isKinematic = true;
                    var ts = g.GetComponent<tosaveitemscript>();
                    _keyCalls = 0; _keyTicks = 0;
                    long t2 = Stopwatch.GetTimestamp();
                    if (ts != null) ts.FStart();
                    long t3 = Stopwatch.GetTimestamp();
                    sb.Append("\n  run ").Append(i).Append(": make ").Append(F(Ms(t1 - t0))).Append(" ms, start ").Append(F(Ms(t3 - t2)))
                      .Append(" ms, of it ").Append(_keyCalls).Append(" new keys ").Append(F(Ms(_keyTicks))).Append(" ms");
                }
            }
            finally
            {
                h.UnpatchSelf();
                foreach (var g in made) if (g != null) UnityEngine.Object.Destroy(g);
            }
            return sb.ToString();
        }

        // Tests: every new save key checked against the game's own walk (computed first, without side effects)
        public static long VerifyCalls, VerifyMismatches;
        private static Harmony _verify;
        public static string VerifyKeys(bool on)
        {
            if (on && _verify == null)
            {
                _verify = new Harmony(Plugin.Guid + ".verifykeys");
                var m = GameLookups.Method(typeof(savedatascript), nameof(savedatascript.GetNewKey));
                _verify.Patch(m, prefix: new HarmonyMethod(typeof(SpawnProbe), nameof(VerifyPre)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(SpawnProbe), nameof(VerifyPost)));
                VerifyCalls = VerifyMismatches = 0;
            }
            else if (!on && _verify != null) { _verify.UnpatchSelf(); _verify = null; }
            return "keys checked " + VerifyCalls + ", differ " + VerifyMismatches + "; " + Fixes.SaveKeyCache.Stats;
        }
        private static void VerifyPre(savedatascript __instance, out long __state)
        {
            __state = -1;
            if (__instance.ignoringSave) return;
            uint e = __instance.data.lastID;
            if (e == 0) e = 1u;
            if (e < __instance.ignoreSaveLastID) e = __instance.ignoreSaveLastID + 1;
            foreach (var kv in __instance.items) if (e <= kv.Key) e = kv.Key;
            foreach (var it in __instance.data.itemData.items) if (e <= it.id) e = it.id;
            __state = e + 1L;
        }
        private static void VerifyPost(uint __result, long __state)
        {
            if (__state < 0) return;
            VerifyCalls++;
            if (__result != (uint)__state) VerifyMismatches++;
        }

        // Tests: own time (children taken out) of the game's start-up methods, during StartTest
        private sealed class PFrame { public long T0, Child; }
        private static readonly List<PFrame> PStack = new List<PFrame>();
        private static readonly Dictionary<string, double> PSelf = new Dictionary<string, double>();
        private static readonly Dictionary<string, int> PCalls = new Dictionary<string, int>();
        private static void PPre() { PStack.Add(new PFrame { T0 = Stopwatch.GetTimestamp() }); }
        private static Exception PEnd(MethodBase __originalMethod, Exception __exception)
        {
            if (PStack.Count == 0) return __exception;
            var f = PStack[PStack.Count - 1]; PStack.RemoveAt(PStack.Count - 1);
            long dt = Stopwatch.GetTimestamp() - f.T0;
            if (PStack.Count > 0) PStack[PStack.Count - 1].Child += dt;
            string k = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            PSelf[k] = (PSelf.TryGetValue(k, out var v) ? v : 0) + Ms(dt - f.Child);
            PCalls[k] = (PCalls.TryGetValue(k, out var c) ? c : 0) + 1;
            return __exception;
        }

        /// Tests: StartTest with the game's start-up methods (every declared method of these names, in every game type)
        /// timed: own time each, summed over the n starts, slowest first.
        public static string StartProfile(string category, int n)
        {
            var names = new HashSet<string> { "FStart", "FStart2", "FInit", "IDForMulti", "AddNew", "GetNewKey", "SetID", "SetTankCapId", "SpawnPart",
                "StartPart", "Craft", "LayerStart", "RefreshCrafted", "UpdMass", "UpdWheels", "DelaySendAll", "SyncAll", "RandomSpawned" };
            var h = new Harmony(Plugin.Guid + ".startprofile");
            int patched = 0;
            try
            {
                foreach (var t in typeof(tosaveitemscript).Assembly.GetTypes())
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!names.Contains(m.Name) || m.IsAbstract || m.IsGenericMethodDefinition || m.ContainsGenericParameters || t.IsGenericTypeDefinition) continue;
                        try { h.Patch(m, prefix: new HarmonyMethod(typeof(SpawnProbe), nameof(PPre)), finalizer: new HarmonyMethod(typeof(SpawnProbe), nameof(PEnd))); patched++; }
                        catch { }
                    }
                PSelf.Clear(); PCalls.Clear(); PStack.Clear();
                string whole = StartTest(category, n);
                var rows = new List<KeyValuePair<string, double>>(PSelf);
                rows.Sort((x, y) => y.Value.CompareTo(x.Value));
                var sb = new StringBuilder(whole).Append("\n  ").Append(patched).Append(" methods timed; own ms per start:");
                for (int i = 0; i < rows.Count && i < 14; i++)
                    sb.Append("\n    ").Append(rows[i].Key).Append(' ').Append(F(rows[i].Value / n)).Append(" (").Append(PCalls[rows[i].Key] / n).Append(" calls)");
                return sb.ToString();
            }
            finally { h.UnpatchSelf(); }
        }

        // Awake/OnEnable/Start per script type, while AwakeTimes runs
        private static readonly Dictionary<string, double> TypeMs = new Dictionary<string, double>();
        private static readonly Dictionary<string, int> TypeN = new Dictionary<string, int>();
        private static readonly Stack<long> T0s = new Stack<long>();
        private static void TPre() { T0s.Push(Stopwatch.GetTimestamp()); }
        private static Exception TEnd(MethodBase __originalMethod, Exception __exception)
        {
            if (T0s.Count == 0) return __exception;
            double ms = Ms(Stopwatch.GetTimestamp() - T0s.Pop());
            string k = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            TypeMs[k] = (TypeMs.TryGetValue(k, out var v) ? v : 0) + ms; TypeN[k] = (TypeN.TryGetValue(k, out var c) ? c : 0) + 1;
            return __exception;
        }

        /// Tests: Awake and OnEnable of every script type in a spawn point's object, timed over n spawns (CarTest's
        /// whole way); the types that cost most. Inclusive times (an Awake that enables a child counts the child's too).
        public static string AwakeTimes(string category, int n)
        {
            int id = newRandomStuffSpawnScript.SelectItem(category, false);
            var prefab = itemdatabase.s.items[id];
            var types = new HashSet<Type>();
            foreach (var mb in prefab.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true)) if (mb != null) types.Add(mb.GetType());
            var h = new Harmony(Plugin.Guid + ".awaketimes");
            int patched = 0;
            try
            {
                foreach (var t in types)
                    foreach (var name in new[] { "Awake", "OnEnable" })
                    {
                        var m = AccessTools.DeclaredMethod(t, name, Type.EmptyTypes);
                        if (m == null || m.IsAbstract) continue;
                        try { h.Patch(m, prefix: new HarmonyMethod(typeof(SpawnProbe), nameof(TPre)), finalizer: new HarmonyMethod(typeof(SpawnProbe), nameof(TEnd))); patched++; }
                        catch { }
                    }
                TypeMs.Clear(); TypeN.Clear(); T0s.Clear();
                string whole = CarTest(category, n);
                var rows = new List<KeyValuePair<string, double>>(TypeMs);
                rows.Sort((x, y) => y.Value.CompareTo(x.Value));
                var sb = new StringBuilder(whole).Append("\n  ").Append(types.Count).Append(" script types, ").Append(patched).Append(" Awake/OnEnable timed; per spawn:");
                for (int i = 0; i < rows.Count && i < 15; i++)
                    sb.Append("\n    ").Append(rows[i].Key).Append(' ').Append(F(rows[i].Value / (2.0 * n))).Append(" ms (").Append(TypeN[rows[i].Key] / (2 * n)).Append(" calls)");
                return sb.ToString();
            }
            finally { h.UnpatchSelf(); }
        }

        private static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
