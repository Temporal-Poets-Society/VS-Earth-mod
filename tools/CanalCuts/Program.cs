using System.Globalization;
using System.Text;
using System.Text.Json;
using EarthMap.Core;

// EA-0123 (decision 0146): data/canal-cuts-1.tsv.
//   CanalCuts <GLO-90 store (*.egl)> <osm-canals folder (tools/fetch_osm_canals.py)> <output .tsv>
// Walks each named canal every 25 m. A cut is a stretch of LongMetres or more where both sides, RimMetres out, stand StartMetres
// or more above the lowest ground within 45 m of the line, short interruptions (bridges) allowed, and DeepMetres or more at its
// deepest. Its line is written every StationMetres with the ground on both sides. The canals are those whose deep stretches are
// real cuts through high ground; others (the Main-Danube Canal in the Altmühl's valley, the Cape Cod Canal in the Monument
// River's) run in natural valleys that no measurement of the sides tells from a cut.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3) { Console.WriteLine("usage: CanalCuts <GLO-90 store> <osm-canals folder> <output .tsv>"); return 2; }
const double Step = 25, StationMetres = 200, StartMetres = 3, DeepMetres = 18, LongMetres = 500, GapMetres = 300, PerDegree = 111320;
string[] canals = { "corinth", "dunare-marea-neagra", "albertkanaal", "kiel", "chesapeake-delaware" };
var tiles = new Dictionary<(int, int), DemTiles.Tile>();
double Cell(int row, int col, int latS, int lonW)
{
    if (row < 0) { latS++; row += DemTiles.Glo90Rows; }
    if (row >= DemTiles.Glo90Rows) { latS--; row -= DemTiles.Glo90Rows; }
    int cols = DemTiles.Glo90Cols(latS);
    if (col < 0) { lonW--; col += cols; }
    if (col >= cols) { lonW++; col -= cols; }
    if (!tiles.TryGetValue((latS, lonW), out var t))
    {
        string f = Path.Combine(args[0], DemTiles.ShortName(latS, lonW) + ".egl");
        tiles[(latS, lonW)] = t = File.Exists(f) ? DemTiles.Decode(File.ReadAllBytes(f)) : null;
    }
    return t?.Heights[row * t.Cols + col] ?? 0;
}
double Height(double lat, double lon)
{
    int latS = (int)Math.Floor(lat), lonW = (int)Math.Floor(lon);
    double r = (latS + 1 - lat) * DemTiles.Glo90Rows, c = (lon - lonW) * DemTiles.Glo90Cols(latS);
    int r0 = (int)Math.Floor(r), c0 = (int)Math.Floor(c);
    double f = r - r0, g = c - c0;
    return (Cell(r0, c0, latS, lonW) * (1 - g) + Cell(r0, c0 + 1, latS, lonW) * g) * (1 - f) + (Cell(r0 + 1, c0, latS, lonW) * (1 - g) + Cell(r0 + 1, c0 + 1, latS, lonW) * g) * f;
}
var text = new StringBuilder();
text.Append("# EA-0123 (decision 0146): the deepest cuts of the canals dug after 1318, each a line with the ground 150 m to its left and right\n");
text.Append("# (metres, Copernicus GLO-90), going from station to station. Lines: OpenStreetMap contributors (ODbL). Written by tools/CanalCuts.\n");
text.Append(CanalCuts.Header).Append('\n');
foreach (string canal in canals)
{
    int cuts = 0;
    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[1], canal + ".json")));
    foreach (var way in json.RootElement.GetProperty("elements").EnumerateArray())
    {
        if (!way.TryGetProperty("geometry", out var g)) continue;
        var line = g.EnumerateArray().Select(p => (Lat: p.GetProperty("lat").GetDouble(), Lon: p.GetProperty("lon").GetDouble())).ToArray();
        if (line.Length < 2 || line[0] == line[^1]) continue;
        var walk = new List<(double Lat, double Lon, double Left, double Right, double Depth)>();
        double carry = 0;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            double perLon = PerDegree * Math.Cos(line[i].Lat * Math.PI / 180);
            double dx = (line[i + 1].Lon - line[i].Lon) * perLon, dy = (line[i + 1].Lat - line[i].Lat) * PerDegree, length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-6) continue;
            dx /= length; dy /= length;
            double s = carry;
            for (; s < length; s += Step)
            {
                double lat = line[i].Lat + dy * s / PerDegree, lon = line[i].Lon + dx * s / perLon;
                double At(double right) => Height(lat - dx * right / PerDegree, lon + dy * right / perLon);
                double left = At(-CanalCuts.RimMetres), rightSide = At(CanalCuts.RimMetres);
                walk.Add((lat, lon, left, rightSide, Math.Min(left, rightSide) - new[] { At(-45), At(-22), At(0), At(22), At(45) }.Min()));
            }
            carry = s - length;
        }
        int gap = (int)(GapMetres / Step), every = (int)(StationMetres / Step);
        for (int from = 0; from < walk.Count; from++)
        {
            if (walk[from].Depth < StartMetres) continue;
            int to = from;
            for (int k = from; k < walk.Count && k - to <= gap; k++) if (walk[k].Depth >= StartMetres) to = k;
            double deepest = walk.GetRange(from, to - from + 1).Max(w => w.Depth);
            if ((to - from) * Step >= LongMetres && deepest >= DeepMetres)
            {
                cuts++;
                Console.WriteLine($"{canal} {cuts}: {(to - from) * Step / 1000:F1} km, {deepest:F0} m deep, {walk[from].Lat:F4},{walk[from].Lon:F4} to {walk[to].Lat:F4},{walk[to].Lon:F4}");
                for (int k = from; ; k = Math.Min(k + every, to))
                {
                    text.Append($"{canal}-{cuts}\t{walk[k].Lat:0.#####}\t{walk[k].Lon:0.#####}\t{walk[k].Left:0.#}\t{walk[k].Right:0.#}\n");
                    if (k == to) break;
                }
            }
            from = to;
        }
    }
    tiles.Clear();
}
File.WriteAllText(args[2], text.ToString());
return 0;
