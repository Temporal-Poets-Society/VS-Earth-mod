namespace EarthMap.Core
{
    /// <summary>
    /// (ER-10, code review 14 November 2026) What a world's terrain rules numbers turn on, as named facts: the one place that
    /// says which version of which family changed what in <see cref="TerrainModel"/>. The numbers are frozen per world
    /// (EarthParams, decision 0002) and set on the model by EarthParams.BuildModel and the server's attach steps; the model's
    /// int properties (ChannelRules, GenFixRules, ...) read and write them here. Every rules test in TerrainModel's own files
    /// goes through a fact; tests/TerrainRulesTests pins each fact's first version, written from the comparisons before they
    /// moved, and the 26-place column hashes of EA-0085 stayed the same across the move. Older worlds keep their rules bit for
    /// bit. Not here yet: RiverNetwork's pool layouts (PoolRules, RiverSettling's SettleRules), the passes' own tests.
    /// </summary>
    public readonly struct TerrainRules
    {
        /// <summary>Channel rules (EarthParams.ChannelRules).</summary>
        public int Channel { get; init; }
        /// <summary>Generation fixes from the code reviews (EarthParams.GenFixRules).</summary>
        public int GenFix { get; init; }
        /// <summary>0064's works rules (EarthParams.Works1318).</summary>
        public int Works { get; init; }
        /// <summary>Shore rules (EarthParams.ShoreRules).</summary>
        public int Shore { get; init; }
        /// <summary>GLO-90 rules (EarthParams.FineElevation).</summary>
        public int Fine { get; init; }
        /// <summary>Surveyed summit rules (EarthParams.Summits).</summary>
        public int Summit { get; init; }
        /// <summary>Detail noise rules (EarthParams.DetailRules).</summary>
        public int Detail { get; init; }
        /// <summary>Included GLO-90 rules (EarthParams.CoarseElevation).</summary>
        public int Coarse { get; init; }
        /// <summary>Climate rules (EarthParams.ClimateRules).</summary>
        public int Climate { get; init; }
        /// <summary>Arid river rules (EarthParams.AridRiverRules).</summary>
        public int Arid { get; init; }
        /// <summary>River flow rules (EarthParams.FlowRules).</summary>
        public int Flow { get; init; }
        /// <summary>Geothermal rules (EarthParams.GeothermalRules).</summary>
        public int Geothermal { get; init; }
        /// <summary>Lake rules (EarthParams.LakeRules, decision 0100).</summary>
        public int Lake { get; init; }

        // ---------------------------------------------------------------- channel rules (0063, 0071, 0073, 0074)

        /// <summary>Channel rules 5, the only ones every world this build runs has (0 without the GLO-90 waters; decision
        /// 0122): the course's channel dredged everywhere at the flow's width, the mask's river water kept wet against the arid
        /// rules, no outline water along the Suez and Panama canals, the channel depth's noise, the flow blended along the
        /// course (0063); one bed where river and sea meet and the solved flow's depth at a mouth (0071); river water as one
        /// bed, still or flowing reach by reach, the mask's narrow pieces the flow passes through kept, the blended depth near
        /// courses (0073); the mask's ponds along a river trimmed to its one width (0074). 0: the outlines cut and narrow the
        /// channel.</summary>
        public bool Dredged => Channel >= 1;

        // (generation fixes 1-5: every world this build runs has them; decision 0122 took their facts out)

        /// <summary>Generation fixes 6 (EA-0255): every reader of the lapse takes <see cref="ClimateSampler.Lapse(double)"/>, land
        /// below sea level warmer down to -500 m. Before, the ground pass and the open land stopped at sea level and the guards,
        /// the ponds and the surface climate (ClimateAt) had no floor.</summary>
        public bool OneLapse => GenFix >= OneLapseGenFix;
        /// <summary>Generation fixes 6 (EA-0340): the open land counts only real water as water; dry land whose top lies below sea level
        /// (the Caspian lowland, the Jordan valley, Turpan, Qattara) is land and gets its classes and trees.</summary>
        public bool DryLandBelowSea => GenFix >= OneLapseGenFix;
        public const int OneLapseGenFix = 6;

        // ---------------------------------------------------------------- works of 1318 (0064)

        /// <summary>Works rules 3 (EA-0042): the sea of 1318 between SEA areas (SeaOf1318.Enclosed), and the sea's side near a SEA
        /// area measured to the land of 1318 (CoastDistanceAt). Below 3 to today's outline as well.</summary>
        public bool SeaOf1318 => Works >= 3;
        /// <summary>Works rules 4 (EA-0053): the islands' outlines inside a SEA or LAND area of 1318 as the works decide.</summary>
        public bool IslandsOf1318 => Works >= 4;
        /// <summary>Works rules 6 (decision 0107): land beside a LAKE area of 1318 is held at its water top (OutlineShore).</summary>
        public bool ShoresOf1318 => Works >= LakeOutlineData.Works1318LakeRules;

        // ---------------------------------------------------------------- GLO-90, summits, detail (0051, 0053, 0031)

        /// <summary>GLO-90 rules 5 (every GLO-90 world this build runs; 0 without GLO-90): beaches end a coast's reach inland.
        /// GLO-90's own heights (the smooth bounded curve, the footprint mean, the summit lift) need no fact: they are read
        /// only where GLO-90 is.</summary>
        public bool FineBounded => Fine >= 5;
        /// <summary>Summit rules 2: surveyed peaks restored where the data's tops lack them.</summary>
        public bool SummitRestore => Summit >= 2;
        /// <summary>Included-GLO-90 rules 1: dry land from the included grid where full GLO-90 isn't used.</summary>
        public bool CoarseHeights => Coarse >= 1;

        // ---------------------------------------------------------------- climate, rivers' water, geothermal

        /// <summary>Climate rules 3: the climate map stores the real rainfall.</summary>
        public bool RealRain => Climate >= RealRainRules;
        public const int RealRainRules = 3;
        /// <summary>Flow rules 1 (0069): the flow solved on the mask's river water (RiverFlowData).</summary>
        public bool SolvedFlow => Flow >= 1;

        // ---------------------------------------------------------------- lakes (decision 0100)

        /// <summary>Lake rules 1 (EA-0183): a river course whose line lies well inside a lake at its level draws nothing there
        /// (TerrainModel.CourseInLake): no channel in the lake's bed, no bank or valley on its shores.</summary>
        public bool CoursesOffLakes => Lake >= 1;
        /// <summary>Lake rules 1 (EA-0184): an outline lake's bed from its real depth (lake-depths-1.bin: HydroLAKES), the 2′ grid's
        /// bathymetry where ETOPO holds the lake's bed (TerrainModel.LakeDepthAt).</summary>
        public bool RealLakeDepths => Lake >= 1;
        /// <summary>Lake rules 2 (EA-0228, decision 0111): a lake's depth in blocks is a sea's of that depth (VerticalScale's sea
        /// curve, below the lake's water top, the same at every scale; TerrainModel.LakeBedTop), from lake-depths-2.bin.</summary>
        public bool LakeSeaDepths => Lake >= 2;
        /// <summary>Lake rules 2: a course at a lake's level eases its channel into the lake's bed (TerrainModel.LakeTrough)
        /// instead of cutting it off at the shore's channel and bank width.</summary>
        public bool LakeTroughs => Lake >= 2;
        /// <summary>Lake rules 3 (EA-0229, decision 0113): the courses' lake stations at the levels of the lakes the world draws
        /// (LakeCourseLevels, applied when EarthParams.BuildRivers prepares the courses).</summary>
        public bool CourseLakeLevels => Lake >= LakeCourseLevels.Rules;

        public override string ToString() => $"terrain rules: channel {Channel}, genfix {GenFix}, works {Works}, shore {Shore}, fine {Fine}, summit {Summit}, detail {Detail}, coarse {Coarse}, climate {Climate}, arid {Arid}, flow {Flow}, geothermal {Geothermal}, lake {Lake}";
    }
}
