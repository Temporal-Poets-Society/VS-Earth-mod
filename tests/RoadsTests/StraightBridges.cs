using EarthMap.Core;

/// <summary>Roads rules 4 (EA-0237): the fixture's own roads over made rivers. The river goes through a recorded crossing at a
/// given angle to the road there; everywhere else the land rises and falls by a few blocks. Checked is what the pass lays: one
/// straight bridge, square enough to the river, and the old road reached from it on foot without a jump.</summary>
static class StraightBridges
{
    const int Bank = 100, Bed = 95, Water = 99, HalfRiver = 5, Window = 190;

    sealed record Case(RoadData.Piece Piece, int Vertex, double X, double Z, double RoadAngle);

    public static void Run(string root, RoadData data, EarthGeometry geo, Action<bool, string> check)
    {
        string Json(int version) => File.ReadAllText(Path.Combine(root, "assets", "earth", "config", $"roads-rules-v{version}.json"));
        RoadRules rules3 = new(Json(3), 3), rules = new(Json(4), 4);
        check(RoadRules.StraightRules == 4 && rules.Describe() == rules3.Describe(), "Roads rules 4 have rules 3's numbers: only where a bridge stands and how roads meet it is new");
        check(new RoadBridges(data, rules3, geo, (x, z) => (Bank, -1)).Plans == null, "Rules 3 plan no straight bridges");

        var cases = Crossings(data, rules, geo);
        check(cases.Count >= 3, cases.Count + " of the fixture's recorded bridges stand alone");
        int built = 0, made = 0, columns = 0, joints = 0;
        double slanted = 0;
        foreach (var c in cases)
            foreach (double off in new[] { -50.0, -30, 0, 30, 50 })
            {
                made++;
                double square = c.RoadAngle + off * Math.PI / 180;
                var ground = River(c, square);
                var bridges = new RoadBridges(data, rules, geo, ground);
                var courses = new RoadCourses(data, rules, geo, ground, null, -1, bridges);
                var plan = bridges.Plans.Near(c.X, c.Z, c.X, c.Z).Single();
                if (plan.Bridges.Count == 0) continue;
                built++;
                var b = plan.Bridges.Values.Single();
                string at = $"the river at {off:0} degrees to the road at {c.Piece.Lat[c.Vertex]:F3} N {c.Piece.Lon[c.Vertex]:F3} E";
                check(b.Straight && (b.UX == 0 || b.UZ == 0), "The bridge lies along a grid axis: " + at);
                double turned = Math.Abs(square * 180 / Math.PI - (b.UX != 0 ? 0 : 90)) % 180;
                slanted = Math.Max(slanted, Math.Min(turned, 180 - turned));
                check(Enumerable.Range(1, b.Span - 1).All(k => Math.Abs(b.Surface[k] - b.Surface[k - 1]) <= 1), "Half a block a column at most on the bridge: " + at);
                check(ClearOfWater(b, rules), "Four blocks of air over the water under every arch: " + at);
                var laid = new Laid(rules, ground, courses, bridges, (int)c.X - Window, (int)c.Z - Window, 2 * Window);
                check(laid.OneBar(b), "The bridge's columns fill one straight bar: " + at);
                columns += laid.Deck.Count;
                foreach (var cut in plan.Cuts)
                    foreach (var j in new[] { cut.Start, cut.End })
                        if (j.Y >= 0) { joints++; check(laid.Reached(j.X, j.Z), $"The old road at {j.X - c.X:F0},{j.Z - c.Z:F0} is reached from the bridge without a jump: " + at); }
                check(plan.Cuts.Any(q => q.Start.Y >= 0) || plan.Cuts.Any(q => q.End.Y >= 0), "Ways lead to the bridge: " + at);
            }
        check(built == made, $"Every one of the {made} made crossings gets its bridge ({built})");
        check(slanted <= BridgePlaces.MostOffSquare + 3, $"No bridge lies more than about 45 degrees off square to its river ({slanted:F0})");
        Console.WriteLine($"straight bridges: {built} on made rivers, {columns} bridge columns, {joints} joints with the old roads, at most {slanted:F0} degrees off square");

        HighBanks(rules, check);
        SameFromAnyChunk(data, rules, geo, cases[0], check);
        LeftAlone(data, rules, geo, cases[0], check);
    }

