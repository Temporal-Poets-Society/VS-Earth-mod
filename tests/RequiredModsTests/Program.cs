using EarthMap;
using System.Text.Json;
using Func4 = System.Func<double, double, double, bool, System.ValueTuple<double, double>>;
using Func3 = System.Func<double, double, double, System.ValueTuple<double, double>>;

int checks = 0;
void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
string Problem(string hv = RequiredMods.HydrologyMinimum, object hydro = null, bool server = true)
    => RequiredMods.Problem(hv, hydro ?? new Hydro(), server);
Check(Problem() == null, "Minimum provider versions and APIs load");
Check(Problem("0.7.0-rc.1") == null && Problem("0.7.0-rc.2") == null && Problem("0.7.0") == null && Problem("0.7.1") == null,
    "Hydrology 0.7.0's release candidates and later (the first for game 1.23) load");
foreach (string version in new[] { null, "", "garbage", "0.1.9", "0.1.10", "0.1.13", "0.6.0", "0.6.1", "0.6.1-pre.1", "0.6.1-rivers.1", "0.6.2-rivers.7", "0.6.2-rc.1", "0.6.2-rc.3", "0.6.2-rc.4", "0.6.2-rc.13", "0.6.2", "0.7.0-pre.1" })
    Check(Problem(hv: version)?.Contains("Hydrology") == true, "Reject old/missing/invalid Hydrology: " + version);
Check(Problem(hydro: new OldHydro())?.Contains("EarthRiverQueryVersion") == true, "Reject version 2 river capabilities (Hydrology 0.6.1)");
Check(Problem(hydro: new object())?.Contains("EarthRiverQueryVersion") == true, "Reject a missing Hydrology API despite its version");
Check(RequiredMods.Problem(RequiredMods.HydrologyMinimum, null, true) != null, "Reject a disabled/unloaded Hydrology system");
Check(RequiredMods.QueryVersion(new Hydro()) == 3 && RequiredMods.QueryVersion(new OldHydro()) == 2 && RequiredMods.QueryVersion(new object()) == 0
    && RequiredMods.QueryVersion((object)null) == 0, "River query version read from a Hydrology system, 0 without one");
Check(RequiredMods.Problem(null, null, false) == null, "Client accepts server-only Hydrology");
// Sea is optional (decision 0041): no provider check, only EarthWeather's binding of a compatible one
Check(RequiredMods.SeaWindSetter(new SeaProvider()) != null && RequiredMods.SeaWindClearer(new SeaProvider()) != null, "A compatible Sea provider binds");
Check(RequiredMods.SeaWindSetter(new ExtraOverloadProvider()) != null, "Compatible providers may add other overloads");
foreach (object provider in new object[] { new object(), new WrongReturn(), new StaticProvider(), new GenericOnlyProvider() })
    Check(RequiredMods.SeaWindSetter(provider) == null, "An incompatible Sea provider doesn't bind: " + provider.GetType().Name);
Check(RequiredMods.SeaWindClearer(new MissingClear()) == null && RequiredMods.SeaWindSetter(null) == null, "No clearer, no provider: nothing binds");

Check(RequiredMods.NeedsProviders(new EarthParams { Enabled = true }, false, "standard", "surviveandbuild", false), "Saved Earth cannot bypass guards by changing style/config");
Check(!RequiredMods.NeedsProviders(new EarthParams { Enabled = false }, true, "standard", "earth", true), "Saved inactive world remains inactive");
Check(RequiredMods.NeedsProviders(null, true, "standard", "earth", true), "New Earth requires providers");
foreach (var input in new[] { (false, "standard", "earth", true), (true, "standard", "surviveandbuild", true), (true, "superflat", "earth", true), (true, "standard", "earth", false) })
    Check(!RequiredMods.NeedsProviders(null, input.Item1, input.Item2, input.Item3, input.Item4), "Inactive/vanilla worlds do not run provider guards");
