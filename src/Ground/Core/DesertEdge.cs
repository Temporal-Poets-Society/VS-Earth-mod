using System;
using System.Collections.Concurrent;

namespace EarthMap.Core
{
    /// <summary>(EA-0482, decision 0160, desert edge rules 1) How a desert's bare ground ends. Land is bare where its dryness index is under one limit
    /// (<see cref="SoilFertility.DryLandAridity"/>), and the climate changes so evenly that this limit runs dead straight over kilometres. Here the
    /// border swings in bays, and bare ground and soil mix over a belt: holes of sand in the green land, then tufts of poor soil in the sand. A place's
    /// answer comes from the climate round it alone, not from the order in which land is made.</summary>
    public sealed class DesertEdge
    {
        /// <summary>The newest rules (EarthParams.DesertEdgeRules).</summary>
        public const int RulesVersion = 1;

        /// <summary>The border swings this many blocks to either side, in bays and coves of these sizes.</summary>
        const double Bay = 80, BaySize = 400, Cove = 45, CoveSize = 110;
        /// <summary>Bare ground and soil mix this many blocks to either side of it at the most (<see cref="FloodEdge.Mixed"/>), and the soil between gets poorer so many blocks farther in.</summary>
        const double Scatter = 80, Poorer = 20;
        const int BaySalt = 9841, CoveSalt = 9842;
        /// <summary>Blocks from the limit within which all of that lies.</summary>
        const double Reach = Bay + Cove + Scatter;
        /// <summary>No soil is taken or given farther than this from the limit, in the index. Where the climate changes fast, on a mountain's side or on a
        /// map of a small scale, bays and belts shrink with it.</summary>
        const double Most = .05;
        /// <summary>The slope is measured over this many blocks to each side, at lattice points as far apart.</summary>
        const int Step = 32, MostTiles = 16384;
        const double Flat = 1e-9;

        readonly Func<double, double, double> index;
        readonly long seed;
        readonly ConcurrentDictionary<(int, int), float[]> tiles = new();

        /// <param name="index">The dryness index of the climate at a block (<see cref="SoilFertility.Index"/>), without the green of rivers and lakes.</param>
        public DesertEdge(Func<double, double, double> index, long seed)
        {
            this.index = index ?? throw new ArgumentNullException(nameof(index));
            this.seed = seed;
        }

        /// <summary>The best soil a place has whose dryness index, with what water near it gives, is this.</summary>
        public FloodEdge.Soil SoilAt(double x, double z, double dryness)
        {
            (x, z) = (Math.Floor(x), Math.Floor(z));   // a block has one soil, whichever of its places is asked for
            double off = dryness - SoilFertility.DryLandAridity;
            if (!(Math.Abs(off) < Most)) return off < 0 ? FloodEdge.Soil.None : FloodEdge.Soil.Full;
            double blocks = off / Math.Clamp(SlopeAt(x, z), Flat, Most / Reach)
                + 2 * Bay * (StableHash.Noise(x / BaySize, z / BaySize, seed, BaySalt) - .5) + 2 * Cove * (StableHash.Noise(x / CoveSize, z / CoveSize, seed, CoveSalt) - .5);
            return FloodEdge.Mixed(x, z, blocks, Scatter, Poorer, seed);
        }

        /// <summary>How much the index changes in a block, along its steepest way.</summary>
        double SlopeAt(double x, double z)
        {
            int tx = (int)Math.Floor(x / Step), tz = (int)Math.Floor(z / Step);
            if (!tiles.TryGetValue((tx, tz), out var t))
            {
                t = new[] { Slope(tx, tz), Slope(tx + 1, tz), Slope(tx, tz + 1), Slope(tx + 1, tz + 1) };
                if (tiles.Count >= MostTiles) tiles.Clear();
                tiles[(tx, tz)] = t;
            }
            double fx = x / Step - tx, fz = z / Step - tz;
            return (t[0] * (1 - fx) + t[1] * fx) * (1 - fz) + (t[2] * (1 - fx) + t[3] * fx) * fz;
        }

        float Slope(int i, int j)
        {
            double x = i * (double)Step, z = j * (double)Step, east = index(x + Step, z) - index(x - Step, z), south = index(x, z + Step) - index(x, z - Step);
            double slope = Math.Sqrt(east * east + south * south) / (2 * Step);
            return double.IsFinite(slope) ? (float)slope : 0;
        }
    }
}
