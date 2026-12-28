using EarthMap.Core;
using System.Globalization;

// Where every species lives (src/Ranges, decision 0124), measured with the game's own code over the whole world:
//     dotnet run -c Release --project tests/RangesTests -- . [--report <file.tsv>]
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
string Config(string name) => File.ReadAllText(Path.Combine(root, "assets/earth/config", name));
int passed = 0;
var failed = new List<string>();
void Check(bool ok, string what) { if (ok) passed++; else { failed.Add(what); Console.WriteLine("FAIL: " + what); } }

byte[] file = File.ReadAllBytes(Path.Combine(root, "assets/earth/config/ranges.bin"));
var ranges = new SpeciesRanges(file);
byte[] flipped = (byte[])file.Clone();
flipped[file.Length - 5000] ^= 1;   // inside one species' values
foreach (var broken in new[] { file[..(file.Length / 2)], file[..20], new byte[100], [.. file, 0], flipped })
{
    bool refused = false;
    try { new SpeciesRanges(broken); } catch (FormatException) { refused = true; } catch (InvalidDataException) { refused = true; } catch (EndOfStreamException) { refused = true; }
    Check(refused, "a file that isn't whole is refused");
}
Check(ReferenceEquals(SpeciesRanges.Shared(file), SpeciesRanges.Shared((byte[])file.Clone())), "the same file is read once");

var data = EarthData.LoadFromFolder(root, true);
data.SetClimateFix(true); data.SetFineTemperature(true); data.SetPaleo1318(true); data.SetFineRain(true); data.SetPenmanAridity(true);
data.SetSummits(true); data.SetGlaciers(true); data.SetLakeOverlay(true); data.SetShoreOverlay(true);
foreach (string error in new[] { data.FineTemperatureError, data.Paleo1318Error, data.FineRainError, data.PenmanError, data.WeatherError })
    if (error != null) throw new Exception("not a new world's climate: " + error);
var geography = BotanicalRegions.Shared(Config("treeregions.json"));
var placement = new PlacementCatalogue(Config("placement.json"), geography, ranges);
var plantRules = Config("regionalplants.json");
var packs = System.Text.Json.JsonDocument.Parse(plantRules).RootElement.GetProperty("providers").EnumerateArray().Select(p => p.GetProperty("id").GetString()).ToArray();
var plants = new RegionalPlantCatalog(plantRules, geography, packs, ranges);
var treeRules = Config("regionaltrees.json");
var trees = new RegionalTreeCatalog(treeRules, Config("treeregions.json"),
    System.Text.Json.JsonDocument.Parse(treeRules).RootElement.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("provider").GetString()).Distinct().ToArray(), ranges);
var vanilla = new VanillaFaunaRanges(Config("fauna-vanilla.json"), geography, living: ranges);
var faunaRules = Config("fauna-species.json");
var fauna = new RegionalFaunaCatalog(faunaRules, Config("treeregions.json"), RegionalFaunaCatalog.ProviderIds(faunaRules), RegionalFaunaCatalog.Profile1318, ranges);
var alive = PlacementCatalogue.ReadAliveIn1318(Config("placement.json"));

// ---------------------------------------------------------------- every species has its range
// the islands these live on are smaller than the 0.1 degree grid: their lists hold
string[] islands = ["animal/hypotaenidiasylvestris", "animal/porphyrioalbus", "plant/floralzonesneozeylandicregion/dietesrobinsoniana",
    "tree/game:araucariaheterophylla", "tree/game:araucariaheterophyllalarge"];
var wanted = placement.Taxa.Select(t => PlacementCatalogue.RangeKey + t.Id)
    .Concat(plants.Rules.Where(r => !r.ClimateOnly).Select(r => PlacementCatalogue.RangeKey + r.Id))
    .Concat(trees.Rules.Where(r => !r.Cultivated).Select(RegionalTreeCatalog.KeyOf))
    .Concat(vanilla.Keys.Where(vanilla.Decides).Select(vanilla.RangeKeyOf))
    .Concat(fauna.Rules.Where(r => r.OnLand && !r.Quarantined && (!r.Extinct || alive.Contains(r.Taxon))).Select(r => r.RangeKey)).ToHashSet();
Check(wanted.Except(ranges.Keys).Except(islands).ToArray() is { Length: 0 } none, "every species has a range: " + string.Join(", ", wanted.Except(ranges.Keys).Except(islands)));
Check(fauna.Rules.Select(r => r.KindKey).Distinct().Count() == fauna.Rules.Count && fauna.Rules.All(r => r.RangeKey != null) && vanilla.Keys.All(k => vanilla.RangeKeyOf(k) != null),
    "every animal is a kind of its own and has a species");
