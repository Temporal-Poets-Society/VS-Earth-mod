using EarthMap.Core;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;

// Rules 9 to 12: how deep, what shape, which way.
static partial class Program
{
    static void HowDeep()
    {
        // one column of rock after another, the right one in bands; asked against the page, depth by depth
        var draw = new Random(9); int outside = 0, notNearest = 0, poor = 0, dry = 0; const int Tried = 20000;
        for (int n = 0; n < Tried; n++)
        {
            int from = draw.Next(1, 20), to = from + draw.Next(0, 70), layers = n % 2 == 0 ? draw.Next(1, 10) : draw.Next(10, 80), band = draw.Next(2, 40), seed = draw.Next(), share = draw.Next(1, 5);
            bool Right(int depth) => StableHash.Unit(seed, (depth + 500) / band, 0, 0, 0) < share / 5.0;
            double drawn = from + draw.NextDouble() * (to - from);
            int top = DepthInRightRock.Choose(new Ground { Right = (_, _, _, d) => Right(d) }, 0, new RealOreKind.Size { Top = new FromTo(from, to) }, 0, 0, drawn, layers);
            if (top < from || top > to) { outside++; continue; }
            int In(int at) => Enumerable.Range(at, layers).Count(Right);
            var all = Enumerable.Range(from, to - from + 1).ToDictionary(t => t, In); int best = all.Values.Max();
            if (best == 0) { dry++; continue; }
            if (all[top] < .8 * best) poor++;                                      // a tall body may take a depth almost as good as the best
            int block = (int)drawn; if (all.Any(t => t.Value == best && Math.Abs(t.Key - block) < Math.Abs(top - block))) notNearest++;
        }
        Check(outside == 0, $"the depth lies within the kind's range ({outside} of {Tried:N0} not)");
        Check(poor == 0, $"and on its right rock wherever there is some ({poor} not; {dry:N0} columns have none)");
        Check(notNearest == 0, $"the nearest such depth to the drawn one ({notNearest} not)");
        var deep = new RealOreKind.Size { Top = new FromTo(4, 45) };
        Check(Enumerable.Range(0, 400).All(i => Math.Abs(DepthInRightRock.Choose(Ground.AllRight, 0, deep, 0, 0, 4 + i * 41 / 400.0, 12) - (4 + i * 41 / 400.0)) < 1), "where all rock is right the drawn depth stays");

        // in the world: coal seams go to their sandstone, layer for layer
        var g = TestWorld.Geometry(TestWorld.At100); var kind = new[] { Files.Kind("bituminous-seams") };
        var beds = new Ground { Right = (_, _, _, depth) => depth % 40 >= 20 };
        var plan = OnePlace(kind, g, 10, 10, 12, 3); var f = TestWorld.AllFields(plan, g, beds).Single(); var bodies = plan.Reaching(TestWorld.ChunkOf(f.X), TestWorld.ChunkOf(f.Z), beds);
        var depths = bodies.SelectMany(b => from d in Enumerable.Range(b.Top, b.Bottom - b.Top + 1) from i in Enumerable.Range(0, 400) where b.At((int)b.X - 60 + i % 20 * 6, (int)b.Z - 60 + i / 20 * 6, d) == RealOreBody.Part.Ore select d).ToArray();
        double right = depths.Average(d => d % 40 >= 20 ? 1.0 : 0);
        Check(right > .75, $"beds of right rock 20 blocks thick, 20 apart: {right:P0} of the coal lies in them, not the half that chance would give");
        Check(bodies.All(b => b.Top >= kind[0].Known.Top.From && b.Top <= kind[0].Known.Top.To), "and stay within their range of depths");
        var tops = Files.Kinds.Where(HasCoalHere).SelectMany(k => Scatter(k, ManySpots(), Ground.AllRight, 40).Bodies.Select(b => (Kind: k, b.Top))).ToArray();
        Check(tops.All(t => t.Top >= Math.Floor(t.Kind.Scattered.Top.From) && t.Top <= t.Kind.Scattered.Top.To), $"so do {tops.Length:N0} scattered bodies of all kinds");
        var many = Plain(new[] { Files.Kind("tin-veins") }, ManySpots(("chances.ground.likely", 5)));
        var veins = Enumerable.Range(0, 80 * 80).AsParallel().SelectMany(i => many.Reaching(5000 + i % 80, 5000 + i / 80, Ground.AllRight)).Distinct().Select(b => (double)b.Top).ToArray();
        Check(Math.Abs(veins.Average() - 24.5) < 1.2, $"where all rock is right, chance spreads them evenly over it (tin from 4 to 45: {veins.Average():0.0} on average)");
    }

