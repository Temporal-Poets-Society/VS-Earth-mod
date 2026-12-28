using EarthMap.Core;
using EarthMap.Tests;
using System.Text.Json;
using static EarthMap.Core.RegionalPlantCatalog;

string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
string rulesJson = File.ReadAllText(Path.Combine(root, "assets/earth/config/regionalplants.json"));
string regionsJson = File.ReadAllText(Path.Combine(root, "assets/earth/config/treeregions.json"));
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
var file = JsonSerializer.Deserialize<RuleFile>(rulesJson, options);
string[] providers = file.Providers.Select(p => p.Id).ToArray();
var geography = new BotanicalRegions(regionsJson);
var all = new RegionalPlantCatalog(rulesJson, geography, providers);
var none = new RegionalPlantCatalog(rulesJson, geography, Array.Empty<string>());
int passed = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }
void Throws(Action a, string msg) { try { a(); } catch (ArgumentException) { passed++; return; } throw new Exception("FAIL (no exception): " + msg); }

const string Cape = "floralzonescaperegion:", Med = "floralzonesmediterraneanregion:", Nz = "floralzonesneozeylandicregion:",
    Boreal = "floralzonescircumborealregion:", Cosmo = "floralzonescosmopolitanregion:";
bool Allowed(string code, double lat, double lon) => all.Allows(code, lat, lon);
PlantGate Gate(string[] codes, out GateKind kind, bool water = false) => all.CreateGate(codes, water, out kind);

// ---------------------------------------------------------------- catalogue build and parse
Check(file.Providers.Length == 8, "Eight reviewed Floral Zones packs");
Check(all.Providers.Count == 8 && none.Providers.Count == 0, "Installed-provider filter");
Check(none.Rules.Count == 0 && none.Find(Cape + "flower-amaryllisbelladonna-free") == null, "Absent packs cannot activate rules");
Check(none.CreateGate(new[] { Cape + "flower-amaryllisbelladonna-free" }, false, out var noneKind) == null && noneKind == GateKind.Vanilla, "Absent pack is vanilla");
Check(all.Rules.Count == file.Rules.Length, "All rules of installed packs loaded");
Check(geography.Count == 369, "WGSRPD level 3 has 369 botanical countries");
Throws(() => new RegionalPlantCatalog(rulesJson.Replace("\"version\": 1", "\"version\": 2"), geography, providers), "Unsupported version rejected");
Throws(() => new RegionalPlantCatalog(rulesJson.Replace("\"regions\":[\"CPP\"]", "\"regions\":[\"XXX\"]"), geography, providers), "Unknown region code rejected");
var firstCode = file.Rules[0].Codes[0];
Throws(() => new RegionalPlantCatalog(rulesJson.Replace("\"codes\":[\"" + file.Rules[1].Codes[0] + "\"", "\"codes\":[\"" + firstCode + "\""), geography, providers), "Conflicting code rejected");
Throws(() => new BotanicalRegions("{\"version\":2,\"regions\":[]}"), "Unsupported boundaries rejected");

// ---------------------------------------------------------------- the game's reeds (ReedChecks.cs)
passed += ReedChecks.Run(root, geography);
// ---------------------------------------------------------------- plants of poor ground (EA-0357): the game's own limits of fertility in
// its plant files, and the fertility of its soils
bool WantsPoor(float limit, string code = "game:flower-heather-free") => PoorGround.Wants(limit, code);
Check(WantsPoor(.4f) && WantsPoor(.5f, "game:fruitingbush-wild-blueberry-free") && !WantsPoor(.55f) && !WantsPoor(1), "heather (0.4) and bilberry (0.5) want poor ground, others none");
Check(!WantsPoor(.4f, "game:flower-horsetail-free") && PoorGround.MeantBy(.4f), "horsetail loses its limit of climate, but grows on any soil");
foreach (string poor in new[] { "floralzonesmediterraneanregion:flower-ulexeuropaeus-free", "floralzonescircumborealregion:fern-cetrariaislandica" })
{
    Check(PoorGround.Wants(1, poor, 2) && !PoorGround.Wants(1, poor, 1) && !PoorGround.Wants(1, poor), "EA-0489: " + poor + " wants poor ground under plant limit rules 2, and grows anywhere in worlds made before");
    Check(all.Inventory.Any(e => e.Codes.Contains(poor)), "EA-0489: " + poor + " is a plant of the catalogue, by this very code");
}
var soilSites = SoilSiteGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets", "earth", "config", "soil-site.bin")));
foreach (var (place, lat, lon, sour) in new[] { ("Galicia", 43.0, -8.5, true), ("the Campine", 51.2, 5.3, true), ("the Veluwe", 52.2, 5.8, true), ("Wales", 52.6, -3.8, true), ("Norway's heaths", 61.3, 8.8, true),
    ("Flanders' plain", 51.05, 3.45, false), ("the Lee valley", 51.61, -.035, false), ("south of Paris", 47.5, 2.0, false), ("the Kentish chalk", 51.2, .7, false), ("Ukraine's black earth", 48.0, 35.0, false) })
    Check(PoorGround.Sour(soilSites.Value(SoilSiteGrid.Ph, lat, lon)) == sour, $"EA-0489: {place} has {(sour ? "sour" : "no sour")} soil (pH {soilSites.Value(SoilSiteGrid.Ph, lat, lon):0.0})");
