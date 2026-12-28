// (SU-0013 step V, Earth docs/architecture/target.md 20.7 "Publication, concurrency and lifecycle" items 1-3 and 8, 20.13
// point 4) Which generator the coral and tree hooks reach, by lifecycle state, before V changes how they find it (the
// registrar's static instance today, the generation context's pass state after V-Narrow-Coral and V-Narrow-Trees).
// Behaviour only: no check names the read's shape, so the same checks hold on both sides of the change.
// - Sequential: per state, the hooks' outcome is vanilla's (Earth stays out) or the expected generator's, never another;
//   every single lifecycle write is a state of its own (published but not yet active, deactivated but still published,
//   the next registrar installed under the old context); no hook looks up the water table (the tree pick's lookup is lazy,
//   and the site grid's only on a cache miss); the published context is the newest world's; the model is the registrar's,
//   not the context's; a chunk scope reads the current generator at every pick, not once per scope.
// - Concurrent: eight readers call both hooks while a writer makes the same single writes; every outcome is one a state
//   of that interval allows, and both hooks are seen to reach A and B by name.
// - Scopes: nested coral attempts and tree chunk scopes restore their thread state (cache contents, owner, coordinates)
//   through an exception.
// The generators are offline stand-ins (uninitialized models, recording API and logger). Reaching a generator shows as
// the coral cache's model key (the cache is keyed on the model it last read) or as its logger's "tree pick failed" line.
// Plants: tests/Ruler/VegetationLifecyclePlants.ps1.
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

static partial class Checks
{
    /// <summary>Records every call on a game interface (label, member, first argument), from any thread; an interface-typed
    /// result is a recording child stand-in (one per member), a class-typed one null.</summary>
    public class Rec : DispatchProxy
    {
        internal string Label;
        internal ConcurrentQueue<string> Log;
        static readonly MethodInfo create = typeof(DispatchProxy).GetMethods().Single(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2);
        readonly ConcurrentDictionary<string, object> children = new();
        static Rec Init(Rec r, string label, ConcurrentQueue<string> log) { r.Label = label; r.Log = log; return r; }
        internal static T Make<T>(string label, ConcurrentQueue<string> log)
            => (T)(object)Init((Rec)create.MakeGenericMethod(typeof(T), typeof(Rec)).Invoke(null, null), label, log);
        protected override object Invoke(MethodInfo method, object[] args)
        {
            Log.Enqueue(Label + "." + method.Name + "|" + Environment.CurrentManagedThreadId + "|" + (args is { Length: > 0 } ? args[0] : ""));
            var rt = method.ReturnType;
            if (rt.IsInterface) return children.GetOrAdd(method.Name, _ => create.MakeGenericMethod(rt, typeof(Rec)).Invoke(null, null) is Rec c
                ? Init(c, Label + "." + method.Name.Replace("get_", ""), Log) : null);
            return rt == typeof(void) || !rt.IsValueType ? null : Activator.CreateInstance(rt);
        }
    }

    /// <summary>One generator stand-in: its registrar, model, context and the queues its API and logger write.</summary>
    sealed class VegGen
    {
        internal string Name;
        internal EarthWorldGen Gen;
        internal TerrainModel Model;
        internal ICoreServerAPI Sapi;
        internal WorldGenerationContext Context;
        internal readonly ConcurrentQueue<string> Api = new(), Log = new();
    }

    const long VegIdA = -7101L, VegIdB = -7102L;
    static readonly FieldInfo vegInstance = typeof(EarthWorldGen).GetField("Instance", Any);

    static VegGen VegRegistrar(string name, bool withModel = true)
    {
        var v = new VegGen { Name = name, Gen = new EarthWorldGen() };
        v.Sapi = Rec.Make<ICoreServerAPI>("api" + name, v.Api);
        typeof(EarthWorldGen).GetField("sapi", Any).SetValue(v.Gen, v.Sapi);
        v.Model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
        typeof(TerrainModel).GetField("CacheId", Any).SetValue(v.Model, name == "A" ? VegIdA : VegIdB);
        typeof(EarthWorldGen).GetField("model", Any).SetValue(v.Gen, withModel ? v.Model : null);
        var mod = new TestMod();
        typeof(Mod).GetProperty("Logger").GetSetMethod(true).Invoke(mod, new object[] { Rec.Make<ILogger>("log" + name, v.Log) });
        typeof(ModSystem).GetProperty("Mod").GetSetMethod(true).Invoke(v.Gen, new object[] { mod });
        VegContextModel(v, withModel ? v.Model : null);
        return v;
    }