    static RealOreKind.Size Size(double along, double broad, double tall, double lean = 0, double worn = 0, double filled = 1) => new()
    { Long = new(along, along), Broad = new(broad, broad), Tall = new(tall, tall), Lean = lean, Worn = worn, Filled = filled };
    static RealOreSettings Form(double uneven, double bend, double waves = 3) => RealOreSettings.Read(Files.SettingsWith(("shapes.uneven", uneven), ("shapes.bend", bend), ("shapes.waves", waves)));
    static BodyShape Body(RealOreKind.Size size, RealOreSettings form, int n, int side = 1) => new(size, form, 1, side, new Draws(77, n, 5, n * 3));

    /// <summary>The blocks of a body in its own directions, with a wide margin round it.</summary>
    static List<(int A, int B, int C)> Blocks(BodyShape body, int along, int across, int step = 1)
    {
        var all = new List<(int, int, int)>();
        for (int c = 0; c < body.Layers; c++) for (int a = -along; a <= along; a += step) for (int b = -across; b <= across; b += step) if (body.Holds(a, b, c)) all.Add((a, b, c));
        return all;
    }

    static void Shape()
    {
        // uneven 0 and bend 0: a true oval
        int differ = 0, asked = 0;
        foreach (var (l, b, t, lean) in new[] { (40, 20, 10, 0.0), (30, 8, 22, 0), (100, 3, 60, .2), (60, 50, 1, 0), (17, 17, 90, 0), (40, 12, 30, .5), (25, 25, 25, 0) })
        {
            var body = Body(Size(l, b, t, lean), Form(0, 0), 1);
            for (int c = 0; c < body.Layers; c++) for (int a = -l; a <= l; a++) for (int x = -b - t; x <= b + t; x++)
            {
                double down = c - (body.Layers - 1) / 2.0, across = x - lean * down, oval = 4.0 * a * a / (l * l) + 4.0 * across * across / (b * b) + 4 * down * down / (t * t);
                double[] sides = { 4.0 * a * a / (l * l), 4.0 * across * across / (b * b), 4 * down * down / (t * t) }; int thin = t <= l && t <= b ? 2 : b <= l ? 1 : 0;
                // at least one block thick to its thin side
                if (Math.Abs(thin == 2 ? down : thin == 1 ? across : a) <= .5) oval -= sides[thin];
                asked++; if (Math.Abs(oval - 1) > 1e-9 && body.Holds(a, x, c) != oval <= 1) differ++;
            }
            if (body.Layers is var layers && (layers > t / 2 * 2 + 1 || layers < t / 2 * 2 - 1)) differ++;        // the single blocks at its very top and foot may be left out
        }
        Check(differ == 0, $"uneven 0 and bend 0 give a true oval, straight or leaning ({differ} of {asked:N0} blocks differ)");

        // no body leaves its range
        var settings = RealOreSettings.Read(Files.Settings); double uneven = JsonNode.Parse(Files.Settings).Number("shapes", "uneven"), bend = JsonNode.Parse(Files.Settings).Number("shapes", "bend");
        var large = new ConcurrentBag<string>(); var sizes = Files.Kinds.SelectMany(k => new[] { (Name: k.Name, Size: k.Scattered), (Name: k.Name + " known", Size: k.Known) }).ToArray();
        Parallel.ForEach(sizes, s =>
        {
            double l = s.Size.Long.To, b = s.Size.Broad.To, t = s.Size.Tall.To, wave = bend * Math.Max(l, Math.Max(b, t));
            // it waves to its thin side only, up to this part of its length
            bool flat = s.Size.Tall.From <= Math.Min(l, b), narrow = s.Size.Broad.From <= Math.Min(l, t);
            double along = l / 2 * (1 + uneven), down = Math.Max(.5, t / 2 * (1 + uneven)) + (flat ? wave : 0), across = b / 2 * (1 + uneven) + s.Size.Lean * down + (narrow ? wave : 0);
            for (int n = 0; n < 10; n++)
            {
                var body = Body(s.Size, settings, n, n % 2 * 2 - 1); var blocks = Blocks(body, (int)along + 12, (int)across + 12, l > 70 ? 4 : l > 30 ? 2 : 1);
                if (blocks.Count == 0) { large.Add(s.Name + " is empty"); continue; }
                int a = blocks.Max(p => Math.Abs(p.A)), w = blocks.Max(p => Math.Abs(p.B)); double far = blocks.Max(p => Math.Sqrt(p.A * p.A + p.B * p.B));
                if (a > along + 1 || w > across + 1 || body.Layers > 2 * down + 1) large.Add($"{s.Name}: {a} along for {along:0}, {w} across for {across:0}, {body.Layers} layers for {2 * down:0}");
                if (far > body.Reach || body.Reach > BodyShape.MostReach(s.Size, settings)) large.Add($"{s.Name}: reaches {far:0}, says {body.Reach:0}, at most {BodyShape.MostReach(s.Size, settings):0}");
            }
        });
        Check(large.IsEmpty, "no body is larger than its range with uneven and bend, and none reaches farther than it says" + (large.IsEmpty ? "" : $" ({large.Count} not: {string.Join("; ", large.Take(4))})"));

        // uneven goes both ways; bending moves a body but takes nothing from it
        {
            var oval = Blocks(Body(Size(60, 40, 20), Form(0, 0), 4), 60, 50).Count; var rough = Body(Size(60, 40, 20), Form(.4, 0), 4); var r = Blocks(rough, 60, 50);
            double Oval((int A, int B, int C) p, double shift) => p.A * p.A / 900.0 + p.B * p.B / 400.0 + (p.C - shift) * (p.C - shift) / 100;
            double middle = r.Average(p => p.C); int beyond = r.Count(p => Oval(p, middle) > 1.15), kept = r.Count(p => Oval(p, middle) <= 1);
            Check(beyond > .01 * oval && kept < .99 * oval, $"uneven 0.4: the edge goes out ({beyond} blocks beyond the oval of {oval}) and in ({oval - kept} missing)");
        }
        var bent = new List<string>();
        foreach (var s in sizes.Where((_, i) => i % 2 == 1))
        {
            double Count(double by) => Enumerable.Range(0, 6).Sum(n => (double)Blocks(Body(s.Size, Form(0, by), n), (int)s.Size.Long.To, (int)(s.Size.Broad.To + s.Size.Tall.To), 2).Count);
            double straight = Count(0), waved = Count(.05); if (waved / straight is < .95 or > 1.15) bent.Add($"{s.Name} {waved / straight:0.00}");
        }
        Check(bent.Count == 0, "a body that bends is cut nowhere: it holds as much as a straight one" + (bent.Count == 0 ? "" : $" ({string.Join("; ", bent)})"));

        // thin beds and veins without gaps, in the directions of the world
        foreach (string name in new[] { "bituminous-seams", "anthracite-seams", "ironstone-beds", "platinum-sheets", "tin-veins", "gold-veins" })
        {
            var file = JsonNode.Parse(Files.KindFiles[name].ToJsonString()); file["scattered"]["filled"] = 1; file["known"]["filled"] = 1; file.AsObject().Remove("rest");
            var kind = RealOreKind.Read(name, file.ToJsonString()); double holes = 0, torn = 0; int bodies = 0;
            var g = TestWorld.Geometry(TestWorld.At100); bool bed = kind.Known.Tall.To < kind.Known.Broad.To;
            for (int n = 0; n < 6; n++)
            {
                var plan = OnePlace(new[] { kind }, g, 5 + n, 10 + n * 7, 12, 1); var f = TestWorld.AllFields(plan, g, Ground.AllRight).Single();
                foreach (var b in plan.Reaching(TestWorld.ChunkOf(f.X), TestWorld.ChunkOf(f.Z), Ground.AllRight).Take(3))
                {
                    var (gaps, loose) = Torn(b, bed); holes = Math.Max(holes, gaps); torn = Math.Max(torn, loose); bodies++;
                }
            }
            // an uneven edge may leave a bay or a crumb at the rim, never a gap
            Check(holes < .015 && torn < .02, $"{name}, wholly filled: no holes in {bodies} bodies (at most {holes:P1} of a body {(bed ? "is a hole" : "is open")}, {torn:P1} lies apart)");
        }

        // the rest: lean, worn, filled
        var top = Blocks(Body(Size(60, 20, 40, .5), Form(0, 0), 1), 60, 60).GroupBy(p => p.C).ToDictionary(p => p.Key, p => p.Average(q => q.B));
        var other = Blocks(Body(Size(60, 20, 40, .5), Form(0, 0), 1, -1), 60, 60).GroupBy(p => p.C).ToDictionary(p => p.Key, p => p.Average(q => q.B));
        Check(Math.Abs((top[35] - top[5]) / 30 - .5) < .03 && Math.Abs((other[35] - other[5]) / 30 + .5) < .03, $"lean 0.5 moves a body {(top[35] - top[5]) / 30:0.00} blocks sideways for each block down, or {(other[35] - other[5]) / 30:0.00}");
        var wide = Enumerable.Range(0, 12).Select(n => (Whole: Body(Size(50, 50, 100), Form(.4, .05), n), Worn: Body(Size(50, 50, 100, 0, .5), Form(.4, .05), n))).ToArray();
        Check(wide.All(w => Math.Abs(w.Worn.Layers - w.Whole.Layers * .5) <= 1), "worn 0.5 takes the upper half of a body away");
        Check(wide.All(w => Blocks(w.Whole, 60, 60, 4).Where(p => p.C >= w.Whole.Layers - w.Worn.Layers).Select(p => (p.A, p.B, p.C - w.Whole.Layers + w.Worn.Layers)).SequenceEqual(Blocks(w.Worn, 60, 60, 4))), "and leaves the lower half as it was");
        var widths = wide.Select(w => Blocks(w.Worn, 60, 60).GroupBy(p => p.C).ToDictionary(p => p.Key, p => p.Count())).ToArray();
        Check(widths.Average(w => w[1]) > 1.3 * widths.Average(w => w[w.Count * 3 / 4]), "so a diamond pipe is widest at the surface");
        All(Files.Kinds, k => k.Name, "filled is the share of a body that is ore", k =>
        {
            var g = TestWorld.Geometry(TestWorld.At100); var plan = OnePlace(new[] { k }, g, 10, 10, 12, 1); var f = TestWorld.AllFields(plan, g, Ground.AllRight).Single(); long ore = 0, body = 0;
            foreach (var b in plan.Reaching(TestWorld.ChunkOf(f.X), TestWorld.ChunkOf(f.Z), Ground.AllRight).Take(3))
                for (int x = (int)b.X - 40; x < b.X + 40; x++) for (int z = (int)b.Z - 40; z < b.Z + 40; z++) for (int d = b.Top; d <= b.Bottom; d++) { var p = b.At(x, z, d); if (p != RealOreBody.Part.Rock) body++; if (p == RealOreBody.Part.Ore) ore++; }
            double share = (double)ore / body; return Math.Abs(share - k.Known.Filled) < .01 + 4 * Math.Sqrt(k.Known.Filled * (1 - k.Known.Filled) / body) ? null : $"{share:0.000} for {k.Known.Filled}";
        });
        // block by block in any order
        {
            var body = Scatter(Files.Kind("pyrite-lenses"), ManySpots(), Ground.AllRight, 60).Bodies.MaxBy(b => b.Reach);
            var blocks = (from x in Enumerable.Range((int)body.X - 20, 40) from z in Enumerable.Range((int)body.Z - 20, 40) from d in Enumerable.Range(body.Top - 1, body.Bottom - body.Top + 3) select (x, z, d)).ToArray();
            var answers = blocks.Select(p => body.At(p.x, p.z, p.d)).ToArray(); var draw = new Random(2); bool same = true;
            Parallel.ForEach(Enumerable.Range(0, blocks.Length).OrderBy(_ => draw.Next()).ToArray(), i => { var p = blocks[i]; if (body.At(p.x, p.z, p.d) != answers[i]) same = false; });
            Check(same && answers.Contains(RealOreBody.Part.Ore) && blocks.Zip(answers).All(p => p.First.d >= body.Top && p.First.d <= body.Bottom || p.Second == RealOreBody.Part.Rock), "a body's blocks are the same in any order, and none lies above its top or below its bottom");
        }
    }