    // The recorded bridges with no other crossing in reach, so that one made river is all the water there is.
    static List<Case> Crossings(RoadData data, RoadRules rules, EarthGeometry geo)
    {
        const double alone = 2 * Window + 10;
        var all = new List<(Case C, bool Bridge)>();
        for (int t = 0; t < data.Cols * data.Rows; t++)
            foreach (var p in data.Tile(t))
                foreach (var c in p.Crossings)
                {
                    if (c.Vertex == 0 || c.Vertex == p.Lon.Length - 1) continue;
                    geo.FromGeo(p.Lat[c.Vertex], p.Lon[c.Vertex], out double x, out double z);
                    geo.FromGeo(p.Lat[c.Vertex - 1], p.Lon[c.Vertex - 1], out double ax, out double az);
                    geo.FromGeo(p.Lat[c.Vertex + 1], p.Lon[c.Vertex + 1], out double bx, out double bz);
                    all.Add((new(p, c.Vertex, x, z, Math.Atan2(bz - az, bx - ax)), rules.Bridges(c.Kind)));
                }
        return all.Where(a => a.Bridge && !all.Any(o => o != a && o.Bridge && Math.Abs(o.C.X - a.C.X) < alone && Math.Abs(o.C.Z - a.C.Z) < alone)).Select(a => a.C).Take(8).ToList();
    }

    // A straight river whose square direction is at an angle, between banks of rolling land.
    static RoadBridges.ColumnAt River(Case c, double square) => (x, z) =>
    {
        double from = Math.Abs((x + 0.5 - c.X) * Math.Cos(square) + (z + 0.5 - c.Z) * Math.Sin(square)) - HalfRiver;
        if (from <= 0) return (Bed, Water);
        // the first blocks of a bank are level, the land behind them rises and falls by up to 3
        return (Bank + (int)(Math.Min(1, from / 20) * 1.5 * (2 + Math.Sin(x / 19.0) + Math.Sin(z / 23.0)) / 2), -1);
    };

    static bool ClearOfWater(RoadBridges.Bridge b, RoadRules rules)
    {
        for (int k = 0; k < b.Span; k++)
        {
            if (!b.Water[k] || b.Parts[k] is RoadBridges.Part.Pier or RoadBridges.Part.Abutment) continue;
            var plan = RoadBridges.Plan(b, k, false, Bed, true);
            if (plan.TopY >= 0 && (plan.SoffitY >= 0 ? plan.SoffitY : plan.FillFrom) < Water + 1 + rules.BridgeClearance) return false;
        }
        return true;
    }

    /// <summary>A bank over the deck: up to 2 blocks are dug through without a step on the bridge, more gives none.</summary>
    static void HighBanks(RoadRules rules, Action<bool, string> check)
    {
        RoadBridges.Bridge With(int high) => StraightBridge.Build(new PlanWindow((x, z) => x is >= 0 and <= 5 ? (Bed, Water) : (x > 5 ? high : Bank, -1), 0, 0), rules,
            true, 0, 0, 5, 3, rules.ApproachRun, out _);
        int deck = With(Bank).Deck;
        var dug = With(deck + 2);
        check(dug != null && Enumerable.Range(1, dug.Span - 1).All(k => Math.Abs(dug.Surface[k] - dug.Surface[k - 1]) <= 1) && dug.Deck == deck,
            "A bank 2 blocks over the deck is dug through, the bridge without a step");
        check(With(deck + 3) == null, "A bank 3 blocks over the deck: no bridge on this line");
    }

    /// <summary>The same blocks from whichever side a world is made: chunk by chunk forwards, backwards, and on eight threads.</summary>
    static void SameFromAnyChunk(RoadData data, RoadRules rules, EarthGeometry geo, Case c, Action<bool, string> check)
    {
        var ground = River(c, c.RoadAngle + 0.5);
        var chunks = new List<(int X, int Z)>();
        for (int z = ((int)c.Z - Window) & ~31; z < c.Z + Window; z += 32)
            for (int x = ((int)c.X - Window) & ~31; x < c.X + Window; x += 32) chunks.Add((x, z));
        string[] Read(IEnumerable<int> order, int threads)
        {
            var bridges = new RoadBridges(data, rules, geo, ground);
            var courses = new RoadCourses(data, rules, geo, ground, null, -1, bridges);
            var found = new string[chunks.Count];
            Parallel.ForEach(order, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
            {
                var cells = new RoadCourses.Cell[32 * 32];
                courses.Lay(chunks[i].X, chunks[i].Z, 32, cells);
                found[i] = string.Join(" ", cells.Select(q => q.Surface + ":" + q.Height)) + "|"
                    + string.Join(" ", bridges.Near(chunks[i].X, chunks[i].Z).Select(b => $"{b.X0},{b.Z0},{b.UX},{b.First},{b.Span},{b.Deck}"));
            });
            return found;
        }
        var all = Enumerable.Range(0, chunks.Count).ToArray();
        var forwards = Read(all, 1);
        check(forwards.Any(f => !f.EndsWith("|")) && forwards.SequenceEqual(Read(all.Reverse(), 1)) && forwards.SequenceEqual(Read(all, 8)),
            "A bridge and its roads are the same from any chunk first, and on eight threads");
        var again = new RoadBridges(data, rules, geo, ground);
        var courses2 = new RoadCourses(data, rules, geo, ground, null, -1, again);
        var first = courses2.LaidSegments(c.X - Window, c.Z - Window, c.X + Window, c.Z + Window);
        courses2.Forget(c.X, c.Z, c.X + 1, c.Z + 1);
        check(first.Length > 0 && first.SequenceEqual(courses2.LaidSegments(c.X - Window, c.Z - Window, c.X + Window, c.Z + Window)), "Forgotten and worked out again, the roads are the same");
    }