Check(!PoorGround.Sour(double.NaN) && !PoorGround.Sour(0) && !PoorGround.SourWillDo("game:flower-heather-free") && PoorGround.SourWillDo("floralzonesmediterraneanregion:flower-ulexeuropaeus-free"), "EA-0489: no pH is not sour, and heather asks the soil block alone, as in worlds made before");
Check(!PoorGround.Wants(1, "floralzonescircumborealregion:flower-trifoliumpratense-free", 2) && PoorGround.Wants(.4f, "game:flower-heather-free", 2) && RegionalPlantCatalog.LimitRulesVersion == 2, "EA-0489: red clover grows on any soil, and heather asks as before");
Check(new[] { 200, 250, 300 }.All(PoorGround.TooRich) && !new[] { 0, 50, 100, 120, 150 }.Any(PoorGround.TooRich), "medium soil and better is too good for them, low soil, forest floor, peat and sand are not");

// ---------------------------------------------------------------- inventory coverage
var inventory = all.Inventory;
int species = inventory.Count(e => e.Basis == "species"), packRegion = inventory.Count(e => e.Basis == "packRegion"), climate = inventory.Count(e => e.Basis == "climateOnly");
Check(inventory.Count == 275, "Inventory has the reviewed 275 pack block patches (" + inventory.Count + ")");
Check(species + packRegion + climate == inventory.Count, "Every patch has a basis");
Check(species == 246 && packRegion == 10 && climate == 19, $"Coverage changed: {species}/{packRegion}/{climate}");
Check(inventory.Count(e => e.Basis == "climateOnly" && e.File == "crop.json") == 14, "All 14 wild-crop patches stay climate-only");
foreach (var e in inventory)
{
    foreach (string code in e.Codes) Check(all.Find(code) != null, "Inventory code without a rule: " + code);
    var gate = Gate(e.Codes, out var kind);
    var expected = e.Basis == "climateOnly" ? GateKind.ClimateOnly : GateKind.Gated;
    Check(kind == expected, $"{e.Provider}/{e.File}#{e.Index} resolves to {kind}, expected {expected}");
    Check((gate != null) == (kind == GateKind.Gated), "Gate exists exactly for gated patches");
    Check(e.Rules.All(id => all.Rules.Any(r => r.Id == id)), "Inventory rule ids exist");
}
foreach (var r in all.Rules)
{
    Check(r.ClimateOnly || r.Regions.Length > 0, r.Id + " has regions");
    Check(r.Basis != "species" || (r.TaxonIds.Length > 0 && r.Taxa.Length > 0), r.Id + " species rule has a WCVP taxon");
}
Check(inventory.Where(e => e.Provider.EndsWith("cosmopolitanregion")).All(e => e.Basis != "packRegion"), "Cosmopolitan pack has no pack-region fallback");

