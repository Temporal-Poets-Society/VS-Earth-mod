using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace EarthMap
{
    /// <summary>
    /// No natural spawns of a vanilla land animal outside where it lives, in worlds with regional fauna. All of it is data in
    /// fauna-vanilla.json, not code: its range (decision 0031, 1318 ranges 0054), its climate and habitat and its territories
    /// (EA-0346, <see cref="AnimalTerritories"/>), and in worlds with real-altitude ecology its "minWarmMonth" at the spawn's
    /// real elevation (goats up to a thawing summer; alpine animals up to the snow line, 0.5 °C; the rest up to the tree line,
    /// 6 °C). Animals without an entry are not limited; chickens and butterflies have a range and an altitude limit only.
    /// Three patches (bound by PatchVanilla): vanilla's worldgen creature placement, the herds it tries there (EA-0385) and its
    /// runtime spawner.
    /// </summary>
    static class SpawnRangeGuards
    {
        /// <param name="map">Where the region's forest and shrub maps are read.</param>
        /// <param name="inSpawner">Asked by the runtime spawner, which must not wait for the open land.</param>
        static bool MayLive(EntityProperties type, BlockPos pos, IBlockAccessor map, bool inSpawner)
        {
            var w = WorldGenerationContext.Current;
            if (w == null || type?.Code == null || AnimalLimits.KindOf(type.Code) is not string path) return true;
            var territories = AnimalLimits.Territories;
            if (territories == null || !territories.Covers(path)) return InsideItsRange(w, path, pos);
            return PlaceAt(w, pos, out var place, living: true) && territories.InItsCountry(path, place)
                && (!inSpawner || ForestLimits.Ready(pos)) && AddTrees(w, pos, RegionAt(map, pos), ref place) && territories.Lives(path, RingX(w, pos), pos.Z, place);
        }

        /// <summary>Whether a herd of this animal comes with the new land here: the game tries more often than it would by itself
        /// (<see cref="HerdNumbers"/>), and where enough kinds live most of those tries are let go.</summary>
        static bool HerdComes(EntityProperties type, BlockPos pos, IMapRegion region)
        {
            var w = WorldGenerationContext.Current;
            if (w == null || AnimalLimits.Territories is not { } territories || type?.Code == null || AnimalLimits.KindOf(type.Code) is not string path || !territories.ComesInMore(path)) return true;
            return PlaceAt(w, pos, out var place, living: true) && territories.InItsCountry(path, place)
                && AddTrees(w, pos, region, ref place) && territories.HerdComes(path, RingX(w, pos), pos.Z, place);
        }

        static IMapRegion RegionAt(IBlockAccessor map, BlockPos pos) => map?.GetMapChunkAtBlockPos(pos)?.MapRegion;

        /// <summary>The column's x for the territories: where the ring closes without a strip of sea, the land past the jump line is
        /// the other end's and has its animals.</summary>
        static int RingX(WorldGenerationContext w, BlockPos pos) => w.Model.RealSeam ? (int)w.Model.Geometry.WrapX(pos.X) : pos.X;

        /// <summary>The ground's climate at a spawn position. Without sampling the terrain: the spawner asks often, and holds
        /// chunk locks. False in the sea strip at the seam and beyond the poles, where nothing lives.</summary>
        /// <param name="living">Also what the species' ranges read here.</param>
        static bool PlaceAt(WorldGenerationContext w, BlockPos pos, out AnimalPlace place, bool living)
        {
            place = default;
            var g = w.Model.TerrainGeoAt(pos.X, pos.Z);
            if (g.InGutter || g.BeyondPole) return false;
            var climate = w.Model.Data.SampleClimate(g.Lat, g.Lon);
            place = AnimalPlaces.At(w.Model, g, climate, pos.Y, w.Rules.FaunaRanges.RegionAt(g.Lat, g.Lon),
                living ? w.Rules.Living?.PlaceAt(w.Model.Data, climate, g.Lat, g.Lon) : null);
            return true;
        }

        /// <summary>The trees that stand here and the shrubs, from the region's maps as the game reads them; false where the
        /// land isn't loaded.</summary>
        static bool AddTrees(WorldGenerationContext w, BlockPos pos, IMapRegion region, ref AnimalPlace place)
        {
            if (region?.ForestMap == null || region.ShrubMap == null) return false;
            int size = w.Api.WorldManager.RegionSize;
            float At(IntDataMap2D densities) => (densities.GetUnpaddedIntLerpedForBlockPos(pos.X, pos.Z, size) & 0xFF) / 255f;
            place = place with { Trees = ForestLimits.Standing(At(region.ForestMap), pos), Shrubs = At(region.ShrubMap) };
            return true;
        }

        /// <summary>The range and the altitude limit alone, for an animal that is in no territories; a freshwater fish's range is its river basins.</summary>
        static bool InsideItsRange(WorldGenerationContext w, string path, BlockPos pos)
        {
            var data = w.Rules.FaunaRanges;
            if (AnimalLimits.FaunaOff(w)) return true;
            if (w.Params.VanillaFaunaRanges >= 1 && w.Rules.RiverFish is { } fish && fish.Knows(path))
            {
                var g = w.Model.TerrainGeoAt(pos.X, pos.Z);
                return !g.InGutter && !g.BeyondPole && fish.Lives(path, g.Lat, g.Lon);
            }
            if (data == null) return true;
            bool ranges = w.Params.VanillaFaunaRanges >= 1 && data.Covers(path);
            double minWarm = w.Model.LocalAlpineEcology ? data.MinWarmMonth(path) : double.NaN;
            if (!ranges && double.IsNaN(minWarm)) return true;
            return !PlaceAt(w, pos, out var place, living: false) || (!ranges || data.Allows(path, place)) && !(place.Warm < minWarm);
        }

        /// <summary>/earth where and /earth fauna: the vanilla animals of this ground, by the questions the game asks.</summary>
        internal static IEnumerable<string> Describe(WorldGenerationContext w, BlockPos ground)
        {
            var ranges = w.Rules.FaunaRanges;
            if (ranges == null) { yield return "Vanilla animals: no ranges loaded (not limited)."; yield break; }
            if (w.Rules.RiverFish is { } fish && !AnimalLimits.FaunaOff(w) && w.Model.TerrainGeoAt(ground.X, ground.Z) is { InGutter: false, BeyondPole: false } river)
                yield return "Fish of the rivers and lakes here: " + (string.Join(", ", fish.At(river.Lat, river.Lon)) is { Length: > 0 } names ? names : "none") + ".";
            if (w.Model.GetColumn(ground.X, ground.Z).Water != TerrainColumns.WaterNone) { yield return "Vanilla animals of this ground: none, it lies under water."; yield break; }
            var territories = AnimalLimits.Territories;
            bool known = PlaceAt(w, ground, out var place, living: true);
            bool land = known && AddTrees(w, ground, RegionAt(w.Api.World.BlockAccessor, ground), ref place);
            var here = new List<string>();
            var near = new List<string>();
            int total = 0;
            foreach (string key in ranges.Keys)
            {
                if (territories != null && ranges.Decides(key) && !territories.Covers(key)) continue;   // not in the installed game
                total++;
                if (territories?.Covers(key) != true) { if (InsideItsRange(w, key, ground)) here.Add(key); }
                else if (land && territories.Lives(key, RingX(w, ground), ground.Z, place)) here.Add(key);
                else if (land && territories.Chance(key, place) is > 0 and var chance) near.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} ({1:0}%)", key, 100 * chance));
            }
            yield return "Vanilla animals of this ground (" + here.Count + " of " + total + " kinds): " + (here.Count == 0 ? "none" : string.Join(", ", here))
                + ". The game's light, time of day and distance to players still count.";
            if (near.Count > 0)
                yield return "It also suits these, which live in other territories (and the share of them they settle): " + string.Join(", ", near) + ".";
            if (land && territories != null && territories.Kinds.Count(k => k.Range is PackAnimalRange) is > 0 and var packs)
            {
                var guests = territories.Kinds.Where(k => k.Range is PackAnimalRange).Select(k => (((PackAnimalRange)k.Range).Rule.Taxon, k.Key, Chance: territories.Chance(k.Key, place))).Where(k => k.Chance > 0)
                    .Select(k => territories.Lives(k.Key, RingX(w, ground), ground.Z, place) ? k.Taxon + " here" : $"{k.Taxon} ({100 * k.Chance:F0}%)").ToArray();
                yield return $"Animals of packs this ground suits ({guests.Length} of {packs}; the share of the territories they settle): " + (guests.Length == 0 ? "none" : string.Join(", ", guests)) + ".";
            }
            if (land && territories != null)
                yield return string.Format(System.Globalization.CultureInfo.InvariantCulture, "As animals find it: yearly mean {0:0.0} °C, rain {1:0} of 255, trees {2:0.00}, shrubs {3:0.00}.",
                    place.Mean, place.Rain, place.Trees, place.Shrubs);
        }

        internal static bool WorldgenSpawnRangeGuard([HarmonyArgument(0)] IBlockAccessor blockAccessor, [HarmonyArgument(1)] EntityProperties type, [HarmonyArgument(2)] BlockPos pos, ref bool __result)
        {
            if (pos == null || MayLive(type, pos, blockAccessor, inSpawner: false)) return true;
            __result = false;
            return false;
        }

        internal static bool WorldgenHerdGuard([HarmonyArgument(0)] IMapRegion mr, [HarmonyArgument(1)] BlockPos origin, [HarmonyArgument(3)] EntityProperties entityType)
            => origin == null || HerdComes(entityType, origin, mr);

        internal static bool RuntimeSpawnRangeGuard([HarmonyArgument(0)] EntityProperties type, [HarmonyArgument(1)] BlockPos spawnPosition, ref Vec3d __result)
        {
            if (spawnPosition == null || MayLive(type, spawnPosition, WorldGenerationContext.Current?.Api?.World.BlockAccessor, inSpawner: true)) return true;
            __result = null;
            return false;
        }
    }
}
