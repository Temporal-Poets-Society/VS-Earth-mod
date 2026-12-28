using System.Collections.Concurrent;
using System.Reflection;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

// EA-0298: light where snow melted, on a headless server API.
static partial class Checks
{
    static void SnowMeltLightChecks()
    {
        const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
        var on = typeof(SnowMeltLight).GetField("on", any);
        var queue = (ConcurrentQueue<SnowMeltLight.Melted>)typeof(SnowMeltLight).GetField("queue", any).GetValue(null);
        void Enqueue(int x, int y, int z, int oldAbsorption) => queue.Enqueue(new(new BlockPos(x, y, z, 0), oldAbsorption, 0));
        var api = SnowApi.Make<ICoreServerAPI>();
        // every cell's block now lets all light through (air); a cell noted with absorption 0 was no darker
        SnowApi.Values["GetBlock"] = new Block { LightAbsorption = 0 };
        var system = new SnowMeltLight();
        try
        {
            system.StartServerSide(api);
            var stage = SnowApi.Calls.FirstOrDefault(c => c.Method == "ServerRunPhase" && (EnumServerRunPhase)c.Args[0] == EnumServerRunPhase.Shutdown);
            on.SetValue(null, true);

            // the relight per tick has a budget, the rest waits for the next ticks (before: the whole queue in one tick)
            for (int i = 0; i < SnowMeltLight.RelightPerTick + 10; i++) Enqueue(i, 100, 0, 99);
            SnowApi.Calls.Clear();
            typeof(SnowMeltLight).GetMethod("Relight", any).Invoke(system, null);
            int handed = SnowApi.Calls.Count(c => c.Method == "MarkAbsorptionChanged");
            Check(handed == 4096 && queue.Count == 10, $"a tick hands 4096 cells to the game's relight and keeps the rest (handed {handed}, waiting {queue.Count})");
            queue.Clear();

            // the game's shutdown stage (before the mods are disposed and the world saved) relights what still waits, at once
            Check(stage.Args?[1] is Action, "SnowMeltLight hooks the game's shutdown stage");
            if (stage.Args?[1] is not Action atShutdown) return;
            Enqueue(5, 100, 7, 99);
            Enqueue(9, 110, 30, 99);
            Enqueue(70, 50, 40, 99);
            Enqueue(330, 80, 330, 99);
            Enqueue(200, 60, 200, 0);
            SnowApi.Calls.Clear();
            atShutdown();
            var relit = SnowApi.Calls.Where(c => c.Method == "FullRelight").Select(c => ((BlockPos)c.Args[0], (BlockPos)c.Args[1], (bool)c.Args[2])).ToList();
            Console.WriteLine("  snow melt light at shutdown: " + string.Join("; ", relit.Select(r => $"{r.Item1} to {r.Item2}")));
            Check(relit.Count == 2 && queue.IsEmpty, "one full relight per 3 x 3 columns with cells still dark, none for a cell no darker; the queue is empty");
            Check(relit.Count == 2 && relit[0].Item1.Equals(new BlockPos(32, 50, 32, 0)) && relit[0].Item2.Equals(new BlockPos(63, 110, 63, 0)) && relit[0].Item3
                && relit[1].Item1.Equals(new BlockPos(352, 80, 352, 0)) && relit[1].Item2.Equals(new BlockPos(383, 80, 383, 0)) && relit[1].Item3,
                "each box sits on its square's centre column, from its lowest cell to its highest, and its chunks are marked for the save");

            // a contiguous melt: each column relit once (9 x 9 columns, 9 boxes; before, one box per column)
            var cells = new ConcurrentQueue<SnowMeltLight.Melted>();
            for (int x = 0; x < 9; x++) for (int z = 0; z < 9; z++) cells.Enqueue(new(new BlockPos(x * 32 + 3, 10 + x, z * 32 + 5, 0), 9, 0));
            var boxes = SnowMeltLight.ShutdownBoxes(cells, _ => true, _ => true);
            Check(boxes.Count == 9 && boxes.Sum(b => b.Cells) == 81 && cells.IsEmpty, $"9 x 9 melted columns take 9 relights ({boxes.Count})");
            // the time budget: no box is started after it, and the cells of those left are counted
            long now = 0;
            var (done, left) = SnowMeltLight.RelightWithin(boxes, (_, _) => now += 1000, () => now, SnowMeltLight.ShutdownBudgetMs);
            Check(SnowMeltLight.ShutdownBudgetMs == 2000 && done == 2 && left == 63, $"after 2 s no further box is relit (relit {done}, cells left {left})");
            // the planning of a full queue (200,000 cells over 40 x 40 columns), offline
            for (int i = 0; i < 200_000; i++) cells.Enqueue(new(new BlockPos(i % 1280, 100 + i % 50, i / 1280 * 8 % 1280, 0), 9, 0));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            boxes = SnowMeltLight.ShutdownBoxes(cells, _ => true, _ => true);
            Console.WriteLine($"  snow melt light, full queue: {boxes.Count} boxes for 1600 columns, planned in {clock.ElapsedMilliseconds} ms");
            Check(boxes.Count >= 178 && boxes.Count <= 196 && boxes.Sum(b => b.Cells) == 200_000, "a full queue over 40 x 40 columns takes at most 196 relights (14 x 14), every cell in one");
            // a cell whose chunk is not loaded goes back with one more try, and is dropped after the last
            cells.Enqueue(new(new BlockPos(0, 10, 0, 0), 9, SnowMeltLight.MaxTries));
            cells.Enqueue(new(new BlockPos(0, 11, 0, 0), 9, 0));
            int seen = 0;
            SnowMeltLight.Drain(cells, 10, _ => false, _ => seen++);
            Check(seen == 0 && cells.Count == 1 && cells.Single().Tries == 1, "an unloaded cell goes back with one more try, and is dropped after the last");
        }
        finally
        {
            on.SetValue(null, false);
            queue.Clear();
            system.Dispose();
            SnowApi.Calls.Clear();
            SnowApi.Values.Clear();
        }
    }
}

/// <summary>A headless server API that notes every call (method and arguments) and answers interfaces with more of itself.</summary>
public class SnowApi : DispatchProxy
{
    internal static readonly List<(string Method, object[] Args)> Calls = new();
    internal static readonly Dictionary<string, object> Values = new();
    readonly Dictionary<string, object> children = new();
    internal static T Make<T>() where T : class => DispatchProxy.Create<T, SnowApi>();

    protected override object Invoke(MethodInfo method, object[] args)
    {
        Calls.Add((method.Name, args));
        if (Values.TryGetValue(method.Name, out var value)) return value;
        var rt = method.ReturnType;
        if (rt.IsInterface)
        {
            if (!children.TryGetValue(method.Name, out var child))
                children[method.Name] = child = DispatchProxy.Create(rt, typeof(SnowApi));
            return child;
        }
        return rt.IsValueType && rt != typeof(void) ? Activator.CreateInstance(rt) : null;
    }
}
