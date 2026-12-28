using System;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// grid-lake-depths-1.bin (decision 0126, EA-0406; tools/bake_grid_lake_depths.py): the depth (m) of each cell of the 2′
    /// grid's lakes that have an invented bed in terrain.bin, a formula of the distance to the shore that made Lake Victoria
    /// 281 m deep and Tanganyika 152. The means are published, the deepest points modelled from them. The lakes ETOPO has the
    /// floor of (Baikal, the Great Lakes) have depth 0 here. With each lake's outflow, for how deep its river makes it.
    /// Immutable, thread-safe.
    /// </summary>
    public sealed class GridLakeDepths
    {
        public const string FileName = "grid-lake-depths-1.bin";
        public const int FileVersion = 1;
        /// <summary>A cell's code is round(CodeScale ln(1 + depth in m)), a step of 3 % of the depth.</summary>
        const double CodeScale = 32;
        /// <summary>A cell's outflow code is round(FlowScale ln(1 + m³/s)).</summary>
        const double FlowScale = 20;

        readonly int width, res;
        // the cells (row * width + column), ascending, and their codes
        readonly int[] cells;
        readonly byte[] codes, flows;
        static readonly float[] Metres = ValueOfCode(CodeScale), Flow = ValueOfCode(FlowScale);

        GridLakeDepths(int width, int[] cells, byte[] codes, byte[] flows)
        {
            this.width = width;
            res = width / 360;
            this.cells = cells;
            this.codes = codes;
            this.flows = flows;
        }

        public int Count => cells.Length;

        static float[] ValueOfCode(double scale)
        {
            var d = new float[256];
            for (int i = 0; i < d.Length; i++) d[i] = (float)(Math.Exp(i / scale) - 1);
            return d;
        }

        public static GridLakeDepths Read(Stream s, int gridWidth)
        {
            byte[] file = EarthBinary.ReadAll(s);
            EarthBinary.Expect(file, "EMGD", 16, FileName);
            int version = BitConverter.ToInt32(file, 4), w = BitConverter.ToInt32(file, 8), n = BitConverter.ToInt32(file, 12);
            if (version != FileVersion || w != gridWidth || n < 0) throw new InvalidDataException(FileName + ": layout mismatch");
            byte[] b = EarthBinary.UnbrotliAll(file, 16, FileName);
            var cells = new int[n];
            int o = 0, cell = 0;
            for (int i = 0; i < n; i++) cells[i] = cell += (int)EarthBinary.ReadVarint(b, ref o);
            if (b.Length - o != 2 * n) throw new InvalidDataException(FileName + ": " + (b.Length - o) + " bytes of depths and outflows for " + n + " cells");
            return new GridLakeDepths(w, cells, b.AsSpan(o, n).ToArray(), b.AsSpan(o + n, n).ToArray());
        }

        /// <summary>The lake's depth (m) at a place, bilinear between cell centres with 0 for a cell that is not in the file, so it
        /// falls to the lake's edge; 0 away from its lakes. With the outflow (m³/s) of the lake there: the largest of the four
        /// cells round the place.</summary>
        public double At(double lat, double lon, out double outflow)
        {
            double fr = (90 - lat) * res - 0.5, fc = (lon + 180) * res - 0.5;
            int r = (int)Math.Floor(fr), c = (int)Math.Floor(fc);
            double tr = fr - r, tc = fc - c;
            int nw = Find(r, c), ne = Find(r, c + 1), sw = Find(r + 1, c), se = Find(r + 1, c + 1);
            outflow = Math.Max(Math.Max(Outflow(nw), Outflow(ne)), Math.Max(Outflow(sw), Outflow(se)));
            return (1 - tr) * ((1 - tc) * Depth(nw) + tc * Depth(ne)) + tr * ((1 - tc) * Depth(sw) + tc * Depth(se));
        }

        double Depth(int i) => i < 0 ? 0 : Metres[codes[i]];
        double Outflow(int i) => i < 0 ? 0 : Flow[flows[i]];

        /// <summary>A cell's place in the file, below 0 when it is not in it.</summary>
        int Find(int row, int col)
        {
            col %= width;
            if (col < 0) col += width;
            return row < 0 ? -1 : Array.BinarySearch(cells, row * width + col);
        }
    }
}
