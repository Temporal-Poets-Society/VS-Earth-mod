using System;

namespace EarthMap.Core
{
    // (EA-0089, review W-19) WeatherModel, fog (rules 7) and the month's cover; moved unchanged from WeatherModel.cs
    public sealed partial class WeatherModel
    {
        // ------------------------------------------------------------------------------------------ fog (rules 7)

        // The fog rules' ramps (From..To): night around 4.5 solar hours, settled pressure (hPa above 1013), sea fog under a
        // low deck, humid air (its divisor 0.6 + 0.22 per °C above freezing), radiation fog (ground °C, night hours, cover, wind m/s),
        // recent and heavy rain; shares 0..1.
        const double FogNightHour = 4.5, FogNightFrom = -0.35, FogNightTo = 0.35, FogSeaFrom = 0.5, FogHumidFrom = 0.2, FogHumidTo = 1.0,
            FogHumidBase = 0.6, FogHumidPerDegree = 0.22, FogLongNightFrom = 10.5, FogLongNightTo = 14.5, FogClearFrom = 0.3,
            FogClearTo = 0.75, FogCalmFrom = 2.5, FogRecentFrom = 0.45, FogRecentTo = 0.6, FogRecentMoisture = 0.5, FogRainWeight = 0.35,
            FogRainFrom = 0.55, FogRainTo = 0.95, FogAirFromGround = 0.5;
        const int FogSettledFrom = -1, FogSettledTo = 4, FogSeaTo = 1, FogCoolFrom = 13, FogCoolTo = 23, FogCalmTo = 6;
        // Vanilla's fog units (flat fog per 250, distance fog per 1000) and the sea-fog layer's height, blocks above sea.
        internal const int FogFlatDensityDivisor = 250, FogBaseOffset = 1, FogAirDensityDivisor = 1000, FogSeaTopMin = 3, FogSeaTopFallback = 8,
            FogLandGroundMin = 1;
        internal const double FogAirDensity = 35;

        /// <summary>
        /// (Weather rules 7, EA-0026) Fog at a place and game time (both 0 in worlds before rules 7, which keep vanilla's
        /// patterns' fog and mist):
        ///  - sea fog: the cold upwelling seas' low cloud deck (<see cref="LowCloudDeck"/>) down on the water and the coast
        ///    under settled weather (high pressure), over land at night and in the morning only (Lima's garúa, the Namib's and
        ///    California's coastal fog);
        ///  - radiation fog over land: a clear, calm night or morning in the cool season after rain has wetted the ground (in
        ///    the last day and a half), more in a humid month (its precipitation against what its warmth evaporates, as for
        ///    thunderstorm rain): the fog of a front's clearing night, the Central Valley's tule fog, the Po plain's autumn
        ///    and winter fog; none in the desert, little in the tropics;
        ///  - rain: heavy rain thins the air's visibility.
        /// <paramref name="metres"/>: the ground's height (its temperature for the cool season). Not fitted: checked against
        /// the share of days with heavy fog (WT02) at the US first-order stations of GHCN-Daily (WeatherTests fog).
        /// </summary>
        public WeatherFog FogAt(double x, double z, double hours, double metres = 0)
        {
            var s = new WeatherSample();
            Rain(x, z, hours, ref s, true, out var n, out var st, out _, out _);
            double hour = HourOfDay(x, hours);
            // 1 from midnight to about 9, 0 from noon to 9 pm (local time where the sky follows the longitude)
            double night = WeatherNoise.SmoothStep(FogNightFrom, FogNightTo, PortableMath.Cos(2 * Math.PI * (hour - FogNightHour) / 24));
            double land = Math.Clamp(n.Land, 0, 1);
            // settled weather: high pressure, no front or storm near (the large-scale field's dry side)
            double settled = WeatherNoise.SmoothStep(FogSettledFrom, FogSettledTo, s.Pressure - 1013);
            // only a strong deck comes down to the sea (its strength follows the upwelling's season)
            double sea = WeatherNoise.SmoothStep(FogSeaFrom, FogSeaTo, DeckStrength(s.Lat, s.Lon, s.YearRel, n)) * settled * (1 - land * (1 - night));
            double groundT = n.Temp - GroundLapse * Math.Max(0, metres);
            double humid = WeatherNoise.SmoothStep(FogHumidFrom, FogHumidTo, n.Precip / (FogHumidBase + FogHumidPerDegree * Math.Max(0, groundT)));
            double cool = 1 - WeatherNoise.SmoothStep(FogCoolFrom, FogCoolTo, groundT);
            // long nights: the ground cools for longer (autumn and winter, not the spring's equal clear nights)
            double longNight = WeatherNoise.SmoothStep(FogLongNightFrom, FogLongNightTo, NightHours(s.Lat, s.YearRel));
            double clear = 1 - WeatherNoise.SmoothStep(FogClearFrom, FogClearTo, s.CloudCover);
            double windMs = Wind(x, z, hours, s.Lat, n, s.Prevailing, st, false).Strength * MetersPerSecondPerUnit;
            double calm = 1 - WeatherNoise.SmoothStep(FogCalmFrom, FogCalmTo, windMs);
            // the ground wet from rain in the last day: a front's clearing night (the commonest radiation fog)
            double recent = Math.Max(Cloudness(x, z, hours - FogRainHours), Cloudness(x, z, hours - 2 * FogRainHours));
            double moist = WeatherNoise.SmoothStep(FogRecentFrom, FogRecentTo, recent) * (FogRecentMoisture + FogRecentMoisture * humid);
            double radiation = land * moist * cool * longNight * clear * calm * night;
            double rain = FogRainWeight * WeatherNoise.SmoothStep(FogRainFrom, FogRainTo, s.Cloudness);
            double ground = Math.Max(sea, radiation);
            return new WeatherFog { Ground = ground, Air = Math.Max(rain, FogAirFromGround * ground), Sea = sea >= radiation && sea > 0 };
        }

        /// <summary>Hours of night at a latitude and time of year (0..1 from January): the sun's declination over the
        /// calendar year and the sunset hour angle, without twilight; 0 or 24 beyond the polar circles.</summary>
        public static double NightHours(double lat, double yearRel)
        {
            double decl = -23.44 * Math.PI / 180 * PortableMath.Cos(2 * Math.PI * (yearRel + 10 / 365.0));
            // (ER-17) tan and acos from PortableMath's sine, cosine and atan2, so the fog is the same bits on every system
            double phi = lat * Math.PI / 180;
            double x = -(PortableMath.Sin(phi) / PortableMath.Cos(phi)) * (PortableMath.Sin(decl) / PortableMath.Cos(decl));
            if (x <= -1) return 0;
            if (x >= 1) return 24;
            return 24 - 24 / Math.PI * PortableMath.Atan2(Math.Sqrt((1 - x) * (1 + x)), x);
        }

        /// <summary>Hours back to look for the rain that wets the ground for radiation fog (and twice that).</summary>
        const double FogRainHours = 9;

        /// <summary>The month's mean cloud cover at a place (the reanalysis', with the cold-water decks of rules 6): what
        /// a sample's cover moves around.</summary>
        public double MonthCover(double x, double z, double hours)
        {
            Place(x, z, hours, out double lat, out double lon, out double yr, out var n);
            double c = double.IsNaN(n.Cloud) ? MeanCloudFor(n.Precip) : n.Cloud;
            return LowCloudDeck(c, lat, lon, yr, n);
        }
    }
}
