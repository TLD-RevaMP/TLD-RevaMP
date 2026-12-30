using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Scripting;

namespace TLDRevamp.Dev
{
    /// Bridge `call TLDRevamp.Dev.WeakTableLab.<Method>`: watches for the runtime's weak table bug (Fixes/GameBugs/WeakTableGuard.cs)
    /// and makes it happen on purpose.
    public sealed class WeakTableLab : MonoBehaviour
    {
        /// Larger than 64 bytes: the collector queues smaller objects' contents at once instead of the object.
        private sealed class Node { public object A, B, C, D, E, F, G, H, I; }
        private sealed class Leaf { public object Next; }

        // a table whose values nothing else holds, one entry replaced at a time; the weak references tell when a value is gone
        private static readonly object[] Keys = new object[64];
        private static readonly WeakReference[] Values = new WeakReference[64];
        private static ConditionalWeakTable<object, object> _table = new ConditionalWeakTable<object, object>();
        private static int _next;
        private static WeakTableLab _watch;

        /// Times the contents of a table were gone although its keys were in use.
        public static int Lost;

        private void Update() => Step(1);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Step(int entries)
        {
            for (int i = 0; i < Keys.Length; i++)
                if (Keys[i] != null && !Values[i].IsAlive)
                {
                    Lost++;
                    Plugin.Log.LogWarning("weak tables: the runtime dropped the contents of a table in use (" + Lost + "x)");
                    _table = new ConditionalWeakTable<object, object>();   // the old one points at freed memory
                    Array.Clear(Keys, 0, Keys.Length);
                    break;
                }
            for (int n = 0; n < entries; n++)
            {
                int i = _next++ % Keys.Length;
                if (Keys[i] != null) _table.Remove(Keys[i]);
                object value = new Leaf();
                Values[i] = new WeakReference(value);
                _table.Add(Keys[i] = new object(), value);
            }
        }

        /// Watches during normal play: one new entry a frame.
        public static string Watch()
        {
            if (_watch == null) { _watch = new GameObject("WeakTableLab").AddComponent<WeakTableLab>(); DontDestroyOnLoad(_watch.gameObject); }
            return State();
        }

        /// One incremental collection during which `n` living objects change and tables get new entries.
        public static string Change(int n)
        {
            var nodes = new Node[n];
            for (int i = 0; i < n; i++) nodes[i] = new Node();
            GC.Collect();
            int before = Lost, gc0 = GC.CollectionCount(0), steps = 0;
            var x = new object();
            while (GC.CollectionCount(0) < gc0 + 2 && steps < 4000)
            {
                GarbageCollector.CollectIncremental(1000000); steps++;
                for (int i = 0; i < n; i++) nodes[i].A = (steps & 1) == 0 ? x : nodes;
                Step(16);
            }
            GC.KeepAlive(nodes);
            return "changed " + n + ", steps " + steps + ", collections " + (GC.CollectionCount(0) - gc0) + ", lost " + (Lost - before);
        }

        private sealed class Other { public object Next; }

        /// What a fix sees afterwards: the bug on a table of its own, new objects in the freed memory, then every note read again.
        public static string Symptom(int n)
        {
            var table = new ConditionalWeakTable<object, Leaf>(); var keys = new System.Collections.Generic.List<object>();
            var nodes = new Node[n];
            for (int i = 0; i < n; i++) nodes[i] = new Node();
            GC.Collect();
            var others = new System.Collections.Generic.List<Other>(); int full = n / 4;
            int gc0 = GC.CollectionCount(0);
            for (int steps = 0; GC.CollectionCount(0) < gc0 + 2 && steps < 4000; steps++)
            {
                GarbageCollector.CollectIncremental(1000000);
                for (int i = 0; i < n; i++) nodes[i].A = nodes;
                for (int i = 0; i < 256; i++) others.Add(new Other());   // these take freed memory first
                for (int i = 0; i < 64; i++) { var k = new object(); keys.Add(k); table.Add(k, Note(k)); }
            }
            for (int i = 0; i < full; i++) others.Add(new Other());   // nothing but these in the freed memory
            int fine = 0, wrong = 0, missing = 0; string error = null; int errors = 0;
            foreach (var k in keys)
                try { if (!table.TryGetValue(k, out var v)) missing++; else if (v.Next == k) fine++; else wrong++; }
                catch (InvalidCastException e) { errors++; error = error ?? e.ToString().Replace("\n", " / "); }
            GC.KeepAlive(nodes); GC.KeepAlive(others);
            return keys.Count + " notes: fine " + fine + ", another object's " + wrong + ", missing " + missing + ", errors " + errors + " | " + error;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Leaf Note(object key) => new Leaf { Next = key };

        public static string Grow()
        {
            long m = GC.GetTotalMemory(false);
            Fixes.WeakTableGuard.Grow();
            return "grown in " + Fixes.WeakTableGuard.GrowMs.ToString("F0") + " ms, heap " + (m >> 20) + " -> " + (GC.GetTotalMemory(true) >> 20) + " MB";
        }

        public static string State() => "lost " + Lost + ", collections " + GC.CollectionCount(0) + ", heap " + (GC.GetTotalMemory(false) >> 20) + " MB";
    }
}