// The species (tools/animals.json) decides which map an animal has, so it must be the one its scientific name says; a remark in brackets aside. Where not, why:
var ownSpecies = new Dictionary<string, string>
{
    ["game:goat-angora"] = "capra-hircus-angora", ["game:goat-nubian"] = "capra-hircus-nubian",         // breeds people keep in lands of their own; the name is the wild goat's
    ["game:goat-sirohi"] = "capra-hircus-sirohi", ["game:goat-valais"] = "capra-hircus-valais",
    ["capreolinae:rangifertarandus"] = "rangifer-tarandus-tarandus",                                    // the Eurasian reindeer: the pack has America's as animals of their own
    ["feverstonewilds:ostrich"] = "struthio", ["feverstonewilds:eel-saltwater"] = "congridae-muraenidae",  // two species, and two families, in one animal
    ["feverstonewilds:stingray-freshwater"] = "potamotrygonidae",                                       // with the few river rays of another family
    ["feverstonewilds:shark-freshwater"] = "carcharhinus-leucas-rivers",                                // the bull shark again, in its rivers alone
};
var strangers = new List<string>();
var listed = new HashSet<string>();
foreach (string file1 in new[] { "fauna-vanilla.json", "fauna-species.json" })
    foreach (var e in System.Text.Json.JsonDocument.Parse(Config(file1)).RootElement.GetProperty("entries").EnumerateArray())
    {
        string Of(string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
        string animal = Of("provider") is { } mod ? mod + ":" + string.Join('-', e.GetProperty("tokens").EnumerateArray().Select(t => t.GetString())) : "game:" + Of("family") + (Of("type") is { } type ? "-" + type : "");
        string byName = Of("taxon").Split(" (")[0].ToLowerInvariant().Replace(' ', '-');
        listed.Add(animal);
        if (Of("species") != ownSpecies.GetValueOrDefault(animal, byName)) strangers.Add($"{animal} is {Of("taxon")}, not {Of("species")}");
    }
Check(strangers.Count == 0 && listed.Count == vanilla.Keys.Count() + fauna.Rules.Count, $"every animal has the map of its own species ({listed.Count} animals): " + string.Join("; ", strangers));
Check(ownSpecies.Keys.All(listed.Contains), "no exception for an animal that is gone");
// (one map for a species, whoever brings it)
Check(vanilla.RangeKeyOf("cat-lion") == "animal/panthera-leo" && fauna.Rules.Single(r => r.Provider == "pantherinae" && r.Tokens[0] == "leo").RangeKey == "animal/panthera-leo",
    "the game's lion and Pantherinae's are one species with one map");
// the trees of our own tree mod (SU-0019), by species; a map of theirs alone is no species of Earth's catalogues
var ourTrees = new[] { "tree-maps.json", "bush-maps.json" }.SelectMany(list => OwnTreeChecks.Maps(Config(list)).Values).Except(wanted).ToHashSet();
Check(ranges.Keys.Except(wanted).Except(ourTrees).ToArray() is { Length: 0 }, "no range without a species: " + string.Join(", ", ranges.Keys.Except(wanted).Except(ourTrees)));
foreach (string kind in new[] { "tree", "bush" }) OwnTreeChecks.Run(kind, root, Config, data, ranges, wanted, Check);

// ---------------------------------------------------------------- what each is told of a place (src/Species)
SpeciesChecks.Run(root, Config, data, ranges, placement, plants, trees, vanilla, fauna, alive, ourTrees, Check);

// ---------------------------------------------------------------- where each lives, as the game asks
LivingPlace At(double lat, double lon) => ranges.PlaceAt(data, lat, lon);
double Suits(string key, double lat, double lon, double height = double.NaN, double watered = 0)
{
    double lapse = ClimateSampler.Lapse(double.IsNaN(height) ? Math.Max(0, data.ElevBilinear(lat, lon)) : height);
    return ranges.Find(key).Suits(At(lat, lon), lapse, watered, false);
}
void Lives(string key, params (double Lat, double Lon, string Where)[] places)
{ foreach (var (lat, lon, where) in places) Check(Suits(key, lat, lon) > .5, $"{key} lives in {where} ({Suits(key, lat, lon):0.00})"); }
void NotIn(string key, params (double Lat, double Lon, string Where)[] places)
{ foreach (var (lat, lon, where) in places) Check(Suits(key, lat, lon) < .05, $"{key} does not live in {where} ({Suits(key, lat, lon):0.00})"); }
var (latvia, lapland, kazakh, sahara, serengeti, congo, sichuan, andalusia, texas, siberia, cape, karoo) = ((56.9, 25.5, "Latvia"), (68.5, 25.0, "Lapland"), (49.5, 68.0, "the Kazakh steppe"),
    (24.0, 10.0, "the Sahara"), (-2.5, 34.9, "the Serengeti"), (0.5, 23.0, "the Congo forest"), (30.8, 103.3, "western Sichuan"), (37.6, -5.0, "Andalusia"), (31.0, -100.0, "Texas"),
    (67.0, 100.0, "Siberia's taiga"), (-34.0, 19.2, "the Cape's fynbos"), (-31.5, 23.0, "the Karoo"));
Lives("animal/alces-alces", latvia, lapland, siberia); NotIn("animal/alces-alces", kazakh, sahara, andalusia, texas);
Lives("animal/canis-lupus", latvia, kazakh, siberia, andalusia); NotIn("animal/canis-lupus", serengeti, congo, cape);
Lives("animal/panthera-leo", serengeti); NotIn("animal/panthera-leo", latvia, congo, sahara, texas);
// what people took from an animal, at any time, is its own again (the author, 15 December 2026); what it never reached is not
Lives("animal/panthera-leo", (37.4, 22.1, "the Peloponnese"), (47.0, 19.5, "Hungary"), (46.6, 32.6, "Kherson"), (36.5, 9.5, "Tunisia")); NotIn("animal/panthera-leo", (40.0, -5.0, "Spain"), (27.0, 28.0, "Egypt's western desert"));
Lives("animal/ursus-arctos", (52.0, -1.0, "England"), (53.0, -8.0, "Ireland"), (52.2, 5.8, "the Netherlands")); NotIn("animal/panthera-pardus", (37.4, 22.1, "the Peloponnese"));
Lives("animal/lynx-lynx", (52.0, -1.0, "England")); NotIn("animal/lynx-lynx", (53.0, -8.0, "Ireland"));
Lives("animal/loxodonta-africana", (36.5, 9.5, "Tunisia")); NotIn("animal/loxodonta-africana", sahara, (30.8, 31.0, "the Nile delta"));
Lives("animal/elephas-maximus", (28.0, 112.0, "Hunan"), (31.0, 73.0, "the Punjab")); NotIn("animal/elephas-maximus", (33.3, 44.4, "Baghdad"), (36.0, 117.0, "Shandong"));
NotIn("animal/ailuropoda-melanoleuca", (24.5, 117.5, "Fujian")); NotIn("animal/ovibos-moschatus", (72.0, 100.0, "Taymyr"));
Lives("animal/ursus-maritimus", (71.2, -179.6, "Wrangel Island")); NotIn("animal/ursus-maritimus", latvia, siberia, texas);
NotIn("plant/floralzonescaperegion/proteacynaroides", karoo, serengeti, latvia); Lives("plant/floralzonescaperegion/proteacynaroides", cape);
Lives("plant/olea-europaea", andalusia); NotIn("plant/olea-europaea", latvia, sahara, (46.8, 9.8, "the high Alps"), congo);
Lives("tree/game:scotspine", latvia, siberia.Item1 > 60 ? (56.5, 93.0, "Krasnoyarsk") : latvia); NotIn("tree/game:scotspine", sahara, texas, congo);
// the author's examples (EA-0347): a country's list reached far into land that has nothing of the kind
NotIn("plant/olea-europaea", (27.0, 1.0, "southern Algeria"), (28.5, -9.0, "the Moroccan Sahara"));
// its frost limit and its real map: Tuscany's olives, none on France's Atlantic coast where its list reaches
Lives("plant/olea-europaea", (43.5, 11.0, "Tuscany"), (45.0, 13.8, "Istria"), (42.7, 18.1, "Dubrovnik"), (41.5, 1.5, "Catalonia"), (36.5, 9.5, "Tunisia")); NotIn("plant/olea-europaea", (44.8, -0.6, "Bordeaux"));
// a stored tree map says nothing outside the countries it was drawn over, nor on their borders
NotIn("tree/game:silverbirch", (48.95, -110.0, "Montana's border"), (46.0, -95.0, "Minnesota")); NotIn("tree/game:englishoak", (29.3, 47.5, "Kuwait"), (33.0, 61.0, "Iran's border"));
Lives("tree/game:silverbirch", latvia, (62.0, 26.0, "Finland")); Lives("tree/game:englishoak", latvia, (51.5, 10.0, "Germany"), (52.9, -8.0, "Ireland"));
Lives("plant/carnegiea-gigantea", (32.2, -111.5, "Tucson's desert")); NotIn("plant/carnegiea-gigantea", (28.6, -106.1, "Chihuahua"), (36.5, -120.0, "California's Central Valley"));
Lives("tree/game:redwoodpine", (40.3, -123.9, "the Avenue of the Giants")); NotIn("tree/game:redwoodpine", (44.5, -118.5, "eastern Oregon"), (34.2, -117.5, "Los Angeles"));
// with the limits its catalogue sets by hand, as the game asks
double InGame(string taxon, double lat, double lon, double height)
{
    var climate = data.SampleClimate(lat, lon);
    var site = new PlantSite { Place = At(lat, lon), Region = placement.RegionAt(lat, lon), Mean = climate.TMean, Cold = climate.TCold, Rain = climate.Rain, Arable = true };
    return placement.Suits(placement.Find(taxon), site, ClimateSampler.Lapse(height));
}
double Edelweiss(double height) => InGame("leontopodium-nivale", 46.5, 9.8, height);
Check(InGame("prunus-amygdalus", 37.4, -5.9, 20) > .5 && InGame("prunus-amygdalus", 53.4, 10.0, 10) == 0, "almonds ripen at Seville, not in the cool summers of Hamburg");
Check(Edelweiss(2300) > .5 && Edelweiss(500) == 0 && Edelweiss(3600) < .05, $"edelweiss on the Alps' meadows, not in their valleys or on the ice ({Edelweiss(2300):0.00}, {Edelweiss(500):0.00}, {Edelweiss(3600):0.00})");
Check(Suits("animal/panthera-leo", -3.07, 37.35, 4500) < .05 && Suits("animal/panthera-leo", -3.07, 37.9, 900) > .5, "no lions on the top of Kilimanjaro, at its foot they live");
Check(Suits("plant/floralzonescosmopolitanregion/phragmitesaustralis", 24.5, 32.5) is var sand && Suits("plant/floralzonescosmopolitanregion/phragmitesaustralis", 24.5, 32.5, watered: 1) is var bank && sand < .05 && bank > .5,
    $"reeds stand by the Nile, not in the desert beside it ({bank:0.00}, {sand:0.00})");
// plants of one mechanic only (their pack's name says where): the winter-rain Cape, the Mediterranean, Australia's deserts
Lives("plant/floralzonescentralaustralianregion/macrozamiamacdonnellii", (-23.7, 133.0, "the MacDonnell Ranges")); NotIn("plant/floralzonescentralaustralianregion/macrozamiamacdonnellii", (-12.5, 131.5, "Darwin's wet tropics"), sahara);
Lives("tree/game:saxaul", (40.5, 61.0, "the Karakum")); NotIn("tree/game:laurusnobilis", sahara, latvia, (27.0, 1.0, "southern Algeria"));
NotIn("plant/floralzonesmediterraneanregion/chamaeropshumilis", (28.0, 3.0, "the Algerian Sahara"), latvia); Lives("plant/floralzonesmediterraneanregion/chamaeropshumilis", (36.8, -4.2, "Málaga"));
Lives("plant/agave-tequilana", (20.9, -103.8, "Tequila")); NotIn("plant/agave-tequilana", (30.5, -113.5, "the Sonoran desert"));
Lives("tree/game:acacia", serengeti); NotIn("tree/game:acacia", latvia, congo);
// those that drink every day: not where no river, lake or wetland is within a day's walk; a salt pan has springs on its edge
var (etosha, chobe, dryKalahari) = ((-19.04, 16.47, "Etosha"), (-18.0, 25.0, "Chobe"), (-23.8, 20.8, "the dry Kalahari"));
foreach (string key in new[] { "animal/loxodonta-africana", "animal/diceros-bicornis" }) { Lives(key, etosha, chobe); NotIn(key, dryKalahari); }
Lives("animal/lycaon-pictus", dryKalahari);
// animals whose list of countries or box held other country too: their natural regions are named (tools/ranges/known.json)
foreach (string key in new[] { "animal/loxodonta-cyclotis", "animal/syncerus-caffer-nanus" }) { Lives(key, (-0.5, 11.7, "Gabon's Lopé"), (6.0, -7.0, "the Taï forest")); NotIn(key, (12.5, -5.0, "Mali's savanna"), (10.0, 2.0, "northern Benin")); }
Lives("animal/rangifer-fennicus", (64.0, 29.5, "Kuhmo"), (63.0, 33.0, "Karelia")); NotIn("animal/rangifer-fennicus", (68.0, 53.0, "the Nenets tundra"), latvia, (52.0, 40.0, "the steppe's edge"));
Lives("animal/canis-lycaon", (45.6, -78.4, "Algonquin"), (43.0, -81.0, "southern Ontario")); NotIn("animal/canis-lycaon", (50.0, -86.0, "the boreal forest"));
Lives("animal/cereopsisnovaehollandiae", (-33.8, 122.3, "Esperance"), (-35.6, 139.0, "the Coorong")); NotIn("animal/cereopsisnovaehollandiae", (-32.0, 141.0, "Broken Hill"));
Lives("animal/casuarius-casuarius", (-17.8, 146.0, "Mission Beach"), (-8.0, 142.0, "the Fly")); NotIn("animal/casuarius-casuarius", (-18.0, 141.0, "the Gulf savanna"), (-4.0, 143.5, "the Sepik"), (-21.1, 148.6, "Mackay"));
Lives("animal/bos-primigenius-primigenius", (52.0, 20.5, "Jaktorów"), latvia, (52.0, -1.0, "England"), (48.0, 10.0, "Bavaria"), (47.0, 2.0, "France"), (40.0, -5.0, "Spain"), (55.8, 13.6, "Scania"), (47.0, 27.5, "Moldavia"));
NotIn("animal/bos-primigenius-primigenius", (53.0, -8.0, "Ireland"), (60.6, 24.0, "Finland"), lapland, sahara);

// EA-0408: outside the tropics too much rain keeps no animal out of land its map holds, but for those of dry country
foreach (string key in new[] { "animal/canis-lupus", "animal/vulpes-vulpes", "animal/ursus-arctos", "animal/capreolus-capreolus", "animal/lynx-lynx" })
    Lives(key, (57.0, -5.0, "the western Highlands"), (57.6, -5.5, "Torridon"), (60.5, 6.0, "the fjords by Bergen"));
Lives("animal/canis-lupus", (47.8, -123.8, "the Olympic Peninsula"), (55.5, -131.0, "Alaska's panhandle")); Lives("animal/ursus-arctos", (55.5, -131.0, "Alaska's panhandle"));
{
    // the same rain over a cold and a warm winter: only the warm one keeps the wolf out; the desert monitor minds it in both
    LivingPlace Wetter(double cold) { var p = new LivingPlace(45, 9, new EarthData.ClimateSample { TCold = cold, TWarm = 22, Rain = 200, PenmanFactor = 9 / ClimateSampler.Aridity(200, 0) }, 300); return p; }
    double Stands(string key, double cold) => ranges.Find(key).Climate(Wetter(cold), 0, 0);
    Check(Stands("animal/canis-lupus", 2) > .99 && Stands("animal/canis-lupus", 8.5) is > 0 and < 1 && Stands("animal/canis-lupus", 14) == 0, "the rain that stops no wolf in the north stops it in the tropics, with a gradual change between");
}
// EA-0415: the ostrich lived in Nigeria's Sahel too, not in its south
Lives("animal/struthio", (13.0, 13.5, "Borno"), (13.0, 5.2, "Sokoto")); NotIn("animal/struthio", (6.3, 5.6, "Benin City"));

// reptiles and frogs of Updated Hieronymus's collection and the birds of More Animals: each kind its own land, also where one was split off another
Lives("animal/varanus-niloticus", (-24.5, 31.5, "the Kruger"), (0.5, 32.5, "Uganda")); NotIn("animal/varanus-niloticus", (6.0, -5.5, "the Ivory Coast"), latvia, sahara);
Lives("animal/varanus-stellatus", (6.0, -7.0, "the Tai forest")); NotIn("animal/varanus-stellatus", (0.5, 32.5, "Uganda"));
Lives("animal/varanus-griseus", (31.0, 45.5, "the south of Iraq"), (28.0, 5.0, "Algeria")); NotIn("animal/varanus-griseus", congo, andalusia);
Lives("animal/varanus-salvator", (13.8, 100.4, "Bangkok"), (6.5, 80.5, "Sri Lanka")); NotIn("animal/varanus-salvator", (28.6, 77.2, "Delhi"));
Lives("animal/varanus-komodoensis", (-8.6, 119.9, "western Flores")); NotIn("animal/varanus-komodoensis", (-7.0, 110.0, "Java"));
Lives("animal/pogona-vitticeps", (-32.0, 141.5, "Broken Hill")); NotIn("animal/pogona-vitticeps", (-31.9, 116.0, "Perth"));
Lives("animal/pogona-minor", (-31.9, 116.0, "Perth")); NotIn("animal/pogona-minor", (-27.6, 152.8, "Brisbane"));
Lives("animal/eublepharis-macularius", (32.6, 72.8, "the Salt Range")); NotIn("animal/eublepharis-macularius", (33.0, 47.0, "Ilam"));
Lives("animal/eublepharis-angramainyu", (33.0, 47.0, "Ilam")); NotIn("animal/eublepharis-angramainyu", (32.6, 72.8, "the Salt Range"));
Lives("animal/ensatina-eschscholtzii-klauberi", (33.35, -116.85, "Palomar")); NotIn("animal/ensatina-eschscholtzii-klauberi", (47.0, -123.0, "Olympia"), (37.75, -119.6, "Yosemite"));
Lives("animal/ensatina-eschscholtzii-oregonensis", (47.0, -123.0, "Olympia")); NotIn("animal/ensatina-eschscholtzii-oregonensis", (33.35, -116.85, "Palomar"), (37.75, -119.6, "Yosemite"));
Lives("animal/ensatina-eschscholtzii-platensis", (37.75, -119.6, "Yosemite")); NotIn("animal/ensatina-eschscholtzii-platensis", (47.0, -123.0, "Olympia"));
Lives("animal/chelonoidis-carbonarius", (3.0, -61.0, "Roraima")); NotIn("animal/chelonoidis-carbonarius", texas);
Lives("animal/chelonoidis-niger", (-0.65, -90.35, "Santa Cruz")); NotIn("animal/chelonoidis-niger", (-2.0, -79.9, "Guayaquil"));
Lives("animal/chelonoidis-alburyorum", (26.3, -77.1, "Abaco")); NotIn("animal/chelonoidis-alburyorum", (26.2, -80.8, "Florida"));
Lives("animal/leiopelma-archeyi", (-36.85, 175.55, "Coromandel")); NotIn("animal/leiopelma-archeyi", (-43.5, 171.5, "Canterbury"));
Lives("animal/rana-temporaria", latvia, (52.0, -1.0, "England")); NotIn("animal/rana-temporaria", (36.0, 139.0, "Honshu"), andalusia);
Lives("animal/rana-arvalis", latvia); NotIn("animal/rana-arvalis", (45.3, -69.0, "Maine"), andalusia);
Lives("animal/rana-amurensis", (62.0, 129.7, "Yakutsk")); NotIn("animal/rana-amurensis", latvia);
Lives("animal/rana-uenoi", (37.5, 127.3, "Seoul")); NotIn("animal/rana-uenoi", (43.3, 132.0, "Vladivostok"));
Lives("animal/rana-dybowskii", (43.3, 132.0, "Vladivostok")); NotIn("animal/rana-dybowskii", (36.0, 127.5, "South Korea"));
Lives("animal/rana-japonica", (35.4, 139.2, "Kanagawa")); NotIn("animal/rana-japonica", (30.0, 119.5, "Zhejiang"));
Lives("animal/rana-zhenhaiensis", (30.0, 119.5, "Zhejiang")); NotIn("animal/rana-zhenhaiensis", (35.4, 139.2, "Kanagawa"));
Lives("animal/rana-luteiventris", (45.0, -114.5, "Idaho")); NotIn("animal/rana-luteiventris", (47.0, -123.0, "Olympia"));
Lives("animal/rana-pretiosa", (47.0, -123.0, "Olympia")); NotIn("animal/rana-pretiosa", (45.0, -114.5, "Idaho"));
Lives("animal/rana-sierrae", (38.8, -120.0, "Tahoe")); NotIn("animal/rana-sierrae", (34.3, -117.9, "the San Gabriels"));
Lives("animal/rana-muscosa", (34.3, -117.9, "the San Gabriels")); NotIn("animal/rana-muscosa", (38.8, -120.0, "Tahoe"));
Lives("animal/breviceps-macrops", (-29.25, 16.95, "Port Nolloth")); NotIn("animal/breviceps-macrops", karoo);
Lives("animal/breviceps-gibbosus", (-33.85, 18.6, "the Cape Flats")); NotIn("animal/breviceps-gibbosus", karoo);
Lives("animal/phasianus-colchicus", (38.8, 48.7, "Lankaran"), (40.2, 116.2, "Beijing")); NotIn("animal/phasianus-colchicus", (52.0, -1.0, "England"), latvia, (44.5, -99.0, "South Dakota"));
Lives("animal/chrysolophus-pictus", (33.7, 107.8, "the Qin Ling")); NotIn("animal/chrysolophus-pictus", (52.0, -1.0, "England"), serengeti);
Lives("animal/meleagris-gallopavo", (41.0, -77.5, "Pennsylvania"), (30.5, -99.0, "Texas' hills")); NotIn("animal/meleagris-gallopavo", (37.0, -121.8, "California"), (18.0, -90.0, "Yucatan"), (20.0, -155.5, "Hawaii"));
Lives("animal/tetrao-urogallus", latvia, (57.2, -3.7, "Scotland"), (48.0, 8.2, "the Black Forest"), (61.0, 90.0, "the Yenisei")); NotIn("animal/tetrao-urogallus", andalusia, kazakh, (45.3, -69.0, "Maine"));
// An independent check of these maps (EA-0224): older maps that hold a sister species, land lost to people, land few look in
Lives("animal/varanus-nesterovi", (33.6, 46.6, "Ilam's foothills")); NotIn("animal/varanus-nesterovi", (31.5, 47.2, "the Mesopotamian plain"));
Lives("animal/varanus-salvator", (-2.0, 120.3, "Sulawesi")); NotIn("animal/varanus-salvator", (13.0, 121.1, "Mindoro"), (16.0, 121.0, "Luzon")); NotIn("animal/varanus-togianus", (-2.0, 120.3, "Sulawesi"));
Lives("animal/chelonoidis-denticulatus", (-8.0, -53.0, "southern Para")); Lives("animal/chelonoidis-carbonarius", (-19.0, -56.5, "the Pantanal"));
NotIn("animal/eublepharis-macularius", (27.0, 74.0, "Rajasthan")); Lives("animal/eublepharis-satpuraensis", (22.2, 81.2, "Bhoramdeo"));
Lives("animal/leiopelma-markhami", (-39.0, 175.8, "Tongariro"), (-42.8, 171.2, "Westland")); Lives("animal/leiopelma-waitomoensis", (-35.5, 173.8, "Northland"));
Lives("animal/rana-dalmatina", (40.9, 15.0, "Campania"), (39.2, 16.4, "Calabria"), (41.6, 33.5, "Turkey's Black Sea coast")); Lives("animal/rana-amurensis", (45.5, 127.5, "Heilongjiang")); NotIn("animal/rana-pyrenaica", (44.0, 0.0, "Gascony"));
Lives("animal/rana-kukunoris", (33.5, 102.5, "Hongyuan")); NotIn("animal/rana-chensinensis", (33.5, 101.0, "the Tibetan plateau"));
Lives("animal/tetrao-urogallus", (52.8, 18.0, "Poland"), (54.0, 93.0, "the Sayans")); NotIn("animal/meleagris-gallopavo", (47.5, -95.0, "northern Minnesota")); Lives("animal/meleagris-gallopavo", (43.8, -92.0, "southern Minnesota"));
// The animals of Flocks and Feverstone Wilds (EA-0388): known places, not taken from the finds
Lives("animal/anser-anser", latvia, (64.2, -21.0, "Iceland"), (47.5, 18.9, "Hungary"), (45.5, 34.0, "Crimea"), (48.0, 117.0, "Dalai Nor")); NotIn("animal/anser-anser", (26.5, 80.5, "the Ganges, where it only winters"), (34.0, -6.0, "Morocco, where it only winters"), texas, cape, (-37.0, 145.0, "Victoria"), (-43.5, 172.0, "Canterbury"), congo);
Lives("animal/anas-platyrhynchos", latvia, (49.0, -99.0, "Manitoba"), (40.8, 140.7, "northern Honshu"), (56.5, 85.0, "Tomsk")); NotIn("animal/anas-platyrhynchos", cape, congo, (-37.0, 145.0, "Victoria"), (-43.5, 172.0, "Canterbury"), (-36.0, -60.0, "the Pampas"));
Lives("animal/ardea-cinerea", latvia, congo, serengeti, (-19.0, 47.0, "Madagascar"), (26.5, 80.5, "the Ganges")); NotIn("animal/ardea-cinerea", texas, sahara, (-37.0, 145.0, "Victoria"), (-3.0, -60.0, "the Amazon"));
Lives("animal/aquila-chrysaetos", (57.2, -3.7, "Scotland"), (53.0, -3.8, "Wales"), (54.0, -9.5, "Mayo"), (46.5, 9.8, "the Alps"), (44.5, -110.5, "Yellowstone"), siberia); NotIn("animal/aquila-chrysaetos", congo, sahara, cape, (26.5, 80.5, "the Ganges"), (-25.0, 133.0, "Australia"));
Lives("animal/larus-argentatus", (52.5, 4.7, "Holland"), (57.0, 24.1, "Riga"), (64.1, -21.9, "Reykjavik")); NotIn("animal/larus-argentatus", (43.4, 4.8, "the Camargue"), (44.5, 12.2, "the Po delta"), (43.1, 131.9, "Vladivostok"), texas);
Lives("animal/corvus-corone", (52.0, -1.0, "England"), (47.0, 2.0, "France"), (35.4, 139.2, "Kanagawa"), (52.5, 104.5, "Irkutsk")); NotIn("animal/corvus-corone", latvia, (53.0, -8.0, "Ireland"), (47.5, 19.5, "Hungary"), (55.5, 37.5, "Moscow"), texas, (41.5, 13.5, "Lazio"));
Lives("animal/strix-aluco", latvia, (52.0, -1.0, "England"), (36.7, 53.0, "Mazandaran"), (36.5, 9.0, "Tunisia's Kroumirie")); NotIn("animal/strix-aluco", (53.0, -8.0, "Ireland"), lapland, sahara, (30.8, 103.3, "western Sichuan"), texas);
Lives("animal/apodemus-sylvaticus", (52.0, -1.0, "England"), (47.0, 2.0, "France"), andalusia); NotIn("animal/apodemus-sylvaticus", (53.0, -8.0, "Ireland"), (64.2, -21.0, "Iceland"), lapland, siberia, texas);
Lives("animal/bison-bison", (44.5, -99.0, "South Dakota"), (37.5, -85.0, "Kentucky"), (60.0, -113.0, "Wood Buffalo"), texas); NotIn("animal/bison-bison", latvia, (37.0, -121.8, "California"), (25.5, -81.0, "the Everglades"), (19.4, -99.1, "Mexico's valley"), (50.0, -70.0, "Quebec"));
Lives("animal/giraffa-camelopardalis", serengeti, (13.5, 2.5, "Niger"), (-24.0, 31.5, "the Kruger")); NotIn("animal/giraffa-camelopardalis", congo, sahara, (-34.0, 19.2, "the Cape's fynbos"), (30.0, 31.2, "Cairo"));
Lives("animal/struthio", serengeti, (-22.5, 17.0, "Namibia"), (14.0, 15.0, "Chad"), (32.0, 37.0, "Jordan"), (24.0, 46.0, "Najd"), (9.0, 46.0, "the Haud")); NotIn("animal/struthio", congo, (-25.0, 133.0, "Australia"), (6.0, -5.5, "the Ivory Coast"), andalusia, (-19.0, 47.0, "Madagascar"));
Lives("animal/equus-asinus", andalusia, (30.0, 31.2, "Cairo"), (33.5, 36.3, "Damascus"), (13.5, 38.5, "Tigray"), (14.2, -4.5, "the inland Niger delta"), (35.5, 110.0, "Shaanxi")); NotIn("animal/equus-asinus", latvia, (53.0, -8.0, "Ireland"), congo, cape, texas, (35.4, 139.2, "Kanagawa"), (15.0, 102.0, "Siam"));
Lives("animal/bufo-bufo", latvia, (52.0, -1.0, "England"), (48.0, 8.2, "the Black Forest"), (56.5, 85.0, "Tomsk")); NotIn("animal/bufo-bufo", (53.0, -8.0, "Ireland"), andalusia, (44.8, 0.0, "Gascony"), (36.5, 9.0, "Tunisia"), (64.2, -21.0, "Iceland"), texas);
Lives("animal/araneae", latvia, congo, texas, (-43.5, 172.0, "Canterbury")); NotIn("animal/araneae", (-75.0, 120.0, "Antarctica"));
Lives("animal/scorpiones", texas, congo, sahara, andalusia, (-25.0, 133.0, "Australia"), (50.0, -110.7, "Medicine Hat")); NotIn("animal/scorpiones", latvia, (52.0, -1.0, "England"), (-43.5, 172.0, "Canterbury"), (45.3, -69.0, "Maine"), siberia, (60.0, 15.0, "Sweden"));
// Crops where people grew them by 1318, and the bushes of game 1.23
var (england, germany, india, westAfrica) = ((52.0, -1.0, "England"), (50.0, 8.5, "the Rhine"), (26.5, 80.5, "the Ganges"), (14.2, -4.5, "the inland Niger delta"));
Lives("plant/pisum-sativum", latvia, england, germany, india, (9.0, 38.7, "Ethiopia"), (35.5, 115.0, "north China")); Lives("plant/vicia-faba", (30.5, 104.5, "Sichuan")); Lives("plant/lens-culinaris", (41.7, 44.8, "Georgia")); NotIn("plant/pisum-sativum", texas, congo, cape);
Lives("plant/vicia-faba", latvia, england, germany); NotIn("plant/vicia-faba", india, texas, congo); Lives("plant/lens-culinaris", andalusia, india); NotIn("plant/lens-culinaris", england, texas, (35.5, 115.0, "north China"));
Lives("plant/cucumis-sativus", india, (30.0, 115.0, "the Yangzi")); NotIn("plant/cucumis-sativus", england, latvia, texas); Lives("plant/allium-porrum", england, germany, andalusia); NotIn("plant/allium-porrum", latvia, india, texas);
Lives("plant/beta-vulgaris", germany, andalusia); NotIn("plant/beta-vulgaris", latvia, texas, congo); Lives("plant/eruca-sativa", andalusia, germany); NotIn("plant/eruca-sativa", latvia, texas);
Lives("plant/allium-ursinum", england, germany, latvia); NotIn("plant/allium-ursinum", texas, sahara); Lives("plant/artemisia-dracunculus", kazakh); NotIn("plant/artemisia-dracunculus", england, germany, andalusia, congo);
Lives("plant/meum-athamanticum", (48.0, 8.2, "the Black Forest")); NotIn("plant/meum-athamanticum", latvia, kazakh); Lives("plant/allium-schoenoprasum", lapland, siberia); NotIn("plant/allium-schoenoprasum", congo, sahara);
Lives("plant/oryza-glaberrima", westAfrica); Lives("plant/oryza-sativa", india, (23.5, 113.5, "Guangdong")); NotIn("plant/oryza-sativa", congo, cape, sahara, (-6.0, 35.5, "inland Tanzania"), england);
Lives("plant/psidium-guajava", (-9.5, -63.5, "Rondonia"), (17.5, -89.0, "Belize"), (18.9, -70.6, "Hispaniola")); NotIn("plant/psidium-guajava", texas, congo, india); Lives("plant/citrus-japonica", (24.5, 115.5, "Guangdong's hills")); NotIn("plant/citrus-japonica", (35.0, 136.0, "Japan"), andalusia);
Lives("plant/ribes-uva-crispa", england, germany); NotIn("plant/ribes-uva-crispa", texas, siberia, (60.0, 15.0, "Sweden")); Lives("plant/carissa-macrocarpa", (-30.5, 30.4, "the coast of Natal")); NotIn("plant/carissa-macrocarpa", texas, karoo, latvia, (-25.0, 28.0, "the Transvaal"), (-25.0, 26.0, "the western Transvaal"), (-27.0, 28.0, "the Free State"));
var nowhere = At(-29.04, 167.95);
Check(!nowhere.Known && ranges.Find("animal/panthera-leo").Suits(nowhere, 0, 0, false) == 0 && At(56.9, 25.5).Known, "Norfolk Island is not on the map: the lists decide there");
Check(ranges.Find("animal/panthera-leo").Part(At(-2.5, 34.9)) == 1 && Math.Abs(ranges.Find("animal/canis-lupus").Part(At(66, 179.95)) - ranges.Find("animal/canis-lupus").Part(At(66, -179.95))) < .3, "whole inside its part of the world, and even across 180 degrees");

// ---------------------------------------------------------------- every species over the whole world
const double Step = .2;
const double CellKm2 = 111.2 * 111.2 * Step * Step, Least = .1;
// species whose range is mostly land that isn't theirs, and why that is right
var excused = new Dictionary<string, string>
{
    ["plant/leontopodium-nivale"] = "edelweiss lives on alpine meadows, a strip of the countries that list it",
    ["tree/game:scotspine/pinus-hartwegii"] = "Hartweg's pine stands on the summits above 2,200 m, a strip of Mexico's mountains",
};
var keys = ranges.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
var all = keys.Select(ranges.Find).ToArray();
// the yearly limits that stay beside the ranges: those a catalogue sets by hand, and the trees' own
var limits = new Func<double, double, double, double, double, double, bool>[keys.Length];
foreach (var t in placement.Taxa)
    if (t.Climate.HandSet() is { } hand) limits[Array.IndexOf(keys, PlacementCatalogue.RangeKey + t.Id)] = (mean, cold, warm, rain, _, _) => hand.HoldByHand(mean, cold, warm, rain);
foreach (var r in trees.Rules)
    if (!r.Cultivated && Array.IndexOf(keys, RegionalTreeCatalog.KeyOf(r)) is >= 0 and var i)
        limits[i] = (mean, cold, warm, rain, lat, lon) => !(mean < r.MinTemperature || mean > r.MaxTemperature || rain < r.MinRain || rain > r.MaxRain
            || cold < r.MinColdMonth || cold > r.MaxColdMonth || warm < r.MinWarmMonth || r.TooWarm(warm, lat, lon)
            || (r.MinElevation ?? r.MaxElevation) != null && (data.ElevBilinear(lat, lon) < r.MinElevation || data.ElevBilinear(lat, lon) > r.MaxElevation));
// ---------------------------------------------------------------- the known places of places.txt, with the limits set by hand
string[] Lines(string name) => File.ReadAllLines(Path.Combine(root, "tests/RangesTests", name)).Where(l => l.Length > 0 && l[0] != '#').ToArray();
double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
// the best there is within a cell of a place: a valley's floor or its slopes
double Around(int i, double lat0, double lon0)
{
    double best = 0;
    for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            double lat = lat0 + dy * .1, lon = lon0 + dx * .1, lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(lat, lon)));
            var climate = data.SampleClimate(lat, lon);
            if (limits[i]?.Invoke(climate.TMean - lapse, climate.TCold - lapse, climate.TWarm - lapse, climate.Rain, lat, lon) != false)
                best = Math.Max(best, all[i].Suits(ranges.PlaceAt(data, climate, lat, lon), lapse, 0, false));
        }
    return best;
}
const double There = .25;
foreach (string[] f in Lines("places.txt").Select(l => l.Split('|')))
{
    int i = Array.IndexOf(keys, f[0]);
    if (i < 0) { Check(false, "places.txt names no species: " + f[0]); continue; }
    double best = Around(i, Number(f[1]), Number(f[2]));
    Check(f[3] == "in" ? best >= There : best < There, $"{f[0]} {(f[3] == "in" ? "lives" : "does not live")} in {f[4]} ({best:0.00})");
}

