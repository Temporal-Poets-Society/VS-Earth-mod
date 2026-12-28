using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EarthMap;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Load = System.Collections.Generic.KeyValuePair<Vintagestory.API.MathTools.HorRectanglei, Vintagestory.API.Server.ChunkLoadOptions>;

// The guards for busy servers (src/BusyServer): each against the game's own classes, first the fault without the guard, then with it.
static partial class Checks
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly Type ServerMainType = AccessTools.TypeByName("Vintagestory.Server.ServerMain"), SupplierType = AccessTools.TypeByName("Vintagestory.Server.ServerSystemSupplyChunks"),
        ChunkThreadType = AccessTools.TypeByName("Vintagestory.Server.ChunkServerThread"), RequestType = AccessTools.TypeByName("Vintagestory.Server.ChunkColumnLoadRequest");

    static readonly string GameFolder = typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value;

    static object Bare(Type type) => RuntimeHelpers.GetUninitializedObject(type);
    static object Get(object on, string field) => AccessTools.Field(on.GetType(), field).GetValue(on);

    public static void BusyServers()
    {
        int before = checks;
        SaveDatabase();
        PausedThread();
        QueueEntry();
        QueueRoom();
        LoadRings();
        LoadTurnsInOrder();
        SaveBeforeLoads();
        Console.WriteLine("  busy servers: " + (checks - before) + " checks");
    }

    static void WithBusyServer(Action check)
    {
        var bound = Bind(PatchVanilla.BusyServerTable());
        try { check(); }
        finally { bound.Harmony.UnpatchAll(bound.Harmony.Id); BusyServer.Stop(); }
    }

    /// <summary>SU-0018, EA-0433: another thread in the middle of saving chunks (inside its transaction) while a player's data is
    /// read, a player's written, a chunk read, the half-made chunks moved.</summary>
    static void SaveDatabase()
    {
        NativeLibrary.SetDllImportResolver(Assembly.LoadFrom(Path.Combine(GameFolder, "Lib", "SQLitePCLRaw.provider.e_sqlite3.dll")),
            (name, _, _) => name == "e_sqlite3" ? NativeLibrary.Load(Path.Combine(GameFolder, "Lib", "e_sqlite3.dll")) : IntPtr.Zero);
        var type = AccessTools.TypeByName("Vintagestory.Common.Database.SQLiteDbConnectionv2");
        string file = Path.Combine(Path.GetTempPath(), "earth-busyserver-" + Environment.ProcessId + ".vcdbs");
        var db = (SQLiteDBConnection)Activator.CreateInstance(type, new object[] { null });
        try
        {
            string error = null;
            Check(db.OpenOrCreate(file, ref error, true, false, false), "the game's save database opens: " + error);
            var calls = new (string What, Action Call)[]
            {
                ("a player's data read", () => type.GetMethod("GetPlayerData").Invoke(db, new object[] { "someone" })),
                ("a player's data written", () => type.GetMethod("SetPlayerData").Invoke(db, new object[] { "someone", new byte[] { 1 } })),
                ("a chunk read", () => type.GetMethod("GetChunk", new[] { typeof(ulong) }).Invoke(db, new object[] { 5ul })),
                ("a chunk looked for", () => type.GetMethod("ChunkExists", new[] { typeof(ulong) }).Invoke(db, new object[] { 5ul })),
                ("the half-made chunks moved", () => type.GetMethod("MoveStageChunks").Invoke(db, null)),
                ("the half-made map chunks moved", () => type.GetMethod("MoveStageMapChunks").Invoke(db, null)),
                ("the half-made regions moved", () => type.GetMethod("MoveStageMapRegions").Invoke(db, null)),
            };
            foreach (var (what, call) in calls) Check(WhileSaving(type, db, call) != null, "without the guard the game fails: " + what);
            WithBusyServer(() => { foreach (var (what, call) in calls) { var e = WhileSaving(type, db, call); Check(e == null, "while chunks are saved: " + what + ": " + e); } });
            Check(((byte[])type.GetMethod("GetPlayerData").Invoke(db, new object[] { "someone" })).Length == 1, "the player's data was written");
        }
        finally { db.Dispose(); File.Delete(file); }
    }

    /// <summary>What a call throws that falls into another thread's saving of chunks, or null. The saving goes on once the call has ended or waited.</summary>
    static Exception WhileSaving(Type type, object db, Action call)
    {
        using ManualResetEventSlim inside = new(), goOn = new();
        var chunkType = AccessTools.TypeByName("Vintagestory.Common.Database.DbChunk");
        IEnumerable Chunks()
        {
            inside.Set();
            goOn.Wait();
            yield break;
        }
        var cast = typeof(Enumerable).GetMethod("Cast").MakeGenericMethod(chunkType);
        var saving = new Thread(() => type.GetMethod("SetChunks").Invoke(db, new[] { cast.Invoke(null, new object[] { Chunks() }) }));
        saving.Start();
        inside.Wait();
        Exception thrown = null;
        var other = new Thread(() => { try { call(); } catch (TargetInvocationException e) { thrown = e.InnerException; } });
        other.Start();
        other.Join(150);
        goOn.Set();
        other.Join();
        saving.Join();
        return thrown;
    }

    /// <summary>SU-0011, crash B: a thread's first round after a pause still says it is paused.</summary>
    static void PausedThread()
    {
        var type = AccessTools.TypeByName("Vintagestory.Server.ServerThread");
        object thread = Activator.CreateInstance(type, null, "test", CancellationToken.None);
        var round = type.GetMethod("Update");
        Put(thread, "serversystems", Array.CreateInstance(AccessTools.TypeByName("Vintagestory.Server.ServerSystem"), 0));
        Put(thread, "paused", true);
        round.Invoke(thread, null);
        Check((bool)Get(thread, "paused"), "without the guard a working thread says it is paused");
        WithBusyServer(() =>
        {
            RunningServer.Is(() => false, null);
            round.Invoke(thread, null);
            Check(!(bool)Get(thread, "paused"), "a working thread is not paused");
            // (without its systems a round throws, so a round that returns was not begun)
            Put(thread, "serversystems", null);
            try { round.Invoke(thread, null); Check(false, "the round was begun"); } catch (TargetInvocationException) { checks++; }
            RunningServer.Is(() => true, null);
            Check(!(bool)round.Invoke(thread, null), "no round begins once the server asks for a pause");
            RunningServer.Is(() => false, null);
            Put(thread, "ShouldPause", true);
            Check(!(bool)round.Invoke(thread, null), "nor when the thread alone is asked");
        });
    }

    static object NewQueue(int capacity) => AccessTools.Constructor(AccessTools.Field(ChunkThreadType, "requestedChunkColumns").FieldType, new[] { typeof(int), typeof(int) }).Invoke(new object[] { capacity, 2 });

    /// <summary>SU-0011, crash A: a column finished before a pause, asked for again after it.</summary>
    static void QueueEntry()
    {
        object server = Bare(ServerMainType), supplier = Bare(SupplierType), thread = Bare(ChunkThreadType), queue = NewQueue(64);
        // (in this phase the main thread's part of a column ends before it loads anything)
        Put(server, "RunPhase", EnumServerRunPhase.Shutdown);
        Put(supplier, "server", server);
        Put(supplier, "chunkthread", thread);
        Put(thread, "requestedChunkColumns", queue);
        object Request() { object r = Bare(RequestType); Put(r, "mapIndex2d", 7L); return r; }
        object old = Request(), again = Request();
        var finish = OwnQueueEntry.Finish(SupplierType);
        Check(finish != null, "the finished column's part on the main thread is found");
        object part = Bare(finish.DeclaringType);
        foreach (var f in AccessTools.GetDeclaredFields(finish.DeclaringType)) f.SetValue(part, f.FieldType == RequestType ? old : f.FieldType == SupplierType ? supplier : null);
        var add = queue.GetType().GetMethod("Enqueue", Any);
        object There() => queue.GetType().GetMethod("GetByIndex", Any).Invoke(queue, new object[] { 7L });
        void Finished(object first)
        {
            queue.GetType().GetMethod("Clear", Any).Invoke(queue, null);
            add.Invoke(queue, new[] { first });
            finish.Invoke(part, null);
        }
        Finished(again);
        Check(There() == null, "without the guard the old request takes the new one's place out");
        WithBusyServer(() =>
        {
            Finished(again);
            Check(There() == again, "the new request keeps its place");
            Finished(old);
            Check(There() == null, "a request takes its own place out");
        });
    }

    /// <summary>SU-0009: the server's queue made longer before its first column, and left alone where it is long enough or in use.</summary>
    static void QueueRoom()
    {
        object thread = Bare(ChunkThreadType);
        int Room() { object q = Get(thread, "requestedChunkColumns"); return (int)q.GetType().GetProperty("Capacity").GetValue(q); }
        Put(thread, "requestedChunkColumns", NewQueue(2000));
        Check(Room() == 2048 && RoomForRequests.Make(thread) != null && Room() >= RoomForRequests.Columns, "the game's queue is made longer");
        Put(thread, "requestedChunkColumns", NewQueue(40000));
        int own = Room();
        Check(RoomForRequests.Make(thread) == null && Room() == own, "an owner's longer queue stays");
        object used = NewQueue(2000), request = Bare(RequestType);
        used.GetType().GetMethod("Enqueue", Any).Invoke(used, new[] { request });
        Put(thread, "requestedChunkColumns", used);
        Check(RoomForRequests.Make(thread) == null && Get(thread, "requestedChunkColumns") == used, "a queue in use stays");
    }

    /// <summary>The columns a load needs, played through with the game's own rule (a step from the second on needs the eight neighbours at
    /// that step, ensurePrettyNeighbourhood): the load is finished, with no step more than it needs.</summary>
    static void LoadRings()
    {
        Check((int)EnumWorldGenPass.Done == 6 && (int)EnumWorldGenPass.Terrain == 1, "the game's steps are as the rings count them");
        foreach (var (wide, high) in new[] { (1, 1), (3, 2) })
        {
            LoadTurns.Begin(true);
            LoadTurns.BeginLoad(100, 200, 100 + wide - 1, 200 + high - 1, false);
            // every column of the queue wants to be finished, as the walking players' do
            var at = new Dictionary<(int X, int Z), int>();
            for (int x = 90; x <= 112; x++) for (int z = 190; z <= 212; z++) at[(x, z)] = 0;
            int steps = 0;
            for (bool moved = true; moved;)
            {
                moved = false;
                foreach (var (x, z) in at.Keys.ToArray())
                {
                    int step = at[(x, z)];
                    if (step >= 6 || !LoadTurns.Needs(x, z, step)) continue;
                    bool ready = step <= 1;
                    if (!ready) ready = Enumerable.Range(-1, 3).All(dx => Enumerable.Range(-1, 3).All(dz => at.GetValueOrDefault((x + dx, z + dz)) >= step || (dx == 0 && dz == 0)));
                    if (!ready) continue;
                    at[(x, z)]++;
                    steps++;
                    moved = true;
                }
            }
            for (int x = 0; x < wide; x++) for (int z = 0; z < high; z++) Check(at[(100 + x, 200 + z)] == 6, "the load's column is finished");
            int least = Enumerable.Range(0, 5).Sum(ring => (6 - ring) * ((wide + 2 * ring) * (high + 2 * ring) - (ring == 0 ? 0 : (wide + 2 * ring - 2) * (high + 2 * ring - 2))));
            Check(steps == least, "a load of " + wide + " x " + high + " columns takes " + least + " steps, not " + steps);
        }
        LoadTurns.EndLoad(null);
    }

    /// <summary>SU-0010: the round of the chunk thread as the game runs it, with loads that end, that a pause cuts short and that lose their queue.</summary>
    static void LoadTurnsInOrder()
    {
        bool pause = false;
        var done = new List<string>();
        var mainThread = new Queue<Action>();
        void MainThread() { while (mainThread.TryDequeue(out var task)) task(); }
        RunningServer.Is(() => pause, mainThread.Enqueue);
        LoadTurns.Begin(true);
        var queue = new ConcurrentQueue<Load>();
        void Ask(string name, int x) => queue.Enqueue(new Load(new HorRectanglei(x, 0, x, 0), new ChunkLoadOptions { OnLoaded = () => done.Add(name) }));
        // the game's loop in OnSeparateThreadTick; the columns it loaded in this round
        List<int> Round(Action<int> during = null, bool mainThreadRuns = true, Exception thrown = null)
        {
            var loaded = new List<int>();
            while (!LoadTurns.NothingToLoad(queue) && LoadTurns.TakeNext(queue, out var next))
            {
                Check(next.Value.OnLoaded == null, "the game is not given the load's end");
                LoadTurns.BeginLoad(next.Key.X1, 0, next.Key.X1, 0, false);
                during?.Invoke(next.Key.X1);
                LoadTurns.EndLoad(loaded.Count == 0 ? thrown : null);
                loaded.Add(next.Key.X1);
            }
            if (mainThreadRuns) MainThread();
            return loaded;
        }
        int left = 3;
        bool result = true;
        bool Step(int x, int step) { left = 3; result = true; return LoadTurns.BeforeStep(new Request(x, 0), step, ref left, ref result); }

        Ask("a", 1); Ask("b", 2);
        Check(Round(x => Check(Step(x, 5) && left == 3 && !Step(x + 1, 5) && !result && left == 3 && !Step(x + 9, 0), "only the load's columns move")).SequenceEqual(new[] { 1 }) && done.SequenceEqual(new[] { "a" }), "one load a round");
        Check(Step(50, 5) && result, "outside a load every column moves");
        pause = true;
        Check(Round().Count == 0, "no load begins while a pause is asked for");
        pause = false;
        Ask("c", 3);
        Check(Round(x => { pause = true; Check(!Step(x, 1) && !result && left == 0, "a load gives way to a pause"); pause = false; Check(!Step(x, 1) && left == 0, "and stays left"); }).SequenceEqual(new[] { 2 })
            && done.Count == 1, "a load that was left is not loaded");
        Check(Round().SequenceEqual(new[] { 2 }) && done.SequenceEqual(new[] { "a", "b" }), "it begins again before the others");
        for (int i = 0; i < 4; i++)
            Check(Round(x => { left = 3; LoadTurns.QueueEmptied(ref left); Check(left == (i < 3 ? 0 : 3), "a load whose queue was emptied begins again, three times"); }).SequenceEqual(new[] { 3 }) && done.Count == (i < 3 ? 2 : 3), "round " + i);
        Ask("d", 4);
        Check(Round(x => { Check(!Step(x + 9, 1), "a far column waits"); Thread.Sleep(1050); Check(Step(x + 9, 1), "after a second without a step it may move"); }).Count == 1, "patience");
        LoadTurns.Begin(false);
        Ask("e", 5);
        Check(Round(x => Check(Step(x + 9, 1), "with several threads every column moves")).Count == 1 && queue.IsEmpty && Round().Count == 0, "several threads");
        // the other threads stop for the pause, so the load has no step to be asked about: the look at the queue tells it
        Ask("f", 6);
        int before = done.Count;
        Check(Round(x => { left = 3; LoadTurns.BeforeLook(ref left); Check(left == 3, "a look without a pause changes nothing"); pause = true; LoadTurns.BeforeLook(ref left); Check(left == 0, "a load without a step gives way too"); pause = false; },
            mainThreadRuns: false).Count == 1 && done.Count == before, "left, several threads");
        Check(Round(mainThreadRuns: false).Count == 0, "it doesn't begin again before the main thread has put the finished columns in place");
        MainThread();
        Check(Round().SequenceEqual(new[] { 6 }) && done.Count == before + 1, "then it does");
        Ask("g", 7); Ask("h", 8);
        Check(Round(thrown: new Exception()).Count == 2 && !done.Contains("g") && done.Contains("h"), "a load that failed is not loaded, and the next one is taken");
        BusyServer.Stop();
    }

    /// <summary>SU-0010: the chunk thread's round as the game runs it, first the loads, then a save's writing: a load that gave way
    /// to the save's pause goes on only after the writing, and a flag that stays set doesn't hold loads for good.</summary>
    static void SaveBeforeLoads()
    {
        object thread = Bare(ChunkThreadType);
        bool pause = false;
        var order = new List<string>();
        var mainThread = new Queue<Action>();
        var queue = new ConcurrentQueue<Load>();
        void Round(bool written = true, bool saveComes = false)
        {
            while (!LoadTurns.NothingToLoad(queue) && LoadTurns.TakeNext(queue, out var next))
            {
                LoadTurns.BeginLoad(next.Key.X1, 0, next.Key.X1, 0, false);
                order.Add("load " + next.Key.X1);
                int left = 3;
                if (saveComes) { pause = true; LoadTurns.BeforeLook(ref left); pause = false; Put(thread, "runOffThreadSaveNow", true); }
                LoadTurns.EndLoad(null);
            }
            if (written && (bool)Get(thread, "runOffThreadSaveNow")) { order.Add("save"); Put(thread, "runOffThreadSaveNow", false); }
            while (mainThread.TryDequeue(out var task)) task();
        }
        // the rounds from a load that a save's pause cuts short on, until the save is written and the load is made again
        string Played(bool asked)
        {
            RunningServer.Is(() => pause, mainThread.Enqueue, asked ? thread : null);
            LoadTurns.Begin(true);
            order.Clear();
            queue.Enqueue(new Load(new HorRectanglei(1, 0, 1, 0), new ChunkLoadOptions()));
            Round(written: false, saveComes: true);
            Round(); Round();
            return string.Join(", ", order);
        }
        WithBusyServer(() =>
        {
            Check(Played(false) == "load 1, load 1, save", "a load that does not ask for the save goes on before it: " + string.Join(", ", order));
            Check(Played(true) == "load 1, save, load 1", "the save is written first, and the load goes on right after: " + string.Join(", ", order));
            order.Clear();
            Put(thread, "runOffThreadSaveNow", true);
            for (int x = 2; x <= 3; x++) queue.Enqueue(new Load(new HorRectanglei(x, 0, x, 0), new ChunkLoadOptions()));
            for (int i = 0; i < 100; i++) Round(written: false);
            Check(order.Count == 0, "no load begins while the save is to be written, however short the rounds");
            Thread.Sleep(1050);
            Round(written: false);
            Check(order.SequenceEqual(new[] { "load 2" }), "a flag that stays set holds a load for a second, not for good");
            // written now, and the next save sets the flag before the next round
            Put(thread, "runOffThreadSaveNow", false);
            Put(thread, "runOffThreadSaveNow", true);
            for (int i = 0; i < 100; i++) Round(written: false);
            Check(order.Count == 1, "the save after it has its own second");
            Round(); Round();
            Check(order.SequenceEqual(new[] { "load 2", "save", "load 3" }), "and is written before the next load: " + string.Join(", ", order));
            // one long round (the game may have left the save's step out of it) is not enough to give up
            order.Clear();
            Put(thread, "runOffThreadSaveNow", true);
            queue.Enqueue(new Load(new HorRectanglei(4, 0, 4, 0), new ChunkLoadOptions()));
            Round(written: false);
            Thread.Sleep(1050);
            Round(); Round();
            Check(order.SequenceEqual(new[] { "save", "load 4" }), "nor does a load begin after one long round: " + string.Join(", ", order));
        });
        Check(!RunningServer.SaveToWrite, "the flag is not read once the guards are out");
    }
}
