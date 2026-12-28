using System.Diagnostics;
using EarthMap.Core;

// Forest rules 1 (EA-0231, decision 0112): the rules of a world five centuries without people (meadows along rivers and in
// valleys, meadows grazers keep open, steppe and its groves, fire by summer dryness and fuel), and that the column classes and
// the fires are the same whichever order the world asks in.
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
int passed = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }

// ---------------------------------------------------------------- the classes
for (byte c = 0; c < OpenLandRules.ClassNames.Length; c++)
{
    double f = OpenLandRules.TreeFactor(c);
    if (!(f >= 0 && f <= 1)) Check(false, "Tree factor of " + OpenLandRules.ClassNames[c] + " is 0..1");
}
Check(OpenLandRules.TreeFactor(OpenLandRules.ClosedForest) == 1 && OpenLandRules.TreeFactor(OpenLandRules.Water) == 0, "Closed forest keeps every try, water none");
Check(new[] { OpenLandRules.Steppe, OpenLandRules.GrazedMeadow, OpenLandRules.RiverMeadow, OpenLandRules.ValleyMeadow }.All(c => OpenLandRules.TreeFactor(c) < 0.05),
    "Steppe and meadows keep few trees");
Check(OpenLandRules.AfterFire(OpenLandRules.ClosedForest, 5, true) == OpenLandRules.FreshBurn
    && OpenLandRules.AfterFire(OpenLandRules.ClosedForest, 20, true) == OpenLandRules.YoungThicket
    && OpenLandRules.AfterFire(OpenLandRules.ClosedForest, 80, true) == OpenLandRules.ClosedForest
    && OpenLandRules.AfterFire(OpenLandRules.ClosedForest, 20, false) == OpenLandRules.GroundFireThinned
    && OpenLandRules.AfterFire(OpenLandRules.GrazedMeadow, 5, true) == OpenLandRules.GrazedMeadow
    && OpenLandRules.AfterFire(OpenLandRules.ClosedForest, double.NaN, true) == OpenLandRules.ClosedForest, "Burn stages by age; open land doesn't burn");

// ---------------------------------------------------------------- the vanilla forest pattern (the author, 28 November 2026: "To get regular
// vanilla forest with fixes we need")
Check(OpenLandRules.VanillaPattern(0.8, 255) == 255 && OpenLandRules.VanillaPattern(0.9, 0) == 0 && OpenLandRules.VanillaPattern(0, 255) == 0,
    "Vanilla pattern: vanilla's densest noise where the climate grows full forest is vanilla's densest forest; its clearings stay open; no forest where the climate grows none");
Check(OpenLandRules.VanillaPattern(0.4, 255) < OpenLandRules.VanillaPattern(0.8, 255) && OpenLandRules.VanillaPattern(0.8, 128) < OpenLandRules.VanillaPattern(0.8, 255)
    && OpenLandRules.VanillaPattern(0.8, 255) > (int)(0.8 * (110 + 0.6 * 255)),
    "Thinner toward the tree line and in vanilla's thinner noise; denser than 2.2.0's formula at the top");

// ---------------------------------------------------------------- the settings as worlds keep them
Check(OpenLandRules.SettingPercent(OpenLandRules.StoredSetting(0)) == 0 && OpenLandRules.SettingPercent(OpenLandRules.StoredSetting(100)) == 100
    && OpenLandRules.SettingPercent(OpenLandRules.StoredSetting(250)) == 250 && OpenLandRules.SettingPercent(0) == OpenLandRules.NatureDefault,
    "A setting of 0 % is kept as none, and an unset one reads as the default");

// ---------------------------------------------------------------- meadows along rivers and in valleys
Check(OpenLandRules.IsRiverMeadow(0.5, 0.2, 0.5, 50, 1, 0.5), "Beside a river just above its water: river meadow");
Check(!OpenLandRules.IsRiverMeadow(0.5, 0.2, 2, 3000, 1, 0.5), "On a flat plain 3 km from the river: not a floodplain");
Check(!OpenLandRules.IsRiverMeadow(0.5, 0.2, 0.5, 50, 0, 0.5), "Meadows along rivers at 0 %: none");
Check(!OpenLandRules.IsRiverMeadow(0.8, 0.2, 9, 300, 1, 0.5) && OpenLandRules.IsRiverMeadow(0.8, 0.2, 9, 300, 2, 0.5), "At 200 % the floodplain reaches higher ground");
Check(OpenLandRules.FloodplainHeight(0.9, 0.3) > OpenLandRules.FloodplainHeight(0.3, 0.3), "Rich warm lowland has wider floodplains than poor cold land");
Check(OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 50, 10, 1e9, 1e9, 1, 0.5), "Beside a brook of 10 km2, a metre above it: its valley floor");
Check(!OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 50, 2, 1e9, 1e9, 1, 0.5), "A rill under the brooks' catchment keeps its forest");
Check(!OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 50, 10, 1e9, 50, 1, 0.5), "On a lake shore the forest stands to the water");
Check(!OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 50, 10, 1e9, 1e9, 0, 0.5), "Valley meadows at 0 %: none");
Check(!OpenLandRules.IsStreamMeadow(0.5, 0.2, 20, 50, 10, 1e9, 1e9, 1, 0.5), "A ravine's side high above its brook stays forest");
Check(!OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 250, 4, 1e9, 1e9, 1, 0.5) && OpenLandRules.IsStreamMeadow(0.5, 0.2, 1, 250, 25, 1e9, 1e9, 1, 0.5),
    "A bigger brook has a wider floor");

// ---------------------------------------------------------------- meadows grazers keep open; steppe and groves
Check(OpenLandRules.GrazedShare(0.95, -5, 1) > 0.3 && OpenLandRules.GrazedShare(0.3, -5, 1) < 0.05, "Grazers keep a third of rich lowland open and little poor boreal ground");
Check(OpenLandRules.GrazedShare(0.95, -30, 1) == 0 && OpenLandRules.GrazedShare(0.95, -12, 1) > 0.2, "Deep-frozen winters starve the grazers (the Lena taiga), the Baltic winter does not");
Check(OpenLandRules.GrazedShare(0.95, -5, 0) == 0 && OpenLandRules.GrazedShare(0.95, -5, 2) > OpenLandRules.GrazedShare(0.95, -5, 1), "Grazed meadows follow the setting");
Check(OpenLandRules.GrazedBeyondSteppe(0.35, 0.17) == 0 && Math.Abs(OpenLandRules.GrazedBeyondSteppe(0.35, 1) - 0.35) < 1e-12,
    "Where fire keeps steppe open, grazers use it first");
