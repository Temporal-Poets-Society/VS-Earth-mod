using EarthMap.Core;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;

// Rules 3 and 4: the scattered spots.
static partial class Program
{
    // Vanilla's ore map, as tools/ore-types/measure.py has it: shares of corners that are full, 75 to 175 of 255, and 20 to 40.
    const double CornerFull = 30 / 1024.0, CornerGood = 105 / 1024.0, CornerPoor = 190 / 1024.0;
    const double VanillaMean = CornerFull + (CornerGood - CornerFull) * 124.5 / 255 + (CornerPoor - CornerGood) * 29.5 / 255;
    static readonly TestWorld.Place[] OneBlackCoalfield = { new("bituminouscoal", "Only coalfield", 0, 0, 1, 1) };
    static readonly RealOreLevels EverywhereLikely = TestWorld.Everywhere(RealOreLevel.Likely);

    /// <summary>A world of one level of ground everywhere, without known places but one far coalfield that tells which coal there is.</summary>
    static RealOrePlan Plain(IEnumerable<RealOreKind> kinds, string settings, RealOreLevels levels = null, long seed = 1318)
        => TestWorld.Plan(kinds, settings, levels ?? EverywhereLikely, TestWorld.Places(OneBlackCoalfield), TestWorld.Geometry(TestWorld.At10), seed);
    static bool HasCoalHere(RealOreKind k) => k.Coal is null or "bituminouscoal";
    /// <summary>The settings with every kind as common as vanilla's ore, so that there is enough to count.</summary>
    static string ManySpots(params (string, double)[] more) => Files.SettingsWith(Files.Kinds.Select(k => ("chances.kinds." + k.Name, 1.0)).Concat(more).ToArray());

    /// <summary>EA-0419: small islands between the corners have as much ore as the same ground inland, and the open sea has none.</summary>
    static void SmallIslands()
    {
        const double Degree = 100; var kinds = new[] { Files.Kind("tin-veins") }; var g = TestWorld.Geometry(Degree);
        // islands of one degree, 100 blocks wide, 10 degrees apart: most lie between the corners. Likely ground in the west, none in the east
        static bool Island(double lat, double lon) => (Math.Floor(lat) + 90) % 10 == 5 && (Math.Floor(lon) + 180) % 10 == 5;
        var islands = TestWorld.Levels((_, lat, lon) => !Island(lat, lon) ? -1 : lon < 0 ? (int)RealOreLevel.Likely : 0); var all = TestWorld.Everywhere(RealOreLevel.Likely);
        string often = Files.SettingsWith(("chances.kinds.tin-veins", 4));
        (double West, double East) Mean(RealOreLevels levels)
        {
            double west = 0, east = 0; int n = 0;
            for (long seed = 1; seed <= 60; seed++)
            {
                var plan = TestWorld.Plan(kinds, often, levels, TestWorld.Places(OneBlackCoalfield), g, seed);
                for (double lat = -54.5; lat < 60; lat += 10) for (double lon = -174.5; lon < 0; lon += 10)
                { n++; foreach (double other in new[] { lon, lon + 180 }) { g.FromGeo(lat, other, out double x, out double z); double at = plan.Spots.MapAt(0, x, z); if (other < 0) west += at; else east += at; } }
            }
            return (west / n, east / n);
        }
        var inland = Mean(all); var now = Mean(islands);
        Check(now.West > .85 * inland.West && now.West < 1.15 * inland.West, $"small islands have {now.West / inland.West:P0} of the ore of the same ground inland");
        Check(now.East == 0, "the nearest land's ground counts: where it holds no tin, neither does the sea beside it");
        // one island alone: nothing a corner away from it
        var alone = TestWorld.Levels((_, lat, lon) => Math.Floor(lat) == 0 && Math.Floor(lon) == 0 ? (int)RealOreLevel.Likely : -1); int near = 0, far = 0;
        for (long seed = 1; seed <= 40; seed++)
        {
            var plan = TestWorld.Plan(kinds, often, alone, TestWorld.Places(OneBlackCoalfield), g, seed);
            g.FromGeo(.5, .5, out double x, out double z); if (plan.Spots.MapAt(0, x, z) > 0) near++;
            for (int d = 600; d < 3000; d += 50) if (plan.Spots.MapAt(0, x + d, z) > 0 || plan.Spots.MapAt(0, x, z - d) > 0) far++;
        }
        Check(near > 5 && far == 0, $"one island alone has ore in {near} of 40 worlds, and the open sea beyond the next corners never ({far})");
    }

