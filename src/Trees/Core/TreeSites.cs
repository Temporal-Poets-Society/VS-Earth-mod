using System;

namespace EarthMap.Core
{
    /// <summary>Reads a place of the world model as the trees' catalogue wants it; its water, soil and forest are the caller's.</summary>
    public static class TreeSites
    {
        /// <summary>What all trees of a chunk share: the climate at its centre.</summary>
        /// <param name="Cold">Coldest and warmest month (°C) at the ground there.</param>
        internal readonly record struct Chunk(EarthGeometry.GeoPos Centre, EarthData.ClimateSample Climate, double Elevation, float Cold, float Warm)
        {
            public static Chunk At(TerrainModel model, int chunkX, int chunkZ)
            {
                var g = model.Geometry.ToGeo(chunkX * RegionalTreePicker.ChunkSize + RegionalTreePicker.ChunkCentre, chunkZ * RegionalTreePicker.ChunkSize + RegionalTreePicker.ChunkCentre);
                var climate = model.Data.SampleClimate(g.Lat, g.Lon);
                double elevation = Math.Max(0, model.Data.ElevBilinear(g.Lat, g.Lon));
                return new Chunk(g, climate, elevation, (float)(climate.TCold - ZoneDrivers.LapseRate * elevation), (float)(climate.TWarm - ZoneDrivers.LapseRate * elevation));
            }
        }

        /// <summary>The country and the sky at the planting position itself: shores, islands and borders run through chunks.</summary>
        /// <param name="rain">The chunk's rain.</param>
        internal static void AddCountry(ref TreeSite site, TerrainModel model, RegionalTreeCatalog catalog, double x, double z, float rain)
        {
            if (!site.OutsideEarth)
            {
                site.Region = catalog.Geography.FindBlended(site.Lat, site.Lon);
                site.Place = catalog.Living?.PlaceAt(model.Data, site.Lat, site.Lon);
            }
            if (site.Place != null && !model.LocalAlpineEcology) AddWater(ref site, model, x, z, rain);
        }

        /// <summary>The water a river or a lake brings to the ground. In a river's flood it is all a tree needs, for its roots reach it.</summary>
        internal static void AddWater(ref TreeSite site, TerrainModel model, double x, double z, double rain)
        {
            site.Flooded = model.FloodWater(x, z, rain);
            site.Watered = site.Flooded >= 1 ? 1 : Math.Max(site.Flooded, model.RiparianWeight(x, z, rain));
        }

        /// <summary>The share of the tries that the mountains and the hot deserts let through. A desert river's flood is no desert to a
        /// tree; its shrubs stay as few as the desert's, so the plain stays open.</summary>
        internal static double Planting(in TreeSite site, double ambientRain, double drySummer, bool shrubs)
            => MountainEcology.PlantingSuitability(site.Lat, site.Lon, site.Elevation, site.WarmMonth,
                site.InFlood && !shrubs ? Math.Max(ambientRain, ClimateSampler.HotDesertRain) : ambientRain, shrubs, site.Wet, drySummer);

        /// <summary>A block as a tree's country and climate read it (<see cref="RegionalTreeCatalog.Country"/>).</summary>
        /// <param name="y">The ground's block height.</param>
        internal static TreeSite At(TerrainModel model, RegionalTreeCatalog catalog, double x, double y, double z)
        {
            var chunk = Chunk.At(model, (int)Math.Floor(x / RegionalTreePicker.ChunkSize), (int)Math.Floor(z / RegionalTreePicker.ChunkSize));
            var g = model.Geometry.ToGeo(x, z);
            var site = new TreeSite
            {
                Lat = g.Lat, Lon = g.Lon, Elevation = model.Vertical.Elevation(y), OutsideEarth = g.InGutter || g.BeyondPole, Region = -1,
                ColdMonth = chunk.Cold, WarmMonth = chunk.Warm,
            };
            AddCountry(ref site, model, catalog, x, z, (float)chunk.Climate.Rain);
            // (the pick has these two from the game's climate map, which holds the same climate in whole degrees and steps of rain)
            var climate = model.Data.SampleClimate(g.Lat, g.Lon);
            if (model.LocalAlpineEcology && model.FloodWater(x, z, climate.Rain) > 0) AddWater(ref site, model, x, z, climate.Rain);
            site.Temp = (int)Math.Round(climate.TMean - ZoneDrivers.LapseRate * site.Elevation);
            site.Rain = (int)Math.Round(model.RiparianRain(x, z, climate.Rain));
            return site;
        }
    }
}
