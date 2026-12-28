using System.Security.Cryptography;
using System.Text.Json;
using EarthMap;
using EarthMap.Core;
using ProtoBuf;
using Vintagestory.API.Datastructures;

/// <summary>
/// (EA-0089, CR-A5) A new world's params as WorldParamsBuilder makes them, for every play style of worldconfig.json and the
/// variations of the Earth tab, earth.json, Cylinder World and Hydrology around each, against the hashes pinned in
/// new-world-params.txt beside this file. A difference is a change to what new worlds get: find it, or, for a change meant
/// to be one, write the file again (EARTH_PARAMS_GOLDEN=write) and say so in the commit. The params read the data a server
/// has (EARTH_STORE, else the player's or the AgentBridge bench's ModData\earth), and the file names the data it was written
/// with: with other data, or none, the comparison is skipped, said.
/// </summary>
static class ParamsBuilderChecks
{
    /// <summary>Rule families whose saved number is a choice or a compatibility rather than "the newest" (each checked per
    /// choice elsewhere):
    /// <list type="bullet">
    /// <item>Earth-tab choices: "Mountain springs" (SpringRules 1 caves, 2 streams), "Ponds" (PondRules), the soil (SoilRules 3
    /// with "climate only" and in ground-column worlds, which lay their own soil, decision 0105; Topsoil its tier set);</item>
    /// <item>data that needs GLO-90's full-resolution grid: with the coarse or built-in elevation the works of 1318 stay at
    /// rules 4 (Works1318 5 and 6 are drawn on GLO-90's point grid, decision 0107);</item>
    /// <item>layouts without the Earth seam (GutterSeabed 2), and an older Hydrology that answers only its query 2
    /// (RiverPoolLayout 10).</item>
    /// </list>
    /// With the play styles' own settings ("as the style has it") only the Earth-tab choices may differ.</summary>
    static readonly HashSet<string> ChoiceFamilies = new() { "SpringRules", "PondRules", "SoilRules", "Topsoil", "Works1318", "GutterSeabed", "RiverPoolLayout" };
    static readonly HashSet<string> TabChoices = new() { "SpringRules", "PondRules", "SoilRules", "Topsoil" };

    sealed class Case
    {
        public string Name;
        public Action<TreeAttribute> Tab = _ => { };
        public Action<EarthMapConfig> Config = _ => { };
        public int Hydrology = 3;
        public bool KeepsSeam = true;
    }

    static TreeAttribute StyleConfig(JsonElement style)
    {
        var wc = new TreeAttribute();
        foreach (var kv in style.GetProperty("worldConfig").EnumerateObject())
        {
            switch (kv.Value.ValueKind)
            {
                case JsonValueKind.True: case JsonValueKind.False: wc.SetBool(kv.Name, kv.Value.GetBoolean()); break;
                case JsonValueKind.Number: wc.SetInt(kv.Name, kv.Value.GetInt32()); break;
                default: wc.SetString(kv.Name, kv.Value.GetString()); break;
            }
        }
        return wc;
    }

    /// <summary>The new world a play style makes on this machine's test inputs: the ring as SavedWorldDigestTests' new world
    /// has it, from the style's Earth size; its height; the sea level its terrain options give.</summary>
    static NewWorld World(ITreeAttribute wc, Case c)
    {
        string size = wc.GetAsString("earthWorldSize", "100");
        SpawnSearch.SizeFor(size, out int W, out int L, out _);
        int H = WorldOptions.Height(wc, out _);
        if (H <= 0) H = 384;
        int sea = WorldOptions.Terrain(wc, H).SeaLevel(H, 165);
        return new NewWorld
        {
            MapSizeX = W, MapSizeY = H, SeaLevel = sea, Seed = 386217, WorldConfig = wc, HydrologyQuery = c.Hydrology,
            CwJumpInset = (W - 2 * L) / 2, CwCircumference = 2 * L, CwSeamHalfWidth = (W - 2 * L) / 2 + 608,
            CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwSeabedY = 40, CylinderKeepsEarthSeam = () => c.KeepsSeam,
        };
    }

