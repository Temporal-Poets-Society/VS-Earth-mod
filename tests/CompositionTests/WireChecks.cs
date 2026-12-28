// SU-0013 V-R-Wire: target.md 20.2 and 20.7 items 4-5. These are behavioural checks on both sides of V-Narrow-Wire.
// Only the new Wire members/held delegates are conditional. The host Start, WorldReady callbacks, table application,
// gate builders and Harmony hooks are real. PatchVanilla's application is replaced with a recorder, not game patches.
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    static readonly TimeSpan WireTimeout = TimeSpan.FromSeconds(10);
    static readonly FieldInfo wirePlantState = typeof(EarthPlants).GetField("state", Any);
    static readonly FieldInfo wireFaunaState = typeof(EarthFaunaSystem).GetField("state", Any);
    static object WireGet(object target, string name) => target.GetType().GetField(name, Any).GetValue(target);
    static void WireSet(object target, string name, object value) => target.GetType().GetField(name, Any).SetValue(target, value);
    static void WireCall(object target, string name, params object[] args) => target.GetType().GetMethod(name, Any).Invoke(target, args);

    /// <summary>One configured game-interface stand-in. Unexpected calls fail rather than silently advancing startup.</summary>
    public class WireProxy : DispatchProxy
    {
        internal System.Func<MethodInfo, object[], object> Answer;
        internal static T Make<T>(System.Func<MethodInfo, object[], object> answer) where T : class
        {
            var proxy = Create<T, WireProxy>();
            ((WireProxy)(object)proxy).Answer = answer;
            return proxy;
        }
        protected override object Invoke(MethodInfo method, object[] args) => Answer(method, args);
    }

    sealed class WireTable : IBoundTable
    {
        internal int Applies;
        public void Apply() => Applies++;
        public bool On => true;
        public string StillInPlace() => null;
        public void Release() => throw new Exception("wire oracle: wiring must not release a table");
    }

    sealed class WireCountTable(IBoundTable inner) : IBoundTable
    {
        internal int Applies;
        public void Apply() { Applies++; inner.Apply(); }
        public bool On => inner.On;
        public string StillInPlace() => inner.StillInPlace();
        public void Release() => throw new Exception("wire binding: no additional table Release is allowed");
    }

    // Tiny real catalogues: all plant patches map to one taxon; the controlled fauna codes are deliberately unknown,
    // so the real hooks veto without needing terrain/climate files. The plant position is beyond the model's poles.
    const string WireRegions = """
        {"version":1,"regions":[{"code":"GRB","name":"test","polygons":[[[[-2,50],[2,50],[2,54],[-2,54],[-2,50]]]]}]}
        """;
    const string WirePlacement = """
        {"version":1,"taxa":[{"id":"wire","name":"wire","kind":"wild","regions":["GRB"],
          "climate":{"minTemp":-100,"maxTemp":100,"minRain":0,"maxRain":255}}],
         "mappings":[{"provider":"game","path":"blockPatch","prefix":"wire-","taxon":"wire"}]}
        """;
    static string WireFaunaJson => "{\"version\":" + RegionalFaunaCatalog.RulesVersion
        + ",\"providers\":[{\"id\":\"wireprovider\",\"version\":\"1.0.0\"}],\"entries\":[]}";
    const int WireEntries = 32;

    sealed class WireWorld
    {
        internal readonly EarthMapSystem Host = new();
        internal readonly EarthFaunaSystem Fauna = new();
        internal readonly EarthPlants Plants = new();
        internal readonly EarthPlacement Placement = new();
        internal readonly EarthRoot Root;
        internal readonly ICoreServerAPI Api;
        internal readonly List<Action> Ready = new();
        internal readonly ConcurrentQueue<string> Log = new();
        internal readonly List<string> Events = new();
        internal readonly List<(PatchVanilla Table, Harmony Owner)> Created = new();
        internal readonly List<(PatchVanilla Table, PatchVanilla.Feature[] Features)> Applied = new();
        internal readonly List<(PatchVanilla Table, PatchVanilla.Feature Feature)> Asked = new();
        internal readonly BlockPatchConfig Patches;
        internal readonly EntityProperties[] Entities;
        internal PlacementCatalogue Late;
        internal TerrainModel Model;
        internal bool FaunaOn = true, TreesOn, ThrowFauna;
        internal int PlacementReads, FaunaBinds, PlantBinds, CatalogueCalls;
        internal WireCountTable FaunaTable, PlantTable, TreeTable;

        internal WireWorld()
        {
            Root = (EarthRoot)WireGet(Host, "root");
            var logger = WireProxy.Make<ILogger>((m, a) =>
            {
                Log.Enqueue(m.Name + ": " + string.Join(" | ", a.Select(v => v is object[] values ? string.Join(" | ", values.Select(x => x?.ToString())) : v?.ToString())));
                return m.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
            });
            var mod = new TestMod();
            typeof(Mod).GetProperty("Logger").SetValue(mod, logger);
            typeof(Mod).GetProperty("Info").SetValue(mod, new ModInfo { ModID = "wireprovider", Version = "1.0.0" });
            foreach (var system in new ModSystem[] { Host, Fauna, Plants }) typeof(ModSystem).GetProperty("Mod").SetValue(system, mod);
            Entities = Enumerable.Range(0, WireEntries).Select(i => new EntityProperties { Code = new AssetLocation("wireprovider:unknown-" + i) }).ToArray();
            Patches = new BlockPatchConfig { Patches = Enumerable.Range(0, WireEntries).Select(i => new BlockPatch
            {
                blockCodes = new[] { new AssetLocation("game:wire-" + i) }, Placement = EnumBlockPatchPlacement.UnderWater
            }).ToArray() };
            var systems = new Dictionary<Type, ModSystem>
            {
                [typeof(EarthMapSystem)] = Host, [typeof(EarthFaunaSystem)] = Fauna, [typeof(EarthPlants)] = Plants,
                [typeof(EarthPlacement)] = Placement, [typeof(EarthVolcanoes)] = new EarthVolcanoes()
            };
            var loader = WireProxy.Make<IModLoader>((m, a) => m.Name switch
            {
                "GetModSystem" => Lookup(m.GetGenericArguments()[0]),
                "get_Mods" => new Mod[] { mod },
                "GetMod" => null,
                "IsModEnabled" => false,
                _ => throw new NotSupportedException("wire loader: " + m.Name)
            });
            object Lookup(Type t)
            {
                if (t == typeof(EarthPlacement)) PlacementReads++;
                return systems.GetValueOrDefault(t);
            }
            var events = WireProxy.Make<IServerEventAPI>((m, a) =>
            {
                if (m.Name != "ServerRunPhase" || (EnumServerRunPhase)a[0] != EnumServerRunPhase.WorldReady)
                    throw new NotSupportedException("wire event: " + m.Name);
                var callback = (Delegate)a[1];
                Ready.Add(() => callback.DynamicInvoke());
                return null;
            });
            var assets = WireProxy.Make<IAssetManager>((m, a) =>
            {
                if (m.Name != "TryGet") throw new NotSupportedException("wire assets: " + m.Name);
                string path = ((AssetLocation)a[0]).Path;
                Events.Add("asset:" + path);
                string json = path == "config/fauna-species.json" ? WireFaunaJson : path == "config/treeregions.json" ? WireRegions
                    : path == "config/regionalplants.json" ? "{\"version\":1,\"providers\":[],\"rules\":[]}" : null;
                return json == null ? null : WireProxy.Make<IAsset>((am, _) => am.Name switch
                {
                    "ToText" => json,
                    "get_Data" => System.Text.Encoding.UTF8.GetBytes(json),
                    _ => throw new NotSupportedException("wire asset: " + am.Name)
                });
            });
            var world = WireProxy.Make<IServerWorldAccessor>((m, _) => m.Name == "get_EntityTypes" ? Entities.ToList()
                : throw new NotSupportedException("wire world: " + m.Name));
            Api = WireProxy.Make<ICoreServerAPI>((m, _) => m.Name switch
            {
                "get_ModLoader" => loader, "get_Event" => events, "get_Assets" => assets, "get_World" => world,
                "get_Logger" => logger, _ => throw new NotSupportedException("wire api: " + m.Name)
            });
        }

        internal void Start()
        {
            Host.Start(Api);                       // roots/delegates are handed off while Params/Model/Config are null
            Fauna.StartServerSide(Api);
            Plants.StartServerSide(Api);
        }

        internal void LoadRoot()
        {
            var p = new EarthParams { Enabled = true, RegionalFauna = true, RegionalTrees = true, PlacementRules = 0,
                FaunaRulesVersion = RegionalFaunaCatalog.RulesVersion, FaunaRangeProfile = RegionalFaunaCatalog.CurrentProfile };
            Model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
            WireSet(Model, "Geometry", new EarthGeometry { RingLength = 360, BlocksPerDegreeZ = 1, EquatorZ = 0 });
            Root.Params = p; Root.Model = Model; Root.Config = new EarthMapConfig { RegionalPlants = true };
            Late = new PlacementCatalogue(WirePlacement, new BotanicalRegions(WireRegions));
            WireSet(Placement, "catalogue", Late);
        }

        internal void CountHeldFactories()
        {
            // Reflection is confined to the optional new members. Wrap the host's actual delegates, preserving their
            // results, so table identity/order still comes from the production factories rather than a substitute.
            foreach (var adapter in new ModSystem[] { Fauna, Plants })
            {
                if (WireMember(adapter.GetType()) == null) continue;
                var fields = adapter.GetType().GetFields(Any).Where(f => !f.IsStatic).ToArray();
                if (adapter is EarthFaunaSystem)
                {
                    var field = fields.Single(f => f.FieldType == typeof(System.Func<Harmony, IBoundTable>));
                    var bind = (System.Func<Harmony, IBoundTable>)field.GetValue(adapter);
                    Check(bind != null, "wire binding (new Wire): host supplies fauna's factory before WorldReady");
                    field.SetValue(adapter, (System.Func<Harmony, IBoundTable>)(h => { FaunaBinds++; return FaunaTable = new WireCountTable(bind(h)); }));
                }
                else
                {
                    var field = fields.Single(f => f.FieldType == typeof(System.Func<Harmony, (IBoundTable, IBoundTable)>));
                    var bind = (System.Func<Harmony, (IBoundTable, IBoundTable)>)field.GetValue(adapter);
                    Check(bind != null, "wire binding (new Wire): host supplies plants' factory before WorldReady");
                    field.SetValue(adapter, (System.Func<Harmony, (IBoundTable, IBoundTable)>)(h =>
                    {
                        PlantBinds++; var views = bind(h);
                        return (PlantTable = new WireCountTable(views.Item1), TreeTable = new WireCountTable(views.Item2));
                    }));
                    var catalogueField = fields.Single(f => f.FieldType == typeof(Func<PlacementCatalogue>));
                    var catalogue = (Func<PlacementCatalogue>)catalogueField.GetValue(adapter);
                    Check(catalogue != null, "wire late catalogue (new Wire): host supplies plants' catalogue function");
                    catalogueField.SetValue(adapter, (Func<PlacementCatalogue>)(() => { CatalogueCalls++; return catalogue(); }));
                }
            }
        }
    }

    static WireWorld wireWorld;
    static Action<object> wirePlantSeen, wireFaunaSeen;

    // The recorder is below the adapter boundary, so it observes both today's PatchVanilla calls and tomorrow's views.
    static bool WireFor(ICoreAPI api, Mod mod, Harmony harmony, ref PatchVanilla __result)
    {
        __result = new PatchVanilla(harmony, "wire", "wire", _ => { }, _ => { });
        wireWorld.Created.Add((__result, harmony));
        return false;
    }
    static bool WireApply(PatchVanilla __instance, IEnumerable<PatchVanilla.Spec> table)
    {
        var features = table.Select(s => s.Feature).ToArray();
        wireWorld.Applied.Add((__instance, features));
        if (features.Contains(PatchVanilla.Feature.RegionalFauna))
        {
            Check(ReferenceEquals(WireGet(wireWorld.Fauna, "harmony"), wireWorld.Created.Single(c => ReferenceEquals(c.Table, __instance)).Owner),
                "wire binding: fauna applies with the same Harmony object it just created, including on failure");
            Check(wireWorld.Fauna.Active && WireFaunaComplete(wireFaunaState.GetValue(wireWorld.Fauna), wireWorld),
                "wire binding: fauna publishes its complete state before table application");
            wireWorld.Events.Add("apply:fauna");
            if (wireWorld.ThrowFauna) throw new InvalidOperationException("wire planted bind failure");
        }
        if (features.Contains(PatchVanilla.Feature.RegionalPlants))
        {
            Check((bool)WireGet(wireWorld.Plants, "wanted") && !wireWorld.Plants.Active,
                "wire binding: plants applies after feature selection and before gate publication");
            Check(ReferenceEquals(WireGet(wireWorld.Plants, "placement"), wireWorld.Late),
                "wire late catalogue: table application follows the live catalogue lookup");
            wireWorld.Events.Add("apply:plants");
        }
        return false;
    }
    static bool WireOn(PatchVanilla __instance, PatchVanilla.Feature feature, ref bool __result)
    {
        wireWorld.Asked.Add((__instance, feature));
        __result = feature == PatchVanilla.Feature.RegionalFauna ? wireWorld.FaunaOn
            : feature != PatchVanilla.Feature.RegionalPlantsOnTrees || wireWorld.TreesOn;
        return false;
    }
    static bool WireStill(ref string __result) { __result = "wire test refusal"; return false; }
    static void WireAtPlant(object __0) => wirePlantSeen?.Invoke(__0);
    static void WireAtFauna(object __0) => wireFaunaSeen?.Invoke(__0);

    internal static void VegetationWire()
    {
        var harmony = new Harmony("earth.tests.wire");
        object oldPlants = wirePlantState.GetValue(null);
        object oldPlantInstance = typeof(EarthPlants).GetField("instance", Any).GetValue(null);
        object oldFaunaInstance = typeof(EarthFaunaSystem).GetField("instance", Any).GetValue(null);
        var lapse = typeof(EarthMapSystem).Assembly.GetTypes().Single(t => t.Name == "ClimateLapse");
        var patched = lapse.GetField("patched", Any);
        object oldPatched = patched?.GetValue(null);
        void Patch(Type type, string method, string prefix) => harmony.Patch(type.GetMethod(method, Any),
            prefix: new HarmonyMethod(typeof(Checks).GetMethod(prefix, Any)));
        try
        {
            Patch(typeof(PatchVanilla), "For", nameof(WireFor));
            Patch(typeof(PatchVanilla), "Apply", nameof(WireApply));
            Patch(typeof(PatchVanilla), "On", nameof(WireOn));
            Patch(typeof(PatchVanilla), "StillInPlace", nameof(WireStill));
            Patch(typeof(EarthPlants), "Veto", nameof(WireAtPlant));
            Patch(typeof(EarthFaunaSystem), "MappingOf", nameof(WireAtFauna));
            WireDeferredMembers();
            foreach (var mode in new[] { "trees off", "trees on", "fauna refused", "fauna throws" }) WireBinding(mode);
            WireGateInterleave();
            WirePlantLimits();
        }
        finally
        {
            wirePlantSeen = null; wireFaunaSeen = null;
            harmony.UnpatchAll(harmony.Id);
            patched?.SetValue(null, oldPatched);
            wirePlantState.SetValue(null, oldPlants);
            typeof(EarthPlants).GetField("instance", Any).SetValue(null, oldPlantInstance);
            typeof(EarthFaunaSystem).GetField("instance", Any).SetValue(null, oldFaunaInstance);
            wireWorld = null;
        }
    }

    static MethodInfo WireMember(Type t) => t.GetMethods(Any).SingleOrDefault(m => m.Name == "Wire"
        && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(EarthRoot));

    static void WireDeferredMembers()
    {
        // A direct call supplies counting delegates; the host-wired production delegates are exercised separately below.
        foreach (var adapter in new ModSystem[] { new EarthFaunaSystem(), new EarthPlants() })
        {
            var method = WireMember(adapter.GetType());
            string shape = method == null ? "old host lookup" : "new Wire";
            Check(method == null || method.IsAssembly, $"wire oracle ({shape}): Wire, when present, is internal");
            if (method == null)
            {
                Console.WriteLine($"wire oracle ({shape}): {adapter.GetType().Name}; held-field/factory counts skipped until Wire exists");
                continue;
            }
            var root = new EarthRoot();
            var main = new WireTable(); var trees = new WireTable();
            int binds = 0, placements = 0;
            PlacementCatalogue late = null;
            System.Func<Harmony, IBoundTable> fauna = _ => { binds++; return main; };
            System.Func<Harmony, (IBoundTable Plants, IBoundTable OnTrees)> plants = _ => { binds++; return (main, trees); };
            Func<PlacementCatalogue> placement = () => { placements++; return late; };
            object factory = adapter is EarthFaunaSystem ? fauna : plants;
            method.Invoke(adapter, adapter is EarthFaunaSystem ? new[] { (object)root, factory } : new[] { root, factory, placement });
            Check(binds == 0 && placements == 0 && main.Applies == 0 && trees.Applies == 0,
                $"wire oracle ({shape}): {adapter.GetType().Name} invokes no factory and applies no table during wiring");
            var values = adapter.GetType().GetFields(Any).Where(f => !f.IsStatic).Select(f => f.GetValue(adapter)).ToArray();
            Check(values.Any(v => ReferenceEquals(v, root)) && values.Any(v => ReferenceEquals(v, factory)),
                $"wire oracle ({shape}): {adapter.GetType().Name} retains the supplied root and binding function");
            if (adapter is EarthPlants)
                Check(values.Any(v => ReferenceEquals(v, placement)), "wire late catalogue (new Wire): retains the supplied deferred catalogue function");
            Console.WriteLine($"wire oracle ({shape}): {adapter.GetType().Name}; factories {binds}, placements {placements}, applies {main.Applies + trees.Applies}");
        }
    }

    static void WireRootRead(ModSystem adapter, WireWorld w)
    {
        bool narrow = WireMember(adapter.GetType()) != null;
        var type = narrow ? typeof(EarthRoot) : typeof(EarthMapSystem);
        var held = adapter.GetType().GetFields(Any).Where(f => !f.IsStatic && f.FieldType == type).ToArray();
        Check(held.Length == 1, $"wire oracle ({(narrow ? "new Wire" : "old host lookup")}): {adapter.GetType().Name} holds one root path");
        object path = held[0].GetValue(adapter);
        Check(ReferenceEquals(path, narrow ? w.Root : w.Host), "wire oracle: the adapter reaches this host's root object");
        foreach (string name in new[] { "Params", "Model", "Config" })
            Check(ReferenceEquals(type.GetProperty(name, Any).GetValue(path), typeof(EarthRoot).GetProperty(name).GetValue(w.Root)),
                $"wire oracle: {adapter.GetType().Name} reads the late {name} object through its held {(narrow ? "root" : "host")}");
    }

    static void WireBinding(string mode)
    {
        wirePlantState.SetValue(null, null);
        var w = wireWorld = new WireWorld { TreesOn = mode == "trees on", FaunaOn = mode != "fauna refused", ThrowFauna = mode == "fauna throws" };
        w.Start();
        Check(w.Root.Params == null && w.Root.Model == null && w.Root.Config == null && w.Ready.Count == 2,
            "wire oracle: host Start and both server starts precede WorldReady and model loading");
        Check(!w.Created.Any(c => c.Owner?.Id is "earth.regionalfauna" or "earth.regionalplants")
            && !w.Applied.Any(a => a.Features.Any(f => f is PatchVanilla.Feature.RegionalFauna or PatchVanilla.Feature.RegionalPlants)),
            "wire oracle: host wiring invokes no vegetation binder and applies no vegetation table");
        // Ignore the host's independent placement Wire lookup; subsequent reads must belong to plants Initialize.
        w.PlacementReads = 0;
        w.CountHeldFactories();
        w.LoadRoot();
        WireRootRead(w.Fauna, w); WireRootRead(w.Plants, w);
        w.Ready[0]();
        Check(w.Fauna.Active == (w.FaunaOn && !w.ThrowFauna), "wire binding: a fauna bind failure leaves fauna inactive (" + mode + "): " + string.Join("; ", w.Log));
        if (w.Fauna.Active)
            Check(ReferenceEquals(WireGet(wireFaunaState.GetValue(w.Fauna), "Model"), w.Model)
                && w.Fauna.RangeProfile == w.Root.Params.FaunaRangeProfile, "wire oracle: fauna WorldReady consumes the late model and params");
        Check(w.PlacementReads == 0, "wire late catalogue: plants has not looked up placement before Initialize");
        w.Ready[1]();
        Check(ReferenceEquals(WireGet(w.Plants, "placement"), w.Late) && w.PlacementReads == 1,
            "wire late catalogue: Initialize receives the catalogue that appeared after host wiring");
        Check(w.Plants.Catalog != null && ReferenceEquals(w.Plants.Catalog.Geography, w.Late.Geography)
            && (bool)WireGet(w.Plants, "treeHooks") == w.TreesOn,
            "wire binding: plants uses the late config and preserves the independent on-tree feature result");
        if (WireMember(typeof(EarthFaunaSystem)) != null)
            Check(w.FaunaBinds == 1 && (w.ThrowFauna || w.FaunaTable?.Applies == 1),
                "wire binding (new Wire): fauna invokes its held factory once and applies once unless binding throws");
        if (WireMember(typeof(EarthPlants)) != null)
        {
            Check(w.PlantBinds == 1 && w.PlantTable?.Applies == 1 && w.TreeTable?.Applies == 0,
                "wire binding (new Wire): plants invokes its held factory once; only the main view applies");
            Check(w.CatalogueCalls == 1, "wire late catalogue (new Wire): Initialize invokes the held catalogue function once");
        }
        var fauna = w.Applied.Where(a => a.Features.Contains(PatchVanilla.Feature.RegionalFauna)).ToArray();
        var plants = w.Applied.Where(a => a.Features.Contains(PatchVanilla.Feature.RegionalPlants)).ToArray();
        Check(fauna.Length == 1 && fauna[0].Features.SequenceEqual(new[] { PatchVanilla.Feature.RegionalFauna }), "wire binding: the fauna table applies once");
        Check(plants.Length == 1 && plants[0].Features.SequenceEqual(new[] { PatchVanilla.Feature.RegionalPlants, PatchVanilla.Feature.RegionalPlantsOnTrees }),
            "wire binding: only the main plants view applies the whole two-feature table once");
        foreach (var (table, ownerId, adapter) in new[] { (fauna[0].Table, "earth.regionalfauna", (object)w.Fauna), (plants[0].Table, "earth.regionalplants", (object)w.Plants) })
        {
            var made = w.Created.Where(c => c.Owner?.Id == ownerId).ToArray();
            Check(made.Length == 1 && ReferenceEquals(made[0].Table, table), "wire binding: one PatchVanilla instance for " + ownerId);
            if (ownerId.EndsWith("plants") || w.Fauna.Active)
                Check(ReferenceEquals(WireGet(adapter, "harmony"), made[0].Owner), "wire binding: table uses the adapter's same Harmony owner " + ownerId);
        }
        var plantReads = w.Asked.Where(a => a.Feature is PatchVanilla.Feature.RegionalPlants or PatchVanilla.Feature.RegionalPlantsOnTrees).ToArray();
        Check(plantReads.Select(a => a.Feature).SequenceEqual(new[] { PatchVanilla.Feature.RegionalPlants, PatchVanilla.Feature.RegionalPlantsOnTrees })
            && plantReads.All(a => ReferenceEquals(a.Table, plants[0].Table)), "wire binding: both plants feature views read the same PatchVanilla instance in order");
        Check(w.Events.IndexOf("apply:fauna") > w.Events.IndexOf("asset:config/treeregions.json")
            && w.Events.IndexOf("apply:plants") > w.Events.IndexOf("apply:fauna")
            && w.Events.IndexOf("apply:plants") > w.Events.IndexOf("asset:config/regionalplants.json"),
            "wire binding: binding remains inside the ordered WorldReady callbacks after data loading");
        w.Plants.Dispose(); w.Fauna.Dispose();
        Check(!w.Plants.Active && !w.Fauna.Active, "wire binding: disposal deactivates both adapters without an additional table Release");
        Console.WriteLine("wire binding: " + mode + "; fauna and plants apply once, owner identities and late catalogue checked");
    }

    static bool WirePlantComplete(object state, WireWorld w) => state == null ||
        ReferenceEquals(WireGet(state, "Model"), w.Model) && ReferenceEquals(WireGet(state, "Regions"), w.Late.Geography)
        && WireGet(state, "Geometry") != null && ((IDictionary)WireGet(state, "Gates")).Count == WireEntries
        && ((IDictionary)WireGet(state, "Gates")).Values.Cast<object>().All(g => g != null)
        && ((HashSet<BlockPatch>)WireGet(state, "LimitsReplaced")).Count == WireEntries && (int)WireGet(state, "Placement") == WireEntries;
    static bool WireFaunaComplete(object state, WireWorld w) => state == null ||
        ReferenceEquals(WireGet(state, "Model"), w.Model) && WireGet(state, "Catalog") != null
        && ((IDictionary)WireGet(state, "ByCode")).Count == WireEntries
        && ((IDictionary)WireGet(state, "ByCode")).Values.Cast<object>().All(m => m != null && (bool)WireGet(m, "Unknown") && WireGet(m, "Code") != null)
        && ((HashSet<string>)WireGet(state, "Controlled")).SetEquals(new[] { "wireprovider" }) && (int)WireGet(state, "Epoch") > 0;

    /// <summary>EA-0348: a listed patch's climate limits open while its 1318 envelope stands in for them, and come back after
    /// it; the highest fertility and the forest limits are its own throughout.</summary>
    static void WirePlantLimits()
    {
        wirePlantState.SetValue(null, null);
        var w = wireWorld = new WireWorld();
        var edelweiss = w.Patches.Patches[0];
        (edelweiss.MinTemp, edelweiss.MaxTemp, edelweiss.MinRain, edelweiss.MaxRain, edelweiss.MinY, edelweiss.MaxY, edelweiss.MinFertility, edelweiss.MaxFertility, edelweiss.MaxForest)
            = (-5, 12, .2f, .8f, .65f, .9f, .6f, .9f, .7f);
        w.Start(); w.LoadRoot(); w.Ready[0](); w.Ready[1]();
        for (int round = 0; round < 2; round++)
        {
            WireCall(w.Plants, "BuildGates", w.Patches);
            Check(edelweiss is { MinTemp: -100, MaxTemp: 100, MinRain: 0, MaxRain: 1, MinY: -10, MaxY: 10, MinFertility: 0, MaxFertility: .9f, MaxForest: .7f },
                "plant limits: the envelope's plant has no climate limits of its own, and keeps its highest fertility and forest limits");
        }
        WireCall(w.Plants, "BuildGates", new object[] { null });
        Check(edelweiss is { MinTemp: -5, MaxTemp: 12, MinRain: .2f, MaxRain: .8f, MinY: .65f, MaxY: .9f, MinFertility: .6f, MaxFertility: .9f, MaxForest: .7f },
            "plant limits: the patch's own limits come back when the gates go");
        Console.WriteLine("plant limits: opened under the envelope and restored");
    }

    static void WireGateInterleave()
    {
        wirePlantState.SetValue(null, null);
        var w = wireWorld = new WireWorld();
        w.Start(); w.LoadRoot(); w.Ready[0](); w.Ready[1]();
        var errors = new ConcurrentQueue<Exception>();
        long partial = 0, plantHooks = 0, faunaHooks = 0;
        int stop = 0, phase = -1, held = 0;
        object heldState = null;
        const int phases = 16, readers = 8;
        var seen = new int[readers, phases];
        using var start = new Barrier(readers + 1);
        using var observed = new AutoResetEvent(false);
        wirePlantSeen = s => { Interlocked.Increment(ref plantHooks); if (!WirePlantComplete(s, w)) Interlocked.Increment(ref partial); };
        wireFaunaSeen = s => { Interlocked.Increment(ref faunaHooks); if (!WireFaunaComplete(s, w)) Interlocked.Increment(ref partial); };
        // Only a source-copy plant introduces this callback. It stops the builder *after* premature publication until a
        // background hook reader has inspected that state; no scheduling luck or sleeps are needed to catch the plant.
        var planted = new[] { typeof(EarthPlants), typeof(EarthFaunaSystem) }.Select(t => t.GetField("WirePlantPublished", Any)).Where(f => f != null).ToArray();
        Action HoldWriter(FieldInfo field) => () =>
        {
            Volatile.Write(ref heldState, field.DeclaringType == typeof(EarthPlants) ? wirePlantState.GetValue(null) : wireFaunaState.GetValue(w.Fauna));
            observed.Reset(); Volatile.Write(ref held, 1);
            try { if (!observed.WaitOne(WireTimeout)) errors.Enqueue(new TimeoutException("wire gate interleave: reader did not observe the held publication")); }
            finally { Volatile.Write(ref held, 0); }
        };
        foreach (var f in planted) f.SetValue(null, HoldWriter(f));
        var threads = Enumerable.Range(0, readers).Select(r => new Thread(() =>
        {
            try
            {
                if (!start.SignalAndWait(WireTimeout)) throw new TimeoutException("wire gate reader start");
                while (Volatile.Read(ref stop) == 0)
                {
                    int before = Volatile.Read(ref phase);
                    object ps = wirePlantState.GetValue(null), fs = wireFaunaState.GetValue(w.Fauna);
                    if (!WirePlantComplete(ps, w) || !WireFaunaComplete(fs, w)) Interlocked.Increment(ref partial);
                    bool plant = EarthPlants.GeneratePrefix(w.Patches.Patches[r], 50000, 100, 50000);
                    bool result = true;
                    bool fauna = EarthFaunaSystem.WorldgenPrefix(w.Entities[r], new BlockPos(50000, 100, 50000), ref result);
                    int after = Volatile.Read(ref phase);
                    if (before >= 0 && before == after)
                    {
                        bool inactive = (before & 1) == 0;
                        if ((ps == null) != inactive || (fs == null) != inactive || plant != inactive || fauna != inactive || result != inactive)
                            errors.Enqueue(new Exception("wire gate interleave: hook disagrees with stable complete/null oracle at phase " + before));
                        Interlocked.Increment(ref seen[r, before]);
                    }
                    if (Volatile.Read(ref held) != 0 && (ReferenceEquals(ps, Volatile.Read(ref heldState)) || ReferenceEquals(fs, Volatile.Read(ref heldState)))) observed.Set();
                }
            }
            catch (Exception e) { errors.Enqueue(e); if (Volatile.Read(ref held) != 0) observed.Set(); }
        }) { IsBackground = true, Name = "wire gate reader " + r }).ToArray();
        bool joined = false;
        try
        {
            foreach (var t in threads) t.Start();
            Check(start.SignalAndWait(WireTimeout), "wire gate interleave: all eight readers start within 10 seconds");
            for (int p = 0; p < phases && errors.IsEmpty; p++)
            {
                Volatile.Write(ref phase, -1);
                if ((p & 1) == 0) { WireCall(w.Plants, "BuildGates", new object[] { null }); WireCall(w.Fauna, "Deactivate"); }
                else { w.Ready[0](); WireCall(w.Plants, "BuildGates", w.Patches); }
                Volatile.Write(ref phase, p);
                int current = p;
                if (!SpinWait.SpinUntil(() => !errors.IsEmpty || Enumerable.Range(0, readers).All(r => Volatile.Read(ref seen[r, current]) >= 8), WireTimeout))
                    errors.Enqueue(new TimeoutException("wire gate interleave phase " + p));
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            joined = threads.Select(t => t.Join(WireTimeout)).ToArray().All(v => v);
            foreach (var f in planted) f.SetValue(null, null);
            wirePlantSeen = null; wireFaunaSeen = null;
        }
        Check(joined, "wire gate interleave: all eight background readers join within 10 seconds each");
        Check(partial == 0, $"wire gate interleave: every published plant/fauna state is complete or null ({partial} partial observations)");
        Check(errors.IsEmpty, "wire gate interleave: hooks match the complete/null oracle: " + (errors.TryPeek(out var error) ? error.ToString() : "no errors"));
        Check(Enumerable.Range(0, readers).All(r => Enumerable.Range(0, phases).All(p => seen[r, p] >= 8)) && plantHooks > 0 && faunaHooks > 0,
            $"wire gate interleave: every reader observes every stable phase; actual state-consuming hooks plants {plantHooks}, fauna {faunaHooks}");
        Console.WriteLine($"wire gate interleave: 8 readers, {phases} complete/null phases, plants {plantHooks}, fauna {faunaHooks}, partial {partial}");
    }
}