FlocksChecks.Run(Check);
var events = new List<string>();
RequiredMods.Enforce(null, () => events.Add("stop"), _ => events.Add("log"));
Check(events.Count == 0, "Successful preflight has no stop/log effects");
try
{
    RequiredMods.Enforce("Hydrology capability missing", () => events.Add("stop"), _ => events.Add("log"));
    throw new Exception("Expected startup refusal");
}
catch (InvalidOperationException e)
{
    Check(events.SequenceEqual(new[] { "log", "stop" }), "Stop request precedes the exception swallowed by the game loader");
    Check(e.Message.Contains("Hydrology capability missing") && e.Message.Contains("restart"), "Actionable failure reaches the loader");
}
// review A5: a saved world needs the data store files its rules read, not all 40. An Earth 1.0.x world reads only what
// its two Mod DB packs carry (tools/package-publication.py at v1.0.2) plus the soil sites and wetlands 2.0 reads for
// every world; a world with every rule reads them all but one courses pair (rules 4 reads snap-2/arms-2, rules 5
// snap-3/arms-3 in their place, decision 0092)
var store = EarthMap.Core.EarthDataStore.Files.Select(f => f.Name).ToHashSet();
var packs = new[] { "terrain.bin", "summits.bin", "peaks.json", "glaciers.bin", "rivers.bin", "islands.bin", "coasts.bin", "lakes.bin", "shores.bin" };
Check(packs.All(store.Contains) && store.Count == 40, "the 1.0.2 packs' 9 files are store files, of 40");
// (decision 0122: a 1.0.x world is refused at load, so what it would read is no longer checked; EarthWorldOptionsTests'
// SupportFloorChecks refuse it)
var bare = EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, Cylinder = true });
// (decision 0122: every world this build runs has the shore strip, shore rules 3, so its beaches file too)
Check(bare.SetEquals(new[] { "terrain.bin", "rivers.bin", "soil-site.bin", "wetlands.bin", EarthMap.Core.ShoreMaterialData.FileName }),
    "A5: every world reads the grid, rivers.bin, the soil sites, wetlands and OSM's beaches (" + string.Join(", ", bare.OrderBy(n => n)) + ")");
var all = new EarthParams { Enabled = true, Cylinder = true, Rivers = true, Islands = 1, Coasts = 2, RiverEnds = 1, LakeShores = 1, Summits = 2, Glaciers = 1,
    AlpineSurfaceRules = 2, SeaReferee = 2, CoarseElevation = 1, RiverCourses = 5, SpringRules = EarthParams.SpringRulesStreams, GroundColumns = 1, SoilRules = 3, ShoreRules = 1 };
var allFiles = EarthMapSystem.StoreFilesRead(all);
var pair4 = new[] { "rivers-glo90-snap-2.bin", "rivers-glo90-arms-2.bin" };
var pair5 = new[] { "rivers-glo90-snap-3.bin", "rivers-glo90-arms-3.bin" };
Check(allFiles.SetEquals(store.Except(pair4)), "A5: a world with every rule reads all 40 but courses rules 4's pair (missing: " + string.Join(", ", store.Except(pair4).Except(allFiles)) + ")");
var courses4 = EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, RiverCourses = 4 });
Check(pair4.All(courses4.Contains) && !pair5.Any(courses4.Contains) && pair5.All(allFiles.Contains),
    "A5: courses rules 4 reads snap-2/arms-2 and rules 5 snap-3/arms-3, not both pairs");
Check(EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, RiverCourses = 1 }).Contains("rivers-glo90.bin")
    && !EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, RiverCourses = 1 }).Contains("rivers-glo90-snap.bin")
    && EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, GroundColumns = 2, SoilRules = 3 }).Count(n => n.EndsWith(".egt") || n.EndsWith(".egts")) == 13
    && EarthMapSystem.StoreFilesRead(new EarthParams { Enabled = true, GroundColumns = 2, SoilRules = 3 }).Contains("floodplains.bin"),
    "A5: each rule brings its own files (river courses 1: rivers-glo90.bin alone; ground columns: the 13 2' sets and the floodplains, decision 0122)");
