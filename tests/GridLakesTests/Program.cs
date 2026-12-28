using System.Reflection;
using System.Security.Cryptography;
using EarthMap;
using EarthMap.Core;
using EarthMap.Tests;

// EA-0406 (decision 0126): the 2' grid's lakes at their own depths (EarthParams.GridLakeRules 1), in a new world as the menu
// makes it with the built-in heights, where the grid draws every lake. The same params with GridLakeRules 0 are an older world.
// usage: GridLakesTests <repo root>
var t = new TestChecks("Grid lakes");
string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
string file = Path.Combine(root, "earthdata", GridLakeDepths.FileName);
var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);

// ---------------------------------------------------------------- the file
byte[] bytes = File.ReadAllBytes(file);
t.Check(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == "d02d47df7db2377650f10e6cb8d81e7518d66ad9261cac1f9bc893b87fd00118", $"{GridLakeDepths.FileName} is the baked file");
var depths = GridLakeDepths.Read(new MemoryStream(bytes), data.TerrainW);
t.Check(depths.Count == 168387, $"{depths.Count} cells");
t.Check(Refused(() => GridLakeDepths.Read(new MemoryStream(bytes), data.TerrainW * 2)), "a file for another grid is refused");
t.Check(Refused(() => GridLakeDepths.Read(new MemoryStream(bytes[..^100]), data.TerrainW)), "a file cut short is refused");
double Depth(double lat, double lon) => depths.At(lat, lon, out _);
double Flow(double lat, double lon) { depths.At(lat, lon, out double q); return q; }
t.Check(Depth(53.3, 108.2) == 0 && Depth(41.5, 50.8) == 0 && Depth(47.7, -87.5) == 0, "Baikal, the Caspian and Superior, whose floors ETOPO has, have no depth in it");
t.Check(Depth(48, 10) == 0 && Depth(89.999, 179.999) == 0 && Depth(-89.999, -179.999) == 0, "no depth on land or at the grid's corners");
t.Check(Math.Abs(Flow(47.7, -87.5) / 9162 - 1) < .03 && Math.Abs(Flow(52.3, -97.5) / 2421 - 1) < .03, $"Superior's outflow {Flow(47.7, -87.5):F0} m3/s, Winnipeg's {Flow(52.3, -97.5):F0} (HydroLAKES: 9162, 2421)");
t.Check(Flow(41.5, 50.8) == 0 && Flow(42.45, 77.2) == 0 && Flow(48, 10) == 0, "a salt lake and land have no outflow");

// ---------------------------------------------------------------- the worlds
var fixture = new RealFixture { Name = "grid-lakes", Kind = "lakes", Seed = 1318 };
var world = RealWorlds.NewParams(root, data, fixture);
t.Check(world.Params.GridLakeRules == TerrainModel.GridLakeRulesVersion, "a new world takes the newest grid lake rules");
TerrainModel Model(int rules)
{
    var p = RealWorlds.FromBytes(root, fixture, world.Bytes).Params;
    p.GridLakeRules = rules;
    return p.BuildModel(data);
}
TerrainModel now = Model(1), old = Model(0);
var geo = now.Geometry;

// open water of each lake: its depth there (m, HydroLAKES' mean laid deeper offshore; Baikal's and the Caspian's ETOPO's) and
// in blocks as deep as a sea of that depth, and a block deeper than its river (Winnipeg, Erie, Chad; as in default worlds)
foreach (var (name, lat, lon, from, to) in new[] { ("Victoria", -1.0, 33.0, 8, 12), ("Tanganyika", -6.6, 29.8, 24, 30), ("Malawi", -11.5, 34.35, 18, 24),
    ("Issyk-Kul", 42.45, 77.2, 20, 24), ("Van", 38.6, 42.8, 16, 21), ("Winnipeg", 52.3, -97.5, 9, 9), ("Erie", 42.2, -81.2, 10, 11), ("Chad", 13.3, 14.2, 8, 8), ("Khanka", 45.0, 132.4, 4, 4), ("Balkhash", 45.95, 73.9, 4, 5),
    ("Baikal", 53.3, 108.2, 28, 34) })
{
    geo.FromGeo(lat, lon, out double x, out double z);
    var depth = new List<int>();
    for (int i = -20; i <= 20; i += 4)
        for (int j = -20; j <= 20; j += 4)
        {
            var c = now.GetColumn(x + i, z + j);
            if (IsLake(c)) depth.Add(c.WaterTop - c.Top);
        }
    depth.Sort();
    int mid = depth.Count > 60 ? depth[depth.Count / 2] : -1;
    t.Check(mid >= from && mid <= to, $"{name} is {mid} blocks deep offshore ({from} to {to})");
}

