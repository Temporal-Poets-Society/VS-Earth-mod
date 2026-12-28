using EarthMap.Core;
using System.Text.Json;
using static EarthMap.Core.PlacementCatalogue;

// Earth's placement catalogue (decisions 0049, 0047): plants where they grew around 1318.
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
if (args.Length > 2 && args[1] == "starts") return StorySiteChecks.Starts(root, int.Parse(args[2]));
string json = File.ReadAllText(Path.Combine(root, "assets/earth/config/placement.json"));
var geography = new BotanicalRegions(File.ReadAllText(Path.Combine(root, "assets/earth/config/treeregions.json")));
var cat = new PlacementCatalogue(json, geography);
int passed = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }
void Throws(Action a, string msg) { try { a(); } catch (ArgumentException) { passed++; return; } throw new Exception("FAIL (no exception): " + msg); }

Taxon T(string id) => cat.Find(id) ?? throw new Exception("missing taxon " + id);
bool InRange(string id, double lat, double lon) => cat.InRange(T(id), cat.RegionAt(lat, lon));

// ---------------------------------------------------------------- file
Check(cat.Profile == "1318", "Profile is 1318");

// (EA-0418) a loose rock looks for ground down to the world's lowest block and no further
for (int y = 0; y < 8; y++)
    Check(y - LooseRocks.Depth(y, 3) == Math.Max(0, y - 3), $"a loose rock picked at y {y} looks no lower than the world's floor");
Check(cat.Taxa.Count >= 40 && cat.Mappings.Count >= cat.Taxa.Count, "Taxa and mappings loaded");
Throws(() => new PlacementCatalogue(json.Replace("\"version\": 1", "\"version\": 2"), geography), "Unsupported version rejected");
Throws(() => new PlacementCatalogue(json.Replace("\"taxon\": \"olea-europaea\"", "\"taxon\": \"no-such-taxon\""), geography), "Mapping to an unknown taxon rejected");
foreach (var t in cat.Taxa)
{
    Check(t.Regions.Length > 0 && t.Climate.MinTemp < t.Climate.MaxTemp && t.Climate.MinRain < t.Climate.MaxRain, t.Id + " has a range and an envelope");
    Check(t.Introductions.All(i => i.Source != null && i.Period != null), t.Id + " introductions carry a period and a source");
    Check(cat.Mappings.Any(m => m.Taxon == t.Id) == (t.NoBlock == null), t.Id + " is mapped, or says why not");
}

// ---------------------------------------------------------------- mappings
foreach (string type in new[] { "olive", "pomegranate", "pinkapple", "redapple", "yellowapple", "cherry", "peach", "pear", "orange", "mango", "lychee", "breadfruit" })
    Check(cat.FruitTree(type) != null, "Vanilla fruit tree " + type + " is mapped");
Check(cat.FruitTree("olive").Id == "olea-europaea" && cat.FruitTree("OLIVE") != null, "Fruit types map case-insensitively");
Check(cat.FruitTree("dragonfruit") == null, "Unknown fruit types keep vanilla's climate test");
Check(cat.ForBlock("game:crop-spelt-4")?.Id == "triticum-spelta" && cat.ForBlock("crop-spelt-4")?.Id == "triticum-spelta", "Block codes with or without the game domain");
Check(cat.ForBlock("game:fruitingbush-wild-whitecurrant-free")?.Id == "ribes-rubrum", "White currant is red currant");
Check(cat.ForBlock("othermod:crop-spelt-4") == null && cat.ForBlock("game:crops-spelt") == null, "Prefix and domain must match");
Check(cat.Classify(new[] { "game:crop-rye-4", "game:crop-rye-6" }, out var rye) == PatchKind.Mapped && rye.Length == 1, "Vanilla rye patch is mapped");
Check(cat.Classify(new[] { "game:crop-rye-4", "game:mushroom-fieldmushroom-normal" }, out _) == PatchKind.Partial, "Mixed patch is partial");
Check(cat.Classify(new[] { "game:loosestones-granite-free" }, out _) == PatchKind.NotOrganism, "Loose stones are not organisms");
Check(cat.Classify(new[] { "game:saguarocactus-segment" }, out var saguaro) == PatchKind.Mapped && saguaro[0].Id == "carnegiea-gigantea"
    && cat.ForBlock("game:barrelcactus-normal")?.Id == "ferocactus-barrel" && cat.ForBlock("game:silvertorchcactus")?.Id == "cleistocactus-strausii",
    "Vanilla cacti are catalogue taxa (ranges step 3; the Americas box is gone)");
