using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    public sealed class RoadMapRead
    {
        // Texel size in blocks; straightening shifts roads by at most about two such texels.
        public const double LaidUpTo = 16;
        // Minimum sampling spacing in blocks.
        public const double MinStep = 0.5;

        /// <summary>Ground column: solid top, water top (-1 if absent), and surface glacier ice.</summary>
        public delegate (int Top, int WaterTop, bool Ice) GroundAt(int x, int z);

        readonly RoadCourses courses;
        readonly RoadBridges bridges;
        readonly GroundAt ground;
        readonly Func<int> missedReads;
        readonly int fordDepth;

        // Use separate course and bridge caches so map threads cannot affect generation.
        public RoadMapRead(RoadCourses courses, RoadBridges bridges, GroundAt ground, Func<int> missedReads = null)
        {
            this.courses = courses;
            this.bridges = bridges;
            this.ground = ground;
            this.missedReads = missedReads ?? (() => FineElevation.MissedReads);
            fordDepth = courses.Rules.FordDepth;
        }

        /// <summary>Visible roads as six numbers per segment; texel is in blocks.</summary>
        public double[] Segments(double x0, double z0, double x1, double z1, double texel)
        {
            if (!(texel > 0) || double.IsInfinity(texel)) texel = 2 * MinStep;
            // Recorded courses avoid laying out hundreds of tiles and falsely clipping roads moved off shores.
            if (texel > LaidUpTo) return courses.MapSegments(x0, z0, x1, z1);
            int before = missedReads();
            var raw = courses.LaidSegments(x0, z0, x1, z1);
            double step = Math.Max(MinStep, texel / 2);
            var found = new List<double>(raw.Length);
            var near = new Dictionary<(int, int), List<RoadBridges.Bridge>>();
            for (int i = 0; i < raw.Length; i += 6)
            {
                double ax = raw[i], az = raw[i + 1], dx = raw[i + 2] - ax, dz = raw[i + 3] - az, len = Math.Sqrt(dx * dx + dz * dz);
                int across = (int)Math.Floor(raw[i + 4]);
                double nx = len > 0 ? -dz / len : 0, nz = len > 0 ? dx / len : 0;
                int n = Math.Max(1, (int)Math.Ceiling(len / step));
                int from = 0;
                for (int k = 0; k < n; k++)
                {
                    double px = ax + dx * (k + 0.5) / n, pz = az + dz * (k + 0.5) / n;
                    bool laid = false;
                    for (int o = -across; o <= across && !laid; o++) laid = !Unlaid(px + o * nx, pz + o * nz, near);
                    if (laid) continue;
                    Part(found, raw, i, from, k, n);
                    from = k + 1;
                }
                Part(found, raw, i, from, n, n);
            }
            // Retry layouts built from fallback heights when finer terrain becomes available.
            if (missedReads() != before)
            {
                courses.Forget(x0, z0, x1, z1);
                bridges.Forget(x0, z0, x1, z1);
            }
            return found.ToArray();
        }

        static void Part(List<double> found, double[] raw, int i, int a, int b, int n)
        {
            if (b <= a) return;
            if (a == 0 && b == n)
            {
                for (int k = 0; k < 6; k++) found.Add(raw[i + k]);
                return;
            }
            double dx = raw[i + 2] - raw[i], dz = raw[i + 3] - raw[i + 1];
            found.Add(raw[i] + dx * a / n); found.Add(raw[i + 1] + dz * a / n);
            found.Add(raw[i] + dx * b / n); found.Add(raw[i + 1] + dz * b / n);
            found.Add(raw[i + 4]); found.Add(raw[i + 5]);
        }

        bool Unlaid(double x, double z, Dictionary<(int, int), List<RoadBridges.Bridge>> near)
        {
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            var (top, water, ice) = ground(bx, bz);
            if (!ice && water - top <= fordDepth) return false;
            var key = (bx & ~31, bz & ~31);
            if (!near.TryGetValue(key, out var list)) near[key] = list = bridges.Near(key.Item1, key.Item2);
            foreach (var b in list)
            {
                int k = RoadBridges.At(b, bx + 0.5, bz + 0.5, out bool outer, out _, out _);
                // On ice only the bridge's own blocks stand: the road is not laid on ice, a bridge column is (EA-0292).
                if (k >= 0 && (!ice || RoadBridges.Plan(b, k, outer, top, water > top).TopY >= 0)) return false;
            }
            return true;
        }
    }
}