    /// <summary>The share of a bed's outline that is a hole in it (of a vein: seen from its side), and the share of its blocks that do not hang together.</summary>
    static (double Gaps, double Loose) Torn(RealOreBody b, bool bed)
    {
        int r = (int)b.Reach + 2, n = 2 * r + 1, layers = b.Bottom - b.Top + 1, x0 = (int)b.X - r, z0 = (int)b.Z - r;
        var held = new bool[n, n, layers]; int all = 0;
        for (int x = 0; x < n; x++) for (int z = 0; z < n; z++) for (int d = 0; d < layers; d++) if (held[x, z, d] = b.At(x0 + x, z0 + z, b.Top + d) == RealOreBody.Part.Ore) all++;
        // pieces that hang together, corners included
        int largest = 0; var seen = new bool[n, n, layers]; var next = new Stack<(int, int, int)>();
        for (int x = 0; x < n; x++) for (int z = 0; z < n; z++) for (int d = 0; d < layers; d++)
        {
            if (!held[x, z, d] || seen[x, z, d]) continue;
            int piece = 0; seen[x, z, d] = true; next.Push((x, z, d));
            while (next.Count > 0)
            {
                var (i, j, k) = next.Pop(); piece++;
                for (int a = -1; a <= 1; a++) for (int c = -1; c <= 1; c++) for (int e = -1; e <= 1; e++)
                { int u = i + a, v = j + c, w = k + e; if (u >= 0 && v >= 0 && w >= 0 && u < n && v < n && w < layers && held[u, v, w] && !seen[u, v, w]) { seen[u, v, w] = true; next.Push((u, v, w)); } }
            }
            largest = Math.Max(largest, piece);
        }
        // its outline from above, or of a vein from the side it crosses most
        int X(int x, int z) => bed ? x : Math.Abs(Slope(b)) > 1 ? z : x; int Z(int z, int d) => bed ? z : d;
        var flat = new bool[n, bed ? n : layers];
        for (int x = 0; x < n; x++) for (int z = 0; z < n; z++) for (int d = 0; d < layers; d++) if (held[x, z, d]) flat[X(x, z), Z(z, d)] = true;
        int wide = flat.GetLength(0), high = flat.GetLength(1), holes = 0, area = 0; var outside = new bool[wide, high]; var edge = new Stack<(int, int)>();
        void Open(int i, int j) { if (i >= 0 && j >= 0 && i < wide && j < high && !flat[i, j] && !outside[i, j]) { outside[i, j] = true; edge.Push((i, j)); } }
        for (int i = 0; i < wide; i++) { Open(i, 0); Open(i, high - 1); } for (int j = 0; j < high; j++) { Open(0, j); Open(wide - 1, j); }
        while (edge.Count > 0) { var (i, j) = edge.Pop(); Open(i + 1, j); Open(i - 1, j); Open(i, j + 1); Open(i, j - 1); }
        for (int i = 0; i < wide; i++) for (int j = 0; j < high; j++) { if (flat[i, j]) area++; else if (!outside[i, j]) holes++; }
        return ((double)holes / area, 1 - (double)largest / all);
    }

