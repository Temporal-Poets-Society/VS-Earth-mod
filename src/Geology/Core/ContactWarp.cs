using System;

namespace EarthMap.Core
{
    /// <summary>
    /// The contact warp: a world column is displaced before its rock is looked up, so contacts between rocks run in coherent
    /// irregular lobes and whole stratigraphic columns share a profile. Chosen per rules version by
    /// <see cref="GeologyVersion"/>; each is frozen with the worlds made by it.
    /// </summary>
    public abstract class ContactWarp
    {
        // Frozen octaves keep existing worlds' contact shapes.
        const int WiggleMinimumScale = 32, WiggleFineXSalt = 781, WiggleCoarseXSalt = 913, WiggleFineZSalt = 1193, WiggleCoarseZSalt = 1583;
        const double WiggleWidthScale = .6, WiggleFineWeight = .65, WiggleCoarseWeight = .35, WiggleCoarseScale = 2.7;
        const int LowMinimumScale = 64, LowXSalt = 2141, LowZSalt = 2683, LowOffsetXSalt = 2909, LowOffsetZSalt = 3191;
        const double LowLatticeScale = .57, LowOffsetXX = .37, LowOffsetXZ = .71, LowOffsetZX = .53, LowOffsetZZ = .19, LowPrimaryWeight = .7, LowOffsetWeight = .3;
        /// <summary>The world position whose rock this column takes.</summary>
        public abstract (double X, double Z) At(double x, double z);

        /// <summary>The saved contact half-width's limits (EarthParams.GeologyTransitionBlocks): 0 to 512 blocks.</summary>
        public static bool IsValidWidth(double width) => double.IsFinite(width) && width >= 0 && width <= 512;

        /// <summary>The warp's wiggle, rules 1's (0.12) and part of rules 2's (<see cref="RulesTwo"/>): two octaves of value
        /// noise, the coarser 2.7 times the finer's scale, at least 32 blocks and 0.6 of the width; frozen.</summary>
        public static (double X, double Z) RulesOne(double x, double z, long seed, double width)
        {
            if (!IsValidWidth(width)) throw new ArgumentOutOfRangeException(nameof(width));
            if (width == 0) return (x, z);
            double scale = Math.Max(WiggleMinimumScale, width * WiggleWidthScale);
            double dx = (WiggleFineWeight * StableHash.Noise(x / scale, z / scale, seed, WiggleFineXSalt) + WiggleCoarseWeight * StableHash.Noise(x / (scale * WiggleCoarseScale), z / (scale * WiggleCoarseScale), seed, WiggleCoarseXSalt)) * 2 - 1;
            double dz = (WiggleFineWeight * StableHash.Noise(x / scale, z / scale, seed, WiggleFineZSalt) + WiggleCoarseWeight * StableHash.Noise(x / (scale * WiggleCoarseScale), z / (scale * WiggleCoarseScale), seed, WiggleCoarseZSalt)) * 2 - 1;
            return (x + dx * width, z + dz * width);
        }

        /// <summary>
        /// Rules 2's warp: rules 1's wiggle plus a low-frequency octave at the scale of the 0.5° source cells, which bends whole
        /// contacts so the source grid does not show. Continuous and deterministic.
        /// </summary>
        public static (double X, double Z) RulesTwo(double x, double z, long seed, double width, double cellBlocks, double lowWavelengthCells, double lowAmplitudeCells)
        {
            var w = width > 0 ? RulesOne(x, z, seed, width) : (x, z);
            if (!(cellBlocks > 0) || !(lowAmplitudeCells > 0)) return w;
            double scale = Math.Max(LowMinimumScale, lowWavelengthCells * cellBlocks), amplitude = lowAmplitudeCells * cellBlocks;
            double dx = StableHash.Noise(x / scale, z / scale, seed, LowXSalt) * 2 - 1;
            double dz = StableHash.Noise(x / scale, z / scale, seed, LowZSalt) * 2 - 1;
            // a second, offset lattice removes the residual lattice-aligned anisotropy of value noise
            dx = LowPrimaryWeight * dx + LowOffsetWeight * (StableHash.Noise(x / (scale * LowLatticeScale) + LowOffsetXX, z / (scale * LowLatticeScale) + LowOffsetXZ, seed, LowOffsetXSalt) * 2 - 1);
            dz = LowPrimaryWeight * dz + LowOffsetWeight * (StableHash.Noise(x / (scale * LowLatticeScale) + LowOffsetZX, z / (scale * LowLatticeScale) + LowOffsetZZ, seed, LowOffsetZSalt) * 2 - 1);
            return (w.Item1 + dx * amplitude, w.Item2 + dz * amplitude);
        }
    }

    /// <summary>Rules 2 and later: <see cref="ContactWarp.RulesTwo"/> with the rules' low octave; rules 4 gives it the 30″
    /// cell's width and scale (<see cref="GeologyVersion.Warp"/>).</summary>
    public sealed class WarpRulesTwo : ContactWarp
    {
        readonly long seed;
        readonly double width, cellBlocks, wavelength, amplitude;
        public WarpRulesTwo(long seed, double width, double cellBlocks, double lowWavelengthCells, double lowAmplitudeCells)
        { this.seed = seed; this.width = width; this.cellBlocks = cellBlocks; wavelength = lowWavelengthCells; amplitude = lowAmplitudeCells; }
        public override (double X, double Z) At(double x, double z) => RulesTwo(x, z, seed, width, cellBlocks, wavelength, amplitude);
    }
}
