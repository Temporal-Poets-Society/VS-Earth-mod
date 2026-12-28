// (SU-0013 B2, rev 2 "Client and provider paths") The client's parameters handler and the provider refusal, replayed
// offline against the built DLL. OnParams: each branch (enabled, disabled, climate data that cannot load) resets the
// season layer and publishes the params, sky, model, sea level and lapse claim before its one ParamsReady, which sees them.
// The refusal: StartServerSide asks RequiredMods before it changes the world's size or registers its WorldReady step, and a
// world being created (new, or a first creation's retry) without its providers is logged, stopped and thrown out.
using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

static partial class Checks
{
    /// <summary>What one ParamsReady handler saw of the root and vanilla's climate when it ran.</summary>
    sealed record Seen(EarthParams Params, bool Model, bool Seasons, bool Sky, int SeaLevel, bool Lapse, bool Data);

    sealed class ClientRig
    {
        internal EarthMapSystem System;
        internal EarthRoot Root;
        internal World W = new();
        internal readonly List<Seen> Seen = new();
        internal int Errors => W.Log.Count(l => l.StartsWith("log.Error("));
    }

    static IDictionary LapseUsers()
        => (IDictionary)typeof(EarthMapSystem).Assembly.GetType("EarthMap.ClimateLapse", true).GetField("users", Any).GetValue(null);

    /// <summary>A client-side EarthMapSystem as StartClientSide leaves it, offline: its mod (data from <paramref name="source"/>),
    /// a logger and client API that record their calls, and a ParamsReady handler that records what it sees.</summary>
    static ClientRig Client(string source)
    {
        var rig = new ClientRig { System = new EarthMapSystem() };
        var mod = new TestMod();
        typeof(Mod).GetProperty("SourcePath").SetValue(mod, source);
        typeof(Mod).GetProperty("Logger").SetValue(mod, Fake.Make<ILogger>("log", rig.W.Log, rig.W.Show));
        typeof(ModSystem).GetProperty("Mod").SetValue(rig.System, mod);
        var capi = Fake.Make<ICoreClientAPI>("capi", rig.W.Log, rig.W.Show);
        ((Fake)(object)capi).Values["get_Side"] = EnumAppSide.Client;
        var capiField = typeof(EarthMapSystem).GetField("capi", Any);
        Check(capiField?.FieldType == typeof(ICoreClientAPI), "EarthMapSystem.capi is the client API field");
        capiField.SetValue(rig.System, capi);
        rig.Root = (EarthRoot)typeof(EarthMapSystem).GetField("root", Any).GetValue(rig.System);
        var root = rig.Root;
        root.ParamsReady += p => rig.Seen.Add(new Seen(root.Params, root.Model != null, root.Seasons != null, root.LongitudeAt(0) != null,
            Climate.Sealevel, LapseUsers().Contains(rig.System), root.Data != null));
        return rig;
    }

    static void OnParams(ClientRig rig, EarthParams p)
    {
        // a layer from the world before: each world's params start their own afresh
        rig.Root.Seasons = (SeasonData)RuntimeHelpers.GetUninitializedObject(typeof(SeasonData));
        var handler = typeof(EarthMapSystem).GetMethod("OnParams", Any, null, new[] { typeof(EarthParams) }, null);
        Check(handler != null, "EarthMapSystem.OnParams(EarthParams) exists");
        handler.Invoke(rig.System, new object[] { p });
    }

    /// <summary>A world's params as a server sends them, its vertical scale the defaults for its height (EA-0432: a player's
    /// game refuses one without finite heights).</summary>
    static EarthParams ClientWorld()
    {
        var v = VerticalScale.ForWorld(384, 165);
        return new()
        {
            Enabled = true, ClimateRules = TerrainModel.RealLapseRules, MapHeight = 384, SeaLevel = 165,
            TopY = v.TopY, LandH0 = v.LandH0, MaxDepth = v.MaxDepth, SeaD0 = v.SeaD0,
            RingStart = 0, RingLength = 36000, Wraps = true, Gutter = 0, EquatorZ = 10000, BlocksPerDegreeZ = 100, SeamLon0 = -180,
        };
    }