    /// <summary>The registrar's context, built with <paramref name="model"/> (its own in production).</summary>
    static void VegContextModel(VegGen v, TerrainModel model)
    {
        v.Context = new WorldGenerationContext(v.Sapi, model, new EarthParams(), null, v.Gen, null, null);
        typeof(EarthWorldGen).GetField("context", Any).SetValue(v.Gen, v.Context);
    }

    // EarthWorldGen's lifecycle writes, one at a time: StartServerSide installs the instance, then clears the context; the
    // end of set-up publishes the context, then turns Active on; Refuse turns Active off, then withdraws its context.
    static void VegInstall(VegGen v) => vegInstance.SetValue(null, v.Gen);
    static void VegClear() => WorldGenerationContext.Publish(null);
    static void VegPublish(VegGen v) => WorldGenerationContext.Publish(v.Context);
    static void VegActive(VegGen v, bool on) => typeof(EarthWorldGen).GetProperty("Active").GetSetMethod(true).Invoke(v.Gen, new object[] { on });
    static void VegWithdraw(VegGen v) => WorldGenerationContext.Withdraw(v.Context);
    static void VegStart(VegGen v) { VegInstall(v); VegClear(); }
    static void VegLive(VegGen v) { VegPublish(v); VegActive(v, true); }
    static void VegRefuse(VegGen v) { VegActive(v, false); VegWithdraw(v); }

    static string VegName(long cacheId) => cacheId == VegIdA ? "A" : cacheId == VegIdB ? "B" : "?" + cacheId;

    // ------------------------------------------------------------------------------------------------ the hooks' outcomes

    static readonly Type coralType = typeof(EarthWorldGen).Assembly.GetType("EarthMap.EarthCorals", true);
    static readonly FieldInfo coralActive = coralType.GetField("cacheActive", Any), coralCache = coralType.GetField("cache", Any), coralModel = coralType.GetField("cacheModel", Any);
    static readonly MethodInfo coralPlantTarget = coralType.GetMethod("PlantTarget", Any), coralAttempt = coralType.GetMethod("Attempt", Any), coralEnd = coralType.GetMethod("EndAttempt", Any);
    static readonly BlockPos vegPos = new(1000, 110, -2000);

    /// <summary>The coral hook (the sea-plant target check) with this thread's cache preloaded for one model, answering
    /// "disallowed" there. Earth staying out answers true: "none". The preloaded model's generator answers from the cache:
    /// that model's name. Any other model misses the cache, keys the cache on its own model and then fails reading its
    /// (uninitialized) model: the cache's new key names it.</summary>
    static string CoralOutcome(long preloadFor)
    {
        coralActive.SetValue(null, true);
        coralModel.SetValue(null, preloadFor);
        coralCache.SetValue(null, new Dictionary<(int, int), bool> { [(vegPos.X, vegPos.Z)] = false });
        try { return (bool)coralPlantTarget.Invoke(null, new object[] { vegPos }) ? "none" : VegName(preloadFor); }
        catch (TargetInvocationException)
        {
            long key = (long)coralModel.GetValue(null);
            return key == preloadFor ? "failed" : VegName(key);
        }
        finally { coralActive.SetValue(null, false); coralCache.SetValue(null, null); coralModel.SetValue(null, 0L); }
    }

    /// <summary>Which generator the coral hook reached, the same with either model's cache preloaded.</summary>
    static string CoralReached()
    {
        string a = CoralOutcome(VegIdA), b = CoralOutcome(VegIdB);
        return a == b ? a : $"mixed({a},{b})";
    }

