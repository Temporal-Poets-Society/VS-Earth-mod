using System.Collections.Concurrent;
using System.Globalization;
using EarthMap.Core;

// OreReach (EA-0227): how far a spawn is from the refractory brick inputs in a regional-rock world with real bauxite
// (decisions 0114 and 0119), offline, on Earth's terrain model and regional rock (geology rules 4 with the 30" rock set) as a new world
// builds them. From random dry-land spawns, rings in blocks out to --max, the nearest column whose rock holds each input
// within reach:
//   quartz      a host of vanilla's quartz deposit within the top 120 blocks (tier 1; panning sand or gravel gives it too)
//   clay        ground where vanilla's clay deposits may lie: its climate (rainfall at least 0.27 of the game's scale, a
//               yearly mean of at least -10 °C at the place's height, as RegionalGeologyTests' Eligibility reads vanilla) and
//               Earth's clay factor above 0 (SurfaceDeposits.ClayFactor); tier 1 (fire clay, and grog from a fired brick)
//   olivine     peridotite within the top 120 blocks (tiers 2 and 3)
//   ilmenite    a host of vanilla's ilmenite deposit within the top 120 blocks (tier 3)
//   kyanite     a host of Earth's kyanite or sillimanite (schist, gneiss) between 4 and 36 blocks down (their depth band)
//   andalusite  a host of Earth's andalusite (slate, phyllite, schist) in the same band
//   bauxite     a column inside one of the deposit catalogue's bauxite bodies as real bauxite plans them (decision 0119:
//               bauxite-rules-v1.json, the bodies at their real places and volume at the play style's scale)
// These are where each input can be, not where a deposit lies: a deposit then needs its own attempt there.
// "Within the top 120 blocks" is the deposit-depth census's window (docs/research/deposit-depths-2026-11-18). Hosts are the
// default install's blocks (Earth's required mods, no Geology Additions): Earth's own gneiss, schist and gypsum, and the
// other materials' vanilla stand-ins (geology-rules-v4.json "vanilla": gabbro basalt, diorite andesite, rhyolite granite,
// mudstone claystone, dolostone limestone).
//   OreReach <repo root> [--preset 1:100|1:10] [--spawns N] [--max blocks] [--data <ModData/earth>] [--seed N] [--explain]
//   (--explain: the first 20 spawns' own columns, bed by bed within reach)
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
string root = null, preset = "1:100", dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth");
int spawnCount = 300, maxBlocks = 65536; long seed = 12345; bool explain = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--preset") preset = args[++i];
    else if (args[i] == "--spawns") spawnCount = int.Parse(args[++i]);
    else if (args[i] == "--max") maxBlocks = int.Parse(args[++i]);
    else if (args[i] == "--data") dataFolder = args[++i];
    else if (args[i] == "--seed") seed = long.Parse(args[++i]);
    else if (args[i] == "--explain") explain = true;
    else root = args[i];
}
if (root == null) { Console.Error.WriteLine("usage: OreReach <repo root> [--preset 1:100|1:10] [--spawns N] [--max blocks] [--data folder] [--seed N]"); return 2; }
var sw = System.Diagnostics.Stopwatch.StartNew();
GroundTile.BudgetBytes = 4L << 30;

// ------------------------------------------------------------------ the world: the play style's ring and vertical scale
var (height, linear) = preset switch { "1:100" => (384, false), "1:10" => (1024, true), _ => throw new ArgumentException("--preset 1:100|1:10") };
SpawnSearch.SizeFor(preset.Split(':')[1], out int W, out int L, out _);
const int Sea = 110;
var data = EarthData.LoadFromFolder(root, true);
data.SetFineTemperature(true); data.SetFineRain(true); data.SetClimateFix(true);
var geometry = EarthLayout.Build(new LayoutInput
{
    WorldWidth = W, CwRingStart = (W - 2 * L) / 2, CwRingLength = 2 * L, CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwBandInner = 608,
}, data, out _);
// (the play styles' scales, as GroundCheck's presets; rivers are not carved, so valleys expose no deeper beds than the land)
var model = new TerrainModel(data, geometry, new VerticalScale(height, Sea, height - 2, 1000, 47, 20, linear), seed) { GutterSeabedY = Sea - 40 };
double metresPerBlock = Geo.EquatorMetres / (2.0 * L);
int ringStart = (W - 2 * L) / 2, ring = 2 * L;

