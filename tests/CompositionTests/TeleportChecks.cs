// (EA-0426) /earth tp looks up the ground to land on off the main thread: the first ask about a region lays out its small
// streams, for which every player on the server stood still (5 to 10 s in the Amazon).
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;

static partial class Checks
{
    internal static void TeleportGround()
    {
        var commands = typeof(EarthWorldGen).Assembly.GetType("EarthMap.EarthCommands", true);
        bool AsksColumn(MethodBase m) => Instructions(m, out _).Any(x => (IsCall(x) || x.Op == OpCodes.Ldftn) && Resolve(m, x) is { } callee
            && callee.DeclaringType == typeof(EarthMap.Core.TerrainModel) && callee.Name.StartsWith("Get", StringComparison.Ordinal) && callee.Name.Contains("Column"));
        foreach (string name in new[] { "TeleportWhenLoaded", "TeleportTo", "Arrive", "Pump", "Landed", "Forget", "OnColumnLoaded" })
        {
            var m = commands.GetMethod(name, Any | BindingFlags.DeclaredOnly);
            Check(m != null && !AsksColumn(m), $"EarthCommands.{name} asks for no column itself (on the main thread)");
        }
        // the one ask is in the function TeleportTo hands to Task.Run
        var to = commands.GetMethod("TeleportTo", Any | BindingFlags.DeclaredOnly);
        var il = Instructions(to, out _);
        int run = il.FindIndex(x => IsCall(x) && Resolve(to, x) is { Name: "Run" } r && r.DeclaringType == typeof(System.Threading.Tasks.Task));
        int given = run < 0 ? -1 : il.FindLastIndex(run, x => x.Op == OpCodes.Ldftn);
        Check(given >= 0 && AsksColumn(Resolve(to, il[given])), "EarthCommands.TeleportTo looks the ground up in Task.Run");
        Console.WriteLine("  /earth tp: the ground is looked up off the main thread");
    }
}
