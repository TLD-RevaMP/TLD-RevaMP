using System;
using System.Collections.Generic;

namespace TLDRevamp.WorldGen
{
    /// A road link's course from its two dots, as the game's road builder lays it (roadGenScript.roadClass.Generate with
    /// PointOnRoad), on the ground plane only: no Unity, no game objects, so a worker thread can run it and a unit test
    /// can check it (tools/unit/RoadAtlasPathTest).
    ///
    /// The game steps 10 m from the first dot towards the second: each step goes to the point that far along the straight
    /// line, is pushed sideways by the generator's noise (three octaves of simplex noise at the point's projection on the
    /// line, faded in over the link's first and last 10-25 %), and is then pulled back to 10 m from the last point. Every
    /// 10 points it starts a new road piece and goes one extra step straight on. It stops within 20 m of the second dot
    /// and ends exactly on it. The game measures its steps in 3D (heights from the terrain); here they are flat, so on
    /// a slope the points sit a little farther apart along the same course (a 5 % grade: 0.1 %). With flat ground the two
    /// are the same, point for point (the unit test's transcription of the game's code).
    public static class RoadAtlasPath
    {
        /// The generator's private noise settings (roadGenScript: octaves, persistence, lacunarity, ampl, freq,
        /// startEndNoiseMarginMin/Max), read from the live generator.
        public struct Noise
        {
            public int Octaves;
            public double Persistence, Lacunarity, Ampl, Freq, MarginMin, MarginMax;
            /// The game's defaults (roadGenScript's field initialisers).
            public static Noise Game => new Noise { Octaves = 2, Persistence = 0.5, Lacunarity = 2.0, Ampl = 400.0, Freq = 2000.0, MarginMin = 0.1, MarginMax = 0.25 };
        }

        public const double StepM = 10.0;
        public const int PointsPerPiece = 10;

        /// The course from dot a to dot b, as x, z pairs (the game's bones, each point once), and its length along them.
        /// noise2 is the game's NoiseS3D.Noise(x, y).
        public static double[] Follow(double ax, double az, double bx, double bz, Noise n, Func<double, double, double> noise2, out double length)
        {
            var pts = new List<double>(256);
            double dx = bx - ax, dz = bz - az;
            double mag = Math.Sqrt(dx * dx + dz * dz);
            double nx, nz;
            if (mag > 9.99999974737875E-06) { nx = dx / mag; nz = dz / mag; } else { nx = 0; nz = 0; }
            double sx = nx * StepM, sz = nz * StepM;
            double px = ax, pz = az;
            pts.Add(px); pts.Add(pz);
            int inPiece = 1;
            for (int i = 0; i < 1000000; i++)
            {
                double lx = px, lz = pz;
                px = lx + sx; pz = lz + sz;
                OnRoad(ax, az, bx, bz, n, noise2, ref px, ref pz);
                double ex = px - lx, ez = pz - lz, el = Math.Sqrt(ex * ex + ez * ez);
                if (el > 9.99999974737875E-06) { px = lx + ex / el * StepM; pz = lz + ez / el * StepM; } else { px = lx; pz = lz; }
                double fx = px - ax, fz = pz - az;
                double from = Math.Sqrt(fx * fx + fz * fz);
                if (from >= mag - StepM * 2.0)
                {
                    pts.Add(bx); pts.Add(bz);
                    break;
                }
                bool newPiece = false;
                if (inPiece >= PointsPerPiece)
                {
                    // the point ends this piece and starts the next (the same point twice in the game's list: once here)
                    newPiece = true;
                    inPiece = 1;
                }
                pts.Add(px); pts.Add(pz);
                if (!newPiece) inPiece++;
                if (newPiece)
                {
                    // one step straight on, the start of the new piece's own course
                    px += px - lx; pz += pz - lz;
                    pts.Add(px); pts.Add(pz);
                    inPiece++;
                }
                if (from >= mag) break;
            }
            var a = pts.ToArray();
            length = Length(a);
            return a;
        }

