using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// The wet and dry seasons of Earth's places for other mods (Seasons, SN-0001): one entry in
    /// <c>api.ObjectCache["earth:seasons"]</c> on each side while Earth's weather runs there, of .NET base types only, like
    /// <see cref="WeatherContract"/>. Earth gives the climate; what dries up when is the reader's rule. The game's own climate for a
    /// date answers with that year's warm and cold spells in it (EarthClimateHooks), so a month read from it on a few days is off by
    /// degrees (SN-0022): the normal months are here.
    /// </summary>
    public static class SeasonsContract
    {
        public const string Key = "earth:seasons";
        public const int Version = 1;
        /// <summary>What a month on a watered flood plain is worth, in mm of rain per °C of its mean (of 1 °C in colder ones, as Seasons counts them): the ground dries up below 2 (Walter
        /// and Lieth's dry line, which Seasons reads too), and its grass stands moist from 4.8. About what the air takes up there: some
        /// 1,300 mm a year at Cairo.</summary>
        const double WateredPerDegree = 5;

        /// <summary>The entry: <c>rain(x, z)</c> gives a block position's twelve months of rain, as <see cref="MonthlyRain"/>
        /// (null while <paramref name="model"/> is), <c>temperature(x, z)</c> its twelve of temperature, as <see cref="MonthlyTemperature"/>;
        /// <c>revision</c> changes whenever the weather is built, rebuilt or dropped. Any thread, and the same on every side.</summary>
        /// <param name="swing">By latitude and longitude, what the live temperature's year swings by now (SeasonDataLayer.Swing); null where there is none.</param>
        public static Dictionary<string, object> Build(Func<WeatherModel> model, Func<long> revision, Func<double, double, double[]> swing) => new()
        {
            ["owner"] = WeatherContract.Owner,
            ["version"] = Version,
            ["revision"] = revision ?? throw new ArgumentNullException(nameof(revision)),
            ["rain"] = new Func<double, double, double[]>((x, z) => MonthlyRain(model(), x, z)),
            // a member added within version 1 (SN-0022): readers do without it where it is missing
            ["temperature"] = new Func<double, double, double[]>((x, z) => MonthlyTemperature(model(), swing, x, z)),
        };

        /// <summary>How much warmer or colder than the place's year (the game's temperature of world generation there) each month
        /// normally is, in °C, January first, whatever the height. Null off the map, without the layer, and in a player's game
        /// until the place's tile has arrived, which <c>revision</c> does not tell.</summary>
        public static double[] MonthlyTemperature(WeatherModel model, Func<double, double, double[]> swing, double x, double z)
        {
            if (model == null) return null;
            var g = model.Geo.ToGeo(x, z);
            return g.InGutter || !(Math.Abs(g.Lat) <= 90) ? null : swing(g.Lat, g.Lon);
        }

        /// <summary>The normal rain of each month in mm, January first, as Earth's weather makes it; null off the map. On a dry land
        /// river's flood plain the flood waters the ground, so no month is worth less than a watered one (EA-0188).</summary>
        public static double[] MonthlyRain(WeatherModel model, double x, double z)
        {
            if (model == null) return null;
            var g = model.Geo.ToGeo(x, z);
            if (g.InGutter || !(Math.Abs(g.Lat) <= 90)) return null;
            Span<double> temperature = stackalloc double[WeatherData.Months];
            var rain = new double[WeatherData.Months];
            model.Data.MonthlyNormals(g.Lat, g.Lon, temperature, rain);
            double coast = model.Ground?.PrecipScale(g.Lat, g.Lon) ?? 1;
            double watered = model.Watered?.Invoke(g.Lat, g.Lon) ?? 0;
            for (int m = 0; m < rain.Length; m++) rain[m] = Math.Max(rain[m] * coast, watered * WateredPerDegree * Math.Max(temperature[m], 1));
            return rain;
        }
    }
}