// Playtest #21 (Hoggar, 23.3 N 5.8 E): no American cacti in the Sahara. Native ranges and Earth climate (mean, coldest month, rain).
foreach (string id in new[] { "carnegiea-gigantea", "ferocactus-barrel", "cleistocactus-strausii" })
    Check(!InRange(id, 23.3, 5.8) && !InRange(id, 30.0, 31.2) && !InRange(id, -25, 135) && !InRange(id, 19.6, -155.5), id + " not in the Sahara, Egypt, Australia or Hawaii");
Check(InRange("carnegiea-gigantea", 32.2, -110.9) && !InRange("carnegiea-gigantea", -21.5, -64.7) && InRange("ferocactus-barrel", 31.8, -106.4)
    && InRange("cleistocactus-strausii", -21.5, -64.7) && !InRange("cleistocactus-strausii", 32.2, -110.9), "Saguaro at Tucson, barrel cactus at El Paso, silver torch at Tarija");
// Their climate limits are checked on Earth's own climate at named sites in tests/PlaytestIssuesTests.
Check(cat.Classify(new[] { "game:mushroom-fieldmushroom-normal" }, out _) == PatchKind.Unrelated, "Mushrooms are not in this slice");
// Ranges step 6: vanilla's wild flowers are catalogue taxa
Check(cat.Classify(new[] { "game:flower-lupine-blue-free", "game:flower-lupine-purple-free" }, out var lupine) == PatchKind.Mapped && lupine[0].Id == "lupinus", "Vanilla lupines are mapped");
Check(InRange("eschscholzia-californica", 34.5, -118.0) && !InRange("eschscholzia-californica", 37.0, -4.0), "California poppy in California, not Spain in 1318");
Check(InRange("centaurea-cyanus", 52.0, -1.0) && InRange("isatis-tinctoria", 52.0, -1.0), "Cornflower and woad in England by 1318");
Check(InRange("hyacinthoides-non-scripta", 52.0, -1.0) && !InRange("hyacinthoides-non-scripta", 55.0, 37.0), "Bluebell in England, not Russia");
Check(InRange("monotropa-uniflora", 40.0, -77.0) && !InRange("monotropa-uniflora", 50.0, 10.0), "Ghost pipe in North America, not Germany");
var gate = cat.CreateGate(new[] { "game:crop-spelt-4" }, false, out var kind);
Check(kind == PatchKind.Mapped && gate.Placement && gate.Names.Count == 1 && gate.Names[0] == T("triticum-spelta").Name, "Gate carries its taxon name");
Check(gate.Allows(cat.RegionAt(48.86, 2.35)) && !gate.Allows(cat.RegionAt(40.71, -74.0)), "Spelt gate: Paris yes, New York no");

// ---------------------------------------------------------------- 1318 ranges
var americas = new (string name, double lat, double lon)[]
{
    ("Los Angeles", 34.05, -118.24), ("Mexico City", 19.43, -99.13), ("New York", 40.71, -74.0), ("Lima", -12.05, -77.04),
    ("Santiago", -33.45, -70.67), ("Buenos Aires", -34.6, -58.38), ("Havana", 23.11, -82.37), ("São Paulo", -23.55, -46.63),
};
var oldWorld = new (string name, double lat, double lon)[]
{
    ("Paris", 48.86, 2.35), ("Rome", 41.9, 12.5), ("Athens", 37.98, 23.73), ("Cairo", 30.04, 31.24), ("Baghdad", 33.32, 44.37),
    ("Delhi", 28.61, 77.21), ("Beijing", 39.9, 116.4), ("Moscow", 55.76, 37.62), ("Kyiv", 50.45, 30.52), ("Seville", 37.39, -5.98),
};
foreach (var (name, lat, lon) in americas)
{
    Check(cat.RegionAt(lat, lon) >= 0, name + " lies in a botanical country");
    foreach (string id in new[] { "olea-europaea", "punica-granatum", "triticum-spelta", "secale-cereale", "malus-domestica", "citrus-sinensis", "oryza-sativa", "glycine-max", "mangifera-indica" })
        Check(!InRange(id, lat, lon), id + " not in the Americas of 1318: " + name);
}
foreach (var (name, lat, lon) in oldWorld)
{
    Check(cat.RegionAt(lat, lon) >= 0, name + " lies in a botanical country");
    foreach (string id in new[] { "zea-mays", "helianthus-annuus", "arachis-hypogaea", "ananas-comosus", "manihot-esculenta", "ipomoea-batatas", "phaseolus-vulgaris", "amaranthus-grain", "agave-tequilana" })
        Check(!InRange(id, lat, lon), id + " not in the Old World of 1318: " + name);
}
foreach (var (name, lat, lon) in new[] { ("Athens", 37.98, 23.73), ("Seville", 37.39, -5.98), ("Tunis", 36.81, 10.18), ("Jerusalem", 31.77, 35.21), ("Heraklion", 35.34, 25.13), ("Rome", 41.9, 12.5) })
    Check(InRange("olea-europaea", lat, lon), "Olive grown around 1318 at " + name);
