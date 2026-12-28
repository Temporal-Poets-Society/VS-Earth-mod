using System.Globalization;
using System.Reflection;
using EarthMap;
using EarthMap.Core;

// Decision 0110: where a road file's roads meet water in a new Earth world, offline. A new world of the play style
// (earth-10 by default: 1:10) as this build's WorldParamsBuilder makes it, its terrain model as a server builds it
// (tests/SavedWorldDigestTests' Build), then every road's centre line walked a block at a time: each run of columns with
// water over the ground (TerrainModel.GetColumn: WaterTop above Top) is a crossing when short and a stretch in the water when
// long. Prints the runs by length and kind (river, lake, sea) and the longest with their places, and the road columns
// (RoadCourses, the roads rules' widths) that are fords and under deeper water.
//   dotnet run -c Release --project tools\RoadProbe -- <repo root> <road file> [play style] [roads-rules json]
//   dotnet run -c Release --project tools\RoadProbe -- <repo root> --water <west,south,east,north>[;<box>...] <out.npy or folder> [play style]
//     Earth's drawn water on the 3" grid (1200 cells a degree) of the box, for the atlas's road courses
//     (scripts/roads-places/route_fine.py): per cell, from its 2 x 2 columns at 1:10, 3 sea or 2 lake where at least two are,
//     else 1 where any has water (a river, or a lake's or the sea's edge), else 0; rows from the north, as a .npy of bytes. Into a
//     folder each box goes as earth-water-<west>-<south>-<east>-<north>.npy, written whole or not at all; one that is there stays.
//     --river-water instead of --water looks only at the cells near a river as laid and calls every other one 0 (some ten times
//     faster: for the scales of which only the rivers are asked, EA-0493).
//   dotnet run -c Release --project tools\RoadProbe -- <repo root> --rivers <out.npz> [play style]
//     Earth's river courses as that world lays them (river bend rules and all, EA-0493), for the same scripts: per reach its
//     flow q (m3/s) and off (its first vertex; one more at the end), per vertex lon, lat and w (the water mask's half width, 5 m
//     units, 0 none). A reach the world does not draw is left out.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
if (args.Length > 2 && args[1] == "--stairs") return Stairs(root, args[2], args.Length > 3 ? args[3] : "earth", args.Length > 4 ? int.Parse(args[4]) : 30);
if (args.Length > 3 && args[1] is "--water" or "--river-water") return WaterGrid(root, args[2], args[3], args.Length > 4 ? args[4] : "earth-10", args[1] == "--river-water");
if (args.Length > 2 && args[1] == "--rivers") return RiverLines(root, args[2], args.Length > 3 ? args[3] : "earth-10");
if (args.Length > 2 && args[1] == "--map") return RoadMap(root, args[2], args.Length > 3 ? int.Parse(args[3]) : 24, args.Length > 4 ? args[4] : null, args.Length > 5 ? args[5] : "earth-10");
string roadFile = args.Length > 1 ? args[1] : Path.Combine(root, "tests", "fixtures", RoadData.Newest.Name);
string style = args.Length > 2 ? args[2] : "earth-10";
string rulesFile = args.Length > 3 ? args[3] : Path.Combine(root, "assets", "earth", "config", "roads-rules-v1.json");
var (_, model) = WorldModel(root, style);
var roads = RoadData.Read(File.ReadAllBytes(roadFile), Path.GetFileName(roadFile));
var rules = new RoadRules(File.ReadAllText(rulesFile), 1);
var geo = model.Geometry;
Console.WriteLine($"world {style}: {geo.BlocksPerDegreeZ:F0} blocks a degree");

// ---------------------------------------------------------------- the centre lines, a block at a time
int WaterKind(in TerrainModel.Column c) => c.WaterTop < 0 || c.WaterTop <= c.Top ? 0 : c.River ? 1 : c.Water == 1 ? 3 : c.Water >= 2 ? 2 : 4;
string[] kindName = { "dry", "river", "lake", "sea", "other water" };
var runs = new List<(double Len, int Kind, int MaxDepth, double Lat, double Lon, string Road)>();
double walked = 0;
for (int t = 0; t < roads.Cols * roads.Rows; t++)
    foreach (var piece in roads.Tile(t))
    {
        var road = roads.Roads[piece.Road];
        if (rules.For(road).Surface == RoadRules.None) continue;
        string label = RoadData.Kinds[road.Kind] + " (" + road.Source + (road.Name.Length > 0 ? ", " + road.Name : "") + ")";
        double runLen = 0; int runKind = 0, runDepth = 0; double runLat = 0, runLon = 0;
        for (int k = 1; k < piece.Lon.Length; k++)
        {
            geo.FromGeo(piece.Lat[k - 1], piece.Lon[k - 1], out double ax, out double az);
            geo.FromGeo(piece.Lat[k], piece.Lon[k], out double bx, out double bz);
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            int n = Math.Max(1, (int)Math.Ceiling(len));
            for (int i = 0; i < n; i++)
            {
                double x = ax + (bx - ax) * i / n, z = az + (bz - az) * i / n;
                var c = model.GetColumn(Math.Floor(x), Math.Floor(z));
                int kind = WaterKind(c);
                walked += len / n;
                if (kind != 0)
                {
                    if (runLen == 0) { runKind = kind; runDepth = 0; var g = geo.ToGeo(x, z); runLat = g.Lat; runLon = g.Lon; }
                    runLen += len / n;
                    runDepth = Math.Max(runDepth, c.WaterTop - c.Top);
                }
                else if (runLen > 0)
                {
                    runs.Add((runLen, runKind, runDepth, runLat, runLon, label));
                    runLen = 0;
                }
            }
        }
        if (runLen > 0) runs.Add((runLen, runKind, runDepth, runLat, runLon, label));
    }
