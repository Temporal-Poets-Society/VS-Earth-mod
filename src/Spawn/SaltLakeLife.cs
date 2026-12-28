using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods.NoObf;

namespace EarthMap
{
    /// <summary>
    /// EA-0206 (decision 0150): no sea plants and no sea fish in a very salty lake (salt lake rules 1). The game knows one salt
    /// water, and puts the sea's life in all of it. The plants are kept out by a prefix on vanilla's block patches (PatchVanilla,
    /// Feature.SaltLakePlants), the fish by <see cref="WaterSpawnDepth"/>, which sees each water animal's place last.
    /// </summary>
    static class SaltLakeLife
    {
        /// <summary>Whether this column is a salt lake in which nothing of the sea lives.</summary>
        internal static bool Bare(TerrainModel model, int x, int z)
        {
            if (model == null || model.SaltLakeRules < 1) return false;
            var g = model.TerrainGeoAt(x, z);
            // the open sea, where nearly every question comes from, needs no column (the spawner asks while it holds chunk locks)
            return model.BareSaltLakeAt(g.Lat, g.Lon) && model.Data.SampleTerrain(g.Lat, g.Lon).Ocean < OpenSea
                && ColumnStore.Near(model, x, z).Water == TerrainColumns.WaterSaltLake;
        }

        /// <summary>The sea's share of terrain.bin's cells round a place from which on no salt lake lies there.</summary>
        const float OpenSea = .95f;

        /// <summary>Whether a creature that spawns inside this block is one of the sea.</summary>
        internal static bool OfTheSea(AssetLocation insideBlock) => insideBlock?.Path.StartsWith("saltwater", StringComparison.Ordinal) == true;

        /// <summary>BlockPatch.Generate: a patch of the sea's floor stays out of a very salty lake.</summary>
        internal static bool PatchPrefix(BlockPatch __instance, int posX, int posZ)
            => __instance?.Placement != EnumBlockPatchPlacement.UnderSeaWater
                || WorldGenerationContext.Current?.Passes.Current is not { Active: true } gen || !Bare(gen.Model, posX, posZ);
    }
}