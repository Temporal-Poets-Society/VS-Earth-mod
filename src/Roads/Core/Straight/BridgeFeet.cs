using System;

namespace EarthMap.Core
{
    /// <summary>A planned bridge's two feet (0 at its first station, 1 at its last), with the dry ways from each.</summary>
    sealed class BridgeFeet
    {
        readonly RoadBridges.Bridge b;
        readonly Func<int, int, bool> closed;
        /// <summary>Columns a road's middle keeps from its edge.</summary>
        public readonly int Side;
        /// <summary>Where the road steps off the ramp, and the end of its level landing.</summary>
        public readonly (double X, double Z)[] Foot = new (double, double)[2], Landing = new (double, double)[2];
        public readonly (int X, int Z)[] LandingColumn = new (int, int)[2];
        /// <summary>The ramps' lowest blocks.</summary>
        public readonly int[] Y = new int[2];
        public readonly DryWays[] From;

        /// <param name="from">two searches to use, one a foot</param>
        /// <param name="closed">columns no way may take, beside this bridge's own</param>
        public BridgeFeet(PlanWindow w, RoadBridges.Bridge b, int side, DryWays[] from, Func<int, int, bool> closed)
        {
            (this.b, Side, From, this.closed) = (b, side, from, closed);
            // a hair past the ramp, in the first column of ground
            const double past = 0.25;
            for (int s = 0; s < 2; s++)
            {
                int dir = s == 0 ? -1 : 1, end = s == 0 ? b.First : b.First + b.Span - 1;
                Foot[s] = OnAxis(b, end + dir * (0.5 + past));
                Landing[s] = OnAxis(b, end + dir * StraightBridge.Landing);
                LandingColumn[s] = ((int)Math.Floor(Landing[s].X), (int)Math.Floor(Landing[s].Z));
                Y[s] = RoadBridges.TopBlock(b.Surface[s == 0 ? 0 : ^1], out _);
                if (from != null)
                    from[s].FromFoot(LandingColumn[s].X, LandingColumn[s].Z, dir * b.UX, dir * b.UZ, side + 1, (x, z) => Closed(x + 0.5, z + 0.5));
            }
        }

        static (double X, double Z) OnAxis(RoadBridges.Bridge b, double along) => (b.X0 + b.UX * along, b.Z0 + b.UZ * along);

        /// <summary>Blocks from the water to the end of the farther landing.</summary>
        public double LongerRamp => Math.Max(b.Lo - 1, b.Span - b.Hi) + StraightBridge.Landing;

        /// <summary>Whether no way's middle may lie here: in this bridge or in another.</summary>
        public bool Closed(double x, double z) => closed((int)Math.Floor(x), (int)Math.Floor(z)) || InBridge(x, z);

        /// <summary>Whether a road with its middle here would reach into the bridge or its parapets.</summary>
        public bool InBridge(double x, double z)
        {
            double along = (x - b.X0) * b.UX + (z - b.Z0) * b.UZ, off = Math.Abs((x - b.X0) * b.UZ - (z - b.Z0) * b.UX), keep = Side + 0.5;
            return along > b.First - 0.5 - keep && along < b.First + b.Span - 0.5 + keep && off < b.Width / 2.0 + 1 + keep;
        }
    }
}