Console.WriteLine($"centre lines walked: {walked / 1000:F0} thousand blocks; {runs.Count} runs in water, {runs.Sum(r => r.Len) / 1000:F1} thousand blocks");
foreach (var g in runs.GroupBy(r => r.Kind).OrderBy(g => g.Key))
{
    var lens = g.Select(r => r.Len).ToArray();
    Console.WriteLine($"  {kindName[g.Key],-12} {g.Count(),5} runs, {lens.Sum():F0} blocks; up to 12 blocks {lens.Count(l => l <= 12)} ({lens.Where(l => l <= 12).Sum():F0} blocks), 12-40 {lens.Count(l => l > 12 && l <= 40)} ({lens.Where(l => l > 12 && l <= 40).Sum():F0}), over 40 {lens.Count(l => l > 40)} ({lens.Where(l => l > 40).Sum():F0}); 1 block deep at most {g.Count(r => r.MaxDepth <= 1)}");
}
Console.WriteLine("longest runs:");
foreach (var r in runs.OrderByDescending(r => r.Len).Take(25))
    Console.WriteLine($"  {r.Len,6:F0} blocks of {kindName[r.Kind]}, up to {r.MaxDepth} deep, from {r.Lat:F4} {r.Lon:F4}: {r.Road}");

// ---------------------------------------------------------------- the road columns as RoadPass lays them
var courses = new RoadCourses(roads, rules, geo);
var chunks = new HashSet<(int, int)>();
for (int t = 0; t < roads.Cols * roads.Rows; t++)
    foreach (var piece in roads.Tile(t))
        for (int k = 1; k < piece.Lon.Length; k++)
        {
            // every chunk along the segment (sampled every 8 blocks) and its neighbours
            geo.FromGeo(piece.Lat[k - 1], piece.Lon[k - 1], out double ax, out double az);
            geo.FromGeo(piece.Lat[k], piece.Lon[k], out double bx, out double bz);
            int n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az)) / 8));
            for (int i = 0; i <= n; i++)
            {
                double x = ax + (bx - ax) * i / n, z = az + (bz - az) * i / n;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) chunks.Add(((int)Math.Floor(x / 32) + dx, (int)Math.Floor(z / 32) + dz));
            }
        }
var surface = new byte[1024];
long cols = 0, fords = 0, deep = 0;
var fordKinds = new long[5];
foreach (var (cx, cz) in chunks)
{
    if (courses.Lay(cx * 32, cz * 32, surface) == 0) continue;
    for (int i = 0; i < 1024; i++)
    {
        if (surface[i] == RoadRules.None) continue;
        var c = model.GetColumn(cx * 32 + (i & 31), cz * 32 + (i >> 5));
        cols++;
        int kind = WaterKind(c);
        if (kind == 0) continue;
        if (c.WaterTop - c.Top <= rules.FordDepth) { fords++; fordKinds[kind]++; } else deep++;
    }
}
Console.WriteLine($"road columns: {cols}, fords {fords} ({string.Join(", ", Enumerable.Range(1, 4).Where(k => fordKinds[k] > 0).Select(k => kindName[k] + " " + fordKinds[k]))}), under deeper water {deep}");

// ---------------------------------------------------------------- the roads' heights as RoadPass shapes them (EA-0212, EA-0213)
// RoadCourses with the model's columns (straightened courses, a height per station), each dry road column off the bridges cut
// or raised to it as RoadPass does, never below the water beside it: how far the ground moves, the steps (stairs) and any
// step of two blocks or more between road neighbours.
{
    RoadBridges.ColumnAt column = (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop); };
    var bridgesHere = new RoadBridges(roads, rules, geo, column);
    bool ByBridge(double x, double z)
    {
        foreach (var b in bridgesHere.Near((int)Math.Floor(x) & ~31, (int)Math.Floor(z) & ~31))
            if (x >= b.MinX - 4 && x <= b.MaxX + 4 && z >= b.MinZ - 4 && z <= b.MaxZ + 4) return true;
        return false;
    }
    var shaped = new RoadCourses(roads, rules, geo, column, ByBridge);
    var cells = new RoadCourses.Cell[34 * 34];
    var target = new int[34 * 34];
    long laid = 0, onBridges = 0, steps = 0, jumps = 0, wetRoad = 0;
    var moved = new long[6];   // 0, 1, 2, 3-5, 6-10, over 10 blocks
    int maxCut = 0, maxRaise = 0;
    string cutAt = "", raiseAt = "", jumpAt = "";
    foreach (var (cx, cz) in chunks)
    {
        int x0 = cx * 32 - 1, z0 = cz * 32 - 1;
        if (shaped.Lay(x0, z0, 34, cells) == 0) continue;
        var near = bridgesHere.Near(cx * 32, cz * 32);
        for (int i = 0; i < 34 * 34; i++)
        {
            target[i] = -1;
            var cell = cells[i];
            if (cell.Surface == RoadRules.None) continue;
            int x = x0 + i % 34, z = z0 + i / 34;
            var c = model.GetColumn(x, z);
            bool inWindow = i % 34 >= 1 && i % 34 <= 32 && i / 34 >= 1 && i / 34 <= 32;
            if (c.WaterTop > c.Top) { if (inWindow) wetRoad++; continue; }
            bool bridged = false;
            int floor = -1;
            foreach (var b in near)
            {
                int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
                if (k < 0) continue;
                if (RoadBridges.Plan(b, k, outer, c.Top, false).TopY >= 0) bridged = true;
                else floor = Math.Max(floor, RoadBridges.TopBlock(b.Surface[k], out _));
            }
            bool inside = i % 34 >= 1 && i % 34 <= 32 && i / 34 >= 1 && i / 34 <= 32;
            if (bridged) { if (inside) onBridges++; continue; }
            int beside = -1;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var n = model.GetColumn(x + dx, z + dz);
                if (n.WaterTop > n.Top) beside = Math.Max(beside, n.WaterTop);
            }
            int r = Math.Max(Math.Max(cell.Height >= 0 ? cell.Height : c.Top, beside), floor);
            target[i] = r;
            if (!inside) continue;
            laid++;
            int d = r - c.Top, a = Math.Abs(d);
            moved[a == 0 ? 0 : a == 1 ? 1 : a == 2 ? 2 : a <= 5 ? 3 : a <= 10 ? 4 : 5]++;
            var g = geo.ToGeo(x, z);
            if (-d > maxCut) { maxCut = -d; cutAt = $"{g.Lat:F4} {g.Lon:F4}"; }
            if (d > maxRaise) { maxRaise = d; raiseAt = $"{g.Lat:F4} {g.Lon:F4}"; }
        }
        for (int lz = 1; lz <= 32; lz++)
            for (int lx = 1; lx <= 32; lx++)
            {
                int i = lz * 34 + lx;
                if (target[i] < 0) continue;
                foreach (int j in new[] { i + 1, i + 34 })
                {
                    if (target[j] < 0) continue;
                    int step = Math.Abs(target[j] - target[i]);
                    if (step == 1) steps++;
                    else if (step > 1)
                    {
                        jumps++;
                        if (jumpAt.Length == 0) { var g = geo.ToGeo(x0 + lx, z0 + lz); jumpAt = $" (first at {g.Lat:F4} {g.Lon:F4}, {step} blocks)"; }
                    }
                }
            }
    }
    var (_, _, straightened, offWater) = shaped.Loaded();
    Console.WriteLine($"road heights: {laid} dry road columns off the bridges ({onBridges} left to bridges, {wetRoad} in water); ground moved 0: {moved[0]}, 1: {moved[1]}, 2: {moved[2]}, 3-5: {moved[3]}, 6-10: {moved[4]}, over 10: {moved[5]}; deepest cut {maxCut} ({cutAt}), highest fill {maxRaise} ({raiseAt})");
    Console.WriteLine($"  road neighbours a block apart (stairs): {steps}; two or more apart: {jumps}{jumpAt}; course vertices straightened out: {straightened}; points moved off water: {offWater}");
}

