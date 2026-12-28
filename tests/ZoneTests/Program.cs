using EarthMap.Core;

// Habitats step 1: vegetation zones from climate (zones.json, Core.ClimateZones), checked at named places on Earth's own
// climate, for gaps over all land, and against the forest potential it replaces.
// Read as new worlds read it: the aridity index with CHELSA's Penman-Monteith evapotranspiration (AridityRules 1).
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
bool verbose = args.Contains("--map");
int passed = 0, failed = 0;
void Check(bool ok, string msg) { if (ok) passed++; else { failed++; Console.Error.WriteLine("FAIL " + msg); } }

// the grassland-soil grid Earth ships (fire rules), rebuilt from SoilGrids' soil-group tiles of the ground pack
string soilTiles = Path.Combine(root, "assets/earth/config/ground/global-soilgrids.egts");
string soilSitePath = Path.Combine(root, "assets/earth/config/soil-site.bin");
if (args.Contains("--bake-soil-site"))
{
    var baked = SoilSiteGrid.Bake(File.ReadAllBytes(soilTiles));
    File.WriteAllBytes(soilSitePath, baked.Write());
    Console.WriteLine($"Wrote {soilSitePath}: {baked.Cols} x {baked.Rows} cells, {new FileInfo(soilSitePath).Length} bytes");
    return 0;
}
string zonesJson = File.ReadAllText(Path.Combine(root, "assets/earth/config/zones.json"));
// as new worlds read it (EarthParams.AridityRules 1): the aridity index with CHELSA's Penman-Monteith evapotranspiration,
// and the zone limits fitted to it; zonesHoldridge are older worlds' limits
var zones = new ClimateZones(zonesJson, penman: true);
var zonesHoldridge = new ClimateZones(zonesJson);
var data = EarthData.LoadFromFolder(root, true);
data.SetClimateFix(true);
data.SetFineRain(true);
// CHELSA temperatures on the 2' grid (climate rules 2, decision 0009), real mountain climates: today's, not those of around
// 1318 that worlds read (decision 0087)
data.SetFineTemperature(true);
Check(data.FineTemperatures, "CHELSA temperatures load (earthdata/temperature.bin)");
data.SetPenmanAridity(true);
Check(data.PenmanAridity, "The Penman-Monteith factors load (earthdata/aridity.bin)");

// ---------------------------------------------------------------- the model itself
Check(Math.Abs(ZoneDrivers.GrowingDegreeDays(15, 15, 15, 5) - 3652.5) < 1e-6, "Constant 15 °C gives 10 x 365.25 degree days");
Check(ZoneDrivers.GrowingDegreeDays(-12, -30, 4, 5) == 0, "A year below 5 °C has none");
Check(ZoneDrivers.GrowingDegreeDays(6, -6, 18, 5) > ZoneDrivers.GrowingDegreeDays(6, 0, 12, 5), "A wider year above the base has more");
double[] w = new double[zones.Count];
var any = new ZoneDrivers { Gdd5 = 2000, TCold = -2, TWarm = 19, Aridity = .9, DrySummer = 0 };
zones.Weights(any, w);
double total = 0; foreach (double x in w) total += x;
Check(Math.Abs(total - 1) < 1e-9, "Weights sum to 1");

// ---------------------------------------------------------------- the aridity index (EarthParams.AridityRules, aridity.bin)
{
    var plain = new EarthData.ClimateSample { Rain = 120, DrySummer = .3 };
    Check(plain.Aridity == ClimateSampler.Aridity(120, .3) && plain.AridityOf(80) == ClimateSampler.Aridity(80, .3), "Without the Penman factor the index is the rainfall's (older worlds)");
    double Factor(double lat, double lon) => data.SampleClimate(lat, lon).PenmanFactor;
    double paris = Factor(48.86, 2.35), lincoln = Factor(40.81, -96.7), kherson = Factor(46.64, 32.6), yakutsk = Factor(62.03, 129.73);
    Console.WriteLine($"Penman factors: Paris {paris:F2}, Lincoln {lincoln:F2}, Kherson {kherson:F2}, Yakutsk {yakutsk:F2}");
    Check(Math.Abs(paris - 1) < .06 && lincoln < .8 && kherson > .75 && kherson < .9 && yakutsk > 1,
        "Holdridge's evapotranspiration runs low on the sunny, windy Plains and steppe and high in the cold (Paris about 1, Lincoln under 0.8, Kherson 0.75-0.9, Yakutsk over 1)");
    var pontic = new ZoneDrivers { Gdd5 = 2500, TCold = -3, TWarm = 23, TMean = 10, Aridity = .5, DrySummer = 0, DryMonths = double.NaN };
    Check(zonesHoldridge.Zones[zonesHoldridge.Dominant(pontic)].Code == "foreststeppe" && zones.Zones[zones.Dominant(pontic)].Code == "steppe",
        "Aridity 0.5 in a Pontic climate: forest-steppe on older worlds' limits, steppe on the Penman ones");
}

