using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DepGraph
{
    /// <summary>
    /// Every use of a saved rules number, and of every value computed only from them (plan 5.2: a text search cannot see
    /// RulesFacts, WeatherRules' booleans or the model's OneBlockStreams).
    /// <para>Saved numbers: the int fields of the saved params type with a ProtoMember number (less the config's plain
    /// quantities). A value is <b>derived</b> when its expression has only saved numbers, derived values and constants as
    /// leaves (through comparisons, logic, arithmetic, ?:, casts, constant patterns, Math.Min/Max, calls of methods that
    /// return a derived value, creations of a facts type). A field, property, local or parameter is derived once any
    /// assignment, initializer, argument or return gives it a derived value; that is followed until nothing changes. A
    /// symbol that also takes other values is marked mixed. Members of the config's facts types are derived by
    /// declaration.</para>
    /// <para>Not followed: values through collections, tuples, ref/out, lambdas' returns, reflection and serialisation.</para>
    /// </summary>
    sealed class RulesFlow
    {
        static readonly SymbolEqualityComparer Eq = SymbolEqualityComparer.Default;
        static readonly HashSet<string> None = new HashSet<string>();

        readonly CSharpCompilation compilation;
        readonly Config config;
        readonly Dictionary<SyntaxTree, string> relPath;
        readonly Dictionary<ISymbol, string> seeds = new Dictionary<ISymbol, string>(Eq);
        readonly Dictionary<ISymbol, int> seedNumbers = new Dictionary<ISymbol, int>(Eq);
        readonly HashSet<INamedTypeSymbol> factTypes = new HashSet<INamedTypeSymbol>(Eq);
        readonly Dictionary<ISymbol, HashSet<string>> derived = new Dictionary<ISymbol, HashSet<string>>(Eq);
        readonly Dictionary<ISymbol, int> otherValues = new Dictionary<ISymbol, int>(Eq);
        readonly Dictionary<SyntaxTree, SemanticModel> models = new Dictionary<SyntaxTree, SemanticModel>();

        struct Sink { public ISymbol Symbol; public ExpressionSyntax Value; public List<ExpressionSyntax> Conditions; }

        /// <summary>Symbols that also take values that are not rules values or constants (review 2: tracked apart from the
        /// dependency itself).</summary>
        readonly HashSet<ISymbol> mixed = new HashSet<ISymbol>(Eq);

        public RulesFlow(CSharpCompilation compilation, Config config, string root, Dictionary<SyntaxTree, string> relPath)
        {
            this.compilation = compilation; this.config = config; this.relPath = relPath;
        }

        SemanticModel Model(SyntaxTree tree)
        {
            if (!models.TryGetValue(tree, out var m)) models[tree] = m = compilation.GetSemanticModel(tree);
            return m;
        }

        public void Run(Result result)
        {
            var saved = compilation.GetTypeByMetadataName(config.SavedParamsType)
                ?? throw new InvalidOperationException("The saved params type " + config.SavedParamsType + " is not in the sources.");
            foreach (var field in saved.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.Type.SpecialType != SpecialType.System_Int32 || field.IsStatic || field.IsConst) continue;
                var proto = field.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "ProtoMemberAttribute");
                if (proto == null || config.NotRulesNumbers.Contains(field.Name)) continue;
                seeds[field] = field.Name;
                seedNumbers[field] = proto.ConstructorArguments.Length > 0 && proto.ConstructorArguments[0].Value is int n ? n : 0;
            }

            var factFiles = new HashSet<string>(config.FactFiles, StringComparer.OrdinalIgnoreCase);
            var factFilesSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!factFiles.Contains(relPath[tree])) continue;
                factFilesSeen.Add(relPath[tree]);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
                    if (Model(tree).GetDeclaredSymbol(declaration) is INamedTypeSymbol t) factTypes.Add(t);
            }
            // a moved or deleted facts file would otherwise drop its types from the facts without a word
            var missingFactFiles = factFiles.Where(f => !factFilesSeen.Contains(f)).OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (missingFactFiles.Count > 0)
                throw new InvalidOperationException("factFiles names files that are not in the sources: " + string.Join(", ", missingFactFiles));

            var sinks = new List<Sink>();
            foreach (var tree in compilation.SyntaxTrees) CollectSinks(tree, sinks);

            // to a fixed point: a sink becomes derived when a value given to it is
            bool changed = true;
            int rounds = 0;
            while (changed && rounds++ < 50)
            {
                changed = false;
                foreach (var sink in sinks)
                {
                    var roots = SinkDeps(sink, out bool pure);
                    if (roots.Count == 0) continue;
                    // (review 2) a boolean or an enum (a gate, a kind) depends on the rules when any operand does; a number
                    // only when all its operands are rules values or constants: a height computed from a rules number and
                    // the data is data, and taking it in would count every read of every column field (measured: 18,099
                    // reads in 272 files, led by Column.Top and GeoPos.Lat)
                    if (!pure && !Gate(TypeOf(sink.Symbol))) continue;
                    if (seeds.ContainsKey(sink.Symbol)) continue;
                    if (!derived.TryGetValue(sink.Symbol, out var set)) { derived[sink.Symbol] = set = new HashSet<string>(); changed = true; }
                    int before = set.Count;
                    set.UnionWith(roots);
                    if (set.Count != before) changed = true;
                    LinkRecordProperty(sink.Symbol, set, ref changed);
                }
            }
            // mixed: a tracked symbol that also takes a value with an operand that is neither a rules value nor a constant
            for (int pass = 0; pass < 3; pass++)
                foreach (var sink in sinks)
                {
                    if (!IsTracked(sink.Symbol)) continue;
                    SinkDeps(sink, out bool pure);
                    if (!pure && mixed.Add(sink.Symbol)) otherValues[sink.Symbol] = otherValues.TryGetValue(sink.Symbol, out int n) ? n + 1 : 1;
                }

            foreach (var tree in compilation.SyntaxTrees) CollectUses(tree, result);
            result.RulesUses = result.RulesUses.OrderBy(u => u.File, StringComparer.Ordinal).ThenBy(u => u.Line).ThenBy(u => u.Symbol, StringComparer.Ordinal).ToList();

            foreach (var seed in seeds.OrderBy(s => s.Value, StringComparer.Ordinal))
            {
                var uses = result.RulesUses.Where(u => u.Roots.Contains(seed.Value)).ToList();
                var reads = uses.Where(u => u.Access != "write" && u.Access != "nameof").ToList();
                result.RulesNumbers.Add(new RulesNumber
                {
                    Name = seed.Value, ProtoMember = seedNumbers[seed.Key],
                    Group = seed.Value.Contains("Rules") || seed.Value.Contains("Version") ? "named" : "other",
                    SavedReads = reads.Count(u => u.Kind == "saved"),
                    DerivedReads = reads.Count(u => u.Kind != "saved"),
                    Writes = uses.Count(u => u.Kind == "saved" && u.Access != "read" && u.Access != "nameof"),
                    ReadingTypes = reads.Select(u => u.Type).Distinct().Count(),
                    ReadingFiles = reads.Select(u => u.File).Distinct().Count(),
                });
            }
        }

        // a positional record's parameter and its property are one value
        void LinkRecordProperty(ISymbol symbol, HashSet<string> roots, ref bool changed)
        {
            if (!(symbol is IParameterSymbol p) || !(p.ContainingSymbol is IMethodSymbol ctor) || ctor.MethodKind != MethodKind.Constructor) return;
            foreach (var property in ctor.ContainingType.GetMembers(p.Name).OfType<IPropertySymbol>())
            {
                if (!property.DeclaringSyntaxReferences.Any(r => p.DeclaringSyntaxReferences.Any(q => q.Span == r.Span && q.SyntaxTree == r.SyntaxTree))) continue;
                if (!derived.TryGetValue(property, out var set)) { derived[property] = set = new HashSet<string>(); changed = true; }
                int before = set.Count; set.UnionWith(roots); if (set.Count != before) changed = true;
            }
        }

        bool IsFactMember(ISymbol s)
        {
            if (s == null) return false;
            if (s is IParameterSymbol p) return p.ContainingSymbol?.ContainingType != null && factTypes.Contains(p.ContainingSymbol.ContainingType.OriginalDefinition);
            if (s is ILocalSymbol) return false;
            return s.ContainingType != null && factTypes.Contains(s.ContainingType.OriginalDefinition)
                && (s is IFieldSymbol f ? !f.IsConst : s is IPropertySymbol || s is IMethodSymbol m && m.MethodKind == MethodKind.Ordinary);
        }

        bool IsTracked(ISymbol s) => s != null && (seeds.ContainsKey(s) || derived.ContainsKey(s) || IsFactMember(s));

        bool Roots(ISymbol s, out HashSet<string> roots)
        {
            roots = null;
            if (s == null) return false;
            if (seeds.TryGetValue(s, out string name)) { roots = new HashSet<string> { name }; return true; }
            bool fact = IsFactMember(s);
            if (derived.TryGetValue(s, out var set)) { roots = set; return true; }
            if (fact) { roots = new HashSet<string> { "?" + (s is IParameterSymbol p ? p.ContainingSymbol.ContainingType.Name : s.ContainingType.Name) }; return true; }
            return false;
        }

        static ISymbol Canonical(ISymbol s)
        {
            if (s is IMethodSymbol m) return (m.ReducedFrom ?? m).OriginalDefinition;
            return s?.OriginalDefinition;
        }

        // ------------------------------------------------------------------------------------------------ sinks

        void CollectSinks(SyntaxTree tree, List<Sink> sinks)
        {
            var model = Model(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax a when a.IsKind(SyntaxKind.SimpleAssignmentExpression):
                    {
                        var target = model.GetSymbolInfo(a.Left).Symbol;
                        Add(sinks, target, a.Right);
                        // a property's setter receives the value as its parameter "value" (TerrainModel.GenFixRules' setter
                        // puts it into TerrainRules.GenFix)
                        if (target is IPropertySymbol property && property.SetMethod is IMethodSymbol setter && setter.Parameters.Length == 1
                            && setter.DeclaringSyntaxReferences.Length > 0)
                            Add(sinks, setter.Parameters[0], a.Right);
                        break;
                    }
                    case VariableDeclaratorSyntax v when v.Initializer != null:
                        Add(sinks, model.GetDeclaredSymbol(v), v.Initializer.Value); break;
                    case PropertyDeclarationSyntax p:
                        if (p.Initializer != null) Add(sinks, model.GetDeclaredSymbol(p), p.Initializer.Value);
                        if (p.ExpressionBody != null) Add(sinks, model.GetDeclaredSymbol(p), p.ExpressionBody.Expression);
                        break;
                    case AccessorDeclarationSyntax accessor when accessor.IsKind(SyntaxKind.GetAccessorDeclaration) && accessor.ExpressionBody != null:
                        Add(sinks, (model.GetDeclaredSymbol(accessor) as IMethodSymbol)?.AssociatedSymbol, accessor.ExpressionBody.Expression); break;
                    case MethodDeclarationSyntax m when m.ExpressionBody != null:
                        Add(sinks, model.GetDeclaredSymbol(m), m.ExpressionBody.Expression); break;
                    case LocalFunctionStatementSyntax f when f.ExpressionBody != null:
                        Add(sinks, model.GetDeclaredSymbol(f), f.ExpressionBody.Expression); break;
                    case ReturnStatementSyntax r when r.Expression != null:
                        Add(sinks, Returning(model, r), r.Expression, r); break;
                    case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.None):
                        if (model.GetOperation(argument) is IArgumentOperation operation && operation.Parameter != null && !operation.Parameter.IsParams)
                            Add(sinks, operation.Parameter, argument.Expression);
                        break;
                }
            }
        }

        void Add(List<Sink> sinks, ISymbol symbol, ExpressionSyntax value, SyntaxNode at = null)
        {
            symbol = Canonical(symbol);
            if (symbol == null || value == null) return;
            if (!(symbol is IFieldSymbol || symbol is IPropertySymbol || symbol is ILocalSymbol || symbol is IParameterSymbol || symbol is IMethodSymbol)) return;
            // a field or property of a plain data struct (TerrainModel.Column, GeoPos, a query's Hit) is one slot of many
            // values: a rules-decided write there is counted where it is written (its operands are read), but it does not
            // make every read of the field anywhere a rules read
            if ((symbol is IFieldSymbol || symbol is IPropertySymbol) && !symbol.IsStatic && symbol.ContainingType is INamedTypeSymbol owner
                && owner.IsValueType && !factTypes.Contains(owner.OriginalDefinition)) return;
            // only scalars and the rules-facts types carry a dependency (see Deps)
            var type = TypeOf(symbol);
            if (!Carries(type)) return;
            // a boolean is also decided by the conditions it is set under (review 2's guard returns)
            var conditions = type.SpecialType == SpecialType.System_Boolean ? Conditions(at ?? value) : null;
            sinks.Add(new Sink { Symbol = symbol, Value = value, Conditions = conditions });
        }

        HashSet<string> SinkDeps(Sink sink, out bool pure)
        {
            var model = Model(sink.Value.SyntaxTree);
            var roots = new HashSet<string>(Deps(sink.Value, model, out pure));
            if (sink.Conditions != null)
                foreach (var c in sink.Conditions) roots.UnionWith(Deps(c, model, out _));
            return roots;
        }

        /// <summary>The method, local function or property a return statement returns from; null inside a lambda.</summary>
        static ISymbol Returning(SemanticModel model, SyntaxNode node)
        {
            for (var n = node.Parent; n != null; n = n.Parent)
            {
                switch (n)
                {
                    case AnonymousFunctionExpressionSyntax _: return null;
                    case LocalFunctionStatementSyntax f: return model.GetDeclaredSymbol(f);
                    case AccessorDeclarationSyntax a:
                        return a.IsKind(SyntaxKind.GetAccessorDeclaration) ? (model.GetDeclaredSymbol(a) as IMethodSymbol)?.AssociatedSymbol : null;
                    case MethodDeclarationSyntax m: return model.GetDeclaredSymbol(m);
                    case MemberDeclarationSyntax _: return null;
                }
            }
            return null;
        }

        // ------------------------------------------------------------------------------------------------ derived values

        /// <summary>
        /// (review 2) The saved numbers a value depends on: an expression depends on the rules when ANY operand does (a rules
        /// fact and a null check, `Facts.X(rules) &amp;&amp; o != null`, depend on the rules), through operators, conditions,
        /// casts, patterns, switch expressions, calls of the game's or the runtime's methods (their arguments and receiver),
        /// and calls of Earth's own methods whose results depend (their returns are sinks). Only values of scalar types
        /// (bool, numbers, enums, chars) and of the rules-facts types carry the dependency: an object built from a rules
        /// number (a RiverNetwork from its options) does not, or every read of the model would count. <paramref name="pure"/>
        /// is false when an operand is neither a rules value nor a constant: the symbol it flows into is then "mixed".
        /// </summary>
        HashSet<string> Deps(ExpressionSyntax e, SemanticModel model, out bool pure)
        {
            pure = true;
            if (e == null) return None;
            if (model.GetConstantValue(e).HasValue) return None;
            if (e is AnonymousFunctionExpressionSyntax) { pure = false; return None; }
            var type = model.GetTypeInfo(e).Type;
            if (!Carries(type)) { pure = false; return None; }
            switch (e)
            {
                case IdentifierNameSyntax _:
                case MemberAccessExpressionSyntax _:
                case MemberBindingExpressionSyntax _:
                {
                    var symbol = Canonical(model.GetSymbolInfo(e).Symbol);
                    var acc = new HashSet<string>();
                    if (symbol != null && !(symbol is IMethodSymbol) && Roots(symbol, out var found)) { acc.UnionWith(found); pure = !mixed.Contains(symbol); }
                    else pure = false;
                    // a rules value's member (rules.GenFix) depends on it too
                    if (e is MemberAccessExpressionSyntax ma && !(model.GetSymbolInfo(ma.Expression).Symbol is ITypeSymbol) && !(model.GetSymbolInfo(ma.Expression).Symbol is INamespaceSymbol))
                        acc.UnionWith(Deps(ma.Expression, model, out _));
                    return acc;
                }
                case InvocationExpressionSyntax invocation:
                {
                    var method = Canonical(model.GetSymbolInfo(invocation).Symbol) as IMethodSymbol;
                    var acc = new HashSet<string>();
                    if (method == null) { pure = false; return None; }
                    if (Eq.Equals(method.ContainingAssembly, compilation.Assembly))
                    {
                        // Earth's own method: its returns are sinks, so its own dependency says it (arguments flow into its parameters)
                        if (Roots(method, out var own)) { acc.UnionWith(own); pure = !mixed.Contains(method); }
                        else pure = false;
                        return acc;
                    }
                    bool all = true;
                    foreach (var argument in invocation.ArgumentList.Arguments) { acc.UnionWith(Deps(argument.Expression, model, out bool p)); all &= p; }
                    if (invocation.Expression is MemberAccessExpressionSyntax receiver && !(model.GetSymbolInfo(receiver.Expression).Symbol is ITypeSymbol))
                    { acc.UnionWith(Deps(receiver.Expression, model, out bool p)); all &= p; }
                    pure = all;
                    return acc;
                }
                case BaseObjectCreationExpressionSyntax creation:
                {
                    var created = type as INamedTypeSymbol;
                    var acc = new HashSet<string>();
                    bool all = true;
                    if (creation.ArgumentList != null)
                        foreach (var argument in creation.ArgumentList.Arguments) { acc.UnionWith(Deps(argument.Expression, model, out bool p)); all &= p; }
                    if (creation.Initializer != null)
                        foreach (var item in creation.Initializer.Expressions.OfType<AssignmentExpressionSyntax>()) { acc.UnionWith(Deps(item.Right, model, out bool p)); all &= p; }
                    if (acc.Count == 0 && created != null && factTypes.Contains(created.OriginalDefinition)) acc.Add("?" + created.Name);
                    pure = all;
                    return acc;
                }
                case ThisExpressionSyntax _:
                case BaseExpressionSyntax _:
                    pure = false; return None;
            }
            // any other expression: the union of the expressions under it (operators, ?:, casts, patterns, switch arms, ...)
            var union = new HashSet<string>();
            bool every = true, any = false;
            foreach (var child in ChildExpressions(e))
            {
                any = true;
                union.UnionWith(Deps(child, model, out bool p));
                every &= p;
            }
            pure = any && every;
            return union;
        }

        /// <summary>The nearest expressions under a node, through patterns, arms and argument lists, not into lambdas.</summary>
        static IEnumerable<ExpressionSyntax> ChildExpressions(SyntaxNode node)
        {
            foreach (var child in node.ChildNodes())
            {
                if (child is AnonymousFunctionExpressionSyntax) continue;
                if (child is ExpressionSyntax x) { if (!(x is TypeSyntax) || x is IdentifierNameSyntax || x is MemberAccessExpressionSyntax) yield return x; continue; }
                foreach (var deeper in ChildExpressions(child)) yield return deeper;
            }
        }

        /// <summary>Whether a value of this type carries a rules dependency: scalars (bool, numbers, enums, chars, their
        /// nullables) and the rules-facts types.</summary>
        bool Carries(ITypeSymbol t)
        {
            if (t == null) return false;
            if (t is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) return Carries(n.TypeArguments[0]);
            if (t.TypeKind == TypeKind.Enum) return true;
            switch (t.SpecialType)
            {
                case SpecialType.System_Boolean: case SpecialType.System_Char:
                case SpecialType.System_SByte: case SpecialType.System_Byte: case SpecialType.System_Int16: case SpecialType.System_UInt16:
                case SpecialType.System_Int32: case SpecialType.System_UInt32: case SpecialType.System_Int64: case SpecialType.System_UInt64:
                case SpecialType.System_Single: case SpecialType.System_Double: case SpecialType.System_Decimal:
                    return true;
            }
            return t is INamedTypeSymbol named && factTypes.Contains(named.OriginalDefinition);
        }

        /// <summary>A boolean or an enum (or their nullables), or a rules-facts type: what any-operand dependency flows into.</summary>
        bool Gate(ITypeSymbol t)
        {
            if (t == null) return false;
            if (t is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) return Gate(n.TypeArguments[0]);
            return t.SpecialType == SpecialType.System_Boolean || t.TypeKind == TypeKind.Enum || (t is INamedTypeSymbol named && factTypes.Contains(named.OriginalDefinition));
        }

        static ITypeSymbol TypeOf(ISymbol s) => s switch
        {
            IFieldSymbol f => f.Type,
            IPropertySymbol p => p.Type,
            ILocalSymbol l => l.Type,
            IParameterSymbol p => p.Type,
            IMethodSymbol m => m.ReturnType,
            _ => null,
        };

        /// <summary>
        /// (review 2) The conditions a boolean sink is decided under, inside its own member: the if statements around it and
        /// the earlier if statements of the member that return (a guard: `if (rules &gt;= 2) return true; return false;`),
        /// the condition of ?: around it, the left side of &amp;&amp; and || around it, loop and switch conditions.
        /// </summary>
        static List<ExpressionSyntax> Conditions(SyntaxNode sink)
        {
            var list = new List<ExpressionSyntax>();
            SyntaxNode child = sink;
            for (var n = sink.Parent; n != null; child = n, n = n.Parent)
            {
                switch (n)
                {
                    case AnonymousFunctionExpressionSyntax _: case LocalFunctionStatementSyntax _: case MemberDeclarationSyntax _: case AccessorDeclarationSyntax _:
                        if (sink is ReturnStatementSyntax)
                        {
                            // (second review, new finding 2) only this body's own guards: the scan does not go into local
                            // functions or lambdas inside it, whose returns are not this body's
                            var scope = n;
                            bool Own(SyntaxNode x) => x == scope || !(x is AnonymousFunctionExpressionSyntax || x is LocalFunctionStatementSyntax);
                            foreach (var guard in n.DescendantNodes(Own).OfType<IfStatementSyntax>())
                                if (guard.Span.End <= sink.SpanStart && guard.DescendantNodes(Own).Any(d => d is ReturnStatementSyntax || d is ThrowStatementSyntax))
                                    list.Add(guard.Condition);
                        }
                        return list;
                    case IfStatementSyntax i when child != i.Condition: list.Add(i.Condition); break;
                    case ConditionalExpressionSyntax c when child != c.Condition: list.Add(c.Condition); break;
                    case BinaryExpressionSyntax b when (b.IsKind(SyntaxKind.LogicalAndExpression) || b.IsKind(SyntaxKind.LogicalOrExpression)) && child == b.Right: list.Add(b.Left); break;
                    case WhileStatementSyntax w when child != w.Condition: list.Add(w.Condition); break;
                    case DoStatementSyntax d when child != d.Condition: list.Add(d.Condition); break;
                    case ForStatementSyntax f when f.Condition != null && child != f.Condition: list.Add(f.Condition); break;
                    case SwitchStatementSyntax s when child != s.Expression: list.Add(s.Expression); break;
                    case SwitchExpressionSyntax s when child != s.GoverningExpression: list.Add(s.GoverningExpression); break;
                }
            }
            return list;
        }

        // ------------------------------------------------------------------------------------------------ uses

        void CollectUses(SyntaxTree tree, Result result)
        {
            var model = Model(tree);
            string file = relPath[tree];
            foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (name.Parent is NameColonSyntax || name.Parent is NameEqualsSyntax) continue;
                var symbol = Canonical(model.GetSymbolInfo(name).Symbol);
                if (symbol == null || !Roots(symbol, out var roots)) continue;

                int access = Analyzer.AccessOf(name);
                bool inNameof = name.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "nameof" && model.GetConstantValue(i).HasValue);
                var list = roots.Where(r => r[0] != '?').OrderBy(r => r, StringComparer.Ordinal).ToList();
                if (list.Count == 0) list = roots.OrderBy(r => r, StringComparer.Ordinal).ToList();

                var member = name.Ancestors().FirstOrDefault(n => n is BaseMethodDeclarationSyntax || n is BasePropertyDeclarationSyntax
                    || (n is VariableDeclaratorSyntax v && v.Parent?.Parent is BaseFieldDeclarationSyntax));
                var type = name.Ancestors().OfType<BaseTypeDeclarationSyntax>().LastOrDefault();
                var typeSymbol = type == null ? null : model.GetDeclaredSymbol(type) as INamedTypeSymbol;

                result.RulesUses.Add(new RulesUse
                {
                    Symbol = Describe(symbol),
                    Kind = seeds.ContainsKey(symbol) ? "saved" : IsFactMember(symbol) ? "fact" : "derived",
                    Access = inNameof ? "nameof" : access == 0 ? "read" : access == 1 ? "write" : "readwrite",
                    Roots = list,
                    File = file,
                    Line = name.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    Type = typeSymbol == null ? "" : Analyzer.Name(Analyzer.Top(typeSymbol)),
                    Member = member == null ? "" : (model.GetDeclaredSymbol(member)?.Name ?? ""),
                    Mixed = otherValues.ContainsKey(symbol) && !seeds.ContainsKey(symbol),
                });
            }
        }

        static string Describe(ISymbol s)
        {
            switch (s)
            {
                case IParameterSymbol p: return Analyzer.Name(p.ContainingSymbol.ContainingType) + "." + p.ContainingSymbol.Name + "(" + p.Name + ")";
                case ILocalSymbol l: return (l.ContainingType == null ? "" : Analyzer.Name(l.ContainingType) + ".") + l.ContainingSymbol?.Name + ":" + l.Name;
                default: return (s.ContainingType == null ? "" : Analyzer.Name(s.ContainingType) + ".") + s.Name;
            }
        }
    }
}
