namespace EarthMap.Core
{
    /// <summary>
    /// EA-0182, decision 0117: below the deep ocean the ground is one rock, oceanic basalt, from the mantle up to the seabed,
    /// with no rock layers (the author, 28 November 2026: "just apply one regional rock layer. no layers in chunks"). Nobody
    /// digs there (only drilling reaches it today), and a chunk of one block costs a save next to nothing. The deep ocean
    /// starts at the shelf break, where the seabed lies <see cref="ShelfBreakMetres"/> below the sea; the continental shelves
    /// keep their rock layers. Saved per world as <c>EarthParams.DeepOceanRules</c>; the terrain pass lays the basalt
    /// (TerrainChunkWriter), vanilla's rock strata replace only the default rock and so leave it, and regional geology's
    /// strata pass skips these columns.
    /// </summary>
    public static class DeepOcean
    {
        /// <summary>The newest rules: new worlds save it.</summary>
        public const int RulesVersion = 1;
        /// <summary>The shelf break's real depth (m): continental shelves end at about 130-200 m; 200 m is the usual line
        /// between the shelf and the deep sea.</summary>
        public const double ShelfBreakMetres = 200;

        /// <summary>Whether a column is deep ocean under these rules: sea water over a seabed at least the shelf break down
        /// (<paramref name="elevation"/>: the column's real elevation, m; a lake, however deep, is not ocean).</summary>
        public static bool Plain(int rules, byte water, double elevation)
            => rules >= 1 && water == TerrainColumns.WaterSea && elevation <= -ShelfBreakMetres;
    }
}