Check(!InRange("olea-europaea", 52.52, 13.4) && !InRange("olea-europaea", 51.51, -0.13), "No olives in Berlin or London");
Check(InRange("zea-mays", 19.43, -99.13) && InRange("phaseolus-vulgaris", 19.43, -99.13), "Maize and beans in Mexico");
Check(InRange("citrus-sinensis", 23.13, 113.26) && !InRange("citrus-sinensis", 37.39, -5.98), "Sweet orange in southern China, not yet in Spain (c. 1500)");
Check(!InRange("citrus-sinensis", 45.75, 126.65), "No sweet orange in Manchuria");
Check(InRange("oryza-sativa", 23.13, 113.26) && InRange("oryza-sativa", 28.61, 77.21), "Rice in China and India");
Check(InRange("secale-cereale", 55.76, 37.62) && InRange("triticum-spelta", 48.86, 2.35), "Rye in Russia, spelt in France");

// EA-0224: De Artibus Rusticis' crops and the bushes of game 1.23
foreach (string crop in new[] { "anise", "bearleek", "beetroot", "blackcumin", "chervil", "chives", "cress", "cucumber", "eruca", "estragon", "favabeans", "garlic", "horseradish", "leek", "lentils", "lettuce", "meum", "peas", "whitemustard" })
    Check(cat.ForBlock("deartibusrusticis:crop-" + crop + "-5") != null, "De Artibus' " + crop + " is mapped");
foreach (string bush in new[] { "guava", "kumquat", "natalplum", "gooseberry" })
    Check(cat.ForBlock("game:fruitingbush-wild-" + bush + "-free")?.Kind == "berry", "The bush " + bush + " is mapped");
foreach (string id in new[] { "pisum-sativum", "vicia-faba", "lens-culinaris", "allium-porrum", "cucumis-sativus" })
    Check(!InRange(id, 40.71, -74.0) && !InRange(id, -33.87, 151.2) && InRange(id, 37.39, -5.98), id + " in Seville, not in America or Australia");
Check(!ClimateAllows(T("pisum-sativum"), -1, -14, 90) && ClimateAllows(T("pisum-sativum"), 5, -3, 130), "Peas at Trondheim, not in Lapland");
Check(InRange("oryza-glaberrima", 14.5, -4.2) && !InRange("oryza-glaberrima", 9.1, 7.5) && !InRange("oryza-sativa", 14.5, -4.2) && InRange("psidium-guajava", 23.11, -82.37) && !InRange("psidium-guajava", 25.8, -80.3), "African rice in Mali, none listed in Nigeria; guava in Cuba, not in Florida");

// EA-0370: Biodiversity's crops and orchards and Wet Crops
foreach (string code in new[] { "bdcrop:crop-potato-4", "bdcrop:crop-leek-4", "bdcrop:crop-tomato-4", "bdcrop:crop-alfalfa-4", "bdcrop:crop-buckwheat-4", "bdcrop:crop-stubbleturnip-3",
    "wetcrops:crop-wildrice-2", "wetcrops:crop-africanrice-2", "wetcrops:crop-taro-1", "wetcrops:crop-watercress-1", "wetcrops:crop-kangkung-1", "wetcrops:crop-waterchestnut-2", "wetcrops:crop-wasabi-1",
    "wetcrops:aquatic-sacredlotus-wild", "wetcrops:aquatic-yellowlotus-wild", "wetcrops:watercaltrop", "wetcrops:makhana" })
    Check(cat.ForBlock(code) != null, code + " is mapped");
