using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.MathTools;

namespace EarthRuler;

/// <summary>
/// (level B 20, port P0, design 2026-12-12 section 5 point 4 and its round-2 review) The structure-guard family: every answer
/// Earth's structure guards give in the chunks a level B server generates (settled neighbours included), keyed by the guard,
/// the vanilla entry point that called it, the structure's code and the position the guard read (for the deferred
/// underground check the attempt's entry position and the schematic's pathway count, and on the cave path, which checks from
/// where vanilla moved the structure, also the position at WouldOverlapAt and the schematic's size; for the village buildings
/// the box). Each answer is a function of the model, the position and the schematic
/// (StructurePlacementGuards' summary), so a replay compares the outcomes on the keys both runs met.
/// <list type="bullet">
/// <item><b>Where the answer is taken.</b> A postfix on each Earth guard method, found by a name map that takes the
/// position form (1.22's bound method, which 1.23's shims call: design 3.2), exactly one method per guard; the deferred
/// check also reads Earth's noted attempt before it runs, so only a check that decided is kept. The village buildings'
/// guard is itself a postfix: its answer is vanilla's result after every postfix, where the guard ran and the result was
/// true before it.</item>
/// <item><b>The entry point.</b> A prefix before every other on each vanilla entry (WorldGenStructure's TryGenerate, its
/// placement paths and WouldOverlapAt; WorldGenVillage's TryGenerate and CanGenerateStructureAt) notes it on the thread's
/// stack with the position it was called with; a finalizer takes it off. A guard's key names the innermost entry, so a
/// guard bound to another entry point (a shim on the wrong method) makes keys the record never met, and a guard that read
/// a position other than its entry's (after vanilla moved it) is counted as late.</item>
/// <item><b>The comparison.</b> Shared keys with another outcome, keys ambiguous now, a guard at an entry point the record
/// never met, and any late read fail. A guard and entry point the record met at least <see cref="MinKeys"/> times with a
/// skip and an allow is measured: the replay must compare at least <see cref="MinKeys"/> of its keys and
/// <see cref="OverlapFloor"/> of the record's, with a skip and an allow among them. A record of the default world is refused
/// unless every entry point of each <see cref="Guard.Witnessed"/> guard is measured.</item>
/// </list>
/// </summary>
static class StructureGuards
{
    public const string FileName = "structures.txt";
    /// <summary>The fewest compared keys a measured guard and entry point may have (provisional: R1 sets it from the 1.22
    /// record's self-replays, in a signed commit).</summary>
    public const int MinKeys = 5;
    /// <summary>The share of the record's keys of a measured guard and entry point a replay must compare (provisional: half
    /// the lower overlap of the 1.22 record's two self-replays, from R1, in a signed commit; each run prints its overlap).</summary>
    public const double OverlapFloor = 0.4;

    internal enum Kind { Prefix, Deferred, VillageBuilding }

    /// <summary>A guard: its name in the keys, the Earth method names the map accepts (exactly one must exist), its kind,
    /// whether a default-world record must witness it, and the vanilla entry points Earth binds it to (PatchVanilla.cs:510-557,
    /// Type.Method as the keys name them): a witnessed guard must be measured at each, so a binding dropped from one fails.
    /// Not witnessed, each for a reason the recorded worlds cannot change: the river guard (vanilla 1.22.7 has one
    /// shallow-water structure, trader-shallow, in the trader group spaced 600 blocks apart, so a record holds a handful of
    /// attempts or none, none of them placeable in a river column on demand); the two village guards (villages.json:
    /// chanceMultiplier 0.05 over chances of 0.02 to 0.10, about 0.02 attempts a chunk column, a few a world, and a building
    /// over water rarer still); the up-front underground guard (bound only where the deferred one cannot bind, the Instead
    /// spec, PatchVanilla.cs:543-547: never on 1.22.7). Their offline measure is the placement ruler (river and footprint
    /// clauses, a synthetic dry river) and CompositionTests' PlacementGuardChecks.</summary>
    internal sealed record Guard(string Name, string[] Methods, Kind Kind, bool Witnessed, string[] Entries);

