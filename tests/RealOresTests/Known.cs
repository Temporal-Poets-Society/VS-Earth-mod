using EarthMap.Core;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Rules 5, 6 and 7: the known places.
static partial class Program
{
    sealed record Listed(string Name, double Lat, double Lon, double Km, int Size, string Group, string[] Kinds);

    /// <summary>What the page says the list holds: for each place and ore, the kinds that share it.</summary>
    static List<Listed> ListedPlaces()
    {
        var file = JsonNode.Parse(Files.PlacesText); var all = new List<Listed>();
        foreach (var group in Files.Kinds.GroupBy(k => (k.Map, k.Coal, k.Resource)))
        {
            var words = Files.Kinds.Where(k => k.Map == group.Key.Map).SelectMany(k => k.Named).ToArray();
            foreach (var p in (group.Key.Coal != null ? file["coal"][group.Key.Coal] : file["places"][group.Key.Map]).AsArray().Select(r => r.AsArray()))
            {
                if (p.Count > 6) continue;             // a coalfield that only tells which coal its land holds
                string name = (string)p[0]; var said = words.Where(w => Regex.IsMatch(name, @"\b" + w, RegexOptions.IgnoreCase)).ToArray();
                var kinds = group.Where(k => said.Length == 0 || k.Named.Length == 0 || k.Named.Any(said.Contains)).Select(k => k.Name).ToArray();
                if (kinds.Length > 0) all.Add(new(name, (double)p[1], (double)p[2], (double)p[3], (int)p[4], group.Key.Coal ?? group.Key.Map, kinds));
            }
        }
        return all;
    }

    static double FileAmount(JsonNode settings, string kind, int size) => settings.Number("amounts", "known", size == 1 ? "small" : size == 2 ? "middle" : "worldClass") * settings.Number("amounts", "kinds", kind, "known");
    static string NoChance => Files.SettingsWith(("chances.ground.possible", 0), ("chances.ground.likely", 0), ("chances.ground.known", 0));
    static string PlaceKey(string kind, string place, double lat, double lon, int size) => $"{kind}|{place}|{lat}|{lon}|{size}";

    /// <summary>A world with one known place.</summary>
    static RealOrePlan OnePlace(IEnumerable<RealOreKind> kinds, EarthGeometry g, double lat, double lon, double km, int size, string name = "Mine", string settings = null)
        => TestWorld.Plan(kinds, settings ?? NoChance, EverywhereLikely, TestWorld.Places(new TestWorld.Place(TestWorld.GroupOf(kinds.First()), name, lat, lon, km, size)), g);

