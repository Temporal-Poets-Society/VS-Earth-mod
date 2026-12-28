namespace EarthMap.Core
{
    /// <summary>/earthweather's text that needs no game.</summary>
    public static class WeatherCommandText
    {
        /// <summary>(EA-0336) The line /earthweather adds while /weather setprecip holds the precipitation: Earth's weather patches
        /// step aside then, so the game draws vanilla's rain, fog and mist, while the report still reads Earth's model.</summary>
        public static string PrecipitationOverride(bool overridden)
            => overridden ? "\n/weather setprecip is set: the drawn rain, fog and mist are vanilla's until /weather setprecipa." : "";
    }
}
