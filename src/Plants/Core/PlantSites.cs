using System;

namespace EarthMap.Core
{
    /// <summary>Reads a place of the world model as the plants' ranges want it.</summary>
    public static class PlantSites
    {
        /// <summary>Block patches are asked per 8x8-block cell (~0.006° at the reference scale, finer than the 0.015° boundary
        /// simplification): repeated attempts in a cell share one reading, at its centre.</summary>
        public static double CellCentre(int cell) => (cell << RegionalPlantCatalog.CellShift) + RegionalPlantCatalog.CellCentreOffset;

        /// <summary>The botanical country at a position; -1: none.</summary>
        /// <param name="water">For a plant that stands in open water, which may lie outside the countries.</param>
        public static int Region(TerrainModel model, BotanicalRegions regions, double x, double z, bool water)
        {
            var g = model.Geometry.ToGeo(x, z);
            if (g.InGutter || g.BeyondPole) return -1;
            // land patches tried over open sea never take the land fill (a ring search): they cannot grow there anyway
            var surface = water ? BotanicalRegions.Surface.Water
                : ColumnStore.Near(model, x, z).Water == TerrainColumns.WaterSea ? BotanicalRegions.Surface.Sea : BotanicalRegions.Surface.Land;
            return regions.At(g.Lat, g.Lon, surface);
        }

        /// <summary>Habitat for the catalogue's crops in zone worlds: arable zones hold at least half the weight (zones.json
        /// "arable"), or a river's green belt runs through dry land. Without zones every place counts as arable.</summary>
        /// <param name="watered">The place's <see cref="PlantSite.Watered"/>.</param>
        public static bool Arable(TerrainModel model, double x, double z, double watered)
            => model.Zones == null || model.Zones.ArableShare(model.ZoneDriversAt(x, z)) >= RegionalPlantCatalog.MinimumArableShare || watered >= RegionalPlantCatalog.MinimumRiparianWeight;

        /// <summary>The cell's site for the plants of a block patch, as world generation asks them there.</summary>
        /// <param name="water">See <see cref="Region"/>.</param>
        /// <param name="crop">Whether a crop asks, which wants land fit to till.</param>
        public static PlantSite OfPatch(TerrainModel model, SpeciesRanges living, BotanicalRegions regions, double x, double z, bool water, bool crop)
        {
            x = CellCentre((int)Math.Floor(x) >> RegionalPlantCatalog.CellShift); z = CellCentre((int)Math.Floor(z) >> RegionalPlantCatalog.CellShift);
            var site = At(model, living, model.Geometry.ToGeo(x, z), x, z);
            if (site.Place is not { Known: true })
            {
                site.Region = Region(model, regions, x, z, false);
                if (site.Region < 0 && water) site.Region = Region(model, regions, x, z, true);
            }
            site.Arable = !crop || Arable(model, x, z, site.Watered);
            return site;
        }

        /// <summary>The land at a block for a fruit tree, and for what a catalogue plant finds at one spot; crops find it arable.</summary>
        public static PlantSite OfBlock(TerrainModel model, PlacementCatalogue catalogue, double x, double z)
        {
            var g = model.TerrainGeoAt(x, z);
            var site = At(model, catalogue.Living, g, x, z);
            (site.Region, site.Arable) = (catalogue.RegionAt(g.Lat, g.Lon), true);
            return site;
        }

        /// <summary>Nothing grows outside the Earth. The botanical country and the land fit to till are the caller's to add.</summary>
        public static PlantSite At(TerrainModel model, SpeciesRanges living, in EarthGeometry.GeoPos g, double x, double z)
        {
            var climate = model.Data.SampleClimate(g.Lat, g.Lon);
            return At(model, g.InGutter || g.BeyondPole ? null : living?.PlaceAt(model.Data, climate, g.Lat, g.Lon), climate, x, z);
        }

        /// <param name="place">What the ranges read there.</param>
        public static PlantSite At(TerrainModel model, LivingPlace? place, in EarthData.ClimateSample climate, double x, double z)
            => new PlantSite
            {
                Place = place, Region = -1, Mean = climate.TMean, Cold = climate.TCold,
                // CR-E1: a river's green belt counts as arable and gives trees, animals and soil its rain; the plants read that
                // rain too, so crops along the Nile are not vetoed on Cairo's rain
                Rain = model.RiparianRain(x, z, climate.Rain), Watered = model.RiparianWeight(x, z, climate.Rain),
            };
    }
}