    static void KnownAreCertain()
    {
        var settings = JsonNode.Parse(Files.Settings); var listed = ListedPlaces(); var places = new RealOrePlaces(Files.PlacesText);
        // the whole list in a world where all rock is right, with no chance of scattered ore
        foreach (double scale in new[] { TestWorld.At100, TestWorld.At10 })
        {
            string name = scale == TestWorld.At100 ? "1:100" : "1:10"; var g = TestWorld.Geometry(scale);
            var plan = TestWorld.Plan(Files.Kinds, NoChance, Files.Levels, places, g); var fields = TestWorld.AllFields(plan, g, Ground.AllRight);
            var got = fields.GroupBy(f => PlaceKey(plan.Kinds[f.Kind].Name, f.Place.Name, f.Place.Lat, f.Place.Lon, f.Place.Size)).ToDictionary(f => f.Key, f => f.ToList());
            int missing = 0, wrong = 0, away = 0, expected = 0;
            foreach (var p in listed) foreach (string kind in p.Kinds)
            {
                expected++;
                if (!got.TryGetValue(PlaceKey(kind, p.Name, p.Lat, p.Lon, p.Size), out var mine)) { missing++; continue; }
                if (mine.All(f => Math.Abs(f.Blocks / (FileAmount(settings, kind, p.Size) / p.Kinds.Length) - 1) > 1e-6)) wrong++;
                g.FromGeo(p.Lat, p.Lon, out double x, out double z); if (mine.All(f => Math.Abs(f.X - x) + Math.Abs(f.Z - z) > 1)) away++;
            }
            Check(missing == 0 && fields.Count == expected, $"{name}: all {listed.Count:N0} places of an ore have it where their rock is right, {expected:N0} fields, with every chance at 0 ({missing} missing, {fields.Count - expected} too many)");
            Check(wrong == 0, $"{name}: each holds the settings' amount for its size, shared equally by kinds whose rock is equally there ({wrong} not)");
            Check(away == 0, $"{name}: and lies at the place's middle ({away} not)");
            int empty = 0, lost = 0;
            Parallel.ForEach(fields, f =>
            {
                int x = TestWorld.ChunkOf(f.X), z = TestWorld.ChunkOf(f.Z); var here = plan.Reaching(x, z, Ground.AllRight).Where(b => b.Kind == f.Kind).ToList();
                if (here.Count == 0) Interlocked.Increment(ref lost); else if (TestWorld.OreIn(plan, x, z, Ground.AllRight, here)[f.Kind] == 0) Interlocked.Increment(ref empty);
            });
            Check(empty == 0 && lost == 0, $"{name}: the chunk at the middle of every field has its ore ({lost} without a body, {empty} without a block of ore)");
        }
        All(Files.Kinds, k => k.Name, "every kind has a known place", k => listed.Any(l => l.Kinds.Contains(k.Name)) ? null : "none");

        // named kinds
        var geo = TestWorld.Geometry(TestWorld.At100); var marble = Files.Kinds.Where(k => k.Resource == "marble").ToArray();
        string MarbleOf(string name) { var plan = OnePlace(marble, geo, 10, 10, 12, 2, name); return string.Join(" ", TestWorld.AllFields(plan, geo, Ground.AllRight).Select(f => plan.Kinds[f.Kind].Name).OrderBy(n => n)); }
        foreach (var (name, kinds) in new[] { ("Verona Red marble", "red-marble"), ("Tinos green", "green-marble"), ("Carrara white marble", "white-marble"), ("Black and grey quarry", "white-marble"), ("Mona, green and red", "green-marble red-marble"),
            ("Old quarry", "green-marble red-marble white-marble"), ("Altered Fred marble", "green-marble red-marble white-marble") })
            Check(MarbleOf(name) == kinds, $"a marble named \"{name}\" is {MarbleOf(name)}");
        // the page: red marble where the marble is called red. This one is called white and grey; a name with "Red Sea" would make it red.
        string redSea = listed.First(l => l.Name.StartsWith("Atbara and")).Name; Check(MarbleOf(redSea) == "white-marble", $"the marble of \"{redSea}\" is white, not {MarbleOf(redSea)}");

        // kinds that share a place: by the right rock each finds
        var lead = new[] { Files.Kind("lead-in-beds"), Files.Kind("lead-veins") };
        foreach (var (beds, veins) in new[] { (1.0, 1.0), (1.0, .6), (.6, 1.0), (1.0, 0.0), (0.0, .6) })
        {
            var rock = new Ground { Right = (kind, _, _, depth) => depth / 2 * .381966 % 1 < (kind == 0 ? beds : veins) };
            var f = TestWorld.AllFields(OnePlace(lead, geo, 10, 10, 12, 2), geo, rock); double first = f.Where(x => x.Kind == 0).Sum(x => x.Blocks), second = f.Where(x => x.Kind == 1).Sum(x => x.Blocks);
            Check(Math.Abs(first + second - 100000) < 1 && Math.Abs(first / 100000 - beds / (beds + veins)) < .06, $"lead in beds with {beds:P0} right rock and veins with {veins:P0} share 100,000 blocks: {first:N0} and {second:N0}");
        }
        var salts = TestWorld.AllFields(OnePlace(new[] { Files.Kind("borax-lenses"), Files.Kind("kernite-lenses") }, geo, 10, 10, 12, 2), geo, Ground.AllRight);
        Check(salts.Count == 2 && salts.All(f => f.Blocks == 50000), "borax and kernite, two ores of one map, do not share: each has its own full amount");

        // the middle has no right rock: the nearest ground within the place that has it
        var tin = new[] { Files.Kind("tin-veins") }; const int Tried = 400;
        var draw = new Random(6); int tooFar = 0, none = 0, outside = 0, wrongRock = 0; double worst = 0;
        Parallel.For(0, Tried, n =>
        {
            double lat, lon, km, edge, angle, half; int size;
            lock (draw) { lat = draw.NextDouble() * 130 - 65; lon = draw.NextDouble() * 300 - 150; km = 16 + draw.NextDouble() * 34; half = (.15 + draw.NextDouble() * .15) * km; edge = draw.NextDouble() * .7 * km; angle = draw.NextDouble() * 2 * Math.PI; size = 1 + draw.Next(3); }
            var world = TestWorld.Geometry(n % 2 == 0 ? TestWorld.At100 : TestWorld.At10);
            // one round patch of right rock, its near edge this far from the middle; in half of the trials it is the only land too
            double clat = lat + (edge + half) * Math.Sin(angle) / 111.195, clon = lon + (edge + half) * Math.Cos(angle) / 111.195 / Math.Cos(lat * Math.PI / 180);
            bool In(double x, double z) { var p = world.ToGeo(x, z); return TestWorld.Km(p.Lat, p.Lon, clat, clon) <= half; }
            var rock = new Ground { Right = (_, x, z, _) => In(x, z) }; if (n % 4 < 2) rock.Land = In;
            var f = TestWorld.AllFields(OnePlace(tin, world, lat, lon, km, size), world, rock).SingleOrDefault();
            if (f == null) { Interlocked.Increment(ref none); return; }
            var at = world.ToGeo(f.X, f.Z); double away = TestWorld.Km(lat, lon, at.Lat, at.Lon);
            lock (draw) { worst = Math.Max(worst, (away - edge) / km); if (away > edge + .25 * km) tooFar++; if (away > km * 1.01) outside++; if (!In(f.X, f.Z)) wrongRock++; }
        });
        Check(none == 0, $"a patch of right rock anywhere in the place is found ({none} of {Tried} not)");
        Check(outside == 0 && wrongRock == 0, $"the field lies in it, inside the place ({outside} outside, {wrongRock} on other rock)");
        Check(tooFar == 0, $"and near its nearest edge: at most {worst:P0} of the place's radius farther ({tooFar} more than a quarter)");
        {
            // a quarter of the middle's depths is right, all of them 800 blocks away
            var world = TestWorld.Geometry(TestWorld.At10); world.FromGeo(10, 10, out double mx, out double mz);
            var rock = new Ground { Right = (_, x, z, depth) => Math.Abs(x - mx) + Math.Abs(z - mz) > 800 || depth / 2 % 4 == 0 };
            KnownFields.Field With(double least) => TestWorld.AllFields(OnePlace(tin, world, 10, 10, 25, 2, "Mine", Files.SettingsWith(("leastRock", least))), world, rock).Single();
            Check(With(.5).X != mx && With(.5).Rock > .99 && With(.2).X == mx, "leastRock 0.5 moves a place whose middle has a quarter of right rock, 0.2 leaves it there");
        }
        {
            // leastRock 0 takes any right rock, but not a middle without any
            geo.FromGeo(10, 10, out double mx, out double mz); var rock = new Ground { Right = (_, x, z, _) => Math.Abs(x - mx) + Math.Abs(z - mz) > 40 };
            var f = TestWorld.AllFields(OnePlace(tin, geo, 10, 10, 25, 2, "Mine", Files.SettingsWith(("leastRock", 0))), geo, rock);
            Check(f.Count == 1 && f[0].Rock > 0, "leastRock 0 passes over a middle without any right rock, and the place keeps its ore");
        }
        foreach (double style in new[] { TestWorld.At100, TestWorld.At10 })
        {
            // a small place without any of its rock looks up to 16 km away; one with some stays inside
            var world = TestWorld.Geometry(style); KnownFields.Field[] From(IEnumerable<RealOreKind> of, Func<int, double, bool> right)
                => TestWorld.AllFields(OnePlace(of, world, 10, 10, 6, 1), world, new Ground { Right = (kind, x, z, _) => { var p = world.ToGeo(x, z); return right(kind, TestWorld.Km(p.Lat, p.Lon, 10, 10)); } }).ToArray();
            double Away(KnownFields.Field f) { var p = world.ToGeo(f.X, f.Z); return TestWorld.Km(p.Lat, p.Lon, 10, 10); }
            var found = From(tin, (_, km) => km > 10);
            Check(found.Length == 1 && Away(found[0]) is > 10 and < 13 && Math.Abs(found[0].Blocks - 25000) < 1, $"{style}: a place of 6 km whose rock begins 10 km away has its whole ore there ({string.Join("; ", found.Select(f => $"{f.Blocks:N0} at {Away(f):0.0} km"))})");
            Check(From(tin, (_, km) => km > 17).Length == 0, $"{style}: rock 17 km away is too far");
            var two = From(lead, (kind, km) => kind == 0 ? km < 5 : km > 10);
            Check(two.Length == 1 && two[0].Kind == 0 && Away(two[0]) < 6, $"{style}: a place with rock for one of its kinds keeps all its ore inside");
        }
        var bare = TestWorld.Plan(Files.Kinds, Files.Settings, Files.Levels, places, geo);
        Check(TestWorld.AllFields(bare, geo, new Ground { Right = (_, _, _, _) => false }).Count == 0, "without any right rock a place stays empty");
        Check(TestWorld.AllFields(bare, geo, new Ground { Land = (_, _) => false }).Count == 0, "and so does one in the open sea");
    }