    /// <summary>A new world's params from the Earth tab <paramref name="wc"/> (null: none) and <paramref name="cfg"/>, on a
    /// 1:100 ring (or <paramref name="scale"/>'s) <paramref name="height"/> blocks high, without data unless given: how the
    /// other checks make one (they called EarthWorldOptions.Freeze on bare params before EA-0089 C).</summary>
    public static EarthParams NewParams(ITreeAttribute wc, EarthMapConfig cfg, EarthData data = null, int height = 384, string scale = "100", string roadFile = null, Vintagestory.API.Common.ILogger log = null, string realOreSettings = null, int seed = 386217)
    {
        SpawnSearch.SizeFor(scale, out int W, out int L, out _);
        var w = new NewWorld
        {
            MapSizeX = W, MapSizeY = height, SeaLevel = height * 110 / 384, Seed = seed, WorldConfig = wc, HydrologyQuery = 3,
            CwJumpInset = (W - 2 * L) / 2, CwCircumference = 2 * L, CwSeamHalfWidth = (W - 2 * L) / 2 + 608,
            CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwSeabedY = 40, CylinderKeepsEarthSeam = () => true,
            // (decision 0110) the store as the test says: the road file there, or none
            RoadFile = () => (roadFile, roadFile == null ? "not in the test's store" : null),
            RealOreSettings = () => (realOreSettings, realOreSettings == null ? "not in the test's store" : null),
        };
        return WorldParamsBuilder.Build(w, cfg, data, log ?? TestLog.Create().Logger, out _, out _);
    }

    /// <summary>The world the game makes of a whole configuration, its size and height too, with the store's data where there is any
    /// (<see cref="Run"/> loaded it) and the newest road file.</summary>
    public static EarthParams FromMenu(ITreeAttribute wc)
    {
        var w = World(wc, new Case());
        w.RoadFile = () => (RoadData.Newest.Name, null);
        return WorldParamsBuilder.Build(w, new EarthMapConfig(), stored, TestLog.Create().Logger, out _, out _);
    }
    static EarthData stored;

