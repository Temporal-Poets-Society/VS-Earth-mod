using System.Security.Cryptography;
using EarthMap.Core;

// Roads around 1318 (decision 0110): the road file (RoadData, EMRD version 1) read from the Alps test bake the atlas made
// (tests/fixtures/roads-1318-alps-14.bin, the same bytes RoadData.Files pins; EMRD 2 with density levels), its numbers as bake_roads.py and density.py wrote them; damaged
// files refused; roads rules 1; the courses laid out in blocks (RoadCourses), every point of every course on a road column;
// a road's height (level across, stepped a block at a time, short rises and dips flattened) and its knots straightened;
// stone bridges (RoadBridges) on synthetic crossings: their blocks, arches, clearance over the water and raised approaches.
// Args: repo root, and optionally a folder for road-raster PNGs of the Alps at 1:10 (to look at).
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
string pngs = args.Length > 1 ? Path.GetFullPath(args[1]) : null;
int passed = 0, skipped = 0;
void Skip(int count, string what) { skipped += count; Console.WriteLine($"SKIPPED {count}: {what}"); }
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }
bool Refused(byte[] b) { try { var d = RoadData.Read(b, "test"); for (int t = 0; t < d.Cols * d.Rows; t++) d.Tile(t); return false; } catch (InvalidDataException) { return true; } }

// ---------------------------------------------------------------- the file
string fixture = Path.Combine(root, "tests", "fixtures", "roads-1318-alps-14.bin");
byte[] bytes = File.ReadAllBytes(fixture);
var pin = Array.Find(RoadData.Files, f => f.Name == Path.GetFileName(fixture));
Check(pin != null && pin.Bytes == bytes.LongLength && Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == pin.Sha256,
    "The fixture is a road file this Earth pins");
// the newest, Europe's (3.8 MB, not in the repository): read where it is on this machine (the atlas's bake or a data store)
{
    var newest = RoadData.Newest;
    Check(newest.Name == "roads-1318-world-23.bin","New worlds get Europe's road file, its roads built level by level on the places of 1318 (" + newest.Name + ")");
    // EA-0493: a world keeps the file it was made with, so the one before the rivers' bends stays pinned as it was
    Check(RoadData.Files.Any(f => f.Name == "roads-1318-world-21.bin" && f.Bytes == 2_398_261
        && f.Sha256 == "a88e646e83b692d71d24b1d6357446ba8d3dfd2986aeac12ecda524cc6e0ca96"),
        "Worlds made before the roads followed the rivers' bends keep their road file, byte for byte");
    string[] where =
    {
        Path.Combine(root, "..", "..", "..", "..", "devtools", "EarthAtlas", "scripts", "roads-places", "work", "bake", newest.Name),
        Path.Combine(root, "..", "devtools", "EarthAtlas", "scripts", "roads-places", "work", "bake", newest.Name),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "data", newest.Name),
    };
    string found = where.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    if (found != null)
    {
        byte[] eb = File.ReadAllBytes(found);
        var eu = RoadData.Read(eb, newest.Name);
        int euPieces = 0;
        for (int t = 0; t < eu.Cols * eu.Rows; t++) euPieces += eu.Tile(t).Length;
        Check(eb.LongLength == newest.Bytes && Convert.ToHexString(SHA256.HashData(eb)).ToLowerInvariant() == newest.Sha256
            && eu.West <= -10 && eu.West + eu.Cols >= 40 && eu.South <= 35 && eu.South + eu.Rows >= 66 && eu.Roads.Length > 3000 && euPieces > 5000,
            "Europe's road file reads: " + eu.Roads.Length + " roads, " + euPieces + " pieces, tiles " + eu.West + ".." + (eu.West + eu.Cols) + " E, " + eu.South + ".." + (eu.South + eu.Rows) + " N");
        // EA-0233: built from places, level by level from the coarsest: a coarser world's roads are part of every finer
        // world's (each segment kept from level 0 up to its link's level, no gaps), and the links' strengths give all
        // three ranks (Earth's widths)
        bool nested = true;
        for (int t = 0; t < eu.Cols * eu.Rows; t++)
            foreach (var p in eu.Tile(t))
                foreach (uint m in p.Keep ?? Array.Empty<uint>()) nested &= m != 0 && (m & (m + 1)) == 0;
        var ranks = eu.Roads.Select(r => r.Rank).Distinct().OrderBy(r => r).ToArray();
        Check(nested && ranks.SequenceEqual(new byte[] { 0, 1, 2 }),
            "Europe's road file nests its levels (a coarser world's roads in every finer one's) and has main, secondary and local roads");
        // EA-0238: a road's rank comes from its level, never from traffic: the roads every world keeps (the regional
        // centres' network, level 4 of the file) are the main roads, and every main road is one of them
        // (EA-0239, the world file) the roads of Africa and North America are trails (the author, 27 November 2026: tracks
        // there, not roads; one reaches into Europe's box on the Algerian coast), so a road every world keeps is a main road
        // or a trail (rank 2), never a secondary road, and every main road is one of them
        bool mainIsTop = true;
        for (int t = 0; t < eu.Cols * eu.Rows; t++)
            foreach (var p in eu.Tile(t))
                if (p.Keep != null && p.Keep.Length > 0)
                {
                    bool top = (p.Keep[0] >> 4 & 1) != 0;
                    int rank = eu.Roads[p.Road].Rank;
                    mainIsTop &= (rank != 0 || top) && (!top || rank == 0 || rank == 2);
                }
        Check(mainIsTop, "The main roads are the roads every world keeps (the regional centres' network); in Africa and North America those are trails");
        // EA-0236, the author's table: places 25, 50, 100, 200 and 400 km apart, a world at 100 % Road density keeping them
        // 1,000 blocks apart (1:25 the 25 km level, 1:50 the 50 km, 1:100 the 100 km; 1:10 the finest, 25 km), 50 % 2,000
        Check(eu.Levels.Length == 5 && eu.Levels.Zip(new[] { 25.0, 50, 100, 200, 400 }).All(q => Math.Abs(q.First - q.Second) < 1e-3)
            && eu.LevelFor(25) == 0 && eu.LevelFor(10) == 0 && eu.LevelFor(50) == 1 && eu.LevelFor(100) == 2 && eu.LevelFor(25 / 0.5) == 1
            && eu.LevelFor(25 / 0.75) == 0 && eu.LevelFor(25 / 0.25) == 2,
            "Europe's levels: places 25 to 400 km apart, a world at 100 % laying them 1,000 blocks apart (" + string.Join(" ", eu.Levels) + ")");
        // EA-0352: a stone bridge only where one stood in 1318; the road still crosses there, by a crossing of another kind
        bool Crosses(double lat, double lon, bool bridge) => eu.Tile(eu.TileAt((int)Math.Floor(lon), (int)Math.Floor(lat)))
            .Any(p => p.Crossings.Any(c => (c.Kind == 0) == bridge && Math.Abs(p.Lat[c.Vertex] - lat) < .03 && Math.Abs(p.Lon[c.Vertex] - lon) < .03));
        Check(!Crosses(50.9353, 6.9655, true) && Crosses(50.9353, 6.9655, false) && !Crosses(50.0052, 8.2782, true) && !Crosses(44.6187, 22.6671, true) && Crosses(52.1174, 11.6563, true),
            "Roman bridges gone by 1318 are none (Cologne, Mainz, Drobeta); Magdeburg's stands");
    }
    else Skip(5, "Europe's road-file checks; " + newest.Name + " is not on this machine (atlas bake or Earth data store)");
}
var data = RoadData.Read(bytes, pin.Name);
Check(data.Units == 12000 && data.West == 6 && data.South == 45 && data.Cols == 5 && data.Rows == 3, "Header: 12,000 units a degree, tiles 6-11°E, 45-48°N");
Check(data.Roads.Length == 170 && data.Nodes.Length == 88 && data.Strings.Length == 62, "170 roads, 88 nodes, 62 strings (bake_roads.py's count)");
int tilesWith = 0, pieces = 0, crossings = 0, known = 0;
var piecesOf = new int[data.Roads.Length];
for (int t = 0; t < data.Cols * data.Rows; t++)
{
    var ps = data.Tile(t);
    if (ps.Length > 0) tilesWith++;
    foreach (var p in ps)
    {
        pieces++;
        piecesOf[p.Road]++;
        crossings += p.Crossings.Length;
        known += p.Crossings.Count(c => c.Kind != RoadData.CrossingUnknown);
        // a piece lies in its tile (its ends may sit on the edges)
        double w = data.West + t % data.Cols, s = data.South + t / data.Cols, e = 0.5001 / data.Units;
        Check(p.Lon.All(x => x >= w - e && x <= w + 1 + e) && p.Lat.All(y => y >= s - e && y <= s + 1 + e), "Piece of road " + p.Road + " inside tile " + t + " (to half a unit)");
    }
}
Check(tilesWith == 13, "13 tiles hold roads (" + tilesWith + ")");
Check(piecesOf.All(n => n >= 1), "Every road has a piece");
Check(crossings == 65 && known == 31, "65 river crossings, 31 at a recorded crossing (" + crossings + ", " + known + ")");
Check(data.Nodes.Count(n => n.Name.Length > 0) > 0 && data.Nodes.Any(n => n.Name == "Augusta Praetoria"), "Named junctions, Augusta Praetoria (Aosta) among them");
Check(data.Roads.Select(r => r.Source).Distinct().OrderBy(x => x).SequenceEqual(new[] { "Itiner-e", "Modelled trails", "OpenHistoricalMap" }),
    "Sources: Itiner-e, OpenHistoricalMap, modelled trails");
Check(data.TileAt(7, 45) == 1 && data.TileAt(5, 45) == -1 && data.TileAt(10, 48) == -1, "Tiles by their south-west corner");
Console.WriteLine("roads by kind: " + string.Join(", ", data.Roads.GroupBy(r => r.Kind).OrderBy(g => g.Key).Select(g => RoadData.Kinds[g.Key] + " " + g.Count())));

// ---------------------------------------------------------------- damaged files are refused
{
    var b = (byte[])bytes.Clone(); b[0] = (byte)'X';
    Check(Refused(b), "Bad magic");
    b = (byte[])bytes.Clone(); b[4] = 3;
    Check(Refused(b), "Another version");
    Check(Refused(bytes[..200]), "Truncated");
    // the first tile's brotli damaged in its middle
    int index = 52 + 4 + 4 * BitConverter.ToInt32(bytes, 52);   // version 2: the density levels before the tile index
    int at = BitConverter.ToInt32(bytes, index + 8 * 1), len = BitConverter.ToInt32(bytes, index + 4 + 8 * 1);
    b = (byte[])bytes.Clone();
    for (int i = at + len / 3; i < at + len / 3 + 16; i++) b[i] ^= 0x5A;
    Check(Refused(b), "A damaged tile");
}

