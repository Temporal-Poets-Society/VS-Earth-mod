using System.Collections;
using System.Reflection;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// The roads ruler (SU-0013 step R): level A sees the roads only through the open land's meadows (the recorded courses),
/// and level B lays them in its chunk columns, including a built bridge in the default world (version 14); this measures
/// Earth's road code itself, from the candidate's EarthMap.dll, exactly. For one world (a matrix row): the road file and
/// both road rules (1 and 2) as the game loads them (through the probe's sources, every file read recorded), the terrain
/// model as the one model builder makes it, the courses and bridges as <c>EarthModelBuilder.RoadLayout</c> lays them out
/// (what <c>RoadPass.For</c> builds), World Map's read as <c>RoadPass.For</c> builds it, and every public value of the road
/// code, each value's exact bits hashed in a fixed order on one thread:
/// <list type="bullet">
/// <item>the road file: its header, strings, nodes, roads, density levels, every tile's pieces and each segment's kept
/// levels, <c>LevelFor</c> over a range of units;</item>
/// <item>the rules: every public field of rules 1 and 2, <c>Describe</c>, <c>For</c> over every state, kind and rank,
/// <c>Bridges</c>, <c>BridgeCode</c>;</item>
/// <item>at fixed places (level A's 35, bridges and road points picked evenly from the file): the cells of 3 x 3 chunks
/// (<c>Lay</c>, both forms), the guards' reads (<c>Near</c> at the verge and the ponds' distance, <c>Within</c>,
/// <c>Touches</c>), the bridges reaching each chunk with every field, each column's station, plan and reach on them, World
/// Map's segments at four texel sizes, the recorded and the laid segments; the same places again under rules 1;</item>
/// <item>every bridge of the 1° tiles round the places and of the tiles of the file's bridge crossings, and the shaper on
/// every crossing with the water a block lower and one to three higher (its rarer branches);</item>
/// <item>the static functions over fixed inputs: <c>Reach</c>, <c>Profile</c> (the four-argument form through the seven-argument
/// one with its inputs), <c>Straighten</c>,
/// <c>KeepOffWater</c>, the arch maths, <c>SurfaceOf</c>, <c>TopBlock</c>, <c>PointAt</c>, <c>Kept</c>;</item>
/// <item>the caches: what was loaded, and the first places laid again after <c>Forget</c>.</item>
/// </list>
/// Output: the row's road params, one line per measure ("measure name hash count", ordinal by name), then the input
/// fingerprint. The file's SHA-256 is the row's roads value. <c>RoadPass</c> (internal, game-bound: block writes, the
/// bridge rock, the three handlers) is not reachable from here; level B (version 14) records a column at a built bridge
/// (Magdeburg at 1:100) in its default world, so <c>RoadPass</c>'s bridge code is replayed there.
/// More in tests/Ruler/README.md ("The roads ruler"), with what each version added.
/// </summary>
public static class Roads
{
    /// <summary>2: the candidate's constants read from its DLL (C# copies a const into the ruler), the texels round
    /// LaidUpTo and MinStep, Forget observed, every census bridge's footprint, both rules versions in full, a missed-read
    /// turn of World Map's read, the LevelFor tie fixture, member kinds and types and exception messages hashed, and the
    /// minimum-activity check (Codex's review of 1e02c6da). 3: the activity check per rules version (its second review;
    /// the activity line's keys name the version).
    /// 4: the four-argument <c>Profile</c> and the bridge's <c>Reach</c> measured through what they forwarded to (both removed
    /// in Rr-2), and exact-boundary cases for <c>Within</c> and <c>Near</c>: a point and a cell centre at exactly a segment's
    /// reach, and just inside it; a world with roads needs a decisive one of each per rules version.</summary>
    public const int Version = 4;

    /// <summary>How many bridges and how many road points of the file are measured besides level A's places, picked evenly
    /// over the file's tiles in order.</summary>
    const int BridgePlaces = 24, CoursePlaces = 24;

    /// <summary>How many 1-degree tiles holding a bridge crossing, picked evenly over the file's crossings, have all their
    /// bridges measured (shapes only, no chunk laid): enough bridges that the shaper's rarer branches (islands, long
    /// arches) are met.</summary>
    const int BridgeTiles = 160;