    static IEnumerable<Case> Cases()
    {
        Case T(string name, Action<TreeAttribute> tab) => new Case { Name = "tab " + name, Tab = tab };
        Case C(string name, Action<EarthMapConfig> config) => new Case { Name = "earth.json " + name, Config = config };
        yield return new Case { Name = "as the style has it" };
        foreach (var (rocks, ores) in new[] { ("groundcolumns", "maps"), ("regional", "vanilla"), ("regional", "maps"), ("vanilla", "vanilla"), ("vanilla", "maps"),
                     ("regional", "realbauxite"), ("vanilla", "realbauxite") })
            yield return T("rocks " + rocks + ", ores " + ores, t => { t.SetString("earthRocks", rocks); t.SetString("earthOreDeposits", ores); });
        foreach (string legacy in new[] { "regional", "groundcolumns", "vanilla" })
            yield return T("only the old rocks-and-ores key " + legacy, t => { t.RemoveAttribute("earthRocks"); t.RemoveAttribute("earthOreDeposits"); t.SetString("earthOres", legacy); });
        yield return T("no rocks or ores key", t => t.RemoveAttribute("earthRocksAndOres"));
        yield return T("nature vanilla", t => t.SetString("earthNature", "vanilla"));
        yield return T("no nature key, old animals vanilla", t => { t.RemoveAttribute("earthNature"); t.SetString("earthAnimals", "vanilla"); });
        yield return T("no nature key", t => t.RemoveAttribute("earthNature"));
        yield return T("biomes vanilla", t => t.SetString("earthBiomes", "vanilla"));
        yield return T("nature and biomes vanilla", t => { t.SetString("earthNature", "vanilla"); t.SetString("earthBiomes", "vanilla"); });
        yield return T("weather vanilla", t => t.SetString("earthWeather", "vanilla"));
        yield return T("rain 0.5, storms 5", t => { t.SetString("earthRainFrequency", "0.5"); t.SetString("earthStormFrequency", "5"); });
        yield return T("rain not a number", t => t.SetString("earthRainFrequency", "lots"));
        foreach (string elevation in new[] { "glo90", "glo90coarse", "builtin" })
            yield return T("elevation " + elevation, t => t.SetString("earthElevation", elevation));
        yield return T("springs streams, ponds wetlands", t => { t.SetString("earthMountainSprings", "streams"); t.SetString("earthSurfacePonds", "wetlands"); });
        yield return T("springs and ponds vanilla, rapids off", t => { t.SetString("earthMountainSprings", "vanilla"); t.SetString("earthSurfacePonds", "vanilla"); t.SetString("earthRiverRapids", "off"); });
        // EA-0199 (decision 0105): Soil, Earth soil's two tier sets (climate only is every style's own value)
        yield return T("soil vanilla tiers", t => t.SetString("earthSoil", "vanilla"));
        yield return T("soil realistic tiers", t => t.SetString("earthSoil", "realistic"));
        yield return T("soil climate only", t => t.SetString("earthSoil", "climate"));
        // EA-0159 (decision 0095): River width in % of 1:10's (each style sets its recommended value)
        foreach (int width in new[] { 50, 200, 1000 })
            yield return T("river width " + width + " %", t => t.SetInt("earthRiverWidth", width));
        // EA-0179 (decision 0098): Smallest stream (each style sets its recommended value; no effect at 1:25 and finer)
        foreach (int q in new[] { 20, 60 })
            yield return T("smallest stream " + q, t => t.SetInt("earthSmallestStream", q));
        yield return T("extinct animals, chickens by range", t => { t.SetBool("earthIncludeExtinctAnimals", true); t.SetBool("earthChickensEverywhere", false); });
        yield return T("curve log250", t => t.SetString("earthHeightCurve", "log250"));
        yield return T("curve linear", t => t.SetString("earthHeightCurve", "linear"));
        foreach (string budget in new[] { "128", "160" })
            yield return T("vertical budget " + budget, t => t.SetString("earthVerticalBudget", budget));
        yield return T("height 512", t => t.SetInt("earthWorldHeight", 512));
        yield return T("summits off", t => t.SetString("earthSummitCorrection", "off"));
        yield return T("summits from 1000 m", t => t.SetString("earthSummitCorrection", "1000"));
        yield return T("rock floor off", t => t.SetString("earthRockFloor", "off"));
        yield return T("rock floor 128", t => t.SetString("earthRockFloor", "128"));
        yield return T("ground depth terrain", t => t.SetString("earthGroundDepth", "terrain"));
        yield return T("ground depth linear2000", t => t.SetString("earthGroundDepth", "linear2000"));
        // 2.0.1: one canals option ("both canals" keeps its pinned params). With it off (as every new world has it), the two
        // keys before 2.0.1, now off the screen, each on its own: what a server's world configuration that names them gives
        yield return T("both canals", t => t.SetBool("earthCanals", true));
        yield return T("both canals by the keys before 2.0.1", t => { t.SetBool("earthSuezCanal", true); t.SetBool("earthPanamaCanal", true); });
        yield return T("Suez only by the key before 2.0.1", t => t.SetBool("earthSuezCanal", true));
        yield return T("Panama only by the key before 2.0.1", t => t.SetBool("earthPanamaCanal", true));
        yield return C("rivers off", c => c.Rivers = false);
        yield return C("islands off", c => c.Islands = false);
        yield return C("coasts off", c => c.Coasts = false);
        yield return C("seam gutter", c => c.SeamGutter = true);
        yield return C("regional trees off", c => c.RegionalTrees = false);
        yield return C("regional geology off", c => c.RegionalGeology = false);
        yield return C("ground columns off", c => c.GroundColumnsPrototype = false);
        yield return C("regional ores on", c => c.RegionalOres = true);
        yield return C("regional fauna off, extinct animals", c => { c.RegionalFauna = false; c.IncludeExtinctAnimals = true; });
        yield return C("fauna ranges current", c => c.FaunaRangeProfile = "current");
        yield return C("streams all", c => c.Streams = "all");
        yield return C("streams none", c => c.Streams = "none");
        yield return C("weather off, pace 2", c => { c.Weather = false; c.WeatherPace = 2; });
        yield return C("temperature range extended", c => c.ExtendTemperatureRange = !new EarthMapConfig().ExtendTemperatureRange);
        yield return C("detail scale not a number", c => c.DetailScale = double.NaN);
        yield return C("land curve 0, gutter margin -5", c => { c.LandCurve = 0; c.GutterMargin = -5; });
        yield return C("min island 4, coast cells 2000", c => { c.MinIslandBlocks = 4; c.CoastMinCellBlocks = 2000; });
        yield return C("ores tuned", c => c.Ores = new OreTuning { BackgroundChance = 0.2, RadiusMultiplier = 2 });
        yield return new Case { Name = "Hydrology query 2", Hydrology = 2 };
        yield return new Case { Name = "Cylinder World without its Earth seam", KeepsSeam = false };
    }