// ---------------------------------------------------------------- road density levels (EMRD 2, EA-0222)
// The author, 24 November 2026: "in the end road density should be also GUI tunable parameter"; the atlas's density.py.
{
    Check(data.Levels.Length == 17 && Math.Abs(data.Levels[0] - 2) < 1e-4 && Math.Abs(data.Levels[^1] - 512) < 1e-2,
        "17 density levels from 2 to 512 m a block-unit (" + string.Join(" ", data.Levels.Select(l => l.ToString("0.#"))) + ")");
    Check(data.LevelFor(25) == 7 && data.LevelFor(25 / 2.0) == 5 && data.LevelFor(10) == 5 && data.LevelFor(200) == 13 && data.LevelFor(5000) == 16 && data.LevelFor(0.1) == 0,
        "A world's level: the nearest on a log scale (1:25 at 100 % level 7, at 200 % level 5; 1:10 level 5; 1:200 level 13)");
    double[] kept = new double[17];
    double total = 0;
    int withKeep = 0, pieceCount = 0;
    for (int t = 0; t < data.Cols * data.Rows; t++)
        foreach (var p in data.Tile(t))
        {
            pieceCount++;
            if (p.Keep != null && p.Keep.Length == p.Lon.Length - 1) withKeep++;
            for (int k = 1; k < p.Lon.Length; k++)
            {
                double len = Math.Sqrt(Math.Pow((p.Lon[k] - p.Lon[k - 1]) * Math.Cos(p.Lat[k] * Math.PI / 180), 2) + Math.Pow(p.Lat[k] - p.Lat[k - 1], 2));
                total += len;
                for (int l = 0; l < 17; l++) if (RoadData.Kept(p, k - 1, l)) kept[l] += len;
            }
        }
    Check(withKeep == pieceCount, "Every piece gives a level mask per segment");
    Check(kept[0] / total > 0.8 && kept[7] / total is > 0.4 and < 0.6 && kept[13] / total < 0.1 && kept[16] == 0,
        "Kept road length: most at level 0, about half at 1:25 (level 7), little at 1:200, none at the coarsest (" + string.Join(" ", kept.Select(k => (100 * k / total).ToString("0"))) + " %)");
    Check(RoadData.Kept(data.Tile(data.TileAt(7, 45))[0], 0, -1), "Level -1 keeps every road");
    string old = Path.Combine(root, "tests", "fixtures", "roads-1318-alps-13.bin");
    if (!File.Exists(old)) { Console.WriteLine("FAIL required road fixture is missing: " + old); return 1; }
    if (File.Exists(old))
    {
        var v1 = RoadData.Read(File.ReadAllBytes(old), "roads-1318-alps-13.bin");
        Check(v1.Levels.Length == 0 && v1.LevelFor(25) == -1 && v1.Roads.Length == data.Roads.Length && v1.Tile(v1.TileAt(7, 45)).All(p => p.Keep == null),
            "A version 1 file (bake 13) still reads: no levels, every road kept");
    }
}

// ---------------------------------------------------------------- roads rules 1
var rules = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v1.json")), 1);
RoadRules.Way Way(byte kind, byte rank, byte state = 0) => rules.For(new RoadData.Road { Kind = kind, Rank = rank, State = state });
Check(rules.Block[RoadRules.Paved] == "game:stonepath-free" && rules.PavedSnow == "game:stonepath-snow" && rules.Block[RoadRules.Trodden] == "game:packeddirt-trampledearth"
    && rules.PavedStairs == "game:stonepathstairs-up-{side}-free" && rules.PavedStairsSnow == "game:stonepathstairs-up-{side}-snow",
    "Stone path, its stairs at the steps (the author, 24 November 2026: \"otherwise player is not autoelevated\"); trampled earth still defined");
Check(Way(RoadData.KindBuilt, 0) is { Surface: RoadRules.Paved, Width: 4 } && Way(RoadData.KindTrack, 0) is { Surface: RoadRules.Paved, Width: 3 }
    && Way(RoadData.KindModelled, 2) is { Surface: RoadRules.Paved, Width: 3 }, "4 blocks for main built roads (the author: large roads up to 4), 3 for tracks and paths");
Check(Way(RoadData.KindEarth, 0) is { Surface: RoadRules.Paved, Width: 3 } && Way(RoadData.KindBuilt, 1).Width == 3, "Earth roads paved 3 wide, secondary built roads 3");
Check(Enumerable.Range(0, RoadData.Kinds.Length).All(k => Enumerable.Range(0, 3).All(r => Way((byte)k, (byte)r) is var w && (w.Surface == RoadRules.None || w.Width >= 3)))
    && Way(RoadData.KindBuilt, 2, RoadData.StateOutOfUse).Width >= 3,
    "No road narrower than 3 blocks (the author, 25 November 2026: \"Large main roads crossed by 1-2 block paths looks bad. Make 3 block wide a minimum\")");
Check(Enumerable.Range(0, RoadData.Kinds.Length).All(k => Way((byte)k, 0).Surface is RoadRules.Paved or RoadRules.None), "Every road stone path (the author, 24 November 2026: \"use only stone path for now\")");
Check(Way(RoadData.KindWater, 0).Surface == RoadRules.None && Way(RoadData.KindBuilt, 0, RoadData.StateLater).Surface == RoadRules.None,
    "Water routes and roads first used after 1318 are not laid");
Check(Way(RoadData.KindBuilt, 0, RoadData.StateOutOfUse) is { Surface: RoadRules.Paved, Width: 3 }, "A road out of use by 1318 is a path 3 wide, the narrowest");
Check(rules.FordDepth == 1, "Fords up to 1 block deep");
Check(rules.Smooth == 2 && rules.Flatten == 12 && rules.Shoulder == 2 && rules.SolidBelow == 3 && rules.Verge == 4,
    "Profile: median of 5, rises and dips under 12 flattened, banks shaped 2 columns out, caves filled 3 down; no trees within 4 blocks");
Check(rules.MaxChord == 64 && rules.MinRatio == 1.25 && rules.SharpTurn == 60 && rules.ShortLeg == 8 && rules.MaxGrade == 0.5 && rules.MaxCut == 6,
    "Straightening: within 64 blocks at 1.25 times the line, corners of 60° on legs under 8; no steeper than a block in 2, no cut over 6");
Console.WriteLine("roads rules 1: " + rules.Describe());
// roads rules 2 (EA-0252, the author, 28 November 2026: "road stone path being placed on 1 block stream beds"): the same but
// for the ford depth, 0: no road block in water, the banks still coming down to it
{
    var rules2 = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v2.json")), 2);
    string d1 = rules.Describe(), d2 = rules2.Describe();
    Check(rules2.FordDepth == 0 && rules2.FordRun == rules.FordRun && rules2.FordMaxDrop == rules.FordMaxDrop
        && d2 == d1.Replace("fords up to 1 block deep", "fords up to 0 blocks deep"),
        "Roads rules 2 are rules 1 with no road in water: ford depth 0, the banks' run and drop as before (" + d2 + ")");
    Check(rules2.SpringsOff < 0 && !rules2.RestoresBridges && rules2.ColumnRock && !rules2.RampUntilClear && !rules.RestoresBridges && rules.ColumnRock,
        "Rules 1 and 2 keep their behaviour: springs not kept off, bridge blocks not put back, a column's rock, ramps of 8 passes");
    // roads rules 3 (fix window F5): rules 2 with springs kept off (EA-0235), bridge blocks put back (EA-0290) and ramps
    // worked out until clear (EA-0291); a bridge's rock as in rules 2 (EA-0264 open: on vanilla's rock layers, the default,
    // no bridge has a geology rock, and the fallback rock made the Cologne bridge of level B one rock)
    var rules3 = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v3.json")), 3);
    string d3 = rules3.Describe();
    Check(RoadRules.RestoreRules == 3 && rules3.SpringsOff == 2 && rules3.RestoresBridges && rules3.ColumnRock && rules3.RampUntilClear
        && d3.StartsWith(d2) && d3.Length > d2.Length,
        "Roads rules 3 are rules 2 with springs 2 blocks off, bridge blocks put back, ramps until clear, the bridge's rock as before (" + d3.Substring(d2.Length) + ")");
}

// ---------------------------------------------------------------- the courses in blocks
Check(Math.Abs(RoadCourses.Reach(1, 1, 0) - 0.5) < 1e-12 && Math.Abs(RoadCourses.Reach(1, 1, 1) - Math.Sqrt(.5)) < 1e-12 && Math.Abs(RoadCourses.Reach(3, 0, -2) - 1.5) < 1e-12,
    "A road's reach: half a column along a row, 0.71 on a diagonal, plus (width - 1) / 2");
// a 1:10 world's scale (about 11,132 blocks a degree), the ring without a gutter
const double Bpd = 11132;
var geo = new EarthGeometry { RingStart = 0, RingLength = 360 * Bpd, Wraps = true, Gutter = 0, EquatorZ = 90 * Bpd, BlocksPerDegreeZ = Bpd, SeamLon0 = -169.25 };
var courses = new RoadCourses(data, rules, geo);
var cache = new Dictionary<(int, int), byte[]>();
byte[] ChunkOf(int cx, int cz)
{
    if (!cache.TryGetValue((cx, cz), out var s)) { s = new byte[1024]; courses.Lay(cx * 32, cz * 32, s); cache[(cx, cz)] = s; }
    return s;
}
byte SurfaceAt(double x, double z)
{
    int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
    return ChunkOf(bx >> 5, bz >> 5)[(bz & 31) * 32 + (bx & 31)];
}
// every point of every laid course lies on a road column of at least its own surface, sampled every quarter block
int samples = 0, off = 0;
for (int t = 0; t < data.Cols * data.Rows; t++)
    foreach (var p in data.Tile(t))
    {
        var way = rules.For(data.Roads[p.Road]);
        if (way.Surface == RoadRules.None) continue;
        for (int k = 1; k < p.Lon.Length; k++)
        {
            geo.FromGeo(p.Lat[k - 1], p.Lon[k - 1], out double ax, out double az);
            geo.FromGeo(p.Lat[k], p.Lon[k], out double bx, out double bz);
            int n = Math.Max(1, (int)Math.Ceiling(4 * Math.Max(Math.Abs(bx - ax), Math.Abs(bz - az))));
            for (int i = 0; i <= n; i++)
            {
                byte s = SurfaceAt(ax + (bx - ax) * i / n, az + (bz - az) * i / n);
                samples++;
                if (s == RoadRules.None || s > way.Surface) off++;
            }
        }
    }
