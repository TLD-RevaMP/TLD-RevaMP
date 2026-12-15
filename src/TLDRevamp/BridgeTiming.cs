namespace TLDRevamp
{
    /// Optional developer work measured alongside the player frame timings.
    internal static class BridgeTiming
    {
        internal static double LastPumpMs, MaxPumpMs, TotalPumpMs;
        /// When the main thread last took the bridge's commands (Stopwatch ticks, readable off the main thread), and how
        /// often the developer runner had to stand in for a Runner that didn't tick.
        internal static long LastPumpAt, StandInPumps;
    }
}
