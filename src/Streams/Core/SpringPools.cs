using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>A hot spring's pool: its middle column and its radius (blocks).</summary>
    public readonly record struct SpringPool(int X, int Z, int Radius)
    {
        public bool Overlaps(in SpringPool o) => (X - o.X) * (X - o.X) + (Z - o.Z) * (Z - o.Z) < (Radius + o.Radius) * (Radius + o.Radius);
    }

    /// <summary>
    /// Where a known hot spring's pool goes (geothermal rules 6, EA-0454). Vanilla's GenHotSprings makes no pool at all where
    /// the ground under it is steep, wet or low, which at 1:100 took seven of eight springs, all of Kusatsu's among them. So
    /// a spring whose own ground doesn't take the wide pool gets a small one on the nearest ground that does.
    /// </summary>
    public static class SpringPools
    {
        /// <summary>The wide pool's radius (blocks), as before rules 6, and the small one's: the least that keeps vanilla's
        /// rings, with about five blocks of boiling water in the middle.</summary>
        public const int WideRadius = 8, SmallRadius = 4;
        /// <summary>How far (blocks) a small pool may stand from its spring: 1.6 km at 1:100, 160 m at 1:10.</summary>
        public const int Reach = 16;
        /// <summary>What vanilla's GenHotSprings asks of the ground under a pool: less than 4 blocks of relief, all of it above
        /// sea level, and its lowest block within 88 % of the world's height.</summary>
        const int ReliefRefused = 4;
        const float HighestShare = 0.88f;

        static int Squared(int dx, int dz) => dx * dx + dz * dz;

        /// <summary>The steps from a spring to every column within <see cref="Reach"/>, nearest first, in one fixed order.</summary>
        static readonly (int X, int Z)[] steps = (from dz in Enumerable.Range(-Reach, 2 * Reach + 1) from dx in Enumerable.Range(-Reach, 2 * Reach + 1)
            where Squared(dx, dz) <= Reach * Reach orderby Squared(dx, dz), dz, dx select (dx, dz)).ToArray();

        /// <summary>The spring's pool: the wide one at the spring, else a small one at the nearest place; null: none fits.</summary>
        /// <param name="ground">The height of the ground at a column; null: water.</param>
        /// <param name="free">Whether a pool keeps off the roads and the other pools.</param>
        public static SpringPool? Place(int x, int z, Func<int, int, int?> ground, int seaLevel, int worldHeight, Func<SpringPool, bool> free)
        {
            var read = new Dictionary<(int, int), int?>();
            int? Ground(int gx, int gz) => read.TryGetValue((gx, gz), out var h) ? h : read[(gx, gz)] = ground(gx, gz);
            bool Fits(in SpringPool p) => GroundTakes(p, Ground, seaLevel, worldHeight) && free(p);
            var wide = new SpringPool(x, z, WideRadius);
            if (Fits(wide)) return wide;
            foreach (var (dx, dz) in steps)
            {
                var small = new SpringPool(x + dx, z + dz, SmallRadius);
                if (Fits(small)) return small;
            }
            return null;
        }

        /// <summary>Whether vanilla's GenHotSprings will make the pool on this ground.</summary>
        static bool GroundTakes(in SpringPool p, Func<int, int, int?> ground, int seaLevel, int worldHeight)
        {
            int low = int.MaxValue, high = int.MinValue;
            for (int dz = -p.Radius; dz <= p.Radius; dz++)
                for (int dx = -p.Radius; dx <= p.Radius; dx++)
                {
                    if (Squared(dx, dz) >= p.Radius * p.Radius) continue;
                    if (ground(p.X + dx, p.Z + dz) is not { } h) return false;
                    low = Math.Min(low, h);
                    high = Math.Max(high, h);
                    if (high - low >= ReliefRefused || low <= seaLevel) return false;
                }
            return low <= worldHeight * HighestShare;
        }
    }
}
