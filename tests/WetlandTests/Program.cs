using System.IO.Compression;
using System.Text;
using EarthMap.Core;

// Earth's wetland grid (tools/bake_wetlands.py from GLWD v2, assets/earth/config/wetlands.bin): the format, then known wetlands.
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
int passed = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }
bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
bool Throws(Func<object> read) { try { read(); return false; } catch (FormatException) { return true; } }

// ---------------------------------------------------------------- the format, on small hand-made grids
byte[] Make(double west, double north, double step, int cols, int rows, string[] names, byte[] cells, int layerCount = -1, byte[] extra = null)
{
    var ms = new MemoryStream();
    ms.Write(Encoding.ASCII.GetBytes("EWL1"));
    ms.Write(BitConverter.GetBytes(west)); ms.Write(BitConverter.GetBytes(north)); ms.Write(BitConverter.GetBytes(step));
    ms.Write(BitConverter.GetBytes(cols)); ms.Write(BitConverter.GetBytes(rows)); ms.Write(BitConverter.GetBytes(layerCount < 0 ? names.Length : layerCount));
    foreach (var n in names) { ms.WriteByte((byte)n.Length); ms.Write(Encoding.ASCII.GetBytes(n)); }
    using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) { z.Write(cells); if (extra != null) z.Write(extra); }
    return ms.ToArray();
}
// 3 x 2 cells of 1 degree from 10 E, 50 N; layer "a" then "b", rows from the north
var tiny = WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[] { 0, 250, 0, 125, 0, 0, /* b */ 0, 0, 0, 200, 0, 50 }));
Check(tiny.Cols == 3 && tiny.Rows == 2 && Near(tiny.West, 10) && Near(tiny.North, 50) && Near(tiny.Step, 1) && string.Join(",", tiny.Layers) == "a,b", "Header reads as written");
Check(tiny.Cell(0, 0, 1) == 250 && tiny.Cell(0, 1, 0) == 125 && tiny.Cell(1, 1, 0) == 200 && tiny.Cell(1, 1, 2) == 50 && tiny.Cell(1, 0, 0) == 0, "Cells are layer-major, rows from the north");
Check(Near(tiny.Share(0, 49.5, 11.5), 1) && Near(tiny.Share(0, 48.5, 10.5), .5) && Near(tiny.Share(1, 48.5, 12.5), .2), "A cell centre gives its own share");
Check(Near(tiny.Share(0, 49, 11), (0 + 250 + 125 + 0) / 4.0 / 250), "Bilinear between the four nearest centres");
Check(Near(tiny.Share(0, 49.9, 11.5), 1) && Near(tiny.Share(1, 48.1, 12.9), .2), "Within half a cell of the edge the edge cells hold");
Check(tiny.Share(0, 50.1, 11.5) == 0 && tiny.Share(0, 47.9, 11.5) == 0 && tiny.Share(0, 49.5, 9.9) == 0 && tiny.Share(0, 49.5, 13.1) == 0 && tiny.Total(60, 11) == 0,
    "Outside a regional grid there is no wetland");
Check(tiny.Share(0, double.NaN, 11) == 0 && tiny.Total(49, double.NaN) == 0 && tiny.Total(49, double.PositiveInfinity) == 0, "NaN and infinite coordinates are outside");
Check(Near(tiny.Total(48.5, 10.5), 1) && Near(tiny.Total(48.5, 12.5), .2) && Near(tiny.Total(49.5, 11.5), 1), "Total sums the layers and is clamped to 1");
bool outside = false;
try { tiny.Cell(0, 2, 0); } catch (ArgumentOutOfRangeException) { outside = true; }
Check(outside, "Cell outside the grid throws");
// a global grid wraps at the date line
var ring = WetlandGrid.Read(Make(-180, 40, 90, 4, 1, new[] { "a" }, new byte[] { 250, 0, 0, 0 }));
Check(Near(ring.Share(0, 39, 180), .5) && Near(ring.Share(0, 39, -180), .5) && Near(ring.Share(0, 39, -135), 1) && Near(ring.Share(0, 39, 225), 1) && Near(ring.Share(0, 39, -495), 1),
    "A global grid wraps around the date line");
