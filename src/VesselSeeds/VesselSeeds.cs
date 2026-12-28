using System;
using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EarthMap
{
    /// <summary>The seeds of the land in the game's loot vessels (src/VesselSeeds/README.md), bound with the 1318 placement.</summary>
    internal static class VesselSeeds
    {
        internal static void DropsPostfix(IWorldAccessor world, BlockPos pos, ItemStack[] __result)
        {
            if (world == null || pos == null || __result == null) return;
            try
            {
                for (int i = 0; i < __result.Length; i++)
                {
                    string drawn = __result[i]?.Item?.Code?.ToString();
                    if (SeedOfTheLand.CropOf(drawn) == null) continue;
                    if (EarthPlacement.VesselCrops(pos.X, pos.Z) is not { } ofTheLand) return;
                    string give = SeedOfTheLand.Choose(drawn, SeedsInVessels(world), AllSeeds(world), ofTheLand, world.Rand.NextDouble());
                    if (give != drawn) __result[i] = new ItemStack(world.GetItem(new AssetLocation(give)), __result[i].StackSize);
                }
            }
            catch (Exception e)
            {
                world.Logger.Warning("Earth: the loot vessel at {0} keeps the game's seeds: {1}", pos, e);
            }
        }

        /// <summary>The seeds in the lists of all loot vessels, the mods' among them, that this game has as items.</summary>
        static IEnumerable<string> SeedsInVessels(IWorldAccessor world)
            => world.Blocks.OfType<BlockLootVessel>().SelectMany(v => v.Attributes?["lootList"]?.AsObject<LootItem[]>() ?? Array.Empty<LootItem>())
                .Where(l => l?.codes != null && l.type == EnumItemClass.Item).SelectMany(l => l.codes).Where(c => c != null && world.GetItem(c) != null).Select(c => c.ToString());

        static IEnumerable<string> AllSeeds(IWorldAccessor world)
            => world.Items.Where(i => i?.Code != null && !i.IsMissing).Select(i => i.Code.ToString()).Where(c => SeedOfTheLand.CropOf(c) != null);
    }
}