// ---------------------------------------------------------------- a bridge at every crossing, whatever its recorded kind
var shaper = new RoadBridges(roads, rules, geo, (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop); });
int crossingsSeen = 0;
var built = new List<(RoadBridges.Bridge B, RoadData.Crossing C)>();
for (int t = 0; t < roads.Cols * roads.Rows; t++)
    foreach (var piece in roads.Tile(t))
    {
        var way = rules.For(roads.Roads[piece.Road]);
        if (way.Surface == RoadRules.None) continue;
        foreach (var c in piece.Crossings)
        {
            crossingsSeen++;
            var b = shaper.Shape(piece, c.Vertex, way.Width);
            if (b != null) { b.Road = piece.Road; built.Add((b, c)); }
        }
    }
// recorded bridges that get none: the water along the road at the crossing (top/water per column)
for (int t = 0; t < roads.Cols * roads.Rows; t++)
    foreach (var piece in roads.Tile(t))
        foreach (var c in piece.Crossings)
        {
            if (c.Kind != 0 || built.Any(x => x.C.Equals(c) && x.B.Road == piece.Road)) continue;
            int v = c.Vertex, a = Math.Max(0, v - 1), z = Math.Min(piece.Lon.Length - 1, v + 1);
            geo.FromGeo(piece.Lat[v], piece.Lon[v], out double px, out double pz);
            geo.FromGeo(piece.Lat[a], piece.Lon[a], out double ax, out double az);
            geo.FromGeo(piece.Lat[z], piece.Lon[z], out double bx, out double bz);
            double l = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            var prof = Enumerable.Range(-12, 25).Select(s => { var col = model.GetColumn(Math.Floor(px + s * (bx - ax) / l), Math.Floor(pz + s * (bz - az) / l)); return col.WaterTop > col.Top ? (col.WaterTop - col.Top).ToString() : "."; });
            Console.WriteLine($"  recorded bridge without one at {piece.Lat[v]:F4} {piece.Lon[v]:F4} ({roads.Roads[piece.Road].Name}): water depth along the road {string.Join("", prof)}");
        }