Check(samples > 100000 && off == 0, "Every point of every course lies on a road column (" + samples + " samples, " + off + " off)");
// a width-4 paved road is 4 columns across where it runs along a row: count across the Roman roads' straight runs
// (a centre exactly on the band's edge makes 5, rarely)
{
    int fours = 0, tested = 0;
    for (int t = 0; t < data.Cols * data.Rows && tested < 2000; t++)
        foreach (var p in data.Tile(t))
        {
            var way = rules.For(data.Roads[p.Road]);
            if (way.Width != 4) continue;
            for (int k = 1; k < p.Lon.Length && tested < 2000; k++)
            {
                geo.FromGeo(p.Lat[k - 1], p.Lon[k - 1], out double ax, out double az);
                geo.FromGeo(p.Lat[k], p.Lon[k], out double bx, out double bz);
                double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 8 || Math.Abs(dz) > 0.05 * len) continue;   // runs along a row (x)
                double mx = (ax + bx) / 2, mz = (az + bz) / 2;
                int col = (int)Math.Floor(mx), across = 0;
                for (int dzc = -5; dzc <= 5; dzc++) if (SurfaceAt(col + .5, Math.Floor(mz) + dzc + .5) != RoadRules.None) across++;
                tested++;
                if (across == 4) fours++;
            }
        }
    Check(tested > 0 && fours >= 0.8 * tested, "A main built road along a row is 4 columns across (" + fours + " of " + tested + " runs)");
}
// World Map's read (MapSegments, WM-0061): every road column a chunk's Lay gives lies within reach of a segment the read returns
// for that chunk's box (or under one: Lay also takes a column the course crosses), and every segment it returns reaches the box
{
    int chunksChecked = 0, columnsChecked = 0, missed = 0, outside = 0, surfaces = 0;
    foreach (var ((cx, cz), s) in cache.OrderBy(e => e.Key).ToList())
    {
        if (!s.Any(v => v != RoadRules.None)) continue;
        double x0 = cx * 32, z0 = cz * 32, x1 = x0 + 32, z1 = z0 + 32;
        var seg = courses.MapSegments(x0, z0, x1, z1);
        if (seg.Length % 6 != 0) { missed++; break; }
        for (int i = 0; i < seg.Length; i += 6)
        {
            if (Math.Max(seg[i], seg[i + 2]) + seg[i + 4] < x0 || Math.Min(seg[i], seg[i + 2]) - seg[i + 4] > x1
                || Math.Max(seg[i + 1], seg[i + 3]) + seg[i + 4] < z0 || Math.Min(seg[i + 1], seg[i + 3]) - seg[i + 4] > z1) outside++;
            if (seg[i + 5] != RoadRules.Paved && seg[i + 5] != RoadRules.Trodden) surfaces++;
        }
        for (int c = 0; c < 1024; c++)
        {
            if (s[c] == RoadRules.None) continue;
            columnsChecked++;
            double px = x0 + (c & 31) + 0.5, pz = z0 + (c >> 5) + 0.5;
            bool near = false;
            for (int i = 0; i < seg.Length && !near; i += 6)
            {
                double dx = seg[i + 2] - seg[i], dz = seg[i + 3] - seg[i + 1], len2 = dx * dx + dz * dz;
                double t = len2 > 0 ? Math.Clamp(((px - seg[i]) * dx + (pz - seg[i + 1]) * dz) / len2, 0, 1) : 0;
                double ex = px - seg[i] - t * dx, ez = pz - seg[i + 1] - t * dz;
                near = Math.Sqrt(ex * ex + ez * ez) <= seg[i + 4] + Math.Sqrt(0.5) + 1e-9;
            }
            if (!near) missed++;
        }
        if (++chunksChecked >= 400) break;
    }
    Check(chunksChecked > 50 && columnsChecked > 1000 && missed == 0 && outside == 0 && surfaces == 0,
        "MapSegments covers every laid road column of " + chunksChecked + " chunks (" + columnsChecked + " columns, " + missed + " missed, "
        + outside + " segments outside their box, " + surfaces + " with another surface)");
    Check(courses.MapSegments(0, 0, 32, 32).Length == 0 && courses.MapSegments(10, 10, 5, 5).Length == 0, "MapSegments: none far from the roads, none for an empty box");
    // EA-0262: a box wider than half the ring (100° W to 100° E) is that box, not its complement across the seam
    {
        geo.FromGeo(49, 5, out double ax, out double az);
        geo.FromGeo(44, 12, out double bx, out double bz);
        var alps = courses.MapSegments(Math.Min(ax, bx), Math.Min(az, bz), Math.Max(ax, bx), Math.Max(az, bz));
        geo.FromGeo(49, -100, out ax, out az);
        geo.FromGeo(44, 100, out bx, out bz);
        var wide = courses.MapSegments(Math.Min(ax, bx), Math.Min(az, bz), Math.Max(ax, bx), Math.Max(az, bz));
        Check(alps.Length > 0 && wide.Length == alps.Length, "MapSegments on a box from 100° W to 100° E reads the Alps (" + wide.Length / 6 + " of " + alps.Length / 6 + " segments)");
    }
    // The read never lays out a tile in a pass's own cache (the review of 24 November 2026): on a map's thread the terrain may
    // lack the fine heights a generation thread waits for, and a tile laid out from those would be what chunks are laid by.
    {
        RoadBridges.ColumnAt flat = (x, z) => (100, -1);
        var pass = new RoadCourses(data, rules, geo, flat);
        var ((cx, cz), _) = cache.First(e => e.Value.Any(v => v != RoadRules.None));
        var before = pass.Loaded().Tiles;
        var read = pass.MapSegments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32);
        Check(before == 0 && pass.Loaded().Tiles == 0 && read.Length > 0, "MapSegments leaves the pass's tiles alone (" + pass.Loaded().Tiles + " laid out, " + read.Length / 6 + " segments read as recorded)");
        var laid = new byte[1024];
        pass.Lay(cx * 32, cz * 32, laid);
        var after = pass.MapSegments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32);
        var plain = courses.MapSegments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32);
        Check(pass.Loaded().Tiles > 0 && after.SequenceEqual(read) && read.SequenceEqual(plain),
            "the read answers the same before and after the pass lays the tile out, as a terrainless instance does");
    }
}

// World Map's read as the game lays the roads (RoadMapRead, WM-0070). The author, 28 November 2026: "map predicts path over
// river where is not bridge or road on water" (a crossing without a bridge), "road placement in new version does not match
// map prediction" (the road file's knots, which the pass straightens). The read's courses are the pass's, from instances of
// its own, less deep water off a bridge.
{
    double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
    // a crossing of a road the world lays where only that road's two segments come within 12 blocks
    (RoadData.Piece P, double X, double Z) Pick(Func<byte, bool> kind)
    {
        for (int t = 0; t < data.Cols * data.Rows; t++)
            foreach (var p in data.Tile(t))
            {
                if (rules.For(data.Roads[p.Road]).Surface == RoadRules.None) continue;
                foreach (var c in p.Crossings)
                {
                    if (!kind(c.Kind)) continue;
                    geo.FromGeo(p.Lat[c.Vertex], p.Lon[c.Vertex], out double x, out double z);
                    var near = courses.MapSegments(x - 12, z - 12, x + 12, z + 12);
                    bool own = near.Length == 12;
                    for (int i = 0; own && i < near.Length; i += 6) own = near[i] == x && near[i + 1] == z || near[i + 2] == x && near[i + 3] == z;
                    if (own) return (p, x, z);
                }
            }
        return (null, 0, 0);
    }
    // a round lake on a point, its columns' centres within r of it, depth blocks deep, on flat ground
    RoadBridges.ColumnAt Lake(double x, double z, double r, int depth) => (cx, cz) => Dist(cx + 0.5, cz + 0.5, x, z) <= r ? (99 - depth, 99) : (100, -1);
    RoadBridges.ColumnAt flat = (x, z) => (100, -1);
    // the read, and the pass it reads (each with instances of its own, built as RoadPass.For builds them)
    (RoadMapRead Read, RoadCourses Pass, RoadCourses Courses) Build(RoadBridges.ColumnAt col, Func<int, int, bool> ice = null, Func<int> missed = null)
    {
        bool By(RoadBridges b, double x, double z)
        {
            foreach (var br in b.Near((int)Math.Floor(x) & ~31, (int)Math.Floor(z) & ~31))
                if (x >= br.MinX - 4 && x <= br.MaxX + 4 && z >= br.MinZ - 4 && z <= br.MaxZ + 4) return true;
            return false;
        }
        var passBridges = new RoadBridges(data, rules, geo, col);
        var mapBridges = new RoadBridges(data, rules, geo, col);
        var mapCourses = new RoadCourses(data, rules, geo, col, (x, z) => By(mapBridges, x, z));
        RoadMapRead.GroundAt ground = (x, z) => { var (t, w) = col(x, z); return (t, w, ice?.Invoke(x, z) == true); };
        return (new RoadMapRead(mapCourses, mapBridges, ground, missed), new RoadCourses(data, rules, geo, col, (x, z) => By(passBridges, x, z)), mapCourses);
    }
    double Length(double[] s) { double l = 0; for (int i = 0; i < s.Length; i += 6) l += Dist(s[i], s[i + 1], s[i + 2], s[i + 3]); return l; }
    // points of the segments (every tenth of a block, tol blocks clear of their ends) on water deeper than a ford
    int Deep(double[] s, RoadBridges.ColumnAt col, double tol)
    {
        int n = 0;
        for (int i = 0; i < s.Length; i += 6)
        {
            double len = Dist(s[i], s[i + 1], s[i + 2], s[i + 3]);
            for (double d = tol; d <= len - tol; d += 0.1)
            {
                var (top, water) = col((int)Math.Floor(s[i] + (s[i + 2] - s[i]) * d / len), (int)Math.Floor(s[i + 1] + (s[i + 3] - s[i + 1]) * d / len));
                if (water - top > rules.FordDepth) n++;
            }
        }
        return n;
    }
    // points of the segments (every tenth of a block) within r of a point
    int Within(double[] s, double x, double z, double r)
    {
        int n = 0;
        for (int i = 0; i < s.Length; i += 6)
        {
            double len = Dist(s[i], s[i + 1], s[i + 2], s[i + 3]);
            for (double d = 0; d <= len; d += 0.1)
                if (Dist(s[i] + (s[i + 2] - s[i]) * d / Math.Max(len, 1e-9), s[i + 1] + (s[i + 3] - s[i + 1]) * d / Math.Max(len, 1e-9), x, z) < r) n++;
        }
        return n;
    }
    // the road columns the pass lays in a chunk (dry or a ford: RoadPass leaves deep water without road) that no segment of
    // the read for the chunk's box reaches (within its reach and half a column's diagonal, as the read's other check, and extra)
    int Missed(RoadCourses pass, RoadMapRead read, RoadBridges.ColumnAt col, int cx, int cz, double extra, out int laid)
    {
        var s = new byte[1024];
        pass.Lay(cx * 32, cz * 32, s);
        var seg = read.Segments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32, 1);
        int missed = 0;
        laid = 0;
        for (int c = 0; c < 1024; c++)
        {
            if (s[c] == RoadRules.None) continue;
            int bx = cx * 32 + (c & 31), bz = cz * 32 + (c >> 5);
            var (top, water) = col(bx, bz);
            if (water - top > rules.FordDepth) continue;
            laid++;
            double px = bx + 0.5, pz = bz + 0.5;
            bool near = false;
            for (int i = 0; i < seg.Length && !near; i += 6)
            {
                double dx = seg[i + 2] - seg[i], dz = seg[i + 3] - seg[i + 1], len2 = dx * dx + dz * dz;
                double t = len2 > 0 ? Math.Clamp(((px - seg[i]) * dx + (pz - seg[i + 1]) * dz) / len2, 0, 1) : 0;
                near = Dist(px, pz, seg[i] + t * dx, seg[i + 1] + t * dz) <= seg[i + 4] + Math.Sqrt(0.5) + extra + 1e-9;
            }
            if (!near) missed++;
        }
        return missed;
    }
    // on flat dry land: the courses as the pass lays them (knots straightened), drawn where every one of its road columns is
    {
        var (read, pass, _) = Build(flat);
        int chunks = 0, columns = 0, missed = 0;
        foreach (var (cx, cz) in cache.Keys.OrderBy(k => k).ToList())
        {
            missed += Missed(pass, read, flat, cx, cz, 0, out int laid);
            columns += laid;
            if (laid > 0 && ++chunks >= 300) break;
        }
        var (_, _, straightened, _) = pass.Loaded();
        bool differs = false;
        foreach (var (cx, cz) in cache.Keys.OrderBy(k => k).Take(400))
            differs |= !read.Segments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32, 1).SequenceEqual(courses.MapSegments(cx * 32, cz * 32, cx * 32 + 32, cz * 32 + 32));
        Check(chunks > 50 && columns > 1000 && missed == 0 && straightened > 0 && differs,
            "The read draws the courses the pass lays: every road column of " + chunks + " chunks within reach of it (" + columns + " columns, "
            + missed + " missed; " + straightened + " vertices straightened, which the recorded courses keep)");
        var (cx0, cz0) = cache.Keys.OrderBy(k => k).First(k => cache[k].Any(v => v != RoadRules.None));
        double bx0 = cx0 * 32, bz0 = cz0 * 32;
        Check(read.Segments(bx0, bz0, bx0 + 32, bz0 + 32, 1).SequenceEqual(read.Segments(bx0, bz0, bx0 + 32, bz0 + 32, 1)), "The same answer each time");
    }
    var (up, ux, uz) = Pick(k => !rules.Bridges(k));
    var (bp, bx, bz) = Pick(k => rules.Bridges(k));
    Check(up != null && bp != null, "The fixture has a crossing of each sort with only its road near it");
    if (up != null && bp != null)
    {
        // a crossing without a bridge through a lake: no road on its deep water, the road to its shore
        var lake = Lake(ux, uz, 10, 4);
        var (read, pass, mapCourses) = Build(lake);
        var cut = read.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 1);
        int passTiles = pass.Loaded().Tiles;
        var laid = mapCourses.LaidSegments(ux - 40, uz - 40, ux + 40, uz + 40);
        double lost = Length(laid) - Length(cut);
        int missed = 0, columns = 0;
        for (int cz = (int)Math.Floor((uz - 40) / 32); cz <= (int)Math.Floor((uz + 40) / 32); cz++)
            for (int cx = (int)Math.Floor((ux - 40) / 32); cx <= (int)Math.Floor((ux + 40) / 32); cx++)
            {
                missed += Missed(pass, read, lake, cx, cz, 1, out int n);
                columns += n;
            }
        // drawn where any column across the road is laid (the review of 28 November 2026): within the lake no further than its
        // road's reach and a column from the shore
        int inside = Within(cut, ux, uz, 10 - Math.Floor(rules.For(data.Roads[up.Road]).Width / 2.0) - 1.5);
        Check(inside == 0 && lost > 14 && lost < 24 && missed == 0 && columns > 0,
            "A crossing without a bridge through a lake 10 blocks round, 4 deep: no road drawn on its deep water (" + lost.ToString("0.0")
            + " blocks left out, " + inside + " points inside), every road column the pass lays round it drawn (" + columns + ", " + missed + " missed)");
        var coarse = read.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 16);
        Check(Within(coarse, ux, uz, 10 - Math.Floor(rules.For(data.Roads[up.Road]).Width / 2.0) - 9.5) == 0 && Length(laid) - Length(coarse) > 4,
            "Read every 8 blocks (a 16-block texel), the lake still cuts the road (" + (Length(laid) - Length(coarse)).ToString("0.0") + " blocks left out)");
        // above 16 blocks a texel: the recorded courses, uncut, without a terrain read (the review of 28 November 2026: a
        // country's map would lay tiles out and shape bridges everywhere, and the cut took out roads the pass moves off a shore)
        int reads = 0;
        var counted = Build((x, z) => { reads++; return lake(x, z); }).Read;
        Check(counted.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 32).SequenceEqual(courses.MapSegments(ux - 40, uz - 40, ux + 40, uz + 40)) && reads == 0,
            "Above 16 blocks a texel the courses as recorded, uncut, and no terrain read (" + reads + ")");
        // a layout that took the built-in heights (FineElevation.MissedReads moved) is not kept: the next read lays it out again
        int misses = 0;
        var (missing, _, missingCourses) = Build((x, z) => { misses++; return lake(x, z); }, null, () => misses);
        var once = missing.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 1);
        int keptAfterMiss = missingCourses.Loaded().Tiles;
        var (fine, _, fineCourses) = Build(lake);
        fine.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 1);
        Check(once.SequenceEqual(cut) && keptAfterMiss == 0 && fineCourses.Loaded().Tiles > 0,
            "A read that took the built-in heights keeps none of the tiles it laid out (" + keptAfterMiss + " kept; " + fineCourses.Loaded().Tiles + " by a read that didn't)");
        // glacier ice: the pass leaves it as it is, so the map draws no road on it
        var glacier = Build(flat, (x, z) => Dist(x + 0.5, z + 0.5, ux, uz) <= 10);
        var iced = glacier.Read.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 1);
        double onIce = Length(glacier.Courses.LaidSegments(ux - 40, uz - 40, ux + 40, uz + 40)) - Length(iced);
        Check(onIce > 16 && onIce < 24, "No road drawn over glacier ice (" + onIce.ToString("0.0") + " blocks left out)");
        var ford = Build(Lake(ux, uz, 10, rules.FordDepth));
        Check(ford.Read.Segments(ux - 40, uz - 40, ux + 40, uz + 40, 1).SequenceEqual(ford.Courses.LaidSegments(ux - 40, uz - 40, ux + 40, uz + 40)),
            "Water no deeper than a ford keeps its road (crossed on its bed)");
        // a recorded bridge's crossing through the same lake: the stone bridge stands, and the road is drawn over it
        var blake = Lake(bx, bz, 10, 4);
        var (bread, _, bcourses) = Build(blake);
        var standing = new RoadBridges(data, rules, geo, blake).Near((int)Math.Floor(bx) & ~31, (int)Math.Floor(bz) & ~31);
        var over = bread.Segments(bx - 40, bz - 40, bx + 40, bz + 40, 1);
        Check(standing.Count > 0 && Deep(over, blake, 0.5) > 0 && over.SequenceEqual(bcourses.LaidSegments(bx - 40, bz - 40, bx + 40, bz + 40)),
            "A recorded bridge's crossing is drawn over its deep water where the stone bridge stands (" + standing.Count + " bridge)");
        // EA-0292: the same lake under glacier ice: the pass builds the bridge (Shape needs only water over the ground), so the
        // road is drawn over it, not left out as on ice without a bridge
        var icedBridge = Build(blake, (x, z) => Dist(x + 0.5, z + 0.5, bx, bz) <= 10);
        var overIce = icedBridge.Read.Segments(bx - 40, bz - 40, bx + 40, bz + 40, 1);
        double gap = Length(icedBridge.Courses.LaidSegments(bx - 40, bz - 40, bx + 40, bz + 40)) - Length(overIce);
        Check(Deep(overIce, blake, 0.5) > 0 && gap < 1, "A bridge over glacier ice is drawn (" + gap.ToString("0.0") + " blocks left out)");
        Check(passTiles == 0, "The read lays none of the pass's tiles out (its courses are an instance of its own)");
    }
}