    /// <summary>The direction in which a body is longest, as z for each x, from its middle layer.</summary>
    static double Slope(RealOreBody b) { var (x, z) = Axis(b); return z / (Math.Abs(x) < 1e-9 ? 1e-9 : x); }
    static (double X, double Z) Axis(RealOreBody b)
    {
        var p = new List<(double X, double Z)>(); int r = (int)b.Reach + 1, d = (b.Top + b.Bottom) / 2;
        for (int x = (int)b.X - r; x <= b.X + r; x++) for (int z = (int)b.Z - r; z <= b.Z + r; z++) if (b.At(x, z, d) != RealOreBody.Part.Rock) p.Add((x, z));
        double mx = p.Average(q => q.X), mz = p.Average(q => q.Z), xx = p.Sum(q => (q.X - mx) * (q.X - mx)), zz = p.Sum(q => (q.Z - mz) * (q.Z - mz)), xz = p.Sum(q => (q.X - mx) * (q.Z - mz));
        double turn = .5 * Math.Atan2(2 * xz, xx - zz); return (Math.Cos(turn), Math.Sin(turn));
    }
    /// <summary>The compass direction of a body: east is x, south is z, and the map is as much wider than the land as the parallels are shorter.</summary>
    static double Compass(RealOreBody b, EarthGeometry g)
    {
        var (x, z) = Axis(b); double lat = g.ToGeo(b.X, b.Z).Lat, degrees = Math.Atan2(x / g.BlocksPerDegreeX * Math.Cos(lat * Math.PI / 180), -z / g.BlocksPerDegreeZ) * 180 / Math.PI;
        return (degrees % 180 + 180) % 180;
    }
    static double Turned(double a, double b) => ((a - b + 90) % 180 + 180) % 180 - 90;