// shores, water and land are the older world's: only the bed under a grid lake differs, and no step of it is a wall
// and no water beside land is deep
var fields = typeof(TerrainModel.Column).GetFields(BindingFlags.Public | BindingFlags.Instance);
int lakes = 0, deeper = 0, moved = 0, steepest = 0, edges = 0, edgeDepth = 0;
foreach (var (lat, lon) in new[] { (-0.40, 32.60), (-6.0, 29.4), (42.45, 76.4), (38.6, 42.4), (51.5, -96.7), (31.5, 35.5), (46.4, 6.5), (60.4, 5.3), (45.0, 60.0) })
{
    geo.FromGeo(lat, lon, out double x0, out double z0);
    var above = new TerrainModel.Column[160];
    for (int j = 0; j < 160; j++)
    {
        int before = int.MinValue;
        TerrainModel.Column left = default;
        for (int i = 0; i < 160; i++)
        {
            var a = old.GetColumn(Math.Floor(x0) + i + .5, Math.Floor(z0) + j + .5);
            var b = now.GetColumn(Math.Floor(x0) + i + .5, Math.Floor(z0) + j + .5);
            bool lake = IsLake(a);
            foreach (var f in fields)
                if (!(lake && f.Name is "Top" or "Elev") && !Equals(f.GetValue(a), f.GetValue(b))) moved++;
            if (lake) { lakes++; if (a.Top != b.Top) deeper++; }
            if (lake && before != int.MinValue) steepest = Math.Max(steepest, Math.Abs(b.Top - before));
            before = lake ? b.Top : int.MinValue;
            if (i > 0) Edge(left, b);
            if (j > 0) Edge(above[i], b);
            left = above[i] = b;
        }
    }
}
void Edge(in TerrainModel.Column a, in TerrainModel.Column b)
{
    if (IsLake(a) == IsLake(b) || (IsLake(a) ? b : a).Water != 0) return;
    var water = IsLake(a) ? a : b;
    edges++;
    edgeDepth = Math.Max(edgeDepth, water.WaterTop - water.Top);
}
t.Check(lakes > 20000 && deeper > lakes / 4, $"the bed moved under {deeper} of {lakes} lake columns");
t.Check(moved == 0, $"shores, water levels, rivers and land are the older world's ({moved} values differ)");
t.Check(steepest <= 4, $"the steepest step of a bed is {steepest} blocks");
t.Check(edges > 500 && edgeDepth <= 4, $"the deepest water beside land is {edgeDepth} blocks, of {edges} lake edges");

// ---------------------------------------------------------------- the rock layers' reference
GeologyReference Rock(TerrainModel m) => new(m, world.Params.NoiseSeed, geo.BlocksPerDegreeZ * .5, .6, .6, 0, 0);
GeologyReference rockNow = Rock(now), rockOld = Rock(old);
foreach (var (name, lat, lon, level, pulled) in new[] { ("Victoria", -1.0, 33.0, 1134.0, 5), ("Winnipeg", 52.3, -97.5, 217.0, 5), ("Khanka", 45.0, 132.4, 69.0, 5) })
{
    geo.FromGeo(lat, lon, out double x, out double z);
    rockNow.At(x, z, out double a, out _);
    rockOld.At(x, z, out double b, out _);
    double y = now.Vertical.Y(level);
    t.Check(Math.Abs(a - y) < 8, $"{name}: the rock layers hang from {a:F1}, the country round the lake (its level {y:F1})");
    t.Check(a - b > pulled, $"{name}: an older world's hang {a - b:F1} blocks lower, as before");
}
geo.FromGeo(48.0, 103.0, out double lx, out double lz);
rockNow.At(lx, lz, out double land, out double thick);
rockOld.At(lx, lz, out double landOld, out double thickOld);
t.Check(land == landOld && thick == thickOld, "away from lakes the rock layers are the older world's");