// the meadows that fill the low ground (the author, 28 November 2026: meadows "looks mainly as offsets to water"; "fill height
// should be configurable"; the range in blocks, "unlimited range my mind also needed")
double inf = double.PositiveInfinity;
Check(OpenLandRules.GrazingReach(0) == 0 && OpenLandRules.GrazingReach(OpenLandRules.GrazedMax) == 1
    && OpenLandRules.GrazingReach(0.1) > 0.5 && OpenLandRules.GrazingReach(10) == OpenLandRules.GrazedReachMax, "How hard the land is grazed grows with the forage, to a cap");
double rich = OpenLandRules.GrazingStrength(1, 1, 0.6, 0.5, 0.5);
Check(rich > 0.8 && OpenLandRules.GrazingStrength(1, 18, 0.6, 0.5, 0.5) == 0 && OpenLandRules.GrazingStrength(0, 1, 0.6, 0.5, 0.5) == 0,
    "Flat rich land is grazed; a steep valley side, or land without grazers (the Lena's winter, the steppe already open), not");
Check(OpenLandRules.GrazingStrength(1, 1, 0.6, 0.98, 0.5) > 2 * OpenLandRules.GrazingStrength(1, 1, 0.6, 0.02, 0.5), "Herds graze some stretches harder than others");
double byRiver = OpenLandRules.FillHeight(10, rich, inf, 0), byBrook = OpenLandRules.FillHeight(10, rich, 4, 0);
Check(byRiver > 9 && byBrook < 0.6 * byRiver && OpenLandRules.FillHeight(0, rich, inf, 0) == 0,
    "By a river the meadow fills about the setting's height above the water, by a small brook about half, at 0 m nothing");
Check(Math.Abs(OpenLandRules.FillHeight(20, rich, inf, 0) - 2 * byRiver) < 1e-9 && OpenLandRules.FillHeight(10, rich, inf, 1) > 2 * byRiver,
    "Twice the fill height fills twice as high; where herds gather the fill is higher");
Check(OpenLandRules.RangeTaper(0, 80, inf, 0) == 1 && OpenLandRules.RangeTaper(500, 80, inf, 0) == 0 && OpenLandRules.RangeTaper(500, 0, inf, 0) == 1,
    "The range tapers the fill from the water to nothing beyond it; no range, no limit");
double mid = OpenLandRules.RangeTaper(48, 80, inf, 0);
Check(mid > 0 && mid < 1 && OpenLandRules.RangeTaper(48, 80, 4, 0) < mid && OpenLandRules.RangeTaper(48, 80, inf, 1) > mid,
    "The taper is gradual, shorter by small brooks and longer where herds gather");
Check(OpenLandRules.FillGroves(6, 0) > OpenLandRules.FillGroves(-2, 0) + 0.3 && OpenLandRules.FillGroves(0, 0.8) > OpenLandRules.FillGroves(0, 0.1),
    "Groves stand on rises and poor sand in the meadows");
Check(OpenLandRules.FillSetting(0) == OpenLandRules.FillDefault && OpenLandRules.FillSetting(-1) == 0 && OpenLandRules.FillSetting(15) == 15
    && OpenLandRules.RangeSetting(0) == OpenLandRules.RangeDefault && OpenLandRules.RangeSetting(OpenLandRules.RangeUnlimited) == 0 && OpenLandRules.RangeSetting(160) == 160,
    "The fill height and range as worlds keep them: not set is the default, -1 none (no fill; no limit)");
Check(OpenLandRules.GroveShare(0.2, 200) > OpenLandRules.GroveShare(0.2, 10) && OpenLandRules.GroveShare(1, 0) == 1, "Dissected land keeps more groves");
Check(OpenLandRules.GroveSuitability(12, -10, double.NaN, 1e9, 0, 0.5) > OpenLandRules.GroveSuitability(0.5, 1, double.NaN, 1e9, 0, 0.5)
    && OpenLandRules.GroveSuitability(1, 0, 1, 100, 0, 0.5) > OpenLandRules.GroveSuitability(1, 0, double.NaN, 1e9, 0, 0.5),
    "Groves stand on ravine slopes and by rivers before the flat plateau");

// ---------------------------------------------------------------- fire by summer dryness and fuel
double dryFinland = OpenLandRules.SummerDryness(15.3, 76), dryBaltic = OpenLandRules.SummerDryness(16.5, 75), drySpain = OpenLandRules.SummerDryness(24, 20);
Check(drySpain > 0.9 && dryBaltic >= dryFinland && OpenLandRules.SummerDryness(27, 250) < 0.01,
    "Dry hot summers dry the forest; the hotter Baltic summer a little more than Finland's; rainforest not");
double FuelMix(params float[] mix) => OpenLandRules.FuelOf(mix, out _, out _);
// zones.json's mixes: boreal, hemiboreal, broadleaf
double boreal = FuelMix(1, 1.5f, 2.8f, 1.5f, 2.0f, 0.02f, 0.02f, 0, 0), hemi = FuelMix(1, 0.8f, 2.1f, 0.3f, 1.5f, 0.9f, 0.6f, 0.05f, 0),
    broad = FuelMix(1, 0.35f, 0.35f, 0.1f, 0.5f, 5f, 1.2f, 5f, 0);
Check(boreal > hemi && hemi > broad && broad < 0.35, "Conifer forest carries more fuel than mixed, mixed more than broadleaf");
Check(OpenLandRules.FireRate(0.9, hemi, dryBaltic, 1) >= 0.7 * OpenLandRules.FireRate(0.9, boreal, dryFinland, 1),
    "The Baltic mixed forest burns about as often as Finland's (hotter summers, more broad leaves)");