// cells across several 16 x 16 blocks, with partial blocks at the east and south edges, survive Read and Write
{
    int cols = 37, rows = 21, layers = 3;
    var cells = new byte[layers * rows * cols];
    for (int i = 0; i < cells.Length; i++) cells[i] = (byte)(i % 7 == 0 || i % 11 == 0 ? (i * 31) % 251 : 0);
    Array.Clear(cells, cols * rows + 16 * cols, 5 * cols);   // empty block rows in layer 1
    var g = WetlandGrid.Read(Make(0, 10, .5, cols, rows, new[] { "x", "yy", "zzz" }, cells));
    bool same = true;
    for (int l = 0; l < layers; l++) for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) same &= g.Cell(l, r, c) == cells[(l * rows + r) * cols + c];
    Check(same, "Every cell reads back across blocks and partial edge blocks");
    var again = WetlandGrid.Read(g.Write());
    for (int l = 0; l < layers; l++) for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) same &= again.Cell(l, r, c) == cells[(l * rows + r) * cols + c];
    Check(same && string.Join(",", again.Layers) == "x,yy,zzz" && again.Cols == cols && again.Rows == rows && Near(again.Step, .5), "Write then Read is the same grid");
}
// broken files are FormatExceptions
var good = Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[12]);
Check(!Throws(() => WetlandGrid.Read(good)), "The hand-made file reads");
Check(Throws(() => WetlandGrid.Read(null)) && Throws(() => WetlandGrid.Read(new byte[0])) && Throws(() => WetlandGrid.Read(good[..30])), "Missing or short headers throw");
var badMagic = (byte[])good.Clone(); badMagic[3] = (byte)'2';
Check(Throws(() => WetlandGrid.Read(badMagic)), "Another magic throws");
Check(Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[12], 0))) && Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[12], 65)))
    && Throws(() => WetlandGrid.Read(Make(10, 50, 1, -3, 2, new[] { "a", "b" }, new byte[12]))) && Throws(() => WetlandGrid.Read(Make(10, 50, 0, 3, 2, new[] { "a", "b" }, new byte[12])))
    && Throws(() => WetlandGrid.Read(Make(10, 50, double.NaN, 3, 2, new[] { "a", "b" }, new byte[12]))) && Throws(() => WetlandGrid.Read(Make(10, 50, 1, 100_000, 100_000, new[] { "a" }, new byte[12]))),
    "Bad layer counts, sizes and steps throw");
Check(Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[12], 3))) && Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "" }, new byte[12])))
    && Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b\n" }, new byte[12]))), "Missing, empty or non-printable layer names throw");
Check(Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[11]))) && Throws(() => WetlandGrid.Read(good[..^3])), "Missing cells throw");
Check(Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, new byte[12], -1, new byte[] { 0 }))), "Data after the cells throws");
var over = new byte[12]; over[7] = 251;
Check(Throws(() => WetlandGrid.Read(Make(10, 50, 1, 3, 2, new[] { "a", "b" }, over))), "A share byte above 250 throws");
var garbage = (byte[])good.Clone();
for (int i = 46; i < garbage.Length; i++) garbage[i] = 0xFF;
Check(Throws(() => WetlandGrid.Read(garbage)), "A corrupt deflate stream throws");

// ---------------------------------------------------------------- the shipped grid
var path = Path.Combine(root, "assets/earth/config/wetlands.bin");
var file = File.ReadAllBytes(path);
var sw = System.Diagnostics.Stopwatch.StartNew();
var grid = WetlandGrid.Read(file);
Console.WriteLine($"wetlands.bin: {file.Length:N0} bytes, {grid.Cols} x {grid.Rows} cells of {grid.Step} deg, layers {string.Join(", ", grid.Layers)}, read in {sw.ElapsedMilliseconds} ms");
Check(WetlandGrid.Asset == "earth:config/wetlands.bin", "Asset path");
Check(Near(grid.West, -180) && Near(grid.North, 84) && Near(grid.Step, .1) && grid.Cols == 3600 && grid.Rows == 1440, "0.1 degree grid from 180 W, 84 N to 60 S");
Check(string.Join(",", grid.Layers) == "bog,peatforest,swampforest,marsh,mangrove,saltmarsh,damp"
    && grid.Layers[WetlandGrid.Bog] == "bog" && grid.Layers[WetlandGrid.PeatForest] == "peatforest" && grid.Layers[WetlandGrid.SwampForest] == "swampforest"
    && grid.Layers[WetlandGrid.Marsh] == "marsh" && grid.Layers[WetlandGrid.Mangrove] == "mangrove" && grid.Layers[WetlandGrid.SaltMarsh] == "saltmarsh"
    && grid.Layers[WetlandGrid.Damp] == "damp", "Layer order matches the constants");