// ---------------------------------------------------------------- a road's height (RoadCourses.Profile)
// The author, 24 November 2026: "we need to make surface flat by either elevating or carving terrain or both", "when there
// are small height chances that go down and up or reverse - we should just flatten them".
{
    // water over a station with unknown ground: the banks either side decide (no ford, no bridge rule)
    short[] P(int[] g, bool[] k = null)
    {
        k ??= g.Select(_ => true).ToArray();
        return RoadCourses.Profile(g, g.Select((h, i) => k[i] ? -1 : h + 1).ToArray(), k.Select(x => !x).ToArray(), rules.Smooth, rules.Flatten, 1, 0);
    }
    bool Walkable(short[] r) => r.Zip(r.Skip(1)).All(t => Math.Abs(t.First - t.Second) <= 1);
    var flat = Enumerable.Repeat(100, 40).ToArray();
    var bump = (int[])flat.Clone(); for (int i = 15; i < 20; i++) bump[i] = 102;
    var dip = (int[])flat.Clone(); for (int i = 15; i < 22; i++) dip[i] = 97;
    Check(P(bump).All(h => h == 100) && P(dip).All(h => h == 100), "A rise of 5 stations and a dip of 7 are flattened");
    var noisy = Enumerable.Range(0, 60).Select(i => 100 + (i % 3 == 1 ? 1 : 0)).ToArray();
    Check(P(noisy).Distinct().Count() == 1, "Ground that goes a block up and down every few stations makes a level road");
    var slope = Enumerable.Range(0, 60).Select(i => 100 + i / 4).ToArray();
    var rs = P(slope);
    Check(Walkable(rs) && rs[0] == 100 && rs[^1] == slope[^1] && rs.Zip(rs.Skip(1)).All(t => t.Second >= t.First),
        "A steady climb stays a climb, a block at a time, its ends on their own ground");
    var cliff = Enumerable.Range(0, 30).Select(i => i < 15 ? 100 : 108).ToArray();
    var rc = P(cliff);
    Check(Walkable(rc) && rc[0] == 100 && rc[^1] == 108, "A cliff of 8 becomes 8 single steps (stairs), never a jump");
    var wide = (int[])flat.Clone(); for (int i = 10; i < 30; i++) wide[i] = 104;
    Check(P(wide).Skip(14).Take(12).All(h => h == 104), "A rise longer than the flattening stays (a real hill)");
    var river = (int[])flat.Clone(); var dry = flat.Select(_ => true).ToArray();
    for (int i = 18; i < 24; i++) { river[i] = 90; dry[i] = false; }
    Check(P(river, dry).All(h => h == 100), "Over water the banks decide: the road keeps the banks' height");
    // a ford (EA-0219; the author: "gradual slope down so that ford have stone path block at water level at bank"): banks
    // 4 over a stream whose water's top is block 96
    {
        var g = Enumerable.Repeat(100, 40).ToArray();
        var w = Enumerable.Repeat(-1, 40).ToArray();
        for (int i = 18; i < 21; i++) { g[i] = 94; w[i] = 96; }
        var r = RoadCourses.Profile(g, w, new bool[40], rules.Smooth, rules.Flatten, rules.FordRun, rules.FordMaxDrop);
        Check(r[17] == 96 && r[21] == 96, "A ford's bank stations lie at the water's level (" + r[17] + ", " + r[21] + ")");
        Check(r[15] == 97 && r[13] == 98 && r[11] == 99 && r[9] == 100 && r[23] == 97 && r[29] == 100 && Walkable(r),
            "The banks come down to it a block every 2 stations (" + string.Join(" ", r.Skip(8).Take(24)) + ")");
        var gorge = (int[])g.Clone(); for (int i = 0; i < 40; i++) if (w[i] < 0) gorge[i] = 110;
        var rg = RoadCourses.Profile(gorge, w, new bool[40], rules.Smooth, rules.Flatten, rules.FordRun, rules.FordMaxDrop);
        Check(rg[17] == 110 && rg[21] == 110, "Banks more than 6 over the water (a gorge) keep their height");
        var rb = RoadCourses.Profile(g, w, Enumerable.Range(0, 40).Select(i => w[i] >= 0).ToArray(), rules.Smooth, rules.Flatten, rules.FordRun, rules.FordMaxDrop);
        Check(rb[17] == 100 && rb[21] == 100, "At a bridge the banks keep their height for its approaches");
    }
}

