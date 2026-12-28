using EarthMap.Core;

/// <summary>Roads rules 5 (EA-0356): a road that ends on another one's course reaches it. On flat and on rolling land without
/// water, on the fixture's own roads, every such end is a point of the road it ends on, with no step
/// of more than a block within two columns of it.</summary>
static class RoadJoinChecks
{
    public static void Run(string root, RoadData data, EarthGeometry geo, Action<bool, string> check)
    {
        RoadRules Of(int version) => new(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", $"roads-rules-v{version}.json")), version);
        RoadRules rules4 = Of(4), rules = Of(5);
        check(RoadRules.Version == 5 && RoadRules.JoinRules == 5 && rules.Describe() == rules4.Describe(), "Roads rules 5 (the newest) have rules 4's numbers: only where roads end on a road is new");
        Heights(check);
        Order(check);
        var ends = Ends(data, rules, geo);
        check(ends.Count > 0, "The fixture has roads that end in the middle of another road's course");
        foreach (var (name, ground) in new (string, RoadBridges.ColumnAt)[] { ("flat", (x, z) => (100, -1)),
            ("rolling", (x, z) => (100 + (int)Math.Round(3 * Math.Sin(x / 19.0) + 3 * Math.Sin(z / 23.0)), -1)) })
        {
            var (off4, _) = Off(new RoadCourses(data, rules4, geo, ground), ends);
            var (off5, steps) = Off(new RoadCourses(data, rules, geo, ground), ends);
            Console.WriteLine($"road ends on another road, {name} land: of {ends.Count}, off it under rules 4 {off4}, rules 5 {off5}");
            check(off4 > 0, $"Rules 4 leave roads short of the road they end on, on {name} land (saved worlds keep that)");
            check(off5 == 0, $"Every road that ends on another reaches it, on {name} land ({off5} of {ends.Count} do not)");
            check(steps == 0, $"No step of more than a block where roads meet, on {name} land ({steps} have one)");
        }
    }

    // A short road up a steep slope: it is level at the join only as far as it still has room to climb a block a station.
    static void Heights(Action<bool, string> check)
    {
        short[] Up(params int[] ground) => RoadProfile.Of(ground, Enumerable.Repeat(-1, ground.Length).ToArray(), new bool[ground.Length], 2, 12, 2, 6, 100, -1, 4, 1);
        bool Walkable(short[] h) => Enumerable.Range(1, h.Length - 1).All(i => Math.Abs(h[i] - h[i - 1]) <= 1);
        short[] steep = Up(100, 100, 101, 102, 103, 104, 105, 106, 107, 107), gentle = Up(100, 100, 100, 101, 101, 102, 102, 103, 103, 103);
        check(steep[0] == 100 && steep[^1] == 107 && Walkable(steep), "A short steep road starts at the height of the road it joins and has no step of two blocks (" + string.Join(" ", steep) + ")");
        check(gentle.Take(4).All(y => y == 100) && Walkable(gentle), "A road with room is level over its first four blocks (" + string.Join(" ", gentle) + ")");
    }

    // Two roads that end on each other and a third that ends on the second: the third still waits for the second's height.
    static void Order(Action<bool, string> check)
    {
        (double X, double Z) p = (10, 0), q = (0, 10), r = (30, 30);
        RoadJoins.Run Of(params (double X, double Z)[] points) => new(points.ToList(), points.Select(_ => true).ToList(), default, -1, -1);
        var joins = new RoadJoins();
        joins.Add(Of((-5, 0), p, q));
        joins.Add(Of((-5, 10), q, p));
        joins.Add(Of(r, q));
        var laid = new List<(double X, int EndY)>();
        joins.LayAll((run, heights) =>
        {
            laid.Add((run.Points[0].Z, run.EndY));
            for (int i = 1; i + 1 < run.Points.Count; i++) heights[run.Points[i]] = 70 + laid.Count;
        });
        check(laid.SequenceEqual(new[] { (0.0, -1), (10.0, 71), (30.0, 72) }), "Roads that end on each other are laid once each, and a road that ends on one of them waits for it (" + string.Join(" ", laid) + ")");
    }

    // Where one laid road's end is another laid road's point, not its end.
    static List<(double X, double Z)> Ends(RoadData data, RoadRules rules, EarthGeometry geo)
    {
        var found = new HashSet<(double, double)>();
        for (int t = 0; t < data.Cols * data.Rows; t++)
        {
            var laid = data.Tile(t).Where(p => rules.For(data.Roads[p.Road]).Surface != RoadRules.None).ToArray();
            var ends = laid.SelectMany(p => new[] { (p.Lon[0], p.Lat[0]), (p.Lon[^1], p.Lat[^1]) }).ToHashSet();
            foreach (var p in laid)
                for (int k = 1; k + 1 < p.Lon.Length; k++)
                    if (ends.Contains((p.Lon[k], p.Lat[k])))
                    {
                        geo.FromGeo(p.Lat[k], p.Lon[k], out double x, out double z);
                        found.Add((x, z));
                    }
        }
        return found.ToList();
    }

    static (int Off, int Steps) Off(RoadCourses courses, List<(double X, double Z)> ends)
    {
        const int Size = 5;
        int off = 0, steps = 0;
        var cells = new RoadCourses.Cell[Size * Size];
        foreach (var (x, z) in ends)
        {
            // each stretch that starts or ends there: the ending road's one and both of the other road's
            var s = courses.LaidSegments(x - 2, z - 2, x + 2, z + 2);
            int here = 0;
            for (int i = 0; i < s.Length; i += 6) if (s[i] == x && s[i + 1] == z || s[i + 2] == x && s[i + 3] == z) here++;
            if (here < 3) { off++; continue; }
            courses.Lay((int)Math.Floor(x) - Size / 2, (int)Math.Floor(z) - Size / 2, Size, cells);
            bool Step(int a, int b) => cells[a].Surface != RoadRules.None && cells[b].Surface != RoadRules.None && Math.Abs(cells[a].Height - cells[b].Height) > 1;
            if (Enumerable.Range(0, cells.Length).Any(i => i % Size + 1 < Size && Step(i, i + 1) || i + Size < cells.Length && Step(i, i + Size))) steps++;
        }
        return (off, steps);
    }
}
