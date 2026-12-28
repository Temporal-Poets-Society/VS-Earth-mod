using System;

namespace EarthMap.Core
{
    // (EA-0089, review W-19) the weather's value types, moved out of WeatherModel.cs unchanged
    /// <summary>Wind at a place: the air moves toward (X, Z) in world axes (+X east, +Z south); the length is the strength in
    /// vanilla's wind units (0 still, 0.15 light breeze, 0.3 medium, 0.6 strong breeze, 1 storm, 1.5 at most). Sea's convention.</summary>
    public readonly struct WeatherWind
    {
        public readonly double X, Z;

        public WeatherWind(double x, double z) { X = x; Z = z; }

        public double Strength => Math.Sqrt(X * X + Z * Z);

        /// <summary>Compass bearing the wind blows from: 0 north, 90 east, 180 south, 270 west.</summary>
        public double FromDegrees => Bearing(-X, -Z);

        public WeatherWind WithStrength(double s)
        {
            double l = Strength;
            return l < 1e-9 ? new WeatherWind(s, 0) : new WeatherWind(X / l * s, Z / l * s);
        }

        /// <summary>Positive = clockwise seen from above (compass direction increases).</summary>
        public WeatherWind Rotated(double radians)
        {
            double c = PortableMath.Cos(radians), s = PortableMath.Sin(radians);
            return new WeatherWind(X * c - Z * s, X * s + Z * c);
        }

        public static WeatherWind operator +(WeatherWind a, WeatherWind b) => new WeatherWind(a.X + b.X, a.Z + b.Z);
        public static WeatherWind operator *(WeatherWind a, double k) => new WeatherWind(a.X * k, a.Z * k);

        /// <summary>Compass bearing of a direction in world axes (north = -Z).</summary>
        public static double Bearing(double x, double z)
        {
            if (x * x + z * z < 1e-18) return 0;
            double deg = PortableMath.Atan2(x, -z) * 180 / Math.PI;
            return deg < 0 ? deg + 360 : deg;
        }

        static readonly string[] Points = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };

        public static string CompassName(double bearing) => Points[(int)Math.Round((bearing % 360 + 360) % 360 / 22.5) % 16];

