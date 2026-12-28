// (SU-0013 O2, before O2-3: Earth docs/architecture/target.md 15.6, 15.11, 15.15) The pass state the ground, rock and ore
// adapters will hold (IPassState, with its nested ICurrent, which EarthWorldGen implements explicitly), held by two checks
// that run on the base (where IPassState does not exist yet) and on every candidate:
// - the IL scan: EarthWorldGen's explicit IPassState members other than Guarded never load their own object (no `this`,
//   so no field and no member of it), and read no static field but EarthWorldGen.Instance; Guarded and the ICurrent members
//   are one-call forwarders to EarthWorldGen's own member of the same name. The interfaces hold 15.6's members and the seven
//   tree reads V adds to ICurrent (target.md 20.4 step 12), exactly.
// - the three-state test: each member called with the registrar current, absent, disposed, and disposed while a newer
//   registrar is current (a static callback that outlived its session), through today's static path (the adapters' calls
//   before O2-3) and, where IPassState exists, through the interface on the held object; the two must give the same
//   outcome, and the static path's table (with EarthWorldGen's instance fields: no state added) is hashed, so the base's
//   and a candidate's tables can be compared (EARTH_PASSSTATE_TABLE names a file to write it to; EARTH_PASSSTATE_BASE, the
//   base's hash, makes a difference fail).
// Each prints what it checked; O2-3's proof requires the scan to have checked IPassState's members (a count above zero).
// From O2-3 on (plan 13.10 point 3) a build without IPassState fails unless EARTH_PASSSTATE_EXPECT=absent (the base's run).
using System.Globalization;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using ShowFn = System.Func<object, string>;
using CallFn = System.Func<Checks.World, object>;
using InterfaceCallFn = System.Func<Checks.World, System.Type, object>;
using MakeException = System.Func<System.Exception>;

static partial class Checks
{
    /// <summary>15.6's members of IPassState and of its nested ICurrent (methods and property getters), ICurrent's with
    /// 18.12's BlocksStructure.</summary>
    static readonly string[] PassStateMembers = { "Guarded", "FailedPass", "ThrowIfRefusedChunk", "RockFloorTop", "get_Current" };
    static readonly string[] CurrentMembers = { "get_Active", "get_Model", "get_Api", "BlocksStructure" };
    // (step V, target.md 20.2) the tree hook's seven reads joined ICurrent
    static readonly string[] TreeCurrentMembers = { "get_NoiseSeed", "get_RegionalTrees", "get_DesertTreeRanges", "get_TraceTreeSelections", "TreesOff", "get_WaterTable", "get_Logger" };

    static Type PassStateType()
    {
        var found = typeof(EarthWorldGen).Assembly.GetTypes().Where(t => t.IsInterface && t.Name == "IPassState").ToList();
        Check(found.Count <= 1, "one IPassState in the assembly (found " + found.Count + ")");
        return found.FirstOrDefault();
    }

    static bool LoadsThis(Instr x) =>
        x.Op == OpCodes.Ldarg_0
        || ((x.Op == OpCodes.Ldarg_S || x.Op == OpCodes.Ldarga_S || x.Op == OpCodes.Starg_S || x.Op == OpCodes.Ldarg || x.Op == OpCodes.Ldarga || x.Op == OpCodes.Starg) && x.Operand == 0);