    static readonly FieldInfo treeFailureLogged = typeof(EarthTrees).GetField("failureLogged", Any), treePositionRef = typeof(EarthTrees).GetField("positionRef", Any);
    static readonly GenVegetationAndPatches vegOwner = (GenVegetationAndPatches)RuntimeHelpers.GetUninitializedObject(typeof(GenVegetationAndPatches));
    static readonly WgenTreeSupplier vegSupplier = (WgenTreeSupplier)RuntimeHelpers.GetUninitializedObject(typeof(WgenTreeSupplier));
    static readonly TreeGenInstance vegSentinel = new();

    /// <summary>The tree pick prefix, inside a chunk scope of its own (ChunkPrefix/ChunkFinalizer) unless the caller holds
    /// one. With the pick's position field unbound, a pick Earth takes fails at its first position read and says so once on
    /// its generator's logger (the once-only switch is cleared first): the logger's name when this call's line was the one
    /// logged, "reached" when another thread's call took the switch; Earth staying out returns true, result untouched.</summary>
    static string TreeOutcome(VegGen[] gens, bool openScope = true)
    {
        treeFailureLogged.SetValue(null, 0);
        var before = gens.Select(g => g.Log.Count).ToArray();
        EarthTrees.Scope scope = default;
        if (openScope) EarthTrees.ChunkPrefix(vegOwner, 3, 4, out scope);
        try
        {
            TreeGenInstance result = vegSentinel;
            bool run = EarthTrees.PickPrefix(vegSupplier, new LCGRandom(5), new Vintagestory.ServerMods.NoObf.TreeVariant[0], 0, 0, 100, false, ref result);
            if (!run) return "decided";
            if (ReferenceEquals(result, vegSentinel)) return "none";
            if (result != null) return "replaced";
            string me = "|" + Environment.CurrentManagedThreadId + "|";
            var by = gens.Where((g, i) => g.Log.Skip(before[i]).Any(l => l.Contains(".Error" + me) && l.EndsWith(me + "Earth tree pick failed; vanilla's pick is used for this tree (further failures are not logged): {0}", StringComparison.Ordinal))).Select(g => g.Name).ToArray();
            return by.Length switch { 0 => "reached", 1 => by[0], _ => "mixed" };
        }
        finally { if (openScope) EarthTrees.ChunkFinalizer(scope); }
    }

    // ------------------------------------------------------------------------------------------------ sequential states

    /// <summary>The states: the lifecycle writes that reach it, the generator the coral and tree hooks must reach
    /// ("none": Earth stays out), and the context that must be published then.</summary>
    static IEnumerable<(string Name, System.Func<VegGen, VegGen, WorldGenerationContext> Setup, string Coral, string Tree)> VegStates()
    {
        yield return ("no registrar", (a, b) => null, "none", "none");
        yield return ("A installed", (a, b) => { VegInstall(a); return null; }, "none", "none");
        yield return ("A started", (a, b) => { VegStart(a); return null; }, "none", "none");
        yield return ("A published, not yet active", (a, b) => { VegStart(a); VegPublish(a); return a.Context; }, "none", "none");
        yield return ("A live", (a, b) => { VegStart(a); VegLive(a); return a.Context; }, "A", "A");
        yield return ("A live, its context built with B's model", (a, b) => { VegContextModel(a, b.Model); VegStart(a); VegLive(a); return a.Context; }, "A", "A");
        yield return ("A deactivated, still published", (a, b) => { VegStart(a); VegLive(a); VegActive(a, false); return a.Context; }, "none", "none");
        yield return ("A refused", (a, b) => { VegStart(a); VegLive(a); VegRefuse(a); return null; }, "none", "none");
        yield return ("A disposed", (a, b) => { VegStart(a); VegLive(a); a.Gen.Dispose(); return null; }, "none", "none");
        yield return ("A live, B installed under A's context", (a, b) => { VegStart(a); VegLive(a); VegInstall(b); return a.Context; }, "none", "none");
        yield return ("A live, B started", (a, b) => { VegStart(a); VegLive(a); VegStart(b); return null; }, "none", "none");
        yield return ("A live, B published, not yet active", (a, b) => { VegStart(a); VegLive(a); VegStart(b); VegPublish(b); return b.Context; }, "none", "none");
        yield return ("A disposed, B live", (a, b) => { VegStart(a); VegLive(a); a.Gen.Dispose(); VegStart(b); VegLive(b); return b.Context; }, "B", "B");
        yield return ("B live, then A disposed", (a, b) => { VegStart(a); VegLive(a); VegStart(b); VegLive(b); a.Gen.Dispose(); return b.Context; }, "B", "B");
        yield return ("B live, then A refused", (a, b) => { VegStart(a); VegLive(a); VegStart(b); VegLive(b); VegRefuse(a); return b.Context; }, "B", "B");
        yield return ("B deactivated, still published", (a, b) => { VegStart(a); VegLive(a); VegStart(b); VegLive(b); VegActive(b, false); return b.Context; }, "none", "none");
        yield return ("B refused, A live before", (a, b) => { VegStart(a); VegLive(a); VegStart(b); VegLive(b); VegRefuse(b); return null; }, "none", "none");
    }