ZoneDrivers At(double lat, double lon, double elev = double.NaN)
{
    var c = data.SampleClimate(lat, lon);
    if (double.IsNaN(elev)) elev = Math.Max(0, data.ElevBilinear(lat, lon));
    return ZoneDrivers.From(data, lat, lon, .0065 * elev);
}
string Name(int i) => zones.Zones[i].Code;

// ---------------------------------------------------------------- named places: the dominant zone is one of the expected
var sites = new (string name, double lat, double lon, double elev, string expect)[]
{
    ("Utqiagvik", 71.29, -156.79, double.NaN, "tundra"), ("Greenland Summit", 72.58, -38.46, 3216, "ice"), ("Churchill", 58.77, -94.17, double.NaN, "tundra foresttundra"),
    ("Arkhangelsk", 64.54, 40.54, double.NaN, "boreal"), ("Fairbanks", 64.84, -147.72, double.NaN, "boreal"), ("Yakutsk", 62.03, 129.73, double.NaN, "boreal steppe foreststeppe"),
    ("Helsinki", 60.17, 24.94, double.NaN, "hemiboreal boreal"), ("Riga", 56.95, 24.1, double.NaN, "hemiboreal"), ("Moscow", 55.75, 37.62, double.NaN, "hemiboreal"),
    ("Berlin", 52.52, 13.4, double.NaN, "temperate hemiboreal"), ("Paris", 48.86, 2.35, double.NaN, "temperate oceanic"), ("Dublin", 53.35, -6.26, double.NaN, "oceanic"),
    ("Bergen", 60.39, 5.32, double.NaN, "oceanic"), ("Chicago", 41.88, -87.63, double.NaN, "temperate temperatecontinental"), ("Kyiv", 50.45, 30.52, double.NaN, "foreststeppe temperate temperatecontinental hemiboreal"),
    ("Budapest", 47.5, 19.04, double.NaN, "foreststeppe temperate"), ("Kazakh steppe", 50.3, 68.0, double.NaN, "steppe"), ("Ulaanbaatar", 47.92, 106.92, double.NaN, "steppe"),
    ("Odesa steppe", 46.8, 31.0, double.NaN, "steppe"), ("Kherson", 46.64, 32.6, double.NaN, "steppe"), ("North Crimea", 45.80, 33.81, double.NaN, "steppe"),
    ("Dobruja", 44.2, 28.3, double.NaN, "steppe"), ("Volgograd", 48.7, 44.5, double.NaN, "steppe"), ("Lhasa", 29.65, 91.1, 3650, "steppe"), ("Great Plains W", 40.5, -102.0, double.NaN, "steppe"),
    ("Chisinau", 47.0, 28.86, double.NaN, "foreststeppe temperate"), ("Vienna", 48.2, 16.37, double.NaN, "temperate"), ("Belgrade", 44.8, 20.46, double.NaN, "temperate foreststeppe"), ("Ankara", 39.93, 32.86, double.NaN, "steppe foreststeppe submediterranean"), ("Denver", 39.74, -104.99, double.NaN, "steppe foreststeppe"),
    ("Madrid", 40.42, -3.70, double.NaN, "mediterranean"), ("Seville", 37.39, -5.98, double.NaN, "mediterranean"), ("Athens", 37.98, 23.73, double.NaN, "mediterranean"),
    ("Rome", 41.9, 12.5, double.NaN, "mediterranean"), ("Los Angeles", 34.05, -118.24, double.NaN, "mediterranean"), ("Perth", -31.95, 115.86, double.NaN, "mediterranean"),
    ("Cape Town", -33.92, 18.42, double.NaN, "mediterranean"), ("Santiago", -33.45, -70.67, double.NaN, "mediterranean"),
    ("Tucson", 32.22, -110.97, double.NaN, "subtropicalscrub semidesert"), ("Alice Springs", -23.7, 133.88, double.NaN, "subtropicalscrub semidesert savanna"),
    ("Phoenix", 33.45, -112.07, double.NaN, "semidesert"), ("Hoggar", 23.3, 5.8, 1400, "semidesert desert"), ("Western Desert", 25.0, 28.0, double.NaN, "desert"),
    ("Rub al Khali", 20.0, 50.0, double.NaN, "desert"), ("Atacama", -23.5, -69.5, double.NaN, "desert"), ("Tehran", 35.69, 51.39, double.NaN, "steppe semidesert mediterranean"),
    ("Kano", 12.0, 8.52, double.NaN, "savanna tropicaldry"), ("Bamako", 12.64, -8.0, double.NaN, "savanna tropicaldry"), ("Dodoma", -6.16, 35.75, double.NaN, "savanna"),
    ("Serengeti", -2.33, 34.83, double.NaN, "savanna"), ("Darwin", -12.46, 130.84, double.NaN, "savanna tropicaldry"), ("Cuiaba", -15.6, -56.1, double.NaN, "savanna tropicaldry"),
    ("Nagpur", 21.15, 79.09, double.NaN, "tropicaldry savanna"), ("Manaus", -3.12, -60.02, double.NaN, "rainforest"), ("Kisangani", 0.52, 25.2, double.NaN, "rainforest"),
    ("Pontianak", -0.03, 109.34, double.NaN, "rainforest"), ("Atlanta", 33.75, -84.39, double.NaN, "warmhumid"), ("Shanghai", 31.23, 121.47, double.NaN, "warmhumid"),
    ("Tokyo", 35.68, 139.69, double.NaN, "warmhumid temperate"), ("Everest", 27.99, 86.93, 8849, "ice"), ("Jungfraujoch", 46.55, 7.98, 3450, "ice tundra"),
    ("Davos", 46.8, 9.83, 1560, "montaneconifer hemiboreal boreal temperate"),
    // beech's eastern limit: broadleaf west of it, hemiboreal east (Earth's coldest month about -2.5 °C)
    ("Germany C", 51.0, 10.0, double.NaN, "temperate"), ("Denmark", 56.0, 9.5, double.NaN, "temperate oceanic"), ("Latgale", 56.3, 27.5, double.NaN, "hemiboreal"),
    ("Belarus", 53.9, 27.6, double.NaN, "hemiboreal"), ("Black Forest", 47.9, 8.1, 1000, "montaneconifer"), ("Caucasus", 43.0, 42.5, 1800, "montaneconifer"), ("Appalachian crest", 35.6, -83.5, 1500, "montaneconifer"), ("Mexico City", 19.43, -99.13, 2240, "warmhumid temperate tropicaldry subtropicalscrub"),
};
foreach (var (name, lat, lon, elev, expect) in sites)
{
    var d = At(lat, lon, elev);
    zones.Weights(d, w);
    int dom = zones.Dominant(d);
    zones.Density(d, out double forest, out double shrub);
    // the forest potential zones replace (TerrainModel.ForestPotential without zones, map-elevation worlds)
    var cs = data.SampleClimate(lat, lon);
    double oldForest = Geo.SmoothStep((cs.Rain - 60) / 80) * Geo.SmoothStep((d.TWarm - 8) / 5);
    var top = Enumerable.Range(0, zones.Count).OrderByDescending(i => w[i]).Take(2).Select(i => $"{Name(i)} {w[i]:P0}");
    Console.WriteLine($"{name,-16} dryM {d.DryMonths,4:F1} gdd5 {d.Gdd5,5:F0} cold {d.TCold,6:F1} warm {d.TWarm,5:F1} ai {d.Aridity:F2} dry {d.DrySummer:F2} -> {string.Join(", ", top),-36} forest {forest:F2} (was {oldForest:F2}) shrub {shrub:F2}");
    // "?": Earth's climate data, not the zones, is off here (reported in the ranges README); a warning, not a failure
    if (expect.StartsWith("?")) { if (!expect[1..].Split(' ').Contains(Name(dom))) Console.WriteLine($"WARN {name} is {expect[1..]} in reality; Earth's climate gives {Name(dom)} (aridity {d.Aridity:F2})"); }
    else Check(expect.Split(' ').Contains(Name(dom)), $"{name} is {expect} (got {Name(dom)})");
}