foreach (string type in new[] { "apricot", "avocado", "engkala", "fig", "grapefruit", "lemon", "lime", "nectarine", "sandpear" })
    Check(cat.FruitTree(type) != null, "Biodiversity's fruit tree " + type + " is mapped");
foreach (string id in new[] { "solanum-tuberosum", "solanum-lycopersicum", "cucurbita-moschata", "persea-americana" })
    Check(!InRange(id, 48.86, 2.35) && !InRange(id, -1.29, 36.82) && !InRange(id, 28.61, 77.21), id + " not in Paris, Nairobi or Delhi");
Check(InRange("sorghum-bicolor", 13.5, 7.5) && InRange("sorghum-bicolor", -22.2, 29.4) && !InRange("sorghum-bicolor", -33.9, 18.4) && !InRange("sorghum-bicolor", 32.8, -96.8), "Sorghum in Hausaland and on the Limpopo, not at the Cape or in Texas");
Check(InRange("avena-sativa", 53.4, -7.9) && InRange("avena-sativa", 56.9, 24.2) && !InRange("avena-sativa", 41.9, 12.5) && !InRange("avena-sativa", 30, 31.2), "Oats in Ireland and Latvia, not at Rome or Cairo");

// EA-0374: Wildcraft: Fruits and Nuts, every bush, vine and tree it grows in the open
foreach (string code in new[] {
    "berrybush-ballart", "berrybush-beautyberry", "berrybush-blackcurrant", "berrybush-blackelder", "berrybush-bladdernut", "berrybush-calamansi", "berrybush-clementine", "berrybush-dwarfpine",
    "berrybush-feijoa", "berrybush-hazel", "berrybush-honeysuckle", "berrybush-huckleberry", "berrybush-josta", "berrybush-juniper", "berrybush-kawakawa", "berrybush-kumquat",
    "berrybush-lillypillyblue", "berrybush-lillypillypink", "berrybush-lillypillywhite", "berrybush-marita", "berrybush-midyimberry", "berrybush-mingimingi", "berrybush-pilo", "berrybush-pistachio",
    "berrybush-pooraberry", "berrybush-redcurrant", "berrybush-seamango", "berrybush-snowberry", "berrybush-spindle", "berrybush-sumac", "berrybush-swamphuckle", "berrybush-whitecurrant",
    "berrybush-wolfberry", "cactus-barrelcactus", "cactus-topsaguaro", "cactus-youngsaguaro", "crop-sugarbeet", "crop-sugarcane", "fruitvine-blackgrape", "fruitvine-bryony", "fruitvine-cucumber",
    "fruitvine-foxgrape", "fruitvine-granadilla", "fruitvine-hairyappleberry", "fruitvine-ivy", "fruitvine-kiwi", "fruitvine-kolomikta", "fruitvine-passionfruit", "fruitvine-purpleappleberry",
    "fruitvine-virgingrape", "fruitvine-woodbine", "groundberryplant-bunchberry", "groundberryplant-cheeseberry", "groundberryplant-cloudberry", "groundberryplant-coralbead",
    "groundberryplant-cranberry", "groundberryplant-creepingpine", "groundberryplant-crowberry", "groundberryplant-crowseye", "groundberryplant-falsestrawberry", "groundberryplant-greenstrawberry",
    "groundberryplant-honeypots", "groundberryplant-kakaha", "groundberryplant-knyazberry", "groundberryplant-lingonberry", "groundberryplant-pineheath", "groundberryplant-rubysaltbush",
    "groundberryplant-strawberry", "pricklyberrybush-beachrose", "pricklyberrybush-blossomquince", "pricklyberrybush-blueraspberry", "pricklyberrybush-brambleberry",
    "pricklyberrybush-deserthackberry", "pricklyberrybush-desertlime", "pricklyberrybush-dogrose", "pricklyberrybush-fingerlime", "pricklyberrybush-gooseberry", "pricklyberrybush-loganberry",
    "pricklyberrybush-raspberry", "pricklyberrybush-sallowthorn", "pricklyberrybush-shangjuan", "pricklyberrybush-sloe", "pricklyberrybush-trifoliate", "pricklyberrybush-yuzu",
    "pricklyshortbush-bushlawyer", "pricklyshortbush-caper", "pricklyshortbush-dewberry", "pricklyshortbush-numnum", "pricklyshortbush-pricklyheath", "shortberrybush-bearberry",
    "shortberrybush-bilberry", "shortberrybush-blueberry", "shortberrybush-bluetongue", "shortberrybush-flaxlily", "shortberrybush-munthari", "shortberrybush-ugni", "shrubberrybush-baneberry",
    "shrubberrybush-belladonna", "shrubberrybush-bitternightshade", "shrubberrybush-blacknightshade", "shrubberrybush-eggplant", "shrubberrybush-elderberry", "shrubberrybush-falsetomato",
    "shrubberrybush-greenbellpepper", "shrubberrybush-habanero", "shrubberrybush-hairyeggplant", "shrubberrybush-husktomato", "shrubberrybush-jalapeno", "shrubberrybush-naranjilla",
    "shrubberrybush-newhusktomato", "shrubberrybush-oldmansaltbush", "shrubberrybush-orangebellpepper", "shrubberrybush-pokeberry", "shrubberrybush-redbellpepper", "shrubberrybush-tabasco",
    "shrubberrybush-tomatillo", "shrubberrybush-tomato", "shrubberrybush-turkscap", "shrubberrybush-wildtomato", "shrubberrybush-yellowbellpepper" })
    Check(cat.ForBlock("wildcraftfruit:" + code + "-empty") != null, "Wildcraft's " + code + " is mapped");
