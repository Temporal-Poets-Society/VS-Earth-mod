using System;

namespace EarthMap.Core
{
    /// <summary>Which 0.5° grid cell answers for a point (index z * 720 + x). Chosen per rules version by
    /// <see cref="GeologyVersion"/>.</summary>
    public abstract class GeologyCells
    {
        public abstract int CellOf(double lat, double lon);
    }

    /// <summary>
    /// Rules 2 and later: the cell whose jittered seed (one per cell, at a fixed hash of the cell) lies nearest, so contacts
    /// run along irregular polygon edges instead of the grid's lines. Every value still comes from a real cell.
    /// </summary>
    public sealed class JitteredCells : GeologyCells
    {
        /// <summary>The seeds' hash salts (frozen).</summary>
        const int SaltX = 6151, SaltZ = 6373;
        const int NeighbourRadiusCells = 2;
        readonly double jitter;
        public JitteredCells(double jitter) { this.jitter = jitter; }

        public override int CellOf(double lat, double lon)
        {
            double u = (lon + 180) * 2, v = (90 - lat) * 2;
            int ix = (int)Math.Floor(u), iz = Math.Clamp((int)Math.Floor(v), 0, GeologyGrid.Height - 1);
            double best = double.MaxValue;
            int cellX = Math.Clamp(ix, 0, GeologyGrid.Width - 1), cellZ = iz;
            for (int dz = -NeighbourRadiusCells; dz <= NeighbourRadiusCells; dz++)
            {
                int cz = iz + dz; if (cz < 0 || cz >= GeologyGrid.Height) continue;
                for (int dx = -NeighbourRadiusCells; dx <= NeighbourRadiusCells; dx++)
                {
                    int cx = ix + dx, wx = (cx % GeologyGrid.Width + GeologyGrid.Width) % GeologyGrid.Width;
                    double sx = cx + .5 + jitter * (2 * StableHash.Unit(0, wx, cz, 0, SaltX) - 1);
                    double sz = cz + .5 + jitter * (2 * StableHash.Unit(0, wx, cz, 0, SaltZ) - 1);
                    double d = (sx - u) * (sx - u) + (sz - v) * (sz - v);
                    if (d < best) { best = d; cellX = wx; cellZ = cz; }
                }
            }
            return cellZ * GeologyGrid.Width + cellX;
        }
    }
}