    /// <summary>EA-0419 on the real maps: coasts have ore, no body begins at sea, and Greenland's boost stays on Greenland.</summary>
    static void RealCoasts()
    {
        var places = new RealOrePlaces(Files.PlacesText); var none = TestWorld.Places(OneBlackCoalfield);
        foreach (var (name, blocks) in new[] { ("1:100", TestWorld.At100), ("1:10", TestWorld.At10) })
        {
            var g = TestWorld.Geometry(blocks); bool Land(double x, double z) { var p = g.ToGeo(x, z); return !p.BeyondPole && Files.Levels.IsLand(p.Lat, p.Lon); }
            var ground = new Ground { Land = Land };
            var now = TestWorld.Plan(Files.Kinds, Files.Settings, Files.Levels, places, g, directions: Files.Directions);
            // how far the other sort of ground is, to each side, in steps of 32 blocks: 1 to 16, or 17 for farther
            int Far(double x, double z, bool land) { for (int r = 1; r <= 16; r++) for (int i = -r; i <= r; i++) foreach (var (a, b) in new[] { (i, -r), (i, r), (-r, i), (r, i) }) if (Land(x + a * 32, z + b * 32) != land) return r; return 17; }
            var draw = new Random(419); var chunks = new List<(int X, int Z, bool Land)>(); var left = new Dictionary<string, int> { ["coast"] = 2500, ["inland"] = 2500, ["sea"] = 1500 };
            while (left.Values.Any(v => v > 0))
            {
                g.FromGeo(Math.Asin(draw.NextDouble() * 1.96 - .98) * 180 / Math.PI, draw.NextDouble() * 358 - 179, out double x, out double z); bool land = Land(x, z);
                int far = Far(x, z, land); string sort = land ? far <= 8 ? "coast" : far > 16 ? "inland" : "" : far > 16 ? "sea" : ""; if (sort == "" || left[sort] == 0) continue;
                left[sort]--; chunks.Add((TestWorld.ChunkOf(x), TestWorld.ChunkOf(z), land));
            }
            long landOre = 0, seaOre = 0; int atSea = 0, bodies = 0;
            Parallel.ForEach(chunks, c =>
            {
                var found = new List<RealOreBody>(); now.Spots.Reaching(c.X, c.Z, ground, found);
                Interlocked.Add(ref bodies, found.Count); Interlocked.Add(ref atSea, found.Count(q => !Land(q.X, q.Z)));
                long ore = TestWorld.OreIn(now, c.X, c.Z, ground, found).Sum(); if (c.Land) Interlocked.Add(ref landOre, ore); else Interlocked.Add(ref seaOre, ore);
            });
            Check(bodies > 500 && atSea == 0 && seaOre == 0 && landOre > 0, $"{name}: of {bodies:N0} scattered bodies {atSea} begin at sea, and 1,500 chunks of open sea hold {seaOre} blocks of ore, 5,000 of land {landOre:N0}");
        }
        // Greenland's boost over the Nares Strait: the mean of the maps on Ellesmere Island within 512 blocks of Greenland, with the boost and without
        {
            var g = TestWorld.Geometry(TestWorld.At100); var at = new List<(double X, double Z)>(); int near = 0;
            for (double lat = 76; lat < 83.4; lat += .03) for (double lon = -92; lon < -58; lon += .15)
                {
                    if (!Files.Levels.IsLand(lat, lon) || Files.Levels.IsIceLand(lat, lon)) continue; g.FromGeo(lat, lon, out double x, out double z); bool by = false;
                    for (int i = 0; i < 289 && !by; i++) { var p = g.ToGeo(x + (i % 17 - 8) * 64, z + (i / 17 - 8) * 64); by = Files.Levels.IsLand(p.Lat, p.Lon) && Files.Levels.IsIceLand(p.Lat, p.Lon); }
                    if (by) { near++; at.Add((x, z)); }
                }
            double Sum(double boost) => Enumerable.Range(1, 12).AsParallel().Sum(seed => { var plan = TestWorld.Plan(Files.Kinds, Files.SettingsWith(("chances.iceLands", boost)), Files.Levels, none, g, seed); return at.Sum(p => Enumerable.Range(0, plan.Kinds.Length).Sum(k => plan.Spots.MapAt(k, p.X, p.Z))); });
            double leak = Sum(3) / Sum(1);
            Check(near > 100 && leak < 1.25, $"Greenland's boost of 3 on Ellesmere Island, {near} places within 512 blocks of Greenland: {leak:0.000} times the ore");
        }
    }