foreach (string type in new[] {
    "achacha", "almond", "apricot", "aronia", "avocado", "beachalmond", "ber", "bergamot", "biasong", "bitterorange", "blackmulberry", "bloodorange", "bluequandong", "bunya", "burgundyapple",
    "burroak", "cashew", "cempedak", "cherryplum", "chestnut", "chinaberry", "citron", "cocoa", "commonhackberry", "crabapple", "damsonplum", "engkala", "falseorange", "fig", "ginkgo", "grapefruit",
    "greatroseapple", "greengage", "guajava", "hawthorn", "hazelnut", "illawarra", "jackfruit", "jujube", "kasturi", "lemon", "lemonaspen", "lime", "loquat", "macadamia", "makrut", "mandarin",
    "marang", "mazzard", "nectarine", "pandan", "pinklemon", "pomelo", "pulasan", "purpleplum", "quince", "rambutan", "redcherryplum", "redmulberry", "redplum", "redquandong", "roseapple", "rowan",
    "sandpear", "silvernettle", "smoothavocado", "sorb", "stonepine", "sugarhackberry", "summeroak", "tangerine", "walnut", "wani", "waterapple", "whiteoak", "wildapple", "yew" })
    Check(cat.FruitTree(type) != null, "Wildcraft's fruit tree " + type + " is mapped");
Check(cat.Classify(new[] { "wildcraftfruit:shrubberrybush-fractureberry-empty" }, out _) == PatchKind.NotOrganism, "Wildcraft's invented cave plant has no land");
Check(cat.Classify(new[] { "wildcraftfruit:berrybush-blackcurrant-empty", "wildcraftfruit:berrybush-josta-empty" }, out var currants) == PatchKind.Mapped && currants.Length == 1, "A jostaberry stands where its blackcurrant does");
Check(InRange("theobroma-cacao", 15.4, -87.8) && !InRange("theobroma-cacao", 6.7, -1.6) && InRange("vitis-vinifera", 37.39, -5.98) && !InRange("vitis-vinifera", -33.9, 18.9) && !InRange("vitis-vinifera", -33.0, -68.8),
    "Cocoa in Honduras, not in Ghana; vines in Seville, not at the Cape or in Mendoza");
Check(InRange("rosa-rugosa", 43.1, 131.9) && !InRange("rosa-rugosa", 55.7, 12.6) && !InRange("phytolacca-americana", 45.4, 12.3) && !InRange("macadamia-integrifolia", 19.7, -155.1),
    "Beach rose by Vladivostok, not yet in Denmark; no pokeweed in Venice, no macadamia in Hawaii");

// Vanilla's rice stands for the African rice too, until a mod brings a block for it
bool RiceIn(string[] mods, double lat, double lon)
    => new PlacementCatalogue(json, geography, null, mods).CreateGate(new[] { "game:crop-rice-4" }, false, out _).Allows(geography.FindLand(lat, lon));