    static void VegReset()
    {
        vegInstance.SetValue(null, null);
        WorldGenerationContext.Publish(null);
    }

    internal static void VegetationLifecycle()
    {
        var positionBefore = treePositionRef.GetValue(null);
        var instanceBefore = vegInstance.GetValue(null);
        var contextBefore = WorldGenerationContext.Current;
        var loggedBefore = treeFailureLogged.GetValue(null);
        object coralActiveBefore = coralActive.GetValue(null), coralCacheBefore = coralCache.GetValue(null), coralModelBefore = coralModel.GetValue(null);
        treePositionRef.SetValue(null, null);
        try
        {
            VegSequential();
            VegNoModel();
            VegScopeSpan();
            VegSiteGrid();
            AnimalLimitsLifecycle();
            VegConcurrent();
            VegScopes();
        }
        finally
        {
            treePositionRef.SetValue(null, positionBefore);
            vegInstance.SetValue(null, instanceBefore);
            WorldGenerationContext.Publish(contextBefore);
            treeFailureLogged.SetValue(null, loggedBefore);
            coralActive.SetValue(null, coralActiveBefore); coralCache.SetValue(null, coralCacheBefore); coralModel.SetValue(null, coralModelBefore);
        }
    }

    static string VegContextName(WorldGenerationContext c, VegGen a, VegGen b)
        => c == null ? "none" : ReferenceEquals(c, a.Context) ? "A's" : ReferenceEquals(c, b.Context) ? "B's" : "another";

    static void VegSequential()
    {
        var table = new List<string>();
        foreach (var s in VegStates())
        {
            VegReset();
            var a = VegRegistrar("A"); var b = VegRegistrar("B");
            var expectedContext = s.Setup(a, b);
            Check(ReferenceEquals(WorldGenerationContext.Current, expectedContext),
                $"vegetation lifecycle '{s.Name}': the published context is {VegContextName(WorldGenerationContext.Current, a, b)}, expected {VegContextName(expectedContext, a, b)}");
            foreach (var g in new[] { a, b }) { g.Api.Clear(); g.Log.Clear(); }
            string coral = CoralReached(), tree = TreeOutcome(new[] { a, b });
            table.Add($"{s.Name}: {coral},{tree}");
            Check(coral == s.Coral, $"vegetation lifecycle '{s.Name}': the coral hook reached {coral}, expected {s.Coral}");
            Check(tree == s.Tree, $"vegetation lifecycle '{s.Name}': the tree pick reached {tree}, expected {s.Tree}");
            foreach (var g in new[] { a, b })
                Check(g.Api.IsEmpty, $"vegetation lifecycle '{s.Name}': no hook calls generator {g.Name}'s API (the water table is looked up lazily; found {string.Join("; ", g.Api)})");
            a.Gen.Dispose(); b.Gen.Dispose();
        }
        VegReset();
        Console.WriteLine("vegetation lifecycle (coral,tree): " + string.Join(" | ", table));
    }

