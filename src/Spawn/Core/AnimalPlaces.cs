namespace EarthMap.Core
{
    /// <summary>Reads a place of the world model as the animals' ranges want it, without its trees and shrubs.</summary>
    public static class AnimalPlaces
    {
        /// <summary>The mean of the warmest month (°C) at the tree line, as in fauna-vanilla.json.</summary>
        internal const double TreeLine = 6;

        /// <param name="y">The ground's block height.</param>
        /// <param name="region">The botanical country.</param>
        /// <param name="living">What the species' ranges read there; null: they aren't asked.</param>
        public static AnimalPlace At(TerrainModel model, in EarthGeometry.GeoPos g, in EarthData.ClimateSample climate, double y, int region, LivingPlace? living)
        {
            double lapse = model.LapseOf(model.Vertical.Elevation(y), ClimateSampler.NoFloor);
            return new AnimalPlace(g.Lat, g.Lon, region, climate.TMean - lapse,
                model.LocalAlpineEcology ? climate.TWarm - lapse : double.NaN, climate.Rain, Living: living, Lapse: lapse,
                Feeds: climate.Aridity >= SpawnSearch.DriestStart && climate.TWarm - lapse >= TreeLine);
        }
    }
}