// ---------------------------------------------------------------- off the water it runs along (RoadCourses.KeepOffWater)
// The author, 24 November 2026: "stream and road very close and road goes back and forth over it as small angle. Can we
// just move road to not do that".
{
    // a stream weaving across z = 0 (a block wide, swinging 2 blocks either side every 40 blocks) and a 4-wide road along it
    bool Stream(int x, int z) => z == (int)Math.Round(2 * Math.Sin(x * Math.PI / 20));
    var road = new List<(double X, double Z)> { (0, 0.5), (200, 0.5) };
    var fix = new[] { true, true };
    int WetUnder(IReadOnlyList<(double X, double Z)> p)
    {
        int n = 0;
        for (int x = 20; x < 180; x++)
        {
            int i = 0;
            while (i < p.Count - 2 && p[i + 1].X < x) i++;
            double t = (x + 0.5 - p[i].X) / (p[i + 1].X - p[i].X), cz = p[i].Z + t * (p[i + 1].Z - p[i].Z);
            for (int z = (int)Math.Floor(cz - 2); z <= (int)Math.Floor(cz + 2); z++) if (Stream(x, z)) n++;
        }
        return n;
    }
    var moved = RoadCourses.KeepOffWater(road, fix, RoadCourses.Reach(4, 1, 0), rules.OffSpacing, rules.OffShift, Stream, (_, _) => 100, out int count);
    Check(count > 0 && WetUnder(moved) == 0 && WetUnder(road) > 100, "A road along a weaving stream moves off it (" + WetUnder(road) + " wet columns under it before, " + WetUnder(moved) + " after)");
    Check(moved.Zip(moved.Skip(1)).All(t => Math.Abs(t.Second.Z - t.First.Z) <= 0.5 * (t.Second.X - t.First.X) + 0.01),
        "It bends round the water no more sharply than a block sideways in 2 along (" + string.Join(" ", moved.Select(p => p.X.ToString("0") + "," + p.Z.ToString("0.#"))) + ")");
    // a river crossing it square: nothing to gain sideways, the road stays
    bool Across(int x, int z) => x >= 98 && x <= 102;
    var square = RoadCourses.KeepOffWater(road, fix, RoadCourses.Reach(4, 1, 0), rules.OffSpacing, rules.OffShift, Across, (_, _) => 100, out int none);
    Check(none == 0 && square.All(p => p.Z == 0.5), "A river crossing the road square leaves it where it is");
    var steep = RoadCourses.KeepOffWater(road, fix, RoadCourses.Reach(4, 1, 0), rules.OffSpacing, rules.OffShift, Stream, (_, z) => 100 + 4 * Math.Abs(z), out int climbs);
    Check(climbs == 0, "Not up a valley side more than 3 blocks above the course");
}

// ---------------------------------------------------------------- knots and switchbacks (RoadCourses.Straighten)
// The author, 24 November 2026, on a Roman road's Z near Aosta: "we should just make straight these kind of places".
{
    List<int> S(IReadOnlyList<(double X, double Z)> p, Func<int, int, bool> ok = null)
    {
        var fix = p.Select((_, i) => i == 0 || i == p.Count - 1).ToArray();
        return RoadCourses.Straighten(p, fix, rules.MaxChord, rules.MinRatio, rules.SharpTurn, rules.ShortLeg, ok ?? ((_, _) => true));
    }
    // the Aosta knot (Itiner-e's Augusta Praetoria-Bourg Saint Pierre, vertices 1-16 of bake 13 at 1:10)
    var aosta = new (double X, double Z)[] { (3.1, 13.5), (2.2, 7.0), (3.1, 3.3), (5.0, 0.6), (6.8, -1.3), (7.7, -3.1), (6.8, -4.1), (4.1, -5.0), (-1.5, -5.0),
        (-3.3, -5.9), (-4.2, -7.7), (-1.5, -11.4), (4.1, -17.0), (8.7, -21.6), (13.3, -25.2), (19.7, -29.9) };
    var ka = S(aosta);
    Check(ka.Count == 2, "The Aosta knot becomes one straight line (" + string.Join(",", ka) + ")");
    Check(S(aosta, (_, _) => false).Count == aosta.Length, "Where the straight line may not go (water, a bridge, too steep), the course stays");
    // a hairpin pair 30 blocks across, and a gentle 90° bend of radius 40
    var hairpin = new List<(double X, double Z)>();
    for (int i = 0; i <= 10; i++) hairpin.Add((i * 3, 0));
    for (int i = 1; i <= 10; i++) hairpin.Add((30 - i * 3, 6));
    for (int i = 1; i <= 10; i++) hairpin.Add((i * 3, 12));
    Check(S(hairpin).Count == 2, "A switchback's legs become one line");
    var bend = Enumerable.Range(0, 21).Select(i => (40 * Math.Cos(i * Math.PI / 40), 40 * Math.Sin(i * Math.PI / 40))).ToArray();
    Check(S(bend).Count == bend.Length, "A bend of 90° stays a bend");
    var fixedMid = hairpin.Select((_, i) => i == 0 || i == 15 || i == hairpin.Count - 1).ToArray();
    var kf = RoadCourses.Straighten(hairpin, fixedMid, rules.MaxChord, rules.MinRatio, rules.SharpTurn, rules.ShortLeg, (_, _) => true);
    Check(kf.Contains(15), "A fixed vertex (a river crossing, by a bridge) is never cut out");
}

// ---------------------------------------------------------------- the courses with the terrain (RoadCourses with columns)
{
    // a world of rolling ground (a block up and down every 6 columns along x): every road column of the Alps chunks gets a
    // height, the same across the road where it runs along a row, and never more than a block from its neighbour on the road
    RoadBridges.ColumnAt rolling = (x, z) => (100 + ((x / 6) & 1), -1);
    var shaped = new RoadCourses(data, rules, geo, rolling);
    int laid = 0, withHeight = 0, steep = 0;
    var cells = new RoadCourses.Cell[34 * 34];
    for (int t = 0; t < data.Cols * data.Rows && laid < 200000; t++)
        foreach (var p in data.Tile(t))
        {
            if (rules.For(data.Roads[p.Road]).Surface == RoadRules.None) continue;
            geo.FromGeo(p.Lat[p.Lat.Length / 2], p.Lon[p.Lon.Length / 2], out double mx, out double mz);
            int x0 = ((int)Math.Floor(mx) & ~31) - 1, z0 = ((int)Math.Floor(mz) & ~31) - 1;
            shaped.Lay(x0, z0, 34, cells);
            for (int lz = 1; lz < 33; lz++)
                for (int lx = 1; lx < 33; lx++)
                {
                    var c = cells[lz * 34 + lx];
                    if (c.Surface == RoadRules.None) continue;
                    laid++;
                    if (c.Height >= 0) withHeight++;
                    foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
                    {
                        var n = cells[(lz + dz) * 34 + lx + dx];
                        if (n.Surface != RoadRules.None && n.Height >= 0 && c.Height >= 0 && Math.Abs(n.Height - c.Height) > 1) steep++;
                    }
                }
        }
    Check(laid > 10000 && withHeight == laid, "Every road column has a height from its course (" + withHeight + " of " + laid + ")");
    Check(steep == 0, "On ground that rolls a block every 6 columns the road is level (rolls flattened) and no neighbours differ by 2 (" + steep + ")");
    Check(shaped.Loaded().Straightened > 0, "Knots straightened on the Alps courses (" + shaped.Loaded().Straightened + " vertices cut out)");
    // what keeps off a road (EA-0218): ponds within 16 blocks of its edge, structures within 2
    Check(rules.PondsOff == 16 && rules.StructuresOff == 2 && rules.CaveFill == 16 && rules.FordRun == 2 && rules.FordMaxDrop == 6 && rules.OffSpacing == 4 && rules.OffShift == 6,
        "Ponds 16 and structures 2 blocks off a road; caves under it filled from 16 down; fords a block in 2, banks up to 6; off water by up to 6");
    var any = data.Tile(data.TileAt(7, 45)).First(p => rules.For(data.Roads[p.Road]).Surface != RoadRules.None);
    geo.FromGeo(any.Lat[any.Lat.Length / 2], any.Lon[any.Lon.Length / 2], out double vx, out double vz);
    Check(shaped.Within(vx, vz, 0) && shaped.Touches(vx - 3, vz - 3, vx + 3, vz + 3, 0), "A road's own course lies within it; a box round it touches it");
    Check(!shaped.Touches(vx + 400, vz + 400, vx + 401, vz + 401, 0) || shaped.Within(vx + 400.5, vz + 400.5, 2), "A box far off touches no road unless one runs there");
    // a world at 1:25 (level 7) lays fewer road columns than one with every road, and one at 1:200 (level 13) fewer still
    int Columns(int level)
    {
        var lc = new RoadCourses(data, rules, geo, null, null, level);
        int n = 0;
        var s = new byte[1024];
        for (int t = 0; t < data.Cols * data.Rows; t++)
            foreach (var p in data.Tile(t).Take(6))
            {
                geo.FromGeo(p.Lat[p.Lat.Length / 2], p.Lon[p.Lon.Length / 2], out double mx, out double mz);
                n += lc.Lay(((int)Math.Floor(mx) & ~31), ((int)Math.Floor(mz) & ~31), s);
            }
        return n;
    }
    int all = Columns(-1), at25 = Columns(7), at200 = Columns(13);
    Check(at25 < all && at200 < at25, "Fewer road columns at a coarser level (" + all + " every road, " + at25 + " at level 7, " + at200 + " at level 13)");
}

// ---------------------------------------------------------------- stone bridges (RoadBridges)
// The author, 23 November 2026: "a stone bridge only where one really stood"; 24 November 2026: "Bridge should not use stone
// paths. My mind only aged block variants of local rock. Also should have at least 3 block clearance from water [...] have
// raised road on approach (at certain distance idk - maybe up to 4 bridge lengths). Also if possible make arching visible
// (don`t use chiseled blocks) but stair block if needed".
Check(rules.Bridges(0) && !rules.Bridges(4) && !rules.Bridges(RoadData.CrossingUnknown) && rules.BridgeMaxSpan == 160, "Stone bridges only where a bridge is recorded (the author), spans up to 160");
Check(rules.BridgeBlock == "game:agedstonebricks-{rock}" && rules.BridgeStairs == "game:cobblestonestairs-{rock}-down-{side}-free" && rules.BridgeSlab == "game:cobblestoneslab-{rock}-{half}-free"
    && !new[] { rules.BridgeBlock, rules.BridgeStairs, rules.BridgeSlab }.Any(c => c.Contains("stonepath") || c.Contains("chisel") || c.Contains("micro")),
    "Bridges of the local rock's aged bricks, with cobblestone stairs and slabs: no stone path, no chiselled blocks");
