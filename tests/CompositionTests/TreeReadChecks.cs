// SU-0013 V-R-Trees: successful hook witnesses, separate from the lifecycle failure-log witness.
// Test fixtures populate the existing thread climate cache to avoid loading world data; Pick itself, the catalogue,
// variant compilation, random draws, generator lookup and result construction are production code.
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    static BlockPos treeReadPos = new(185, 200, 85);
    static TreeGenProperties treeReadProps;
    static TreeGeneratorsUtil treeReadGenerators;
    static IWorldGenBlockAccessor treeReadAccessor;
    static ref BlockPos TreeReadPosition(GenVegetationAndPatches _) => ref treeReadPos;
    static ref TreeGenProperties TreeReadProperties(WgenTreeSupplier _) => ref treeReadProps;
    static ref TreeGeneratorsUtil TreeReadGenerators(WgenTreeSupplier _) => ref treeReadGenerators;
    static ref IWorldGenBlockAccessor TreeReadAccessor(GenVegetationAndPatches _) => ref treeReadAccessor;

    sealed class TreeReadGenerator : ITreeGenerator
    {
        public void GrowTree(IBlockAccessor accessor, BlockPos pos, TreeGenParams pars, IRandom random) => throw new NotSupportedException();
    }

    // The generator utility calls only sapi.World.TreeGenerators. No game is started.
    public class TreeReadApi : DispatchProxy
    {
        internal object World;
        internal Vintagestory.API.Datastructures.OrderedDictionary<AssetLocation, ITreeGenerator> Generators;
        protected override object Invoke(MethodInfo m, object[] args) => m.Name switch
        {
            "get_World" => World,
            "get_TreeGenerators" => Generators,
            _ => throw new InvalidOperationException("unexpected successful tree fixture API: " + m.Name)
        };
    }

    static void TreeCache(TerrainModel model, bool regional)
    {
        void Set(string name, object value) => typeof(EarthTrees).GetField(name, Any).SetValue(null, value);
        Set("cachedKey", ((long)5 << 32) | 2U); Set("cachedModel", model.CacheId); Set("cachedRegional", regional);
        Set("cachedFactors", Enumerable.Repeat(1f, RegionalTreePicker.Groups).ToArray()); Set("cachedFactorsReady", true);
        Set("cachedCold", 5f); Set("cachedWarm", 20f); Set("cachedDry", 0f); Set("cachedRain", 128f);
        Set("cachedSea", false); Set("cachedSoil", default(TreeSite));
    }

    static TerrainModel TreeReadModel(int height)
    {
        var m = DryModel();
        typeof(TerrainModel).GetField("Geometry", Any).SetValue(m, new EarthGeometry
            { RingLength = 360, EquatorZ = 90, BlocksPerDegreeZ = 1, SeamLon0 = -180 });
        typeof(TerrainModel).GetField("Vertical", Any).SetValue(m, VerticalScale.ForWorld(height, 165));
        return m;
    }

    static RegionalTreeCatalog TreeReadCatalog(string generator) => new(
        "{\"version\":2,\"entries\":[" + string.Join(",", new[] { "witness-a", "witness-b" }.Select(g =>
            "{\"provider\":\"vanilla\",\"generators\":[\"game:" + g
            + "\"],\"taxa\":[\"" + g + "\"],\"taxonIds\":[\"" + g + "\"],\"regions\":[\"A\"],\"cultivated\":"
            + (g != generator ? "true" : "false") + "}")) + "],\"analogues\":[]}",
        """{"version":1,"regions":[{"code":"A","name":"A","polygons":[[[[0,0],[10,0],[10,10],[0,10],[0,0]]]]}]}""", null);

    static void TreeHostCatalog(EarthMapSystem host, RegionalTreeCatalog catalog)
        => typeof(EarthMapSystem).GetProperty("RegionalTrees").GetSetMethod(true).Invoke(host, new object[] { catalog });

    internal static void TreeReads()
    {
        var instance = vegInstance.GetValue(null); var context = WorldGenerationContext.Current;
        var fields = typeof(EarthTrees).GetFields(Any).Where(f => f.IsStatic && f.IsDefined(typeof(ThreadStaticAttribute), false)).ToArray();
        var saved = fields.Select(f => f.GetValue(null)).ToArray();
        var roadFields = typeof(RoadPass).GetFields(Any).Where(f => f.IsStatic && f.IsDefined(typeof(ThreadStaticAttribute), false)).ToArray();
        var savedRoad = roadFields.Select(f => f.GetValue(null)).ToArray();
        var oldPosition = EarthTrees.positionRef; var oldProps = EarthTrees.propsRef;
        var oldGenerators = EarthTrees.generatorsRef; var oldAccessor = EarthTrees.accessorRef;
        try
        {
            EarthTrees.positionRef = TreeReadPosition; EarthTrees.propsRef = TreeReadProperties;
            EarthTrees.generatorsRef = TreeReadGenerators; EarthTrees.accessorRef = TreeReadAccessor;
            var world = DispatchProxy.Create<IServerWorldAccessor, TreeReadApi>();
            var api = DispatchProxy.Create<ICoreServerAPI, TreeReadApi>();
            ((TreeReadApi)(object)api).World = world;
            var first = new TreeReadGenerator(); var second = new TreeReadGenerator();
            ((TreeReadApi)(object)world).Generators = new() { [new("game:witness-a")] = first, [new("game:witness-b")] = second };
            treeReadGenerators = (TreeGeneratorsUtil)RuntimeHelpers.GetUninitializedObject(typeof(TreeGeneratorsUtil));
            typeof(TreeGeneratorsUtil).GetField("sapi", Any).SetValue(treeReadGenerators, api);
            TreeVariant Variant(string code) { var v = new TreeVariant { Generator = new(code), Weight = 1, MinHeight = .45f, MaxHeight = .6f,
                MinSize = .75f, MaxSize = .75f, SuitabilitySizeBonus = 0 }; v.AfterDeserialization(default); return v; }
            var variants = new[] { Variant("game:witness-a") };
            treeReadProps = new TreeGenProperties { TreeGens = variants, ShrubGens = Array.Empty<TreeVariant>() };
            var a = VegRegistrar("A"); var host = new EarthMapSystem();
            typeof(EarthWorldGen).GetField("core", Any).SetValue(a.Gen, host);
            a.Model = TreeReadModel(384);
            typeof(EarthWorldGen).GetField("model", Any).SetValue(a.Gen, a.Model);
            var wrongModel = TreeReadModel(1024);
            VegContextModel(a, wrongModel); VegStart(a); VegLive(a);
            TreeGenInstance Pick(string witness)
            {
                TreeCache(a.Model, ((IPassState.ICurrent)a.Gen).RegionalTrees != null);
                EarthTrees.ChunkPrefix(vegOwner, 5, 2, out var scope);
                try
                {
                    for (int attempt = 0; attempt < 64; attempt++)
                    {
                        TreeGenInstance result = vegSentinel;
                        bool run = EarthTrees.PickPrefix(vegSupplier, new LCGRandom(7 + attempt), variants, (128 << 16) | (128 << 8), 128, 200, false, ref result);
                        Check(!run && !ReferenceEquals(result, vegSentinel), witness + ": Earth decides without a fallback exception");
                        if (result != null) return result;
                    }
                    Check(false, witness + ": hook returns a successful Earth pick within 64 attempts");
                    return null;
                }
                finally { EarthTrees.ChunkFinalizer(scope); }
            }
            var resultA = Pick("tree registrar model");
            Check(ReferenceEquals(resultA.treeGen, first) && resultA.size == .75f,
                "tree registrar model: successful result uses registrar model despite the context's 1024-high model");
            // Positive control: the context model's height rejects both variants in the same production picker.
            typeof(EarthWorldGen).GetField("model", Any).SetValue(a.Gen, wrongModel);
            TreeCache(wrongModel, false);
            EarthTrees.ChunkPrefix(vegOwner, 5, 2, out var controlScope);
            try
            {
                TreeGenInstance control = vegSentinel;
                bool run = EarthTrees.PickPrefix(vegSupplier, new LCGRandom(7), variants, (128 << 16) | (128 << 8), 128, 200, false, ref control);
                Check(!run && control == null, "tree registrar model: the other model rejects (positive control, no fallback exception)");
            }
            finally { EarthTrees.ChunkFinalizer(controlScope); }
            typeof(EarthWorldGen).GetField("model", Any).SetValue(a.Gen, a.Model);
            // First load after publication, then A -> B -> A with the same variants, no release/reset between picks.
            variants = new[] { Variant("game:witness-a"), Variant("game:witness-b") };
            treeReadProps.TreeGens = variants;
            var catalogueA = TreeReadCatalog("witness-a"); TreeHostCatalog(host, catalogueA);
            Check(ReferenceEquals(Pick("tree live catalogue").treeGen, first), "tree live catalogue: load after publication selects A");
            var catalogueB = TreeReadCatalog("witness-b"); TreeHostCatalog(host, catalogueB);
            var resultB = Pick("tree live catalogue");
            Check(ReferenceEquals(resultB.treeGen, second), "tree live catalogue: replacement after publication selects the replacement's generator");
            TreeHostCatalog(host, catalogueA);
            Check(ReferenceEquals(Pick("tree live catalogue").treeGen, first), "tree live catalogue: A -> B -> A remains live");
            var replacement = VegRegistrar("B"); replacement.Model = a.Model;
            typeof(EarthWorldGen).GetField("model", Any).SetValue(replacement.Gen, a.Model);
            typeof(EarthWorldGen).GetField("core", Any).SetValue(replacement.Gen, host);
            VegContextModel(replacement, a.Model);
            VegRefuse(a); VegStart(replacement); VegLive(replacement);
            Check(ReferenceEquals(Pick("tree current snapshot").treeGen, first),
                "tree current snapshot: a new pick follows the replacement registrar after A deactivates");
            VegInstall(a);
            TreeCoverage(a);
            replacement.Gen.Dispose();
            a.Gen.Dispose();
            Console.WriteLine("tree successful witnesses: registrar model=1, rejecting model control=1, live catalogue replacements=2");
            TreeReadSequential();
            TreeCoverageReport();
            TreeSiteFailure();
            TreeSiteForwarder();
        }
        finally
        {
            EarthTrees.ReleasePickers();
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            for (int i = 0; i < roadFields.Length; i++) roadFields[i].SetValue(null, savedRoad[i]);
            EarthTrees.positionRef = oldPosition; EarthTrees.propsRef = oldProps;
            EarthTrees.generatorsRef = oldGenerators; EarthTrees.accessorRef = oldAccessor;
            vegInstance.SetValue(null, instance); WorldGenerationContext.Publish(context);
            treeReadProps = null; treeReadGenerators = null; treeReadAccessor = null;
        }
    }

    static void TreeCoverage(VegGen a)
    {
        var old = typeof(EarthTrees).GetMethod("LoadedTreesPostfix", Any);
        var bridge = typeof(PatchVanilla).GetMethod("LoadedTreesPostfix", Any);
        Check(old == null && bridge != null, "tree coverage: the LoadTrees postfix is PatchVanilla.LoadedTreesPostfix only");
        var pickers = typeof(EarthTrees).GetField("pickers", Any);
        Check(((Array)pickers.GetValue(null)).Length > 0, "tree coverage: positive control has compiled pickers before LoadTrees");
        VegActive(a, false); VegClear(); a.Log.Clear();
        bridge.Invoke(null, new object[] { vegSupplier });
        Check(a.Log.Count(l => l.Contains(".Notification|") && l.EndsWith("|Earth tree adapter coverage: {0}/{1} registered natural generators mapped; {2} regional analogue rules.", StringComparison.Ordinal)) == 1
            && a.Log.Count(l => l.Contains("coverage", StringComparison.Ordinal)) == 1,
            "tree coverage: reports before context publication and activation, exactly once");
        Check(((Array)pickers.GetValue(null)).Length == 0, "tree coverage: clears existing compiled pickers before reporting");
        var il = Instructions(bridge, out bool complete);
        Check(bridge.IsStatic && complete, "tree coverage: host bridge is a readable static method");
        Check(il.Count(x => x.Op == OpCodes.Ldsfld && bridge.Module.ResolveField((int)x.Operand).DeclaringType == typeof(EarthWorldGen)
            && bridge.Module.ResolveField((int)x.Operand).Name == "Instance") == 1, "tree coverage: host bridge snapshots Instance once");
        var calls = il.Where(x => x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt).Select(x => Resolve(bridge, x)).ToArray();
        Check(calls.FirstOrDefault()?.DeclaringType == typeof(EarthTrees) && calls[0].Name == "ReleasePickers",
            "tree coverage: host bridge releases pickers before any other call");
        Check(!calls.Any(c => c?.Name == "get_Active"), "tree coverage: host bridge never tests Active");
        foreach (var x in il.Where(x => x.Op.OperandType == OperandType.InlineField))
        {
            var f = bridge.Module.ResolveField((int)x.Operand);
            Check(x.Op == OpCodes.Ldsfld && f.DeclaringType == typeof(EarthWorldGen) && f.Name == "Instance",
                "tree coverage: stateless host bridge only reads EarthWorldGen.Instance");
        }
        Console.WriteLine("tree coverage witness: inactive registrar, no published context, report=1, picker release=1");
    }

    static void TreeReadSequential()
    {
        int reads = 0;
        foreach (var s in VegStates())
        {
            VegReset(); var a = VegRegistrar("A"); var b = VegRegistrar("B");
            var road = (RoadPass)RuntimeHelpers.GetUninitializedObject(typeof(RoadPass));
            typeof(RoadPass).GetField("vergeOwner", Any).SetValue(null, road);
            typeof(RoadPass).GetField("vergeKey", Any).SetValue(null, ((long)(185 & ~31) << 32) | (uint)(85 & ~31));
            typeof(RoadPass).GetField("vergeScratch", Any).SetValue(null, Enumerable.Repeat(true, 1024).ToArray());
            // Distinct live seed/trace sources on each registrar; constructor and publication must never look up WaterTable.
            foreach (var (g, seed, trace) in new[] { (a, 17L, false), (b, 29L, true) })
            {
                var root = new EarthRoot();
                typeof(EarthRoot).GetProperty("Params").GetSetMethod(true).Invoke(root, new object[] { new EarthParams { NoiseSeed = seed } });
                var config = new EarthMapConfig();
                config.SelfTest.Enabled = trace;
                typeof(EarthRoot).GetProperty("Config").GetSetMethod(true).Invoke(root, new object[] { config });
                typeof(EarthWorldGen).GetField("root", Any).SetValue(g.Gen, root);
                // Both catalogues arrive after this registrar's context was constructed.
                var host = new EarthMapSystem();
                TreeHostCatalog(host, TreeReadCatalog(g.Name == "A" ? "witness-a" : "witness-b"));
                typeof(EarthMapSystem).GetProperty("DesertTreeRanges", Any).GetSetMethod(true).Invoke(host,
                    new object[] { TreeReadCatalog(g.Name == "A" ? "witness-b" : "witness-a") });
                typeof(EarthWorldGen).GetField("core", Any).SetValue(g.Gen, host);
            }
            s.Setup(a, b);
            typeof(EarthWorldGen).GetField("roads", Any).SetValue(b.Gen, road);
            Check(a.Api.IsEmpty && b.Api.IsEmpty, "tree live reads '" + s.Name + "': no context constructor/publication water-table lookup");
            object current = WorldGenerationContext.Current?.Passes.Current;
            var registrar = (EarthWorldGen)vegInstance.GetValue(null);
            Check(WorldGenerationContext.Current == null ? current == null : ReferenceEquals(current, registrar),
                "tree live reads '" + s.Name + "': Passes.Current follows Instance when published");
            if (current != null)
            {
                var iface = typeof(IPassState.ICurrent);
                foreach (string name in new[] { "NoiseSeed", "RegionalTrees", "DesertTreeRanges", "TraceTreeSelections", "Logger" })
                {
                    object Actual() => name == "Logger" ? registrar.Mod.Logger : typeof(EarthWorldGen).GetProperty(name, Any).GetValue(registrar);
                    object narrow = iface.GetProperty(name).GetValue(current);
                    object actual = Actual();
                    Check(name is "NoiseSeed" or "TraceTreeSelections" ? Equals(narrow, actual) : ReferenceEquals(narrow, actual),
                        "tree live reads '" + s.Name + "': " + name + " matches this registrar"); reads++;
                }
                var liveRoot = (EarthRoot)typeof(EarthWorldGen).GetField("root", Any).GetValue(registrar);
                long seed = liveRoot.Params.NoiseSeed;
                bool trace = liveRoot.Config.SelfTest.Enabled;
                liveRoot.Params.NoiseSeed = seed + 1000;
                liveRoot.Config.SelfTest.Enabled = !trace;
                object Read(string name) => iface.GetProperty(name).GetValue(current);
                Check((long)Read("NoiseSeed") == seed + 1000, "tree live reads '" + s.Name + "': seed changes after publication remain live"); reads++;
                Check((bool)Read("TraceTreeSelections") == !trace, "tree live reads '" + s.Name + "': trace changes after publication remain live"); reads++;
                liveRoot.Params.NoiseSeed = seed; liveRoot.Config.SelfTest.Enabled = trace;
                bool expectedRoad = registrar.Roads?.TreesOff(185, 85) == true;
                Check(expectedRoad == ReferenceEquals(registrar, b.Gen)
                    && ((IPassState.ICurrent)current).TreesOff(185, 85) == expectedRoad,
                    "tree live reads '" + s.Name + "': TreesOff matches this registrar"); reads++;
                Check(a.Api.IsEmpty && b.Api.IsEmpty, "tree live reads '" + s.Name + "': seed, trace, catalogues, road and logger do not look up water");
            }
            // This road fixture supplies only the already-computed verge; it has no reporting/layout inputs.
            typeof(EarthWorldGen).GetField("roads", Any).SetValue(b.Gen, null);
            a.Gen.Dispose(); b.Gen.Dispose();
        }
        VegReset();
        Console.WriteLine($"tree sequential live reads: {reads} seed/trace/catalogue/road/logger comparisons (the lazy WaterTable controls run in the full suite's vegetation site grid)");
    }

    // (Kimi's review of V-R-Trees, P2) exact log witnesses: the coverage report's lines, their order and its catch path, and
    // the column-site failure's line, each by method, format string and arguments.
    public class TreeLog : DispatchProxy
    {
        internal List<string> Lines;
        static string Arg(object o) => o switch { null => "null", Exception e => e.GetType().Name + "(" + e.Message + ")", _ => Convert.ToString(o, CultureInfo.InvariantCulture) };
        protected override object Invoke(MethodInfo m, object[] args)
        {
            var rest = args.Length == 2 && args[1] is object[] values ? values : args.Skip(1).ToArray();
            Lines.Add(m.Name + "|" + (args.Length > 0 ? Arg(args[0]) : "") + "|" + string.Join("|", rest.Select(Arg)));
            return m.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
        }
        internal static ILogger Make(out List<string> lines)
        {
            var log = DispatchProxy.Create<ILogger, TreeLog>();
            ((TreeLog)(object)log).Lines = lines = new List<string>();
            return log;
        }
    }

    static void TreeCoverageReport()
    {
        var oldProps = EarthTrees.propsRef;
        var catalog = TreeReadCatalog("witness-a");
        var warnings = typeof(RegionalTreeCatalog).GetField("<Warnings>k__BackingField", Any);
        var savedWarnings = warnings.GetValue(catalog);
        try
        {
            EarthTrees.propsRef = TreeReadProperties;
            TreeVariant V(string code) => new TreeVariant { Generator = new(code) };
            treeReadProps = new TreeGenProperties { TreeGens = new[] { V("game:witness-a"), V("game:unknown-x"), V("game:unknown-y") },
                ShrubGens = new[] { V("game:witness-a"), null } };
            warnings.SetValue(catalog, new List<string> { "first warning", "second warning" });
            var log = TreeLog.Make(out var lines);
            EarthTrees.ReportCoverage(vegSupplier, catalog, log);
            string[] expected =
            {
                "Notification|Earth tree adapter coverage: {0}/{1} registered natural generators mapped; {2} regional analogue rules.|1|3|0",
                "Warning|Earth tree rules reference absent generators (provider may have changed): {0}|game:witness-b",
                "Warning|Earth has no geographic adapter for these generators; their provider rules remain active: {0}|game:unknown-x, game:unknown-y",
                "Warning|Earth tree data: {0}|first warning",
                "Warning|Earth tree data: {0}|second warning",
            };
            Check(lines.SequenceEqual(expected), "tree coverage report: notification, absent, unknown and data warnings exactly, in order (found "
                + string.Join(" / ", lines) + ")");
            treeReadProps = null;
            log = TreeLog.Make(out lines);
            EarthTrees.ReportCoverage(vegSupplier, catalog, log);
            Check(lines.SequenceEqual(new[] { "Warning|Earth tree adapter coverage could not be checked: {0}|" + new NullReferenceException().Message }),
                "tree coverage report: a failure is caught and warned once, exactly (found " + string.Join(" / ", lines) + ")");
        }
        finally { warnings.SetValue(catalog, savedWarnings); EarthTrees.propsRef = oldProps; treeReadProps = null; }
        Console.WriteLine("tree coverage report: 5 lines in order (1 notification, 4 warnings); the catch path's one warning");
    }

    sealed class TreeThrowingSites : IColumnSites
    {
        internal int Calls;
        public bool SiteGrid(int chunkX, int chunkZ, int n, SiteNiche.Column[] into) { Calls++; throw new InvalidOperationException("planted site failure"); }
    }

    public class TreeSiteCurrent : DispatchProxy
    {
        internal IColumnSites Water; internal ILogger Logger;
        protected override object Invoke(MethodInfo m, object[] args) => m.Name switch
        {
            "get_WaterTable" => Water,
            "get_Logger" => Logger,
            _ => throw new InvalidOperationException("unexpected site read: " + m.Name)
        };
    }

    static void TreeSiteFailure()
    {
        var errors = typeof(EarthTrees).GetField("siteErrors", Any);
        var savedErrors = errors.GetValue(null);
        var at = typeof(EarthTrees).GetMethod("ColumnSiteAt", Any);
        try
        {
            errors.SetValue(null, 0);
            var model = DryModel();
            typeof(TerrainModel).GetField("CacheId", Any).SetValue(model, -7199L);
            typeof(EarthTrees).GetField("siteModel", Any).SetValue(null, 0L);
            var current = DispatchProxy.Create<IPassState.ICurrent, TreeSiteCurrent>();
            var sites = new TreeThrowingSites(); var log = TreeLog.Make(out var lines);
            ((TreeSiteCurrent)(object)current).Water = sites; ((TreeSiteCurrent)(object)current).Logger = log;
            var first = (SiteNiche.Column)at.Invoke(null, new object[] { current, model, 40, 70 });
            var second = (SiteNiche.Column)at.Invoke(null, new object[] { current, model, 40 + 32, 70 });
            Check(sites.Calls == 2 && first.Equals(default(SiteNiche.Column)) && second.Equals(default(SiteNiche.Column)),
                "tree site failure: each cache miss asks the water table once and a failure gives the soil-grid default");
            Check(lines.SequenceEqual(new[] { "Error|Earth trees: the column site failed; trees use the soil grid. {0}|InvalidOperationException(planted site failure)" }),
                "tree site failure: the first failure is logged once, exactly (found " + string.Join(" / ", lines) + ")");
        }
        finally { errors.SetValue(null, savedErrors); }
        Console.WriteLine("tree site failure: 2 failing site grids, 1 exact error line");
    }

    static void TreeSiteForwarder()
    {
        var map = typeof(EarthWaterTable).GetInterfaceMap(typeof(IColumnSites));
        Check(map.InterfaceMethods.Length == 1, "tree site forwarder: IColumnSites has one member");
        var target = map.TargetMethods[0];
        Check(target.DeclaringType == typeof(EarthWaterTable) && target.IsPrivate && target.Name.Contains('.'),
            $"tree site forwarder: EarthWaterTable implements IColumnSites.SiteGrid explicitly (found {target.DeclaringType?.Name}.{target.Name})");
        var il = Instructions(target, out bool complete);
        Check(complete && il.Count > 0, "tree site forwarder: its body read to the end");
        OneCallForwarder(target, il, "SiteGrid", "tree site forwarder: IColumnSites.SiteGrid", typeof(EarthWaterTable));
        Console.WriteLine("tree site forwarder: IColumnSites.SiteGrid forwards to EarthWaterTable.SiteGrid");
    }
}