// (cutting only the last byte or two can keep every cell: they hold the end-of-stream marker, which DeflateStream does not report)
Check(Throws(() => WetlandGrid.Read(file[..(file.Length / 2)])) && Throws(() => WetlandGrid.Read(file[..^16])) && Throws(() => WetlandGrid.Read(file[..60])), "The truncated asset throws");
{
    int over250 = 0, south = 0;
    long wet = 0;
    for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Cols; c++)
        {
            int sum = 0;
            for (int l = 0; l < grid.Layers.Length; l++) sum += grid.Cell(l, r, c);
            if (sum > 253) over250++;           // each 15" pixel counts for one group: the layers sum to at most 1 (+ rounding)
            if (r >= 1400 && sum > 0) south++;  // GLWD stops at 56 S
            wet += sum;
        }
    Console.WriteLine($"cells over a full share: {over250}; wetland on {wet / 250.0 / grid.Cols / 1400:P1} of the grid's area north of 56 S (cells, not km2)");
    Check(over250 == 0, "No cell's layers add up to more than the whole cell");
    Check(south == 0, "No wetland south of GLWD's 56 S");
}
var again2 = WetlandGrid.Read(grid.Write());
{
    bool same = true;
    for (int l = 0; l < grid.Layers.Length && same; l++) for (int r = 0; r < grid.Rows; r += 7) for (int c = 0; c < grid.Cols; c++) same &= again2.Cell(l, r, c) == grid.Cell(l, r, c);
    Check(same, "The asset round-trips through Write and Read");
}