    internal static readonly Guard[] Guards =
    {
        new("settlement", new[] { "StructureWherePeopleLivedGuard" }, Kind.Prefix, true, new[] { "WorldGenStructure.TryGenerate" }),
        new("village-settlement", new[] { "VillageWherePeopleLivedGuard" }, Kind.Prefix, false, new[] { "WorldGenVillage.TryGenerate" }),
        new("surface", new[] { "SurfaceStructureGuard" }, Kind.Prefix, true, new[] { "WorldGenStructure.TryGenerateRuinAtSurface", "WorldGenStructure.TryGenerateAtSurface" }),
        new("river", new[] { "RiverStructureGuard" }, Kind.Prefix, false, new[] { "WorldGenStructure.TryGenerateInShallowWater" }),
        new("underground", new[] { "UndergroundStructureGuard" }, Kind.Prefix, false, new[] { "WorldGenStructure.TryGenerateUnderground" }),
        new("underground-deferred", new[] { "DeferredUndergroundGuard" }, Kind.Deferred, true, new[] { "WorldGenStructure.WouldOverlapAt" }),
        new("village-building", new[] { "VillageBuildingGuard" }, Kind.VillageBuilding, false, new[] { "WorldGenVillage.CanGenerateStructureAt" }),
    };

    /// <summary>Vanilla's entry points (every declared method of the name: 1.22's and 1.23's signatures alike).</summary>
    internal static readonly (string Type, string[] Methods)[] Entries =
    {
        ("Vintagestory.ServerMods.WorldGenStructure", new[] { "TryGenerate", "TryGenerateRuinAtSurface", "TryGenerateAtSurface", "TryGenerateInShallowWater", "TryGenerateUnderwater", "TryGenerateUnderground", "WouldOverlapAt" }),
        ("Vintagestory.ServerMods.WorldGenVillage", new[] { "TryGenerate", "CanGenerateStructureAt" }),
    };

    const string GuardsType = "EarthMap.StructurePlacementGuards";
    /// <summary>Earth's note of the attempt the deferred check is for ([ThreadStatic]; the check decides only when it is the
    /// structure it is called for, then clears it).</summary>
    const string DeferredField = "deferredStructure";

    sealed class Frame { public string Entry, At; public object Instance; }
    [ThreadStatic] static List<Frame> frames;
    [ThreadStatic] static (string Key, bool Before) villagePending;
    static readonly ConcurrentDictionary<MethodBase, Guard> guardOf = new();
    static readonly ConcurrentDictionary<string, string> seen = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, byte> ambiguous = new(StringComparer.Ordinal), late = new(StringComparer.Ordinal);
    static FieldInfo deferred;

    /// <summary>Into a level B server: Earth's guards and vanilla's entries, by name on the running types. Throws when the
    /// map does not find exactly one method per guard or an entry point is gone (level B then fails, never measures less).</summary>
    public static void InstallLive()
    {
        var guards = AccessTools.TypeByName(GuardsType) ?? throw new InvalidOperationException("level B structures: no type " + GuardsType);
        Install(new Harmony("earthruler.levelb.structures"), guards, Guards, EntryMethods(AccessTools.TypeByName));
    }

