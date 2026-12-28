using System;
using System.Globalization;

namespace EarthMap.Core
{
    /// <summary>Converts depth in metres to blocks, linearly or logarithmically from the terrain's surface scale.</summary>
    public readonly struct DepthCurve
    {
        public const string Terrain = "terrain", Log2000 = "log2000", Log4000 = "log4000", Linear2000 = "linear2000";
        public static readonly string[] Choices = { Log4000, Terrain, Log2000, Linear2000 };
        public const string Default = Log4000;

        /// <summary>Metres per block at the top; the knee (positive infinity: linear).</summary>
        public readonly double Top, D0;
        public DepthCurve(double top, double d0) { Top = top > 0 && double.IsFinite(top) ? top : 1; D0 = d0 > 0 ? d0 : double.PositiveInfinity; }
        public bool Linear => double.IsPositiveInfinity(D0);
        public double Blocks(double metres) { double m = Math.Max(0, metres); return Linear ? m / Top : D0 / Top * Math.Log(1 + m / D0); }
        public double Metres(double blocks) { double b = Math.Max(0, blocks); return Linear ? b * Top : D0 * (Math.Exp(b * Top / D0) - 1); }

        /// <summary>Fits a curve to floorMetres after the given number of blocks, or returns linear when no logarithmic fit is needed.</summary>
        public static DepthCurve Fit(double top, double floorMetres, double blocks)
        {
            if (!(top > 0) || !(blocks > 1) || !(floorMetres > top * blocks)) return new DepthCurve(top, double.PositiveInfinity);
            double lo = 1e-3, hi = 1e12;
            for (int i = 0; i < 200; i++)
            {
                double mid = Math.Sqrt(lo * hi);
                double b = mid / top * Math.Log(1 + floorMetres / mid); // rises with d0 towards floor/top
                if (b > blocks) hi = mid; else lo = mid;
            }
            return new DepthCurve(top, Math.Sqrt(lo * hi));
        }

        /// <summary>Selects a depth curve and fits its deep end from sea level + 5 metres to y = 1; unknown choices use Default.</summary>
        public static DepthCurve For(string choice, double terrainMetresPerBlock, int seaLevel)
        {
            double t = terrainMetresPerBlock > 0 && double.IsFinite(terrainMetresPerBlock) ? terrainMetresPerBlock : 1;
            int n = seaLevel + 5 - 1;
            return (Array.IndexOf(Choices, choice) >= 0 ? choice : Default) switch
            {
                Terrain => new DepthCurve(t, double.PositiveInfinity),
                Log2000 => Fit(t, 2000, n),
                Linear2000 => new DepthCurve(Math.Max(t, 2000.0 / n), double.PositiveInfinity),
                _ => Fit(t, 4000, n),
            };
        }

        public override string ToString() => Linear
            ? string.Format(CultureInfo.InvariantCulture, "linear {0:0.0} m per block", Top)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.0} m per block at the top, knee {1:0} m ({2:0.0} m per block at 1000 m)", Top, D0, Top * (1 + 1000 / D0));
    }
}