    static string DataIdentity(EarthData d) => string.Join(" ",
        "referee=" + d.SeaRefereeAvailable, "courses=" + d.Glo90RiverCourses, "climatefix=" + d.ClimateFixAvailable,
        "weather=" + (d.Weather?.Signature ?? "-"), "coarse=" + (d.Coarse != null), "outlets=" + (d.Outlets != null),
        "works=" + (d.Works1318 != null), "perennial=" + (d.NonPerennial != null), "penman=" + (d.PenmanError == null),
        "rain=" + (d.FineRainError == null), "summits=" + (d.SummitsError == null), "glaciers=" + (d.GlaciersError == null));

    /// <summary>The cases <see cref="MissingData"/> builds per play style and missing file: the style's own settings, each
    /// elevation, the rock and ore choices, vanilla biomes, nature and weather, rivers off, regional geology off.</summary>
    static readonly HashSet<string> MissingDataCases = new()
    {
        "as the style has it", "tab elevation glo90coarse", "tab elevation builtin", "tab rocks groundcolumns, ores maps", "tab rocks regional, ores maps",
        "tab rocks vanilla, ores vanilla", "tab biomes vanilla", "tab nature vanilla", "tab weather vanilla", "earth.json rivers off", "earth.json regional geology off",
    };

    /// <summary>
    /// (EA-0119, Codex's review of a87bf928, finding 1) A server may lack any optional data file, and a 2.x world made there
    /// saves what its data gave (climate data 1 to 3 without the later climate fixes, no sea referee, works of 1318 at 4,
    /// ...). Every file the loader and the builder ask for is taken away in turn, then the climate fixes from the newest down,
    /// then every optional file at once: each new world, in <see cref="MissingDataCases"/> of every play style, must be above
    /// the support floor. A file without which the data does not load at all (earth.json, climate.bin, terrain.bin) makes no
    /// world and is said. The lowest number each family reached is printed (decision 0122's table is read from it).
    /// </summary>
    static void MissingData(string root, string store, JsonDocument doc, Action<bool, string> check)
    {
        Stream Open(string name, ISet<string> missing, ISet<string> asked)
        {
            asked?.Add(name);
            if (missing != null && missing.Contains(name)) return null;
            string a = Path.Combine(root, "earthdata", name), b = Path.Combine(store, "data", name);
            return File.Exists(a) ? File.OpenRead(a) : File.Exists(b) ? File.OpenRead(b) : null;
        }
        var log = TestLog.Create().Logger;
        var lowest = new SortedDictionary<string, (int Min, bool Zero)>();
        var refused = new List<string>();
        int worlds = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // grid: every case of every play style; else every play style as it has it and every case of the first style (one
        // file missing: about 76 ms a world, 41 files)
        void Build(EarthData data, string missingName, bool grid = true)
        {
            bool first = true;
            foreach (var style in doc.RootElement.GetProperty("playStyles").EnumerateArray())
            {
                foreach (var c in Cases().Where(c => MissingDataCases.Contains(c.Name) && (grid || first || c.Name == "as the style has it")))
                {
                    var wc = StyleConfig(style);
                    c.Tab(wc);
                    var cfg = new EarthMapConfig();
                    c.Config(cfg);
                    var p = WorldParamsBuilder.Build(World(wc, c), cfg, data, log, out _, out _);
                    p.CreatedWith = "2.2.0";
                    if (p.OlderThanSupported() is string why) refused.Add(missingName + " | " + style.GetProperty("code").GetString() + " | " + c.Name + ": " + why);
                    foreach (var r in p.RulesAgainstBuild())
                    {
                        var was = lowest.TryGetValue(r.Name, out var v) ? v : (int.MaxValue, false);
                        lowest[r.Name] = r.Saved == 0 ? (was.Item1, true) : (Math.Min(was.Item1, r.Saved), was.Item2);
                    }
                    worlds++;
                }
                first = false;
            }
        }
        // the files a full load and its new worlds ask for
        var asked = new SortedSet<string>(StringComparer.Ordinal);
        var full = EarthData.Load(n => Open(n, null, asked), true);
        Build(full, "nothing missing");
        var optional = new List<string>();
        var sets = new List<(string Name, HashSet<string> Missing)>();
        foreach (string name in asked.ToList()) sets.Add((name, new HashSet<string> { name }));
        string Fix(int v) => v == 1 ? "climatefix.bin" : "climatefix" + v + ".bin";
        for (int top = EarthData.ClimateFixVersion - 1; top >= 1; top--)
            sets.Add(("climate fixes " + top + " to " + EarthData.ClimateFixVersion, Enumerable.Range(top, EarthData.ClimateFixVersion - top + 1).Select(Fix).ToHashSet()));
        var climateReached = new SortedSet<int> { full.ClimateFixAvailable };
        foreach (var (name, missing) in sets)
        {
            EarthData data;
            try { data = EarthData.Load(n => Open(n, missing, null), true); }
            catch (Exception e) { Console.WriteLine("  EA-0119: without " + name + " the data does not load (" + e.GetType().Name + "): no world"); continue; }
            if (missing.Count == 1) optional.Add(name);
            climateReached.Add(data.ClimateFixAvailable);
            Build(data, "without " + name, missing.Count > 1);
        }
        var all = optional.ToHashSet();
        Build(EarthData.Load(n => Open(n, all, null), true), "without every optional file");
        Build(null, "no data");
        check(refused.Count == 0, "EA-0119: no new world is below the support floor with an optional data file missing (" + worlds + " worlds, " + optional.Count
            + " optional files of " + asked.Count + ", climate data reached " + string.Join("/", climateReached) + "; " + refused.Count + " refused"
            + (refused.Count > 0 ? ": " + string.Join("; ", refused.Take(4)) : "") + ")");
        check(climateReached.Count > 1, "EA-0119: taking climate fixes away lowers the climate data a new world saves (" + string.Join("/", climateReached) + ")");
        Console.WriteLine("  EA-0119: " + worlds + " new worlds with data missing in " + clock.Elapsed.TotalSeconds.ToString("F0") + " s; climate data reached " + string.Join("/", climateReached)
            + "; files taken away one by one: " + string.Join(", ", optional));
        var floored = new HashSet<string>(new EarthParams().RulesAgainstFloor().Select(r => r.Name));
        Console.WriteLine("  EA-0119: lowest saved number per family (* floored) over " + worlds + " new worlds with data missing (/0: also 0): "
            + string.Join(", ", lowest.Select(kv => kv.Key + (floored.Contains(kv.Key) ? "*" : "") + " " +(kv.Value.Min == int.MaxValue ? "-" : kv.Value.Min.ToString()) + (kv.Value.Zero ? "/0" : ""))));
    }