    internal static void PassStateScan()
    {
        var ps = PassStateType();
        // (plan 13.10 point 3) pinned from O2-3 on: a build without IPassState fails, unless the run says it reproduces the base
        // (EARTH_PASSSTATE_EXPECT=absent: the base's own expectation, where the interface must then be absent)
        bool baseRun = Environment.GetEnvironmentVariable("EARTH_PASSSTATE_EXPECT") == "absent";
        Check(baseRun ? ps == null : ps != null, baseRun ? "the base's reproduction: IPassState is absent (EARTH_PASSSTATE_EXPECT=absent)"
            : "IPassState is in this build (pinned from O2-3; a run on the base sets EARTH_PASSSTATE_EXPECT=absent)");
        if (ps == null)
        {
            Console.WriteLine("pass state scan: IPassState is not in this build (the base's reproduction); 0 members scanned");
            return;
        }
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var current = ps.GetNestedType("ICurrent", BindingFlags.Public | BindingFlags.NonPublic);
        Check(current != null && current.IsInterface, "IPassState declares the nested interface ICurrent");
        string Names(Type t) => string.Join(",", t.GetMethods(declared).Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal));
        string Want(string[] names) => string.Join(",", names.OrderBy(n => n, StringComparer.Ordinal));
        bool stoppingMember = Names(ps) == Want(PassStateMembers.Append("get_StoppingBeforeRunning").ToArray());
        var passMembers = stoppingMember ? PassStateMembers.Append("get_StoppingBeforeRunning").ToArray() : PassStateMembers;
        Check(Names(ps) == Want(passMembers), $"IPassState has exactly the base members or those plus get_StoppingBeforeRunning (found {Names(ps)})");
        if (stoppingMember)
        {
            var property = ps.GetProperty("StoppingBeforeRunning", declared);
            Check(property?.PropertyType == typeof(bool) && property.GetMethod is { IsStatic: false }
                && property.SetMethod == null && property.GetIndexParameters().Length == 0,
                "IPassState.StoppingBeforeRunning is a read-only instance bool property");
        }
        // (step P, target.md 18.12) the structure guards' road read joined ICurrent
        var currentMembers = CurrentMembers.Concat(TreeCurrentMembers).ToArray();
        Check(Names(current) == Want(currentMembers), $"ICurrent has exactly 15.6's members, 18.12's BlocksStructure and 20.2's seven tree reads (found {Names(current)})");
        foreach (var (name, type) in new[] { ("NoiseSeed", typeof(long)), ("RegionalTrees", typeof(RegionalTreeCatalog)),
            ("DesertTreeRanges", typeof(RegionalTreeCatalog)), ("TraceTreeSelections", typeof(bool)),
            ("WaterTable", typeof(IColumnSites)), ("Logger", typeof(ILogger)) })
        {
            var p = current.GetProperty(name, declared);
            Check(p?.PropertyType == type && p.GetMethod is { IsStatic: false } && p.SetMethod == null && p.GetIndexParameters().Length == 0,
                $"ICurrent.{name} is a read-only instance {type.Name} property");
        }
        var treesOff = current.GetMethod("TreesOff", declared);
        Check(treesOff?.ReturnType == typeof(bool) && !treesOff.IsStatic
            && treesOff.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(int), typeof(int) }),
            "ICurrent.TreesOff is bool (int x, int z)");
        var method = current.GetMethod("BlocksStructure", declared);
        Check(method?.ReturnType == typeof(bool) && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(Enumerable.Repeat(typeof(double), 4)),
            "ICurrent.BlocksStructure is bool (double x0, double z0, double x1, double z1)");
        Check(ps.IsAssignableFrom(typeof(EarthWorldGen)) && current.IsAssignableFrom(typeof(EarthWorldGen)), "EarthWorldGen implements IPassState and ICurrent");
        int scanned = 0;
        foreach (var (iface, members) in new[] { (ps, passMembers), (current, currentMembers) })
        {
            var map = typeof(EarthWorldGen).GetInterfaceMap(iface);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var member = map.InterfaceMethods[i];
                var target = map.TargetMethods[i];
                string label = $"{iface.Name}.{member.Name}";
                Check(target.DeclaringType == typeof(EarthWorldGen) && target.IsPrivate && target.Name.Contains('.'),
                    $"{label} is implemented explicitly by EarthWorldGen (found {target.DeclaringType?.Name}.{target.Name})");
                var il = Instructions(target, out bool complete);
                Check(complete && il.Count > 0, $"{label}'s body read to the end");
                if (iface == current || member.Name == "Guarded") OneCallForwarder(target, il, member.Name, label);
                else
                {
                    foreach (var x in il)
                    {
                        Check(!LoadsThis(x), $"{label} reads the static path, never its own object (it loads `this` at IL_{x.Offset:x4})");
                        if (x.Op == OpCodes.Ldsfld || x.Op == OpCodes.Ldsflda || x.Op == OpCodes.Stsfld)
                        {
                            FieldInfo f;
                            try { f = target.Module.ResolveField((int)x.Operand); } catch { f = null; }
                            Check(x.Op == OpCodes.Ldsfld && f?.DeclaringType == typeof(EarthWorldGen) && f.Name == "Instance",
                                $"{label} reads no static field but EarthWorldGen.Instance (IL_{x.Offset:x4}: {x.Op} {f?.DeclaringType?.Name}.{f?.Name})");
                        }
                    }
                }
                scanned++;
            }
        }
        Check(scanned == passMembers.Length + currentMembers.Length, $"the scan checked {passMembers.Length + currentMembers.Length} members (checked {scanned})");
        Console.WriteLine($"pass state scan: {scanned} members of IPassState and ICurrent scanned");
    }

    /// <summary>`this`, the member's arguments in order, one call of the owner's own member of the same name (EarthWorldGen
    /// unless named), return.</summary>
    internal static void OneCallForwarder(MethodInfo target, List<Instr> il, string name, string label, Type owner = null)
    {
        owner ??= typeof(EarthWorldGen);
        int args = target.GetParameters().Length;
        bool shape = il.Count == args + 3 && il[0].Op == OpCodes.Ldarg_0 && il[^1].Op == OpCodes.Ret
            && (il[^2].Op == OpCodes.Call || il[^2].Op == OpCodes.Callvirt);
        for (int k = 1; shape && k <= args; k++)
        {
            var x = il[k];
            int? index = x.Op == OpCodes.Ldarg_1 ? 1 : x.Op == OpCodes.Ldarg_2 ? 2 : x.Op == OpCodes.Ldarg_3 ? 3
                : x.Op == OpCodes.Ldarg_S || x.Op == OpCodes.Ldarg ? (int)x.Operand : null;
            shape = index == k;
        }
        var callee = shape ? Resolve(target, il[^2]) : null;
        Check(shape && callee != null && callee.DeclaringType == owner && !callee.IsStatic && callee.Name == name
                && callee.GetParameters().Select(p => p.ParameterType).SequenceEqual(target.GetParameters().Select(p => p.ParameterType))
                && callee is MethodInfo returned && target.ReturnType.IsAssignableFrom(returned.ReturnType),
            $"{label} is a one-call forwarder to {owner.Name}'s own {name} (found {string.Join(" ", il.Select(x => x.Op.Name))}; calls {callee?.DeclaringType?.Name}.{callee?.Name})");
    }

    // ---------------------------------------------------------------------------------------------- the three-state test

    sealed class TestMod : Mod { }

    /// <summary>A stand-in for one of the game's interfaces: records each call in the shared log under its label, answers
    /// what <see cref="Values"/> names, and hands out a child stand-in (one per member) for an interface-typed result.</summary>
    public class Fake : DispatchProxy
    {
        internal string Label;
        internal List<string> Log;
        internal ShowFn Show;
        internal readonly Dictionary<string, object> Values = new();
        readonly Dictionary<string, object> children = new();
        static readonly MethodInfo create = typeof(DispatchProxy).GetMethods().Single(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2);

        internal static T Make<T>(string label, List<string> log, ShowFn show) => (T)Make(typeof(T), label, log, show);
        internal static object Make(Type t, string label, List<string> log, ShowFn show)
        {
            object p = create.MakeGenericMethod(t, typeof(Fake)).Invoke(null, null);
            var f = (Fake)p;
            f.Label = label; f.Log = log; f.Show = show;
            return p;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            Log.Add(Label + "." + method.Name + "(" + string.Join(", ", (args ?? Array.Empty<object>()).Select(Show)) + ")");
            if (Values.TryGetValue(method.Name, out var v)) return v;
            var rt = method.ReturnType;
            if (rt == typeof(void)) return null;
            if (rt.IsInterface)
            {
                if (!children.TryGetValue(method.Name, out var child)) children[method.Name] = child = Make(rt, Label + "." + method.Name.Replace("get_", ""), Log, Show);
                return child;
            }
            return rt.IsValueType ? Activator.CreateInstance(rt) : null;
        }
    }

    /// <summary>One state: the held registrar (what EarthMapSystem.Start hands the adapter), the static Instance, the log.</summary>
    internal sealed class World
    {
        internal EarthWorldGen Held, A, B;
        internal readonly List<string> Log = new();
        internal readonly Dictionary<object, string> Labels = new(ReferenceEqualityComparer.Instance);
        internal string Show(object o) => o switch
        {
            null => "null",
            string s => "\"" + s + "\"",
            bool b => b ? "true" : "false",
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            byte[] bytes => "bytes[" + bytes.Length + "]:" + Convert.ToHexString(SHA256.HashData(bytes))[..8],
            object[] values => "[" + string.Join(", ", values.Select(Show)) + "]",
            Exception e => e.GetType().Name + "(" + e.Message + ")",
            _ when Labels.TryGetValue(o, out var l) => l,
            _ => o.GetType().Name,
        };
        internal string State() => $"A[refused {Field(A, "refused")}, active {A.Active}] B[refused {Field(B, "refused")}, active {B.Active}] Instance {Show(Field(null, "Instance"))}";
    }

    static readonly string[] States = { "current", "absent", "disposed", "disposed, newer current" };

    static object Field(object o, string name) => typeof(EarthWorldGen).GetField(name, Any).GetValue(o);
    static void SetField(object o, string name, object value) => typeof(EarthWorldGen).GetField(name, Any).SetValue(o, value);

    /// <summary>A registrar as a running world has it, offline: its own API, model and mod logger stand-ins, live (Active),
    /// with chunk 3,4 waiting for its heights (EA-0099), so that which registrar a call reached shows in what it does.</summary>
    static EarthWorldGen Registrar(World w, string label)
    {
        var gen = new EarthWorldGen();
        w.Labels[gen] = label;
        var api = Fake.Make<ICoreServerAPI>("api" + label, w.Log, w.Show);
        w.Labels[api] = "api" + label;
        SetField(gen, "sapi", api);
        var model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
        w.Labels[model] = "model" + label;
        SetField(gen, "model", model);
        var mod = new TestMod();
        typeof(Mod).GetProperty("Logger").GetSetMethod(true).Invoke(mod, new object[] { Fake.Make<ILogger>("log" + label, w.Log, w.Show) });
        typeof(ModSystem).GetProperty("Mod").GetSetMethod(true).Invoke(gen, new object[] { mod });
        typeof(EarthWorldGen).GetProperty("Active").GetSetMethod(true).Invoke(gen, new object[] { true });
        var waiting = (System.Collections.Concurrent.ConcurrentDictionary<(int x, int z), byte>)Field(gen, "waitingForHeights");
        waiting.TryAdd((3, 4), 0);
        return gen;
    }

    static World Setup(string state)
    {
        var w = new World();
        w.A = Registrar(w, "A");
        w.B = Registrar(w, "B");
        w.Held = w.A;
        switch (state)
        {
            case "current": SetField(null, "Instance", w.A); break;
            case "absent": SetField(null, "Instance", null); break;
            case "disposed": SetField(null, "Instance", w.A); w.A.Dispose(); break;
            case "disposed, newer current": SetField(null, "Instance", w.A); w.A.Dispose(); SetField(null, "Instance", w.B); break;
        }
        w.Log.Clear();
        return w;
    }

    /// <summary>The calls: (name, through the static path as the adapters call today, through IPassState on the held object).</summary>
    static IEnumerable<(string Name, CallFn Static, InterfaceCallFn Interface)> PassStateCalls()
    {
        object Call(Type ps, string name, object target, params object[] args)
        {
            var m = ps.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMethodException("IPassState." + name);
            return m.Invoke(target, args);
        }
        object CurrentOf(World w, Type ps) => Call(ps, "get_Current", w.Held);
        object Get(Type ps, object current, string name, params object[] args)
        {
            if (current == null) return "(no registrar)";
            var cur = ps.GetNestedType("ICurrent", BindingFlags.Public | BindingFlags.NonPublic);
            return Call(cur, name, current, args);
        }
        // K3-H deleted the static Guard; the registrar's own Guarded is the static path. Its outcomes are pinned below.
        ChunkColumnGenerationDelegate GuardOf(World w, string pass, Action<IChunkColumnGenerateRequest> handler)
            => (ChunkColumnGenerationDelegate)typeof(EarthWorldGen).GetMethod("Guarded", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(w.Held, new object[] { pass, handler });
        IChunkColumnGenerateRequest Request(World w, int x, int z)
        {
            var r = Fake.Make<IChunkColumnGenerateRequest>("request", w.Log, w.Show);
            var f = (Fake)(object)r;
            f.Values["get_ChunkX"] = x; f.Values["get_ChunkZ"] = z; f.Values["get_Chunks"] = null;
            return r;
        }
        Action<IChunkColumnGenerateRequest> Handler(World w, bool throws) => request =>
        {
            w.Log.Add("handler ran");
            if (throws) throw new InvalidOperationException("planted handler failure");
        };
        object Run(World w, ChunkColumnGenerationDelegate d, int x, int z) { d(Request(w, x, z)); return "returned"; }

        foreach (var (x, z, throws) in new[] { (3, 4, false), (5, 6, false), (5, 6, true) })
            yield return ($"Guarded @{x},{z}{(throws ? " (handler throws)" : "")}",
                w => Run(w, GuardOf(w, "probe pass", Handler(w, throws)), x, z),
                (w, ps) => Run(w, (ChunkColumnGenerationDelegate)Call(ps, "Guarded", w.Held, "probe pass", Handler(w, throws)), x, z));
        foreach (var (x, z, e) in new (int, int, MakeException)[]
                 {
                     (5, 6, () => new InvalidOperationException("planted pass failure")),
                     (5, 6, () => new EarthWorldGen.RefusedException("planted refusal")),
                     (5, 6, () => new EarthMap.Core.ServerStoppingException("planted stop")),
                 })
            yield return ($"FailedPass @{x},{z} ({e().GetType().Name})",
                w => { EarthWorldGen.FailedPass("probe pass", null, x, z, e()); return "returned"; },
                (w, ps) => { Call(ps, "FailedPass", w.Held, "probe pass", null, x, z, e()); return "returned"; });
        foreach (var (x, z) in new[] { (3, 4), (5, 6) })
            yield return ($"ThrowIfRefusedChunk @{x},{z}",
                w => { EarthWorldGen.ThrowIfRefusedChunk(null, x, z); return "returned"; },
                (w, ps) => { Call(ps, "ThrowIfRefusedChunk", w.Held, null, x, z); return "returned"; });
        yield return ("RockFloorTop 10,20", w => EarthWorldGen.RockFloorTop(10, 20, null), (w, ps) => Call(ps, "RockFloorTop", w.Held, 10, 20, null));
        yield return ("Current", w => EarthWorldGen.Instance, (w, ps) => CurrentOf(w, ps));
        // one read of the registrar, then its member (as each adapter site reads Instance once, 15.6)
        yield return ("Current.Active", w => EarthWorldGen.Instance is { } g ? g.Active : "(no registrar)", (w, ps) => Get(ps, CurrentOf(w, ps), "get_Active"));
        yield return ("Current.Model", w => EarthWorldGen.Instance is { } g ? g.Model : "(no registrar)", (w, ps) => Get(ps, CurrentOf(w, ps), "get_Model"));
        yield return ("Current.Api", w => EarthWorldGen.Instance is { } g ? g.Api : "(no registrar)", (w, ps) => Get(ps, CurrentOf(w, ps), "get_Api"));
    }

    static string Outcome(string state, CallFn call)
    {
        var w = Setup(state);
        string result;
        try { result = "-> " + w.Show(call(w)); }
        catch (Exception e)
        {
            while (e is TargetInvocationException { InnerException: { } inner }) e = inner;
            result = $"throws {e.GetType().Name}({e.Message}) at {e.TargetSite?.DeclaringType?.Name}.{e.TargetSite?.Name}";
        }
        string text = result + " | " + w.State() + " | calls: " + string.Join("; ", w.Log);
        SetField(null, "Instance", null);
        return text;
    }

    internal static void PassStateStates()
    {
        var ps = PassStateType();
        var calls = PassStateCalls().ToList();
        var table = new StringBuilder();
        // what EarthWorldGen holds: 15.15 "no state is added" for O2-3
        foreach (var f in typeof(EarthWorldGen).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.Name, StringComparer.Ordinal))
            table.Append("field\t").Append(f.IsStatic ? "static " : "").Append(f.FieldType.FullName).Append(' ').Append(f.Name).Append('\n');
        // the static path first, all of it, in the same order on every build (the statics these calls touch then evolve the same way)
        var outcomes = new Dictionary<(string, string), string>();
        foreach (string state in States)
            foreach (var c in calls)
            {
                string o = Outcome(state, c.Static);
                outcomes[(state, c.Name)] = o;
                table.Append(state).Append('\t').Append(c.Name).Append('\t').Append(o).Append('\n');
            }
        Check(outcomes.Count == States.Length * calls.Count && calls.Count == 13, $"the static path ran in {States.Length} states ({outcomes.Count} calls)");
        int compared = 0;
        if (ps != null)
            foreach (string state in States)
                foreach (var c in calls)
                {
                    string through = Outcome(state, w => c.Interface(w, ps));
                    Check(through == outcomes[(state, c.Name)], $"{state}, {c.Name}: through IPassState the same as the static path\n  static:     {outcomes[(state, c.Name)]}\n  IPassState: {through}");
                    compared++;
                }
        string text = table.ToString();
        // Gemini (K3-R0d review): with the static Guard gone both columns run Guarded, so its 12 outcomes are pinned, the same
        // before and after K3-H (static Guard at a505ddcf, Guarded at 7e93ff04).
        string guarded = string.Concat(text.Split('\n').Where(l => l.Split('\t') is { Length: > 2 } c && c[1].StartsWith("Guarded", StringComparison.Ordinal)).Select(l => l + "\n"));
        Check(guarded.Count(ch => ch == '\n') == 12 && Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(guarded))).ToLowerInvariant()
            == "764007f777ef97785be73465271996ea59384797bd2188aaa446c607579bb2d2", "Guarded's outcomes in the four states are the pinned ones");
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        if (Environment.GetEnvironmentVariable("EARTH_PASSSTATE_TABLE") is { Length: > 0 } path) File.WriteAllText(path, text);
        // the base's table hash, when the proof names it: the static path and EarthWorldGen's fields must be the base's
        if (Environment.GetEnvironmentVariable("EARTH_PASSSTATE_BASE") is { Length: > 0 } expected)
            Check(hash == expected.Trim().ToLowerInvariant(), $"the static path's table is the base's (sha256 {expected.Trim()}; this build's {hash})");
        Console.WriteLine($"pass state test: {outcomes.Count} static calls in {States.Length} states, table sha256 {hash}; {compared} calls through IPassState compared"
            + (ps == null ? " (IPassState is not in this build)" : ""));
        ClimatePassStateChecks(ps);
        PlacementPassStateChecks(ps);
        OceanPassStateChecks(ps);
    }

    /// <summary>
    /// (step P, target.md 18.12) The structure guards' road read: today EarthWorldGen.Instance?.Roads?.BlocksStructure(...);
    /// after P-Code, the generation context's pass state's Current?.BlocksStructure(...). Where ICurrent has the member, the
    /// two give the same answer in every state, as the guards use it (no registrar: not blocked).
    /// </summary>
    static void PlacementPassStateChecks(Type ps)
    {
        var current = ps?.GetNestedType("ICurrent", BindingFlags.Public | BindingFlags.NonPublic);
        var member = current?.GetMethod("BlocksStructure", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Check(member != null, "ICurrent has BlocksStructure (18.12)");
        var saved = Field(null, "Instance");
        int compared = 0;
        try
        {
            foreach (string state in States)
                foreach (var (x0, z0, x1, z1) in new[] { (0d, 0d, 16d, 16d), (-40.5, 12d, -24.5, 28d) })
                {
                    string Run(System.Func<World, object> call)
                    {
                        var w = Setup(state);
                        try { return "-> " + w.Show(call(w)) + " | " + w.State(); }
                        catch (Exception e)
                        {
                            while (e is TargetInvocationException { InnerException: { } inner }) e = inner;
                            return $"throws {e.GetType().Name}({e.Message})";
                        }
                        finally { SetField(null, "Instance", null); }
                    }
                    string viaStatic = Run(w => EarthWorldGen.Instance?.Roads?.BlocksStructure(x0, z0, x1, z1) == true);
                    string viaHeld = Run(w =>
                    {
                        var cur = ps.GetMethod("get_Current").Invoke(w.Held, null);
                        return cur != null && (bool)member.Invoke(cur, new object[] { x0, z0, x1, z1 });
                    });
                    Check(viaStatic == viaHeld, $"{state}, BlocksStructure {x0},{z0}..{x1},{z1}: through the held pass state the same as the static read\n  static: {viaStatic}\n  held:   {viaHeld}");
                    compared++;
                }
        }
        finally { SetField(null, "Instance", saved); }
        Console.WriteLine($"placement pass state: {compared} road reads compared through ICurrent.BlocksStructure");
    }

    static void MarkRegistrarRunning(EarthWorldGen gen) => typeof(EarthWorldGen).GetMethod("MarkRunning", Any).Invoke(gen, null);

    sealed class FixedClimateInner : MapLayerBase
    {
        internal readonly int[] Pixels = { 0x123456 };
        internal FixedClimateInner() : base(1) { }
        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ) => Pixels;
    }

    sealed class StoppingClimate
    {
        internal readonly TerrainModel Model;
        internal int Decodes;

        internal StoppingClimate()
        {
            using var climate = new MemoryStream();
            using (var header = new BinaryWriter(climate, Encoding.UTF8, true))
            {
                header.Write(Encoding.ASCII.GetBytes("EMCL"));
                header.Write(3); header.Write(360); header.Write(180);
            }
            using (var compressed = new BrotliStream(climate, CompressionLevel.Fastest, true))
                compressed.Write(new byte[360 * 180 * 10]);
            using var rain = new MemoryStream();
            using (var header = new BinaryWriter(rain, Encoding.UTF8, true))
            {
                header.Write(Encoding.ASCII.GetBytes("EMRN"));
                header.Write(1); header.Write(360); header.Write(180); header.Write(180); header.Write(2);
                header.Write(new byte[16]);
            }
            byte[] metadata = Encoding.UTF8.GetBytes("""
                {"terrain":{"cellsPerDegree":1,"width":360,"height":180,"tile":180,"landQ":100,"seaQ":100},
                 "climate":{"cellsPerDegree":1,"width":360,"height":180}}
                """);
            byte[] climateBytes = climate.ToArray(), rainBytes = rain.ToArray();
            var data = EarthData.Load(name => name switch
            {
                "earth.json" => new MemoryStream(metadata, false),
                "climate.bin" => new MemoryStream(climateBytes, false),
                "rain.bin" => new MemoryStream(rainBytes, false),
                _ => null,
            }, false);
            data.SetFineRain(true);
            Check(data.FineRain, "the synthetic rainfall grid is selected");
            var grid = (TiledGrid)typeof(ClimateSampler).GetField("fineRain", Any).GetValue(data.View.Climate);
            // A failed decode is retried, so every pixel reaches the exception inside the layer's try.
            typeof(TiledGrid).GetField("tiles", Any).SetValue(grid, new TileCache<byte[]>(key =>
            {
                Interlocked.Increment(ref Decodes);
                throw new ServerStoppingException("planted climate decode stop");
            }, 48));
            Model = new TerrainModel(data, new EarthGeometry
            {
                RingLength = 360, EquatorZ = 90, BlocksPerDegreeZ = 1, SeamLon0 = -180,
            }, VerticalScale.ForWorld(384, 165), 1);
        }
    }

    static bool ClimateReturned(MapLayerBase layer, FixedClimateInner inner)
    {
        try
        {
            int[] result = layer.GenLayer(180, 90, 1, 1);
            if (!ReferenceEquals(result, inner.Pixels) || result[0] != 0x123456)
                throw new InvalidOperationException("climate layer did not return the unchanged inner array");
            return true;
        }
        catch (ServerStoppingException e) when (e.GetType() == typeof(ServerStoppingException)) { return false; }
    }

    static void ClimatePassStateChecks(Type ps)
    {
        Check(ps != null, "climate checks require IPassState");
        var getter = ps.GetMethod("get_StoppingBeforeRunning");
        var constructors = typeof(EarthClimateLayer).GetConstructors(Any);
        Type[] original = { typeof(long), typeof(MapLayerBase), typeof(TerrainModel), typeof(double), typeof(float), typeof(float) };
        bool newShape = constructors.Length == 1 && constructors[0].GetParameters().Select(p => p.ParameterType).SequenceEqual(original.Append(ps));
        Check(newShape && getter != null,
            "the climate layer must take a final IPassState and IPassState must have its stopping getter");
        Console.WriteLine("climate pass state shape: held IPassState (7 constructor parameters, 6 IPassState members)");
        var saved = Field(null, "Instance");
        try
        {
            ClimateStoppingStates(getter);
            var fixture = new StoppingClimate();
            bool stopped = false;
            try { fixture.Model.ClimatePixel(180, 90, 0, 1, 1); }
            catch (ServerStoppingException) { stopped = true; }
            Check(stopped && fixture.Decodes == 1, "ClimatePixel reaches the throwing rainfall tile decoder");
            MapLayerBase Make(FixedClimateInner inner, object passState)
            {
                object[] args = { 1L, inner, fixture.Model, 1d, 1f, 1f };
                return (MapLayerBase)constructors[0].Invoke(args.Append(passState).ToArray());
            }
            ClimateFollowsPassState(ps, fixture, Make);
            ClimateInterleaved(Make);
        }
        finally { SetField(null, "Instance", saved); }
    }

    static void ClimateStoppingStates(MethodInfo getter)
    {
        Check(getter != null, "IPassState must have its stopping getter");
        var stopping = typeof(EarthWorldGen).GetProperty("StoppingBeforeRunning", Any);
        Check(stopping?.PropertyType == typeof(bool) && stopping.GetMethod.IsStatic, "the static stopping oracle is a bool getter");
        var table = new StringBuilder();
        int compared = 0;
        foreach (var (state, expected) in new[] { ("absent", false), ("current", true), ("running", false), ("disposed", false), ("disposed, newer current", true) })
        {
            var w = Setup(state == "running" || state == "disposed, newer current" ? "current" : state);
            if (state == "running" || state == "disposed, newer current") MarkRegistrarRunning(w.Held);
            if (state == "disposed, newer current")
            {
                w.A.Dispose();
                SetField(null, "Instance", w.B);
            }
            bool value = (bool)stopping.GetValue(null);
            Check(value == expected, $"{state}: static stopping is {expected}");
            bool held = (bool)getter.Invoke(w.Held, null);
            Check(held == value, $"{state}: the held IPassState stopping getter equals the static oracle");
            compared++;
            table.Append(state).Append('=').Append(value ? "true" : "false").Append(';');
        }
        Check(compared == 5, "all five held IPassState stopping reads were compared");
        // Adding rows would change the existing proof hash even on the base build.
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(table.ToString()))).ToLowerInvariant();
        Console.WriteLine($"climate stopping oracle: {table} {compared} held reads compared; MarkRunning invoked by reflection; separate sha256 {hash} preserves the existing base table hash");
    }

    static void ClimateFollowsPassState(Type ps, StoppingClimate fixture, System.Func<FixedClimateInner, object, MapLayerBase> make)
    {
        var counts = new int[2];
        for (int i = 0; i < counts.Length; i++)
        {
            bool swallow = i % 2 == 0;
            bool staticStopping = !swallow;
            var w = Setup("current");
            if (!staticStopping) MarkRegistrarRunning(w.A);
            Check(EarthWorldGen.StoppingBeforeRunning == staticStopping, "the static stopping state opposes the fake in the held shape");
            object fake = Fake.Make(ps, "climate pass state", w.Log, w.Show);
            ((Fake)fake).Values["get_StoppingBeforeRunning"] = swallow;
            var inner = new FixedClimateInner();
            var layer = make(inner, fake);
            int before = fixture.Decodes;
            bool returned = ClimateReturned(layer, inner);
            Check(fixture.Decodes == before + 1, "the layer's try reached the throwing climate decoder");
            Check(returned == swallow, $"climate outcome {i}: {(swallow ? "swallowed" : "propagated")} follows the fake IPassState");
            Check(w.Log.Count == 1 && w.Log[0].StartsWith("climate pass state.get_StoppingBeforeRunning(", StringComparison.Ordinal),
                "the layer read the fake stopping getter exactly once");
            counts[i]++;
        }
        Check(counts.SequenceEqual(new[] { 1, 1 }), "both cases reached exactly once");
        Console.WriteLine($"climate layer follows pass state: fake swallowed={counts[0]}, fake propagated={counts[1]}; ClimatePixel -> rainfall tile decoder throws inside try");
    }

    static void ClimateInterleaved(System.Func<FixedClimateInner, object, MapLayerBase> make)
    {
        var saved = Field(null, "Instance");
        var w = Setup("current");
        MarkRegistrarRunning(w.B);
        var inner = new FixedClimateInner();
        var layer = make(inner, w.Held);
        using var start = new Barrier(9);
        var errors = new ConcurrentQueue<Exception>();
        var calls = new long[8];
        long swallowed = 0, propagated = 0;
        int stop = 0;
        var threads = Enumerable.Range(0, 8).Select(index => new Thread(() =>
        {
            try
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("climate worker start barrier");
                while (Volatile.Read(ref stop) == 0)
                {
                    if (ClimateReturned(layer, inner)) Interlocked.Increment(ref swallowed);
                    else Interlocked.Increment(ref propagated);
                    Interlocked.Increment(ref calls[index]);
                }
            }
            catch (Exception e) { errors.Enqueue(e); }
        }) { IsBackground = true }).ToArray();
        try
        {
            foreach (var thread in threads) thread.Start();
            Check(start.SignalAndWait(TimeSpan.FromSeconds(10)), "climate main start barrier completed within 10 seconds");
            for (int cycle = 0; cycle < 200; cycle++)
                foreach (var current in new[] { w.A, w.B, null })
                {
                    bool expectSwallow = ReferenceEquals(current, w.A);
                    long before = expectSwallow ? Volatile.Read(ref swallowed) : Volatile.Read(ref propagated);
                    SetField(null, "Instance", current);
                    Check(SpinWait.SpinUntil(() => !errors.IsEmpty || (expectSwallow ? Volatile.Read(ref swallowed) : Volatile.Read(ref propagated)) > before,
                        TimeSpan.FromSeconds(10)), "climate interleaved outcome observed within 10 seconds");
                    Check(errors.IsEmpty, "climate workers saw no unexpected exception: " + (errors.TryPeek(out var error) ? error.ToString() : "none"));
                }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            bool joined = true;
            foreach (var thread in threads) if (thread.IsAlive && !thread.Join(TimeSpan.FromSeconds(10))) joined = false;
            SetField(null, "Instance", saved);
            Check(joined, "all eight climate threads joined within 10 seconds each");
        }
        Check(errors.IsEmpty, "climate workers completed without unexpected exceptions: " + (errors.TryPeek(out var last) ? last.ToString() : "none"));
        Check(calls.All(n => n > 0), "all eight climate threads called GenLayer");
        Check(swallowed > 0 && propagated > 0 && calls.Sum() == swallowed + propagated, "every interleaved call was swallowed or propagated, and both occurred");
        Check(ReferenceEquals(Field(null, "Instance"), saved), "the interleaved registrar state was restored");
        Console.WriteLine($"climate interleaved: 8 threads, 200 not-running/running/none cycles, swallowed={swallowed}, propagated={propagated}, per-thread calls=[{string.Join(",", calls)}], unexpected={errors.Count}; 10-second waits; registrar restored; held EarthWorldGen");
    }

    // (SU-0013 B2, R3.3 item 1) The ocean layer takes a final IPassState and reads its getter; the static shape (seed,
    // model, blocks per pixel, reading EarthWorldGen.StoppingBeforeRunning) fails since B2's pin.
    static void OceanPassStateChecks(Type ps)
    {
        Check(ps != null, "ocean checks require IPassState");
        var getter = ps.GetMethod("get_StoppingBeforeRunning");
        Check(getter != null, "IPassState must have its stopping getter");
        var constructors = typeof(EarthOceanLayer).GetConstructors(Any);
        Type[] held = { typeof(long), typeof(TerrainModel), typeof(double), ps };
        Check(constructors.Length == 1 && constructors[0].GetParameters().Select(p => p.ParameterType).SequenceEqual(held),
            "exactly one ocean constructor, with a final IPassState (the static shape without it is gone); found "
            + string.Join("; ", constructors.Select(c => "(" + string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name)) + ")")));
        Console.WriteLine("ocean pass state shape: held IPassState (4 constructor parameters)");
        var saved = Field(null, "Instance");
        try
        {
            var fixture = new StoppingOcean();
            MapLayerBase Make(object passState) => (MapLayerBase)constructors[0].Invoke(new object[] { 1L, fixture.Model, 1d, passState });
            OceanFollowsPassState(ps, fixture, Make);
            OceanInterleaved(Make);
        }
        finally { SetField(null, "Instance", saved); }
    }

    static bool OceanReturned(MapLayerBase layer)
    {
        try
        {
            int[] result = layer.GenLayer(180, 90, 1, 1);
            if (result.Length != 1 || result[0] != 0) throw new InvalidOperationException("the stopped ocean layer did not return its empty map");
            return true;
        }
        catch (ServerStoppingException e) when (e.GetType() == typeof(ServerStoppingException)) { return false; }
    }

    static void OceanFollowsPassState(Type ps, StoppingOcean fixture, System.Func<object, MapLayerBase> make)
    {
        var counts = new int[2];
        for (int i = 0; i < counts.Length; i++)
        {
            bool fakeStopping = i % 2 == 0;
            bool staticStopping = !fakeStopping;
            var w = Setup("current");
            if (!staticStopping) MarkRegistrarRunning(w.A);
            Check(EarthWorldGen.StoppingBeforeRunning == staticStopping, "the static stopping state opposes the fake");
            object fake = Fake.Make(ps, "ocean pass state", w.Log, w.Show);
            ((Fake)fake).Values["get_StoppingBeforeRunning"] = fakeStopping;
            var layer = make(fake);
            int before = fixture.Decodes;
            bool returned = OceanReturned(layer);
            Check(fixture.Decodes == before + 1, "the layer's try reached the throwing terrain tile decoder");
            Check(returned == fakeStopping, $"ocean outcome {i}: {(fakeStopping ? "swallowed" : "propagated")} follows the fake IPassState");
            Check(w.Log.Count == 1 && w.Log[0].StartsWith("ocean pass state.get_StoppingBeforeRunning(", StringComparison.Ordinal),
                "the layer read the fake stopping getter exactly once");
            counts[i]++;
        }
        Check(counts.SequenceEqual(new[] { 1, 1 }), "both ocean cases reached exactly once");
        Console.WriteLine("ocean layer follows the pass state: case 0 and case 1 once each; TerrainGeoAt -> SampleTerrain -> terrain tile decoder throws inside try");
    }

    static void OceanInterleaved(System.Func<object, MapLayerBase> make)
    {
        var saved = Field(null, "Instance");
        var w = Setup("current");
        MarkRegistrarRunning(w.B);
        var layer = make(w.Held);
        using var start = new Barrier(9);
        var errors = new ConcurrentQueue<Exception>();
        var calls = new long[8];
        long swallowed = 0, propagated = 0;
        int stop = 0;
        var threads = Enumerable.Range(0, 8).Select(index => new Thread(() =>
        {
            try
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("ocean worker start barrier");
                while (Volatile.Read(ref stop) == 0)
                {
                    if (OceanReturned(layer)) Interlocked.Increment(ref swallowed);
                    else Interlocked.Increment(ref propagated);
                    Interlocked.Increment(ref calls[index]);
                }
            }
            catch (Exception e) { errors.Enqueue(e); }
        }) { IsBackground = true }).ToArray();
        try
        {
            foreach (var thread in threads) thread.Start();
            Check(start.SignalAndWait(TimeSpan.FromSeconds(10)), "ocean main start barrier completed within 10 seconds");
            for (int cycle = 0; cycle < 200; cycle++)
                foreach (var current in new[] { w.A, w.B, null })
                {
                    bool expectSwallow = ReferenceEquals(current, w.A);
                    long before = expectSwallow ? Volatile.Read(ref swallowed) : Volatile.Read(ref propagated);
                    SetField(null, "Instance", current);
                    Check(SpinWait.SpinUntil(() => !errors.IsEmpty || (expectSwallow ? Volatile.Read(ref swallowed) : Volatile.Read(ref propagated)) > before,
                        TimeSpan.FromSeconds(10)), "ocean interleaved outcome observed within 10 seconds");
                    Check(errors.IsEmpty, "ocean workers saw no unexpected exception: " + (errors.TryPeek(out var error) ? error.ToString() : "none"));
                }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            bool joined = true;
            foreach (var thread in threads) if (thread.IsAlive && !thread.Join(TimeSpan.FromSeconds(10))) joined = false;
            SetField(null, "Instance", saved);
            Check(joined, "all eight ocean threads joined within 10 seconds each");
        }
        Check(errors.IsEmpty, "ocean workers completed without unexpected exceptions: " + (errors.TryPeek(out var last) ? last.ToString() : "none"));
        Check(calls.All(n => n > 0), "all eight ocean threads called GenLayer");
        Check(swallowed > 0 && propagated > 0 && calls.Sum() == swallowed + propagated, "every interleaved ocean call was swallowed or propagated, and both occurred");
        Check(ReferenceEquals(Field(null, "Instance"), saved), "the interleaved registrar state was restored");
        Console.WriteLine($"ocean interleaved: 8 threads, 200 not-running/running/none cycles, swallowed={swallowed}, propagated={propagated}, per-thread calls=[{string.Join(",", calls)}], unexpected={errors.Count}; held EarthWorldGen");
    }

    /// <summary>The climate fixture's model, with its terrain sampler's tile decoder replaced by one that stops the server.</summary>
    sealed class StoppingOcean
    {
        internal readonly TerrainModel Model;
        int decodes;
        internal int Decodes => Volatile.Read(ref decodes);

        internal StoppingOcean()
        {
            Model = new StoppingClimate().Model;
            var cache = Model.Data.View.Terrain.Tiles;
            var field = cache.GetType().GetField("tiles", Any);
            Check(field != null && field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(TileCache<>),
                "the terrain tile cache holds its tiles in a TileCache");
            var make = typeof(StoppingOcean).GetMethod(nameof(Throwing), Any).MakeGenericMethod(field.FieldType.GetGenericArguments()[0]);
            field.SetValue(cache, make.Invoke(this, null));
        }

        TileCache<T> Throwing<T>() where T : class => new(key =>
        {
            Interlocked.Increment(ref decodes);
            throw new ServerStoppingException("planted terrain decode stop");
        }, 48);
    }
}