    /// <summary>A live generator whose model is not there: the coral hook stays out (its Model check), the tree pick goes
    /// in and fails on its generator's logger.</summary>
    static void VegNoModel()
    {
        VegReset();
        var a = VegRegistrar("A", withModel: false); var b = VegRegistrar("B");
        VegStart(a); VegLive(a);
        string coral = CoralReached(), tree = TreeOutcome(new[] { a, b });
        Check(coral == "none", $"vegetation lifecycle 'A live, no model': the coral hook reached {coral}, expected none");
        Check(tree == "A", $"vegetation lifecycle 'A live, no model': the tree pick reached {tree}, expected A");
        Check(a.Api.IsEmpty, "vegetation lifecycle 'A live, no model': no hook calls the API");
        a.Gen.Dispose(); b.Gen.Dispose(); VegReset();
    }

    /// <summary>One chunk scope held open while A gives way to B: each pick reads the generator current at that pick.</summary>
    static void VegScopeSpan()
    {
        VegReset();
        var a = VegRegistrar("A"); var b = VegRegistrar("B"); var gens = new[] { a, b };
        EarthTrees.ChunkPrefix(vegOwner, 7, 8, out var scope);
        string first, second, third;
        try
        {
            VegStart(a); VegLive(a);
            first = TreeOutcome(gens, openScope: false);
            a.Gen.Dispose(); VegStart(b); VegLive(b);
            second = TreeOutcome(gens, openScope: false);
            VegRefuse(b);
            third = TreeOutcome(gens, openScope: false);
        }
        finally { EarthTrees.ChunkFinalizer(scope); }
        Check(first == "A" && second == "B" && third == "none",
            $"vegetation lifecycle 'one chunk scope across A, B, B refused': the tree picks reached {first}, {second}, {third}, expected A, B, none");
        b.Gen.Dispose(); VegReset();
        Console.WriteLine($"vegetation scope span: one chunk scope, picks reached {first}, {second}, {third}");
    }

    /// <summary>EA-0346: the animals' own limits come back when their generator is set up again or ends, whatever else the set-up
    /// then finds, and a late end of an older one leaves the limits a newer one opened.</summary>
    static void AnimalLimitsLifecycle()
    {
        VegReset();
        var a = VegRegistrar("A"); var b = VegRegistrar("B");
        var root = new EarthRoot { Params = new EarthParams { Enabled = false } };
        foreach (var g in new[] { a, b }) typeof(EarthWorldGen).GetField("root", Any).SetValue(g.Gen, root);
        var moose = new WorldGenSpawnConditions { MaxTemp = -4, MinForest = .25f };
        var open = typeof(AnimalLimits).GetMethod("Take", Any);
        // as AnimalLimits.Lift leaves them (its own part is checked in PatchVanillaTests)
        void Open(VegGen v)
        {
            typeof(AnimalLimits).GetField("openFor", Any).SetValue(null, v.Context);
            typeof(AnimalLimits).GetField("own", Any).SetValue(null, new Dictionary<BaseSpawnConditions, ClimateSpawnCondition>(ReferenceEqualityComparer.Instance));
            open.Invoke(null, new object[] { moose });
            Check(moose.MaxTemp > 100 && moose.MinForest == 0, "animal limits: open in " + v.Name);
        }
        bool Own() => moose.MaxTemp == -4 && moose.MinForest == .25f;
        Open(a);
        typeof(EarthWorldGen).GetMethod("InitWorldGen", Any, Type.EmptyTypes).Invoke(a.Gen, null);
        Check(Own(), "animal limits: the game's own again when world generation is set up anew");
        VegContextModel(a, a.Model);
        Open(a); a.Gen.Dispose();
        Check(Own(), "animal limits: the game's own again when Earth ends");
        Open(b); a.Gen.Dispose();
        Check(!Own(), "animal limits: an older generator's late end leaves the newer one's");
        b.Gen.Dispose();
        Check(Own(), "animal limits: and the newer one's end puts them back");
        VegReset();
    }

