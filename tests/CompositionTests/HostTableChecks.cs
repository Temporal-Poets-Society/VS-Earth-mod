// (Fix window F9) The host-column tables of ore layers (decision 0060), run on the real GroundPass and EarthOreLayers
// without a game: a table rebuilt at deposit time equals the one the ground pass kept even after later passes changed the
// chunk, from ore layers 6 on (EA-0294; ore layers 5 keep their old rebuild); two threads that miss one chunk's table
// rebuild it once (EA-0278); GeologySetup changes vanilla's tables only once nothing after it can fail (EA-0282).
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

static partial class Checks
{
    /// <summary>A map chunk with a height map and real mod data; any other call fails the check.</summary>
    public class HostMapFake : DispatchProxy
    {
        internal ushort[] Heights = new ushort[1024];
        internal readonly Dictionary<string, byte[]> Moddata = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            switch (method.Name)
            {
                case "get_WorldGenTerrainHeightMap": return Heights;
                case "SetModdata" when args[1] is byte[] data: Moddata[(string)args[0]] = data; return null;
                case "GetModdata" when method.ReturnType == typeof(byte[]): return Moddata.TryGetValue((string)args[0], out var v) ? v : null;
                case "RemoveModdata": Moddata.Remove((string)args[0]); return null;
                default: throw new Exception("FAILED: host tables: unexpected map chunk call " + method.Name);
            }
        }
    }

    /// <summary>One chunk of a column: its map chunk, and blocks that are all air with fluid where the test puts it.</summary>
    public class HostChunkFake : DispatchProxy
    {
        internal object Map, Data;
        internal readonly HashSet<int> Fluid = new();
        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "get_MapChunk" => Map,
            "get_Data" => Data,
            "GetFluid" => Fluid.Contains((int)args[0]) ? 1 : 0,
            _ => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null,
        };
    }

    sealed class HostRig
    {
        internal GroundPass Pass;
        internal EarthOreLayers Layers;
        internal HostMapFake Map;
        internal HostChunkFake[] Levels;
        internal IServerChunk[] Chunks;
        internal IChunkColumnGenerateRequest Request;
        internal ChunkSamples Columns;
        internal int ChunkX, ChunkZ, K;
    }

    /// <summary>The real ground pass and ore-layer recorder of ore layers <paramref name="rules"/> for the chunk column of
    /// (<paramref name="x"/>, <paramref name="z"/>), ground owning only that column (as M6's rebuild).</summary>
    static HostRig HostTableRig(string root, TerrainModel model, int rules, int x, int z, bool afterDepositsHook = true)
    {
        var rig = new HostRig { ChunkX = x >> 5, ChunkZ = z >> 5, K = (z & 31) * 32 + (x & 31) };
        var session = (CraterSessionProxy)DispatchProxy.Create(typeof(GroundPass.ISession), typeof(CraterSessionProxy));
        var columns = rig.Columns = new ChunkSamples();
        for (int k = 0; k < 1024; k++)
        {
            var g = model.Geometry.ToGeo(rig.ChunkX * 32 + k % 32, rig.ChunkZ * 32 + k / 32);
            columns.Lat[k] = g.Lat; columns.Lon[k] = g.Lon;
        }
        var owns = model.Geometry.ToGeo(x, z);
        session.Lat = owns.Lat; session.Lon = owns.Lon;
        var values = session.Values;
        values["get_Id"] = Interlocked.Increment(ref m6Sessions);
        values["get_Model"] = model; values["get_GroundRules"] = 2; values["Columns"] = columns;
        var groundModel = new GroundColumns(new GroundData(), File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-rules-v1.json")),
            DepthCurve.For("log4000", 1 / model.Vertical.Slope(0), 110), 12345);
        // the real EarthGround over one block id (air): Write builds each column and finds nothing to rewrite
        var groundCtor = typeof(EarthGround).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        values["get_Ground"] = groundCtor.Invoke(new object[] { groundModel, new int[1], new int[1, 4], new sbyte[1], new bool[1], new bool[1], new bool[1], new bool[1], "host tables" });
        var layers = rig.Layers = (EarthOreLayers)RuntimeHelpers.GetUninitializedObject(typeof(EarthOreLayers));
        M6Set(layers, "Rules", new OreLayers(File.ReadAllText(Path.Combine(root, "assets/earth/config/ore-layers-v" + rules + ".json")), groundModel,
            asset => File.ReadAllText(Path.Combine(root, "assets", asset.Replace(':', '/')))));
        M6Set(layers, "store", new GroundHostColumns());
        // (review P2-1) the hook after vanilla's deposit pass, whose Release removes the record; absent on the base
        typeof(EarthOreLayers).GetField("afterDepositsHook", Any)?.SetValue(layers, afterDepositsHook);
        values["get_Recorder"] = layers;
        rig.Pass = new GroundPass((GroundPass.ISession)(object)session, (_, _) => false);
        M6Set(layers, "rebuild", new System.Func<IServerChunk[], int, int, GroundHostColumns.Table, bool>(rig.Pass.RebuildLayerTable));
        var map = rig.Map = (HostMapFake)DispatchProxy.Create(typeof(IMapChunk), typeof(HostMapFake));
        rig.Levels = new HostChunkFake[16]; // maxY = 511
        for (int i = 0; i < rig.Levels.Length; i++)
        {
            var level = rig.Levels[i] = (HostChunkFake)DispatchProxy.Create(typeof(IServerChunk), typeof(HostChunkFake));
            level.Map = map;
            level.Data = DispatchProxy.Create(typeof(IChunkBlocks), typeof(HostChunkFake));
        }
        rig.Chunks = rig.Levels.Cast<IServerChunk>().ToArray();
        var log = new List<string>();
        var request = Fake.Make<IChunkColumnGenerateRequest>("request", log, _ => "");
        var r = (Fake)(object)request;
        r.Values["get_Chunks"] = rig.Chunks; r.Values["get_ChunkX"] = rig.ChunkX; r.Values["get_ChunkZ"] = rig.ChunkZ;
        rig.Request = request;
        return rig;
    }

    /// <summary>Water above block y of the rig's column (the chunk the ground pass reads it from).</summary>
    static void HostWater(HostRig rig, int y)
        => ((HostChunkFake)(object)rig.Levels[y / 32].Data).Fluid.Add(((y % 32) * 32 + rig.K / 32) * 32 + rig.K % 32);

    static byte[] HostBytes(GroundHostColumns.Table t)
    {
        bool rebuilt = t.Rebuilt;
        t.Rebuilt = false; // which path made it, not what it holds
        try { return TableBytes(t); } finally { t.Rebuilt = rebuilt; }
    }

    internal static void HostTables(string root)
    {
        // each part on its own, so one failure does not hide the others
        var failed = new List<string>();
        foreach (var (name, part) in new (string, Action)[] { ("kept and rebuilt tables", () => HostTableRebuild(root)), ("one rebuild", HostTableRace), ("setup order", SetupOrder) })
            try { part(); }
            catch (Exception e) { var m = (e as TargetInvocationException)?.InnerException?.Message ?? e.Message; failed.Add(name); Console.WriteLine(m); }
        Check(failed.Count == 0, "host tables: " + string.Join(", ", failed));
    }

    static void HostTableRebuild(string root)
    {
        var data = EarthData.LoadFromFolder(root, true);
        var model = CraterModel(data);
        // M6's first witness column: ground owns it and its column has a top of 242 (no crater function here)
        var w = M6Craters[0];
        int top = model.GetColumn(w.X, w.Z).Top;
        Check(top == w.Top, "host tables: the witness column's top");
        // the newest rules (new worlds) must rebuild what the ground pass kept; ore layers 5 (saved worlds) as before
        // and (review P2-1) the newest rules without the hook after vanilla's deposit pass keep no record, as nothing would remove it
        foreach (var (rules, newest, hook) in new[] { (OreLayers.RulesVersion, true, true), (OreLayers.RulesVersion, false, false), (5, false, true) })
        {
            var rig = HostTableRig(root, model, rules, w.X, w.Z, hook);
            Array.Fill(rig.Map.Heights, (ushort)top);
            rig.Pass.Apply(rig.Request, rig.Columns);
            Check(rig.Layers.Store.TryGet(rig.ChunkX, rig.ChunkZ, out var kept) && kept.Top[rig.K] == top && kept.Length[rig.K] > 0, $"host tables v{rules}: the ground pass keeps a table with the witness column");
            var keptBytes = HostBytes(kept);
            // later passes before the deposit pass: a floating block taken off the top (GenTerraPostProcess), a pond in the hollow
            rig.Map.Heights[rig.K] = (ushort)(top - 3);
            HostWater(rig, top - 2);
            // the table is gone by then (evicted by newer ones, or the server restarted between the passes)
            rig.Layers.Store.Release(rig.ChunkX, rig.ChunkZ);
            var rebuilt = rig.Layers.TableFor(rig.Chunks, rig.ChunkX, rig.ChunkZ);
            Check(rebuilt != null && rebuilt.Rebuilt && !ReferenceEquals(rebuilt, kept), $"host tables v{rules}: the deposit pass rebuilds the missing table");
            bool same = HostBytes(rebuilt).SequenceEqual(keptBytes);
            if (newest)
            {
                Check(same, $"host tables v{rules}: the rebuilt table equals the kept one after later passes changed the chunk (EA-0294)");
                // the ground pass's view waits on the map chunk until the chunk's deposit pass is done, then goes
                Check(rig.Map.Moddata.Count == 1, $"host tables v{rules}: one record of the ground pass's view while the deposit pass is pending");
                var release = typeof(EarthOreLayers).GetMethod("Release", Any, null, new[] { typeof(IServerChunk[]), typeof(int), typeof(int) }, null);
                Check(release != null, $"host tables v{rules}: EarthOreLayers.Release(chunks, x, z) ends a chunk's tables");
                release.Invoke(rig.Layers, new object[] { rig.Chunks, rig.ChunkX, rig.ChunkZ });
                Check(rig.Map.Moddata.Count == 0 && !rig.Layers.Store.TryGet(rig.ChunkX, rig.ChunkZ, out _), $"host tables v{rules}: after the deposit pass nothing of the chunk's tables is left, in the store or the save");
            }
            else
            {
                // saved worlds of ore layers 5 keep their rebuild from the chunk as it is at deposit time, and save nothing new;
                // so does a session without the deposit hook (no layer pass then, and nothing to take a record out again)
                Check(!same && rebuilt.Top[rig.K] == top - 3, $"host tables v{rules}{(hook ? "" : " without the deposit hook")}: the rebuild reads the chunk as it is at deposit time, as before");
                Check(rig.Map.Moddata.Count == 0, $"host tables v{rules}{(hook ? "" : " without the deposit hook")}: nothing new in the save");
            }
            Console.WriteLine($"PASS host tables v{rules}{(hook ? "" : " without the deposit hook")}: kept and rebuilt tables {(same ? "equal" : "differ (old rules kept)")}");
        }
    }

    /// <summary>EA-0278: two threads that miss one chunk's table at once build it once and read the same table.</summary>
    static void HostTableRace()
    {
        var layers = (EarthOreLayers)RuntimeHelpers.GetUninitializedObject(typeof(EarthOreLayers));
        var store = new GroundHostColumns();
        M6Set(layers, "store", store);
        int calls = 0;
        M6Set(layers, "rebuild", new System.Func<IServerChunk[], int, int, GroundHostColumns.Table, bool>((_, _, _, t) =>
        {
            Interlocked.Increment(ref calls);
            // hold the first rebuild until a second one starts (or 300 ms pass): before EA-0278 both threads got here
            SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 1, 300);
            t.Top[0] = 1;
            return true;
        }));
        var tables = new GroundHostColumns.Table[2];
        using var start = new Barrier(2);
        var threads = Enumerable.Range(0, 2).Select(i => new Thread(() => { start.SignalAndWait(); tables[i] = layers.TableFor(null, 3, 4); })).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        Check(calls == 1 && store.RebuiltCount == 1 && tables[0] != null && ReferenceEquals(tables[0], tables[1]),
            $"two threads that miss one chunk's table rebuild it once and read the same table (EA-0278; rebuilt {calls} times)");
        Console.WriteLine("PASS host tables: one rebuild per chunk");
    }

    /// <summary>EA-0282: GeologySetup.Create writes Earth's rocks into vanilla's rock-keyed tables (RockLayers.Apply) only after
    /// the ground columns, bauxite and report, so a throw there leaves vanilla's tables as vanilla made them.</summary>
    static void SetupOrder()
    {
        var create = typeof(GeologySetup).GetMethod("Create", Any);
        var il = Instructions(create, out bool complete);
        int Last(Type type, string name) => il.FindLastIndex(x => (x.Op == System.Reflection.Emit.OpCodes.Call || x.Op == System.Reflection.Emit.OpCodes.Callvirt)
            && Resolve(create, x) is MethodBase m && m.DeclaringType == type && m.Name == name);
        int apply = Last(typeof(RockLayers), "Apply"), ground = Last(typeof(GeologySetup), "Ground"), bauxite = Last(typeof(GeologySetup), "Bauxite"),
            report = Last(typeof(GeologySetup), "Report");
        Check(complete && apply >= 0 && ground >= 0 && bauxite >= 0 && report >= 0, "GeologySetup.Create's IL read to the end, with its steps");
        Check(apply > ground && apply > bauxite && apply > report,
            "GeologySetup.Create changes vanilla's rock-keyed tables only after the steps that can still fail (EA-0282)");
        Console.WriteLine("PASS geology setup: vanilla's tables change last");
    }
}
