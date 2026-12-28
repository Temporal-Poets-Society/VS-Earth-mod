using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace EarthRuler;

/// <summary>
/// (SU-0013 O2, level B 7; target.md 15.15 revisions 3 and 3.1, P1, plan 13.10 point 2) The adapters' publication: what
/// EarthMapSystem.Start writes into the ground, rock and ore adapters (their root, and from O2-3 their pass state) and what
/// the threads that read it later see. Level A cannot see this.
/// <list type="bullet">
/// <item>the expectations, member by member and by the build's stage (<see cref="Expected"/>): before O2-2 none; from O2-2
/// each of the six adapters' root (the forest floor's is its Root property); from O2-3 also the pass state of the four
/// that read it (not deposit depths, not the forest floor). An expected member that is missing, unset or another
/// session's object fails;</item>
/// <item>the sequential oracle: each expected member at the entry of its adapter's StartServerSide (the main thread), and
/// the forest floor's (which has none) when the report is made;</item>
/// <item>the interleaved check: each expected member as each thread reads it at its first call of each generation entry.</item>
/// </list>
/// Fields are found as instance or static fields, so a member moved into a [ThreadStatic] static reads as each thread
/// sees it. Installed from RulerMod.Start (after every Start, before any StartServerSide), only for level B.
/// </summary>
static class Publication
{
    static ICoreAPI api;
    static int mainThread;
    static readonly ConcurrentQueue<string> lines = new();
    static readonly ConcurrentDictionary<(string Entry, int Thread), byte> seen = new();
    static readonly ConcurrentDictionary<string, (int Threads, int Workers, int Same, int Different)> entries = new();
    static int different;

    /// <summary>The adapters, and the member each holds of what Start publishes (field, or property for the forest floor).</summary>
    static readonly (string Type, string Root, bool Passes)[] Adapters =
    {
        ("EarthMap.EarthGeology", "root", true), ("EarthMap.EarthOres", "root", true), ("EarthMap.EarthDepositDepths", "root", false),
        ("EarthMap.EarthVanillaStrata", "root", true), ("EarthMap.EarthWaterTable", "root", true),
        ("EarthMap.EarthForestFloorSoilSystem", "Root", false),
    };

