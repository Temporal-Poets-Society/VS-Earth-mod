using System;

namespace EarthMap
{
    /// <summary>
    /// The grass Earth's land was made with stays on it (EA-0424). The game's soil ticks move a block's grass one stage at a time
    /// towards what the game's own layers give the climate there (BlockSoil.getClimateSuitedGrowthStage), down as well as up.
    /// Earth lays soil and grass by its own rules, so its dry land went bare block by block. Bound by PatchVanilla.
    /// </summary>
    static class PlacedGrass
    {
        /// <summary>Never a thinner grass than the block has. Growing over, and dying in the dark, under a block or by heat, are
        /// the game's as before.</summary>
        internal static void NeverThinner(int ___currentStage, ref int __result)
        {
            if (WorldGenerationContext.Current != null) __result = Math.Max(__result, ___currentStage);
        }
    }
}
