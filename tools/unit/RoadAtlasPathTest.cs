using System;
using System.Collections.Generic;
using TLDRevamp.WorldGen;

// Offline unit test of the road atlas's course of a road link (RoadAtlasPath): against a transcription of the game's own
// builder (roadGenScript.roadClass.Generate + PointOnRoad, decompiled from the frozen beta) on flat ground, where the
// game's 3D steps are the atlas's flat ones, so the two must agree point for point.
// dotnet run --project tools/unit/RoadAtlasPathTest.csproj
static class RoadAtlasPathTest
{
    static int checks, fails;
    static void Check(string name, bool ok)
    {
        checks++;
        if (!ok) { fails++; Console.WriteLine("FAIL " + name); } else Console.WriteLine("PASS " + name);
    }

    // a smooth stand-in for NoiseS3D.Noise(x, y) in [-1, 1]
    static double Noise(double x, double y) => Math.Sin(x * 2.1 + 0.3) * Math.Cos(y * 1.7 - 0.2) * 0.8 + Math.Sin(x * 5.3 - y * 4.1) * 0.2;

    // ------------------------------------------------------------------ the game's code, transcribed with y = 0
    struct V
    {
        public double x, y, z;
        public V(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static V operator +(V a, V b) => new V(a.x + b.x, a.y + b.y, a.z + b.z);
        public static V operator -(V a, V b) => new V(a.x - b.x, a.y - b.y, a.z - b.z);
        public static V operator *(V a, double d) => new V(a.x * d, a.y * d, a.z * d);
        public static V operator /(V a, double d) => new V(a.x / d, a.y / d, a.z / d);
        public double magnitude => Math.Sqrt(x * x + y * y + z * z);
        public V normalized { get { double m = magnitude; return m > 9.99999974737875E-06 ? this / m : new V(0, 0, 0); } }
        public static double Dot(V a, V b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static V Project(V v, V n) { double d = Dot(n, n); return d < 1.40129846432482E-45 ? new V(0, 0, 0) : n * Dot(v, n) / d; }
        public static V Cross(V l, V r) => new V(l.y * r.z - l.z * r.y, l.z * r.x - l.x * r.z, l.x * r.y - l.y * r.x);
    }
    static double InverseLerp(double a, double b, double v) => RoadAtlasPath.InverseLerp(a, b, v);
    static double Sine01(double v) => Math.Sin(1.5707965 * (v * 2.0 - 1.0)) * 0.5 + 0.5;

    static V PointOnRoad(V pos, V pos2, V _pos)
    {
        int octaves = 2; double persistence = 0.5, lacunarity = 2.0, ampl = 400.0, freq = 2000.0, mmin = 0.1, mmax = 0.25;
        V rhs = pos2 - pos; rhs.y = 0.0;
        V normalized = rhs.normalized;
        V vector4 = _pos - pos; vector4.y = 0.0;
        V vector3d = V.Project(vector4, normalized);
        V vector3d2;
        if (V.Dot(vector3d, rhs) < 0.0) vector3d2 = pos;
        else vector3d2 = !(vector3d.magnitude > rhs.magnitude) ? pos + vector3d : pos2;
        double num = 0.0, num2 = 1.0, num3 = 1.0;
        for (int i = 0; i <= octaves; i++) { num += Noise(vector3d2.x / freq * num3, vector3d2.z / freq * num3) * ampl * num2; num2 *= persistence; num3 *= lacunarity; }
        double num4;
        if (V.Dot(vector3d, rhs) < 0.0) num4 = 0.0;
        else num4 = !(vector3d.magnitude > rhs.magnitude) ? InverseLerp(0.0, rhs.magnitude, vector3d.magnitude) : 1.0;
        vector3d2 += V.Cross(normalized, new V(0, 1, 0)) * num * Sine01(InverseLerp(mmin, mmax, 0.5 - Math.Abs(num4 - 0.5)));
        vector3d2.y = _pos.y;
        return vector3d2;
    }

    static List<List<V>> Generate(V pos, V pos2)
    {
        var elements = new List<List<V>>();
        V vector3d = pos2 - pos; vector3d.y = 0.0;
        V normalized = vector3d.normalized; double magnitude = vector3d.magnitude;
        V vector3d2 = pos; double num = 10.0; V vector3d3 = normalized * num;
        elements.Add(new List<V>());
        elements[elements.Count - 1].Add(vector3d2);
        for (int i = 0; i < 1000000; i++)
        {
            bool flag = false;
            V vector3d4 = vector3d2;
            vector3d2 = vector3d4 + vector3d3;
            vector3d2 = PointOnRoad(pos, pos2, vector3d2);
            vector3d2 = vector3d4 + (vector3d2 - vector3d4).normalized * num;
            V vector3d5 = vector3d2 - pos; vector3d5.y = 0.0;
            double magnitude2 = vector3d5.magnitude;
            if (magnitude2 >= magnitude - num * 2.0) { vector3d2 = pos2; elements[elements.Count - 1].Add(vector3d2); break; }
            if (elements[elements.Count - 1].Count >= 10) { flag = true; elements[elements.Count - 1].Add(vector3d2); elements.Add(new List<V>()); }
            elements[elements.Count - 1].Add(vector3d2);
            if (flag) { vector3d2 += vector3d2 - vector3d4; elements[elements.Count - 1].Add(vector3d2); }
            if (magnitude2 >= magnitude) break;
        }
        return elements;
    }

    static int Main()
    {
        var n = RoadAtlasPath.Noise.Game;
        var links = new[] { (0.0, -4000.0, 120.0, 3500.0), (2500.0, 1200.0, -1800.0, 4100.0), (-3000.0, -3000.0, -2950.0, -2985.0), (100.0, 100.0, 4100.0, -2300.0), (0.0, 0.0, 0.0, 35.0) };
        foreach (var (ax, az, bx, bz) in links)
        {
            var game = Generate(new V(ax, 0, az), new V(bx, 0, bz));
            // the game's bones in order, each point once (a piece's first bone repeats the last one's end)
            var bones = new List<double>();
            foreach (var el in game)
                foreach (var b in el)
                {
                    int c = bones.Count;
                    if (c >= 2 && bones[c - 2] == b.x && bones[c - 1] == b.z) continue;
                    bones.Add(b.x); bones.Add(b.z);
                }
            var mine = RoadAtlasPath.Follow(ax, az, bx, bz, n, Noise, out double len);
            bool same = mine.Length == bones.Count;
            double worst = 0;
            for (int i = 0; same && i < mine.Length; i++) worst = Math.Max(worst, Math.Abs(mine[i] - bones[i]));
            string name = $"link {ax},{az} -> {bx},{bz}";
            Check(name + ": the game's points, the same count (" + bones.Count / 2 + " vs " + mine.Length / 2 + ")", same);
            Check(name + ": each within 1 mm of the game's (worst " + worst.ToString("E1") + " m)", same && worst < 1e-3);
            Check(name + ": starts on the first dot, ends on the second", mine[0] == ax && mine[1] == az && mine[mine.Length - 2] == bx && mine[mine.Length - 1] == bz);
            double straight = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            Check(name + ": length at least the straight distance (" + len.ToString("F0") + " >= " + straight.ToString("F0") + ")", len >= straight - 1e-6);
            // steps: 10 m, except the last (to the dot) and the straight extension's start
            bool steps = true;
            for (int i = 2; i + 3 < mine.Length; i += 2)
            {
                double d = Math.Sqrt(Math.Pow(mine[i] - mine[i - 2], 2) + Math.Pow(mine[i + 1] - mine[i - 1], 2));
                if (d > 10.0 + 1e-6) steps = false;
            }
            Check(name + ": no step longer than 10 m before the last", steps);
            var thin = RoadAtlasPath.Thin(mine, 15.0);
            double off = 0;
            for (int i = 0; i < mine.Length; i += 2)
            {
                double best = double.MaxValue;
                for (int k = 2; k < thin.Length; k += 2) best = Math.Min(best, RoadAtlasPath.SegDist2(mine[i], mine[i + 1], thin[k - 2], thin[k - 1], thin[k], thin[k + 1]));
                if (thin.Length == 2) best = 0;
                off = Math.Max(off, Math.Sqrt(best));
            }
            Check(name + $": thinned to {thin.Length / 2} of {mine.Length / 2} points, all within 15 m (worst {off:F1} m)", off <= 15.0 + 1e-6 && thin[0] == ax && thin[thin.Length - 1] == bz);
        }
        var bend = RoadAtlasPath.Follow(0, 0, 0, 8000, n, Noise, out _);
        double maxOff = 0;
        for (int i = 0; i < bend.Length; i += 2) maxOff = Math.Max(maxOff, Math.Abs(bend[i]));
        Check($"the noise pushes the road sideways, at most 700 m (here {maxOff:F0} m)", maxOff > 50 && maxOff < 700);
        Console.WriteLine($"{checks - fails}/{checks} passed");
        return fails == 0 ? 0 : 1;
    }
}
