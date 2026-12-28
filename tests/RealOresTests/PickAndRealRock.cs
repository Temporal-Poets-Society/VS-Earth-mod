using EarthMap.Core;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;

// What the pick reads, and the rules on the real rock.
static partial class Program
{
    static void Pick()
    {
        // scattered: the pick against the ore laid, in plain rock and where only some depths are right
        var bands = new Ground { Right = (_, _, _, depth) => depth / 9 % 2 == 0 }; var plain = new List<(string, double)>(); var mixed = new List<(string, double)>();
        foreach (var kind in Files.Kinds.Where(k => HasCoalHere(k)).Where((_, i) => i % 4 == 0))
        {
            var a = Scatter(kind, ManySpots(), Ground.AllRight, 1500); plain.Add((kind.Name, a.Read / a.Ore));
            var b = Scatter(kind, ManySpots(), bands, 1500); mixed.Add((kind.Name, b.Read / b.Ore));
        }
        Check(Math.Abs(plain.Average(r => r.Item2) - 1) < .07 && plain.All(r => r.Item2 is > .75 and < 1.35), $"in right rock the pick reads {plain.Average(r => r.Item2):0.00} of the ore that lies there (from {plain.Min(r => r.Item2):0.00} to {plain.Max(r => r.Item2):0.00} by kind)");
        // layers of 9 blocks are thinner than a steep body is tall, so it loses rock twice, at its middle and block by block; the pick counts that once
        Check(mixed.Average(r => r.Item2) is > .8 and < 1.5 && mixed.All(r => r.Item2 is > .4 and < 2.5), $"where half of the depths is right, {mixed.Average(r => r.Item2):0.00} (from {mixed.MinBy(r => r.Item2)} to {mixed.MaxBy(r => r.Item2)})");
        var tin = Plain(new[] { Files.Kind("tin-veins") }, ManySpots());
        Check(Enumerable.Range(0, 20000).All(n => { double x = 200000 + n * 37, z = 300000 + n * 53; var r = tin.Reading(x, z, Ground.AllRight)[0]; return Math.Abs(r.Full - tin.Spots.MapAt(0, x, z)) < 1e-6 && r.Full is >= 0 and <= 1; }), "the pick's map is the one the ground is made from");
        Check(Enumerable.Range(0, 2000).All(n => tin.Reading(200000 + n * 37, 300000, new Ground { Right = (_, _, _, _) => false })[0] == (0, 0)), "and it reads nothing where no rock is right");

        // known places: full wherever the field has ore, nothing outside, and in sum what lies there
        var ratio = new ConcurrentBag<(string Kind, double Ratio)>(); var wrong = new ConcurrentBag<string>();
        Parallel.ForEach(Files.Kinds, kind =>
        {
            var g = TestWorld.Geometry(TestWorld.At100); var plan = OnePlace(new[] { kind }, g, 20, 20, 12, 2); var f = TestWorld.AllFields(plan, g, Ground.AllRight).Single(); double read = 0; long ore = 0;
            for (int cx = TestWorld.ChunkOf(f.X - f.Edge) - 1; cx <= TestWorld.ChunkOf(f.X + f.Edge) + 1; cx++)
                for (int cz = TestWorld.ChunkOf(f.Z - f.Edge) - 1; cz <= TestWorld.ChunkOf(f.Z + f.Edge) + 1; cz++)
                {
                    var here = plan.Reaching(cx, cz, Ground.AllRight); ore += TestWorld.OreIn(plan, cx, cz, Ground.AllRight, here)[0];
                    for (int i = 0; i < 64; i++)
                    {
                        int x = cx * 32 + i % 8 * 4 + 2, z = cz * 32 + i / 8 * 4 + 2; var (full, blocks) = plan.Reading(x, z, Ground.AllRight)[0]; read += blocks * 16;
                        bool has = here.Any(b => Enumerable.Range(b.Top, b.Bottom - b.Top + 1).Any(d => b.At(x, z, d) == RealOreBody.Part.Ore));
                        if (has && full != 1) wrong.Add($"{kind.Name} has ore where the pick reads {full}"); if (full != 0 && full != 1) wrong.Add($"{kind.Name} reads {full}");
                        if (full == 1 && Math.Sqrt((x - f.X) * (x - f.X) + (z - f.Z) * (z - f.Z)) > f.Edge + 1) wrong.Add($"{kind.Name} is full outside its field");
                    }
                }
            ratio.Add((kind.Name, read / ore));
        });
        Check(wrong.IsEmpty, "at a known place the pick is full wherever there is ore, and empty outside" + (wrong.IsEmpty ? "" : $" ({wrong.Count} not: {wrong.First()})"));
        Check(Math.Abs(ratio.Average(r => r.Ratio) - 1) < .1 && ratio.All(r => r.Ratio is > .5 and < 2.2), $"and reads {ratio.Average(r => r.Ratio):0.00} of its ore in sum (from {ratio.MinBy(r => r.Ratio)} to {ratio.MaxBy(r => r.Ratio)})");
    }