Check(OpenLandRules.FireRate(0.9, broad, OpenLandRules.SummerDryness(17, 70), 1) > 0, "Broadleaf forest still burns in dry summers");
Check(OpenLandRules.FireRate(0.9, hemi, dryBaltic, 0) == 0 && OpenLandRules.FireRate(0.1, hemi, dryBaltic, 1) == 0, "No fire at 0 % or outside forest");
OpenLandRules.FuelOf(new float[] { 1, 3, 1.5f, 1.5f, 0.8f, 0.3f, 0.5f, 0.1f, 0 }, out double fir, out double larch);
Check(OpenLandRules.CrownChance(fir, larch, false) > 0.6 && OpenLandRules.CrownChance(0.05, 0, true) < 0.3, "Crown fires in spruce and fir, ground fires in pine on sand");
// the forest's expected keep for maps at coarse zooms (WM-0063)
double unburned = OpenLandRules.ExpectedForestKeep(0, 0.5);
Check(Math.Abs(unburned - (1 - OpenLandRules.GapShare + OpenLandRules.GapShare * OpenLandRules.TreeFactor(OpenLandRules.WindthrowGap))) < 1e-12,
    "Forest without fire keeps every try but its windthrow gaps'");
Check(OpenLandRules.ExpectedForestKeep(0.005, 0.8) < OpenLandRules.ExpectedForestKeep(0.002, 0.8) && OpenLandRules.ExpectedForestKeep(0.005, 0.1) < OpenLandRules.ExpectedForestKeep(0.002, 0.1),
    "More fire keeps fewer trees");
// a ground fire thins its stand for 40 years; a crown fire's burn is open 10, then a dense thicket: over the years ground fires
// take more of the tries
Check(OpenLandRules.ExpectedForestKeep(0.005, 0.1) < OpenLandRules.ExpectedForestKeep(0.005, 0.8), "Ground fires' thinned stands outweigh crown fires' short-lived burns");
double allBurned = OpenLandRules.ExpectedForestKeep(1, 0.5);
Check(allBurned >= 0 && allBurned <= 1 && double.IsFinite(OpenLandRules.ExpectedForestKeep(double.NaN, double.NaN)), "The expected keep stays 0..1 at any rate");

// ---------------------------------------------------------------- fires shaped by wind and water (NaturalFire, a made-up forest)
// Even fuel everywhere, the summer wind blowing east, and a river between the cell columns x = -1 and x = 0 (1:25, cells of 20
// blocks). The author, 28 November 2026: burns "according to wind and then bound by some water".
{
    NaturalFire.Fuel Flat(int cx, int cz) => new NaturalFire.Fuel
    {
        Spread = 0.8f, Rate = 0.002f, Crown = 0.5f, LargestKm2 = 300, Elevation = 0, WindX = 5, WindZ = 0,
        Cross = cx == -1 ? (byte)(NaturalFire.CrossE | NaturalFire.CrossSE) : cx == 0 ? NaturalFire.CrossSW : (byte)0,
    };
    var fire = new NaturalFire(Flat, 25, 4242);
    int cb = fire.CellBlocks;
    var west = new HashSet<double>(); var east = new HashSet<double>();
    var spans = new Dictionary<double, (double MinX, double MaxX, double MinZ, double MaxZ, int N)>();
    for (double z = -150 * cb; z < 150 * cb; z += cb / 2.0)
        for (double x = -150 * cb; x < 150 * cb; x += cb / 2.0)
        {
            var (age, _) = fire.BurnAt(x, z);
            if (double.IsNaN(age)) continue;
            // a cell and a half off the river: the edge read between cells can reach across that far
            if (x < -1.5 * cb) west.Add(age); else if (x > 1.5 * cb) east.Add(age);
            var s = spans.TryGetValue(age, out var o) ? o : (MinX: x, MaxX: x, MinZ: z, MaxZ: z, N: 0);
            spans[age] = (Math.Min(s.MinX, x), Math.Max(s.MaxX, x), Math.Min(s.MinZ, z), Math.Max(s.MaxZ, z), s.N + 1);
        }
    Check(west.Count > 3 && east.Count > 3 && !west.Overlaps(east), "No fire crosses the river (" + west.Count + " burns west, " + east.Count + " east, " + west.Intersect(east).Count() + " both)");
    var big = spans.Values.Where(s => s.N >= 200).ToList();
    double stretched = big.Count(s => s.MaxX - s.MinX > 1.2 * (s.MaxZ - s.MinZ));
    Check(big.Count >= 3 && stretched >= 0.7 * big.Count, "Burns run with the wind: longer east-west than north-south (" + stretched + " of " + big.Count + ")");
}

// ---------------------------------------------------------------- branch height, tree size (the Earth tab)
Check(OpenLandRules.ClearHeight(10, 40) == 4 && OpenLandRules.ClearHeight(25, 40) == 10 && OpenLandRules.ClearHeight(10, 0) == 0
    && OpenLandRules.ClearHeight(4, 80) == 0 && OpenLandRules.ClearHeight(20, 200) == 16,
    "Trunks clear of leaves to the share of the tree's height (young trees keep theirs; at most 80 %)");
Check(OpenLandRules.RaisesBranches("game", 40) && OpenLandRules.RaisesBranches("wildcrafttree", 10) && !OpenLandRules.RaisesBranches("trees", 40)
    && !OpenLandRules.RaisesBranches("trees", 80) && !OpenLandRules.RaisesBranches("game", 0),
    "EA-0486: the game's and other mods' trees get their lowest leaves taken off, the ready shapes of our Trees mod never");
Check(OpenLandRules.SizeFromProductivity(0) == 0.85f && OpenLandRules.SizeFromProductivity(1) == 1f, "Poor sites trim a tree's size by 15 % at most");

