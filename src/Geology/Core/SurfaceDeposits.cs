using System;
using System.Collections.Generic;
using System.Globalization;

namespace EarthMap.Core
{
    /// <summary>The physical setting of a deposit attempt. Relief is measured in real metres so it does not tighten with
    /// world height.</summary>
    public readonly struct DepositSite
    {
        public readonly bool Marine, Saline, Ice, Underwater, NearFreshWater;
        /// <summary>Temperature (°C, true surface), precipitation (mm/yr), relief (blocks, diagnostic only).</summary>
        public readonly double Temperature, Precipitation, Relief;
        /// <summary>Relief (m) of the water or ground surface across the sampled footprint, and that footprint's span (km).</summary>
        public readonly double ReliefMetres, SpanKm;
        /// <summary>0..1 moisture index from precipitation against potential evaporation (Vintage Story rainfall / 255).</summary>
        public readonly double Wetness;
        public double Slope => SpanKm > 0 ? ReliefMetres / SpanKm : 0;
        /// <summary>The tests' fixtures: relief in blocks (about 4 m each near sea level over a 2.4 km footprint), wetness from
        /// precipitation.</summary>
        public DepositSite(bool marine, bool saline, bool ice, bool underwater, bool nearFreshWater, double temperature, double precipitation, double relief)
            : this(marine, saline, ice, underwater, nearFreshWater, temperature, precipitation, relief, relief * 4, 2.4, Math.Clamp(precipitation / 900.0, 0, 1)) { }
        public DepositSite(bool marine, bool saline, bool ice, bool underwater, bool nearFreshWater, double temperature, double precipitation, double relief,
            double reliefMetres, double spanKm, double wetness)
        { Marine = marine; Saline = saline; Ice = ice; Underwater = underwater; NearFreshWater = nearFreshWater;
          Temperature = temperature; Precipitation = precipitation; Relief = relief; ReliefMetres = reliefMetres; SpanKm = spanKm; Wetness = wetness; }

        /// <summary>Rules 3 (decision 0101): the four neighbours this many metres away at any scale (12 blocks at 1:100).</summary>
        public const double FootprintMetres = 1200;
        /// <summary>Rules 2: the four neighbours 12 blocks away at every scale (120 m at 1:10, where one block of relief reads
        /// as a steep slope).</summary>
        public const int RulesTwoFootprintBlocks = 12;
        /// <summary>The neighbours' distance in blocks for <see cref="FootprintMetres"/> in a world of this many blocks per degree.</summary>
        public static int FootprintBlocks(double blocksPerDegreeZ)
            => (int)Math.Clamp(Math.Round(FootprintMetres / (111195 / Math.Max(1e-6, blocksPerDegreeZ))), 6, 256);

        /// <summary>
        /// The setting at a deposit centre: the centre column plus four columns <paramref name="offset"/> blocks away. Relief
        /// uses the water surface where there is water (river or lake depth is not relief), in real metres. Temperature is the
        /// yearly mean lapsed by 6.5 °C per km above sea level.
        /// </summary>
        public static DepositSite At(IFinalColumns model, double x, double z, out TerrainModel.Column center, int offset)
        {
            var c = center = model.GetColumn(x, z);
            var climate = model.Data.SampleClimate(c.Lat, c.Lon);
            bool fresh = c.River || c.Water == TerrainColumns.WaterLake;
            int low = Math.Max(c.Top, c.WaterTop), high = low;
            for (int i = 0; i < 4; i++)
            {
                var n = model.GetColumn(x + (i == 0 ? -offset : i == 1 ? offset : 0), z + (i == 2 ? -offset : i == 3 ? offset : 0));
                int surface = Math.Max(n.Top, n.WaterTop);
                low = Math.Min(low, surface); high = Math.Max(high, surface);
                fresh |= n.River || n.Water == TerrainColumns.WaterLake;
            }
            double reliefMetres = Math.Max(0, model.Vertical.Elevation(high) - model.Vertical.Elevation(low));
            double spanKm = 2 * offset * 111.195 / Math.Max(1e-6, model.Geometry.BlocksPerDegreeZ);
            return new DepositSite(c.Water == TerrainColumns.WaterSea, c.Water == TerrainColumns.WaterSaltLake, c.IceBottom <= c.Top, c.WaterTop > c.Top, fresh,
                climate.TMean - .0065 * Math.Max(0, c.Elev), climate.Precip, high - low, reliefMetres, spanKm, Math.Clamp(climate.Rain / 255.0, 0, 1));
        }
        /// <summary>The centre alone (salt attempts need no relief).</summary>
        public static DepositSite AtCentre(in TerrainModel.Column c)
            => new DepositSite(c.Water == TerrainColumns.WaterSea, c.Water == TerrainColumns.WaterSaltLake, c.IceBottom <= c.Top, c.WaterTop > c.Top, false, 0, 0, 0);
    }

