namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>Vegetation zone rules (EarthParams.ZoneRules, Core.ClimateZones.RulesVersion; habitats step 1).</summary>
    public static class ZoneFacts
    {
        /// <summary>2 (every world with zones this build runs, decision 0122): vegetation zones from climate set the forest and
        /// shrub density (rules 1), and trees are as dense as the forest map says, without vanilla's floor of a tree every 7
        /// to 8 chunks; 3 (EA-0467): the cover of lands with dry summers follows their drought; 4 (EA-0468): that of the dry tropics too; 5 (EA-0467): Mediterranean lands with a drought of five months or less have more trees.</summary>
        public static bool Zones(int rules) => rules >= 1;
    }
}
