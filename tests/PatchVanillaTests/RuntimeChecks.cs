using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods.NoObf;
using Feature = EarthMap.PatchVanilla.Feature;
using Spec = EarthMap.PatchVanilla.Spec;
using Bind = EarthMap.PatchVanilla.Bind;
using PatchMethod = EarthMap.PatchVanilla.PatchMethod;

// The running game's and the client's tables (rc.2 review round 3, fix package R): each binds on this game version without a
// line; a member a game update renamed or changed turns its whole feature off with one line, before anything of it is patched.
static partial class Checks
{
    /// <summary>The runtime tables, by the system that binds each.</summary>
    static readonly (string Name, Func<Spec[]> Table)[] RuntimeTables =
    {
        ("season tint", PatchVanilla.SeasonTintTable),
        ("thunder", PatchVanilla.ThunderTable), ("creative date", PatchVanilla.CreativeDateTable),
        ("snow melt light", PatchVanilla.SnowMeltLightTable), ("New world box", PatchVanilla.NewWorldBoxTable),
        ("busy server", PatchVanilla.BusyServerTable),
    };

    /// <summary>The shader loader with its first parameter renamed (vanilla's 1.22.7: ShaderProgram program).</summary>
    static void LoadShaderProgramRenamed(object shader, bool useSSBOs) { }

    static void RunRuntime()
    {
        // every runtime table binds on this game version, without a line
        foreach (var (name, table) in RuntimeTables)
        {
            var bound = Bind(table());
            Check(bound.Lines.Count == 0, "no line for the " + name + " table: " + string.Join(" | ", bound.Lines));
            foreach (var s in table()) Check(bound.Pv.On(s.Feature), s.Feature + " is on");
            bound.Harmony.UnpatchAll(bound.Harmony.Id);
        }

        // the season tint: the shader loader's parameter renamed (before, Harmony threw out of the client's mod start)
        var renamedProgram = Bind(PatchVanilla.SeasonTintTable().Select(s => Like(s, () => new Bind[]
            { new PatchMethod(typeof(Checks), nameof(LoadShaderProgramRenamed), postfix: (typeof(SeasonTintAltitude), nameof(SeasonTintAltitude.Loaded))) })).ToArray());
        Console.WriteLine("  season tint, renamed parameter: " + renamedProgram.Lines.Single());
        Check(!renamedProgram.Pv.On(Feature.SeasonTint) && renamedProgram.Lines.Single().Contains("no parameter 'program'")
            && renamedProgram.Lines.Single().Contains("the season tint keeps vanilla's altitude cooling"), "a renamed loader parameter turns the season tint off, named");
        renamedProgram.Harmony.UnpatchAll(renamedProgram.Harmony.Id);

        LapseBind();
        SeasonTintLine();
        SnowMeltLightChecks();
        NoClientMapRaceCopy();
        Thunder();
        CreativeDate();
        NewWorldBox();
        BusyServers();
        MiddleLand();
        PerWorldState();
        RunWorld();
    }

