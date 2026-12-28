using System;

namespace EarthMap.Core
{
    /// <summary>
    /// Rules 2's stratigraphic reference surface (<see cref="ReferenceBeds"/>): a heavily low-passed terrain elevation (the
    /// block height of the bedrock surface averaged over the rules' radius, about 0.6 source cells) with a gentle regional
    /// undulation. Bed boundaries hang at fixed depths below it, so valleys, canyons and cliffs cut into lower beds. Values
    /// live on a 64-block lattice (deterministic per node, bilinear in between), so chunk borders match. VanillaStrata reads
    /// it too, with its own radius. The numbers are rules 2's, frozen with its worlds and the later versions'. Immutable and
    /// thread-safe.
    /// </summary>
    public sealed class GeologyReference
    {
        public const int Lattice = 64;
        /// <summary>Floors of the averaging radius (a lattice step), the thickness scale (blocks) and the undulation's
        /// wavelength (blocks), so small worlds keep a surface.</summary>
        const int MinThickness = 16, MinWavelength = 256;
        /// <summary>The undulation's wavelength in 0.5° cells, and the thickness variation's as a multiple of it.</summary>
        const double WavelengthCells = 1.6, ThicknessWavelength = 1.7;
        /// <summary>Ice thicker than this (m) is an ice sheet: the bedrock surface lies below it.</summary>
        const int IceSheetMetres = 15;
        /// <summary>The deep sea floor is read no lower than this (m), so coasts are not dragged far down.</summary>
        const int SeaFloorMetres = -150;
        const int UndulationSalt = 3371, VariationSalt = 3907;
        readonly IFinalColumns model;
        readonly long seed;
        readonly double radius, thickness, undulation, variation, wavelength;
        static readonly (double X, double Z, double W)[] Stencil = BuildStencil();

        public GeologyReference(IFinalColumns model, long seed, double cellBlocks, double radiusCells, double thicknessPerSeaLevel, double undulation, double variation)
        {
            this.model = model ?? throw new ArgumentNullException(nameof(model));
            this.seed = seed;
            radius = Math.Max(Lattice, radiusCells * cellBlocks);
            thickness = Math.Max(MinThickness, thicknessPerSeaLevel * model.SeaLevel);
            this.undulation = undulation;
            this.variation = variation;
            wavelength = Math.Max(MinWavelength, WavelengthCells * cellBlocks);
        }
        public double ThicknessScale => thickness;

        static (double, double, double)[] BuildStencil()
        {
            var s = new (double, double, double)[1 + 6 + 12];
            s[0] = (0, 0, 3);
            for (int i = 0; i < 6; i++) { double a = i * Math.PI / 3; s[1 + i] = (.5 * Math.Cos(a), .5 * Math.Sin(a), 2); }
            for (int i = 0; i < 12; i++) { double a = (i + .5) * Math.PI / 6; s[7 + i] = (Math.Cos(a), Math.Sin(a), 1); }
            return s;
        }

        /// <summary>Reference height (block y) and stratigraphic thickness scale (blocks) at a lattice node.</summary>
        public void Node(long ix, long iz, out double datum, out double thick)
        {
            double x = ix * (double)Lattice, z = iz * (double)Lattice;
            double sum = 0, wsum = 0;
            foreach (var p in Stencil)
            {
                var g = model.Geometry.ToGeo(x + p.X * radius, z + p.Z * radius);
                if (g.BeyondPole) continue;
                var t = model.Data.SampleTerrain(g.Lat, g.Lon);
                double h = t.Elev;
                // (EA-0406) the low-passed ground is the country round a lake, whose bed may be a formula and is drawn on another scale
                if (model.RockReadsLakeLevel && t.Lake > 0 && h < t.LakeLevel) h = t.LakeLevel;
                if (t.Ice > IceSheetMetres) h -= t.Ice;
                sum += p.W * model.Vertical.Y(Math.Max(h, SeaFloorMetres));
                wsum += p.W;
            }
            datum = wsum > 0 ? sum / wsum : model.SeaLevel;
            datum += undulation * thickness * (StableHash.Noise(x / wavelength, z / wavelength, seed, UndulationSalt) * 2 - 1);
            thick = thickness * (1 + variation * (StableHash.Noise(x / (wavelength * ThicknessWavelength), z / (wavelength * ThicknessWavelength), seed, VariationSalt) * 2 - 1));
        }

        [ThreadStatic] static long cacheKeyX, cacheKeyZ;
        [ThreadStatic] static GeologyReference cacheOwner;
        [ThreadStatic] static double[] cacheNodes;

        /// <summary>Reference height and thickness at a column (bilinear between the 4 surrounding lattice nodes; per-thread node cache).</summary>
        public void At(double x, double z, out double datum, out double thick)
        {
            long ix = (long)Math.Floor(x / Lattice), iz = (long)Math.Floor(z / Lattice);
            var n = cacheNodes;
            if (n == null || cacheOwner != this || cacheKeyX != ix || cacheKeyZ != iz)
            {
                n ??= cacheNodes = new double[8];
                cacheOwner = null; // invalid until all four nodes are written
                Node(ix, iz, out n[0], out n[1]);
                Node(ix + 1, iz, out n[2], out n[3]);
                Node(ix, iz + 1, out n[4], out n[5]);
                Node(ix + 1, iz + 1, out n[6], out n[7]);
                cacheOwner = this; cacheKeyX = ix; cacheKeyZ = iz;
            }
            double tx = x / Lattice - ix, tz = z / Lattice - iz;
            datum = (n[0] * (1 - tx) + n[2] * tx) * (1 - tz) + (n[4] * (1 - tx) + n[6] * tx) * tz;
            thick = (n[1] * (1 - tx) + n[3] * tx) * (1 - tz) + (n[5] * (1 - tx) + n[7] * tx) * tz;
        }
    }
}