    static void HowOften()
    {
        const int Corners = 200, From = 300;            // 40,000 corners, away from the coalfield
        (int Rich, double Sum, double[] Values) Look(RealOrePlan plan, int kind)
        {
            var v = new List<double>();
            for (int i = 0; i < Corners; i++) for (int j = 0; j < Corners; j++) { double at = plan.Spots.MapAt(kind, (From + i) * 256.0, (From + j) * 256.0); if (at > 0) v.Add(at); }
            return (v.Count, v.Sum(), v.ToArray());
        }
        var settings = JsonNode.Parse(Files.Settings); var off = new ConcurrentBag<string>();
        foreach (var level in new[] { RealOreLevel.Possible, RealOreLevel.Likely, RealOreLevel.Known })
        {
            var plan = Plain(Files.Kinds, Files.Settings, TestWorld.Everywhere(level));
            Parallel.For(0, plan.Kinds.Length, k =>
            {
                var kind = plan.Kinds[k]; const double N = Corners * Corners;
                double chance = HasCoalHere(kind) ? settings.Number("chances", "ground", level.ToString().ToLowerInvariant()) * settings.Number("chances", "kinds", kind.Name) * Files.Vanilla[kind.Resource].Maps : 0;
                var (rich, sum, _) = Look(plan, k);
                double p = Math.Min(1, CornerPoor * chance), mean = VanillaMean * chance, spread = Math.Sqrt(N * p * (1 - p)), square = (CornerFull + (CornerGood - CornerFull) * .2459 + (CornerPoor - CornerGood) * .01364) * chance;
                // five times the spread that chance alone gives; an ore with more than five maps fills all its corners at chance 1
                if (Math.Abs(rich - N * p) > 5 * spread + 1 || CornerPoor * chance <= 1 && Math.Abs(sum - N * mean) > 5 * Math.Sqrt(N * square) + 1) off.Add($"{kind.Name} on {level}: {rich} rich corners for {N * p:0}, sum {sum:0} for {N * mean:0}");
            });
        }
        Check(off.IsEmpty, "on possible, likely and known ground each kind has its chance of rich corners: ground x kind x vanilla's maps" + (off.IsEmpty ? "" : $" ({off.Count} not: {string.Join("; ", off.Take(5))})"));

        var all = Plain(Files.Kinds, ManySpots());
        int tin = Array.FindIndex(all.Kinds, k => k.Name == "tin-veins");
        var one = Look(all, tin);
        int full = one.Values.Count(v => v > .999), good = one.Values.Count(v => v is > 74 / 255.0 and < 176 / 255.0), poor = one.Values.Count(v => v is > 19 / 255.0 and < 41 / 255.0);
        static bool Near(double got, double expected) => Math.Abs(got - expected) <= 5 * Math.Sqrt(expected);
        Check(full + good + poor == one.Rich && Near(full, CornerFull * 20000) && Near(good, (CornerGood - CornerFull) * 20000) && Near(poor, (CornerPoor - CornerGood) * 20000), $"rich corners are as rich as vanilla's: {full} full, {good} good, {poor} poor");

        foreach (string what in new[] { "chances.ground.likely", "chances.kinds.tin-veins" })
        {
            var twice = Look(Plain(new[] { Files.Kind("tin-veins") }, Files.SettingsWith((what, what.Contains("kinds") ? 2 : 1))), 0);
            double often = twice.Rich / (double)one.Rich, rich = twice.Sum / twice.Rich / (one.Sum / one.Rich);
            Check(Math.Abs(often - 2) < .1 && Math.Abs(rich - 1) < .05, $"{what} doubled: {often:0.00} times the spots, {rich:0.00} times as rich");
        }
        // Greenland and Antarctica: so many times the spots, as rich as elsewhere; a world made before the setting has no more there
        foreach (var (what, setting, times) in new[] { ("iceLands 1", Files.SettingsWith(("chances.iceLands", 1)), 1.0), ("iceLands 3", Files.SettingsWith(("chances.iceLands", 3)), 3.0), ("no such setting", WithoutIceLands(), 1.0) })
        {
            var iced = Look(Plain(new[] { Files.Kind("tin-veins") }, setting, TestWorld.Levels((_, _, _) => (int)RealOreLevel.Likely, (_, _) => true)), 0); var bare = Look(Plain(new[] { Files.Kind("tin-veins") }, setting), 0);
            double often = iced.Rich / (double)bare.Rich, rich = iced.Sum / iced.Rich / (bare.Sum / bare.Rich);
            Check(Math.Abs(often / times - 1) < .05 && Math.Abs(rich - 1) < .05, $"{what}: {often:0.00} times the spots in the ice lands, {rich:0.00} times as rich");
        }
        static string WithoutIceLands() { var root = JsonNode.Parse(Files.Settings); root["chances"].AsObject().Remove("iceLands"); return root.ToJsonString(); }
        // smooth between the corners: never above the richest of four, the mean of four in the middle, no step between two blocks
        int bad = 0; var draw = new Random(1);
        for (int n = 0; n < 20000; n++)
        {
            double x0 = (From + draw.Next(Corners)) * 256.0, z0 = (From + draw.Next(Corners)) * 256.0, x = x0 + draw.NextDouble() * 256, z = z0 + draw.NextDouble() * 256;
            var c = new[] { (x0, z0), (x0 + 256, z0), (x0, z0 + 256), (x0 + 256, z0 + 256) }.Select(p => all.Spots.MapAt(tin, p.Item1, p.Item2)).ToArray();
            double at = all.Spots.MapAt(tin, x, z), step = all.Spots.MapAt(tin, x + 1, z) - at;
            if (at > c.Max() + 1e-6 || at < c.Min() - 1e-6 || Math.Abs(all.Spots.MapAt(tin, x0 + 128, z0 + 128) - c.Average()) > 1e-6 || Math.Abs(step) > 1.6 / 256) bad++;
        }
        Check(bad == 0, $"smooth between the corners ({bad} of 20,000 places not)");
    }

