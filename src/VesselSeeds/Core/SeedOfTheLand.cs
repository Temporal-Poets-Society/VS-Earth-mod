using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>Which seed a loot vessel gives in a country (src/VesselSeeds/README.md), without the game.</summary>
    public static class SeedOfTheLand
    {
        /// <summary>The crop block a seed grows, by the game's own rule ("game:seeds-rye" grows "game:crop-rye-1"); null: not a seed.</summary>
        public static string CropOf(string item)
        {
            int path = item == null ? 0 : item.IndexOf(':') + 1, dash = item?.IndexOf('-', path) ?? -1;
            if (dash < 0 || !item.AsSpan(path, dash - path).EndsWith("seeds", StringComparison.Ordinal)) return null;
            return item.Substring(0, path) + "crop" + item.Substring(dash) + "-1";
        }

        /// <summary>The seed to give for the one the game drew: itself if its crop is of the land or unknown, else one of the land's
        /// seeds among the vessels', else among all there are, else itself.</summary>
        /// <param name="ofTheLand">Whether a crop block's plant was grown in the country; null: unknown.</param>
        /// <param name="roll">0 (included) to 1 (excluded): which of the land's seeds.</param>
        public static string Choose(string drawn, IEnumerable<string> inVessels, IEnumerable<string> all, Func<string, bool?> ofTheLand, double roll)
        {
            if (CropOf(drawn) is not { } crop || ofTheLand(crop) != false) return drawn;
            foreach (var seeds in new[] { inVessels, all })
            {
                var land = seeds.Where(s => CropOf(s) is { } c && ofTheLand(c) == true).Distinct(StringComparer.Ordinal).ToArray();
                if (land.Length > 0) return land[(int)(roll * land.Length)];
            }
            return drawn;
        }
    }
}
