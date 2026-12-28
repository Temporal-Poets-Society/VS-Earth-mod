using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;

static partial class Checks
{
    internal static void StoreScan()
    {
        var assembly = typeof(EarthWorldGen).Assembly;
        var ore = assembly.GetType("EarthMap.EarthOreLayers");
        Check(ore != null, "EarthMap.EarthOreLayers exists");
        var host = assembly.GetType("EarthMap.Core.GroundHostColumns");
        string shape = host != null ? "GroundHostColumns" : "today's tables and pool";
        // today's shape only: the table is EarthOreLayers' nested Table (from O2-6 it is GroundHostColumns.Table)
        var table = host == null ? ore.GetNestedType("Table", BindingFlags.Public | BindingFlags.NonPublic) : null;
        if (host == null) Check(table != null, "EarthOreLayers.Table exists");
        (string Name, Type Type)[] expected = host != null
            ? new[] { ("store", host) }
            : new[]
            {
                ("tables", typeof(ConcurrentDictionary<,>).MakeGenericType(typeof(long), table)),
                ("pool", typeof(ConcurrentBag<>).MakeGenericType(table)),
            };
        const BindingFlags declared = Any | BindingFlags.DeclaredOnly;
        const BindingFlags instanceDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        FieldInfo Field(MethodBase method, Instr x)
        {
            try
            {
                return method.Module.ResolveField((int)x.Operand,
                    method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null,
                    method.IsGenericMethod ? method.GetGenericArguments() : null);
            }
            catch { return null; }
        }

        foreach (var (name, type) in expected)
        {
            var field = ore.GetField(name, declared);
            Check(field != null, $"EarthOreLayers.{name} exists");
            Check(field.DeclaringType == ore, $"EarthOreLayers.{name} is declared on EarthOreLayers");
            Check(field.FieldType == type, $"EarthOreLayers.{name} has type {type} (found {field.FieldType})");
            Check(!field.IsStatic, $"EarthOreLayers.{name} is an instance field, not static");
            Check(field.IsInitOnly, $"EarthOreLayers.{name} is readonly");

            var constructors = ore.GetConstructors(instanceDeclared);
            var initializerStores = new Dictionary<MethodBase, int>();
            foreach (var constructor in constructors)
            {
                var il = Instructions(constructor, out bool complete);
                Check(complete, $"EarthOreLayers.{name}: constructor IL read to the end");
                bool chained = il.Any(x => x.Op == OpCodes.Call && Resolve(constructor, x) is ConstructorInfo c && c.DeclaringType == ore);
                var stores = il.Select((x, index) => (x, index))
                    .Where(p => p.x.Op == OpCodes.Stfld && Equals(Field(constructor, p.x), field))
                    .Select(p => p.index).ToList();
                if (chained)
                {
                    Check(stores.Count == 0, $"EarthOreLayers.{name} has no stfld in a chaining instance constructor (found {stores.Count})");
                    continue;
                }
                Check(stores.Count == 1, $"EarthOreLayers.{name} has exactly one stfld in each non-chaining instance constructor (found {stores.Count})");
                int storeAt = stores[0];
                bool newobj = storeAt > 0 && il[storeAt - 1].Op == OpCodes.Newobj
                    && Resolve(constructor, il[storeAt - 1]) is ConstructorInfo created && created.DeclaringType == field.FieldType;
                Check(newobj, $"EarthOreLayers.{name}'s stfld comes right after newobj {field.FieldType}::.ctor");
                int baseAt = il.FindIndex(x => x.Op == OpCodes.Call && Resolve(constructor, x) is ConstructorInfo c
                    && c.DeclaringType == typeof(object) && c.GetParameters().Length == 0);
                Check(baseAt >= 0, $"EarthOreLayers.{name}'s non-chaining constructor calls System.Object::.ctor");
                Check(storeAt - 1 < baseAt && storeAt < baseAt,
                    $"EarthOreLayers.{name}'s newobj and stfld come before the call to System.Object::.ctor");
                initializerStores[constructor] = il[storeAt].Offset;
            }

            var methods = ore.GetMethods(declared).Cast<MethodBase>().Concat(ore.GetConstructors(declared));
            foreach (var method in methods)
            {
                var il = Instructions(method, out bool complete);
                Check(complete, $"EarthOreLayers.{name}: {method.Name}'s IL read to the end");
                foreach (var x in il)
                {
                    if (x.Op != OpCodes.Stfld && x.Op != OpCodes.Ldflda || !Equals(Field(method, x), field)) continue;
                    if (x.Op == OpCodes.Stfld && initializerStores.TryGetValue(method, out int initializerAt) && x.Offset == initializerAt) continue;
                    Check(false, $"EarthOreLayers.{name} is not written by {method.Name} (found {x.Op} at IL_{x.Offset:x4})");
                }
            }

            var otherFields = assembly.GetTypes().Where(t => t != ore)
                .SelectMany(t => t.GetFields(declared))
                .Where(f => f.FieldType == field.FieldType)
                .Select(f => $"{f.DeclaringType.FullName}.{f.Name}").ToList();
            Check(otherFields.Count == 0,
                $"EarthOreLayers.{name}'s type {field.FieldType} is not declared as a field by any other type (found {string.Join(", ", otherFields)})");
        }

        Console.WriteLine($"  store scan: {shape} ({expected.Length} fields checked: {string.Join(", ", expected.Select(f => f.Name))})");
    }
}