// ---------------------------------------------------------------- tree mixes follow the zones
// Latvia and Finland are the oracle the pre-zone tables were tuned on (pine-led, then birch, then spruce): the zone
// mixes must keep them.
float[] Mix(double lat, double lon, double elev = double.NaN) { var f = new float[RegionalTreePicker.Groups]; zones.TreeFactors(At(lat, lon, elev), f); return f; }
int G(string g) => RegionalTreePicker.GroupIndex(g);
foreach (var (name, lat, lon) in new[] { ("Riga", 56.95, 24.1), ("Helsinki", 60.17, 24.94), ("Arkhangelsk", 64.54, 40.54) })
{
    var f = Mix(lat, lon);
    Console.WriteLine($"Trees {name}: pine {f[G("pine")]:F2} birch {f[G("birch")]:F2} fir/spruce {f[G("fir")]:F2} oak {f[G("oak")]:F2}");
    Check(f[G("pine")] > f[G("birch")] && f[G("birch")] > f[G("fir")] * 0.9 && f[G("pine")] > f[G("oak")] * 1.5, $"{name} trees stay pine-led with birch and spruce");
}
foreach (var (name, lat, lon, elev) in new[] { ("Black Forest", 47.9, 8.1, 1000.0), ("Alps", 46.8, 9.83, 1500.0), ("Caucasus", 43.0, 42.5, 1800.0) })
{
    var f = Mix(lat, lon, elev);
    Check(f[G("fir")] > f[G("pine")] && f[G("fir")] > f[G("oak")], $"{name} at {elev} m is spruce-fir led (fir {f[G("fir")]:F2}, pine {f[G("pine")]:F2})");
}
foreach (var (name, lat, lon) in new[] { ("Paris", 48.86, 2.35), ("Chicago", 41.88, -87.63), ("Atlanta", 33.75, -84.39) })
{
    var f = Mix(lat, lon);
    Check(f[G("oak")] > 3 * f[G("pine")], $"{name} is broadleaf (oak {f[G("oak")]:F2}, pine {f[G("pine")]:F2})");
}
foreach (var (name, lat, lon) in new[] { ("Athens", 37.98, 23.73), ("Madrid", 40.42, -3.70) })
{
    var f = Mix(lat, lon);
    Check(f[G("pine")] > 1.5 && f[G("oak")] > 3 && f[G("birch")] < .5, $"{name} is pine and oak (Mediterranean)");
}
foreach (var (name, lat, lon) in new[] { ("Kano", 12.0, 8.52), ("Alice Springs", -23.7, 133.88), ("Phoenix", 33.45, -112.07) })
{
    var f = Mix(lat, lon);
    Check(f[G("arid")] > 3 && f[G("oak")] < .5, $"{name} is thorn and dry trees (arid {f[G("arid")]:F2})");
}
{
    var f = Mix(-3.12, -60.02);
    Check(Math.Abs(f[G("oak")] - 1) < .02 && f[G("arid")] < .5, "Rainforest keeps its native species' own weights, no thorn trees");
}