    /// A place is planned when a chunk near one of its spots asks. All chunks must see one plan, whichever asks first, and a chunk far from its rock must not look at it all.
    static void KnownWhicheverAsksFirst()
    {
        var places = new RealOrePlaces(Files.PlacesText);
        foreach (double scale in new[] { TestWorld.At100, TestWorld.At10 })
        {
            // sea and land in patches of 900 blocks, and each kind's rock in patches of 400, so that many places move, some have none and some lack a kind
            string name = scale == TestWorld.At100 ? "1:100" : "1:10"; var g = TestWorld.Geometry(scale); long looks = 0;
            static double Patch(double x, double z, double size, int what) => (uint)HashCodeOf((int)Math.Floor(x / size), (int)Math.Floor(z / size), what) / (double)uint.MaxValue;
            static int HashCodeOf(int x, int z, int what) { unchecked { uint h = (uint)(x * 374761393 + z * 668265263 + what * 1442695041); h = (h ^ h >> 13) * 1274126177; h ^= h >> 16; return (int)(h * 2654435761 ^ h >> 11); } }
            var rock = new Ground { Land = (x, z) => { Interlocked.Increment(ref looks); return Patch(x, z, 900, -1) > .3; }, Right = (kind, x, z, _) => Patch(x, z, 400, kind) > .8 };
            RealOrePlan New() => TestWorld.Plan(Files.Kinds, NoChance, Files.Levels, places, g);
            string Key(KnownFields.Field f) => $"{f.Number}|{f.Kind}|{f.X:R}|{f.Z:R}|{f.Rock:R}|{f.Blocks:R}|{f.Bodies}|{f.Edge:R}";
            var all = TestWorld.AllFields(New(), g, rock); var byPlace = all.GroupBy(f => f.Number).ToDictionary(f => f.Key, f => f.Select(Key).ToHashSet());
            var draw = new Random(5); int moved = all.Count(f => { g.FromGeo(f.Place.Lat, f.Place.Lon, out double x, out double z); return Math.Abs(f.X - x) + Math.Abs(f.Z - z) > 1; });
            // every field from a point at its edge, at its middle or anywhere in it, asked of plans that know nothing
            foreach (bool keep in new[] { true, false })
            {
                int lost = 0, other = 0, extra = 0; var fresh = New();
                Parallel.ForEach(all.OrderBy(_ => draw.Next()).Select((f, n) => (Field: f, Way: n % 4, Across: draw.NextDouble() * 2 - 1, Down: draw.NextDouble() * 2 - 1)).ToArray(), a =>
                {
                    var (f, edge) = (a.Field, a.Field.Edge * .999999); double x = a.Way switch { 0 => f.X, 1 => f.X - edge, 2 => f.X + edge, _ => f.X + a.Across * edge }, z = a.Way switch { 0 => f.Z, 1 => f.Z + a.Down * edge, 2 => f.Z - edge, _ => f.Z + a.Down * edge };
                    var found = fresh.Fields.Near(x, z, x, z, rock, keep).ToList();
                    if (!found.Any(o => Key(o) == Key(f))) Interlocked.Increment(ref lost);
                    foreach (var o in found) if (!byPlace.TryGetValue(o.Number, out var its) || !its.Contains(Key(o))) Interlocked.Increment(ref other);
                    if (found.Any(o => Math.Abs(o.X - x) > o.Edge || Math.Abs(o.Z - z) > o.Edge)) Interlocked.Increment(ref extra);
                });
                Check(all.Count > 5000 && moved > 2000 && lost + other + extra == 0, $"{name}: {all.Count:N0} fields, {moved:N0} not at their place's middle, are the same from any point in them, asked first as {(keep ? "a chunk" : "the pick")} ({lost} not found, {other} others, {extra} out of reach)");
            }
            // points anywhere near the places: what the whole world's plan says, and few looks at the land
            {
                var some = places.ByMap.Values.SelectMany(p => p).Where(p => p.IsKnown).OrderBy(_ => draw.Next()).Take(2000).Select(p => { double km = Math.Max(p.Km, 16) * 1.2 / 111; g.FromGeo(p.Lat + (draw.NextDouble() * 2 - 1) * km, p.Lon + (draw.NextDouble() * 2 - 1) * km, out double x, out double z); return (X: x, Z: z); }).ToArray();
                var fresh = New(); long before = looks; int wrong = 0;
                foreach (var (x, z) in some)
                {
                    var found = fresh.Fields.Near(x, z, x, z, rock, true).Select(Key).ToHashSet();
                    if (!found.SetEquals(all.Where(f => Math.Abs(f.X - x) <= f.Edge && Math.Abs(f.Z - z) <= f.Edge).Select(Key))) wrong++;
                }
                Check(wrong == 0, $"{name}: {some.Length:N0} points near places find the fields that reach them and no others ({wrong} wrong), with {(double)(looks - before) / some.Length:0} looks at the land each");
            }
            // a place whose rock is all at one end costs the far end nothing but the spots near it
            {
                var tin = new[] { Files.Kind("tin-veins") }; var one = OnePlace(tin, g, 10, 10, 60, 1); g.FromGeo(10, 10, out double mx, out double mz); double km = g.BlocksPerDegreeZ / 111;
                var east = new Ground { Land = (x, z) => { Interlocked.Increment(ref looks); return true; }, Right = (_, x, _, _) => x > mx + 40 * km }; long before = looks;
                bool none = !one.Fields.Near(mx - 50 * km, mz, mx - 50 * km + 31, mz + 31, east, true).Any(); long far = looks - before; var whole = TestWorld.AllFields(one, g, east);
                Check(none && whole.Count > 0 && far <= 12 * tin.Length, $"{name}: a chunk 90 km from a place's only rock finds none after {far} looks at the land");
            }
        }
    }

