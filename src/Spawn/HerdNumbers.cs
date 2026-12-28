using System;
using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace EarthMap
{
    /// <summary>
    /// EA-0385: while Earth is active, the numbers it changes on the game's spawn conditions of the animals in its territories. The
    /// game tries <see cref="AnimalTerritories.MostHerds"/> times as many herds of the animals that are not predators on new land,
    /// and <see cref="SpawnRangeGuards.WorldgenHerdGuard"/> lets go those a place has no room for; a kind that alone
    /// outnumbers all the others comes in fewer (<see cref="AnimalTerritories.Kind"/>); and an animal with a pack of its own in
    /// fauna-vanilla.json (the spotted hyena) comes in fewer, larger ones, as many animals in all. All are put back when Earth
    /// goes inactive. How many the game keeps later on stays its own.
    /// </summary>
    static class HerdNumbers
    {
        /// <summary>Each changed conditions object's own numbers (by reference): herds tried on a chunk, or the chance of one later, and the herd.</summary>
        static readonly Dictionary<BaseSpawnConditions, (NatFloat Tries, double Chance, NatFloat Herd)> own = new(ReferenceEqualityComparer.Instance);

        /// <param name="animals">The animals in the territories, each with its kind's key there.</param>
        internal static void Set(IEnumerable<(string Key, SpawnConditions Conditions)> animals, AnimalTerritories territories, VanillaFaunaRanges ranges, bool worldgen, bool runtime, bool moreHerds)
        {
            var kinds = territories.Kinds.ToDictionary(k => k.Key);
            foreach (var (key, conditions) in animals)
            {
                double herds = kinds[key].Herds * (moreHerds && territories.ComesInMore(key) ? AnimalTerritories.MostHerds : 1);
                if (worldgen) Change(conditions.Worldgen, herds, ranges.PackOf(key));
                if (runtime) Change(conditions.Runtime, 1, ranges.PackOf(key));
            }
        }

        static void Change(BaseSpawnConditions conditions, double herds, (int Least, int Most)? pack)
        {
            if (conditions == null || herds == 1 && pack == null || own.ContainsKey(conditions)) return;
            var (placed, later) = (conditions as WorldGenSpawnConditions, conditions as RuntimeSpawnConditions);
            own[conditions] = (placed?.TriesPerChunk, later?.Chance ?? 0, conditions.HerdSize);
            if (pack is var (least, most))
            {
                double before = GameAbundance.Herd(conditions);
                conditions.HerdSize = NatFloat.createUniform((least + most) / 2f, (most - least) / 2f);
                herds *= before / GameAbundance.Herd(conditions);
            }
            if (placed?.TriesPerChunk != null) placed.TriesPerChunk = Times(placed.TriesPerChunk, (float)herds);
            if (later != null) later.Chance *= herds;
        }

        static NatFloat Times(NatFloat number, float by)
        {
            var more = number.Clone();
            (more.avg, more.var, more.offset) = (number.avg * by, number.var * by, number.offset * by);
            return more;
        }

        internal static void Restore()
        {
            foreach (var (conditions, (tries, chance, herd)) in own)
            {
                conditions.HerdSize = herd;
                if (conditions is WorldGenSpawnConditions placed) placed.TriesPerChunk = tries;
                if (conditions is RuntimeSpawnConditions later) later.Chance = chance;
            }
            own.Clear();
        }
    }
}
