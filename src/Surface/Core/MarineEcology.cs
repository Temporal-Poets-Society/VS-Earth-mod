namespace EarthMap.Core
{
    public static class MarineEcology
    {
        // The sea is a separate water kind: saline inland lakes are not marine habitat.
        public const double MinimumWarmMonth = 20.0, MinimumMean = 18.0;

        public static bool CoralHabitat(in TerrainModel.Column c, in EarthData.ClimateSample climate)
            => !c.Gutter && !c.River && c.Water == TerrainColumns.WaterSea && c.WaterTop > c.Top
                && climate.TWarm >= MinimumWarmMonth && climate.TMean >= MinimumMean;
    }
}