// ---------------------------------------------------------------- known places
// point: bilinear at the place; area: the mean over the 0.5 degree square around it (11 x 11 samples). Thresholds are about
// three quarters of what GLWD v2 gives on the 0.1 degree grid (baked 2026-11-07). Where GLWD classes a famous wetland other than its fame suggests,
// the check follows GLWD and says so: it maps the Everglades as subtropical peatland (class 27, "bog" here), the Pantanal
// and the Hudson Bay Lowlands as mostly forested (Hansen tree cover of 10 % or more), and the Seine floodplain through
// central Paris as riverine wetland (classes 11 and 15), so the dry checks are the Sahara and Madrid.
// Seasonally saturated and ephemeral classes (14, 15, 18-21) are the "damp" layer: GLWD calls them its most uncertain and
// their open or wooded state is mostly today's farming, so Picardy's and the Po plain's fields are damp ground, not marsh.
const int B = WetlandGrid.Bog, PF = WetlandGrid.PeatForest, SF = WetlandGrid.SwampForest, M = WetlandGrid.Marsh, MG = WetlandGrid.Mangrove, SM = WetlandGrid.SaltMarsh, D = WetlandGrid.Damp;
double[] Point(double lat, double lon) => Enumerable.Range(0, grid.Layers.Length).Select(l => grid.Share(l, lat, lon)).ToArray();
double[] Area(double lat, double lon)
{
    var s = new double[grid.Layers.Length];
    for (int i = -5; i <= 5; i++) for (int j = -5; j <= 5; j++) for (int l = 0; l < s.Length; l++) s[l] += grid.Share(l, lat + i * .05, lon + j * .05) / 121;
    return s;
}
string Row(double[] v) => string.Join(" ", v.Select(x => $"{x,6:F3}")) + $"  total {Math.Min(1, v.Sum()),5:F3}";
Console.WriteLine($"{"",-26}{string.Join(" ", grid.Layers.Select(n => $"{n[..Math.Min(6, n.Length)],6}"))}");
var sites = new (string name, double lat, double lon, Func<double[], double[], double, bool> ok, string want)[]
{
    // Polesie's marshes were largely drained in the 20th century; GLWD keeps peat and floodplain forest
    ("Polesie (Pripyat)", 51.9, 27.5, (p, a, t) => t > .12 && a.Sum() > .2, "has peat, swamp, marsh or damp ground (> 0.12 here, > 0.2 around)"),
    ("Hudson Bay Lowlands", 54.0, -85.0, (p, a, t) => p[B] + p[PF] > .85 && a[B] + a[PF] > .75, "is peatland (> 0.85 here, > 0.75 around)"),
    // GLWD's share of mire at the named point is modest; its core lies to the south-east
    ("Vasyugan mire", 57.5, 78.5, (p, a, t) => a[B] + a[PF] > .2, "is peatland (> 0.2 around)"),
    ("Vasyugan core", 56.9, 79.8, (p, a, t) => p[B] + p[PF] > .45 && a[B] + a[PF] > .45 && a[B] > .15, "is peatland (> 0.45), partly open bog"),
    ("Everglades", 25.9, -80.8, (p, a, t) => t > .95 && p[B] + p[M] > .6 && a[B] + a[M] > .5, "is open wetland (bog + marsh > 0.6 here, > 0.5 around)"),
    ("Sundarbans", 21.9, 89.2, (p, a, t) => p[MG] > .6 && a[MG] > .45, "is mangrove (> 0.6 here, > 0.45 around)"),
    ("Jade Bay (Wadden)", 53.45, 8.2, (p, a, t) => p[SM] > .025 && a[M] > .15, "has saltmarsh (> 0.025), and tidal flats as marsh around (> 0.15)"),
    ("Wadden, Schleswig-Holst.", 54.5, 8.9, (p, a, t) => p[SM] > .05 && a[SM] > .02, "has saltmarsh (> 0.05 here, > 0.02 around)"),
    ("Pantanal", -17.5, -57.0, (p, a, t) => t > .55 && a.Sum() > .6 && a[SF] > a[M] && a[SF] + a[D] > .55, "is wetland (> 0.55), mostly flooded forest and damp ground"),
    ("Central Sahara", 23.0, 10.0, (p, a, t) => t == 0 && a.Sum() < .001, "is dry"),
    ("Paris centre", 48.86, 2.35, (p, a, t) => t < .4 && p[B] + p[PF] + p[MG] + p[SM] < .01, "is at most the Seine's floodplain (< 0.4, no peat or coast)"),
    ("Picardy fields", 49.9, 2.8, (p, a, t) => a[D] > .2 && a[M] < .1, "is damp ground, not open marsh (damp > 0.2, marsh < 0.1 around)"),
    ("Po plain", 45.1, 10.5, (p, a, t) => p[D] > .3 && a[D] > .12 && a[M] < .15, "is damp ground, not open marsh (damp > 0.3 here, > 0.12 around, marsh < 0.15)"),
    ("Madrid", 40.42, -3.70, (p, a, t) => t < .02 && a.Sum() < .05, "is dry (< 0.02 here, < 0.05 around)"),
    ("Riga", 56.95, 24.1, (p, a, t) => true, "print"),
    ("Flow Country", 58.4, -3.9, (p, a, t) => p[B] > .22 && a[B] > .2, "is blanket bog (> 0.22 here, > 0.2 around)"),
    ("Irish midland bogs", 53.25, -7.9, (p, a, t) => p[B] > .2 && a[B] > .12, "is raised bog (> 0.2 here, > 0.12 around)"),
    ("Sumatra peat swamp", -0.5, 103.0, (p, a, t) => p[PF] > .6 && a[PF] > .6, "is peat swamp forest (> 0.6)"),
    ("Danube delta", 45.1, 29.3, (p, a, t) => p[M] > .55 && a[M] > .55, "is marsh (> 0.55)"),
    ("Niger delta", 4.5, 6.5, (p, a, t) => p[MG] > .7 && a[MG] > .35, "is mangrove (> 0.7 here, > 0.35 around)"),
    ("Camargue", 43.55, 4.5, (p, a, t) => p[M] > .25 && p[SM] > .15 && a[SM] > .04, "is marsh and saltmarsh"),
    ("Sudd", 7.5, 30.5, (p, a, t) => p[SF] + p[M] > .4 && a[SF] + a[M] > .28, "is swamp and marsh (> 0.4 here, > 0.28 around)"),
};
foreach (var (name, lat, lon, ok, want) in sites)
{
    var p = Point(lat, lon); var a = Area(lat, lon); double t = grid.Total(lat, lon);
    Console.WriteLine($"{name,-26}{Row(p)}");
    Console.WriteLine($"{"  0.5 deg mean",-26}{Row(a)}");
    Check(Near(t, Math.Min(1, p.Sum())), name + ": Total is the sum of the layers");
    Check(ok(p, a, t), $"{name}: {want}");
}
// ---------------------------------------------------------------- open wetland (EarthParams.WetlandRules): where trees do not stand
double Open(double lat, double lon) => grid.OpenShare(lat, lon);
Console.WriteLine($"open wetland: Everglades {Open(25.9, -80.8):0.00}, Danube delta {Open(45.1, 29.3):0.00}, Flow Country {Open(58.4, -3.9):0.00}, " +
    $"Hudson Bay Lowlands {Open(54.0, -85.0):0.00}, Sumatra peat swamp {Open(-0.5, 103.0):0.00}, Sundarbans {Open(21.9, 89.2):0.00}, Picardy {Open(49.9, 2.8):0.00}, Pantanal {Open(-17.5, -57.0):0.00}");
