using System.Reflection;
using System.Runtime.ExceptionServices;

namespace EarthRuler;

public static class Binders
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<ConstructorInfo, bool> logged = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<MethodInfo, bool> methodsLogged = new();
    const BindingFlags Static = BindingFlags.Public | BindingFlags.Static;
    static Type Store => typeof(EarthMap.Core.TerrainModel).Assembly.GetType("EarthMap.Core.ColumnStore", true);

    public static object Invoke(MethodInfo method, object target, params object[] args)
    {
        try { return method.Invoke(target, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    static MethodInfo One(IEnumerable<MethodInfo> candidates, string name)
    {
        var matches = candidates.ToArray();
        if (matches.Length != 1) throw new InvalidOperationException(name + ": expected exactly one binding, got " + matches.Length);
        var method = matches[0];
        if (methodsLogged.TryAdd(method, true)) Console.WriteLine("method bound: " + method.DeclaringType.FullName + "." + method);
        return method;
    }

    static object Read(object model, string name) => model.GetType().GetField(name)?.GetValue(model)
        ?? model.GetType().GetProperty(name)?.GetValue(model);

    public static object AttachStore(object model, int capacity)
    {
        var terrain = typeof(EarthMap.Core.TerrainModel);
        var final = terrain.Assembly.GetType("EarthMap.Core.IFinalColumns", true);
        var method = One(Store.GetMethods(Static).Where(m => m.Name == "Attach" && m.GetParameters().Select(p => p.ParameterType)
            .SequenceEqual(new[] { final, typeof(bool), typeof(Func<bool>), typeof(int) })), "ColumnStore.Attach(IFinalColumns,bool,Func<bool>,int)");
        return Invoke(method, null, model, model != null && (bool)Read(model, "PlanSealed"),
            (Func<bool>)(() => Read(model, "Fine") != null), capacity);
    }

    public static object StoreCall(string name, object model, params object[] tail)
    {
        var terrain = typeof(EarthMap.Core.TerrainModel);
        var final = terrain.Assembly.GetType("EarthMap.Core.IFinalColumns", true);
        var rest = name is "At" or "Near" or "OnShoreStrip" ? new[] { typeof(double), typeof(double) } : Type.EmptyTypes;
        var method = One(Store.GetMethods(Static).Where(m => m.Name == name && m.GetParameters() is var ps
            && ps.Length == rest.Length + 1 && ps[0].ParameterType == final
            && ps.Skip(1).Select(p => p.ParameterType).SequenceEqual(rest)), "ColumnStore." + name);
        return Invoke(method, null, new[] { model }.Concat(tail).ToArray());
    }

    // Binds exactly one public constructor matching the given argument lists, in order, and fails by the type name when none matches.
    public static object Construct(Type type, params object[][] alternatives)
    {
        string Describe(object[] args) => "(" + string.Join(", ", args.Select(a => a?.GetType().FullName ?? "null")) + ")";
        foreach (var args in alternatives)
        {
            var matches = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .Where(c => c.GetParameters() is var ps && ps.Length == args.Length && ps.Zip(args)
                    .All(z => z.Second == null ? !z.First.ParameterType.IsValueType : z.First.ParameterType.IsAssignableFrom(z.Second.GetType())))
                .ToList();
            if (matches.Count > 1) throw new InvalidOperationException(type.FullName + " has ambiguous public constructors for " + Describe(args));
            if (matches.Count == 0) continue;
            if (logged.TryAdd(matches[0], true)) Console.WriteLine("constructor bound: " + type.FullName + matches[0]);
            try { return matches[0].Invoke(args); }
            catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
        }
        throw new MissingMethodException(type.FullName + " has no public constructor for " + string.Join(" or ", alternatives.Select(Describe)));
    }
}