Check(rules.BridgeMinWidth == 2, "No bridge deck narrower than 2 blocks (the author, after roads.13: \"lets not make bridges less than 2 block wide path\")");
Check(rules.BridgeMaxArch == 12 && rules.BridgeArchRise == 1.5, "Arches up to 12 blocks (the author, 25 November 2026: \"Maybe 10-12 span could be made and still look ok\"), rising at most 1.5 blocks (\"we can make arch spans longer without raising height\")");
Check(rules.BridgeClearance == 4 && rules.ApproachRun == 4 && rules.SteepestRun == 2 && rules.ApproachLengths == 4 && rules.MaxApproach == 96,
    "4 blocks clear over the water (the author: \"for boats to pass\", \"maybe bit higher clearance\"), approaches a block in 4 (up to 4 bridge lengths, else down to a block in 2), at most 96");
{
    // vanilla 1.22.7 makes aged stone bricks, cobblestone stairs and cobblestone slabs together only for the rocks of its
    // worldproperties block/rock (agedstonebricks loads them; the cobblestone ones load block/rockwithdeposit and skip
    // obsidian, halite, scoria, tuff, travertine): every rock Earth's geology rules lay has them or a substitute that has
    // them, and so does the fallback
    var common = new[] { "andesite", "chalk", "chert", "conglomerate", "limestone", "claystone", "granite", "sandstone", "shale", "basalt", "peridotite", "phyllite", "slate", "bauxite" };
    string vanilla = new[] { Environment.GetEnvironmentVariable("VINTAGE_STORY"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory") }
        .FirstOrDefault(d => !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "assets", "survival", "worldproperties", "block", "rock.json")));
    if (vanilla != null)
    {
        var codes = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(vanilla, "assets", "survival", "worldproperties", "block", "rock.json")), "\"Code\"\\s*:\\s*\"([a-z]+)\"")
            .Select(m => m.Groups[1].Value).OrderBy(x => x).ToArray();
        Check(codes.SequenceEqual(common.OrderBy(x => x)), "Vanilla's block/rock rocks are the 14 the bridge blocks exist for (" + string.Join(" ", codes) + ")");
    }
    else Skip(1, "bridge block comparison needs installed Vintage Story assets (VINTAGE_STORY or AppData/Vintagestory/assets/survival/worldproperties/block/rock.json)");
    var laid = Directory.GetFiles(Path.Combine(root, "assets", "earth", "config"), "geology-rules-v*.json")
        .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "game:rock-([a-z]+)").Select(m => m.Groups[1].Value)).Distinct().OrderBy(x => x).ToArray();
    var without = laid.Where(r => !common.Contains(r) && !(rules.RockSubstitutes.TryGetValue(r, out var s) && common.Contains(s))).ToArray();
    Check(laid.Length >= 20 && without.Length == 0 && common.Contains(rules.FallbackRock),
        "Every rock Earth's geology lays (" + laid.Length + ") has the bridge blocks or a substitute that has them; the fallback " + rules.FallbackRock + " too" + (without.Length > 0 ? " (missing: " + string.Join(", ", without) + ")" : ""));
}

// the arches: as few as keep each within 5, symmetric, the wider in the middle
Check(RoadBridges.PlanArches(21, 5).SequenceEqual(new[] { 4, 5, 5, 4 }) && RoadBridges.PlanArches(16, 5).SequenceEqual(new[] { 5, 4, 5 })
    && RoadBridges.PlanArches(12, 5).SequenceEqual(new[] { 3, 4, 3 }) && RoadBridges.PlanArches(7, 5).SequenceEqual(new[] { 3, 3 })
    && RoadBridges.PlanArches(5, 5).SequenceEqual(new[] { 5 }) && RoadBridges.PlanArches(2, 5).SequenceEqual(new[] { 2 }),
    "Arches: 21 stations 4+5+5+4, 16 5+4+5, 12 3+4+3, 7 3+3, 5 one arch, 2 one arch");
{
    bool ok = true;
    for (int river = 1; river <= 160; river++)
    {
        var g = RoadBridges.PlanArches(river, 5);
        int n = g.Length;
        ok &= g.Sum() + n - 1 == river && g.All(x => x >= 1 && x <= 5) && n == (river + 6) / 6
            && Enumerable.Range(0, n).All(i => Math.Abs(g[i] - g[n - 1 - i]) <= (n % 2 == 0 && (river - n + 1) % n % 2 == 1 ? 1 : 0));
    }
    Check(ok, "Every river of 1 to 160 stations: arches and piers fill it, none wider than 5, as few as can, symmetric (a station off only for an even count and an odd rest)");
}
{
    // the arches: half circles up to 5, flatter segments beyond, rising 1.5 blocks; stairs at the curve, a top slab or full
    // blocks at the crown, the same mirrored; heights from each arch's lowest block
    int[] h = new int[9];
    var s = new RoadBridges.Soffit[9];
    const RoadBridges.Soffit B = RoadBridges.Soffit.StairBack, F = RoadBridges.Soffit.StairFore, T = RoadBridges.Soffit.SlabTop, U = RoadBridges.Soffit.Full;
    bool Is(int gap, int[] hh, RoadBridges.Soffit[] ss)
    {
        Array.Clear(h); Array.Clear(s);
        RoadBridges.ArchSoffit(gap, rules.BridgeArchRise, h, s, 0);
        return h.Take(gap).SequenceEqual(hh) && s.Take(gap).SequenceEqual(ss);
    }
    Check(Is(5, new[] { 0, 1, 1, 1, 0 }, new[] { B, B, T, F, F }) && Is(4, new[] { 0, 1, 1, 0 }, new[] { B, U, U, F }) && Is(3, new[] { 0, 0, 0 }, new[] { B, T, F })
        && Is(2, new[] { 0, 0 }, new[] { B, F }) && Is(1, new[] { 0 }, new[] { T }),
        "Arches up to 5 as half circles: 5 stairs-stairs-slab-stairs-stairs rising 1.5 blocks, 4 stair-full-full-stair, 3 stair-slab-stair, 2 two stairs, 1 a top slab");
    Check(Is(7, new[] { 0, 1, 1, 1, 1, 1, 0 }, new[] { B, B, T, T, T, F, F }) && Is(9, new[] { 0, 1, 1, 1, 1, 1, 1, 1, 0 }, new[] { B, U, T, T, T, T, T, U, F }),
        "Wider arches as flatter segments: 7 stairs-stairs-slabs, 9 stair-block-slabs, rising 1.5 blocks like the 5");
    bool mirrored = true, low = true;
    for (int gap = 1; gap <= 13; gap++)
    {
        var hh = new int[gap]; var ss = new RoadBridges.Soffit[gap];
        RoadBridges.ArchSoffit(gap, rules.BridgeArchRise, hh, ss, 0);
        var built = new List<int>();
        for (int c = 0; c < gap; c++)
        {
            var m = ss[gap - 1 - c];
            mirrored &= hh[c] == hh[gap - 1 - c] && ss[c] == (m == B ? F : m == F ? B : m);
            if (c < gap / 2) mirrored &= hh[c] <= hh[c + 1];
            int o = 2 * hh[c];
            built.AddRange(ss[c] switch { T => new[] { o + 1, o + 1 }, B => new[] { o, o + 1 }, F => new[] { o + 1, o }, _ => new[] { o, o } });
        }
        if (gap >= 2) mirrored &= ss[0] == B;
        // no higher than a half circle of 5 (the deck a block over the highest block stays where it was), no step in the curve
        low &= hh.Min() == 0 && hh.Max() <= 1 && built.Max() - built.Min() <= 3 && built.Zip(built.Skip(1)).All(q => Math.Abs(q.First - q.Second) <= 1);
    }
    Check(low, "Every arch up to 13 rises at most 1.5 blocks without a step in its curve, its blocks a block apart at most, so the deck stands where it did");
    // no higher than the half circles of up to 5 a river had before: a river 7 wide stood on 3+3 (half a block), 13 on 4+3+4
    // (a block), 23 on 5+5+5+5 (a block and a half)
    Check(RoadBridges.ArchRise(7, rules.BridgeMaxArch, rules.BridgeArchRise) == 1 && RoadBridges.ArchRise(13, rules.BridgeMaxArch, rules.BridgeArchRise) == 2
        && RoadBridges.ArchRise(23, rules.BridgeMaxArch, rules.BridgeArchRise) == 3 && RoadBridges.ArchRise(2, rules.BridgeMaxArch, rules.BridgeArchRise) == 1,
        "Longer arches rise no higher than the river's half circles of up to 5 did (7: half a block, 13: a block, 23: a block and a half)");
    Check(mirrored, "Every arch up to 13 is symmetric, rises to its middle and starts on a stair at the springing");
}

// synthetic crossings: a straight road along a row (x) at 46°N, the crossing in its middle; a river across it
const double CrossLat = 46.0, CrossLon = 7.025;
RoadData.Piece Road(params (double Lat, double Lon)[] pts) => new RoadData.Piece
{
    Road = 0, StartNode = 0, EndNode = 0, Lat = pts.Select(p => p.Lat).ToArray(), Lon = pts.Select(p => p.Lon).ToArray(),
    Crossings = new[] { new RoadData.Crossing(Array.FindIndex(pts, p => p.Lat == CrossLat && p.Lon == CrossLon), 0, 100) },
};
var straight = Road((CrossLat, 7.0), (CrossLat, 7.02), (CrossLat, CrossLon), (CrossLat, 7.03), (CrossLat, 7.05));
geo.FromGeo(CrossLat, CrossLon, out double cxw, out double czw);
int xc = (int)Math.Floor(cxw);
RoadBridges.ColumnAt Valley(int half, int bed, int level, int bank, Func<int, int> beyond = null) => (x, z) =>
    Math.Abs(x - xc) <= half ? (bed, level) : (beyond?.Invoke(Math.Abs(x - xc) - half) ?? bank, -1);