    static void Direction()
    {
        var g = TestWorld.Geometry(TestWorld.At100); var tin = new[] { Files.Kind("tin-veins") };
        string plain = Files.SettingsWith(("shapes.uneven", 0), ("shapes.bend", 0), ("chances.ground.likely", 0), ("chances.ground.possible", 0), ("chances.ground.known", 0));
        /// the bodies at the middle of many places, place by place
        List<RealOreBody[]> Of(RealOreDirections land, Func<int, double> lat, Func<int, double?> recorded, int count)
        {
            var places = Enumerable.Range(0, count).Select(i => new TestWorld.Place("cassiterite", "Mine " + i, lat(i), -170 + i * 340.0 / count, 12, 1, recorded(i))).ToArray();
            var plan = TestWorld.Plan(tin, plain, EverywhereLikely, TestWorld.Places(places), g, 1318, land); var all = new RealOreBody[count][];
            Parallel.For(0, count, i => { g.FromGeo(places[i].Lat, places[i].Lon, out double x, out double z); all[i] = plan.Reaching(TestWorld.ChunkOf(x), TestWorld.ChunkOf(z), Ground.AllRight).ToArray(); });
            return all.ToList();
        }
        // on record: the world's axes, at four latitudes, against land that runs another way
        double[] lats = { 0, 45, 60, -50 }, degrees = { 0, 30, 45, 90, 120, 150 };
        var told = Of(TestWorld.Directions((_, _) => 75), i => lats[i % 4], i => degrees[i / 4 % 6], 240);
        double wrong = told.Select((b, i) => b.Max(x => Math.Abs(Turned(Compass(x, g), degrees[i / 4 % 6])))).Max();
        Check(wrong < 10, $"240 mines point as their record says, at the equator, 45, 60 and 50 south (at most {wrong:0.0} degrees off)");
        var north = told.Where((_, i) => i / 4 % 6 == 0).SelectMany(b => b).Select(Axis).ToArray(); var east = told.Where((_, i) => i / 4 % 6 == 3).SelectMany(b => b).Select(Axis).ToArray(); var ne = told.Where((_, i) => i / 4 % 6 == 2).SelectMany(b => b).Select(Axis).ToArray();
        Check(north.All(a => Math.Abs(a.Z) > .9) && east.All(a => Math.Abs(a.X) > .9) && ne.All(a => a.X * a.Z < 0), "north to south lies along z, east to west along x, north-east runs to smaller z with larger x");

        // the way the land runs, turned a little
        var run = Of(TestWorld.Directions((_, lon) => lon < 0 ? 45 : 135), i => i % 100 - 50, _ => null, 600);
        var off = run.Select((b, i) => Turned(Compass(b[0], g), i < 300 ? 45 : 135)).ToArray();
        Check(off.All(o => Math.Abs(o) < 39.5), $"where the land runs north-east or south-east, so do the places (at most {off.Max(Math.Abs):0} degrees off)");
        Check(Math.Abs(off.Average()) < 4 && off.Count(o => Math.Abs(o) > 15) is > 200 and < 400, $"each turned by chance, to both sides ({off.Average():0.0} on average, {off.Count(o => Math.Abs(o) > 15)} of 600 by more than 15 degrees)");
        double apart = run.Max(b => b.Max(x => b.Max(y => Math.Abs(Turned(Compass(x, g), Compass(y, g)))))); Check(apart < 20 && run.Average(b => b.Length) > 1.5, $"the bodies of one place point nearly alike (at most {apart:0} degrees apart)");
        var free = Of(TestWorld.NoDirection, i => i % 100 - 50, _ => null, 600); var bins = free.GroupBy(b => (int)(Compass(b[0], g) / 30)).ToDictionary(b => b.Key, b => b.Count());
        Check(bins.Count == 6 && bins.Values.All(n => n is > 60 and < 145), $"where the land has no direction, chance takes any ({string.Join(", ", bins.OrderBy(b => b.Key).Select(b => b.Value))} in sixths of the compass)");
        // the side of the lean: the top of a vein from north to south lies west or east of its foot
        double Lean(RealOreBody b) { double Mid(int d) => Enumerable.Range((int)b.X - 40, 81).Where(x => b.At(x, (int)b.Z, d) != RealOreBody.Part.Rock).DefaultIfEmpty((int)b.X).Average(); int q = (b.Bottom - b.Top) / 4; return (Mid(b.Bottom - q) - Mid(b.Top + q)) / (b.Bottom - b.Top - 2 * q); }
        var leans = Of(TestWorld.NoDirection, _ => 0, _ => 0.0, 400).Select(b => Lean(b[0])).ToArray(); int eastward = leans.Count(l => l > 0);
        Check(eastward is > 150 and < 250 && Math.Abs(leans.Average(Math.Abs) - .2) < .04, $"veins lean to either side by chance ({eastward} of 400 to the east), by {leans.Average(Math.Abs):0.00} blocks for each block down");
        // scattered veins follow the land too
        var spots = TestWorld.Plan(tin, ManySpots(("shapes.uneven", 0), ("shapes.bend", 0)), EverywhereLikely, TestWorld.Places(OneBlackCoalfield), g, 1318, TestWorld.Directions((_, _) => 60));
        var scattered = Enumerable.Range(0, 6000).SelectMany(i => spots.Reaching(300 + i % 100 * 7, 2800 + i / 100 * 7, Ground.AllRight)).Where(b => b.Bottom - b.Top > 6).Take(400).Select(b => Math.Abs(Turned(Compass(b, g), 60))).ToArray();
        Check(scattered.Length == 400 && scattered.Max() < 48, $"scattered veins follow the land too (at most {scattered.Max():0} degrees off, {scattered.Average():0} on average)");

        // the map itself against the mines on record: the page's 29 degrees, where chance would give 45
        var mines = JsonNode.Parse(Files.PlacesText)["places"].AsObject().SelectMany(m => m.Value.AsArray()).Select(r => r.AsArray()).Where(r => r.Count == 6).ToArray();
        var guesses = mines.Select(r => (Guess: Files.Directions.At((double)r[1], (double)r[2]), Real: (double)r[5])).Where(r => r.Guess != null).Select(r => Math.Abs(Turned(r.Guess.Value, r.Real))).OrderBy(d => d).ToArray();
        Check(guesses.Length > 150 && guesses[guesses.Length / 2] < 34, $"the land's direction at {guesses.Length} mines: half within {guesses[guesses.Length / 2]:0} degrees of the record");
        foreach (var (what, lat, lon, way) in new[] { ("the Urals from north to south", 60.0, 59.5, 0.0), ("the Andes of central Chile from north to south", -31.0, -70.3, 0.0), ("the Appalachians to the north-east", 40.5, -77.3, 60.0), ("the Zagros to the south-east", 32.5, 49.5, 130.0) })
        {
            var seen = Enumerable.Range(0, 25).Select(i => Files.Directions.At(lat + (i / 5 - 2) * .25, lon + (i % 5 - 2) * .25)).Where(d => d != null).Select(d => Math.Abs(Turned(d.Value, way))).OrderBy(d => d).ToArray();
            Check(seen.Length > 10 && seen[seen.Length / 2] < 30, $"{what}: half of {seen.Length} cells within {(seen.Length > 0 ? seen[seen.Length / 2] : 99):0} degrees");
        }
    }
}
