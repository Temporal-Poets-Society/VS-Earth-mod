using System;
using EarthMap.Core;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>The species' ranges from the mod's assets, for the mechanics that place plants and animals.</summary>
    static class RangeFile
    {
        /// <summary>The file read once for all of them; null when it can't be read, and then each goes by its lists of countries.
        /// (WorldGenRules names the missing file, and the world waits for it.)</summary>
        public static SpeciesRanges Load(ICoreAPI api)
        {
            try { return SpeciesRanges.Shared(api.Assets.TryGet(new AssetLocation(SpeciesRanges.Asset))?.Data); }
            catch (Exception) { return null; }
        }
    }
}