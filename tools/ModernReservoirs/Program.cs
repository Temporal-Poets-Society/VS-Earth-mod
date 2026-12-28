using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using EarthMap.Core;

// EA-0471 (decision 0156): data/modern-reservoirs-1.bin.
//   ModernReservoirs <GeoNames allCountries.zip> <lakes-glo90-5.bin> <GLO-90 store (*.egl)> <output .bin> <report .tsv>
// Which lakes of the water mask's outlines are reservoirs made after 1318 that HydroLAKES and Global Dam Watch do not know (the bake of the outlines left theirs out). A lake is one where GeoNames has two witnesses in it:
// a point with a reservoir's code and none of a natural water's, and a name that says so (Words). The code alone does not do: the USA's list counts natural lakes that a dam raised, and South Asia's the old tanks.
// A lake's pieces in neighbouring tiles are judged together. The report also tells how high each stands above the land round it (GLO-90).
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; Console.OutputEncoding = Encoding.UTF8;
if (args.Length != 5) { Console.WriteLine("usage: ModernReservoirs <allCountries.zip> <lakes-glo90-5.bin> <GLO-90 store> <output .bin> <report .tsv>"); return 2; }
const double PerDegree = 111320;
var lakes = LakeOutlineData.Read(File.ReadAllBytes(args[1])); int unit = lakes.Unit;

// GeoNames' water names by tile
var points = new Dictionary<int, List<Point>>();
using (var zip = ZipFile.OpenRead(args[0])) using (var text = new StreamReader(zip.Entries.First(e => e.Name.EndsWith(".txt")).Open()))
    for (string line; (line = text.ReadLine()) != null;)
    {
        var f = line.Split('\t'); if (f[6] != "H" || !Regex.IsMatch(f[7], "^(RSV|LK|PND|LGN)")) continue;
        double lat = double.Parse(f[4]), lon = double.Parse(f[5]); int t = lakes.TileAt(lat, lon, out double dLat, out double dLon); if (lakes.State(t) != LakeOutlineData.HasLakes) continue;
        if (!points.TryGetValue(t, out var l)) points[t] = l = new(); l.Add(new(f[1], f[7], f[8], lat, lon, dLat * unit, dLon * unit));
    }
Console.WriteLine($"{points.Values.Sum(l => l.Count)} named waters in tiles with lakes");

// every lake's pieces: area, the names in it, and where it meets its tile's sides
var pieces = new ConcurrentDictionary<(int Tile, int Lake), Piece>(); var sides = new ConcurrentDictionary<int, List<Side>>();
Parallel.For(0, lakes.TilesX * lakes.TilesY, new ParallelOptions { MaxDegreeOfParallelism = 8 }, t =>
{
    if (lakes.State(t) != LakeOutlineData.HasLakes) return;
    lakes.Decode(t, out var level, out var flags, out var ringLake, out var ringLength, out var vx, out var vy);
    points.TryGetValue(t, out var here); double lat0 = t / lakes.TilesX - 90 + .5, size = lakes.TileDeg * unit;
    var side = new List<Side>(); int o = 0; var made = new Piece[level.Length]; for (int k = 0; k < level.Length; k++) made[k] = new Piece { Level = level[k], Flags = flags[k] };
    var crossed = here == null ? null : new Dictionary<int, HashSet<int>>();
    for (int r = 0; r < ringLake.Length; o += ringLength[r++])
    {
        int k = ringLake[r], n = ringLength[r]; double a = 0; int x0 = int.MaxValue, x1 = 0, y0 = int.MaxValue, y1 = 0;
        for (int i = 0; i < n; i++)
        {
            int p = o + i, q = o + (i + 1) % n; a += (double)vx[p] * vy[q] - (double)vx[q] * vy[p]; (x0, x1, y0, y1) = (Math.Min(x0, vx[p]), Math.Max(x1, vx[p]), Math.Min(y0, vy[p]), Math.Max(y1, vy[p]));
            if (vx[p] == vx[q] && (vx[p] == 0 || vx[p] == (int)size)) side.Add(new(t, k, vx[p] == 0 ? 0 : 1, Math.Min(vy[p], vy[q]), Math.Max(vy[p], vy[q]), level[k]));
            else if (vy[p] == vy[q] && (vy[p] == 0 || vy[p] == (int)size)) side.Add(new(t, k, vy[p] == 0 ? 2 : 3, Math.Min(vx[p], vx[q]), Math.Max(vx[p], vx[q]), level[k]));
        }
        made[k].Km2 += a / 2 / unit / unit * PerDegree * PerDegree / 1e6 * Math.Cos(lat0 * Math.PI / 180);
        if (here == null) continue;
        for (int j = 0; j < here.Count; j++)
        {
            double px = here[j].X, py = here[j].Y; if (px < x0 || px > x1 || py < y0 || py > y1) continue; bool inside = false;
            for (int i = 0; i < n; i++) { int p = o + i, q = o + (i + 1) % n; if ((vy[p] > py) != (vy[q] > py) && px < vx[p] + (py - vy[p]) * (vx[q] - vx[p]) / (double)(vy[q] - vy[p])) inside = !inside; }
            if (!inside) continue; if (!crossed.TryGetValue(k, out var set)) crossed[k] = set = new(); if (!set.Remove(j)) set.Add(j);
        }
    }
    for (int k = 0; k < made.Length; k++) made[k].Km2 = Math.Abs(made[k].Km2);
    if (crossed != null) foreach (var (k, set) in crossed) if (set.Count > 0) made[k].Names = set.Select(j => here[j]).ToList();
    for (int k = 0; k < made.Length; k++) if (made[k].Names != null) pieces[(t, k)] = made[k];
    foreach (int k in side.Select(s => s.Lake).Distinct()) pieces.TryAdd((t, k), made[k]);
    if (side.Count > 0) sides[t] = side;
});
Console.WriteLine($"{pieces.Count} pieces with a name or on a tile's side");