        public override string ToString() => $"{Strength:0.00} from {CompassName(FromDegrees)}";
    }

    /// <summary>The weather's settings for one world (from the config; the same on every side).</summary>
    public sealed class WeatherSettings
    {
        /// <summary>Weather hours per game hour: 1 = fronts and storms move and change at their real speed (km/h, with the map's
        /// own kilometres per block), so a rainy morning lasts a morning. Higher: more weather per season, faster changes.</summary>
        public double Pace = 1;
        /// <summary>Multiplies how often it rains everywhere (the real monthly rain chance at 1).</summary>
        public double RainFrequency = 1;
        /// <summary>Multiplies how often storms form (real yearly counts at 1).</summary>
        public double StormFrequency = 1;
        /// <summary>Strength of the day-to-day wind changes on top of the prevailing winds.</summary>
        public double Variability = 1;
        /// <summary>Strength of the gusts.</summary>
        public double Gusts = 1;
        public double DaysPerYear = 108;
        public double HoursPerDay = 24;
        /// <summary>The world's weather rules (EarthParams.WeatherModelRules; EarthWeather.RulesVersion is the newest). Every
        /// world this build runs has 9 to 12 (decision 0122: rules 5 to 8 were the release candidates' and are gone). Rules 9
        /// has all of the earlier ones: the low cloud decks over cold upwelling seas (EA-0023), hail from Earth's thunderstorms (EA-0019)
        /// and the weather's own warm and cold spells (EA-0025) of rules 6; the ground under the weather (Core.WeatherGround,
        /// EA-0021, EA-0060) and more thunder in hot dry months (EA-0022) of rules 7; the rain in events as long as at the
        /// airports (EA-0020), the temperature anomaly over 32-block cells and ten-minute steps (EA-0073) and hail that hurts
        /// (EA-0093) of rules 8; more thunder over West and Central Africa (EA-0074) of rules 9. Rules 10 (the fix window,
        /// December 2026): the flags below, every one off in rules 9. Rules 11 (EA-0337; new worlds from then):
        /// NoVanillaNoise, off in 10. Rules 12 (EA-0094; new worlds from then): WetDayMap.</summary>
        public int Rules = Newest;
        /// <summary>The newest weather rules this build has (EarthWeather.RulesVersion).</summary>
        public const int Newest = 12;

        /// <summary>(Rules 10, EA-0102) The trades' easterly and the monsoon's westerly blended across the equator.</summary>
        public bool SmoothEquator => Rules >= 10;
        /// <summary>(Rules 10, EA-0114) A storm's rain faded to nothing at its outer radius.</summary>
        public bool StormEdgeFade => Rules >= 10;
        /// <summary>(Rules 10, EA-0114) The cold seas' deck and sea fog reach inland from the nearest sea.</summary>
        public bool CoastalDecks => Rules >= 10;
        /// <summary>(Rules 10, EA-0297) The rain fields steered with the storms' cos(latitude) floor.</summary>
        public bool OneSteeringClamp => Rules >= 10;
        /// <summary>(Rules 10, EA-0272) From these rules the live temperature's sunrise and sunset are taken at the day's
        /// start (EarthClimateHooks reads the world's rules, with or without Earth's weather on).</summary>
        public const int SunFromDayStartRules = 10;
        /// <summary>(Rules 11, EA-0337) Vanilla's world-wide date-only temperature noise is taken out wherever the spells are
        /// added to the live temperature, so the day-to-day spread is the spells' alone (EarthClimateHooks).</summary>
        public bool NoVanillaNoise => Rules >= 11;
        /// <summary>(Rules 12, EA-0094) How many days a month's rain falls on, place by place (Core.WeatherWetDays).</summary>
        public bool WetDayMap => Rules >= 12;
    }

    /// <summary>(Weather rules 7) Fog at one place and moment (WeatherModel.FogAt).</summary>
    public struct WeatherFog
    {
        /// <summary>0..1: fog lying on the ground or the sea (a layer the game draws as flat fog).</summary>
        public double Ground;
        /// <summary>0..1: how much the air itself is thick (the game's distance fog): in fog and heavy rain.</summary>
        public double Air;
        /// <summary>Whether the ground fog is the cold sea's (a layer from the sea up) rather than the land's own.</summary>
        public bool Sea;
    }

    /// <summary>Everything about the weather at one place and moment (WeatherModel.Sample).</summary>
    public struct WeatherSample
    {
        public double Lat, Lon, YearRel;
        /// <summary>The month's normal precipitation here, mm/day.</summary>
        public double NormalPrecip;
        /// <summary>The month's normal temperature (sea-level equivalent), °C.</summary>
        public double NormalTemp;
        /// <summary>0..1: how much of the time it rains here this month (the climate's rain chance).</summary>
        public double RainChance;
        /// <summary>0..1: share of showers and thunderstorms (vs. long frontal rain).</summary>
        public double Convective;
        /// <summary>Vanilla's "rain cloudness": above 0.5 it rains (precipitation = cloudness - 0.5); 0..0.5 the rain clouds
        /// gather before it starts (WeatherSystemBase.GetRainCloudness).</summary>
        public double Cloudness;
        /// <summary>0..1: how much of the sky has clouds (for the cloud patterns).</summary>
        public double CloudCover;
        /// <summary>Air pressure at sea level, hPa.</summary>
        public double Pressure;
        public WeatherWind Wind, Prevailing;
        /// <summary>The storm whose winds are strongest here, or null.</summary>
        public WeatherStorms.Storm Storm;
        /// <summary>0..1: how strongly a thunderstorm is overhead (0 none; WeatherModel.ThunderAt).</summary>
        public double Thunder;
        /// <summary>(Weather rules 8) This moment's rain over the month's mean while it rains (0 when dry), uncut by the drawn
        /// intensity's cap: WeatherModel.RainMmPerHour reads it where <see cref="HasRainShare"/>.</summary>
        public double RainShare;
        public bool HasRainShare;

        public double Precipitation => Math.Max(0, Cloudness - 0.5);
    }
}