// ---------------------------------------------------------------- zone rules 3 (EA-0467): cover by drought where summers are dry
{
    var before = new ClimateZones(zonesJson, true, 2);
    (double F, double S, double Was, double Water) Cover(double lat, double lon)
    {
        var d = At(lat, lon, double.NaN);
        zones.Density(d, out double f, out double s);
        before.Density(d, out double was, out _);
        return (f, s, was, ClimateZones.DroughtWater(d.Aridity, d.DryMonths));
    }
    // every continent's lands with dry summers, from the driest; the forest density may be this much
    (string Name, double Lat, double Lon, double From, double To)[] places =
    {
        ("Merredin", -31.48, 118.28, .05, .16), ("Fresno", 36.74, -119.79, .05, .18), ("Gaza", 31.5, 34.45, .08, .2), ("Nicosia", 35.17, 33.36, .1, .22), ("Los Angeles", 34.05, -118.24, .14, .26),
        ("Israel's coast", 32.3, 34.92, .2, .32), ("Attica", 38.05, 23.8, .3, .42), ("Santiago", -33.45, -70.67, .2, .33), ("Judea", 31.75, 35.05, .22, .34), ("Galilee", 32.95, 35.4, .24, .36),
        ("Seville", 37.39, -5.98, .36, .48), ("Argolis", 37.7, 22.6, .4, .5), ("Izmir", 38.4, 27.2, .38, .5), ("Perth", -31.95, 116.1, .4, .52), ("Antalya", 36.95, 30.7, .52, .68),
        ("the Sahel", 14.0, 2.5, .03, .16), ("the Deccan", 16.5, 76.5, .12, .28), ("the miombo", -11.5, 31.0, .42, .62), ("Darwin's hinterland", -13.75, 133.5, .45, .62), ("the Serengeti", -2.3, 34.8, .2, .4),
        ("Nagpur", 21.15, 79.09, .55, .7), ("Gadchiroli", 20.1, 80.2, .6, .72),
        ("Mount Lebanon", 33.85, 35.7, .52, .68), ("Rome", 41.9, 12.5, .64, .82), ("Mendocino", 39.3, -123.4, .7, .85),
    };
    foreach (var p in places)
    {
        var c = Cover(p.Lat, p.Lon);
        Console.WriteLine($"Drought {p.Name,-16} water {c.Water:F2}: forest {c.Was:F2} -> {c.F:F2}, shrubs {c.S:F2}");
        Check(c.F >= p.From && c.F <= p.To, $"{p.Name}: forest density {c.F:F2}, not {p.From} to {p.To}");
    }
    // zone rules 5: months beyond five count twice, so Greece gains and lands with seven dry months keep what they had; worlds with rules 3 and 4 keep their curve
    var four = new ClimateZones(zonesJson, true, 4);
    foreach (var (name, lat, lon, gains) in new[] { ("Attica", 38.05, 23.8, true), ("Argolis", 37.52, 22.95, true), ("Israel's coast", 32.3, 34.92, false), ("Judea", 31.75, 35.05, false), ("Merredin", -31.48, 118.28, false), ("Santiago", -33.45, -70.67, false),
        ("Rome", 41.9, 12.5, false), ("Gadchiroli", 20.1, 80.2, false) })
    {
        var d = At(lat, lon, double.NaN); four.Density(d, out double f4, out _); zones.Density(d, out double f5, out _);
        Check(gains ? f5 - f4 is > .06 and < .13 : Math.Abs(f5 - f4) < .03, $"{name}: zone rules 5 make {f4:F2} to {f5:F2}");
    }
    // the plains of northern India count as Mediterranean by their cool winters and dry springs: a trace less there
    {
        var d = At(26.37, 80.41, double.NaN); four.Density(d, out double f4, out _); zones.Density(d, out double f5, out _);
        Check(f4 - f5 is >= 0 and < .04, $"The Ganges plain: zone rules 5 make {f4:F2} to {f5:F2}");
    }
    // the wet savannas, half of them humid summer-dry forest by the zones, keep every tree
    foreach (var (name, lat, lon) in new[] { ("Guinea", 12.37, -11.59), ("the Central African Republic", 7.37, 18.41), ("Ethiopia's west", 10.37, 34.41), ("Piaui", -4.63, -43.59) })
    {
        var d = At(lat, lon, double.NaN); four.Density(d, out double f4, out double s4); zones.Density(d, out double f5, out double s5);
        Check(Math.Abs(f5 - f4) < .002 && Math.Abs(s5 - s4) < .002, $"{name}: zone rules 5 make {f4:F3} to {f5:F3}, shrubs {s4:F3} to {s5:F3}");
    }
    Check(ClimateZones.LongDroughtWater(.5, 5) == .5 && Math.Abs(ClimateZones.LongDroughtWater(.5, 10) - .125) < 1e-12 && ClimateZones.LongDroughtWater(.5, 3) == ClimateZones.DroughtWater(.5, 3) && ClimateZones.LongDroughtWater(.5, double.NaN) == .5,
        "Dry months beyond five count twice");
    // zone rules 3 leave the tropics as they were
    var three = new ClimateZones(zonesJson, true, 3);
    foreach (var (lat, lon, same) in new[] { (20.1, 80.2, true), (14.0, 2.5, true), (37.7, 22.6, false), (31.5, 34.45, false) })
    {
        var d = At(lat, lon, double.NaN);
        three.Density(d, out double f3, out _); before.Density(d, out double f2, out _); zones.Density(d, out double f4, out _);
        four.Density(d, out f4, out _);
        Check(same ? Math.Abs(f3 - f2) < .01 && Math.Abs(f4 - f3) > .03 : Math.Abs(f3 - f4) < .01, $"Zone rules 3 at {lat} {lon}: {f2:F2}, {f3:F2}, {f4:F2}");
    }
    // more drought never means more trees; the ends meet the zones beside them
    var dry = new ZoneDrivers { Gdd5 = 4500, TCold = 9, TWarm = 26, TMean = 17, Aridity = .6, DrySummer = 1 };
    double lastForest = double.PositiveInfinity;
    bool falls = true;
    for (double months = 0; months <= 12; months += .25)
    {
        dry.DryMonths = months;
        zones.Density(dry, out double f, out _);
        falls &= f <= lastForest + 1e-9;
        lastForest = f;
    }
    Check(falls && lastForest < .3, $"Longer droughts leave fewer trees (twelve months: {lastForest:F2})");
    Check(ClimateZones.DroughtWater(.5, 5) == .5 && ClimateZones.DroughtWater(.5, 10) == .25 && ClimateZones.DroughtWater(.5, double.NaN) == .5 && ClimateZones.DroughtWater(.5, 0) == 1, "The drought's water: the aridity index over its months");
    zones.Density(dry with { Aridity = double.NaN }, out double unknown, out double unknownShrub);
    Check(!double.IsNaN(unknown) && !double.IsNaN(unknownShrub), "A place without a climate still has a density");
    // nothing changes where summers are not dry, nor in worlds with rules 2
    foreach (var (name, lat, lon) in new[] { ("Riga", 56.9, 24.1), ("Paris", 48.85, 2.35), ("Atlanta", 33.75, -84.39), ("Manaus", -3.12, -60.02), ("Riyadh", 24.7, 46.7), ("Astana", 51.13, 71.43) })
    {
        var c = Cover(lat, lon);
        Check(Math.Abs(c.F - c.Was) < .01, $"{name}: no dry summers, no change ({c.Was:F2} -> {c.F:F2})");
    }
    foreach (string broken in new[] { zonesJson.Replace("\"zones\": [ \"mediterranean\"", "\"zones\": [ \"mediteranean\""), zonesJson.Replace("\"water\": 0.2,", "\"water\": 0.1,") })
    {
        bool threw = false;
        try { _ = new ClimateZones(broken, true); } catch (FormatException) { threw = true; }
        Check(threw && broken != zonesJson, "An unknown zone or falling knots in drought throw");
    }
}