        /// roadGenScript.PointOnRoad without heights: the point at (x, z)'s projection on the link, pushed sideways.
        public static void OnRoad(double ax, double az, double bx, double bz, Noise n, Func<double, double, double> noise2, ref double x, ref double z)
        {
            double rx = bx - ax, rz = bz - az;
            double rmag = Math.Sqrt(rx * rx + rz * rz);
            double nx, nz;
            if (rmag > 9.99999974737875E-06) { nx = rx / rmag; nz = rz / rmag; } else { nx = 0; nz = 0; }
            double vx = x - ax, vz = z - az;
            // Vector3d.Project(v, normal)
            double nn = nx * nx + nz * nz;
            double px = 0, pz = 0;
            if (nn >= 1.40129846432482E-45) { double d = (vx * nx + vz * nz) / nn; px = nx * d; pz = nz * d; }
            double pmag = Math.Sqrt(px * px + pz * pz);
            bool before = px * rx + pz * rz < 0.0;
            double qx, qz;
            if (before) { qx = ax; qz = az; }
            else if (pmag > rmag) { qx = bx; qz = bz; }
            else { qx = ax + px; qz = az + pz; }
            double sum = 0.0, amp = 1.0, fr = 1.0;
            for (int i = 0; i <= n.Octaves; i++)
            {
                sum += noise2(qx / n.Freq * fr, qz / n.Freq * fr) * n.Ampl * amp;
                amp *= n.Persistence;
                fr *= n.Lacunarity;
            }
            double t = before ? 0.0 : pmag > rmag ? 1.0 : InverseLerp(0.0, rmag, pmag);
            double fade = Sine01(InverseLerp(n.MarginMin, n.MarginMax, 0.5 - Math.Abs(t - 0.5)));
            // Vector3d.Cross(normal, up) = (-nz, 0, nx)
            x = qx + -nz * sum * fade;
            z = qz + nx * sum * fade;
        }

        /// The length of a path of x, z pairs.
        public static double Length(double[] xz)
        {
            double l = 0;
            for (int i = 2; i + 1 < xz.Length; i += 2)
            {
                double dx = xz[i] - xz[i - 2], dz = xz[i + 1] - xz[i - 1];
                l += Math.Sqrt(dx * dx + dz * dz);
            }
            return l;
        }

        /// The path with only the points it needs to stay within `tolerance` metres of the full one (Douglas-Peucker; both
        /// ends kept).
        public static double[] Thin(double[] xz, double tolerance)
        {
            int n = xz.Length / 2;
            if (n <= 2) return (double[])xz.Clone();
            var keep = new bool[n];
            keep[0] = keep[n - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, n - 1));
            double tol2 = tolerance * tolerance;
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b <= a + 1) continue;
                double best = -1; int at = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double d = SegDist2(xz[i * 2], xz[i * 2 + 1], xz[a * 2], xz[a * 2 + 1], xz[b * 2], xz[b * 2 + 1]);
                    if (d > best) { best = d; at = i; }
                }
                if (best > tol2) { keep[at] = true; stack.Push((a, at)); stack.Push((at, b)); }
            }
            var o = new List<double>();
            for (int i = 0; i < n; i++) if (keep[i]) { o.Add(xz[i * 2]); o.Add(xz[i * 2 + 1]); }
            return o.ToArray();
        }

        /// The squared distance from (px, pz) to the segment a-b.
        public static double SegDist2(double px, double pz, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 > 0 ? ((px - ax) * dx + (pz - az) * dz) / l2 : 0;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double qx = ax + dx * t - px, qz = az + dz * t - pz;
            return qx * qx + qz * qz;
        }

        /// Mathd.InverseLerp.
        public static double InverseLerp(double from, double to, double value)
        {
            if (from < to)
            {
                if (value < from) return 0.0;
                if (value > to) return 1.0;
                return (value - from) / (to - from);
            }
            if (from <= to) return 0.0;
            if (value < to) return 1.0;
            if (value > from) return 0.0;
            return 1.0 - (value - to) / (from - to);
        }

        /// mainscript.Sine01FromLinear01.
        public static double Sine01(double v) => Math.Sin(1.5707965 * (v * 2.0 - 1.0)) * 0.5 + 0.5;
    }
}