Console.WriteLine($"bridges: {built.Count} of {crossingsSeen} crossings would get one if a bridge were recorded there (the rest: no water near the crossing, wider than {rules.BridgeMaxSpan}, or an approach that can't reach the ground)");
foreach (var (b, c) in built.OrderByDescending(x => x.B.Length))
{
    var g = geo.ToGeo(b.X0, b.Z0);
    // the lowest block over the water that is not a pier (the arches' undersides), and the steepest step of the deck
    int lowest = int.MaxValue, steepest = 0;
    for (int k = b.Lo; k <= b.Hi; k++) if (b.Parts[k] == RoadBridges.Part.Arch) lowest = Math.Min(lowest, b.SoffitY[k]);
    for (int k = 1; k < b.Span; k++) steepest = Math.Max(steepest, Math.Abs(b.Surface[k] - b.Surface[k - 1]));
    // every column of the bridge over water as the model has it (a skewed river runs under the deck's outer columns past the
    // abutments too): the least air between the water and the lowest bridge block that is not a pier or an abutment
    int wetCols = 0, under3 = 0, leastAir = int.MaxValue;
    string worst = "";
    // the highest block of every column of the bridge (the model's ground), for blocks standing out above all their neighbours
    var tops = new Dictionary<(int, int), int>();
    for (int x = (int)Math.Floor(b.MinX); x <= (int)Math.Ceiling(b.MaxX); x++)
        for (int z = (int)Math.Floor(b.MinZ); z <= (int)Math.Ceiling(b.MaxZ); z++)
        {
            int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
            if (k < 0) continue;
            var col = model.GetColumn(x, z);
            var whole = RoadBridges.Plan(b, k, outer, col.Top, col.WaterTop > col.Top);
            if (whole.TopY >= 0) tops[(x, z)] = whole.Highest;
            if (b.Parts[k] is RoadBridges.Part.Pier or RoadBridges.Part.Abutment) continue;
            if (col.WaterTop <= col.Top) continue;
            var plan = RoadBridges.Plan(b, k, outer, col.Top, true);
            if (plan.TopY < 0) continue;
            int low = plan.SoffitY >= 0 ? plan.SoffitY : plan.FillFrom <= plan.FillTo ? plan.FillFrom : plan.TopY;
            int air = low - col.WaterTop - 1;
            wetCols++;
            if (air < leastAir) worst = $" (worst: station {k} of {b.Span}, {b.Parts[k]}, water top {col.WaterTop} under block {low}{(col.River ? ", river" : col.Water == 1 ? ", sea" : ", lake or pond")})";
            leastAir = Math.Min(leastAir, air);
            if (air < rules.BridgeClearance) under3++;
        }
    // a block standing out of a wall: higher than both its neighbours on a line along x or z (the end of a parapet, higher
    // than the deck beside it and the open column past it, is not one)
    int lone = 0;
    string loneAt = "";
    foreach (var ((x, z), t) in tops)
        foreach (var (a, c2) in new[] { ((x + 1, z), (x - 1, z)), ((x, z + 1), (x, z - 1)) })
            if (tops.TryGetValue(a, out int ta) && tops.TryGetValue(c2, out int tc) && t > ta && t > tc)
            {
                lone++;
                if (loneAt.Length == 0) loneAt = $" (first at {x},{z})";
                break;
            }
    Console.WriteLine($"  {b.Length,3} long abutment to abutment ({b.Hi - b.Lo + 1} over the river) along {(b.UX != 0 ? "x" : "z")}, arches {string.Join("+", b.Arches)}; water top {b.Level}, arches spring at {b.Spring} (lowest arch block {lowest}: {lowest - b.Level - 1} clear; over the water anywhere on the deck {(wetCols > 0 ? leastAir : -1)} clear, {under3} of {wetCols} columns under {rules.BridgeClearance}{(under3 > 0 ? worst : "")}; {lone} blocks standing out of a wall{loneAt}), deck block {b.Deck}; approaches {b.ApproachBefore} at 1 in {b.RunBefore} and {b.ApproachAfter} at 1 in {b.RunAfter} (4 lengths {4 * b.Length}), ground at their feet {b.Ground[0]} and {b.Ground[^1]}, steepest step {steepest / 2.0} block; flow {c.Flow} m3/s, {(c.Kind == RoadData.CrossingUnknown ? "none known" : RoadData.CrossingKinds[c.Kind])}; {g.Lat:F4} {g.Lon:F4} {RoadData.Kinds[roads.Roads[b.Road].Kind]} {roads.Roads[b.Road].Name}");
    if (c.Kind == 0)
    {
        // the recorded bridges in elevation: each station's ground (#), water (~), arch (A, stairs / \, top slab =), pier (|),
        // deck (D, half step d), parapet (P); rows from the deck's parapet down to the bed
        int yTop = b.Surface.Max() / 2 + 1, yBottom = b.Ground.Min();
        for (int y = yTop; y >= yBottom; y--)
        {
            var row = new System.Text.StringBuilder();
            for (int k = 0; k < b.Span; k++)
            {
                var plan = RoadBridges.Plan(b, k, false, b.Ground[k], b.Water[k]);
                var edge = RoadBridges.Plan(b, k, true, b.Ground[k], b.Water[k]);
                char ch = ' ';
                if (y <= b.Ground[k]) ch = '#';
                else if (b.Water[k] && y <= b.Level) ch = '~';
                if (plan.TopY >= 0)
                {
                    if (y >= plan.FillFrom && y <= plan.FillTo) ch = b.Parts[k] == RoadBridges.Part.Pier ? '|' : b.Parts[k] == RoadBridges.Part.Arch ? 'A' : 'E';
                    if (y == plan.SoffitY) ch = plan.Shape switch { RoadBridges.Soffit.SlabTop => '=', RoadBridges.Soffit.StairBack => '/', RoadBridges.Soffit.StairFore => '\\', _ => 'A' };
                    if (y == plan.TopY) ch = plan.TopHalf ? 'd' : 'D';
                    if (edge.Parapet && y == edge.TopY + 1) ch = 'P';
                }
                row.Append(ch);
            }
            Console.WriteLine($"    {y,4} {row}");
        }
        // each station's point on the course (world blocks), for drawing what a world built there
        var stations = Enumerable.Range(0, b.Span).Select(k => { RoadBridges.PointAt(b.LX, b.LZ, b.LA, b.First + k, out double sx, out double sz); return $"{sx:F1},{sz:F1}"; });
        Console.WriteLine("    stations: " + string.Join(" ", stations));
    }
}
return 0;

// ---------------------------------------------------------------- Earth's water on the 3" grid
static int WaterGrid(string root, string boxes, string outPath, string style, bool riversOnly)
{
    var (data, model) = WorldModel(root, style);
    foreach (string box in boxes.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
        string file = Directory.Exists(outPath) ? Path.Combine(outPath, "earth-water-" + box.Replace(',', '-') + ".npy") : outPath;
        if (file != outPath && File.Exists(file)) continue;
        WaterBox(model, box, file + ".part", riversOnly);
        File.Move(file + ".part", file, true);
    }
    return 0;
}