// the pieces of one water: they touch across a tile's side at one level
var of = pieces.Keys.ToDictionary(k => k, k => k);
(int, int) Root((int, int) k) { while (of[k] != k) k = of[k] = of[of[k]]; return k; }
foreach (var (t, list) in sides)
    foreach (var a in list)
    {
        if (a.Of is 0 or 2) continue;   // (from the west or the south)
        int next = a.Of == 1 ? t / lakes.TilesX * lakes.TilesX + (t + 1) % lakes.TilesX : t + lakes.TilesX; if (!sides.TryGetValue(next, out var other)) continue;
        foreach (var b in other) if (b.Of == a.Of - 1 && b.Level == a.Level && Math.Min(a.To, b.To) > Math.Max(a.From, b.From)) of[Root((t, a.Lake))] = Root((next, b.Lake));
    }
var waters = pieces.Keys.GroupBy(Root).Select(g => new Water { Pieces = g.OrderBy(k => k).ToList(), Km2 = g.Sum(k => pieces[k].Km2), Level = pieces[g.Key].Level, Raised = g.Any(k => (pieces[k].Flags & LakeOutlineData.FlagRaised) != 0),
    Names = g.SelectMany(k => pieces[k].Names ?? new()).ToList() }).Where(w => w.Names.Count > 0).ToList();

// the rule: two witnesses, the code and the name
string Judge(Water w)
{
    if (w.Names.Any(n => !n.Code.StartsWith("RSV"))) return "also a natural lake's name";
    if (w.Raised) return "a natural lake raised by a dam (HydroLAKES, Global Dam Watch)";
    if (w.Names.Any(n => Words.Old.IsMatch(n.Name))) return "an old tank or fish pond by its name";
    if (w.Names.Any(n => Words.Raised.IsMatch(n.Name))) return "a lake's own name in the reservoir's";
    return w.Names.Any(n => Words.Made.IsMatch(n.Name)) ? null : "no word for a reservoir in the name";
}
foreach (var g in waters.Where(w => w.Names.Any(n => n.Code.StartsWith("RSV"))).GroupBy(w => Judge(w) ?? "taken out").OrderByDescending(g => g.Count())) Console.WriteLine($"{g.Count(),7} {g.Sum(w => w.Km2),9:F0} km2  {g.Key}");
var taken = waters.Where(w => Judge(w) == null).OrderByDescending(w => w.Km2).ToList();

