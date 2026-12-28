// Registrations calls RegisterPasses itself, so it cannot see whether the server's own start reaches it. This reads the
// compiled StartServerSide and RegisterPasses for the path the server runs; it pins their current shape on purpose.
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

static partial class Checks
{
    static readonly string[] RegisteringCalls = { "InitWorldGenerator", "ServerRunPhase", "MapRegionGeneration", "ChunkColumnGeneration" };

    static bool Same(MethodBase a, MethodBase b) => a != null && b != null && a.Module == b.Module && a.MetadataToken == b.MetadataToken;

    static bool Branches(Instr x) => x.Op.FlowControl == FlowControl.Branch || x.Op.FlowControl == FlowControl.Cond_Branch;

    /// <summary>Where a branch at <paramref name="i"/> may go: its targets, or null for a switch.</summary>
    static int[] Targets(List<Instr> il, int i)
    {
        var x = il[i];
        if (x.Op == OpCodes.Switch) return null;
        int next = i + 1 < il.Count ? il[i + 1].Offset : int.MaxValue;
        return new[] { next + (int)x.Operand };
    }

    static IEnumerable<Type> Nested(Type t) => t.GetNestedTypes(Any).SelectMany(n => new[] { n }.Concat(Nested(n)));

    static List<(int At, MethodBase Callee)> Calls(MethodBase m, List<Instr> il) =>
        il.Select((x, i) => (x, i)).Where(p => p.x.Op == OpCodes.Call || p.x.Op == OpCodes.Callvirt)
            .Select(p => (p.i, Resolve(m, p.x))).ToList();

    internal static void StartupRegistration()
    {
        var gen = typeof(EarthWorldGen);
        var start = gen.GetMethod("StartServerSide", Any, null, new[] { typeof(ICoreServerAPI) }, null);
        var register = gen.GetMethod("RegisterPasses", Any, null, new[] { typeof(IServerEventAPI) }, null);
        var bind = gen.GetMethod("BindVanilla", Any, null, Type.EmptyTypes, null);
        var setStarted = gen.GetProperty("Started", Any)?.SetMethod;
        Check(start != null && register != null && bind != null && setStarted != null,
            "EarthWorldGen has StartServerSide, RegisterPasses, BindVanilla and a Started setter");

        var il = Instructions(start, out bool complete);
        Check(complete && il.Count > 0, "StartServerSide's IL reads to the end");
        var calls = Calls(start, il);
        var registerAt = calls.Where(c => Same(c.Callee, register)).Select(c => c.At).ToList();
        var bindAt = calls.Where(c => Same(c.Callee, bind)).Select(c => c.At).ToList();
        var startedAt = calls.Where(c => Same(c.Callee, setStarted)).Select(c => c.At).ToList();
        Check(registerAt.Count == 1, $"StartServerSide calls RegisterPasses once (calls it {registerAt.Count} times)");
        Check(bindAt.Count == 1 && bindAt[0] < registerAt[0], "StartServerSide calls RegisterPasses after BindVanilla");
        Check(startedAt.Count > 0 && startedAt.All(s => s > registerAt[0]), "StartServerSide sets Started only after RegisterPasses");
        int r = registerAt[0];
        Check(r >= 3 && Resolve(start, il[r - 1]) is MethodInfo ev && ev.Name == "get_Event" && ev.ReturnType == typeof(IServerEventAPI)
            && il[r - 2].Op == OpCodes.Ldarg_1 && il[r - 3].Op == OpCodes.Ldarg_0, "StartServerSide calls this generator's RegisterPasses with its own api.Event");
        Check(!il.Any(x => (x.Op == OpCodes.Starg || x.Op == OpCodes.Starg_S || x.Op == OpCodes.Ldarga || x.Op == OpCodes.Ldarga_S) && x.Operand == 1),
            "StartServerSide never replaces its api argument");
        // every start reaches the call: nothing before it returns, and no branch before it jumps past its arguments
        int argsAt = il[r - 3].Offset;
        var skips = Enumerable.Range(0, r).Where(i => il[i].Op.FlowControl == FlowControl.Return
            || Branches(il[i]) && (Targets(il, i) is not { } t || t.Any(o => o > argsAt))).ToList();
        Check(skips.Count == 0, $"every path through StartServerSide reaches RegisterPasses ({skips.Count} returns or branches skip it)");
        // a throw before the call, or a handler whose try begins before it, can also end the start unregistered
        Check(!Enumerable.Range(0, r).Any(i => il[i].Op.FlowControl == FlowControl.Throw), "nothing before RegisterPasses throws");
        Check(!(start.GetMethodBody()?.ExceptionHandlingClauses ?? new List<ExceptionHandlingClause>()).Any(c => c.TryOffset < il[r].Offset),
            "no try block in StartServerSide begins before RegisterPasses");

        var rl = Instructions(register, out bool registerComplete);
        Check(registerComplete && rl.Count > 0, "RegisterPasses' IL reads to the end");
        Check(!rl.Any(Branches) && rl.Count(x => x.Op.FlowControl == FlowControl.Return) == 1 && rl[^1].Op == OpCodes.Ret,
            "RegisterPasses runs straight through: no branch, one return at its end");
        var registered = Calls(register, rl).Where(c => c.Callee?.DeclaringType == typeof(IServerEventAPI)).ToList();
        string Handler(int at) { int f = PreviousLdftn(rl, at); return f < 0 ? null : Resolve(register, rl[f])?.Name; }

        var init = registered.Where(c => c.Callee.Name == "InitWorldGenerator").ToList();
        Check(init.Count == 1 && Handler(init[0].At) == "InitWorldGen" && rl[init[0].At - 1].Op == OpCodes.Ldstr
            && register.Module.ResolveString((int)rl[init[0].At - 1].Operand) == "standard",
            "RegisterPasses registers InitWorldGen for \"standard\" once");

        var runGame = registered.Where(c => c.Callee.Name == "ServerRunPhase").ToList();
        var phases = runGame.Select(c =>
        {
            // the phase constant comes just before the handler: ldarg.1, ldc.i4 phase, ldarg.0, ldftn handler
            int f = PreviousLdftn(rl, c.At);
            int? phase = null;
            for (int k = f - 1; k >= Math.Max(0, f - 3) && phase == null; k--) phase = Constant(rl[k]);
            return (Phase: phase, Name: Handler(c.At));
        }).ToList();
        Check(runGame.Count == 2 && phases.All(p => p.Phase == (int)EnumServerRunPhase.RunGame)
            && phases.Select(p => p.Name).OrderBy(n => n).SequenceEqual(new[] { "CheckTerrainBeforeRunning", "MarkRunning" }),
            "RegisterPasses registers MarkRunning and CheckTerrainBeforeRunning for RunGame");

        var elsewhere = new List<string>();
        foreach (var type in new[] { gen }.Concat(Nested(gen)))
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Any)))
            {
                if (Same(m, register)) continue;
                var body = Instructions(m, out bool whole);
                if (!whole) { elsewhere.Add(type.Name + "." + m.Name + " (unreadable)"); continue; }
                foreach (var (_, callee) in Calls(m, body))
                    if (Same(callee, register) && !Same(m, start)
                        || callee?.DeclaringType == typeof(IServerEventAPI) && RegisteringCalls.Contains(callee.Name))
                        elsewhere.Add(type.Name + "." + m.Name + " -> " + callee.Name);
            }
        Check(elsewhere.Count == 0, "no other EarthWorldGen code registers handlers or calls RegisterPasses ("
            + string.Join(", ", elsewhere) + ")");
    }
}