static void WaterBox(TerrainModel model, string box, string outPath, bool riversOnly)
{
    var b = box.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
    const int Res = 1200;
    int w = (int)Math.Round((b[2] - b[0]) * Res), h = (int)Math.Round((b[3] - b[1]) * Res);
    var geo = model.Geometry;
    var grid = new byte[(long)w * h];
    var started = DateTime.UtcNow;
    var near = riversOnly ? NearRivers(model, b, w, h, Res) : null;
    Rows(h, r =>
    {
        var counts = new int[4];
        for (int c = 0; c < w; c++)
        {
            if (near != null && !near[(long)r * w + c]) continue;
            Array.Clear(counts);
            for (int sy = 0; sy < 2; sy++)
                for (int sx = 0; sx < 2; sx++)
                {
                    double lon = b[0] + (c + 0.25 + 0.5 * sx) / Res, lat = b[3] - (r + 0.25 + 0.5 * sy) / Res;
                    geo.FromGeo(lat, lon, out double x, out double z);
                    var col = model.GetColumn(Math.Floor(x), Math.Floor(z));
                    int k = col.WaterTop < 0 || col.WaterTop <= col.Top ? 0 : col.River ? 1 : col.Water == 1 ? 3 : 2;
                    counts[k]++;
                }
            // lake or sea where at least half the cell is (closed to a road); any other water makes the cell wet (river)
            grid[(long)r * w + c] = (byte)(counts[3] >= 2 && counts[3] >= counts[2] ? 3 : counts[2] >= 2 ? 2 : counts[1] + counts[2] + counts[3] > 0 ? 1 : 0);
        }
    });
    using (var f = File.Create(outPath))
    {
        f.Write(NpyHeader("|u1", "(" + h + ", " + w + ")"));
        f.Write(grid);
    }
    var n = new long[4];
    foreach (byte v in grid) n[v]++;
    Console.WriteLine($"{outPath}: {w} x {h} cells of the box {box} in {(DateTime.UtcNow - started).TotalSeconds:F0} s; river {n[1]}, lake {n[2]}, sea {n[3]}");
}

// The rows on threads of their own, not the pool's: while many of them wait for one stream square, its build needs the pool's (EA-0494).
static void Rows(int count, Action<int> row)
{
    int next = -1;
    Exception failed = null;
    var threads = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
    {
        try { for (int r; failed == null && (r = Interlocked.Increment(ref next)) < count;) row(r); }
        catch (Exception e) { failed = e; }
    })).ToList();
    threads.ForEach(t => t.Start());
    threads.ForEach(t => t.Join());
    if (failed != null) throw new InvalidOperationException("a row of the grid failed", failed);
}

// The box's cells within a river's half width and NearM of its laid course: all of its water lies in them.
static bool[] NearRivers(TerrainModel model, double[] box, int w, int h, int res)
{
    const double NearM = 600, CellM = 111320.0;
    var geo = model.Geometry;
    var near = new bool[(long)w * h];
    Parallel.For(0, model.Rivers.Reaches.Count, i =>
    {
        if (!model.Rivers.ReachLine(i, out var x, out var z) || x.Length < 2) return;
        var reach = model.Rivers.Reaches[i];
        double half = NearM + 5.0 * (reach.Width != null ? reach.Width.Max() : 0);
        double c0 = 0, r0 = 0;
        for (int k = 0; k < x.Length; k++)
        {
            var g = geo.ToGeo(x[k], z[k]);
            double c1 = (g.Lon - box[0]) * res, r1 = (box[3] - g.Lat) * res;
            int down = (int)Math.Ceiling(half * res / CellM);
            int across = (int)Math.Ceiling(half * res / (CellM * Math.Max(0.05, Math.Cos(g.Lat * Math.PI / 180))));
            // a square at every few cells of the way from the last vertex
            int steps = k == 0 ? 1 : (int)Math.Min(100000, Math.Ceiling(Math.Max(Math.Abs(c1 - c0), Math.Abs(r1 - r0)) / 4)) + 1;
            for (int s = 1; s <= steps; s++)
            {
                double c = k == 0 ? c1 : c0 + (c1 - c0) * s / steps, r = k == 0 ? r1 : r0 + (r1 - r0) * s / steps;
                if (c < -across || c > w + across || r < -down || r > h + down) continue;
                for (int y = Math.Max(0, (int)r - down); y <= Math.Min(h - 1, (int)r + down); y++)
                    for (int q = Math.Max(0, (int)c - across); q <= Math.Min(w - 1, (int)c + across); q++) near[(long)y * w + q] = true;
            }
            (c0, r0) = (c1, r1);
        }
    });
    return near;
}

// ---------------------------------------------------------------- the rivers' courses as laid (EA-0493)
static int RiverLines(string root, string outPath, string style)
{
    var (_, model) = WorldModel(root, style);
    var geo = model.Geometry;
    var rivers = model.Rivers;
    var q = new List<float>(); var off = new List<long> { 0 };
    var lon = new List<double>(); var lat = new List<double>(); var w = new List<byte>();
    for (int r = 0; r < rivers.Reaches.Count; r++)
    {
        var reach = rivers.Reaches[r];
        if (!rivers.ReachLine(r, out var x, out var z) || x.Length < 2) continue;
        // a laid course has vertices of its own: each takes the measured width of the data's vertex as far along the reach
        var along = Along(x, z);
        double[] rx = new double[reach.Lon.Length], rz = new double[rx.Length];
        for (int k = 0; k < rx.Length; k++) geo.FromGeo(reach.Lat[k], reach.Lon[k], out rx[k], out rz[k]);
        var data = Along(rx, rz);
        for (int k = 0, j = 0; k < x.Length; k++)
        {
            while (j + 1 < data.Length && Math.Abs(data[j + 1] - along[k]) <= Math.Abs(data[j] - along[k])) j++;
            var g = geo.ToGeo(x[k], z[k]);
            lon.Add(g.Lon); lat.Add(g.Lat); w.Add(reach.Width != null ? reach.Width[j] : (byte)0);
        }
        q.Add(reach.Q);
        off.Add(lon.Count);
    }
    File.Delete(outPath);
    using (var zip = System.IO.Compression.ZipFile.Open(outPath, System.IO.Compression.ZipArchiveMode.Create))
    {
        void Array<T>(string name, string type, List<T> values) where T : struct
        {
            using var f = zip.CreateEntry(name + ".npy").Open();
            f.Write(NpyHeader(type, "(" + values.Count + ",)"));
            f.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes<T>(values.ToArray()));
        }
        Array("q", "<f4", q); Array("off", "<i8", off); Array("lon", "<f8", lon); Array("lat", "<f8", lat); Array("w", "|u1", w);
    }
    Console.WriteLine($"{outPath}: {q.Count} of {rivers.Reaches.Count} reaches as {style} lays them, {lon.Count} vertices");
    return 0;
}