    /// <summary>
    /// The creative panel's date rows (rc.3): before, EarthCreativeDate patched WorldEdit's setter, then its getter, then the
    /// dialog's constructor one by one, so a later failure left the earlier patches in. Now a renamed getter turns the whole
    /// feature off with one line, and neither the setter nor the constructor keeps an Earth patch.
    /// </summary>
    static void CreativeDate()
    {
        var handler = AccessTools.TypeByName("Vintagestory.ServerMods.WorldEdit.WorldEditClientHandler");
        var setter = AccessTools.Method(handler, "OnSetValueSettings", new[] { typeof(string), typeof(string) });
        var build = AccessTools.Constructor(typeof(GuiJsonDialog), new[] { typeof(JsonDialogSettings), typeof(ICoreClientAPI), typeof(bool) });
        Check(handler != null && setter != null && build != null, "WorldEdit's handler, its setter and the dialog's constructor are there on this game version");
        var bound = Bind(PatchVanilla.CreativeDateTable());
        Check(bound.Pv.On(Feature.CreativeDate) && EarthCreativeDate.SettingsDialogField?.FieldType == typeof(GuiJsonDialog)
            && Earth(setter, bound.Harmony.Id) == 1 && Earth(build, bound.Harmony.Id) == 1, "the date rows bind whole: setter, getter, the dialog's constructor and its field");
        bound.Harmony.UnpatchAll(bound.Harmony.Id);

        var renamedGetter = Bind(PatchVanilla.CreativeDateTable().Select(s => Like(s, () => s.Binds().Select(b => b is PatchMethod p && p.Name.EndsWith("OnGetValueSettings")
            ? new PatchMethod(handler, "OnGetValueSettingsRenamed", new[] { typeof(string) }, prefix: (typeof(EarthCreativeDate), nameof(EarthCreativeDate.OnGet)), typeName: "WorldEditClientHandler")
            : b).ToArray())).ToArray());
        Console.WriteLine("  creative date, renamed getter: " + renamedGetter.Lines.Single());
        Check(!renamedGetter.Pv.On(Feature.CreativeDate) && Earth(setter, renamedGetter.Harmony.Id) == 0 && Earth(build, renamedGetter.Harmony.Id) == 0
            && renamedGetter.Lines.Single().Contains("/earth date still works"), "a renamed getter turns the date rows off whole, named, nothing left patched");
        renamedGetter.Harmony.UnpatchAll(renamedGetter.Harmony.Id);
        EarthCreativeDate.SettingsDialogField = null;
    }

    /// <summary>
    /// EA-0248: the New world screen's own click on a play style, with Earth's hook: another style than Earth's takes the box of
    /// the Earth style before it away (and only that), a click on the style already selected takes nothing. And the screen
    /// does not outlive a world, so a second world needs no hook of its own: every way back from a world goes through
    /// ScreenManager.StartMainMenu, which drops the cached screens.
    /// </summary>
    static void NewWorldBox()
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var screenType = AccessTools.TypeByName("Vintagestory.Client.GuiScreenSingleplayerNewWorld");
        var configType = AccessTools.TypeByName("Vintagestory.Common.WorldConfig");
        var click = AccessTools.Method(screenType, "OnClickCellLeft");
        WorldConfigurationAttribute Box(string code) => new() { Code = code, DataType = EnumDataType.Bool, Default = "false" };
        PlayStyle Style(string code, string values) => new() { Code = code, LangCode = code, WorldConfig = Vintagestory.API.Datastructures.JsonObject.FromJson(values) };
        var mod = (Mod)RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vintagestory.Common.ModContainer"));
        mod.GetType().GetProperty("Status", any).SetValue(mod, Enum.Parse(AccessTools.TypeByName("Vintagestory.Common.ModStatus"), "Enabled"));
        typeof(Mod).GetProperty(nameof(Mod.WorldConfig)).SetValue(mod, new ModWorldConfiguration
        {
            PlayStyles = new[] { Style("surviveandbuild", "{}"), Style("earth", "{ earthWorld: true }") },
            WorldConfigAttributes = new[] { Box("earthWorld"), Box("other") },
        });

