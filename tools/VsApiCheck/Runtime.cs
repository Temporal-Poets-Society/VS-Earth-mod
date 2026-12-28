using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VsApiCheck
{
    /// <summary>One of PatchVanilla's tables bound on this game, as Earth binds it.</summary>
    public sealed class TableResult
    {
        public string Table { get; set; }
        public int Features { get; set; }
        public int FeaturesOn { get; set; }
        public int PatchedMethods { get; set; }
        /// <summary>PatchVanilla's own lines: the member and what is wrong, the feature, what vanilla does instead.</summary>
        public List<string> Lines { get; set; } = new List<string>();
        /// <summary>Features off without a line (they need one that is off).</summary>
        public List<string> OffSilently { get; set; } = new List<string>();
        /// <summary>Lines of the replacements of vanilla handlers in the handler list (ReplaceHandler), which need the live
        /// list a server makes and are not checked offline (second review, finding 7); the feature then binds through its
        /// fallback, or is off here only because of that.</summary>
        public List<string> NotCheckedOffline { get; set; } = new List<string>();
        /// <summary>Features off here only because their handler list replacement is not checked offline.</summary>
        public int FeaturesNotChecked { get; set; }
        /// <summary>The table could not even be made (a type it names is gone).</summary>
        public string Error { get; set; }
    }

    /// <summary>Loads the game's assemblies and Earth's DLL and binds what Earth binds, recording every failure.</summary>
    public sealed class Runtime
    {
        readonly string game;
        readonly Assembly earth;
        readonly List<Assembly> gameAssemblies = new List<Assembly>();

        public Runtime(string game, string earthDll)
        {
            this.game = game;
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                string file = new AssemblyName(e.Name).Name + ".dll";
                foreach (string dir in new[] { game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") })
                    if (File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
                return null;
            };
            foreach (string rel in new[] { "VintagestoryAPI.dll", "VintagestoryLib.dll", @"Mods\VSEssentials.dll", @"Mods\VSSurvivalMod.dll", @"Mods\VSCreativeMod.dll", "Vintagestory.dll" })
            {
                string path = Path.Combine(game, rel);
                if (!File.Exists(path)) continue;
                try { gameAssemblies.Add(Assembly.LoadFrom(path)); } catch (BadImageFormatException) { }
            }
            earth = Assembly.LoadFrom(Path.GetFullPath(earthDll));
        }

        public string GameVersion
        {
            get
            {
                var t = FindType("Vintagestory.API.Config.GameVersion");
                return t?.GetField("OverallVersion")?.GetValue(null) as string ?? "?";
            }
        }

        public Type FindType(string name)
        {
            foreach (var a in gameAssemblies)
            {
                var t = a.GetType(name, false);
                if (t != null) return t;
            }
            return typeof(Runtime).Assembly.GetType(name, false) ?? Type.GetType(name, false);
        }

        /// <summary>A runtime type as Static.MetadataName writes a Roslyn type.</summary>
        public static string Name(Type t)
        {
            if (t.IsByRef) return Name(t.GetElementType()) + "&";
            if (t.IsArray) return Name(t.GetElementType()) + "[]";
            if (t.IsGenericType && !t.IsGenericTypeDefinition)
                return Name(t.GetGenericTypeDefinition()) + "[" + string.Join(",", t.GetGenericArguments().Select(a => "[" + Name(a) + "]")) + "]";
            return t.FullName ?? t.Name;
        }

        // ------------------------------------------------------------------------------------------------ the tables

        /// <summary>The handler lists a table binds to (IWorldGenHandler).</summary>
        sealed class Handlers : IWorldGenHandler
        {
            public List<MapRegionGeneratorDelegate> OnMapRegionGen { get; } = new List<MapRegionGeneratorDelegate>();
            public List<MapChunkGeneratorDelegate> OnMapChunkGen { get; } = new List<MapChunkGeneratorDelegate>();
            public List<ChunkColumnGenerationDelegate>[] OnChunkColumnGen { get; } = Enumerable.Range(0, Enum.GetValues(typeof(EnumWorldGenPass)).Length).Select(_ => new List<ChunkColumnGenerationDelegate>()).ToArray();
            public void WipeAllHandlers() { }
        }

        /// <summary>(review 7) What the game's IL says about each vanilla handler the tables replace.</summary>
        public sealed class Registration
        {
            public string Type { get; set; }
            public string Pass { get; set; }
            /// <summary>"Type.Method registered in pass P for world type W (in Type.Caller)", or null when not found.</summary>
            public string Found { get; set; }
            public string Problem { get; set; }
            internal MethodInfo Method;
        }

        readonly List<Registration> registrations = new List<Registration>();
        public IReadOnlyList<Registration> Registrations => registrations;

        static int? IntConstant(CodeInstruction c)
        {
            var op = c.opcode;
            if (op == OpCodes.Ldc_I4_M1) return -1;
            if (op == OpCodes.Ldc_I4_0) return 0; if (op == OpCodes.Ldc_I4_1) return 1; if (op == OpCodes.Ldc_I4_2) return 2;
            if (op == OpCodes.Ldc_I4_3) return 3; if (op == OpCodes.Ldc_I4_4) return 4; if (op == OpCodes.Ldc_I4_5) return 5;
            if (op == OpCodes.Ldc_I4_6) return 6; if (op == OpCodes.Ldc_I4_7) return 7; if (op == OpCodes.Ldc_I4_8) return 8;
            if (op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4) return Convert.ToInt32(c.operand);
            return null;
        }

        /// <summary>
        /// Looks in every method of the vanilla type for its registration with the server's event API:
        /// <c>api.Event.ChunkColumnGeneration(this.Method, EnumWorldGenPass.X, "standard")</c> compiles to ldftn Method,
        /// newobj, ldc pass, ldstr "standard", callvirt ChunkColumnGeneration. Only a registration found there, in the
        /// pass the table expects and for the standard world type, puts that real method into the list the tables bind
        /// to; a type without one stays out, and the table then says the handler is not found.
        /// </summary>
        public void VerifyRegistrations(IEnumerable<(string type, string pass)> expected)
        {
            foreach (var (typeName, passName) in expected)
            {
                var reg = new Registration { Type = typeName, Pass = passName };
                registrations.Add(reg);
                var t = FindType(typeName);
                if (t == null) { reg.Problem = "type not found"; continue; }
                int pass = (int)Enum.Parse(typeof(EnumWorldGenPass), passName);
                foreach (var m in t.GetMethods(All).Where(m => m.GetMethodBody() != null))
                {
                    List<CodeInstruction> code;
                    try { code = PatchProcessor.GetOriginalInstructions(m); } catch { continue; }
                    for (int i = 0; i < code.Count; i++)
                    {
                        if (!(code[i].operand is MethodInfo call) || call.Name != "ChunkColumnGeneration") continue;
                        string worldType = null; int? at = null; MethodInfo handler = null;
                        for (int k = i - 1; k >= Math.Max(0, i - 8); k--)
                        {
                            if (worldType == null && code[k].opcode == OpCodes.Ldstr) worldType = code[k].operand as string;
                            else if (at == null && IntConstant(code[k]) is int v) at = v;
                            else if (handler == null && (code[k].opcode == OpCodes.Ldftn || code[k].opcode == OpCodes.Ldvirtftn)) handler = code[k].operand as MethodInfo;
                        }
                        if (handler == null || handler.DeclaringType != t) continue;
                        string found = $"{t.Name}.{handler.Name} registered in pass {(at.HasValue ? ((EnumWorldGenPass)at.Value).ToString() : "?")} for world type {worldType ?? "?"} (in {t.Name}.{m.Name})";
                        if (at == pass && worldType == "standard") { reg.Found = found; reg.Method = handler; break; }
                        reg.Problem ??= "registered elsewhere: " + found;
                    }
                    if (reg.Method != null) break;
                }
                if (reg.Method != null) reg.Problem = null;
                else reg.Problem ??= "no ChunkColumnGeneration registration found in its IL";
            }
        }

        /// <summary>
        /// (second review, finding 7) An empty handler object: the checker makes up no handler list. Offline there is no
        /// server, so the list vanilla's systems really leave cannot be read here; the tables' replacements of vanilla
        /// handlers (ReplaceHandler) therefore find nothing, and their lines are reported apart as not checked offline. The
        /// live list is recorded on a server by tests/HandlerOrderProbe; the IL scan (VerifyRegistrations) is reported only
        /// as static evidence of where the game registers those handlers.
        /// </summary>
        IWorldGenHandler NewHandlers() => new Handlers();

        public List<TableResult> Tables()
        {
            var results = new List<TableResult>();
            var pv = earth.GetType("EarthMap.PatchVanilla", true);
            var spec = pv.GetNestedType("Spec", BindingFlags.NonPublic | BindingFlags.Public);
            var ctor = pv.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public).Single(c => c.GetParameters().Length == 5);
            var apply = pv.GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Instance);
            var on = pv.GetMethod("On", BindingFlags.NonPublic | BindingFlags.Instance);
            var release = pv.GetMethod("Release", BindingFlags.NonPublic | BindingFlags.Instance);
            var featureField = spec.GetField("Feature");
            var needsField = spec.GetField("Needs");
            Type wrapType = typeof(System.Func<ChunkColumnGenerationDelegate, ChunkColumnGenerationDelegate>);

            foreach (var table in pv.GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public)
                .Where(m => m.ReturnType == spec.MakeArrayType()).OrderBy(m => m.MetadataToken))
            {
                var r = new TableResult { Table = table.Name };
                results.Add(r);
                var args = table.GetParameters().Select(p =>
                    p.ParameterType == typeof(IWorldGenHandler) ? NewHandlers()
                    : p.ParameterType == wrapType ? (object)new System.Func<ChunkColumnGenerationDelegate, ChunkColumnGenerationDelegate>(d => d)
                    : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                Array specs;
                try { specs = (Array)table.Invoke(null, args); }
                catch (Exception e) { r.Error = (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message; continue; }
                r.Features = specs.Length;
                var harmony = new Harmony("earth.vsapicheck." + table.Name);
                var lines = new List<string>();
                object binder;
                try
                {
                    binder = ctor.Invoke(new object[] { harmony, "check", "this game", (Action<string>)lines.Add, (Action<string>)lines.Add });
                    apply.Invoke(binder, new object[] { specs });
                }
                catch (Exception e) { r.Error = (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message; continue; }
                // the handler list's replacements cannot be checked without a server: their lines apart
                bool Offline(string line) => line.Contains(" pass handler not found");
                r.NotCheckedOffline = lines.Where(Offline).ToList();
                r.Lines = lines.Where(l => !Offline(l)).ToList();
                foreach (var s in specs)
                {
                    object f = featureField.GetValue(s);
                    if ((bool)on.Invoke(binder, new[] { f })) { r.FeaturesOn++; continue; }
                    string what = (string)spec.GetField("What").GetValue(s);
                    if (r.NotCheckedOffline.Any(l => l.Contains("; " + what + " is off"))) { r.FeaturesNotChecked++; continue; }
                    if (needsField.GetValue(s) is object needs && !(bool)on.Invoke(binder, new[] { needs })) r.OffSilently.Add(f + " (needs " + needs + ")");
                }
                r.PatchedMethods = harmony.GetPatchedMethods().Count();
                try { release.Invoke(binder, null); } catch { }
                harmony.UnpatchAll(harmony.Id);
            }
            return results;
        }

        // ------------------------------------------------------------------------------------------------ lookups

        IEnumerable<Type> Hierarchy(Type t)
        {
            for (var x = t; x != null; x = x.BaseType) yield return x;
        }

        /// <summary>The answer for a type of another mod (Hydrate or Diedrate, Cylinder World, ...): not in the game, so not
        /// checked here; docs/REFLECTION-SURFACE.md lists those links.</summary>
        public const string OtherMod = "another mod's type (not checked against the game)";
        static bool IsOtherMod(string type) => !type.StartsWith("Vintagestory", StringComparison.Ordinal) && type != "SaveGame";

        /// <summary>Whether one of VanillaWindVector's readers (its static field <paramref name="reader"/>: Shader, Boat) still
        /// finds its reads on this game, through Earth's own target and needle (VanillaWindVector.Reads, as its Hold asks
        /// before patching): the number of reads it would change and its method, or what is wrong.</summary>
        public string WindReads(string reader, out int reads, out string target)
        {
            reads = 0;
            target = null;
            var vector = earth.GetType("EarthMap.VanillaWindVector", true);
            var r = vector.GetField(reader, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            if (r == null) return "Earth has no reader " + reader;
            var method = ((Func<MethodInfo>)r.GetType().GetField("Find").GetValue(r))();
            target = method == null ? null : method.DeclaringType?.FullName + "." + method.Name;
            if (method == null) return "its method is not in this game";
            try { reads = (int)vector.GetMethod("Reads", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new[] { r }); }
            catch (Exception e) { return "Reads threw " + (e.InnerException ?? e).Message; }
            return reads == 0 ? "the code no longer reads the wind's X as a strength (the transpiler would change nothing)" : null;
        }

        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>A type by the name Static.MetadataName or a hand entry writes ("System.Int32", "Vintagestory...Vec3d&amp;").</summary>
        Type ResolveType(string name)
        {
            if (name.EndsWith("&", StringComparison.Ordinal)) return ResolveType(name.Substring(0, name.Length - 1))?.MakeByRefType();
            if (name.EndsWith("[]", StringComparison.Ordinal)) return ResolveType(name.Substring(0, name.Length - 2))?.MakeArrayType();
            var t = FindType(name) ?? earth.GetType(name, false);
            if (t != null) return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetType(name, false) is Type found) return found;
            return null;
        }

        /// <summary>
        /// Null when the member is there as Earth asks for it on this game, else what is wrong. (review 6) The check replays
        /// Earth's own lookup: the same AccessTools method (Harmony's own rules: Method and Field look in base types,
        /// Declared* do not, PropertyGetter/Setter need that accessor), or the same Type.Get* overload with the same
        /// BindingFlags and parameter types, so a member that became private, static, inherited or read-only fails here as
        /// it would in Earth.
        /// </summary>
        public string Check(Lookup l)
        {
            try { return Replay(l); }
            catch (AmbiguousMatchException) { return "ambiguous: more than one member matches as Earth asks"; }
            catch (Exception e) { return "the lookup throws " + e.GetType().Name + ": " + e.Message; }
        }

        string Replay(Lookup l)
        {
            if (l.Kind == "type")
                return FindType(l.Type) != null ? null : IsOtherMod(l.Type) ? OtherMod : "type not found";
            var t = FindType(l.Type);
            if (t == null) return IsOtherMod(l.Type) ? OtherMod : "type " + l.Type + " not found";
            Type[] ps = null;
            if (l.Parameters != null)
            {
                ps = l.Parameters.Select(ResolveType).ToArray();
                int missing = Array.IndexOf(ps, null);
                if (missing >= 0) return "parameter type " + l.Parameters[missing] + " not found";
            }
            var flags = l.Flags.HasValue ? (BindingFlags?)(BindingFlags)l.Flags.Value : null;
            string Missing(object found, string what) => found != null ? null : what + " not found as Earth asks (" + l.Via + (flags.HasValue ? ", " + flags : "") + ")";

            switch (l.Via)
            {
                case "AccessTools.Method": return Missing(AccessTools.Method(t, l.Member, ps), "method " + l.Member);
                case "AccessTools.DeclaredMethod": return Missing(AccessTools.DeclaredMethod(t, l.Member, ps), "method " + l.Member);
                case "AccessTools.Constructor": return Missing(AccessTools.Constructor(t, ps), "constructor");
                case "AccessTools.DeclaredConstructor": return Missing(AccessTools.DeclaredConstructor(t, ps), "constructor");
                case "AccessTools.Property": return Missing(AccessTools.Property(t, l.Member), "property " + l.Member);
                case "AccessTools.DeclaredProperty": return Missing(AccessTools.DeclaredProperty(t, l.Member), "property " + l.Member);
                case "AccessTools.PropertyGetter": return Missing(AccessTools.PropertyGetter(t, l.Member), "property " + l.Member + "'s getter");
                case "AccessTools.DeclaredPropertyGetter": return Missing(AccessTools.DeclaredPropertyGetter(t, l.Member), "property " + l.Member + "'s getter");
                case "AccessTools.PropertySetter": return Missing(AccessTools.PropertySetter(t, l.Member), "property " + l.Member + "'s setter");
                case "AccessTools.DeclaredPropertySetter": return Missing(AccessTools.DeclaredPropertySetter(t, l.Member), "property " + l.Member + "'s setter");
                case "AccessTools.Inner": return Missing(AccessTools.Inner(t, l.Member), "nested type " + l.Member);
                case "AccessTools.Field":
                case "AccessTools.DeclaredField":
                case "AccessTools.FieldRefAccess":
                case "AccessTools.StaticFieldRefAccess":
                {
                    var f = l.Via == "AccessTools.DeclaredField" ? AccessTools.DeclaredField(t, l.Member) : AccessTools.Field(t, l.Member);
                    if (f == null) return "field " + l.Member + " not found as Earth asks (" + l.Via + ")" + (AccessTools.Property(t, l.Member) != null ? "; it is a property now" : "");
                    if (l.Via == "AccessTools.StaticFieldRefAccess" && !f.IsStatic) return "field " + l.Member + " is not static";
                    if (l.Via == "AccessTools.FieldRefAccess" && f.IsStatic) return "field " + l.Member + " is static";
                    if (l.FieldType != null && Name(f.FieldType) != l.FieldType) return "field " + l.Member + " is " + Name(f.FieldType) + ", not " + l.FieldType;
                    return null;
                }
                case "Type.GetMethod":
                {
                    MethodInfo m = flags.HasValue
                        ? (ps != null ? t.GetMethod(l.Member, flags.Value, null, ps, null) : t.GetMethod(l.Member, flags.Value))
                        : (ps != null ? t.GetMethod(l.Member, ps) : t.GetMethod(l.Member));
                    if (m != null) return null;
                    var others = Hierarchy(t).SelectMany(x => x.GetMethods(All)).Where(x => x.Name == l.Member).ToList();
                    return Missing(null, "method " + l.Member) + (others.Count == 0 ? "" : "; there is " + string.Join(" | ", others.Select(x =>
                        (x.IsStatic ? "static " : "") + (x.IsPublic ? "public " : "non-public ") + "(" + string.Join(", ", x.GetParameters().Select(p => Name(p.ParameterType))) + ")")));
                }
                case "Type.GetField":
                {
                    var f = flags.HasValue ? t.GetField(l.Member, flags.Value) : t.GetField(l.Member);
                    if (f != null) return l.FieldType != null && Name(f.FieldType) != l.FieldType ? "field " + l.Member + " is " + Name(f.FieldType) + ", not " + l.FieldType : null;
                    var other = Hierarchy(t).Select(x => x.GetField(l.Member, All)).FirstOrDefault(x => x != null);
                    return Missing(null, "field " + l.Member) + (other == null ? "" : "; there is a " + (other.IsStatic ? "static " : "") + (other.IsPublic ? "public" : "non-public") + " one in " + other.DeclaringType.Name);
                }
                case "Type.GetProperty":
                    return Missing(flags.HasValue ? t.GetProperty(l.Member, flags.Value) : t.GetProperty(l.Member), "property " + l.Member);
                case "Type.GetNestedType":
                    return Missing(flags.HasValue ? t.GetNestedType(l.Member, flags.Value) : t.GetNestedType(l.Member), "nested type " + l.Member);
                case "Type.GetEvent":
                    return Missing(flags.HasValue ? t.GetEvent(l.Member, flags.Value) : t.GetEvent(l.Member), "event " + l.Member);
                case "Type.GetConstructor":
                    return Missing(flags.HasValue ? t.GetConstructor(flags.Value, null, ps ?? Type.EmptyTypes, null) : t.GetConstructor(ps ?? Type.EmptyTypes), "constructor");
            }
            return "the lookup " + l.Via + " is not replayed by the checker";
        }

        /// <summary>Patches a direct patch as Earth does, on a Harmony id of its own, and takes it off again. Harmony checks the
        /// patch method's parameters (__instance, __result, the original's parameter names) when it patches.</summary>
        public string Apply(DirectPatch p)
        {
            if (p.Dynamic != null) return null;
            string problem = Check(p.Original);
            if (problem != null) return problem;
            var t = FindType(p.Original.Type);
            var ps = p.Original.Parameters?.Select(ResolveType).ToArray();
            MethodBase original = AccessTools.Method(t, p.Original.Member, ps);
            if (original == null) return "not found by AccessTools";
            HarmonyMethod H(string kind)
            {
                if (!p.Patches.TryGetValue(kind, out string full) || full.StartsWith("?", StringComparison.Ordinal)) return null;
                int dot = full.LastIndexOf('.');
                var type = earth.GetType(full.Substring(0, dot), true);
                return new HarmonyMethod(AccessTools.Method(type, full.Substring(dot + 1)) ?? throw new MissingMethodException(full));
            }
            var harmony = new Harmony("earth.vsapicheck.direct");
            try { harmony.Patch(original, H("prefix"), H("postfix"), H("transpiler"), H("finalizer")); return null; }
            catch (Exception e) { return "could not be patched (" + (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message + ")"; }
            finally { harmony.UnpatchAll(harmony.Id); }
        }
    }
}