    internal static void ClientParams(string repo)
    {
        const int before = 77;
        int vanilla = Climate.Sealevel;
        string empty = Directory.CreateTempSubdirectory("earth-client-").FullName;
        try
        {
            // enabled: the climate data loads from the mod, the client's climate-only model and the world's sea level
            Climate.Sealevel = before;
            var on = Client(repo);
            var world = ClientWorld();
            OnParams(on, world);
            Check(on.Seen.Count == 1, $"enabled: ParamsReady raised once (raised {on.Seen.Count})");
            var s = on.Seen[0];
            Check(ReferenceEquals(s.Params, world), "enabled: ParamsReady sees the root's params set to the received ones");
            Check(!s.Seasons, "enabled: ParamsReady sees the season layer reset");
            Check(s.Data && s.Model && on.Root.Model.ClientClimate, "enabled: ParamsReady sees the data loaded and the client's climate-only model");
            Check(s.Sky, "enabled: ParamsReady sees the sky longitude set");
            Check(s.SeaLevel == world.SeaLevel, $"enabled: ParamsReady sees vanilla's sea level at the world's {world.SeaLevel} (saw {s.SeaLevel})");
            Check(s.Lapse, "enabled: ParamsReady sees the side's lapse claim (climate rules 2)");
            Check(on.Errors == 0, $"enabled: nothing logged as an error ({string.Join("; ", on.W.Log.Where(l => l.StartsWith("log.Error(")))})");

            // disabled after it: everything the enabled params set is taken back, the sea level restored
            var off = new EarthParams { Enabled = false };
            OnParams(on, off);
            Check(on.Seen.Count == 2, $"disabled: ParamsReady raised once more (raised {on.Seen.Count - 1})");
            s = on.Seen[1];
            Check(ReferenceEquals(s.Params, off), "disabled: ParamsReady sees the disabled params published");
            Check(!s.Seasons, "disabled: ParamsReady sees the season layer reset");
            Check(!s.Model && !s.Sky && !s.Lapse, $"disabled: ParamsReady sees no model, no sky and no lapse claim (model {s.Model}, sky {s.Sky}, lapse {s.Lapse})");
            Check(s.SeaLevel == before, $"disabled: ParamsReady sees vanilla's sea level put back to {before} (saw {s.SeaLevel})");
            on.System.Dispose();

            // the climate data cannot load (a mod folder without it): logged, and the params still published once
            Climate.Sealevel = before;
            var failed = Client(empty);
            OnParams(failed, ClientWorld());
            Check(failed.Seen.Count == 1, $"load failure: ParamsReady raised once (raised {failed.Seen.Count})");
            s = failed.Seen[0];
            Check(s.Params?.Enabled == true && !s.Seasons, "load failure: ParamsReady sees the params published and the season layer reset");
            Check(!s.Data && !s.Model && !s.Lapse, $"load failure: no data, model or lapse claim (data {s.Data}, model {s.Model}, lapse {s.Lapse})");
            Check(s.Sky, "load failure: the sky longitude, set before the data, stays");
            Check(s.SeaLevel == before, $"load failure: vanilla's sea level untouched (saw {s.SeaLevel})");
            Check(failed.W.Log.Any(l => l.StartsWith("log.Error(") && l.Contains("Could not load the Earth climate data")),
                "load failure: \"Could not load the Earth climate data\" logged");
            failed.System.Dispose();
            Check(!LapseUsers().Contains(on.System) && !LapseUsers().Contains(failed.System), "disposed: no lapse claim left");
            Console.WriteLine($"  client params: enabled, disabled and load-failure branches replayed ({on.Seen.Count + failed.Seen.Count} notifications)");
        }
        finally
        {
            Climate.Sealevel = vanilla;
            Directory.Delete(empty, true);
        }
    }

    /// <summary>
    /// (EA-0432) Params no Earth server sends, as a broken or hostile one could: the player's game refuses each before it builds
    /// anything from it (no model, no lapse table, no sea level of its own), logs it, and runs as in a world without Earth.
    /// The world height of half a billion is only asked of <see cref="EarthParams.ClientRefusal"/>: given to OnParams
    /// before the fix, it made a 2 GB table.
    /// </summary>
    internal static void HostileParams(string repo)
    {
        int vanilla = Climate.Sealevel;
        var cases = new (string Name, Action<EarthParams> Break)[]
        {
            ("a sea level at the world's top", p => p.TopY = p.SeaLevel),
            ("a land curve of 0", p => p.LandH0 = 0),
            ("a sea curve that is not a number", p => p.SeaD0 = double.NaN),
            ("a sea level of int.MaxValue - 10", p => p.SeaLevel = int.MaxValue - 10),
            ("a layout without a ring", p => p.RingLength = double.NaN),
            ("a gutter as long as the ring", p => p.Gutter = p.RingLength),
        };
        try
        {
            foreach (var (name, broken) in cases)
            {
                Climate.Sealevel = 77;
                var rig = Client(repo);
                var p = ClientWorld();
                broken(p);
                OnParams(rig, p);
                var s = rig.Seen.Single();
                Check(!s.Model && !s.Lapse && s.SeaLevel == 77, $"{name}: no model, lapse table or sea level built from it (model {s.Model}, lapse {s.Lapse}, sea level {s.SeaLevel})");
                Check(s.Params?.Enabled == false, $"{name}: published as a world without Earth");
                Check(rig.W.Log.Any(l => l.StartsWith("log.Error(") && l.Contains("can't use")), $"{name}: logged as an error");
                rig.System.Dispose();
            }
            var tall = ClientWorld();
            tall.MapHeight = 500_000_000;
            Check(tall.ClientRefusal().Contains("world height"), $"a world height of half a billion is refused ({tall.ClientRefusal()})");
            Check(ClientWorld().ClientRefusal() == "", $"a world as a server sends it is taken ({ClientWorld().ClientRefusal()})");
            // the weather's settings: within earth.json's ranges, or vanilla weather on this side
            var weather = typeof(EarthMapSystem).Assembly.GetType("EarthMap.EarthWeather", true).GetMethod("SettingsUsable", Any);
            bool Usable(double pace, double rain, double storms)
                => weather != null && (bool)weather.Invoke(null, new object[] { new EarthParams { WeatherPace = pace, RainFrequency = rain, StormFrequency = storms } });
            Check(Usable(1, 1, 1) && Usable(0, 0, 0) && Usable(8, 3, 5), "the weather's settings within their ranges (and a pace of 0, an older world's) are used");
            Check(!Usable(1, 1, 1e9) && !Usable(1, 1e9, 1) && !Usable(1e9, 1, 1) && !Usable(1, -1, 1) && !Usable(double.NaN, 1, 1),
                "a storm or rain frequency or a pace past its range keeps vanilla's weather");
            var off = new EarthParams { Enabled = false, MapHeight = -1 };
            Check(off.ClientRefusal() == "", "params without Earth are not checked");
            Console.WriteLine($"  hostile params: {cases.Length + 1} refused before anything is built from them");
        }
        finally { Climate.Sealevel = vanilla; }
    }

    /// <summary>A save as StartServerSide reads it: its flags and stored data by key.</summary>
    public class SaveStandIn : DispatchProxy
    {
        internal readonly Dictionary<string, byte[]> Data = new();
        internal bool IsNew;
        internal string PlayStyle;
        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "get_IsNew" => IsNew,
            "get_WorldType" => "standard",
            "get_PlayStyle" => PlayStyle,
            "GetData" => Data.TryGetValue((string)args[0], out var bytes) ? bytes : null,
            _ => throw new NotSupportedException("the save stand-in does not answer " + method.Name),
        };
    }