// ---------------------------------------------------------------- forest limits set right by hand (EA-0348)
string Forest(string token) => all.Rules.Single(r => r.Codes[0].Contains(token)).Forest;
foreach (string token in new[] { "solanumellipticum", "eucalyptussocialis" }) Check(Forest(token) == RegionalPlantCatalog.Rule.OpenLand, token + " needs no trees round it");
foreach (string token in new[] { "cycasrevoluta" }) Check(Forest(token) == RegionalPlantCatalog.Rule.ClosedForest, token + " stands in any forest");
Check(all.Rules.Count(r => r.Forest != null) == 3 && all.Rules.All(r => (r.Forest == null) == (r.ForestWhy == null)), "three plants, each with its reason");
string bushTomato = all.Rules.Single(r => r.Id.EndsWith("/solanumellipticum")).Codes[0], other = all.Rules.First(r => r.Forest == null && !r.ClimateOnly).Codes[0];
Check(Gate(new[] { bushTomato }, out _).Forest(RegionalPlantCatalog.Rule.OpenLand) && !Gate(new[] { bushTomato, other }, out _).Forest(RegionalPlantCatalog.Rule.OpenLand), "a patch is freed only when each of its plants is");
foreach (string wrong in new[] { "\"forest\":\"sparse\",\"forestWhy\"", "\"forest\":\"open\",\"why\"" })
    Throws(() => new RegionalPlantCatalog(rulesJson.Replace("\"forest\":\"open\",\"forestWhy\"", wrong), geography, providers), "an unknown forest, or one without its reason, is refused");

// ---------------------------------------------------------------- native ranges
(double, double) capeTown = (-33.9, 18.4), santiago = (-33.45, -70.67), losAngeles = (34.05, -118.25), sydney = (-33.87, 151.2),
    perth = (-31.95, 115.86), athens = (37.98, 23.73), hobart = (-42.88, 147.33), wellington = (-41.29, 174.78),
    christchurch = (-43.53, 172.64), auckland = (-36.85, 174.76), helsinki = (60.17, 24.94), patagonia = (-50.3, -72.3);
string belladonna = Cape + "flower-amaryllisbelladonna-free";
Check(Allowed(belladonna, capeTown.Item1, capeTown.Item2), "Cape belladonna lily at Cape Town");
foreach (var p in new[] { santiago, losAngeles, sydney, perth })
    Check(!Allowed(belladonna, p.Item1, p.Item2), $"Cape belladonna lily blocked at {p}");
var capeRules = all.Rules.Where(r => r.Provider == "floralzonescaperegion").ToArray();
Check(capeRules.All(r => r.Regions.Contains("CPP")), "Every Cape pack plant is native in the Cape Provinces");
Check(capeRules.All(r => !all.Allows(r.Codes[0], santiago.Item1, santiago.Item2) && !all.Allows(r.Codes[0], losAngeles.Item1, losAngeles.Item2)
    && !all.Allows(r.Codes[0], perth.Item1, perth.Item2)), "No Cape pack plant in other Mediterranean-climate regions");

string broom = Med + "tallplant-spartiumjunceum-land-normal-free";
Check(Allowed(broom, athens.Item1, athens.Item2), "Spanish broom native in Greece");
Check(!Allowed(broom, losAngeles.Item1, losAngeles.Item2), "Spanish broom (invasive in California) not native there");
foreach (var r in all.Rules.Where(r => r.Provider == "floralzonesmediterraneanregion" && !r.ClimateOnly))
{
    if (r.Regions.Contains("GRC")) Check(all.Allows(r.Codes[0], athens.Item1, athens.Item2), r.Id + " allowed in Greece");
    Check(all.Allows(r.Codes[0], losAngeles.Item1, losAngeles.Item2) == r.Regions.Contains("CAL"), r.Id + " in California only if WCVP-native");
}
string flax = Nz + "tallplant-phormiumtenax-land-normal-free";
Check(Allowed(flax, wellington.Item1, wellington.Item2), "NZ flax in Wellington");
Check(!Allowed(flax, hobart.Item1, hobart.Item2), "NZ flax blocked in Tasmania");
string taramea = Nz + "flower-aciphyllaaurea-free";
Check(Allowed(taramea, christchurch.Item1, christchurch.Item2) && !Allowed(taramea, auckland.Item1, auckland.Item2), "South Island endemic stays on the South Island");
Check(all.Rules.Where(r => r.Provider == "floralzonesneozeylandicregion" && !r.ClimateOnly && !r.Regions.Contains("TAS"))
    .All(r => !all.Allows(r.Codes[0], hobart.Item1, hobart.Item2)), "No NZ endemic in Tasmania");
