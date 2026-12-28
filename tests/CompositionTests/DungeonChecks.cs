// (SU-0013 step P, Earth docs/architecture/target.md 18.12 item 5) The tiled dungeons' map size: DungeonMapSize.Fix binds its
// two field refs only through the binder the host hands it (PatchVanilla.DungeonBinder), at WorldReady and only while a ref
// is null. Checked: no code of DungeonMapSize, its closures included, names PatchVanilla or Mod; the binder's own body binds
// nothing and its closure calls For(api, mod, null), DungeonTable and Apply; the host's one Fix call takes DungeonBinder's
// result straight; and Fix, called with a fake API and a counting binder, binds lazily, once, only while a ref is null.
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

static partial class Checks
{
    /// <summary>A server API whose mod loader answers GetModSystem&lt;T&gt; with <see cref="System"/> (null: none); nothing else is used.</summary>
    public class DungeonApiFake : DispatchProxy
    {
        internal object System;
        internal int Asked;
        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            if (targetMethod.Name == "get_ModLoader")
            {
                var loader = Create<IModLoader, DungeonApiFake>();
                ((DungeonApiFake)(object)loader).System = System;
                ((DungeonApiFake)(object)loader).Owner = this;
                return loader;
            }
            if (targetMethod.Name == "GetModSystem" && targetMethod.IsGenericMethod)
            {
                Owner.Asked++;
                return targetMethod.GetGenericArguments()[0].IsInstanceOfType(System) ? System : null;
            }
            throw new NotSupportedException("the dungeon fake does not answer " + targetMethod.Name);
        }
        internal DungeonApiFake Owner;
    }

    internal static void DungeonBinding()
    {
        var pv = typeof(EarthWorldGen).Assembly.GetType("EarthMap.PatchVanilla", true);
        var dungeon = typeof(DungeonMapSize);

        // Fix's shape, and nothing in DungeonMapSize names PatchVanilla or Mod
        var fix = dungeon.GetMethod("Fix", Any);
        Check(fix != null && fix.IsStatic && fix.IsAssembly && fix.ReturnType == typeof(string)
            && fix.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(ICoreServerAPI), typeof(Action) }),
            $"DungeonMapSize.Fix is internal static string (ICoreServerAPI, Action) (found {fix})");
        var types = new List<Type> { dungeon };
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(Any));
        int scanned = 0;
        foreach (var type in types)
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                var il = Instructions(m, out bool complete);
                Check(complete, $"{type.Name}.{m.Name}'s body read to the end");
                foreach (var x in il)
                {
                    var member = TokenMember(m, x);
                    if (member == null) continue;
                    var owner = member as Type ?? member.DeclaringType;
                    Check(owner != pv && owner != typeof(Mod) && !(member is MethodBase mb && mb.GetParameters().Any(p => p.ParameterType == typeof(Mod))),
                        $"{type.Name}.{m.Name} names {owner?.Name}.{member.Name} at IL_{x.Offset:x4}: DungeonMapSize binds only through the binder it is handed");
                }
                scanned++;
            }
        Check(scanned >= 1, $"DungeonMapSize's methods were scanned, Fix among them ({scanned})");

        // the binder: its own body only makes the closure; the closure calls For(api, mod, null), DungeonTable and Apply
        var binder = pv.GetMethod("DungeonBinder", Any);
        Check(binder != null && binder.IsStatic && binder.ReturnType == typeof(Action)
            && binder.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(ICoreAPI), typeof(Mod) }),
            $"PatchVanilla.DungeonBinder is static Action (ICoreAPI, Mod) (found {binder})");
        var own = Instructions(binder, out bool binderComplete);
        Check(binderComplete, "DungeonBinder's body read to the end");
        var ownCalls = own.Where(x => x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt).Select(x => Resolve(binder, x)).ToList();
        Check(ownCalls.Count == 0, $"DungeonBinder's own body binds nothing (calls {string.Join(", ", ownCalls.Select(c => c?.Name))})");
        var lambdas = own.Where(x => x.Op == OpCodes.Ldftn).Select(x => Resolve(binder, x)).ToList();
        Check(lambdas.Count == 1 && lambdas[0] != null && lambdas[0].Name.Contains('<'), $"DungeonBinder makes one closure (found {lambdas.Count})");
        var body = Instructions(lambdas[0], out bool lambdaComplete);
        Check(lambdaComplete, "DungeonBinder's closure read to the end");
        var calls = new List<string>();
        for (int k = 0; k < body.Count; k++)
        {
            if (body[k].Op != OpCodes.Call && body[k].Op != OpCodes.Callvirt) continue;
            var t = Resolve(lambdas[0], body[k]);
            calls.Add(t?.DeclaringType?.Name + "." + t?.Name);
            if (t?.Name == "For") Check(k > 0 && body[k - 1].Op == OpCodes.Ldnull, "DungeonBinder's closure calls For with no Harmony instance (null)");
        }
        Check(calls.SequenceEqual(new[] { "PatchVanilla.For", "PatchVanilla.DungeonTable", "PatchVanilla.Apply" }),
            $"DungeonBinder's closure calls For, DungeonTable and Apply, in that order (calls {string.Join(", ", calls)})");

        // the host: one Fix call, taking DungeonBinder's result straight
        var host = new List<Type> { typeof(EarthMapSystem) };
        for (int i = 0; i < host.Count; i++) host.AddRange(host[i].GetNestedTypes(Any));
        var fixCalls = new List<(MethodBase In, MethodBase Before)>();
        foreach (var type in host)
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                var il = Instructions(m, out _);
                for (int k = 0; k < il.Count; k++)
                    if ((il[k].Op == OpCodes.Call || il[k].Op == OpCodes.Callvirt) && Resolve(m, il[k]) is { } t && t.DeclaringType == dungeon && t.Name == "Fix")
                        fixCalls.Add((m, k > 0 && (il[k - 1].Op == OpCodes.Call || il[k - 1].Op == OpCodes.Callvirt) ? Resolve(m, il[k - 1]) : null));
            }
        Check(fixCalls.Count == 1, $"EarthMapSystem calls DungeonMapSize.Fix once (found {fixCalls.Count})");
        Check(fixCalls.Count == 1 && fixCalls[0].Before == binder, $"the host hands Fix DungeonBinder's result straight (instruction before: {fixCalls.FirstOrDefault().Before?.Name})");

        // Fix at run time: lazy, once, only while a ref is null
        var generatorField = dungeon.GetField("GeneratorRef", Any);
        var sizeField = dungeon.GetField("SizeRef", Any);
        var refAccess = typeof(AccessTools).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == "FieldRefAccess" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2
                && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
        object Ref(FieldInfo slot, string name)
        {
            var args = slot.FieldType.GetGenericArguments();
            return refAccess.MakeGenericMethod(args).Invoke(null, new object[] { name });
        }
        var systemType = generatorField.FieldType.GetGenericArguments()[0];
        object savedGenerator = generatorField.GetValue(null), savedSize = sizeField.GetValue(null);
        int bound = 0;
        Action bind = () => { bound++; generatorField.SetValue(null, Ref(generatorField, "dungeonGen")); sizeField.SetValue(null, Ref(sizeField, "mapsize")); };
        Action bindNothing = () => bound++;
        try
        {
            var api = DispatchProxy.Create<ICoreServerAPI, DungeonApiFake>();
            var fake = (DungeonApiFake)(object)api;
            fake.Owner = fake;
            string Run(object system, Action b) { fake.System = system; return DungeonMapSize.Fix(api, b); }
            var system = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(systemType);

            generatorField.SetValue(null, null); sizeField.SetValue(null, null); bound = 0;
            Check(Run(null, bind) == null && bound == 0 && fake.Asked == 1, $"no tiled dungeons system: Fix binds nothing ({bound} binds)");
            Check(Run(system, bind) == null && bound == 1 && generatorField.GetValue(null) != null && sizeField.GetValue(null) != null,
                $"refs null: Fix binds once, then reads the generator (none here) ({bound} binds)");
            Check(Run(system, bind) == null && bound == 1, $"refs bound: Fix binds no more ({bound} binds)");
            sizeField.SetValue(null, null);
            Check(Run(system, bind) == null && bound == 2, $"one ref null: Fix binds again ({bound} binds)");
            generatorField.SetValue(null, null); sizeField.SetValue(null, null); bound = 0;
            Check(Run(system, bindNothing) == null && bound == 1, $"a binder that binds nothing: Fix returns nothing, once ({bound} binds)");
        }
        finally
        {
            generatorField.SetValue(null, savedGenerator);
            sizeField.SetValue(null, savedSize);
        }
        Console.WriteLine($"dungeon map size: {scanned} methods name neither PatchVanilla nor Mod; DungeonBinder's closure binds DungeonTable; the host's one Fix call takes it; Fix binds lazily");
    }

    /// <summary>The member an instruction's metadata token names, null for an instruction without one.</summary>
    static MemberInfo TokenMember(MethodBase m, Instr x)
    {
        if (x.Op.OperandType is not (OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok or OperandType.InlineType)) return null;
        try
        {
            var t = m.DeclaringType;
            var member = m.Module.ResolveMember((int)x.Operand, t != null && t.IsGenericType ? t.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null);
            Check(member != null, $"{t?.Name}.{m.Name}: the token at IL_{x.Offset:x4} resolves");
            return member;
        }
        catch (Exception e) when (e is not TargetInvocationException && !e.Message.StartsWith("FAILED", StringComparison.Ordinal))
        {
            Check(false, $"{m.DeclaringType?.Name}.{m.Name}: the token at IL_{x.Offset:x4} resolves ({e.GetType().Name})");
            return null;
        }
    }
}