    /// <summary>
    /// Vanilla's clay, peat and salt deposits on Earth outside ground columns: how often a native attempt is kept, from the
    /// rules' classes and the deposit's setting (every rules version; inside ground columns the ground lays clay and peat as
    /// layers). The numbers are Earth 0.12's calibration (docs/regional-geology-implementation.md), checked by
    /// RegionalGeologyTests' surface resource and eligibility sections against named places (Deccan black soils, the Hudson
    /// Bay Lowland, permafrost plateaus, tropical peat swamps, blanket bog) and pinned for every version by golden-rock.json.
    /// They are frozen: a change is a new rules version with its numbers in its rules file (decision 0109).
    /// </summary>
    public static class SurfaceDeposits
    {
        internal const double KilometresPerDegree = 111.195;
        public enum SaltPermission { Deny, Native, Favoured }

        static double Ramp(double v, double lo, double hi) => v <= lo ? 0 : v >= hi ? 1 : (v - lo) / (hi - lo);

        /// <summary>
        /// Ordinary clay frequency multiplier (accept probability = min(1, factor)). Never denies on rock type alone: weathered
        /// basalt and crystalline rock form clay-rich soils. Fine sediments, alluvium, glacial clays and fresh water favour
        /// clay; coarse sand and gravel and steep ground reduce it. Physical exclusions: sea, salt lake, glacier ice, outside Earth.
        /// </summary>
        public static double ClayFactor(in GeologySample s, in DepositSite site)
        {
            if (s.OutsideEarth || site.Marine || site.Saline || site.Ice) return 0;
            double f;
            if (s.Sediment is GumClass.Gl or GumClass.Lu or GumClass.Mu or GumClass.Ym or GumClass.Ys) f = 1.3;   // 0.12: glaciolacustrine, lacustrine, marine and volcanic-lake clays
            else if (s.FineSediment || s.Sediment is GumClass.Gt or GumClass.Wl or GumClass.Wu) f = 1.2;            // fine cover; 0.12: till matrix, laterite and residual saprolite
            else if (s.AlluvialOrColluvial && s.Sediment != GumClass.Af) f = 1.2;
            else if (s.Sediment is GumClass.Af or GumClass.Ed or GumClass.Gf) f = .65;                              // fans, dune sand, glaciofluvial gravel
            else if (GlimClass.Mafic(s.Lithology)) f = 1.1;                                                         // smectite-rich soils on basalt (Deccan)
            else if (GlimClass.Sedimentary(s.Lithology)) f = 1.05;
            else f = .95;                                                                                           // crystalline, volcanic or unknown
            if (site.NearFreshWater) f *= 1.2;
            // gentle ground keeps its weathering mantle; steep slopes thin it
            f *= 1 - .6 * Ramp(site.Slope, 40, 320);
            if (site.Underwater) f *= .85;
            return f;
        }

