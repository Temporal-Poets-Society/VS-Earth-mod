using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// coasts.bin (tools/bake_earth.py bake_coasts): the GSHHG full-resolution outlines of the big land (1000 km² and more,
    /// the land the 2' grid keeps; smaller islands are in islands.bin), and of the lakes in it that the grid has as sea,
    /// in 1° tiles. Each tile holds the edges within a margin of it and says whether its centre is land; tiles without
    /// edges are all land or all sea, and south of 60°S there is no data (Antarctica isn't in GSHHG's L1).
    /// </summary>
    public sealed class CoastData
    {
        public const int FileVersion = 1;
        public const byte NoData = 255, CentreLand = 1, HasEdges = 2;

        /// <summary>Vertex units per degree, tile size (degrees), tiles across and down, margin (units).</summary>
        public int Unit { get; private set; }
        public int TileDeg { get; private set; }
        public int TilesX { get; private set; }
        public int TilesY { get; private set; }
        public int Margin { get; private set; }
        byte[] file, states;
        int[] offset, length;
        /// <summary>Tiles whose edges come from elsewhere (SeaRefereeData), decoded, or null.</summary>
        Dictionary<int, (int[] Runs, int[] X, int[] Y)> replaced;

        /// <summary>The file as read (its hash tells which coasts.bin it is).</summary>
        internal byte[] RawFile => file;

        /// <summary>A copy with some tiles' state and edges replaced (runs as Decode gives them; null runs: no edges).</summary>
        internal CoastData WithTiles(IReadOnlyDictionary<int, (byte State, int[] Runs, int[] X, int[] Y)> tiles)
        {
            var d = (CoastData)MemberwiseClone();
            d.states = (byte[])states.Clone();
            d.replaced = replaced != null ? new Dictionary<int, (int[], int[], int[])>(replaced) : new Dictionary<int, (int[], int[], int[])>();
            foreach (var kv in tiles)
            {
                d.states[kv.Key] = kv.Value.State;
                if (kv.Value.Runs != null) d.replaced[kv.Key] = (kv.Value.Runs, kv.Value.X, kv.Value.Y);
                else d.replaced.Remove(kv.Key);
            }
            return d;
        }

        public static CoastData Read(Stream s)
        {
            byte[] file = EarthBinary.ReadAll(s);
            EarthBinary.Expect(file, "EMCO", 28, "coasts.bin");
            if (BitConverter.ToInt32(file, 4) != FileVersion) throw new InvalidDataException("coasts.bin: version mismatch");
            var d = new CoastData
            {
                file = file, Unit = BitConverter.ToInt32(file, 8), TileDeg = BitConverter.ToInt32(file, 12),
                TilesX = BitConverter.ToInt32(file, 16), TilesY = BitConverter.ToInt32(file, 20), Margin = BitConverter.ToInt32(file, 24),
            };
            int n = d.TilesX * d.TilesY;
            if (d.TilesX * d.TileDeg != 360 || d.TilesY * d.TileDeg != 180) throw new InvalidDataException("coasts.bin: layout mismatch");
            EarthBinary.InFile(file, 28, n, "coasts.bin: the tile states");
            d.states = new byte[n];
            Buffer.BlockCopy(file, 28, d.states, 0, n);
            d.offset = new int[n];
            d.length = new int[n];
            int o = 28 + n;
            for (int t = 0; t < n; t++)
            {
                if (d.states[t] == NoData || (d.states[t] & HasEdges) == 0) continue;
                EarthBinary.InFile(file, o, 8, "coasts.bin: the tile index");
                d.offset[t] = BitConverter.ToInt32(file, o);
                d.length[t] = BitConverter.ToInt32(file, o + 4);
                o += 8;
            }
            // every tile's edges after the index and within the file, so a damaged one fails here and not on a worldgen thread
            for (int t = 0; t < n; t++)
                if (d.length[t] != 0 && (d.offset[t] < o || d.length[t] < 0 || (long)d.offset[t] + d.length[t] > file.Length))
                    throw new InvalidDataException("coasts.bin: bad tile index");
            return d;
        }

        /// <summary>The tile holding a point (row 0 at 90°S), or -1 outside the grid, and the point's offset (degrees) from the
        /// tile's south-west corner, never negative (from the same sums as the tile, so a point a rounding error west of a
        /// tile edge is at offset 0 of the tile east of it, not 360° away).</summary>
        public int TileAt(double lat, double lon, out double dLat, out double dLon)
        {
            double u = Geo.Wrap180(lon) + 180, v = lat + 90;
            int c = Math.Clamp((int)Math.Floor(u / TileDeg), 0, TilesX - 1), r = (int)Math.Floor(v / TileDeg);
            dLon = Math.Max(0, u - c * TileDeg);
            dLat = Math.Max(0, v - r * TileDeg);
            return r < 0 || r >= TilesY ? -1 : r * TilesX + c;
        }

        public byte State(int tile) => tile < 0 ? NoData : states[tile];

        /// <summary>The runs of a tile with edges: vertex count per run, and the vertices (units from the tile's south-west corner).</summary>
        public void Decode(int tile, out int[] runs, out int[] vx, out int[] vy)
        {
            if (replaced != null && replaced.TryGetValue(tile, out var r))
            {
                runs = (int[])r.Runs.Clone();
                vx = (int[])r.X.Clone();
                vy = (int[])r.Y.Clone();
                return;
            }
            byte[] b = EarthBinary.UnbrotliAll(file, offset[tile], length[tile], "coasts.bin: tile " + tile);
            int o = 0;
            int n = (int)EarthBinary.ReadVarint(b, ref o);
            runs = new int[n];
            int total = 0;
            for (int i = 0; i < n; i++) total += runs[i] = (int)EarthBinary.ReadVarint(b, ref o);
            vx = new int[total];
            vy = new int[total];
            long x = 0, y = 0;
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                x = 0; y = 0;
                for (int j = 0; j < runs[i]; j++, k++)
                {
                    x += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    y += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    vx[k] = (int)x;
                    vy[k] = (int)y;
                }
            }
        }
    }
}
