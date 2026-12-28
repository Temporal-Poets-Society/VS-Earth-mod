using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EarthMap.Core
{
    /// <summary>
    /// One chunk's 1024 columns packed, typically to a sixth of their size (with nothing to gain, the size they have), and each
    /// given back bit for bit. A column is read as 30 numbers of 4 bytes.
    /// Most of them are the same all over a chunk (no river, no ice), or follow its rows or its columns alone (latitude, longitude),
    /// so each is kept as 1, 32 or 1024 values. It knows nothing of the column's fields: a new one is kept like the rest.
    /// Never changed once made, so any thread may read it.
    /// </summary>
    public sealed class PackedColumns
    {
        const int Side = 32, Area = Side * Side;
        static readonly int Words = Unsafe.SizeOf<TerrainModel.Column>() / sizeof(int);

        readonly int[] values;
        // where each number's values start, and how far apart those of neighbouring columns lie along x and z
        readonly ushort[] start;
        readonly byte[] alongX, alongZ;

        /// <summary>What it holds, about.</summary>
        public long Bytes => values.Length * sizeof(int) + Words * 4 + 120;

        /// <param name="columns">a chunk's columns, row by row (z outer).</param>
        public PackedColumns(TerrainModel.Column[] columns)
        {
            if (columns.Length != Area) throw new ArgumentException("a chunk has " + Area + " columns", nameof(columns));
            var from = MemoryMarshal.Cast<TerrainModel.Column, int>(columns);
            start = new ushort[Words]; alongX = new byte[Words]; alongZ = new byte[Words];
            int n = 0;
            for (int w = 0; w < Words; w++)
            {
                bool sameAlongX = true, sameAlongZ = true;
                for (int i = 0; i < Area && (sameAlongX || sameAlongZ); i++)
                {
                    int v = from[i * Words + w];
                    sameAlongX &= v == from[(i & ~(Side - 1)) * Words + w];
                    sameAlongZ &= v == from[(i & (Side - 1)) * Words + w];
                }
                int width = sameAlongX ? 1 : Side, height = sameAlongZ ? 1 : Side;
                start[w] = (ushort)n;
                alongX[w] = (byte)(width == 1 ? 0 : 1);
                alongZ[w] = (byte)(height == 1 ? 0 : width);
                n += width * height;
            }
            values = new int[n];
            n = 0;
            for (int w = 0; w < Words; w++)
            {
                int width = alongX[w] == 0 ? 1 : Side, height = alongZ[w] == 0 ? 1 : Side;
                for (int z = 0; z < height; z++)
                    for (int x = 0; x < width; x++) values[n++] = from[(z * Side + x) * Words + w];
            }
        }

        /// <summary>The column at (x, z) in the chunk, 0 to 31 each.</summary>
        public TerrainModel.Column At(int x, int z)
        {
            TerrainModel.Column column = default;
            var to = MemoryMarshal.Cast<TerrainModel.Column, int>(MemoryMarshal.CreateSpan(ref column, 1));
            for (int w = 0; w < to.Length; w++) to[w] = values[start[w] + x * alongX[w] + z * alongZ[w]];
            return column;
        }
    }
}