    internal static void ProviderRefusal()
    {
        // the order in StartServerSide: the providers are asked before the size is changed and before the WorldReady step
        var start = typeof(EarthMapSystem).GetMethod("StartServerSide", Any, null, new[] { typeof(ICoreServerAPI) }, null);
        var il = Instructions(start, out bool complete);
        Check(complete, "StartServerSide's IL read to the end");
        int At(System.Func<MethodBase, bool> match) => il.FindIndex(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(start, x) is MethodBase m && match(m));
        int ensure = At(m => m.DeclaringType == typeof(RequiredMods) && m.Name == "EnsureForWorld");
        int size = At(m => m.DeclaringType?.Name == "EarthWorldOptions" && m.Name == "ApplySize");
        var phases = il.Select((x, i) => (x, i))
            .Where(p => (p.x.Op == OpCodes.Call || p.x.Op == OpCodes.Callvirt) && Resolve(start, p.x)?.Name == "ServerRunPhase")
            .Select(p => (Index: p.i, Phase: il.Take(PreviousLdftn(il, p.i)).Select(Constant).LastOrDefault(c => c != null))).ToList();
        int worldReady = phases.FirstOrDefault(p => p.Phase == (int)EnumServerRunPhase.WorldReady).Index;
        Check(ensure >= 0 && size >= 0 && worldReady > 0, $"StartServerSide calls EnsureForWorld, ApplySize and ServerRunPhase(WorldReady) (at {ensure}, {size}, {worldReady})");
        Check(ensure < size && ensure < worldReady, $"StartServerSide asks RequiredMods before ApplySize and the WorldReady step (at {ensure}, {size}, {worldReady})");

        // the replay: no Hydrology, and the save in each state the refusal reads
        string style = WorldOptions.PlayStyleCodes[0];
        var mark = new byte[] { 1 };
        var cases = new (string Name, bool IsNew, bool Mark, bool Record, bool Saved, bool Refused)[]
        {
            ("a new save", true, false, false, false, true),
            ("a first creation's retry (creating mark, no Cylinder World record)", false, true, false, false, true),
            ("a played world (creating mark beside the Cylinder World record)", false, true, true, false, false),
            ("a saved Earth world", false, false, true, true, true),
        };
        foreach (var c in cases)
        {
            var w = new World();
            var api = Fake.Make<ICoreServerAPI>("api", w.Log, w.Show);
            var save = (SaveStandIn)(object)DispatchProxy.Create<ISaveGame, SaveStandIn>();
            save.IsNew = c.IsNew; save.PlayStyle = style;
            if (c.Mark) save.Data[EarthParams.CreatingKey] = mark;
            if (c.Record) save.Data[EarthParams.CylinderRecordKey] = mark;
            if (c.Saved) save.Data[EarthParams.SaveKey] = SerializerUtil.Serialize(new EarthParams { Enabled = true });
            var manager = Fake.Make<IWorldManagerAPI>("api.WorldManager", w.Log, w.Show);
            ((Fake)(object)manager).Values["get_SaveGame"] = save;
            ((Fake)(object)api).Values["get_WorldManager"] = manager;
            ((Fake)(object)api).Values["get_Side"] = EnumAppSide.Server;
            Exception thrown = null;
            try { RequiredMods.EnsureForWorld(api, true); }
            catch (Exception e) { thrown = e; }
            int error = w.Log.FindIndex(l => l.StartsWith("api.Logger.Error(") && l.Contains("Earth cannot load this world"));
            int stop = w.Log.FindIndex(l => l == "api.Server.ShutDown()");
            if (c.Refused)
            {
                Check(thrown is InvalidOperationException && thrown.Message.Contains("Hydrology"), $"{c.Name}: refused without Hydrology (threw {thrown?.GetType().Name})");
                Check(error >= 0 && stop > error, $"{c.Name}: the refusal is logged, then the server stopped (at {error}, {stop})");
            }
            else Check(thrown == null && error < 0 && stop < 0, $"{c.Name}: not checked, nothing stopped ({thrown?.Message})");
        }
        Console.WriteLine($"  provider refusal: asked before the size and WorldReady; {cases.Length} save states replayed");
    }
}