// ---------------------------------------------------------------- salt lake rules 1 (EA-0206, decision 0150)
t.Check(world.Params.SaltLakeRules == SaltLakes.RulesVersion, "a new world takes the newest salt lake rules");
{
    var p = RealWorlds.FromBytes(root, fixture, world.Bytes).Params; p.SaltLakeRules = 0; TerrainModel asBefore = p.BuildModel(data);
    string Waters(TerrainModel m, double lat, double lon)
    {
        geo.FromGeo(lat, lon, out double x, out double z); var seen = new SortedSet<int>();
        for (int i = -8; i <= 8; i += 4) for (int j = -8; j <= 8; j += 4) if (m.GetColumn(x + i, z + j) is { River: false, Water: not 0 } c) seen.Add(c.Water);
        return string.Join("+", seen);
    }
    const string fresh = "2", salt = "3";
    foreach (var (name, lat, lon, want) in new[] { ("Balkhash", 45.95, 73.9, fresh), ("Issyk-Kul", 42.45, 77.2, fresh), ("Qinghai", 36.88, 100.2, fresh), ("Turkana", 3.6, 36.05, fresh), ("Khyargas", 49.2, 93.3, fresh), ("Alakol", 46.1, 81.75, fresh),
        ("Lagoa Mirim", -32.8, -53.1, fresh), ("Vansjo", 59.41, 10.88, fresh), ("the Dead Sea", 31.5, 35.49, salt), ("Urmia", 37.7, 45.4, salt), ("Van", 38.6, 42.8, salt), ("Great Salt Lake", 41.1, -112.5, salt), ("Mar Chiquita", -30.7, -62.6, salt), ("Kara-Bogaz-Gol", 41.4, 53.6, salt), ("the Caspian", 41.8, 50.9, salt) })
    {
        t.Check(Waters(now, lat, lon) == want, $"{name} is {(want == fresh ? "fresh" : "salt")} water ({Waters(now, lat, lon)})");
        t.Check(Waters(asBefore, lat, lon) == salt, $"{name} is salt in a world made before ({Waters(asBefore, lat, lon)})");
    }
    t.Check(SaltLakes.At(41.8, 50.9) == SaltLakes.Water.Sea && SaltLakes.At(41.4, 53.6) == SaltLakes.Water.Salt && SaltLakes.At(19.5, -99.0) == SaltLakes.Water.Fresh, "the Caspian is as the sea but for its brine bay; Texcoco is fresh");
}

// ---------------------------------------------------------------- a world without its file
var without = EarthData.Load(name => name == GridLakeDepths.FileName || !File.Exists(Path.Combine(root, "earthdata", name)) ? null : File.OpenRead(Path.Combine(root, "earthdata", name)), true);
t.Check(RealWorlds.NewParams(root, without, fixture).Params.GridLakeRules == 0, "a new world without the file keeps the old beds");
t.Check(Refused(() => world.Params.BuildModel(without)), "a world made with the file is not built without it");
return t.Summary();

// (TerrainColumns.WaterLake and WaterSaltLake)
static bool IsLake(TerrainModel.Column c) => c.Water is 2 or 3 && !c.River;

static bool Refused(Action read)
{
    try { read(); return false; }
    catch (IOException) { return true; }
    catch (InvalidDataException) { return true; }
}
