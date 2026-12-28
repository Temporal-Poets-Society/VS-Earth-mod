namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>River pool layouts (EarthParams.RiverPoolLayout, RiverNetwork.PoolLayout; decision 0024 and RiverNetwork's
    /// version notes). Every world this build runs has 0 (no rivers), 10 or 11 (decision 0122).</summary>
    public static class PoolLayoutFacts
    {
        /// <summary>The world has rivers: layout 10 or 11, with everything of layouts 1 to 10 (rapids reaches without sills,
        /// decision 0027; the river query).</summary>
        public static bool Rivers(int layout) => layout >= 1;
        /// <summary>11 (decision 0046): rapid water only at a rapids reach's drops, every other source labelled (query 3).</summary>
        public static bool DrawnRapids(int layout) => layout >= 11;
        /// <summary>The river query version a world of this layout answers (EarthMapSystem.RiverQueryVersion): 3 for layout
        /// 11, 2 for 10, 0 without rivers.</summary>
        public static int RiverQueryVersion(int layout) => DrawnRapids(layout) ? 3 : Rivers(layout) ? 2 : 0;
    }
}
