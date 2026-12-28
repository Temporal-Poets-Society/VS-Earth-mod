using System;

namespace EarthMap.Core
{
    /// <summary>
    /// Where a profile's beds lie in a column: the bed boundaries once per column, then the bed of each block walking down.
    /// The strata pass, the rock queries and the tests all go through this. Chosen per rules version by
    /// <see cref="GeologyVersion"/>; each is frozen with the worlds made by it.
    /// </summary>
    public abstract class BedLayout
    {
        public const int MaxBeds = 16;
        /// <summary>The bed boundaries of profile <paramref name="p"/> in the column at (<paramref name="x"/>,
        /// <paramref name="z"/>; <paramref name="lat"/>, <paramref name="lon"/> unwarped) whose rock starts at
        /// <paramref name="top"/>; returns the bed count.</summary>
        public abstract int Column(GeologyProfile p, int top, double x, double z, double lat, double lon, Span<int> bounds);
        /// <summary>The bed of block <paramref name="y"/>, searching on from <paramref name="bed"/> (0 for a fresh search):
        /// a column is walked top down.</summary>
        public abstract int Bed(int y, int top, ReadOnlySpan<int> bounds, int beds, int bed);
    }

    /// <summary>
    /// Rules 2 and later: bed boundaries at heights below a smoothed regional reference surface (<see cref="GeologyReference"/>),
    /// so valleys and cliffs cut through lower beds and thickness does not follow the column's own height. Rules 3 keeps it:
    /// beds in metres through the depth curve were measured and left out (decision 0101).
    /// </summary>
    public sealed class ReferenceBeds : BedLayout
    {
        readonly GeologyReference reference;
        public ReferenceBeds(GeologyReference reference) { this.reference = reference ?? throw new ArgumentNullException(nameof(reference)); }
        public GeologyReference Reference => reference;

        public override int Column(GeologyProfile p, int top, double x, double z, double lat, double lon, Span<int> bounds)
        {
            reference.At(x, z, out double datum, out double thickness);
            return Boundaries(p, datum, thickness, bounds);
        }
        public override int Bed(int y, int top, ReadOnlySpan<int> bounds, int beds, int bed) => BedAtHeight(y, bounds, beds, bed);

        /// <summary>Boundary heights: bed i holds the blocks above boundary i and not above boundary i-1; each bed its fraction of
        /// the thickness, at least 2 blocks. Below the last boundary lies the basement.</summary>
        public static int Boundaries(GeologyProfile p, double datumY, double thickness, Span<int> yBoundaries)
        {
            double cumulative = 0; int n = p.Beds.Length;
            for (int i = 0; i < n; i++)
            {
                cumulative += Math.Max(2, p.Beds[i].Fraction * thickness);
                yBoundaries[i] = (int)Math.Floor(datumY - cumulative);
            }
            return n;
        }
        /// <summary>The bed of a block height, searching forward as y decreases.</summary>
        public static int BedAtHeight(int y, ReadOnlySpan<int> yBoundaries, int beds, int bed)
        {
            while (bed < beds && y <= yBoundaries[bed]) bed++;
            return bed;
        }
    }
}
