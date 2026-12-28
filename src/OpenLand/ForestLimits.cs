using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace EarthMap
{
    /// <summary>
    /// EA-0345: the forest limits of plants and animals, read against the trees that stand. The region's forest map holds the
    /// closed forest, also where a meadow lies (src/OpenLand/README.md, step 9), so vanilla's own tests of those limits get
    /// <see cref="Standing(float, BlockPos)"/> instead. Where the world has no open land (older worlds, the vanilla forest
    /// pattern) that is the map's own value. Three hooks, bound by PatchVanilla; tall grass asks too (EA-0363), from its own.
    /// </summary>
    static class ForestLimits
    {
        /// <summary>Calls the transpilers rewrote (PatchVanilla turns the feature off without one).</summary>
        internal static int PatchCallSites, SpawnerCallSites;

        static int failureLogged;

        /// <summary>The forest density (0..1) of the trees that stand at a block column, from the map's value there. The map's
        /// own value without an Earth world, and where the open land can't be read: vanilla's pass goes on, as it does for the
        /// tree pick.</summary>
        internal static float Standing(float mapped, BlockPos pos) => Standing(mapped, pos.X, pos.Z);

        internal static float Standing(float mapped, int x, int z)
        {
            var world = WorldGenerationContext.Current;
            if (world == null || mapped <= 0) return mapped;
            try { return (float)(mapped * Core.OpenLandRules.DensityFactor(world.Model.TreeKeep(x, z))); }
            catch (Exception e)
            {
                if (e is not Core.ServerStoppingException && Interlocked.Exchange(ref failureLogged, 1) == 0)
                    world.Api?.Logger.Error("Earth: the open land could not be read at {0}, {1}; plants, grass and animals take it as forest there (further failures are not logged): {2}", x, z, e);
                return mapped;
            }
        }

        // ------------------------------------------------------------------ plants

        /// <summary>GenVegetationAndPatches.genPatches asks <see cref="SuitableAt"/> instead of BlockPatchConfig.IsPatchSuitableAt,
        /// with the generator's position of the try (its tmpPos) as one argument more.</summary>
        internal static IEnumerable<CodeInstruction> PatchesTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var target = AccessTools.Method(typeof(BlockPatchConfig), nameof(BlockPatchConfig.IsPatchSuitableAt));
            var tried = AccessTools.Field(typeof(GenVegetationAndPatches), "tmpPos");
            foreach (var ins in instructions)
            {
                if (tried?.FieldType == typeof(BlockPos) && ins.Calls(target))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(ins);
                    yield return new CodeInstruction(OpCodes.Ldfld, tried);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ForestLimits), nameof(SuitableAt)));
                    PatchCallSites++;
                }
                else yield return ins;
            }
        }

        /// <summary>Vanilla's test of a block patch at a try, with the standing forest in place of the map's.</summary>
        internal static bool SuitableAt(BlockPatchConfig config, BlockPatch patch, Block onBlock, int mapSizeY, int climate, int y,
            float mapped, float shrubs, int biome, BlockPos pos)
        {
            bool Suits(float forest) => config.IsPatchSuitableAt(patch, onBlock, mapSizeY, climate, y, forest, shrubs, biome);
            // (vanilla holds the forest against MaxShrub too)
            if (patch.MinForest <= 0 && patch.MaxForest >= 1 && patch.MaxShrub >= 1) return Suits(mapped);
            if (Suits(Standing(mapped, pos))) return true;
            // the water's edge is open water and wooded bank at once: tule takes the one, a mangrove the other
            return patch.Placement is EnumBlockPatchPlacement.NearWater or EnumBlockPatchPlacement.NearSeaWater && Suits(mapped);
        }

        // ------------------------------------------------------------------ animals

        /// <summary>Whether an animal's conditions ask about the forest at all: most don't, fish and cave creatures among them.</summary>
        static bool AsksForest(ClimateSpawnCondition limits) => limits.MinForest > 0 || limits.MaxForest < 1 || limits.MinForestOrShrubs > 0;

        /// <summary>GenCreatures.CanSpawnAtConditions, the animals placed with the land.</summary>
        internal static void WorldgenAnimalPrefix(BlockPos pos, BaseSpawnConditions sc, ref float forestDensity)
        {
            if (AsksForest(sc)) forestDensity = Standing(forestDensity, pos);
        }

        /// <summary>ServerSystemEntitySpawner.CanSpawnAt_offthread asks <see cref="AnimalForestSuits"/> instead of
        /// RuntimeSpawnConditions.MatchesForestation, with the spawn position as one argument more.</summary>
        internal static IEnumerable<CodeInstruction> SpawnerTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var target = AccessTools.Method(typeof(ClimateSpawnCondition), nameof(ClimateSpawnCondition.MatchesForestation));
            int position = Array.FindIndex(original.GetParameters(), p => p.ParameterType == typeof(BlockPos));
            foreach (var ins in instructions)
            {
                if (position >= 0 && ins.Calls(target))
                {
                    yield return CodeInstruction.LoadArgument(position + 1).MoveLabelsFrom(ins);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ForestLimits), nameof(AnimalForestSuits)));
                    SpawnerCallSites++;
                }
                else yield return ins;
            }
        }

        /// <summary>Vanilla's test of an animal's forest and shrub limits, with the standing forest in place of the map's. The
        /// climate is the try's own (the spawner asks for a new one each time).</summary>
        internal static bool AnimalForestSuits(ClimateSpawnCondition limits, ClimateCondition climate, BlockPos pos)
        {
            if (AsksForest(limits))
            {
                if (!Ready(pos)) return false;
                climate.ForestDensity = Standing(climate.ForestDensity, pos);
            }
            return limits.MatchesForestation(climate);
        }

        static int preparing;

        /// <summary>Whether the open land at a position is worked out. If not, as on land made in an earlier session, a pool
        /// thread does it, one place at a time, and the caller (the spawner, the soil's random ticks) goes on elsewhere
        /// meanwhile: the spawner holds the chunks' block locks (on a server with reduced threads it is the main thread), and
        /// the work can wait for a GLO-90 tile.</summary>
        internal static bool Ready(BlockPos pos)
        {
            if (WorldGenerationContext.Current?.Model.OpenLand?.TreeKeepReady(pos.X, pos.Z) ?? true) return true;
            if (Interlocked.Exchange(ref preparing, 1) == 0)
            {
                var place = pos.Copy();
                Task.Run(() => { try { Standing(1, place); } finally { Volatile.Write(ref preparing, 0); } });
            }
            return false;
        }
    }
}
