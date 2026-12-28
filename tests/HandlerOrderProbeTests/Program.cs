using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EarthHandlerOrderProbe;
using HarmonyLib;

// SU-0013 (Codex's review of claude/pilot-prereqs, finding 3): PatchRunOrder keeps each owner's identity. Real Harmony
// patches on dummy methods in this process: the same prefix method registered by two owners (the second owner first), and
// a high-priority owner registered last. The run order must name each owner once, in Harmony's order, and agree with
// PatchProcessor.GetSortedPatchMethods. (Codex's second review) The same patches are then read back from the JSON the
// probe's own HandlerOrderProbe.Harmony() writes, so a probe that went back to labelling by method fails here too.
// Exit 0 when every check passes.
static class Program
{
    static int checks, failures;

    static bool Check(bool ok, string what)
    {
        checks++;
        if (ok) return true;
        failures++;
        Console.Error.WriteLine("FAIL " + what);
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ProbeJson(string sharedName)
    {
        string json = EarthHandlerOrderProbe.HandlerOrderProbe.Harmony().ToJsonString();
        using var doc = JsonDocument.Parse(json);
        JsonElement? row = null;
        foreach (var r in doc.RootElement.EnumerateArray())
            if (r.GetProperty("target").GetString() == "Targets.A()") row = r;
        if (!Check(row.HasValue, "the probe's JSON has a row for Targets.A()")) return;
        string[] Strings(string name) => row.Value.TryGetProperty(name, out var a) ? a.EnumerateArray().Select(x => x.ToString()).ToArray() : new string[0];
        var run = Strings("prefixesRunOrder");
        Check(run.SequenceEqual(new[] { "fx.second " + sharedName, "fx.first " + sharedName }),
            $"the probe's JSON prefixesRunOrder keeps each owner, in run order: {string.Join(" > ", run)}");
        Check(!row.Value.TryGetProperty("prefixesRunOrderError", out _), "the probe's JSON has no run order error");
        var owners = row.Value.GetProperty("prefixes").EnumerateArray().Select(p => p.GetProperty("owner").GetString()).ToArray();
        Check(owners.OrderBy(o => o, StringComparer.Ordinal).SequenceEqual(new[] { "fx.first", "fx.second" }), $"the probe's JSON lists both owners' prefixes: {string.Join(", ", owners)}");
    }

    static int Main()
    {
        // the game's API (the probe's base class) and its libraries, from the game folder, as the game loads them
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY");
        if (string.IsNullOrEmpty(game)) game = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { game, System.IO.Path.Combine(game, "Lib") })
                if (System.IO.File.Exists(System.IO.Path.Combine(dir, name))) return Assembly.LoadFrom(System.IO.Path.Combine(dir, name));
            return null;
        };
        Console.WriteLine($"Harmony {typeof(Harmony).Assembly.GetName().Version} on .NET {Environment.Version}");
        var shared = typeof(Patches).GetMethod(nameof(Patches.Shared));
        var own = typeof(Patches).GetMethod(nameof(Patches.Own));
        var first = new Harmony("fx.first");
        var second = new Harmony("fx.second");
        var high = new Harmony("fx.high");
        try
        {
            // 1. one prefix method, two owners, registered in reversed order (second, then first)
            var a = typeof(Targets).GetMethod(nameof(Targets.A));
            second.Patch(a, prefix: new HarmonyMethod(shared));
            first.Patch(a, prefix: new HarmonyMethod(shared));
            var infoA = Harmony.GetPatchInfo(a);
            var labels = PatchRunOrder.Labels(a, infoA.Prefixes.ToArray());
            string sharedName = typeof(Patches).FullName + "." + nameof(Patches.Shared);
            Check(labels.SequenceEqual(new[] { "fx.second " + sharedName, "fx.first " + sharedName }),
                $"the same method from two owners keeps each owner, in registration order: {string.Join(" > ", labels)}");
            Check(labels.Distinct().Count() == 2, "both owners are named (the old lookup by method gave both the first owner's name)");

            // 2. a high-priority owner registered last runs first; equal priorities keep their registration order
            var b = typeof(Targets).GetMethod(nameof(Targets.B));
            first.Patch(b, prefix: new HarmonyMethod(shared));
            second.Patch(b, prefix: new HarmonyMethod(own));
            high.Patch(b, prefix: new HarmonyMethod(shared) { priority = Priority.High });
            var infoB = Harmony.GetPatchInfo(b);
            var order = PatchRunOrder.Of(b, infoB.Prefixes.ToArray());
            Check(order.Select(p => p.owner).SequenceEqual(new[] { "fx.high", "fx.first", "fx.second" }),
                $"priority before registration order: {string.Join(" > ", order.Select(p => p.owner))}");
            var methods = PatchProcessor.GetSortedPatchMethods(b, infoB.Prefixes.ToArray());
            Check(methods.SequenceEqual(order.Select(p => p.PatchMethod)), "the run order agrees with PatchProcessor.GetSortedPatchMethods");

            // 3. the patches really run in that order (the dummy records its callers)
            Patches.Log.Clear();
            Targets.B();
            Check(Patches.Log.Count == 3 && Patches.Log[1] == "Shared" && Patches.Log[2] == "Own",
                $"Harmony runs them in that order: {string.Join(" > ", Patches.Log)}");

            // 4. the probe's JSON for these patches: each owner by name, in run order (HandlerOrderProbe.Harmony, Probe.cs)
            ProbeJson(sharedName);

            // 5. no patches: an empty order
            Check(PatchRunOrder.Of(a, new Patch[0]).Count == 0, "no patches give an empty run order");
        }
        catch (Exception e) { Check(false, "patching and reading the run order: " + e); }
        finally { first.UnpatchAll("fx.first"); second.UnpatchAll("fx.second"); high.UnpatchAll("fx.high"); }

        Console.WriteLine(failures == 0 ? $"PASS {checks} patch run order checks" : $"FAIL {failures} of {checks} patch run order checks");
        return failures == 0 ? 0 : 1;
    }
}

public static class Targets
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static void A() { }
    [MethodImpl(MethodImplOptions.NoInlining)] public static void B() { }
}

public static class Patches
{
    public static readonly System.Collections.Generic.List<string> Log = new System.Collections.Generic.List<string>();
    public static void Shared() => Log.Add("Shared");
    public static void Own() => Log.Add("Own");
}