    /// <summary>No water, a pond a road walks round, or a river the road only touches: no bridge, and the road as it was.</summary>
    static void LeftAlone(RoadData data, RoadRules rules, EarthGeometry geo, Case c, Action<bool, string> check)
    {
        RoadBridges.ColumnAt pond = (x, z) => Math.Abs(x + 0.5 - c.X) < 6 && Math.Abs(z + 0.5 - c.Z) < 6 ? (Bed, Water) : (Bank, -1);
        foreach (var (name, ground) in new (string, RoadBridges.ColumnAt)[] { ("dry land", (x, z) => (Bank, -1)), ("a pond", pond) })
        {
            var bridges = new RoadBridges(data, rules, geo, ground);
            var plan = bridges.Plans.Near(c.X, c.Z, c.X, c.Z).Single();
            check(plan.Bridges.Count == 0 && plan.Cuts.Count == 0 && plan.Ways.Count == 0 && plan.Refused.Count == 1, "No bridge and the road left as it is over " + name + " (" + plan.Refused.Values.First() + ")");
        }
    }

    /// <summary>A square of columns as RoadPass lays them, walked from the bridge.</summary>
    sealed class Laid
    {
        readonly int x0, z0, size;
        // half blocks a player stands on, -1 off the road; whether a stair may stand there
        readonly int[] walk;
        readonly bool[] road, reached;
        public readonly HashSet<(int X, int Z)> Deck = new();

        public Laid(RoadRules rules, RoadBridges.ColumnAt ground, RoadCourses courses, RoadBridges bridges, int x0, int z0, int size)
        {
            (this.x0, this.z0, this.size) = (x0, z0, size);
            walk = new int[size * size];
            road = new bool[walk.Length];
            reached = new bool[walk.Length];
            var cells = new RoadCourses.Cell[walk.Length];
            courses.Lay(x0, z0, size, cells);
            var next = new Queue<int>();
            for (int i = 0; i < walk.Length; i++)
            {
                int x = x0 + i % size, z = z0 + i / size;
                var (top, water) = ground(x, z);
                bool wet = water > top;
                walk[i] = -1;
                foreach (var b in bridges.Near(x & ~31, z & ~31))
                {
                    int k = RoadBridges.At(b, x + 0.5, z + 0.5, out bool outer, out _, out _);
                    if (k < 0) continue;
                    var plan = RoadBridges.Plan(b, k, outer, StraightBridge.DugTo(b, k, outer, top, wet), wet);
                    if (plan.TopY < 0) continue;
                    Deck.Add((x, z));
                    if (plan.Parapet) continue;
                    walk[i] = RoadBridges.SurfaceOf(plan.TopY, plan.TopHalf);
                    if (b.Parts[k] != RoadBridges.Part.Approach) { reached[i] = true; next.Enqueue(i); }
                }
                if (Deck.Contains((x, z)) || cells[i].Surface == RoadRules.None || wet) continue;
                walk[i] = RoadBridges.SurfaceOf(cells[i].Height, false);
                road[i] = true;
            }
            while (next.Count > 0)
            {
                int i = next.Dequeue(), x = i % size, z = i / size;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = x + dx, nz = z + dz, j = nz * size + nx;
                    if (nx < 0 || nz < 0 || nx >= size || nz >= size || reached[j] || walk[j] < 0) continue;
                    // a block's step on a road has a stair
                    if (Math.Abs(walk[j] - walk[i]) > (road[i] && road[j] ? 2 : 1)) continue;
                    reached[j] = true;
                    next.Enqueue(j);
                }
            }
        }

        public bool Reached(double x, double z) => reached[((int)Math.Floor(z) - z0) * size + (int)Math.Floor(x) - x0];

        /// <summary>Whether the bridge's columns fill one rectangle but for its parapets' ends and ramps down in the ground.</summary>
        public bool OneBar(RoadBridges.Bridge b)
        {
            int across = b.UX != 0 ? Deck.Max(q => q.Z) - Deck.Min(q => q.Z) + 1 : Deck.Max(q => q.X) - Deck.Min(q => q.X) + 1;
            int along = b.UX != 0 ? Deck.Max(q => q.X) - Deck.Min(q => q.X) + 1 : Deck.Max(q => q.Z) - Deck.Min(q => q.Z) + 1;
            return across == b.Width + 2 && along <= b.Span && Deck.Count >= along * b.Width;
        }
    }
}
