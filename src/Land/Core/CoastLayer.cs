using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// The big land's coasts of one world from their outlines (EarthParams.Coasts): for any point, whether it is land and
    /// how far (blocks, up to Reach) it is from the coast. Works in the world's own block metric, where x follows longitude
    /// (BlocksPerDegreeX at every latitude) and z latitude. A tile is decoded the first time something comes into it and
    /// kept in a small cache: its edges in blocks, a grid of cells of at least Reach blocks with the edges touching each,
    /// and whether each cell's centre is land (by counting edge crossings from the tile's centre, whose land/sea the file
    /// gives). A point is land when the cell centre is and an even number of edges lie between them. Thread-safe.
    /// </summary>
    public sealed class CoastLayer
    {
        /// <summary>How far (blocks) distances are measured: the width of the coastal profile (about 640 m, 8..64 blocks).</summary>
        public readonly double Reach;
        /// <summary>Narrow sea channels the grid keeps (fjords, sounds) stay at least this wide (blocks).</summary>
        public readonly double ChannelBlocks;
        /// <summary>Size (blocks) of a 2' grid cell in this world.</summary>
        public readonly double GridCellBlocks;
        public readonly CoastData Data;
        readonly double bpdX, bpdZ;
        readonly TileCache<Tile> tiles;

        sealed class Tile
        {
            public float[] X, Z;
            /// <summary>Edge i runs from vertex EdgeA[i] to EdgeA[i] + 1.</summary>
            public int[] EdgeA;
            public int Nx, Nz;
            public double Cell;
            public int[] CellStart, CellEdges;
            public bool[] CellLand;
        }

        /// <summary>The coasts for a world with this geometry; Reach from its scale (ReachFor).</summary>
        public CoastLayer(CoastData data, EarthGeometry geo, double channelBlocks)
        {
            Data = data;
            bpdX = geo.BlocksPerDegreeX;
            bpdZ = geo.BlocksPerDegreeZ;
            Reach = ReachFor(geo);
            ChannelBlocks = channelBlocks;
            GridCellBlocks = CellBlocks(geo);
            tiles = new TileCache<Tile>(Build, 96);
        }

        /// <summary>The coastal profile's width: about 640 m in blocks, 8..64.</summary>
        public static double ReachFor(EarthGeometry geo) => Math.Clamp(Math.Round(640 / (Geo.MetresPerDegree / geo.BlocksPerDegreeZ)), 8, 64);

        /// <summary>Size (blocks) of one 2' grid cell in a world: its outlines are worth having when this is well above a few blocks.</summary>
        public static double CellBlocks(EarthGeometry geo) => Math.Min(geo.BlocksPerDegreeX, geo.BlocksPerDegreeZ) / 30;

        /// <summary>Distance (blocks) to the coast, positive on land and negative at sea, capped at ±Reach; NaN where the outlines
        /// have no data (south of 60°S).</summary>
        public double SignedDistance(double lat, double lon)
        {
            int t = Data.TileAt(lat, lon, out double dLat, out double dLon);
            byte st = Data.State(t);
            if (st == CoastData.NoData) return double.NaN;
            if ((st & CoastData.HasEdges) == 0) return (st & CoastData.CentreLand) != 0 ? Reach : -Reach;
            var tile = GetTile(t);
            double px = dLon * bpdX, pz = dLat * bpdZ;
            bool land = Inside(tile, px, pz);
            double d = Distance(tile, px, pz, Reach);
            return land ? d : -d;
        }

        /// <summary>Whether <see cref="SignedDistance"/> is 0 or more (false without data), without measuring it.</summary>
        public bool LandAt(double lat, double lon)
        {
            int t = Data.TileAt(lat, lon, out double dLat, out double dLon);
            byte st = Data.State(t);
            if (st == CoastData.NoData) return false;
            if ((st & CoastData.HasEdges) == 0) return (st & CoastData.CentreLand) != 0;
            var tile = GetTile(t);
            double px = dLon * bpdX, pz = dLat * bpdZ;
            const double onTheCoast = 1e-3; // a search just wide enough to find a distance of 0
            return Inside(tile, px, pz) || Distance(tile, px, pz, onTheCoast) == 0;
        }

        /// <summary>The distance (blocks) from a point to the nearest side of its tile.</summary>
        public double TileSideDistance(double lat, double lon)
        {
            Data.TileAt(lat, lon, out double dLat, out double dLon);
            double px = dLon * bpdX, pz = dLat * bpdZ;
            return Math.Min(Math.Min(px, Data.TileDeg * bpdX - px), Math.Min(pz, Data.TileDeg * bpdZ - pz));
        }

        Tile GetTile(int key) => tiles.Get(key);

        Tile Build(int key)
        {
            Data.Decode(key, out int[] runs, out int[] vx, out int[] vy);
            int unit = Data.Unit;
            long lon0u = (long)(key % Data.TilesX) * Data.TileDeg * unit - 180L * unit, lat0u = (long)(key / Data.TilesX) * Data.TileDeg * unit - 90L * unit;
            var xs = new List<float>(4 * vx.Length);
            var zs = new List<float>(4 * vx.Length);
            var edges = new List<int>(4 * vx.Length);
            var lon = new List<double>();
            var lat = new List<double>();
            for (int r = 0, v = 0; r < runs.Length; v += runs[r++])
            {
                lon.Clear();
                lat.Clear();
                for (int j = 0; j < runs[r]; j++)
                {
                    lon.Add((double)(lon0u + vx[v + j]) / unit);
                    lat.Add((double)(lat0u + vy[v + j]) / unit);
                }
                Smooth(lon, lat);
                int first = xs.Count;
                for (int j = 0; j < lon.Count; j++)
                {
                    xs.Add((float)((lon[j] - lon0u / (double)unit) * bpdX));
                    zs.Add((float)((lat[j] - lat0u / (double)unit) * bpdZ));
                    if (j > 0) edges.Add(first + j - 1);
                }
            }
            var t = new Tile { X = xs.ToArray(), Z = zs.ToArray(), EdgeA = edges.ToArray() };

            double w = Data.TileDeg * bpdX, h = Data.TileDeg * bpdZ;
            t.Cell = Math.Max(Reach, 16);
            t.Nx = Math.Max(1, (int)Math.Ceiling(w / t.Cell));
            t.Nz = Math.Max(1, (int)Math.Ceiling(h / t.Cell));
            int nc = t.Nx * t.Nz;
            var count = new int[nc + 1];
            void Span(int e, out int c0, out int c1, out int r0, out int r1)
            {
                int a = t.EdgeA[e];
                c0 = Math.Clamp((int)Math.Floor(Math.Min(t.X[a], t.X[a + 1]) / t.Cell), 0, t.Nx - 1);
                c1 = Math.Clamp((int)Math.Floor(Math.Max(t.X[a], t.X[a + 1]) / t.Cell), 0, t.Nx - 1);
                r0 = Math.Clamp((int)Math.Floor(Math.Min(t.Z[a], t.Z[a + 1]) / t.Cell), 0, t.Nz - 1);
                r1 = Math.Clamp((int)Math.Floor(Math.Max(t.Z[a], t.Z[a + 1]) / t.Cell), 0, t.Nz - 1);
            }
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                Span(e, out int c0, out int c1, out int r0, out int r1);
                for (int r = r0; r <= r1; r++) for (int c = c0; c <= c1; c++) count[r * t.Nx + c + 1]++;
            }
            for (int i = 0; i < nc; i++) count[i + 1] += count[i];
            t.CellStart = (int[])count.Clone();
            t.CellEdges = new int[count[nc]];
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                Span(e, out int c0, out int c1, out int r0, out int r1);
                for (int r = r0; r <= r1; r++) for (int c = c0; c <= c1; c++) t.CellEdges[count[r * t.Nx + c]++] = e;
            }

            // land at the cell centres: from the tile's centre up or down its middle to each row of centres, then along the row
            bool centre = (Data.State(key) & CoastData.CentreLand) != 0;
            double xc = 0.5 * w, zc = 0.5 * h;
            var up = new List<double>();
            var rows = new List<double>[t.Nz];
            for (int r = 0; r < t.Nz; r++) rows[r] = new List<double>();
            foreach (int a in t.EdgeA)
            {
                double x0 = t.X[a], z0 = t.Z[a], x1 = t.X[a + 1], z1 = t.Z[a + 1];
                if ((x0 > xc) != (x1 > xc)) up.Add(z0 + (xc - x0) / (x1 - x0) * (z1 - z0));
                int ra = Math.Max(0, (int)Math.Floor(Math.Min(z0, z1) / t.Cell - 0.5)), rb = Math.Min(t.Nz - 1, (int)Math.Ceiling(Math.Max(z0, z1) / t.Cell));
                for (int r = ra; r <= rb; r++)
                {
                    double zr = (r + 0.5) * t.Cell;
                    if ((z0 > zr) != (z1 > zr)) rows[r].Add(x0 + (zr - z0) / (z1 - z0) * (x1 - x0));
                }
            }
            t.CellLand = new bool[nc];
            for (int r = 0; r < t.Nz; r++)
            {
                double zr = (r + 0.5) * t.Cell;
                bool rowLand = centre;
                foreach (double z in up) if (z > Math.Min(zc, zr) && z < Math.Max(zc, zr)) rowLand = !rowLand;
                var cross = rows[r];
                cross.Sort();
                for (int c = 0; c < t.Nx; c++)
                {
                    double xr = (c + 0.5) * t.Cell;
                    bool land = rowLand;
                    foreach (double x in cross) if (x > Math.Min(xc, xr) && x < Math.Max(xc, xr)) land = !land;
                    t.CellLand[r * t.Nx + c] = land;
                }
            }
            return t;
        }

        /// <summary>The most a corner is cut per smoothing pass (degrees, ~170 m north-south), and how many passes.</summary>
        public const double SmoothCut = 0.0015;
        public const int SmoothPasses = 2;
        /// <summary>Shore rules 2: the grid's relief (m) above which the land around a shore is too rugged for a beach at the
        /// water's level (TerrainModel.FlatShoreRelief).</summary>
        public const double FlatShoreRelief = 300;
        const double ChaikinCut = 0.25;

        /// <summary>
        /// Rounds off a run of the outline (degrees), exactly as tools/bake_earth.py smooth_ring does with whole rings (the
        /// tile centres' land/sea in the file is for this shape). GSHHG's full-resolution shorelines are often traced from a
        /// raster: straight runs of ~550 m with 45° cuts (western Norway's fjords, Indonesia's mangrove coasts), staircases
        /// ~50 blocks a step with a 4 million block ring. Each pass drops repeated points, then puts each edge's points a
        /// quarter from its ends (at most SmoothCut; Chaikin's corner cutting); points on 180° stay (GSHHG's cut there). A
        /// run's two ends stay where they are: they lie well outside the tile (beyond its margin), where the whole ring's
        /// corners there would have been cut.
        /// </summary>
        static void Smooth(List<double> lon, List<double> lat)
        {
            for (int pass = 0; pass < SmoothPasses; pass++)
            {
                int n = 0;
                for (int i = 0; i < lon.Count; i++)
                {
                    if (i < lon.Count - 1 && lon[i] == lon[i + 1] && lat[i] == lat[i + 1]) continue;
                    lon[n] = lon[i];
                    lat[n] = lat[i];
                    n++;
                }
                lon.RemoveRange(n, lon.Count - n);
                lat.RemoveRange(n, lat.Count - n);
                if (n < 2) return;
                var nl = new List<double>(2 * n + 2) { lon[0] };
                var nz = new List<double>(2 * n + 2) { lat[0] };
                for (int i = 0; i < n - 1; i++)
                {
                    double ax = lon[i], az = lat[i], bx = lon[i + 1], bz = lat[i + 1];
                    double k = Math.Cos(az * Math.PI / 180);
                    double len = Math.Sqrt((bx - ax) * k * ((bx - ax) * k) + (bz - az) * (bz - az));
                    double f = len > 0 ? Math.Min(ChaikinCut, SmoothCut / len) : ChaikinCut;
                    if (OnCut(ax) || OnCut(bx)) f = 0;
                    nl.Add(ax + f * (bx - ax)); nz.Add(az + f * (bz - az));
                    nl.Add(bx - f * (bx - ax)); nz.Add(bz - f * (bz - az));
                }
                nl.Add(lon[n - 1]);
                nz.Add(lat[n - 1]);
                lon.Clear(); lon.AddRange(nl);
                lat.Clear(); lat.AddRange(nz);
            }
        }

        /// <summary>On 180° (also as a copy shifted by 360° into a tile on the other side).</summary>
        static bool OnCut(double lon) => Math.Abs(Math.Abs(lon) - 180) < 1e-9 || Math.Abs(Math.Abs(lon) - 540) < 1e-9;

        static bool Inside(Tile t, double px, double pz)
        {
            int c = Math.Clamp((int)Math.Floor(px / t.Cell), 0, t.Nx - 1), r = Math.Clamp((int)Math.Floor(pz / t.Cell), 0, t.Nz - 1);
            int cell = r * t.Nx + c;
            bool land = t.CellLand[cell];
            double xr = (c + 0.5) * t.Cell, zr = (r + 0.5) * t.Cell;
            // along the row of the cell's centre to the point's x, then up or down to the point
            for (int k = t.CellStart[cell]; k < t.CellStart[cell + 1]; k++)
            {
                int a = t.EdgeA[t.CellEdges[k]];
                double x0 = t.X[a], z0 = t.Z[a], x1 = t.X[a + 1], z1 = t.Z[a + 1];
                if ((z0 > zr) != (z1 > zr))
                {
                    double x = x0 + (zr - z0) / (z1 - z0) * (x1 - x0);
                    if (x > Math.Min(xr, px) && x < Math.Max(xr, px)) land = !land;
                }
                if ((x0 > px) != (x1 > px))
                {
                    double z = z0 + (px - x0) / (x1 - x0) * (z1 - z0);
                    if (z > Math.Min(zr, pz) && z < Math.Max(zr, pz)) land = !land;
                }
            }
            return land;
        }

        static double Distance(Tile t, double px, double pz, double cap)
        {
            int c0 = Math.Clamp((int)Math.Floor((px - cap) / t.Cell), 0, t.Nx - 1), c1 = Math.Clamp((int)Math.Floor((px + cap) / t.Cell), 0, t.Nx - 1);
            int r0 = Math.Clamp((int)Math.Floor((pz - cap) / t.Cell), 0, t.Nz - 1), r1 = Math.Clamp((int)Math.Floor((pz + cap) / t.Cell), 0, t.Nz - 1);
            double best = cap * cap;
            for (int r = r0; r <= r1; r++)
            {
                for (int c = c0; c <= c1; c++)
                {
                    int cell = r * t.Nx + c;
                    for (int k = t.CellStart[cell]; k < t.CellStart[cell + 1]; k++)
                    {
                        int a = t.EdgeA[t.CellEdges[k]];
                        double ax = t.X[a], az = t.Z[a], bx = t.X[a + 1], bz = t.Z[a + 1];
                        if (Math.Min(ax, bx) - px > cap || px - Math.Max(ax, bx) > cap || Math.Min(az, bz) - pz > cap || pz - Math.Max(az, bz) > cap) continue;
                        double dx = bx - ax, dz = bz - az, len = dx * dx + dz * dz;
                        double u = len > 0 ? Math.Clamp(((px - ax) * dx + (pz - az) * dz) / len, 0, 1) : 0;
                        double ex = ax + u * dx - px, ez = az + u * dz - pz, d2 = ex * ex + ez * ez;
                        if (d2 < best) best = d2;
                    }
                }
            }
            return Math.Sqrt(best);
        }
    }
}