// ---------------------------------------------------------------- habitats step 7: animals by forest and open land
// Vanilla's animals already gate on the forest and shrub density at the spawn position (ClimateSpawnCondition MinForest,
// MaxForest, MinForestOrShrubs; e.g. wolf minForest 0.5, gazelle maxForest 0.1, moose minForestOrShrubs 0.35), and in
// zone worlds those densities come from the zones (TerrainModel.ForestPotential/ShrubPotential away from rivers and
// volcanic ground). Earth scales vanilla's noise by the potential (EarthWorldGen: forest p * (110 + 0.6 noise) / 255,
// shrubs s * (40 + 0.9 noise) / 255), so a zone admits an animal where some noise value meets its gate.
(double lo, double hi) ForestRange(double p) => (p * 110 / 255, Math.Min(1, p * 263 / 255));
(double lo, double hi) ShrubRange(double s) => (s * 40 / 255, Math.Min(1, s * 269.5 / 255));
bool Wolf(double f, double s) => ForestRange(f).hi >= 0.5;
bool Gazelle(double f, double s) => ForestRange(f).lo <= 0.1;
bool Moose(double f, double s) => Math.Max(ForestRange(f).hi, ShrubRange(s).hi) >= 0.35 && ForestRange(f).lo <= 0.95;
foreach (var (name, lat, lon, elev, wolf, gazelle, moose) in new[] {
    ("Arkhangelsk", 64.54, 40.54, double.NaN, true, false, true), ("Riga", 56.95, 24.1, double.NaN, true, false, true),
    ("Black Forest", 47.9, 8.1, 1000.0, true, false, true), ("Kazakh steppe", 50.3, 68.0, double.NaN, false, true, false), ("Mongolian steppe", 47.92, 106.92, double.NaN, false, true, false),
    ("Riyadh", 24.71, 46.68, double.NaN, false, true, false), ("Central Sahara", 23.0, 12.0, double.NaN, false, true, false) })
{
    zones.Density(At(lat, lon, elev), out double f, out double s);
    Console.WriteLine($"Animals {name}: forest {ForestRange(f).lo:F2}..{ForestRange(f).hi:F2}, shrubs {ShrubRange(s).lo:F2}..{ShrubRange(s).hi:F2}; wolf {Wolf(f, s)}, gazelle {Gazelle(f, s)}, moose {Moose(f, s)}");
    Check(Wolf(f, s) == wolf && Gazelle(f, s) == gazelle && Moose(f, s) == moose, $"{name}: vanilla's forest gates admit wolf {wolf}, gazelle {gazelle}, moose {moose}");
}