    public static void Run(string root, Action<bool, string> check)
    {
        string store = Environment.GetEnvironmentVariable("EARTH_STORE");
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        store = new[] { store, Path.Combine(appData, "VintagestoryData", "ModData", "earth"), Path.Combine(appData, "VintagestoryData-agentbridge", "ModData", "earth") }
            .FirstOrDefault(s => !string.IsNullOrEmpty(s) && Directory.Exists(Path.Combine(s, "data")));
        if (store == null)
        {
            using var styles = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
            int rows = styles.RootElement.GetProperty("playStyles").GetArrayLength() * Cases().Count();
            Program.Skip(rows + 6, "new-world parameter checks (one layout per case, six aggregate checks) need an Earth data store (EARTH_STORE)");
            return;
        }
        var data = EarthData.Load(name =>
        {
            string a = Path.Combine(root, "earthdata", name), b = Path.Combine(store, "data", name);
            return File.Exists(a) ? File.OpenRead(a) : File.Exists(b) ? File.OpenRead(b) : null;
        }, true);
        stored = data;
        string identity = DataIdentity(data);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        var lines = new List<string>();
        var behindNewest = new List<string>();
        var belowFloor = new List<string>();
        var log = TestLog.Create().Logger;
        int built = 0;
        foreach (var style in doc.RootElement.GetProperty("playStyles").EnumerateArray())
        {
            string code = style.GetProperty("code").GetString();
            foreach (var c in Cases())
            {
                var wc = StyleConfig(style);
                c.Tab(wc);
                var cfg = new EarthMapConfig();
                c.Config(cfg);
                var world = World(wc, c);
                var p = WorldParamsBuilder.Build(world, cfg, data, log, out _, out _);
                // EA-0089 B: what RepairSaved lays out again for a saved world whose layout can't place the Earth is a new world's
                var geo = WorldParamsBuilder.Layout(world, cfg, log, out int gutterSeabed, out _);
                check(geo.RingStart == p.RingStart && geo.RingLength == p.RingLength && geo.Wraps == p.Wraps && geo.Gutter == p.Gutter && geo.EquatorZ == p.EquatorZ
                    && geo.BlocksPerDegreeZ == p.BlocksPerDegreeZ && geo.SeamLon0 == p.SeamLon0 && gutterSeabed == p.GutterSeabed,
                    "new-world params: the layout alone (RepairSaved's) is the new world's, " + code + " | " + c.Name);
                // (the author, 28 November 2026: "I hope we do not ship new version with legacy rules") every rule family a new world
                // saves is its newest, in every case of every play style; 0 is "off" or "decided at the first start", and the
                // families whose number is a choice on the Earth tab (ChoiceFamilies) are checked per choice elsewhere
                foreach (var r in p.RulesAgainstBuild())
                    if (r.Saved > 0 && r.Saved != r.Newest && !(c.Name == "as the style has it" ? TabChoices : ChoiceFamilies).Contains(r.Name))
                        behindNewest.Add(code + " | " + c.Name + ": " + r.Name + " " + r.Saved + " (newest " + r.Newest + ")");
                // (EA-0119, decision 0122) no new world, in any case of any play style, is below the support floor
                p.CreatedWith = "2.2.0";
                if (p.OlderThanSupported() is string refused) belowFloor.Add(code + " | " + c.Name + ": " + refused);
                p.CreatedWith = null;
                using var s = new MemoryStream();
                Serializer.Serialize(s, p);
                lines.Add(code + " | " + c.Name + " | " + Convert.ToHexString(SHA256.HashData(s.ToArray()))[..16]);
                built++;
            }
        }
        check(built > 0 && built == lines.Distinct().Count(), "new-world params: one line per case");
        check(belowFloor.Count == 0, "EA-0119: no new world is below the support floor (" + belowFloor.Count + (belowFloor.Count > 0 ? ": " + string.Join("; ", belowFloor.Take(4)) : "") + ")");
        check(behindNewest.Count == 0, "new-world params: every rule family a new world saves is its newest (" + behindNewest.Count + " behind" + (behindNewest.Count > 0 ? ": " + string.Join("; ", behindNewest.Take(8)) : "") + ")");
        MissingData(root, store, doc, check);
        string golden = Path.Combine(root, "tests", "EarthWorldOptionsTests", "new-world-params.txt");
        if (Environment.GetEnvironmentVariable("EARTH_PARAMS_GOLDEN") == "write")
        {
            File.WriteAllLines(golden, new[] { "# data: " + identity }.Concat(lines));
            Console.WriteLine("new-world params: wrote " + built + " cases to " + golden);
            return;
        }
        var pinned = File.Exists(golden) ? File.ReadAllLines(golden) : Array.Empty<string>();
        if (pinned.Length == 0 || pinned[0] != "# data: " + identity)
        {
            Program.Skip(1, "new-world parameter comparison; " + golden + " was written with other data (" + (pinned.Length > 0 ? pinned[0] : "empty file") + "; here: " + identity + ")");
            return;
        }
        var differ = lines.Except(pinned.Skip(1)).ToList();
        check(differ.Count == 0 && pinned.Length - 1 == lines.Count,
            "new-world params differ from new-world-params.txt in " + differ.Count + " of " + lines.Count + " cases (" + (pinned.Length - 1) + " pinned), first: " + string.Join("; ", differ.Take(5)));
        Console.WriteLine("new-world params: " + built + " cases as pinned (" + doc.RootElement.GetProperty("playStyles").GetArrayLength() + " play styles)");
    }
}