string sundew = Nz + "flower-droserabinata-free";
Check(Allowed(sundew, hobart.Item1, hobart.Item2), "Forked sundew is WCVP-native in Tasmania too (species range beats pack label)");
string dietes = Nz + "flower-dietesrobinsoniana-free";
Check(Allowed(dietes, -31.55, 159.08) && !Allowed(dietes, wellington.Item1, wellington.Item2), "Lord Howe endemic only on Lord Howe (NFK)");
string lichen = Boreal + "fern-cetrariaislandica";
Check(Allowed(lichen, helsinki.Item1, helsinki.Item2) && !Allowed(lichen, patagonia.Item1, patagonia.Item2), "Pack-region fallback (Circumboreal)");
Check(all.Find(lichen).Basis == "packRegion", "Non-vascular lichen uses the pack region");
string daylily = Boreal + "flower-hemerocallislilioasphodelus-free";
Check(!Allowed(daylily, 45, -75), "Lemon daylily (Eurasian) not native in North America despite the Circumboreal label");
string maize = Cosmo + "crop-zeamays-4";
Check(Allowed(maize, helsinki.Item1, helsinki.Item2) && Gate(new[] { maize }, out var maizeKind) == null && maizeKind == GateKind.ClimateOnly, "Wild crops stay climate-only");
Check(Gate(new[] { Cosmo + "flower-cladoniarangiferina-free" }, out var lichenKind) == null && lichenKind == GateKind.ClimateOnly, "Cosmopolitan lichen without range is climate-only");
string vanilla = Cosmo + "fruitingbush-wild-vanillaplanifolia-free";
Check(Allowed(vanilla, 17.0, -92.0) && !Allowed(vanilla, -18.9, 47.5), "Wild vanilla native in Mexico, introduced in Madagascar");

// ---------------------------------------------------------------- open water, aquatic and marine plants
string wrack = Boreal + "aquaticplant-ascophyllumnodosum";
var wrackGate = Gate(new[] { wrack }, out var wrackKind, water: true);
Check(wrackKind == GateKind.Gated && wrackGate.Water, "Seaweed gate uses the open-water lookup");
int maine = all.RegionAt(43.55, -69.55, true), alaska = all.RegionAt(59.3, -152.4, true), norway = all.RegionAt(60.6, 4.4, true);
Check(geography.Code(maine) == "MAI" && wrackGate.Allows(maine), "Egg wrack offshore Maine (nearest country)");
Check(wrackGate.Allows(norway), "Egg wrack off western Norway");
Check(alaska >= 0 && !wrackGate.Allows(alaska), "No North Atlantic seaweed in the Gulf of Alaska");
Check(all.RegionAt(0, -140, true) == -1, "Mid-Pacific has no nearest country within the search radius");
Check(all.RegionAt(43.55, -69.55, false) == -1 || geography.Code(all.RegionAt(43.55, -69.55, false)) == "MAI", "Land lookup does not search far offshore");

// ---------------------------------------------------------------- unknown and mixed patches keep vanilla rules
Check(Gate(new[] { "game:flower-cornflower-free" }, out var vk) == null && vk == GateKind.Vanilla, "Vanilla patch untouched");
Check(Gate(new[] { Cape + "flower-notreviewed-free" }, out var uk) == null && uk == GateKind.Unknown, "Unreviewed pack code keeps climate rules");
Check(Gate(new[] { belladonna, "game:flower-cornflower-free" }, out var mk) == null && mk == GateKind.Unknown, "Mixed patch keeps climate rules");
Check(Gate(new[] { belladonna, maize }, out var ck) == null && ck == GateKind.ClimateOnly, "Climate-only species keeps the whole patch climate-only");
Check(all.Find(belladonna.ToUpperInvariant()) != null, "Asset codes are case-insensitive");
var union = Gate(new[] { belladonna, flax }, out _);
Check(union.Allows(all.RegionAt(capeTown.Item1, capeTown.Item2, false)) && union.Allows(all.RegionAt(wellington.Item1, wellington.Item2, false)), "Multi-species patch uses the union of ranges");
Check(!new PlantGate(Array.Empty<PlantRange>(), false, Array.Empty<Rule>()).Allows(-1) && !union.Allows(-1) && !union.Allows(100000), "Outside Earth / unmapped is never allowed");

