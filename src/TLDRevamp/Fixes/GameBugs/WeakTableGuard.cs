using System;
using System.Runtime.CompilerServices;

namespace TLDRevamp.Fixes
{
    /// The C# runtime inside this Unity version (2022.3.12f1) can throw away the contents of a ConditionalWeakTable while its
    /// keys are still in use. RevaMP's fixes and Harmony keep per-object notes in such tables. After it happened a note is
    /// freed memory that something else reuses: InvalidCastException inside TryGetValue, or silently another object's note.
    ///
    /// Cause (Unity's own bug UUM-54316, fixed in later versions; bdwgc commit 4e9f62e37): the collector marks a table's
    /// contents in a last step, when its mark stack is empty. That step is skipped at the end of a collection that found the
    /// mark stack too small. The stack starts at 4096 entries and doubles after each such collection. With incremental
    /// collection on (this game), more changed objects than fit is enough. What is lost is what was put into a table while
    /// that collection ran: loading a world does both.
    ///
    /// The fix: make the stack large once, at start. A stack that runs over inside a FULL collection grows on another path,
    /// which does run the last step, so growing it this way loses nothing.
    ///
    /// Measured 2026-12-30: with 300,000 changed objects the notes of 64 objects were lost (TryGetValue threw, or gave another
    /// object's note); with the fix none, up to 900,000. A normal session gets close to 262144: it kept the stack at that size
    /// through three worlds, and some test sessions showed the errors. Costs 0.2 s once at start on the test machine.
    /// Dev/WeakTableLab makes the bug happen on purpose; TLDREVAMP_NO_GC_ROOM in the environment leaves this fix out.
    public static class WeakTableGuard
    {
        /// Entries the mark stack is made to hold (16 bytes each).
        public const int Room = 1 << 20;
        /// Each collection doubles the stack once or twice; when RevaMP starts it holds 131072 or 262144 entries.
        private const int Rounds = 5;
        private const int Row = 64;   // the collector splits what is longer than 128 words

        private sealed class Leaf { public object Next; }

        public static double GrowMs;

        /// Builds one structure that needs `entries` places on the mark stack at once, and collects while it is alive.
        public static void Grow(int entries = Room)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var top = Build(entries * 5 / 8);   // over half of it: the stack doubles, so it ends at `entries`
            for (int i = 0; i < Rounds; i++) GC.Collect();
            GC.KeepAlive(top);
            GrowMs = watch.Elapsed.TotalMilliseconds;
        }

        /// Rows of objects, the last of each row being the next row: the collector goes down the rows first and keeps all
        /// other objects of every row waiting on its stack.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object[] Build(int waiting)
        {
            object[] row = null;
            for (int left = waiting; left > 0; left -= Row - 1)
            {
                var r = new object[Row];
                for (int i = 0; i < Row; i++) r[i] = i == Row - 1 ? (object)row : new Leaf();
                row = r;
            }
            return row;
        }
    }
}
