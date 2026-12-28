using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DepGraph
{
    /// <summary>
    /// Earth's sources compiled as EarthMap.csproj compiles them (the same files, language version and references), and the
    /// semantic model read for: the type graph (top-level types, partial parts and nested types merged), its cycles, type
    /// sizes, every use of a saved rules number (<see cref="RulesFlow"/>) and members nothing refers to.
    /// <para>An edge A -> B means: some expression, type name, attribute, base type or operator in A's declarations binds
    /// to B, to a member of B, or has B (or a generic, array or tuple of B) as its type. Comments, strings and nameof's
    /// text do not count; nameof's operand does (it binds).</para>
    /// </summary>
    public sealed class Analyzer
    {
        static readonly SymbolEqualityComparer Eq = SymbolEqualityComparer.Default;

        readonly Options options;
        Config config;
        string root;
        CSharpCompilation compilation;
        readonly Dictionary<SyntaxTree, string> relPath = new Dictionary<SyntaxTree, string>();
        readonly HashSet<string> runtimeAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>What refers to a source symbol: reads and writes from outside its own declaration.</summary>
        sealed class Refs { public int Reads, Writes; }

        sealed class TreeResult
        {
            /// <summary>Per edge: its uses, how many of them read a constant (a const field or an enum member), its first place.</summary>
            public Dictionary<(INamedTypeSymbol from, INamedTypeSymbol to), (int count, int consts, string at)> Edges = new Dictionary<(INamedTypeSymbol, INamedTypeSymbol), (int, int, string)>(new PairComparer());
            public Dictionary<INamedTypeSymbol, HashSet<string>> External = new Dictionary<INamedTypeSymbol, HashSet<string>>(Eq);
            public Dictionary<ISymbol, Refs> Refs = new Dictionary<ISymbol, Refs>(Eq);
            public Dictionary<INamedTypeSymbol, int> Lines = new Dictionary<INamedTypeSymbol, int>(Eq);
            public Dictionary<INamedTypeSymbol, int> NestedLines = new Dictionary<INamedTypeSymbol, int>(Eq);
            /// <summary>Per top-level type, the identifiers in its declarations (for the name-based comparison graph).</summary>
            public Dictionary<INamedTypeSymbol, HashSet<string>> Identifiers = new Dictionary<INamedTypeSymbol, HashSet<string>>(Eq);
            public HashSet<string> StringWords = new HashSet<string>();
        }

        sealed class PairComparer : IEqualityComparer<(INamedTypeSymbol from, INamedTypeSymbol to)>
        {
            public bool Equals((INamedTypeSymbol from, INamedTypeSymbol to) a, (INamedTypeSymbol from, INamedTypeSymbol to) b) => Eq.Equals(a.from, b.from) && Eq.Equals(a.to, b.to);
            public int GetHashCode((INamedTypeSymbol from, INamedTypeSymbol to) a) => Eq.GetHashCode(a.from) * 31 + Eq.GetHashCode(a.to);
        }

        public Analyzer(Options options) { this.options = options; }

        public static Result Run(Options options) => new Analyzer(options).Run();

        public Result Run()
        {
            root = Path.GetFullPath(options.Root);
            string configPath = options.ConfigPath ?? Path.Combine(AppContext.BaseDirectory, "depgraph.config.json");
            config = JsonSerializer.Deserialize<Config>(File.ReadAllText(configPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            var result = new Result();
            Compile(result);

            var trees = compilation.SyntaxTrees.ToArray();
            var perTree = new TreeResult[trees.Length];
            System.Threading.Tasks.Parallel.For(0, trees.Length, i => perTree[i] = WalkTree(trees[i]));

            // merged in the trees' order (sorted by path), so the output does not depend on the threads
            var edges = new Dictionary<(INamedTypeSymbol from, INamedTypeSymbol to), (int count, int consts, string at)>(new PairComparer());
            var external = new Dictionary<INamedTypeSymbol, HashSet<string>>(Eq);
            var refs = new Dictionary<ISymbol, Refs>(Eq);
            var lines = new Dictionary<INamedTypeSymbol, int>(Eq);
            var nested = new Dictionary<INamedTypeSymbol, int>(Eq);
            var identifiers = new Dictionary<INamedTypeSymbol, HashSet<string>>(Eq);
            var stringWords = new HashSet<string>();
            foreach (var t in perTree)
            {
                foreach (var e in t.Edges)
                    edges[e.Key] = edges.TryGetValue(e.Key, out var old) ? (old.count + e.Value.count, old.consts + e.Value.consts, old.at) : e.Value;
                foreach (var e in t.External) { if (!external.TryGetValue(e.Key, out var set)) external[e.Key] = set = new HashSet<string>(); set.UnionWith(e.Value); }
                foreach (var e in t.Refs) { if (!refs.TryGetValue(e.Key, out var r)) refs[e.Key] = r = new Refs(); r.Reads += e.Value.Reads; r.Writes += e.Value.Writes; }
                foreach (var e in t.Lines) lines[e.Key] = lines.TryGetValue(e.Key, out int n) ? n + e.Value : e.Value;
                foreach (var e in t.NestedLines) nested[e.Key] = nested.TryGetValue(e.Key, out int n) ? n + e.Value : e.Value;
                foreach (var e in t.Identifiers) { if (!identifiers.TryGetValue(e.Key, out var set)) identifiers[e.Key] = set = new HashSet<string>(); set.UnionWith(e.Value); }
                stringWords.UnionWith(t.StringWords);
            }

            BuildGraph(result, edges, external, lines, nested);
            Compare(result, edges, identifiers);
            new RulesFlow(compilation, config, root, relPath).Run(result);
            ReportMembers(result, refs, stringWords);
            return result;
        }

        // ------------------------------------------------------------------------------------------------ compilation

        void Compile(Result result)
        {
            var files = new List<string>();
            foreach (string s in config.Sources)
                files.AddRange(Directory.GetFiles(Path.Combine(root, s), "*.cs", SearchOption.AllDirectories));
            files.Sort((a, b) => string.CompareOrdinal(Rel(a), Rel(b)));

            var parse = new CSharpParseOptions(LanguageVersion.CSharp12, DocumentationMode.None);
            var trees = new List<SyntaxTree>();
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                foreach (string f in files)
                {
                    byte[] bytes = File.ReadAllBytes(f);
                    sha.AppendData(Encoding.UTF8.GetBytes(Rel(f) + "\n"));
                    sha.AppendData(bytes);
                    var text = SourceText.From(bytes, bytes.Length, Encoding.UTF8, canBeEmbedded: false);
                    var tree = CSharpSyntaxTree.ParseText(text, parse, f);
                    trees.Add(tree);
                    relPath[tree] = Rel(f);
                    // (gate G3, round 3, Codex) the sources are parsed without preprocessor symbols, so code under #if would be
                    // measured as the parser's default branch, not as the Release build compiles it. Earth has no #if today;
                    // every #if and #elif is reported, and DepGraphTests fails on any (strict until one is needed, then parse
                    // with the Release build's symbols)
                    foreach (var d in tree.GetRoot().DescendantTrivia().Where(t => t.IsKind(SyntaxKind.IfDirectiveTrivia) || t.IsKind(SyntaxKind.ElifDirectiveTrivia)))
                        result.ConditionalDirectives.Add(Rel(f) + ":" + (d.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + " " + d.ToString().Trim());
                    result.All.FileLines += text.Lines.Count - (text.Length > 0 && text[text.Length - 1] == '\n' ? 1 : 0);
                }
                result.SourceHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            }
            result.All.Files = files.Count;

            string runtime = options.RuntimeDir ?? HighestRuntime();
            string game = options.GamePath;
            var references = new List<MetadataReference>();
            foreach (string dll in Directory.GetFiles(runtime, "*.dll"))
            {
                string name = Path.GetFileName(dll);
                bool take = name == "netstandard.dll" || name == "mscorlib.dll" || name == "System.Private.CoreLib.dll" || name == "System.Private.Uri.dll"
                    || (name.StartsWith("System.", StringComparison.Ordinal) && !name.StartsWith("System.Private.", StringComparison.Ordinal) && name != "System.IO.Compression.Native.dll");
                if (!take) continue;
                references.Add(MetadataReference.CreateFromFile(dll));
                runtimeAssemblies.Add(Path.GetFileNameWithoutExtension(dll));
            }
            foreach (string rel in new[] { "VintagestoryAPI.dll", @"Mods\VSEssentials.dll", @"Mods\VSSurvivalMod.dll", @"Lib\Newtonsoft.Json.dll", @"Lib\protobuf-net.dll", @"Lib\0Harmony.dll" })
            {
                string dll = Path.Combine(game, rel);
                if (!File.Exists(dll)) throw new FileNotFoundException("The game's " + rel + " was not found (pass --game <folder>): " + dll);
                references.Add(MetadataReference.CreateFromFile(dll));
            }

            compilation = CSharpCompilation.Create("EarthMap", trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable, concurrentBuild: true));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
                throw new InvalidOperationException("The sources do not compile here, so the graph would not be the compiler's (" + errors.Count + " errors); the first:\n  "
                    + string.Join("\n  ", errors.Take(5).Select(e => e.ToString())));

            result.Compiler = "Roslyn " + typeof(CSharpCompilation).Assembly.GetName().Version + ", C# 12, .NET runtime " + Path.GetFileName(runtime);
            result.Game = GameVersion(game);
            result.Commit = Git("rev-parse HEAD");
        }

        static string HighestRuntime()
        {
            // the folder of the running runtime is ...\shared\Microsoft.NETCore.App\<version>
            string shared = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), ".."));
            string best = null; Version bestVersion = null;
            foreach (string d in Directory.GetDirectories(shared, "10.*"))
                if (Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) && (bestVersion == null || v > bestVersion)) { bestVersion = v; best = d; }
            if (best == null) throw new DirectoryNotFoundException("Earth compiles against the game's .NET 10 runtime, and none was found in " + shared + " (pass --runtime <folder>).");
            return best;
        }

        static string GameVersion(string game)
        {
            try
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(game, "VintagestoryAPI.dll"));
                return (info.ProductVersion ?? info.FileVersion ?? "?") + " (" + game + ")";
            }
            catch { return game; }
        }

        string Git(string arguments)
        {
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", arguments)
                { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
                string s = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                return p.ExitCode == 0 ? s : "unknown";
            }
            catch { return "unknown"; }
        }

        string Rel(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        // ------------------------------------------------------------------------------------------------ the walk

        internal static INamedTypeSymbol Top(INamedTypeSymbol t)
        {
            t = t.OriginalDefinition;
            while (t.ContainingType != null) t = t.ContainingType.OriginalDefinition;
            return t;
        }

        bool IsSource(ISymbol s) => s != null && Eq.Equals(s.ContainingAssembly, compilation.Assembly);

        TreeResult WalkTree(SyntaxTree tree)
        {
            var r = new TreeResult();
            var model = compilation.GetSemanticModel(tree);
            string file = relPath[tree];
            var rootNode = tree.GetRoot();
            var topDeclarations = rootNode.DescendantNodes(n => n is CompilationUnitSyntax || n is BaseNamespaceDeclarationSyntax)
                .Where(n => n is BaseTypeDeclarationSyntax || n is DelegateDeclarationSyntax);

            foreach (var declaration in topDeclarations)
            {
                if (model.GetDeclaredSymbol(declaration) == null) continue;

                // (review 5) every named type is its own node, nested ones too: the owner of a node is the innermost type
                // declaration around it, so A <-> A.B stays a cycle. A type's lines are its declarations' (nested ones
                // included); its nested types' lines are noted so that each line counts once in the totals.
                var types = new Stack<(int end, INamedTypeSymbol symbol)>();
                // the member a node is inside: a stack of (end of span, symbol), since the nodes come in document order
                var members = new Stack<(int end, ISymbol symbol)>();
                foreach (var node in declaration.DescendantNodesAndSelf())
                {
                    while (types.Count > 0 && node.SpanStart >= types.Peek().end) types.Pop();
                    if ((node is BaseTypeDeclarationSyntax || node is DelegateDeclarationSyntax) && model.GetDeclaredSymbol(node) is INamedTypeSymbol declaredType)
                    {
                        declaredType = (INamedTypeSymbol)declaredType.OriginalDefinition;
                        var full = tree.GetLineSpan(node.FullSpan);
                        int lineCount = full.EndLinePosition.Line - full.StartLinePosition.Line + (full.EndLinePosition.Character > 0 ? 1 : 0);
                        r.Lines[declaredType] = r.Lines.TryGetValue(declaredType, out int n0) ? n0 + lineCount : lineCount;
                        if (types.Count > 0) r.NestedLines[types.Peek().symbol] = r.NestedLines.TryGetValue(types.Peek().symbol, out int n1) ? n1 + lineCount : lineCount;
                        types.Push((node.Span.End, declaredType));
                    }
                    if (types.Count == 0) continue;
                    var owner = types.Peek().symbol;

                    while (members.Count > 0 && node.SpanStart >= members.Peek().end) members.Pop();
                    ISymbol declared = DeclaredMember(model, node);
                    if (declared != null) members.Push((node.Span.End, declared.OriginalDefinition));
                    ISymbol inside = members.Count > 0 ? members.Peek().symbol : null;

                    void Type(ITypeSymbol t) => AddType(r, owner, t, node, file);
                    void Use(ISymbol s, int access) => UseSymbol(r, owner, inside, s, access, node, file);

                    switch (node)
                    {
                        case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression):
                            foreach (Match m in Words.Matches(lit.Token.ValueText)) r.StringWords.Add(m.Value);
                            break;
                        case InterpolatedStringTextSyntax text:
                            foreach (Match m in Words.Matches(text.TextToken.ValueText)) r.StringWords.Add(m.Value);
                            break;
                    }

                    // (phase 2, gate G3) a type name that only qualifies one of its own members or nested types (the TerrainModel
                    // in TerrainModel.Column, the TerrainColumns in TerrainColumns.WaterSea) is not a use of that type: the
                    // member's use is counted, to the member's own type. So a using alias, which spells the same thing without the
                    // qualifier, changes no edge.
                    if (node is SimpleNameSyntax qualifier && QualifierOnly(model, qualifier)) continue;
                    if (node is ExpressionSyntax e)
                    {
                        // a member access, an invocation and a qualified name bind to what their last name binds to: once
                        bool named = e is MemberAccessExpressionSyntax || e is InvocationExpressionSyntax || e is QualifiedNameSyntax
                            || e is AliasQualifiedNameSyntax || e is MemberBindingExpressionSyntax || e is ConditionalAccessExpressionSyntax;
                        if (!named)
                        {
                            var info = model.GetSymbolInfo(e);
                            Use(info.Symbol ?? (info.CandidateSymbols.Length > 0 ? info.CandidateSymbols[0] : null), e is SimpleNameSyntax name ? AccessOf(name) : Read);
                        }
                        var typeInfo = model.GetTypeInfo(e);
                        Type(typeInfo.Type);
                        if (!Eq.Equals(typeInfo.Type, typeInfo.ConvertedType)) Type(typeInfo.ConvertedType);
                        var conversion = model.GetConversion(e);
                        if (conversion.MethodSymbol != null) Use(conversion.MethodSymbol, Read);
                        if (e is AwaitExpressionSyntax await) Use(model.GetAwaitExpressionInfo(await).GetAwaiterMethod, Read);
                    }
                    else if (node is AttributeSyntax || node is ConstructorInitializerSyntax || node is PrimaryConstructorBaseTypeSyntax
                        || node is SelectOrGroupClauseSyntax || node is OrderingSyntax)
                    {
                        Use(model.GetSymbolInfo(node).Symbol, Read);
                    }
                    else if (node is QueryClauseSyntax query)
                    {
                        var info = model.GetQueryClauseInfo(query);
                        Use(info.CastInfo.Symbol, Read);
                        Use(info.OperationInfo.Symbol, Read);
                    }
                    else if (node is CommonForEachStatementSyntax each)
                    {
                        var info = model.GetForEachStatementInfo(each);
                        Use(info.GetEnumeratorMethod, Read); Use(info.MoveNextMethod, Read); Use(info.CurrentProperty, Read); Use(info.DisposeMethod, Read);
                        Type(info.ElementType);
                    }
                }

                // the identifiers outside comments and strings, for the name-based graph the Fable review measured (comparison only)
                var top = Top((INamedTypeSymbol)model.GetDeclaredSymbol(declaration));
                if (!r.Identifiers.TryGetValue(top, out var words)) r.Identifiers[top] = words = new HashSet<string>();
                foreach (var token in declaration.DescendantTokens())
                    if (token.IsKind(SyntaxKind.IdentifierToken)) words.Add(token.ValueText);
            }
            return r;
        }

        /// <summary>True when the name binds to a type and only qualifies a member or nested type of that same type:
        /// <c>A</c> in <c>A.B</c>, and <c>B</c> in <c>A.B.C</c> when <c>C</c> belongs to <c>B</c>.</summary>
        internal static bool QualifierOnly(SemanticModel model, SimpleNameSyntax name)
        {
            if (!(model.GetSymbolInfo(name).Symbol is INamedTypeSymbol type)) return false;
            SyntaxNode n = name;
            if (n.Parent is QualifiedNameSyntax q && q.Right == n) n = q;
            else if (n.Parent is MemberAccessExpressionSyntax m && m.Name == n) n = m;
            SimpleNameSyntax right;
            if (n.Parent is QualifiedNameSyntax q2 && q2.Left == n) right = q2.Right;
            else if (n.Parent is MemberAccessExpressionSyntax m2 && m2.Expression == n) right = m2.Name;
            else return false;
            var member = model.GetSymbolInfo(right).Symbol;
            return member?.ContainingType != null && Eq.Equals(member.ContainingType.OriginalDefinition, type.OriginalDefinition);
        }

        const int Read = 0, Write = 1, ReadWrite = 2;

        /// <summary>Whether a name is read, only assigned, or both (compound assignment, ++, ref).</summary>
        internal static int AccessOf(SimpleNameSyntax name)
        {
            ExpressionSyntax e = name;
            if (e.Parent is MemberAccessExpressionSyntax ma && ma.Name == name) e = ma;
            switch (e.Parent)
            {
                case AssignmentExpressionSyntax a when a.Left == e:
                    return a.IsKind(SyntaxKind.SimpleAssignmentExpression) ? Write : ReadWrite;
                case ArgumentSyntax arg when arg.RefKindKeyword.IsKind(SyntaxKind.OutKeyword): return Write;
                case ArgumentSyntax arg when arg.RefKindKeyword.IsKind(SyntaxKind.RefKeyword): return ReadWrite;
                case PrefixUnaryExpressionSyntax u when u.IsKind(SyntaxKind.PreIncrementExpression) || u.IsKind(SyntaxKind.PreDecrementExpression): return ReadWrite;
                case PostfixUnaryExpressionSyntax u when u.IsKind(SyntaxKind.PostIncrementExpression) || u.IsKind(SyntaxKind.PostDecrementExpression): return ReadWrite;
            }
            return Read;
        }

        /// <summary>The member a declaration node declares (methods, properties, fields, events, nested types), else null.</summary>
        static ISymbol DeclaredMember(SemanticModel model, SyntaxNode node)
        {
            switch (node)
            {
                case BaseMethodDeclarationSyntax _:
                case BasePropertyDeclarationSyntax _:
                case BaseTypeDeclarationSyntax _:
                case DelegateDeclarationSyntax _:
                case EnumMemberDeclarationSyntax _:
                    return model.GetDeclaredSymbol(node);
                case VariableDeclaratorSyntax v when v.Parent?.Parent is BaseFieldDeclarationSyntax:
                    return model.GetDeclaredSymbol(v);
            }
            return null;
        }

        void AddType(TreeResult r, INamedTypeSymbol owner, ITypeSymbol t, SyntaxNode at, string file, bool constant = false)
        {
            switch (t)
            {
                case null: return;
                case IArrayTypeSymbol a: AddType(r, owner, a.ElementType, at, file); return;
                case IPointerTypeSymbol p: AddType(r, owner, p.PointedAtType, at, file); return;
                case INamedTypeSymbol n:
                    for (var c = n; c != null; c = c.ContainingType)
                        foreach (var argument in c.TypeArguments)
                            if (!(argument is ITypeParameterSymbol)) AddType(r, owner, argument, at, file);
                    var assembly = n.ContainingAssembly;
                    if (assembly == null) return;
                    if (Eq.Equals(assembly, compilation.Assembly))
                    {
                        if (n.IsAnonymousType || n.IsImplicitlyDeclared || n.TypeKind == TypeKind.Error) return;
                        var to = (INamedTypeSymbol)n.OriginalDefinition;
                        if (Eq.Equals(to, owner)) return;
                        var key = (owner, to);
                        int c = constant ? 1 : 0;
                        if (r.Edges.TryGetValue(key, out var old)) r.Edges[key] = (old.count + 1, old.consts + c, old.at);
                        else r.Edges[key] = (1, c, file + ":" + (at.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
                    }
                    else if (!runtimeAssemblies.Contains(assembly.Name))
                    {
                        if (!r.External.TryGetValue(owner, out var set)) r.External[owner] = set = new HashSet<string>();
                        set.Add(assembly.Name);
                    }
                    return;
            }
        }

        void UseSymbol(TreeResult r, INamedTypeSymbol owner, ISymbol inside, ISymbol s, int access, SyntaxNode at, string file)
        {
            if (s == null) return;
            if (s is IMethodSymbol method)
            {
                method = method.ReducedFrom ?? method;
                foreach (var argument in method.TypeArguments) if (!(argument is ITypeParameterSymbol)) AddType(r, owner, argument, at, file);
                if (method.MethodKind == MethodKind.LocalFunction || method.MethodKind == MethodKind.AnonymousFunction) return;
                s = method.OriginalDefinition;
            }
            else s = s.OriginalDefinition;

            switch (s.Kind)
            {
                case SymbolKind.NamedType: AddType(r, owner, (INamedTypeSymbol)s, at, file); break;
                case SymbolKind.Field:
                    AddType(r, owner, s.ContainingType, at, file, ((IFieldSymbol)s).IsConst); break;
                case SymbolKind.Method: case SymbolKind.Property: case SymbolKind.Event:
                    AddType(r, owner, s.ContainingType, at, file); break;
                default: return;
            }
            if (!IsSource(s)) return;
            // a reference from inside the symbol's own declaration (recursion, a type's own members) keeps nothing alive
            if (inside != null && (Eq.Equals(inside, s) || (s.Kind == SymbolKind.NamedType && Contains((INamedTypeSymbol)s, inside)))) return;
            if (s.Kind == SymbolKind.NamedType && Contains((INamedTypeSymbol)s, owner) && inside == null) return;
            if (!r.Refs.TryGetValue(s, out var refs)) r.Refs[s] = refs = new Refs();
            if (access != Write) refs.Reads++;
            if (access != Read) refs.Writes++;
        }

        static bool Contains(INamedTypeSymbol type, ISymbol inside)
        {
            for (var c = inside is INamedTypeSymbol t ? t : inside.ContainingType; c != null; c = c.ContainingType)
                if (Eq.Equals(c.OriginalDefinition, type)) return true;
            return false;
        }

        // ------------------------------------------------------------------------------------------------ the graph

        void BuildGraph(Result result, Dictionary<(INamedTypeSymbol from, INamedTypeSymbol to), (int count, int consts, string at)> edges,
            Dictionary<INamedTypeSymbol, HashSet<string>> external, Dictionary<INamedTypeSymbol, int> lines, Dictionary<INamedTypeSymbol, int> nestedLines)
        {
            string core = config.CoreFolder.TrimEnd('/') + "/";
            // (phase 2) the wall by folder name: src/Core/... and src/<Mechanic>/Core/... are compiled without the game
            bool IsCoreFile(string f) => f.StartsWith(core, StringComparison.Ordinal)
                || (config.CoreSegment != null && f.Split('/').SkipLast(1).Contains(config.CoreSegment, StringComparer.Ordinal));
            // (review 5) every named type, nested ones included, is a node
            var all = new List<INamedTypeSymbol>();
            void Add(INamedTypeSymbol t) { all.Add(t); foreach (var n in t.GetTypeMembers()) Add(n); }
            void Collect(INamespaceSymbol ns)
            {
                foreach (var t in ns.GetTypeMembers()) Add(t);
                foreach (var child in ns.GetNamespaceMembers()) Collect(child);
            }
            Collect(compilation.Assembly.GlobalNamespace);
            all = all.Where(t => t.DeclaringSyntaxReferences.Length > 0).OrderBy(t => Name(t), StringComparer.Ordinal).ToList();

            var index = new Dictionary<INamedTypeSymbol, int>(Eq);
            var nodes = new List<TypeNode>();
            foreach (var t in all)
            {
                var files = t.DeclaringSyntaxReferences.Select(d => relPath[d.SyntaxTree]).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
                int inCore = files.Count(IsCoreFile);
                int full = lines.TryGetValue(t, out int n) ? n : 0;
                var node = new TypeNode
                {
                    Name = Name(t),
                    Outer = t.ContainingType == null ? null : Name(t.ContainingType),
                    Layer = inCore == files.Count ? "core" : inCore == 0 ? "adapter" : "mixed",
                    Kind = t.IsRecord ? (t.TypeKind == TypeKind.Struct ? "record struct" : "record") : t.TypeKind.ToString().ToLowerInvariant(),
                    Access = t.DeclaredAccessibility.ToString().ToLowerInvariant(),
                    Lines = full,
                    OwnLines = full - (nestedLines.TryGetValue(t, out int m) ? m : 0),
                    Files = files,
                };
                CountMembers(t, node);
                node.MemberNames = t.GetMembers().Where(s => !s.IsImplicitlyDeclared && s.CanBeReferencedByName && s is not INamedTypeSymbol)
                    .Select(s => s.Name).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
                if (external.TryGetValue(t, out var set)) node.External = set.OrderBy(s => s, StringComparer.Ordinal).ToList();
                index[t] = nodes.Count;
                nodes.Add(node);
            }

            // (review 3) Core's rules hold for every type with any declaration in Core, a mixed partial included
            bool HasCore(TypeNode x) => x.Layer != "adapter";
            var adjacency = nodes.Select(_ => new List<int>()).ToArray();
            foreach (var e in edges.OrderBy(e => Name(e.Key.from), StringComparer.Ordinal).ThenBy(e => Name(e.Key.to), StringComparer.Ordinal))
            {
                if (!index.TryGetValue(e.Key.from, out int from) || !index.TryGetValue(e.Key.to, out int to))
                    throw new InvalidOperationException("An edge between types the tool did not list: " + Name(e.Key.from) + " (" + e.Key.from.TypeKind + ") -> "
                        + Name(e.Key.to) + " (" + e.Key.to.TypeKind + ", anonymous " + e.Key.to.IsAnonymousType + ") at " + e.Value.at);
                adjacency[from].Add(to);
                nodes[from].Out++; nodes[to].In++;
                result.Edges.Add(new Edge { From = nodes[from].Name, To = nodes[to].Name, Count = e.Value.count, Constants = e.Value.consts, At = e.Value.at });
                if (HasCore(nodes[from]) && nodes[to].Layer != "core") result.CoreToAdapterEdges++;
            }

            int id = 0;
            foreach (var component in Scc.Find(adjacency).Where(c => c.Count > 1).OrderByDescending(c => c.Sum(i => nodes[i].OwnLines)))
            {
                id++;
                var layers = component.Select(i => nodes[i].Layer).Distinct().ToList();
                var c = new Component
                {
                    Id = id, Size = component.Count, Lines = component.Sum(i => nodes[i].OwnLines),
                    Layer = layers.Count == 1 ? layers[0] : "mixed",
                    Types = component.OrderByDescending(i => nodes[i].OwnLines).ThenBy(i => nodes[i].Name, StringComparer.Ordinal).Select(i => nodes[i].Name).ToList(),
                };
                foreach (int i in component) nodes[i].Component = id;
                result.Components.Add(c);
            }

            result.Types = nodes;
            Fill(result.All, nodes, result.Components, result.Edges.Count);
            var coreNodes = nodes.Where(HasCore).ToList();
            var adapterNodes = nodes.Where(x => !HasCore(x)).ToList();
            var coreOf = nodes.ToDictionary(x => x.Name, HasCore);
            Fill(result.Core, coreNodes, result.Components.Where(c => c.Layer != "adapter").ToList(), result.Edges.Count(e => coreOf[e.From] && coreOf[e.To]));
            Fill(result.Adapter, adapterNodes, result.Components.Where(c => c.Layer == "adapter").ToList(), result.Edges.Count(e => !coreOf[e.From] && !coreOf[e.To]));
            result.Core.Files = relPath.Values.Count(IsCoreFile);
            result.Adapter.Files = result.All.Files - result.Core.Files;
            result.CoreTypesUsingGame = coreNodes.Count(x => x.External.Any(IsGame));
            result.MixedTypes = nodes.Where(x => x.Layer == "mixed").Select(x => x.Name).ToList();
        }

        /// <summary>
        /// (review 5) Two graphs beside the real one, only to say where the numbers come from: the same compiler edges with
        /// nested types folded into their outermost type (the tool's first version), and a name-based graph over top-level
        /// types (an edge wherever a type's declarations hold another top-level type's simple name as an identifier, as the
        /// Fable review's scratch script drew them; comments and strings excluded).
        /// </summary>
        void Compare(Result result, Dictionary<(INamedTypeSymbol from, INamedTypeSymbol to), (int count, int consts, string at)> edges,
            Dictionary<INamedTypeSymbol, HashSet<string>> identifiers)
        {
            var topNodes = result.Types.Where(t => t.Outer == null).ToList();
            var tops = topNodes.Select(t => t.Name).ToList();
            var topIndex = tops.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);
            var layer = topNodes.ToDictionary(t => t.Name, t => t.Layer);
            var lines = topNodes.ToDictionary(t => t.Name, t => t.Lines);

            // each layer's own subgraph (edges between its types only), as the Fable review measured Core and the adapters
            (int size, int lines) Largest(List<int>[] adj, Func<int, bool> inLayer, Func<int, int> linesOf)
            {
                var sub = adj.Select((a, i) => inLayer(i) ? a.Where(inLayer).ToList() : new List<int>()).ToArray();
                var best = Scc.Find(sub).Where(c => c.Count > 1 && inLayer(c[0])).OrderByDescending(c => c.Count).FirstOrDefault();
                return best == null ? (0, 0) : (best.Count, best.Sum(linesOf));
            }
            GraphNumbers Measure(string name, List<int>[] adj)
            {
                var g = new GraphNumbers { Graph = name, Nodes = tops.Count, Edges = adj.Sum(a => a.Count) };
                (g.CoreLargestCycle, g.CoreLargestCycleLines) = Largest(adj, i => layer[tops[i]] != "adapter", i => lines[tops[i]]);
                (g.AdapterLargestCycle, g.AdapterLargestCycleLines) = Largest(adj, i => layer[tops[i]] == "adapter", i => lines[tops[i]]);
                g.MixedLargestCycle = Scc.Find(adj).Where(c => c.Count > 1).Select(c => c.Count).DefaultIfEmpty(0).Max();
                return g;
            }

            var folded = tops.Select(_ => new HashSet<int>()).ToArray();
            foreach (var e in edges.Keys)
            {
                int a = topIndex[Name(Top(e.from))], b = topIndex[Name(Top(e.to))];
                if (a != b) folded[a].Add(b);
            }
            result.Comparison.Add(Measure("compiler edges, nested types folded into their outer type (this tool's first version)", folded.Select(s => s.ToList()).ToArray()));

            var bySimple = new Dictionary<string, List<int>>();
            var topSymbols = new Dictionary<string, INamedTypeSymbol>();
            foreach (var t in identifiers.Keys) topSymbols[Name(t)] = t;
            for (int i = 0; i < tops.Count; i++)
            {
                if (!topSymbols.TryGetValue(tops[i], out var sym)) continue;
                if (!bySimple.TryGetValue(sym.Name, out var list)) bySimple[sym.Name] = list = new List<int>();
                list.Add(i);
            }
            var named = tops.Select(_ => new HashSet<int>()).ToArray();
            for (int i = 0; i < tops.Count; i++)
            {
                if (!topSymbols.TryGetValue(tops[i], out var sym) || !identifiers.TryGetValue(sym, out var words)) continue;
                foreach (string w in words)
                    if (bySimple.TryGetValue(w, out var targets))
                        foreach (int j in targets) if (j != i) named[i].Add(j);
            }
            result.Comparison.Add(Measure("name-based edges over top-level types", named.Select(s => s.ToList()).ToArray()));

            // file groups: every file's top-level types one node, files sharing a partial type one node (the Fable review's
            // "each file's top-level types, partial classes merged"), name-based edges between the groups
            var files = topNodes.SelectMany(t => t.Files).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
            var parent = files.ToDictionary(f => f, f => f);
            string Find(string f) { while (parent[f] != f) f = parent[f] = parent[parent[f]]; return f; }
            foreach (var t in topNodes) for (int i = 1; i < t.Files.Count; i++) { string a = Find(t.Files[0]), b = Find(t.Files[i]); if (a != b) parent[b] = a; }
            var groups = files.Select(Find).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToList();
            var groupIndex = groups.Select((g, i) => (g, i)).ToDictionary(x => x.g, x => x.i);
            var groupOf = topNodes.ToDictionary(t => t.Name, t => groupIndex[Find(t.Files[0])]);
            var gAdj = groups.Select(_ => new HashSet<int>()).ToArray();
            for (int i = 0; i < tops.Count; i++)
                foreach (int j in named[i]) if (groupOf[tops[i]] != groupOf[tops[j]]) gAdj[groupOf[tops[i]]].Add(groupOf[tops[j]]);
            var gLayer = new string[groups.Count]; var gLines = new int[groups.Count];
            foreach (var t in topNodes)
            {
                int g = groupOf[t.Name];
                gLayer[g] = gLayer[g] == null || gLayer[g] == t.Layer ? t.Layer : "mixed";
                gLines[g] += t.Lines;
            }
            var fg = new GraphNumbers { Graph = "name-based edges over file groups (the Fable review's scratch script)", Nodes = groups.Count, Edges = gAdj.Sum(a => a.Count) };
            var gList = gAdj.Select(a => a.ToList()).ToArray();
            (fg.CoreLargestCycle, fg.CoreLargestCycleLines) = Largest(gList, i => gLayer[i] != "adapter", i => gLines[i]);
            (fg.AdapterLargestCycle, fg.AdapterLargestCycleLines) = Largest(gList, i => gLayer[i] == "adapter", i => gLines[i]);
            fg.MixedLargestCycle = Scc.Find(gList).Where(c => c.Count > 1).Select(c => c.Count).DefaultIfEmpty(0).Max();
            result.Comparison.Add(fg);
        }

        internal static bool IsGame(string assembly) => assembly.StartsWith("Vintagestory", StringComparison.OrdinalIgnoreCase) || assembly.StartsWith("VS", StringComparison.Ordinal);

        void Fill(Totals totals, List<TypeNode> nodes, List<Component> components, int edgeCount)
        {
            totals.Types = nodes.Count;
            totals.TypeLines = nodes.Sum(n => n.OwnLines);
            totals.Edges = edgeCount;
            totals.Components = components.Count;
            totals.CyclicTypes = components.Sum(c => c.Size);
            var largest = components.OrderByDescending(c => c.Size).FirstOrDefault();
            totals.LargestComponent = largest?.Size ?? 0;
            totals.LargestComponentLines = largest?.Lines ?? 0;
            totals.BigTypes = nodes.Count(n => n.Lines > config.BigTypeLines);
        }

        static void CountMembers(INamedTypeSymbol t, TypeNode node)
        {
            foreach (var m in t.GetMembers())
            {
                if (m is INamedTypeSymbol) { node.NestedTypes++; continue; }
                if (m.IsImplicitlyDeclared) continue;
                if (m is IMethodSymbol method && method.AssociatedSymbol != null) continue;
                node.Members++;
            }
        }

        internal static string Name(ISymbol s) => s.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

        // ------------------------------------------------------------------------------------------------ unused members

        static readonly Regex Words = new Regex("[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

        void ReportMembers(Result result, Dictionary<ISymbol, Refs> refs, HashSet<string> stringWords)
        {
            var testWords = new HashSet<string>();
            foreach (string folder in config.NameUseFolders)
            {
                string dir = Path.Combine(root, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".cs" && ext != ".py" && ext != ".ps1" && ext != ".sh") continue;
                    string rel = Rel(f);
                    if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.StartsWith("tools/DepGraph/", StringComparison.Ordinal) || rel.StartsWith("tests/DepGraphTests/", StringComparison.Ordinal)) continue;
                    if (new FileInfo(f).Length > 4_000_000) continue;
                    foreach (Match m in Words.Matches(File.ReadAllText(f))) testWords.Add(m.Value);
                }
            }
            var contractWords = new HashSet<string>();
            foreach (string doc in config.ContractDocs)
            {
                string path = Path.Combine(root, doc);
                if (File.Exists(path)) foreach (Match m in Words.Matches(File.ReadAllText(path))) contractWords.Add(m.Value);
            }

            void Visit(INamedTypeSymbol type)
            {
                var implemented = new HashSet<ISymbol>(Eq);
                foreach (var face in type.AllInterfaces)
                    foreach (var member in face.GetMembers())
                    {
                        var implementation = type.FindImplementationForInterfaceMember(member);
                        if (implementation != null) implemented.Add(implementation.OriginalDefinition);
                    }

                foreach (var m in type.GetMembers())
                {
                    if (m is INamedTypeSymbol nested)
                    {
                        Visit(nested);
                        if (nested.TypeKind != TypeKind.Enum || true) Consider(nested, "type");
                        continue;
                    }
                    if (m.IsImplicitlyDeclared || m.IsOverride || implemented.Contains(m)) continue;
                    if (type.TypeKind == TypeKind.Enum) continue;
                    switch (m)
                    {
                        case IMethodSymbol method:
                            if (method.MethodKind != MethodKind.Ordinary || method.ExplicitInterfaceImplementations.Length > 0) continue;
                            Consider(m, "method"); break;
                        case IFieldSymbol field:
                            Consider(m, field.IsConst ? "const" : "field"); break;
                        case IPropertySymbol property:
                            if (property.IsIndexer || property.ExplicitInterfaceImplementations.Length > 0) continue;
                            Consider(m, "property"); break;
                        case IEventSymbol _:
                            Consider(m, "event"); break;
                    }
                }
            }

            void Consider(ISymbol m, string kind)
            {
                refs.TryGetValue(m, out var r);
                int reads = r?.Reads ?? 0, writes = r?.Writes ?? 0;
                // a type is alive while any member of it is named from outside; that shows as a read of the type's name or of a member
                if (kind == "type" && (reads > 0 || AnyMemberReferenced((INamedTypeSymbol)m, refs))) return;
                if (reads > 0) return;
                string state = writes > 0 ? "write-only" : "unused";
                if (state == "write-only" && kind == "event") return;

                string access = EffectiveAccess(m);
                string bucket;
                if (m.GetAttributes().Length > 0) bucket = "attributed";
                else if (stringWords.Contains(m.Name)) bucket = "named-in-string";
                else if (contractWords.Contains(m.Name)) bucket = "contract";
                else if (access == "public") bucket = "public";
                else if (access != "private" && testWords.Contains(m.Name)) bucket = "tests-only";
                else bucket = "internal";

                var location = m.Locations.FirstOrDefault(l => l.IsInSource);
                result.Members.Add(new MemberReport
                {
                    Symbol = Name(m.ContainingType) + "." + m.Name, Kind = kind, Access = access, State = state, Bucket = bucket,
                    At = location == null ? "" : relPath[location.SourceTree] + ":" + (location.GetLineSpan().StartLinePosition.Line + 1),
                });
            }

            var tops = new List<INamedTypeSymbol>();
            void Collect(INamespaceSymbol ns)
            {
                foreach (var t in ns.GetTypeMembers()) tops.Add(t);
                foreach (var child in ns.GetNamespaceMembers()) Collect(child);
            }
            Collect(compilation.Assembly.GlobalNamespace);
            foreach (var t in tops.OrderBy(t => Name(t), StringComparer.Ordinal)) Visit(t);
            result.Members = result.Members.OrderBy(m => m.Bucket, StringComparer.Ordinal).ThenBy(m => m.At, StringComparer.Ordinal).ThenBy(m => m.Symbol, StringComparer.Ordinal).ToList();

            // top-level types nothing else names: found by the game through their base type (mod systems, blocks) or dead
            foreach (var node in result.Types.Where(n => n.In == 0))
                result.UnreferencedTypes.Add(node.Name);
            var baseOf = tops.ToDictionary(t => Name(t), t => t.BaseType == null || t.BaseType.SpecialType == SpecialType.System_Object || t.BaseType.SpecialType == SpecialType.System_ValueType ? "" : t.BaseType.Name);
            result.UnreferencedTypes = result.UnreferencedTypes.Select(n => baseOf.TryGetValue(n, out string b) && b != "" ? n + " : " + b : n).ToList();
        }

        static bool AnyMemberReferenced(INamedTypeSymbol type, Dictionary<ISymbol, Refs> refs)
        {
            foreach (var m in type.GetMembers())
            {
                if (refs.ContainsKey(m)) return true;
                if (m is INamedTypeSymbol nested && AnyMemberReferenced(nested, refs)) return true;
            }
            return false;
        }

        static string EffectiveAccess(ISymbol s)
        {
            bool isPublic = true;
            for (var c = s; c != null && c.Kind != SymbolKind.Namespace; c = c.ContainingSymbol)
            {
                switch (c.DeclaredAccessibility)
                {
                    case Accessibility.Private: return "private";
                    case Accessibility.Public: case Accessibility.Protected: case Accessibility.ProtectedOrInternal: break;
                    default: isPublic = false; break;
                }
            }
            return isPublic ? "public" : "internal";
        }
    }
}