    /// <summary>The ore laid in many chunks near spots, against what the rule and the pick say; and the bodies whose middles lie in them.</summary>
    static (double Ore, double Expected, double Read, List<RealOreBody> Bodies) Scatter(RealOreKind kind, string settings, IRockBelow rock, int chunks, long seed = 1318)
    {
        var plan = Plain(new[] { kind }, settings, null, seed); var draw = new Random(kind.Salt); var amounts = JsonNode.Parse(settings)["amounts"];
        double full = Files.Vanilla[kind.Resource].Blocks * amounts.Number("scattered") * amounts.Number("kinds", kind.Name, "scattered");
        double ore = 0, expected = 0, read = 0; var bodies = new List<RealOreBody>();
        var places = new List<(int X, int Z)>();
        while (places.Count < chunks)
        {
            int cx = draw.Next(3000, 90000), cz = draw.Next(3000, 50000); bool near = false;
            foreach (int a in new[] { -64, 16, 96 }) foreach (int b in new[] { -64, 16, 96 }) near |= plan.Spots.MapAt(0, cx * 32 + a, cz * 32 + b) > 0;
            if (near) places.Add((cx, cz));
        }
        Parallel.ForEach(places, p =>
        {
            var here = plan.Reaching(p.X, p.Z, rock); long laid = TestWorld.OreIn(plan, p.X, p.Z, rock, here)[0];
            double said = plan.Spots.MapAt(0, p.X * 32 + 16, p.Z * 32 + 16) * full, pick = 0;
            foreach (var (a, b) in new[] { (4, 4), (12, 28), (20, 12), (28, 20) }) pick += plan.Reading(p.X * 32 + a, p.Z * 32 + b, rock)[0].Blocks * 256;
            lock (bodies) { ore += laid; expected += said; read += pick; bodies.AddRange(here.Where(b => TestWorld.ChunkOf(b.X) == p.X && TestWorld.ChunkOf(b.Z) == p.Z)); }
        });
        return (ore, expected, read, bodies);
    }

