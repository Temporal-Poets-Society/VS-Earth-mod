// (SU-0013 B1-5, Earth docs/architecture/target.md 14.3, 14.13; Fable C6, C9) EarthRoot and EarthMapSystem's forwarders:
// the root has no static member; handlers subscribed through EarthMapSystem.ParamsReady and EarthRoot.ParamsReady run in
// the order they subscribed, a throwing one is logged with EarthMapSystem's old line and the next still runs, and clearing
// empties the list; Params set through EarthMapSystem is what the root returns; and, in the compiled code, only
// EarthMapSystem (and the root itself) calls the root's writers.
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using Vintagestory.API.Common;

static partial class Checks
{
    /// <summary>The root's writers: what only EarthMapSystem may call.</summary>
    static bool IsWriter(MethodBase m) => m.DeclaringType == typeof(EarthRoot)
        && (m.Name.StartsWith("Set", StringComparison.Ordinal) || m.Name.StartsWith("set_", StringComparison.Ordinal) || m.Name is "RaiseParamsReady" or "ClearParamsReady");

    public class LogRecorder : DispatchProxy
    {
        public readonly List<string> Errors = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "Error" && args.Length == 2 && args[0] is string format && args[1] is object[] values) Errors.Add(string.Format(format, values));
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }

    internal static void RootState()
    {
        var statics = typeof(EarthRoot).GetMembers(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Check(statics.Length == 0, "EarthRoot declares no static member (found " + string.Join(", ", statics.Select(s => s.Name)) + ")");
        Check(!typeof(EarthRoot).IsPublic, "EarthRoot is internal (Fable N5)");

        var ems = new EarthMapSystem();
        var root = (EarthRoot)typeof(EarthMapSystem).GetField("root", Any).GetValue(ems);
        Check(root != null, "EarthMapSystem holds its root from construction (before any Start subscribes)");
        var order = new List<int>();
        ems.ParamsReady += _ => order.Add(1);
        root.ParamsReady += _ => order.Add(2);
        ems.ParamsReady += _ => throw new InvalidOperationException("planted");
        root.ParamsReady += _ => order.Add(4);
        var log = DispatchProxy.Create<ILogger, LogRecorder>();
        var p = new EarthParams { Enabled = true };
        root.RaiseParamsReady(p, log);
        Check(order.SequenceEqual(new[] { 1, 2, 4 }), "the handlers run in subscription order, through either list (ran " + string.Join(",", order) + ")");
        var errors = ((LogRecorder)(object)log).Errors;
        Check(errors.Count == 1 && errors[0].StartsWith("Earth Map: a system failed when the world's parameters were ready: ", StringComparison.Ordinal) && errors[0].Contains("planted"),
            "a throwing handler is logged with EarthMapSystem's line, and the next still runs");
        root.RaiseParamsReady(null, log);
        Check(order.Count == 3, "no params, no call");
        root.ClearParamsReady();
        root.RaiseParamsReady(p, log);
        Check(order.Count == 3, "cleared: no handler left");

        typeof(EarthMapSystem).GetProperty("Params").GetSetMethod(true).Invoke(ems, new object[] { p });
        Check(ReferenceEquals(root.Params, p) && ReferenceEquals(ems.Params, p), "Params set through EarthMapSystem is the root's, and EarthMapSystem reads it back");
    }

    internal static void RootWriters()
    {
        var asm = typeof(EarthRoot).Assembly;
        var callers = new List<string>();
        var unread = new List<string>();
        int scanned = 0, writes = 0;
        foreach (var type in asm.GetTypes())
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (MethodBase m in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                bool hasBody;
                try { hasBody = m.GetMethodBody() != null; } catch { hasBody = false; }
                if (!hasBody) continue;
                scanned++;
                var il = Instructions(m, out bool complete);
                // (Fable's G4 review, 16) a method whose IL the walker cannot read to the end is counted, not skipped
                if (!complete) unread.Add($"{type.FullName}.{m.Name}");
                foreach (var x in il)
                {
                    // (SU-0013 O2, before O2-2: 15.5's root members) a store into one of the root's fields from outside it is a
                    // write that names no writer method: the root's state is written by its own methods alone
                    if (x.Op.OperandType == OperandType.InlineField && (x.Op == OpCodes.Stfld || x.Op == OpCodes.Stsfld || x.Op == OpCodes.Ldflda || x.Op == OpCodes.Ldsflda))
                    {
                        FieldInfo f;
                        try { f = m.Module.ResolveField((int)x.Operand, m.DeclaringType is { IsGenericType: true } gt ? gt.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null); }
                        catch { f = null; }
                        if (f?.DeclaringType == typeof(EarthRoot))
                        {
                            var fieldOwner = type;
                            while (fieldOwner.DeclaringType != null) fieldOwner = fieldOwner.DeclaringType;
                            if (fieldOwner != typeof(EarthRoot)) callers.Add($"{type.FullName}.{m.Name} stores into the root's field {f.Name}");
                        }
                        continue;
                    }
                    if (x.Op.OperandType != OperandType.InlineMethod) continue;
                    var target = Resolve(m, x);
                    if (target != null && IsWriter(target))
                    {
                        writes++;
                        var owner = type;
                        while (owner.DeclaringType != null) owner = owner.DeclaringType;
                        if (owner != typeof(EarthMapSystem) && owner != typeof(EarthRoot)) callers.Add($"{type.FullName}.{m.Name} calls {target.Name}");
                    }
                }
            }
        }
        Check(scanned > 1000 && writes >= 4, $"the scan read the assembly's method bodies ({scanned}) and found EarthMapSystem's writes ({writes})");
        Check(unread.Count == 0, "every method body read to the end (" + unread.Count + " not: " + string.Join("; ", unread.Take(5)) + ")");
        Check(callers.Count == 0, "only EarthMapSystem writes the root: " + string.Join("; ", callers));
    }
}