    /// <summary>Rocks Earth has blocks of its own for; the others are laid as the game's.</summary>
    static readonly HashSet<string> OwnRocks = new() { "gneiss", "schist", "gypsum", "dolostone", "quartzite" };
    /// <summary>The rock's name in a kind's hosts.</summary>
    static string BlockName(GeologyMaterial m) => (m.Asset != null && OwnRocks.Contains(m.Id) ? m.Asset : m.Vanilla).Replace("game:rock-", "");

    /// <summary>The regional rock of a real world, depth 0 at the top of the land.</summary>
    sealed class RealGround : IRockBelow
    {
        sealed class Column { public bool Land; public int Top; public int[] Bounds; public int Beds; public GeologyProfile Profile; }
        readonly TerrainModel model; readonly RockWorld rock; readonly bool[][] hosts;
        [ThreadStatic] static Column last; [ThreadStatic] static (RealGround, int, int) lastAt; [ThreadStatic] public static long Ticks;

        public RealGround(TerrainModel model, RockWorld rock, RealOreKind[] kinds)
        {
            this.model = model; this.rock = rock;
            var names = rock.Catalog.Materials.Select(BlockName).ToArray();
            hosts = kinds.Select(k => names.Select(n => k.Hosts.Contains(n)).ToArray()).ToArray();
        }
        Column At(double x, double z)
        {
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z); if (lastAt == (this, bx, bz)) return last;
            // as RealOreGround: whole blocks, and only the column asked last is kept
            Column c;
            {
                long from = Stopwatch.GetTimestamp(); var t = model.GetColumn(bx, bz); c = new Column { Land = !t.Gutter && t.Water == 0, Top = Math.Min(t.Top, t.IceBottom - 1) };
                var s = rock.Sample(bx, bz, out var geo);
                if (c.Land && s.HasRegionalBedrock) { c.Profile = s.Profile; c.Bounds = new int[BedLayout.MaxBeds]; c.Beds = rock.Beds.Column(s.Profile, c.Top, bx, bz, geo.Lat, geo.Lon, c.Bounds); }
                Ticks += Stopwatch.GetTimestamp() - from;
            }
            last = c; lastAt = (this, bx, bz); return c;
        }
        public bool IsLand(double x, double z) => At(x, z).Land;
        public bool IsRight(int kind, double x, double z, int depth)
        {
            var c = At(x, z); int y = c.Top - depth;
            return c.Profile != null && depth >= 0 && y >= 1 && hosts[kind][c.Profile.MaterialOf(rock.Beds.Bed(y, c.Top, c.Bounds, c.Beds, 0))];
        }
    }

    static void RealRock()
    {
        var catalog = FixtureValues.Catalogs(Files.Root).Find(c => c.Version == RegionalGeologyCatalog.RulesVersion);
        if (catalog == null) { Skip(12, "the real rock needs the 30\" rock set (EARTH_ROCK_SET, or ModData/earth/ground)"); return; }
        var data = EarthData.LoadFromFolder(Files.Root, true);
        foreach (string style in new[] { "earth", "earth-10" })
        {
            var sw = Stopwatch.StartNew(); string name = style == "earth" ? "1:100" : "1:10"; var f = new RealFixture { Name = "ores-" + style, Kind = "ores", Style = style, Seed = 1318, ContactWidth = 96 };
            var world = RealWorlds.NewParams(Files.Root, data, f); var model = RealWorlds.Model(world, data); var g = model.Geometry;
            var kinds = Files.Kinds; var ground = new RealGround(model, new RockWorld(catalog, model, f.Seed, f.ContactWidth), kinds);
            var plan = TestWorld.Plan(kinds, Files.Settings, Files.Levels, new RealOrePlaces(Files.PlacesText), g, f.Seed, Files.Directions);
            Info($"{name}: world and plan ready in {sw.Elapsed.TotalSeconds:0.0} s");

            // under the ice of Greenland and Antarctica: rock of its own, with ore in it (rules 2, geology rules 6)
            int iced = 0, bare = 0; long below = 0; var spots = new Random(22);
            while (iced < 60)
            {
                double lat = iced % 2 == 0 ? 66 + 14 * spots.NextDouble() : -88 + 18 * spots.NextDouble(), lon = iced % 2 == 0 ? -50 + 20 * spots.NextDouble() : 360 * spots.NextDouble() - 180;
                g.FromGeo(lat, lon, out double x, out double z); var column = model.GetColumn((int)x, (int)z);
                if (!Files.Levels.IsIceLand(lat, lon) || column.Water != 0 || column.Gutter || TerrainColumns.IceThickness(column) < 1) continue;
                iced++; if (!Enumerable.Range(0, kinds.Length).Any(k => ground.IsRight(k, x, z, 5))) bare++;
                int cx = TestWorld.ChunkOf(x), cz = TestWorld.ChunkOf(z); for (int i = 0; i < 16; i++) below += TestWorld.OreIn(plan, cx + i % 4, cz + i / 4, ground).Sum();
            }
            Check(bare <= 3 && below > 60 * 16 * 20, $"{name}: under the ice of Greenland and Antarctica the rock 5 blocks down can hold some ore at {iced - bare} of {iced} places, and a chunk there has {below / (iced * 16.0):0} blocks of ore");

            // islands whose rock nobody has mapped (tools/ore-maps/bare_islands.py): rock that can hold ore, and ore in it
            foreach (var (what, lat, lon) in new[] { ("Kerguelen", -49.35, 69.45), ("Socotra", 12.5, 53.9), ("Samoa", -13.6, -172.4), ("Tahiti", -17.65, -149.4) })
            {
                g.FromGeo(lat + .25, lon - .25, out double x0, out double z0); g.FromGeo(lat - .25, lon + .25, out double x1, out double z1); int land = 0, none = 0, right = 0; long found = 0;
                for (int i = 0; i < 400; i++)
                {
                    double x = x0 + (i % 20 + .5) / 20 * (x1 - x0), z = z0 + (i / 20 + .5) / 20 * (z1 - z0); if (!ground.IsLand(x, z)) continue;
                    land++; if (Enumerable.Range(0, kinds.Length).Any(k => ground.IsRight(k, x, z, 5) || ground.IsRight(k, x, z, 30))) right++;
                    long here = TestWorld.OreIn(plan, TestWorld.ChunkOf(x), TestWorld.ChunkOf(z), ground).Sum(); found += here; if (here == 0) none++;
                }
                Check(land > 20 && right > .95 * land && found > 5 * land, $"{name}: on {what} {right} of {land} places have rock that can hold ore, and a chunk has {found / (double)land:0} blocks of it ({none * 100 / land} % have none)");
            }

            // pieces of land of 16 by 16 chunks, made as a player walking there makes them
            const int Areas = 16, Wide = 16; var draw = new Random(21); var at = new List<(int X, int Z)>();
            while (at.Count < Areas) { g.FromGeo(Math.Asin(draw.NextDouble() * 1.8 - .85) * 180 / Math.PI, draw.NextDouble() * 350 - 175, out double x, out double z); if (Enumerable.Range(0, 9).All(i => ground.IsLand(x + i % 3 * 256, z + i / 3 * 256))) at.Add((TestWorld.ChunkOf(x), TestWorld.ChunkOf(z))); }
            var ore = new double[kinds.Length]; var read = new double[kinds.Length]; var ask = new ConcurrentBag<double>(); var columns = new ConcurrentBag<double>(); var lay = new ConcurrentBag<double>(); long bodies = 0; double ms = 1000.0 / Stopwatch.Frequency;
            Parallel.ForEach(at, new ParallelOptions { MaxDegreeOfParallelism = 8 }, a =>
            {
                for (int i = 0; i < Wide * Wide; i++)
                {
                    int cx = a.X + i % Wide, cz = a.Z + i / Wide; long before = RealGround.Ticks, t0 = Stopwatch.GetTimestamp();
                    var here = plan.Reaching(cx, cz, ground); long t1 = Stopwatch.GetTimestamp(), rock = RealGround.Ticks - before;
                    ask.Add((t1 - t0 - rock) * ms); columns.Add(rock * ms); Interlocked.Add(ref bodies, here.Count);
                    long blocks = 0; t0 = Stopwatch.GetTimestamp();
                    foreach (var b in here) for (int x = Math.Max(cx * 32, (int)(b.X - b.Reach)); x < Math.Min(cx * 32 + 32, b.X + b.Reach + 1); x++) for (int z = Math.Max(cz * 32, (int)(b.Z - b.Reach)); z < Math.Min(cz * 32 + 32, b.Z + b.Reach + 1); z++) for (int d = b.Top; d <= b.Bottom; d++) if (b.At(x, z, d) == RealOreBody.Part.Ore) blocks++;
                    lay.Add((Stopwatch.GetTimestamp() - t0) * ms);
                    var laid = TestWorld.OreIn(plan, cx, cz, ground, here);
                    var said = new double[kinds.Length]; foreach (var (u, v) in new[] { (4, 4), (12, 28), (20, 12), (28, 20) }) { var r = plan.Reading(cx * 32 + u, cz * 32 + v, ground); for (int k = 0; k < r.Length; k++) said[k] += r[k].Blocks * 256; }
                    lock (ore) for (int k = 0; k < ore.Length; k++) { ore[k] += laid[k]; read[k] += said[k]; }
                }
            });
            const double Chunks = Areas * Wide * Wide;
            static string Times(ConcurrentBag<double> t) { var s = t.OrderBy(v => v).ToArray(); return $"mean {s.Average():0.00}, half under {s[s.Length / 2]:0.00}, 99 % under {s[s.Length * 99 / 100]:0.0}, most {s[^1]:0.0} ms"; }
            Info($"{name}: {Chunks:N0} chunks of land, {bodies / Chunks:0.0} bodies a chunk, {ore.Sum() / Chunks:0} ore blocks a chunk found, {read.Sum() / Chunks:0} expected by the pick's rule");
            var top = Enumerable.Range(0, kinds.Length).Where(k => read[k] > 0 || ore[k] > 0).OrderByDescending(k => Math.Max(read[k], ore[k])).ToArray();
            Info($"{name}: by kind, found / expected a chunk: " + string.Join(", ", top.Take(14).Select(k => $"{kinds[k].Name} {ore[k] / Chunks:0.0}/{read[k] / Chunks:0.0}")));
            Info($"{name}: which bodies reach a chunk (RealOrePlan.Reaching, without the columns): {Times(ask)}");
            Info($"{name}: the columns of land and rock it asked for, made here by the terrain model: {Times(columns)}");
            Info($"{name}: the blocks of those bodies (RealOreBody.At): {Times(lay)}");
            Check(ore.Sum() / read.Sum() is > .4 and < 1.6, $"{name}: the ore found is {ore.Sum() / read.Sum():0.00} of what is expected");

            // known places in their own rock
            var listed = ListedPlaces(); var settings = JsonNode.Parse(Files.Settings); const int Places = 200;
            var some = Enumerable.Range(0, Places).Select(_ => listed[draw.Next(listed.Count)]).ToArray(); var got = new ConcurrentBag<(Listed Place, double Ratio, bool Sea, double Km)>();
            sw.Restart();
            Parallel.ForEach(some, p =>
            {
                var own = kinds.Select((k, i) => (k, i)).Where(k => p.Kinds.Contains(k.k.Name)).ToArray(); var one = OnePlace(own.Select(k => k.k), g, p.Lat, p.Lon, p.Km, p.Size, p.Name); var mine = new Ground { Land = ground.IsLand, Right = (k, x, z, d) => ground.IsRight(own[k].i, x, z, d) };
                var fields = TestWorld.AllFields(one, g, mine); g.FromGeo(p.Lat, p.Lon, out double px, out double pz); double far = 0, part = 0;
                foreach (var field in fields) { part += TestWorld.OreOf(one, field, mine) / FileAmount(settings, one.Kinds[field.Kind].Name, p.Size); var t = g.ToGeo(field.X, field.Z); far = Math.Max(far, TestWorld.Km(p.Lat, p.Lon, t.Lat, t.Lon)); }
                got.Add((p, part, !ground.IsLand(px, pz), far / p.Km));
            });
            var with = got.Where(r => r.Ratio > 0).Select(r => r.Ratio).OrderBy(r => r).ToArray(); var without = got.Where(r => r.Ratio == 0).ToArray();
            Info($"{name}: {Places} known places hold {got.Average(r => r.Ratio):0.00} of the settings' amount, {without.Length} have none ({string.Join(", ", without.Take(8).Select(r => r.Place.Group + " " + r.Place.Name + (r.Sea ? " (middle in water)" : "")))})");
            Info($"{name}: of those with ore, a tenth hold under {with[with.Length / 10]:0.00}, half under {with[with.Length / 2]:0.00}, nine tenths under {with[with.Length * 9 / 10]:0.00}; {got.Count(r => r.Km > 1.01)} lie outside the place's own radius ({sw.Elapsed.TotalSeconds:0.0} s)");
            Check(without.Length < .12 * Places && with.Average() is > .55 and < 1.2, $"{name}: known places have their ore in the real rock ({(double)without.Length / Places:P0} have none, the others hold {with.Average():0.00} on average)");

            // the chunk at a field's middle must know of it, wherever the rock has moved it
            int lost = 0; var fieldsHere = new ConcurrentBag<KnownFields.Field>(); var squares = Enumerable.Range(0, 400).Select(_ => listed[draw.Next(listed.Count)]).ToArray();
            Parallel.ForEach(squares, p => { g.FromGeo(p.Lat, p.Lon, out double x, out double z); double r = p.Km / 111 * g.BlocksPerDegreeZ; foreach (var field in plan.Fields.Near(x - 3 * r, z - r, x + 3 * r, z + r, ground, true)) if (field.Place.Name == p.Name) fieldsHere.Add(field); });
            var notFound = fieldsHere.Where(f => !plan.Fields.Near(f.X, f.Z, f.X, f.Z, ground, true).Any(o => o.Place == f.Place && o.Kind == f.Kind && o.X == f.X && o.Z == f.Z)).ToArray(); lost = notFound.Length;
            foreach (var field in notFound.Take(4)) Info($"{field.Place.Name} ({field.Place.Lat}, {field.Place.Lon}, {field.Place.Km} km), {kinds[field.Kind].Name}, lies at x {field.X:0}, z {field.Z:0}");
            Check(lost == 0 && fieldsHere.Count > 300, $"{name}: {fieldsHere.Count} fields are all found again from their own middle ({lost} not)");
        }
    }
}
