using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

// What one built EarthMap.dll costs without a server: loading its data, building a new world's terrain model, its columns
// chunk by chunk, and the memory it keeps, each part on its own line. Reads the DLL, so two builds are compared by running
// the bench once for each.
//
//   dotnet SpeedBench.dll <mod folder with EarthMap.dll and earthdata> <data store> [10|100] [load] [columns] [memory] [survey] [rivers] [squares] [hash]
//                         [at=<place,...>] [hold=<seconds before the columns, for a sampler to attach>] [chunks=<file>] [land=<file>] [walk=<players>] [cache=<folder>] [fields=<file>]
//                         [streams=<MB the streams layer may hold, for a proof that letting squares go changes nothing>]
//
// survey: single chunks spread evenly over the world's land and coasts: how long each takes, and the slowest places.
// squares: what laying out one square of streams costs, from the largest of the world down to common ones, and a hash of each.
// rivers: what the river network and the streams layer's squares hold, what each question a column asks of the network costs beside rivers, and a hash of all the answers.
// chunks: a hash of every column of 24,000 chunks, by place, into a file: two builds' files must be the same. Two thirds
//         lie in and around the areas put back to 1318, the rest all over the world.
// fields: a hash per column field of each chunk listed in the file (its first two numbers: the chunk), in the file's order.
// cache: a start that fills the model cache in the folder, then one that takes from it: how long each takes, the file's size,
//        and whether the two finished models hold the same values. The parts after it run on the second model.
// land: the soil class, open land and forest of the same 24,000 chunks, hashed into a file. Slow: half the processor for up to half an hour.
// walk: that many walkers at twelve places, as on a server: what soil, open land and terrain columns cost a chunk once they are under way.
// hash: one hash of every column the columns part builds, for an exact comparison of two builds.
static class SpeedBench
{
    static string modFolder, game;

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        modFolder = Path.GetFullPath(args[0]);
        game = Environment.GetEnvironmentVariable("VINTAGE_STORY");
        AssemblyLoadContext.Default.Resolving += (c, n) =>
        {
            foreach (string f in new[] { modFolder, game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") })
            {
                string p = Path.Combine(f, n.Name + ".dll");
                if (File.Exists(p)) return c.LoadFromAssemblyPath(p);
            }
            return null;
        };
        return Run(args[1], args.Length > 2 ? args[2] : "10", args.Skip(3).ToHashSet());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string store, string scale, HashSet<string> parts)
    {
        string at = Take(parts, "at="), hold = Take(parts, "hold="), chunks = Take(parts, "chunks="), cache = Take(parts, "cache="), fields = Take(parts, "fields="), streams = Take(parts, "streams="), land = Take(parts, "land="), walk = Take(parts, "walk=");
        if (parts.Count == 0 && chunks == null && cache == null && fields == null && land == null && walk == null) parts = new() { "load", "columns", "memory" };
        Console.WriteLine($"{typeof(TerrainModel).Assembly.Location}; 1:{scale}; {Environment.ProcessorCount} threads; server GC {GCSettings.IsServerGC}");
        var sources = new ProbeSources(modFolder, store);
        EarthData data = null;
        Timed("data files read and unpacked (with the probe's SHA-256)", () => data = sources.Data);
        if (parts.Contains("load"))
            for (int i = 0; i < 2; i++)
                Timed("data files read and unpacked, again, no SHA-256", () => EarthData.Load(n =>
                {
                    string a = Path.Combine(modFolder, "earthdata", n), b = Path.Combine(store, "data", n);
                    return File.Exists(a) ? File.OpenRead(a) : File.Exists(b) ? File.OpenRead(b) : null;
                }, true));
        EarthParams p = null;
        Timed("new world's params", () => p = NewParams(data, scale));
        DamRemovalData dams = null;
        RiverFlowData flow = null;
        Timed("dam file", () => dams = p.DamRules >= 1 ? sources.Dams(p) : null);
        Timed("river flow file", () => flow = p.FlowRules >= 1 ? sources.Flow(p) : null);
        TerrainModel model = null;
        if (cache != null) (model, p) = KeptStart(Path.GetFullPath(cache), () => NewParams(data, scale), data, dams, flow);
        else Timed("BuildModel (no model cache)", () => model = p.BuildModel(data, dams, null, flow));
        if (parts.Contains("load"))
            Timed("  of it: the river network", () => p.BuildRivers(data, model, p.RiverSource(data, dams, out _, out _, flow, out _, out _)));
        Timed("GLO-90 layers (lakes, rivers, streams)", () => EarthModelBuilder.Glo90(model, p, dams, flow, sources));
        if (streams != null && model.Streams != null)
            typeof(StreamLayer).GetField("TileBudgetBytes", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(model.Streams, (long)(double.Parse(streams) * 1048576));
        if (model.Streams != null) typeof(StreamLayer).GetMethod("LandSettled")?.Invoke(model.Streams, null); // (what a server's start does; older builds have none)
        Timed("ecology (zones, soils, wetlands, open land)", () => EarthModelBuilder.Ecology(model, p, sources));
        EarthModelBuilder.Seal(model, null);
        dams = null;
        model.Rivers?.ReleaseStartupData(); // as the game does once the world is up
        data.ReleaseRivers();
        if (hold != null) { Console.WriteLine("pid " + Environment.ProcessId); Thread.Sleep(int.Parse(hold) * 1000); }
        if (parts.Contains("rivers")) Rivers(model);
        if (parts.Contains("squares")) Squares(model);
        if (parts.Contains("columns") || parts.Contains("hash")) Columns(model, parts.Contains("hash"), Places.Where(q => at == null || at.Split(',').Contains(q.Name)).ToArray());
        if (chunks != null) Chunks(model, chunks);
        if (land != null) LandHashes(model, p, store, land);
        if (walk != null) Walk(model, p, store, int.Parse(walk));
        if (fields != null) FieldHashes(model, fields);
        if (streams != null && model.Streams != null) Held(model.Streams);
        if (parts.Contains("survey")) Survey(model);
        if (parts.Contains("memory")) Memory(model, data, sources);
        GC.KeepAlive(flow);
        return 0;
    }

    static (TerrainModel, EarthParams) KeptStart(string folder, Func<EarthParams> newParams, EarthData data, DamRemovalData dams, RiverFlowData flow)
    {
        byte[] inputs = System.Text.Encoding.UTF8.GetBytes("SpeedBench " + Environment.ProcessId);
        (TerrainModel Model, EarthParams Params) Start(string what)
        {
            var p = newParams();
            ModelCache kept = null;
            TerrainModel model = null;
            Timed(what + ": the cache file read", () => kept = ModelCache.Open(folder, inputs));
            Timed(what + ": BuildModel", () => model = p.BuildModel(data, dams, kept, flow));
            Console.WriteLine($"cache\tbuilt {string.Join(", ", kept.Built)}; reused {string.Join(", ", kept.Reused)}; {kept.Problem ?? "no problem"}");
            Timed(what + ": the cache file saved", () => { if (kept.Save() is string why) throw new IOException(why); });
            Console.WriteLine($"cache\t{new FileInfo(ModelCache.PathOf(folder, kept.Key)).Length / 1048576.0:0.0} MB");
            model.Rivers?.ReleaseStartupData();
            return (model, p);
        }
        var built = Start("a first start");
        data.ReleaseRivers();
        var reused = Start("a later start");
        var same = new Same("TileCache", "RiverNetwork.cacheOwner", "TerrainModel.<CacheId>k__BackingField");
        same.Compare(built, reused, "start");
        Console.WriteLine($"cache\t{same.Objects} objects compared; left out: {string.Join(", ", same.Skipped.Select(s => s.Key + " x" + s.Value))}");
        foreach (var d in same.Differences.OrderByDescending(d => d.Value).Take(40)) Console.WriteLine($"cache\tDIFFERENT {d.Value} x {d.Key}");
        if (same.Differences.Count == 0) Console.WriteLine("cache\tthe two models hold the same values");
        return reused;
    }

    static string Take(HashSet<string> parts, string key)
    {
        string s = parts.FirstOrDefault(p => p.StartsWith(key));
        if (s == null) return null;
        parts.Remove(s);
        return s[key.Length..];
    }

    static void Timed(string what, Action a)
    {
        long bytes = GC.GetTotalAllocatedBytes(true);
        var pause = GC.GetTotalPauseDuration();
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        a();
        double ms = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"time\t{ms:0}\tms\t{(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds:0}\tms cpu\t{(GC.GetTotalAllocatedBytes(true) - bytes) / 1048576.0:0}\tMB allocated\t{(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:0}\tms GC pause\t{what}");
    }

    static EarthParams NewParams(EarthData data, string scale)
    {
        var asm = typeof(TerrainModel).Assembly;
        var wc = new Vintagestory.API.Datastructures.TreeAttribute();
        string style = scale == "100" ? "earth" : "earth-" + scale;
        using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(modFolder, "worldconfig.json"))))
            foreach (var kv in doc.RootElement.GetProperty("playStyles").EnumerateArray().First(s => s.GetProperty("code").GetString() == style).GetProperty("worldConfig").EnumerateObject())
                switch (kv.Value.ValueKind)
                {
                    case System.Text.Json.JsonValueKind.True: case System.Text.Json.JsonValueKind.False: wc.SetBool(kv.Name, kv.Value.GetBoolean()); break;
                    case System.Text.Json.JsonValueKind.Number: wc.SetInt(kv.Name, kv.Value.GetInt32()); break;
                    default: wc.SetString(kv.Name, kv.Value.GetString()); break;
                }
        SpawnSearch.SizeFor(wc.GetString("earthSize", scale), out int width, out int length, out _);
        int height = WorldOptions.Height(wc, out _) is > 0 and int h ? h : 384;
        var t = asm.GetTypes().First(k => k.Name == "NewWorld");
        object w = Activator.CreateInstance(t);
        void Set(string f, object v) => t.GetField(f).SetValue(w, v);
        Set("MapSizeX", width); Set("MapSizeY", height); Set("SeaLevel", WorldOptions.Terrain(wc, height).SeaLevel(height, 165)); Set("Seed", 386217);
        Set("WorldConfig", wc); Set("HydrologyQuery", 3); Set("CwJumpInset", (width - 2 * length) / 2.0); Set("CwCircumference", 2.0 * length);
        Set("CwSeamHalfWidth", (width - 2 * length) / 2.0 + 672); Set("CwEquatorZ", length / 2.0); Set("CwPoleDistance", length / 2.0 - 48);
        Set("CwSeabedY", 70); Set("CylinderKeepsEarthSeam", (Func<bool>)(() => true));
        var log = DispatchProxy.Create<Vintagestory.API.Common.ILogger, QuietLog>();
        var build = asm.GetTypes().First(k => k.Name == "WorldParamsBuilder").GetMethod("Build", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        var a = new object[build.GetParameters().Length];
        a[0] = w; a[1] = new EarthMapConfig(); a[2] = data; a[3] = log;
        var p = (EarthParams)build.Invoke(null, a);
        if (a[^1] is string bad && bad.Length > 0) throw new InvalidOperationException("this build's defaults can't make terrain: " + bad);
        return p;
    }

    // ------------------------------------------------------------------ columns, as the terrain pass asks for them

    static readonly (string Name, double Lat, double Lon)[] Places =
    {
        ("Riga", 56.95, 24.10), ("Rotterdam", 51.95, 4.10), ("Matterhorn", 45.976, 7.658), ("Amazon mouth", -0.50, -50.50), ("Colorado", 36.10, -113.30),
        ("Karkheh", 31.50, 48.30), ("Sahara", 23.00, 10.00), ("Ganges delta", 22.00, 90.00), ("Stockholm", 59.30, 18.60), ("Lena", 64.00, 126.00),
        ("Open ocean", 0.00, -140.00), ("Kansas", 38.50, -98.50),
    };
    const int Side = 12;

    static void Columns(TerrainModel model, bool hash, (string Name, double Lat, double Lon)[] places)
    {
        var settler = Settler(model, out var settle, out int scratch);
        var ext = new TerrainModel.Column[scratch];
        var hasher = hash ? Hasher() : null;
        Console.WriteLine($"columns: {Side} x {Side} chunks at each place, settled as the terrain pass does, then the later passes' questions; one thread");
        double[] total = new double[3];
        for (int round = 0; round < (hash ? 1 : 2); round++) // the first round warms the code up
            foreach (var (name, lat, lon) in places)
            {
                model.Geometry.FromGeo(lat, lon, out double x, out double z);
                int cx0 = ((int)x >> 5) + round * Side, cz0 = (int)z >> 5, n = Side * Side;
                model.GetColumn(cx0 * 32, cz0 * 32); // the tile's own load apart
                long alloc = GC.GetAllocatedBytesForCurrentThread();
                ulong h = 14695981039346656037UL;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < n; i++)
                {
                    settle(cx0 + i % Side, cz0 + i / Side, ext);
                    if (hash) for (int k = 0; k < ext.Length; k++) h = hasher(ref ext[k], h);
                }
                double terrain = sw.Elapsed.TotalMilliseconds / n;
                long terrainBytes = (GC.GetAllocatedBytesForCurrentThread() - alloc) / n;
                sw.Restart();
                int sink = 0;
                for (int i = 0; i < n; i++)
                {
                    int bx = (cx0 + i % Side) << 5, bz = (cz0 + i / Side) << 5;
                    for (int k = 0; k < 1024; k += 4) sink += ColumnStore.At(model, bx + (k & 31), bz + (k >> 5)).Top;
                }
                double store = sw.Elapsed.TotalMilliseconds / n;
                sw.Restart();
                long alloc2 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < n; i++)
                {
                    int bx = (cx0 + i % Side) << 5, bz = (cz0 + i / Side) << 5;
                    for (int k = 0; k < 64; k++)
                    {
                        double qx = bx + (k & 7) * 4, qz = bz + (k >> 3) * 4;
                        sink += model.ClimatePixel(qx, qz, 0, 1, 1) + model.ForestMapValue(qx, qz, 128) + (model.OpenLand != null ? model.OpenLand.ClassOf(qx, qz) : 0);
                        if (hash) h = (h ^ (uint)(model.ClimatePixel(qx, qz, 0, 1, 1) * 31 + model.ForestMapValue(qx, qz, 128))) * 1099511628211UL;
                    }
                }
                double ecology = sw.Elapsed.TotalMilliseconds / n;
                long ecologyBytes = (GC.GetAllocatedBytesForCurrentThread() - alloc2) / n;
                if (round == 0 && !hash) continue;
                total[0] += terrain; total[1] += store; total[2] += ecology;
                Console.WriteLine($"chunk\t{terrain:0.00}\tms terrain\t{terrainBytes / 1024}\tkB\t{store:0.000}\tms 256 stored reads\t{ecology:0.00}\tms climate, forest, open land at 64 points\t{ecologyBytes / 1024}\tkB\t{name}{(hash ? "\t" + h.ToString("X16") : "")}{(sink == 1 ? " " : "")}");
            }
        Console.WriteLine($"chunk\t{total[0] / places.Length:0.00}\tms terrain\t\t\t{total[1] / places.Length:0.000}\tms 256 stored reads\t{total[2] / places.Length:0.00}\tms climate, forest, open land\t\t\tmean of the places");
    }

    // ------------------------------------------------------------------ the river network's own questions

    static void Rivers(TerrainModel model)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var net = model.Rivers;
        long kept = (long)typeof(RiverNetwork).GetMethod("KeptBytes", any).Invoke(net, null);
        Console.WriteLine($"rivers\t{net.SegmentCount:N0} pieces, {kept / 1048576.0:0.0} MB, {(double)kept / net.SegmentCount:0.0} bytes a piece with all that goes with it");

        // chunks on rivers all over the world: every so many reaches, where its middle piece begins
        const int Chunks = 400, Rounds = 60; // (the best of many: other work on the PC only ever adds)
        var at = new List<(int X, int Z)>();
        for (int k = 0; k < Chunks; k++)
        {
            var points = new List<(double X, double Z)>();
            net.ReachPoints((int)((k + 0.5) * net.ReachCount / Chunks), (x, z) => points.Add((x, z)));
            if (points.Count > 0) at.Add(((int)Math.Floor(points[points.Count / 2].X / 32) * 32, (int)Math.Floor(points[points.Count / 2].Z / 32) * 32));
        }
        var priority = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        ulong hash = 14695981039346656037UL;
        void Add(double v) => hash = (hash ^ BitConverter.DoubleToUInt64Bits(v)) * 1099511628211UL;
        void AddHit(bool found, in RiverNetwork.Hit h)
        {
            if (!found) { Add(-1); return; }
            Add(h.Dist); Add(h.Q); Add(h.DirX); Add(h.DirZ); Add(h.WaterTop); Add(h.Ramp); Add(h.Rapid ? 1 : 0); Add(h.Mouth ? 1 : 0); Add(h.Beyond); Add(h.Chute ? 1 : 0); Add(h.Lip ? 1 : 0); Add(h.Shoal); Add(h.PlungeDepth); Add(h.ChuteShoal);
            Add(h.Reach); Add(h.Along); Add(h.CentreX); Add(h.CentreZ); Add(h.StartTop); Add(h.EndTop); Add(h.HalfWidth); Add(h.Depth); Add(h.BankWidth); Add(h.ValleyWidth); Add(h.MaskHalfWidth); Add(h.Masked ? 1 : 0);
        }
        void Ask(string what, int step, Action<double, double> ask)
        {
            double best = double.MaxValue;
            for (int round = 0; round < Rounds; round++)
            {
                hash = 14695981039346656037UL;
                long asked = 0, t = Stopwatch.GetTimestamp();
                foreach (var (x0, z0) in at)
                    for (int i = 0; i < 1024; i += step) { ask(x0 + (i & 31), z0 + (i >> 5)); asked++; }
                best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalNanoseconds / asked);
            }
            Console.WriteLine($"rivers\t{best:0}\tns\t{what}\t{hash:X16}");
        }
        Ask("the river at a column (Nearest)", 1, (x, z) => AddHit(net.Nearest(x, z, out var h), in h));
        Ask("the river at one column a chunk (a cell first asked)", 1024, (x, z) => AddHit(net.Nearest(x, z, out var h), in h));
        Ask("the course within 64 blocks (NearestCourse)", 32, (x, z) => AddHit(net.NearestCourse(x, z, 64, out var h), in h));
        Ask("the way to water within 64 blocks (DistanceToWater)", 32, (x, z) => Add(net.DistanceToWater(x, z, 64)));
        Ask("the depth of the courses within 64 blocks (DepthNear)", 32, (x, z) => Add(net.DepthNear(x, z, 64, 3)));
        Ask("the widest course within 64 blocks (MaxNear)", 32, (x, z) => Add(net.MaxNear(x, z, 64, h => h.HalfWidth, -1)));

        Thread.CurrentThread.Priority = priority;

        if (model.Streams == null) return;
        // the squares of the streams layer under points spread evenly over the world, all held at once
        const int Points = 1200;
        typeof(StreamLayer).GetField("TileBudgetBytes", any).SetValue(model.Streams, long.MaxValue);
        Parallel.For(0, Points, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3) }, i =>
        {
            using var fetch = FineElevation.Generating();
            double lat = Math.Asin(1 - 2 * (i + 0.5) / Points) * 180 / Math.PI, lon = (i * 137.50776405003785) % 360 - 180;
            model.Geometry.FromGeo(lat, lon, out double x, out double z);
            model.GetColumn(x, z);
        });
        Console.WriteLine($"rivers\t{model.Streams.TilesHeld} squares of streams, {model.Streams.HeldBytes / 1024.0 / model.Streams.TilesHeld:0} kB each on average, {model.Streams.BuildMs / model.Streams.TilesBuilt:0} ms to lay out");
    }

    static void Squares(TerrainModel model)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const int Rounds = 4;
        var layer = model.Streams;
        var build = typeof(StreamLayer).GetMethod("BuildDetached", any).CreateDelegate<Func<int, RiverNetwork>>(layer);
        var write = typeof(RiverNetwork).GetMethod("Write", any, new[] { typeof(BinaryWriter) });
        var tiles = Enumerable.Range(0, layer.Data.TilesX * layer.Data.TilesY).AsParallel()
            .Select(t => (Tile: t, Points: layer.Data.Decode(t).Systems.Sum(s => s.Reaches.Sum(r => (long)r.Lon.Length)))).Where(t => t.Points > 0).OrderByDescending(t => t.Points).ThenBy(t => t.Tile).ToArray();
        using var fetch = FineElevation.Generating();
        foreach (var (what, from) in new[] { ("largest", 0.0), ("1 in 100", 0.01), ("1 in 10", 0.1), ("middle", 0.5) })
        {
            double total = 0;
            long pieces = 0;
            const int Count = 8;
            using var bytes = new MemoryStream();
            foreach (var (tile, _) in tiles.Skip((int)(from * tiles.Length)).Take(Count))
            {
                double best = double.MaxValue;
                RiverNetwork net = null;
                for (int round = 0; round < Rounds; round++)
                {
                    long t = Stopwatch.GetTimestamp();
                    net = build(tile);
                    best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                }
                total += best;
                if (net == null) continue;
                pieces += net.SegmentCount;
                using var w = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true);
                write.Invoke(net, new object[] { w });
            }
            Console.WriteLine($"squares\t{total / Count:0}\tms a square\t{pieces / Count:N0} pieces\t{what} of {tiles.Length:N0}\t{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.ToArray()))[..16]}");
        }
    }

    // (a method of its own: a build from before the budget has no TilesHeld, and the others must still run on it)
    static void Held(StreamLayer layer)
        => Console.WriteLine($"streams\t{layer.TilesBuilt} squares built, {layer.TilesHeld} held, {layer.HeldBytes / 1048576.0:0.0} MB");

    /// <summary>The terrain work of single chunks over the whole world (Fibonacci points, open sea left out), on all cores.</summary>
    static void Survey(TerrainModel model)
    {
        const int Points = 60000;
        var found = new System.Collections.Concurrent.ConcurrentBag<(double Ms, double Lat, double Lon, int Water)>();
        Parallel.For(0, Points, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3) },
            () => { var s = Settler(model, out var settle, out int n); return (settle, new TerrainModel.Column[n]); },
            (i, _, mine) =>
            {
                double lat = Math.Asin(1 - 2 * (i + 0.5) / Points) * 180 / Math.PI, lon = (i * 137.50776405003785) % 360 - 180;
                model.Geometry.FromGeo(lat, lon, out double x, out double z);
                int cx = (int)x >> 5, cz = (int)z >> 5, sea = 0;
                for (int k = 0; k < 9; k++) if (model.GetColumn(cx * 32 + k % 3 * 15, cz * 32 + k / 3 * 15).Water == 1 /* the sea */) sea++;
                if (sea == 9) return mine;
                long t = Stopwatch.GetTimestamp();
                mine.settle(cx, cz, mine.Item2);
                found.Add((Stopwatch.GetElapsedTime(t).TotalMilliseconds, lat, lon, sea));
                return mine;
            }, _ => { });
        var ms = found.OrderBy(f => f.Ms).ToArray();
        double all = ms.Sum(f => f.Ms);
        Console.WriteLine($"survey\t{ms.Length} chunks with land; mean {all / ms.Length:0.00} ms, median {ms[ms.Length / 2].Ms:0.00}, 90 % {ms[ms.Length * 9 / 10].Ms:0.00}, 99 % {ms[ms.Length * 99 / 100].Ms:0.00}, 99.9 % {ms[(int)(ms.Length * 0.999)].Ms:0.00}, worst {ms[^1].Ms:0.00}");
        if (model.Streams != null) Console.WriteLine($"survey\tstreams built for {model.Streams.TilesBuilt} squares, {model.Streams.ReachesBuilt} reaches, {model.Streams.BuildMs / Math.Max(1, model.Streams.TilesBuilt):0} ms each");
        foreach (int cut in new[] { 5, 10, 20, 50, 100 }) Console.WriteLine($"survey\tover {cut} ms: {100.0 * ms.Count(f => f.Ms > cut) / ms.Length:0.00} % of the chunks, {100 * ms.Where(f => f.Ms > cut).Sum(f => f.Ms) / all:0} % of the time");
        foreach (var w in ms.Reverse().Take(40)) Console.WriteLine($"slow\t{w.Ms:0.0}\tms\t{w.Lat:0.00}\t{w.Lon:0.00}\t{w.Water} of 9 sea");
    }

    /// <summary>The compared chunks: two thirds round the areas of 1318, the rest a dozen neighbours at random places of the whole world.</summary>
    static (int X, int Z)[] ComparedChunks(TerrainModel model)
    {
        const int Total = 24000;
        var random = new Random(1318);
        var places = new HashSet<(int X, int Z)>();
        void Add(double lat, double lon)
        {
            model.Geometry.FromGeo(lat, lon, out double x, out double z);
            places.Add(((int)Math.Floor(x / 32), (int)Math.Floor(z / 32)));
        }
        var works = model.Works?.Data;
        if (works != null)
        {
            // tile by tile: places picked all over would decode a tile each
            var tiles = Enumerable.Range(0, works.TilesX * works.TilesY).Where(k => works.State(k) == LakeOutlineData.HasLakes).ToArray();
            const int TriesPerTile = 2000;
            int most = Total * 2 / 3, perTile = most / Math.Max(1, tiles.Length) + 1;
            foreach (int k in tiles) for (int tries = 0, end = Math.Min(most, places.Count + perTile); places.Count < end && tries < TriesPerTile; tries++)
            {
                double lat = (k / works.TilesX + random.NextDouble()) * works.TileDeg - 90, lon = (k % works.TilesX + random.NextDouble()) * works.TileDeg - 180;
                var h = model.Works.At(lat, lon);
                if (h.Inside || h.Dist < model.Works.Reach) Add(lat, lon);
            }
        }
        Console.WriteLine($"chunks\t{places.Count} around the areas of 1318");
        while (places.Count < Total)
        {
            // a dozen neighbours at each place: a new square's streams take far longer than its chunks
            double lat = Math.Asin(2 * random.NextDouble() - 1) * 180 / Math.PI, lon = random.NextDouble() * 360 - 180;
            for (int k = 0; k < 12; k++) Add(lat + k / 4 * 32 / model.Geometry.BlocksPerDegreeZ, lon + k % 4 * 32 / model.Geometry.BlocksPerDegreeX);
        }
        return places.ToArray();
    }

    /// <summary>The hashes of settled chunks, on all cores in any order (each is a function of its place alone).</summary>
    static void Chunks(TerrainModel model, string file)
    {
        var order = ComparedChunks(model);
        var lines = new string[order.Length];
        var hasher = Hasher();
        var clock = Stopwatch.StartNew();
        long work = 0;
        Parallel.For(0, order.Length, () => { var s = Settler(model, out var settle, out int n); return (settle, new TerrainModel.Column[n]); },
            (i, _, mine) =>
            {
                long t = Stopwatch.GetTimestamp();
                Array.Clear(mine.Item2); // its margin is only filled near rivers, and would keep the chunk before's
                mine.settle(order[i].X, order[i].Z, mine.Item2);
                Interlocked.Add(ref work, Stopwatch.GetTimestamp() - t);
                ulong h = 14695981039346656037UL;
                for (int k = 0; k < mine.Item2.Length; k++) h = hasher(ref mine.Item2[k], h);
                lines[i] = $"{order[i].X}\t{order[i].Z}\t{h:X16}";
                return mine;
            }, _ => { });
        File.WriteAllLines(file, lines);
        Console.WriteLine($"chunks\t{order.Length} hashed in {clock.Elapsed.TotalSeconds:0} s, {work * 1000.0 / Stopwatch.Frequency / order.Length:0.0} ms each on its thread");
    }

    static readonly (string Name, double Lat, double Lon)[] WalkersAt =
    {
        ("Amazon", -3.1, -60.0), ("Steppe", 47.9, 67.0), ("Alps", 46.6, 8.6), ("Riga", 57.0, 24.1), ("Lisbon", 38.7, -9.1), ("Congo", 0.5, 25.0),
        ("Mongolia", 47.5, 106.9), ("Bergen", 60.4, 5.3), ("Himalaya", 27.7, 85.3), ("Gotland", 57.6, 18.3), ("Nile", 30.0, 31.2), ("Mississippi", 35.0, -90.0),
    };

    /// <summary>
    /// Walkers spread as on a server: shared out over twelve places, two degrees apart at each, all going east with the land 8 chunks
    /// round them made, one new row of 17 chunks each in turn. One thread. What the soil, the open land and the terrain's columns
    /// cost a chunk once the first rows are made, and the memory held at the end.
    /// </summary>
    static void Walk(TerrainModel model, EarthParams p, string store, int players)
    {
        const int Radius = 8, First = 5, Rows = 40, Behind = 2;
        var soil = SoilMaps(p, store);
        var at = new (int X, int Z)[players];
        for (int w = 0; w < players; w++)
        {
            var place = WalkersAt[w % WalkersAt.Length];
            model.Geometry.FromGeo(place.Lat + w / WalkersAt.Length * 2 - 2, place.Lon + w / WalkersAt.Length * 2 - 2, out double x, out double z);
            at[w] = ((int)x >> 5, (int)z >> 5);
        }
        // as the thread that makes the terrain: only such a thread fills the column store
        using var fetch = FineElevation.Generating();
        double columns = 0, soils = 0, open = 0, again = 0; int made = 0, sink = 0; long bytes = 0;
        for (int row = 0; row < First + Rows; row++)
        {
            if (row == First) { columns = soils = open = again = 0; made = 0; bytes = GC.GetAllocatedBytesForCurrentThread(); }
            foreach (var (cx, cz) in at)
                for (int k = -Radius; k <= Radius; k++)
                {
                    int x0 = (cx + row) * 32, z0 = (cz + k) * 32;
                    long t0 = Stopwatch.GetTimestamp();
                    sink += ColumnStore.At(model, x0, z0).Top;
                    long t1 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 1024; i++) { var g = model.TerrainGeoAt(x0 + (i & 31), z0 + (i >> 5)); if (soil.ClassAt(g.Lat, g.Lon) != null) sink++; }
                    long t2 = Stopwatch.GetTimestamp();
                    if (model.OpenLand != null) for (int i = 0; i < 64; i++) sink += model.OpenLand.ClassOf(x0 + (i & 7) * 4, z0 + (i >> 3) * 4);
                    long t3 = Stopwatch.GetTimestamp();
                    // a later pass, a few rows behind the terrain's
                    if (row >= Behind) for (int i = 0; i < 1024; i += 4) sink += ColumnStore.Near(model, x0 - Behind * 32 + (i & 31), z0 + (i >> 5)).Top;
                    columns += t1 - t0; soils += t2 - t1; open += t3 - t2; again += Stopwatch.GetTimestamp() - t3; made++;
                }
        }
        double per = 1000.0 / Stopwatch.Frequency / made;
        Console.WriteLine($"walk\t{players} players, {made} chunks\t{columns * per:0.00}\tms columns\t{soils * per:0.00}\tms soil class\t{open * per:0.00}\tms open land\t{again * per:0.00}\tms 256 columns read again\t{(GC.GetAllocatedBytesForCurrentThread() - bytes) / made / 1024}\tkB a chunk{(sink == 1 ? " " : "")}");
        Console.WriteLine($"walk\t{GC.GetTotalMemory(true) / 1048576.0:0} MB live after it");
        GC.KeepAlive(soil);
        Console.WriteLine("walk\tcolumn store: " + ColumnStore.Of(model)?.Report());
        // every column still kept, against the model's own now
        int held = 0, wrong = 0;
        for (int row = 0; row < First + Rows; row++)
            foreach (var (cx, cz) in at)
                for (int k = -Radius; k <= Radius; k++)
                {
                    int x0 = (cx + row) * 32, z0 = (cz + k) * 32;
                    if (!ColumnStore.Of(model).Holds(x0, z0)) continue;
                    held++;
                    for (int i = 0; i < 1024; i++)
                    {
                        var kept = ColumnStore.Near(model, x0 + (i & 31), z0 + (i >> 5));
                        var fresh = model.GetColumn(x0 + (i & 31), z0 + (i >> 5));
                        if (!MemoryMarshal.AsBytes(new ReadOnlySpan<TerrainModel.Column>(in kept)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<TerrainModel.Column>(in fresh)))) wrong++;
                    }
                }
        Console.WriteLine($"walk\t{held} kept chunks read again beside the model: {wrong} of {held * 1024} columns differ");
    }

    /// <summary>For each compared chunk: its soil class and dunes at every column, and its open land, forest, trees kept and shrubs at 64 points,
    /// hashed apart. The open land works out wide squares, so a chunk costs far more here than in <see cref="Chunks"/>.</summary>
    static void LandHashes(TerrainModel model, EarthParams p, string store, string file)
    {
        var soil = SoilMaps(p, store);
        var order = ComparedChunks(model);
        var lines = new string[order.Length];
        var clock = Stopwatch.StartNew();
        static ulong Add(ulong h, ulong v) => (h ^ v) * 1099511628211UL;
        static ulong Text(string s) { ulong h = 14695981039346656037UL; foreach (char c in s ?? "none") h = Add(h, c); return h; }
        Parallel.For(0, order.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            int x0 = order[i].X * 32, z0 = order[i].Z * 32;
            ulong soils = 14695981039346656037UL, open = soils, forest = soils;
            for (int k = 0; k < 1024; k++)
            {
                var g = model.TerrainGeoAt(x0 + (k & 31), z0 + (k >> 5));
                if (g.InGutter || g.BeyondPole) continue;
                soils = Add(Add(soils, Text(soil.ClassAt(g.Lat, g.Lon))), soil.DuneAt(g.Lat, g.Lon) ? 1UL : 2UL);
            }
            for (int k = 0; k < 64; k++)
            {
                double x = x0 + (k & 7) * 4, z = z0 + (k >> 3) * 4;
                if (model.OpenLand != null) open = Add(open, (ulong)model.OpenLand.ClassOf(x, z));
                forest = Add(Add(forest, (ulong)model.ForestMapValue(x, z, 128)), BitConverter.DoubleToUInt64Bits(model.ForestPotential(x, z)));
                forest = Add(Add(forest, BitConverter.DoubleToUInt64Bits(model.TreeKeep(x, z))), BitConverter.DoubleToUInt64Bits(model.ShrubPotential(x, z)));
            }
            lines[i] = $"{order[i].X}\t{order[i].Z}\t{soils:X16}\t{open:X16}\t{forest:X16}";
        });
        File.WriteAllLines(file, lines);
        Console.WriteLine($"land\t{order.Length} chunks' soil, open land and forest hashed in {clock.Elapsed.TotalSeconds:0} s; soil maps missing: {soil.MissingTiles.Count}");
    }

    static Topsoil SoilMaps(EarthParams p, string store)
        => Topsoil.Load(File.ReadAllText(Path.Combine(modFolder, "assets", "earth", Topsoil.RulesAsset.Split(':')[1])),
            asset => { string f = Path.Combine(store, "data", Path.GetFileName(asset)); return File.Exists(f) ? File.ReadAllBytes(f) : null; }, p.NoiseSeed,
            file => new[] { Path.Combine(store, file), Path.Combine(store, "ground", Path.GetFileName(file)) }.FirstOrDefault(File.Exists));

    static void FieldHashes(TerrainModel model, string file)
    {
        var settler = Settler(model, out var settle, out int n);
        var own = typeof(TerrainModel.Column).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var columns = new TerrainModel.Column[n];
        var hasher = Hasher();
        static ulong Bits(object v) => v is double d ? BitConverter.DoubleToUInt64Bits(d) : v is float f ? BitConverter.SingleToUInt32Bits(f) : (ulong)v.GetHashCode();
        foreach (string line in File.ReadLines(file))
        {
            var p = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int cx = int.Parse(p[0]), cz = int.Parse(p[1]);
            Array.Clear(columns);
            settle(cx, cz, columns);
            var g = model.Geometry.ToGeo(cx * 32 + 16, cz * 32 + 16);
            ulong all = 14695981039346656037UL;
            for (int k = 0; k < n; k++) all = hasher(ref columns[k], all);
            Console.WriteLine($"fields\t{cx}\t{cz}\t{g.Lat:0.000}\t{g.Lon:0.000}\tall={all:X16}\t" + string.Join("\t", own.Select(f =>
            {
                ulong h = 14695981039346656037UL;
                foreach (var c in columns) h = (h ^ Bits(f.GetValue(c))) * 1099511628211UL;
                return $"{f.Name}={h:X16}";
            })));
        }
        GC.KeepAlive(settler);
    }

    static object Settler(TerrainModel model, out Action<int, int, TerrainModel.Column[]> settle, out int scratch)
    {
        var t = typeof(TerrainModel).Assembly.GetTypes().First(k => k.Name == "ChunkSettler");
        var ctor = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)[0];
        var ps = ctor.GetParameters();
        Func<double, double, TerrainModel.Column> at = (x, z) => ColumnStore.At(model, x, z), near = (x, z) => ColumnStore.Near(model, x, z);
        Func<double, double, EarthGeometry.GeoPos> geo = model.TerrainGeoAt;
        Func<double, double, double> temperature = (lat, lon) => { model.ClimateAt(lat, lon, out double c, out _, out _); return c; };
        object As(Delegate d, Type want) => want.IsInstanceOfType(d) ? d : Delegate.CreateDelegate(want, d.Target, d.Method);
        object s = ctor.Invoke(new object[] { model.Rivers != null, model.Rivers?.PoolLayout >= 11, As(at, ps[2].ParameterType), As(near, ps[3].ParameterType), As(geo, ps[4].ParameterType), As(temperature, ps[5].ParameterType) });
        settle = t.GetMethod("Settle").CreateDelegate<Action<int, int, TerrainModel.Column[]>>(s);
        scratch = ((TerrainModel.Column[])t.GetMethod("NewScratch").Invoke(s, null)).Length;
        return s;
    }

    delegate ulong ColumnHash(ref TerrainModel.Column c, ulong h);

    /// <summary>FNV-1a over every field's bits, field by field (a struct's padding is not its value).</summary>
    static ColumnHash Hasher()
    {
        var c = Expression.Parameter(typeof(TerrainModel.Column).MakeByRefType());
        var h = Expression.Parameter(typeof(ulong));
        var body = new List<Expression>();
        foreach (var f in typeof(TerrainModel.Column).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            Expression v = Expression.Field(c, f);
            if (f.FieldType == typeof(double)) v = Expression.Call(typeof(BitConverter), nameof(BitConverter.DoubleToUInt64Bits), null, v);
            else if (f.FieldType == typeof(float)) v = Expression.Convert(Expression.Call(typeof(BitConverter), nameof(BitConverter.SingleToUInt32Bits), null, v), typeof(ulong));
            else if (f.FieldType == typeof(bool)) v = Expression.Condition(v, Expression.Constant(1UL), Expression.Constant(0UL));
            else v = Expression.Convert(v, typeof(ulong));
            body.Add(Expression.Assign(h, Expression.Multiply(Expression.ExclusiveOr(h, v), Expression.Constant(1099511628211UL))));
        }
        body.Add(h);
        return Expression.Lambda<ColumnHash>(Expression.Block(body), c, h).Compile();
    }

    // ------------------------------------------------------------------ memory, by the part that keeps it

    static void Memory(TerrainModel model, EarthData data, ProbeSources sources)
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        Console.WriteLine($"memory\t{GC.GetTotalMemory(true) / 1048576.0:0.0}\tMB\tlive after a full collection");
        var rows = new List<(double Mb, string Name)>();
        // the model's parts first, the data files' own objects last: what a layer shares with a data file counts for the file
        var walk = new Retained();
        var types = new Dictionary<Type, long>();
        Fields(data.Dataset, "data.", walk, rows, types, null);
        Fields(data, "data view.", walk, rows, types, data.Dataset);
        Fields(model, "model.", walk, rows, types, data);
        rows.Add((walk.Of(model, types) / 1048576.0, "model, the rest"));
        walk.Delegates = true;
        rows.Add((walk.Held(types) / 1048576.0, "reached only through callbacks (with the bench's own sources)"));
        foreach (var (mb, name) in rows.Where(r => r.Mb >= 0.5).OrderByDescending(r => r.Mb)) Console.WriteLine($"keeps\t{mb:0.0}\tMB\t{name}");
        Console.WriteLine($"keeps\t{rows.Sum(r => r.Mb):0.0}\tMB\tall of these");
        foreach (var kv in types.OrderByDescending(k => k.Value).Take(25)) Console.WriteLine($"type\t{kv.Value / 1048576.0:0.0}\tMB\t{Name(kv.Key)}");
    }

    static string Name(Type t) => t.IsArray ? Name(t.GetElementType()) + "[]" : t.IsGenericType ? t.Name + "<" + string.Join(",", t.GetGenericArguments().Select(Name)) + ">" : t.DeclaringType != null ? t.DeclaringType.Name + "." + t.Name : t.Name;

    static void Fields(object o, string prefix, Retained walk, List<(double, string)> rows, Dictionary<Type, long> types, object not)
    {
        foreach (var f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (f.FieldType.IsPrimitive || typeof(Delegate).IsAssignableFrom(f.FieldType)) continue;
            object v = f.GetValue(o);
            if (v == null || ReferenceEquals(v, not)) continue;
            string name = f.Name.StartsWith('<') ? f.Name[1..f.Name.IndexOf('>')] : f.Name;
            rows.Add((walk.Of(v, types) / 1048576.0, prefix + name + " (" + Name(v.GetType()) + ")"));
        }
    }
}

/// <summary>An ILogger that says nothing.</summary>
public class QuietLog : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
        => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
}
