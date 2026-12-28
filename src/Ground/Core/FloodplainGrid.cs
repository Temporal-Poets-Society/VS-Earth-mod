using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>Natural river-flood levels (m) on a 15-arcsecond grid, from Earth's river courses and GLO-90 heights.</summary>
    public sealed class FloodplainGrid
    {
        public const string Asset = "earth:config/floodplains.bin";
        public const int FileVersion = 1;
        public const int CellsPerDegree = 240, Block = 16;
        const string Magic = "EFP1";
        const int HeaderBytes = 20;
        public const int Cols = 360 * CellsPerDegree, Rows = 180 * CellsPerDegree;
        public const int BlockCols = Cols / Block, BlockRows = Rows / Block;
        /// <summary>Levels are stored as decimetres above this (m): the Dead Sea's shore (-430 m) to 5500 m fit.</summary>
        public const double Base = -1000;

        readonly Dictionary<int, ushort[]> blocks;

        /// <summary>The raised levels by block, filled as they are asked for (null: the levels as they were baked).</summary>
        readonly ConcurrentDictionary<int, ushort[]> raised;

        public FloodplainGrid(Dictionary<int, ushort[]> blocks) : this(blocks, false) { }
        FloodplainGrid(Dictionary<int, ushort[]> blocks, bool underTowns)
        {
            this.blocks = blocks ?? new Dictionary<int, ushort[]>();
            raised = underTowns ? new() : null;
        }

        /// <summary>How far (m) the roofs of a town, or the palms round a village, stand above the ground in GLO-90's heights: up to
        /// 17 m over the flood in the Nile delta's cities.</summary>
        public const double TownHeight = 20;
        /// <summary>A cell and those within 1.4 km of it. Ground counts as inside the flood by the share of them that is flooded: from
        /// <see cref="InsideFrom"/> on, fully where all of it is. The desert's edge has about half, so terraces beside a narrow plain stay
        /// dry.</summary>
        internal static readonly (int Row, int Col)[] Around = (from r in Enumerable.Range(-Reach, 2 * Reach + 1) from c in Enumerable.Range(-Reach, 2 * Reach + 1) where r * r + c * c <= 12 select (r, c)).ToArray();
        const int Reach = 3;
        const double InsideFrom = .85;
        /// <summary>The share round a cell without a level from which that is a gap in the flood.</summary>
        internal const double GapFrom = .75;

        /// <summary>The same flood for worlds whose heights are the roofs' (flood green rules 3): where the flood lies all round, it also
        /// covers what stands up to <see cref="TownHeight"/> above it, and the small gaps the bake left in a town's middle.</summary>
        public FloodplainGrid UnderTowns() => new(blocks, true);

        ushort[] Raise(int key)
        {
            int row0 = key / BlockCols * Block, col0 = key % BlockCols * Block;
            const int Side = Block + 2 * Reach;
            var filled = new double[Side, Side];
            for (int r = 0; r < Side; r++)
                for (int c = 0; c < Side; c++) filled[r, c] = Filled(row0 + r - Reach, col0 + c - Reach);
            var levels = new ushort[Block * Block];
            for (int i = 0; i < levels.Length; i++)
            {
                int row = i / Block + Reach, col = i % Block + Reach;
                double level = filled[row, col];
                if (double.IsNaN(level)) continue;
                double share = (double)Around.Count(a => !double.IsNaN(filled[row + a.Row, col + a.Col])) / Around.Length;
                levels[i] = Encode(level + TownHeight * Math.Clamp((share - InsideFrom) / (1 - InsideFrom), 0, 1));
            }
            return levels;
        }

        /// <summary>A cell's baked level, or in a gap the mean of those round it.</summary>
        double Filled(int row, int col)
        {
            double own = Baked(row, col);
            if (!double.IsNaN(own)) return own;
            int flooded = 0;
            double sum = 0;
            foreach (var (r, c) in Around)
            {
                double level = Baked(row + r, col + c);
                if (double.IsNaN(level)) continue;
                flooded++;
                sum += level;
            }
            return flooded > GapFrom * Around.Length ? sum / flooded : double.NaN;
        }

        public int BlockCount => blocks.Count;
        public IReadOnlyDictionary<int, ushort[]> Blocks => blocks;

        public static ushort Encode(double level) => (ushort)Math.Clamp(Math.Round((level - Base) * 10) + 1, 1, 65535);
        public static double Decode(ushort v) => v == 0 ? double.NaN : (v - 1) / 10.0 + Base;

        /// <summary>The level of a cell (row from the north, column from 180° W), NaN where no flood reaches.</summary>
        public double CellLevel(int row, int col)
        {
            if (raised == null) return Baked(row, col);
            if (row < 0 || row >= Rows) return double.NaN;
            col = (col % Cols + Cols) % Cols;
            int key = row / Block * BlockCols + col / Block;
            // (Around, no gap fills a whole block, so a block without levels stays dry)
            return blocks.ContainsKey(key) ? Decode(raised.GetOrAdd(key, Raise)[row % Block * Block + col % Block]) : double.NaN;
        }

        double Baked(int row, int col)
        {
            if (row < 0 || row >= Rows) return double.NaN;
            col = (col % Cols + Cols) % Cols;
            return blocks.TryGetValue(row / Block * BlockCols + col / Block, out var b) ? Decode(b[row % Block * Block + col % Block]) : double.NaN;
        }

        /// <summary>Bilinear flood level (m); missing corners use the mean of flooded corners, NaN if all are missing.</summary>
        public double Level(double lat, double lon)
        {
            double fy = (90 - lat) * CellsPerDegree - .5, fx = (lon + 180) * CellsPerDegree - .5;
            int r = (int)Math.Floor(fy), c = (int)Math.Floor(fx);
            double ty = fy - r, tx = fx - c;
            double a = CellLevel(r, c), b = CellLevel(r, c + 1), d = CellLevel(r + 1, c), e = CellLevel(r + 1, c + 1);
            int n = 0;
            double sum = 0;
            if (!double.IsNaN(a)) { sum += a; n++; }
            if (!double.IsNaN(b)) { sum += b; n++; }
            if (!double.IsNaN(d)) { sum += d; n++; }
            if (!double.IsNaN(e)) { sum += e; n++; }
            if (n == 0) return double.NaN;
            if (n < 4)
            {
                double m = sum / n;
                if (double.IsNaN(a)) a = m;
                if (double.IsNaN(b)) b = m;
                if (double.IsNaN(d)) d = m;
                if (double.IsNaN(e)) e = m;
            }
            return (a * (1 - tx) + b * tx) * (1 - ty) + (d * (1 - tx) + e * tx) * ty;
        }

        /// <summary>Whether ground at <paramref name="elev"/> (m, the column's real height) lies in the flood here.</summary>
        public bool Floods(double lat, double lon, double elev)
        {
            double level = Level(lat, lon);
            return !double.IsNaN(level) && elev <= level;
        }

        public byte[] Write()
        {
            var keys = blocks.Keys.OrderBy(k => k).ToArray();
            using var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes(Magic));
            ms.Write(BitConverter.GetBytes(FileVersion));
            ms.Write(BitConverter.GetBytes(CellsPerDegree));
            ms.Write(BitConverter.GetBytes(Block));
            ms.Write(BitConverter.GetBytes(keys.Length));
            using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, true))
            {
                foreach (int k in keys) z.Write(BitConverter.GetBytes(k));
                var buf = new byte[Block * Block * 2];
                foreach (int k in keys)
                {
                    var b = blocks[k];
                    ushort prev = 0;
                    for (int i = 0; i < b.Length; i++)
                    {
                        ushort d = unchecked((ushort)(b[i] - prev));
                        buf[2 * i] = (byte)d;
                        buf[2 * i + 1] = (byte)(d >> 8);
                        prev = b[i];
                    }
                    z.Write(buf);
                }
            }
            return ms.ToArray();
        }

        public static FloodplainGrid Read(byte[] file)
        {
            if (file == null || file.Length < HeaderBytes || Encoding.ASCII.GetString(file, 0, 4) != Magic) throw new FormatException("not a floodplain grid (EFP1)");
            int version = BitConverter.ToInt32(file, 4), cpd = BitConverter.ToInt32(file, 8), block = BitConverter.ToInt32(file, 12), count = BitConverter.ToInt32(file, 16);
            if (version != FileVersion || cpd != CellsPerDegree || block != Block || count < 0 || count > BlockRows * BlockCols)
                throw new FormatException($"floodplain grid has a bad header (version {version}, {cpd} cells per degree, blocks of {block}, {count} blocks)");
            using var z = new DeflateStream(new MemoryStream(file, HeaderBytes, file.Length - HeaderBytes), CompressionMode.Decompress);
            var keyBytes = ReadExactly(z, count * 4);
            var blocks = new Dictionary<int, ushort[]>(count);
            var buf = new byte[Block * Block * 2];
            int last = -1;
            for (int n = 0; n < count; n++)
            {
                int k = BitConverter.ToInt32(keyBytes, 4 * n);
                if (k <= last || k >= BlockRows * BlockCols) throw new FormatException("floodplain grid has a bad block key");
                last = k;
                Fill(z, buf);
                var cells = new ushort[Block * Block];
                ushort prev = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    prev = unchecked((ushort)(prev + (buf[2 * i] | buf[2 * i + 1] << 8)));
                    cells[i] = prev;
                }
                blocks[k] = cells;
            }
            if (z.ReadByte() != -1) throw new FormatException("floodplain grid has data after its cells");
            return new FloodplainGrid(blocks);
        }

        static byte[] ReadExactly(Stream s, int n)
        {
            var b = new byte[n];
            Fill(s, b);
            return b;
        }

        static void Fill(Stream s, byte[] b)
        {
            int o = 0;
            while (o < b.Length)
            {
                int r = s.Read(b, o, b.Length - o);
                if (r <= 0) throw new FormatException("floodplain grid is cut short");
                o += r;
            }
        }
    }
}