        // the screen after an Earth style was customized (both options in the kept values), one click on each style in turn;
        // the click goes on to the screen's elements, which are not there offline: it must have got past the selection
        (bool Box, bool Other) After(int selected, int clicked)
        {
            var mods = Activator.CreateInstance(typeof(List<>).MakeGenericType(mod.GetType()));
            ((System.Collections.IList)mods).Add(mod);
            var config = Activator.CreateInstance(configType, mods);
            AccessTools.Method(configType, "selectPlayStyle", new[] { typeof(int) }).Invoke(config, new object[] { selected });
            var kept = (Dictionary<string, WorldConfigurationValue>)configType.GetProperty("WorldConfigsCustom").GetValue(config);
            foreach (var a in new[] { Box("earthWorld"), Box("other") }) kept[a.Code] = new WorldConfigurationValue { Attribute = a, Code = a.Code, Value = true };
            var screen = RuntimeHelpers.GetUninitializedObject(screenType);
            screenType.GetField("wcu", any).SetValue(screen, config);
            try { click.Invoke(screen, new object[] { clicked }); } catch (TargetInvocationException e) when (e.InnerException is NullReferenceException) { }
            Check((int)configType.GetProperty("CurrentPlayStyleIndex").GetValue(config) == clicked, "the click selected the style");
            var world = (Vintagestory.API.Datastructures.JsonObject)configType.GetProperty("Jworldconfig").GetValue(config);
            return (world["earthWorld"].AsBool(), world["other"].AsBool());
        }
        Check(After(1, 0) == (true, true), "the game keeps the box when another style is selected (without Earth's hook)");
        var bound = Bind(PatchVanilla.NewWorldBoxTable());
        Check(bound.Pv.On(Feature.NewWorldBox) && Earth(click, bound.Harmony.Id) == 1, "the New world screen's hook is in");
        Check(After(1, 0) == (false, true), "a style that is not Earth's selected after an Earth one clears the box, nothing else");
        Check(After(0, 0) == (true, true), "a click on the style already selected keeps the box");
        Check(After(0, 1) == (true, true), "selecting an Earth style keeps the box");
        bound.Harmony.UnpatchAll(bound.Harmony.Id);

