using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>
    /// Where the rivers' natural floods reach, without their heights: which cells of <see cref="FloodplainGrid"/> have a level. That
    /// grid is the server's (2.7 MB, the data store); this one is in the mod, so a player's game knows the watered plains too
    /// (EA-0188: the months of rain that Seasons reads, <see cref="WeatherModel.Watered"/>). A second file of this kind holds the great
    /// rivers' floodplains, in wet land too (<see cref="Topsoil.GreatFloodplains"/>).
    /// </summary>
    public sealed class FloodReach
    {
        public const string Asset = "earth:config/flood-reach.bin";
        /// <summary>From this rainfall (VS 0..255) on the sky waters the land, and a flood adds nothing.</summary>
        public const int DryRain = 140;
        /// <summary>Up to this rainfall the flood is all the water there is; from here to <see cref="DryRain"/> its share falls off,
        /// so savannas beside a river keep their dry season.</summary>
        const int FloodOnlyRain = 60;
        const string Magic = "EFR1";
        const int HeaderBytes = 8, BlockBytes = FloodplainGrid.Block * FloodplainGrid.Block / 8;

        /// <summary>Per block of the grid, where its bits begin in <see cref="bits"/>.</summary>
        readonly Dictionary<int, int> blocks;
        readonly byte[] bits;
        readonly bool underTowns;

        FloodReach(Dictionary<int, int> blocks, byte[] bits, bool underTowns = false) { this.blocks = blocks; this.bits = bits; this.underTowns = underTowns; }

        /// <summary>The same reach with the small gaps in towns filled, as <see cref="FloodplainGrid.UnderTowns"/>.</summary>
        public FloodReach UnderTowns() => new(blocks, bits, true);

        /// <summary>Whether a cell is in the flood, or in a gap in it that is to be filled.</summary>
        internal bool Reached(int row, int col)
            => Cell(row, col) || underTowns && FloodplainGrid.Around.Count(a => Cell(row + a.Row, col + a.Col)) > FloodplainGrid.GapFrom * FloodplainGrid.Around.Length;

        public bool Cell(int row, int col)
        {
            if (row < 0 || row >= FloodplainGrid.Rows) return false;
            col = (col % FloodplainGrid.Cols + FloodplainGrid.Cols) % FloodplainGrid.Cols;
            if (!blocks.TryGetValue(row / FloodplainGrid.Block * FloodplainGrid.BlockCols + col / FloodplainGrid.Block, out int at)) return false;
            int i = row % FloodplainGrid.Block * FloodplainGrid.Block + col % FloodplainGrid.Block;
            return (bits[at + (i >> 3)] >> (i & 7) & 1) != 0;
        }

        /// <summary>0..1: 0 on the flood's edge and outside it, 1 half a cell inside.</summary>
        public double Share(double lat, double lon)
        {
            double fy = (90 - lat) * FloodplainGrid.CellsPerDegree - .5, fx = (lon + 180) * FloodplainGrid.CellsPerDegree - .5;
            int r = (int)Math.Floor(fy), c = (int)Math.Floor(fx);
            double ty = fy - r, tx = fx - c;
            double flooded = (Reached(r, c) ? (1 - ty) * (1 - tx) : 0) + (Reached(r, c + 1) ? (1 - ty) * tx : 0) + (Reached(r + 1, c) ? ty * (1 - tx) : 0) + (Reached(r + 1, c + 1) ? ty * tx : 0);
            return Math.Max(0, 2 * flooded - 1);
        }

        /// <summary>0..1: how far the flood stands in for the sky's rain at a place with this yearly rainfall (VS 0..255).</summary>
        public double Water(double lat, double lon, double rain)
            => rain >= DryRain ? 0 : Share(lat, lon) * (1 - Geo.SmoothStep((rain - FloodOnlyRain) / (DryRain - FloodOnlyRain)));

        /// <summary>The file for a grid.</summary>
        public static byte[] Write(FloodplainGrid grid)
        {
            var keys = grid.Blocks.Where(b => b.Value.Any(v => v != 0)).Select(b => b.Key).OrderBy(k => k).ToArray();
            using var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes(Magic));
            ms.Write(BitConverter.GetBytes(keys.Length));
            using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, true))
            {
                foreach (int k in keys) z.Write(BitConverter.GetBytes(k));
                foreach (int k in keys)
                {
                    var levels = grid.Blocks[k];
                    var row = new byte[BlockBytes];
                    for (int i = 0; i < levels.Length; i++) if (levels[i] != 0) row[i >> 3] |= (byte)(1 << (i & 7));
                    z.Write(row);
                }
            }
            return ms.ToArray();
        }

        public static FloodReach Read(byte[] file)
        {
            if (file == null || file.Length < HeaderBytes || Encoding.ASCII.GetString(file, 0, 4) != Magic) throw new FormatException("not a flood reach file (EFR1)");
            int count = BitConverter.ToInt32(file, 4);
            if (count < 0 || count > FloodplainGrid.BlockRows * FloodplainGrid.BlockCols) throw new FormatException("flood reach file has a bad header");
            using var z = new DeflateStream(new MemoryStream(file, HeaderBytes, file.Length - HeaderBytes), CompressionMode.Decompress);
            var keys = new byte[count * 4];
            var bits = new byte[count * BlockBytes];
            z.ReadExactly(keys);
            z.ReadExactly(bits);
            var blocks = new Dictionary<int, int>(count);
            for (int n = 0; n < count; n++) blocks[BitConverter.ToInt32(keys, 4 * n)] = n * BlockBytes;
            return new FloodReach(blocks, bits);
        }
    }
}
