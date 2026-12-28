using System;
using System.Globalization;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace EarthMap
{
    /// <summary>
    /// The Earth tab of the world creation screen (decision 0023): worldconfig.json at the mod's root declares the options,
    /// assets/game/lang/worldconfig-en.json names them. They are stored in the world's configuration and read once, when a
    /// new Earth world is created.
    /// </summary>
    public static class WorldOptions
    {
        /// <summary>The 1:100 play style's code; the other scales' codes add their ratio (<see cref="PlayStyleCodes"/>).</summary>
        public const string PlayStyleCode = "earth";

        /// <summary>The Earth play styles: "earth" (1:100) and one per other scale (worldconfig.json), each setting the Earth
        /// size; its world height, mountains, rivers and streams follow the size (<see cref="Fits"/>). 1:5 has none: the size is chosen by hand.</summary>
        public static readonly string[] PlayStyleCodes = { PlayStyleCode, "earth-200", "earth-50", "earth-25", "earth-10" };

        public static bool IsEarthStyle(string code) => code != null && Array.IndexOf(PlayStyleCodes, code) >= 0;

        /// <summary>(EA-0248) The Earth tab's "Make an Earth world". Each Earth play style turns it on, so copied or pasted Earth
        /// settings carry it: the game's New world screen makes the world with the list's play style, whatever was chosen or
        /// pasted under Customize.</summary>
        public const string EarthWorldKey = "earthWorld";

        public static bool EarthWorldBox(ITreeAttribute wc) => string.Equals(Get(wc, EarthWorldKey, "").Trim(), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>(EA-0248) The Earth play style a new world takes because its box is on: a standard world of another style,
        /// as the Earth style of its Earth size (1:100's for the sizes without one); null when it keeps its own style. An
        /// Earth style's world stays Earth with the box off, and an existing world is never changed.</summary>
        public static string EarthStyleFor(bool isNew, string worldType, string playStyle, ITreeAttribute wc, bool enabled)
        {
            if (!isNew || !enabled || worldType != "standard" || IsEarthStyle(playStyle) || !EarthWorldBox(wc)) return null;
            string style = PlayStyleCode + "-" + Get(wc, SizeKey, "").Trim();
            return IsEarthStyle(style) ? style : PlayStyleCode;
        }

        /// <summary>Whether this start creates the world: a new save, or the retry of a failed first creation (it already has a save) while its creating mark has no Cylinder World record beside it; ask before WorldReady, which writes that record.</summary>
        public static bool IsNewWorld(ISaveGame save) => save.IsNew || IsNewWorld(save.GetData(EarthParams.CreatingKey), save.GetData(EarthParams.CylinderRecordKey));
        /// <summary><see cref="IsNewWorld(ISaveGame)"/> from the stored creating mark and Cylinder World record.</summary>
        public static bool IsNewWorld(byte[] creating, byte[] cylinderRecord) => creating is { Length: > 0 } && cylinderRecord == null;
        /// <summary>Only consulted without saved EarthParams. Never infer a style from Earth tab keys: the menu adds
        /// their defaults to every style. A missing/foreign style is deliberately vanilla.</summary>
        public static bool CreatesEarth(bool isNew, string worldType, string playStyle, bool enabled)
            => isNew && enabled && worldType == "standard" && IsEarthStyle(playStyle);

        public const string NatureKey = "earthNature";
        public const string NatureValue1318 = "1318";

        /// <summary>
        /// Decision 0047: "Plants and trees": as around 1318, vanilla placement by climate alone, or as "Plants and animals" says (default). The key chose for animals too
        /// until they got their own (<see cref="AnimalRangesKey"/>); before it, "earthAnimals" did, read when it is missing.
        /// </summary>
        public static bool Plants1318(ITreeAttribute wc, bool fallback) => Word(wc, NatureKey) switch
        {
            NatureValue1318 => true,
            "vanilla" => false,
            _ when ByClimate(wc) => false,
            AsNature => true,
            _ => wc?.HasAttribute(NatureKey) == true ? fallback : RegionalAnimals(wc, fallback),
        };

        public const string AnimalRangesKey = "earthAnimalRanges", VesselSeedsKey = "earthVesselSeeds";

        /// <summary>(EA-0381) "Animals": as around 1318, by climate alone, or as "Plants and animals" says (default). Without the key "earthNature" means both, which
        /// only a world made before the key has: for a new one the game fills in every option's default before Earth reads them.</summary>
        public static bool Animals1318(ITreeAttribute wc, bool fallback) => Word(wc, AnimalRangesKey) switch
        {
            NatureValue1318 => true,
            "vanilla" => false,
            _ when ByClimate(wc) => false,
            AsNature => true,
            _ => wc?.HasAttribute(AnimalRangesKey) == true ? fallback : Plants1318(wc, fallback),
        };

        /// <summary>(EA-0381) The game's own seeds in loot vessels everywhere, instead of the land's (src/VesselSeeds): by the older key,
        /// or where nature goes by climate and the plants do too.</summary>
        public static bool VanillaVesselSeeds(ITreeAttribute wc) => Choice(wc, VesselSeedsKey, "vanilla", NatureValue1318, false) || ByClimate(wc) && !Plants1318(wc, false);

        public const string BiomesKey = "earthBiomes", BiomesEarth = "earth", BiomesVanilla = "vanilla";

        /// <summary>
        /// EA-0061, decision 0075: Earth's vegetation zones, fire, open wetlands, ground cover and alpine surfaces, or none of them and
        /// vanilla's own forest and shrub maps: by the older key "Biomes" at "vanilla", or where nature goes by climate, unless "Forests and
        /// open land" asks for the real ones. Independent of which plants and animals live where.
        /// </summary>
        public static bool VanillaBiomes(ITreeAttribute wc)
            => Choice(wc, BiomesKey, BiomesVanilla, BiomesEarth, false) || ByClimate(wc) && Word(wc, ForestPatternKey) != "nature";

        public static bool RegionalAnimals(ITreeAttribute wc, bool fallback)
            => Choice(wc, "earthAnimals", "regional", "vanilla", fallback);

        /// <summary>Summit height correction (decision 0039): listed peaks at or above this real elevation get their missing height
        /// back. Off the Earth tab from 2.2.0-rc.13 (EA-0204, the author: "if we still use [it] we may take [it] off the GUI"): a
        /// new world takes DefaultSummitMinElevation, unless its world config says otherwise (servers, tests).</summary>
        public const string SummitKey = "earthSummitCorrection";
        public const int DefaultSummitMinElevation = 3000;

        public static int SummitMinElevation(ITreeAttribute wc)
        {
            string value = Get(wc, SummitKey, "3000").Trim().ToLowerInvariant();
            if (value == "off") return -1;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minimum)
                && minimum >= 1000 && minimum <= 8000 && minimum % 1000 == 0 ? minimum : DefaultSummitMinElevation;
        }

        static bool Choice(ITreeAttribute wc, string key, string on, string off, bool fallback)
        {
            string value = Get(wc, key, "").Trim().ToLowerInvariant();
            return value == on ? true : value == off ? false : fallback;
        }

        static double Frequency(ITreeAttribute wc, string key, double fallback, double max)
        {
            return double.TryParse(Get(wc, key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value) && value >= 0 && value <= max ? value : fallback;
        }

        /// <summary>
        /// A new world's Earth-tab choices (EA-0089 C, CR-A5 of the 14 November 2026 code review), each resolved the one way:
        /// the tab's key, else earth.json (the server config's switches from before the tab), else the default.
        /// WorldParamsBuilder.Build writes a new world's params from them, each field once. Creation only: existing saves never
        /// pass through this.
        /// </summary>
        public sealed class EarthTab
        {
            /// <summary>Summits corrected from this height (m), -1 off (<see cref="SummitMinElevation(ITreeAttribute)"/>).</summary>
            public int SummitMinElevation;
            /// <summary>Earth's ore maps (decision 0077's bauxite with them), from earth.json's ExperimentalOreMaps alone.</summary>
            public bool RegionalOres;
            /// <summary>"Rocks and ores": real bauxite (decisions 0114 and 0119); it takes effect with regional rock and ground
            /// columns. Only the old key's OreDepositsVanilla keeps vanilla's bauxite.</summary>
            public bool RealBauxite;
            /// <summary>"Rocks and ores": the real distribution of ores (OreDepositsReal, EA-0246), with real bauxite; only with
            /// regional rock or ground columns.</summary>
            public bool RealOres;
            /// <summary>"Rocks and ores": regional rock regions (not vanilla).</summary>
            public bool RegionalGeology;
            /// <summary>"Rocks and ores": ground columns on the rock regions.</summary>
            public bool GroundColumns;
            /// <summary>Ground depth for ground columns: one of DepthCurve.Choices.</summary>
            public string GroundDepth;
            /// <summary>"Soil": Core.Topsoil.ClimateOnly, VanillaTiers or RealisticTiers (<see cref="Soil(ITreeAttribute)"/>).</summary>
            public int Topsoil;
            /// <summary><see cref="RealDeserts(ITreeAttribute)"/>.</summary>
            public bool RealDeserts;
            /// <summary>"Plants" and "Animals": as around 1318 (decision 0047, EA-0381).</summary>
            public bool Plants1318, Animals1318;
            /// <summary>The plants are the screen's choice ("vanilla" there also means no regional tree allocation).</summary>
            public bool PlantsOnTab;
            /// <summary>"Seeds in loot vessels": the game's (<see cref="VanillaVesselSeeds(ITreeAttribute)"/>).</summary>
            public bool VanillaVesselSeeds;
            /// <summary>"Biomes": vanilla's (decision 0075).</summary>
            public bool VanillaBiomes;
            public bool IncludeExtinctAnimals, ChickensByRange, Weather, NoRiverRapids;
            /// <summary>"River width" (RiverWidthFitKey, % of what fits the size) and the older width (RiverWidthKey, % of 1:10's), as the
            /// world config holds them; RiverWidthMultiplier with the world's ring.</summary>
            public string RiverWidthFit, RiverWidth;
            /// <summary>"Small streams" (StreamsFitKey) and the older smallest stream (SmallestStreamKey, m³/s), as the world config holds
            /// them; SmallestStreamChosen with the world's ring.</summary>
            public string Streams, SmallestStream;
            /// <summary>"Roads of 1318" (RoadsAllKey, else the older RoadsKey): on unless the world config turns it off (the author, 28 November 2026: "GUI
            /// shall have option to opt out of roads").</summary>
            public bool Roads;
            /// <summary>How many of the roads, in % (<see cref="RoadsChosen"/>; <see cref="RoadDensity(string)"/>).</summary>
            public string RoadDensity;
            /// <summary>(EA-0231) "Height to first branches" (%) as the world config holds it.</summary>
            public string BranchRaise;
            /// <summary>(EA-0231) "Meadows along rivers", "Grazed meadows", "Forest fires" and "Meadows along roads" (%) as the
            /// world config holds them.</summary>
            public string RiverMeadows, GrazedMeadows, ForestFires, RoadMeadows;
            /// <summary>(EA-0231) "Meadow fill height" (m) and "Meadow range" (blocks, or "unlimited") as the world config holds them.</summary>
            public string MeadowFill, MeadowRange;
            /// <summary>(EA-0231) "Forest pattern" ("nature" or "vanilla") as the world config holds it.</summary>
            public string ForestPattern;
            public double RainFrequency, StormFrequency;
            public int SpringRules, PondRules, RockFloorDepth;
            /// <summary>Land heights: "glo90", "glo90coarse" or "builtin" (<see cref="Elevation"/>).</summary>
            public string Elevation;
        }

        /// <summary>The Earth tab's choices for a new world of <paramref name="mapHeight"/> blocks (<see cref="EarthTab"/>).</summary>
        public static EarthTab ReadTab(ITreeAttribute wc, EarthMapConfig cfg, EarthData data, int mapHeight)
        {
            // without a known rock earth.json decides, as before the tab
            var (rocks, ores) = RocksAndOres(wc);
            bool rocksKnown = IsRock(rocks);
            string depth = Word(wc, GroundDepthKey);
            var (roads, roadDensity) = RoadsChosen(wc);
            bool regional = rocksKnown ? rocks != OresVanilla : cfg.RegionalGeology;
            // (decision 0116) ground columns from the tab's choice, or earth.json's ExperimentalGroundColumns for any world whose
            // rock is regional; Earth's ore maps stay off the tab (decision 0104): only ExperimentalOreMaps gives them.
            return new EarthTab
            {
                SummitMinElevation = SummitMinElevation(wc),
                // (EA-0135, the author, 10 December 2026) the ore maps only on regional rock or ground columns, never on vanilla rock
                RegionalOres = cfg.ExperimentalOreMaps && regional,
                // (decision 0114, the author: real bauxite the default) no ores key, the old "maps" or another value means the
                // default, as Soil does (0105); only "vanilla" keeps vanilla's bauxite
                RealBauxite = ores != OreDepositsVanilla,
                RealOres = ores == OreDepositsReal && regional && !cfg.ExperimentalOreMaps,
                RegionalGeology = regional,
                GroundColumns = rocksKnown ? rocks == OresGroundColumns || cfg.ExperimentalGroundColumns && regional : cfg.ExperimentalGroundColumns && regional,
                GroundDepth = Array.IndexOf(DepthCurve.Choices, depth) >= 0 ? depth : DepthCurve.Default,
                Topsoil = Soil(wc),
                RealDeserts = RealDeserts(wc),
                Plants1318 = Plants1318(wc, cfg.RegionalFauna),
                Animals1318 = Animals1318(wc, cfg.RegionalFauna),
                VanillaVesselSeeds = VanillaVesselSeeds(wc),
                PlantsOnTab = wc?.HasAttribute(NatureKey) == true || ByClimate(wc),
                VanillaBiomes = VanillaBiomes(wc),
                IncludeExtinctAnimals = wc?.GetBool("earthIncludeExtinctAnimals", cfg.IncludeExtinctAnimals) ?? cfg.IncludeExtinctAnimals,
                ChickensByRange = !(wc?.GetBool(ChickensEverywhereKey, true) ?? true),
                Weather = Choice(wc, "earthWeather", "earth", "vanilla", cfg.Weather),
                // (2.0.1, decision 0084) not on the world screen: the attributes' default is empty and no play style sets them,
                // so earth.json decides unless a world config sets a value
                RainFrequency = Frequency(wc, "earthRainFrequency", cfg.RainFrequency, EarthMapConfig.MaxRainFrequency),
                StormFrequency = Frequency(wc, "earthStormFrequency", cfg.StormFrequency, EarthMapConfig.MaxStormFrequency),
                NoRiverRapids = !Rapids(wc),
                RiverWidthFit = Get(wc, RiverWidthFitKey, ""),
                RiverWidth = Get(wc, RiverWidthKey, ""),
                Streams = Get(wc, StreamsFitKey, ""),
                SmallestStream = Get(wc, SmallestStreamKey, ""),
                Roads = roads,
                RoadDensity = roadDensity,
                BranchRaise = Get(wc, BranchRaiseKey, ""),
                RiverMeadows = Get(wc, RiverMeadowsKey, ""),
                GrazedMeadows = Get(wc, GrazedMeadowsKey, ""),
                ForestFires = Get(wc, ForestFiresKey, ""),
                RoadMeadows = Get(wc, RoadMeadowsKey, ""),
                MeadowFill = Get(wc, MeadowFillKey, ""),
                MeadowRange = Get(wc, MeadowRangeKey, ""),
                ForestPattern = Get(wc, ForestPatternKey, ""),
                SpringRules = SpringRules(wc),
                PondRules = PondRules(wc),
                Elevation = Elevation(wc, data),
                RockFloorDepth = RockFloorDepth(wc, mapHeight),
            };
        }

        /// <summary>(Decision 0128) "Rocks and ores", one choice of the rock and the ores in it: "vanilla" (the default, decision
        /// 0084), or "regional" or "groundcolumns", each also with "-real", the real distribution of ores.</summary>
        public const string RocksAndOresKey = "earthRocksAndOres";
        /// <summary>The rock before decision 0128 ("Rocks and ground"): OresVanilla, OresGroundColumns or OresRegional. Off the
        /// screen but still declared, as OreDepositsKey is: the game drops a key no mod declares from a server's config.</summary>
        public const string RocksKey = "earthRocks";
        /// <summary>The ores before decision 0128 ("Ores"): OreDepositsRealBauxite (the default, decision 0119: vanilla's deposits
        /// with bauxite at its real deposits, in a regional-rock or ground-column world), OreDepositsVanilla (vanilla's bauxite) or
        /// OreDepositsReal (EA-0246: real bauxite and the real distribution of ores); OreDepositsMaps, from before 2.2 (decision
        /// 0104), counts as the default.</summary>
        public const string OreDepositsKey = "earthOreDeposits", OreDepositsVanilla = "vanilla", OreDepositsRealBauxite = "realbauxite", OreDepositsMaps = "maps", OreDepositsReal = "real";
        /// <summary>The earliest key, "Rocks and ores" before it was split in two; its values are also the rock choices.</summary>
        public const string OresKey = "earthOres", OresRegional = "regional", OresGroundColumns = "groundcolumns", OresVanilla = "vanilla";

        /// <summary>
        /// The rock and the ores a world config chooses, in the old keys' words, in this order (decision 0128):
        /// <list type="number">
        /// <item>RocksAndOresKey, at a known value other than its default;</item>
        /// <item>else the old keys, as before: the rock of RocksKey, or of OresKey where that is missing or unknown, and the ores
        /// of OreDepositsKey;</item>
        /// <item>else, where no old key names a rock, RocksAndOresKey's default, vanilla rock. Without that key too the rock is empty:
        /// earth.json decides.</item>
        /// </list>
        /// The new key's default comes after the old keys because the game writes every declared option's default into a new world,
        /// beside the old keys of a server's config. It writes the old keys' defaults too, which mean the same as the new one.
        /// </summary>
        public static (string Rocks, string Ores) RocksAndOres(ITreeAttribute wc)
        {
            string both = Word(wc, RocksAndOresKey), rocks = Word(wc, RocksKey), earliest = Word(wc, OresKey);
            switch (both)
            {
                case "regional": return (OresRegional, OreDepositsRealBauxite);
                case "regional-real": return (OresRegional, OreDepositsReal);
                case "groundcolumns": return (OresGroundColumns, OreDepositsRealBauxite);
                case "groundcolumns-real": return (OresGroundColumns, OreDepositsReal);
            }
            if (!IsRock(rocks) && IsRock(earliest)) rocks = earliest;
            if (rocks == "" && both != "") rocks = OresVanilla;
            return (rocks, Word(wc, OreDepositsKey));
        }

        static bool IsRock(string value) => value is OresRegional or OresGroundColumns or OresVanilla;
        static string Word(ITreeAttribute wc, string key) => Get(wc, key, "").Trim().ToLowerInvariant();

        /// <summary>The world asks for the real distribution of ores, whatever its rock.</summary>
        public static bool RealOresChosen(ITreeAttribute wc) => RocksAndOres(wc).Ores == OreDepositsReal;
        /// <summary>Ground depth for ground columns: DepthCurve.Choices, "log4000" by default.</summary>
        public const string GroundDepthKey = "earthGroundDepth";
        /// <summary>The older world height, for servers (blocks; <see cref="HeightFitKey"/> is the screen's): 256 to 1024. 0 keeps the World
        /// generation tab's, whose slider stops at 512 outside creative building.</summary>
        public const string HeightKey = "earthWorldHeight";
        public const int MinHeight = 256, MaxHeight = 1024;
        /// <summary>The older height that follows the Earth size (0053): a value no world height can have, and its declared default.</summary>
        public const int AutoHeight = 64;

        /// <summary>Metres per block across of the world the Earth tab makes: from the Earth size (a scale), or the World
        /// generation tab's width when that is chosen (its ring taken as 0.8 times the width, as before 2.0.0-rc.5).</summary>
        public static double MetresPerBlock(ITreeAttribute wc)
        {
            string value = Get(wc, SizeKey, SpawnSearch.DefaultScale.ToString(CultureInfo.InvariantCulture)).Trim();
            int length;
            if (value.Equals(VanillaSize, StringComparison.OrdinalIgnoreCase))
                length = int.TryParse(Get(wc, "worldWidth", "1024000"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) && w >= 512
                    ? SpawnSearch.LengthForWidth(w) : SpawnSearch.LengthForWidth(1024000);
            else SpawnSearch.SizeFor(value, out _, out length, out _);
            return Geo.EquatorMetres / (2.0 * Math.Max(512, length));
        }

        /// <summary>The world configuration's distance from the equator to a pole in blocks (vanilla's GenMaps latitude and
        /// realistic climate, Astra Terra's longitude fallback, Rough Seas' metres per block).</summary>
        public const string PolarEquatorDistanceKey = "polarEquatorDistance";

        /// <summary>
        /// Decision 0072: an Earth world's equator-to-pole distance in blocks, the 90° of latitude its geometry lays between the
        /// equator and a pole (Cylinder World's pole distance, the same one the calendar's latitude uses). 10,000 km over the
        /// scale to within 0.3% (world lengths are whole 512-block map regions): 50,128 at 1:200, 100,048 at 1:100, 1,001,936 at 1:10 with Cylinder World's 48-block walls.
        /// </summary>
        public static int PolarEquatorDistance(double blocksPerDegreeZ) =>
            double.IsFinite(blocksPerDegreeZ) && blocksPerDegreeZ > 0 ? (int)Math.Round(90 * blocksPerDegreeZ) : 0;

        /// <summary>For a new Earth world (decision 0072): writes its <see cref="PolarEquatorDistance"/> into the world configuration, over a play style's or
        /// the World generation tab's value, at WorldReady (before vanilla reads it in GenMaps' InitWorldGenerator). Existing worlds never
        /// pass through this. Returns a line for the log, or null when the geometry gives no distance.</summary>
        public static string ApplyPolarEquatorDistance(ITreeAttribute wc, double blocksPerDegreeZ)
        {
            int distance = PolarEquatorDistance(blocksPerDegreeZ);
            if (wc == null || distance <= 0) return null;
            string was = Get(wc, PolarEquatorDistanceKey, "").Trim(), now = distance.ToString(CultureInfo.InvariantCulture);
            wc.SetString(PolarEquatorDistanceKey, now);
            return was == now
                ? string.Format(CultureInfo.InvariantCulture, "Earth: polarEquatorDistance {0} blocks (the equator to a pole in this world).", now)
                : string.Format(CultureInfo.InvariantCulture, "Earth: polarEquatorDistance {0} blocks, the equator to a pole in this world (was {1}).", now, was.Length > 0 ? was : "not set");
        }

        /// <summary>The world height that fits the size (0053): about as many metres per block up as across, where the height allows it. 1024 at
        /// 1:10 (and the 1:12 of 4,096,000), 512 at 1:25, 384 at 1:50 and smaller scales (Earth's heights are tuned for 384).</summary>
        public static int AutoHeightFor(double metresPerBlock) => metresPerBlock < TallestHeightMetres ? 1024 : metresPerBlock < FineScaleMetres ? 512 : 384;
        const double TallestHeightMetres = 17.5;

        /// <summary>Worlds under this many metres per block across (1:25 and finer) are the fine scales of decision 0061.</summary>
        public const double FineScaleMetres = 37.5;

        /// <summary>Whether a ring this long is a world at 1:25 or finer (under FineScaleMetres per block at the equator).</summary>
        public static bool FineScale(double ringLength) => ringLength > 0 && Geo.EquatorMetres / ringLength < FineScaleMetres;

        /// <summary>0061's quick step: earth.json's Streams "auto" (the default) draws every stream the river data has, down to StreamMinDischarge, at 1:25 and
        /// finer, where GLO-90 shows their valleys ("all"), and each river's upper main branch in coarser worlds ("ends"). Any other value is kept.</summary>
        public static string StreamsFor(string configured, double ringLength)
        {
            if (!string.Equals((configured ?? "").Trim(), "auto", StringComparison.OrdinalIgnoreCase)) return configured;
            return FineScale(ringLength) ? "all" : "ends";
        }

        /// <summary>Automatic mountain heights (0053, author 5 November: "linear only above 512 or more"): linear (real
        /// proportions, Everest at the second-highest block) in worlds 512 and more blocks high; balanced relief (log 1000 m)
        /// in lower ones, where linear would leave the lowlands flat. By the world's height, not its scale, so a height
        /// chosen by hand counts too.</summary>
        public static string AutoCurveFor(int mapHeight) => mapHeight >= 512 ? "linear" : VerticalTerrainOptions.DefaultCurve;

        /// <summary>The Earth tab's Mountain heights, with Automatic resolved for the world's height: <paramref name="mapHeight"/>
        /// when the caller knows it, otherwise the Earth tab's (0 when that keeps the World generation tab's, read as lower
        /// than 512). The tab offers no "auto" any more; a world config that holds it still resolves. <see cref="Fits"/>, the
        /// default, goes by the size (<see cref="CurveForSize"/>).</summary>
        public static string Curve(ITreeAttribute wc, int mapHeight = 0)
        {
            string value = Get(wc, "earthHeightCurve", VerticalTerrainOptions.DefaultCurve).Trim().ToLowerInvariant();
            if (value == Fits) return CurveForSize(MetresPerBlock(wc));
            if (value != "auto") return value;
            return AutoCurveFor(mapHeight > 0 ? mapHeight : Height(wc, out _));
        }

        /// <summary>
        /// The Land heights setting (0053; off the Earth tab since 5 November 2026, Automatic): "glo90" (full, downloaded),
        /// "glo90coarse" (included) or "builtin". Automatic is full GLO-90 at every Earth size, the author's "GLO-90 only": at
        /// 1:400 to 1:50 full GLO-90 was 2–20 times closer to the blocks' true heights than the included grid (scalecheck, eight
        /// test areas), and squares that can't be had keep the included heights. Without the height data packs the included
        /// heights fall back to the built-in ones.
        /// </summary>
        public static string Elevation(ITreeAttribute wc, EarthData data)
        {
            string value = Get(wc, ElevationKey, "auto").Trim().ToLowerInvariant();
            if (value == "auto") value = "glo90";
            if (value != "glo90" && value != "glo90coarse") return "builtin";
            if (value == "glo90coarse" && data != null && data.Coarse == null) return "builtin";
            return value;
        }

        /// <summary>The Earth tab's world height: the one chosen, else the older key's, else the one that fits the size; 0 to keep the
        /// World generation tab's. An older value that isn't a height in steps of 32 also keeps it, and comes back in <paramref name="bad"/>.</summary>
        public static int Height(ITreeAttribute wc, out string bad)
        {
            bad = null;
            if (ChosenHeight(wc) is > 0 and int chosen) return chosen;
            string value = Get(wc, HeightKey, Word(wc, HeightFitKey) == Fits ? AutoHeight.ToString(CultureInfo.InvariantCulture) : "0").Trim();
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int height) && height == AutoHeight)
                return AutoHeightFor(MetresPerBlock(wc));
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height)
                && (height == 0 || IsHeight(height))) return height;
            bad = value;
            return 0;
        }

        /// <summary>The Earth tab's rock floor: blocks below each chunk column's lowest surface where plain rock begins.
        /// "auto" is 160 in worlds taller than 512 and none otherwise.</summary>
        public const string RockFloorKey = "earthRockFloor";
        public const int AutoRockFloor = 160;

        public static int RockFloorDepth(ITreeAttribute wc, int mapHeight)
        {
            string value = Get(wc, RockFloorKey, "auto").Trim().ToLowerInvariant();
            if (value == "off") return 0;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int depth) && depth >= 32 && depth <= 512) return depth;
            return mapHeight > 512 ? AutoRockFloor : 0;
        }

        /// <summary>0051/0053: land heights from Copernicus GLO-90, full ("glo90") or included ("glo90coarse"), or the
        /// built-in grid ("builtin"); "auto" (the default) picks by the Earth size (Elevation).</summary>
        public const string ElevationKey = "earthElevation";

        /// <summary>0051: the Earth tab's GLO-90 land heights: "release" (the Earth tab's default) or "copernicus" (download all when
        /// the new world opens, from Earth's data release or from Copernicus's originals), or "needed" (squares as the world
        /// reaches them). A world without the key (made before the row existed) downloads as needed: opening an older world
        /// never starts the full download. The world creation screen runs no mod code, so the download can only start once
        /// the world does. "first" (EA-0133): as "release", but a new single-player world's first opening waits for it on
        /// the game's loading screen (Core.DownloadFirst).</summary>
        public const string Glo90DownloadKey = "earthGlo90Download";

        /// <summary>"release" or "copernicus" when the Earth tab asks to download all GLO-90 squares ("first" is the release's),
        /// else null.</summary>
        public static string Glo90Download(ITreeAttribute wc)
        {
            string value = Get(wc, Glo90DownloadKey, "needed").Trim().ToLowerInvariant();
            return value == "release" || value == "first" ? "release" : value == "copernicus" ? value : null;
        }

        /// <summary>(EA-0133) The Earth tab asks for every GLO-90 square before the world starts.</summary>
        public static bool Glo90DownloadFirst(ITreeAttribute wc) => Get(wc, Glo90DownloadKey, "needed").Trim().ToLowerInvariant() == "first";

        /// <summary>0054: wild chickens wherever the climate suits them (default) instead of their range, so the Americas and
        /// Australia have feathers for arrows until a feather bird covers them.</summary>
        public const string ChickensEverywhereKey = "earthChickensEverywhere";

        /// <summary>0046: rapids reaches where the current is strong ("steep", the default) or none ("off").</summary>
        public const string RiverRapidsKey = "earthRiverRapids";

        /// <summary>(EA-0159, decision 0095) The older river width, for servers (<see cref="RiverWidthFitKey"/> is the screen's): percent of
        /// the widths at 1:10, RiverWidthMinPercent to RiverWidthMaxPercent; 0, its declared default, is not chosen. Percent because
        /// the Mod DB's parser refuses the game's "multiplier" key a decimal slider needs (decision 0089).</summary>
        public const string RiverWidthKey = "earthRiverWidth";
        public const int RiverWidthMinPercent = 50, RiverWidthMaxPercent = 1000, RiverWidthStepPercent = 25;

        /// <summary>The river width (% of 1:10's) that fits 1:N (the author, 18 November 2026: "1:10 does not needs scaling. but others might"; measured
        /// offline, decision 0095): <see cref="RecommendedRiverWidths"/> (at 1:100 a river of 100 m³/s is 6 blocks, the Daugava at Riga 11);
        /// between them along the logarithm of the scale, coarser than 1:200 as √N, to the older slider's step and range.</summary>
        public static int RecommendedRiverWidthPercent(double scale)
        {
            var t = RecommendedRiverWidths;
            if (!(scale > t[0].Scale)) return t[0].Percent;
            for (int i = 1; i < t.Length; i++)
                if (scale <= t[i].Scale)
                    return SnapRiverWidth(t[i - 1].Percent + Math.Log(scale / t[i - 1].Scale) / Math.Log(t[i].Scale / t[i - 1].Scale) * (t[i].Percent - t[i - 1].Percent));
            return SnapRiverWidth(t[^1].Percent * Math.Sqrt(scale / t[^1].Scale));
        }
        /// <summary>(EA-0222, EA-0236, decision 0110) The older roads switch and density (%), for servers (<see cref="RoadsAllKey"/> is the screen's):
        /// how close together the places the roads join are kept, 1,000 blocks apart at 100 %, the most (the author, 25 November 2026:
        /// "Maybe max density should be 1000 blocks"), 2,000 at 50 %, 4,000 at 25 %.</summary>
        public const string RoadsKey = "earthRoads", RoadDensityKey = "earthRoadDensity";
        public const int RoadDensityMinPercent = 25, RoadDensityMaxPercent = 100, RoadDensityDefaultPercent = 100;

        /// <summary>The Road density factor a world keeps (EarthParams.RoadDensity): the percent over 100, within its range; the default
        /// where the world config has none or not a number.</summary>
        public static double RoadDensity(string tabValue)
            => (TryPercent(tabValue, out double v) && double.IsFinite(v) ? Math.Clamp(v, RoadDensityMinPercent, RoadDensityMaxPercent) : RoadDensityDefaultPercent) / 100;

        /// <summary>(EA-0231, forest rules 1) "Height to first branches" (%), a slider from 0 to 80 (default 40): the share of each
        /// forest tree's height clear of leaves (OpenLandRules.ClearHeight). Only in worlds with Earth's biomes (forest rules 1).
        /// Forest density has no setting: vanilla's (decision 0112).</summary>
        public const string BranchRaiseKey = "earthBranchHeight";

        /// <summary>The Height to first branches a world keeps (EarthParams.BranchRaise, %).</summary>
        public static int BranchRaise(string tabValue) => IntSetting(tabValue, 0, OpenLandRules.BranchRaiseMax, OpenLandRules.BranchRaiseDefault);

        /// <summary>(EA-0231, forest rules 1) Sliders from 0 to 300 % (default 100): "Meadows along rivers" (floodplains and valley
        /// floors), "Grazed meadows" (the width of the meadows grazers keep along rivers, lakes and brooks), "Forest fires"
        /// (lightning fires a year), "Meadows along roads" (the width of the grazed meadows along the old roads). Only in worlds
        /// with Earth's biomes.</summary>
        public const string RiverMeadowsKey = "earthRiverMeadows", GrazedMeadowsKey = "earthGrazedMeadows", ForestFiresKey = "earthForestFires",
            RoadMeadowsKey = "earthRoadMeadows";

        /// <summary>(EA-0231, forest rules 1) "Meadow fill height": how high above the water the land drains to grazers keep the
        /// low ground open (0-20 m, default 10). "Meadow range": the blocks along the drainage where that height is gone
        /// (tapered), one of worldconfig.json's earthMeadowRange choices or "unlimited" (default 80). Blocks, not metres: the same look at every
        /// scale (the author, 28 November 2026: "km does not work my mind as different scales would mean different blocks.
        /// unlimited range my mind also needed").</summary>
        public const string MeadowFillKey = "earthMeadowFill", MeadowRangeKey = "earthMeadowRange";

        /// <summary>(EA-0231, forest rules 1) "Forest pattern": "nature" (the default: forest from nature alone) or "vanilla"
        /// (vanilla's forest noise with Earth's fixes; OpenLandRules.VanillaPattern).</summary>
        public const string ForestPatternKey = "earthForestPattern";

        /// <summary>The forest pattern a world keeps (EarthParams.ForestPattern): OpenLandRules.PatternVanilla for "vanilla",
        /// else PatternNature.</summary>
        public static int ForestPattern(string tabValue)
            => string.Equals((tabValue ?? "").Trim(), "vanilla", StringComparison.OrdinalIgnoreCase) ? OpenLandRules.PatternVanilla : OpenLandRules.PatternNature;

        /// <summary>The fill height a world keeps (EarthParams.MeadowFill: OpenLandRules.FillSetting reads it back).</summary>
        public static int MeadowFill(string tabValue)
        {
            int m = IntSetting(tabValue, 0, OpenLandRules.FillMax, OpenLandRules.FillDefault);
            return m <= 0 ? -1 : m;
        }

        /// <summary>The meadow range a world keeps (EarthParams.MeadowRange: OpenLandRules.RangeSetting reads it back):
        /// "unlimited" (or "off") is OpenLandRules.RangeUnlimited; a number is blocks, at least 8.</summary>
        public static int MeadowRange(string tabValue)
        {
            string v = (tabValue ?? "").Trim().ToLowerInvariant();
            if (v == "unlimited" || v == "off" || v == "none") return OpenLandRules.RangeUnlimited;
            return Math.Max(8, IntSetting(tabValue, 8, 4096, OpenLandRules.RangeDefault));
        }

        /// <summary>One of those settings as a world saves it (EarthParams.RiverMeadows and the rest; OpenLandRules.StoredSetting).</summary>
        public static int NatureSetting(string tabValue)
            => OpenLandRules.StoredSetting(IntSetting(tabValue, 0, OpenLandRules.NatureMax, OpenLandRules.NatureDefault));

        /// <summary>A tab's number, a trailing % allowed.</summary>
        internal static bool TryPercent(string tabValue, out double v)
            => double.TryParse((tabValue ?? "").Trim().TrimEnd('%').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        static int IntSetting(string tabValue, int min, int max, int fallback)
            => TryPercent(tabValue, out double v) && double.IsFinite(v) ? (int)Math.Clamp(Math.Round(v), min, max) : fallback;

        /// <summary>(EA-0179, EA-0200, decision 0098) The older smallest stream drawn, for servers (m³/s, 1 to 100; 0, its declared default, is not
        /// chosen; <see cref="StreamsFitKey"/> is the screen's). At 1:50 and coarser drawn as a one-block stream up to the rivers' 100, never under
        /// CoarseStreamMin; at 1:25 and finer the streams layer's smallest, so that 20 and more leave out the whole layer.</summary>
        public const string SmallestStreamKey = "earthSmallestStream";
        public const int SmallestStreamMin = 1, SmallestStreamMax = 100, SmallestStreamStep = 1;
        /// <summary>The river data's smallest river (m³/s): at 1:50 and coarser no stream is drawn below it, and at 1:25 and finer
        /// the courses' streams start there (EarthMapConfig.StreamMinDischarge), the streams layer below.</summary>
        public const int CoarseStreamMin = 20;
        /// <summary>The recommended values at 1:50 and coarser are rounded to this many m³/s.</summary>
        const int RecommendedStreamStep = 5;

        /// <summary>The smallest stream (m³/s) that fits 1:N. At 1:25 and finer 1: every stream of the streams layer (EA-0200). Coarser, the discharge whose real
        /// width (RiverNetwork.RealWidthMetres, 8·√Q m) is a block, (N ÷ 8)², to 5 m³/s, from the river data's 20 up to the rivers' 100: 40 at
        /// 1:50, 100 (rivers only) at 1:100 and 1:200. The author, 18 November 2026: "What is decent river at 1:10 becomes maybe 1 block
        /// stream at 1:50 and 1:100 disappears".</summary>
        public static int RecommendedSmallestStream(double scale) =>
            scale < FineScaleMetres ? SmallestStreamMin
            : Math.Clamp((int)(Math.Round(scale / 8 * (scale / 8) / RecommendedStreamStep) * RecommendedStreamStep), CoarseStreamMin, SmallestStreamMax);

        /// <summary>The smallest stream (m³/s) a new world at 1:50 or coarser saves (EarthParams.StreamMinDischarge): the value within its range and
        /// never above the rivers' riverMinDischarge, or the one that fits the scale where it is no number.</summary>
        public static double SmallestStream(string tabValue, double ringLength, double riverMinDischarge)
        {
            // (EA-0200) values under the river data's 20 act as 20: the coarse rules draw no stream smaller
            double q = double.TryParse((tabValue ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
                ? Math.Clamp(v, CoarseStreamMin, SmallestStreamMax) : RecommendedSmallestStream(RiverNetwork.ScaleOf(ringLength));
            return riverMinDischarge > 0 ? Math.Min(q, riverMinDischarge) : q;
        }

        /// <summary>(EA-0200, decision 0098) The streams layer's smallest stream (m³/s) a new world at 1:25 or finer saves
        /// (EarthParams.StreamLayerMinDischarge): the value, at most the courses' 20 (the layer's streams are all under it, so 20 leaves out the
        /// whole layer). 0, every stream of the layer, for 1 (the layer's own smallest), less, or no number.</summary>
        public static double SmallestLayerStream(string tabValue)
        {
            if (!double.TryParse((tabValue ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) return 0;
            return v <= SmallestStreamMin ? 0 : Math.Min(v, CoarseStreamMin);
        }

        static readonly (double Scale, int Percent)[] RecommendedRiverWidths = { (10, 100), (25, 200), (50, 300), (100, 500), (200, 700) };
        static int SnapRiverWidth(double percent) =>
            Math.Clamp((int)(Math.Round(percent / RiverWidthStepPercent) * RiverWidthStepPercent), RiverWidthMinPercent, RiverWidthMaxPercent);

        /// <summary>The river width multiplier (EarthParams.RiverWidthMultiplier) of the older width: its percent over 100, within its range, or the one that
        /// fits the scale where it is no number. 0 where the multiplier gives exactly 1:10's floor in blocks (×1 at 1:10, ×2.5 at 1:25,
        /// ×5 at 1:50): those worlds draw 2.1's widths by its own code paths, and their params are as before.</summary>
        public static double RiverWidthMultiplier(string tabValue, double ringLength)
        {
            double pct = TryPercent(tabValue, out double v) && double.IsFinite(v)
                ? Math.Clamp(v, RiverWidthMinPercent, RiverWidthMaxPercent) : RecommendedRiverWidthPercent(RiverNetwork.ScaleOf(ringLength));
            return SavedMultiplier(pct / 100, ringLength);
        }

        static double SavedMultiplier(double multiplier, double ringLength)
            => Math.Abs(RiverNetwork.FloorFactorFor(multiplier, ringLength) - 1) < 1e-9 ? 0 : multiplier;

        /// <summary>Vanilla's springs and mountain-side streams (GenRivulets): "caves" (default: springs in cave walls only),
        /// "streams" (as caves, plus springs at the real streams' heads and where the water table meets a slope) or "vanilla"
        /// (EarthParams.SpringRules).</summary>
        public const string MountainSpringsKey = "earthMountainSprings";

        /// <summary>The springs rules a world's choice gives: 0 vanilla, SpringRulesCaves, SpringRulesStreams. A world config
        /// without the key (hand-typed) or with another value gets the tab's default, cave springs only.</summary>
        public static int SpringRules(ITreeAttribute wc)
        {
            string value = Get(wc, MountainSpringsKey, "caves").Trim().ToLowerInvariant();
            return value == "vanilla" ? 0 : value == "streams" ? EarthParams.SpringRulesStreams : EarthParams.SpringRulesCaves;
        }

        /// <summary>(EA-0199, decision 0105) "Soil": "climate" (vanilla's rain and warmth formula with soil rule 0048's floor,
        /// as before), "vanilla" (Earth soil from the real soil map in vanilla's four tiers, barren only on inhospitable land) or
        /// "realistic" (Earth soil in five tiers, barren on the poorest soils and black earth, vanilla's soil-high, on the
        /// Chernozems), the tab's default from 2.2.0-rc.13 (the author, 21 November 2026: "Earth soil, realistic tiers - should
        /// be default"). EarthParams.Topsoil.</summary>
        public const string SoilKey = "earthSoil", SoilClimate = "climate", SoilVanillaTiers = "vanilla", SoilRealisticTiers = "realistic";

        /// <summary>(EA-0427, EA-0251) <c>earthDeserts</c> = <c>real</c>: EarthParams.DesertRules. Not on the tab, off without it.</summary>
        public static bool RealDeserts(ITreeAttribute wc) => Get(wc, "earthDeserts", "").Trim().ToLowerInvariant() == "real";

        /// <summary>The topsoil a world's choice gives (Core.Topsoil.ClimateOnly, VanillaTiers or RealisticTiers): a missing key or another value
        /// gets what the menu gives, realistic tiers.</summary>
        public static int Soil(ITreeAttribute wc)
        {
            string value = Get(wc, SoilKey, SoilRealisticTiers).Trim().ToLowerInvariant();
            return value == SoilVanillaTiers ? Core.Topsoil.VanillaTiers : value == SoilClimate ? Core.Topsoil.ClimateOnly : Core.Topsoil.RealisticTiers;
        }

        /// <summary>Vanilla's surface ponds: "off" (default: none), "wetlands" (only in the mapped wetlands, by their share) or
        /// "vanilla" (EarthParams.PondRules). Ponds in caves stay as vanilla's in every case.</summary>
        public const string SurfacePondsKey = "earthSurfacePonds";

        /// <summary>The pond rules a world's choice gives: 0 vanilla, PondRulesWetlands, PondRulesNone. A world config without
        /// the key (hand-typed) or with another value gets the tab's default, no surface ponds.</summary>
        public static int PondRules(ITreeAttribute wc)
        {
            string value = Get(wc, SurfacePondsKey, "off").Trim().ToLowerInvariant();
            return value == "vanilla" ? 0 : value == "wetlands" ? EarthParams.PondRulesWetlands : EarthParams.PondRulesNone;
        }

        public static VerticalTerrainOptions Terrain(ITreeAttribute wc, int mapHeight = 0) => new VerticalTerrainOptions
        {
            Budget = VerticalTerrainOptions.Choice(Get(wc, "earthVerticalBudget", VerticalTerrainOptions.DefaultBudget), VerticalTerrainOptions.DefaultBudget, VerticalTerrainOptions.Budgets),
            Curve = VerticalTerrainOptions.Choice(Curve(wc, mapHeight), VerticalTerrainOptions.DefaultCurve, VerticalTerrainOptions.Curves),
            Detail = VerticalTerrainOptions.Choice(Get(wc, "earthTerrainDetail", "normal"), "normal", "normal", "half", "off"),
            LocalEcology = Get(wc, "earthAlpineEcology", "local") != "legacy",
            PhysicalRock = Get(wc, "earthRockExposure", "legacy") == "physical",
        };

        // ================================================================== choices that stand for several older settings, or follow the size
        // (SU-0025, decision 0161) Each is read the one way, as Rocks and ores was (decision 0128): the new key, at another value than its default;
        // else the older keys; else the default. The older keys have no row any more, but are declared, so a server's configuration
        // still reaches a new world. The game writes every declared default into a new world, so an older key's default says
        // "not chosen": 64 (AutoHeight) for the height, 0 for the river width and the smallest stream.

        // ------------------------------------------------------------------ what fits the size
        /// <summary>The value of World height, Mountains and Small streams that follows the Earth size.</summary>
        public const string Fits = "fit";

        /// <summary>"World height": <see cref="Fits"/> (<see cref="AutoHeightFor"/>) or a height in blocks.</summary>
        public const string HeightFitKey = "earthWorldHeightFit";

        /// <summary>The height "World height" names, or 0 where it follows the size or says nothing.</summary>
        static int ChosenHeight(ITreeAttribute wc)
            => int.TryParse(Word(wc, HeightFitKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out int height) && IsHeight(height) ? height : 0;

        static bool IsHeight(int height) => height >= MinHeight && height <= MaxHeight && height % 32 == 0;

        /// <summary>"Mountains" at <see cref="Fits"/>: real proportions at 1:25 and larger, else hills raised and peaks lowered, by the
        /// size alone. Not by the height, as the older "auto" goes (<see cref="AutoCurveFor"/>): a server that names a height for a
        /// 1:100 world keeps the mountains it had.</summary>
        public static string CurveForSize(double metresPerBlock) => metresPerBlock < FineScaleMetres ? "linear" : VerticalTerrainOptions.DefaultCurve;

        /// <summary>"River width": a percentage of the width that fits the size (<see cref="RecommendedRiverWidthPercent"/>), 100 the default.</summary>
        public const string RiverWidthFitKey = "earthRiverWidthFit";
        public const int RiverWidthFitMin = 50, RiverWidthFitMax = 300, RiverWidthFitStep = 25;

        /// <summary>The river width multiplier a new world saves: "River width" where it is not 100 %, else the older width (% of
        /// 1:10's) where one is given, else the one that fits. At 300 % and 1:200 it is 21, about 1:10's own width in blocks.</summary>
        public static double RiverWidthMultiplier(string fit, string older, double ringLength)
        {
            double share = TryPercent(fit, out double v) && double.IsFinite(v) ? Math.Clamp(v, RiverWidthFitMin, RiverWidthFitMax) : 100;
            if (share == 100) return RiverWidthMultiplier(Given(older), ringLength);
            return SavedMultiplier(RecommendedRiverWidthPercent(RiverNetwork.ScaleOf(ringLength)) * share / 1e4, ringLength);
        }

        /// <summary>"Small streams": <see cref="Fits"/>, "more", "fewer" or "none".</summary>
        public const string StreamsFitKey = "earthStreamsFit";
        /// <summary>"Fewer" at 1:25 and finer (m³/s), where all streams fit: about halfway from every brook (1) to none of the
        /// streams layer (20), as streams go by the logarithm of their water.</summary>
        const int FewerFineStreams = 5;

        /// <summary>
        /// The smallest stream (m³/s) that "Small streams" stands for, as the older "Smallest stream" would say it, or "" for the
        /// one that fits: with "more" streams from half the water that fits, with "fewer" from twice as much, with "none" only from
        /// the rivers' 100. At 1:25 and finer every brook fits, so "more" is the same there; from 1:100 on only rivers fit, so "fewer" is.
        /// </summary>
        public static string SmallestStreamChosen(string streams, string older, double ringLength)
        {
            double scale = RiverNetwork.ScaleOf(ringLength);
            int fits = RecommendedSmallestStream(scale);
            bool fine = scale < FineScaleMetres;
            int? least = (streams ?? "").Trim().ToLowerInvariant() switch
            {
                "more" => fine ? fits : Math.Max(CoarseStreamMin, fits / 2),
                "fewer" => fine ? FewerFineStreams : Math.Min(SmallestStreamMax, fits * 2),
                "none" => SmallestStreamMax,
                _ => null,
            };
            return least?.ToString(CultureInfo.InvariantCulture) ?? Given(older);
        }

        /// <summary>An older number setting, or "" where it is 0 or less: not chosen.</summary>
        static string Given(string older) => TryPercent(older, out double v) && v <= 0 ? "" : older;

        // ------------------------------------------------------------------ nature
        /// <summary>"Plants and animals": "earth" (the default), each where it really lives, or <see cref="NatureClimate"/>,
        /// anywhere the climate suits: no zones, forests or marshes of Earth, no ranges of plants, trees or animals, the game's seeds in loot vessels.</summary>
        public const string NatureAllKey = "earthNatureAll", NatureClimate = "climate";
        /// <summary>The value of "Plants and trees", "Animals" and "Forests and open land" that follows "Plants and animals".</summary>
        public const string AsNature = "as";

        static bool ByClimate(ITreeAttribute wc) => Word(wc, NatureAllKey) == NatureClimate;

        // ------------------------------------------------------------------ roads and rapids
        /// <summary>"Roads of 1318": "all" (the default), "half", "few" (main routes) or "none".</summary>
        public const string RoadsAllKey = "earthRoadsAll";

        /// <summary>Whether a new world has roads, and the older Road density (%) its choice stands for.</summary>
        static (bool On, string Density) RoadsChosen(ITreeAttribute wc) => Word(wc, RoadsAllKey) switch
        {
            "half" => (true, "50"),
            "few" => (true, "25"),
            "none" => (false, ""),
            _ => (wc?.GetBool(RoadsKey, true) ?? true, Get(wc, RoadDensityKey, "")),
        };

        /// <summary>"Rapids where rivers fall steeply": on unless switched off, here or by the older <see cref="RiverRapidsKey"/>.</summary>
        public const string RapidsKey = "earthRapids";
        static bool Rapids(ITreeAttribute wc) => (wc?.GetBool(RapidsKey, true) ?? true) && Choice(wc, RiverRapidsKey, "steep", "off", true);

        public const string SizeKey = "earthWorldSize", SpawnKey = "earthSpawn", SpawnCoordinatesKey = "earthSpawnCoordinates";
        /// <summary>(2.0.1, the author: "panama and Suez can be one setting") on: both canals. Off: <see cref="SuezKey"/> and
        /// <see cref="PanamaKey"/> each, the two switches before 2.0.1, still declared but off the screen, so a dedicated
        /// server's world configuration that names them reaches a new world and a world made before keeps its own (Fable's
        /// re-review of ee0110f, F1: the game copies only declared options into a new world, and its Modify world screen
        /// writes a missing option's default into an older world).</summary>
        public const string CanalsKey = "earthCanals";
        public const string SuezKey = "earthSuezCanal", PanamaKey = "earthPanamaCanal";

        /// <summary>The size option's value that keeps vanilla's world width and length.</summary>
        public const string VanillaSize = "vanilla";
        public const string RandomSpawn = "random", CustomSpawn = "custom";

        /// <summary>The spawn presets, in the order of the dropdown (worldconfig.json).</summary>
        public static readonly (string code, double lat, double lon, string name)[] Capitals =
        {
            ("london", 51.507, -0.128, "London"), ("paris", 48.857, 2.352, "Paris"), ("madrid", 40.417, -3.704, "Madrid"),
            ("rome", 41.902, 12.496, "Rome"), ("berlin", 52.520, 13.405, "Berlin"), ("vienna", 48.208, 16.373, "Vienna"),
            ("warsaw", 52.230, 21.012, "Warsaw"), ("athens", 37.984, 23.728, "Athens"), ("stockholm", 59.329, 18.069, "Stockholm"),
            ("riga", 56.949, 24.105, "Riga"), ("kyiv", 50.450, 30.523, "Kyiv"), ("moscow", 55.756, 37.617, "Moscow"),
            ("rabat", 34.020, -6.841, "Rabat"), ("cairo", 30.044, 31.236, "Cairo"), ("abuja", 9.076, 7.399, "Abuja"),
            ("niamey", 13.512, 2.112, "Niamey"), ("addisababa", 9.030, 38.740, "Addis Ababa"), ("nairobi", -1.286, 36.817, "Nairobi"),
            ("pretoria", -25.747, 28.229, "Pretoria"), ("baghdad", 33.315, 44.366, "Baghdad"), ("tehran", 35.689, 51.389, "Tehran"),
            ("newdelhi", 28.614, 77.209, "New Delhi"), ("bangkok", 13.756, 100.502, "Bangkok"), ("beijing", 39.904, 116.407, "Beijing"),
            ("seoul", 37.567, 126.978, "Seoul"), ("tokyo", 35.676, 139.650, "Tokyo"), ("jakarta", -6.208, 106.846, "Jakarta"),
            ("canberra", -35.281, 149.130, "Canberra"), ("wellington", -41.286, 174.776, "Wellington"), ("ottawa", 45.421, -75.697, "Ottawa"),
            ("washington", 38.907, -77.037, "Washington"), ("mexicocity", 19.433, -99.133, "Mexico City"), ("lima", -12.046, -77.043, "Lima"),
            ("brasilia", -15.794, -47.882, "Brasília"), ("buenosaires", -34.604, -58.382, "Buenos Aires"), ("santiago", -33.449, -70.669, "Santiago"),
        };

        internal static string Get(ITreeAttribute wc, string key, string fallback) => wc?.GetAsString(key, fallback) ?? fallback;

        /// <summary>The canals switched on in this world, as stored in its EarthParams.Canals: both where <see cref="CanalsKey"/>
        /// is on, else each from the two keys before 2.0.1 (off in a new world unless a server's configuration sets them; an
        /// existing world keeps its own, so UpgradeExistingWorldCanals reads them as before).</summary>
        public static string CanalCodes(ITreeAttribute wc)
        {
            if (wc?.GetBool(CanalsKey, false) == true) return "suez,panama";
            bool suez = wc?.GetBool(SuezKey, false) == true, panama = wc?.GetBool(PanamaKey, false) == true;
            return suez && panama ? "suez,panama" : suez ? "suez" : panama ? "panama" : "";
        }

        public static string Spawn(ITreeAttribute wc) => Get(wc, SpawnKey, RandomSpawn).Trim().ToLowerInvariant();

        public static string SpawnCoordinates(ITreeAttribute wc) => Get(wc, SpawnCoordinatesKey, "");

        /// <summary>The parameters saved in this world (<see cref="EarthParams.SaveKey"/>), or null when it has none (a new world,
        /// or one without Earth).</summary>
        public static EarthParams Saved(ISaveGame save)
        {
            byte[] stored = save.GetData(EarthParams.SaveKey);
            return stored != null ? SerializerUtil.Deserialize<EarthParams>(stored) : null;
        }

        /// <summary>(EA-0273) <see cref="Saved"/> for the decisions made before Earth's start-up has read the world: never throws.
        /// <paramref name="unreadable"/>: the world has saved parameters, but they can't be read (a damaged save).</summary>
        public static EarthParams TrySaved(ISaveGame save, out bool unreadable) => TryRead(save.GetData(EarthParams.SaveKey), out unreadable);

        internal static EarthParams TryRead(byte[] stored, out bool unreadable)
        {
            EarthParams p = null;
            if (stored != null)
            {
                try { p = SerializerUtil.Deserialize<EarthParams>(stored); }
                catch (Exception) { }
            }
            unreadable = stored != null && p == null;
            return p;
        }
    }
}
