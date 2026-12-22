using System;
using System.Collections.Generic;
using TLDRevamp.Net;
using UnityEngine;

/// A car driven at 90 km/h by its owner, drawn interpolated there (Smooth motion), states at 20 Hz stamped with the last
/// physics step's time (Entities.TickOwnedState), played back on another machine by the real PoseInterpolator.
/// Read from the transform (drawn 0-20 ms behind the body, varying frame by frame), the states were off their stamps and
/// the copy kept correcting (playtest 2026-12-18: "heavy lag on the car"); read from the body (OwnerPose), they agree.
static class OwnerSampleTest
{
    const double Step = 0.02, Speed = 25.0;   // physics 50 Hz, 90 km/h
    static double Truth(double t) => Speed * t + 0.6 * Math.Sin(t * 1.7);   // along x, with gentle speed changes

    struct Result { public double ErrP95Cm, ErrMaxCm, CorrMaxCm, AccelRms; }

    static Result Run(bool fromBody, int seed)
    {
        OwnerPose.FromBody = fromBody;
        var rnd = new Random(seed);
        var body = new Rigidbody { interpolation = RigidbodyInterpolation.Interpolate };
        var t = new Transform { body = body };
        var ip = new PoseInterpolator();
        var arrivals = new List<(double At, PoseInterpolator.Sample S)>();
        // the owner: uneven frames (60-144 fps), physics steps between them, a state every 50 ms
        double now = 0, fixedT = 0, sendAcc = 0;
        while (now < 12)
        {
            double dt = 0.0069 + rnd.NextDouble() * 0.0098;
            now += dt;
            while (fixedT + Step <= now) fixedT += Step;   // the steps that ran this frame
            double alpha = (now - fixedT) / Step;           // Unity draws the body between its last two steps
            body.position = new Vector3((float)Truth(fixedT), 0, 0);
            t.position = new Vector3((float)(Truth(fixedT - Step) + (Truth(fixedT) - Truth(fixedT - Step)) * alpha), 0, 0);
            sendAcc += dt;
            if (sendAcc < 0.05) continue;
            sendAcc -= 0.05;
            OwnerPose.Read(t, body, out var p, out var q);
            double v = (Truth(fixedT + 1e-4) - Truth(fixedT - 1e-4)) / 2e-4;
            var s = new PoseInterpolator.Sample { T = fixedT, Pos = new Vector3d(p.x, p.y, p.z), Rot = q, Vel = new Vector3((float)v, 0, 0) };
            arrivals.Add((now + 0.03 + rnd.NextDouble() * 0.01, s));   // 30-40 ms on the way
        }
        // the copy: 60 fps, every state added when it arrives, the shown pose against where the car really was then
        var err = new List<double>(); double corrMax = 0, accSq = 0; int accN = 0; double? lastX = null, lastV = null;
        int next = 0;
        for (double r = 0.5; r < 12; r += 1 / 60.0)
        {
            while (next < arrivals.Count && arrivals[next].At <= r) { ip.Add(arrivals[next].S, arrivals[next].At); next++; }
            if (!ip.Ready) continue;
            ip.Evaluate(r, 1 / 60f, out var shown, out _);
            if (r < 2) continue;   // the display clock settles first
            err.Add(Math.Abs(shown.x - Truth(ip.RenderTime)) * 100);
            corrMax = Math.Max(corrMax, ip.CorrCm);
            if (lastX.HasValue) { double v = (shown.x - lastX.Value) * 60; if (lastV.HasValue) { accSq += Math.Pow((v - lastV.Value) * 60, 2); accN++; } lastV = v; }
            lastX = shown.x;
        }
        err.Sort();
        OwnerPose.FromBody = true;
        return new Result { ErrP95Cm = err[(int)(err.Count * 0.95)], ErrMaxCm = err[^1], CorrMaxCm = corrMax, AccelRms = Math.Sqrt(accSq / accN) };
    }

    internal static void Run(Action<bool, string> check)
    {
        var before = Run(false, 7); var after = Run(true, 7);
        Console.WriteLine($"  owner pose from the transform: copy off by p95 {before.ErrP95Cm:F1} cm (max {before.ErrMaxCm:F1}), corrections up to {before.CorrMaxCm:F1} cm, drawn acceleration noise {before.AccelRms:F1} m/s2");
        Console.WriteLine($"  owner pose from the body:      copy off by p95 {after.ErrP95Cm:F1} cm (max {after.ErrMaxCm:F1}), corrections up to {after.CorrMaxCm:F1} cm, drawn acceleration noise {after.AccelRms:F1} m/s2");
        check(before.ErrP95Cm > 10 && before.AccelRms > 20, "read from an interpolated transform, the copy of a car at 90 km/h is off and shaking (the bug)");
        check(after.ErrP95Cm < 3 && after.AccelRms < before.AccelRms / 4, "read from the body, the copy follows the car's path");
        // a body that isn't drawn interpolated, a kinematic one, or one far from its transform: the transform, as before
        var b = new Rigidbody { position = new Vector3(1, 0, 0) }; var tr = new Transform { position = new Vector3(2, 0, 0), body = b };
        OwnerPose.Read(tr, b, out var p1, out _); check(p1.x == 2, "not interpolated: the transform");
        b.interpolation = RigidbodyInterpolation.Interpolate; b.isKinematic = true;
        OwnerPose.Read(tr, b, out var p2, out _); check(p2.x == 2, "kinematic (placed, not simulated): the transform");
        b.isKinematic = false; OwnerPose.Read(tr, b, out var p3, out _); check(p3.x == 1, "simulated and interpolated: the body");
        b.position = new Vector3(4002, 0, 0); OwnerPose.Read(tr, b, out var p4, out _); check(p4.x == 2, "a body 4 km off its transform (a shift not synced yet): the transform");
        // a car's frame read the same way: an item in its bed keeps the same place in it whatever the car's drawn phase
        var carBody = new Rigidbody { position = new Vector3(10, 0, 0), interpolation = RigidbodyInterpolation.Interpolate };
        var car = new Transform { position = new Vector3(9.6f, 0, 0), body = carBody };
        OwnerPose.InFrame(car, new Vector3(11, 0, 0), Quaternion.identity, out var lp, out _);
        check(Math.Abs(lp.x - 1) < 1e-5, "cargo in the car's frame from the car's body: 1 m forward, not 1.4 m");
    }
}
