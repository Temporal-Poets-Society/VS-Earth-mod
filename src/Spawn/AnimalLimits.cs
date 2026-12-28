using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// EA-0346: while Earth is active, the game's own temperature, rain, height, forest and shrub limits of the animals whose
    /// whereabouts Earth decides (<see cref="VanillaFaunaRanges.Decides"/>) are open, and <see cref="SpawnRangeGuards"/> asks
    /// <see cref="Territories"/> instead. The game tests those limits in places no patch can reach (inside
    /// GenCreatures.CanSpawnAtConditions and inline in the runtime spawner), so they are changed on the conditions objects, as
    /// <see cref="WaterSpawnDepth"/> does, and put back when Earth goes inactive. A side is opened only while its guard is
    /// bound, so a game update that takes a guard away leaves the game's limits, not none. Light, ground, time of
    /// day and the distance to players stay the game's; <see cref="HerdNumbers"/> changes the herds.
    /// </summary>
    static class AnimalLimits
    {
        /// <summary>No limit: colder and warmer than any place, and the game's own widest values for the rest.</summary>
        static readonly ClimateSpawnCondition Open = new ClimateSpawnCondition { MinTemp = -200, MaxTemp = 200 };

        /// <summary>Each opened conditions object's own limits (by reference); null while none is open.</summary>
        static Dictionary<BaseSpawnConditions, ClimateSpawnCondition> own;

        /// <summary>The same for the freshwater fish (EA-0350), whose temperatures alone are opened: their height band is <see cref="WaterSpawnDepth"/>'s.</summary>
        static Dictionary<BaseSpawnConditions, (float Min, float Max)> fishWarmth;

        /// <summary>The world they were opened for.</summary>
        static WorldGenerationContext openFor;

        /// <summary>The animals' territories in the world being generated; null while their limits are the game's.</summary>
        internal static volatile AnimalTerritories Territories;

        /// <summary>The packs' land animals in those territories: each type's kind there.</summary>
        static volatile Dictionary<AssetLocation, string> packKinds;

        /// <summary>The system that mapped them, told when the territories take them over.</summary>
        static EarthFaunaSystem packs;

        /// <summary>What the territories call this animal; null for one they leave to others.</summary>
        internal static string KindOf(AssetLocation code) => code.Domain == "game" ? code.Path : packKinds?.GetValueOrDefault(code);

        /// <summary>Whether the player turned regional fauna off for this world.</summary>
        internal static bool FaunaOff(WorldGenerationContext w) => w.Params.CreationOptionsVersion > 0 && !w.Params.RegionalFauna;

        /// <summary>Opens the limits of the bound sides once Earth is active, in worlds whose animals keep to ranges. Returns the
        /// line for the log; null where nothing was opened.</summary>
        /// <param name="fauna">The animal packs' system: their land animals with a range join the territories, where both guards are bound.</param>
        /// <param name="herds">Whether <see cref="SpawnRangeGuards.WorldgenHerdGuard"/> is bound, so that the game may try more herds.</param>
        internal static string Lift(WorldGenerationContext w, bool worldgen, bool runtime, EarthFaunaSystem fauna = null, bool herds = false)
        {
            Restore(openFor);
            var ranges = w.Rules.FaunaRanges;
            if (!worldgen && !runtime || ranges == null || w.Params.VanillaFaunaRanges < 1 || FaunaOff(w)) return null;
            var types = w.Api.World.EntityTypes
                .Where(t => t?.Code?.Domain == "game" && t.Server?.SpawnConditions != null && ranges.Decides(t.Code.Path))
                .Select(t => (Key: ranges.KeyOf(t.Code.Path), t.Code, Conditions: t.Server.SpawnConditions)).ToArray();
            if (types.Length == 0) return null;
            var guests = worldgen && runtime && w.Rules.Living != null ? fauna?.LandAnimals().ToLookup(a => a.Rule, a => a.Type) : null;
            var kinds = GameAbundance.Measure(types, out var prey, out var predators,
                guests?.SelectMany(g => g.Select(t => (g.Key.KindKey, t.Code, t.Server.SpawnConditions))).ToArray());
            int fromPacks = 0;
            if (guests is { Count: > 0 })
            {
                var packRules = guests.ToDictionary(g => g.Key.KindKey);
                for (int i = 0; i < kinds.Count; i++)
                {
                    if (!packRules.TryGetValue(kinds[i].Key, out var guest)) continue;
                    kinds[i] = kinds[i] with { Range = RangeOf(guest.Key, guest) };
                    if (guest.Key.Apart is { } group) kinds[i] = kinds[i] with { Share = 1, Apart = group };
                    fromPacks++;
                }
            }
            Territories = new AnimalTerritories(ranges, w.Params.NoiseSeed, kinds, prey.Placed);   // (before the limits open: no moment without any)
            openFor = w;
            own = new Dictionary<BaseSpawnConditions, ClimateSpawnCondition>(ReferenceEqualityComparer.Instance);
            if (guests is { Count: > 0 })
            {
                packKinds = guests.SelectMany(g => g.Select(t => (t.Code, g.Key.KindKey))).ToDictionary(t => t.Code, t => t.KindKey);
                packs = fauna;
                fauna.InTerritories(true);
                foreach (var type in guests.SelectMany(g => g)) { Take(type.Server.SpawnConditions.Worldgen); Take(type.Server.SpawnConditions.Runtime); }
            }
            foreach (var (_, _, conditions) in types)
            {
                if (worldgen) Take(conditions.Worldgen);
                if (runtime) Take(conditions.Runtime);
            }
            int fish = OpenFish(w, worldgen, runtime);
            HerdNumbers.Set(types.Select(t => (t.Key, t.Conditions)).Concat(guests?.SelectMany(g => g.Select(t => (g.Key.KindKey, t.Server.SpawnConditions))) ?? []),
                Territories, ranges, worldgen, runtime, herds);
            return $"{kinds.Count - fromPacks} kinds of land animals" + (fromPacks > 0 ? $" and {fromPacks} of animal packs" : "") + $" live by Earth's ranges, climates and habitats; they share what the game has in its temperate land "
                + $"({prey.Placed:0.00} animals and {predators.Placed:0.00} predators per chunk, up to {prey.Kept:0} and {predators.Kept:0} later on) in territories of {AnimalTerritories.TerritoryBlocks} blocks"
                + (fish > 0 ? $"; {fish} kinds of freshwater fish live in their own river basins" : "");
        }

        /// <summary>The game means its fish by temperature alone, and some want water warmer than nearly any on Earth; their basins say it better.</summary>
        static int OpenFish(WorldGenerationContext w, bool worldgen, bool runtime)
        {
            if (w.Rules.RiverFish is not { } fish) return 0;
            fishWarmth = new Dictionary<BaseSpawnConditions, (float, float)>(ReferenceEqualityComparer.Instance);
            int types = 0;
            foreach (var type in w.Api.World.EntityTypes)
            {
                if (type?.Code?.Domain != "game" || type.Server?.SpawnConditions is not { } conditions || !fish.Knows(type.Code.Path)) continue;
                types++;
                if (worldgen) Open(conditions.Worldgen);
                if (runtime) Open(conditions.Runtime);
            }
            return types;

            static void Open(BaseSpawnConditions c)
            {
                if (c == null || c.ClimateValueMode != EnumGetClimateMode.WorldGenValues || !fishWarmth.TryAdd(c, (c.MinTemp, c.MaxTemp))) return;
                (c.MinTemp, c.MaxTemp) = (AnimalLimits.Open.MinTemp, AnimalLimits.Open.MaxTemp);
            }
        }

        /// <summary>A pack animal's range, with the widest forest and shrub limits of its types.</summary>
        static IAnimalRange RangeOf(RegionalFaunaCatalog.Rule rule, IEnumerable<EntityProperties> types)
        {
            var limits = types.SelectMany(t => new BaseSpawnConditions[] { t.Server.SpawnConditions.Worldgen, t.Server.SpawnConditions.Runtime }).Where(c => c != null).ToArray();
            return limits.Length == 0 ? new PackAnimalRange(rule, 0, 1, 0, 1, 0)
                : new PackAnimalRange(rule, limits.Min(c => c.MinForest), limits.Max(c => c.MaxForest), limits.Min(c => c.MinShrubs), limits.Max(c => c.MaxShrubs),
                    limits.Min(c => c.MinForestOrShrubs));
        }

        static void Take(BaseSpawnConditions conditions)
        {
            if (conditions == null || own.ContainsKey(conditions)) return;
            var limits = new ClimateSpawnCondition();
            Copy(conditions, limits);
            own[conditions] = limits;
            Copy(Open, conditions);
            // a limit on the weather now or of the season is not where the animal lives, but when it comes out
            if (conditions.ClimateValueMode != EnumGetClimateMode.WorldGenValues)
                (conditions.MinTemp, conditions.MaxTemp, conditions.MinRain, conditions.MaxRain) = (limits.MinTemp, limits.MaxTemp, limits.MinRain, limits.MaxRain);
        }

        /// <summary>Puts every limit back when Earth goes inactive in <paramref name="world"/>; a world that closes late leaves the
        /// limits opened for a newer one.</summary>
        internal static void Restore(WorldGenerationContext world)
        {
            if (!ReferenceEquals(world, openFor)) return;
            if (own != null) foreach (var (conditions, limits) in own) Copy(limits, conditions);
            if (fishWarmth != null) foreach (var (conditions, own) in fishWarmth) (conditions.MinTemp, conditions.MaxTemp) = own;
            fishWarmth = null;
            HerdNumbers.Restore();
            packs?.InTerritories(false);
            packs = null;
            packKinds = null;
            Territories = null;
            own = null;
            openFor = null;
        }

        static void Copy(ClimateSpawnCondition from, ClimateSpawnCondition to)
        {
            (to.MinTemp, to.MaxTemp, to.MinRain, to.MaxRain, to.MinY, to.MaxY) = (from.MinTemp, from.MaxTemp, from.MinRain, from.MaxRain, from.MinY, from.MaxY);
            (to.MinForest, to.MaxForest, to.MinShrubs, to.MaxShrubs, to.MinForestOrShrubs) = (from.MinForest, from.MaxForest, from.MinShrubs, from.MaxShrubs, from.MinForestOrShrubs);
        }
    }
}
