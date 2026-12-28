using System;

namespace EarthMap.Core
{
    /// <summary>
    /// GUM's sand and gravel under the soil, outside ground columns (every rules version): dune sand on GUM Ed, gravel of the
    /// top rock on the coarse classes Af, Gf and Gt, two blocks thick, below the soil's two blocks (sand on dry dunes, under
    /// 600 mm a year, starts at the top: no soil). Only those classes: a map labelled alluvium does not establish gravel
    /// against clay. The gravel lies in discontinuous lenses (<see cref="GravelLenses"/>, rules 2 and later). The numbers
    /// are rules 2's, pinned by golden-rock.json and frozen with them (decision 0109).
    /// </summary>
    public sealed class SurfaceCover
    {
        public enum Kind { None, Sand, Gravel }
        /// <summary>A column's cover: what, and how many blocks.</summary>
        public readonly struct Layer
        {
            public readonly Kind Kind;
            public readonly int Blocks;
            public Layer(Kind kind, int blocks) { Kind = kind; Blocks = blocks; }
        }

        /// <summary>The lowest terrain top that gets a cover (block y).</summary>
        public const int LowestTop = 4;
        /// <summary>Blocks of sand.</summary>
        public const int Blocks = 2;
        /// <summary>Blocks of soil kept above the cover; dry dunes keep none.</summary>
        public const int SoilBlocks = 2;
        /// <summary>Yearly precipitation (mm) below which dunes are bare sand (vegetated old dunes keep their soil).</summary>
        public const double BareDunePrecipitation = 600;

        readonly GravelLenses lenses;
        public SurfaceCover(GravelLenses lenses) { this.lenses = lenses ?? throw new ArgumentNullException(nameof(lenses)); }
        public GravelLenses Lenses => lenses;

        /// <summary>The cover's kind for a sample's GUM class.</summary>
        public static Kind KindOf(in GeologySample s)
            => s.OutsideEarth ? Kind.None : s.Sediment == GumClass.Ed ? Kind.Sand : s.Sediment is GumClass.Af or GumClass.Gf or GumClass.Gt ? Kind.Gravel : Kind.None;

        /// <summary>
        /// The cover at block (<paramref name="x"/>, <paramref name="z"/>) whose terrain top is <paramref name="top"/>, if the
        /// column is open land (not under ice or water, not a beach: the caller checks the terrain); none where it has no cover.
        /// </summary>
        public Layer At(in GeologySample s, int x, int z, int top)
        {
            var kind = KindOf(s);
            if (kind == Kind.None || top < LowestTop) return default;
            int blocks = Blocks;
            if (kind == Kind.Gravel)
            {
                blocks = lenses.Blocks(s.Sediment, x, z);
                if (blocks == 0) return default;
            }
            return new Layer(kind, blocks);
        }

        /// <summary>The depth of the cover's first block below the top: under the soil, but sand at the top where it is dry
        /// (<paramref name="precipitation"/>, mm a year, asked only for sand).</summary>
        public static int Below(Kind kind, Func<double> precipitation)
            => kind == Kind.Sand && precipitation() < BareDunePrecipitation ? 0 : SoilBlocks;
    }

    /// <summary>
    /// Rules 2 and later: gravel as discontinuous lenses covering the rules' share of each coarse GUM class (generation
    /// <c>gravelCoverage</c>), mostly one block, two in their cores (the lens's top 40 %), from a two-octave mask of about
    /// 40- and 14-block patches.
    /// </summary>
    public sealed class GravelLenses
    {
        /// <summary>The share of a lens that is two blocks thick.</summary>
        public const double CoreShare = .4;
        // The mask and its fixed quantile sample are frozen with gravel-lens rules.
        const int ClassCount = 64, MaskCoarseBlocks = 40, MaskFineBlocks = 14, MaskCoarseSalt = 4421, MaskFineSalt = 4637;
        const double MaskCoarseWeight = .7, MaskFineWeight = .3, QuantileCoordinateScale = 1e6;
        const int QuantileSamples = 16384, QuantileXSalt = 17, QuantileZSalt = 29, QuantileSeed = 977;
        readonly double[] coverage = new double[ClassCount];
        readonly long seed;

        public GravelLenses(GeologyGeneration g, long seed)
        {
            foreach (var kv in g.GravelCoverage) coverage[byte.Parse(kv.Key, System.Globalization.CultureInfo.InvariantCulture)] = Math.Clamp(kv.Value, 0, 1);
            this.seed = seed;
        }

        /// <summary>The share of ground of a GUM class with a lens (0 for other classes).</summary>
        public double Coverage(byte sediment) => sediment < coverage.Length ? coverage[sediment] : 0;

        /// <summary>Blocks of gravel at a column: 0 off the lenses, 1, or 2 in a lens's core.</summary>
        public int Blocks(byte sediment, int x, int z)
        {
            double share = Coverage(sediment);
            if (share <= 0) return 0;
            double mask = Mask(x, z, seed);
            if (mask < Threshold(share)) return 0;
            return mask >= Threshold(share * CoreShare) ? 2 : 1;
        }

        /// <summary>The lens mask, about [0,1]: two octaves of about 40- and 14-block patches (frozen).</summary>
        public static double Mask(double x, double z, long seed)
            => MaskCoarseWeight * StableHash.Noise(x / MaskCoarseBlocks, z / MaskCoarseBlocks, seed, MaskCoarseSalt) + MaskFineWeight * StableHash.Noise(x / MaskFineBlocks, z / MaskFineBlocks, seed, MaskFineSalt);

        static readonly Lazy<double[]> quantiles = new(() =>
        {
            // the mask's distribution does not depend on the seed: tabulated once from a fixed sample
            var v = new double[QuantileSamples];
            for (int i = 0; i < v.Length; i++)
                v[i] = Mask(StableHash.Unit(1, i, 0, 0, QuantileXSalt) * QuantileCoordinateScale, StableHash.Unit(1, i, 0, 0, QuantileZSalt) * QuantileCoordinateScale, QuantileSeed);
            Array.Sort(v);
            return v;
        });
        /// <summary>The mask value above which the given share of ground lies.</summary>
        public static double Threshold(double share)
        {
            if (!(share > 0)) return double.MaxValue;
            if (share >= 1) return double.MinValue;
            var q = quantiles.Value;
            return q[(int)Math.Round((1 - share) * (q.Length - 1))];
        }
    }
}