// the ground: how much of the shore has land lower than the water, 120 to 360 m out
var tiles = new ConcurrentDictionary<(int, int), Lazy<DemTiles.Tile>>();
DemTiles.Tile Dem(int latS, int lonW) => tiles.GetOrAdd((latS, lonW), k => new(() => { string f = Path.Combine(args[2], DemTiles.ShortName(k.Item1, k.Item2) + ".egl"); return File.Exists(f) ? DemTiles.Decode(File.ReadAllBytes(f)) : null; })).Value;
double Height(double lat, double lon)
{
    lon = Geo.Wrap180(lon); int latS = (int)Math.Floor(lat), lonW = (int)Math.Floor(lon); var d = Dem(latS, lonW);
    return d == null ? 0 : d.Heights[Math.Clamp((int)Math.Round((latS + 1 - lat) * d.Rows), 0, d.Rows - 1) * d.Cols + Math.Clamp((int)Math.Round((lon - lonW) * d.Cols), 0, d.Cols - 1)];
}
foreach (var byTile in taken.Where(w => w.Km2 >= .03).GroupBy(w => w.Pieces[0].Tile).OrderBy(g => g.Key))
{
    foreach (var w in byTile) Measure(w);
    if (tiles.Count > 60) tiles.Clear();
}
void Measure(Water w)
{
    var lower = new List<double>(); int n = 0;
    foreach (var (tile, lake) in w.Pieces)
    {
        lakes.Decode(tile, out _, out _, out var ringLake, out var ringLength, out var vx, out var vy); double lat0 = tile / lakes.TilesX - 90, lon0 = tile % lakes.TilesX - 180, perLon = PerDegree * Math.Cos((lat0 + .5) * Math.PI / 180);
        int size = unit * lakes.TileDeg, o = 0;
        for (int r = 0; r < ringLake.Length; o += ringLength[r++])
        {
            if (ringLake[r] != lake) continue; int m = ringLength[r]; double area = 0; for (int i = 0; i < m; i++) { int p = o + i, q = o + (i + 1) % m; area += (double)vx[p] * vy[q] - (double)vx[q] * vy[p]; }
            double walked = 0;
            for (int i = 0; i < m; i++)
            {
                int p = o + i, q = o + (i + 1) % m; if (vx[p] == vx[q] && (vx[p] == 0 || vx[p] == size) || vy[p] == vy[q] && (vy[p] == 0 || vy[p] == size)) continue;
                double dx = (vx[q] - vx[p]) / (double)unit * perLon, dy = (vy[q] - vy[p]) / (double)unit * PerDegree, len = Math.Sqrt(dx * dx + dy * dy); if ((walked += len) < 120) continue; walked = 0;
                double side = area > 0 ? 1 : -1, nx = side * dy / len, ny = -side * dx / len, lat = lat0 + (vy[p] + vy[q]) / 2.0 / unit, lon = lon0 + (vx[p] + vx[q]) / 2.0 / unit;
                double least = new[] { 120, 200, 280, 360 }.Min(s => Height(lat + ny * s / PerDegree, lon + nx * s / perLon)); n++; lower.Add(w.Level - least);
            }
        }
    }
    if (n == 0) return; lower.Sort(); w.Banked = lower.Count(l => l >= 2) / (double)n; w.Above = lower[n / 2];
}
var report = new StringBuilder("lat\tlon\tkm2\tlevel_m\tbanked\tabove_m\tpieces\tland\tname\n");
foreach (var w in taken) report.Append($"{w.Names[0].Lat:F4}\t{w.Names[0].Lon:F4}\t{w.Km2:F3}\t{w.Level:F1}\t{w.Banked:F2}\t{w.Above:F1}\t{w.Pieces.Count}\t{w.Names[0].Land}\t{string.Join(" / ", w.Names.Select(n => n.Name).Distinct().Take(3))}\n");
File.WriteAllText(args[4], report.ToString());
File.WriteAllBytes(args[3], ModernReservoirs.Write(LakeOutlineData.FileVersion, taken.SelectMany(w => w.Pieces)));
Console.WriteLine($"{taken.Count} reservoirs, {taken.Sum(w => w.Km2):F0} km2; banked up all round (3 of 4 parts of the shore): {taken.Count(w => w.Banked >= .75)}, {taken.Where(w => w.Banked >= .75).Sum(w => w.Km2):F0} km2");
return 0;

static class Words
{
    /// <summary>The words for a reservoir in the names of the lands that GeoNames has them for.</summary>
    public static readonly Regex Made = new(@"reservoir|réservoir|shuiku|\bang kep nam|jeosuji|jŏsuji|chŏsuji|represa|embalse|\bpresa\b|\bbordo\b|pantano|açude|barrage|barragem|vodo?khranil|vodoskhov|vadaskhov|tvenkin|ūdenskr|veehoidla|talsperre|stausee|speicher|acumular|göleti|baraj|\bdam\b|\bsadd\b|tekojärvi|tekoallas|zbiornik|zalew|chosuichi|bögen|suv ombori|\bprud\b|forebay|afterbay|tailing|impoundment|flowage|conservation service|waduk|bendungan|yazovir|akumulac",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>A natural lake that a dam raised: Mud Lake Reservoir, Dam Lake.</summary>
    public static readonly Regex Raised = new(@"\b(lake|pond) (dam|reservoir)\b|\bdam,? .*\blakes?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>Words for tanks and fish ponds that people made long before 1318 in some lands: such a lake stays (decision 0064 keeps reservoirs older than 1318).</summary>
    public static readonly Regex Old = new(@"\btank\b|tameike|\bike\b|tsutsumi|wewa|kulam|cheruvu|\bkere\b|tālāb|talāv|\btāl\b|sāgar|\beri\b|kunta|baray|trapeang|\bsrah\b|boeng|étang|weiher|teich|rybník",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
sealed class Water { public List<(int Tile, int Lake)> Pieces; public List<Point> Names; public double Km2, Banked, Above; public float Level; public bool Raised; }
record Point(string Name, string Code, string Land, double Lat, double Lon, double Y, double X);
record struct Side(int Tile, int Lake, int Of, int From, int To, float Level);
sealed class Piece { public double Km2; public float Level; public byte Flags; public List<Point> Names; }
