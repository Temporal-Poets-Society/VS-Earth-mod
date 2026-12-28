using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EarthMap
{
    /// <summary>
    /// What a new Earth world's params are built from, as the game made the world (EA-0089, CR-A5 of the 14 November 2026
    /// code review): EarthMapSystem reads it from the game and Cylinder World; tests/EarthWorldOptionsTests sets it by hand.
    /// </summary>
    sealed class NewWorld
    {
        public int MapSizeX, MapSizeY, SeaLevel, Seed;
        /// <summary>The world's configuration: the play style's settings and the Earth tab's choices.</summary>
        public ITreeAttribute WorldConfig;
        /// <summary>The river flow query version the installed Hydrology reads (RequiredMods.QueryVersion).</summary>
        public int HydrologyQuery;
        /// <summary>Cylinder World's ring (CylinderCompat).</summary>
        public double CwJumpInset, CwCircumference, CwSeamHalfWidth, CwEquatorZ, CwPoleDistance;
        public int CwSeabedY;
        /// <summary>Whether Cylinder World keeps Earth's own terrain in its seam band (EarthMapSystem.CylinderKeepsEarthSeam):
        /// asked only when earth.json doesn't ask for the gutter, as its answer is logged.</summary>
        public System.Func<bool> CylinderKeepsEarthSeam;
        /// <summary>(Decision 0110) The newest road file if the data store holds it as pinned, else null and why: asked only
        /// with the Earth tab's Roads of 1318 on.</summary>
        public System.Func<(string File, string Why)> RoadFile;
        /// <summary>(EA-0246) The text of ore-settings.json if the data store holds the map of ores as pinned, else null and why:
        /// asked only for a world with real ores.</summary>
        public System.Func<(string Text, string Why)> RealOreSettings;
    }

    /// <summary>
    /// A new Earth world's params, off the game API (EA-0089, CR-A5 of the 14 November 2026 code review): one builder, every
    /// field written once, each choice in one order: the Earth tab (WorldOptions.ReadTab), else earth.json, else the
    /// default. Before, EarthMapSystem.ComputeParams wrote them from earth.json and EarthWorldOptions.Freeze wrote the tab's
    /// over eleven of them. tests/EarthWorldOptionsTests pins 280 new worlds' params (new-world-params.txt), made by the two
    /// before this builder replaced them.
    /// </summary>
    static class WorldParamsBuilder
    {
        const string ConfigFile = EarthConfigStore.FileName;
        // The older arms a new world takes where its data or its Hydrology lacks what the newest needs (rules numbers).
        const int GutterSeabedGutter = 2, RiverEndsAtSea = 2, LakeOutlinesBeforePointGrid = 4, RiverOutlinesPointGrid = 5,
            RiverOutlinesDams3 = 4, CalmLabelsQuery = 3, PoolLayoutBeforeCalmLabels = 10, FlowRulesPointGrid = 2, FlowRulesOutlines4 = 1,
            Works1318Outlines4 = 4;

        /// <summary>The coast outlines (EarthParams.Coasts) a world with this geometry gets by the config: none when they are off,
        /// without the islands, or where the grid's cells are under CoastMinCellBlocks wide.</summary>
        public static int Coasts(EarthMapConfig cfg, EarthGeometry geo, bool islands) =>
            cfg.Coasts && islands && CoastLayer.CellBlocks(geo) >= cfg.CoastMinCellBlocks ? CoastData.FileVersion : 0;

        /// <summary>(Decision 0105) The topsoil a new world saves (EarthParams.Topsoil): the tab's "Soil", except in a ground-column
        /// world, whose columns lay their own soil (climate only there).</summary>
        public static int TopsoilOf(WorldOptions.EarthTab tab, int groundColumns) =>
            GroundColumnFacts.Columns(groundColumns) ? Topsoil.ClimateOnly : tab.Topsoil;

        /// <summary>(EA-0246) The ore settings of a new world with the real distribution of ores: Earth's own with earth.json's
        /// changes on top. Null for another choice, on vanilla's rock, and when the settings or the map of ores are missing.</summary>
        static string RealOreSettingsOf(WorldOptions.EarthTab tab, NewWorld w, EarthMapConfig cfg, ILogger log)
        {
            if (!tab.RealOres)
            {
                if (WorldOptions.RealOresChosen(w.WorldConfig)) log.Warning("Earth: the real distribution of ores needs regional rock or ground columns (Rocks and ores), without {0}'s ore maps; this new world gets the game's ores.", ConfigFile);
                return null;
            }
            var (own, why) = w.RealOreSettings?.Invoke() ?? (null, "no ore settings were looked for");
            if (own == null) { log.Error("Earth: the real distribution of ores can't be read ({0}); this new world gets the game's ores.", why); return null; }
            var problems = new System.Collections.Generic.List<string>();
            string settings = Core.RealOreSettings.Merge(own, cfg.RealOres?.ToString(), problems);
            if (problems.Count > 0) log.Warning("{0}: RealOres: {1}; Earth's own numbers stay there.", ConfigFile, string.Join("; ", problems));
            return settings;
        }

        /// <summary>
        /// The Earth's layout on Cylinder World's ring: the real seam where Cylinder World keeps Earth's terrain in its seam
        /// band and earth.json doesn't ask for the gutter (decision 0030), else the gutter of open sea; <paramref name="gutterSeabed"/>
        /// is EarthParams.GutterSeabed's rules for it. A new world's (Compute), and what EarthMapSystem.RepairSaved lays out again
        /// for a saved world whose layout can't place the Earth (EA-0089 B: the layout alone, no data and nothing else of a new
        /// world's).
        /// </summary>
        public static EarthGeometry Layout(NewWorld w, EarthMapConfig cfg, ILogger log, out int gutterSeabed, out string report)
        {
            bool realSeam = !cfg.SeamGutter && w.CylinderKeepsEarthSeam();
            var inp = new LayoutInput
            {
                WorldWidth = w.MapSizeX,
                GutterMargin = cfg.GutterMargin,
                Gutter = !realSeam,
                CwRingStart = w.CwJumpInset,
                CwRingLength = w.CwCircumference,
                CwBandInner = w.CwSeamHalfWidth - w.CwJumpInset,
                CwEquatorZ = w.CwEquatorZ,
                CwPoleDistance = w.CwPoleDistance,
            };
            string badLayout = EarthLayout.Sanitize(inp);
            if (badLayout.Length > 0) log.Warning("{0}: {1} can't place the Earth; this world uses the defaults for them (it saves the layout, so fix the config before creating the next one).", ConfigFile, badLayout);
            gutterSeabed = realSeam ? TerrainModel.RealSeamVersion : GutterSeabedGutter;
            return EarthLayout.Build(inp, out report);
        }

        /// <summary>A new world's params, as ResolveParams stores them. <paramref name="badSettings"/>: earth.json's settings
        /// that can't make terrain, set back to the defaults (EarthParams.RepairSettings); empty when all were fine.</summary>
        public static EarthParams Build(NewWorld w, EarthMapConfig cfg, EarthData data, ILogger log, out string report, out string badSettings)
        {
            var wc = w.WorldConfig;
            int H = w.MapSizeY;
            int sea = w.SeaLevel;
            // ------------------------------------------------------------------ the layout and the heights (earth.json, the tab)
            var geo = Layout(w, cfg, log, out int gutterSeabedRules, out report);
            double landCurve = cfg.LandCurve, seaCurve = cfg.SeaCurve, topMargin = cfg.TopMargin, seaDepth = cfg.MaxSeaDepth;
            string badCurves = VerticalScale.Sanitize(ref landCurve, ref seaCurve, ref topMargin, ref seaDepth);
            if (badCurves.Length > 0) log.Warning("{0}: {1} can't make terrain; this new world uses the defaults for them (it saves them, so fix the config before creating the next one).", ConfigFile, badCurves);
            var terrain = WorldOptions.Terrain(wc, H);
            var vs = terrain.Build(H, sea, topMargin, landCurve, seaCurve, seaDepth);
            report += string.Format(" World height {0}, sea level {1}: Everest at y={2:0}, deepest sea floor at y={3:0}.", H, sea, vs.TopY, sea - 1 - vs.MaxDepth);
            // ------------------------------------------------------------------ decision 0031's optional data
            // (every world made from the menu reads it: VerticalTerrainOptions.Experimental is false only for the test-only
            // legacy profile)
            // (in this order, before anything else reads the data: each one switches the data on that it reads)
            int fineRain = terrain.Experimental && DataHas(data, d => { d.SetFineRain(true); return d.FineRain; }, d => d.FineRainError, log) ? EarthData.FineRainVersion : 0;
            int summits = terrain.Experimental && DataHas(data, d => { d.SetSummits(true); return d.HasSummits; }, d => d.SummitsError, log) ? KnownSummits.Version : 0;
            int aridity = data != null && DataHas(data, d => { d.SetPenmanAridity(true); return d.PenmanAridity; }, d => d.PenmanError, log) ? EarthData.PenmanAridityVersion : 0;
            string peaks = terrain.Experimental && data?.HasSummits == true ? data.ReadPeaks()?.Signature : null;
            int glaciers = terrain.Experimental && DataHas(data, d => { d.SetGlaciers(true); return d.HasGlaciers; }, d => d.GlaciersError, log) ? EarthData.GlaciersVersion : 0;
            // ------------------------------------------------------------------ the Earth tab, else earth.json, else the default
            var tab = WorldOptions.ReadTab(wc, cfg, data, H);
            string smallestStream = WorldOptions.SmallestStreamChosen(tab.Streams, tab.SmallestStream, geo.RingLength);
            // (EA-0197, decision 0104) ground columns and Earth's ore maps are off the world creation screen in 2.2; earth.json's
            // experimental switches still give them, for development, and say so
            if (cfg.ExperimentalGroundColumns || cfg.ExperimentalOreMaps)
                log.Warning("{0}: {1} on (EXPERIMENTAL, for development; off the world creation screen in Earth 2.2, decision 0104): this new world gets {2} and {3}.",
                    ConfigFile, cfg.ExperimentalGroundColumns && cfg.ExperimentalOreMaps ? "ExperimentalGroundColumns and ExperimentalOreMaps are"
                        : cfg.ExperimentalGroundColumns ? "ExperimentalGroundColumns is" : "ExperimentalOreMaps is",
                    tab.GroundColumns ? "ground columns" : tab.RegionalGeology ? "regional rock without ground columns" : "vanilla's rock layers (no ground columns: its rock isn't regional)",
                    tab.RegionalOres ? "Earth's ore maps" : cfg.ExperimentalOreMaps ? "vanilla's deposits (Earth's ore maps need regional rock, EA-0135)" : "vanilla's deposits");
            if (cfg.GroundColumnsPrototype)
                log.Notification("{0}: GroundColumnsPrototype is no longer read (decision 0104); ExperimentalGroundColumns, off, replaces it.", ConfigFile);
            int geologyRules = tab.RegionalGeology ? RegionalGeologyCatalog.RulesVersion : 0;
            int groundColumns = tab.GroundColumns && tab.RegionalGeology ? GroundColumns.RulesVersion : 0;
            int oreLayers = GroundColumnFacts.Columns(groundColumns) ? OreLayers.RulesVersion : 0;
            // (decision 0119, EA-0244) a regional-rock or ground-column world gets real bauxite (the catalogue's bodies), or
            // vanilla's by the old earthOreDeposits key (decision 0128); vanilla rock keeps vanilla's and the ore maps place their own
            int bauxiteRules = tab.RegionalGeology && !tab.RegionalOres ? RealBauxite.RulesVersion : 0;
            int oreRules = tab.RegionalOres && tab.RegionalGeology ? OreBackground.CurrentRules : 0;
            bool realBauxite = BauxiteFacts.Chosen(bauxiteRules) && tab.RealBauxite;
            string realOreSettings = RealOreSettingsOf(tab, w, cfg, log);
            // "Nature" vanilla on the tab: placement by climate alone, no regional tree allocation either
            bool regionalTrees = cfg.RegionalTrees && !(tab.PlantsOnTab && !tab.Plants1318);
            // decision 0075: "Biomes" on its own; either choice of plants and of animals goes with either Biomes
            bool earthBiomes = !tab.VanillaBiomes;
            // the land heights (0053; GLO-90 full, included or built in) and the waters on them
            int fineElevation = tab.Elevation == "glo90" ? FineElevation.Version : 0;
            // the included GLO-90 heights: the land heights of "glo90coarse", and where full GLO-90 can't be downloaded
            int coarseElevation = tab.Elevation != "builtin" && data?.Coarse != null ? CoarseElevation.Version : 0;
            // rivers on GLO-90 with either GLO-90 choice (their valleys are in the land then)
            // (2: with the reaches the water atlas moved, 3: and the side arms, where the installed data allows; 0053 items 14, 16)
            int riverCourses = tab.Elevation != "builtin" && data != null ? data.Glo90RiverCourses : 0;
            // modern dams taken out (no dams in 1318: 0053 item 19), on the courses the dam file was made for: dam rules 4 on
            // courses rules 5 (decision 0092, GLO-90's pixel-is-point grid), 3 on courses rules 4, rules 1 on courses rules 3
            // (ER-28: the comment named rules 2)
            int damRules = tab.Elevation != "glo90" ? 0 : DamRemovalData.RulesForCourses(riverCourses);
            // and its rivers, at the river courses' levels (0053 item 18), through the old reservoirs with the dams out: the
            // outlines baked with that dam file's corridors (dam rules 2: version 3, 0063; rules 1: version 2)
            // (dam rules 3, decision 0069: version 4, on its reservoirs and corridors; a new outline version is a new arm here,
            // RiverOutlineData.FileVersion and EarthParams.RulesAgainstBuild name the newest)
            // (dam rules 4, decision 0092: version 5, on GLO-90's pixel-is-point grid with its reservoirs and corridors)
            int riverOutlines = tab.Elevation == "glo90" ? RiverOutlineData.VersionForDams(damRules) : 0;
            // decision 0092 (EA-0148): the water mask's lakes, rivers, canals and flow on GLO-90's pixel-is-point grid go
            // together (the courses rules 5 bundle); a world whose installed data lacks the new courses keeps them all as before
            bool pointGrid = riverOutlines >= RiverOutlinesPointGrid;
            // the channel rules with them (0063 channel rules 1, "dredging": the course's channel everywhere, at the flow's width
            // or the river's measured one where narrower)
            int channelRules = riverOutlines >= 1 && riverCourses >= 1 ? TerrainModel.ChannelRulesVersion : 0;
            // EA-0179 (decision 0098): the coarse river rules in new worlds at 1:50 and coarser (Streams "auto" draws "ends" there)
            bool coarse = cfg.Rivers && !WorldOptions.FineScale(geo.RingLength) && WorldOptions.StreamsFor(cfg.Streams, geo.RingLength) == "ends";
            var p = new EarthParams
            {
                Version = EarthParams.CurrentVersion,
                Enabled = true,
                CreationOptionsVersion = EarthParams.CreationOptionsNewest,
                // ---------------------------------------------------------------- the layout
                RingStart = geo.RingStart, RingLength = geo.RingLength, Wraps = geo.Wraps, Gutter = geo.Gutter,
                EquatorZ = geo.EquatorZ, BlocksPerDegreeZ = geo.BlocksPerDegreeZ, SeamLon0 = geo.SeamLon0,
                Cylinder = true,
                GutterBridges = true,
                GutterSeabed = gutterSeabedRules,
                GutterSeabedY = Math.Max(w.CwSeabedY, (int)(sea - 1 - vs.MaxDepth)),
                NoiseSeed = w.Seed,
                // ---------------------------------------------------------------- the heights
                MapHeight = H, SeaLevel = sea, TopY = vs.TopY, LandH0 = vs.LandH0, MaxDepth = vs.MaxDepth, SeaD0 = vs.SeaD0,
                LinearLand = vs.LinearLand, LocalAlpineEcology = terrain.LocalEcology, PhysicalRockExposure = terrain.PhysicalRock,
                TerrainProfile = terrain.Experimental ? terrain.Budget + "/" + terrain.Curve + "/" + terrain.Detail : null,
                DetailScale = cfg.DetailScale * terrain.DetailMultiplier,
                DetailRules = TerrainModel.DetailRulesVersion,
                // the code review of 11 November 2026: dry land below 0 m, springs at whole blocks, crops in the river belt, dry
                // river beds' gravel (TerrainModel.GenFixRules)
                GenFixRules = TerrainModel.GenFixRulesVersion,
                SummitMinElevation = tab.SummitMinElevation,
                FineElevation = fineElevation,
                CoarseElevation = coarseElevation,
                RockFloorDepth = tab.RockFloorDepth,
                // ---------------------------------------------------------------- climate (decision 0031's data above)
                // A04: it reaches world generation's temperatures, so the world keeps the value it was made with
                ExtendTemperature = cfg.ExtendTemperatureRange,
                TemperatureRangeFrozen = EarthParams.TemperatureRangeFrozenNewest,
                // decision 0031: the real rainfall (rules 3) for every world made from the menu; rules 2 only in the test-only legacy profile
                ClimateRules = terrain.Experimental ? TerrainRules.RealRainRules : TerrainModel.RealLapseRules,
                FineRain = fineRain,
                Summits = summits,
                AridityRules = aridity,
                PeakCatalogSignature = peaks,
                Glaciers = glaciers,
                ClimateData = data?.ClimateFixAvailable ?? 0,
                // A6: the zones and fire rules read weather.bin's monthly normals; a later start compares (BuildAndAttachModel)
                WeatherDataMade = data?.Weather?.Signature,
                // ---------------------------------------------------------------- rivers, lakes, coasts
                Rivers = cfg.Rivers,
                RiverFalls = cfg.Rivers ? RiverFalls.Version : 0,
                RiverChannels = cfg.Rivers ? SeaChannels.Version : 0,
                // (decision 0107: rules 3 read lakes-2.bin, in the mod)
                RiverEnds = !cfg.Rivers ? 0 : data == null || data.HasTerminalLakes(2) ? Core.RiverEnds.Version : RiverEndsAtSea,
                RiverDeltas = cfg.Rivers ? Core.RiverDeltas.Version : 0,
                RiverWidths = cfg.Rivers ? RiverNetwork.WidthRulesVersion : 0,
                // EA-0159 (decision 0095): the Earth tab's River width as a multiplier of 1:10's widths (0: 2.1's, as ×1 at 1:10)
                RiverWidthMultiplier = cfg.Rivers ? WorldOptions.RiverWidthMultiplier(tab.RiverWidthFit, tab.RiverWidth, geo.RingLength) : 0,
                // pool layout 8 (steps without sills) only with a Hydrology that reads the river flow query (decision 0027): without
                // it, sill-less steps are not safe from its communicating vessels. Pool layouts 9 and 10 (flow-labelled rapid
                // sources) only with one that reads RiverFlowAt and keeps those labels when the water updates (its query version 2).
                // Pool layout 11 (flow-labelled calm rivers, decision 0046) only with one that keeps them in every river column (3).
                // RequiredMods refuses a new Earth world before this without query version 3 (RiverQueryMinimum, Hydrology
                // 0.6.2), so every new world gets layout 11; the fallback to 10 below is kept for a Hydrology that reports less.
                RiverPoolLayout = !cfg.Rivers ? 0 : w.HydrologyQuery >= CalmLabelsQuery ? RiverNetwork.PoolLayoutVersion : Math.Min(PoolLayoutBeforeCalmLabels, RiverNetwork.PoolLayoutVersion),
                RiverMinDischarge = cfg.RiverMinDischarge,
                RiverWidthScale = cfg.RiverWidthScale,
                // (EA-0179: at 1:50 and coarser every stream from the Earth tab's Smallest stream, one block wide)
                StreamMode = coarse && WorldOptions.StreamsFor(cfg.Streams, geo.RingLength) == "ends" ? "all" : WorldOptions.StreamsFor(cfg.Streams, geo.RingLength),
                // EA-0131 (decision 0061): the streams layer below 20 m³/s, on full GLO-90 at 1:25 and finer where the streams are "all"
                StreamRules = cfg.Rivers && cfg.StreamsLayer && fineElevation >= 1 && riverCourses >= 1 && channelRules >= 1
                    && WorldOptions.StreamsFor(cfg.Streams, geo.RingLength) == "all" && WorldOptions.FineScale(geo.RingLength) ? StreamLayer.RulesVersion : 0,
                StreamMinDischarge = coarse ? WorldOptions.SmallestStream(smallestStream, geo.RingLength, cfg.RiverMinDischarge) : cfg.StreamMinDischarge,
                RiverStraighten = cfg.RiverStraighten,
                RiverSmoothWidths = cfg.RiverSmoothWidths,
                RiverRelief = cfg.RiverRelief,
                NoRiverRapids = tab.NoRiverRapids,
                RiverCourses = riverCourses,
                // the water mask's lakes from their outlines with full GLO-90 (their levels are its heights'; 0053 item 17)
                LakeOutlines = tab.Elevation == "glo90" ? (pointGrid ? LakeOutlineData.FileVersion : LakeOutlinesBeforePointGrid) : 0,
                ModernReservoirRules = tab.Elevation == "glo90" && pointGrid ? ModernReservoirs.RulesVersion : 0,
                LakeBeltRules = tab.Elevation == "glo90" && pointGrid ? LakeBelt.RulesVersion : 0,
                // (decisions 0100, 0111, 0113) courses draw nothing inside lakes, the lakes' real depths and the courses' lake levels:
                // with lake outlines 5 and the files made for them (lake-depths-2.bin, lake-course-levels-1.bin, in the mod)
                LakeRules = tab.Elevation == "glo90" && pointGrid && data?.LakeDepthsFor(LakeOutlineData.FileVersion, TerrainModel.LakeRulesVersion) != null
                    && data.LakeCourseLevelsFor(LakeOutlineData.FileVersion) != null ? TerrainModel.LakeRulesVersion : 0,
                DamRules = damRules,
                RiverOutlines = riverOutlines,
                // EA-0179 (decision 0098): at 1:50 and coarser, rivers and one-block streams by discharge, the mask's river water
                // only along them
                CoarseRiverRules = coarse ? RiverNetwork.CoarseRulesVersion : 0,
                ChannelRules = channelRules,
                RiverBendRules = channelRules >= 1 ? RiverBends.RulesVersion : 0,
                // decision 0069: the flow solved on river outlines 4's water, with its rerouted mouths (on courses rules 4's list)
                // (flow rules 2, decision 0092: on GLO-90's pixel-is-point grid, on courses rules 5's list)
                FlowRules = riverOutlines >= RiverOutlinesPointGrid && channelRules >= 1 && riverCourses == DamRemovalData.CourseRules4 ? FlowRulesPointGrid
                    : riverOutlines >= RiverOutlinesDams3 && channelRules >= 1 && riverCourses == DamRemovalData.CourseRules2 ? FlowRulesOutlines4 : 0,
                MinSeaDepth = TerrainModel.ShipSeaDepth,
                LakeShores = ShoreData.FileVersion,
                AridRiverRules = AridHydrology.Version,
                StraitRules = NavigableStraits.Version,
                ReservoirRules = EarthParams.ReservoirRulesVersion,
                LakeOutlets = data?.Outlets != null ? OutletData.FileVersion : 0,
                GridLakeRules = data?.GridLakeDepths != null ? TerrainModel.GridLakeRulesVersion : 0,
                SeaReferee = data?.SeaRefereeAvailable ?? 0,
                // decision 0064: coasts and waters as of 1318 where people changed them later
                // (decision 0107: works rules 6 add the lakes of 1318, works-1318-4.bin)
                Works1318 = pointGrid && data?.Works1318For(LakeOutlineData.Works1318LakeRules) != null ? LakeOutlineData.Works1318LakeRules
                    : pointGrid && data?.Works1318For(LakeOutlineData.Works1318PointRules) != null ? LakeOutlineData.Works1318PointRules
                    : data?.Works1318 != null ? Works1318Outlines4 : 0,
                PerennialRules = data?.HasNonPerennial == true ? NonPerennialData.RulesVersion : 0,
                Canals = WorldOptions.CanalCodes(wc),
                Islands = cfg.Islands ? IslandLayer.RulesVersion : 0,
                Coasts = Coasts(cfg, geo, cfg.Islands),
                MinIslandBlocks = cfg.MinIslandBlocks,
                ShoreZoneRules = Core.ShoreZones.RulesVersion,
                // decision 0070: the shore strip of the coast's own material
                ShoreRules = Core.ShoreMaterial.RulesVersion,
                SpringRules = tab.SpringRules,
                PondRules = tab.PondRules,
                WaterTableRules = WaterTable.RulesVersion,
                GeothermalRules = Geothermal.RulesVersion,
                // ---------------------------------------------------------------- rocks, ground and ores ("Rocks and ores")
                RegionalGeology = tab.RegionalGeology,
                GeologyRulesVersion = geologyRules,
                GeologyTransitionBlocks = cfg.GeologyTransitionBlocks,
                GroundColumns = groundColumns,
                // real bauxite's bodies and the ore catalogue read the depth curve too: without ground columns the default, saved so it stays
                GroundDepth = GroundColumnFacts.Columns(groundColumns) ? tab.GroundDepth : realBauxite || oreRules >= OreBackground.Rules6 ? DepthCurve.Default : null,
                OreLayers = oreLayers,
                RegionalOres = tab.RegionalOres,
                OreRulesVersion = tab.RegionalOres ? RegionalOreCatalog.Version : 0,
                // 0065: the ore maps use the catalogue's bodies (in their layers with ground columns); EA-0135: on regional rock
                // too, from ore rules 6 (before it such a world saved 0, rules v3)
                OreRules = oreRules,
                OreSettingsJson = System.Text.Json.JsonSerializer.Serialize(cfg.Ores ?? new OreTuning()),
                // decision 0077: Earth's crafting rules wherever Earth decides where bauxite lies
                CraftingRules = CraftingRulesFor(groundColumns, tab.RegionalOres, bauxiteRules, realBauxite),
                BauxiteRules = bauxiteRules,
                RealBauxite = realBauxite,
                // (EA-0246) the real distribution of ores, with the settings as they are now
                RealOres = realOreSettings != null ? RealOrePlan.RulesVersion : 0,
                RealOreSettings = realOreSettings,
                // (EA-0182, decision 0117) one rock under the deep ocean, in every new world
                DeepOceanRules = DeepOcean.RulesVersion,
                DepositSet = EarthDepositSet.Version,
                // decision 0097: vanilla's deposits at their depth below the local ground (the ore maps place their own)
                DepositDepthRules = tab.RegionalOres ? 0 : EarthParams.DepositDepthRulesVersion,
                // decision 0099: vanilla's rock layers under the local ground (Earth's regional rock lays its own)
                VanillaStrataRules = tab.RegionalGeology ? 0 : EarthParams.VanillaStrataRulesVersion,
                // (decision 0105) "Soil": Earth soil wherever vanilla's block layers lay the soil (ground columns lay their own);
                // climate only keeps soil rules 3, so such a world's params are as before
                SoilRules = TopsoilOf(tab, groundColumns) > 0 ? Topsoil.RulesVersion : SoilFertility.RulesVersion,
                Topsoil = TopsoilOf(tab, groundColumns),
                SaltLakeRules = SaltLakes.RulesVersion,
                SoilEdgeRules = Topsoil.On(TopsoilOf(tab, groundColumns)) ? Topsoil.EdgeRulesVersion : 0,
                DesertRules = tab.RealDeserts && Topsoil.On(TopsoilOf(tab, groundColumns)) ? DesertGround.RulesVersion : 0,
                FloodGreenRules = GroundColumnFacts.Columns(groundColumns) || Topsoil.On(TopsoilOf(tab, groundColumns)) ? TerrainModel.FloodGreenRulesVersion : 0,
                DesertEdgeRules = GroundColumnFacts.Columns(groundColumns) || Topsoil.On(TopsoilOf(tab, groundColumns)) ? DesertEdge.RulesVersion : 0,
                // ---------------------------------------------------------------- plants and animals ("Plants", "Animals", "Seeds in loot vessels", "Biomes")
                RegionalTrees = regionalTrees,
                TreeRulesVersion = regionalTrees ? RegionalTreeCatalog.RulesVersion : 0,
                DesertTreeRules = regionalTrees ? RegionalTreeCatalog.DesertRulesVersion : 0,
                WildFruitRules = regionalTrees && tab.Plants1318 ? WildFruitTrees.RulesVersion : 0,
                RegionalFauna = tab.Animals1318,
                FaunaRulesVersion = tab.Animals1318 ? RegionalFaunaCatalog.RulesVersion : 0,
                VanillaFaunaRanges = tab.Animals1318 ? VanillaFaunaRanges.Version : 0,
                PlacementRules = tab.Plants1318 ? PlacementCatalogue.RulesVersion : 0,
                PlantLimitRules = regionalTrees || tab.Plants1318 ? RegionalPlantCatalog.LimitRulesVersion : 0,
                VanillaVesselSeeds = tab.VanillaVesselSeeds,
                IncludeExtinctAnimals = tab.IncludeExtinctAnimals,
                ChickensByRange = tab.ChickensByRange,
                // Decision 0054: worlds with animals as around 1318 get their ranges as around 1318 unless earth.json asks for "current".
                FaunaRangeProfile = tab.Animals1318 && cfg.FaunaRangeProfile != RegionalFaunaCatalog.CurrentProfile ? RegionalFaunaCatalog.Profile1318 : cfg.FaunaRangeProfile,
                VanillaBiomes = earthBiomes ? 0 : EarthParams.VanillaBiomesVersion,
                // EA-0054 step 2: trees and shrubs by each column's site
                SiteRules = earthBiomes ? Core.SiteNiche.RulesVersion : 0,
                SiteSoilRules = earthBiomes && Topsoil.On(TopsoilOf(tab, groundColumns)) ? SiteNiche.SoilRulesVersion : 0,
                // (decision 0086) the monthly temperature layer for the live temperature; without the file a reading keeps rules 0's shape
                SeasonRules = EarthParams.SeasonRulesVersion,
                // (decision 0087) the climate as around 1318, in world generation and the live temperature alike; only where
                // this Earth has temperature-1318.bin (Fable's F4), as the other data files
                Climate1318 = data != null && DataHas(data, d => { d.SetPaleo1318(true); return d.Paleo1318; }, d => d.Paleo1318Error, log)
                    ? EarthData.Climate1318Version : 0,
                ZoneRules = earthBiomes ? ClimateZones.RulesVersion : 0,
                FireRules = earthBiomes ? FireRegime.RulesVersion : 0,
                WetlandRules = earthBiomes ? WetlandGrid.RulesVersion : 0,
                // EA-0231: forest of a world five centuries without people
                ForestRules = earthBiomes ? OpenLandRules.RulesVersion : 0,
                // the Earth tab's forest settings, kept with the world (forest rules 1 only)
                BranchRaise = earthBiomes ? WorldOptions.BranchRaise(tab.BranchRaise) : 0,
                RiverMeadows = earthBiomes ? WorldOptions.NatureSetting(tab.RiverMeadows) : 0,
                GrazedMeadows = earthBiomes ? WorldOptions.NatureSetting(tab.GrazedMeadows) : 0,
                ForestFires = earthBiomes ? WorldOptions.NatureSetting(tab.ForestFires) : 0,
                RoadMeadows = earthBiomes ? WorldOptions.NatureSetting(tab.RoadMeadows) : 0,
                MeadowFill = earthBiomes ? WorldOptions.MeadowFill(tab.MeadowFill) : 0,
                MeadowRange = earthBiomes ? WorldOptions.MeadowRange(tab.MeadowRange) : 0,
                ForestPattern = earthBiomes ? WorldOptions.ForestPattern(tab.ForestPattern) : 0,
                GroundCoverRules = earthBiomes ? GroundCover.RulesVersion : 0,
                AlpineSurfaceRules = earthBiomes && terrain.LocalEcology ? MountainEcology.SurfaceVersion : 0,
                // ---------------------------------------------------------------- weather ("Weather", rain and storms)
                Weather = tab.Weather,
                WeatherModelRules = WeatherSettings.Newest,
                WeatherPace = cfg.WeatherPace,
                RainFrequency = tab.RainFrequency,
                StormFrequency = tab.StormFrequency,
            };
            // (EA-0200, decision 0098) Small streams at 1:25 and finer: the streams layer's smallest (0 where all fit, every stream
            // of the layer)
            if (p.StreamRules >= 1) p.StreamLayerMinDischarge = WorldOptions.SmallestLayerStream(smallestStream);
            // (EA-0201, decision 0110) roads around 1318: with the Earth tab's Roads of 1318 on (the default) and the road file in
            // the store
            p.RoadFile = RoadFileFor(w, tab.Roads, log);
            p.RoadRules = p.RoadFile != null ? Core.RoadRules.Version : 0;
            // (EA-0222) how many of the roads, kept with the world: the road file's levels are laid by it
            p.RoadDensity = p.RoadFile != null ? WorldOptions.RoadDensity(tab.RoadDensity) : 0;
            // (EA-0123, decision 0146) where works rules 4 make the canals land (they need the coast outlines); the trenches are in the full GLO-90 heights alone
            p.CanalCutRules = p.FineElevation >= 1 && p.Coasts >= 1 && p.Works1318 >= Works1318Outlines4 ? CanalCuts.RulesVersion : 0;
            badSettings = p.RepairSettings(new EarthMapConfig());
            return p;
        }

        /// <summary>(Decision 0110) The road file a new world reads: the newest, with the Earth tab's Roads of 1318 on and the file
        /// in the data store as pinned (said in the log either way); null otherwise.</summary>
        static string RoadFileFor(NewWorld w, bool roads, ILogger log)
        {
            if (!roads)
            {
                log.Notification("Earth Map: Roads of 1318 is set to none; this new world has no roads.");
                return null;
            }
            var (file, why) = w.RoadFile?.Invoke() ?? (null, "no road file was looked for");
            if (file == null)
            {
                log.Warning("Earth Map: Roads of 1318 is on, but the road file can't be read ({0}); this new world has no roads.", why);
                return null;
            }
            log.Notification("Earth Map: this new world gets the roads of 1318 (roads rules {0}, {1}).", Core.RoadRules.Version, file);
            return file;
        }

        /// <summary>Whether an optional data file of decision 0031 is in this Earth Map (a new world records it only then); logs why not.</summary>
        static bool DataHas(EarthData data, System.Func<EarthData, bool> load, System.Func<EarthData, string> error, ILogger log)
        {
            if (data == null) return false;   // (tests that build params without data; a server always has it)
            if (load(data)) return true;
            log.Error("Earth Map: {0}; this new world goes without it. Reinstall the mod.", error(data) ?? "data missing");
            return false;
        }

        /// <summary>Earth's crafting rules (<see cref="EarthCrafting"/>) for a new world: on with ground rules 2 and later
        /// (decision 0076; they stay on when such a world chooses vanilla's bauxite, as they bring grog and fire clay too), with
        /// Earth's ore maps (they place bauxite by its real districts), or with real bauxite (bauxite rules 1, decision 0119: the
        /// catalogue's bauxite bodies only).</summary>
        public static int CraftingRulesFor(int groundColumns, bool regionalOres, int bauxiteRules, bool realBauxite)
            => groundColumns >= 2 || regionalOres || realBauxite && Core.BauxiteFacts.Crafting(bauxiteRules) ? EarthParams.CraftingRulesVersion : 0;
    }
}
