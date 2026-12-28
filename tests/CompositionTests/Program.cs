// Checks the twelve world-gen registrations against the built DLL: order, handlers, guard names and passes,
// plus the registered surface delegate's identity, without running the game.
using System.Reflection;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

string vs = typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value;
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string file = new AssemblyName(e.Name).Name + ".dll";
    foreach (string dir in new[] { vs, Path.Combine(vs, "Lib"), Path.Combine(vs, "Mods") })
        if (File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
    return null;
};
try
{
    if (args.FirstOrDefault() == "--tree-reads")
    {
        Checks.TreeReads();
        Console.WriteLine($"PASS {Checks.Count} tree read checks");
        return 0;
    }
    if (args.FirstOrDefault() == "--port-p1")
    {
        // (1.23 port P1, P1b) each check on its own, so a run on the parent shows every one that fails
        int failed = 0;
        foreach (var (name, check) in new (string, Action)[] { ("seed wrap", Checks.SeedWrap), ("teleport ground", Checks.TeleportGround), ("seed reads", Checks.SeedReads),
            ("player copies", Checks.PlayerCopies),
            ("block entity reads", Checks.BlockEntityReads), ("underground branch", Checks.UndergroundBranch) })
        {
            try { check(); Console.WriteLine("PASS " + name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + (e is TargetInvocationException t ? t.InnerException?.Message : e.Message)); }
        }
        return failed == 0 ? 0 : 1;
    }
    if (args.FirstOrDefault() == "--port-p3b")
    {
        Checks.UndergroundBranch();
        Checks.StructureShims(args.Length > 1 ? args[1] : Directory.GetCurrentDirectory());
        Console.WriteLine($"PASS {Checks.Count} P3b checks");
        return 0;
    }
    if (args.FirstOrDefault() is "--volcano-m6" or "--volcano-m6-h")
    {
        Checks.VolcanoM6(args[0], args.Length > 1 ? args[1] : Directory.GetCurrentDirectory());
        Console.WriteLine($"PASS {Checks.Count} M6 checks");
        return 0;
    }
    Checks.Registrations();
    Checks.StartupRegistration();
    Checks.RootState();
    Checks.RootWriters();
    // (Fable's gate-4 review: conditions 7, 8; plants P9, P13, P16, P18)
    Checks.RootForwarders();
    Checks.StartOrder();
    Checks.Binders();
    // (SU-0013 B2, R3.3) the vertical bootstrap's wiring under the root
    Checks.BootstrapWiring();
    Checks.ElevationWiring();
    Checks.RegistrarWiring();
    // (SU-0013 O2, before O2-6: target.md 15.15 L1) the host-column store's lifetime
    Checks.StoreScan();
    // (SU-0013 O2, before O2-8: target.md 15.4) the sole implementer of GeologySession.ILayers
    Checks.LayersScan();
    // (SU-0013 O2, before O2-3: target.md 15.6) the pass state's scan and its three-state test (last: their calls touch statics)
    Checks.PassStateScan();
    Checks.PassStateStates();
    Checks.VolcanoLifecycle(args[0]);
    // (SU-0013 step P: target.md 18.12) the generation context's pass state
    Checks.PlacementContext();
    // (SU-0013 step P: target.md 18.12, 18.8) the structure guards' road reads through the context's pass state
    Checks.PlacementGuardReads();
    // (SU-0013 step V, before V-Narrow-Coral and V-Narrow-Trees: target.md 20.7) the coral and tree hooks by lifecycle state
    Checks.VegetationLifecycle();
    Checks.TreeReads();
    Checks.VegetationWire();
    // (SU-0013 step P: target.md 18.12 item 5) the tiled dungeons' map size binds only through the host's binder
    Checks.DungeonBinding();
    // (SU-0013 B2, rev 2 "Client and provider paths") the client's params branches and the provider refusal
    Checks.ClientParams(args[0]);
    Checks.ProviderRefusal();
    // (EA-0248, EA-0250) the host's notices and the New world screen's hook: their wiring
    Checks.NewWorldBoxWiring();
    Checks.HostNoticeWiring();
    Checks.VolcanoM6("--volcano-m6-h", args[0]);
    // (fix window F9: EA-0294, EA-0278, EA-0282) the host-column tables and the geology setup's order
    Checks.HostTables(args[0]);
    // (1.23 port P1, P1b: design 3.3, 3.2) one seed for generation, its old arithmetic at the edges; the block-entity reads;
    // the underground check's branch from the schematic
    Checks.SeedWrap();
    Checks.TeleportGround();
    Checks.SeedReads();
    Checks.PlayerCopies();
    Checks.BlockEntityReads();
    Checks.UndergroundBranch();
    // (1.23 port P3b: design 3.2, review F3.4) the five structure guard shims by behaviour, with planted faults
    Checks.StructureShims(args[0]);
    // (EA-0423) the game's rain query answers with Earth's rain for past days, on both sides
    Checks.PastRain(args[0]);
    // (EA-0431, EA-0432) who may ask each /earth subcommand; what a player's game refuses of a server's params
    Checks.CommandAccessChecks();
    Checks.HostileParams(args[0]);
    Console.WriteLine($"PASS {Checks.Count} composition checks");
    return 0;
}
catch (Exception e)
{
    if (args.FirstOrDefault() == "--tree-reads") Console.WriteLine(e);
    Console.WriteLine(args.FirstOrDefault()?.Contains("m6") == true ? e.GetBaseException().Message : e.Message);
    Console.WriteLine($"FAIL after {Checks.Count} composition checks");
    return 1;
}