// ---------------------------------------------------------------- geography parity with the tree catalogue
var trees = new BotanicalRegions(regionsJson);
var rnd = new Random(1234);
int mismatches = 0, samples = 40000, land = 0;
for (int i = 0; i < samples; i++)
{
    double lat = rnd.NextDouble() * 170 - 85, lon = rnd.NextDouble() * 360 - 180;
    string expected = trees.CodeAt(lat, lon);
    int got = geography.Find(lat, lon);
    if (got >= 0) land++;
    if (expected != geography.Code(got)) mismatches++;
}
Check(mismatches == 0, $"Region lookup differs from BotanicalRegions at {mismatches} of {samples} points");
Check(geography.Find(-17.8, 178) == geography.Find(-17.8, 538), "Wrapped longitude identical");
Check(geography.Find(double.NaN, 0) == -1 && geography.Find(95, 0) == -1, "Invalid latitude excluded");
var geo = new EarthGeometry { RingStart = 25600, RingLength = 204800, Wraps = true, Gutter = 1024, EquatorZ = 51200, BlocksPerDegreeZ = 500, SeamLon0 = -168 };
foreach (var p in new[] { capeTown, wellington, athens, (57.0, 25.0) })
{
    geo.FromGeo(p.Item1, p.Item2, out double x, out double z);
    var g = geo.ToGeo(x + geo.RingLength, z);
    Check(geography.Find(p.Item1, p.Item2) == geography.Find(g.Lat, g.Lon), "Earth seam preserves the botanical country");
}

// ---------------------------------------------------------------- performance and allocations
var landPoints = new List<(double, double)>();
while (landPoints.Count < 20000)
{
    double lat = rnd.NextDouble() * 140 - 60, lon = rnd.NextDouble() * 360 - 180;
    if (geography.Find(lat, lon) >= 0) landPoints.Add((lat, lon));
}
var gates = all.Rules.Where(r => !r.ClimateOnly).Select(r => Gate(r.Codes, out _)).ToArray();
var landArray = landPoints.ToArray();
// The limits are in steps of Measure's reference, timed in turn with the lookups, not in time: a busy PC slows both alike.
// Seen in 32 runs on 23 December 2026, half of them on a busy PC: land 16-28, shore 60-99, sea 809-1253, open water 562-879,
// gate 0.53-0.77. Twice the least is well over each limit: a lookup that does two places in place of one fails. A second
// lookup at the same place costs only 1.3 to 1.5 times as much (all of it is in the cache by then) and can pass.
const double LandSteps = 28, ShoreSteps = 100, SeaLandSteps = 1450, SeaWaterSteps = 1000, GateSteps = 0.9;
// (few places, asked again and again: their outlines stay in the processor's cache, whose size differs from core to core)
const int Few = 400;
int keep = 0;
(double Steps, double Micros, long Bytes) Lookup((double, double)[] points, int count, bool water, double limit)
{
    var few = points[..Few];
    var (steps, micros) = Measure.Cost(() => keep += Bench.Lookup(all, gates, few, count, water), count, limit);
    // (the memory over every place: an allocation may need a rare one)
    return (steps, micros, Measure.LeastBytes(() => keep += Bench.Lookup(all, gates, points, points.Length, water)));
}
var cold = Lookup(landArray, Few * 10, false, LandSteps);
Check(cold.Bytes == 0, $"Uncached lookup allocates {cold.Bytes} bytes");
Check(cold.Steps < LandSteps, $"Uncached land lookup {cold.Steps:F0} steps ({cold.Micros:F3} µs), limit {LandSteps}");
// (the measure itself: one small object in 10,000 calls is found)
object kept = null;
Check(Measure.LeastBytes(() => { for (int i = 0; i < 10000; i++) if (i == 5000) kept = new object(); }) > 0 && kept != null, "An allocation in one of 10,000 calls is seen");
// Hot path as used per patch attempt: gate bit test after the per-chunk region cache.
int cachedRegion = all.RegionAt(capeTown.Item1, capeTown.Item2, false);
void Gates() => keep += Bench.Cached(gates, cachedRegion, 1_000_000);
var hot = Measure.Cost(Gates, 1_000_000, GateSteps);
long hotBytes = Measure.LeastBytes(Gates);
Check(hotBytes == 0 && hot.Steps < GateSteps, $"Cached gate test {hot.Steps:F2} steps ({hot.Micros * 1000:F1} ns), limit {GateSteps}, {hotBytes} bytes");
var seaPoints = new List<(double, double)>();
while (seaPoints.Count < 2000)
{
    double lat = rnd.NextDouble() * 140 - 70, lon = rnd.NextDouble() * 360 - 180;
    if (geography.Find(lat, lon) < 0) seaPoints.Add((lat, lon));
}
var seaArray = seaPoints.ToArray();
// Shore points just outside the polygons resolved by the bounded coastal allowance: the slowest land lookups.
var shore = new List<(double, double)>();
while (shore.Count < 2000)
{
    double lat = rnd.NextDouble() * 140 - 60, lon = rnd.NextDouble() * 360 - 180;
    int inside = geography.Find(lat, lon, false);
    if (inside >= 0)
    {
        // walk outwards from a land point until it leaves the polygons
        for (double step = .01; step < .08; step += .01)
            if (geography.Find(lat, lon + step, false) < 0) { if (geography.Find(lat, lon + step) >= 0) shore.Add((lat, lon + step)); break; }
    }
}
var shoreArray = shore.ToArray();
var shoreCost = Lookup(shoreArray, Few * 4, false, ShoreSteps);
Check(shoreCost.Bytes == 0 && shoreCost.Steps < ShoreSteps, $"Shore lookup {shoreCost.Steps:F0} steps ({shoreCost.Micros:F2} µs), limit {ShoreSteps}, {shoreCost.Bytes} bytes");
var seaLand = Lookup(seaArray, Few, false, SeaLandSteps);
Check(seaLand.Bytes == 0 && seaLand.Steps < SeaLandSteps, $"Open-sea land lookup {seaLand.Steps:F0} steps ({seaLand.Micros:F2} µs), limit {SeaLandSteps}, {seaLand.Bytes} bytes");
var sea = Lookup(seaArray, Few, true, SeaWaterSteps);
int nearHits = seaArray.Count(p => all.RegionAt(p.Item1, p.Item2, true) >= 0);
Check(sea.Bytes == 0, $"Open-water lookup allocates {sea.Bytes} bytes");
Check(sea.Steps < SeaWaterSteps, $"Open-water lookup {sea.Steps:F0} steps ({sea.Micros:F1} µs) per chunk, limit {SeaWaterSteps}");
GC.KeepAlive(keep);