    static readonly FieldInfo siteCellsF = typeof(EarthTrees).GetField("siteCells", Any), siteKeyF = typeof(EarthTrees).GetField("siteKey", Any),
        siteModelF = typeof(EarthTrees).GetField("siteModel", Any), siteReadyF = typeof(EarthTrees).GetField("siteReady", Any);

    /// <summary>The tree pick's site grid (ColumnSiteAt): a column of the chunk already in this thread's grid, for the same
    /// model, makes no water-table lookup; another model's grid makes the lookup (the positive control, through the API).
    /// Arguments are bound by parameter type, so the check holds whether the method takes the registrar or its narrow read.</summary>
    static void VegSiteGrid()
    {
        VegReset();
        var a = VegRegistrar("A");
        VegStart(a); VegLive(a);
        var method = typeof(EarthTrees).GetMethod("ColumnSiteAt", Any);
        int x = 1000, z = -2000;
        object[] Args()
        {
            var ints = new Queue<int>(new[] { x, z });
            return method.GetParameters().Select(p => p.ParameterType == typeof(int) ? ints.Dequeue()
                : p.ParameterType.IsInstanceOfType(a.Model) ? a.Model
                : p.ParameterType.IsInstanceOfType(a.Gen) ? (object)a.Gen
                : throw new InvalidOperationException("ColumnSiteAt parameter " + p.Name + " " + p.ParameterType)).ToArray();
        }
        object cells = siteCellsF.GetValue(null), key = siteKeyF.GetValue(null), model = siteModelF.GetValue(null), ready = siteReadyF.GetValue(null);
        try
        {
            siteCellsF.SetValue(null, Array.CreateInstance(siteCellsF.FieldType.GetElementType(), 16));
            siteKeyF.SetValue(null, ((long)(x >> 5) << 32) | (uint)(z >> 5));
            siteModelF.SetValue(null, VegIdA);
            siteReadyF.SetValue(null, false);
            a.Api.Clear();
            method.Invoke(null, Args());
            Check(a.Api.IsEmpty, $"vegetation site grid: a column of this thread's grid makes no water-table lookup (found {string.Join("; ", a.Api)})");
            siteModelF.SetValue(null, VegIdB);
            method.Invoke(null, Args());
            Check(a.Api.Any(l => l.Contains("ModLoader")), "vegetation site grid: another model's grid looks up the water table (positive control)");
        }
        finally { siteCellsF.SetValue(null, cells); siteKeyF.SetValue(null, key); siteModelF.SetValue(null, model); siteReadyF.SetValue(null, ready); }
        a.Gen.Dispose(); VegReset();
    }

    // ------------------------------------------------------------------------------------------------ concurrent readers

    const int VegReaders = 8, VegCallsPerPhase = 40;
    static readonly TimeSpan VegWait = TimeSpan.FromSeconds(10);

