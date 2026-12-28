using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace VsApiCheck
{
    /// <summary>A vanilla (or other mod's) member Earth finds by name at run time.</summary>
    public sealed class Lookup
    {
        /// <summary>method, field, property, type, constructor, nested.</summary>
        public string Kind { get; set; }
        /// <summary>The type's full metadata name (Namespace.Outer+Inner), or the name looked up for a type.</summary>
        public string Type { get; set; }
        public string Member { get; set; }
        /// <summary>The parameter types given (full names, "&amp;" for by-ref), or null for "by name only".</summary>
        public List<string> Parameters { get; set; }
        /// <summary>A field's type where Earth names it (FieldRefAccess&lt;T, F&gt;).</summary>
        public string FieldType { get; set; }
        /// <summary>How Earth asks (AccessTools.Method, Type.GetField, ...): the check replays this call (review 6).</summary>
        public string Via { get; set; }
        /// <summary>The BindingFlags Earth passes to Type.Get* (null: the overload without flags).</summary>
        public int? Flags { get; set; }
        public string At { get; set; }
        /// <summary>The assembly the type is in at build time (VintagestoryAPI, VSSurvivalMod, ...; "by name" for a type name string).</summary>
        public string Assembly { get; set; }
        /// <summary>Filled at run time: null when found, else what is wrong.</summary>
        public string Problem { get; set; }
    }

    /// <summary>A Harmony patch outside PatchVanilla's tables (harmony.Patch(...) in a mod system).</summary>
    public sealed class DirectPatch
    {
        public string At { get; set; }
        public Lookup Original { get; set; }
        /// <summary>prefix, postfix, transpiler, finalizer: "Namespace.Type.Method" in Earth.</summary>
        public Dictionary<string, string> Patches { get; set; } = new Dictionary<string, string>();
        /// <summary>Why it could not be read statically (the target is a variable), else null.</summary>
        public string Dynamic { get; set; }
        public string Problem { get; set; }
    }

    public sealed class CompileError
    {
        public string Id { get; set; }
        public string At { get; set; }
        public string Message { get; set; }
    }

    /// <summary>What is read from Earth's sources with Roslyn: compile errors against a game, the lookups, the direct patches.</summary>
    public static class Static
    {
        static readonly string[] GameAssemblies = { "VintagestoryAPI", "VintagestoryLib", "VSEssentials", "VSSurvivalMod", "VSCreativeMod", "Vintagestory", "0Harmony" };

        /// <summary>The folders compiled as one: Earth's sources, and its self-test, a test mod of its own that calls the game
        /// too, so a call the next game version lacks shows here. A build in place leaves bin and obj, which are not read.
        /// Compiled as one, the self-test sees Earth's internals and Harmony here; its own build (tests/Run-All.ps1's
        /// SelfTestProbe row) checks its references and InternalsVisibleTo.</summary>
        static readonly string[] Sources = { "src", "tests/SelfTestProbe" };

        public static CSharpCompilation Compile(string root, string game, out Dictionary<SyntaxTree, string> rel)
        {
            rel = new Dictionary<SyntaxTree, string>();
            var parse = new CSharpParseOptions(LanguageVersion.CSharp12, DocumentationMode.None);
            var trees = new List<SyntaxTree>();
            var files = Sources.Select(s => Path.Combine(root, s)).Where(Directory.Exists)
                .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)
                    .Where(f => !Path.GetRelativePath(d, f).Split('\\', '/').Any(p => p == "bin" || p == "obj")))
                .OrderBy(f => f, StringComparer.Ordinal);
            foreach (string f in files)
            {
                byte[] bytes = File.ReadAllBytes(f);
                var tree = CSharpSyntaxTree.ParseText(SourceText.From(bytes, bytes.Length, Encoding.UTF8), parse, f);
                trees.Add(tree);
                rel[tree] = Path.GetRelativePath(root, f).Replace('\\', '/');
            }
            var refs = new List<MetadataReference>();
            string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
            foreach (string dll in Directory.GetFiles(runtime, "*.dll"))
            {
                string name = Path.GetFileName(dll);
                if (name == "netstandard.dll" || name == "mscorlib.dll" || name == "System.Private.CoreLib.dll" || name == "System.Private.Uri.dll"
                    || (name.StartsWith("System.", StringComparison.Ordinal) && !name.StartsWith("System.Private.", StringComparison.Ordinal) && name != "System.IO.Compression.Native.dll"))
                    refs.Add(MetadataReference.CreateFromFile(dll));
            }
            foreach (string r in new[] { "VintagestoryAPI.dll", @"Mods\VSEssentials.dll", @"Mods\VSSurvivalMod.dll", @"Lib\Newtonsoft.Json.dll", @"Lib\protobuf-net.dll", @"Lib\0Harmony.dll" })
                refs.Add(MetadataReference.CreateFromFile(Path.Combine(game, r)));
            return CSharpCompilation.Create("EarthMap", trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: true));
        }

        public static List<CompileError> Errors(CSharpCompilation c, Dictionary<SyntaxTree, string> rel, bool warningsToo = false)
        {
            return c.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error || (warningsToo && (d.Id == "CS0618" || d.Id == "CS0612" || d.Id == "CS0619")))
                .Select(d => new CompileError
                {
                    Id = d.Id,
                    At = d.Location.IsInSource ? rel[d.Location.SourceTree] + ":" + (d.Location.GetLineSpan().StartLinePosition.Line + 1) : "",
                    Message = d.GetMessage(),
                })
                .OrderBy(e => e.At, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
        }

        static string MetadataName(ITypeSymbol t)
        {
            if (t is IArrayTypeSymbol a) return MetadataName(a.ElementType) + "[]";
            if (t is INamedTypeSymbol n && n.IsGenericType && !n.IsUnboundGenericType && n.TypeArguments.Any(x => !(x is ITypeParameterSymbol)))
                return MetadataName(n.ConstructedFrom) + "[" + string.Join(",", n.TypeArguments.Select(x => "[" + MetadataName(x) + "]")) + "]";
            if (!(t is INamedTypeSymbol named)) return t.ToDisplayString();
            // the same text as Runtime.Name(Type): Namespace.Outer+Inner`1
            var parts = new List<string>();
            INamedTypeSymbol outer = named;
            for (var x = named; x != null; x = x.ContainingType) { parts.Insert(0, x.MetadataName); outer = x; }
            string ns = outer.ContainingNamespace == null || outer.ContainingNamespace.IsGlobalNamespace ? "" : outer.ContainingNamespace.ToDisplayString() + ".";
            return ns + string.Join("+", parts);
        }

        static bool IsGame(ITypeSymbol t) => t?.ContainingAssembly != null && GameAssemblies.Contains(t.ContainingAssembly.Name);

        /// <summary>typeof(T) (or typeof(T).MakeByRefType()) as a type symbol and a by-ref flag; null for anything else.</summary>
        static (ITypeSymbol type, bool byRef)? TypeOf(ExpressionSyntax e, SemanticModel m)
        {
            bool byRef = false;
            if (e is InvocationExpressionSyntax inv && inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "MakeByRefType")
            { byRef = true; e = ma.Expression; }
            if (e is TypeOfExpressionSyntax t) return (m.GetTypeInfo(t.Type).Type, byRef);
            return null;
        }

        static List<string> TypeArray(ExpressionSyntax e, SemanticModel m)
        {
            IEnumerable<ExpressionSyntax> items = e switch
            {
                ImplicitArrayCreationExpressionSyntax i => i.Initializer.Expressions,
                ArrayCreationExpressionSyntax a when a.Initializer != null => a.Initializer.Expressions,
                CollectionExpressionSyntax c => c.Elements.OfType<ExpressionElementSyntax>().Select(x => x.Expression),
                _ => null,
            };
            if (items == null) return null;
            var list = new List<string>();
            foreach (var item in items)
            {
                var t = TypeOf(item, m);
                if (t == null || t.Value.type == null) return null;
                list.Add(MetadataName(t.Value.type) + (t.Value.byRef ? "&" : ""));
            }
            return list;
        }

        static string Constant(ExpressionSyntax e, SemanticModel m) => e == null ? null : m.GetConstantValue(e) is { HasValue: true } v ? v.Value as string : null;

        /// <summary>Every lookup of a game member by name in src (AccessTools, Type.Get*, TypeByName), with file:line.</summary>
        public static List<Lookup> Lookups(CSharpCompilation c, Dictionary<SyntaxTree, string> rel, out List<string> unread)
        {
            var result = new List<Lookup>();
            unread = new List<string>();
            foreach (var tree in c.SyntaxTrees)
            {
                var m = c.GetSemanticModel(tree);
                foreach (var inv in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (!(m.GetSymbolInfo(inv).Symbol is IMethodSymbol method)) continue;
                    string owner = method.ContainingType?.ToDisplayString();
                    string at = rel[tree] + ":" + (inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    var args = inv.ArgumentList.Arguments.Select(a => a.Expression).ToList();
                    Lookup l = null;
                    if (owner == "HarmonyLib.AccessTools")
                        l = FromAccessTools(method, args, inv, m);
                    else if (owner == "System.Type" && method.Name.StartsWith("Get", StringComparison.Ordinal) && inv.Expression is MemberAccessExpressionSyntax ma)
                    {
                        l = FromType(method.Name, TypeOf(ma.Expression, m)?.type, args, m);
                        // (review 6) the BindingFlags Earth passes, replayed by the check
                        if (l != null)
                            foreach (var arg in args)
                                if (m.GetTypeInfo(arg).Type?.ToDisplayString() == "System.Reflection.BindingFlags" && m.GetConstantValue(arg) is { HasValue: true } flags)
                                    l.Flags = System.Convert.ToInt32(flags.Value);
                    }
                    else if ((owner == "System.Reflection.Assembly" && method.Name == "GetType") || (owner == "System.Type" && method.Name == "GetType" && method.IsStatic))
                    {
                        string name = Constant(args.FirstOrDefault(), m);
                        if (name != null) l = new Lookup { Kind = "type", Type = name, Assembly = "by name" };
                    }
                    if (l == null)
                    {
                        if ((owner == "HarmonyLib.AccessTools" && method.Name != "GetTypesFromAssembly" && method.Name != "AllTypes") || (owner == "System.Type" && method.Name.StartsWith("Get", StringComparison.Ordinal) && method.Name != "GetType"
                            && method.Name != "GetTypeInfo" && method.Name != "GetElementType" && method.Name != "GetGenericArguments" && method.Name != "GetInterfaces" && method.Name != "GetGenericTypeDefinition"))
                            unread.Add(at + "  " + owner + "." + method.Name + "  " + inv.ToString().Replace("\r", "").Replace("\n", " ").Substring(0, Math.Min(140, inv.ToString().Length)));
                        continue;
                    }
                    if (l.Assembly == null) continue; // not a game type: Earth's own
                    l.Via = owner.Replace("HarmonyLib.", "").Replace("System.", "") + "." + method.Name;
                    l.At = at;
                    result.Add(l);
                }
            }
            return result.OrderBy(x => x.At, StringComparer.Ordinal).ToList();
        }

        static Lookup FromAccessTools(IMethodSymbol method, List<ExpressionSyntax> args, InvocationExpressionSyntax inv, SemanticModel m)
        {
            string name = method.Name;
            if (name == "TypeByName")
            {
                string type = Constant(args.FirstOrDefault(), m);
                return type == null ? null : new Lookup { Kind = "type", Type = type, Assembly = "by name" };
            }
            ITypeSymbol on = null;
            int nameArg = 1;
            if ((name == "FieldRefAccess" || name == "StaticFieldRefAccess") && method.TypeArguments.Length == 2)
            {
                on = method.TypeArguments[0]; nameArg = 0;
                var l2 = Member("field", on, Constant(args.ElementAtOrDefault(0), m), null);
                if (l2 != null) l2.FieldType = MetadataName(method.TypeArguments[1]);
                return l2;
            }
            if (args.Count > 0) on = TypeOf(args[0], m)?.type;
            string member = Constant(args.ElementAtOrDefault(nameArg), m);
            if (on == null)
            {
                // AccessTools.Field(AccessTools.TypeByName("Vintagestory.Common.GameMain"), "ColorMaps")
                if (args.Count > 0 && args[0] is InvocationExpressionSyntax inner && m.GetSymbolInfo(inner).Symbol is IMethodSymbol im
                    && im.Name == "TypeByName" && im.ContainingType?.ToDisplayString() == "HarmonyLib.AccessTools"
                    && Constant(inner.ArgumentList.Arguments.FirstOrDefault()?.Expression, m) is string typeName && member != null)
                {
                    string kind = name.Contains("Method") ? "method" : name.Contains("Field") ? "field" : name.Contains("Property") ? "property" : null;
                    if (kind != null) return new Lookup { Kind = kind, Type = typeName, Member = member, Assembly = "by name",
                        Parameters = kind == "method" && args.Count > 2 ? TypeArray(args[2], m) : null };
                }
                return null;
            }
            switch (name)
            {
                case "Method": case "DeclaredMethod":
                    return Member("method", on, member, args.Count > 2 ? TypeArray(args[2], m) : null);
                case "Field": case "DeclaredField":
                    return Member("field", on, member, null);
                case "FieldRefAccess": case "StaticFieldRefAccess":
                {
                    var l = Member("field", on, member, null);
                    if (l != null && method.TypeArguments.Length == 1) l.FieldType = MetadataName(method.TypeArguments[0]);
                    return l;
                }
                case "Property": case "DeclaredProperty": case "PropertyGetter": case "PropertySetter": case "DeclaredPropertyGetter": case "DeclaredPropertySetter":
                    return Member("property", on, member, null);
                case "Inner":
                    return Member("nested", on, member, null);
                case "Constructor": case "DeclaredConstructor":
                    return Member("constructor", on, ".ctor", args.Count > 1 ? TypeArray(args[1], m) : new List<string>());
            }
            return null;
        }

        static Lookup FromType(string name, ITypeSymbol on, List<ExpressionSyntax> args, SemanticModel m)
        {
            if (on == null) return null;
            string member = Constant(args.FirstOrDefault(), m);
            switch (name)
            {
                case "GetMethod":
                {
                    // GetMethod(name, Type[]) / (name, flags, Type[]) / (name, flags, binder, Type[], modifiers)
                    List<string> ps = null;
                    foreach (var a in args.Skip(1)) { var t = TypeArray(a, m); if (t != null) { ps = t; break; } }
                    return Member("method", on, member, ps);
                }
                case "GetField": return Member("field", on, member, null);
                case "GetProperty": return Member("property", on, member, null);
                case "GetNestedType": return Member("nested", on, member, null);
                case "GetEvent": return Member("event", on, member, null);
                case "GetConstructor":
                {
                    List<string> ps = null;
                    foreach (var a in args) { var t = TypeArray(a, m); if (t != null) { ps = t; break; } }
                    return Member("constructor", on, ".ctor", ps ?? new List<string>());
                }
            }
            return null;
        }

        static Lookup Member(string kind, ITypeSymbol on, string member, List<string> parameters)
        {
            if (member == null) return null;
            return new Lookup
            {
                Kind = kind, Type = MetadataName(on), Member = member, Parameters = parameters,
                Assembly = IsGame(on) ? on.ContainingAssembly.Name : null,
            };
        }

        /// <summary>Every harmony.Patch(...) call in src outside PatchVanilla.cs (whose table PatchVanilla checks itself).</summary>
        public static List<DirectPatch> DirectPatches(CSharpCompilation c, Dictionary<SyntaxTree, string> rel)
        {
            var result = new List<DirectPatch>();
            foreach (var tree in c.SyntaxTrees)
            {
                if (rel[tree] == "src/Host/PatchVanilla.cs") continue;
                var m = c.GetSemanticModel(tree);
                foreach (var inv in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (!(m.GetSymbolInfo(inv).Symbol is IMethodSymbol method) || method.Name != "Patch" || method.ContainingType?.ToDisplayString() != "HarmonyLib.Harmony") continue;
                    var p = new DirectPatch { At = rel[tree] + ":" + (inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1) };
                    var args = inv.ArgumentList.Arguments;
                    var original = args[0].Expression;
                    while (original is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.CoalesceExpression)) original = b.Left;
                    if (original is InvocationExpressionSyntax oi && m.GetSymbolInfo(oi).Symbol is IMethodSymbol om && om.ContainingType?.ToDisplayString() == "HarmonyLib.AccessTools")
                    {
                        p.Original = FromAccessTools(om, oi.ArgumentList.Arguments.Select(a => a.Expression).ToList(), oi, m);
                        if (p.Original != null) p.Original.Via = "AccessTools." + om.Name;
                    }
                    if (p.Original == null || p.Original.Assembly == null) p.Dynamic = "the target is " + original.ToString().Replace("\r", "").Replace("\n", " ");
                    string[] kinds = { "original", "prefix", "postfix", "transpiler", "finalizer" };
                    for (int i = 1; i < args.Count; i++)
                    {
                        string kind = args[i].NameColon?.Name.Identifier.ValueText ?? (i < kinds.Length ? kinds[i] : "?");
                        var e = args[i].Expression;
                        if (e is ObjectCreationExpressionSyntax oc && oc.ArgumentList?.Arguments.Count >= 2)
                        {
                            var t = TypeOf(oc.ArgumentList.Arguments[0].Expression, m)?.type;
                            string name = Constant(oc.ArgumentList.Arguments[1].Expression, m);
                            p.Patches[kind] = t == null || name == null ? "?" + e : MetadataName(t) + "." + name;
                        }
                        else p.Patches[kind] = "?" + e;
                    }
                    result.Add(p);
                }
            }
            return result.OrderBy(x => x.At, StringComparer.Ordinal).ToList();
        }
    }
}
