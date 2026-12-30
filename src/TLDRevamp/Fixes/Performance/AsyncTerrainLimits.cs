using System;

namespace TLDRevamp.Fixes
{
    /// How many terrain tiles AsyncTerrain builds at once when nobody set a number (AsyncTerrain.MaxInFlight 0): a
    /// quarter of the processor's threads, 1 to 4. Under Wine every thread runs at the same priority (a worker's lower
    /// priority is ignored), so tile jobs take turns with the game's main and render threads: on a 4-thread processor 4
    /// tiles at once kept the main thread waiting for a core ~45 % of its time at 120 km/h, 1 tile at once took the
    /// frames over 50 ms from 232 to 62 in 90 s and still kept up flying at 60 m/s (bench, 2026-12-15). Its own file
    /// (no Unity) so tools/unit/AsyncTerrainLimitsTest can check it.
    internal static class AsyncTerrainLimits
    {
        public const int MaxAuto = 4;

        public static int AutoInFlight(int processors) => Math.Max(1, Math.Min(MaxAuto, processors / 4));

        /// While the loading picture is up nobody is driving: every thread but the game's main one builds tiles.
        public static int WhileLoading(int processors) => Math.Max(2, Math.Min(12, processors - 1));

        /// The number in use: the one set (over 0) wins over the automatic one.
        public static int InFlight(int set, int processors) => set > 0 ? set : AutoInFlight(processors);
    }
}