// ---------------------------------------------------------------- no species loses the wettest or the highest land it was found on
// (a sample of its finds per species, tools/ranges/held.py; one that does lose most of them has its reason in losses.txt)
var losses = Lines("losses.txt").Select(l => l.Split('|')).ToDictionary(f => f[0], f => f[1]);
// the samples are small (12 places): under two fifths is a loss, and a reason is out of date only where three quarters are held
const double Lost = .4, Kept = .75;
var stillLost = new HashSet<string>();
foreach (string[] f in Lines("finds.txt").Select(l => l.Split('|')))
{
    int i = Array.IndexOf(keys, f[0]);
    if (i < 0) { Check(false, "finds.txt names no species: " + f[0]); continue; }
    foreach (var (which, places) in new[] { ("finds", f[1]), ("wettest finds", f[2]), ("highest finds", f[3]) })
    {
        double[] held = places.Split(' ').Select(p => p.Split(',')).Select(p => Around(i, Number(p[0]), Number(p[1])) >= There ? 1.0 : 0).ToArray();
        if (held.Average() < Kept) stillLost.Add(f[0]);
        Check(held.Average() >= Lost || losses.ContainsKey(f[0]), $"{f[0]} holds {held.Average():P0} of its {which}");
    }
}
var homes = Lines("places.txt").Select(l => l.Split('|')).Where(f => f[3] == "in").Select(f => f[0]).ToHashSet();
foreach (string key in losses.Keys)
{
    Check(stillLost.Contains(key), "losses.txt still needs " + key);
    Check(homes.Contains(key), "places.txt names a place where " + key + " lives, as its finds are not checked");
}

