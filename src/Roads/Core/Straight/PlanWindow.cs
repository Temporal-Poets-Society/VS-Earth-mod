using System;

namespace EarthMap.Core
{
    /// <summary>The ground and water around one crossing; each column is read from the model once.</summary>
    sealed class PlanWindow
    {
        // Blocks each way from the crossing. Holds a bridge moved its 48 blocks, half its longest water (80), a ramp, and the
        // roads led to it; two crossings farther apart than two windows cannot touch each other's roads.
        public const int Half = 190;
        public const int Size = 2 * Half + 1;

        public readonly int X0, Z0;
        readonly RoadBridges.ColumnAt column;
        readonly (int Top, int WaterTop)[] read = new (int, int)[Size * Size];
        readonly bool[] known = new bool[Size * Size];
        // rings of columns round each one, itself the first, known to be dry: every search asks for them again
        readonly byte[] dryAround = new byte[Size * Size];
        // columns the file's roads take today
        readonly bool[] roadway = new bool[Size * Size];

        public PlanWindow(RoadBridges.ColumnAt column, double x, double z)
        {
            this.column = column;
            X0 = (int)Math.Floor(x) - Half;
            Z0 = (int)Math.Floor(z) - Half;
        }

        public bool In(int x, int z) => x >= X0 && z >= Z0 && x < X0 + Size && z < Z0 + Size;
        public int Index(int x, int z) => (z - Z0) * Size + x - X0;

        public (int Top, int WaterTop) At(int x, int z)
        {
            if (!In(x, z)) return column(x, z);
            int i = Index(x, z);
            if (!known[i]) { read[i] = column(x, z); known[i] = true; }
            return read[i];
        }

        public int Top(int x, int z) => At(x, z).Top;
        public int Top((double X, double Z) p) => At((int)Math.Floor(p.X), (int)Math.Floor(p.Z)).Top;

        /// <summary>Marks a road's columns, its middle and as many to each side.</summary>
        public void MarkRoadway(RoadLine line)
        {
            int side = line.Way.Width / 2;
            for (double u = 0; u <= line.Length; u += 0.5)
            {
                var p = line.At(u);
                int x = (int)Math.Floor(p.X), z = (int)Math.Floor(p.Z);
                for (int dz = -side; dz <= side; dz++)
                    for (int dx = -side; dx <= side; dx++)
                        if (In(x + dx, z + dz)) roadway[Index(x + dx, z + dz)] = true;
            }
        }

        /// <summary>Whether a road's middle may run here: on land with some columns between it and water, or where a road runs
        /// already, which can follow a bank nearer.</summary>
        public bool TakesRoad(int x, int z, int columns) => !Wet(x, z) && (roadway[Index(x, z)] || !WetWithin(x, z, columns));

        /// <summary>Whether water stands here; what lies outside the window counts as water, so nothing is led out of it.</summary>
        public bool Wet(int x, int z)
        {
            if (!In(x, z)) return true;
            var c = At(x, z);
            return c.WaterTop > c.Top;
        }

        /// <summary>Whether water stands within this many columns of one, diagonals included.</summary>
        public bool WetWithin(int x, int z, int columns)
        {
            int i = Index(x, z);
            while (dryAround[i] <= columns)
            {
                if (WetRing(x, z, dryAround[i])) return true;
                dryAround[i]++;
            }
            return false;
        }

        bool WetRing(int x, int z, int r)
        {
            for (int d = -r; d <= r; d++)
                if (Wet(x + d, z - r) || Wet(x + d, z + r) || Wet(x - r, z + d) || Wet(x + r, z + d)) return true;
            return false;
        }
    }
}