// ---------------------------------------------------------------- arable land: where the catalogue's wild and feral crops grow
foreach (var (name, lat, lon, elev, arable) in new[] { ("Hoggar", 23.3, 5.8, 1400.0, false), ("Western Desert", 25.0, 28.0, double.NaN, false), ("Greenland", 72.58, -38.46, 3216.0, false),
    ("Paris", 48.86, 2.35, double.NaN, true), ("Seville", 37.39, -5.98, double.NaN, true), ("Kano", 12.0, 8.52, double.NaN, true), ("Nile Delta (climate alone; the river belt makes it arable)", 30.8, 31.0, double.NaN, false), ("Tunis", 36.8, 10.18, double.NaN, true) })
{
    double share = zones.ArableShare(At(lat, lon, elev));
    Check(arable ? share >= .5 : share < .5, $"{name} is {(arable ? "" : "not ")}arable (arable zones {share:P0})");
}

// ---------------------------------------------------------------- no gaps: every land cell is clearly inside some zone
int land = 0, weak = 0;
double aridLand = 0, aridPenman = 0, aridHoldridge = 0;
var area = new double[zones.Count];
var weakCells = new List<string>();
for (double lat = -89.75; lat < 90; lat += .5)
    for (double lon = -179.75; lon < 180; lon += .5)
    {
        if (data.SampleTerrain(lat, lon).Ocean > .5) continue;
        land++;
        var d = At(lat, lon);
        if (lat > -56 && lat < 84)
        {
            var cs = data.SampleClimate(lat, lon);
            double cw = Math.Cos(lat * Math.PI / 180);
            aridLand += cw;
            if (cs.Aridity < .2) aridPenman += cw;
            if (ClimateSampler.Aridity(cs.Rain, cs.DrySummer) < .2) aridHoldridge += cw;
        }
        // the strongest zone's raw (unnormalised) weight: below 0.05 the cell falls between envelopes
        int dom = zones.Dominant(d);
        area[dom] += Math.Cos(lat * Math.PI / 180);
        if (zones.RawStrongest(d) < .05) { weak++; if (weakCells.Count < (verbose ? 1000 : 25)) weakCells.Add($"{lat:F2},{lon:F2} {Name(dom)} dryM {d.DryMonths:F1} gdd {d.Gdd5:F0} cold {d.TCold:F1} warm {d.TWarm:F1} ai {d.Aridity:F2} dry {d.DrySummer:F2}"); }
    }
double areaSum = area.Sum();
Console.WriteLine($"Land cells {land}; between envelopes (strongest raw weight < 0.05): {weak} ({(double)weak / land:P1})");
foreach (string c in weakCells) Console.WriteLine("  weak " + c);
Console.WriteLine("Land area by dominant zone: " + string.Join(", ", Enumerable.Range(0, zones.Count).OrderByDescending(i => area[i]).Select(i => $"{Name(i)} {area[i] / areaSum:P1}")));
Check((double)weak / land < .01, "Under 1 % of land falls between the zones' envelopes");
// UNEP's World Atlas of Desertification (Middleton and Thomas 1997): 7.5 % of land hyper-arid and 12.1 % arid
double sharePenman = aridPenman / aridLand, shareHoldridge = aridHoldridge / aridLand;
Console.WriteLine($"Land with an aridity index under 0.2 (56 S to 84 N): Penman-Monteith {sharePenman:P1}, Holdridge {shareHoldridge:P1}, UNEP 19.6 %");
Check(Math.Abs(sharePenman - .196) < .03 && Math.Abs(sharePenman - .196) < Math.Abs(shareHoldridge - .196), "The Penman-Monteith index finds about as much arid land as UNEP, more nearly than Holdridge's");

