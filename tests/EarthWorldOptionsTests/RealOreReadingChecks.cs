using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;

/// <summary>(EA-0414) All real ores of a place in one question, on the real terrain with Earth's own files: for places over the whole world the
/// same numbers, bit for bit, as the pick gets for one ore after another and as the plan's own reading, also from several threads at once.</summary>
static class RealOreReadingChecks
{
    const int Places = 3000, Threads = 8;
    readonly record struct Said(long Ppt, long Factor);

    /// <param name="make">A new world of the same ores each time, with nothing looked up in it yet.</param>
    public static void Run(TerrainModel model, System.Func<RealOreWorld> make, int floor, Action<bool, string> check)
    {
        RealOreReader Reader(RealOreWorld world) => new(world.Plan, world.Ground, (_, _) => floor);
        RealOreWorld oneByOne = make(), together = make(), threaded = make(), plain = make();
        string[] codes = plain.Plan.Kinds.Select(k => k.Name).ToArray();
        var places = OverTheWorld(model, plain.Plan);

        // the plan's own reading, the pick's question for one kind after another, and the one question for all
        var right = places.Select(pos =>
        {
            var read = plain.Plan.Reading(pos.X + .5, pos.Z + .5, plain.Ground, plain.Ground.DepthOfFloor(pos.X, pos.Z, floor));
            return read.Select(r => Bits(1000 * r.Blocks / Math.Max(1, pos.Y), r.Full)).ToArray();
        }).ToArray();
        var pick = Generators(Reader(oneByOne), codes.Length); var order = new Random(414);
        int singleWrong = 0, allWrong = 0, ore = 0, known = 0;
        for (int p = 0; p < places.Length; p++)
            foreach (int k in Enumerable.Range(0, codes.Length).OrderBy(_ => order.Next()))
            {
                pick[k].GetPropickReading(places[p], 0, null, out double ppt, out double factor);
                if (Bits(ppt, factor) != right[p][k]) singleWrong++;
                if (ppt > 0) { ore++; if (factor >= 1) known++; }
            }
        ulong sum = 14695981039346656037;
        foreach (var said in right) foreach (var (ppt, factor) in said) { sum = (sum ^ (ulong)ppt) * 1099511628211; sum = (sum ^ (ulong)factor) * 1099511628211; }
        var reader = Reader(together);
        for (int p = 0; p < places.Length; p++) allWrong += Wrong(reader, places[p], codes, right[p]);
        check(places.Length == Places && singleWrong == 0 && allWrong == 0 && ore > Places && known > 100,
            $"real ores: at {places.Length:N0} places over the world all {codes.Length} kinds in one question read as one after another ({allWrong} and {singleWrong} of {places.Length * codes.Length:N0} differ; {ore:N0} of them hold ore, {known:N0} in full; checksum {sum:x16})");

        // threads that share one reader, each in an order of its own: some ask for all kinds, some kind by kind, and turn to another place between two kinds
        var shared = Reader(threaded); var sharedPick = Generators(shared, codes.Length); int threadWrong = 0;
        var asking = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            var draw = new Random(t); int wrong = 0;
            foreach (int p in Enumerable.Range(0, places.Length).OrderBy(_ => draw.Next()))
            {
                if (t % 2 == 0) { wrong += Wrong(shared, places[p], codes, right[p]); continue; }
                for (int n = 0; n < 8; n++)
                {
                    int at = n % 2 == 0 ? p : (p + t) % places.Length, k = draw.Next(codes.Length);
                    sharedPick[k].GetPropickReading(places[at], 0, null, out double ppt, out double factor);
                    if (Bits(ppt, factor) != right[at][k]) wrong++;
                }
            }
            Interlocked.Add(ref threadWrong, wrong);
        })).ToArray();
        foreach (var thread in asking) thread.Start(); foreach (var thread in asking) thread.Join();
        check(threadWrong == 0, $"real ores: {Threads} threads on one reader, kind by kind and all at once, read the same ({threadWrong} differ)");

        var two = new[] { codes[3], "quartz", codes[0] }; double[] some = new double[3], full = new double[3]; reader.Says(places[0], two, some, full);
        check(double.IsNaN(some[1]) && double.IsNaN(full[1]) && Bits(some[0], full[0]) == right[0][3] && Bits(some[2], full[2]) == right[0][0], "real ores: a deposit that is not Earth's reads as no number, and leaves those beside it alone");

        // the terrain makes garbage of its own for each column it works out, so the question is measured on a ground that makes none
        var read = new (double Full, double Blocks)[codes.Length]; var ground = new Layers();
        foreach (var pos in places.Take(100)) plain.Plan.Reading(pos.X + .5, pos.Z + .5, ground, 300, read);
        long before = GC.GetAllocatedBytesForCurrentThread(); var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var pos in places.Take(100)) plain.Plan.Reading(pos.X + .5, pos.Z + .5, ground, 300, read);
        long garbage = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        check(garbage < 2000, $"real ores: asked again, all kinds of a place take {watch.Elapsed.TotalMilliseconds / 100:0.000} ms and {garbage} bytes of garbage beside the ground's own");
    }

    sealed class Layers : IRockBelow
    {
        public bool IsLand(double x, double z) => true;
        public bool IsRight(int kind, double x, double z, int depth) => (depth / 9 + kind) % 3 == 0;
    }

    static int Wrong(RealOreReader reader, BlockPos pos, string[] codes, Said[] right)
    {
        double[] ppt = new double[codes.Length], factor = new double[codes.Length];
        reader.Says(pos, codes, ppt, factor);
        return Enumerable.Range(0, codes.Length).Count(k => Bits(ppt[k], factor[k]) != right[k]);
    }

    static Said Bits(double ppt, double factor) => new(BitConverter.DoubleToInt64Bits(ppt), BitConverter.DoubleToInt64Bits(factor));

    static DepositGeneratorBase[] Generators(RealOreReader reader, int kinds)
        => Enumerable.Range(0, kinds).Select(k => (DepositGeneratorBase)new RealOreReading(null, new DepositVariant(), k, reader)).ToArray();

    /// <summary>Places by chance over all latitudes, sea and land, and every third beside a known place, at the height of the ground.</summary>
    static BlockPos[] OverTheWorld(TerrainModel model, RealOrePlan plan)
    {
        var draw = new Random(1318); var g = model.Geometry; var found = new List<BlockPos>();
        while (found.Count < Places)
        {
            g.FromGeo(Math.Asin(draw.NextDouble() * 2 - 1) * 180 / Math.PI, draw.NextDouble() * 360 - 180, out double x, out double z);
            if (found.Count % 3 == 0) { var near = plan.Fields.Nearest(x, z, 1).First(); x = near.X + draw.Next(-60, 60); z = near.Z + draw.Next(-60, 60); }
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            found.Add(new BlockPos(bx, model.GetColumn(bx, bz).Top, bz, 0));
        }
        return found.ToArray();
    }
}
