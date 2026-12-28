using System;

namespace EarthMap.Core
{
    /// <summary>The land round a place on GLO-90 (for src/LowRelief, EA-0427): its wide mean, the spread round that mean with the land's
    /// even slope taken out, the error in it, and the place's own height without point-to-point speckle (all m).</summary>
    public readonly record struct LocalRelief(double Mean, double Relief, double Error, double Smooth)
    {
        /// <summary>The cubic B-spline's four weights at t (0..1): a smooth blend that never swings past its points.</summary>
        static void Spline(double t, Span<double> w)
        {
            double u = 1 - t;
            w[0] = u * u * u / 6; w[1] = (3 * t * t * t - 6 * t * t + 4) / 6;
            w[2] = (3 * u * u * u - 6 * u * u + 4) / 6; w[3] = t * t * t / 6;
        }

        /// <summary>
        /// The local relief at a place: the blend of the 4 x 4 cells round it (<see cref="ReliefCells"/>), across tile edges and
        /// across the bands where GLO-90 thins its columns (each row of cells in its own spacing). False where a tile it needs
        /// isn't available. Open sea reads 0 m, flat.
        /// </summary>
        public static bool TryAt(FineElevation fine, double lat, double lon, out LocalRelief relief)
        {
            relief = default;
            if (FineElevation.BuiltInOnly) return false;
            lat = Math.Clamp(lat, -90, 90); lon = Geo.Wrap180(lon);
            const int P = ReliefCells.CellPoints, rows = DemTiles.Glo90Rows / P;
            Span<double> wy = stackalloc double[4], dy = stackalloc double[4], wx = stackalloc double[4], dx = stackalloc double[4];
            Span<double> weight = stackalloc double[16], cm = stackalloc double[16], cv = stackalloc double[16], ce = stackalloc double[16];
            // a cell's points are at whole numbers 0..11 of its 12, so its middle is 5.5 (7.5 of 16 across)
            const double middle = (P - 1) / 2.0 / P;
            double g = (90 - lat) * rows - middle;
            int g0 = (int)Math.Floor(g);
            Spline(g - g0, wy); Slopes(g - g0, dy);
            // slopeX per degree of longitude: rows in different bands have cells of different widths
            double mean = 0, slopeY = 0, slopeX = 0;
            Span<double> rowAcross = stackalloc double[4];
            for (int i = 0; i < 4; i++)
            {
                int gi = Math.Clamp(g0 - 1 + i, 0, 180 * rows - 1), latS = 89 - gi / rows, row = gi % rows;
                int cols = DemTiles.Glo90Cols(latS), pa = ReliefCells.PointsAcross(cols), across = cols / pa;
                rowAcross[i] = across;
                double f = (lon + 180) * across - (pa - 1) / 2.0 / pa;
                int f0 = (int)Math.Floor(f);
                Spline(f - f0, wx); Slopes(f - f0, dx);
                for (int k = 0; k < 4; k++)
                {
                    int c = f0 - 1 + k, all = 360 * across;
                    c = ((c % all) + all) % all;
                    if (!fine.TileAt(latS, c / across - 180, out var t)) return false;
                    float hm = 0, hv = 0, he = 0;
                    if (t != null) { var cells = t.Cells; int at = row * cells.Cols + c % across; hm = cells.Mean[at]; hv = cells.Spread[at]; he = cells.Error[at]; }
                    cm[4 * i + k] = hm; cv[4 * i + k] = hv; ce[4 * i + k] = he;
                    double w = weight[4 * i + k] = wy[i] * wx[k];
                    mean += w * hm; slopeY += dy[i] * wx[k] * hm; slopeX += wy[i] * dx[k] * hm * across;
                }
            }
            double spread = 0, error = 0;
            for (int i = 0; i < 16; i++)
            {
                double off = cm[i] - mean;
                spread += weight[i] * (cv[i] + off * off); error += weight[i] * ce[i];
            }
            // the even slope's own share of the spread: the blend's variance along an axis is 1/3 of a cell and a cell's own 1/12;
            // across, each row in its own cells
            double evenX = 0;
            for (int i = 0; i < 4; i++) { double perCell = slopeX / rowAcross[i]; evenX += wy[i] * perCell * perCell; }
            spread -= (evenX + slopeY * slopeY) * (1.0 / 3 + 1.0 / 12);
            if (!TrySplineHeight(fine, lat, lon, out double smooth)) return false;
            relief = new LocalRelief(mean, Math.Sqrt(Math.Max(0, spread)), Math.Sqrt(error), smooth);
            return true;
        }

        /// <summary>The slopes of <see cref="Spline"/>'s weights.</summary>
        static void Slopes(double t, Span<double> w)
        {
            double u = 1 - t;
            w[0] = -u * u / 2; w[1] = (3 * t * t - 4 * t) / 2; w[2] = (4 * u - 3 * u * u) / 2; w[3] = t * t / 2;
        }

        /// <summary>The land height blended from the 4 x 4 points round a place (a B-spline): without the error from one point
        /// to the next, a little lower on sharp tops.</summary>
        static bool TrySplineHeight(FineElevation fine, double lat, double lon, out double height)
        {
            height = 0;
            Span<double> wy = stackalloc double[4], wx = stackalloc double[4];
            double g = (90 - lat) * DemTiles.Glo90Rows;
            int g0 = (int)Math.Floor(g);
            Spline(g - g0, wy);
            for (int i = 0; i < 4; i++)
            {
                int gi = Math.Clamp(g0 - 1 + i, 0, 180 * DemTiles.Glo90Rows - 1), latS = 89 - gi / DemTiles.Glo90Rows, row = gi % DemTiles.Glo90Rows;
                int across = DemTiles.Glo90Cols(latS), all = 360 * across;
                double f = (lon + 180) * across;
                int f0 = (int)Math.Floor(f);
                Spline(f - f0, wx);
                for (int k = 0; k < 4; k++)
                {
                    int c = (((f0 - 1 + k) % all) + all) % all;
                    if (!fine.TileAt(latS, c / across - 180, out var t)) return false;
                    if (t != null) height += wy[i] * wx[k] * t.Heights[row * t.Cols + c % across];
                }
            }
            return true;
        }
    }
}