// how far along a line each of its points lies, as a share of its length
static double[] Along(double[] x, double[] z)
{
    var s = new double[x.Length];
    for (int k = 1; k < s.Length; k++) s[k] = s[k - 1] + Math.Sqrt((x[k] - x[k - 1]) * (x[k] - x[k - 1]) + (z[k] - z[k - 1]) * (z[k] - z[k - 1]));
    double all = Math.Max(s[^1], 1e-9);
    for (int k = 0; k < s.Length; k++) s[k] /= all;
    return s;
}

static byte[] NpyHeader(string type, string shape)
{
    string header = "{'descr': '" + type + "', 'fortran_order': False, 'shape': " + shape + ", }";
    int total = 10 + header.Length + 1;
    header = header.PadRight(header.Length + (64 - total % 64) % 64) + "\n";
    return new byte[] { 0x93, (byte)'N', (byte)'U', (byte)'M', (byte)'P', (byte)'Y', 1, 0 }
        .Concat(BitConverter.GetBytes((ushort)header.Length)).Concat(System.Text.Encoding.ASCII.GetBytes(header)).ToArray();
}

// ---------------------------------------------------------------- the road columns round a place, top down (EA-0212 on)
// --map "lat,lon[;lat,lon...]" [half]: per place a (2 half + 1) square of columns, north at the top, as RoadPass lays them
// from RoadCourses with the model's columns: a road column's height's last digit, f a ford, D under
// deeper water, B a bridge's; off the road ~ water, . land, s a column RoadPass shapes beside a road. Then the courses' vertices
// in the square (the road file's, before straightening) with their road and index.
static int RoadMap(string root, string places, int half, string roadFile, string style)
{
    var (_, model) = WorldModel(root, style);
    var geo = model.Geometry;
    roadFile ??= Path.Combine(root, "tests", "fixtures", RoadData.Newest.Name);
    var roads = RoadData.Read(File.ReadAllBytes(roadFile), Path.GetFileName(roadFile));
    var rules = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v1.json")), 1);
    RoadBridges.ColumnAt column = (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop); };
    var bridges = new RoadBridges(roads, rules, geo, column);
    bool ByBridge(double x, double z)
    {
        foreach (var b in bridges.Near((int)Math.Floor(x) & ~31, (int)Math.Floor(z) & ~31))
            if (x >= b.MinX - 4 && x <= b.MaxX + 4 && z >= b.MinZ - 4 && z <= b.MaxZ + 4) return true;
        return false;
    }
    var courses = new RoadCourses(roads, rules, geo, column, ByBridge);
    foreach (var place in places.Split(';'))
    {
        var p = place.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        geo.FromGeo(p[0], p[1], out double cxD, out double czD);
        int size = 2 * half + 1, x0 = (int)Math.Floor(cxD) - half, z0 = (int)Math.Floor(czD) - half;
        int m = rules.Shoulder + 1, big = size + 2 * m;
        var cells = new RoadCourses.Cell[big * big];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        courses.Lay(x0 - m, z0 - m, big, cells);
        Console.WriteLine($"   laid in {watch.Elapsed.TotalSeconds:F1} s (the first chunk of a 1° tile works its roads out)");
        var near = bridges.Near(x0 & ~31, z0 & ~31);
        Console.WriteLine($"== {p[0]:F4} {p[1]:F4}: columns x {x0}..{x0 + size - 1}, z {z0}..{z0 + size - 1} (north at the top)");
        for (int lz = 0; lz < size; lz++)
        {
            var row = new System.Text.StringBuilder();
            for (int lx = 0; lx < size; lx++)
            {
                int x = x0 + lx, z = z0 + lz;
                var cell = cells[(lz + m) * big + lx + m];
                var col = model.GetColumn(x, z);
                bool wet = col.WaterTop > col.Top;
                bool bridged = false;
                foreach (var b in near)
                {
                    int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
                    if (k >= 0 && RoadBridges.Plan(b, k, outer, col.Top, wet).TopY >= 0) bridged = true;
                }
                char ch;
                if (bridged) ch = 'B';
                else if (cell.Surface != RoadRules.None)
                    ch = wet ? (col.WaterTop - col.Top <= rules.FordDepth ? 'f' : 'D') : (char)('0' + ((cell.Height >= 0 ? cell.Height : col.Top) % 10 + 10) % 10);
                else if (wet) ch = '~';
                else
                {
                    bool beside = false;
                    for (int dz = -rules.Shoulder; dz <= rules.Shoulder && !beside; dz++)
                        for (int dx = -rules.Shoulder; dx <= rules.Shoulder && !beside; dx++)
                            beside = cells[(lz + m + dz) * big + lx + m + dx].Surface != RoadRules.None;
                    ch = beside ? 's' : '.';
                }
                row.Append(ch);
            }
            Console.WriteLine($"  {z0 + lz,7} {row}");
        }
        for (int t = 0; t < roads.Cols * roads.Rows; t++)
            foreach (var piece in roads.Tile(t))
                for (int k = 0; k < piece.Lon.Length; k++)
                {
                    geo.FromGeo(piece.Lat[k], piece.Lon[k], out double vx, out double vz);
                    if (vx < x0 || vx >= x0 + size || vz < z0 || vz >= z0 + size) continue;
                    var r = roads.Roads[piece.Road];
                    Console.WriteLine($"    road {piece.Road} ({RoadData.Kinds[r.Kind]}, rank {r.Rank}, width {rules.For(r).Width}, {r.Name}) vertex {k} of {piece.Lon.Length} at column {vx - x0:F1},{vz - z0:F1}{(k == 0 || k == piece.Lon.Length - 1 ? " (piece end" + ((k == 0 ? piece.StartNode : piece.EndNode) >= 0 ? ", junction" : "") + ")" : "")}");
                }
    }
    return 0;
}