        /// <summary>
        /// Peat frequency multiplier. Mapped peat bypasses the climate wetness rule; elsewhere a humid moisture index, gentle
        /// relief and a waterlogging-prone substrate are needed. Boreal and subarctic permafrost peat is allowed to about
        /// -12 °C mean temperature, and tropical peat has no upper temperature limit.
        /// </summary>
        public static double PeatFactor(in GeologySample s, in DepositSite site)
        {
            if (s.OutsideEarth || site.Marine || site.Saline || site.Ice || site.Underwater) return 0;
            bool mapped = s.MappedPeat;
            // permafrost peat plateaus and polygon mires: mapped peat is accepted in colder ground than inferred peat
            double t = mapped ? Ramp(site.Temperature, -17, -9) : Ramp(site.Temperature, -12.5, -5);
            if (t <= 0) return 0;
            // wetness is precipitation against potential evaporation (VS rainfall / 255: deserts ~.25, humid temperate ~.5,
            // rainforest ~.78), so cold low-precipitation lowlands still count as wet; mapped peat bypasses it
            double w = site.Wetness;
            double wet = mapped ? Math.Max(.75, Ramp(w, .3, .45)) : Ramp(w, .36, .5);
            if (wet <= 0) return 0;
            // hyper-oceanic climates carry blanket bog onto moderate slopes (Ireland, Scotland, Norway)
            double maxSlope = mapped ? 160 : 60 + 140 * Ramp(w, .56, .7);
            double relief = 1 - Ramp(site.Slope, 12, maxSlope);
            if (relief <= 0) return 0;
            double substrate = mapped ? 1 : s.Sediment is GumClass.Gl or GumClass.Lu or GumClass.Mu or GumClass.Ym or GumClass.Ys ? .9
                : s.Glacial || s.FineSediment || s.AlluvialOrColluvial ? .75 : .5;
            if (site.NearFreshWater) substrate = Math.Max(substrate, .85);
            // low evaporation and frozen subsoil favour waterlogging (boreal paludification)
            if (!mapped && site.Temperature < 6) substrate = Math.Min(1, substrate * 1.3);
            return t * wet * relief * substrate;
        }

        /// <summary>
        /// Native: run the native generator with its own host, chance and climate checks. Favoured: positive surface salt
        /// evidence (GUM Ps or a reviewed occurrence kernel) lets an exposed surface-bed attempt skip the native warm-desert
        /// climate gate (cold salt flats such as the Altiplano). Missing evidence never denies: unknown salt is not absence.
        /// </summary>
        public static SaltPermission SaltDecision(in GeologySample s, in DepositSite site, bool positiveEvidence, bool surfaceBed)
        {
            if (s.OutsideEarth || site.Ice) return SaltPermission.Deny;
            if (surfaceBed && (site.Marine || site.Underwater)) return SaltPermission.Deny;
            return surfaceBed && positiveEvidence ? SaltPermission.Favoured : SaltPermission.Native;
        }
        /// <summary>Native salt map values stay on Earth, including unmapped ground; none beyond it.</summary>
        public static int SaltMapValue(int nativeValue, bool outsideEarth) => outsideEarth ? 0 : nativeValue;

        /// <summary>The reviewed salt kernel holding the point, or null (which means unknown, never absence).</summary>
        public static SaltSite SaltOccurrence(IReadOnlyList<SaltSite> sites, double lat, double lon)
        {
            if (!double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90) return null;
            foreach (var s in sites)
            {
                double dy = (lat - s.Lat) * KilometresPerDegree;
                double dx = RegionalGeologyCatalog.WrapLongitude(lon - s.Lon) * KilometresPerDegree * Math.Cos((lat + s.Lat) * Math.PI / 360);
                if (dx * dx + dy * dy <= s.RadiusKm * s.RadiusKm) return s;
            }
            return null;
        }

        public static string ClayInterpretation(in GeologySample s, in DepositSite site)
        {
            double f = ClayFactor(s, site);
            if (f <= 0) return "no ordinary clay here (sea, salt lake, ice or outside Earth)";
            string kind = s.FineSediment || site.NearFreshWater ? "ordinary clay; reducing/waterlogged colour possible" : "ordinary weathered/sedimentary clay";
            return string.Format(CultureInfo.InvariantCulture, "{0}; frequency x{1:0.00}; refractory grade unproven", kind, Math.Min(1, f));
        }
    }
}