// ---------------------------------------------------------------- fire rules: grassland kept open (Core.FireRegime)
var soils = SoilSiteGrid.Read(File.ReadAllBytes(soilSitePath));
if (File.Exists(soilTiles))
{
    var again = SoilSiteGrid.Bake(File.ReadAllBytes(soilTiles));
    bool same = again.Cols == soils.Cols && again.Rows == soils.Rows;
    for (int l = 0; l < SoilSiteGrid.LayerNames.Length; l++) for (int r = 0; same && r < soils.Rows; r++) for (int c = 0; same && c < soils.Cols; c++) same = again.Cell(l, r, c) == soils.Cell(l, r, c);
    Check(same, "soil-site.bin is the bake of the ground pack's SoilGrids tiles (run ZoneTests --bake-soil-site after changing them)");
}
else Check(false, "required soil-grid comparison input is missing: " + soilTiles);
var fire = new FireRegime(soils);
// (decision 0122: fire rules 1, the same fifth kept at any chance, is gone)
Check(FireRegime.ForestCutFor(FireRegime.CoreFrom) == FireRegime.ForestCut && FireRegime.ForestCutFor(.7) == FireRegime.ForestCut
    && Math.Abs(FireRegime.ForestCutFor(FireRegime.CoreAt) - FireRegime.CoreForestCut) < 1e-12 && FireRegime.ForestCutFor(.999) == FireRegime.CoreForestCut,
    "Fire rules 2: a fifth kept up to the chance 0.9, a fiftieth from 0.98");
bool cutRises = true;
for (double c = .5; c < 1; c += .005) cutRises &= FireRegime.ForestCutFor(c + .005) >= FireRegime.ForestCutFor(c);
Check(cutRises, "Fire rules 2: the surer the grassland, the more forest it loses");
Check(FireRegime.Chance(1, 24, 90, 1.2) > FireRegime.Chance(0, 24, 90, 1.2) && FireRegime.Chance(.8, 25, 90, 1.2) > FireRegime.Chance(.8, 20, 90, 1.2)
    && FireRegime.Chance(.8, 24, 60, 1.2) > FireRegime.Chance(.8, 24, 120, 1.2) && FireRegime.Chance(.8, 24, 90, .9) > FireRegime.Chance(.8, 24, 90, 1.4),
    "Fire keeps land open more on grassland soil, in hotter and drier summers and drier climates");