double[] part = new double[keys.Length], usable = new double[keys.Length];
int[] richness = new int[(int)(180 / Step) * (int)(360 / Step)];
double land = 0, bare = 0;
Parallel.For(0, (int)(180 / Step), () => (Part: new double[keys.Length], Usable: new double[keys.Length], Land: 0.0, Bare: 0.0), (row, _, mine) =>
{
    double lat = 90 - (row + .5) * Step, area = Math.Cos(lat * Math.PI / 180) * CellKm2;
    for (int col = 0; col < (int)(360 / Step); col++)
    {
        double lon = -180 + (col + .5) * Step;
        var t = data.SampleTerrain(lat, lon);
        if (t.Ocean >= .5 || t.Lake >= .5 || t.Ice > 30) continue;
        double lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(lat, lon)));
        var climate = data.SampleClimate(lat, lon);
        var place = ranges.PlaceAt(data, climate, lat, lon);
        int here = 0;
        for (int i = 0; i < all.Length; i++)
        {
            double p = all[i].Part(place);
            if (p <= 0) continue;
            double s = limits[i]?.Invoke(climate.TMean - lapse, climate.TCold - lapse, climate.TWarm - lapse, climate.Rain, lat, lon) == false ? 0 : p * all[i].Climate(place, lapse, 0);
            mine.Part[i] += p * area; mine.Usable[i] += s * area;
            if (s > .1) here++;
        }
        mine.Land += area; if (here == 0 && lat > -60) mine.Bare += area;
    }
    return mine;
}, mine => { lock (part) { for (int i = 0; i < part.Length; i++) { part[i] += mine.Part[i]; usable[i] += mine.Usable[i]; } land += mine.Land; bare += mine.Bare; } });
// ranges smaller than a few of these cells: whether there is any place at all, every 0.05 degrees
const double Fine = .05;
int[] small = Enumerable.Range(0, keys.Length).Where(i => part[i] < 5000).ToArray();
bool[] found = new bool[keys.Length];
Parallel.For(0, (int)(180 / Fine), row =>
{
    double lat = 90 - (row + .5) * Fine;
    for (int col = 0; col < (int)(360 / Fine); col++)
    {
        double lon = -180 + (col + .5) * Fine;
        var climate = data.SampleClimate(lat, lon);
        var place = ranges.PlaceAt(data, climate, lat, lon);
        if (!place.Known) continue;
        foreach (int i in small)
        {
            if (found[i] || all[i].Part(place) < .5) continue;
            double lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(lat, lon)));
            if (limits[i]?.Invoke(climate.TMean - lapse, climate.TCold - lapse, climate.TWarm - lapse, climate.Rain, lat, lon) != false && all[i].Climate(place, lapse, 0) > .5) found[i] = true;
        }
    }
});
foreach (int i in small) Check(found[i], keys[i] + " has a place on its islands or its valley");
for (int i = 0; i < keys.Length; i++)
{
    double held = part[i] > 0 ? usable[i] / part[i] : 0;
    if (part[i] < 5000) continue;
    Check(usable[i] > 0 && (held >= Least || excused.ContainsKey(keys[i])), $"{keys[i]} can use {held:P1} of its part of the world");
}
foreach (string key in excused.Keys) Check(part[Array.IndexOf(keys, key)] is var p && (p < 5000 || usable[Array.IndexOf(keys, key)] / p < 2 * Least), "still needs its excuse: " + key);
if (Array.IndexOf(args, "--report") is >= 0 and int at)
    File.WriteAllLines(args[at + 1], keys.Select((k, i) => string.Format(CultureInfo.InvariantCulture, "{0}\t{1:0}\t{2:0}", k, part[i], usable[i])).Prepend("species\tpart km2\tusable km2"));
Console.WriteLine($"{keys.Length} species over {land / 1e6:0.0} M km²; {bare / land:P1} of it (Antarctica apart) holds none of them.");
if (failed.Count > 0) { Console.WriteLine($"{failed.Count} failed, {passed} passed."); return 1; }
Console.WriteLine($"Ranges: {passed} checks passed.");
return 0;