Check(Near(Open(25.9, -80.8), Math.Min(1, grid.Share(B, 25.9, -80.8) + grid.Share(M, 25.9, -80.8) + grid.Share(SM, 25.9, -80.8))), "Open wetland is bog, marsh and saltmarsh");
Check(Open(25.9, -80.8) > .5 && Open(45.1, 29.3) > .55 && Open(58.4, -3.9) > .25, "The Everglades, the Danube delta and the Flow Country are open");
Check(Open(-0.5, 103.0) < .05 && Open(21.9, 89.2) < .05 && Open(-17.5, -57.0) < .05, "Peat swamp forest, mangrove and the Pantanal's flooded forest keep their trees");
Check(Open(49.9, 2.8) < .05 && Open(45.1, 10.5) < .15, "Damp farmland (Picardy, the Po plain) is not opened");
Check(Open(23.0, 10.0) == 0 && Open(90, 0) == 0 && Open(double.NaN, 0) == 0, "Dry land, the grid's edge and NaN are not open");
// ---------------------------------------------------------------- wetland rules 2 (EA-0473, decision 0158): what the map calls marsh and is none
{
    Check(WetlandGrid.CutsAsset(2) == "earth:config/wetland-cuts-1.bin", "Wetland rules 2 read wetland-cuts-1.bin");
    var cuts = WetlandGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets/earth/config/wetland-cuts-1.bin")));
    const int Delta = WetlandGrid.DeltaOutline, Cleared = WetlandGrid.ClearedFlood, Coast = WetlandGrid.ClearedCoast;
    Check(cuts.Cols == grid.Cols && cuts.Rows == grid.Rows && cuts.Step == grid.Step && cuts.West == grid.West && cuts.North == grid.North
        && string.Join(",", cuts.Layers) == "delta,cleared,coast" && cuts.Layers[Delta] == "delta" && cuts.Layers[Cleared] == "cleared" && cuts.Layers[Coast] == "coast", "The cuts lie on the wetlands' own cells");
    var now = grid.WithCuts(cuts);
    long deltas = 0, cleared = 0, beyond = 0, more = 0, low = 0, rules1 = 0;
    for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Cols; c++)
        {
            int d = cuts.Cell(Delta, r, c), k = cuts.Cell(Cleared, r, c), s = cuts.Cell(Coast, r, c), marsh = grid.Cell(M, r, c), open = Math.Min(250, grid.Cell(B, r, c) + marsh + grid.Cell(SM, r, c));
            if (d > 0) deltas++;
            if (k + s > 0) cleared++;
            if (d + k + s > marsh + 1) beyond++;    // (each layer is rounded by itself)
            if (open == 0) continue;
            double lat = grid.North - (r + .5) * grid.Step, lon = grid.West + (c + .5) * grid.Step;
            foreach (double h in new[] { 0, 3.5, 60, double.NaN })
            {
                if (now.OpenShare(lat, lon, h) > grid.OpenShare(lat, lon)) more++;
                if (Math.Abs(grid.OpenShare(lat, lon, h) - open / 250.0) > 1e-9 || grid.OpenShare(lat, lon, h) != grid.OpenShare(lat, lon)) rules1++;
            }
            if (Math.Abs(now.OpenShare(lat, lon, -1) - Math.Max(0, open - k) / 250.0) > 1e-9) low++;
        }
    Console.WriteLine($"wetland cuts: {deltas} cells with cleared land in a delta, {cleared} elsewhere");
    Check(deltas > 1000 && cleared > 10000 && beyond == 0, $"Every cut is part of the marsh layer ({beyond} cells beyond it)");
    Check(more == 0, $"No place has more marsh than before ({more})");
    Check(rules1 == 0, $"Rules 1 have the map's marsh on every cell, at any height ({rules1})");
    Check(low == 0, $"At sea level only the cleared flood plains are taken out: deltas and tide marsh stay ({low})");
    // name, lat, lon, the ground's height (m, the model's at 1:100), the least open share by the map, the most under rules 2
    foreach (var (name, lat, lon, height, mapped, most) in new[]
    {
        ("Ghent", 51.05, 3.80, 2.0, .6, .2), ("inland Flanders", 51.05, 3.45, 13.0, .6, .3), ("Bruges", 51.20, 3.20, 11.0, .6, .4), ("Dhaka", 23.80, 90.40, 11.0, .5, .1),
        ("inner Bangladesh", 24.0, 90.0, 9.0, .6, .2), ("Pavia on the Po", 45.15, 9.1, 81.0, .35, .02), ("Mantua", 45.1, 10.85, 24.0, .08, .01), ("Ferrara", 44.85, 11.7, 3.0, .005, .003),
        ("the Seine in Paris", 48.86, 2.35, 50.0, .1, .02), ("the Amik plain", 36.35, 36.35, 48.0, .7, .02),
    })
    {
        double was = grid.OpenShare(lat, lon), open = now.OpenShare(lat, lon, height);
        Say(name, lat, lon, height);
        Check(was >= mapped && open <= most, $"{name}, farmed in 1300: open {open:0.00}, not {most} at the most");
    }
    // the last number: the most that may go. HYDE lays fields along the Euphrates through Basra's marshes (15 %, up to 25 % beside them):
    // the first ends, 10 and 20 %, took half of the marsh there.
    // Lakes Neusiedl and Poyang: people farmed close by (51 and 61 %), but reeds stand there by nature. GLWD's lake shores in Flanders' polders have no lake (Ghent, above).
    foreach (var (name, lat, lon, height, mapped, lost) in new[]
    {
        ("Basra's marshes", 31.0, 47.3, 1.0, .85, .12), ("the Hammar marshes", 30.8, 47.0, 0.0, .65, .03), ("the central marshes", 31.1, 47.1, 0.0, .85, .03), ("the Tonle Sap", 12.9, 104.1, 1.0, 0, .03),
        ("the Biebrza", 53.4, 22.6, 121.0, .02, .03), ("the Pripet marshes", 52.0, 27.5, 141.0, .01, .03), ("the Sudd", 7.5, 30.5, 405.0, .15, 0), ("the inner Niger delta", 15.3, -4.1, 254.0, .6, 0),
        ("the Danube delta", 45.1, 29.3, 3.0, .75, 0), ("the Camargue", 43.55, 4.5, 0.0, .5, 0), ("the Mississippi's mouth", 29.5, -90.8, 0.0, .8, 0), ("the Everglades", 25.9, -80.8, 2.0, .6, 0),
        ("Donana", 37.05, -6.3, 2.0, .8, 0), ("the Volga delta", 46.0, 48.3, -25.0, .8, 0), ("the Ibera", -28.4, -57.2, 62.0, .55, 0), ("the Kafue flats", -15.7, 27.3, 979.0, .55, 0),
        ("the fens of Ely", 52.4, .25, 22.0, .5, .03), ("Lake Neusiedl's reeds", 47.7, 16.75, 116.0, .03, .003), ("Lake Poyang's south shore", 28.8, 116.4, 13.0, .45, .1), ("East Frisia's tide marsh", 53.55, 7.15, 0.0, .85, .02),
    })
    {
        double was = grid.OpenShare(lat, lon), open = now.OpenShare(lat, lon, height);
        Say(name, lat, lon, height);
        Check(was >= mapped && was - open <= lost, $"{name}, a natural marsh: open {open:0.00} of {was:0.00}");
    }
    Check(now.OpenShare(45.1, 29.3, 3) == grid.OpenShare(45.1, 29.3) && now.OpenShare(45.1, 29.3, 900) == grid.OpenShare(45.1, 29.3), "The Danube delta stays whole at any height: hardly a field lay in it");
    void Say(string name, double lat, double lon, double height) => Console.WriteLine($"  {name,-24} open {grid.OpenShare(lat, lon):0.000} by the map, {now.OpenShare(lat, lon, height):0.000} at {height} m " +
        $"(delta {cuts.Share(Delta, lat, lon):0.00}, cleared {cuts.Share(Cleared, lat, lon):0.00}, coast {cuts.Share(Coast, lat, lon):0.00})");
    double At(double h) => now.OpenShare(23.8, 90.4, h);
    Check(At(1.9) == At(-3) && At(1.9) == grid.OpenShare(23.8, 90.4) && At(2.5) < At(2) && At(3.5) < At(2.5) && At(4.5) < At(3.5) && At(5) == At(900) && At(5) < .1 && At(double.NaN) == At(1),
        "A farmed delta is marsh up to 2 m, less with the height, and none from 5 m; a place without a height keeps it");
    Check(now.OpenShare(53.55, 7.15, 1) < now.OpenShare(53.55, 7.15, 0) && now.OpenShare(53.55, 7.15, 2) < .1 && now.OpenShare(53.55, 7.15, 2) == now.OpenShare(53.55, 7.15, 50),
        "A farmed coast is marsh where the tide reaches, and none from 2 m");
    // the trees of what is no marsh any more stand on damp ground
    TreeSite Trees(WetlandGrid w, double lat, double lon, double h) { var s = new TreeSite { HasSoil = true, WetShare = .05f, PoorShare = .1f }; SoilNiche.AddWetlands(ref s, w, lat, lon, h); return s; }
    var before = Trees(grid, 51.05, 3.8, 2); var after = Trees(now, 51.05, 3.8, 2); var same = Trees(now, 58.4, -3.9, 100); var rules1Site = Trees(grid, 58.4, -3.9, 100);
    Console.WriteLine($"  Ghent's trees: waterlogged {before.WetShare:0.00} before, {after.WetShare:0.00} now");
    Check(after.WetShare > .3 && after.WetShare < .6 && Near(same.WetShare, rules1Site.WetShare) && Near(same.PoorShare, rules1Site.PoorShare), "Half of what is taken from the marsh counts as waterlogged ground for the trees");
}
// ---------------------------------------------------------------- wetland rules 3 (EA-0481, decision 0159): a delta where GLO-90 measures treetops is no marsh
{
    Check(WetlandGrid.RulesVersion == 3 && WetlandGrid.CutsAsset(3) == "earth:config/wetland-cuts-2.bin", "Wetland rules 3 read wetland-cuts-2.bin");
    WetlandGrid Cuts(int rules) => WetlandGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets/earth", WetlandGrid.CutsAsset(rules)["earth:".Length..])));
    var cuts2 = Cuts(2); var cuts3 = Cuts(3);
    const int Whole = WetlandGrid.DeltaWhole;
    Check(cuts3.Cols == grid.Cols && cuts3.Rows == grid.Rows && cuts3.Step == grid.Step && cuts3.West == grid.West && cuts3.North == grid.North
        && string.Join(",", cuts3.Layers) == "delta,cleared,coast,outline" && cuts3.Layers[Whole] == "outline", "The new cuts lie on the wetlands' own cells and have the deltas' whole outline as a fourth layer");
    var rules2 = grid.WithCuts(cuts2); var rules3 = grid.WithCuts(cuts3);
    long other = 0, beyond = 0, outline = 0, silent = 0, more = 0, asked = 0, dry = 0;
    for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Cols; c++)
        {
            for (int l = 0; l < Whole; l++) if (cuts2.Cell(l, r, c) != cuts3.Cell(l, r, c)) other++;
            int whole = cuts3.Cell(Whole, r, c);
            if (whole > 0) outline++;
            if (whole > grid.Cell(M, r, c) + 1 || cuts3.Cell(WetlandGrid.DeltaOutline, r, c) > whole + 1) beyond++;
            if (grid.Cell(B, r, c) + grid.Cell(M, r, c) + grid.Cell(SM, r, c) == 0) continue;
            double lat = grid.North - (r + .5) * grid.Step, lon = grid.West + (c + .5) * grid.Step;
            if (rules3.AsksTreetops(lat, lon) != cuts3.Share(Whole, lat, lon) > 0 || whole == 0 && cuts3.Share(Whole, lat, lon) > 1e-9 || rules2.AsksTreetops(lat, lon) || grid.AsksTreetops(lat, lon)) asked++;
            foreach (double h in new[] { 0, 3.5, 60, double.NaN })
            {
                double was = rules2.OpenShare(lat, lon, h);
                // without GLO-90's own height, and where only grass can be so low, rules 3 are rules 2 to the bit; rules 1 and 2 never listen to it
                if (rules3.OpenShare(lat, lon, h) != was || rules3.OpenShare(lat, lon, h, double.NaN) != was || rules3.OpenShare(lat, lon, h, 7) != was
                    || rules2.OpenShare(lat, lon, h, 40) != was || grid.OpenShare(lat, lon, h, 40) != grid.OpenShare(lat, lon)) silent++;
                if (rules3.OpenShare(lat, lon, h, 9.5) > was || rules3.OpenShare(lat, lon, h, 40) > rules3.OpenShare(lat, lon, h, 9.5)) more++;
                // high forest takes the whole outline and nothing beside it
                if (Math.Abs(was - rules3.OpenShare(lat, lon, h, 40)) > whole / 250.0 + 1e-9) dry++;
            }
        }
    Console.WriteLine($"wetland rules 3: {outline} cells with a river delta");
    Check(other == 0, $"The cuts of rules 2 are in the new file as they were ({other} cells differ)");
    Check(outline > 5000 && beyond == 0, $"The outline is part of the marsh layer, and what people had cleared is part of the outline ({beyond} cells beyond)");
    Check(silent == 0, $"Without GLO-90's height, and up to 7 m, rules 3 are rules 2; rules 1 and 2 do not listen to it ({silent})");
    Check(asked == 0, $"The treetops are asked for in the deltas alone ({asked})");
    Check(more == 0 && dry == 0, $"The higher the treetops the less marsh, and never more gone than the delta's outline ({more}, {dry})");
    // Dhaka's delta was cleared: rules 2 have taken all of it, and the trees find nothing left
    Check(rules3.OpenShare(23.8, 90.4, 11, 40) <= rules2.OpenShare(23.8, 90.4, 11) && rules3.OpenShare(23.8, 90.4, 1, 40) < .1, "In a farmed delta the trees take what the fields have left");

    // measured heights at places of ten deltas (delta-heights.csv): what goes and what stays. Least and most of the open marsh that may go, %
    var places = File.ReadAllLines(Path.Combine(root, "tests/WetlandTests/delta-heights.csv")).Where(l => l.Length > 0 && l[0] != '#').Skip(1).Select(l => l.Split(',')).ToLookup(f => f[0]);
    double Num(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    foreach (var (name, least, most) in new[]
    {
        ("Marajo west", 60, 90), ("Niger delta", 50, 80), ("Atchafalaya", 40, 70), ("Orinoco", 12, 35),                                                                // forest and swamp forest
        ("Marajo east", 0, 12), ("Danube delta", 0, 6), ("Plain of Reeds", 0, 2), ("Mississippi's mouth", 0, 16), ("Camargue", 0, 6), ("Parana delta", 0, 8),   // open by nature
    })
    {
        double open2 = 0, open3 = 0; int n = 0;
        foreach (var f in places[name])
        {
            double lat = Num(f[1]), lon = Num(f[2]), km = Num(f[3]), h = Num(f[4]), top = Num(f[5]);
            open2 += km * rules2.OpenShare(lat, lon, h); open3 += km * rules3.OpenShare(lat, lon, h, top); n++;
        }
        double gone = 100 * (1 - open3 / open2);
        Console.WriteLine($"  {name,-22} {n,4} places, {gone,3:0} % of its open marsh is forest land");
        Check(n > 80 && gone >= least && gone <= most, $"{name}: {least} to {most} % of the open marsh go ({gone:0.0})");
    }
    // the trees that come back stand on damp ground
    TreeSite Site(WetlandGrid w, double top) { var s = new TreeSite { HasSoil = true, WetShare = .05f, PoorShare = .1f }; SoilNiche.AddWetlands(ref s, w, -1.74, -50.44, 18, top); return s; }
    Console.WriteLine($"  Marajo's trees: waterlogged {Site(rules2, 18).WetShare:0.00} under rules 2, {Site(rules3, 18).WetShare:0.00} now; marsh {rules2.OpenShare(-1.74, -50.44, 18):0.00} and {rules3.OpenShare(-1.74, -50.44, 18, 18):0.00}");
    Check(Site(rules3, double.NaN).WetShare == Site(rules2, double.NaN).WetShare && Site(rules3, 18).WetShare > Site(rules2, 18).WetShare + .15, "Half of what the treetops take from the marsh counts as waterlogged ground for the trees");
}
// ---------------------------------------------------------------- surface ponds (EarthParams.PondRules): only in the mapped wetlands
double Pond(double lat, double lon) => grid.PondShare(lat, lon);
Console.WriteLine($"surface ponds kept: Everglades {Pond(25.9, -80.8):0.00}, Danube delta {Pond(45.1, 29.3):0.00}, Flow Country {Pond(58.4, -3.9):0.00}, " +
    $"Picardy {Pond(49.9, 2.8):0.00}, Teici bog {Pond(56.62, 26.35):0.00}, Riga {Pond(56.95, 24.1):0.00}, Val Venosta {Pond(46.62, 10.69):0.00}, Bernese Oberland {Pond(46.6, 7.9):0.00}, Sahara {Pond(23.0, 10.0):0.00}");