// (EA-0314) --stairs <west,south,east,north> [play style] [top]: candidate columns for level B's restored paved stair.
// RoadPass.RestoreSurface lays a stair only where a vanilla surface disc (soil, peat, clay, gravel: maxYRoughness 1)
// overwrote a paved step after the road pass; which chunk a disc falls in is vanilla's chance, so this lists the chunks
// with the most dry one-block steps (RoadPass.StepSide's rule on RoadCourses' heights) where every road neighbour is within
// a block (the discs skip rougher ground). Choose a box in the discs' climate (soil discs: warm and wet; peat: wet).
static int Stairs(string root, string box, string style, int top)
{
    var b = box.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
    var (_, model) = WorldModel(root, style);
    var geo = model.Geometry;
    // the newest road file: the test fixture, else the player's data store
    string roadFile = new[] { Path.Combine(root, "tests", "fixtures", RoadData.Newest.Name), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "data", RoadData.Newest.Name) }.First(File.Exists);
    var roads = RoadData.Read(File.ReadAllBytes(roadFile), Path.GetFileName(roadFile));
    var rules = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v1.json")), 1);
    RoadBridges.ColumnAt column = (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop); };
    var bridges = new RoadBridges(roads, rules, geo, column);
    bool ByBridge(double x, double z)
    {
        foreach (var br in bridges.Near((int)Math.Floor(x) & ~31, (int)Math.Floor(z) & ~31))
            if (x >= br.MinX - 4 && x <= br.MaxX + 4 && z >= br.MinZ - 4 && z <= br.MaxZ + 4) return true;
        return false;
    }
    var courses = new RoadCourses(roads, rules, geo, column, ByBridge);
    var chunks = new HashSet<(int, int)>();
    for (int t = 0; t < roads.Cols * roads.Rows; t++)
        foreach (var piece in roads.Tile(t))
        {
            if (rules.For(roads.Roads[piece.Road]).Surface != RoadRules.Paved) continue;
            for (int k = 1; k < piece.Lon.Length; k++)
            {
                if (piece.Lon[k] < b[0] || piece.Lon[k] > b[2] || piece.Lat[k] < b[1] || piece.Lat[k] > b[3]) continue;
                geo.FromGeo(piece.Lat[k - 1], piece.Lon[k - 1], out double ax, out double az);
                geo.FromGeo(piece.Lat[k], piece.Lon[k], out double bx, out double bz);
                int n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az)) / 8));
                for (int i = 0; i <= n; i++) chunks.Add(((int)Math.Floor((ax + (bx - ax) * i / n) / 32), (int)Math.Floor((az + (bz - az) * i / n) / 32)));
            }
        }
    int m = rules.Shoulder + 1, size = 32 + 2 * m;
    var cells = new RoadCourses.Cell[size * size];
    var found = new List<(int Stairs, int Cx, int Cz, double Lat, double Lon)>();
    foreach (var (cx, cz) in chunks)
    {
        if (courses.Lay(cx * 32 - m, cz * 32 - m, size, cells) == 0) continue;
        int stairs = 0, fx = 0, fz = 0;
        for (int lz = 0; lz < 32; lz++)
            for (int lx = 0; lx < 32; lx++)
            {
                var c = cells[(lz + m) * size + lx + m];
                if (c.Surface != RoadRules.Paved || c.Height < 0) continue;
                var col = model.GetColumn(cx * 32 + lx, cz * 32 + lz);
                if (col.WaterTop > col.Top || col.Top != c.Height) continue;
                if (StairSide(cells, size, m, lx, lz) < 0) continue;
                bool gentle = true;
                for (int dz = -1; dz <= 1 && gentle; dz++)
                    for (int dx = -1; dx <= 1 && gentle; dx++)
                    {
                        var nb = cells[(lz + m + dz) * size + lx + m + dx];
                        if (nb.Surface != RoadRules.None && nb.Height >= 0 && Math.Abs(nb.Height - c.Height) > 1) gentle = false;
                    }
                if (!gentle) continue;
                if (stairs++ == 0) { fx = cx * 32 + lx; fz = cz * 32 + lz; }
            }
        if (stairs == 0) continue;
        var g = geo.ToGeo(fx + 0.5, fz + 0.5);
        found.Add((stairs, cx, cz, g.Lat, g.Lon));
    }
    Console.WriteLine($"{chunks.Count} chunks on paved roads in {box} ({style}); {found.Count} with gentle paved steps");
    foreach (var f in found.OrderByDescending(f => f.Stairs).Take(top))
        Console.WriteLine($"  {f.Stairs,4} steps  chunk {f.Cx}_{f.Cz}  first at {f.Lat:F4},{f.Lon:F4}");
    return 0;
}

static int StairSide(RoadCourses.Cell[] cells, int size, int m, int lx, int lz)
{
    var c = cells[(lz + m) * size + lx + m];
    bool Lower(int x, int z) { var n = cells[(z + m) * size + x + m]; return n.Surface != RoadRules.None && n.Height >= 0 && n.Height == c.Height - 1; }
    for (int pass = 0; pass < 2; pass++)
    {
        bool alongZ = c.AlongZ ^ (pass == 1);
        int dx = alongZ ? 0 : 1, dz = alongZ ? 1 : 0;
        bool back = Lower(lx - dx, lz - dz), fore = Lower(lx + dx, lz + dz);
        if (back != fore) return 1;
    }
    return -1;
}

