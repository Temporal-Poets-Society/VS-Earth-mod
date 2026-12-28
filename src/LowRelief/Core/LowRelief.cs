using System;

namespace EarthMap.Core
{
    /// <summary>
    /// EA-0427 (only in worlds with EarthParams.DesertRules): low relief that full GLO-90 really has, made high enough to show in a world
    /// whose blocks are 10 to 22 m high. See src/LowRelief/README.md. It only ever raises land, so water, shores and valley
    /// floors stay where they are.
    /// </summary>
    public sealed class LowRelief
    {
        /// <summary>How strongly: the metres of relief added where it is lost (Added), and the local relief (m) at which half of
        /// them are reached (Half). The raise is Added / (Half + relief): five times the relief of a plain with 3 m, three times
        /// dunes of 10 m, 1.6 times hills of 50 m.</summary>
        public readonly double Added, Half;
        /// <summary>Only dry land (true) or all land (false).</summary>
        public readonly bool DryLandOnly;
        public LowRelief(double added, double half, bool dryLandOnly) { Added = added; Half = half; DryLandOnly = dryLandOnly; }

        /// <summary>EA-0427's "clear", for dry land.</summary>
        public static LowRelief Deserts() => new(35, 6, true);

        // Relief (standard deviation, m) under which ground is flat, and from which it counts whole. GLO-90's whole metres and noise are
        // 0.2 to 0.5 m; the Iranian playas measure 0.2 to 1.6, the Crimean steppe 1.9, the Egyptian plateau 2.3, its wadis 5.
        const double FlatBelow = 1.3, WholeFrom = 3.2;
        // Relief over its own error: forest and farmland, whose relief in GLO-90 is tree tops and houses, measure 1.5 to 2.6, bare land 3 to 14.
        const double ErrorLike = 2.6, RealFrom = 3.6;
        // Relief from which hills show by themselves and get less, and mountains from which they get nothing.
        const double HillsFrom = 60, MountainsFrom = 200;
        // UNEP's aridity index: arid land ends at 0.2, dry sub-humid land begins at 0.5.
        const double AridTo = 0.2, MoistFrom = 0.5;

        /// <summary>Metres round a listed peak's top within which land is not raised above it; the limit is whole on the nearer half.</summary>
        public const double PeakReach = 2000;
        /// <summary>The farthest (m) a column's raise reads GLO-90: the top of a listed peak, whose place and top are each searched for within
        /// <see cref="FineElevation.SummitSearch"/>. The cells of <see cref="LocalRelief"/> reach 2.5 of their at most 1.5 km, less.</summary>
        public const double ReadsMetres = PeakReach + 2 * FineElevation.SummitSearch;

        /// <summary>The share of the rule an aridity index gives: whole in deserts, none from dry sub-humid land on.</summary>
        public static double Dryness(double aridityIndex) => 1 - Geo.SmoothStep((aridityIndex - AridTo) / (MoistFrom - AridTo));

        /// <summary>How many times its own height relief of this spread and error is raised by (0: left as it is).</summary>
        public double Raise(double relief, double error)
        {
            if (relief <= FlatBelow || relief >= MountainsFrom) return 0;
            double sure = Geo.SmoothStep((relief - FlatBelow) / (WholeFrom - FlatBelow))
                * Geo.SmoothStep((relief / (error + 0.05) - ErrorLike) / (RealFrom - ErrorLike));
            return sure * Added / (Half + relief) * (1 - Geo.SmoothStep((relief - HillsFrom) / (MountainsFrom - HillsFrom)));
        }

        /// <summary>A raise (m) near a listed peak: the closer the land comes to the peak's height the less, so the peak keeps its surveyed
        /// height and stays the highest ground round it.</summary>
        /// <param name="away">Metres from the peak's top.</param>
        public static double UnderPeak(double lift, double land, double peak, double away)
        {
            if (lift <= 0 || away >= PeakReach) return lift;
            double room = Math.Max(0, peak - land), under = lift * room / (lift + room);
            return under + (lift - under) * Geo.SmoothStep((away - PeakReach / 2) / (PeakReach / 2));
        }

        /// <summary>The metres to add at a place: its height over the low ground around it, times <see cref="Raise"/>. 0 where a tile it
        /// needs isn't available.</summary>
        public double Lift(FineElevation fine, double lat, double lon)
        {
            if (!LocalRelief.TryAt(fine, lat, lon, out var g)) return 0;
            double raise = Raise(g.Relief, g.Error);
            if (raise <= 0) return 0;
            // over the low ground: the mean less one spread, about the valley floors; a soft corner, so no crease runs there
            double over = g.Smooth - (g.Mean - g.Relief), corner = 0.5 * g.Relief;
            return raise * corner * Math.Log(1 + Math.Exp(Math.Min(over / corner, 50)));
        }
    }
}