    static void HowMuchScattered()
    {
        const int Chunks = 3000;
        var got = Files.Kinds.Where(HasCoalHere).ToDictionary(k => k.Name, k => Scatter(k, ManySpots(), Ground.AllRight, Chunks));
        var ratio = got.ToDictionary(g => g.Key, g => g.Value.Ore / g.Value.Expected);
        Info("ore laid against chance x maps x vanilla's spot: " + string.Join(", ", ratio.OrderBy(r => r.Value).Take(6).Select(r => $"{r.Key} {r.Value:0.00}")) + " ... " + string.Join(", ", ratio.OrderBy(r => r.Value).TakeLast(4).Select(r => $"{r.Key} {r.Value:0.00}")));
        Check(Math.Abs(ratio.Values.Average() - 1) < .05, $"all kinds together hold {ratio.Values.Average():0.000} of what vanilla's spots hold");
        // as near as the number of bodies allows: no two are alike
        All(got, r => r.Key, "each kind holds what vanilla's spot holds, as near as the count of its bodies allows", r => Math.Abs(ratio[r.Key] - 1) < .08 + 1.8 / Math.Sqrt(r.Value.Bodies.Count) ? null : $"{ratio[r.Key]:0.00} with {r.Value.Bodies.Count} bodies");
        // amounts are counted in mean bodies: the plan's mean against many bodies counted block by block
        double Real(RealOreKind.Size s, int bodies, int step) => s.Filled * Enumerable.Range(0, bodies).AsParallel().Average(i =>
        {
            var b = new BodyShape(s, RealOreSettings.Read(Files.Settings), 1, 1, new Draws(99, i, 7, 3)); int r = (int)b.Reach + 1; long n = 0;
            for (int c = 0; c < b.Layers; c++) for (int x = -r; x <= r; x += step) for (int z = -r; z <= r; z += step) if (b.Holds(x + i % 7 / 7.0, z + i % 5 / 5.0, c)) n++;
            return (double)n * step * step;
        });
        var means = Plain(Files.Kinds, Files.Settings); var every = Enumerable.Range(0, means.Kinds.Length).Where(k => k % 4 == 0).ToArray();
        double small = every.Average(k => Real(means.Kinds[k].Scattered, 500, 1) / means.ScatteredMean[k]), big = every.Average(k => Real(means.Kinds[k].Known, 200, 3) / means.KnownMean[k]);
        Check(Math.Abs(small - 1) < .04 && Math.Abs(big - 1) < .04, $"the mean body that amounts are counted with is the mean of many real ones (the real ones hold {small:0.00} times as much scattered, {big:0.00} at known places)");

        // The chance numbers of one body are its own: were its grade its size as well, the rich grades would be the big bodies.
        foreach (long seed in new[] { 1317L, 1318L, 1319L })
        {
            var rows = Files.Kinds.Where(k => HasCoalHere(k) && k.Scattered.Tall.To - k.Scattered.Tall.From >= 4 && k.Grades.Length > 1).Select(k => Scatter(k, ManySpots(), Ground.AllRight, 1000, seed).Bodies).Where(r => r.Count > 250).ToArray();
            double tall = rows.Average(r => Together(r.Select(b => (b.Grade, (double)(b.Bottom - b.Top))))), far = rows.Average(r => Together(r.Select(b => (b.Grade, b.Reach)))), deep = rows.Average(r => Together(r.Select(b => (b.Grade, (double)b.Top))));
            Check(Math.Abs(tall) < .1 && Math.Abs(far) < .1 && Math.Abs(deep) < .1, $"world seed {seed}: the grade of a body says nothing of its height, length or depth (they go together by {tall:0.00}, {far:0.00}, {deep:0.00}; 0 is chance, 1 the same number)");
            var grades = rows.SelectMany(r => r).Select(b => b.Grade).ToArray();
            Check(Enumerable.Range(0, 4).All(q => Math.Abs(grades.Count(v => (int)(v * 4) == q) / (double)grades.Length - .25) < 1.6 / Math.Sqrt(grades.Length)), $"world seed {seed}: the grades are equally common ({string.Join(" ", Enumerable.Range(0, 4).Select(q => (grades.Count(v => (int)(v * 4) == q) / (double)grades.Length).ToString("0.000")))} of {grades.Length})");
        }

        foreach (string name in new[] { "tin-veins", "porphyry-copper", "bituminous-seams", "gypsum-beds" })
        {
            var kind = Files.Kind(name); double once = got[name].Ore;
            double twice = Scatter(kind, ManySpots(("amounts.scattered", 2)), Ground.AllRight, Chunks).Ore / once;
            Check(twice is > 1.7 and < 2.15, $"{name}: amounts.scattered doubled gives {twice:0.00} times the ore");      // beds that lie closer begin to meet: a little less than twice
            var stripes = new Ground { Right = (_, x, _, _) => ((long)Math.Floor(x / 1024) & 1) == 0 };
            double land = Scatter(kind, ManySpots(), stripes, Chunks).Ore / once;
            Check(Math.Abs(land - .5) < .08, $"{name}: right rock under half the land gives {land:0.00} of the ore");
            // right rock in the upper half of the depths its bodies may lie at
            int half = (int)(kind.Scattered.Top.From + kind.Scattered.Top.To + kind.Scattered.Tall.To) / 2;
            double deep = Scatter(kind, ManySpots(), new Ground { Right = (_, _, _, depth) => depth < half }, Chunks).Ore / once;
            Check(Math.Abs(deep - .5) < .15, $"{name}: right rock in the upper half of its depths gives {deep:0.00} of the ore");
        }
        var a = Plain(Files.Kinds, ManySpots()); var b = Plain(Files.Kinds, ManySpots(("amounts.scattered", 2)));
        Check(Enumerable.Range(0, 50000).All(n => { int k = n % a.Kinds.Length; double x = 100000 + n * 77.0, z = 100000 + n * 131.0; return a.Spots.MapAt(k, x, z) == b.Spots.MapAt(k, x, z); }), "amounts.scattered doubled: every spot stays where it was and as full as it was");
        Check(Scatter(Files.Kind("tin-veins"), ManySpots(), new Ground { Land = (_, _) => false }, 500).Ore == 0, "nothing below the sea");
        Check(Scatter(Files.Kind("tin-veins"), ManySpots(), new Ground { Right = (_, _, _, _) => false }, 500).Ore == 0, "nothing where no rock is right");
    }