string config = Path.Combine(root, "assets", "earth", "config");
var catalog = new RegionalGeologyCatalog(File.ReadAllText(Path.Combine(config, "geology-grids-v1.json")), File.ReadAllText(Path.Combine(config, "geology-rules-v4.json")));
string rockSet = Path.Combine(dataFolder, "ground", "global-rock-30s-1.egts");
if (!File.Exists(rockSet)) { Console.Error.WriteLine("no 30\" rock set at " + rockSet); return 2; }
catalog.AttachRocks(new RockMap(Path.GetFileName(rockSet), GroundTile.ReadAllFromFile(rockSet)));
var rock = new RockWorld(catalog, model, seed, 96);
var bauxite = new RealBauxite(File.ReadAllText(Path.Combine(config, "bauxite-rules-v1.json")));
var bauxiteCatalog = new OreDepositCatalog();
foreach (string f in Directory.GetFiles(Path.Combine(root, "assets", "earth", OreDepositCatalog.FolderFor(bauxite.Catalogue)), "*.json").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
    bauxiteCatalog.AddFile(Path.GetFileName(f), File.ReadAllText(f));
bauxite.KeepBauxite(bauxiteCatalog);
// the world's depth curve as a regional-rock world with real bauxite saves it (the default)
var bauxitePlan = new OreDepositPlan(bauxiteCatalog, new OreScale(geometry, DepthCurve.For(DepthCurve.Default, 1 / model.Vertical.Slope(0), Sea)), seed ^ RealBauxite.SeedSalt, 1);

// ------------------------------------------------------------------ hosts, by geology material
long Set(params string[] ids)
{
    long m = 0;
    foreach (var id in ids) { int i = catalog.Rules.MaterialIndex(id); if (i < 0) throw new ArgumentException("no material " + id); m |= 1L << i; }
    return m;
}
long all = (1L << catalog.Rules.Materials.Count) - 1;
// vanilla quartz.json's 13 rocks plus Earth's gneiss and schist (ground-rocks-deposits.json): every material but these
long quartz = all & ~Set("tuff", "halite", "gypsum", "marble");
long olivine = Set("peridotite");
// vanilla ilmenite.json's andesite, granite, basalt, peridotite, phyllite, slate, Earth's gneiss and schist, and the stand-ins
long ilmenite = Set("andesite", "granite", "basalt", "peridotite", "phyllite", "slate", "gneiss", "schist", "gabbro", "diorite", "rhyolite");
// earth-aluminosilicates.json: kyanite schist, gneiss (quartzite, which regional geology doesn't lay); sillimanite gneiss,
// schist; andalusite slate, phyllite, schist; depth 20 +- 16 blocks below the surface
long kyanite = Set("schist", "gneiss"), andalusite = Set("slate", "phyllite", "schist");
const int Reach = 120, BandTop = 4, BandBottom = 36;

string[] names = { "quartz", "clay", "olivine", "ilmenite", "kyanite or sillimanite", "andalusite", "bauxite" };
const int Quartz = 0, Clay = 1, Olivine = 2, Ilmenite = 3, Kyanite = 4, Andalusite = 5, Bauxite = 6, Inputs = 7;
const int LandBit = 1 << 8, RegionalBit = 1 << 9;

// what a column holds within reach, as bits (1 << input), with LandBit (dry land) and RegionalBit (regional bedrock)
int Eval(double x, double z)
{
    if (x < ringStart) x += ring; else if (x >= ringStart + ring) x -= ring;
    var c = model.GetColumn(x, z);
    if (c.Water != TerrainColumns.WaterNone) return 0;
    var s = rock.Sample(x, z, out var g);
    if (g.InGutter || g.BeyondPole) return 0;
    int h = LandBit;
    // real bauxite's bodies lie in whatever ground is there
    int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
    foreach (var b in bauxitePlan.BodiesNear(ix, iz, ix, iz))
        if (bauxitePlan.ColumnBlocks(b, ix, iz, out _, out _)) { h |= 1 << Bauxite; break; }
    if (!s.HasRegionalBedrock) return h;
    h |= RegionalBit;
    int top = Math.Min(c.Top, c.IceBottom - 1);
    Span<int> bounds = stackalloc int[BedLayout.MaxBeds];
    int n = rock.Beds.Column(s.Profile, top, x, z, g.Lat, g.Lon, bounds);
    long reach = 0, band = 0;
    for (int d = 0, bed = 0; d <= Reach && top - d >= 1; d++)
    {
        bed = rock.Beds.Bed(top - d, top, bounds, n, bed);
        long bit = 1L << s.Profile.MaterialOf(bed);
        reach |= bit;
        if (d >= BandTop && d <= BandBottom) band |= bit;
    }
    if ((reach & quartz) != 0) h |= 1 << Quartz;
    if ((reach & olivine) != 0) h |= 1 << Olivine;
    if ((reach & ilmenite) != 0) h |= 1 << Ilmenite;
    if ((band & kyanite) != 0) h |= 1 << Kyanite;
    if ((band & andalusite) != 0) h |= 1 << Andalusite;
    var climate = data.SampleClimate(g.Lat, g.Lon);
    if (climate.Rain / 255.0 >= .27 && climate.TMean - 0.0065 * Math.Max(0, c.Elev) >= -10 && c.IceBottom > c.Top
        && SurfaceDeposits.ClayFactor(s, rock.Site(x, z, out _)) > 0)
        h |= 1 << Clay;
    return h;
}

// ------------------------------------------------------------------ spawns: dry land, even by area between 56 S and 72 N
var rnd = new Random(1318);
var spawns = new List<(double Lat, double Lon, double X, double Z, bool Regional)>();
while (spawns.Count < spawnCount)
{
    double lat = Math.Asin(Math.Sin(-56 * Math.PI / 180) + rnd.NextDouble() * (Math.Sin(72 * Math.PI / 180) - Math.Sin(-56 * Math.PI / 180))) * 180 / Math.PI;
    double lon = -180 + rnd.NextDouble() * 360;
    geometry.FromGeo(lat, lon, out double x, out double z);
    int h = Eval(x, z);
    if ((h & LandBit) == 0) continue;
    spawns.Add((lat, lon, x, z, (h & RegionalBit) != 0));
}

// rings in blocks: every 32 to 1024, 128 to 8192, 512 to 32768, 2048 beyond; points on a ring as far apart as its step
static IEnumerable<(int Radius, int Step)> Rings(int max)
{
    for (int r = 0; r <= max;)
    {
        int step = r < 1024 ? 32 : r < 8192 ? 128 : r < 32768 ? 512 : 2048;
        yield return (r, step);
        r += step;
    }
}
var found = new double[spawns.Count, Inputs];
long evaluated = 0;
Parallel.For(0, spawns.Count, i =>
{
    var s = spawns[i];
    for (int k = 0; k < Inputs; k++) found[i, k] = double.PositiveInfinity;
    int need = (1 << Inputs) - 1;
    long count = 0;
    foreach (var (r, step) in Rings(maxBlocks))
    {
        int n = r == 0 ? 1 : Math.Max(8, (int)Math.Ceiling(2 * Math.PI * r / step));
        int hit = 0;
        for (int k = 0; k < n && (need & ~hit) != 0; k++)
        {
            double a = 2 * Math.PI * k / n;
            hit |= Eval(s.X + r * Math.Cos(a), s.Z + r * Math.Sin(a)) & need;
            count++;
        }
        for (int k = 0; k < Inputs; k++) if ((hit & (1 << k)) != 0) { found[i, k] = r; need &= ~(1 << k); }
        if (need == 0) break;
    }
    Interlocked.Add(ref evaluated, count);
});

// --explain: the first spawns' own columns, bed by bed within reach
if (explain)
{
    Span<int> bounds = stackalloc int[BedLayout.MaxBeds];
    foreach (var s in spawns.Take(20))
    {
        var c = model.GetColumn(s.X, s.Z);
        var smp = rock.Sample(s.X, s.Z, out var g);
        int top = Math.Min(c.Top, c.IceBottom - 1);
        var parts = new List<string>();
        if (smp.HasRegionalBedrock)
        {
            int n = rock.Beds.Column(smp.Profile, top, s.X, s.Z, g.Lat, g.Lon, bounds);
            string last = null; int from = 0;
            for (int d = 0, bed = 0; d <= Reach && top - d >= 1; d++)
            {
                bed = rock.Beds.Bed(top - d, top, bounds, n, bed);
                string m = catalog.Rules.Materials[smp.Profile.MaterialOf(bed)].Id;
                if (m != last) { if (last != null) parts.Add($"{last} {from}-{d - 1}"); last = m; from = d; }
            }
            parts.Add($"{last} {from}-");
        }
        Console.WriteLine($"  {s.Lat:0.0},{s.Lon:0.0} elev {c.Elev:0} m top {top}: {smp.Profile?.Id}: {string.Join(", ", parts)}");
    }
}

// ------------------------------------------------------------------ report
Console.WriteLine($"OreReach {preset}: {spawns.Count} dry-land spawns ({spawns.Count(s => s.Regional)} on regional bedrock), {metresPerBlock:0.#} m per block, " +
                  $"rings to {maxBlocks} blocks ({maxBlocks * metresPerBlock / 1000:0} km); {evaluated} columns in {sw.Elapsed.TotalSeconds:0} s");
string Q(List<double> d, double q)
{
    double v = d[Math.Min(d.Count - 1, (int)(q * (d.Count - 1)))];
    return double.IsInfinity(v) ? $"> {maxBlocks}" : $"{v:0}";
}
void Line(string name, Func<int, double> of)
{
    var d = Enumerable.Range(0, spawns.Count).Select(of).OrderBy(v => v).ToList();
    string Within(double b) => $"{100.0 * d.Count(v => v <= b) / d.Count,3:0}%";
    Console.WriteLine($"  {name,-24} blocks: median {Q(d, .5),7}, 75% {Q(d, .75),7}, 90% {Q(d, .9),7}; within 2k {Within(2000)}, 5k {Within(5000)}, 10k {Within(10000)}, 20k {Within(20000)}; none within {maxBlocks}: {100.0 * d.Count(double.IsInfinity) / d.Count:0}%");
}
for (int k = 0; k < Inputs; k++) { int kk = k; Line(names[k], i => found[i, kk]); }
double Slot(int i) => Math.Min(found[i, Bauxite], Math.Min(found[i, Kyanite], found[i, Andalusite]));
double Tier1(int i) => Math.Max(found[i, Quartz], found[i, Clay]);
Line("tier 1 (quartz and clay)", Tier1);
Line("bauxite's slot (any)", Slot);
Line("slot without andalusite", i => Math.Min(found[i, Bauxite], found[i, Kyanite]));
Line("tier 2 (+ olivine)", i => Math.Max(Tier1(i), Math.Max(found[i, Olivine], Slot(i))));
Line("tier 3 (+ ilmenite)", i => Math.Max(Math.Max(Tier1(i), found[i, Ilmenite]), Math.Max(found[i, Olivine], Slot(i))));
void Worst(string name, Func<int, double> of)
{
    var w = Enumerable.Range(0, spawns.Count).OrderByDescending(of).Take(10)
        .Select(i => $"{spawns[i].Lat:0.0},{spawns[i].Lon:0.0} {(double.IsInfinity(of(i)) ? ">" + maxBlocks : of(i).ToString("0"))}");
    Console.WriteLine($"  farthest {name}: {string.Join("; ", w)}");
}
Worst("tier 1", Tier1);
Worst("olivine", i => found[i, Olivine]);
Worst("bauxite's slot", Slot);
Worst("slot without andalusite", i => Math.Min(found[i, Bauxite], found[i, Kyanite]));
return 0;
