using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Earth's map regions: the climate map gets the real temperature and rainfall (so soil, grass, trees and crops follow the
    /// real climate), the ocean map the real sea (both as layers wrapped around vanilla's GenMaps, installed once per server
    /// start), and the forest and shrub maps the real climate's potentials (each new map region).
    /// </summary>
    static class RegionMaps
    {
        // the climate and ocean layers' seeds apart from the world seed; the shrub map's base and share of vanilla's
        const int ClimateSeedSalt = 4242, OceanSeedSalt = 4343, ShrubBase = 40;
        const double ShrubPerVanilla = 0.9;
        /// <summary>Wraps vanilla's climate layer and replaces its ocean layer (once: a layer already Earth's is kept); false
        /// when vanilla's map generator isn't there (EarthWorldGen refuses the world then, decision 0083).</summary>
        internal static bool Install(ICoreServerAPI sapi, TerrainModel model, long noiseSeed, ILogger logger, IPassState passes)
        {
            var genMaps = sapi.ModLoader.GetModSystem<GenMaps>();
            if (genMaps?.climateGen == null)
            {
                logger.Error("Vanilla GenMaps not found; Earth climate not applied.");
                return false;
            }
            var wc = sapi.WorldManager.SaveGame.WorldConfiguration;
            float tempMul = wc.GetString("globalTemperature", "1").ToFloat(1);
            float rainMul = wc.GetString("globalPrecipitation", "1").ToFloat(1);
            int regionSize = sapi.WorldManager.RegionSize;
            if (!(genMaps.climateGen is EarthClimateLayer))
            {
                genMaps.climateGen = new EarthClimateLayer(LayerSeed(noiseSeed, ClimateSeedSalt), genMaps.climateGen, model, (double)regionSize / genMaps.noiseSizeClimate, tempMul, rainMul, passes);
            }
            if (!(genMaps.oceanGen is EarthOceanLayer))
            {
                genMaps.oceanGen = new EarthOceanLayer(LayerSeed(noiseSeed, OceanSeedSalt), model, (double)regionSize / genMaps.noiseSizeOcean, passes);
            }
            return true;
        }

        /// <summary>
        /// Forests where the real climate grows them: vanilla's forest map (noise, already reduced where it's dry or cold)
        /// is scaled by the forest potential from the real climate (warmest month above ~10 °C = below the tree line,
        /// and moist enough), so the Amazon and the taiga are wooded and the steppe and tundra are open.
        /// </summary>
        internal static void ForestAndShrubs(ICoreServerAPI sapi, TerrainModel model, IMapRegion region, int regionX, int regionZ)
        {
            var map = region.ForestMap;
            if (map?.Data == null || map.Data.Length == 0) return;
            int inner = map.InnerSize;
            double bpp = (double)sapi.WorldManager.RegionSize / inner;
            // forest rules 1 (EA-0231): the closed forest's map before the fire regime's cut, no vanilla noise; the tree pick
            // keeps each try by its column's class (meadows, steppe and its groves, fire, gaps: OpenLandField). World Map reads
            // the same value (TerrainModel.ForestMapValue, WM-0063).
            for (int j = 0; j < map.Size; j++)
            {
                for (int i = 0; i < map.Size; i++)
                {
                    double x = (regionX * inner + i - map.TopLeftPadding) * bpp, z = (regionZ * inner + j - map.TopLeftPadding) * bpp;
                    int k = j * map.Size + i;
                    map.Data[k] = model.ForestMapValue(x, z, map.Data[k]);
                }
            }
            // shrubs likewise: none on desert sand, few in the steppe at the edge of a river's green belt
            var shrubs = region.ShrubMap;
            if (shrubs?.Data == null || shrubs.Data.Length == 0) return;
            inner = shrubs.InnerSize;
            bpp = (double)sapi.WorldManager.RegionSize / inner;
            for (int j = 0; j < shrubs.Size; j++)
            {
                for (int i = 0; i < shrubs.Size; i++)
                {
                    double x = (regionX * inner + i - shrubs.TopLeftPadding) * bpp, z = (regionZ * inner + j - shrubs.TopLeftPadding) * bpp;
                    int k = j * shrubs.Size + i;
                    shrubs.Data[k] = (int)Math.Clamp(model.ShrubPotential(x, z) * (ShrubBase + ShrubPerVanilla * shrubs.Data[k]), 0, 255);
                }
            }
        }

        /// <summary>A layer's seed from the world's saved seed: the int sum, wrapping, that the game's int seed gave.</summary>
        internal static int LayerSeed(long noiseSeed, int salt) => unchecked((int)noiseSeed + salt);
    }

    /// <summary>The ocean map (oceanicity 0..255): the real sea, and the seam sea.</summary>
    public class EarthOceanLayer : MapLayerBase
    {
        readonly TerrainModel model;
        readonly double blocksPerPixel;
        readonly IPassState passes;

        internal EarthOceanLayer(long seed, TerrainModel model, double blocksPerPixel, IPassState passes) : base(seed)
        {
            this.model = model;
            this.blocksPerPixel = blocksPerPixel;
            this.passes = passes;
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            using var fetch = FineElevation.Generating();
            var result = new int[sizeX * sizeZ];
            try { Fill(result, xCoord, zCoord, sizeX, sizeZ); }
            // (FP-01) the server stops before its game runs: nothing is saved, the start ends without this map
            catch (ServerStoppingException) when (passes.StoppingBeforeRunning) { }
            return result;
        }

        void Fill(int[] result, int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    var g = model.TerrainGeoAt((xCoord + x) * blocksPerPixel, (zCoord + z) * blocksPerPixel);
                    // the gutter is open sea, except where it carries Antarctica across (then the seam point's own value)
                    double o = g.InGutter && !model.GutterBridgedAt((zCoord + z) * blocksPerPixel, g) ? 1 : model.Data.SampleTerrain(g.Lat, g.Lon).Ocean;
                    // islands from their outlines are land the grid doesn't have
                    if (o > 0 && !g.InGutter && model.Islands != null && model.Islands.IsLand(g.Lat, g.Lon)) o = 0;
                    // near the big land's coasts the outline decides (worlds with Coasts)
                    else if (!g.InGutter && model.CoastLandAt(g.Lat, g.Lon, out bool land)) o = land ? 0 : Math.Max(o, 0.5);
                    result[z * sizeX + x] = (int)Math.Round(255 * o);
                }
            }
        }
    }
}