// ---------------------------------------------------------------- the lowest within a window, against a plain loop
{
    var random = new Random(413);
    int wrong = 0;
    foreach (var (w, h, rx, rz) in new[] { (5, 1, 2, 1), (1, 7, 1, 1), (40, 23, 1, 1), (40, 23, 3, 5), (40, 23, 12, 9), (6, 9, 30, 30), (17, 17, 16, 17) })
    {
        var v = new double[w * h];
        for (int k = 0; k < v.Length; k++) v[k] = random.Next(5) == 0 ? double.NaN : random.Next(1000);
        // a low at each line's start and end, which a window may take only within its radius
        v[0] = -1; v[^1] = -2;
        var got = OpenLandField.WindowLowest(v, w, h, rx, rz);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                double low = double.PositiveInfinity;
                for (int b = Math.Max(0, j - rz); b <= Math.Min(h - 1, j + rz); b++)
                    for (int a = Math.Max(0, i - rx); a <= Math.Min(w - 1, i + rx); a++)
                        if (v[b * w + a] < low) low = v[b * w + a];
                if (got[j * w + i] != low) wrong++;
            }
    }
    Check(OpenLandField.WindowLowest(new double[] { 5, 5, 5, 5, 1 }, 5, 1, 2, 1)[0] == 5, "A window at the line's start does not reach past its radius");
    Check(wrong == 0, "The lowest within each window, at both ends too and with a radius longer than the line (" + wrong + " wrong)");
}

// ---------------------------------------------------------------- the field on the real Earth (about 1:100)
var data = EarthData.LoadFromFolder(root, true);
data.SetClimateFix(true); data.SetFineRain(true); data.SetFineTemperature(true); data.SetPenmanAridity(true);
var geo = new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400, BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 };
var vertical = new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43);
string cfg = Path.Combine(root, "assets", "earth", "config");
TerrainModel NewModel()
{
    var m = new TerrainModel(data, geo, vertical, 386217) { LocalAlpineEcology = true, ClimateRules = 3 };
    m.Zones = new ClimateZones(File.ReadAllText(Path.Combine(cfg, "zones.json")), true);
    m.Soils = SoilSiteGrid.Read(File.ReadAllBytes(Path.Combine(cfg, "soil-site.bin")));
    m.Wetlands = WetlandGrid.Read(File.ReadAllBytes(Path.Combine(cfg, "wetlands.bin")));
    m.OpenWetlands = true;
    m.Fire = new FireRegime(m.Soils);
    return m;
}
// the field as the model builder makes it: the model's values and its column store, forest potential and climate
OpenLandField NewField(TerrainModel m, int fillMetres = OpenLandRules.FillDefault, int rangeBlocks = OpenLandRules.RangeDefault, bool vanillaPattern = false,
    int genFix = 5, int fireRules = 0)
    => new(m.Data, m.Geometry, m.Vertical, m.Zones, m.Soils, m.Rivers, (x, z) => ColumnStore.Near(m, x, z), m.TerrainGeoAt, m.ForestPotential,
        (x, z) => { double p = m.ForestPotentialBeforeFire(x, z, out double fireKept); return (p, fireKept); }, 77,
        fillMetres: fillMetres, rangeBlocks: rangeBlocks, vanillaPattern: vanillaPattern) { GenFixRules = genFix, FireRules = fireRules };

// ---------------------------------------------------------------- land read while a GLO-90 tile was missing is read again
// Outside a chunk pass a failed download gives the built-in heights for that read, and the tile stays to fetch. The open land's
// samples made then are not kept: the next tile beside it reads every one of its own again.
{
    int AskedBeside(bool missing)
    {
        var m = NewModel();
        geo.FromGeo(47.5, 8.5, out double x, out double z);
        var list = new byte[360 * 180 / 8];
        int square = DemTiles.SquareIndex(47, 8);
        if (missing) list[square >> 3] |= (byte)(0x80 >> (square & 7));
        m.Fine = new FineElevation(Path.Combine(Path.GetTempPath(), "earth-openland-" + Guid.NewGuid().ToString("N")), list)
        {
            Fetch = (_, _) => false, Lacks = (_, _) => false, Unavailable = (_, _) => true,
        };
        m.FineRules = 5;
        int asked = 0;
        var f = new OpenLandField(m.Data, m.Geometry, m.Vertical, m.Zones, m.Soils, m.Rivers, (a, b) => { asked++; return m.GetColumn(a, b); }, m.TerrainGeoAt,
            m.ForestPotential, (a, b) => { double p = m.ForestPotentialBeforeFire(a, b, out double kept); return (p, kept); }, 77) { GenFixRules = 5 };
        int before = FineElevation.MissedReads;
        f.ClassOf(x, z);
        Check(FineElevation.MissedReads != before == missing, "A failed download outside a chunk pass counts as a missed read");
        int first = asked;
        f.ClassOf(x, z);
        Check(asked == first, "A tile of the open land answers again without its samples");
        // the download works now: no read is missed any more
        m.Fine.MarkFallback(47, 8);
        f.ClassOf(x + OpenLandField.TileSamples * f.Spacing, z);
        return asked - first;
    }
    int kept = AskedBeside(false), again = AskedBeside(true);
    Check(again > 2 * kept, "Samples made while a height was missing are read again (" + again + " reads beside it, " + kept + " where none was missing)");
}

