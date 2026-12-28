using System;

namespace EarthMap.Core
{
    /// <summary>
    /// One GLO-90 tile in cells of 12 x 12 points (about 1.1 km): each cell's mean height, the spread of the heights in it and
    /// the part of that spread that is only the data's own error. Made once per tile from its own points alone, so every
    /// thread gets the same numbers; 100 x 100 cells at full width are 120 kB beside the tile's 2.9 MB.
    /// </summary>
    public sealed class ReliefCells
    {
        /// <summary>Points per cell down, and across where 12 divides the tile's width. 12 makes the blend of 4 x 4 cells a window of
        /// 717 m standard deviation (the cell's own 321 m and the spline's 641 m): it keeps land forms wider than about 4 km as they
        /// are and takes dunes, wadis and swells of up to about 3 km as local relief.</summary>
        public const int CellPoints = 12;

        /// <summary>Points per cell across a tile of this width: 12, or 16 on GLO-90's 800 and 400 columns (50-60° and 70-80°),
        /// which 12 does not divide; the cells must fill the tile to sit where their points are (EA-0427, Codex's review).
        /// 16 points there are 0.8 to 1.5 km, beside the rows' 1.1 km; elsewhere 12 are 0.7 to 1.1 km.</summary>
        public static int PointsAcross(int cols) => cols % CellPoints == 0 ? CellPoints : 16;

        /// <summary>Points per cell across this tile (<see cref="PointsAcross"/>).</summary>
        public readonly int Across;

        public readonly int Rows, Cols;
        /// <summary>Row-major from the north-west: mean (m), variance (m²), and the variance of the point-to-point error (m²).</summary>
        public readonly float[] Mean, Spread, Error;

        /// <summary>A tile's heights, row-major from the north-west.</summary>
        public ReliefCells(short[] heights, int rows, int cols)
        {
            Across = PointsAcross(cols);
            Rows = rows / CellPoints; Cols = cols / Across;
            int n = Rows * Cols;
            Mean = new float[n]; Spread = new float[n]; Error = new float[n];
            for (int cr = 0; cr < Rows; cr++)
                for (int cc = 0; cc < Cols; cc++) Fill(heights, rows, cols, cr, cc);
        }

        void Fill(short[] h, int rows, int cols, int cr, int cc)
        {
            long sum = 0, squares = 0, bends = 0;
            int bendCount = 0;
            for (int r = cr * CellPoints; r < (cr + 1) * CellPoints; r++)
            {
                int row = r * cols;
                for (int c = cc * Across; c < (cc + 1) * Across; c++)
                {
                    int v = h[row + c];
                    sum += v; squares += (long)v * v;
                    // the bend between three neighbouring points: for land smooth over 200 m it is the error alone, and errors of
                    // spread e give bends of mean square 6 e² (e² + 4 e² + e²)
                    if (c > 0 && c < cols - 1) { long b = h[row + c - 1] - 2 * v + h[row + c + 1]; bends += b * b; bendCount++; }
                    if (r > 0 && r < rows - 1) { long b = h[row - cols + c] - 2 * v + h[row + cols + c]; bends += b * b; bendCount++; }
                }
            }
            const double BendSquares = 6;
            double points = CellPoints * Across;
            double mean = sum / points;
            int i = cr * Cols + cc;
            Mean[i] = (float)mean;
            Spread[i] = (float)Math.Max(0, squares / points - mean * mean);
            Error[i] = (float)(bends / (BendSquares * bendCount));
        }
    }
}
