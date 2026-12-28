using System;

namespace EarthMap.Core
{
    /// <summary>
    /// How reeds stand along fresh water (src/Reeds/README.md, decision 0136). The game tries its reed patches at random columns of a chunk, so a
    /// lake's middle got most tries and a narrow river next to none. Here the bank gets them: as many for a length of bank, whatever
    /// the water behind it.
    /// </summary>
    public static class ReedStands
    {
        public const int Side = 32;
        /// <summary>Stems tried per block of bank. Most fall beyond the bank or on each other (<see cref="OnBank"/>); what stands is
        /// measured in the page.</summary>
        public const double TriedPerBankBlock = 1;
        /// <summary>A stem stands at most this far (blocks) from fresh water, and at most this high above it.</summary>
        public const int Reach = 2, Rise = 1;
        /// <summary>No fresh water, for a reader of its surface.</summary>
        public const int None = int.MinValue;

        /// <summary>The fresh columns of a chunk that have a neighbour without fresh water.</summary>
        /// <param name="water">The fresh water's surface by column of the chunk and one round it, or <see cref="None"/>.</param>
        /// <param name="bank">Gets them, as x + 32 z.</param>
        /// <returns>How many.</returns>
        public static int Bank(ReadOnlySpan<int> water, Span<short> bank)
        {
            const int W = Side + 2;
            int n = 0;
            for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++)
                {
                    int i = (z + 1) * W + x + 1;
                    if (water[i] != None && (water[i - 1] == None || water[i + 1] == None || water[i - W] == None || water[i + W] == None)) bank[n++] = (short)(z * Side + x);
                }
            return n;
        }

        /// <summary>The chance that a stand of one patch begins at a block of bank: the kinds that live there share the bank alike, and so
        /// do a kind's patches, a big stand the more rarely.</summary>
        /// <param name="kinds">How many kinds live there.</param>
        /// <param name="patches">How many patches the kind has.</param>
        /// <param name="stems">Stems the patch tries.</param>
        public static double Begins(int kinds, int patches, double stems) => TriedPerBankBlock / (Math.Max(1, kinds) * Math.Max(1, patches) * Math.Max(1, stems));

        /// <summary>Whether a column is the water's edge: fresh water within reach, and the ground not high above it.</summary>
        /// <param name="top">The column's top, ground or water.</param>
        /// <param name="water">The fresh water's surface at a column, or <see cref="None"/>.</param>
        public static bool OnBank(int x, int z, int top, Func<int, int, int> water)
        {
            for (int dz = -Reach; dz <= Reach; dz++)
                for (int dx = -Reach; dx <= Reach; dx++)
                {
                    int y = water(x + dx, z + dz);
                    if (y != None && top <= y + Rise) return true;
                }
            return false;
        }
    }
}
