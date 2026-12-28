// (SU-0013 B1, after Fable's gate-4 review, conditions 7, 8 and 16; plants P9, P13, P16, P18) What the root and the hand-off
// must keep, in the compiled code: every forwarder of EarthMapSystem reaches the root (Data, Model, Seasons, Config as well
// as Params, Fable C9); EarthMapSystem.Start sets the root's API, wires thunder, snow light and the weather, and only then
// binds the lapse (Fable N1); each binder binds its own table under its own feature. The IL walker is shared with
// RootChecks' writer scan, and a method it cannot read to the end fails the check instead of being skipped.
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using EarthMap;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

static partial class Checks
{
    internal readonly record struct Instr(OpCode Op, int Offset, long Operand);
    static Dictionary<ushort, OpCode> opcodes;

    /// <summary>The method's IL as instructions; <paramref name="complete"/> false when an opcode it cannot read stops it.</summary>
    internal static List<Instr> Instructions(MethodBase m, out bool complete)
    {
        opcodes ??= typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => (ushort)o.Value);
        var list = new List<Instr>();
        complete = true;
        byte[] il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { il = null; }
        if (il == null) return list;
        for (int i = 0; i < il.Length;)
        {
            int start = i;
            ushort v = il[i++];
            if (v == 0xFE) { if (i >= il.Length) { complete = false; break; } v = (ushort)(0xFE00 | il[i++]); }
            if (!opcodes.TryGetValue(v, out var op)) { complete = false; break; }
            int size = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
            long operand = size switch
            {
                1 => op.OperandType == OperandType.ShortInlineI ? (sbyte)il[i] : il[i],
                2 => BitConverter.ToInt16(il, i),
                8 => BitConverter.ToInt64(il, i),
                0 => 0,
                _ => BitConverter.ToInt32(il, i),
            };
            list.Add(new Instr(op, start, operand));
            i += size;
        }
        return list;
    }

    static MethodBase Resolve(MethodBase m, Instr x)
    {
        try
        {
            var t = m.DeclaringType;
            return m.Module.ResolveMethod((int)x.Operand, t != null && t.IsGenericType ? t.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null);
        }
        catch { return null; }
    }

    /// <summary>The int constant an ldc.i4 form pushes, or null for another instruction.</summary>
    static int? Constant(Instr x)
    {
        if (x.Op == OpCodes.Ldc_I4 || x.Op == OpCodes.Ldc_I4_S) return (int)x.Operand;
        if (x.Op == OpCodes.Ldc_I4_M1) return -1;
        var codes = new[] { OpCodes.Ldc_I4_0, OpCodes.Ldc_I4_1, OpCodes.Ldc_I4_2, OpCodes.Ldc_I4_3, OpCodes.Ldc_I4_4, OpCodes.Ldc_I4_5, OpCodes.Ldc_I4_6, OpCodes.Ldc_I4_7, OpCodes.Ldc_I4_8 };
        int k = Array.IndexOf(codes, x.Op);
        return k >= 0 ? k : null;
    }

    static int PreviousLdftn(List<Instr> il, int index)
    {
        for (int k = index - 1; k >= 0; k--)
            if (il[k].Op == OpCodes.Ldftn) return k;
        return -1;
    }

    /// <summary>Fable C9 and condition 7: each value EarthMapSystem sets through its private setter is the root's, and
    /// EarthMapSystem reads it back; the root's API writer keeps what it is given.</summary>
    internal static void RootForwarders()
    {
        var ems = new EarthMapSystem();
        var root = (EarthRoot)typeof(EarthMapSystem).GetField("root", Any).GetValue(ems);
        foreach (string name in new[] { "Data", "Model", "Seasons", "Config" })
        {
            var forwarder = typeof(EarthMapSystem).GetProperty(name, Any);
            var setter = forwarder?.GetSetMethod(true);
            Check(setter != null, $"EarthMapSystem.{name} has a setter");
            object value = RuntimeHelpers.GetUninitializedObject(forwarder.PropertyType);
            setter.Invoke(ems, new[] { value });
            object atRoot = typeof(EarthRoot).GetProperty(name).GetValue(root);
            Check(ReferenceEquals(atRoot, value) && ReferenceEquals(forwarder.GetValue(ems), value), $"{name} set through EarthMapSystem is the root's, and EarthMapSystem reads it back");
            setter.Invoke(ems, new object[] { null });
            Check(typeof(EarthRoot).GetProperty(name).GetValue(root) == null, $"{name} cleared through EarthMapSystem is cleared at the root");
        }
        var api = DispatchProxy.Create<ICoreAPI, LogRecorder>();
        typeof(EarthRoot).GetProperty("Api").GetSetMethod(true).Invoke(root, new object[] { api });
        Check(ReferenceEquals(root.Api, api), "the root keeps the API it is given");
    }

    /// <summary>Start hands the root its API and stopping token, then creates each adapter's binder and wires it in order.</summary>
    internal static void StartOrder()
    {
        var start = typeof(EarthMapSystem).GetMethod("Start", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreAPI) }, null);
        Check(start != null, "EarthMapSystem declares Start(ICoreAPI)");
        var pv = typeof(EarthRoot).Assembly.GetType("EarthMap.PatchVanilla", true);
        var folded = new HashSet<string> { "ThunderBinder", "SnowMeltLightBinder", "ClimateLapseBinder" };
        var calls = new List<string>();
        var startIl = Instructions(start, out bool complete);
        for (int i = 0; i < startIl.Count; i++)
        {
            var x = startIl[i];
            if (x.Op != OpCodes.Call && x.Op != OpCodes.Callvirt) continue;
            var t = Resolve(start, x);
            if (t == null) continue;
            string type = t.DeclaringType?.Name;
            if (type == nameof(EarthRoot) && (t.Name.StartsWith("Set", StringComparison.Ordinal) || t.Name.StartsWith("set_", StringComparison.Ordinal)))
            {
                string name = t.Name.StartsWith("set_", StringComparison.Ordinal) ? t.Name.Substring(4) : t.Name.Substring(3);
                calls.Add("root." + name);
            }
            else if (type == "PatchVanilla" && t.Name == "Binder")
            {
                int load = PreviousLdftn(startIl, i);
                var table = load >= 0 ? Resolve(start, startIl[load]) : null;
                calls.Add($"Binder({(table?.DeclaringType == pv && table.IsStatic ? table.Name : "?")})");
            }
            else if (type == "PatchVanilla" && folded.Contains(t.Name))
            {
                var il = Instructions(t, out bool wrapperComplete);
                Check(wrapperComplete, $"{t.Name}'s IL read to the end");
                var tables = il.Where(y => y.Op == OpCodes.Ldftn).Select(y => Resolve(t, y)).ToList();
                Check(tables.Count == 1, $"{t.Name} loads one table");
                calls.Add($"Binder({tables[0]?.Name})");
            }
            else if (type == "PatchVanilla" && t.Name.EndsWith("Binder", StringComparison.Ordinal)) calls.Add(t.Name);
            else if (t.Name == "Wire") calls.Add(type + ".Wire");
            else if (type == "ClimateLapse") calls.Add("ClimateLapse." + t.Name);
        }
        var expected = new[]
        {
            "root.Api", "root.Stopping", "Binder(ThunderTable)", "EarthThunder.Wire",
            "Binder(SnowMeltLightTable)", "SnowMeltLight.Wire", "EarthWeather.Wire",
            "EarthElevationSystem.Wire", "EarthWorldGen.Wire",
            "GeologyBinder", "EarthGeology.Wire", "OresBinder", "EarthOres.Wire", "EarthRealOres.Wire",
            "DepositDepthsBinder", "EarthDepositDepths.Wire", "VanillaStrataBinder", "EarthVanillaStrata.Wire",
            "EarthWaterTable.Wire", "EarthForestFloorSoilSystem.Wire",
            "PlacementBinder", "EarthPlacement.Wire",
            "Binder(CreativeDateTable)", "EarthCreativeDate.Wire",
            "EarthVolcanoes.Wire", "EarthWorldGen.Wire", "EarthSprings.Wire", "Binder(ClimateLapseTable)", "ClimateLapse.Patch"
        };
        // (V-Narrow-Wire, target.md 20.4 step 9) fauna and plants are wired first, after the root's API and stopping token
        var wired = expected.Take(Array.IndexOf(expected, "root.Stopping") + 1)
            .Concat(new[] { "FaunaBinder", "EarthFaunaSystem.Wire", "PlantsBinder", "EarthPlants.Wire" })
            .Concat(expected.Skip(Array.IndexOf(expected, "root.Stopping") + 1)).ToArray();
        Check(complete, "EarthMapSystem.Start's IL read to the end");
        Check(calls.SequenceEqual(wired),
            "Start: the root's API and stopping token, the Wire calls with their binders (the elevation system's and the registrar's after the weather's, the placement adapter's after the forest floor), then the lapse; found " + string.Join(", ", calls));
        Console.WriteLine("  Start's sequence checked, with the placement wiring after the forest floor");
        PlacementWiring(start, startIl, pv);
    }

    /// <summary>(step P, target.md 18.12) The placement adapter gets the host's own root object: Start loads its root field as
    /// Wire's first argument, right before it makes the binder, and Wire keeps both what it is given.</summary>
    static void PlacementWiring(MethodBase start, List<Instr> startIl, Type pv)
    {
        int binder = startIl.FindIndex(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt)
            && Resolve(start, x) is MethodBase m && m.DeclaringType == pv && m.Name == "PlacementBinder");
        Check(binder >= 0, "Start calls PatchVanilla.PlacementBinder");
        // the binder's result is Wire's last argument: Wire is the very next instruction
        int wire = binder + 1;
        var wired = binder >= 0 && wire < startIl.Count && (startIl[wire].Op == OpCodes.Call || startIl[wire].Op == OpCodes.Callvirt) ? Resolve(start, startIl[wire]) : null;
        Check(wired?.DeclaringType == typeof(EarthPlacement) && wired.Name == "Wire", $"Start hands PlacementBinder's result straight to EarthPlacement.Wire (next instruction {wired?.DeclaringType?.Name}.{wired?.Name})");
        // Wire's arguments are pushed after GetModSystem<EarthPlacement>() returns: one field load there, the root, and no new
        // object, local or null in between
        int system0 = binder < 0 ? -1 : startIl.FindLastIndex(binder, x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt)
            && Resolve(start, x) is MethodInfo m && m.Name == "GetModSystem" && m.IsGenericMethod && m.GetGenericArguments()[0] == typeof(EarthPlacement));
        Check(system0 >= 0, "Start finds EarthPlacement with GetModSystem before it makes the binder");
        var between = system0 < 0 ? new List<Instr>() : startIl.Skip(system0 + 1).Take(binder - system0 - 1).ToList();
        var loads = between.Where(x => x.Op == OpCodes.Ldfld || x.Op == OpCodes.Ldsfld).Select(x =>
        {
            try { return start.Module.ResolveField((int)x.Operand); } catch { return null; }
        }).ToList();
        var stray = between.Where(x => x.Op == OpCodes.Newobj || x.Op == OpCodes.Ldnull || x.Op.Name.StartsWith("ldloc", StringComparison.Ordinal)).Select(x => x.Op.Name).ToList();
        Check(loads.Count == 1 && loads[0] == typeof(EarthMapSystem).GetField("root", Any) && stray.Count == 0,
            $"EarthPlacement.Wire's first argument is the host's root field (loads {string.Join(", ", loads.Select(f => f?.DeclaringType?.Name + "." + f?.Name))}; other values {string.Join(", ", stray)})");

        var system = new EarthPlacement();
        var root = new EarthRoot();
        System.Func<HarmonyLib.Harmony, IBoundTable> bind = _ => null;
        typeof(EarthPlacement).GetMethod("Wire", Any).Invoke(system, new object[] { root, bind });
        Check(ReferenceEquals(typeof(EarthPlacement).GetField("root", Any).GetValue(system), root)
            && ReferenceEquals(typeof(EarthPlacement).GetField("bind", Any).GetValue(system), bind), "EarthPlacement.Wire keeps the root and the binder it is given");
        Console.WriteLine("  placement wiring checked: the host's root, the binder handed straight to Wire");
    }

    /// <summary>Each folded binder hands Binder its own table and nullable feature, through its wrapper or directly in Start.</summary>
    internal static void Binders()
    {
        var pv = typeof(EarthRoot).Assembly.GetType("EarthMap.PatchVanilla", true);
        var feature = pv.GetNestedType("Feature", BindingFlags.NonPublic | BindingFlags.Public);
        Check(feature != null, "PatchVanilla.Feature exists");
        const BindingFlags StaticAny = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
        var binderMethods = pv.GetMethods(StaticAny).Where(m => m.Name == "Binder" && m.GetParameters().Length == 4).ToList();
        Check(binderMethods.Count == 1, "PatchVanilla.Binder exists as a four-parameter static method");
        var start = typeof(EarthMapSystem).GetMethod("Start", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreAPI) }, null);
        Check(start != null, "EarthMapSystem declares Start(ICoreAPI)");
        var startIl = Instructions(start, out bool startComplete);
        Check(startComplete, "EarthMapSystem.Start's IL read to the end");
        foreach (var (binder, table, featureName) in new[] { ("ThunderBinder", "ThunderTable", "Thunder"), ("SnowMeltLightBinder", "SnowMeltLightTable", "SnowMeltLight"), ("ClimateLapseBinder", "ClimateLapseTable", (string)null) })
        {
            var m = pv.GetMethod(binder, StaticAny);
            if (m != null)
            {
                var il = Instructions(m, out bool complete);
                Check(complete, $"{binder}'s IL read to the end");
                var tables = il.Where(x => x.Op == OpCodes.Ldftn).Select(x => Resolve(m, x)?.Name).ToList();
                Check(tables.SequenceEqual(new[] { table }), $"{binder} binds {table} (loads {string.Join(", ", tables)})");
                var features = new List<int>();
                for (int k = 1; k < il.Count; k++)
                    if (il[k].Op == OpCodes.Newobj && Resolve(m, il[k]) is ConstructorInfo c && c.DeclaringType.IsGenericType
                        && c.DeclaringType.GetGenericTypeDefinition() == typeof(Nullable<>) && c.DeclaringType.GetGenericArguments()[0] == feature)
                        features.Add(Constant(il[k - 1]) ?? int.MinValue);
                if (featureName == null) Check(features.Count == 0, $"{binder} binds under no feature");
                else Check(features.SequenceEqual(new[] { (int)Enum.Parse(feature, featureName) }), $"{binder} binds under Feature.{featureName}");
            }
            else
            {
                var sites = new List<(int Load, int Call)>();
                for (int k = 0; k < startIl.Count; k++)
                {
                    if (startIl[k].Op != OpCodes.Call && startIl[k].Op != OpCodes.Callvirt) continue;
                    var target = Resolve(start, startIl[k]);
                    if (target?.DeclaringType != pv || target.Name != "Binder" || !target.IsStatic || target.GetParameters().Length != 4) continue;
                    int load = PreviousLdftn(startIl, k);
                    var tableMethod = load >= 0 ? Resolve(start, startIl[load]) : null;
                    if (tableMethod?.DeclaringType == pv && tableMethod.IsStatic && tableMethod.Name == table) sites.Add((load, k));
                }
                Check(sites.Count == 1, $"Start has one Binder call whose nearest ldftn is {table} (found {sites.Count})");
                var site = sites[0];
                var features = new List<int>();
                for (int k = site.Load + 1; k < site.Call; k++)
                    if (startIl[k].Op == OpCodes.Newobj && Resolve(start, startIl[k]) is ConstructorInfo c && c.DeclaringType.IsGenericType
                        && c.DeclaringType.GetGenericTypeDefinition() == typeof(Nullable<>) && c.DeclaringType.GetGenericArguments()[0] == feature)
                        features.Add(Constant(startIl[k - 1]) ?? int.MinValue);
                if (featureName == null) Check(features.Count == 0, $"Binder({table}) binds under no feature");
                else Check(features.SequenceEqual(new[] { (int)Enum.Parse(feature, featureName) }), $"Binder({table}) binds under Feature.{featureName}");
            }
        }
        O2Binders(pv, feature);
    }

    /// <summary>The four ground, rock and ore binders: each binds its own table and reads its own features, in its adapter's
    /// order (the hooks' fields are filled in that order). The binder's body and the lambdas it makes (followed through ldftn,
    /// depth-first) are read: a table is a static PatchVanilla *Table method called or loaded; a feature is an int constant
    /// immediately ahead of PatchVanilla.On(Feature), BoundTable's constructor or a nullable Feature.</summary>
    static void O2Binders(Type pv, Type feature)
    {
        var expected = new (string Binder, string Table, string[] Features)[]
        {
            ("GeologyBinder", "GeologyTable", new[] { "GeologyStrata", "GeologySoil", "GeologyDeposits", "GeologyDepositColumns" }),
            ("OresBinder", "OreTable", new[] { "OreMapFactor", "OreReload", "OreStrata" }),
            ("DepositDepthsBinder", "DepositDepthsTable", new[] { "DepositDepths" }),
            ("VanillaStrataBinder", "VanillaStrataTable", new[] { "VanillaStrata" }),
        };
        int found = 0;
        foreach (var (binder, table, featureNames) in expected)
        {
            var m = pv.GetMethod(binder, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (m == null) continue;
            found++;
            var tables = new List<string>();
            var features = new List<int>();
            var seen = new HashSet<MethodBase>();
            void Walk(MethodBase method)
            {
                if (!seen.Add(method)) return;
                var il = Instructions(method, out bool complete);
                Check(complete, $"{binder}: {method.DeclaringType?.Name}.{method.Name}'s IL read to the end");
                for (int k = 0; k < il.Count; k++)
                {
                    var x = il[k];
                    if (x.Op.OperandType != OperandType.InlineMethod) continue;
                    var t = Resolve(method, x);
                    if (t == null) continue;
                    if (t.DeclaringType == pv && t.IsStatic && t.Name.EndsWith("Table", StringComparison.Ordinal)) tables.Add(t.Name);
                    bool takesFeature = (t.DeclaringType == pv && t.Name == "On" && t.GetParameters().Length == 1 && t.GetParameters()[0].ParameterType == feature)
                        || (t is ConstructorInfo c && (c.DeclaringType?.Name == "BoundTable"
                            || (c.DeclaringType is { IsGenericType: true } g && g.GetGenericTypeDefinition() == typeof(Nullable<>) && g.GetGenericArguments()[0] == feature)));
                    if (takesFeature && k > 0 && Constant(il[k - 1]) is int f) features.Add(f);
                    // a lambda made here (a compiler-generated method of PatchVanilla or of a closure class in it) is part of the binder
                    if (x.Op == OpCodes.Ldftn && t.DeclaringType != null && (t.DeclaringType == pv || t.DeclaringType.DeclaringType == pv) && t.Name.Contains('<')) Walk(t);
                }
            }
            Walk(m);
            Check(tables.Distinct().SequenceEqual(new[] { table }), $"{binder} binds {table} (binds {string.Join(", ", tables.Distinct())})");
            var want = featureNames.Select(n => (int)Enum.Parse(feature, n)).ToList();
            Check(features.SequenceEqual(want), $"{binder} reads Feature.{string.Join(", Feature.", featureNames)} in that order (reads {string.Join(", ", features.Select(f => Enum.GetName(feature, f)))})");
        }
        Check(found == expected.Length, $"the four ground, rock and ore binders exist (found {found} of {expected.Length})");
        PlacementBinderCheck(pv, feature);
    }

    /// <summary>(step P, target.md 18.12) PatchVanilla.PlacementBinder, a static method, binds PlacementTable under
    /// Feature.Placement1318 only, read as the ground, rock and ore binders are (its body and the lambdas it makes).</summary>
    static void PlacementBinderCheck(Type pv, Type feature)
    {
        var m = pv.GetMethod("PlacementBinder", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        Check(m != null, "PatchVanilla.PlacementBinder is a static method");
        if (m == null) return;
        var tables = new List<string>();
        var features = new List<int>();
        var seen = new HashSet<MethodBase>();
        void Walk(MethodBase method)
        {
            if (!seen.Add(method)) return;
            var il = Instructions(method, out bool complete);
            Check(complete, $"PlacementBinder: {method.DeclaringType?.Name}.{method.Name}'s IL read to the end");
            for (int k = 0; k < il.Count; k++)
            {
                var x = il[k];
                if (x.Op.OperandType != OperandType.InlineMethod) continue;
                var t = Resolve(method, x);
                if (t == null) continue;
                if (t.DeclaringType == pv && t.IsStatic && t.Name.EndsWith("Table", StringComparison.Ordinal)) tables.Add(t.Name);
                if (t is ConstructorInfo c && c.DeclaringType?.Name == "BoundTable" && k > 0 && Constant(il[k - 1]) is int f) features.Add(f);
                if (x.Op == OpCodes.Ldftn && t.DeclaringType != null && (t.DeclaringType == pv || t.DeclaringType.DeclaringType == pv) && t.Name.Contains('<')) Walk(t);
            }
        }
        Walk(m);
        Check(tables.Distinct().SequenceEqual(new[] { "PlacementTable" }), $"PlacementBinder binds PlacementTable (binds {string.Join(", ", tables.Distinct())})");
        Check(features.SequenceEqual(new[] { (int)Enum.Parse(feature, "Placement1318") }), $"PlacementBinder binds under Feature.Placement1318 (reads {string.Join(", ", features.Select(f => Enum.GetName(feature, f)))})");
        Console.WriteLine("  PlacementBinder checked");
    }

    /// <summary>The members each method of a type and of its nested and compiler-generated types names, by the method.</summary>
    static List<(MethodBase Method, MemberInfo Member)> Named(Type root)
    {
        var types = new List<Type> { root };
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(Any));
        var named = new List<(MethodBase, MemberInfo)>();
        foreach (var type in types)
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                var il = Instructions(m, out bool complete);
                Check(complete, $"{type.Name}.{m.Name}'s body read to the end");
                foreach (var x in il)
                {
                    if (x.Op.OperandType is not (OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok or OperandType.InlineType)) continue;
                    MemberInfo member;
                    try
                    {
                        var t = m.DeclaringType;
                        member = m.Module.ResolveMember((int)x.Operand, t != null && t.IsGenericType ? t.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null);
                    }
                    catch { member = null; }
                    Check(member != null, $"{type.Name}.{m.Name}: the token at IL_{x.Offset:x4} resolves");
                    named.Add((m, member));
                }
            }
        return named;
    }

    /// <summary>(SU-0013 B2, R3.3: the vertical bootstrap under the root) The bootstrap is held (the old shape, reading the
    /// host and starting the season tint itself with no host StartPre, fails): the host's StartPre hands it the root,
    /// the sea-level deposits' binder (SealevelTable, no feature) and a tint start that calls SeasonTintAltitude.Start; Wire
    /// keeps the three; Start binds through the binder, StartClientSide runs the tint start, and no method of the bootstrap
    /// or its closures names EarthMapSystem, SeasonTintAltitude or PatchVanilla, while its world-ready step reads the root's
    /// NewWorldAtStart and Config.</summary>
    internal static void BootstrapWiring()
    {
        var boot = typeof(EarthVerticalBootstrap);
        var asm = boot.Assembly;
        var tint = asm.GetType("EarthMap.SeasonTintAltitude", true);
        var pv = asm.GetType("EarthMap.PatchVanilla", true);
        var sealevel = asm.GetType("EarthMap.SealevelDeposits", true);
        var wire = boot.GetMethod("Wire", Any | BindingFlags.DeclaredOnly);
        var startPre = typeof(EarthMapSystem).GetMethod("StartPre", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreAPI) }, null);
        var named = Named(boot);
        Check(wire != null && startPre != null, $"the bootstrap is wired by the host's StartPre (Wire {(wire != null ? "there" : "absent")}; StartPre {(startPre != null ? "there" : "absent")})");
        Console.WriteLine("  bootstrap shape: wired by the host's StartPre");

        // 1. the bootstrap's own code: no host, tint or vanilla table; the world-ready step reads the root
        var banned = new[] { typeof(EarthMapSystem), tint, pv };
        var bad = named.Where(n => Mentions(n.Member, banned)).Select(n => $"{n.Method.DeclaringType.Name}.{n.Method.Name} -> {n.Member.DeclaringType?.Name}.{n.Member.Name}").ToList();
        Check(bad.Count == 0, "no method of the bootstrap or its closures names EarthMapSystem, SeasonTintAltitude or PatchVanilla (found " + string.Join(", ", bad) + ")");
        var rootReads = named.Where(n => n.Member.DeclaringType == typeof(EarthRoot)).Select(n => n.Member.Name).ToHashSet();
        Check(rootReads.Contains("get_NewWorldAtStart") && rootReads.Contains("get_Config"), "the bootstrap reads the root's NewWorldAtStart and Config (reads " + string.Join(", ", rootReads.OrderBy(s => s, StringComparer.Ordinal)) + ")");
        var patchCalls = named.Where(n => n.Member.DeclaringType == sealevel && n.Member.Name == "Patch").Select(n => (MethodBase)n.Member).ToList();
        Check(patchCalls.Count == 1 && patchCalls[0].GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(System.Func<HarmonyLib.Harmony, bool>) }),
            "the bootstrap calls SealevelDeposits.Patch once, with a binder only");

        // 2. Wire's shape, and that it keeps what it is given
        var parameters = wire.GetParameters().Select(p => p.ParameterType).ToArray();
        Check(parameters.SequenceEqual(new[] { typeof(EarthRoot), typeof(System.Func<HarmonyLib.Harmony, bool>), typeof(System.Action<ICoreClientAPI>) }),
            "EarthVerticalBootstrap.Wire(EarthRoot, Func<Harmony, bool>, Action<ICoreClientAPI>)");
        var system = new EarthVerticalBootstrap();
        var root = new EarthRoot();
        var harmonies = new List<HarmonyLib.Harmony>();
        System.Func<HarmonyLib.Harmony, bool> bind = h => { harmonies.Add(h); return true; };
        var clients = new List<ICoreClientAPI>();
        System.Action<ICoreClientAPI> startTint = c => clients.Add(c);
        wire.Invoke(system, new object[] { root, bind, startTint });
        object FieldOf(Type t) => boot.GetFields(Any | BindingFlags.DeclaredOnly).Single(f => f.FieldType == t).GetValue(system);
        Check(ReferenceEquals(FieldOf(typeof(EarthRoot)), root) && ReferenceEquals(FieldOf(typeof(System.Func<HarmonyLib.Harmony, bool>)), bind)
            && ReferenceEquals(FieldOf(typeof(System.Action<ICoreClientAPI>)), startTint), "Wire keeps the root, the binder and the tint start it is given");

        // 3. Start binds through the binder on the server only; StartClientSide runs the tint start with its API
        var hooked = sealevel.GetProperty("Hooked", Any);
        Check(hooked != null && (bool)hooked.GetValue(null) == false, "the sea-level deposits are not hooked before the test");
        var w = new World();
        var client = Fake.Make<ICoreAPI>("client", w.Log, w.Show);
        ((Fake)(object)client).Values["get_Side"] = EnumAppSide.Client;
        system.Start(client);
        Check(harmonies.Count == 0, "Start binds nothing on a client");
        var server = Fake.Make<ICoreAPI>("server", w.Log, w.Show);
        ((Fake)(object)server).Values["get_Side"] = EnumAppSide.Server;
        try
        {
            system.Start(server);
            Check(harmonies.Count == 1 && harmonies[0].Id == "earth.sealeveldeposits", $"Start binds once through the wired binder, on the sea-level deposits' own Harmony ({harmonies.Count} binds)");
        }
        finally { system.Dispose(); }
        Check((bool)hooked.GetValue(null) == false, "Dispose leaves the sea-level deposits unhooked");
        var capi = Fake.Make<ICoreClientAPI>("capi", w.Log, w.Show);
        system.StartClientSide(capi);
        Check(clients.Count == 1 && ReferenceEquals(clients[0], capi), "StartClientSide runs the wired tint start once, with its API");

        // 4. the host's StartPre: the bootstrap found, the host's root field, Binder(SealevelTable) under no feature, a tint
        // start that calls SeasonTintAltitude.Start, then Wire
        var il = Instructions(startPre, out bool complete);
        Check(complete, "EarthMapSystem.StartPre's IL read to the end");
        var calls = new List<string>();
        var lambdas = new List<MethodBase>();
        int binderAt = -1, wireAt = -1, systemAt = -1;
        for (int i = 0; i < il.Count; i++)
        {
            var x = il[i];
            if (x.Op.OperandType != OperandType.InlineMethod) continue;
            var t = Resolve(startPre, x);
            if (t == null) continue;
            if (x.Op == OpCodes.Ldftn && t.Name.Contains('<')) lambdas.Add(t);
            else if (x.Op == OpCodes.Ldftn && t.DeclaringType == pv) calls.Add("table " + t.Name);
            else if (t is MethodInfo g && g.Name == "GetModSystem" && g.IsGenericMethod && g.GetGenericArguments()[0] == boot) { calls.Add("GetModSystem<EarthVerticalBootstrap>"); systemAt = i; }
            else if (t.DeclaringType == pv && t.Name == "Binder") { calls.Add("Binder"); binderAt = i; }
            else if (t.DeclaringType == boot && t.Name == "Wire") { calls.Add("Wire"); wireAt = i; }
        }
        Check(calls.SequenceEqual(new[] { "GetModSystem<EarthVerticalBootstrap>", "table SealevelTable", "Binder", "Wire" }), "StartPre finds the bootstrap, binds SealevelTable and wires it; found " + string.Join(", ", calls));
        var rootField = typeof(EarthMapSystem).GetField("root", Any);
        var loads = il.Skip(systemAt + 1).Take(binderAt - systemAt - 1).Where(x => x.Op == OpCodes.Ldfld).Select(x => { try { return startPre.Module.ResolveField((int)x.Operand); } catch { return null; } }).ToList();
        Check(loads.Count >= 1 && loads[0] == rootField, "Wire's first argument is the host's root field");
        var features = il.Skip(systemAt + 1).Take(binderAt - systemAt - 1).Where(x => x.Op == OpCodes.Newobj && Resolve(startPre, x) is ConstructorInfo c && c.DeclaringType.IsGenericType && c.DeclaringType.GetGenericTypeDefinition() == typeof(Nullable<>)).Count();
        Check(features == 0, "the sea-level binder binds under no feature");
        Check(lambdas.Count == 1, $"StartPre makes one tint start ({lambdas.Count} lambdas)");
        var tintCalls = Instructions(lambdas[0], out bool lambdaComplete).Where(x => x.Op.OperandType == OperandType.InlineMethod).Select(x => Resolve(lambdas[0], x)).Where(t => t?.DeclaringType == tint).Select(t => t.Name).ToList();
        Check(lambdaComplete && tintCalls.SequenceEqual(new[] { "Start" }), "the tint start calls SeasonTintAltitude.Start (calls " + string.Join(", ", tintCalls) + ")");
        Check(wireAt > binderAt, "StartPre wires the bootstrap after making its binders");
        Console.WriteLine($"  bootstrap wiring checked: {named.Count} members named by its methods, none of the host's, the tint's or the tables'; the root, the sea-level binder and the tint start kept and used");
    }

    /// <summary>(SU-0013 B2, rev 2 "Elevation") The elevation system is wired (the old shape, finding the host at
    /// StartServerSide and reading its Config, Params and Stopping, fails): EarthMapSystem.Start hands it the host's root field through
    /// Wire(EarthRoot), which keeps it, and no method of the system or its closures names EarthMapSystem, while they read the
    /// root's Config, Params and Stopping.</summary>
    internal static void ElevationWiring()
    {
        var system = typeof(EarthElevationSystem);
        var wire = system.GetMethod("Wire", Any | BindingFlags.DeclaredOnly);
        var named = Named(system);
        bool namesHost = named.Any(n => Mentions(n.Member, new[] { typeof(EarthMapSystem) }));
        Check(wire != null && !namesHost, $"the elevation system is wired and reads no host member (Wire {(wire != null ? "there" : "absent")}; host read {namesHost})");
        Check(wire.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(EarthRoot) }), "EarthElevationSystem.Wire(EarthRoot)");
        var rootReads = named.Where(n => n.Member.DeclaringType == typeof(EarthRoot)).Select(n => n.Member.Name).ToHashSet();
        Check(new[] { "get_Config", "get_Params", "get_Stopping" }.All(rootReads.Contains), "the elevation system reads the root's Config, Params and Stopping (reads " + string.Join(", ", rootReads.OrderBy(s => s, StringComparer.Ordinal)) + ")");
        var instance = new EarthElevationSystem();
        var root = new EarthRoot();
        wire.Invoke(instance, new object[] { root });
        Check(ReferenceEquals(system.GetFields(Any | BindingFlags.DeclaredOnly).Single(f => f.FieldType == typeof(EarthRoot)).GetValue(instance), root), "Wire keeps the root it is given");
        // Start: GetModSystem<EarthElevationSystem>(), then the host's root field, then Wire, with no other value between
        var start = typeof(EarthMapSystem).GetMethod("Start", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreAPI) }, null);
        var il = Instructions(start, out bool complete);
        Check(complete, "EarthMapSystem.Start's IL read to the end");
        int at = il.FindIndex(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(start, x) is MethodInfo m && m.Name == "GetModSystem" && m.IsGenericMethod && m.GetGenericArguments()[0] == system);
        int wired = il.FindIndex(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(start, x) is MethodBase m && m.DeclaringType == system && m.Name == "Wire");
        Check(at >= 0 && wired > at, "Start finds the elevation system and then wires it");
        var between = il.Skip(at + 1).Take(wired - at - 1).ToList();
        var loads = between.Where(x => x.Op == OpCodes.Ldfld).Select(x => { try { return start.Module.ResolveField((int)x.Operand); } catch { return null; } }).ToList();
        var stray = between.Where(x => x.Op == OpCodes.Newobj || x.Op == OpCodes.Ldnull || x.Op.Name.StartsWith("ldloc", StringComparison.Ordinal) || x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt).Select(x => x.Op.Name).ToList();
        Check(loads.SequenceEqual(new[] { typeof(EarthMapSystem).GetField("root", Any) }) && stray.Count == 0,
            $"EarthElevationSystem.Wire's argument is the host's root field (loads {string.Join(", ", loads.Select(f => f?.Name))}; other values {string.Join(", ", stray)})");
        Console.WriteLine($"  elevation wiring checked: {named.Count} members named by its methods, none of the host's; the host's root handed to Wire and kept");
    }

    /// <summary>(SU-0013 B2, rev 2 "NewWorldAtStart", "CTS, cancellation and creation flags") The host has no forwarders of
    /// the root's state (the old shape, the host forwarding NewWorldAtStart, CreatedThisStart, SaveParams, Stopping and Root
    /// to an unwired registrar, fails): the host declares none of the five, EarthMapSystem.Start hands the registrar the host's root
    /// field through Wire(EarthRoot), which keeps it, and the registrar and its closures read the root's NewWorldAtStart,
    /// Stopping and SaveParams and name no host member but the tree catalogues and the static ExpectsEarth.</summary>
    internal static void RegistrarWiring()
    {
        var gen = typeof(EarthWorldGen);
        var wire = gen.GetMethod("Wire", Any | BindingFlags.DeclaredOnly, null, new[] { typeof(EarthRoot) }, null);
        var forwarders = new[] { "NewWorldAtStart", "CreatedThisStart", "SaveParams", "Stopping", "Root" };
        var declared = typeof(EarthMapSystem).GetMembers(Any | BindingFlags.DeclaredOnly).Select(m => m.Name).Where(forwarders.Contains).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        Check(wire != null && declared.Count == 0, $"the host has no root forwarders and the registrar is wired (host declares {string.Join(", ", declared)}; Wire {(wire != null ? "there" : "absent")})");
        Check(wire.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(EarthRoot) }), "EarthWorldGen.Wire(EarthRoot)");
        var named = Named(gen);
        var allowed = new[] { "get_RegionalTrees", "get_DesertTreeRanges", "ExpectsEarth" };
        var hostReads = named.Where(n => n.Member.DeclaringType == typeof(EarthMapSystem) && !allowed.Contains(n.Member.Name)).Select(n => $"{n.Method.Name} -> {n.Member.Name}").Distinct().ToList();
        Check(hostReads.Count == 0, "the registrar names no host member but the tree catalogues and ExpectsEarth (found " + string.Join(", ", hostReads) + ")");
        var rootReads = named.Where(n => n.Member.DeclaringType == typeof(EarthRoot)).Select(n => n.Member.Name).ToHashSet();
        Check(new[] { "get_NewWorldAtStart", "get_Stopping", "SaveParams" }.All(rootReads.Contains), "the registrar reads the root's NewWorldAtStart, Stopping and SaveParams (reads " + string.Join(", ", rootReads.OrderBy(s => s, StringComparer.Ordinal)) + ")");
        var instance = new EarthWorldGen();
        var root = new EarthRoot();
        wire.Invoke(instance, new object[] { root });
        Check(ReferenceEquals(gen.GetFields(Any | BindingFlags.DeclaredOnly).Single(f => f.FieldType == typeof(EarthRoot)).GetValue(instance), root), "the registrar's Wire keeps the root it is given");
        var start = typeof(EarthMapSystem).GetMethod("Start", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(ICoreAPI) }, null);
        var il = Instructions(start, out bool complete);
        Check(complete, "EarthMapSystem.Start's IL read to the end");
        int wired = il.FindIndex(x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(start, x) is MethodBase m && m == wire);
        int at = wired < 0 ? -1 : il.FindLastIndex(wired, x => (x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt) && Resolve(start, x) is MethodInfo m && m.Name == "GetModSystem" && m.IsGenericMethod && m.GetGenericArguments()[0] == gen);
        Check(at >= 0 && wired > at, "Start finds the registrar and then wires it");
        var between = il.Skip(at + 1).Take(wired - at - 1).ToList();
        var loads = between.Where(x => x.Op == OpCodes.Ldfld).Select(x => { try { return start.Module.ResolveField((int)x.Operand); } catch { return null; } }).ToList();
        var stray = between.Where(x => x.Op == OpCodes.Newobj || x.Op == OpCodes.Ldnull || x.Op.Name.StartsWith("ldloc", StringComparison.Ordinal) || x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt).Select(x => x.Op.Name).ToList();
        Check(loads.SequenceEqual(new[] { typeof(EarthMapSystem).GetField("root", Any) }) && stray.Count == 0,
            $"EarthWorldGen.Wire's argument is the host's root field (loads {string.Join(", ", loads.Select(f => f?.Name))}; other values {string.Join(", ", stray)})");
        Console.WriteLine($"  registrar wiring checked: the host has none of the five forwarders; {named.Count} members named by the registrar's methods, of the host's only the tree catalogues and ExpectsEarth; the host's root handed to Wire and kept");
    }

    /// <summary>Whether a named member brings in one of the types: the type itself, a member it declares, a method's
    /// generic argument (GetModSystem&lt;T&gt;), or a field of that type.</summary>
    static bool Mentions(MemberInfo member, IReadOnlyCollection<Type> types) =>
        types.Contains(member as Type ?? member.DeclaringType)
        || member is MethodInfo { IsGenericMethod: true } g && g.GetGenericArguments().Any(types.Contains)
        || member is FieldInfo f && types.Contains(f.FieldType);
}