Check(RiceIn(null, 14.5, -4.2) && !RiceIn(new[] { "game", "wetcrops" }, 14.5, -4.2) && RiceIn(new[] { "wetcrops" }, 23.13, 113.26), "Rice in Mali without Wet Crops alone, in China always");

// The seeds in loot vessels (src/VesselSeeds)
Check(SeedOfTheLand.CropOf("game:seeds-rye") == "game:crop-rye-1" && SeedOfTheLand.CropOf("wildcraftfruit:melonseeds-watermelon") == "wildcraftfruit:crop-watermelon-1"
    && SeedOfTheLand.CropOf("game:treeseed-oak") == null && SeedOfTheLand.CropOf("game:flint") == null && SeedOfTheLand.CropOf(null) == null, "A seed names its crop; a tree seed and a flint are none");
string[] vesselSeeds = new[] { "carrot", "onion", "spelt", "turnip", "rice", "rye", "soybean", "pumpkin", "cabbage" }.Select(c => "game:seeds-" + c).Append("bdcrop:seeds-potato").ToArray();
string[] allSeeds = vesselSeeds.Concat(new[] { "flax", "cassava", "peanut", "pineapple", "bellpepper" }.Select(c => "game:seeds-" + c)).ToArray();
string[] SeedsAt(double lat, double lon, string drawn)
{
    var ofTheLand = cat.OfCountry(geography.FindLand(lat, lon));
    return Enumerable.Range(0, 100).Select(i => SeedOfTheLand.Choose(drawn, vesselSeeds, allSeeds, ofTheLand, i / 100.0).Split('-')[1]).Distinct().OrderBy(c => c).ToArray();
}
void Seeds(string place, double lat, double lon, string drawn, string expected)
{
    string got = string.Join(" ", SeedsAt(lat, lon, drawn));
    Check(got == expected, $"A vessel at {place} that drew {drawn} gives {expected}: {got}");
}
Seeds("Riga", 56.95, 24.11, "bdcrop:seeds-potato", "cabbage carrot onion rye turnip");
Seeds("Paris", 48.86, 2.35, "game:seeds-pumpkin", "cabbage carrot onion rye spelt turnip");
Seeds("Paris", 48.86, 2.35, "game:seeds-rye", "rye");
Seeds("Guangzhou", 23.13, 113.26, "game:seeds-cabbage", "carrot onion rice soybean turnip");
Seeds("Mexico City", 19.43, -99.13, "game:seeds-cabbage", "pumpkin");
Seeds("Cuzco", -13.52, -71.97, "game:seeds-cabbage", "potato");
Seeds("Bahia", -12.97, -38.5, "game:seeds-cabbage", "cassava peanut pineapple");
Seeds("Sydney", -33.87, 151.2, "game:seeds-cabbage", "cabbage");
Seeds("Riga", 56.95, 24.11, "game:seeds-bellpepper", "bellpepper");
Seeds("Mopti", 14.5, -4.2, "game:seeds-rice", "rice"); // African rice, which the game's stands for
Check(SeedOfTheLand.Choose("a:seeds-x", new[] { "a:seeds-y", "a:seeds-y", "a:seeds-z" }, vesselSeeds, c => c != "a:crop-x-1", .5) == "a:seeds-z", "A seed in two vessels counts once");
Check(new[] { "lotus", "watercaltrop", "makhana" }.All(c => cat.OfCountry(geography.FindLand(56.95, 24.11))("wetcrops:" + SeedOfTheLand.CropOf("wetcrops:seeds-" + c).Split(':')[1]) is { } here && here == (c == "watercaltrop")),
    "Wet Crops' water seeds: in Latvia the water caltrop alone");
Check(InRange("brassica-oleracea", 55.75, 37.62) && !InRange("brassica-oleracea", -1.29, 36.82) && !InRange("brassica-oleracea", 39.9, 116.4) && InRange("brassica-oleracea", 36.44, 28.22) && InRange("cucurbita-pepo", 38.65, -90.06) && !InRange("cucurbita-pepo", 41.9, 12.5),
    "Cabbage in Moscow, not in Nairobi or Beijing; pumpkins at Cahokia, not in Rome");