    /// <summary>Eight readers call both hooks while the writer makes A's and B's lifecycle writes one at a time, waiting in
    /// each state until every reader has made calls wholly inside it. An outcome is checked against the states its call
    /// overlapped (phase 2k: state k; 2k+1: the write from state k to k+1). Calls are counted per reader and state, so a
    /// call never counts for a later state.</summary>
    static void VegConcurrent()
    {
        VegReset();
        var a = VegRegistrar("A"); var b = VegRegistrar("B");
        var gens = new[] { a, b };
        var steps = new (string Name, Action Write, string Reaches)[]
        {
            ("none", () => { }, "none"),
            ("A installed", () => VegInstall(a), "none"),
            ("A started", VegClear, "none"),
            ("A published", () => VegPublish(a), "none"),
            ("A active", () => VegActive(a, true), "A"),
            ("B installed", () => VegInstall(b), "none"),
            ("B started", VegClear, "none"),
            ("B published", () => VegPublish(b), "none"),
            ("B active", () => VegActive(b, true), "B"),
            ("A disposed", () => a.Gen.Dispose(), "B"),
            ("B deactivated", () => VegActive(b, false), "none"),
            ("B withdrawn", () => VegWithdraw(b), "none"),
            ("B disposed", () => b.Gen.Dispose(), "none"),
        };
        int phase = 0;
        var inState = new int[VegReaders, steps.Length];
        var errors = new ConcurrentQueue<string>();
        long coralA = 0, coralB = 0, treeA = 0, treeB = 0, unnamed = 0, calls = 0;
        using var stop = new CancellationTokenSource();
        HashSet<string> Allowed(int p0, int p1)
        {
            var set = new HashSet<string>();
            for (int p = p0; p <= p1; p++) { set.Add(steps[p / 2].Reaches); if (p % 2 == 1) set.Add(steps[p / 2 + 1].Reaches); }
            return set;
        }
        var readers = Enumerable.Range(0, VegReaders).Select(r => new Thread(() =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    int p0 = Volatile.Read(ref phase);
                    string coral = CoralOutcome(VegIdA);
                    string tree = TreeOutcome(gens);
                    int p1 = Volatile.Read(ref phase);
                    var allowed = Allowed(p0, p1);
                    bool coralOk = allowed.Contains(coral);
                    bool treeOk = tree == "reached" ? allowed.Contains("A") || allowed.Contains("B") : allowed.Contains(tree);
                    if (!coralOk || !treeOk) errors.Enqueue($"phases {p0}-{p1} allow {string.Join(",", allowed)}: coral {coral}, tree {tree}");
                    if (coral == "A") Interlocked.Increment(ref coralA);
                    if (coral == "B") Interlocked.Increment(ref coralB);
                    if (tree == "A") Interlocked.Increment(ref treeA);
                    if (tree == "B") Interlocked.Increment(ref treeB);
                    if (tree == "reached") Interlocked.Increment(ref unnamed);
                    Interlocked.Increment(ref calls);
                    if (p0 == p1 && p0 % 2 == 0) Interlocked.Increment(ref inState[r, p0 / 2]);
                }
            }
            catch (Exception e) { errors.Enqueue("reader " + r + ": " + e); }
        }) { IsBackground = true }).ToList();
        readers.ForEach(t => t.Start());
        try
        {
            for (int k = 0; k < steps.Length; k++)
            {
                if (k > 0)
                {
                    Volatile.Write(ref phase, 2 * k - 1);
                    steps[k].Write();
                    Volatile.Write(ref phase, 2 * k);
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (Enumerable.Range(0, VegReaders).Any(r => Volatile.Read(ref inState[r, k]) < VegCallsPerPhase) && errors.IsEmpty)
                {
                    Check(sw.Elapsed < VegWait, $"vegetation concurrency: every reader made {VegCallsPerPhase} calls in state '{steps[k].Name}' within {VegWait.TotalSeconds} s");
                    Thread.Yield();
                }
            }
        }
        finally
        {
            stop.Cancel();
            int stuck = readers.Count(t => !t.Join(VegWait));   // background threads: a stuck one cannot keep the process alive
            Check(stuck == 0, $"vegetation concurrency: every reader stopped within {VegWait.TotalSeconds} s ({stuck} did not)");
            VegReset();
        }
        Check(errors.IsEmpty, "vegetation concurrency: " + string.Join(" / ", errors.Take(5)));
        Check(coralA > 0 && coralB > 0, $"vegetation concurrency: the coral hook reached A ({coralA}) and B ({coralB}) by name");
        Check(treeA > 0 && treeB > 0, $"vegetation concurrency: the tree pick reached A ({treeA}) and B ({treeB}) by name");
        foreach (var g in gens) Check(g.Api.IsEmpty, $"vegetation concurrency: no hook calls generator {g.Name}'s API");
        Console.WriteLine($"vegetation concurrency: {calls} calls by {VegReaders} readers over {steps.Length} states; coral reached A {coralA}, B {coralB}; tree reached A {treeA}, B {treeB}, unnamed {unnamed}");
    }

    // ------------------------------------------------------------------------------------------------ thread scopes

    /// <summary>Nested coral attempts and tree chunk scopes, the inner one ending in an exception (its finalizer still runs,
    /// as Harmony's does): the thread's state afterwards is the state before, the outer attempt's cached answers included.</summary>
    static void VegScopes()
    {
        VegReset();
        // coral: the attempt prefix and its finalizer (Earth stays out, so Allowed answers without a model)
        // an outer attempt starts from an empty cache: answers a finished attempt left on this thread are not reused
        var stale = new Dictionary<(int, int), bool> { [(vegPos.X, vegPos.Z)] = false };
        coralActive.SetValue(null, false); coralCache.SetValue(null, stale); coralModel.SetValue(null, VegIdA);
        object[] first = { vegPos, false, null };
        coralAttempt.Invoke(null, first);
        Check(stale.Count == 0, "coral scope: an outer attempt clears the answers an earlier attempt left in the cache");
        coralEnd.Invoke(null, new[] { first[2] });
        coralActive.SetValue(null, false); coralCache.SetValue(null, null); coralModel.SetValue(null, 0L);
        object[] outer = { vegPos, false, null };
        Check((bool)coralAttempt.Invoke(null, outer), "coral scope: the outer attempt lets vanilla run");
        Check((bool)coralActive.GetValue(null), "coral scope: the outer attempt turns the cache on");
        var outerCache = new Dictionary<(int, int), bool> { [(1, 2)] = false };   // what the outer attempt has cached so far
        coralCache.SetValue(null, outerCache); coralModel.SetValue(null, VegIdA);
        object[] inner = { vegPos, false, null };
        coralAttempt.Invoke(null, inner);
        try { throw new InvalidOperationException("planted failure inside the inner attempt"); }
        catch (InvalidOperationException) { }
        finally { coralEnd.Invoke(null, new[] { inner[2] }); }
        Check((bool)coralActive.GetValue(null), "coral scope: the inner attempt's finalizer leaves the outer cache on");
        Check(ReferenceEquals(coralCache.GetValue(null), outerCache) && outerCache.Count == 1 && (long)coralModel.GetValue(null) == VegIdA,
            "coral scope: the inner attempt keeps the outer attempt's cached answers and model");
        coralEnd.Invoke(null, new[] { outer[2] });
        Check(!(bool)coralActive.GetValue(null), "coral scope: the outer finalizer turns the cache off");
        coralCache.SetValue(null, null); coralModel.SetValue(null, 0L);
        // trees: two chunk scopes, the inner one failing
        var ctxSet = typeof(EarthTrees).GetField("ctxSet", Any); var ctxOwner = typeof(EarthTrees).GetField("ctxOwner", Any);
        var ctxX = typeof(EarthTrees).GetField("ctxX", Any); var ctxZ = typeof(EarthTrees).GetField("ctxZ", Any);
        var other = (GenVegetationAndPatches)RuntimeHelpers.GetUninitializedObject(typeof(GenVegetationAndPatches));
        int x0 = (int)ctxX.GetValue(null), z0 = (int)ctxZ.GetValue(null);
        Check(!(bool)ctxSet.GetValue(null) && ctxOwner.GetValue(null) == null, "tree scope: none before");
        EarthTrees.ChunkPrefix(vegOwner, 1, 2, out var s1);
        EarthTrees.ChunkPrefix(other, 5, 6, out var s2);
        try { throw new InvalidOperationException("planted failure inside the inner chunk"); }
        catch (InvalidOperationException) { }
        finally { EarthTrees.ChunkFinalizer(s2); }
        Check((bool)ctxSet.GetValue(null) && ReferenceEquals(ctxOwner.GetValue(null), vegOwner), "tree scope: the inner finalizer restores the outer owner");
        Check((int)ctxX.GetValue(null) == 1 && (int)ctxZ.GetValue(null) == 2, $"tree scope: the inner finalizer restores the outer chunk (found {ctxX.GetValue(null)},{ctxZ.GetValue(null)})");
        EarthTrees.ChunkFinalizer(s1);
        Check(!(bool)ctxSet.GetValue(null) && ctxOwner.GetValue(null) == null, "tree scope: the outer finalizer restores none");
        Check((int)ctxX.GetValue(null) == x0 && (int)ctxZ.GetValue(null) == z0, "tree scope: the outer finalizer restores the chunk before");
        Console.WriteLine("vegetation scopes: coral attempts and tree chunk scopes restore their thread state through an exception");
    }
}