    /// <summary>How far two numbers go together: 0 not at all, 1 or -1 wholly.</summary>
    static double Together(IEnumerable<(double A, double B)> pairs)
    {
        var p = pairs.ToArray(); double a = p.Average(v => v.A), b = p.Average(v => v.B);
        return p.Sum(v => (v.A - a) * (v.B - b)) / Math.Sqrt(p.Sum(v => (v.A - a) * (v.A - a)) * p.Sum(v => (v.B - b) * (v.B - b)));
    }

    static void ChunkOrder()
    {
        // all kinds and a few known places in one corner of the world, in rock that differs from place to place
        var g = TestWorld.Geometry(TestWorld.At100); const int Wide = 20;
        var rock = new Ground { Right = (kind, x, z, depth) => (kind + (int)Math.Floor(x / 90) + (int)Math.Floor(z / 130) + (depth + 1000) / 12) % 3 != 0 };
        g.FromGeo(0, 20, out double mx, out double mz); int cx = TestWorld.ChunkOf(mx), cz = TestWorld.ChunkOf(mz);
        var places = Files.Kinds.Select(TestWorld.GroupOf).Distinct().Select((m, i) => new TestWorld.Place(m, m + " mine", .05 * (i % 8 - 4), 20 + .05 * (i / 8 - 4), 12, 1 + i % 2)).ToArray();
        RealOrePlan New() => TestWorld.Plan(Files.Kinds, ManySpots(), EverywhereLikely, TestWorld.Places(places), g);
        static string Told(List<RealOreBody> bodies, int x, int z) => string.Join(";", bodies.Select(b => $"{b.Kind},{b.X:R},{b.Z:R},{b.Top},{b.Bottom},{b.Grade:R},{b.Reach:R}," +
            Enumerable.Range(0, 64).Aggregate(17, (h, i) => h * 31 + (int)b.At(x * 32 + i % 8 * 4, z * 32 + i / 8 * 4, b.Top + (b.Bottom - b.Top) * (i % 5) / 4))));
        var chunks = Enumerable.Range(0, Wide * Wide).Select(i => (X: cx - Wide / 2 + i % Wide, Z: cz - Wide / 2 + i / Wide)).ToArray();
        var first = New(); var inside = chunks.ToDictionary(c => c, c => first.Reaching(c.X, c.Z, rock).ToHashSet()); var told = chunks.ToDictionary(c => c, c => Told(first.Reaching(c.X, c.Z, rock), c.X, c.Z));
        var back = New(); Check(chunks.Reverse().All(c => Told(back.Reaching(c.X, c.Z, rock), c.X, c.Z) == told[c]), $"{chunks.Length} chunks asked from the last to the first give the same {inside.Values.SelectMany(b => b).Distinct().Count():N0} bodies with the same blocks");
        bool same = true; var draw = new Random(5);
        for (int round = 0; round < 3; round++) { var plan = New(); Parallel.ForEach(chunks.OrderBy(_ => draw.Next()).ToArray(), c => { if (Told(plan.Reaching(c.X, c.Z, rock), c.X, c.Z) != told[c]) same = false; }); }
        Check(same, "and so do many threads at once, in any order");
        var cold = New(); Check(chunks.Where((_, i) => i % 29 == 0).All(c => Told(cold.Reaching(c.X, c.Z, rock, keep: false), c.X, c.Z) == told[c]), "and chunks asked without keeping the plan of the known places");

        var again = New(); var asked = Enumerable.Range(0, 60000).Select(n => (Kind: n % Files.Kinds.Length, X: mx + n % 997 * 41.0, Z: mz + n % 991 * 43.0)).ToArray();
        var before = asked.Select(p => again.Spots.MapAt(p.Kind, p.X, p.Z)).ToArray(); int other = asked.Where((p, i) => again.Spots.MapAt(p.Kind, p.X, p.Z) != before[i]).Count();
        Check(other == 0, $"the ore map gives the same number each time it is asked ({other:N0} of 60,000 differ the second time, by at most {asked.Select((p, i) => Math.Abs(again.Spots.MapAt(p.Kind, p.X, p.Z) - before[i])).Max():0.0e0}; whether a body begins hangs on it)");

        // a body with ore in a chunk is named by that chunk, whichever it began in
        int missed = 0, seen = 0;
        Parallel.ForEach(inside.Values.SelectMany(b => b).Distinct(), b =>
        {
            int r = (int)b.Reach + 40, m = 0, s = 0;
            for (int x = (int)b.X - r; x <= b.X + r; x += 3) for (int z = (int)b.Z - r; z <= b.Z + r; z += 3)
            {
                if (!inside.TryGetValue((TestWorld.ChunkOf(x), TestWorld.ChunkOf(z)), out var here)) continue;
                for (int depth = b.Top; depth <= b.Bottom; depth += 2) if (b.At(x, z, depth) != RealOreBody.Part.Rock) { s++; if (!here.Contains(b)) m++; }
            }
            Interlocked.Add(ref missed, m); Interlocked.Add(ref seen, s);
        });
        Check(missed == 0 && seen > 100000, $"every chunk knows all bodies that reach into it ({missed} of {seen:N0} blocks missed)");

        // the jump line: a ring of whole corners, as Cylinder World's; the rules may ask only about land within it
        const int Start = 1024, Ring = 256 * 1566; var ring = new EarthGeometry { RingStart = Start, RingLength = Ring, Wraps = true, Gutter = 0, EquatorZ = 90 * TestWorld.At100, BlocksPerDegreeZ = TestWorld.At100, SeamLon0 = -169.25 };
        int outside = 0; var within = new Ground { Land = (x, _) => { if (x < Start || x >= Start + Ring) Interlocked.Increment(ref outside); return true; } };
        var round2 = TestWorld.Plan(Files.Kinds, ManySpots(), EverywhereLikely, TestWorld.Places(), ring); int end = (Start + Ring) / 32, row = TestWorld.ChunkOf(ring.EquatorZ), over = 0, lost = 0; bool repeats = true;
        static string Moved(IEnumerable<RealOreBody> bodies, int by, int x, int z) => string.Join(";", bodies.Select(b => $"{b.Kind},{b.X - by:0.000},{b.Z:0.000},{b.Top}," + string.Concat(Enumerable.Range(0, 64).Select(i => (int)b.At(x * 32 + i % 8 * 4, z * 32 + i / 8 * 4, (b.Top + b.Bottom) / 2)))));
        for (int z = row; z < row + 60; z++)
        {
            for (int x = end - 3; x < end + 3; x++) if (Moved(round2.Reaching(x, z, within), 0, x, z) != Moved(round2.Reaching(x - Ring / 32, z, within), -Ring, x - Ring / 32, z)) repeats = false;
            static (int, double, double, int) Name(RealOreBody b) => (b.Kind, Math.Round(b.X, 3), Math.Round(b.Z, 3), b.Top);
            var west = round2.Reaching(end - 1, z, within); var eastern = round2.Reaching(end, z, within);
            var inEast = eastern.Select(Name).ToHashSet(); var inWest = west.Select(Name).ToHashSet();
            foreach (var b in west.Where(b => b.Crosses(end * 32, z * 32, end * 32 + 31, z * 32 + 31))) { over++; if (!inEast.Contains(Name(b))) lost++; }
            foreach (var b in eastern.Where(b => b.Crosses(end * 32 - 32, z * 32, end * 32 - 1, z * 32 + 31))) { over++; if (!inWest.Contains(Name(b))) lost++; }
        }
        Check(repeats && outside == 0, $"past the jump line lie the same bodies as at the other end ({outside} questions about land outside the ring)");
        Check(lost == 0 && over > 100, $"no body is cut at the jump line ({lost} of {over} are)");

        // a border: the west cannot hold ore, the east is known ground. A map is smooth, so a spot may end one corner west of it.
        var split = Plain(Files.Kinds, ManySpots(), TestWorld.Levels((_, _, lon) => lon < 30 ? 0 : 3));
        double border = (30 + 180) * TestWorld.At10, farthest = 0; int north = TestWorld.ChunkOf(80 * TestWorld.At10), edge = TestWorld.ChunkOf(border), east = 0; var gate = new object();
        Parallel.For(0, 32 * 300, n =>
        {
            foreach (var b in split.Reaching(edge - 26 + n % 32, north + n / 32 * 5, Ground.AllRight)) lock (gate) { farthest = Math.Max(farthest, border - b.X); if (b.X >= border) east++; }
        });
        Check(farthest <= 256 + 32 && east > 1000, $"no body begins more than a corner of 256 blocks inside ground that cannot hold it (the farthest {farthest:0} blocks)");
    }
}
