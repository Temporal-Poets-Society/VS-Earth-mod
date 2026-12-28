using System;

namespace EarthMap.Core
{
    /// <summary>How far a place in a lake of the 2′ grid lies from its shore (grid lake rules 1, decision 0126).</summary>
    static class GridLakeShore
    {
        /// <summary>
        /// The distance (blocks), about, and at most <paramref name="reach"/>: from the nearest cell that is not lake, and near
        /// that cell, where terrain.bin's bed and not the cell's side ends the water, no further than that bed's depth over its
        /// slope. Further in, a hollow in that bed is no shore.
        /// </summary>
        public static double Blocks(EarthData data, EarthGeometry geometry, double x, double z, double lat, double lon, in EarthData.TerrainSample s, double reach)
        {
            double perX = geometry.BlocksPerDegreeX / data.TerrainRes, perZ = geometry.BlocksPerDegreeZ / data.TerrainRes;
            double toCell = ToCell(data, lat, lon, perX, perZ, reach);
            double cell = Math.Min(perX, perZ);
            if (toCell >= cell) return toCell;
            double step = Math.Max(1, 0.1 * cell);
            var gx = geometry.ToGeo(x + step, z);
            var gz = geometry.ToGeo(x, z + step);
            double dx = data.SampleTerrain(gx.Lat, gx.Lon).Elev - s.Elev, dz = data.SampleTerrain(gz.Lat, gz.Lon).Elev - s.Elev;
            double toOldShore = Math.Max(0, s.LakeLevel - s.Elev) * step / Math.Max(1e-6, Math.Sqrt(dx * dx + dz * dz));
            return Math.Min(toCell, toOldShore + 2 * Math.Max(0, toCell - 0.5 * cell));
        }

        /// <summary>The distance (blocks) to the side of the nearest cell that is not lake, or the reach.</summary>
        static double ToCell(EarthData data, double lat, double lon, double perX, double perZ, double reach)
        {
            double fr = (90 - lat) * data.TerrainRes, fc = (lon + 180) * data.TerrainRes, best = reach;
            int row = (int)Math.Floor(fr), col = (int)Math.Floor(fc);
            int rows = (int)Math.Ceiling(best / perZ), cols = (int)Math.Ceiling(best / perX);
            for (int r = row - rows; r <= row + rows; r++)
            {
                double dz = Math.Max(0, Math.Max(r - fr, fr - r - 1)) * perZ;
                if (dz >= best) continue;
                for (int c = col - cols; c <= col + cols; c++)
                {
                    double dx = Math.Max(0, Math.Max(c - fc, fc - c - 1)) * perX, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d < best && (data.GetCell(r, c).Flags & EarthData.FlagLake) == 0) best = d;
                }
            }
            return best;
        }
    }
}