    /// <summary>The build's stage: 0 before O2-2 (no root hand-off), 2 from O2-2 (EarthRoot.Stopping), 3 from O2-3 (IPassState).</summary>
    static int Stage()
    {
        if (AccessTools.TypeByName("EarthMap.IPassState") != null) return 3;
        var root = AccessTools.TypeByName("EarthMap.EarthRoot");
        return root?.GetProperty("Stopping", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null ? 2 : 0;
    }

    /// <summary>The members expected of an adapter at this build's stage.</summary>
    static IEnumerable<string> Expected(string type)
    {
        int stage = Stage();
        var a = Adapters.FirstOrDefault(x => x.Type == type);
        if (a.Type == null || stage < 2) yield break;
        yield return a.Root;
        if (stage >= 3 && a.Passes) yield return "passes";
    }

    /// <summary>The generation-thread entries (type, method); static ones read their adapter as the mod system of their type.</summary>
    static readonly (string Type, string Method)[] Entries =
    {
        ("EarthMap.EarthGeology", "AfterStrata"), ("EarthMap.EarthGeology", "AfterSoil"), ("EarthMap.EarthGeology", "AfterDeposits"),
        ("EarthMap.EarthGeology", "BeforeDeposit"), ("EarthMap.EarthOres", "AfterStrata"), ("EarthMap.EarthWaterTable", "OnPreDone"),
        ("EarthMap.EarthVanillaStrata", "Lay"),
    };

    /// <summary>The entries each world must call.</summary>
    public static readonly Dictionary<string, string[]> Required = new()
    {
        ["ground"] = new[] { "EarthGeology.AfterStrata", "EarthGeology.AfterSoil", "EarthGeology.AfterDeposits", "EarthGeology.BeforeDeposit", "EarthOres.AfterStrata", "EarthWaterTable.OnPreDone" },
        ["regional"] = new[] { "EarthGeology.AfterStrata", "EarthGeology.AfterSoil", "EarthGeology.AfterDeposits", "EarthGeology.BeforeDeposit", "EarthWaterTable.OnPreDone" },
        ["default"] = new[] { "EarthVanillaStrata.Lay", "EarthWaterTable.OnPreDone" },
    };

    public static void Install(ICoreAPI coreApi)
    {
        api = coreApi;
        mainThread = Environment.CurrentManagedThreadId;
        var h = new Harmony("earthruler.levelb.publication");
        foreach (var (name, _, _) in Adapters)
        {
            var t = AccessTools.TypeByName(name) ?? throw new InvalidOperationException("publication: no type " + name);
            var m = t.GetMethod("StartServerSide", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreServerAPI) }, null);
            if (m == null) continue;   // the forest floor: read when the report is made
            h.Patch(m, prefix: new HarmonyMethod(typeof(Publication), nameof(AtStart)) { priority = Priority.First });
        }
        foreach (var (type, method) in Entries)
        {
            var t = AccessTools.TypeByName(type) ?? throw new InvalidOperationException("publication: no type " + type);
            var ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(x => x.Name == method).ToList();
            if (ms.Count != 1) throw new InvalidOperationException("publication: " + type + "." + method + " found " + ms.Count + " times");
            h.Patch(ms[0], prefix: new HarmonyMethod(typeof(Publication), nameof(AtEntry)) { priority = Priority.First });
        }
    }

    /// <summary>Each expected member: "same", or "missing", "unset", "DIFFERENT" (a failure); as this thread reads it.</summary>
    static List<string> Read(object adapter)
    {
        var result = new List<string>();
        if (adapter == null) { result.Add("adapter missing"); return result; }
        object system = api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "EarthMap.EarthMapSystem");
        object root = system?.GetType().GetField("root", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(system);
        object registrar = api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "EarthMap.EarthWorldGen");
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        foreach (string member in Expected(adapter.GetType().FullName))
        {
            var t = adapter.GetType();
            object v; bool found = true;
            if (t.GetField(member, any) is FieldInfo f) v = f.GetValue(f.IsStatic ? null : adapter);
            else if (t.GetProperty(member, any) is PropertyInfo p) v = p.GetValue(p.GetMethod.IsStatic ? null : adapter);
            else { v = null; found = false; }
            object want = member == "passes" ? registrar : root;
            result.Add(member + " " + (!found ? "missing" : v == null ? "unset" : ReferenceEquals(v, want) ? "same" : "DIFFERENT"));
        }
        return result;
    }

    static bool Bad(List<string> r) => r.Any(x => !x.EndsWith(" same", StringComparison.Ordinal));

    /// <summary>(level B 8) A failing reading also goes to the server log at once, so a run that stops before level B's
    /// report (a handler throwing on the unset member) still names it.</summary>
    static void Log(string line) { try { api.Logger.Error("EARTHRULER publication: {0}", line); } catch (Exception) { } }

    static void AtStart(object __instance)
    {
        var r = Read(__instance);
        string line = $"start {__instance.GetType().Name} " + (r.Count == 0 ? "nothing expected" : string.Join(", ", r));
        if (Bad(r)) { Interlocked.Increment(ref different); Log(line); }
        lines.Enqueue(line);
    }

    static void AtEntry(object __instance, MethodBase __originalMethod)
    {
        string entry = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
        int thread = Environment.CurrentManagedThreadId;
        if (!seen.TryAdd((entry, thread), 0)) return;
        object adapter = __instance ?? api.ModLoader.Systems.FirstOrDefault(s => s.GetType() == __originalMethod.DeclaringType);
        var r = Read(adapter);
        bool bad = Bad(r), worker = thread != mainThread;
        if (bad) Interlocked.Increment(ref different);
        entries.AddOrUpdate(entry, (1, worker ? 1 : 0, bad ? 0 : 1, bad ? 1 : 0),
            (_, v) => (v.Threads + 1, v.Workers + (worker ? 1 : 0), v.Same + (bad ? 0 : 1), v.Different + (bad ? 1 : 0)));
        if (bad)
        {
            string line = $"entry {entry} {(worker ? "worker" : "main")} thread first call: " + string.Join(", ", r);
            lines.Enqueue(line);
            Log(line);
        }
    }

    /// <summary>publication.txt's lines and the failures: an expected member missing, unset or another session's at any
    /// reading, or a required entry never called. Thread
    /// counts depend on the schedule; only the failures are compared.</summary>
    public static List<string> Report(string world, out List<string> failures)
    {
        failures = new List<string>();
        var floor = api.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "EarthMap.EarthForestFloorSoilSystem");
        var fr = Read(floor);
        if (Bad(fr)) Interlocked.Increment(ref different);
        lines.Enqueue("start EarthForestFloorSoilSystem (at the report) " + (fr.Count == 0 ? "nothing expected" : string.Join(", ", fr)));
        var all = lines.ToList();
        var outLines = new List<string> { "stage " + Stage() };
        outLines.AddRange(all.Where(l => l.StartsWith("start ", StringComparison.Ordinal)).OrderBy(l => l, StringComparer.Ordinal));
        foreach (var e in entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            outLines.Add($"entry {e.Key} threads {e.Value.Threads} workers {e.Value.Workers} same {e.Value.Same} different {e.Value.Different}");
        outLines.AddRange(all.Where(l => l.StartsWith("entry ", StringComparison.Ordinal)).OrderBy(l => l, StringComparer.Ordinal));
        if (different > 0) failures.Add("publication: " + different + " readings found an expected member missing, unset or another session's (publication.txt)");
        if (Required.TryGetValue(world, out var required))
            foreach (string need in required)
                if (!entries.ContainsKey(need)) failures.Add("publication: " + need + " was never called in this world");
        return outLines;
    }
}