// ---------------------------------------------------------------- thread safety
int capeRegion = all.RegionAt(capeTown.Item1, capeTown.Item2, false);
var capeGate = Gate(new[] { belladonna }, out _);
Parallel.For(0, 200000, i =>
{
    if (all.RegionAt(capeTown.Item1, capeTown.Item2, false) != capeRegion || !capeGate.Allows(capeRegion)) throw new Exception("Concurrent lookup");
    var p = landPoints[i % landPoints.Count];
    if (all.RegionAt(p.Item1, p.Item2, false) != geography.Find(p.Item1, p.Item2)) throw new Exception("Concurrent lookup mismatch");
});
passed++;

Console.WriteLine($"PASS {passed} regional plant checks.");
Console.WriteLine($"Coverage: {inventory.Count} pack patches; by species range {species} ({100.0 * species / inventory.Count:F1}%), by pack region {packRegion} ({100.0 * packRegion / inventory.Count:F1}%), climate-only {climate} ({100.0 * climate / inventory.Count:F1}%; {inventory.Count(e => e.Basis == "climateOnly" && e.File == "crop.json")} wild crops), unmapped 0.");
Console.WriteLine($"Rules {all.Rules.Count}; region parity with BotanicalRegions on {samples} random points ({land} on land): {mismatches} differences.");
Console.WriteLine($"Perf: uncached land lookup + gate {cold.Steps:F0} steps, {cold.Micros:F3} µs (shore points {shoreCost.Steps:F0}, {shoreCost.Micros:F2} µs; open sea {seaLand.Steps:F0}, {seaLand.Micros:F2} µs), cached gate test {hot.Steps:F2}, {hot.Micros * 1000:F1} ns, " +
    $"aquatic nearest-country lookup in open water {sea.Steps:F0}, {sea.Micros:F1} µs ({nearHits}/{seaPoints.Count} sea points within {WaterSearchDegrees}°); 0 bytes allocated.");

static class Bench
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public static int Lookup(RegionalPlantCatalog catalog, PlantGate[] gates, (double, double)[] points, int count, bool water)
    {
        int allowed = 0;
        for (int i = 0; i < count; i++)
        {
            var p = points[i % points.Length];
            if (gates[i % gates.Length].Allows(catalog.RegionAt(p.Item1, p.Item2, water))) allowed++;
        }
        return allowed;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public static int Cached(PlantGate[] gates, int region, int count)
    {
        int allowed = 0;
        for (int i = 0; i < count; i++) if (gates[i % gates.Length].Allows(region)) allowed++;
        return allowed;
    }
}