    static void KnownAmounts()
    {
        var settings = JsonNode.Parse(Files.Settings); const int Each = 4;
        var rows = new ConcurrentBag<(string Kind, int Size, double Ratio, bool Whole, double Quarter, double Inner)>();
        Parallel.For(0, Files.Kinds.Length * 3 * Each, n =>
        {
            var kind = Files.Kinds[n / (3 * Each)]; int size = n / Each % 3 + 1, i = n % Each;
            var g = TestWorld.Geometry(i % 2 == 0 ? TestWorld.At100 : TestWorld.At10); var plan = OnePlace(new[] { kind }, g, 12 - i * 9, i * 31, 12, size);
            var f = TestWorld.AllFields(plan, g, Ground.AllRight).Single();
            var bodies = new HashSet<RealOreBody>(); for (int x = TestWorld.ChunkOf(f.X - f.Edge); x <= TestWorld.ChunkOf(f.X + f.Edge); x++) for (int z = TestWorld.ChunkOf(f.Z - f.Edge); z <= TestWorld.ChunkOf(f.Z + f.Edge); z++) bodies.UnionWith(plan.Reaching(x, z, Ground.AllRight));
            double Away(RealOreBody b) => Math.Sqrt((b.X - f.X) * (b.X - f.X) + (b.Z - f.Z) * (b.Z - f.Z));
            double far = bodies.Max(Away), quarter = 0, inner = 0;
            if (bodies.Count >= 20)
            {
                quarter = Enumerable.Range(0, 4).Max(q => bodies.Count(b => (b.X >= f.X ? 1 : 0) + (b.Z >= f.Z ? 2 : 0) == q) / (double)bodies.Count);
                inner = bodies.Count(b => Away(b) < far * Math.Sqrt(.5)) / (double)bodies.Count;
            }
            rows.Add((kind.Name, size, TestWorld.OreOf(plan, f, Ground.AllRight) / FileAmount(settings, kind.Name, size), bodies.Count == f.Bodies, quarter, inner));
        });
        var all = rows.Select(r => r.Ratio).ToArray();
        Info($"ore laid at {all.Length} known places against the settings: least {all.Min():0.00}, most {all.Max():0.00}, mean {all.Average():0.00}, off by {all.Average(r => Math.Abs(r - 1)):P0} on average");
        foreach (int size in new[] { 1, 2, 3 })
        {
            var means = rows.Where(r => r.Size == size).GroupBy(r => r.Kind).Select(r => (r.Key, Mean: r.Average(x => x.Ratio))).OrderBy(r => r.Mean).ToArray();
            Info($"size {size}: " + string.Join(", ", means.Where((_, i) => i < 4 || i >= means.Length - 3).Select(r => $"{r.Key} {r.Mean:0.00}")));
        }
        // Bodies come whole and no two are alike: a place of one or two bodies can be far off. The draft with four draws for each size: 0.50 to 1.46, 14 % off on average.
        var off = rows.Where(r => r.Ratio is <= .35 or >= 2.2).OrderBy(r => r.Ratio).ToArray();
        Check(off.Length == 0 && rows.Count(r => r.Ratio is > .6 and < 1.5) > .93 * rows.Count, "every known place holds what the settings say, as near as whole bodies allow" + (off.Length == 0 ? "" : $" ({off.Length} not: {string.Join("; ", off.Take(6).Select(r => $"{r.Kind} size {r.Size} {r.Ratio:0.00}"))})"));
        Check(all.Average(r => Math.Abs(r - 1)) < .17 && Math.Abs(all.Average() - 1) < .08, "and nearly so on average");
        All(rows.GroupBy(r => r.Kind), r => r.Key, "each kind's twelve places together are within 40 %", r => Math.Abs(r.Average(x => x.Ratio) - 1) < .4 ? null : r.Average(x => x.Ratio).ToString("0.00"));
        Check(rows.All(r => r.Whole), "the chunks of a field name just as many bodies as it has");
        var wide = rows.Where(r => r.Quarter > 0).ToArray();
        Check(wide.Length > 30 && wide.All(r => r.Quarter < .36 && r.Inner is > .35 and < .6), $"bodies lie evenly round the middle ({wide.Length} fields of 20 and more: at most {wide.Max(r => r.Quarter):P0} in a quarter, {wide.Min(r => r.Inner):P0} to {wide.Max(r => r.Inner):P0} in the inner half)");
    }
}