// The wild melons: every patch is one crop the catalogue ranges, plant and fruits, and grows nowhere by its own limits
using (var vines = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/earth/patches/vine-crops.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }))
    foreach (var op in vines.RootElement.EnumerateArray())
    {
        var patch = op.GetProperty("value");
        var codes = patch.GetProperty("blockCodes").EnumerateArray().Select(c => c.GetString()).ToArray();
        Check(op.GetProperty("dependsOn")[0].GetProperty("modid").GetString() == codes[0].Split(':')[0], codes[0] + " waits for its mod");
        Check(cat.Classify(codes, out var vine) == PatchKind.Mapped && vine.Length == 1 && vine[0].Kind == "crop", codes[0] + " and its fruits are one ranged crop");
        Check(patch.GetProperty("minTemp").GetInt32() > 60, codes[0] + " never grows by its own limits");
    }

// The game's cabbage gone wild: ranged, nowhere by its own limits, never ripe, and as often as the game's onion
using (var wild = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/earth/worldgen/blockpatches/cabbage.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }))
{
    var patch = wild.RootElement.EnumerateArray().Single();
    var codes = patch.GetProperty("blockCodes").EnumerateArray().Select(c => c.GetString()).ToArray();
    Check(cat.Classify(codes, out var cabbage) == PatchKind.Mapped && cabbage.Single() == T("brassica-oleracea"), "Wild cabbage is the catalogue's cabbage");
    Check(patch.GetProperty("minTemp").GetInt32() > 60, "Wild cabbage never grows by its own limits");
    Check(codes.All(c => int.Parse(c.Split('-')[^1]) is > 1 and < 11), "Wild cabbage is past its sprouts and not ripe (the game's stages 11 and 12 give heads)");
}

// ---------------------------------------------------------------- climate envelopes
var olive = T("olea-europaea");
Check(ClimateAllows(olive, 17.1, 10, 64), "Athens climate (17.1 °C, coldest month 10 °C, rain 64) admits the olive");
Check(!ClimateAllows(olive, 9, 1, 120), "Cold Balkan uplands (9 °C, coldest month 1 °C) do not");
Check(!ClimateAllows(olive, 17, 3, 64), "Coldest month below 5 °C excludes the olive");
Check(cat.Allows(olive, cat.RegionAt(37.98, 23.73), 17.1, 10, 64) && !cat.Allows(olive, cat.RegionAt(34.05, -118.24), 17.1, 10, 64),
    "Same climate: olive in Athens, not in Los Angeles");
Check(!ClimateAllows(T("mangifera-indica"), 8, 0, 150), "No mango where the coldest month freezes");

// Every taxon finds climate somewhere in its own range (region medians of the bake's climate histograms).
using var climateDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tools/tree-region-climate.json")));
var climate = climateDoc.RootElement;
double tMin = climate.GetProperty("tempMin").GetDouble(), tStep = climate.GetProperty("tempStep").GetDouble(), rStep = climate.GetProperty("rainStep").GetDouble();
double Median(JsonElement hist, double origin, double step)
{
    var bins = hist.EnumerateArray().Select(b => (b[0].GetDouble(), b[1].GetDouble())).OrderBy(b => b.Item1).ToArray();
    double total = bins.Sum(b => b.Item2), acc = 0;
    foreach (var (bin, w) in bins) { acc += w; if (acc >= total / 2) return origin + (bin + .5) * step; }
    return double.NaN;
}
foreach (var t in cat.Taxa)
{
    bool any = false;
    foreach (string code in t.Regions)
    {
        if (!climate.GetProperty("regions").TryGetProperty(code, out var r)) continue;
        double temp = Median(r.GetProperty("t"), tMin, tStep), rain = Median(r.GetProperty("r"), 0, rStep);
        if (ClimateAllows(t, temp, 30, rain)) { any = true; break; }
        // A habitat specialist (the Sonoran saguaro) fits part of a region, not its median: any of the region's
        // temperature bins and any of its rain bins inside the envelope.
        bool tIn = r.GetProperty("t").EnumerateArray().Any(b => { double v = tMin + (b[0].GetInt32() + .5) * tStep; return v >= t.Climate.MinTemp && v <= t.Climate.MaxTemp; });
        bool rIn = r.GetProperty("r").EnumerateArray().Any(b => { double v = (b[0].GetInt32() + .5) * rStep; return v >= t.Climate.MinRain && v <= t.Climate.MaxRain; });
        if (tIn && rIn) { any = true; break; }
    }
    Check(any, t.Id + " has climate inside its envelope in at least one of its regions");
}

StorySiteChecks.Check(root, Check);

Console.WriteLine($"Placement: {passed} checks passed.");
return 0;
