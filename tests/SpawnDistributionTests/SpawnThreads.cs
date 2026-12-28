using System.Collections.Concurrent;
using EarthMap.Core;

/// <summary>
/// (SU-0013 P-D, target.md 18.8) SpawnSearch on 8 threads: each starting climate's first six seeds searched one after
/// another on one model (the oracle), then every search again on 8 threads released at a barrier, each thread in its own
/// rotated order, on a model built the same way that no search has touched, so the threads meet its cold cell lists
/// together (where the searches are slow and a shared state's race shows); each round on a new cold model, in newly
/// rotated orders. Every answer (found, latitude, longitude and mean temperature, by their bits) must
/// equal the oracle's: each search keeps its own random stream, and the model's shared cell lists change nothing a search
/// draws. Returns the number of answers that differ.
/// </summary>
static class SpawnThreads
{
    const int Threads = 8, Seeds = 6, Rounds = 8;

    public static int Check(TerrainModel m, Func<TerrainModel> cold, int mapX, int mapZ)
    {
        var jobs = SpawnSearch.ClimateBands.SelectMany(b => Enumerable.Range(0, Seeds).Select(s => (Climate: b.climate, Seed: s))).ToArray();
        string Search(TerrainModel on, (string Climate, int Seed) j)
        {
            bool ok = SpawnSearch.FindClimatePlace(on, mapX, mapZ, j.Seed, j.Climate, out double lat, out double lon, out double t);
            return $"{ok} {BitConverter.DoubleToInt64Bits(lat):X16} {BitConverter.DoubleToInt64Bits(lon):X16} {BitConverter.DoubleToInt64Bits(t):X16}";
        }
        var oracle = jobs.Select(j => Search(m, j)).ToArray();
        var bad = new ConcurrentQueue<string>();
        for (int r = 0; r < Rounds; r++)
        {
            var model = cold();
            var barrier = new Barrier(Threads);
            int round = r;
            var threads = Enumerable.Range(0, Threads).Select(k => new Thread(() =>
            {
                barrier.SignalAndWait();
                for (int i = 0; i < jobs.Length; i++)
                {
                    int at = (i + (k + round) * jobs.Length / Threads) % jobs.Length;
                    string got;
                    try { got = Search(model, jobs[at]); }
                    catch (Exception e) { got = e.GetType().Name + ": " + e.Message; }
                    if (got != oracle[at]) bad.Enqueue($"round {round}, thread {k}, {jobs[at].Climate} seed {jobs[at].Seed}: {got}; alone {oracle[at]}");
                }
            })).ToArray();
            foreach (var th in threads) th.Start();
            foreach (var th in threads) th.Join();
        }
        int found = oracle.Count(o => o.StartsWith("True", StringComparison.Ordinal));
        Console.WriteLine(bad.IsEmpty
            ? $"SpawnSearch on {Threads} threads, {Rounds} rounds: {jobs.Length * Threads * Rounds} searches equal the {jobs.Length} sequential ones ({found} found a place)"
            : $"FAIL SpawnSearch on {Threads} threads, {Rounds} rounds: {bad.Count} of {jobs.Length * Threads * Rounds} searches differ from the sequential ones; first: {bad.First()}");
        if (found == 0) { Console.WriteLine("FAIL SpawnSearch on threads: no search found a place, so nothing was compared"); return 1; }
        return bad.Count;
    }
}
