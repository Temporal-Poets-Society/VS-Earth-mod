// (SU-0013 step P, Earth docs/architecture/target.md 18.12) The generation context carries the pass state the structure
// guards read the roads through (WorldGenerationContext.Passes): a readonly field set by the constructor,
// and a context published and withdrawn by two threads while six read (8 threads) is never seen with another context's pass state or
// without its own.
using System.Reflection;
using EarthMap;
using EarthMap.Core;

static partial class Checks
{
    internal static void PlacementContext()
    {
        var ctxType = typeof(EarthWorldGen).Assembly.GetType("EarthMap.WorldGenerationContext", true);
        var passes = ctxType.GetField("Passes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Check(passes != null, "WorldGenerationContext has Passes (18.12)");
        Check(passes.IsInitOnly && passes.FieldType == typeof(IPassState), "WorldGenerationContext.Passes is a readonly IPassState field");
        var ctor = ctxType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Single();
        var parameters = ctor.GetParameters();
        Check(parameters.Count(p => p.ParameterType == typeof(IPassState)) == 1, "the context's constructor takes one IPassState");
        var current = ctxType.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var publish = ctxType.GetMethod("Publish", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var withdraw = ctxType.GetMethod("Withdraw", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var model = (TerrainModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));

        var owner = new Dictionary<Delegate, string>();
        var contexts = new List<(object Context, IPassState Passes)>();
        for (int i = 0; i < 8; i++)
        {
            var fake = new PassFake("P" + i, owner);
            var ctx = ctor.Invoke(parameters.Select(p => p.ParameterType == typeof(IPassState) ? fake
                : p.ParameterType == typeof(TerrainModel) ? (object)model : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
            Check(ReferenceEquals(passes.GetValue(ctx), fake), $"context {i} holds the pass state it was made with");
            contexts.Add((ctx, fake));
        }
        var expected = new Dictionary<object, IPassState>(ReferenceEqualityComparer.Instance);
        foreach (var (c, p) in contexts) expected[c] = p;

        object before = current.GetValue(null);
        long reads = 0, wrong = 0;
        try
        {
            using var stop = new CancellationTokenSource();
            var writers = Enumerable.Range(0, 2).Select(seed => Task.Run(() =>
            {
                var rng = new Random(seed);
                for (int n = 0; n < 50_000; n++)
                {
                    var ctx = contexts[rng.Next(contexts.Count)].Context;
                    publish.Invoke(null, new[] { ctx });
                    if ((n & 3) == 0) withdraw.Invoke(null, new[] { ctx });
                }
            })).ToArray();
            var readers = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var ctx = current.GetValue(null);
                    if (ctx == null) continue;
                    Interlocked.Increment(ref reads);
                    if (!expected.TryGetValue(ctx, out var want) || !ReferenceEquals(passes.GetValue(ctx), want)) Interlocked.Increment(ref wrong);
                }
            })).ToArray();
            Task.WaitAll(writers);
            stop.Cancel();
            Task.WaitAll(readers);
        }
        finally
        {
            publish.Invoke(null, new[] { before });
        }
        Check(reads > 0, "the readers saw a published context");
        Check(wrong == 0, $"no published context was read with another pass state ({wrong} of {reads} reads)");
        Console.WriteLine($"placement context: {reads} concurrent reads of the published context, each with its own pass state");
    }
}
