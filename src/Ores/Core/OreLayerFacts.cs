namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>Ore layer rules (EarthParams.OreLayers, OreLayers.RulesVersion; each version its own rules file): 4 and later
    /// (OreLayers.OldestVersion, decision 0122), whose files all have v2's underclay, v3's surface rules and v4's
    /// aluminosilicates.</summary>
    public static class OreLayerFacts
    {
        /// <summary>1 (decision 0060): deposits keep to their ground layers.</summary>
        public static bool Layers(int rules) => rules >= 1;
        /// <summary>5 (EA-0168): the placers in permafrost sand and gravel are kept (OreLayers.FrozenPlacerVersion).</summary>
        public static bool FrozenPlacers(int rules) => rules >= 5;
        /// <summary>5 (EA-0176): kaolin also in the mottled zone of laterite is kept (OreLayers.LateriteKaolinVersion).</summary>
        public static bool LateriteKaolin(int rules) => rules >= 5;
        /// <summary>5 (EA-0176): the rules may name real salt basins, inside which every non-Precambrian sedimentary bed is an
        /// evaporite bed (OreLayers.Basins).</summary>
        public static bool EvaporiteBasins(int rules) => rules >= 5;
        /// <summary>5 (decision 0115): bog iron is kept without Geology Additions, its bog peat dropping vanilla's limonite
        /// (OreLayers.LimoniteBogIronVersion).</summary>
        public static bool LimoniteBogIron(int rules) => rules >= 5;
        /// <summary>6 (EA-0294): a host-column table rebuilt before the deposit pass reads the top and water the ground pass
        /// built on, so it equals the kept one (OreLayers.GroundInputsVersion).</summary>
        public static bool GroundInputs(int rules) => rules >= 6;
    }
}
