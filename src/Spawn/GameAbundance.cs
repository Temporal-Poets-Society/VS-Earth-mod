using System;
using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace EarthMap
{
    /// <summary>
    /// EA-0346: how many of each animal the game itself means there to be, read from the installed animals' spawn conditions
    /// before Earth lifts their limits, as a share of what the game has in its own temperate land
    /// (<see cref="AnimalTerritories.Kind"/>). Two numbers count equally: the animals placed with a chunk (tries x herd)
    /// and the most that later spawning keeps, with the females and young that only come along in a herd. Predators (the game's "hostile" group) are measured against the predators there.
    /// </summary>
    static class GameAbundance
    {
        /// <summary>The share of the game's rain, forest and shrubs, each 0..1 and independent of the others in its maps: the
        /// middles of five equal parts.</summary>
        static readonly float[] Fifths = { .1f, .3f, .5f, .7f, .9f };

        /// <summary>Animals placed with a chunk, and the most later spawning keeps.</summary>
        internal readonly record struct Amount(double Placed, double Kept)
        {
            public static Amount operator +(Amount a, Amount b) => new(a.Placed + b.Placed, a.Kept + b.Kept);
            public static Amount operator /(Amount a, double n) => new(a.Placed / n, a.Kept / n);
        }

        /// <summary>An animal type with its own numbers: animals placed with a chunk and kept later on, its herd counted.</summary>
        readonly record struct Type(SpawnConditions Conditions, double Placed, double Kept);

        /// <summary>The kinds with what each takes of its budget, and the two budgets (for the log).</summary>
        /// <param name="packs">The land animals of packs: they take their part of the game's budgets and add nothing to them.</param>
        internal static List<AnimalTerritories.Kind> Measure(IReadOnlyCollection<(string Key, AssetLocation Code, SpawnConditions Conditions)> types, out Amount prey, out Amount predators,
            IReadOnlyCollection<(string Key, AssetLocation Code, SpawnConditions Conditions)> packs = null)
        {
            var leaders = types.Concat(packs ?? []).Where(t => t.Conditions.Runtime is { Chance: > 0, MaxQuantity: > 0 }).Select(t => t.Code).ToHashSet();
            (string Key, bool Predator, Type[] Types)[] Kinds(IEnumerable<(string Key, AssetLocation Code, SpawnConditions Conditions)> of) => of.GroupBy(t => t.Key, t => t.Conditions)
                .Select(g => (g.Key, Predator: g.Any(c => ((BaseSpawnConditions)c.Runtime ?? c.Worldgen)?.Group == "hostile"), Types: g.Select(c => Numbers(c, leaders)).ToArray())).ToArray();
            var kinds = Kinds(types);
            prey = InTemperateLand(kinds.Where(k => !k.Predator).SelectMany(k => k.Types));
            predators = InTemperateLand(kinds.Where(k => k.Predator).SelectMany(k => k.Types));
            var list = new List<AnimalTerritories.Kind>();
            foreach (var (key, predator, own) in kinds.Concat(Kinds(packs ?? [])))
            {
                var all = Of(own, null);
                var budget = predator ? predators : prey;
                // a kind that alone outnumbers all of the game's temperate land comes as often as they do together, and in more places
                double once = budget.Placed > 0 ? Math.Min(all.Placed, budget.Placed) : all.Placed;
                double placed = Part(once, budget.Placed), kept = Part(all.Kept, budget.Kept);
                // (a kind that comes only with new land, or only later on, is measured by that alone)
                list.Add(new AnimalTerritories.Kind(key, predator, placed > 0 && kept > 0 ? (placed + kept) / 2 : placed + kept, Placed: once, Herds: all.Placed > 0 ? once / all.Placed : 1));
            }
            return list;
        }

        static double Part(double amount, double budget) => budget > 0 ? amount / budget : 0;

        static Type Numbers(SpawnConditions conditions, HashSet<AssetLocation> leaders)
        {
            double placed = conditions.Worldgen is { TriesPerChunk: { avg: > 0 } tries } worldgen ? tries.avg * Herd(worldgen) : 0;
            double kept = 0;
            if (conditions.Runtime is { Chance: > 0 } runtime)
            {
                // the game counts each type by itself: where the rest of a herd are companions, a herd adds one to its leader's
                // number, and companions that never lead a herd of their own are counted nowhere else
                kept = runtime.MaxQuantity;
                if (runtime.Companions is { Length: > 0 } companions && !companions.Any(leaders.Contains)) kept *= Herd(runtime);
            }
            return new Type(conditions, placed, kept);
        }

        /// <summary>The herd the game draws on average: it rounds at random and draws again until there is an animal, so a herd of
        /// "2, give or take 3" has 2.8. From a fixed row of draws, the same at every start.</summary>
        internal static double Herd(BaseSpawnConditions conditions)
        {
            if (conditions.HerdSize == null) return 1;
            var size = conditions.HerdSize.Clone();   // (one of the game's distributions changes as it is drawn from)
            var draws = new Random(1);
            double animals = 0, herds = 0;
            for (int i = 0; i < 4096; i++)
            {
                double drawn = Math.Max(0, size.nextFloat(1, draws));
                animals += drawn;
                herds += Math.Min(1, drawn);
            }
            return herds > 0 ? animals / herds : 0;
        }

        /// <summary>What lives in the game's temperate land on average: at sea level, at the start climate's temperatures, with
        /// every rain, forest and shrub density its maps give. All kinds together: the game keeps all deer to one number.</summary>
        static Amount InTemperateLand(IEnumerable<Type> types)
        {
            var all = types.ToArray();
            var (_, min, max) = Array.Find(SpawnSearch.ClimateBands, b => b.climate == "temperate");
            var sum = new Amount();
            int places = 0;
            foreach (float warmth in Fifths) foreach (float rain in Fifths) foreach (float forest in Fifths) foreach (float shrubs in Fifths)
            {
                var place = new ClimateCondition { WorldGenTemperature = (float)(min + warmth * (max - min)), Rainfall = rain, ForestDensity = forest, ShrubDensity = shrubs };
                sum += Of(all, place);
                places++;
            }
            return sum / places;
        }

        /// <summary>What these types have in a place by the game's own limits (null: where nothing limits them).</summary>
        static Amount Of(Type[] types, ClimateCondition place)
        {
            bool Suits(ClimateSpawnCondition limits) => place == null || limits.MatchesClimate(place) && limits.MatchesForestation(place) && limits.MinY <= 1 && limits.MaxY >= 1;
            double placed = 0, alone = 0;
            var kept = new Dictionary<AssetLocation, (double Types, int Group)>();
            foreach (var type in types)
            {
                if (type.Placed > 0 && Suits(type.Conditions.Worldgen)) placed += type.Placed;
                if (type.Kept <= 0 || !Suits(type.Conditions.Runtime)) continue;
                // types that count together (a boar and its sow) are kept to their group's number
                if (type.Conditions.Runtime.MaxQuantityByGroup is { Code: { } code } group) kept[code] = (kept.GetValueOrDefault(code).Types + type.Kept, Math.Max(group.MaxQuantity, kept.GetValueOrDefault(code).Group));
                else alone += type.Kept;
            }
            return new Amount(placed, alone + kept.Values.Sum(k => Math.Min(k.Types, k.Group)));
        }
    }
}
