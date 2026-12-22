using System;
using System.Collections.Generic;
using TLDRevamp.Net;

/// A joiner's mod share and the host's acceptance (ModSessionGate). The host drops a player's mod messages until it has
/// that player's Ready (MpServer.MessageModObjects); the client's ModObjects sends a share once and never again
/// (PendingByTag). Modelled here frame by frame over a reliable, in-order link: the joiner is in the session from frame 1,
/// its player stands in the world from frame 3, a mod makes an object at frame 4 (before the session starts: kept local)
/// and another when the session starts (SessionStarted), and the client's tick sends Ready at frame 12 (before the mods'
/// tick in the same frame, as Mp.Tick runs them).
static class ModShareOrderTest
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }

    sealed class Obj { public string Name; public uint Id; public bool Pending; }

    sealed class Run
    {
        public readonly List<string> HostLog = new List<string>();   // what the host did, in order
        public readonly List<Obj> Objects = new List<Obj>();
        public int StartedAt = -1;
    }

    static Run Simulate(bool joiner, bool waitForReady, int readyAt = 12, int delay = 2, int frames = 60)
    {
        var run = new Run();
        var toHost = new Queue<(int at, string msg, Obj o)>();
        var toClient = new Queue<(int at, Obj o, uint id)>();
        bool started = false, readySent = false, hostAccepted = !joiner;
        uint nextId = 1;
        void Send(int f, string msg, Obj o) { if (joiner) toHost.Enqueue((f + delay, msg, o)); else Host(f, msg, o); }
        void Host(int f, string msg, Obj o)
        {
            if (msg == "Ready") { hostAccepted = true; run.HostLog.Add("accepted"); return; }
            if (!hostAccepted) { run.HostLog.Add("dropped " + o.Name); return; }
            run.HostLog.Add("share " + o.Name);
            if (joiner) toClient.Enqueue((f + delay, o, nextId++)); else o.Id = nextId++;
        }
        void Share(int f, Obj o)
        {
            if (!started) return;                        // local for now (ModObjects.Share)
            if (o.Id != 0 || o.Pending) return;          // never twice (PendingByTag)
            o.Pending = true; Send(f, "Share", o);
        }
        for (int f = 0; f < frames; f++)
        {
            while (toHost.Count > 0 && toHost.Peek().at <= f) { var m = toHost.Dequeue(); Host(f, m.msg, m.o); }
            while (toClient.Count > 0 && toClient.Peek().at <= f) { var m = toClient.Dequeue(); m.o.Id = m.id; m.o.Pending = false; }
            bool inSession = f >= 1, hasPlayer = f >= 3;
            if (f == 4) { var o = new Obj { Name = "early" }; run.Objects.Add(o); Share(f, o); }
            // the client's tick: Ready once the world stands (Mp.Client.Tick)
            if (joiner && !readySent && f >= readyAt) { readySent = true; Send(f, "Ready", null); }
            // the mods' tick (ModObjects.Tick)
            if (!started && ModSessionGate.MayStart(inSession, hasPlayer, joiner, readySent, waitForReady))
            {
                started = true; run.StartedAt = f;
                foreach (var o in run.Objects.ToArray()) Share(f, o);          // SessionStart: what was made before
                var s = new Obj { Name = "atStart" }; run.Objects.Add(s); Share(f, s);   // a mod's SessionStarted
            }
        }
        return run;
    }

    static int Main()
    {
        // the gate itself
        Check("gate: not in a session", !ModSessionGate.MayStart(false, true, true, true, true));
        Check("gate: no player yet", !ModSessionGate.MayStart(true, false, false, false, true));
        Check("gate: the host starts with its player", ModSessionGate.MayStart(true, true, false, false, true));
        Check("gate: a joiner waits for its Ready", !ModSessionGate.MayStart(true, true, true, false, true));
        Check("gate: a joiner starts once Ready is sent", ModSessionGate.MayStart(true, true, true, true, true));
        Check("gate: switch off = the old start", ModSessionGate.MayStart(true, true, true, false, false));
        Check("reset: a session that existed is reset", ModSessionGate.ResetOnStop(true, true));
        Check("reset: hosting or joining with no session keeps what mods shared before", !ModSessionGate.ResetOnStop(false, true));
        Check("reset: switch off = the old reset", ModSessionGate.ResetOnStop(false, false));

        // the order: a joiner's shares made before the host accepted it arrive after the acceptance
        foreach (int delay in new[] { 0, 1, 2, 5 })
        {
            var on = Simulate(true, true, delay: delay);
            int acc = on.HostLog.IndexOf("accepted");
            Check($"delay {delay}: the joiner starts in the frame it sends Ready", on.StartedAt == 12);
            Check($"delay {delay}: the host accepts the joiner", acc >= 0);
            Check($"delay {delay}: nothing dropped", !on.HostLog.Exists(l => l.StartsWith("dropped")));
            Check($"delay {delay}: the early object reaches the host after the acceptance", on.HostLog.IndexOf("share early") > acc);
            Check($"delay {delay}: the object made at the start reaches the host after the acceptance", on.HostLog.IndexOf("share atStart") > acc);
            Check($"delay {delay}: each sent once", on.HostLog.FindAll(l => l.StartsWith("share")).Count == 2);
            Check($"delay {delay}: both have ids on the joiner", on.Objects.TrueForAll(o => o.Id != 0 && !o.Pending));
        }

        // before the fix (switch off): the shares go out before Ready, the host drops them, the objects stay pending for good
        var off = Simulate(true, false);
        Check("switch off: the joiner starts before Ready", off.StartedAt == 3);
        Check("switch off: the host dropped both", off.HostLog.Contains("dropped early") && off.HostLog.Contains("dropped atStart"));
        Check("switch off: both stay pending with id 0", off.Objects.TrueForAll(o => o.Id == 0 && o.Pending));

        // the host is not held back
        var host = Simulate(false, true);
        Check("host: starts with its player", host.StartedAt == 3);
        Check("host: both shared", host.Objects.TrueForAll(o => o.Id != 0));

        Console.WriteLine(fails == 0 ? "ModShareOrderTest: all passed" : $"ModShareOrderTest: {fails} failed");
        return fails == 0 ? 0 : 1;
    }
}