RoadBridges.Bridge Make(RoadBridges.ColumnAt col, RoadData.Piece p = null) => new RoadBridges(data, rules, geo, col).Shape(p ?? straight, 2, 4);
// nothing but the piers (and abutments on the river's edge) below 4 blocks of air over the water, on the chunk's ground as the model has it
bool Clear(RoadBridges.Bridge b) => Enumerable.Range(b.Lo, b.Hi - b.Lo + 1).All(k =>
{
    var plan = RoadBridges.Plan(b, k, false, b.Ground[k], b.Water[k]);
    return !b.Water[k] || b.Parts[k] is RoadBridges.Part.Pier or RoadBridges.Part.Abutment || plan.TopY < 0 || (plan.SoffitY >= 0 ? plan.SoffitY : plan.FillFrom) >= b.Level + 1 + rules.BridgeClearance;
});
{
    // a river 4 deep (bed 95, water to 99) 13 stations wide, banks at 100
    var b = Make(Valley(6, 95, 99, 100));
    Check(b != null && b.Hi - b.Lo + 1 == 13 && b.Arches.SequenceEqual(new[] { 6, 6 }) && b.Parts.Count(p => p == RoadBridges.Part.Pier) == 1
        && b.Parts[b.Lo - 1] == RoadBridges.Part.Abutment && b.Parts[b.Hi + 1] == RoadBridges.Part.Abutment,
        "A river 13 wide: arches 6+6 on one pier (up to 5 it took 4+3+4 on two), an abutment on each bank");
    int lowest = Enumerable.Range(b.Lo, b.Hi - b.Lo + 1).Where(k => b.Parts[k] == RoadBridges.Part.Arch).Min(k => b.SoffitY[k]);
    Check(lowest == 99 + 5 && Clear(b), "Every bridge block but the piers stands 4 blocks of air over the water (the lowest arch block at 104)");
    Check(b.Deck == 106 && Enumerable.Range(b.Lo - 1, b.Hi - b.Lo + 3).All(k => b.Surface[k] == RoadBridges.SurfaceOf(106, false) && b.Parapet[k]),
        "The deck a block over the highest arch (block 106), level from abutment to abutment, a parapet on both sides");
    Check(Enumerable.Range(1, b.Span - 1).All(k => Math.Abs(b.Surface[k] - b.Surface[k - 1]) <= 1), "The surface rises and falls at most half a block a station (a slope one walks)");
    // the approaches: from 107 down to the banks' road at 101 (12 half blocks), a half block every 2 stations: 23 stations each
    Check(b.RunBefore == 4 && b.RunAfter == 4 && b.ApproachBefore == 23 && b.ApproachAfter == 23 && b.ApproachBefore <= 4 * b.Length
        && b.Parts.Take(23).All(p => p == RoadBridges.Part.Approach) && b.Surface[0] == RoadBridges.SurfaceOf(101, true) && b.Ground[0] == 100,
        "The road stays up on each bank and comes down a block in 4 (23 stations, within 4 bridge lengths), ending a half step over the road");
    Check(Enumerable.Range(0, b.Span).All(k => b.Parapet[k] == (b.Surface[k] - RoadBridges.SurfaceOf(b.Ground[k], false) >= 4)), "A parapet wherever the deck stands 2 blocks over the ground");
    // the columns: an arch's opening, a pier from the bed, the parapet's block, an approach over a ditch only its deck's support
    int arch0 = b.Lo, pier = Array.IndexOf(b.Parts, RoadBridges.Part.Pier);
    var open = RoadBridges.Plan(b, arch0, false, 95, true);
    var pierCol = RoadBridges.Plan(b, pier, true, 95, true);
    var ditch = RoadBridges.Plan(b, 5, false, 97, true);
    var onBank = RoadBridges.Plan(b, arch0, false, 105, false);
    Check(open.SoffitY == 104 && open.Shape == RoadBridges.Soffit.StairBack && open.FillFrom == 105 && open.FillTo == 105 && open.TopY == 106 && !open.Parapet,
        "An arch's first column: a stair at 104 with its lower part toward the bank, a block over it, the deck at 106");
    Check(pierCol.SoffitY < 0 && pierCol.FillFrom == 96 && pierCol.FillTo == 105 && pierCol.TopY == 106 && pierCol.Parapet && pierCol.Highest == 107,
        "A pier from the bed up to the deck, its parapet's block a block over the deck");
    Check(ditch.FillFrom == ditch.TopY - 1 && ditch.TopY > 98, "An approach over a ditch gets only its deck's support block");
    Check(onBank.SoffitY < 0 && onBank.FillFrom == 106 && onBank.TopY == 106, "Under an arch where the chunk's ground reaches the arch: no opening");
    // the same river with its edges a block deep: an abutment steps onto one, 12 stations stay, one arch and no pier (the
    // author, 25 November 2026: "Moving bank supports bit closer and bit longer span could get rid of middle support")
    var shelving = Make((x, z) => Math.Abs(x - xc) <= 6 ? (Math.Abs(x - xc) == 6 ? 98 : 95, 99) : (100, -1));
    Check(shelving != null && shelving.Hi - shelving.Lo + 1 == 12 && shelving.Arches.SequenceEqual(new[] { 12 })
        && !shelving.Parts.Contains(RoadBridges.Part.Pier) && shelving.Water[shelving.Lo - 1] && shelving.Parts[shelving.Lo - 1] == RoadBridges.Part.Abutment
        && Clear(shelving), "A river 13 wide with shallow edges: an abutment on one edge, one arch of 12, no pier");
    // the same bridge every time (a chunk never changes it)
    var again = Make(Valley(6, 95, 99, 100));
    Check(again.Surface.SequenceEqual(b.Surface) && again.SoffitY.SequenceEqual(b.SoffitY) && again.Parts.SequenceEqual(b.Parts) && again.First == b.First,
        "The same crossing and terrain give the same bridge");
    // the columns: the deck takes the road's width, the parapet a block outside it, beyond the ends nothing
    double reach = RoadCourses.Reach(b.Width, 1, 0);
    Check(RoadBridges.At(b, cxw, czw, out bool o1, out _, out _) == -b.First && !o1
        && RoadBridges.At(b, cxw, czw + reach + 0.5, out bool o2, out _, out _) >= 0 && o2
        && RoadBridges.At(b, cxw, czw + reach + 1.5, out _, out _, out _) < 0
        && RoadBridges.At(b, cxw + b.First - 1.5, czw, out _, out _, out _) < 0 && RoadBridges.At(b, cxw + b.First + b.Span + 0.5, czw, out _, out _, out _) < 0,
        "A column on the crossing is its station; the parapet a block outside the road's width; nothing beyond it or past the ends");
}
{
    // a stream a station wide on a flat plain: 4 bridge lengths (12) are too short for a block in 4, a block in 3 fits
    var b = Make(Valley(0, 98, 99, 100));
    Check(b != null && b.Arches.SequenceEqual(new[] { 1 }) && b.Deck == 105 && b.RunBefore < 4 && b.ApproachBefore <= 4 * b.Length && Clear(b),
        "A stream a station wide: one arch, the deck at 105, approaches steeper than a block in 4 to stay within 4 bridge lengths (a block in " + b?.RunBefore + ")");
    // the ground falling away beyond the banks: no fall within 4 lengths, so a block in 2 for as long as it needs
    var falling = Make(Valley(0, 98, 99, 100, d => d <= 1 ? 100 : 95));
    Check(falling != null && falling.RunBefore == 2 && falling.ApproachBefore > 4 * falling.Length && falling.ApproachBefore <= rules.MaxApproach,
        "Where even a block in 2 needs more than 4 bridge lengths, the approach comes down a block in 2 for as long as it needs");
    // a gorge: banks above where the deck would stand: the deck at the lower bank, the arches on taller piers, no approach
    var gorge = Make(Valley(3, 95, 99, 112));
    Check(gorge != null && gorge.Deck == 112 && gorge.ApproachBefore == 0 && gorge.ApproachAfter == 0 && Clear(gorge),
        "A gorge: the deck level with the banks, no approaches, the arches still clear of the water");
    Check(new RoadBridges(data, rules, geo, (x, z) => (100, -1)).Shape(straight, 2, 4) == null, "No water at the crossing: no bridge");
    Check(Make(Valley(90, 95, 99, 100)) == null, "A river wider than the longest span gets no bridge");
}
{
    // the approach follows the road round a bend: 13 blocks past the crossing the road turns south (+z)
    geo.FromGeo(CrossLat, 7.0262, out double bendX, out double bendZ);
    var bend = Road((CrossLat, 7.0), (CrossLat, 7.02), (CrossLat, CrossLon), (CrossLat, 7.0262), (45.98, 7.0262));
    var b = Make(Valley(3, 95, 99, 100), bend);
    Check(b != null && b.ApproachAfter > 13, "Past a river 7 wide the approach runs on beyond the bend (" + b?.ApproachAfter + " stations)");
    int kBend = RoadBridges.At(b, bendX, bendZ, out _, out _, out _);
    int kSouth = RoadBridges.At(b, bendX, bendZ + 4, out _, out double sdx, out double sdz);
    Check(kBend > b.Hi && kSouth > kBend && b.Parts[kSouth] == RoadBridges.Part.Approach && b.Surface[kSouth] > RoadBridges.SurfaceOf(100, false) && Math.Abs(sdz) > 0.99,
        "The approach turns with the road: 4 blocks south of the bend it is still up on its embankment, running south");
    Check(RoadBridges.At(b, bendX + 6, bendZ, out _, out _, out _) < 0, "Straight on past the bend, where the road doesn't go, there is no approach");
}
{
    // the author, 24 November 2026: "also i think we should always align bridge with coordinate planes in game". A road
    // crossing at 30° (and 60°) to x over a river square to it: the bridge lies along x (z), the road's width in columns,
    // its stairs facing along it, and its approaches rejoin the road's course
    RoadData.Piece Slanted(double degrees)
    {
        double t = Math.Tan(degrees * Math.PI / 180);
        return Road((CrossLat + 0.025 * t, 7.0), (CrossLat + 0.005 * t, 7.02), (CrossLat, CrossLon), (CrossLat - 0.005 * t, 7.03), (CrossLat - 0.025 * t, 7.05));
    }
    RoadBridges.ColumnAt Across(double degrees, double half) => (x, z) =>
        Math.Abs((x + 0.5 - cxw) * Math.Cos(degrees * Math.PI / 180) + (z + 0.5 - czw) * Math.Sin(degrees * Math.PI / 180)) <= half ? (95, 99) : (100, -1);
    bool OnGrid(RoadBridges.Bridge b, int width, bool alongX)
    {
        if (b == null) return false;
        bool ok = (alongX ? b.X0 : b.Z0) % 1 == 0.5 && (alongX ? b.Z0 : b.X0) % 1 == (width % 2 == 1 ? 0.5 : 0);
        for (int k = b.Lo - 1; k <= b.Hi + 1; k++)
        {
            RoadBridges.PointAt(b.LX, b.LZ, b.LA, b.First + k, out double px, out double pz);
            ok &= alongX ? Math.Abs(pz - b.Z0) < 1e-9 : Math.Abs(px - b.X0) < 1e-9;
            // across the station: the road's width in deck columns and a parapet column on each side
            int deckCols = 0, parapetCols = 0;
            for (int d = -width - 2; d <= width + 2; d++)
            {
                double qx = alongX ? Math.Floor(px) + 0.5 : Math.Floor(px) + d + 0.5, qz = alongX ? Math.Floor(pz) + d + 0.5 : Math.Floor(pz) + 0.5;
                if (RoadBridges.At(b, qx, qz, out bool outer, out double dx, out double dz) != k) continue;
                if (outer) parapetCols++; else deckCols++;
                ok &= alongX ? Math.Abs(dx) == 1 && dz == 0 : dx == 0 && Math.Abs(dz) == 1;
            }
            // at an abutment where the approach turns toward a course off the grid, its deck takes a parapet column
            ok &= deckCols == width && (parapetCols == 2 || (k < b.Lo || k > b.Hi) && parapetCols >= 1);
        }
        return ok;
    }
    var slant = Slanted(30);
    var b30 = new RoadBridges(data, rules, geo, Across(30, 4)).Shape(slant, 2, 4);
    Check(OnGrid(b30, 4, true) && b30.Hi - b30.Lo + 1 >= 8,
        "A road at 30° to x: the bridge along x, 4 columns wide from abutment to abutment and a parapet each side over the river, its stairs facing along x");
    var b60 = new RoadBridges(data, rules, geo, Across(60, 4)).Shape(Slanted(60), 2, 4);
    Check(OnGrid(b60, 4, false), "A road at 60° to x: the bridge along z");
    var narrow = new RoadBridges(data, rules, geo, Across(30, 4)).Shape(slant, 2, 1);
    Check(narrow != null && narrow.Width == 2 && OnGrid(narrow, 2, true), "A path a block wide gets a deck 2 wide (rules' minWidth), on a block's edge");
    var three = new RoadBridges(data, rules, geo, Across(30, 4)).Shape(slant, 2, 3);
    Check(OnGrid(three, 3, true), "A road 3 wide: its bridge on a column's centre, 3 columns wide");
    // past the bridge the approach leaves the grid for the road: 6 blocks along the road past the abutment's join it is on the
    // road's own course, still up on its embankment
    double past = b30.First + b30.Hi + 1 + RoadBridges.Join + 6, cos = Math.Cos(Math.PI / 6), sin = Math.Sin(Math.PI / 6);
    int kPast = RoadBridges.At(b30, cxw + past * cos, czw + past * sin, out bool pastOuter, out double pdx, out double pdz);
    Check(kPast > b30.Hi + 1 && !pastOuter && b30.Parts[kPast] == RoadBridges.Part.Approach && b30.Surface[kPast] > RoadBridges.SurfaceOf(100, false)
        && Math.Abs(pdx - cos) < 1e-6 && Math.Abs(pdz - sin) < 1e-6, "The approach rejoins the road's course past the abutment, still raised");
    Check(Clear(b30) && Enumerable.Range(1, b30.Span - 1).All(k => Math.Abs(b30.Surface[k] - b30.Surface[k - 1]) <= 1), "On the grid too: 4 blocks clear, steps of half a block");
    // the author, 25 November 2026, of a bridge in Rome that ran along its river: "Bridges should be straight and in this
    // particular case 90 deg alignment would solve problem". A road crossing at 60° to x over a river running along z (square
    // to x): the bridge lies along x, across the river, not along z with the road's nearer axis
    var square = new RoadBridges(data, rules, geo, Across(0, 4)).Shape(Slanted(60), 2, 4);
    Check(OnGrid(square, 4, true) && square.Hi - square.Lo + 1 <= 10, "A road at 60° to x over a river square to x: the bridge along x, across the river (" + (square == null ? "none" : square.Hi - square.Lo + 1 + " stations") + ")");
}
{
    // skewed crossings (bake 12 on: a bridge stays at the road's crossing on the nearer axis, down to 45° to its river; the
    // author: "Just that it is not almost parallel and make bridge way too long"): every column of the bridge over water, not
    // only its centre line, keeps 3 blocks of air under it (piers and abutments aside)
    int ClearEverywhere(RoadBridges.Bridge b, RoadBridges.ColumnAt col, out int wet)
    {
        int least = int.MaxValue;
        wet = 0;
        for (int x = (int)Math.Floor(b.MinX); x <= (int)Math.Ceiling(b.MaxX); x++)
            for (int z = (int)Math.Floor(b.MinZ); z <= (int)Math.Ceiling(b.MaxZ); z++)
            {
                int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
                if (k < 0 || b.Parts[k] is RoadBridges.Part.Pier or RoadBridges.Part.Abutment) continue;
                var (top, w) = col(x, z);
                if (w <= top) continue;
                var plan = RoadBridges.Plan(b, k, outer, top, true);
                if (plan.TopY < 0) continue;
                wet++;
                least = Math.Min(least, (plan.SoffitY >= 0 ? plan.SoffitY : plan.FillFrom <= plan.FillTo ? plan.FillFrom : plan.TopY) - w - 1);
            }
        return least;
    }
    // a road along x over a river 9 wide running at 45° under it
    RoadBridges.ColumnAt Skewed(double half) => (x, z) =>
        Math.Abs((x + 0.5 - cxw) + (z + 0.5 - czw)) / Math.Sqrt(2) <= half ? (95, 99) : (100, -1);
    var skewed = Make(Skewed(4.5));
    int least = ClearEverywhere(skewed, Skewed(4.5), out int wetCols);
    Check(skewed != null && wetCols > 0 && least >= 4 && skewed.Hi - skewed.Lo + 1 > 13,
        "A river at 45° under the deck: the arches take its water under the outer columns too, 4 blocks clear everywhere (" + least + " over " + wetCols + " columns)");
    // a second channel 6 blocks wide 12 past the far bank, under the approach: the approach stays up over it
    RoadBridges.ColumnAt TwoChannels = (x, z) =>
        Math.Abs(x - xc) <= 3 ? (95, 99) : x - xc >= 16 && x - xc <= 21 ? (97, 99) : (100, -1);
    var two = Make(TwoChannels);
    least = ClearEverywhere(two, TwoChannels, out wetCols);
    var plain = Make(Valley(3, 95, 99, 100));
    Check(two != null && wetCols > 0 && least >= 4 && two.Hi == plain.Hi && two.ApproachAfter > plain.ApproachAfter && two.ApproachBefore == plain.ApproachBefore
        && Enumerable.Range(1, two.Span - 1).All(k => Math.Abs(two.Surface[k] - two.Surface[k - 1]) <= 1)
        && Enumerable.Range(two.Hi + 1, two.Span - two.Hi - 2).All(k => two.Surface[k + 1] <= two.Surface[k]),
        "Water under an approach: it stays up over it, 4 blocks clear (" + least + "), then comes down; it never rises outward");
    // EA-0291: ditches one after another past the far bank, each under the approach only once the one before has raised it:
    // eight passes leave the last ones under the ramp without clearance; rules 3 work it out until it clears them all
    var rules2 = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v2.json")), 2);
    var rules3 = new RoadRules(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "roads-rules-v3.json")), 3);
    var ramps = new List<string>();
    bool unclearBefore = false, clearAfter = true;
    int mended = 0;
    for (int every = 4; every <= 12; every++)
    {
        int gapEvery = every;
        RoadBridges.ColumnAt Ditches = (x, z) =>
            Math.Abs(x - xc) <= 3 ? (95, 99) : x - xc > 3 && (x - xc - 3) % gapEvery == 0 && x - xc - 3 <= 12 * gapEvery ? (97, 99) : (100, -1);
        var r2 = new RoadBridges(data, rules2, geo, Ditches).Shape(straight, 2, 4);
        var r3 = new RoadBridges(data, rules3, geo, Ditches).Shape(straight, 2, 4);
        int w3 = 0, a2 = r2 == null ? int.MaxValue : ClearEverywhere(r2, Ditches, out _), a3 = r3 == null ? int.MaxValue : ClearEverywhere(r3, Ditches, out w3);
        ramps.Add(every + ": " + (r2 == null ? "none" : a2) + "/" + (r3 == null ? "none" : a3));
        unclearBefore |= a2 < 4;
        if (a2 < 4 && r3 != null && w3 > 0 && a3 >= 4) mended++;
        // a ramp that cannot clear them within the longest approach gives no bridge, as one that never meets the ground
        clearAfter &= r3 == null || w3 == 0 || a3 >= 4;
    }
    Console.WriteLine("ramps over ditches (spacing: least clearance rules 2/3): " + string.Join(", ", ramps));
    Check(mended >= 3, "Rules 3 build the bridge and clear the ditches where rules 2 left the ramp low (" + mended + " spacings)");
    Check(unclearBefore && clearAfter, "Ditches every 4 to 12 blocks under an approach: rules 2 leave some under the ramp, rules 3 clear them all (spacing: least clearance rules 2/3, " + string.Join(", ", ramps) + ")");
}
{
    // EA-0211, Olginate on roads.13: the road file's points are a block apart at 1:10, so a course laid along an axis lies up
    // to a block off the bridge's line; where the approach left the line for it, the deck and parapets shifted a column and a
    // parapet block stood out. A road along x whose course past the far bank runs 0.7 of a block off the bridge's line: the
    // approach stays on the line (the same columns, the same parapet row) as long as the course keeps within a block of it
    double offLat = 0.7 / Bpd;
    var offset = Road((CrossLat, 7.0), (CrossLat, 7.02), (CrossLat, CrossLon), (CrossLat - offLat, 7.0262), (CrossLat - offLat, 7.05));
    var held = Make(Valley(3, 95, 99, 100), offset);
    bool same = held != null && held.GridHi == held.Span - 1;
    var rows = new List<string>();
    for (int k = held.Hi + 1; k < held.Span && same; k++)
    {
        RoadBridges.PointAt(held.LX, held.LZ, held.LA, held.First + k, out double px, out double pz);
        var row = new System.Text.StringBuilder();
        for (int d = -4; d <= 4; d++)
        {
            int kk = RoadBridges.At(held, Math.Floor(px) + 0.5, Math.Floor(held.Z0) + d + 0.5, out bool o, out _, out _);
            row.Append(kk != k ? '.' : o ? 'P' : 'D');
        }
        rows.Add(row.ToString());
    }
    Check(same && rows.Distinct().Count() == 1 && rows[0].Count(c => c == 'D') == 4 && rows[0].Count(c => c == 'P') == 2,
        "A course 0.7 of a block off the bridge's line: the approach stays on the line, its deck and parapets in the same columns all along (" + string.Join(" ", rows.Distinct()) + ")");
    // a dip in the ground under an approach: its parapet runs unbroken from the bridge to the last station that needs one
    RoadBridges.ColumnAt Dip = (x, z) => Math.Abs(x - xc) <= 3 ? (95, 99) : x - xc == 16 ? (97, -1) : (100, -1);
    var dipped = Make(Dip);
    int lastParapet = Enumerable.Range(dipped.Hi + 1, dipped.Span - dipped.Hi - 1).Last(k => dipped.Parapet[k]);
    Check(Enumerable.Range(dipped.Hi + 1, lastParapet - dipped.Hi).All(k => dipped.Parapet[k]) && lastParapet >= dipped.Hi + 13,
        "A dip under an approach: the parapet runs unbroken out to it, no lone parapet block");
}
Check(RoadBridges.TopBlock(RoadBridges.SurfaceOf(57, true), out bool sl) == 57 && sl && RoadBridges.TopBlock(RoadBridges.SurfaceOf(57, false), out sl) == 57 && !sl, "Half blocks: a slab or a full block at its y");