Check(FireRegime.Openness(1, 30, 20, .5, 16) == 0 && FireRegime.Openness(1, 30, 20, .5, 5) > .99, "The tropics are left to the savanna zones");
Check(FireRegime.Openness(0, 30, 20, .5, 0) <= FireRegime.WithoutSoil + 1e-9, "Without grassland soil fire only thins the forest");
(double before, double after, double soil) Fire(double lat, double lon)
{
    var d = At(lat, lon);
    zones.Density(d, out double f, out _);
    double elev = Math.Max(0, data.ElevBilinear(lat, lon));
    return (f, f * fire.ForestKeptAt(data, lat, lon, d, .0065 * elev), fire.GrassSoilShare(lat, lon));
}
// fire rules 1 as they were: open land keeps a fifth of the forest
// open in 1318: tallgrass prairie, aspen parkland, Pampas, forest-steppe and steppe edge
foreach (var (name, lat, lon, most) in new (string, double, double, double)[]
{
    ("Des Moines", 41.59, -93.6, .35), ("Ames", 42.03, -93.62, .35), ("Omaha", 41.26, -95.94, .35), ("Lincoln", 40.8, -96.7, .35), ("Manhattan KS", 39.18, -96.57, .35),
    ("Fargo", 46.9, -96.8, .35), ("Winnipeg", 49.9, -97.14, .4), ("Saskatoon", 52.13, -106.67, .35), ("Brandon", 49.85, -99.95, .35), ("Pergamino", -33.89, -60.57, .35),
    ("Kharkiv", 50.0, 36.23, .4), ("Voronezh", 51.67, 39.2, .45), ("Omsk", 54.98, 73.37, .45),
})
{
    var (b, a, s) = Fire(lat, lon);
    Console.WriteLine($"Fire  {name,-14} grassland soil {s:F2}: forest {b:F2} -> {a:F2}");
    Check(a <= most, $"{name} is kept open by fire (forest {b:F2} -> {a:F2}, at most {most:F2})");
}
// forest in 1318: the forests east of the prairie, Europe's and East Asia's broadleaf forests, the boreal forest
foreach (var (name, lat, lon) in new (string, double, double)[]
{
    ("Columbus", 39.96, -83.0), ("Detroit", 42.33, -83.05), ("Toronto", 43.65, -79.38), ("Pittsburgh", 40.44, -80.0), ("Nashville", 36.16, -86.78),
    ("Paris", 48.85, 2.35), ("Kassel", 51.31, 9.48), ("Riga", 56.95, 24.1), ("Moscow", 55.75, 37.62), ("Tokyo", 35.68, 139.7), ("Thunder Bay", 48.38, -89.25),
})
{
    var (b, a, s) = Fire(lat, lon);
    Console.WriteLine($"Fire  {name,-14} grassland soil {s:F2}: forest {b:F2} -> {a:F2}");
    Check(b - a <= .05, $"{name} keeps its forest (forest {b:F2} -> {a:F2})");
}
// ---------------------------------------------------------------- trees per chunk (zone rules 2 and fire rules 2, north of Crimea)
// Vanilla's genTrees: about 70 tries a chunk (taken as 0.75 for the rain it reads in dry land), each kept with max(0.0025, f²);
// Earth's forest map is the potential times (110 + 0.6 vanilla noise), the noise taken evenly over 0..255. Zone rules 2 keep
// a try under the floor with ClimateZones.TreeKeep, so the floor's trees go.
Check(ClimateZones.TreeKeep(255) == 1 && ClimateZones.TreeKeep(13) == 1 && ClimateZones.TreeKeep(12) < 1 && ClimateZones.TreeKeep(0) < .01, "Zone rules 2: only tries under vanilla's floor are thinned");
bool keepRises = true;
for (int k = 0; k < 255; k++) keepRises &= ClimateZones.TreeKeep(k + 1) >= ClimateZones.TreeKeep(k);
Check(keepRises, "Zone rules 2: a denser forest map never keeps fewer trees");
double PerChunk(double potential, bool floor)
{
    double sum = 0; int n = 0;
    for (int v = 0; v <= 255; v += 5, n++)
    {
        int forest = (int)Math.Clamp(potential * (110 + .6 * v), 0, 255);
        double f = Math.Clamp(potential * (110 + .6 * v), 0, 255) / 255;
        sum += Math.Max(ClimateZones.VanillaTreeFloor, f * f) * (floor ? 1 : ClimateZones.TreeKeep(forest));
    }
    return 70 * .75 * sum / n;
}
(double v1, double v2) Trees(double lat, double lon)
{
    var d = At(lat, lon);
    zones.Density(d, out double f, out _);
    double lapse = .0065 * Math.Max(0, data.ElevBilinear(lat, lon));
    // (decision 0122: fire rules 1's count, the first, is the zones' forest with a fifth kept on open land)
    return (PerChunk(f * (1 - FireRegime.ForestCut * fire.OpennessAt(data, lat, lon, d, lapse)), true), PerChunk(f * fire.ForestKeptAt(data, lat, lon, d, lapse), false));
}
// steppe, Pampas and tallgrass prairie in 1318: no trees outside the river belts (the belts are added on top of this). The
// steppe at most a tree in 100 chunks; the Pampas and the prairie keep a fiftieth of a larger zone forest (0.9), so at most
// one in 50
foreach (var (name, lat, lon, most) in new (string, double, double, double)[]
{
    ("north Crimea", 45.80, 33.81, .01), ("Kherson", 46.6, 32.6, .01), ("Odesa", 46.48, 30.7, .01), ("Zaporizhzhia", 47.5, 35.0, .01), ("Rostov", 47.2, 39.7, .01),
    ("Kazakh steppe", 50.3, 68.0, .01), ("Lincoln", 40.8, -96.7, .02), ("Pergamino", -33.89, -60.57, .02),
})
{
    var (a, b2) = Trees(lat, lon);
    Console.WriteLine($"Trees {name,-14} per chunk: rules 1 {a:F3} (one in {1 / a:F0} chunks), rules 2 {b2:F4} (one in {1 / b2:F0})");
    Check(b2 <= most, $"{name}: open grassland keeps at most a tree in {1 / most:F0} chunks (rules 2: {b2:F4} a chunk, rules 1 {a:F3})");
}
// groves: the forest-steppe, aspen parkland and the prairie's oak edge keep theirs
foreach (var (name, lat, lon) in new (string, double, double)[] { ("Kursk", 51.73, 36.19), ("Winnipeg", 49.9, -97.14), ("Des Moines", 41.59, -93.6) })
{
    var (a, b2) = Trees(lat, lon);
    Console.WriteLine($"Trees {name,-14} per chunk: rules 1 {a:F3}, rules 2 {b2:F3}");
    Check(b2 >= .3 && Math.Abs(b2 - a) <= .05 * a, $"{name}: groves stay (rules 2: {b2:F3} trees a chunk, rules 1 {a:F3})");
}
// a forest is untouched
foreach (var (name, lat, lon) in new (string, double, double)[] { ("Kassel", 51.31, 9.48), ("Riga", 56.95, 24.1), ("Columbus", 39.96, -83.0) })
{
    var (a, b2) = Trees(lat, lon);
    Check(Math.Abs(b2 - a) <= 1e-9, $"{name}: forest trees unchanged ({a:F2} a chunk)");
}

Console.WriteLine($"ZoneTests: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