static (EarthData, TerrainModel) WorldModel(string root, string style)
{
    string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    string store = new[] { Environment.GetEnvironmentVariable("EARTH_STORE"), Path.Combine(appData, "VintagestoryData", "ModData", "earth") }
        .FirstOrDefault(s => !string.IsNullOrEmpty(s) && Directory.Exists(Path.Combine(s, "glo90"))) ?? throw new Exception("no Earth data store");
    var data = EarthData.Load(name =>
    {
        string a = Path.Combine(root, "earthdata", name);
        if (File.Exists(a)) return File.OpenRead(a);
        string b = Path.Combine(store, "data", name);
        return File.Exists(b) ? File.OpenRead(b) : null;
    }, true);
    return (data, Build(store, root, data, NewWorldParams(root, data, style)));
}

// ---------------------------------------------------------------- a new world and its model (SavedWorldDigestTests)
static EarthParams NewWorldParams(string root, EarthData data, string style)
{
    var wc = new Vintagestory.API.Datastructures.TreeAttribute();
    using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json"))))
        foreach (var kv in doc.RootElement.GetProperty("playStyles").EnumerateArray().First(s => s.GetProperty("code").GetString() == style).GetProperty("worldConfig").EnumerateObject())
            switch (kv.Value.ValueKind)
            {
                case System.Text.Json.JsonValueKind.True: case System.Text.Json.JsonValueKind.False: wc.SetBool(kv.Name, kv.Value.GetBoolean()); break;
                case System.Text.Json.JsonValueKind.Number: wc.SetInt(kv.Name, kv.Value.GetInt32()); break;
                default: wc.SetString(kv.Name, kv.Value.GetString()); break;
            }
    SpawnSearch.SizeFor(wc.GetString("earthWorldSize", "100"), out int W, out int L, out _);
    int H = WorldOptions.Height(wc, out _);
    var w = new NewWorld
    {
        MapSizeX = W, MapSizeY = H, SeaLevel = WorldOptions.Terrain(wc, H).SeaLevel(H, 165), Seed = 386217, WorldConfig = wc, HydrologyQuery = 3,
        CwJumpInset = (W - 2 * L) / 2, CwCircumference = 2 * L, CwSeamHalfWidth = (W - 2 * L) / 2 + 672,
        CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwSeabedY = 70, CylinderKeepsEarthSeam = () => true,
    };
    var log = DispatchProxy.Create<Vintagestory.API.Common.ILogger, QuietLog>();
    var p = WorldParamsBuilder.Build(w, new EarthMapConfig(), data, log, out _, out string bad);
    if (bad.Length > 0) throw new InvalidOperationException("this build's defaults can't make terrain: " + bad);
    return p;
}

static TerrainModel Build(string store, string root, EarthData data, EarthParams p)
{
    if (p.FineElevation < 1) return p.BuildModel(data);
    string g = Path.Combine(store, "glo90");
    var dams = p.DamRules >= 1 ? DamRemovalData.Read(File.ReadAllBytes(Path.Combine(g, DamRemovalData.FileNameFor(Math.Min(p.DamRules, DamRemovalData.NewestRules))))) : null;
    var flow = p.FlowRules >= 1 ? RiverFlowData.Read(File.ReadAllBytes(Path.Combine(g, RiverFlowData.FileNameFor(Math.Min(p.FlowRules, RiverFlowData.FileVersion))))) : null;
    var model = p.BuildModel(data, dams, null, flow);
    var fine = new FineElevation(g, File.ReadAllBytes(Path.Combine(root, "data", "glo90-tiles.bin")));
    fine.SetFallback(Array.Empty<int>());
    model.FineRules = Math.Min(p.FineElevation, FineElevation.Version);
    model.Fine = fine;
    if (dams != null && p.DamCourseError == null) fine.Dams = dams;
    if (p.LakeOutlines >= 1)
        model.LakeOutlines = new LakeOutlineLayer(LakeOutlineData.Read(File.ReadAllBytes(Path.Combine(g, LakeOutlineData.FileNameFor(Math.Clamp(p.LakeOutlines, 1, LakeOutlineData.FileVersion))))), model.Geometry);
    if (p.RiverOutlines >= 1)
    {
        int v = RiverOutlineData.Usable(p.RiverOutlines);
        model.RiverOutlines = LakeOutlineLayer.FromRivers(RiverOutlineData.Read(File.ReadAllBytes(Path.Combine(g, RiverOutlineData.FileName(v)))), model.Geometry, p.DropsNarrowRiverPieces, model.CourseDrawsAt,
            p.ChannelRules >= 1 ? model.FlowCarriesAt : null, p.CoarseRiverRules >= 1);
    }
    if (flow != null) { model.Flow = flow; model.FlowRules = Math.Min(p.FlowRules, RiverFlowData.FileVersion); }
    // the streams layer, as EarthElevationSystem.AttachStreams gives a world that has it (1:25 and finer)
    string streams = Path.Combine(store, "glo90", StreamData.FileName);
    if (p.StreamRules >= 1 && model.Rivers != null && File.Exists(streams))
        model.Streams = new StreamLayer(StreamData.Read(File.ReadAllBytes(streams)), model.Geometry, model.Vertical, model.Rivers,
            model.MainColumn, model.RiverWaterTop, () => model.Fine?.Arrivals ?? 0, p.RiverOptions(model.Data, model.Geometry))
        { SmallestQ = double.IsFinite(p.StreamLayerMinDischarge) ? Math.Clamp(p.StreamLayerMinDischarge, 0, WorldOptions.CoarseStreamMin) : 0 };
    return model;
}

/// <summary>An ILogger that says nothing.</summary>
public class QuietLog : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
        => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
}
