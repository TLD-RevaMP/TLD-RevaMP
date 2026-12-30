using System;
using TLDRevamp.Fixes;

static class AsyncTerrainLimitsTest
{
    private static int _failed;
    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) _failed++;
    }
    private static int Main()
    {
        Check("a 4-thread processor builds 1 tile at once", AsyncTerrainLimits.AutoInFlight(4) == 1);
        Check("1 and 2 threads still build 1", AsyncTerrainLimits.AutoInFlight(1) == 1 && AsyncTerrainLimits.AutoInFlight(2) == 1);
        Check("8 threads build 2", AsyncTerrainLimits.AutoInFlight(8) == 2);
        Check("12 threads build 3", AsyncTerrainLimits.AutoInFlight(12) == 3);
        Check("16 threads build 4", AsyncTerrainLimits.AutoInFlight(16) == 4);
        Check("24 threads (a 3900X) keep 4, as before", AsyncTerrainLimits.AutoInFlight(24) == 4);
        Check("64 threads stay at 4", AsyncTerrainLimits.AutoInFlight(64) == 4);
        Check("0 or a bad count builds 1", AsyncTerrainLimits.AutoInFlight(0) == 1 && AsyncTerrainLimits.AutoInFlight(-3) == 1);
        Check("a number set wins over the automatic one", AsyncTerrainLimits.InFlight(4, 4) == 4 && AsyncTerrainLimits.InFlight(2, 24) == 2);
        Check("0 set means automatic", AsyncTerrainLimits.InFlight(0, 4) == 1 && AsyncTerrainLimits.InFlight(0, 24) == 4);
        Check("while loading: all threads but one, 2 to 12", AsyncTerrainLimits.WhileLoading(4) == 3 && AsyncTerrainLimits.WhileLoading(1) == 2 && AsyncTerrainLimits.WhileLoading(24) == 12);
        Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