    public static int Run(string mod, string store, EarthParams p, string outFile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var sources = new ProbeSources(mod, store);
        TerrainModel model;
        try { model = sources.Build(p); }
        catch (Exception e) when (sources.Failures.Count > 0) { throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")"); }
        // (the environment pin) a file the world reads that is missing or substituted, a missed GLO-90 read, a reader's
        // ...Error: a failure, never a value (Probe's own check, on the model built here)
        void Healthy()
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            Probe.Live(model, p).Healthy();
        }
        Healthy();
        var activity = new Dictionary<string, long>(StringComparer.Ordinal);
        var lines = Measure(p, model, sources, store, activity);
        Healthy();
        // (minimum activity) a world with roads must have laid road cells, met bridges, read map segments and dropped tiles;
        // a measurement that did none of it is a failure, never a value
        lines.Add("activity " + string.Join(" ", activity.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));
        // (per rules version, Codex's second review: one version's activity cannot stand in for another's)
        if (p.RoadRules >= 1)
            for (int r = 1; r <= (int)Const(typeof(RoadRules), "Version"); r++)
                foreach (string need in new[] { "cells", "bridges", "footprint", "mapsegments", "forgotten", "shapes", "edge.within", "edge.near" })
                    if (!activity.TryGetValue("rules" + r + "." + need, out long got) || got <= 0)
                    {
                        Console.WriteLine("FAIL roads ruler: no activity '" + need + "' under rules " + r + " in a world with roads (a measurement that measured nothing)");
                        return 1;
                    }
        var read = sources.Read;
        string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
        lines.Add("inputs " + read.Count + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    public static List<string> Measure(EarthParams p, TerrainModel model, ProbeSources sources, string store, Dictionary<string, long> activity)
    {
        var m = new RoadMeasures();
        var lines = new List<string> { "roads " + Version };
        string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");
        lines.Add($"params RoadRules {p.RoadRules} RoadFile {p.RoadFile ?? "null"} RoadDensity {D(p.RoadDensity)} RoadMeadows {p.RoadMeadows}");
        var g = model.Geometry;
        lines.Add($"geometry {D(g.RingStart)} {D(g.RingLength)} {g.Wraps} {D(g.Gutter)} {D(g.EquatorZ)} {D(g.BlocksPerDegreeZ)} {D(g.SeamLon0)}");
        Statics(m);
        Constants(m);
        // (the candidate's own numbers: a const is copied into the ruler when it compiles, so each is read from the DLL)
        int rulesVersion = (int)Const(typeof(RoadRules), "Version");
        // both rules versions a world may hold, from the mod's assets; the road file the world's, else the newest
        string file = p.RoadFile ?? RoadData.Newest.Name;
        var rulesOf = new RoadRules[rulesVersion + 1];
        RoadData data = null;
        for (int r = 1; r <= rulesVersion; r++)
        {
            var q = Probe.ReadParams(Probe.WriteParams(p));
            q.RoadRules = r;
            q.RoadFile = file;
            var (json, d) = sources.Roads(q);
            data ??= d;
            rulesOf[r] = new RoadRules(json, r);
            RulesMeasures(m, "rules" + r, rulesOf[r], data);
            // the rules' refusals: the text under another number, an empty object, no JSON (each one's exception and message)
            var refused = m.H("rules" + r + ".refused");
            Put(refused, Call(() => new RoadRules(json, r + 1)));
            Put(refused, Call(() => new RoadRules("{}", r)));
            Put(refused, Call(() => new RoadRules("not json", r)));
        }
        lines.Add($"data {file} units {data.Units} grid {data.West},{data.South} {data.Cols}x{data.Rows} roads {data.Roads.Length} nodes {data.Nodes.Length} levels {data.Levels.Length}");
        DataMeasures(m, data);
        // RoadData.Load as the pass calls it (the store's file, checked against the pinned list), and its refusal of a name it
        // does not pin; the store is the probe's (a run without one measures the refusal only)
        if (store != null)
        {
            var loaded = Call(() => RoadData.Load(store, file));
            var lh = m.H("data.load");
            if (loaded is RoadData ld)
            {
                Put(lh, new object[] { ld.Units, ld.West, ld.South, ld.Cols, ld.Rows, ld.Levels, ld.Strings.Length, ld.Nodes.Length, ld.Roads.Length });
                for (int t = 0; t < ld.Cols * ld.Rows; t += 97) Put(lh, ld.Tile(t).Length);
            }
            else Put(lh, loaded);
        }
        Put(m.H("data.load.unknown"), Call(() => RoadData.Load(store ?? ".", "roads-1318-nowhere-0.bin")));
        {
            // the density level's choice on a fixture: a second reading of the file, its levels set to fixed lists
            var q = Probe.ReadParams(Probe.WriteParams(p));
            q.RoadRules = rulesVersion;
            q.RoadFile = file;
            LevelFixture(m, sources.Roads(q).data);
        }
        if (p.RoadRules >= 1)
        {
            var rules = rulesOf[p.RoadRules];
            var (places, bridgeTiles, crossings) = Places(model, data, rules);
            lines.Add("places " + places.Count + "; bridge crossings in the file " + crossings + ", bridge tiles measured " + bridgeTiles.Count);
            Layout(m, activity, "world", p, model, rules, data, places, bridgeTiles);
            // the other rules version on the same places, in full (rules 1: fords a block deep)
            for (int r = 1; r <= rulesVersion; r++)
                if (r != p.RoadRules) Layout(m, activity, "rules" + r + ".world", p, model, rulesOf[r], data, places, bridgeTiles);
        }
        else lines.Add("places 0 (a world without roads: the file and the rules only)");
        lines.AddRange(m.Lines());
        return lines;
    }

    /// <summary>The places: level A's 35, then bridges and road points of the file picked evenly over its tiles in order
    /// (tile index, piece, vertex), each as block x, z; and the tiles of bridge crossings picked evenly.</summary>
    internal static (List<(string Name, double X, double Z)> Places, List<int> BridgeTiles, int Crossings) Places(TerrainModel model, RoadData data, RoadRules rules)
    {
        var list = new List<(string, double, double)>();
        foreach (var pl in LevelA.Places)
        {
            model.Geometry.FromGeo(pl.Lat, pl.Lon, out double x, out double z);
            list.Add((pl.Name, x, z));
        }
        var bridges = new List<(double Lat, double Lon)>();
        var crossingTiles = new List<int>();
        var points = new List<(double Lat, double Lon)>();
        for (int t = 0; t < data.Cols * data.Rows; t++)
            foreach (var piece in data.Tile(t))
            {
                if (piece.Lon.Length == 0) continue;
                points.Add((piece.Lat[piece.Lon.Length / 2], piece.Lon[piece.Lon.Length / 2]));
                if (piece.Crossings != null)
                    foreach (var c in piece.Crossings)
                        if (rules.Bridges(c.Kind) && c.Vertex >= 0 && c.Vertex < piece.Lon.Length) { bridges.Add((piece.Lat[c.Vertex], piece.Lon[c.Vertex])); crossingTiles.Add(t); }
            }
        void Pick(List<(double Lat, double Lon)> from, int n, string name)
        {
            for (int i = 0; i < n && from.Count > 0; i++)
            {
                var (lat, lon) = from[(int)((long)i * from.Count / n)];
                model.Geometry.FromGeo(lat, lon, out double x, out double z);
                list.Add((name + " " + i, x, z));
            }
        }
        Pick(bridges, BridgePlaces, "bridge");
        Pick(points, CoursePlaces, "road");
        var tiles = new SortedSet<int>();
        for (int i = 0; i < BridgeTiles && crossingTiles.Count > 0; i++) tiles.Add(crossingTiles[(int)((long)i * crossingTiles.Count / BridgeTiles)]);
        return (list, tiles.ToList(), bridges.Count);
    }

    /// <summary>The courses and bridges laid out as the pass's (<c>EarthModelBuilder.RoadLayout</c>), World Map's read as
    /// <c>RoadPass.For</c> builds it, measured at every place.</summary>
    static void Layout(RoadMeasures m, Dictionary<string, long> activity, string prefix, EarthParams p, TerrainModel model, RoadRules rules,
        RoadData data, List<(string Name, double X, double Z)> places, List<int> bridgeTiles)
    {
        // (per rules version: each version's layout must show its own activity)
        void Act(string k, long n) { k = "rules" + rules.Rules + "." + k; activity[k] = (activity.TryGetValue(k, out long v) ? v : 0) + n; }
        double laidUpTo = (double)Const(typeof(RoadMapRead), "LaidUpTo"), minStep = (double)Const(typeof(RoadMapRead), "MinStep");
        // the texels: fixed ones from far below the finest step to far above the laid-up-to limit, invalid ones (the read takes
        // its default), and the candidate's own limits with their neighbouring doubles
        var fixedTexels = new[] { 0.5, 2.0, 16.0, 20.0, 24.0, 64.0 };
        var allTexels = new List<double> { -1, 0, -0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, 1e-9, 0.1, 0.49, 0.5, 0.51,
            1, 2, 4, 8, 12, 15.999, 16, 16.001, 20, 24, 32, 64, 1e9 };
        foreach (double b in new[] { laidUpTo, 2 * minStep, minStep })
        {
            allTexels.Add(Math.BitDecrement(b)); allTexels.Add(b); allTexels.Add(Math.BitIncrement(b));
        }
        var (courses, bridges, level) = EarthModelBuilder.RoadLayout(p, model, rules, data);
        m.Add(prefix + ".level", level);
        var column = EarthModelBuilder.RoadColumn(model);
        var mapBridges = new RoadBridges(data, rules, model.Geometry, column, level);
        var mapRead = new RoadMapRead(new RoadCourses(data, rules, model.Geometry, column, (x, z) => EarthModelBuilder.ByBridge(mapBridges, x, z), level), mapBridges,
            (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop, c.IceBottom <= c.Top); });
        var cells = new RoadCourses.Cell[96 * 96];
        var surface = new byte[1024];
        var near = new bool[1024];
        foreach (var pl in places)
        {
            int cx = (int)Math.Floor(pl.X) & ~31, cz = (int)Math.Floor(pl.Z) & ~31;
            int x0 = cx - 32, z0 = cz - 32;
            var place = new Fnv();
            m.Add(prefix + ".lay.count", Call(() => courses.Lay(x0, z0, 96, cells)));
            foreach (var c in cells) { Put(m.H(prefix + ".lay.cells"), c); place.Add(c.Surface); place.Add((ulong)c.Height); if (c.Surface != 0) Act("cells", 1); }
            m.Add(prefix + ".lay.place", place.H);
            m.Add(prefix + ".lay32.count", Call(() => courses.Lay(cx, cz, surface)));
            Put(m.H(prefix + ".lay32.surface"), surface);
            courses.Near(cx, cz, rules.Verge, near);
            Put(m.H(prefix + ".near.verge"), near);
            courses.Near(cx, cz, rules.PondsOff, near);
            Put(m.H(prefix + ".near.ponds"), near);
            for (int k = 0; k < 16; k++)
            {
                double x = cx + 0.5 + (k % 4) * 9.7, z = cz + 0.5 + (k / 4) * 9.3;
                m.Add(prefix + ".within", courses.Within(x, z, rules.PondsOff) ? 1 : 0);
            }
            Edges(m, prefix, courses, cx, cz, near, Act);
            m.Add(prefix + ".touches", courses.Touches(cx, cz, cx + 32, cz + 32, rules.StructuresOff) ? 1 : 0);
            m.Add(prefix + ".touches", courses.Touches(cx + 8, cz + 3, cx + 14, cz + 29, rules.StructuresOff) ? 1 : 0);
            m.Add(prefix + ".touches", courses.Touches(x0, z0, x0 + 96, z0 + 96, 0) ? 1 : 0);
            // the bridges reaching each of the 3 x 3 chunks, and the columns on them
            for (int j = 0; j < 9; j++)
            {
                int bx0 = x0 + 32 * (j % 3), bz0 = z0 + 32 * (j / 3);
                var found = bridges.Near(bx0, bz0);
                m.Add(prefix + ".bridges.near", found.Count);
                Act("bridges", found.Count);
                foreach (var b in found)
                {
                    Put(m.H(prefix + ".bridges.fields"), b);
                    for (int lz = 0; lz < 32; lz++)
                        for (int lx = 0; lx < 32; lx++)
                        {
                            int x = bx0 + lx, z = bz0 + lz;
                            int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out double dx, out double dz);
                            var h = m.H(prefix + ".bridges.at");
                            h.Add((ulong)(long)k);
                            Put(h, outer); Put(h, dx); Put(h, dz);
                            if (k < 0) continue;
                            Put(m.H(prefix + ".bridges.reach"), RoadCourses.Reach(b.Width, dx, dz));
                            var (top, water) = column(x, z);
                            Put(m.H(prefix + ".bridges.plan"), RoadBridges.Plan(b, k, outer, top, water > top));
                            Put(m.H(prefix + ".bridges.planlow"), RoadBridges.Plan(b, k, outer, top - 3, false));
                        }
                }
            }
            // every place the fixed texels; every fourth place all of them (the boundaries and the invalid ones)
            int pi = places.IndexOf(pl);
            foreach (double texel in pi % 4 == 0 ? allTexels : (IEnumerable<double>)fixedTexels)
            {
                var got = Call(() => mapRead.Segments(pl.X - 1024, pl.Z - 1024, pl.X + 1024, pl.Z + 1024, texel));
                var h = m.H(prefix + ".map.segments." + (pi % 4 == 0 ? "all" : "fixed"));
                Put(h, texel); Put(h, got);
                if (got is double[] seg && seg.Length > 0) Act("mapsegments", seg.Length / 6);
            }
            Put(m.H(prefix + ".map.recorded"), courses.MapSegments(pl.X - 1024, pl.Z - 1024, pl.X + 1024, pl.Z + 1024));
            Put(m.H(prefix + ".map.laid"), courses.LaidSegments(pl.X - 1024, pl.Z - 1024, pl.X + 1024, pl.Z + 1024));
        }
        // every bridge of the 1-degree tiles round the places (Near has shaped most of them already) and of the picked
        // bridge tiles: their every field
        var tileSet = new SortedSet<int>(bridgeTiles);
        foreach (var pl in places)
        {
            var geo = model.Geometry.ToGeo(pl.X, pl.Z);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int t = data.TileAt((int)Math.Floor(geo.Lon) + dx, (int)Math.Floor(geo.Lat) + dy);
                    if (t >= 0) tileSet.Add(t);
                }
        }
        foreach (int t in tileSet)
        {
            var all = bridges.Tile(t);
            m.Add(prefix + ".tilebridges.count", all.Length);
            foreach (var b in all)
            {
                Put(m.H(prefix + ".tilebridges.fields"), b);
                // its whole footprint and a column round it: each column's station, side and direction, its reach and plans
                for (int z = (int)Math.Floor(b.MinZ) - 1; z <= (int)Math.Ceiling(b.MaxZ) + 1; z++)
                    for (int x = (int)Math.Floor(b.MinX) - 1; x <= (int)Math.Ceiling(b.MaxX) + 1; x++)
                    {
                        int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out double dx, out double dz);
                        var h = m.H(prefix + ".footprint.at");
                        h.Add((ulong)(long)k); Put(h, outer); Put(h, dx); Put(h, dz);
                        if (k < 0) continue;
                        Act("footprint", 1);
                        Put(m.H(prefix + ".footprint.reach"), RoadCourses.Reach(b.Width, dx, dz));
                        var (top, water) = column(x, z);
                        Put(m.H(prefix + ".footprint.plan"), Call(() => RoadBridges.Plan(b, k, outer, top, water > top)));
                        Put(m.H(prefix + ".footprint.planlow"), Call(() => RoadBridges.Plan(b, k, outer, top - 3, false)));
                        Put(m.H(prefix + ".footprint.planhigh"), Call(() => RoadBridges.Plan(b, k, outer, top + 40, true)));
                    }
            }
        }
        void Loaded(string when)
        {
            var (tiles, segments, straightened, moved) = courses.Loaded();
            m.Add(prefix + ".loaded." + when + ".courses.tiles", tiles); m.Add(prefix + ".loaded." + when + ".courses.segments", segments);
            m.Add(prefix + ".loaded." + when + ".courses.straightened", straightened); m.Add(prefix + ".loaded." + when + ".courses.moved", moved);
            var (btiles, bcount) = bridges.Loaded();
            m.Add(prefix + ".loaded." + when + ".bridges.tiles", btiles); m.Add(prefix + ".loaded." + when + ".bridges.count", bcount);
        }
        Loaded("census");
        // the shaper on every bridge crossing of the file with the water a few blocks higher or lower than the model's, so
        // its rarer branches (an abutment on the shallow edge, islands, long arches) are met where the real columns do not
        foreach (int shift in new[] { -1, 1, 2, 3 })
        {
            var wet = new RoadBridges(data, rules, model.Geometry, (x, z) => { var (top, water) = column(x, z); return (top, water > top ? Math.Max(top, water + shift) : water); }, level);
            for (int t = 0; t < data.Cols * data.Rows; t++)
                foreach (var piece in data.Tile(t))
                    if (piece.Crossings != null)
                        foreach (var c in piece.Crossings)
                            if (rules.Bridges(c.Kind))
                            {
                                int width = rules.For(data.Roads[piece.Road]).Width;
                                var shaped = Call(() => wet.Shape(piece, c.Vertex, width));
                                Put(m.H(prefix + ".shape.water" + shift), shaped);
                                if (shaped is RoadBridges.Bridge) Act("shapes", 1);
                            }
        }
        // the caches dropped round the first places: what is loaded right after each Forget (a Forget that drops nothing
        // shows here), then the places laid again (the same cells) and what is loaded then
        for (int i = 0; i < Math.Min(4, places.Count); i++)
        {
            var pl = places[i];
            long before = courses.Loaded().Tiles + bridges.Loaded().Tiles;
            courses.Forget(pl.X - 4096, pl.Z - 4096, pl.X + 4096, pl.Z + 4096);
            bridges.Forget(pl.X - 4096, pl.Z - 4096, pl.X + 4096, pl.Z + 4096);
            Loaded("forget" + i);
            Act("forgotten", before - (courses.Loaded().Tiles + bridges.Loaded().Tiles));
            int cx = (int)Math.Floor(pl.X) & ~31, cz = (int)Math.Floor(pl.Z) & ~31;
            m.Add(prefix + ".relay.count", Call(() => courses.Lay(cx - 32, cz - 32, 96, cells)));
            foreach (var c in cells) Put(m.H(prefix + ".relay.cells"), c);
            foreach (var b in bridges.Near(cx, cz)) Put(m.H(prefix + ".relay.bridges"), b);
            Loaded("relay" + i);
        }
        // World Map's read when the thread's missed reads move during a read (it drops the box's tiles): a read of its own
        // with a counter that moves on every look, the segments, and what its courses and bridges hold right after
        {
            int looks = 0;
            var turnBridges = new RoadBridges(data, rules, model.Geometry, column, level);
            var turnCourses = new RoadCourses(data, rules, model.Geometry, column, (x, z) => EarthModelBuilder.ByBridge(turnBridges, x, z), level);
            var turnRead = new RoadMapRead(turnCourses, turnBridges, (x, z) => { var c = model.GetColumn(x, z); return (c.Top, c.WaterTop, c.IceBottom <= c.Top); }, () => looks++);
            for (int i = 0; i < Math.Min(4, places.Count); i++)
            {
                var pl = places[i];
                Put(m.H(prefix + ".missedturn.segments"), Call(() => turnRead.Segments(pl.X - 1024, pl.Z - 1024, pl.X + 1024, pl.Z + 1024, 2)));
                var (ct, cs, cst, cmv) = turnCourses.Loaded();
                var (bt, bc) = turnBridges.Loaded();
                Put(m.H(prefix + ".missedturn.loaded"), new object[] { ct, cs, cst, cmv, bt, bc, looks });
            }
        }
    }

    /// <summary>Up to two exact segment-boundary points and cell centres per place, with a reach just below each distance.</summary>
    static void Edges(RoadMeasures m, string prefix, RoadCourses courses, int cx, int cz, bool[] near, Action<string, long> act)
    {
        var segs = courses.LaidSegments(cx - 32, cz - 32, cx + 64, cz + 64);
        int withinCount = 0;
        var nearCells = new HashSet<int>();
        for (int s = 0; s < segs.Length && (withinCount < 2 || nearCells.Count < 2); s += 6)
        {
            double x0 = segs[s], z0 = segs[s + 1], x1 = segs[s + 2], z1 = segs[s + 3], segmentReach = segs[s + 4];
            double dx = x1 - x0, dz = z1 - z0, len2 = dx * dx + dz * dz;
            if (len2 == 0) continue;
            double len = Math.Sqrt(len2), nx = -dz / len, nz = dx / len;
            if (withinCount < 2)
                for (int k = 0; k < 256; k++)
                {
                    double o = segmentReach + 1 + k / 64.0;
                    double x = x0 + 0.5 * dx + o * nx, z = z0 + 0.5 * dz + o * nz;
                    double t = len2 > 0 ? Math.Clamp(((x - x0) * dx + (z - z0) * dz) / len2, 0, 1) : 0;
                    double ex = x - x0 - t * dx, ez = z - z0 - t * dz, d2 = ex * ex + ez * ez;
                    double r = Math.Sqrt(d2), extra = r - segmentReach;
                    if (!(extra > 0 && segmentReach + extra == r && r * r == d2)) continue;
                    double inside = Math.BitDecrement(extra);
                    while (segmentReach + inside >= r) inside = Math.BitDecrement(inside);
                    bool atEdge = courses.Within(x, z, extra), justInside = courses.Within(x, z, inside);
                    Put(m.H(prefix + ".within.edge"), new object[] { x, z, extra, inside, atEdge ? 1 : 0, justInside ? 1 : 0 });
                    if (atEdge && !justInside) act("edge.within", 1);
                    withinCount++;
                    break;
                }
            if (nearCells.Count < 2)
                for (int k = 0; k < 256; k++)
                {
                    double o = segmentReach + 1 + k / 64.0;
                    double tx = x0 + 0.5 * dx + o * nx, tz = z0 + 0.5 * dz + o * nz;
                    int lx = (int)Math.Floor(tx) - cx, lz = (int)Math.Floor(tz) - cz;
                    if (lx < 0 || lx > 31 || lz < 0 || lz > 31) continue;
                    double ccx = cx + lx + 0.5 - x0, ccz = cz + lz + 0.5 - z0;
                    double t = len2 > 0 ? Math.Clamp((ccx * dx + ccz * dz) / len2, 0, 1) : 0;
                    double ex = ccx - t * dx, ez = ccz - t * dz, d2 = ex * ex + ez * ez;
                    double reach = Math.Sqrt(d2), extra = reach - segmentReach;
                    if (!(extra > 0 && segmentReach + extra == reach && reach * reach == d2) || nearCells.Contains(lz * 32 + lx)) continue;
                    double inside = Math.BitDecrement(extra);
                    while (segmentReach + inside >= reach) inside = Math.BitDecrement(inside);
                    courses.Near(cx, cz, extra, near);
                    bool atEdge = near[lz * 32 + lx];
                    courses.Near(cx, cz, inside, near);
                    bool justInside = near[lz * 32 + lx];
                    Put(m.H(prefix + ".near.edge"), new object[] { lx, lz, extra, inside, atEdge ? 1 : 0, justInside ? 1 : 0 });
                    if (atEdge && !justInside) act("edge.near", 1);
                    nearCells.Add(lz * 32 + lx);
                    break;
                }
        }
    }

    static void RulesMeasures(RoadMeasures m, string prefix, RoadRules r, RoadData data)
    {
        Put(m.H(prefix + ".fields"), r);
        Put(m.H(prefix + ".describe"), r.Describe());
        for (byte state = 0; state < RoadData.States.Length; state++)
            for (byte kind = 0; kind < RoadData.Kinds.Length; kind++)
                for (byte rank = 0; rank < RoadData.Ranks.Length; rank++)
                    Put(m.H(prefix + ".for"), Call(() => r.For(new RoadData.Road { State = state, Kind = kind, Rank = rank })));
        for (int k = 0; k < 256; k++) m.Add(prefix + ".bridges", r.Bridges((byte)k) ? 1 : 0);
        foreach (string rock in new[] { "granite", "andesite", "chalk", "limestone", "sandstone", "basalt", "peridotite", "nope" })
        {
            Put(m.H(prefix + ".bridgecode"), RoadRules.BridgeCode(r.BridgeBlock, rock));
            Put(m.H(prefix + ".bridgecode"), RoadRules.BridgeCode(r.BridgeStairs, rock, "north"));
            Put(m.H(prefix + ".bridgecode"), RoadRules.BridgeCode(r.BridgeSlab, rock, "up"));
        }
        Put(m.H(prefix + ".asset"), RoadRules.Asset(r.Rules));
    }

    static void DataMeasures(RoadMeasures m, RoadData d)
    {
        Put(m.H("data.header"), new object[] { d.Units, d.West, d.South, d.Cols, d.Rows, d.Levels });
        Put(m.H("data.strings"), d.Strings);
        Put(m.H("data.nodes"), d.Nodes);
        Put(m.H("data.roads"), d.Roads);
        for (int t = 0; t < d.Cols * d.Rows; t++)
        {
            var pieces = d.Tile(t);
            if (pieces.Length == 0) continue;
            m.Add("data.tiles", t);
            Put(m.H("data.pieces"), pieces);
            var kept = m.H("data.kept");
            foreach (var pc in pieces)
                for (int s = -1; s <= pc.Lon.Length; s++)
                    for (int level = -1; level <= d.Levels.Length; level++)
                        kept.Add(RoadData.Kept(pc, s, level) ? 1UL : 0UL);
        }
        for (int lon = -181; lon <= 181; lon += 7)
            for (int lat = -91; lat <= 91; lat += 7) m.Add("data.tileat", d.TileAt(lon, lat));
        for (int row = -1; row <= d.Rows; row++)
            for (int col = -1; col <= d.Cols; col++) m.Add("data.hastile", d.HasTile(col, row) ? 1 : 0);
        for (double u = 0.25; u < 20000; u *= 1.13) m.Add("data.levelfor", d.LevelFor(u));
        Put(m.H("data.files"), RoadData.Files);
        Put(m.H("data.tables"), new object[] { RoadData.States, RoadData.Kinds, RoadData.Ranks, RoadData.CrossingKinds, RoadRules.SurfaceNames });
    }

    /// <summary>The static functions over fixed inputs (a seeded System.Random: the same draws on every run).</summary>
    static void Statics(RoadMeasures m)
    {
        var rnd = new Random(1318);
        for (int w = 0; w <= 10; w++)
            for (int a = 0; a < 64; a++)
                Put(m.H("static.reach"), RoadCourses.Reach(w, Math.Cos(a * 0.1), Math.Sin(a * 0.1) * (a % 3)));
        for (int s = 0; s < 120; s++)
        {
            int n = 2 + rnd.Next(80);
            var ground = new int[n]; var water = new int[n]; var known = new bool[n]; var byBridge = new bool[n];
            int y = 100 + rnd.Next(40);
            for (int i = 0; i < n; i++)
            {
                y += rnd.Next(-3, 4) * (rnd.Next(5) == 0 ? 4 : 1);
                ground[i] = y; known[i] = rnd.Next(7) != 0; byBridge[i] = rnd.Next(11) == 0;
                water[i] = rnd.Next(6) == 0 ? y + rnd.Next(0, 4) : -1;
            }
            int smooth = rnd.Next(0, 4), flatten = rnd.Next(0, 20);
            Put(m.H("static.profile4"), Call(() =>
            {
                var w4 = new int[ground.Length]; var b4 = new bool[ground.Length];
                for (int i = 0; i < ground.Length; i++) { w4[i] = known[i] ? -1 : ground[i] + 1; b4[i] = !known[i]; }
                return RoadCourses.Profile(ground, w4, b4, smooth, flatten, 1, 0);
            }));
            Put(m.H("static.profile7"), Call(() => RoadCourses.Profile(ground, water, byBridge, smooth, flatten, 1 + rnd.Next(3), rnd.Next(10))));
            // a course of n points, wandering, with fixed ends and a few fixed points
            var pts = new List<(double X, double Z)>(); var fixedAt = new List<bool>();
            double px = rnd.NextDouble() * 1000, pz = rnd.NextDouble() * 1000, dir = rnd.NextDouble() * 6.28;
            for (int i = 0; i < n; i++)
            {
                dir += (rnd.NextDouble() - 0.5) * (rnd.Next(4) == 0 ? 3 : 0.6);
                double step = 1 + rnd.NextDouble() * 12;
                px += Math.Cos(dir) * step; pz += Math.Sin(dir) * step;
                pts.Add((px, pz)); fixedAt.Add(i == 0 || i == n - 1 || rnd.Next(9) == 0);
            }
            int salt = rnd.Next(7);
            Put(m.H("static.straighten"), Call(() => RoadCourses.Straighten(pts, fixedAt, 64, 1.25, 60, 8, (i, j) => (i * 31 + j * 17 + salt) % 5 != 0)));
            // shorter chords and only the ends fixed, so the search's path cutoff (a multiple of the chord) binds
            var ends = fixedAt.Select((f, i) => i == 0 || i == fixedAt.Count - 1).ToList();
            foreach (double chord in new[] { 6.0, 12.0, 24.0 })
                Put(m.H("static.straighten.short"), Call(() => RoadCourses.Straighten(pts, ends, chord, 1.1, 30, 4, (i, j) => (i + j + salt) % 7 != 0)));
            int movedOut = 0;
            Put(m.H("static.keepoffwater"), Call(() => RoadCourses.KeepOffWater(pts, fixedAt, 1.5 + s % 3, 4, 6,
                (x, z) => ((x * 7 + z * 13 + salt) & 15) < 5 || Math.Abs(x - z) % 23 < 3, (x, z) => 100 + ((x ^ z) & 7), out movedOut)));
            m.Add("static.keepoffwater.moved", movedOut);
        }
        for (int river = 0; river <= 200; river += river < 40 ? 1 : 7)
            for (int maxArch = 1; maxArch <= 16; maxArch += maxArch < 6 ? 1 : 5)
            {
                Put(m.H("static.planarches"), Call(() => RoadBridges.PlanArches(river, maxArch)));
                foreach (double rise in new[] { 0.5, 1.5, 3.0 }) Put(m.H("static.archrise"), Call(() => RoadBridges.ArchRise(river, maxArch, rise)));
            }
        for (int gap = 1; gap <= 24; gap++)
            foreach (double rise in new[] { 0.5, 1.5, 3.0, 12.0 })
            {
                var height = new int[gap + 4]; var shape = new RoadBridges.Soffit[gap + 4];
                Put(m.H("static.archsoffit"), Call(() => RoadBridges.ArchSoffit(gap, rise, height, shape, 2)));
                Put(m.H("static.archsoffit.height"), height); Put(m.H("static.archsoffit.shape"), shape);
            }
        for (int y = -4; y <= 600; y++)
        {
            m.Add("static.surfaceof", RoadBridges.SurfaceOf(y, false)); m.Add("static.surfaceof", RoadBridges.SurfaceOf(y, true));
            m.Add("static.topblock", RoadBridges.TopBlock(y, out bool slab)); m.Add("static.topblock.slab", slab ? 1 : 0);
        }
        var cx = new double[] { 0, 10, 10, 25, 40.5 }; var cz = new double[] { 0, 0, 10, 12, 30 }; var ca = new double[cx.Length];
        for (int i = 1; i < cx.Length; i++) ca[i] = ca[i - 1] + Math.Sqrt((cx[i] - cx[i - 1]) * (cx[i] - cx[i - 1]) + (cz[i] - cz[i - 1]) * (cz[i] - cz[i - 1]));
        for (double along = -10; along <= ca[^1] + 10; along += 0.37)
        {
            RoadBridges.PointAt(cx, cz, ca, along, out double qx, out double qz);
            Put(m.H("static.pointat"), qx); Put(m.H("static.pointat"), qz);
        }
        Put(m.H("static.columnplan.nothing"), new object[] { RoadBridges.ColumnPlan.Nothing, RoadBridges.ColumnPlan.Nothing.Highest });
    }

    /// <summary>A call's value, or what it threw, its type and message (a thrown exception is a value too: the same input must
    /// throw the same).</summary>
    static object Call<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception e) { return "threw " + e.GetType().FullName + ": " + e.Message; }
    }

    /// <summary>A constant of the candidate's DLL, read from its metadata (C# copies a const's value into the code that names
    /// it, so naming it here would measure the ruler's own build).</summary>
    static object Const(Type t, string name) =>
        (t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException(t.FullName, name)).GetRawConstantValue();

    /// <summary>Every constant of the road types and their nested types, the adapter's too, from the candidate's DLL: name,
    /// type and value, in ordinal order of type and name.</summary>
    static void Constants(RoadMeasures m)
    {
        var asm = typeof(RoadData).Assembly;
        var types = new List<Type> { typeof(RoadData), typeof(RoadRules), typeof(RoadCourses), typeof(RoadBridges), typeof(RoadMapRead),
            asm.GetType("EarthMap.RoadPass") ?? throw new TypeLoadException("EarthMap.RoadPass") };
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
        foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .Where(f => f.IsLiteral).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                var h = m.H("constants");
                Put(h, t.FullName); Put(h, f.Name); Put(h, f.FieldType.FullName); Put(h, f.GetRawConstantValue());
            }
    }

    /// <summary>LevelFor on fixed levels (a reading of its own, its private levels set): the tie of [1, 4] at 2 and the
    /// doubles either side, other lists, and units at and beyond the edges (zero, negative, NaN, infinities).</summary>
    static void LevelFixture(RoadMeasures m, RoadData d)
    {
        var prop = typeof(RoadData).GetProperty("Levels", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var units = new[] { 2.0, Math.BitDecrement(2.0), Math.BitIncrement(2.0), 1, 4, 0.5, 8, 16, 0, -0.0, -1, double.NaN, double.PositiveInfinity,
            double.NegativeInfinity, double.Epsilon, double.MaxValue, Math.Sqrt(2), Math.Sqrt(8) };
        foreach (var levels in new[] { new float[] { 1, 4 }, new float[] { 4, 1 }, new float[] { 2, 2 }, new float[] { 1, 4, 16 }, new float[] { 16, 4, 1 },
                     new float[] { 0.5f }, new float[0], new float[] { 1, float.PositiveInfinity }, new float[] { 0, 4 } })
        {
            var h = m.H("data.levelfixture");
            Put(h, levels);
            Put(h, Call(() => { prop.SetValue(d, levels); return levels.Length; }));
            foreach (double u in units) { Put(h, u); Put(h, Call(() => d.LevelFor(u))); }
        }
    }

    /// <summary>A value's exact bits into a hash: numbers by their bits, strings by their characters, collections by count and
    /// items in order (a dictionary by its keys in ordinal order), records by their public fields and properties in ordinal
    /// order of name.</summary>
    static void Put(Fnv h, object v, int depth = 0)
    {
        if (depth > 8) throw new InvalidOperationException("roads ruler: a value nested deeper than 8");
        switch (v)
        {
            case null: h.Add(0x6E756C6C6E756C6CUL); return;
            case double d: h.Add((ulong)BitConverter.DoubleToInt64Bits(d)); return;
            case float f: h.Add((uint)BitConverter.SingleToInt32Bits(f)); return;
            case bool b: h.Add(b ? 1UL : 0UL); return;
            case string s: h.Add((ulong)s.Length); foreach (char c in s) h.Add(c); return;
            case char c1: h.Add(c1); return;
            case Enum e: h.Add((ulong)Convert.ToInt64(e)); return;
            case ulong u: h.Add(u); return;
            case byte or sbyte or short or ushort or int or uint or long: h.Add((ulong)Convert.ToInt64(v)); return;
            case IDictionary dict:
                {
                    var keys = dict.Keys.Cast<object>().Select(k => (Key: k, Text: Convert.ToString(k, System.Globalization.CultureInfo.InvariantCulture))).OrderBy(k => k.Text, StringComparer.Ordinal).ToList();
                    h.Add((ulong)keys.Count);
                    foreach (var k in keys) { Put(h, k.Key, depth + 1); Put(h, dict[k.Key], depth + 1); }
                    return;
                }
            case IEnumerable en:
                {
                    long n = 0;
                    var inner = new Fnv();
                    foreach (var item in en) { Put(inner, item, depth + 1); n++; }
                    h.Add((ulong)n); h.Add(inner.H);
                    return;
                }
        }
        Put(h, RecordName(v.GetType()), depth + 1);
        foreach (var member in Members(v.GetType()))
        {
            Put(h, member.Kind, depth + 1); Put(h, member.Name, depth + 1); Put(h, member.Type, depth + 1);
            Put(h, member.Get(v), depth + 1);
        }
    }

    static readonly Dictionary<Type, (string Kind, string Name, string Type, Func<object, object> Get)[]> members = new();

    /// <summary>A record's public instance fields and argument-less properties, in ordinal order of name: each with its kind
    /// (field or property) and declared type, so a member that changes kind or type shows.</summary>
    static (string Kind, string Name, string Type, Func<object, object> Get)[] Members(Type t)
    {
        if (members.TryGetValue(t, out var known)) return known;
        var list = new List<(string, string, string, Func<object, object>)>();
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) list.Add(("field", f.Name, f.FieldType.FullName, f.GetValue));
        foreach (var pr in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (pr.GetIndexParameters().Length == 0 && pr.GetMethod != null) list.Add(("property", pr.Name, pr.PropertyType.FullName, o => pr.GetValue(o)));
        var a = list.OrderBy(x => x.Item2, StringComparer.Ordinal).ThenBy(x => x.Item1, StringComparer.Ordinal).ToArray();
        members[t] = a;
        return a;
    }

    /// <summary>A record's type as hashed. (SU-0013 B2-Pins) The pinned road files' record moves from EarthDataStore.File to
    /// PinnedFile with the same members, so both are hashed under the old name and the measure compares across the move;
    /// a changed name, size or SHA-256 still changes the hash through the members.</summary>
    static string RecordName(Type t) => t.FullName == "EarthMap.Core.PinnedFile" ? "EarthMap.Core.EarthDataStore+File" : t.FullName;

    sealed class RoadMeasures
    {
        readonly SortedDictionary<string, (Fnv h, long n)> all = new(StringComparer.Ordinal);
        /// <summary>The named measure's hash, counted once more.</summary>
        public Fnv H(string name)
        {
            if (!all.TryGetValue(name, out var e)) e = (new Fnv(), 0);
            all[name] = (e.h, e.n + 1);
            return e.h;
        }
        public void Add(string name, long bits) => H(name).Add((ulong)bits);
        public void Add(string name, ulong bits) => H(name).Add(bits);
        public void Add(string name, object value) => Put(H(name), value);
        public IEnumerable<string> Lines() => all.Select(kv => "measure " + kv.Key + " " + kv.Value.h.H.ToString("X16") + " " + kv.Value.n);
    }
}