    /// <summary>Vanilla's entry methods, each name found at least once, through <paramref name="typeByName"/>.</summary>
    internal static List<MethodBase> EntryMethods(Func<string, Type> typeByName)
    {
        var entries = new List<MethodBase>();
        foreach (var (typeName, names) in Entries)
        {
            var t = typeByName(typeName) ?? throw new InvalidOperationException("level B structures: no type " + typeName);
            foreach (string n in names)
            {
                var ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.Name == n).ToList();
                if (ms.Count == 0) throw new InvalidOperationException($"level B structures: no {typeName}.{n}");
                entries.AddRange(ms);
            }
        }
        return entries;
    }

    /// <summary>The guard methods the name map finds in Earth's guards type: exactly one per guard, else it throws.</summary>
    internal static List<MethodInfo> GuardMethods(Type guardsType, IEnumerable<Guard> guards)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new List<MethodInfo>();
        foreach (var g in guards)
        {
            var ms = guardsType.GetMethods(Any).Where(m => g.Methods.Contains(m.Name)).ToList();
            if (ms.Count != 1) throw new InvalidOperationException($"level B structures: the {g.Name} guard's name map ({string.Join(", ", g.Methods)}) finds {ms.Count} methods in {guardsType.FullName}, not one");
            found.Add(ms[0]);
        }
        return found;
    }

    /// <summary>The guards' patches first (a patched method is no longer inlined), then the entries' (which compiles each
    /// entry's patched body again, so its calls to the guards go through their patches).</summary>
    internal static void Install(Harmony h, Type guardsType, IEnumerable<Guard> guards, IEnumerable<MethodBase> entries)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var list = guards.ToList();
        var methods = GuardMethods(guardsType, list);
        for (int i = 0; i < list.Count; i++)
        {
            var (g, m) = (list[i], methods[i]);
            guardOf[m] = g;
            switch (g.Kind)
            {
                case Kind.Prefix:
                    h.Patch(m, postfix: new HarmonyMethod(typeof(StructureGuards), nameof(GuardOut)));
                    break;
                case Kind.Deferred:
                    deferred = guardsType.GetField(DeferredField, Any) ?? throw new InvalidOperationException($"level B structures: {guardsType.FullName}.{DeferredField} (the deferred check's note) is gone");
                    h.Patch(m, prefix: new HarmonyMethod(typeof(StructureGuards), nameof(DeferredIn)), postfix: new HarmonyMethod(typeof(StructureGuards), nameof(DeferredOut)));
                    break;
                case Kind.VillageBuilding:
                    h.Patch(m, prefix: new HarmonyMethod(typeof(StructureGuards), nameof(VillageBuildingIn)));
                    break;
            }
        }
        foreach (var m in entries)
        {
            var post = m is MethodInfo mi && mi.ReturnType == typeof(bool) && m.Name == "CanGenerateStructureAt"
                ? new HarmonyMethod(typeof(StructureGuards), nameof(VillageResult)) { priority = -100000 } : null;
            h.Patch(m, prefix: new HarmonyMethod(typeof(StructureGuards), nameof(Push)) { priority = 100000 }, postfix: post,
                finalizer: new HarmonyMethod(typeof(StructureGuards), nameof(Pop)));
        }
    }

    internal static void Reset()
    {
        seen.Clear(); ambiguous.Clear(); late.Clear(); guardOf.Clear();
    }

    // ------------------------------------------------------------------------------------------------ the patches

    static void Push(object __instance, object[] __args, MethodBase __originalMethod)
    {
        (frames ??= new List<Frame>()).Add(new Frame { Entry = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name, At = Where(__args), Instance = __instance });
    }

    static void Pop()
    {
        if (frames is { Count: > 0 }) frames.RemoveAt(frames.Count - 1);
    }

    static Frame Top => frames is { Count: > 0 } ? frames[^1] : null;

    static void GuardOut(bool __result, object[] __args, MethodBase __originalMethod)
    {
        if (!guardOf.TryGetValue(__originalMethod, out var g)) return;
        var top = Top;
        string at = Where(__args);
        string key = $"guard {g.Name} entry {top?.Entry ?? "(none)"} code {CodeOf(top?.Instance ?? Structure(__args))} at {at}";
        // (design 3.2) a guard reads the position its entry was called with, before vanilla moves it
        if (top != null && at != top.At) late.TryAdd(key + " entry-at " + top.At, 0);
        Note(key, __result ? "allow" : "skip");
    }

    static void DeferredIn(object[] __args, out bool __state)
    {
        object noted = deferred?.GetValue(null);
        __state = noted != null && __args.Length > 0 && ReferenceEquals(noted, __args[0]);
    }

    static void DeferredOut(bool __result, object[] __args, MethodBase __originalMethod, bool __state)
    {
        if (!__state || !guardOf.TryGetValue(__originalMethod, out var g)) return;
        var top = Top;
        var outer = frames?.LastOrDefault(f => f.Entry.EndsWith(".TryGenerateUnderground", StringComparison.Ordinal));
        object schematic = __args.FirstOrDefault(a => a != null && a.GetType().GetField("SizeX") != null);
        string size = schematic == null ? "-" : $"{Member(schematic, "SizeX")},{Member(schematic, "SizeY")},{Member(schematic, "SizeZ")}";
        int pathways = (Member(schematic, "PathwayStarts") as Array)?.Length ?? 0;
        // (the direct path's answer is the entry position's, whatever vanilla did to the position since: 1.23 moves it in place,
        // 1.22 does not, and the schematic is a rotation vanilla picks. So only an attempt whose schematic has pathway starts,
        // the cave path, which checks from where vanilla moved it, keys the position at WouldOverlapAt and the size. A guard
        // that still took the moved position on 1.23's direct path gives another outcome on the same key: DIFFERENT)
        string key = $"guard {g.Name} entry {top?.Entry ?? "(none)"} code {CodeOf(__args.FirstOrDefault())} at {outer?.At ?? "-"} pathways {pathways}"
            + (pathways > 0 ? $" overlapAt {Where(__args)} size {size}" : "");
        // (the deferred guard answers "would overlap" = true where it turns the attempt away: Earth's prefix then returns false)
        Note(key, __result ? "allow" : "skip");
    }

    static void VillageBuildingIn(object[] __args, MethodBase __originalMethod)
    {
        if (!guardOf.TryGetValue(__originalMethod, out var g)) return;
        var top = Top;
        bool before = __args.OfType<bool>().FirstOrDefault();
        villagePending = ($"guard {g.Name} entry {top?.Entry ?? "(none)"} code {CodeOf(top?.Instance)} box {Where(__args)}", before);
    }

    static void VillageResult(bool __result)
    {
        var (key, before) = villagePending;
        villagePending = default;
        // (the guard leaves a refused building alone: only a true result before it is its decision)
        if (key != null && before) Note(key, __result ? "allow" : "skip");
    }

    static void Note(string key, string outcome)
    {
        if (!seen.TryAdd(key, outcome) && seen[key] != outcome) ambiguous.TryAdd(key, 0);
    }

    static object Member(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        return AccessTools.Field(t, name)?.GetValue(o) ?? AccessTools.Property(t, name)?.GetValue(o);
    }

    static string CodeOf(object o) => o == null ? "null" : Member(o, "Code")?.ToString() ?? o.GetType().Name;

    static object Structure(object[] args) => args.FirstOrDefault(a => a != null && a.GetType().Name.Contains("WorldGen", StringComparison.Ordinal));

    /// <summary>The position an entry or guard was called with: a BlockPos, a Cuboidi (a box), or (1.23) the StartPos of a
    /// placement data argument.</summary>
    static string Where(object[] args)
    {
        foreach (var a in args)
        {
            if (a is BlockPos p) return p.X + "," + p.Y + "," + p.Z;
            if (a is Cuboidi c) return c.X1 + "," + c.Y1 + "," + c.Z1 + ".." + c.X2 + "," + c.Y2 + "," + c.Z2;
        }
        foreach (var a in args)
            if (a != null && !a.GetType().IsPrimitive && Member(a, "StartPos") is BlockPos s) return s.X + "," + s.Y + "," + s.Z;
        return "-";
    }

    // ------------------------------------------------------------------------------------------------ the file and the comparison

    public static List<string> Lines()
    {
        var lines = seen.Where(kv => !ambiguous.ContainsKey(kv.Key)).Select(kv => kv.Key + " => " + kv.Value).OrderBy(s => s, StringComparer.Ordinal).ToList();
        lines.AddRange(ambiguous.Keys.OrderBy(s => s, StringComparer.Ordinal).Select(k => "AMBIGUOUS " + k));
        lines.AddRange(late.Keys.OrderBy(s => s, StringComparer.Ordinal).Select(k => "LATE " + k));
        return lines;
    }

    internal sealed class Read
    {
        public readonly Dictionary<string, string> Outcomes = new(StringComparer.Ordinal);
        public readonly HashSet<string> Ambiguous = new(StringComparer.Ordinal);
        public readonly List<string> Late = new();
    }

    internal static Read Parse(IEnumerable<string> lines)
    {
        var r = new Read();
        foreach (string l in lines)
        {
            if (l.StartsWith("AMBIGUOUS ", StringComparison.Ordinal)) { r.Ambiguous.Add(l[10..]); continue; }
            if (l.StartsWith("LATE ", StringComparison.Ordinal)) { r.Late.Add(l[5..]); continue; }
            int i = l.IndexOf(" => ", StringComparison.Ordinal);
            if (i > 0) r.Outcomes[l[..i]] = l[(i + 4)..];
        }
        return r;
    }

    /// <summary>"guard &lt;name&gt; entry &lt;entry&gt;" of a key.</summary>
    internal static string PairOf(string key)
    {
        var p = key.Split(' ', 5);
        return p.Length >= 4 ? p[0] + " " + p[1] + " " + p[2] + " " + p[3] : key;
    }

    static string GuardName(string pair) => pair.Split(' ')[1];

    static (int Keys, int Skips, int Allows) Count(Read r, IEnumerable<string> keys)
    {
        int n = 0, s = 0, a = 0;
        foreach (string k in keys) { n++; if (r.Outcomes[k] == "skip") s++; else if (r.Outcomes[k] == "allow") a++; }
        return (n, s, a);
    }

    static Dictionary<string, List<string>> ByPair(Read r)
        => r.Outcomes.Keys.Where(k => !r.Ambiguous.Contains(k)).GroupBy(PairOf, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    static bool Measured((int Keys, int Skips, int Allows) c) => c.Keys >= MinKeys && c.Skips > 0 && c.Allows > 0;

    /// <summary>Why a record is refused (none: an empty list), and its pairs for levelb.txt. A default-world record
    /// (<paramref name="requireWitness"/>) must measure every entry point of each witnessed guard.</summary>
    internal static List<string> RecordProblems(Read rec, bool requireWitness, out List<string> report, IEnumerable<Guard> guards = null)
    {
        var known = (guards ?? Guards).ToList();
        report = new List<string>();
        var problems = new List<string>();
        var pairs = ByPair(rec);
        foreach (var (pair, keys) in pairs.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var c = Count(rec, keys);
            report.Add($"structures {pair}: {c.Keys} keys, {c.Skips} skips, {c.Allows} allows" + (Measured(c) ? " (measured)" : $" (not measured: fewer than {MinKeys} keys, or no skip or no allow)"));
            if (requireWitness && known.Any(g => g.Witnessed && g.Name == GuardName(pair)) && !Measured(c))
                problems.Add($"structures {pair}: {c.Keys} keys, {c.Skips} skips, {c.Allows} allows (a witnessed guard needs {MinKeys} keys, a skip and an allow at each entry point)");
        }
        // (review P2-1) every expected entry point of a witnessed guard, not only those the record happens to hold
        if (requireWitness)
            foreach (var g in known.Where(g => g.Witnessed))
                foreach (string e in g.Entries.Where(e => !pairs.ContainsKey($"guard {g.Name} entry {e}")))
                    problems.Add($"structures: the {g.Name} guard decided nothing at {e} in this world (a witnessed guard needs {MinKeys} keys, a skip and an allow at each entry point)");
        if (pairs.Count == 0) problems.Add("structures: no structure-guard decision recorded");
        if (rec.Ambiguous.Count > 0) problems.Add($"structures: {rec.Ambiguous.Count} ambiguous keys (an input with two outcomes), e.g. {rec.Ambiguous.First()}");
        if (rec.Late.Count > 0) problems.Add($"structures: {rec.Late.Count} guard calls read a position other than their entry's, e.g. {rec.Late[0]}");
        return problems;
    }

    /// <summary>A replay against its record: the lines for levelb.txt and the count of failures.</summary>
    internal static List<string> Compare(Read rec, Read now, out int bad, bool sameGame = true)
    {
        var lines = new List<string>();
        bad = 0;
        var a = ByPair(rec);
        var b = ByPair(now);
        if (a.Count == 0) { bad++; lines.Add("  FAIL structures: the record holds no structure-guard decision"); }
        foreach (string pair in a.Keys.Concat(b.Keys).Distinct().OrderBy(s => s, StringComparer.Ordinal))
        {
            var ka = a.TryGetValue(pair, out var x) ? x : new List<string>();
            var kb = b.TryGetValue(pair, out var y) ? y : new List<string>();
            var inB = kb.ToHashSet(StringComparer.Ordinal);
            var both = ka.Where(inB.Contains).ToList();
            var differ = both.Where(k => rec.Outcomes[k] != now.Outcomes[k]).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var cRec = Count(rec, ka);
            var cBoth = Count(now, both);
            double overlap = ka.Count == 0 ? 0 : (double)both.Count / ka.Count;
            int need = Measured(cRec) ? Math.Max(MinKeys, (int)Math.Ceiling(OverlapFloor * ka.Count)) : 0;
            lines.Add($"structures {pair}: {both.Count} keys met by both runs (overlap {overlap:0.000} of the record's {ka.Count}{(need > 0 ? $", at least {need}" : ", not measured")}), {differ.Count} with another outcome; "
                + $"{ka.Count - both.Count} met by the record alone, {kb.Count - both.Count} by this run alone; compared {cBoth.Skips} skips, {cBoth.Allows} allows");
            if (ka.Count == 0) { bad += kb.Count; lines.Add($"  FAIL structures {pair}: {kb.Count} decisions at a guard and entry point the record never met (a guard bound to another entry point?), e.g. {kb[0]}"); continue; }
            // (review P2-1) on the record's game a guard and entry point the record met must be met again: a dropped binding
            if (sameGame && kb.Count == 0) { bad++; lines.Add($"  FAIL structures {pair}: the record met it {ka.Count} times, this run never (a binding dropped?)"); }
            bad += differ.Count;
            foreach (string k in differ.Take(30)) lines.Add($"  DIFFERENT {k}: {rec.Outcomes[k]} recorded, {now.Outcomes[k]} now");
            if (need > 0 && both.Count < need) { bad++; lines.Add($"  FAIL structures {pair}: {both.Count} keys compared, fewer than {need} (at least {MinKeys}, and {OverlapFloor:0.##} of the record's {ka.Count})"); }
            if (need > 0 && (cBoth.Skips == 0 || cBoth.Allows == 0)) { bad++; lines.Add($"  FAIL structures {pair}: the compared keys hold {cBoth.Skips} skips and {cBoth.Allows} allows (a measured guard needs both)"); }
        }
        var newAmbiguous = now.Ambiguous.Where(k => !rec.Ambiguous.Contains(k)).ToList();
        if (newAmbiguous.Count > 0) { bad += newAmbiguous.Count; lines.Add($"  FAIL structures: {newAmbiguous.Count} keys ambiguous now, not in the record, e.g. {newAmbiguous[0]}"); }
        if (now.Late.Count > 0) { bad += now.Late.Count; lines.Add($"  FAIL structures: {now.Late.Count} guard calls read a position other than their entry's (after vanilla moved it?), e.g. {now.Late[0]}"); }
        return lines;
    }

    /// <summary>(review P3) Places where nobody lived in 1318 (name, chunk column): each must hold a settlement-guard skip in
    /// its column or the eight around it, and no allow. Svalbard is cold as well; the Azores (warm, settled in the 1430s)
    /// witness the region rule alone.</summary>
    internal static List<string> PlaceProblems(Read r, IEnumerable<(string Name, int Cx, int Cz)> places)
    {
        var problems = new List<string>();
        var at = new System.Text.RegularExpressions.Regex(" at (-?\\d+),(-?\\d+),(-?\\d+)");
        foreach (var (name, cx, cz) in places)
        {
            int skips = 0, allows = 0;
            foreach (var (k, o) in r.Outcomes)
            {
                if (!k.StartsWith("guard settlement ", StringComparison.Ordinal) || r.Ambiguous.Contains(k)) continue;
                var m = at.Match(k);
                if (!m.Success) continue;
                int x = int.Parse(m.Groups[1].Value) >> 5, z = int.Parse(m.Groups[3].Value) >> 5;
                if (Math.Abs(x - cx) > 1 || Math.Abs(z - cz) > 1) continue;
                if (o == "skip") skips++; else allows++;
            }
            if (skips == 0) problems.Add($"structures: no settlement-guard skip at {name} (column {cx}_{cz} or the eight around it)");
            if (allows > 0) problems.Add($"structures: {allows} settlement-guard allows at {name}, where nobody lived in 1318");
        }
        return problems;
    }

    // ------------------------------------------------------------------------------------------------ planted faults

    /// <summary>The family's offline checks with planted faults, through the real patches on stand-in types (Harmony in this
    /// process): a right binding replays its record; a guard bound to the wrong entry point, an answer flipped and a late
    /// read fail; a record without a witness is refused.</summary>
    internal static void SelfTest(Action<string, bool> check)
    {
        var surface = Guards.Single(g => g.Name == "surface");
        var stand = new[] { surface with { Witnessed = true, Entries = new[] { "FakeStructure.TryGenerateRuinAtSurface", "FakeStructure.TryGenerateAtSurface" } } };
        var ruin = AccessTools.Method(typeof(FakeStructure), nameof(FakeStructure.TryGenerateRuinAtSurface));
        var atSurface = AccessTools.Method(typeof(FakeStructure), nameof(FakeStructure.TryGenerateAtSurface));
        var shallow = AccessTools.Method(typeof(FakeStructure), nameof(FakeStructure.TryGenerateInShallowWater));
        var entries = new MethodBase[] { ruin, atSurface, shallow };
        var guard = new HarmonyMethod(AccessTools.Method(typeof(FakeGuards), nameof(FakeGuards.SurfaceStructureGuard)));
        var recorder = new Harmony("earthruler.selftest.structures");
        Reset();
        Install(recorder, typeof(FakeGuards), stand, entries);
        Read Run(MethodBase[] boundTo, bool flip)
        {
            var binding = new Harmony("earthruler.selftest.structures.binding");
            foreach (var m in boundTo) binding.Patch(m, prefix: guard);
            seen.Clear(); ambiguous.Clear(); late.Clear();
            FakeGuards.Flip = flip;
            try
            {
                var s = new FakeStructure();
                for (int i = 0; i < 20; i++) { s.TryGenerateAtSurface(new BlockPos(i, 100, 7)); s.TryGenerateInShallowWater(new BlockPos(100 + i, 90, 7)); s.TryGenerateRuinAtSurface(new BlockPos(200 + i, 100, 7)); }
                return Parse(Lines());
            }
            finally { binding.UnpatchAll(binding.Id); FakeGuards.Flip = false; }
        }
        try
        {
            var rec = Run(new[] { ruin, atSurface }, false);
            var problems = RecordProblems(rec, true, out var report, stand);
            check("structures: the record holds 20 decisions of the surface guard at each of its two entry points, 10 skips and 10 allows",
                problems.Count == 0 && report.Count == 2 && report.All(r => r.EndsWith(": 20 keys, 10 skips, 10 allows (measured)", StringComparison.Ordinal)));
            Compare(rec, Run(new[] { ruin, atSurface }, false), out int same);
            check("structures: the same binding replays its record", same == 0);
            var dropped = Compare(rec, Run(new[] { atSurface }, false), out int droppedBad);
            check("PLANT one of the surface guard's two bindings dropped (ruins) fails: the record met it, this run never",
                droppedBad > 0 && dropped.Any(l => l.Contains("FAIL structures guard surface entry FakeStructure.TryGenerateRuinAtSurface: the record met it 20 times, this run never", StringComparison.Ordinal)));
            var smallRec = Parse(rec.Outcomes.Where(kv => !kv.Key.Contains("RuinAtSurface") || kv.Key.Contains(" at 200,") || kv.Key.Contains(" at 201,")).Select(kv => kv.Key + " => " + kv.Value));
            Compare(smallRec, Run(new[] { atSurface }, false), out int droppedSmall);
            check("PLANT a dropped binding whose pair the record met too few times to measure (2 keys) still fails on the record's game", droppedSmall == 1);
            Compare(smallRec, Run(new[] { atSurface }, false), out int droppedBridge, sameGame: false);
            check("a bridge replay leaves an unmeasured pair the candidate never met to its floors (0 failures here)", droppedBridge == 0);
            var oneEntry = Run(new[] { atSurface }, false);
            check("PLANT a default-world record holding a witnessed guard at one of its two entry points is refused",
                RecordProblems(oneEntry, true, out _, stand).Any(p => p.Contains("decided nothing at FakeStructure.TryGenerateRuinAtSurface")));
            var wrong = Compare(rec, Run(new[] { ruin, shallow }, false), out int wrongBad);
            check("PLANT the surface guard bound to the shallow-water entry point fails (decisions at an entry the record never met, and too few compared at its own)",
                wrongBad > 0 && wrong.Any(l => l.Contains("FAIL structures guard surface entry FakeStructure.TryGenerateInShallowWater", StringComparison.Ordinal))
                && wrong.Any(l => l.Contains("FAIL structures guard surface entry FakeStructure.TryGenerateAtSurface: 0 keys compared", StringComparison.Ordinal)));
            Compare(rec, Run(new[] { ruin, atSurface }, true), out int flipped);
            check("PLANT a structure answer flipped fails (40 keys)", flipped == 40);
            var lateRun = Parse(rec.Outcomes.Select(kv => kv.Key + " => " + kv.Value).Append("LATE guard surface entry FakeStructure.TryGenerateAtSurface code ruin-a at 1,100,7 entry-at 0,100,7"));
            Compare(rec, lateRun, out int lateBad);
            check("PLANT a guard that read a position other than its entry's (after vanilla moved it) fails", lateBad == 1);
            var few = Parse(rec.Outcomes.Where(kv => kv.Key.Contains("entry FakeStructure.TryGenerateAtSurface ")).Take(12).Concat(rec.Outcomes.Where(kv => kv.Key.Contains("RuinAtSurface"))).Select(kv => kv.Key + " => " + kv.Value));
            Compare(rec, few, out int fewBad);
            check($"a replay comparing 12 of the record's 20 keys passes the floor of {Math.Max(MinKeys, (int)Math.Ceiling(OverlapFloor * 20))}", fewBad == 0);
            var tooFew = Parse(rec.Outcomes.Where(kv => kv.Key.Contains("entry FakeStructure.TryGenerateAtSurface ")).Take(Math.Max(MinKeys, (int)Math.Ceiling(OverlapFloor * 20)) - 1).Concat(rec.Outcomes.Where(kv => kv.Key.Contains("RuinAtSurface"))).Select(kv => kv.Key + " => " + kv.Value));
            Compare(rec, tooFew, out int tooFewBad);
            check("PLANT a replay below the overlap floor fails", tooFewBad == 1);
            var onlyAllows = Parse(rec.Outcomes.Where(kv => kv.Value == "allow" || kv.Key.Contains("RuinAtSurface")).Select(kv => kv.Key + " => " + kv.Value));
            Compare(rec, onlyAllows, out int noSkip);
            check("PLANT a replay whose compared keys hold no skip fails", noSkip == 1);
            var unwitnessed = Parse(rec.Outcomes.Where(kv => kv.Value == "allow").Select(kv => kv.Key + " => " + kv.Value));
            check("PLANT a default-world record whose witnessed guards never skip (or decide nothing) is refused",
                RecordProblems(unwitnessed, true, out _, stand).Any(p => p.Contains("guard surface")) && RecordProblems(unwitnessed, true, out _).Any(p => p.Contains("the settlement guard decided nothing at WorldGenStructure.TryGenerate")));
            // (review P3) the unsettled places: every settlement decision there a skip, at least one
            static string S(int x, string o) => $"guard settlement entry WorldGenStructure.TryGenerate code ruin-a at {x},90,64 => {o}";
            var azores = new[] { ("Azores", 10, 2) };
            check("unsettled places: skips only around the place's column pass", PlaceProblems(Parse(new[] { S(330, "skip"), S(352, "skip"), S(5000, "allow") }), azores).Count == 0);
            check("PLANT an allow at an unsettled place (the region rule lost) is refused", PlaceProblems(Parse(new[] { S(330, "skip"), S(352, "allow") }), azores).Count == 1);
            check("PLANT no settlement decision at an unsettled place is refused", PlaceProblems(Parse(new[] { S(5000, "skip") }), azores).Count == 1);
            check("PLANT a record with an ambiguous key is refused", RecordProblems(Parse(rec.Outcomes.Select(kv => kv.Key + " => " + kv.Value).Append("AMBIGUOUS guard surface entry X code y at 1,2,3")), false, out _).Count > 0);
        }
        finally { recorder.UnpatchAll(recorder.Id); Reset(); }
        // the real map on the measured EarthMap.dll, and the entry points in the installed game (VINTAGE_STORY: once per game)
        static bool Resolves(Action a) { try { a(); return true; } catch (InvalidOperationException e) { Console.WriteLine("     " + e.Message); return false; } }
        var earthGuards = typeof(EarthMap.EarthMapSystem).Assembly.GetType(GuardsType);
        check("structures: the name map finds one method per guard, and the deferred check's note, in the measured EarthMap.dll",
            earthGuards != null && Resolves(() => GuardMethods(earthGuards, Guards)) && earthGuards.GetField(DeferredField, BindingFlags.NonPublic | BindingFlags.Static) != null);
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } v ? v : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        string essentials = Path.Combine(game, "Mods", "VSEssentials.dll");
        var asm = File.Exists(essentials) ? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(essentials) : null;
        List<MethodBase> found = null;
        check($"structures: every vanilla entry point is in the game's {essentials}", asm != null && Resolves(() => found = EntryMethods(asm.GetType)));
        if (found != null) Console.WriteLine("     " + string.Join("; ", found.Select(m => m.DeclaringType.Name + "." + m.Name + "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")")));
    }
}

/// <summary>Stand-ins for the self-test: vanilla's two surface entry points and Earth's surface guard.</summary>
public sealed class FakeStructure
{
    public string Code = "ruin-a";
    [MethodImpl(MethodImplOptions.NoInlining)] public bool TryGenerateRuinAtSurface(BlockPos startPos) => startPos != null;
    [MethodImpl(MethodImplOptions.NoInlining)] public bool TryGenerateAtSurface(BlockPos startPos) => startPos != null;
    [MethodImpl(MethodImplOptions.NoInlining)] public bool TryGenerateInShallowWater(BlockPos startPos) => startPos != null;
}

public static class FakeGuards
{
    public static bool Flip;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool SurfaceStructureGuard(FakeStructure __instance, BlockPos startPos, ref bool __result)
    {
        if ((startPos.X % 2 == 0) == Flip) return true;
        __result = false;
        return false;
    }
}
