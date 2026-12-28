using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DepGraph
{
    /// <summary>
    /// SU-0013 phase 2: Earth's target structure as data, checked against the compiled graph.
    /// <para>The target is <c>docs/architecture/target.md</c>. Its fenced blocks are read here: <c>layers</c> (lowest first,
    /// each game-free or game), <c>placement</c> (which type goes to which layer and mechanic folder, by type name),
    /// <c>explained</c> (every edge to a higher layer that exists today, by its exact pair of types, with its uses and the
    /// step that removes it), <c>uses</c> (for each mechanic folder, the other folders its types may use), <c>cycles</c>
    /// (every dependency cycle across folders that would remain without the explained edges, by one type in it),
    /// <c>legacy</c> (files that sit in another mechanic's folder today) and <c>contracts</c> (the types other mods hold on
    /// to, from <c>docs/REFLECTION-SURFACE.md</c>).</para>
    /// <para>Every list is exact: a line that no longer matches anything is a problem, so the lists can only shrink with the
    /// work, and a new edge, a new cross-folder use or a new cycle is a problem until someone writes a line for it (a
    /// ruler change, D78 point 7). From the target and the graph it makes <c>docs/architecture/type-layers.tsv</c> (one
    /// row per type; moving a file does not change it).</para>
    /// </summary>
    public static class Layers
    {
        public const string TargetPath = "docs/architecture/target.md";
        public const string TablePath = "docs/architecture/type-layers.tsv";
        /// <summary>The folder every mechanic may use without listing it.</summary>
        public const string SharedFolder = "src/Kernel";
        /// <summary>The step whose explained edges must be constants only (the compiler copies a constant into its reader, so
        /// moving it to a lower type cannot change the program).</summary>
        public const string ConstantsStep = "C0";
        static readonly Regex FolderShape = new Regex("^src/[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);
        /// <summary>Today's layout, which the restructure empties: files directly in src, and src/Core with its folders.
        /// A file anywhere else must be in a mechanic folder (gate G3, second round, condition A).</summary>
        public const string TodayRoot = "src", TodayCore = "src/Core";
        /// <summary>Whether a file is in today's layout (not yet moved).</summary>
        public static bool InToday(string file) { string f = Folder(file); return f == TodayRoot || Under(f, TodayCore); }

        /// <summary>The source files in today's layout. The ratchet records them; a file there that is not on the record (new,
        /// or renamed inside today's layout) fails, since a new file goes to its mechanic folder.</summary>
        public static SortedSet<string> TodayFiles(Result graph) =>
            new SortedSet<string>(graph.Types.SelectMany(t => t.Files).Where(InToday), StringComparer.Ordinal);

        public sealed class Layer { public string Name; public bool GameFree; public int Rank; public int Line; }
        public sealed class Rule { public string Layer, Folder, Pattern; public Regex Match; public bool Exact; public int Line, Uses; }
        public sealed class Explanation { public string From, To, Step, Why; public int MaxUses, Line; public bool Used; }
        public sealed class FolderUses { public string Folder; public HashSet<string> May = new HashSet<string>(StringComparer.Ordinal); public HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal); public int Line; }
        /// <summary>A cycle across folders that stays for now: its exact members (gate G3 round 2, Codex 2: an anchor alone let
        /// a different cycle pass), the step that breaks it, why.</summary>
        public sealed class CycleLine { public SortedSet<string> Members; public string Step, Why; public int Line; public bool Used; }
        public sealed class LegacyFile { public string Path, Why; public int Line; public bool Used; }
        /// <summary>A contract type, or (<see cref="Not"/>, written <c>-Type</c>) a type the contract list's text names that
        /// is not one (a member of the same name, say), so the completeness check does not ask for it.</summary>
        public sealed class Contract { public string Type, Rows, Readers; public int Line; public bool Not; }

        public sealed class Target
        {
            public string Namespace = "";
            public List<Layer> Layers = new List<Layer>();
            public List<Rule> Rules = new List<Rule>();
            public List<Explanation> Explained = new List<Explanation>();
            public List<FolderUses> Uses = new List<FolderUses>();
            public List<CycleLine> Cycles = new List<CycleLine>();
            public List<LegacyFile> Legacy = new List<LegacyFile>();
            public List<Contract> Contracts = new List<Contract>();
            public List<string> Problems = new List<string>();
        }

        public sealed class Placement
        {
            public string Type, Outer, Kind, Layer, Mechanic, Folder, Side, Contract, Rule;
            public int Rank;
            /// <summary>Today's folders of its files (not in the table: they change with every move).</summary>
            public List<string> Folders = new List<string>();
            public bool InPlace;
        }

        public sealed class Violation { public string From, To, FromLayer, ToLayer, At, Step; public int Count, Constants; }

        public sealed class Check
        {
            public List<Placement> Placements = new List<Placement>();
            public List<Violation> Violations = new List<Violation>();
            /// <summary>Anything that breaks the target or a list that is no longer exact. Each fails the test.</summary>
            public List<string> Problems = new List<string>();
            public int Unexplained => Violations.Count(v => v.Step == null);
            /// <summary>The uses (places in the code) of all layer violations together.</summary>
            public int ViolationUses => Violations.Sum(v => v.Count);
            /// <summary>Top-level types whose files are not all in their target folder (or a folder under it).</summary>
            public int Misplaced;
            /// <summary>Edges between types of different mechanic folders, the shared kernel left out.</summary>
            public int CrossMechanicEdges;
            /// <summary>Types in dependency cycles that span more than one mechanic folder. Removing edges can only shrink
            /// it (a cycle cut in two keeps at most its types), unlike a count of such cycles.</summary>
            public int TypesInCrossFolderCycles;
            /// <summary>The cycles across folders that remain when every layer violation is taken away: the ones the
            /// <c>cycles</c> block must list.</summary>
            public List<List<string>> ResidualCycles = new List<List<string>>();
            /// <summary>Violations with nested types folded into their outermost type, as distinct pairs.</summary>
            public int ViolationPairsFolded;
            public string Table;
        }

        // ------------------------------------------------------------------------------------------------ reading

        static IEnumerable<(string[] words, int line)> Block(string[] lines, string name, List<string> problems, bool required = true)
        {
            int start = Array.FindIndex(lines, l => l.Trim() == "```" + name);
            if (start < 0) { if (required) problems.Add($"{TargetPath}: no ```{name} block"); yield break; }
            for (int i = start + 1; i < lines.Length; i++)
            {
                if (lines[i].Trim().StartsWith("```", StringComparison.Ordinal)) yield break;
                string text = lines[i];
                int hash = text.IndexOf('#');
                if (hash >= 0) text = text.Substring(0, hash);
                var words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 0) yield return (words, i + 1);
            }
        }

        /// <summary>A placement pattern: full name without the namespace; <c>*</c> stands for any run of characters other
        /// than a dot, so a pattern never reaches into nested types (they follow their outer type unless named).</summary>
        static Regex TypePattern(string ns, string pattern) =>
            new Regex("^" + Regex.Escape(ns + pattern).Replace("\\*", "[^.]*") + "$", RegexOptions.CultureInvariant);

        public static Target Read(string path)
        {
            var t = new Target();
            if (!File.Exists(path)) { t.Problems.Add("missing " + path); return t; }
            var lines = File.ReadAllLines(path);

            foreach (var (w, line) in Block(lines, "layers", t.Problems))
            {
                if (w.Length < 2 || (w[1] != "game-free" && w[1] != "game")) { t.Problems.Add($"{TargetPath}:{line}: a layer is '<name> game-free|game'"); continue; }
                if (t.Layers.Any(l => l.Name == w[0])) { t.Problems.Add($"{TargetPath}:{line}: layer {w[0]} twice"); continue; }
                t.Layers.Add(new Layer { Name = w[0], GameFree = w[1] == "game-free", Rank = t.Layers.Count, Line = line });
            }
            // the wall: every game-free layer below every game layer
            for (int i = 1; i < t.Layers.Count; i++)
                if (t.Layers[i].GameFree && !t.Layers[i - 1].GameFree)
                    t.Problems.Add($"{TargetPath}:{t.Layers[i].Line}: game-free layer {t.Layers[i].Name} above a game layer (the wall is one line)");

            foreach (var (w, line) in Block(lines, "placement", t.Problems))
            {
                if (w[0] == "namespace" && w.Length == 2) { t.Namespace = w[1].TrimEnd('.') + "."; continue; }
                if (w.Length < 3) { t.Problems.Add($"{TargetPath}:{line}: a placement is '<layer> <folder> <type> [<type> ...]'"); continue; }
                if (!t.Layers.Any(l => l.Name == w[0])) t.Problems.Add($"{TargetPath}:{line}: unknown layer {w[0]}");
                if (!FolderShape.IsMatch(w[1]) || w[1].EndsWith("/Core", StringComparison.Ordinal))
                    t.Problems.Add($"{TargetPath}:{line}: a folder is exactly src/<Mechanic> (one name; its game-free part goes to <folder>/Core by its layer): {w[1]}");
                foreach (string p in w.Skip(2))
                    t.Rules.Add(new Rule { Layer = w[0], Folder = w[1], Pattern = p, Exact = !p.Contains('*'), Match = TypePattern(t.Namespace, p), Line = line });
            }
            foreach (var g in t.Rules.Where(r => r.Exact).GroupBy(r => r.Pattern).Where(g => g.Count() > 1))
                t.Problems.Add($"{TargetPath}: {g.Key} is placed twice (lines {string.Join(", ", g.Select(r => r.Line))})");

            foreach (var (w, line) in Block(lines, "explained", t.Problems))
            {
                if (w.Length < 5 || !int.TryParse(w[3], out int max) || max < 1)
                { t.Problems.Add($"{TargetPath}:{line}: an explanation is '<from type> <to type> <step> <uses> <why ...>'"); continue; }
                if (w[0].Contains('*') || w[1].Contains('*') || w[0].StartsWith("@", StringComparison.Ordinal) || w[0].StartsWith("src/", StringComparison.Ordinal))
                { t.Problems.Add($"{TargetPath}:{line}: an explanation names one exact pair of types, no pattern or folder"); continue; }
                if (t.Explained.Any(x => x.From == t.Namespace + w[0] && x.To == t.Namespace + w[1]))
                { t.Problems.Add($"{TargetPath}:{line}: {w[0]} {w[1]} explained twice"); continue; }
                t.Explained.Add(new Explanation { From = t.Namespace + w[0], To = t.Namespace + w[1], Step = w[2], MaxUses = max, Why = string.Join(" ", w.Skip(4)), Line = line });
            }

            foreach (var (w, line) in Block(lines, "uses", t.Problems))
            {
                if (!FolderShape.IsMatch(w[0]) || w.Skip(1).Any(f => !FolderShape.IsMatch(f)))
                { t.Problems.Add($"{TargetPath}:{line}: a uses line is 'src/<Mechanic> src/<Other> ...'"); continue; }
                if (t.Uses.Any(u => u.Folder == w[0])) { t.Problems.Add($"{TargetPath}:{line}: {w[0]} has two uses lines"); continue; }
                var fu = new FolderUses { Folder = w[0], Line = line };
                foreach (string f in w.Skip(1))
                    if (f == w[0] || f == SharedFolder || !fu.May.Add(f)) t.Problems.Add($"{TargetPath}:{line}: {f} needs no listing or is listed twice");
                t.Uses.Add(fu);
            }

            foreach (var (w, line) in Block(lines, "cycles", t.Problems))
            {
                if (w.Length < 3) { t.Problems.Add($"{TargetPath}:{line}: a cycles line is '<step> <type,type,...> <why ...>'"); continue; }
                var members = new SortedSet<string>(w[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => t.Namespace + n), StringComparer.Ordinal);
                t.Cycles.Add(new CycleLine { Step = w[0], Members = members, Why = string.Join(" ", w.Skip(2)), Line = line });
            }

            foreach (var (w, line) in Block(lines, "legacy", t.Problems))
            {
                if (w.Length < 2 || !w[0].StartsWith("src/", StringComparison.Ordinal)) { t.Problems.Add($"{TargetPath}:{line}: a legacy line is '<file path> <why ...>'"); continue; }
                t.Legacy.Add(new LegacyFile { Path = w[0], Why = string.Join(" ", w.Skip(1)), Line = line });
            }

            foreach (var (w, line) in Block(lines, "contracts", t.Problems))
            {
                if (w.Length < 3) { t.Problems.Add($"{TargetPath}:{line}: a contract is '<type> <rows> <readers ...>'"); continue; }
                bool not = w[0].StartsWith("-", StringComparison.Ordinal);
                t.Contracts.Add(new Contract { Type = t.Namespace + w[0].TrimStart('-'), Not = not, Rows = w[1], Readers = string.Join(" ", w.Skip(2)), Line = line });
            }
            return t;
        }

        // ------------------------------------------------------------------------------------------------ checking

        static string Folder(string file) { int i = file.LastIndexOf('/'); return i < 0 ? "" : file.Substring(0, i); }
        static bool Under(string folder, string root) => folder == root || folder.StartsWith(root + "/", StringComparison.Ordinal);
        /// <summary>Whether a folder is inside the wall: one of its names (below its mechanic folder, or src/Core) is Core.</summary>
        static bool CoreFolder(string folder) => folder.Split('/').Contains("Core");

        public static Check Run(Result graph, Target target, string contractDoc)
        {
            var check = new Check();
            check.Problems.AddRange(target.Problems);
            var layers = target.Layers.ToDictionary(l => l.Name);
            var byName = graph.Types.ToDictionary(t => t.Name);
            var placed = new Dictionary<string, Placement>();
            var mechanics = new HashSet<string>(target.Rules.Select(r => r.Folder), StringComparer.Ordinal);
            var legacy = target.Legacy.ToDictionary(l => l.Path, StringComparer.Ordinal);

            // outer types before their nested types
            foreach (var t in graph.Types.OrderBy(t => t.Name.Count(c => c == '.')).ThenBy(t => t.Name, StringComparer.Ordinal))
            {
                Rule rule = target.Rules.FirstOrDefault(r => r.Exact && r.Match.IsMatch(t.Name));
                if (rule == null)
                {
                    var globs = target.Rules.Where(r => !r.Exact && r.Match.IsMatch(t.Name)).ToList();
                    if (globs.Count > 1) check.Problems.Add($"{t.Name}: placed by more than one pattern ({string.Join(", ", globs.Select(r => r.Pattern + " line " + r.Line))}); name it exactly");
                    rule = globs.FirstOrDefault();
                }
                Placement outer = t.Outer != null && placed.TryGetValue(t.Outer, out var o) ? o : null;
                if (rule == null && outer == null) { check.Problems.Add($"{t.Name}: not placed (no line of the placement block matches it)"); continue; }
                if (rule != null && !layers.ContainsKey(rule.Layer)) continue;
                if (rule != null) rule.Uses++;

                var layer = rule != null ? layers[rule.Layer] : layers[outer.Layer];
                string mechanic = rule != null ? rule.Folder : outer.Mechanic;
                var p = new Placement
                {
                    Type = t.Name, Outer = t.Outer, Kind = t.Kind, Layer = layer.Name, Rank = layer.Rank,
                    Mechanic = mechanic, Folder = mechanic + (layer.GameFree ? "/Core" : ""), Side = layer.GameFree ? "game-free" : "game",
                    Rule = rule != null ? rule.Pattern : "(outer)", Folders = t.Files.Select(Folder).Distinct().ToList(),
                };
                // a nested type is counted as a node of its own (DepGraph), so it may sit in a lower layer than its outer type;
                // it stays in its outer type's folder and side, since it is moved only with it
                if (outer != null && rule != null && (p.Mechanic != outer.Mechanic || p.Side != outer.Side))
                    check.Problems.Add($"{t.Name}: nested in {outer.Type} but placed in {p.Folder}, not {outer.Folder}");
                // the wall: a type that uses the game cannot be game-free, and a game-free type does not go back
                if (layer.GameFree && t.External.Any(Analyzer.IsGame))
                    check.Problems.Add($"{t.Name}: placed game-free ({layer.Name}) but uses {string.Join(", ", t.External.Where(Analyzer.IsGame))}");
                if (!layer.GameFree && t.Layer == "core")
                    check.Problems.Add($"{t.Name}: compiled game-free today but placed in the game layer {layer.Name}");

                if (outer != null) p.InPlace = outer.InPlace;
                else
                {
                    // in place: every file in the target folder or a folder under it, on the right side of the wall
                    bool Fits(string f) => Under(f, p.Folder) && CoreFolder(f) == layer.GameFree;
                    p.InPlace = p.Folders.All(Fits);
                    // a type's files share one folder (gate G3 round 2, Codex 4: partial files spread over sub-folders)
                    if (p.Folders.Count > 1)
                        check.Problems.Add($"{t.Name}: its files are in {p.Folders.Count} folders ({string.Join(", ", p.Folders)}): all the files of a type share one folder");
                    foreach (string file in t.Files)
                    {
                        string f = Folder(file);
                        string home = mechanics.FirstOrDefault(m => Under(f, m));
                        if (home == null)
                        {
                            // today's layout (src, src/Core and its folders): not yet moved; anywhere else is a misplaced file
                            if (!InToday(file)) check.Problems.Add($"{file}: {t.Name} is in no mechanic folder and not in today's layout (src, src/Core/...): it belongs in {p.Folder}");
                            continue;
                        }
                        if (home != p.Mechanic)
                        {
                            if (legacy.TryGetValue(file, out var l)) l.Used = true;
                            else check.Problems.Add($"{file}: {t.Name} belongs to {p.Folder} but sits in {home}'s folder");
                        }
                        else if (!Fits(f))
                            check.Problems.Add($"{file}: {t.Name} is {p.Side} and belongs in {p.Folder}, not {f}");
                    }
                }
                placed[t.Name] = p;
                check.Placements.Add(p);
            }
            foreach (var r in target.Rules.Where(r => r.Uses == 0))
                check.Problems.Add($"{TargetPath}:{r.Line}: {r.Pattern} places no type");
            foreach (var l in target.Legacy.Where(l => !l.Used))
                check.Problems.Add($"{TargetPath}:{l.Line}: legacy file {l.Path} is no longer in another mechanic's folder (remove the line)");
            check.Misplaced = check.Placements.Count(p => p.Outer == null && !p.InPlace);

            // contracts: every listed type exists; every Earth type the contract list names is listed
            var contractOf = new Dictionary<string, Contract>();
            foreach (var c in target.Contracts)
            {
                if (!byName.ContainsKey(c.Type)) check.Problems.Add($"{TargetPath}:{c.Line}: contract type {c.Type} does not exist");
                if (contractOf.ContainsKey(c.Type)) check.Problems.Add($"{TargetPath}:{c.Line}: contract type {c.Type} twice");
                contractOf[c.Type] = c;
            }
            if (contractDoc != null)
            {
                var named = NamedTypes(graph, contractDoc);
                foreach (string type in named)
                    if (!contractOf.ContainsKey(type))
                        check.Problems.Add($"{type} is named in {Path.GetFileName(contractDoc)} but not in the contracts block");
                foreach (var c in target.Contracts.Where(c => c.Not && !named.Contains(c.Type)))
                    check.Problems.Add($"{TargetPath}:{c.Line}: -{c.Type} is not named in {Path.GetFileName(contractDoc)} (remove the line)");
            }
            foreach (var p in check.Placements)
                p.Contract = contractOf.TryGetValue(p.Type, out var c) && !c.Not ? c.Rows + ": " + c.Readers : "";

            // edges: layer violations by identity, uses between folders
            string Top(string n) { while (byName.TryGetValue(n, out var x) && x.Outer != null) n = x.Outer; return n; }
            // names are compared without spaces: a generic type's name holds one (ReadField<TOwner, TValue>), a list line cannot
            static string Key(string n) => n.Replace(" ", "");
            var explained = target.Explained.ToDictionary(x => (Key(x.From), Key(x.To)));
            var uses = target.Uses.ToDictionary(u => u.Folder, StringComparer.Ordinal);
            var folded = new HashSet<(string, string)>();
            var kept = new List<Edge>();   // the edges that are not violations, for the residual cycles
            foreach (var e in graph.Edges)
            {
                if (!placed.TryGetValue(e.From, out var a) || !placed.TryGetValue(e.To, out var b)) continue;
                if (a.Mechanic != b.Mechanic && b.Mechanic != SharedFolder)
                {
                    check.CrossMechanicEdges++;
                    if (!uses.TryGetValue(a.Mechanic, out var fu))
                        check.Problems.Add($"{a.Mechanic} has no line in the uses block ({e.From} uses {e.To})");
                    else if (!fu.May.Contains(b.Mechanic))
                        check.Problems.Add($"{e.From} ({a.Mechanic}) uses {e.To} ({b.Mechanic}), which {a.Mechanic}'s uses line does not list (at {e.At})");
                    else fu.Seen.Add(b.Mechanic);
                }
                if (b.Rank <= a.Rank) { kept.Add(e); continue; }
                explained.TryGetValue((Key(e.From), Key(e.To)), out var why);
                if (why != null)
                {
                    why.Used = true;
                    if (e.Count > why.MaxUses)
                        check.Problems.Add($"{TargetPath}:{why.Line}: {Short(e.From)} -> {Short(e.To)} has {e.Count} uses, more than its line's {why.MaxUses} (at {e.At})");
                    if (why.Step == ConstantsStep && e.Constants < e.Count)
                        check.Problems.Add($"{TargetPath}:{why.Line}: {Short(e.From)} -> {Short(e.To)} is step {ConstantsStep} but {e.Count - e.Constants} of its {e.Count} uses are not constants");
                }
                check.Violations.Add(new Violation { From = e.From, To = e.To, FromLayer = a.Layer, ToLayer = b.Layer, At = e.At, Count = e.Count, Constants = e.Constants, Step = why?.Step });
                string ta = Top(e.From), tb = Top(e.To);
                if (ta != tb) folded.Add((ta, tb));
            }
            check.ViolationPairsFolded = folded.Count;
            foreach (var x in target.Explained.Where(x => !x.Used))
                check.Problems.Add($"{TargetPath}:{x.Line}: the explanation {Short(x.From)} {Short(x.To)} matches no violation (remove it)");
            foreach (var fu in target.Uses)
            {
                if (!mechanics.Contains(fu.Folder)) check.Problems.Add($"{TargetPath}:{fu.Line}: {fu.Folder} is no mechanic folder of the placement");
                foreach (string f in fu.May.Where(f => !fu.Seen.Contains(f)))
                    check.Problems.Add($"{TargetPath}:{fu.Line}: {fu.Folder} lists {f} but uses nothing in it (remove it)");
            }

            // cycles across folders: today's (a measure), and the ones left without the violations (each must be listed)
            string MechanicOf(string n) => placed.TryGetValue(n, out var p) ? p.Mechanic : null;
            foreach (var c in graph.Components)
                if (c.Types.Select(MechanicOf).Where(m => m != null).Distinct().Count() > 1) check.TypesInCrossFolderCycles += c.Size;
            var index = graph.Types.Select((t, i) => (t.Name, i)).ToDictionary(x => x.Name, x => x.i);
            var adjacency = graph.Types.Select(_ => new List<int>()).ToArray();
            foreach (var e in kept) adjacency[index[e.From]].Add(index[e.To]);
            foreach (var c in Scc.Find(adjacency).Where(c => c.Count > 1))
            {
                var names = c.Select(i => graph.Types[i].Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                if (names.Select(MechanicOf).Where(m => m != null).Distinct().Count() < 2) continue;
                check.ResidualCycles.Add(names);
                var set = new SortedSet<string>(names.Select(Key), StringComparer.Ordinal);
                var exact = target.Cycles.FirstOrDefault(l => l.Members.Select(Key).ToHashSet().SetEquals(set));
                if (exact != null) { exact.Used = true; continue; }
                // the closest line, to say what changed
                var near = target.Cycles.OrderByDescending(l => l.Members.Select(Key).Count(set.Contains)).FirstOrDefault(l => l.Members.Select(Key).Any(set.Contains));
                string detail = near == null ? "no line shares a type with it" :
                    $"line {near.Line} differs: not in the line {string.Join(",", set.Except(near.Members.Select(Key)).Select(Short))}; not in the cycle {string.Join(",", near.Members.Select(Key).Except(set).Select(Short))}";
                if (near != null) near.Used = true;
                check.Problems.Add($"a cycle across {string.Join(", ", names.Select(MechanicOf).Distinct().OrderBy(m => m, StringComparer.Ordinal))} " +
                    $"({names.Count} types: {string.Join(", ", names.Take(6).Select(Short))}{(names.Count > 6 ? ", ..." : "")}) is not a line of the cycles block: {detail}");
            }
            foreach (var l in target.Cycles.Where(l => !l.Used))
                check.Problems.Add($"{TargetPath}:{l.Line}: the cycle {string.Join(",", l.Members.Select(Short))} is no remaining cycle across folders (remove the line)");

            // views: game-free readers of the model, directly or through another view
            if (layers.ContainsKey("views") && layers.ContainsKey("model"))
            {
                var reads = new HashSet<string>(StringComparer.Ordinal);
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (var e in graph.Edges)
                        if (placed.TryGetValue(e.From, out var a) && a.Layer == "views" && placed.TryGetValue(e.To, out var b) && Top(e.From) != Top(e.To)
                            && (b.Layer == "model" || reads.Contains(Top(e.To))) && reads.Add(Top(e.From))) grew = true;
                }
                foreach (var p in check.Placements.Where(p => p.Outer == null && p.Layer == "views" && !reads.Contains(p.Type)))
                    check.Problems.Add($"{p.Type}: placed in views but reads no model type, directly or through another view");
            }

            check.Table = Table(check, target);
            return check;
            string Short(string n) => n.StartsWith(target.Namespace, StringComparison.Ordinal) ? n.Substring(target.Namespace.Length) : n;
        }

        /// <summary>Earth types the contract list names: every dotted name inside backticks whose longest leading part ends
        /// a top-level type's full name at a dot (<c>Core.FineElevation.BuiltInOnly</c> names <c>FineElevation</c>; file
        /// names such as <c>src/RequiredMods.cs</c> count too).</summary>
        public static SortedSet<string> NamedTypes(Result graph, string doc)
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            if (!File.Exists(doc)) return found;
            var tops = graph.Types.Where(t => t.Outer == null).Select(t => t.Name).ToList();
            foreach (Match span in Regex.Matches(File.ReadAllText(doc), "`([^`]+)`"))
                foreach (Match token in Regex.Matches(span.Groups[1].Value, @"[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*"))
                {
                    var parts = token.Value.Split('.');
                    for (int n = parts.Length; n > 0; n--)
                    {
                        string name = string.Join(".", parts.Take(n));
                        string hit = tops.FirstOrDefault(t => t == name || t.EndsWith("." + name, StringComparison.Ordinal));
                        if (hit != null) { found.Add(hit); break; }
                    }
                }
            return found;
        }

        static string Table(Check check, Target target)
        {
            var sb = new StringBuilder();
            sb.Append("# SU-0013 phase 2: every type of Earth's src with its target layer and folder. Made by tools/DepGraph --write-layers from ")
              .Append(TargetPath).Append(" and the compiled types; do not edit by hand. Nested types follow their outer type unless the target names them.\n");
            sb.Append("type\touter\tkind\tlayer\tside\tmechanic\tfolder\tcontract\tplaced by\n");
            string Short(string n) => n != null && n.StartsWith(target.Namespace, StringComparison.Ordinal) ? n.Substring(target.Namespace.Length) : n ?? "";
            foreach (var p in check.Placements.OrderBy(p => p.Mechanic, StringComparer.Ordinal).ThenBy(p => p.Rank).ThenBy(p => p.Type, StringComparer.Ordinal))
                sb.Append(Short(p.Type)).Append('\t').Append(Short(p.Outer)).Append('\t').Append(p.Kind).Append('\t').Append(p.Layer).Append('\t')
                  .Append(p.Side).Append('\t').Append(p.Mechanic.Substring("src/".Length)).Append('\t').Append(p.Folder).Append('\t')
                  .Append(p.Contract).Append('\t').Append(p.Rule).Append('\n');
            return sb.ToString();
        }

        /// <summary>The short report: counts, every violation grouped by its step, the residual cycles, and the problems.</summary>
        public static string Report(Check check, Target target)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"layers: {check.Placements.Count} types placed ({check.Placements.Count(p => p.Outer == null)} top-level), " +
                $"{check.Violations.Count} layer violations with {check.ViolationUses} uses ({check.Unexplained} unexplained; {check.ViolationPairsFolded} pairs with nested types folded), " +
                $"{check.Misplaced} top-level types not yet in their target folder, {check.CrossMechanicEdges} edges between mechanic folders, " +
                $"{check.TypesInCrossFolderCycles} types in cycles across folders ({check.ResidualCycles.Count} such cycles without the violations)");
            foreach (var l in target.Layers)
                sb.AppendLine($"  {l.Name,-10} {(l.GameFree ? "game-free" : "game"),-9} {check.Placements.Count(p => p.Layer == l.Name),4} types");
            foreach (var g in check.Violations.GroupBy(v => v.Step ?? "UNEXPLAINED").OrderBy(g => g.Key == "UNEXPLAINED" ? "" : g.Key, StringComparer.Ordinal))
            {
                sb.AppendLine($"  step {g.Key}: {g.Count()} violations, {g.Sum(v => v.Count)} uses");
                foreach (var v in g) sb.AppendLine($"    {Short(v.From)} ({v.FromLayer}) -> {Short(v.To)} ({v.ToLayer}) x{v.Count} ({v.Constants} constants) at {v.At}");
            }
            foreach (var c in check.ResidualCycles)
            {
                var cset = c.Select(n => n.Replace(" ", "")).ToHashSet();
                var line = target.Cycles.FirstOrDefault(l => l.Members.Select(n => n.Replace(" ", "")).ToHashSet().SetEquals(cset));
                sb.AppendLine($"  residual cycle ({c.Count} types, step {line?.Step ?? "UNLISTED"}): {string.Join(" ", c.Select(Short))}");
            }
            return sb.ToString();
            string Short(string n) => n.StartsWith(target.Namespace, StringComparison.Ordinal) ? n.Substring(target.Namespace.Length) : n;
        }
    }
}
