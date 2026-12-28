using System;
using System.Linq;
using System.Runtime.CompilerServices;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace EarthMap
{
    /// <summary>
    /// The game's reeds along the banks of fresh water (src/Reeds/README.md, decision 0136): Earth takes the game's own reed patches over
    /// (<see cref="Take"/>) and begins their stands at the bank (<see cref="Place"/>), each kind where it lives (<see cref="ReedLands"/>).
    /// Bound by PatchVanilla.
    /// </summary>
    static class ReedsAtWaterEdge
    {
        /// <summary>The lands are read once per this many blocks, as the other plants' are (RegionalPlantCatalog.CellShift).</summary>
        const int CellShift = RegionalPlantCatalog.CellShift, CellsPerSide = ReedStands.Side >> CellShift;
        /// <summary>What vanilla's vegetation takes from the world's seed.</summary>
        const int VegetationSeed = 87698;

        /// <summary>A reed patch of the game: its number among all patches, its kind, how many patches the kind has.</summary>
        sealed record Reed(BlockPatch Patch, int Number, int Kind, int OfKind);
        static readonly ConditionalWeakTable<BlockPatchConfig, Reed[]> taken = new();

        /// <summary>The game's reed patches, which make no tries of their own from here on.</summary>
        static Reed[] Take(BlockPatchConfig config, ReedLands lands)
        {
            var kinds = (config.Patches ?? Array.Empty<BlockPatch>()).Select((p, i) => (Patch: p, Number: i,
                Kind: p?.Placement == EnumBlockPatchPlacement.NearWater && p.blockCodes is { Length: 1 } codes ? lands.KindOf(codes[0]?.ToString()) : -1)).Where(p => p.Kind >= 0).ToArray();
            foreach (var p in kinds) p.Patch.Chance = 0;
            return kinds.Select(p => new Reed(p.Patch, p.Number, p.Kind, kinds.Count(o => o.Kind == p.Kind))).ToArray();
        }

        /// <summary>Before the game's own plants of a chunk (GenVegetationAndPatches.genPatches), so that none has taken the bank.</summary>
        internal static void PlantsPrefix(GenVegetationAndPatches __instance, int chunkX, int chunkZ, bool postPass, IWorldGenBlockAccessor ___blockAccessor,
            IBlockPatchModifier[] ___patchMod, bool ___preventBroadly)
        {
            var world = WorldGenerationContext.Current;
            if (postPass || world?.Rules?.Reeds is not { } lands || __instance.bpc == null) return;
            var reeds = taken.GetValue(__instance.bpc, c => Take(c, lands));
            Place(world, lands, reeds, chunkX, chunkZ, ___blockAccessor, ___preventBroadly ? ___patchMod : null);
        }

        static void Place(WorldGenerationContext world, ReedLands lands, Reed[] reeds, int chunkX, int chunkZ, IBlockAccessor blocks, IBlockPatchModifier[] keepOff)
        {
            const int Side = ReedStands.Side;
            int x0 = chunkX * Side, z0 = chunkZ * Side;
            var pos = new BlockPos(0);
            int Water(int x, int z)
            {
                int y = blocks.GetRainMapHeightAt(x, z);
                return y > 0 && blocks.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Fluid)?.LiquidCode == "water" ? y : ReedStands.None;
            }
            Span<int> water = stackalloc int[(Side + 2) * (Side + 2)];
            for (int i = 0; i < water.Length; i++) water[i] = Water(x0 + i % (Side + 2) - 1, z0 + i / (Side + 2) - 1);
            Span<short> bank = stackalloc short[Side * Side];
            int n = ReedStands.Bank(water, bank);
            if (n == 0) return;

            Span<int> living = stackalloc int[CellsPerSide * CellsPerSide];     // the kinds of a cell, a bit each; -1: not read yet
            living.Fill(-1);
            var random = new LCGRandom();
            long seed = world.Params.NoiseSeed;
            for (int b = 0; b < n; b++)
            {
                int lx = bank[b] % Side, lz = bank[b] / Side, x = x0 + lx, z = z0 + lz, y = water[(lz + 1) * (Side + 2) + lx + 1];
                ref int kinds = ref living[(lz >> CellShift) * CellsPerSide + (lx >> CellShift)];
                if (kinds < 0) kinds = LivingAt(world.Model, lands, x, y, z);
                if (kinds == 0) continue;
                foreach (var reed in reeds)
                {
                    if ((kinds >> reed.Kind & 1) == 0 || StableHash.Unit(seed, x, 0, z, VegetationSeed + reed.Number)
                        >= ReedStands.Begins(System.Numerics.BitOperations.PopCount((uint)kinds), reed.OfKind, reed.Patch.Quantity.avg)) continue;
                    random.SetWorldSeed(seed - VegetationSeed + reed.Number);
                    random.InitPositionSeed(x, z);
                    int category = reed.Patch.CategoryHashCode;
                    reed.Patch.Generate(blocks, random, x, y, z, 0, (tx, tz) => !ReedStands.OnBank(tx, tz, blocks.GetRainMapHeightAt(tx, tz), Water)
                        || keepOff != null && Array.Exists(keepOff, k => k.PreventPlacementAt(tx, tz, category)));
                }
            }
        }

        /// <summary>The kinds that live at a bank whose water stands at y, a bit each (<see cref="ReedLands.Kinds"/>).</summary>
        static int LivingAt(TerrainModel model, ReedLands lands, int x, int y, int z)
        {
            var g = model.Geometry.ToGeo(x, z);
            int region = lands.RegionAt(g), kinds = 0;
            if (region < 0) return 0;
            var climate = model.Data.SampleClimate(g.Lat, g.Lon);
            double lapse = TerrainModel.Lapse(model.Vertical, y);
            for (int k = 0; k < lands.Kinds.Count; k++)
                if (lands.Kinds[k].Lives(region, climate.TMean - lapse, climate.TCold - lapse, climate.TWarm - lapse)) kinds |= 1 << k;
            return kinds;
        }
    }
}
