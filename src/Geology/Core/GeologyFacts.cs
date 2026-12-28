namespace EarthMap.Core
{
    // Named facts of one saved rules number family, each fact's first version written once; tests/TerrainRulesTests pins them.
    /// <summary>Regional geology rules (EarthParams.GeologyRulesVersion, RegionalGeologyCatalog.RulesVersion): 2 to 5 and 7, every
    /// version a world of Earth 2.0.0 or later can hold (decision 0122; rules 2's mechanics, the generation block, jittered
    /// cells, beds below the reference surface and gravel lenses, are those of every version), each reproduced block for
    /// block (golden-rock.json). Read only where a version's mechanics are
    /// chosen (GeologyVersion) and where a rules file's sections are checked (GeologyRules), plus VanillaOreHosts.</summary>
    public static class GeologyFacts
    {
        /// <summary>3 (decision 0101): unconsolidated cover (GLiM class 1) takes the nearest mapped bedrock within the rules'
        /// radius, else a sedimentary basin profile, instead of keeping vanilla's strata.</summary>
        public static bool CoveredFill(int rules) => rules >= 3;
        /// <summary>4 (EA-0198, decision 0106): the rock comes from the 30″ rock set (full-resolution GLiM, with Macrostrat's
        /// national maps where they exist) through the rules' litho table, and contacts bend at the scale of its cells.</summary>
        public static bool FineRock(int rules) => rules >= 4;
        /// <summary>5 (EA-0190, decision 0120): on a rock that is not one of vanilla's strata rocks (gneiss, schist, dolostone,
        /// gypsum, tuff, marble, Geology Additions' rocks) vanilla's sand, gravel, beach and lake-bed layers and Earth's sand and
        /// gravel cover take the layers of the material the rules name for it (<see cref="GeologyMaterial.Layers"/>).</summary>
        public static bool RockLayers(int rules) => rules >= 5;
        /// <summary>5 (EA-0242, decision 0120): Earth's andalusite forms only in profiles of rock heated at low pressure
        /// (<see cref="GeologyProfile.Andalusite"/>), not in the slate at the foot of sedimentary sequences.</summary>
        public static bool AndalusiteProfiles(int rules) => rules >= 5;
        /// <summary>5 (EA-0189, decision 0120): with vanilla ores, vanilla's malachite also forms in sandstone, shale,
        /// conglomerate, granite and andesite (VanillaOreHosts adds them to its hosts while the game runs).</summary>
        public static bool MalachiteHosts(int rules) => rules >= 5;
        /// <summary>7 (EA-0407, decisions 0127 and 0132; 6 was in test builds alone, decision 0133): land whose rock nobody has mapped, most of it under the ice of Greenland and
        /// Antarctica, gets a plausible rock (<see cref="UnmappedRock"/>) instead of vanilla's strata.</summary>
        public static bool RockWhereUnmapped(int rules) => rules >= 7;
        /// <summary>3 (decision 0101): clay and peat read a deposit's relief over neighbours 1.2 km away at any scale
        /// (<see cref="DepositSite.FootprintMetres"/>), not 12 blocks.</summary>
        public static bool ReliefInMetres(int rules) => rules >= 3;
        /// <summary>3 (decision 0102): with vanilla ores, vanilla's galena and its silver also form in granite, slate, phyllite,
        /// gneiss and schist (VanillaOreHosts adds them to its hosts while the game runs).</summary>
        public static bool CrystallineGalena(int rules) => rules >= 3;
    }
}