        // the way back to the menu
        var manager = AccessTools.TypeByName("Vintagestory.Client.ScreenManager");
        MethodInfo start = AccessTools.Method(manager, "StartMainMenu"), init = AccessTools.Method(manager, "initMainMenu");
        var cached = AccessTools.Field(manager, "CachedScreens");
        static bool Uses(MethodBase m, MemberInfo member) => PatchProcessor.ReadMethodBody(m).Any(i => i.Value is MemberInfo x && x == member);
        Check(Uses(start, init) && Uses(init, cached) && Uses(init, cached.FieldType.GetMethod("Clear")), "the main menu's start drops the cached screens");
        foreach (var (type, method) in new[] { ("GuiScreenExitingServer", "RenderToDefaultFramebuffer"), ("GuiScreenRunningGame", "ExitOrRedirect"),
            ("GuiScreenConnectingToServer", "exitToMainMenu"), ("GuiScreenDisconnected", "OnBack") })
            Check(Uses(AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client." + type), method), start), type + "." + method + " goes back through the main menu's start");
    }

    /// <summary>A8: what one world leaves to the next in a single-player process (the game goes back to the main menu and on
    /// to another world without a new process). The ground tiles' budget is checked in GroundColumnsTests.</summary>
    static void PerWorldState()
    {
        // Real Init and plans on built-in heights, as in CompositionTests' M6 fixture; no server or GLO-90 store.
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var data = EarthData.LoadFromFolder(root, true);
        var firstModel = VolcanoModel(data, 100000);
        var first = VolcanoOwner(firstModel);
        Check(first.InCrater(230244, 416425) && first.CraterCarves(230244, 416425), "first volcano owner has a positive crater witness before disposal");
        Check(ReferenceEquals(firstModel.Carved.Craters?.Target, first), "first volcano owner attached its crater hook before disposal");
        first.Dispose();
        Check(!first.InCrater(230244, 416425) && !first.CraterCarves(230244, 416425), "a closed world's volcano queries answer false");
        Check(firstModel.Carved.Craters == null, "a closed world's volcano owner releases its crater hook");

        var secondModel = VolcanoModel(data);
        var second = VolcanoOwner(secondModel);
        Check(second.InCrater(130244, 416425) && second.CraterCarves(130244, 416425), "second volcano owner has a positive crater witness before late disposal");
        Check(!second.InCrater(230244, 416425) && !second.CraterCarves(230244, 416425), "the two volcano worlds have different crater answers");
        var secondHook = secondModel.Carved.Craters;
        Check(ReferenceEquals(secondHook?.Target, second), "second volcano owner attached its crater hook before late disposal");
        int secondSurface = secondHook(130244, 416425);
        Check(secondSurface < secondModel.GetColumn(130244, 416425).Top, "second volcano hook has a positive carve witness before late disposal");
        first.Dispose();
        Check(second.InCrater(130244, 416425) && second.CraterCarves(130244, 416425)
            && !second.InCrater(230244, 416425) && !second.CraterCarves(230244, 416425), "a world closing late leaves the next world's volcano answers unchanged");
        Check(ReferenceEquals(secondModel.Carved.Craters, secondHook) && secondHook(130244, 416425) == secondSurface,
            "a world closing late leaves the next world's volcano hook unchanged");
        second.Dispose();

        // the weather's hook failures are each world's (before: one static set for the process, so a second world's failures
        // of a hook that had failed before were never logged)
        var firstWeather = new EarthWeather();
        var secondWeather = new EarthWeather();
        Check(firstWeather.FirstFailure("the wind lookup") && !firstWeather.FirstFailure("the wind lookup") && secondWeather.FirstFailure("the wind lookup"),
            "a hook failure is logged once per world, and again in the next world");
    }

    static TerrainModel VolcanoModel(EarthData data, double shift = 0)
    {
        double bpd = Geo.MetresPerDegree / 25;
        var geo = new EarthGeometry { RingStart = shift, RingLength = 360 * bpd, Wraps = true,
            Gutter = 0, EquatorZ = 92 * bpd, BlocksPerDegreeZ = bpd };
        var vertical = new VerticalTerrainOptions { Budget = "110", Curve = "linear" }.Build(512, 110, .0625, 200, 20, .43);
        return new TerrainModel(data, geo, vertical, 12345) { GeothermalRules = 3 };
    }

    sealed class VolcanoMod : Mod { }
    static EarthVolcanoes VolcanoOwner(TerrainModel model)
    {
        var api = VolcanoApi.Make<ICoreServerAPI>();
        ((VolcanoApi)(object)api.World).Values["get_Blocks"] = new Block[] { new Block { BlockId = 0 } };
        ((VolcanoApi)(object)api.WorldManager).Values["get_MapSizeY"] = 512;
        ((VolcanoApi)(object)api).Values["get_ObjectCache"] = new Dictionary<string, object> { [GlobalConfig.cacheKey] = new GlobalConfig() };
        var owner = new EarthVolcanoes();
        var mod = new VolcanoMod();
        typeof(Mod).GetProperty("Logger").SetValue(mod, api.Logger);
        typeof(ModSystem).GetProperty("Mod").SetValue(owner, mod);
        owner.Wire(new VolcanoPass(model));
        owner.StartServerSide(api);
        typeof(EarthVolcanoes).GetMethod("Init", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, null);
        return owner;
    }

    sealed class VolcanoPass(TerrainModel model) : IPassState, IPassState.ICurrent
    {
        public IPassState.ICurrent Current => this;
        public long NoiseSeed => 0;
        public RegionalTreeCatalog RegionalTrees => null;
        public RegionalTreeCatalog DesertTreeRanges => null;
        public bool TraceTreeSelections => false;
        public bool TreesOff(int x, int z) => false;
        public IColumnSites WaterTable => null;
        public ILogger Logger => null;
        public bool Active => true;
        public TerrainModel Model => model;
        public ICoreServerAPI Api => throw new NotSupportedException();
        public ChunkColumnGenerationDelegate Guarded(string pass, Action<IChunkColumnGenerateRequest> handler) => _ => { };
        public void FailedPass(string pass, IServerChunk[] chunks, int chunkX, int chunkZ, Exception e) => throw new NotSupportedException();
        public void ThrowIfRefusedChunk(IServerChunk[] chunks, int chunkX, int chunkZ) => throw new NotSupportedException();
        public int RockFloorTop(int x, int z, IMapChunk mapChunk) => throw new NotSupportedException();
        // a running server with no roads: neither stops a volcano check
        public bool StoppingBeforeRunning => false;
        public bool BlocksStructure(double x0, double z0, double x1, double z1) => false;
    }

    /// <summary>Codex 6: Earth's thunder binds whole (the region tick and every field its prefix sets), and gives vanilla back
    /// every value it changed when it lets go.</summary>
    static void Thunder()
    {
        var tick = AccessTools.Method(typeof(WeatherSimulationRegion), nameof(WeatherSimulationRegion.TickEvery25ms));
        // a field the prefix sets renamed by a game update: off before the region tick is patched (EarthThunder then stays off
        // for the session, vanilla's thunder events on, never both; before, its On stayed true after a failed binding)
        var renamed = Bind(PatchVanilla.ThunderTable().Select(s => Like(s, () => s.Binds().Select(b => b.Name == "WeatherEventState.LightningRate"
            ? new PatchVanilla.FieldByName(() => typeof(WeatherEventState), "WeatherEventState", "LightningRateRenamed", typeof(float))
            : b).ToArray())).ToArray());
        Console.WriteLine("  thunder, renamed event field: " + renamed.Lines.Single());
        Check(!renamed.Pv.On(Feature.Thunder) && renamed.Lines.Single().Contains("WeatherEventState.LightningRateRenamed not found")
            && renamed.Lines.Single().Contains("vanilla's thunder events stay") && Earth(tick, renamed.Harmony.Id) == 0, "a renamed event field turns Earth's thunder off, nothing patched");
        renamed.Harmony.UnpatchAll(renamed.Harmony.Id);

        // a region as vanilla's weather keeps it: its event's lightning and thunder, and the client's eased snapshot of them
        static (WeatherSimulationRegion Region, WeatherEvent Event) Region(float lightning, float near, float distant, float minTemp)
        {
            var region = (WeatherSimulationRegion)RuntimeHelpers.GetUninitializedObject(typeof(WeatherSimulationRegion));
            var ev = (WeatherEvent)RuntimeHelpers.GetUninitializedObject(typeof(WeatherEvent));
            ev.State = new WeatherEventState { LightningRate = lightning, NearThunderRate = near, DistantThunderRate = distant, LightningMinTemp = minTemp };
            region.CurWeatherEvent = ev;
            region.weatherData = new WeatherDataSnapshot { distantLightningRate = distant, lightningMinTemp = minTemp };
            return (region, ev);
        }
        // the client: Earth's near thunder at any temperature, vanilla's distant thunder off; given back when Earth lets go
        // (before, /weather unpatched the prefix and the event kept Earth's values until it ended)
        var (r, ev1) = Region(0.003f, 0.02f, 0.05f, 18);
        var client = new EarthThunder();
        client.TakeOver(r, ev1.State, client: true);
        client.TakeOver(r, ev1.State, client: true);   // the next tick: vanilla's values stay as first noted
        Check(ev1.State.LightningRate == 0 && ev1.State.DistantThunderRate == 0 && ev1.State.LightningMinTemp == -100
            && r.weatherData.distantLightningRate == 0 && r.weatherData.lightningMinTemp == -100, "Earth's thunder in place of the event's on the client");
        client.GiveBack(client: true);
        Check(ev1.State.LightningRate == 0.003f && ev1.State.NearThunderRate == 0.02f && ev1.State.DistantThunderRate == 0.05f && ev1.State.LightningMinTemp == 18
            && r.weatherData.distantLightningRate == 0.05f && r.weatherData.lightningMinTemp == 18, "the client's event and snapshot get vanilla's values back");
        // the server: only the strike rate is Earth's. A new event in the region (another state): the state before gets its
        // rate back at once, the new one when Earth lets go
        var (s, ev2) = Region(0.003f, 0.02f, 0.05f, 18);
        var server = new EarthThunder();
        server.TakeOver(s, ev2.State, client: false);
        Check(ev2.State.LightningRate == 0 && ev2.State.LightningMinTemp == 18 && ev2.State.NearThunderRate == 0.02f, "the server changes only the strike rate");
        var ev3 = (WeatherEvent)RuntimeHelpers.GetUninitializedObject(typeof(WeatherEvent));
        ev3.State = new WeatherEventState { LightningRate = 0.007f, LightningMinTemp = 20 };
        s.CurWeatherEvent = ev3;
        server.TakeOver(s, ev3.State, client: false);
        Check(ev2.State.LightningRate == 0.003f && ev3.State.LightningRate == 0, "a replaced event state gets vanilla's strike rate back");
        server.GiveBack(client: false);
        Check(ev3.State.LightningRate == 0.007f && ev3.State.LightningMinTemp == 20, "the server's events get vanilla's strike rate back");
    }

    /// <summary>Cylinder World review: Earth no longer carries the client map race fix (Cylinder World, required from 1.0.4 on,
    /// locks the same map dictionaries in every version Earth accepts): no Earth mod system or patch for it is left. Map
    /// regions are a ConcurrentDictionary on this game version, which is why Cylinder World 1.1 locks only the map chunks
    /// there (it locks the regions too where they are a plain dictionary).</summary>
    static void NoClientMapRaceCopy()
    {
        Check(typeof(EarthMapSystem).Assembly.GetType("EarthMap.ClientMapRaceFix") == null, "Earth has no ClientMapRaceFix mod system");
        Check(!Enum.GetNames<Feature>().Contains("ClientMapRace"), "PatchVanilla has no client map race feature");
        var regions = AccessTools.Field(AccessTools.TypeByName("Vintagestory.Client.NoObf.ClientWorldMap"), "MapRegions");
        Check(regions != null && regions.FieldType.IsGenericType && regions.FieldType.GetGenericTypeDefinition() == typeof(System.Collections.Concurrent.ConcurrentDictionary<,>),
            "the client's map regions are a ConcurrentDictionary on this game version");
    }

    /// <summary>EA-0285: the lapse table counts as in use only once its temperature prefixes are in (before: Active and the season
    /// tint's real-rain scale as soon as a world claimed it, bound or not); a start after a failed bind tries again.</summary>
    static void LapseBind()
    {
        var owner = new object();
        var scale = new VerticalScale(1024, 110, 1022, 1000, 47, 20, true);
        // a fresh process (the table checks above bound the table, so its Bound ran), then a bind whose temperature feature is
        // off (Bound is not called)
        var patched = typeof(ClimateLapse).GetField("patched", BindingFlags.NonPublic | BindingFlags.Static);
        patched.SetValue(null, false);
        ClimateLapse.Patch(_ => { });
        ClimateLapse.Use(owner, scale, realRain: true);
        try
        {
            Check(!ClimateLapse.Active && ClimateLapse.RealRainVertical == null, "the lapse is not in use while its prefixes failed to bind");
            // the next start: the real table, bound on this game version, says so through its Bound
            (PatchVanilla Pv, Harmony Harmony, List<string> Lines) bound = default;
            ClimateLapse.Patch(_ => bound = Bind(PatchVanilla.ClimateLapseTable()));
            Check(bound.Pv.On(Feature.ClimateLapseTemperature) && ClimateLapse.Active && ClimateLapse.RealRainVertical == scale, "the next start's bind puts it in use");
            bound.Harmony.UnpatchAll(bound.Harmony.Id);
            int tries = 0;
            ClimateLapse.Patch(_ => tries++);
            Check(tries == 0, "once bound, a later start binds nothing");
        }
        finally { ClimateLapse.Use(owner, null); }
    }

    /// <summary>Codex 9: a chunk shader whose altitude line a game update changed, in a world with climate rules 3, is said once
    /// a session (before: silently left as vanilla's); other shaders and other worlds say nothing.</summary>
    static void SeasonTintLine()
    {
        const string vanillaLine = "x += max(0.0, seaLevelDist * 1.5);";
        static (IShaderProgram Program, FakeShaderPart Shader) Program(string pass, string code)
        {
            var shader = DispatchProxy.Create<IShader, FakeShaderPart>();
            var part = (FakeShaderPart)(object)shader;
            part.Props["Code"] = code;
            var program = DispatchProxy.Create<IShaderProgram, FakeShaderPart>();
            ((FakeShaderPart)(object)program).Props["PassName"] = pass;
            ((FakeShaderPart)(object)program).Props["VertexShader"] = shader;
            return (program, part);
        }
        var lines = new List<string>();
        SeasonTintAltitude.Begin(lines.Add);
        // a world without rules 3 keeps vanilla's line: nothing to say where it is missing
        SeasonTintAltitude.Loaded(Program("chunkopaque", "void main() { }").Program);
        Check(lines.Count == 0, "no line where the world keeps vanilla's tint");
        var owner = new object();
        ClimateLapse.Use(owner, new VerticalScale(1024, 110, 1022, 1000, 47, 20, true), realRain: true);
        try
        {
            var found = Program("chunkopaque", "float x = 0.0; " + vanillaLine);
            SeasonTintAltitude.Loaded(found.Program);
            Check(lines.Count == 0 && ((string)found.Shader.Props["Code"]).Contains("Earth Map: the real lapse") && !((string)found.Shader.Props["Code"]).Contains(vanillaLine),
                "the line is rewritten in a rules 3 world");
            SeasonTintAltitude.Loaded(Program("gui", "void main() { }").Program);
            Check(lines.Count == 0, "a shader without the plant tint says nothing");
            SeasonTintAltitude.Loaded(Program("chunkopaque", "x += max(0.0, seaLevelDist * 1.25);").Program);
            SeasonTintAltitude.Loaded(Program("chunktopsoil", "x += max(0.0, seaLevelDist * 1.25);").Program);
            Console.WriteLine("  season tint, changed shader line: " + lines.SingleOrDefault());
            Check(lines.Count == 1 && lines[0].Contains("the chunkopaque shader no longer has the line") && lines[0].Contains("keeps vanilla's altitude cooling"),
                "a chunk shader without the line is said once a session, naming it");
            SeasonTintAltitude.Begin(lines.Add);
            SeasonTintAltitude.Loaded(Program("chunkliquid", "void main() { }").Program);
            Check(lines.Count == 2, "and again in the next session");
        }
        finally { ClimateLapse.Use(owner, null); }
    }
}

/// <summary>Headless volcano API: configured values and stable child proxies for interface results.</summary>
public class VolcanoApi : DispatchProxy
{
    internal readonly Dictionary<string, object> Values = new();
    readonly Dictionary<string, object> children = new();
    internal static T Make<T>() where T : class => DispatchProxy.Create<T, VolcanoApi>();

    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (Values.TryGetValue(method.Name, out var value)) return value;
        var rt = method.ReturnType;
        if (rt.IsInterface)
        {
            if (!children.TryGetValue(method.Name, out var child))
                children[method.Name] = child = DispatchProxy.Create(rt, typeof(VolcanoApi));
            return child;
        }
        return rt.IsValueType && rt != typeof(void) ? Activator.CreateInstance(rt) : null;
    }
}

/// <summary>A stand-in for the client's shader program and shader (interfaces of the game's API): properties only.</summary>
public class FakeShaderPart : DispatchProxy
{
    public readonly Dictionary<string, object> Props = new();

    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name.StartsWith("get_", StringComparison.Ordinal)) return Props.TryGetValue(method.Name.Substring(4), out var v) ? v : Default(method.ReturnType);
        if (method.Name.StartsWith("set_", StringComparison.Ordinal)) { Props[method.Name.Substring(4)] = args[0]; return null; }
        return Default(method.ReturnType);
    }

    static object Default(Type t) => t.IsValueType && t != typeof(void) ? Activator.CreateInstance(t) : null;
}
