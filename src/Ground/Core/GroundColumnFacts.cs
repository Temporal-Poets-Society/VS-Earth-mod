namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>Ground column rules (EarthParams.GroundColumns, GroundColumns.RulesVersion; decision 0076): 2 and later in every
    /// world this build runs (decision 0122; rules 2's warm karst and replaced bauxite strata are every version's). One rules
    /// file serves every version: a rule added later names the versions it holds for.</summary>
    public static class GroundColumnFacts
    {
        /// <summary>1: ground columns: the ground built from the data tiles' units down to the rock.</summary>
        public static bool Columns(int rules) => rules >= 1;
        /// <summary>3 (decision 0121, the ground columns 3 plan): the column as events in time order, each from its own
        /// evidence (GroundRules3, ground-rules-v3.json), on the tiles read across their edges.</summary>
        public static bool Events(int rules) => rules >= 3;
        /// <summary>4 (EA-0287): loose ground an earlier pass left right below the column's end where it hands the rock to
        /// regional geology becomes the rock beneath it, at every hand-off: a bare shore's sand and a thin inland column's
        /// vanilla soil alike, since the ground data puts rock there. Kept blocks (bauxite, kimberlite) stay.</summary>
        public static bool RockBelowHandOff(int rules) => rules >= 4;
        /// <summary>4 (EA-0288): the category warp, patches and other noise read longitude unbroken across ±180°, cut at the
        /// world's seam instead (<see cref="GroundTile.UnbrokenLongitude"/>).</summary>
        public static bool AcrossDateLine(int rules) => rules >= 4;
        /// <summary>4 (EA-0259): the seamless tile read interpolates log-coded numbers in their coded space, as the plain stack.</summary>
        public static bool CodedInterpolation(int rules) => rules >= 4;
        /// <summary>4 (EA-0269): a column holds <see cref="GroundColumn.Max"/> layers, not 64, and past them a new layer takes the
        /// last one's slot, so the basement stays last; each merge is counted.</summary>
        public static bool WideColumns(int rules) => rules >= 4;
        /// <summary>5 (EA-0167): 1.5 m of raw clay under the topsoil of a clayey soil on land never under ice, by the soil map
        /// (<see cref="GroundRules3"/>'s ClayUnderClayeySoil), so pottery clay lies where the real ground is clay, not only in rules 3's water-laid deposits.</summary>
        public static bool ClaySubsoil(int rules) => rules >= 5;
    }
}
