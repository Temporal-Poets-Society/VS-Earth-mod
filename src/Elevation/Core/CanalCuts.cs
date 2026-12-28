using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// EA-0123 (decision 0146): the deepest cuts of the canals dug after 1318, filled in GLO-90's heights with the ground on both sides.
    /// The works of 1318 already make those canals land (src/Works1318), but the heights kept the dry trench. The embedded
    /// data/canal-cuts-1.tsv (tools/CanalCuts) holds each cut's middle line with the ground <see cref="RimMetres"/> to its left and
    /// right; a cell within that distance is raised to the straight line between the two, and never lowered.
    /// </summary>
    public sealed class CanalCuts
    {
        /// <summary>The newest rules (EarthParams.CanalCutRules).</summary>
        public const int RulesVersion = 1;
        public const string FileName = "canal-cuts-1.tsv", Header = "cut\tlat\tlon\tleft_m\tright_m";
        /// <summary>How far from the middle line the ground of both sides is taken: past the widest cut (the slopes of Corinth's 76 m
        /// and the Danube-Black Sea Canal's 60 m end within it).</summary>
        public const double RimMetres = 150;
        const double MetresPerDegree = 111320;

        public readonly record struct Station(string Cut, double Lat, double Lon, double Left, double Right);

        public readonly Station[] Stations;

        public CanalCuts(Station[] stations) => Stations = stations;

        public static CanalCuts Load()
        {
            var table = TsvTable.Open(FileName, Header);
            return new CanalCuts(table.Rows(f => new Station(f[0], table.Number(f[1]), table.Number(f[2]), table.Number(f[3]), table.Number(f[4]))));
        }

        /// <summary>The height a place in a cut is filled to, or NaN outside every cut. The nearest piece of the middle line decides.</summary>
        public double FillAt(double lat, double lon)
        {
            double best = RimMetres * RimMetres, fill = double.NaN;
            double perLon = MetresPerDegree * PortableMath.Cos(lat * (Math.PI / 180));
            for (int i = 0; i + 1 < Stations.Length; i++)
            {
                ref readonly Station a = ref Stations[i], b = ref Stations[i + 1];
                if (a.Cut != b.Cut || lat < Math.Min(a.Lat, b.Lat) - ReachDegrees || lat > Math.Max(a.Lat, b.Lat) + ReachDegrees) continue;
                double bx = (b.Lon - a.Lon) * perLon, by = (b.Lat - a.Lat) * MetresPerDegree;
                double px = (lon - a.Lon) * perLon, py = (lat - a.Lat) * MetresPerDegree;
                double length = bx * bx + by * by, t = Math.Clamp((px * bx + py * by) / length, 0, 1);
                double dx = px - t * bx, dy = py - t * by, d = dx * dx + dy * dy;
                if (d >= best) continue;
                best = d;
                double side = Math.Sqrt(d) / RimMetres * (bx * dy - by * dx >= 0 ? -1 : 1); // -1 the left rim, 1 the right
                double left = a.Left + (b.Left - a.Left) * t, right = a.Right + (b.Right - a.Right) * t;
                fill = left + (right - left) * (side + 1) / 2;
            }
            return fill;
        }

        /// <summary>A latitude span a little over <see cref="RimMetres"/>.</summary>
        const double ReachDegrees = RimMetres / MetresPerDegree * 1.1;

        /// <summary>Fills the cuts in a tile's heights; how many cells were raised.</summary>
        public int ApplyTo(DemTiles.Tile tile)
        {
            int raised = 0;
            var cells = new HashSet<int>();
            double reachLon = ReachDegrees / PortableMath.Cos((tile.LatS + 1) * (Math.PI / 180));
            for (int i = 0; i + 1 < Stations.Length; i++)
            {
                ref readonly Station a = ref Stations[i], b = ref Stations[i + 1];
                if (a.Cut != b.Cut) continue;
                int r0 = Row(tile, Math.Max(a.Lat, b.Lat) + ReachDegrees), r1 = Row(tile, Math.Min(a.Lat, b.Lat) - ReachDegrees) + 1;
                int c0 = Column(tile, Math.Min(a.Lon, b.Lon) - reachLon), c1 = Column(tile, Math.Max(a.Lon, b.Lon) + reachLon) + 1;
                for (int r = Math.Max(r0, 0); r <= Math.Min(r1, tile.Rows - 1); r++)
                    for (int c = Math.Max(c0, 0); c <= Math.Min(c1, tile.Cols - 1); c++)
                        cells.Add(r * tile.Cols + c);
            }
            foreach (int k in cells)
            {
                double fill = FillAt(tile.LatS + 1 - (double)(k / tile.Cols) / tile.Rows, tile.LonW + (double)(k % tile.Cols) / tile.Cols);
                if (double.IsNaN(fill) || Math.Round(fill) <= tile.Heights[k]) continue;
                tile.Heights[k] = (short)Math.Round(fill);
                raised++;
            }
            return raised;
        }

        static int Row(DemTiles.Tile t, double lat) => (int)Math.Floor((t.LatS + 1 - lat) * t.Rows);
        static int Column(DemTiles.Tile t, double lon) => (int)Math.Floor((lon - t.LonW) * t.Cols);
    }
}
