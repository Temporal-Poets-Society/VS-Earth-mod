using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace EarthMap
{
    /// <summary>Rule 5 of src/BusyServer: a finished column's request takes only itself out of the queue's index.</summary>
    internal static class OwnQueueEntry
    {
        internal static int CallSites;

        /// <summary>The main thread's part of finishing a column: a closure in the chunk supplier, found by the methods it calls
        /// (its own name is the compiler's).</summary>
        internal static MethodInfo Finish(Type supplier)
        {
            var load = supplier == null ? null : AccessTools.Method(supplier, "mainThreadLoadChunkColumn");
            if (load == null) return null;
            var found = supplier.GetNestedTypes(AccessTools.all).SelectMany(AccessTools.GetDeclaredMethods)
                .Where(m => { var calls = PatchProcessor.ReadMethodBody(m).Select(i => i.Value).OfType<MethodInfo>().ToArray(); return calls.Contains(load) && calls.Any(IsRemove); }).ToArray();
            return found.Length == 1 ? found[0] : null;
        }

        static bool IsRemove(MethodInfo m) => m.Name == "Remove" && m.IsStatic && m.GetParameters() is { Length: 2 } p
            && p[0].ParameterType.IsGenericType && p[0].ParameterType.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>);

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            foreach (var ins in instructions)
            {
                if (ins.operand is MethodInfo m && IsRemove(m)
                    && AccessTools.GetDeclaredFields(original.DeclaringType).SingleOrDefault(f => f.FieldType == m.GetGenericArguments()[1]) is { } request)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(ins);
                    yield return new CodeInstruction(OpCodes.Ldfld, request);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(OwnQueueEntry), nameof(RemoveOwn)).MakeGenericMethod(m.GetGenericArguments()));
                    CallSites++;
                }
                else yield return ins;
            }
        }

        internal static void RemoveOwn<K, V>(ConcurrentDictionary<K, V> index, K key, V own) => index.TryRemove(new KeyValuePair<K, V>(key, own));
    }
}