// ---------------------------------------------------------------- wetland rules 3 ask GLO-90 itself for the treetops of a delta (EA-0481, decision 0159)
// Without GLO-90, and where its tile is missing, the forest is that of rules 2, whatever the built-in heights say.
{
    string folder = Path.Combine(Path.GetTempPath(), "earth-treetops-" + Guid.NewGuid().ToString("N"));
    const double Lat = -1.74, Lon = -50.44;   // the west of Marajo, at the Amazon's mouth
    int latS = (int)Math.Floor(Lat), lonW = (int)Math.Floor(Lon), square = DemTiles.SquareIndex(latS, lonW);
    geo.FromGeo(Lat, Lon, out double x, out double z);
    var g = geo.ToGeo(x, z);
    (double Top, double Forest) At(int rules, short? high, bool glo90)
    {
        var m = NewModel();
        m.LocalAlpineEcology = false;       // the built-in heights for the climate, so that only the treetops differ
        m.Wetlands = m.Wetlands.WithCuts(WetlandGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets", "earth", WetlandGrid.CutsAsset(rules)["earth:".Length..]))));
        if (glo90)
        {
            var list = new byte[360 * 180 / 8];
            list[square >> 3] |= (byte)(0x80 >> (square & 7));
            string here = Path.Combine(folder, high?.ToString() ?? "none");
            Directory.CreateDirectory(here);
            if (high is { } metres)
            {
                int cols = DemTiles.Glo90Cols(latS), rows = DemTiles.Glo90Rows;
                var tile = new DemTiles.Tile { LatS = latS, LonW = lonW, Cols = cols, Rows = rows, Heights = new short[cols * rows], Min = metres, Max = metres };
                Array.Fill(tile.Heights, metres);
                File.WriteAllBytes(Path.Combine(here, DemTiles.ShortName(latS, lonW) + FineElevation.FileExtension), DemTiles.Encode(tile));
            }
            m.Fine = new FineElevation(here, list) { Fetch = (_, _) => false, Lacks = (_, _) => false, Unavailable = (_, _) => true };
            m.FineRules = 5;
        }
        return (m.DeltaTreetops(g.Lat, g.Lon), m.ForestPotential(x, z));
    }
    try
    {
        var before = At(2, 18, true); var none = At(3, null, false); var missing = At(3, null, true); var grass = At(3, 5, true); var forest = At(3, 18, true);
        Console.WriteLine($"  Marajo's west: forest {before.Forest:0.00} under rules 2; rules 3: {none.Forest:0.00} without GLO-90, {missing.Forest:0.00} without its tile, {grass.Forest:0.00} at 5 m, {forest.Forest:0.00} at 18 m");
        Check(double.IsNaN(before.Top) && double.IsNaN(none.Top) && double.IsNaN(missing.Top) && grass.Top == 5 && forest.Top == 18, "The treetops are GLO-90's height, asked for under rules 3, and none where GLO-90 has none");
        Check(none.Forest == before.Forest && missing.Forest == before.Forest && grass.Forest == before.Forest, "Without GLO-90, without its tile and over grass the forest stays as under rules 2, to the bit");
        Check(forest.Forest > before.Forest + .3 && forest.Forest > .8, "Where GLO-90 measures treetops the forest comes back");
        var away = NewModel(); away.Fine = new FineElevation(folder, new byte[360 * 180 / 8]);
        away.Wetlands = away.Wetlands.WithCuts(WetlandGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets", "earth", WetlandGrid.CutsAsset(3)["earth:".Length..]))));
        long asked = away.Fine.Lookups;
        Check(double.IsNaN(away.DeltaTreetops(47.5, 8.5)) && away.Fine.Lookups == asked, "Outside the deltas no tile is asked for");
    }
    finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}

// ---------------------------------------------------------------- /earth forest prints the fire's numbers as generation has them (EA-0328)
// High forest with dry summers, where the height above the drainage is far from the elevation the fire model reads: the
// burned share /earth forest prints is the one its fire cell gets (FireFuel's rate).
{
    var fm = NewModel();
    var ff = NewField(fm);
    int cbk = ff.Fire.CellBlocks, compared = 0, differ = 0;
    var notes = new List<string>();
    foreach (var (name, lat, lon) in new[] { ("Guadarrama", 40.80, -4.00), ("Colorado Front Range", 39.60, -105.60), ("Sierra Nevada", 38.90, -120.20), ("Black Forest", 47.87, 8.00) })
    {
        geo.FromGeo(lat, lon, out double x, out double z);
        string text = ff.Describe(x, z);
        var mt = System.Text.RegularExpressions.Regex.Match(text, @"([0-9.]+) % burned a year");
        if (!mt.Success) continue;
        var fuel = ff.FireFuel((int)Math.Floor(x / cbk), (int)Math.Floor(z / cbk));
        double printed = double.Parse(mt.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), generated = 100.0 * fuel.Rate;
        compared++;
        if (Math.Abs(printed - generated) > 0.0051) differ++;
        notes.Add($"{name} {printed:0.00} against {generated:0.000}");
    }
    Console.WriteLine("  /earth forest's burned share against generation's: " + string.Join("; ", notes));
    Check(compared >= 3 && differ == 0, $"/earth forest prints the burned share its fire cell generates with ({differ} of {compared} differ)");
}

// ---------------------------------------------------------------- fires in closed tropical forest go by its dry season (EA-0496, decision 0165)
{
    double Debt(double temperature, params double[] rain) => TropicalForestFire.DrySeasonDebt(Enumerable.Repeat(temperature, 12).ToArray(), rain);
    double wet = Debt(26, 200, 220, 260, 280, 260, 210, 180, 150, 150, 160, 170, 190), teak = Debt(26, 5, 10, 10, 30, 150, 250, 350, 330, 250, 100, 20, 5);
    Check(wet == 0 && TropicalForestFire.Dryness(wet) == 0 && TropicalForestFire.Dryness(teak) > 0.8, $"Dry season: none in rainforest, long in teak woods ({teak:0.00} of the year's rain)");
    Check(Math.Abs(Debt(26, 0, 0, 300, 300, 300, 300, 300, 300, 300, 300, 0, 0) - Debt(26, 300, 300, 300, 300, 0, 0, 0, 0, 300, 300, 300, 300)) < 1e-12, "A dry season over New Year counts as one");
    Check(TropicalForestFire.Closed(25, 0.7) == 1 && TropicalForestFire.Closed(25, 0.62) == 0 && TropicalForestFire.Closed(13.4, 1) == 0, "Open savanna and the forests outside the tropics keep the summer's rule");

    var fm = NewModel();
    OpenLandField without = NewField(fm), old = NewField(fm, fireRules: 2), now = NewField(fm, fireRules: 3);
    Check(old.Identity == without.Identity && now.Identity != old.Identity, "Fire rules 3 are in the field's identity (maps' caches), and only there");
    int cbk = now.Fire.CellBlocks;
    ((double Dryness, double Fuel, double Rate) Was, (double Dryness, double Fuel, double Rate) Is, double KeptWas, double Kept, NaturalFire.Fuel Cell, bool OldSame) At(double lat, double lon)
    {
        geo.FromGeo(lat, lon, out double x, out double z);
        int cx = (int)Math.Floor(x / cbk), cz = (int)Math.Floor(z / cbk);
        x = (cx + 0.5) * cbk; z = (cz + 0.5) * cbk;
        double was = old.ExpectedTreeKeep(x, z);
        return (old.FireInputsOfCell(cx, cz), now.FireInputsOfCell(cx, cz), was, now.ExpectedTreeKeep(x, z), now.FireFuel(cx, cz),
            old.FireInputsOfCell(cx, cz).Equals(without.FireInputsOfCell(cx, cz)) && was == without.ExpectedTreeKeep(x, z) && old.FireFuel(cx, cz).Equals(without.FireFuel(cx, cz)));
    }
    int oldDiffers = 0;
    void Places(string what, (string Name, double Lat, double Lon)[] places, Func<((double Dryness, double Fuel, double Rate) Was, (double Dryness, double Fuel, double Rate) Is, double KeptWas, double Kept, NaturalFire.Fuel Cell, bool OldSame), bool> right)
    {
        var wrong = new List<string>();
        foreach (var (name, lat, lon) in places)
        {
            var v = At(lat, lon);
            if (!v.OldSame) oldDiffers++;
            string text = $"{name} {100 * v.Was.Rate:0.00} -> {100 * v.Is.Rate:0.00} % a year, trees kept {v.KeptWas:0.00} -> {v.Kept:0.00}";
            Console.WriteLine("  " + text);
            if (double.IsNaN(v.Is.Dryness) || !right(v)) wrong.Add(text);
        }
        Check(wrong.Count == 0, what + (wrong.Count == 0 ? "" : ": not " + string.Join("; ", wrong)));
    }
    Places("Rainforest practically never burns", new[] {
        ("amazon", -2.9, -59.9), ("manaus-n", -2.5, -60.0), ("congo", -1.0, 21.5), ("ituri", 1.5, 28.5), ("borneo", 4.96, 117.80),
        ("sumatra", 3.6, 97.6), ("new-guinea", -5.5, 143.0), ("costa-rica", 10.43, -84.0), ("madagascar-east", -15.6, 50.0), ("daintree", -16.2, 145.4),
        ("western-ghats", 11.10, 76.43), ("agumbe", 13.5, 75.09), ("annamites-laos", 17.5, 105.8), ("bach-ma", 16.20, 107.86), ("cat-tien", 11.42, 107.43),
        ("cuc-phuong", 20.32, 105.61)
    }, v => v.Is.Rate < 0.0005 && v.Kept >= v.KeptWas - 0.01);
    Places("A fire that comes into lowland rainforest goes out", new[] {
        ("amazon", -2.9, -59.9), ("congo", -1.0, 21.5), ("borneo", 4.96, 117.80), ("western-ghats", 11.10, 76.43)
    }, v => v.Cell.Spread < 0.03);
    Places("Teak and dipterocarp woods burn on the ground, less than the summer's rule had it", new[] {
        ("kanha-teak", 22.3, 80.6), ("gadchiroli-teak", 20.1, 80.2), ("huai-kha-khaeng", 15.6, 99.2), ("sakaerat", 14.5, 101.9), ("bago-yoma-teak", 18.5, 96.0),
        ("dry-dipterocarp-cambodia", 12.9, 106.9)
    }, v => v.Is.Rate is > 0.002 and < 0.011 && v.Is.Fuel < 0.4 && v.Cell.Crown < 0.2 && v.Kept > v.KeptWas + 0.1);
    Places("Savanna, miombo and thorn woods burn as they did", new[] {
        ("miombo-1", -11.5, 31.0), ("miombo-2", -13.5, 27.0), ("serengeti", -2.3, 34.8), ("guinea", 9.8, -3.5), ("n-australia", -13.75, 133.5),
        ("chaco", -22.0, -61.0)
    }, v => v.Is == v.Was && v.Kept == v.KeptWas);
    Places("Outside the tropics nothing changes", new[] {
        ("finland", 62.9, 27.0), ("latvia", 56.9, 25.5), ("belarus", 53.0, 27.5), ("germany", 50.45, 8.95), ("n-france", 48.4, 2.7),
        ("kyiv", 50.4, 30.5), ("spain", 38.9, -4.5), ("attica", 38.1, 23.9), ("argolis", 37.75, 22.60), ("crete", 35.2, 24.9),
        ("israel-coast", 32.3, 34.9), ("galilee", 33.0, 35.4), ("flagstaff", 35.1, -111.75), ("virginia", 37.6, -79.0), ("georgia-usa", 31.5, -83.5),
        ("florida-n", 29.2, -82.0)
    }, v => v.Is == v.Was && v.Kept == v.KeptWas);
    Check(oldDiffers == 0, $"Worlds with fire rules 2 and before keep their fires ({oldDiffers} places differ)");
}

// ---------------------------------------------------------------- the one lapse (EA-0255): generation fixes 6 change nothing above sea level
// (the open land reads dry land whose top is below sea level as water, so the sea-level floor it had before is only reached by
// the odd column at about 0 m)
{
    var before = NewField(NewModel());
    var one = NewField(NewModel(), genFix: 6);
    int cbk = before.Fire.CellBlocks, above = 0, same = 0;
    foreach (var (lat, lon) in new[] { (50.45, 8.95), (40.80, -4.00), (62.25, 25.75) })
    {
        geo.FromGeo(lat, lon, out double x, out double z);
        int cx = (int)Math.Floor(x / cbk), cz = (int)Math.Floor(z / cbk);
        var a = before.FireInputsOfCell(cx, cz);
        if (double.IsNaN(a.Dryness)) continue;
        above++;
        if (a == one.FireInputsOfCell(cx, cz) && before.ClassOf(x, z) == one.ClassOf(x, z)) same++;
    }
    Check(above >= 2 && same == above, $"generation fixes 6: above sea level the open land is unchanged ({same} of {above})");
    Check(one.Identity.EndsWith("|generation fixes 6") && !before.Identity.Contains("fixes"), "generation fixes 6 are in the field's identity (maps' caches), and only there");
}

// ---------------------------------------------------------------- dry land below sea level is land (EA-0340): with generation fixes 6 the
// open land counts only real water as water, so the Jordan valley and the Caspian lowland get their classes and trees; the sea stays water
{
    var m5 = NewModel(); var f5 = NewField(m5);
    var m6 = NewModel(); var f6 = NewField(m6, genFix: 6);
    var notes = new List<string>();
    foreach (var (name, lat, lon) in new[] { ("Jericho", 31.85, 35.45), ("Caspian lowland", 46.60, 49.20) })
    {
        geo.FromGeo(lat, lon, out double x, out double z);
        var c = ColumnStore.Near(m6, Math.Floor(x), Math.Floor(z));
        byte c5 = f5.ClassOf(x, z), c6 = f6.ClassOf(x, z);
        notes.Add($"{name} {c.Elev:0} m top {c.Top}: fixes 5 {OpenLandRules.ClassNames[c5]}, fixes 6 {OpenLandRules.ClassNames[c6]} (trees kept x{f6.TreeKeep(x, z):0.00}, potential {m6.ForestPotential(x, z):0.00})");
        Check(c.Water == TerrainColumns.WaterNone && !c.Gutter && c.Top < vertical.SeaLevel && c.Elev < 0, name + ": dry land whose top lies below sea level");
        Check(c5 == OpenLandRules.Water, name + ": generation fixes 5 keep it water, as saved worlds have it");
        Check(c6 != OpenLandRules.Water, name + ": generation fixes 6 make it land (" + OpenLandRules.ClassNames[c6] + ")");
    }
    geo.FromGeo(33.50, 33.00, out double sx, out double sz);
    Check(f6.ClassOf(sx, sz) == OpenLandRules.Water && f5.ClassOf(sx, sz) == OpenLandRules.Water, "the Mediterranean stays water under both");
    Console.WriteLine("  below sea level: " + string.Join("; ", notes));
}
var places = new (string Name, double Lat, double Lon)[] { ("Wetterau", 50.45, 8.95), ("Lena taiga", 57.78, 108.10), ("Central Finland", 62.25, 25.75) };
foreach (var (name, lat, lon) in places)
{
    geo.FromGeo(lat, lon, out double cx, out double cz);
    const int size = 420, step = 3;
    var pts = new List<(double X, double Z)>();
    for (int j = 0; j < size; j += step) for (int i = 0; i < size; i += step) pts.Add((cx - size / 2 + i, cz - size / 2 + j));
    // field A asks row by row from the north-west; field B (a fresh model) from the south-east, in parallel
    var a = NewField(NewModel());
    var sw = Stopwatch.StartNew();
    var ca = pts.Select(p => a.ClassOf(p.X, p.Z)).ToArray();
    double secs = sw.Elapsed.TotalSeconds;
    var b = NewField(NewModel());
    var cb = new byte[pts.Count];
    Parallel.For(0, pts.Count, k => { int r = pts.Count - 1 - k; cb[r] = b.ClassOf(pts[r].X, pts[r].Z); });
    int differ = Enumerable.Range(0, pts.Count).Count(k => ca[k] != cb[k]);
    Check(differ == 0, name + ": classes are the same whichever order and thread asks (" + differ + " of " + pts.Count + " differ)");
    var fa = pts.Select(p => a.Fire.BurnAt(p.X, p.Z)).ToArray();
    var c = NewField(NewModel());
    int fireDiffer = 0;
    for (int k = pts.Count - 1; k >= 0; k--)
    {
        var f = c.Fire.BurnAt(pts[k].X, pts[k].Z);
        if (!(double.IsNaN(f.Age) && double.IsNaN(fa[k].Age)) && (f.Age != fa[k].Age || f.Crown != fa[k].Crown)) fireDiffer++;
    }
    Check(fireDiffer == 0, name + ": burns are the same whichever tile is worked out first");
    var counts = new int[OpenLandRules.ClassNames.Length];
    foreach (var k in ca) counts[k]++;
    int land = pts.Count - counts[OpenLandRules.Water];
    Console.WriteLine($"  {name}: {secs:0.0} s for {size} x {size} blocks from cold caches; " +
        string.Join(", ", Enumerable.Range(1, counts.Length - 1).Where(k => counts[k] > 0).Select(k => $"{OpenLandRules.ClassNames[k]} {100.0 * counts[k] / Math.Max(1, land):0}%")));
    double meadows = 100.0 * (counts[OpenLandRules.GrazedMeadow] + counts[OpenLandRules.RiverMeadow] + counts[OpenLandRules.ValleyMeadow]) / Math.Max(1, land);
    if (name == "Wetterau")
        Check(meadows > 20, "The Wetterau's rich lowland is largely meadow (" + meadows.ToString("0") + " %)");
    // (the grazed belts' widths have floors in blocks, so at this 1:100 they cover more of the land than at 1:25: 16 % meadow
    // here against 9 % at 1:25, 28 November 2026)
    double closed = 100.0 * counts[OpenLandRules.ClosedForest] / Math.Max(1, land);
    if (name == "Central Finland")
        Check(closed > 75 && meadows < 20, "Central Finland stays forest (" + closed.ToString("0") + " % closed, " + meadows.ToString("0") + " % meadow)");
    if (name == "Wetterau")
        Check(counts[OpenLandRules.ValleyMeadow] * 100.0 / Math.Max(1, land) > 3, "The Wetterau's brooks have open valley floors");
    if (name == "Wetterau")
    {
        // an old road (made up, east-west through the box's middle) opens a grazed belt along it; roads are set before the
        // field's first tile or not at all
        var roaded = NewField(NewModel());
        roaded.RoadSegments = (x0, z0, x1, z1) => new[] { cx - 600, cz, cx + 600, cz, 2.0, 1 };
        int beside = 0, besideRoad = 0;
        for (double x = cx - 180; x < cx + 180; x += 3)
        {
            if (a.ClassOf(x, cz + 4) == OpenLandRules.GrazedMeadow) beside++;
            if (roaded.ClassOf(x, cz + 4) == OpenLandRules.GrazedMeadow) besideRoad++;
        }
        Check(besideRoad > beside + 20, "A road opens a grazed belt along it (" + besideRoad + " samples against " + beside + " without it)");
        bool threw = false;
        try { roaded.RoadSegments = null; } catch (InvalidOperationException) { threw = true; }
        Check(threw, "The roads are set before the field's first tile, or not at all");
        // the Earth tab's fill height and range: 0 m opens no grazed meadow (no roads here), no limit more than 80 blocks
        int Grazed(OpenLandField f) => pts.Where((p, k) => k % 3 == 0).Count(p => f.ClassOf(p.X, p.Z) == OpenLandRules.GrazedMeadow);
        int gNone = Grazed(NewField(NewModel(), fillMetres: 0)), gDefault = Grazed(a),
            gUnlimited = Grazed(NewField(NewModel(), rangeBlocks: 0));
        Check(gNone == 0 && gDefault > 0 && gUnlimited > gDefault,
            "Fill height 0 m opens no grazed meadow; an unlimited range opens more than 80 blocks (" + gNone + ", " + gDefault + ", " + gUnlimited + ")");
    }
    // the generalisation leaves no open speck of a single sample in forest (a patch reads at the game's scale); a meadow
    // reaching across a brook's or river's strip, or to water, is not one
    int lone = 0;
    var bySample = new Dictionary<(int, int), byte>();
    foreach (var (x, z) in pts) bySample[((int)Math.Floor(x / a.Spacing), (int)Math.Floor(z / a.Spacing))] = a.ClassOf(x, z);
    foreach (var ((si, sj), cl) in bySample)
    {
        if (cl == OpenLandRules.Water || OpenLandRules.TreeFactor(cl) >= 0.1 || cl == OpenLandRules.RiverMeadow || cl == OpenLandRules.ValleyMeadow) continue;
        bool alone = true, inside = true;
        for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) inside &= bySample.ContainsKey((si + dx, sj + dz));
        if (!inside) continue;   // the box's edge: its neighbours outside aren't known here
        for (int dz = -1; dz <= 1 && alone; dz++) for (int dx = -1; dx <= 1; dx++)
            if ((dz | dx) != 0 && bySample.TryGetValue((si + dx, sj + dz), out var nb)
                && (nb == cl || nb == OpenLandRules.Water || nb == OpenLandRules.RiverMeadow || nb == OpenLandRules.ValleyMeadow)) { alone = false; break; }
        if (alone) lone++;
    }
    Check(lone == 0, name + ": no open speck of a single sample (" + lone + ")");
    // what maps read (WM-0063): the model's TreeKeep is the field's, its forest map value the one the region maps get, and the
    // expected keep (coarse zooms) near the mean the classes keep (river and valley meadows aside, which it leaves out)
    var m = NewModel();
    var field = NewField(m);
    m.ForestRules = OpenLandRules.RulesVersion; m.OpenLand = field;
    int keepDiffer = 0; double keepSum = 0, expectedSum = 0, riverShare = 0; int landPts = 0;
    for (int k = 0; k < pts.Count; k += 7)
    {
        var (x, z) = pts[k];
        double keep = m.TreeKeep(x, z);
        if (keep != field.TreeKeep(x, z)) keepDiffer++;
        if (ca[k] == OpenLandRules.Water) continue;
        landPts++; keepSum += keep; expectedSum += m.TreeKeepExpected(x, z);
        if (ca[k] == OpenLandRules.RiverMeadow || ca[k] == OpenLandRules.ValleyMeadow) riverShare++;
    }
    Check(keepDiffer == 0, name + ": the model's TreeKeep is the field's");
    double meanKeep = keepSum / Math.Max(1, landPts), meanExpected = expectedSum / Math.Max(1, landPts);
    riverShare /= Math.Max(1, landPts);
    Console.WriteLine($"  {name}: tree keep {meanKeep:0.00} placed, {meanExpected:0.00} expected; river and valley meadows {100 * riverShare:0} %");
    Check(meanExpected >= meanKeep - 0.1 && meanExpected <= meanKeep + riverShare * (1 - OpenLandRules.TreeFactor(OpenLandRules.RiverMeadow)) + 0.1,
        name + ": the expected keep is near the placed classes' mean (" + meanExpected.ToString("0.00") + " against " + meanKeep.ToString("0.00") + ")");
    int vanillaValue = 120;
    double p0 = m.ForestPotentialBeforeFire(cx, cz, out _);
    Check(m.ForestMapValue(cx, cz, vanillaValue) == (int)Math.Clamp(p0 * OpenLandRules.Closed, 0, 255) && m.ForestMapValue(cx, cz, 0) == m.ForestMapValue(cx, cz, 255),
        name + ": under forest rules 1 the forest map is the closed forest's, whatever vanilla's value");
    // the vanilla pattern in the model: vanilla's value x the potential, every try kept, its own identity
    var vanillaField = NewField(m, vanillaPattern: true);
    m.OpenLand = vanillaField;
    Check(m.ForestMapValue(cx, cz, vanillaValue) == OpenLandRules.VanillaPattern(m.ForestPotential(cx, cz), vanillaValue)
        && m.ForestMapValue(cx, cz, 0) == 0 && m.TreeKeep(cx, cz) == 1 && m.TreeKeepExpected(cx, cz) == 1
        && m.ForestIdentity.Contains("pattern vanilla") && m.ForestIdentity != field.Identity,
        name + ": the vanilla pattern writes vanilla's value x the potential and keeps every try");
    m.ForestRules = 0; m.OpenLand = null;
    Check(m.ForestMapValue(cx, cz, vanillaValue) == (int)Math.Clamp(m.ForestPotential(cx, cz) * (110 + 0.6 * vanillaValue), 0, 255) && m.TreeKeep(cx, cz) == 1
        && m.ForestIdentity == "forest-rules-0", name + ": without forest rules the map scales vanilla's value and keeps every try");
}
Console.WriteLine($"OpenLandTests: ALL PASS ({passed} checks)");
