// (SU-0013 V2-R3b, Earth docs/architecture/target.md 16.6) The volcano adapter keeps its registrations and pass-state reads
// on the registrar it was wired with, across disposed, overlapping and rewired instances, without a game server or world data.
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    sealed class PassFake : IPassState
    {
        internal readonly string Tag;
        internal readonly List<string> Calls = new();
        internal readonly Dictionary<Delegate, string> Owner;
        // Active with a null model sends Init down its inactive path after it has read the model, so it runs headless.
        internal readonly bool ActiveFlag;
        internal readonly TerrainModel LiveModel;
        readonly CurrentFake current;

        internal PassFake(string tag, Dictionary<Delegate, string> owner, bool active = false, TerrainModel model = null)
        {
            Tag = tag;
            Owner = owner;
            ActiveFlag = active;
            LiveModel = model;
            current = new CurrentFake(this);
        }

        public ChunkColumnGenerationDelegate Guarded(string pass, Action<IChunkColumnGenerateRequest> handler)
        {
            Calls.Add(Tag + ".Guarded(" + pass + ")");
            var guarded = new ChunkColumnGenerationDelegate(delegate { _ = this; });
            Owner[guarded] = Tag;
            return guarded;
        }

        public IPassState.ICurrent Current
        {
            get
            {
                Calls.Add(Tag + ".Current");
                return current;
            }
        }

        public void FailedPass(string pass, IServerChunk[] chunks, int chunkX, int chunkZ, Exception e) => throw new NotImplementedException();
        public void ThrowIfRefusedChunk(IServerChunk[] chunks, int chunkX, int chunkZ) => throw new NotImplementedException();
        public int RockFloorTop(int x, int z, IMapChunk mapChunk) => throw new NotImplementedException();
        public bool StoppingBeforeRunning => throw new NotImplementedException();

        internal sealed class CurrentFake : IPassState.ICurrent
        {
            public long NoiseSeed => 0;
            public RegionalTreeCatalog RegionalTrees => null;
            public RegionalTreeCatalog DesertTreeRanges => null;
            public bool TraceTreeSelections => false;
            public bool TreesOff(int x, int z) => false;
            public IColumnSites WaterTable => null;
            public ILogger Logger => null;
            readonly PassFake parent;
            internal CurrentFake(PassFake parent) { this.parent = parent; }

            public bool Active
            {
                get
                {
                    parent.Calls.Add(parent.Tag + ".Active");
                    return parent.ActiveFlag;
                }
            }

            public TerrainModel Model
            {
                get
                {
                    parent.Calls.Add(parent.Tag + ".Model");
                    return parent.LiveModel;
                }
            }

            public ICoreServerAPI Api
            {
                get
                {
                    parent.Calls.Add(parent.Tag + ".Api");
                    return null;
                }
            }

            // (step P, target.md 18.12) ICurrent's road read; a plain method until P-Code adds it to the interface
            public bool BlocksStructure(double x0, double z0, double x1, double z1)
            {
                parent.Calls.Add(parent.Tag + ".BlocksStructure");
                return false;
            }
        }
    }

    internal static void VolcanoLifecycle(string root)
    {
        var Owner = new Dictionary<Delegate, string>();
        var init = typeof(EarthVolcanoes).GetMethod("Init", BindingFlags.Instance | BindingFlags.NonPublic);
        int registrationsChecked = 0;

        string Show(object o) => o switch
        {
            ChunkColumnGenerationDelegate d => Owner.TryGetValue(d, out var t) ? "handler of " + t : "handler of nobody",
            _ => o?.GetType().Name ?? "null",
        };
        ICoreServerAPI Api(string label, List<string> log)
        {
            var api = Fake.Make<ICoreServerAPI>(label, log, Show);
            var events = Fake.Make<IServerEventAPI>(label + ".Event", log, Show);
            ((Fake)(object)api).Values["get_Event"] = events;
            return api;
        }
        static List<string> ChunkLines(List<string> log) => log.Where(l => l.Contains(".ChunkColumnGeneration(", StringComparison.Ordinal)).ToList();
        static bool HandlerOf(string line, string tag) => line.Contains(".ChunkColumnGeneration(handler of " + tag + ",", StringComparison.Ordinal);

        // 1. Dispose the first instance before any later instance starts.
        var model1 = CraterModel(EarthData.LoadFromFolder(root, true));
        var x = new PassFake("X", Owner, active: true, model: model1);
        var log1 = new List<string>();
        var api1 = Api("api1", log1);
        var one = CraterOwner(model1, x, api1);
        M6Witnesses(one, model1, M6Craters);
        one.Dispose();
        foreach (var w in M6Craters)
            Check(!one.InCrater(w.X, w.Z) && !one.CraterCarves(w.X, w.Z),
                $"5. instance 1's queries answer false after Dispose, before instance 2 starts (body {w.Number})");
        int xCallsAfterStep1 = x.Calls.Count;

        // 2. Start a second instance with its own registrar and API.
        var y = new PassFake("Y", Owner);
        var log2 = new List<string>();
        var api2 = Api("api2", log2);
        var two = new EarthVolcanoes();
        two.Wire(y);
        two.StartServerSide(api2);
        init.Invoke(two, null);

        var yLines = ChunkLines(log2);
        Check(yLines.Count == 2 && yLines.All(l => HandlerOf(l, "Y")), "3. instance 2's two chunk-column registrations are handlers of Y");
        registrationsChecked += yLines.Count;
        Check(x.Calls.Count == xCallsAfterStep1, "3. instance 2 makes no calls on X after instance 1 ended");

        int yCurrent = y.Calls.IndexOf("Y.Current");
        Check(yCurrent >= 0 && y.Calls.IndexOf("Y.Active") == yCurrent + 1, "4. instance 2's Init reads Y.Current then Y.Active");
        Check(!y.Calls.Contains("Y.Model"), "4. instance 2's Init never reads Y.Model because Y.Active is false");

        // 6. Wire both instances before either starts, then run them in order.
        var p = new PassFake("P", Owner);
        var q = new PassFake("Q", Owner);
        var log4 = new List<string>();
        var log5 = new List<string>();
        var api4 = Api("api4", log4);
        var api5 = Api("api5", log5);
        var four = new EarthVolcanoes();
        var five = new EarthVolcanoes();
        four.Wire(p);
        five.Wire(q);
        four.StartServerSide(api4);
        init.Invoke(four, null);
        five.StartServerSide(api5);
        init.Invoke(five, null);

        var pLines = ChunkLines(log4);
        var qLines = ChunkLines(log5);
        Check(pLines.Count == 2 && pLines.All(l => HandlerOf(l, "P")), "6. instance 4's two chunk-column registrations are handlers of P");
        Check(qLines.Count == 2 && qLines.All(l => HandlerOf(l, "Q")), "6. instance 5's two chunk-column registrations are handlers of Q");
        registrationsChecked += pLines.Count + qLines.Count;
        Check(p.Calls.Contains("P.Current") && q.Calls.Contains("Q.Current"), "6. instances 4 and 5 each read their own registrar's Current");

        // 7. Rewire one instance before it starts.
        var x2 = new PassFake("X2", Owner);
        var y2 = new PassFake("Y2", Owner);
        var log6 = new List<string>();
        var api6 = Api("api6", log6);
        var six = new EarthVolcanoes();
        six.Wire(x2);
        six.Wire(y2);
        six.StartServerSide(api6);
        init.Invoke(six, null);

        var y2Lines = ChunkLines(log6);
        Check(y2Lines.Count == 2 && y2Lines.All(l => HandlerOf(l, "Y2")), "7. rewired instance 6's two chunk-column registrations are handlers of Y2");
        registrationsChecked += y2Lines.Count;
        Check(y2.Calls.Contains("Y2.Current"), "7. rewired instance 6 reads Y2.Current");
        Check(x2.Calls.Count == 0, "7. rewired instance 6 never calls X2");

        // 8. Init reads the model of the registrar it was wired with (active, with a null model).
        var z = new PassFake("Z", Owner, active: true);
        var others = new[] { x, y, p, q, x2, y2 };
        var othersBefore = others.Select(f => f.Calls.Count).ToArray();
        var log7 = new List<string>();
        var seven = new EarthVolcanoes();
        seven.Wire(z);
        seven.StartServerSide(Api("api7", log7));
        init.Invoke(seven, null);
        int zCurrent = z.Calls.IndexOf("Z.Current");
        Check(zCurrent >= 0 && z.Calls.IndexOf("Z.Active") == zCurrent + 1 && z.Calls.IndexOf("Z.Model") == zCurrent + 2,
            "8. instance 7's Init reads Z.Current, then Z.Active, then Z.Model");
        Check(others.Select(f => f.Calls.Count).SequenceEqual(othersBefore), "8. instance 7 makes no call on another registrar");
        seven.Dispose();

        // 9. Dispose clears the crater hook on its own model, and only a hook that this instance set.
        var modelField = typeof(EarthVolcanoes).GetField("model", BindingFlags.Instance | BindingFlags.NonPublic);
        var carvedField = typeof(TerrainModel).GetField(nameof(TerrainModel.Carved));
        var mapSurface = typeof(EarthVolcanoes).GetMethod("MapSurface", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(int), typeof(int) });
        Check(modelField != null && modelField.FieldType == typeof(TerrainModel), "9. EarthVolcanoes has its private TerrainModel field 'model'");
        Check(carvedField != null && mapSurface != null, "9. TerrainModel.Carved and EarthVolcanoes.MapSurface(int, int) are found");
        TerrainModel Headless()
        {
            var m = (TerrainModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
            carvedField.SetValue(m, new TerrainModel.SurfaceLayers());
            return m;
        }
        System.Func<int, int, int> HookOf(EarthVolcanoes v) => (System.Func<int, int, int>)Delegate.CreateDelegate(typeof(System.Func<int, int, int>), v, mapSurface);

        var eight = new EarthVolcanoes();
        var ownModel = Headless();
        modelField.SetValue(eight, ownModel);
        ownModel.Carved.Craters = HookOf(eight);
        eight.Dispose();
        Check(ownModel.Carved.Craters == null, "9. instance 8's Dispose clears its own model's Carved.Craters");

        var nine = new EarthVolcanoes();
        var setter = new EarthVolcanoes();
        var sharedModel = Headless();
        modelField.SetValue(nine, sharedModel);
        var othersHook = HookOf(setter);
        sharedModel.Carved.Craters = othersHook;
        nine.Dispose();
        Check(ReferenceEquals(sharedModel.Carved.Craters, othersHook), "9. instance 9's Dispose leaves a crater hook another instance set");

        six.Dispose();
        five.Dispose();
        four.Dispose();
        two.Dispose();
        Console.WriteLine($"volcano lifecycle: 9 steps, {registrationsChecked} registrations checked");
    }

    // K3-R0c / M6: B-pinned active crater witnesses; the default suite requires the K3-H contract.
    sealed class CraterMod : Mod { }
    static TerrainModel CraterModel(EarthData data, double shift = 0)
    {
        // Same built-in-height model/preset as VolcanoTests: 1:25, 512 high, linear, seed 12345.
        double bpd = Geo.MetresPerDegree / 25;
        var geo = new EarthGeometry { RingStart = shift, RingLength = 360 * bpd, Wraps = true,
            Gutter = 0, EquatorZ = 92 * bpd, BlocksPerDegreeZ = bpd };
        var vertical = new VerticalTerrainOptions { Budget = "110", Curve = "linear" }.Build(512, 110, .0625, 200, 20, .43);
        return new TerrainModel(data, geo, vertical, 12345) { GeothermalRules = 3 };
    }

    static EarthVolcanoes CraterOwner(TerrainModel model, PassFake passes = null, ICoreServerAPI api = null)
    {
        var log = new List<string>();
        api ??= Fake.Make<ICoreServerAPI>("M6", log, o => o?.ToString() ?? "null");
        var world = (Fake)(object)api.World;
        world.Values["get_Blocks"] = new Block[] { new Block { BlockId = 0 } };
        ((Fake)(object)api.WorldManager).Values["get_MapSizeY"] = 512;
        ((Fake)(object)api).Values["get_ObjectCache"] = new Dictionary<string, object> { [GlobalConfig.cacheKey] = new GlobalConfig() };
        var owner = new EarthVolcanoes();
        var mod = new CraterMod();
        typeof(Mod).GetProperty("Logger").SetValue(mod, api.Logger);
        typeof(ModSystem).GetProperty("Mod").SetValue(owner, mod);
        owner.Wire(passes ?? new PassFake("M6", new Dictionary<Delegate, string>(), true, model));
        owner.StartServerSide(api);
        typeof(EarthVolcanoes).GetMethod("Init", Any).Invoke(owner, null);
        return owner;
    }

    // Found by running the exact B DLL and VolcanoTests' model above (not a GLO-90 or level-B-world capture).
    // Number, literal query point, uncarved terrain top, map surface, rim/floor, radius/reach, vent.
    readonly record struct M6Crater(int Number, int X, int Z, int Top, int Hm, int Rim, int Floor, double Radius, double Reach, int VentX, int VentZ);
    static readonly M6Crater[] M6Craters =
    {
        new(223030, 130244, 416425, 242, 228, 239, 229, 24, 26.88, 130244, 416425),
        new(211020,  64234, 227889, 143, 138, 143, 138,  8,  9.2,  64234, 227889),
    };
    // B capture for A's shifted geometry. World-coordinate noise means its vent/top need separate literals.
    static readonly M6Crater[] M6CratersA =
    {
        new(223030, 230244, 416425, 241, 229, 240, 230, 24, 26.88, 230244, 416425),
        new(211020, 164234, 227889, 144, 138, 143, 138,  8,  9.2, 164232, 227888),
    };

    static void M6Active(EarthVolcanoes owner, TerrainModel model)
    {
        Check((bool)M6Field(owner, "active") && ReferenceEquals(M6Field(owner, "model"), model), "M6 inactive owner");
        Check((bool)M6Field(owner, "ready"), "M6 Init did not finish");
        Check(ReferenceEquals(model.Carved.Craters?.Target, owner), "M6 owner crater hook absent");
    }

    static void M6Plans(EarthVolcanoes owner)
    {
        var plans = (System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<VolcanoPlan>>)M6Field(owner, "plans");
        Check(plans != null && plans.Count > 0 && plans.Values.Any(p => p.IsValueCreated && p.Value != null), "M6 empty plan set");
    }

    static void M6Witnesses(EarthVolcanoes owner, TerrainModel model, M6Crater[] witnesses)
    {
        M6Active(owner, model);
        Check(witnesses.Length > 0, "M6 no crater witness: no pinned points");
        foreach (var w in witnesses)
        {
            bool inside = owner.InCrater(w.X, w.Z), carves = owner.CraterCarves(w.X, w.Z);
            M6Plans(owner);
            Check(inside, $"M6 no crater witness: InCrater body {w.Number}");
            Check(carves, $"M6 no crater witness: CraterCarves body {w.Number}");
            Check(model.GetColumn(w.X, w.Z).Top == w.Top && model.Carved.Craters(w.X, w.Z) == w.Hm,
                $"M6 pinned terrain/crater surface body {w.Number}");
            var plans = (System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<VolcanoPlan>>)M6Field(owner, "plans");
            var plan = plans.Values.Where(p => p.IsValueCreated).Select(p => p.Value).Single(p => p?.Volcano.Number == w.Number);
            Check(plan.VentX == w.VentX && plan.VentZ == w.VentZ && plan.Crater && plan.RimY == w.Rim && plan.FloorY == w.Floor
                && plan.CraterR == w.Radius && plan.CraterReach == w.Reach, $"M6 pinned crater geometry body {w.Number}");
        }
        // Literal point outside every B crater, not chosen by the candidate.
        Check(!owner.InCrater(0, 0) && !owner.CraterCarves(0, 0), "M6 outside every crater");
    }

    static void M6Prerequisites(EarthVolcanoes owner, TerrainModel model)
    {
        // Prove these guards reject bad fixtures; a swallowed prerequisite would otherwise make M6 vacuous.
        void Reject(Action action, string message)
        {
            try { action(); }
            catch (Exception e) when (e.Message == "FAILED: " + message)
            {
                Console.WriteLine("PASS M6 prerequisite rejected: " + message);
                return;
            }
            throw new Exception("M6 prerequisite accepted: " + message);
        }
        M6Set(owner, "active", false);
        try { Reject(() => M6Active(owner, model), "M6 inactive owner"); }
        finally { M6Set(owner, "active", true); }
        object plans = M6Field(owner, "plans");
        M6Set(owner, "plans", new System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<VolcanoPlan>>());
        try { Reject(() => M6Plans(owner), "M6 empty plan set"); }
        finally { M6Set(owner, "plans", plans); }
        Reject(() => M6Witnesses(owner, model, Array.Empty<M6Crater>()), "M6 no crater witness: no pinned points");
        Reject(() => M6Witnesses(owner, model, new[] { new M6Crater(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) }),
            "M6 no crater witness: InCrater body 0");
    }

    static object M6Field(object value, string name) => value.GetType().GetField(name, Any).GetValue(value);
    static void M6Set(object value, string name, object field) => value.GetType().GetField(name, Any).SetValue(value, field);

    static byte[] TableBytes(GroundHostColumns.Table table)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        // All public table state, including unused array slots and capacity, in stable field-name order.
        foreach (var f in typeof(GroundHostColumns.Table).GetFields(BindingFlags.Instance | BindingFlags.Public).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            writer.Write(f.Name);
            void Scalar(object v)
            {
                switch (v)
                {
                    case int i: writer.Write(i); break;
                    case byte b: writer.Write(b); break;
                    case bool b: writer.Write(b); break;
                    default: throw new Exception("M6 unmeasured table field " + f.Name);
                }
            }
            if (f.GetValue(table) is Array a) { writer.Write(a.Length); foreach (object v in a) Scalar(v); }
            else Scalar(f.GetValue(table));
        }
        return buffer.ToArray();
    }

    public class CraterSessionProxy : DispatchProxy
    {
        internal readonly Dictionary<string, object> Values = new();
        internal double Lat, Lon;
        protected override object Invoke(MethodInfo method, object[] args) => method.Name == "GroundOwns"
            ? (double)args[1] == Lat && (double)args[2] == Lon
            : Values.TryGetValue(method.Name, out var value) ? value : throw new Exception("M6 unexpected session call " + method.Name);
    }

    static int m6Sessions;

    static Func<GroundHostColumns.Table> GroundRebuild(string root, TerrainModel model, EarthVolcanoes owner, int x, int z, int hm)
    {
        var assembly = typeof(EarthVolcanoes).Assembly;
        var passType = assembly.GetType("EarthMap.GroundPass", true);
        var log = new List<string>();
        // Existing non-public session interface can be implemented by DispatchProxy offline. No production seam needed.
        var session = (CraterSessionProxy)DispatchProxy.Create(passType.GetNestedType("ISession", Any), typeof(CraterSessionProxy));
        var values = session.Values;
        values["get_Id"] = Interlocked.Increment(ref m6Sessions);
        var columns = Activator.CreateInstance(assembly.GetType("EarthMap.ChunkSamples", true), true);
        var lat = (double[])M6Field(columns, "Lat"); var lon = (double[])M6Field(columns, "Lon");
        int cx = x >> 5, cz = z >> 5;
        for (int k = 0; k < 1024; k++)
        {
            var g = model.Geometry.ToGeo(cx * 32 + k % 32, cz * 32 + k / 32);
            lat[k] = g.Lat; lon[k] = g.Lon;
        }
        // Limit ground ownership to the literal witness column, while exercising the real 1024-column loop.
        var owns = model.Geometry.ToGeo(x, z);
        session.Lat = owns.Lat; session.Lon = owns.Lon;
        values["get_Model"] = model; values["get_GroundRules"] = 2; values["Columns"] = columns;
        string rules = File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-rules-v1.json"));
        var groundModel = new GroundColumns(new GroundData(), rules, DepthCurve.For("log4000", 1 / model.Vertical.Slope(0), 110), 12345);
        // Build only needs Model, not the block-id arrays used by Write. Run the actual EarthGround.Build.
        var ground = RuntimeHelpers.GetUninitializedObject(assembly.GetType("EarthMap.EarthGround", true));
        M6Set(ground, "Model", groundModel);
        values["get_Ground"] = ground;
        // Actual production recorder (not a copy of Record). Its other fields concern placement, not recording.
        var recorder = RuntimeHelpers.GetUninitializedObject(assembly.GetType("EarthMap.EarthOreLayers", true));
        var oreRules = new OreLayers(File.ReadAllText(Path.Combine(root, "assets/earth/config/ore-layers-v5.json")), groundModel,
            asset => File.ReadAllText(Path.Combine(root, "assets", asset.Replace(':', '/'))));
        M6Set(recorder, "Rules", oreRules);
        values["get_Recorder"] = recorder;
        var map = Fake.Make<IMapChunk>("heightmap", log, _ => "");
        ((Fake)(object)map).Values["get_WorldGenTerrainHeightMap"] = Enumerable.Repeat((ushort)hm, 1024).ToArray();
        var chunk = Fake.Make<IServerChunk>("chunk", log, _ => "");
        ((Fake)(object)chunk).Values["get_MapChunk"] = map;
        var chunks = Enumerable.Repeat(chunk, 16).ToArray(); // maxY = 511; fluid defaults to zero
        var ctor = passType.GetConstructor(Any, null, new[] { passType.GetNestedType("ISession", Any), typeof(System.Func<int, int, bool>) }, null);
        object pass = ctor != null ? ctor.Invoke(new object[] { session, new System.Func<int, int, bool>(owner.CraterCarves) })
            : Activator.CreateInstance(passType, new[] { session }); // B, until K3-H injects the owner-bound function
        return () =>
        {
            var table = GroundHostColumns.Fresh(cx, cz);
            Check((bool)passType.GetMethod("RebuildLayerTable").Invoke(pass, new object[] { chunks, cx, cz, table }), "M6 ground rebuild refused");
            Check(table.Count > 0 && table.Length[(z & 31) * 32 + (x & 31)] > 0, "M6 no ground table witness");
            return table;
        };
    }

    internal static void VolcanoM6(string mode, string root)
    {
        // The default suite runs --volcano-m6-h: K3-H's owner-bound handoffs and disposal contract.
        // Explicit --volcano-m6 keeps the B-compatible witnesses for baseline replay.
        bool requireDisposed = mode == "--volcano-m6-h";
        var data = EarthData.LoadFromFolder(root, true);
        var modelA = CraterModel(data, 100000);
        var modelB = CraterModel(data);
        var a = CraterOwner(modelA);
        var b = CraterOwner(modelB);
        EarthVolcanoes decoy = null;
        var failures = new List<string>();
        void Contract(bool ok, string name) { Count++; if (!ok) { failures.Add(name); Console.WriteLine("FAILED: " + name); } }
        try
        {
            M6Witnesses(a, modelA, M6CratersA);
            M6Witnesses(b, modelB, M6Craters);
            // Chaiten's B vent is a positive plan but has no crater: dropping plan.Crater must fail here.
            Check(!b.InCrater(1279506, 600412) && !b.CraterCarves(1279506, 600412), "M6 non-crater body accepted as crater");
            var chaiten = ((System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<VolcanoPlan>>)M6Field(b, "plans"))
                .Values.Where(p => p.IsValueCreated).Select(p => p.Value).Single(p => p?.Volcano.Number == 358041);
            Check(!chaiten.Crater && chaiten.VentX == 1279506 && chaiten.VentZ == 600412, "M6 no non-crater plan witness");
            M6Prerequisites(b, modelB);
            // Both are active; geography differs, not the live/inactive gate.
            foreach (var w in M6Craters)
            {
                Check(!a.InCrater(w.X, w.Z) && !a.CraterCarves(w.X, w.Z)
                    && !b.InCrater(w.X + 100000, w.Z) && !b.CraterCarves(w.X + 100000, w.Z), "M6 owners do not differ");
            }
            Console.WriteLine("PASS M6 active crater witnesses, outside point, distinct owners");
            var hookB = modelB.Carved.Craters;
            var hookValues = M6Craters.Select(w => hookB(w.X, w.Z)).ToArray();
            a.Dispose(); // A ends after B has started; retained B delegates/hook must still work.
            foreach (var w in M6Craters)
                Check(b.InCrater(w.X, w.Z) && b.CraterCarves(w.X, w.Z), "M6 late A disposal changed B");
            Check(ReferenceEquals(modelB.Carved.Craters, hookB) && ReferenceEquals(hookB.Target, b)
                && M6Craters.Select(w => modelB.Carved.Craters(w.X, w.Z)).SequenceEqual(hookValues), "M6 late A disposal changed B");
            Console.WriteLine("PASS M6 late A disposal preserved B's true answers and hook");

            var w0 = M6Craters[0];
            Check(w0.Hm < modelB.GetColumn(w0.X, w0.Z).Top && w0.Top < 511, "M6 ground requires hm < c.Top < maxY");
            var rebuild = GroundRebuild(root, modelB, b, w0.X, w0.Z, w0.Hm);
            var live = rebuild();
            var liveBytes = TableBytes(live);
            Check(live.Top[(w0.Z & 31) * 32 + (w0.X & 31)] == 242 && live.Count == 6
                && Convert.ToHexString(SHA256.HashData(liveBytes)) == "29B2FFFB5880F74449978168C1D9A1B6469E066915CDA9B67F6276197D5D0129",
                "M6 ground live table differs from B");
            if (requireDisposed)
            {
                // K3-H must use the bound B function even while another owner is current. B's singleton path goes red.
                var otherModel = CraterModel(data, 100000);
                decoy = CraterOwner(otherModel);
                M6Witnesses(decoy, otherModel, M6CratersA);
                Check(!decoy.CraterCarves(w0.X, w0.Z) && b.CraterCarves(w0.X, w0.Z), "M6 ground owners do not differ");
                Contract(TableBytes(rebuild()).SequenceEqual(liveBytes), "M6 GroundPass used another owner");
                // Gemini (R0c review): a pass built while the decoy is current must still use the function it was given,
                // and no constructor without it may remain.
                var passType = typeof(EarthVolcanoes).Assembly.GetType("EarthMap.GroundPass", true);
                var iSession = passType.GetNestedType("ISession", Any);
                Contract(passType.GetConstructor(Any, null, new[] { iSession, typeof(System.Func<int, int, bool>) }, null) != null
                    && passType.GetConstructor(Any, null, new[] { iSession }, null) == null, "M6 GroundPass takes only the owner-bound CraterCarves");
                Contract(TableBytes(GroundRebuild(root, modelB, b, w0.X, w0.Z, w0.Hm)()).SequenceEqual(liveBytes),
                    "M6 GroundPass built while another owner is current used it");
            }
            // Retain exactly the functions consumers receive, then call them after Dispose has returned.
            System.Func<double, double, bool> insideB = b.InCrater;
            System.Func<int, int, bool> carvesB = b.CraterCarves;
            b.Dispose();
            if (requireDisposed)
                foreach (var w in M6Craters)
                {
                    Contract(!insideB(w.X, w.Z), $"M6 InCrater after dispose body {w.Number}");
                    Contract(!carvesB(w.X, w.Z), $"M6 CraterCarves after dispose body {w.Number}");
                }
            Check(modelB.Carved.Craters == null, "M6 disposed B kept its crater hook");
            var closed = rebuild();
            var closedBytes = TableBytes(closed);
            Check(closed.Top[(w0.Z & 31) * 32 + (w0.X & 31)] == 228 && closed.Count == 6
                && Convert.ToHexString(SHA256.HashData(closedBytes)) == "327DF9738D8FE280C2024876AB70847D7FA4CBC3F8309D0FE5EB810BAE8F3AA7",
                "M6 ground disposed table differs from B");
            Check(!liveBytes.SequenceEqual(closedBytes), "M6 no crater witness: ground table unchanged");
            Console.WriteLine("PASS M6 real GroundPass complete tables: live top 242, closed top 228 (B hashes)");
            if (requireDisposed)
            {
                typeof(EarthVolcanoes).GetMethod("Init", Any).Invoke(b, null);
                foreach (var w in M6Craters)
                {
                    Contract(!insideB(w.X, w.Z), $"M6 InCrater after disposed Init body {w.Number}");
                    Contract(!carvesB(w.X, w.Z), $"M6 CraterCarves after disposed Init body {w.Number}");
                }
                // Gemini (R0c review): Init must not bring a disposed owner back either.
                Contract(modelB.Carved.Craters == null && !(bool)M6Field(b, "active"), "M6 disposed Init re-attached the crater hook");
            }
        }
        finally { a.Dispose(); b.Dispose(); decoy?.Dispose(); }
        Check(failures.Count == 0, "M6 K3-H disposal contract: " + failures.Count + " failures");
    }
}
