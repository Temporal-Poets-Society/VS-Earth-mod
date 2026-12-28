namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>Bauxite rules (EarthParams.BauxiteRules, RealBauxite.RulesVersion; each version its own rules file): the Earth
    /// tab's bauxite choice in a regional-rock or ground-column world without the ore maps (decision 0119). The last three
    /// apply with real bauxite (EarthParams.RealBauxite) only.</summary>
    public static class BauxiteFacts
    {
        /// <summary>1: the world saved its bauxite choice (EarthParams.RealBauxite), which decides vanilla's bauxite strata, also
        /// under ground columns (vanilla's bauxite keeps them), and Earth's laterite and terra rossa bauxite deposits (off with
        /// either choice).</summary>
        public static bool Chosen(int rules) => rules >= 1;
        /// <summary>1 (EA-0244): real bauxite is the deposit catalogue's bauxite bodies at their real places and volume
        /// (Core.RealBauxite, BauxiteDeposits); vanilla's bauxite strata are ordinary rock.</summary>
        public static bool Deposits(int rules) => rules >= 1;
        /// <summary>1 (EA-0225): Earth's kyanite, sillimanite and andalusite deposits are kept and start in regional rock
        /// (EarthOreLayers.AluminosilicateFile), so bauxite's slot has real substitutes at every brick tier.</summary>
        public static bool RockAluminosilicates(int rules) => rules >= 1;
        /// <summary>1 (EA-0225): Earth's crafting rules are on (WorldParamsBuilder.CraftingRulesFor), so tier 1 needs no bauxite.</summary>
        public static bool Crafting(int rules) => rules >= 1;
    }
}
