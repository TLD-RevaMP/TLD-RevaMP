using System;
using TLDRevamp.Fixes;

/// How long a loading world is held: as long as something still comes, never past the limit.
static class LoadWaitTest
{
    static int checks;
    static void Check(string name, bool ok) { checks++; if (!ok) { Console.WriteLine("FAIL LoadWait: " + name); Environment.Exit(1); } }
    static int Main()
    {
        var w = new LoadWait();
        bool gave = false; for (float t = 0; t < 60; t += .25f) gave |= w.GiveUp(t, 0, 1000 - (int)t, true, 30);
        Check("a slow world that keeps coming is waited for past the old 30 s", !gave);
        w.Reset(); Check("the same count is no progress, but not given up at once", !w.GiveUp(100, 100, 5, true, 30) && !w.GiveUp(109, 100, 5, true, 30));
        Check("given up StallS after the last change", w.GiveUp(110.5f, 100, 5, true, 30));
        w.Reset(); w.GiveUp(0, 0, 5, true, 30); w.GiveUp(9, 0, 4, true, 30);
        Check("a change starts the wait anew", !w.GiveUp(18, 0, 4, true, 30) && w.GiveUp(19.5f, 0, 4, true, 30));
        Check("more to do is a change too", !w.GiveUp(20, 0, 9, true, 30));
        w.Reset(); gave = false; float at = 0; for (float t = 0; t < 200 && !gave; t += .25f) { gave = w.GiveUp(t, 0, (int)(t * 4), true, 30); at = t; }
        Check("never past MaxS", gave && at > LoadWait.MaxS - 1 && at < LoadWait.MaxS + 1);
        w.Reset(); Check("without the picture: the old limit", !w.GiveUp(29, 0, 1, false, 30) && w.GiveUp(30.5f, 0, 2, false, 30));
        Console.WriteLine("PASS LoadWait: " + checks + " checks"); return 0;
    }
}