double PondByHand(double lat, double lon) => Math.Min(1, Enumerable.Range(0, grid.Layers.Length).Sum(l => (l == WetlandGrid.Damp ? .5 : 1) * grid.Share(l, lat, lon)));
Check(Near(Pond(25.9, -80.8), PondByHand(25.9, -80.8)) && Near(Pond(49.9, 2.8), PondByHand(49.9, 2.8)) && Near(Pond(-17.5, -57.0), PondByHand(-17.5, -57.0)),
    "Ponds are kept by every wetland group, damp ground at half");
Check(Pond(25.9, -80.8) > .9 && Pond(45.1, 29.3) > .55 && Pond(-0.5, 103.0) > .3, "The Everglades, the Danube delta and Sumatra's peat swamp keep their ponds");
Check(Pond(23.0, 10.0) == 0 && Pond(46.62, 10.69) < .05 && Pond(90, 0) == 0 && Pond(double.NaN, 0) == 0, "The Sahara, Val Venosta, the grid's edge and NaN get no surface ponds");
Check(!WetlandGrid.KeepsPond(0, 1, 5, 5) && WetlandGrid.KeepsPond(1, 1, 5, 5) && !WetlandGrid.KeepsPond(double.NaN, 1, 5, 5), "No share keeps none, a full share keeps all");
int kept = 0, repeat = 0;
for (int i = 0; i < 100000; i++)
{
    int px = i * 7919 % 100003, pz = i / 3 - 20000;
    bool k = WetlandGrid.KeepsPond(.3, 12345, px, pz);
    if (k) kept++;
    if (k == WetlandGrid.KeepsPond(.3, 12345, px, pz)) repeat++;
}
Check(Math.Abs(kept / 100000.0 - .3) < .01 && repeat == 100000, "A share of 0.3 keeps 30 % of pond tries, the same each time (" + kept + ")");
Console.WriteLine($"WetlandTests: {passed} checks passed");