string root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "modinfo.json")));
var deps = manifest.RootElement.GetProperty("dependencies");
Check(deps.GetProperty("hydrology").GetString() == RequiredMods.HydrologyMinimum, "Manifest agrees with Hydrology's runtime minimum");
Check(!deps.TryGetProperty("sea", out _), "Manifest has no hard Sea dependency");
// (EA-0384, decision 0087) the start's report on each side, as the mod's own DLL makes it: a world with CHELSA's temperatures
// on an Earth without temperature-1318.bin, or with a damaged one, names that file once, whatever its saved Climate1318
foreach (int climate in new[] { 0, 1 })
    foreach (byte[] past in new[] { null, new byte[20] })
    {
        string[] lines = ClimateReport(climate, past);
        Check(lines.Length == 1 && lines[0].Contains("earthdata/temperature-1318.bin") && !lines[0].Contains("temperature.bin") && lines[0].Contains("the coarse grid"),
            $"EA-0384: without a readable temperature-1318.bin a world with Climate1318 {climate} says so: " + string.Join(" | ", lines));
    }
Check(ClimateReport(0, File.ReadAllBytes(Path.Combine(root, "earthdata", "temperature-1318.bin"))).Length == 0, "EA-0384: with it nothing is said, temperature.bin or not");
string[] ClimateReport(int climate1318, byte[] past)
{
    const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var data = EarthMap.Core.EarthData.Load(name => name == "temperature-1318.bin" ? past == null ? null : new MemoryStream(past)
        : name == "temperature.bin" ? null : EarthMap.Core.EarthData.OpenDataFile(root, name), false);
    var p = new EarthParams { Enabled = true, ClimateRules = EarthMap.Core.TerrainModel.RealLapseRules, Climate1318 = climate1318 };
    p.ConfigureClimateData(data);
    var system = new EarthMapSystem();
    var mod = new LoggingMod();
    var logger = System.Reflection.DispatchProxy.Create<Vintagestory.API.Common.ILogger, ErrorLog>();
    typeof(Vintagestory.API.Common.Mod).GetProperty("Logger").SetValue(mod, logger);
    typeof(Vintagestory.API.Common.ModSystem).GetProperty("Mod").SetValue(system, mod);
    typeof(EarthMapSystem).GetProperty("Data").SetValue(system, data);
    typeof(EarthMapSystem).GetMethod("ReportMissingClimateData", any).Invoke(system, new object[] { p, "the coarse grid", "an older fix" });
    return ((ErrorLog)(object)logger).Errors.ToArray();
}
Console.WriteLine($"Required mod checks: {checks} passed.");

sealed class LoggingMod : Vintagestory.API.Common.Mod { }
public class ErrorLog : System.Reflection.DispatchProxy
{
    public readonly List<string> Errors = new();
    protected override object Invoke(System.Reflection.MethodInfo method, object[] args)
    {
        if (method.Name == "Error" && args[0] is string format) Errors.Add(args.Length > 1 ? string.Format(format, (object[])args[1]) : format);
        return null;
    }
}
sealed class Hydro { public const int EarthRiverQueryVersion = 3; }
sealed class OldHydro { public const int EarthRiverQueryVersion = 2; }
class SeaProvider
{
    public bool SetWindProvider(string name, Func4 wind, Func3 prevailing) => true;
    public void ClearWindProvider(string name) { }
}
sealed class MissingClear { public bool SetWindProvider(string name, Func4 wind, Func3 prevailing) => true; }
sealed class WrongReturn
{
    public void SetWindProvider(string name, Func4 wind, Func3 prevailing) { }
    public void ClearWindProvider(string name) { }
}
sealed class StaticProvider
{
    public static bool SetWindProvider(string name, Func4 wind, Func3 prevailing) => true;
    public static void ClearWindProvider(string name) { }
}
sealed class ExtraOverloadProvider : SeaProvider
{
    public bool SetWindProvider<T>(string name, Func4 wind, Func3 prevailing) => true;
}
sealed class GenericOnlyProvider
{
    public bool SetWindProvider<T>(string name, Func4 wind, Func3 prevailing) => true;
    public void ClearWindProvider(string name) { }
}
