using System;

namespace EarthMap.Core
{
    public static class Geo
    {
        /// <summary>The Equator (m): the Earth tab's scale 1:S makes Cylinder World's ring (2 × the world's length) this over S.</summary>
        public const double EquatorMetres = 40_075_017;
        /// <summary>Metres per degree of latitude (and of longitude at the equator) as Earth's layout and terrain measure
        /// it. (CoarseElevation.MetresPerDegree is the mean sphere's, 111,195 m, which its grid was made with.)</summary>
        public const double MetresPerDegree = 111320;

        public static double Wrap180(double lon)
        {
            lon %= 360;
            if (lon >= 180) lon -= 360;
            if (lon < -180) lon += 360;
            return lon;
        }

        public static double SmoothStep(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }
        /// <summary>4 t (1 - t): 0 at both ends, 1 halfway (the seam gutter's own weight, TerrainModel.SeamGutter).</summary>
        public static double Hump(double t) => 4 * t * (1 - t);
    }
}