// ---------------------------------------------------------------- straight bridges (rules 4, BridgePlans)
StraightBridges.Run(root, data, geo, Check);
RoadJoinChecks.Run(root, data, geo, Check);
{
    // EA-0264: the rock of the chunk made first stays the bridge's, also after a restart
    byte[] world = null;
    int read = 0;
    var before = new BridgeRocks(null, b => world = b);
    bool same = before.Of(-120, 4500, () => { read++; return "limestone"; }) == "limestone" && before.Of(-120, 4500, () => { read++; return "granite"; }) == "limestone"
        && before.Of(7, 8, () => "basalt") == "basalt";
    var after = new BridgeRocks(world, b => world = b);
    Check(same && read == 1 && after.Of(-120, 4500, () => "granite") == "limestone" && after.Of(7, 8, () => "granite") == "basalt" && after.Of(8, 7, () => "chert") == "chert",
        "A bridge keeps the rock its first chunk read, also after a restart (EA-0264)");
}

// ---------------------------------------------------------------- pictures to look at (optional)
if (pngs != null)
{
    Directory.CreateDirectory(pngs);
    // the whole test region, one pixel per 8 x 8 blocks (paved red, trodden brown), and the Martigny - Great St Bernard
    // area block by block
    void Draw(string name, double lonW, double latN, double lonE, double latS, int step)
    {
        geo.FromGeo(latN, lonW, out double x0, out double z0);
        geo.FromGeo(latS, lonE, out double x1, out double z1);
        int w = (int)((x1 - x0) / step), h = (int)((z1 - z0) / step);
        var rgb = new byte[3 * w * h];
        Array.Fill(rgb, (byte)245);
        for (int pz = 0; pz < h; pz++)
            for (int px = 0; px < w; px++)
            {
                byte best = 0;
                for (int sz = 0; sz < step && best != RoadRules.Paved; sz++)
                    for (int sx = 0; sx < step; sx++)
                    {
                        byte s = SurfaceAt(x0 + px * step + sx + .5, z0 + pz * step + sz + .5);
                        if (s != 0 && (best == 0 || s < best)) best = s;
                    }
                if (best == 0) continue;
                int i = 3 * (pz * w + px);
                (rgb[i], rgb[i + 1], rgb[i + 2]) = best == RoadRules.Paved ? ((byte)180, (byte)30, (byte)30) : ((byte)130, (byte)95, (byte)50);
            }
        Png.WriteRgb(Path.Combine(pngs, name), w, h, rgb);
        Console.WriteLine("wrote " + name + " " + w + " x " + h);
    }
    Draw("roads-alps-1-10-step8.png", 6.5, 47.4, 10.0, 45.6, 8);
    Draw("roads-martigny-1-10.png", 7.0, 46.15, 7.25, 45.85, 1);
}

Console.WriteLine("RoadsTests: " + passed + " checks passed");
return skipped > 0 ? 3 : 0;
