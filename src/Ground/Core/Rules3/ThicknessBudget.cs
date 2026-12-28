using System;

namespace EarthMap.Core
{
    /// <summary>Rounds the whole soil-and-cover thickness into blocks instead of rounding each layer separately.</summary>
    public static class ThicknessBudget
    {
        /// <summary>Apportions whole-column blocks by fractional thickness, preserving surface and priority layers before optional growth.</summary>
        public static int Apportion(ReadOnlySpan<double> ideal, ReadOnlySpan<double> keepMetres, int total, int maxGrow, Span<int> blocks, int surface = -1)
        {
            int n = ideal.Length;
            if (keepMetres.Length != n || blocks.Length < n) throw new ArgumentException("ideal, keepMetres and blocks differ in length");
            if (surface < -1 || surface >= n) throw new ArgumentOutOfRangeException(nameof(surface));
            double sum = 0;
            for (int i = 0; i < n; i++) { blocks[i] = 0; sum += Math.Max(0, ideal[i]); }
            int given = 0;
            if (total > 0 && sum > 0)
            {
                Span<double> rest = n <= 64 ? stackalloc double[n] : new double[n];
                for (int i = 0; i < n; i++)
                {
                    double quota = Math.Max(0, ideal[i]) * total / sum;
                    blocks[i] = (int)Math.Floor(quota);
                    rest[i] = quota - blocks[i];
                    given += blocks[i];
                }
                // the blocks left (fewer than n) to the largest remainders, the upper layer first among equals
                while (given < total)
                {
                    int best = -1;
                    for (int i = 0; i < n; i++) if (rest[i] >= 0 && (best < 0 || rest[i] > rest[best])) best = i;
                    if (best < 0) break;
                    blocks[best]++; rest[best] = -1; given++;
                }
            }
            // the ground's surface keeps its block first, outside the growth
            if (surface >= 0 && blocks[surface] == 0)
            {
                int donor = Donor(blocks[..n]);
                if (donor >= 0) blocks[donor]--; else given++;
                blocks[surface] = 1;
            }
            // layers that matter in play keep one block, the thickest first
            int grown = 0;
            while (true)
            {
                int k = -1;
                for (int i = 0; i < n; i++)
                    if (blocks[i] == 0 && keepMetres[i] > 0 && (k < 0 || keepMetres[i] > keepMetres[k])) k = i;
                if (k < 0) break;
                int donor = Donor(blocks[..n]);
                if (donor >= 0) { blocks[donor]--; blocks[k] = 1; }
                else if (grown < maxGrow) { blocks[k] = 1; grown++; given++; }
                else break;
            }
            return given;
        }

        /// <summary>The layer that gives up a block: the one holding the most, two or more (the lower among equals); -1 for none.</summary>
        static int Donor(ReadOnlySpan<int> blocks)
        {
            int donor = -1;
            for (int i = 0; i < blocks.Length; i++) if (blocks[i] >= 2 && (donor < 0 || blocks[i] >= blocks[donor])) donor = i;
            return donor;
        }

        /// <summary>Rounds the whole depth, retaining topsoil blocks and adding a cover block when its fractional depth reaches half a block.</summary>
        public static int ColumnBlocks(double idealTop, double idealEnd, int topBlocks)
        {
            int total = (int)Math.Round(idealEnd, MidpointRounding.AwayFromZero);
            int cover = Math.Max(0, total - topBlocks);
            if (cover == 0 && idealEnd - idealTop >= .5) cover = 1;
            return topBlocks + cover;
        }
    }
}
