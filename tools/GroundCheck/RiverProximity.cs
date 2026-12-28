using System;
using System.Collections.Generic;
using EarthMap.Core;

namespace GroundCheck
{
    /// <summary>
    /// The nearest river to a place in real units (ground columns 3, phase 2: height above the river): Earth's river reaches
    /// (rivers.bin, <see cref="RiverReach"/>: courses in latitude and longitude, the water level at each vertex and the
    /// discharge) in a grid of 0.05° buckets. A query gives the distance to the nearest stretch, the water level there
    /// (interpolated along it) and its discharge, so a place's height above the river is its own height less that level.
    /// Independent of a world's geometry. GroundCheck's only (points.csv's river columns): height above Earth's rivers
    /// (20 m³/s and more) gave the wells little to measure (docs/research/ground-rules-3-phase2).
    /// </summary>
    public sealed class RiverProximity
    {
        const double Cell = 0.05;
        readonly List<RiverReach> reaches;
        readonly Dictionary<long, List<(int Reach, int Vertex)>> buckets = new();

        public readonly struct Hit
        {
            /// <summary>Distance to the river's course (m), its water level there (m) and discharge (m³/s).</summary>
            public readonly double Metres, Level, Q;
            public Hit(double metres, double level, double q) { Metres = metres; Level = level; Q = q; }
        }

        /// <param name="minQ">Reaches carrying less are left out (m³/s).</param>
        public RiverProximity(List<RiverReach> reaches, double minQ = 0)
        {
            this.reaches = reaches ?? throw new ArgumentNullException(nameof(reaches));
            for (int r = 0; r < reaches.Count; r++)
            {
                var rr = reaches[r];
                if (rr.Q < minQ || rr.Lon == null || rr.Level == null || rr.Lon.Length < 2) continue;
                for (int i = 0; i + 1 < rr.Lon.Length; i++)
                {
                    // every bucket the stretch's box touches
                    double w = Math.Min(rr.Lon[i], rr.Lon[i + 1]), e = Math.Max(rr.Lon[i], rr.Lon[i + 1]);
                    double s = Math.Min(rr.Lat[i], rr.Lat[i + 1]), n = Math.Max(rr.Lat[i], rr.Lat[i + 1]);
                    if (e - w > 1 || n - s > 1) continue; // a stretch across the date line or broken: skipped
                    for (int bx = (int)Math.Floor(w / Cell); bx <= (int)Math.Floor(e / Cell); bx++)
                        for (int by = (int)Math.Floor(s / Cell); by <= (int)Math.Floor(n / Cell); by++)
                        {
                            long key = Key(bx, by);
                            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<(int, int)>(4);
                            list.Add((r, i));
                        }
                }
            }
        }

        static long Key(int bx, int by) => ((long)bx << 32) ^ (uint)by;

        /// <summary>The nearest river course within <paramref name="maxMetres"/>; false when none is that near.</summary>
        public bool Nearest(double lat, double lon, double maxMetres, out Hit hit)
        {
            hit = default;
            double kx = 111320 * Math.Cos(lat * Math.PI / 180), ky = 110574;
            int rx = (int)Math.Ceiling(maxMetres / Math.Max(1, kx) / Cell), ry = (int)Math.Ceiling(maxMetres / ky / Cell);
            int cx = (int)Math.Floor(lon / Cell), cy = (int)Math.Floor(lat / Cell);
            double best = maxMetres * maxMetres;
            bool found = false;
            for (int bx = cx - rx; bx <= cx + rx; bx++)
                for (int by = cy - ry; by <= cy + ry; by++)
                {
                    if (!buckets.TryGetValue(Key(bx, by), out var list)) continue;
                    foreach (var (r, i) in list)
                    {
                        var rr = reaches[r];
                        double ax = (rr.Lon[i] - lon) * kx, ay = (rr.Lat[i] - lat) * ky;
                        double bxm = (rr.Lon[i + 1] - lon) * kx, bym = (rr.Lat[i + 1] - lat) * ky;
                        double dx = bxm - ax, dy = bym - ay, len = dx * dx + dy * dy;
                        double t = len > 0 ? Math.Clamp(-(ax * dx + ay * dy) / len, 0, 1) : 0;
                        double px = ax + t * dx, py = ay + t * dy, d2 = px * px + py * py;
                        if (d2 >= best) continue;
                        best = d2; found = true;
                        hit = new Hit(0, rr.Level[i] + t * (rr.Level[i + 1] - rr.Level[i]), rr.Q);
                    }
                }
            if (found) hit = new Hit(Math.Sqrt(best), hit.Level, hit.Q);
            return found;
        }
    }
}
