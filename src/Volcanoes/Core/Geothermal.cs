using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// Uses the GVP's Holocene volcanoes and OpenStreetMap and GeoNames spring catalogues to place geothermal heat and known
    /// springs instead of vanilla's random activity. Heat is capped at 128 so it never triggers vanilla's hot springs; rules 2
    /// add volcano bodies, rules 3 give their interiors real proportions, rules 4 and 5 leave out the springs in doubt
    /// and rules 5 add Wikidata's.
    /// </summary>
    public static partial class Geothermal
    {
        public const int RulesVersion = 6;
        /// <summary>From these rules on a spring's pool stands where the ground takes one (SpringPools, EA-0454); the springs
        /// are those of rules 5.</summary>
        public const int PoolsWhereTheyFit = 6;

        /// <summary>The kinds of site (tools/bake_geothermal_sites.py writes these numbers). Volcanoes by the GVP's evidence:
        /// Active, an eruption dated in the Common Era; Holocene, dated before it or credible without a date; Uncertain.</summary>
        public enum SiteKind : byte { Active, Holocene, Uncertain, HotSpring, Geyser }

        public sealed class Site
        {
            public readonly string Name;
            public readonly double Lat, Lon;
            public readonly SiteKind Kind;
            /// <summary>The first and the last geothermal rules whose worlds have this site (EA-0454). A spring that only
            /// OpenStreetMap's tag vouches for, in lands where that tag marks homes, shops and oil wells, ends with rules 3
            /// (Iraq to Tunisia) or 4 (elsewhere); Wikidata's springs start with rules 5.</summary>
            public readonly int FirstRules, LastRules;
            public Site(string name, double lat, double lon, SiteKind kind, int firstRules = 0, int lastRules = int.MaxValue) { Name = name; Lat = lat; Lon = lon; Kind = kind; FirstRules = firstRules; LastRules = lastRules; }
            public bool IsSpring => Kind is SiteKind.HotSpring or SiteKind.Geyser;
        }

        /// <summary>The bits of a spring's kind in the site files: not from rules 4 on, not from rules 5 on, only from rules 5 on.</summary>
        const byte Doubted = 0x80, Unvouched = 0x40, Added = 0x20;

        /// <summary>The most activity any place gets: vanilla's hot springs need more.</summary>
        public const int MaxActivity = 128;

        /// <summary>The heat table of geothermal rules 3 (decision 0057): each kind of volcano's peak activity and its reach
        /// (km), falling linearly to 0 at the reach. Uncertain volcanoes peak lower, so their deep lava stays thinner.</summary>
        const double ActivePeak = 128.0, ActiveReachKm = 30.0;
        const double HolocenePeak = 128.0, HoloceneReachKm = 20.0;
        const double UncertainPeak = 96.0, UncertainReachKm = 10.0;
        /// <summary>
        /// A volcano's heat (0..<see cref="MaxActivity"/>) <paramref name="km"/> from it, falling linearly to 0. At 128 every
        /// cave cell below y 12 is lava, at 64 those up to y 8, so the deep lava thins out away from the vent: within about
        /// 29 km of an active volcano, 19 km of an older Holocene one and 9 km of an uncertain one. Springs give none.
        /// </summary>
        public static double Heat(SiteKind kind, double km)
        {
            var (peak, reach) = kind switch
            {
                SiteKind.Active => (ActivePeak, ActiveReachKm),
                SiteKind.Holocene => (HolocenePeak, HoloceneReachKm),
                SiteKind.Uncertain => (UncertainPeak, UncertainReachKm),
                _ => (0.0, 0.0),
            };
            return km >= reach ? 0 : peak * (reach - km) / reach;
        }

        /// <summary>The farthest any site's heat reaches (km).</summary>
        const double MaxReach = ActiveReachKm;
        const double KmPerDegree = 111.32;
        /// <summary>The smallest cos(latitude) <see cref="Activity"/> uses, so a degree of longitude never counts as less than
        /// 1 % of one at the equator near the poles.</summary>
        const double CosLatFloor = 0.01;
        static readonly Site[][] volcanoRows, springRows;

        // In the static constructor, not field initializers: the site arrays live in the generated parts of this partial
        // class, and the order of field initializers across parts is not defined.
        static Geothermal()
        {
            var volcanoes = new List<Site>();
            for (int i = 0; i < siteFiles.GvpKind.Length; i++)
                volcanoes.Add(new Site(siteFiles.GvpName[i], siteFiles.GvpLatLon[2 * i], siteFiles.GvpLatLon[2 * i + 1], (SiteKind)siteFiles.GvpKind[i]));
            var springs = new List<Site>();
            void AddSprings(float[] latLon, byte[] kind)
            {
                for (int i = 0; i < kind.Length; i++) springs.Add(new Site(null, latLon[2 * i], latLon[2 * i + 1], (SiteKind)(kind[i] & ~(Doubted | Unvouched | Added)),
                    (kind[i] & Added) != 0 ? 5 : 0, (kind[i] & Doubted) != 0 ? 3 : (kind[i] & Unvouched) != 0 ? 4 : int.MaxValue));
            }
            AddSprings(siteFiles.OsmSpringLatLon, siteFiles.OsmSpringKind);
            AddSprings(siteFiles.GeoNamesSpringLatLon, siteFiles.GeoNamesSpringKind);
            volcanoRows = Rows(volcanoes);
            springRows = Rows(springs);
            VolcanoCount = volcanoes.Count;
            SpringCount = springs.Count;
            bodies = BuildBodies();
        }

        static int Row(double lat) => Math.Clamp((int)Math.Floor(lat + 90), 0, 179);

        static Site[][] Rows(List<Site> sites)
        {
            var lists = new List<Site>[180];
            for (int i = 0; i < 180; i++) lists[i] = new();
            foreach (var s in sites) lists[Row(s.Lat)].Add(s);
            var result = new Site[180][];
            for (int i = 0; i < 180; i++) result[i] = lists[i].ToArray();
            return result;
        }

        /// <summary>Sites (for tests and the log).</summary>
        public static readonly int VolcanoCount, SpringCount;

        /// <summary>The hot springs and geysers between two latitudes that a world of these geothermal rules has.</summary>
        public static IEnumerable<Site> SpringsBetween(double latMin, double latMax, int rules)
        {
            for (int r = Row(latMin); r <= Row(latMax); r++)
                foreach (var s in springRows[r])
                    if (s.Lat >= latMin && s.Lat <= latMax && rules >= s.FirstRules && rules <= s.LastRules) yield return s;
        }

        /// <summary>The hot springs and geysers between two latitudes before any were checked (rules 3).</summary>
        public static IEnumerable<Site> SpringsBetween(double latMin, double latMax) => SpringsBetween(latMin, latMax, 3);

        /// <summary>The volcanoes between two latitudes.</summary>
        public static IEnumerable<Site> VolcanoesBetween(double latMin, double latMax)
        {
            for (int r = Row(latMin); r <= Row(latMax); r++)
                foreach (var s in volcanoRows[r])
                    if (s.Lat >= latMin && s.Lat <= latMax) yield return s;
        }

        /// <summary>Earth's geologic activity (0..<see cref="MaxActivity"/>) at a place: the most any volcano gives there.</summary>
        public static int Activity(double lat, double lon)
        {
            int row = Row(lat);
            double coslat = Math.Max(Math.Cos(lat * Math.PI / 180), CosLatFloor);
            double best = 0;
            for (int r = Math.Max(0, row - 1); r <= Math.Min(179, row + 1); r++)
            {
                foreach (var s in volcanoRows[r])
                {
                    double dLat = (s.Lat - lat) * KmPerDegree;
                    if (Math.Abs(dLat) >= MaxReach) continue;
                    double dLon = s.Lon - lon;
                    if (dLon > 180) dLon -= 360; else if (dLon < -180) dLon += 360;
                    dLon *= KmPerDegree * coslat;
                    if (Math.Abs(dLon) >= MaxReach) continue;
                    double heat = Heat(s.Kind, Math.Sqrt(dLat * dLat + dLon * dLon));
                    if (heat > best) best = heat;
                }
            }
            return Math.Min(MaxActivity, (int)Math.Round(best));
        }
    }
}