static partial class Checks
{
    internal static int Count;
    static void Check(bool ok, string message) { Count++; if (!ok) throw new Exception("FAILED: " + message); }
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    enum Hook { Init, RunGame, MapRegion, Chunk }

    /// <summary>The required registration order, with each handler's guard name, pass and target method.</summary>
    static readonly (Hook Hook, string Name, EnumWorldGenPass Pass, string Method)[] Expected =
    {
        (Hook.Init, "init", default, "InitWorldGen"),
        (Hook.RunGame, "running", default, "MarkRunning"),
        (Hook.RunGame, "check terrain", default, "CheckTerrainBeforeRunning"),
        (Hook.MapRegion, "map regions", default, "OnMapRegionGen"),
        (Hook.Chunk, "surface pass", EnumWorldGenPass.Terrain, "BareRock"),
        (Hook.Chunk, "known hot springs", EnumWorldGenPass.Terrain, "KnownHotSprings"),
        (Hook.Chunk, "roads", EnumWorldGenPass.Terrain, "LayRoads"),
        (Hook.Chunk, "terrain pass", EnumWorldGenPass.TerrainFeatures, "SurfacePassRan"),
        (Hook.Chunk, "road surfaces", EnumWorldGenPass.TerrainFeatures, "RestoreRoadSurfaces"),
        (Hook.Chunk, "rock floor", EnumWorldGenPass.Vegetation, "FillRockFloor"),
        (Hook.Chunk, "shore strip plants", EnumWorldGenPass.PreDone, "ClearShorePlants"),
        (Hook.Chunk, "road plants", EnumWorldGenPass.PreDone, "ClearRoadPlants"),
    };

    /// <summary>The registration calls, recorded by a stand-in for the game's event API.</summary>
    internal sealed record Call(string Method, object[] Args);

    public class Recorder : DispatchProxy
    {
        public readonly List<Call> Calls = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            Calls.Add(new Call(method.Name, args));
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }

    internal static void Registrations()
    {
        var events = DispatchProxy.Create<IServerEventAPI, Recorder>();
        var recorder = (Recorder)(object)events;
        var gen = new EarthWorldGen();
        var genType = typeof(EarthWorldGen);
        var direct = genType.GetMethod("RegisterPasses", Any, null, new[] { typeof(IServerEventAPI) }, null);
        bool useDirect = direct is { IsStatic: false };
        var table = genType.Assembly.GetType("EarthMap.PassTable");
        Check(useDirect != (table != null), "exactly one of EarthWorldGen.RegisterPasses and EarthMap.PassTable exists");
        if (useDirect)
        {
            direct.Invoke(gen, new object[] { events });
        }
        else
        {
            const BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var rows = table?.GetField("EarthWorldGenRows", StaticAny);
            var register = table?.GetMethod("Register", StaticAny);
            Check(rows?.IsStatic == true && register?.IsStatic == true, "PassTable has its static rows and Register method");
            register.Invoke(null, new object[] { events, rows.GetValue(null), gen });
        }
        var calls = recorder.Calls;
        Check(calls.Count == Expected.Length, $"Register makes {Expected.Length} calls (made {calls.Count})");
        object surface = typeof(EarthWorldGen).GetField("surfaceHandler", Any).GetValue(gen);
        int runGame = 0;
        for (int i = 0; i < Expected.Length; i++)
        {
            var (hook, name, pass, method) = Expected[i];
            var c = calls[i];
            switch (hook)
            {
                case Hook.Init:
                    Check(c.Method == "InitWorldGenerator" && (string)c.Args[1] == "standard", $"call {i}: InitWorldGenerator(..., \"standard\") (was {c.Method})");
                    Check(c.Args[0] is Delegate init && init.Method.Name == method && init.Method.GetParameters().Length == 0 && ReferenceEquals(init.Target, gen),
                        $"call {i}: the init handler is EarthWorldGen.{method}() of this instance");
                    break;
                case Hook.RunGame:
                    Check(c.Method == "ServerRunPhase" && (EnumServerRunPhase)c.Args[0] == EnumServerRunPhase.RunGame, $"call {i}: ServerRunPhase(RunGame, ...) (was {c.Method})");
                    Check(c.Args[1] is Delegate run && run.Method.Name == method && ReferenceEquals(run.Target, gen),
                        $"call {i}: the run-game callback is EarthWorldGen.{method} of this instance (was {(c.Args[1] as Delegate)?.Method.Name})");
                    runGame++;
                    break;
                case Hook.MapRegion:
                    Check(c.Method == "MapRegionGeneration" && (string)c.Args[1] == "standard", $"call {i}: MapRegionGeneration(..., \"standard\") (was {c.Method})");
                    Check(c.Args[0] is Delegate region && region.Method.Name == method && ReferenceEquals(region.Target, gen), $"call {i}: the map-region handler is EarthWorldGen.{method}");
                    break;
                default:
                    Check(c.Method == "ChunkColumnGeneration" && (EnumWorldGenPass)c.Args[1] == pass && (string)c.Args[2] == "standard",
                        $"call {i}: ChunkColumnGeneration(..., {pass}, \"standard\") (was {c.Method} {(c.Args.Length > 1 ? c.Args[1] : null)})");
                    var guarded = c.Args[0] as Delegate;
                    var closure = guarded?.Target;
                    var inner = closure?.GetType().GetField("handler", Any)?.GetValue(closure) as Delegate;
                    var guardName = closure?.GetType().GetField("pass", Any)?.GetValue(closure) as string;
                    Check(inner?.Method.Name == method && ReferenceEquals(inner.Target, gen), $"call {i}: the {name} row's handler is EarthWorldGen.{method} in Guarded (was {inner?.Method.Name})");
                    Check(guardName == name, $"call {i}: Guarded's name is the row's, \"{name}\" (was \"{guardName}\")");
                    if (name == "surface pass") Check(ReferenceEquals(surface, guarded), "surfaceHandler is the very delegate registered for the surface pass");
                    break;
            }
        }
        Check(runGame == 2, "two run-game callbacks");
        // the first run-game callback sets running (MarkRunning); the second needs a server, so only its identity is checked
        var running = typeof(EarthWorldGen).GetField("running", Any);
        Check((bool)running.GetValue(gen) == false, "running is false before RunGame");
        ((Delegate)calls[1].Args[1]).DynamicInvoke();
        Check((bool)running.GetValue(gen), "the first run-game callback sets running");
    }
}
