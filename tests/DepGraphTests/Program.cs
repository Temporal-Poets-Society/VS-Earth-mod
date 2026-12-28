using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DepGraph;

// SU-0013 phase 0 (plan 5.2): the dependency-graph ratchet.
// Arguments: [repo root] [output folder] [--write]. The root is always the tree this project was built from (a root
// argument must name that same tree, else the run is refused: step 0 of the weather pilot). Runs tools/DepGraph over <root>/src (compiled against the game in
// -p:VintageStoryPath), checks the tool itself against facts read from the code by hand (these fail the run), writes the
// graph's files to the output folder, and prints each ratchet value beside the one in ratchet.json. A value above its ratchet
// fails the run, and so does a missing ratchet.json or a missing value (review 4). --write records today's values as the
// ratchet (in the source folder's ratchet.json) and checks nothing against the old one: a commit of its own, with the reason.
// SU-0013 phase 2: it also checks the graph against Earth's target structure (docs/architecture/target.md, through
// tools/DepGraph/Layers.cs): every type placed, every layer violation explained, the wall kept, the contract types listed,
// and docs/architecture/type-layers.tsv as the tool makes it. Its counts (violations, types not yet in their target folder,
// edges between mechanic folders, cycles across mechanic folders) are ratchet values like the others.

static class Program
{
    static int checks, failures;

    static bool Check(bool ok, string what)
    {
        checks++;
        if (ok) return true;
        failures++;
        Console.Error.WriteLine("FAIL " + what);
        return false;
    }

    static int Main(string[] args)
    {
        bool write = args.Contains("--write");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        RootChecks();
        // (SU-0013 weather pilot, step 0) the tree measured is the one this project was built from, never the current
        // directory: `dotnet run --project <checkout A>\tests\DepGraphTests -- .` from checkout B measured B with A's checks.
        string root = ResolveRoot(OwnRoot(), positional.Length > 0 ? positional[0] : null, Directory.GetCurrentDirectory(), out string refused);
        if (root == null) { Console.Error.WriteLine("FAIL " + refused); return 1; }
        string outDir = positional.Length > 1 ? positional[1] : RunFolder();
        string game = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "VintageStoryPath")?.Value;
        if (string.IsNullOrEmpty(game) || !File.Exists(Path.Combine(game, "VintagestoryAPI.dll"))) game = DepGraph.Program.DefaultGame(root);

        FixtureChecks(root, game);

        Result r;
        try { r = Analyzer.Run(new Options { Root = root, GamePath = game }); }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        DepGraph.Program.Write(r, outDir);
        // (EA-0310) the graph folder says which tree it holds, so evidence taken from it can be matched to its tree
        string tree = Path.Combine(outDir, "tree.txt");
        File.WriteAllText(tree, $"root {root}\ncommit {r.Commit}\nsources {r.SourceHash}\n");
        // against the tree itself: its HEAD (git) and the sources hash a second analysis of it gives
        string head = GitHead(root);
        string again = Analyzer.Run(new Options { Root = root, GamePath = game }).SourceHash;
        var treeProblems = TreeProblems(File.ReadAllLines(tree), root, head, again);
        Check(treeProblems.Count == 0, "the graph folder names the tree it measured (tree.txt): " + (treeProblems.Count == 0 ? "root, HEAD and sources" : string.Join("; ", treeProblems)));
        Check(TreeProblems(new[] { $"root {root}", $"commit {head}", "sources " + new string('0', 64) }, root, head, again).Count == 1, "PLANT a tree.txt naming other sources fails");
        Check(TreeProblems(new[] { $"root {root}", "commit 0000000000000000000000000000000000000000", $"sources {again}" }, root, head, again).Count == 1, "PLANT a tree.txt naming another commit fails");
        Console.WriteLine(Report.Summary(r));
        Console.WriteLine($"commit {r.Commit}, sources {r.SourceHash[..16]}, {r.Compiler}, game {r.Game}");

        ToolChecks(r);
        var layers = LayerChecks(r, root);
        Ratchet(r, layers, root, write);

        Console.WriteLine($"graph files in {outDir}");
        Console.WriteLine(failures == 0 ? $"PASS {checks} dependency-graph checks" : $"FAIL {failures} of {checks} dependency-graph checks");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>(EA-0310) Without an output folder argument, a folder of this run's own under %TEMP%\earth-depgraph-tests:
    /// parallel sessions used to share one, and one session's graph overwrote another's before it was read.</summary>
    static string RunFolder() => Path.Combine(Path.GetTempPath(), "earth-depgraph-tests",
        DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8]);

    /// <summary>(EA-0310) What tree.txt's lines get wrong about the tree measured: its root, its HEAD, its sources hash.</summary>
    static List<string> TreeProblems(IReadOnlyList<string> lines, string root, string head, string sources)
    {
        var problems = new List<string>();
        void Want(string key, string value) { if (!lines.Contains(key + " " + value)) problems.Add($"tree.txt lacks \"{key} {value}\""); }
        Want("root", root);
        Want("commit", head ?? "(no HEAD)");
        Want("sources", sources);
        return problems;
    }

    static string GitHead(string root)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{root}\" rev-parse HEAD") { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = System.Diagnostics.Process.Start(psi);
        string o = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return p.ExitCode == 0 ? o : null;
    }

    /// <summary>The repository this project was built from (DepGraphTests.csproj writes it into the assembly), or null.</summary>
    static string OwnRoot()
    {
        string own = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "RepoRoot")?.Value;
        if (string.IsNullOrEmpty(own)) return null;
        own = Path.GetFullPath(own);
        return File.Exists(Path.Combine(own, "tests", "DepGraphTests", "DepGraphTests.csproj")) ? own : null;
    }

    /// <summary>The tree to measure: the project's own (<paramref name="own"/>). An argument may name it (Run-All passes the
    /// root, the skills pass "."), resolved against <paramref name="cwd"/>; one that names another tree is refused (null, with
    /// the reason), since this build's checks, fixture and ratchet belong to its own tree.</summary>
    static string ResolveRoot(string own, string arg, string cwd, out string refused)
    {
        refused = null;
        if (string.IsNullOrEmpty(own)) { refused = "this DepGraphTests build does not know the tree it was built from (no RepoRoot in the assembly, or its tests\\DepGraphTests\\DepGraphTests.csproj is gone): build it from its checkout"; return null; }
        static string Norm(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(arg)) return own;
        string asked = Norm(Path.Combine(cwd, arg));
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(asked, Norm(own), cmp)) return own;
        refused = $"the argument names {asked}, but this DepGraphTests measures only the tree it was built from, {own}: run {Path.Combine(asked, "tests", "DepGraphTests")} for that tree";
        return null;
    }

    /// <summary>(SU-0013 weather pilot, step 0) The root rule, checked on made-up paths before anything is measured.</summary>
    static void RootChecks()
    {
        string own = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "earth-root-a", "Earth"));
        string other = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "earth-root-b"));
        Check(ResolveRoot(own, null, other, out _) == own, "root: no argument measures the project's own tree, wherever the run starts");
        Check(ResolveRoot(own, ".", other, out string why) == null && why != null, "root: \".\" from another checkout is refused (it measured the wrong tree before)");
        Check(ResolveRoot(own, other, own, out _) == null, "root: an absolute path to another tree is refused");
        Check(ResolveRoot(own, ".", own, out _) == own, "root: \".\" from the project's own tree is that tree");
        Check(ResolveRoot(own, Path.Combine("..", "Earth") + Path.DirectorySeparatorChar, own, out _) == own, "root: a relative path to the own tree, with a trailing separator, is that tree");
        if (OperatingSystem.IsWindows()) Check(ResolveRoot(own, own.ToUpperInvariant(), other, out _) == own, "root: the own tree in other letter case is that tree (Windows)");
        Check(ResolveRoot(null, null, own, out _) == null, "root: a build that does not know its tree measures nothing");
        Check(OwnRoot() != null, "root: this build knows its tree (RepoRoot holds tests\\DepGraphTests\\DepGraphTests.csproj)");
        Check(RunFolder() != RunFolder(), "output: two runs without an output folder write to two folders (EA-0310)");
    }

    /// <summary>
    /// The tool on its own fixture tree (tests/DepGraphTests/fixture), one construct per pattern the Codex review of
    /// claude/phase0-tools found it mishandled. These fail on the tool before the fixes and pass after.
    /// </summary>
    static void FixtureChecks(string root, string game)
    {
        string fixture = Path.Combine(root, "tests", "DepGraphTests", "fixture");
        Result f;
        try { f = Analyzer.Run(new Options { Root = fixture, GamePath = game, ConfigPath = Path.Combine(fixture, "depgraph.config.json") }); }
        catch (Exception e) { Check(false, "the fixture tree compiles: " + e.Message); return; }
        bool Read(string symbol, string number) => f.RulesUses.Any(u => u.Symbol == symbol && u.Access == "read" && u.Roots.Contains(number));
        // review 2: a value depends on the rules when any operand does, and through control flow
        Check(Read("Fx.Core.FxModel.OpenLandOn", "ForestRules"), "fixture: OpenLandOn => Facts(ForestRules) && OpenLand != null is read as depending on ForestRules (review 2)");
        Check(Read("Fx.Core.FxModel.Guarded", "GuardRules"), "fixture: Guarded() { if (GuardRules >= 2) return true; return false; } depends on GuardRules (review 2, control flow)");
        Check(Read("Fx.Core.FxModel.Plain", "PlainRules"), "fixture: Plain => PlainRules >= 3 depends on PlainRules");
        // second review, new finding 2: the guard scan stops at local functions and lambdas
        Check(!f.RulesUses.Any(u => u.Symbol == "Fx.Core.FxModel.NotGuarded"), "fixture: a guard inside a local function or lambda does not make the outer return depend on the rules");
        // review 3: a partial type with any part in Core gets Core's checks
        Check(f.CoreTypesUsingGame >= 1, $"fixture: the mixed partial Fx.Core.Mixed counts as a Core type using the game (review 3; found {f.CoreTypesUsingGame})");
        Check(f.CoreToAdapterEdges >= 1, $"fixture: Mixed's edge to the adapter type Fx.Adapter counts as Core to adapter (review 3; found {f.CoreToAdapterEdges})");
        // review 5: a nested type is its own node, so a type and its nested type can form a cycle
        Check(f.Components.Any(c => c.Types.Contains("Fx.Core.Outer") && c.Types.Contains("Fx.Core.Outer.Inner")), "fixture: Outer <-> Outer.Inner is a cycle (review 5)");
        Check(f.Components.Any(c => c.Types.Contains("Fx.Core.Plain1") && c.Types.Contains("Fx.Core.Plain2")), "fixture: Plain1 <-> Plain2 is a cycle");
        // a private method nothing calls is reported unused (fixture: FxModel.Unused)
        Check(f.Members.Any(m => m.Symbol == "Fx.Core.FxModel.Unused" && m.State == "unused"), "fixture: FxModel.Unused is reported unused");

        // phase 2: the wall by folder name (coreSegment): src/Things/Core/Moved.cs is game-free although not under src/Core
        Check(f.Types.Any(t => t.Name == "Fx.Core.Moved" && t.Layer == "core"), "fixture: a file under src/<Mechanic>/Core counts as game-free (coreSegment)");
        Check(f.Types.Any(t => t.Name == "Fx.Adapter" && t.Layer == "adapter"), "fixture: a file outside any Core folder is game-bound");

        // (gate G3, round 3) every #if and #elif is reported (fixture: src/Core/Conditional.cs)
        Check(f.ConditionalDirectives.Count == 2 && f.ConditionalDirectives.All(d => d.StartsWith("src/Core/Conditional.cs:", StringComparison.Ordinal)),
            $"fixture: the #if and the #elif of Conditional.cs are reported ({string.Join("; ", f.ConditionalDirectives)})");

        // phase 2 (gate G3): a type name that only qualifies its member or nested type is not a use of it, so an alias that
        // spells the same thing changes no edge; and an edge knows how many of its uses are constants
        bool FxEdge(string a, string b) => f.Edges.Any(e => e.From == "Fx.Core." + a && e.To == "Fx.Core." + b);
        Check(FxEdge("Spelled", "Outer.Inner") && !FxEdge("Spelled", "Outer"), "fixture: naming Outer.Inner uses Inner, not Outer (the qualifier is not a use)");
        Check(FxEdge("Aliased", "Outer.Inner") && !FxEdge("Aliased", "Outer"), "fixture: the same through a using alias: the same edges");
        Check(f.Edges.Any(e => e.From == "Fx.Core.ConstUser" && e.To == "Fx.Core.FxConsts" && e.Constants == e.Count && e.Count > 0), "fixture: ConstUser -> FxConsts is constants only");
        Check(f.Edges.Any(e => e.From == "Fx.Core.Plain2" && e.To == "Fx.Core.Plain1" && e.Constants == 0), "fixture: Plain2 -> Plain1 is no constant");

        // phase 2: the layer check on the fixture's own target (fixture/docs/architecture/target.md)
        string fixtureTarget = Path.Combine(fixture, "docs", "architecture", "target.md");
        string contracts = Path.Combine(fixture, "docs", "contracts.md");
        var target = Layers.Read(fixtureTarget);
        var lc = Layers.Run(f, target, contracts);
        Check(lc.Violations.Count == 3, $"fixture layers: three violations, Plain2 -> Plain1, ConstUser -> FxConsts, Mixed -> Adapter (found {lc.Violations.Count})");
        Check(lc.Violations.Any(v => v.From == "Fx.Core.Plain2" && v.To == "Fx.Core.Plain1" && v.Step == "T1"), "fixture layers: the planted Plain2 -> Plain1 is found and explained by its line");
        Check(lc.Unexplained == 1 && lc.Violations.Any(v => v.From == "Fx.Core.Mixed" && v.To == "Fx.Adapter" && v.Step == null), $"fixture layers: Mixed -> Adapter is unexplained (unexplained {lc.Unexplained})");
        Check(lc.Problems.Any(p => p.Contains("Fx.Core.Mixed: placed game-free") && p.Contains("VintagestoryAPI")), "fixture layers: a type that uses the game placed game-free is a problem (the wall)");
        Check(lc.Problems.Any(p => p.Contains("Fx.Core.Outer is named in contracts.md")), "fixture layers: a type the contract list names but the target does not list is a problem");
        Check(lc.Problems.Any(p => p.StartsWith("src/Misc/Core/Stray.cs: Fx.Core.Stray is in no mechanic folder", StringComparison.Ordinal)),
            "fixture layers: a file in a folder that is no mechanic's and not today's layout is a problem (src/Misc/Core/Stray.cs)");
        Check(lc.Problems.Any(p => p.StartsWith("Fx.Core.Mixed: its files are in 2 folders", StringComparison.Ordinal)),
            "fixture layers: a partial type whose files are in two folders is a problem (gate G3 round 2, Codex 4)");
        Check(lc.Problems.Count == 4, $"fixture layers: no other problem ({string.Join("; ", lc.Problems)})");
        var today = Layers.TodayFiles(f);
        Check(today.SetEquals(new[] { "src/Core/Fixtures.cs", "src/Core/Qualified.cs", "src/Mixed.cs" }), $"fixture: today's layout is src and src/Core ({string.Join(", ", today)})");
        Check(NotRecorded(today, today.Where(x => x != "src/Mixed.cs")).SequenceEqual(new[] { "src/Mixed.cs" }),
            "fixture: a file in today's layout that the record does not hold (new or renamed) is found");
        var gameFree = GameFree(f).ToList();
        Check(gameFree.Contains("Fx.Core.Moved") && gameFree.Contains("Fx.Core.Plain1") && !gameFree.Contains("Fx.Adapter"), "fixture: the game-free inventory holds the Core types");
        Check(NotRecorded(gameFree.Append("Fx.Adapter"), gameFree).SequenceEqual(new[] { "Fx.Adapter" }),
            "fixture: a recorded game-free type that is no longer game-free is found");
        Check(lc.Placements.Single(p => p.Type == "Fx.Core.Moved").InPlace && lc.Placements.Single(p => p.Type == "Fx.Core.Deep").InPlace,
            "fixture layers: Moved (src/Things/Core) and Deep (src/Things/Core/Rules) are in place: a folder under the target folder counts");
        Check(lc.ResidualCycles.Count == 1 && lc.ResidualCycles[0].Contains("Fx.Core.Left"), "fixture layers: Left <-> Right is the one cycle across folders, listed");
        Check(lc.TypesInCrossFolderCycles == 2, $"fixture layers: two types in cycles across folders (found {lc.TypesInCrossFolderCycles})");
        Check(lc.Table.Split('\n').Count(l => l.Length > 0) == lc.Placements.Count + 2, "fixture layers: one table row per type, under the note and the header");

        // each rule of the checker on a changed copy of the target: the change must surface as the one problem named
        string text = File.ReadAllText(fixtureTarget);
        int baseline = lc.Problems.Count;
        void Variant(string what, Func<string, string> change, string expect)
        {
            string copy = Path.Combine(Path.GetTempPath(), "depgraph-fixture-target-" + Guid.NewGuid().ToString("N") + ".md");
            string changed = change(text);
            if (!Check(changed != text, "fixture variant changes the target: " + what)) return;
            File.WriteAllText(copy, changed);
            try
            {
                var v = Layers.Run(f, Layers.Read(copy), contracts);
                var added = v.Problems.Where(p => !lc.Problems.Contains(p)).ToList();
                Check(added.Any(p => p.Contains(expect)), $"fixture variant {what}: a problem with '{expect}' (got {string.Join("; ", added)})");
            }
            finally { File.Delete(copy); }
        }
        // the explanation taken away: the planted edge must surface as unexplained (the test fails on each such edge)
        string bareCopy = Path.Combine(Path.GetTempPath(), "depgraph-fixture-target-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(bareCopy, text.Replace("Core.Plain2  Core.Plain1  T1  4  planted: a lower type using a higher one\n", ""));
        try { Check(Layers.Run(f, Layers.Read(bareCopy), contracts).Unexplained == 2, "fixture variant explanation removed: Plain2 -> Plain1 is unexplained"); }
        finally { File.Delete(bareCopy); }
        Variant("uses above the line's ceiling", t => t.Replace("Core.Plain2  Core.Plain1  T1  4 ", "Core.Plain2  Core.Plain1  T1  3 "), "more than its line's");
        Variant("a non-constant edge in C0", t => t.Replace("Core.Plain2  Core.Plain1  T1  4 ", "Core.Plain2  Core.Plain1  C0  4 "), "are not constants");
        Variant("a stale explanation", t => t.Replace("```explained\n", "```explained\nCore.Plain1  Core.Plain2  T1  1  not upward\n"), "matches no violation");
        Variant("a wildcard explanation", t => t.Replace("```explained\n", "```explained\nCore.*  Core.Plain1  T1  1  a pattern\n"), "one exact pair");
        Variant("a pattern that places nothing", t => t.Replace("wire  src/Things  Adapter", "wire  src/Things  Adapter Nothing"), "places no type");
        Variant("a nested type in another folder", t => t.Replace("low   src/Other   Core.Right", "low   src/Other   Core.Right Core.Outer.Inner"), "nested in");
        Variant("a deeper folder", t => t.Replace("low   src/Other   Core.Right", "low   src/Other/Deep   Core.Right"), "exactly src/<Mechanic>");
        Variant("a folder with ..", t => t.Replace("low   src/Other   Core.Right", "low   src/../Other   Core.Right"), "exactly src/<Mechanic>");
        Variant("a use not on the uses line", t => t.Replace("src/Things  src/Other\n", "src/Things  src/Spare\n"), "does not list");
        Variant("a folder listed but not used", t => t.Replace("src/Other   src/Things\n", "src/Other   src/Things src/Spare\n"), "uses nothing in it");
        Variant("a cycle across folders not listed", t => t.Replace("T2  Core.Left,Core.Right  planted: a cycle across two folders\n", ""), "is not a line of the cycles block");
        Variant("a cycles line for no cycle", t => t.Replace("```cycles\n", "```cycles\nT2  Core.Plain1,Core.Plain2  not across folders\n"), "is no remaining cycle");
        // (gate G3 round 2, Codex 2) the line names its cycle's members: a cycle with another member is not that line
        Variant("a cycle that is not its line's members", t => t.Replace("T2  Core.Left,Core.Right  planted", "T2  Core.Left,Core.Moved  planted"), "line ");
        Variant("a file in another mechanic's folder", t => t.Replace("src/Things/Core/Consts.cs  planted: FxConsts belongs to src/Other\n", ""), "sits in src/Things's folder");
        Variant("a legacy line for a file in place", t => t.Replace("```legacy\n", "```legacy\nsrc/Things/Core/Moved.cs  in place\n"), "no longer in another mechanic's folder");
        Variant("a game-free type on the game side of its folder", t => t.Replace("low   src/Things  Core.*", "wire  src/Things  Core.Moved\nlow   src/Things  Core.*"), "compiled game-free today");
    }

    /// <summary>
    /// SU-0013 phase 2: Earth against its target (docs/architecture/target.md). Any problem fails, so does any unexplained
    /// layer violation, and so does a type-layers.tsv that is not what the tool makes from the target and today's types
    /// (write it with tools/DepGraph --write-layers, in the commit that changes the target or the types).
    /// </summary>
    static Layers.Check LayerChecks(Result r, string root)
    {
        string path = Path.Combine(root, Layers.TargetPath);
        if (!Check(File.Exists(path), "the target structure " + Layers.TargetPath + " exists")) return null;
        var target = Layers.Read(path);
        var lc = Layers.Run(r, target, Path.Combine(root, "docs", "REFLECTION-SURFACE.md"));
        // (SU-0013 V) a uses entry listed before the code uses it fails, for any folder
        var premature = Layers.Read(path);
        premature.Uses.Single(u => u.Folder == "src/Trees").May.Add("src/NotYet");
        premature.Uses.Single(u => u.Folder == "src/Data").May.Add("src/WorldGen");
        var rejected = Layers.Run(r, premature, Path.Combine(root, "docs", "REFLECTION-SURFACE.md"));
        Check(rejected.Problems.Any(p => p.Contains("src/Trees lists src/NotYet but uses nothing")),
            "a premature Trees uses entry fails");
        Check(rejected.Problems.Any(p => p.Contains("src/Data lists src/WorldGen but uses nothing")),
            "a premature WorldGen uses entry of another mechanic fails");
        // (Kimi's review of V-R-Trees, P2) the pin's own witness: with Trees' real uses of src/Root, then of src/WorldGen, cut
        // from the graph, the listed entry must fail as unused (the transitional allowance excused exactly these two)
        var clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance);
        var fileOf = r.Types.ToDictionary(t => t.Name, t => (t.Files.FirstOrDefault() ?? "").Replace('\\', '/'), StringComparer.Ordinal);
        string Folder(string type) { while (true) { var node = r.Types.FirstOrDefault(t => t.Name == type); if (node?.Outer == null) break; type = node.Outer; } return fileOf.TryGetValue(type, out var f) ? f : ""; }
        foreach (string to in new[] { "src/Root", "src/WorldGen" })
        {
            var cut = (Result)clone.Invoke(r, null);
            cut.Edges = r.Edges.Where(e => !(Folder(e.From).StartsWith("src/Trees/", StringComparison.Ordinal) && Folder(e.To).StartsWith(to + "/", StringComparison.Ordinal))).ToList();
            Check(cut.Edges.Count < r.Edges.Count, "the pin witness cut Trees' edges to " + to);
            var unused = Layers.Run(cut, Layers.Read(path), Path.Combine(root, "docs", "REFLECTION-SURFACE.md"));
            Check(unused.Problems.Any(p => p.Contains("src/Trees lists " + to + " but uses nothing")),
                "Trees' " + to + " entry fails when unused (no transitional allowance)");
        }
        Console.WriteLine();
        Console.Write(Layers.Report(lc, target).Split('\n')[0] + "\n");
        foreach (string p in lc.Problems) Check(false, "target: " + p);
        foreach (var v in lc.Violations.Where(v => v.Step == null))
            Check(false, $"layer violation with no explanation: {v.From} ({v.FromLayer}) -> {v.To} ({v.ToLayer}) at {v.At}");
        Check(lc.Unexplained == 0, $"every layer violation is explained ({lc.Unexplained} not)");
        string table = Path.Combine(root, Layers.TablePath);
        string saved = File.Exists(table) ? File.ReadAllText(table).Replace("\r", "") : null;
        Check(saved == lc.Table, Layers.TablePath + (saved == null ? " exists" : " is what tools/DepGraph --write-layers makes from the target and today's types"));
        // the type-placement table names a contract column for every type the contract list names
        Check(lc.Placements.Count(p => p.Contract.Length > 0) >= 25, $"the contract types are marked in the table ({lc.Placements.Count(p => p.Contract.Length > 0)})");
        NumbersChecks(root);
        PageChecks(r, root);
        foreach (var c in lc.ResidualCycles) Console.WriteLine($"  a cycle across folders, listed: {string.Join(" ", c.Take(4))}{(c.Count > 4 ? " ..." : "")} ({c.Count} types)");
        return lc;
    }

    /// <summary>
    /// The tool against facts read from the code by hand, so a broken walk shows here and not as a better ratchet value.
    /// Each names where it was read. If the code changes, change the fact with it.
    /// </summary>
    static void ToolChecks(Result r)
    {
        var types = r.Types.ToDictionary(t => t.Name);
        bool Edge(string from, string to) => r.Edges.Any(e => e.From == from && e.To == to);

        Check(r.All.Files > 300 && r.All.Types > 400, $"the sources were read (files {r.All.Files}, types {r.All.Types})");
        // (gate G3, round 3) the tool parses without preprocessor symbols: no #if or #elif in src
        foreach (string d in r.ConditionalDirectives) Check(false, "conditional compilation in src, which DepGraph does not evaluate: " + d);
        Check(r.ConditionalDirectives.Count == 0, $"no #if or #elif in src ({r.ConditionalDirectives.Count})");
        // partial types are one node: TerrainModel has 15 files (src/Core/TerrainModel*.cs)
        Check(types.TryGetValue("EarthMap.Core.TerrainModel", out var model) && model.Files.Count >= 10 && model.Lines > 3000,
            "TerrainModel is one node over its partial files");
        // TerrainModel holds RiverNetwork Rivers (Core/TerrainModel.cs)
        Check(Edge("EarthMap.Core.TerrainModel", "EarthMap.Core.RiverNetwork"), "the edge TerrainModel -> RiverNetwork (field Rivers)");
        // the model builds its seam edges with itself and they hold it (src/Core/TerrainModel.SeamGutter.cs:11, :159)
        Check(model != null && model.Component != 0 && types["EarthMap.Core.TerrainModel.SeamEdges"].Component == model.Component,
            "TerrainModel and its SeamEdges are in one cycle");
        // GroundColumns has a property named Topsoil (an int) and no use of the type Topsoil: a name-based graph draws that edge
        Check(!Edge("EarthMap.Core.GroundColumns", "EarthMap.Core.Topsoil"), "no edge GroundColumns -> Topsoil (its property Topsoil is an int, not the type)");
        // EarthParams.BuildModel creates the TerrainModel (src/Root/EarthParams.Model.cs)
        Check(Edge("EarthMap.EarthParams", "EarthMap.Core.TerrainModel"), "the edge EarthParams -> TerrainModel (BuildModel)");
        // Core compiles without the game (tests/Earth.Core.Tests.Common): no Core type may name an adapter or the game
        Check(r.CoreToAdapterEdges == 0, $"no Core type uses an adapter type (found {r.CoreToAdapterEdges})");
        Check(r.CoreTypesUsingGame == 0, $"no Core type uses the game's assemblies (found {r.CoreTypesUsingGame})");
        Check(r.MixedTypes.Count == 0, $"no partial type has parts in and outside Core (found {string.Join(", ", r.MixedTypes)})");
        Check(types.TryGetValue("EarthMap.PatchVanilla", out var patch) && patch.External.Contains("0Harmony"), "PatchVanilla uses Harmony");

        // rules: EarthParams.RiverOptions sets OneBlockStreams = CoarseRiverRules >= 1 (src/Root/EarthParams.Model.cs)
        Check(r.RulesUses.Any(u => u.Kind == "saved" && u.Symbol == "EarthMap.EarthParams.CoarseRiverRules" && u.File == "src/Root/EarthParams.Model.cs"),
            "the read of CoarseRiverRules in EarthParams.RiverOptions");
        Check(r.RulesUses.Any(u => u.Kind != "saved" && u.Symbol.EndsWith(".OneBlockStreams", StringComparison.Ordinal) && u.Roots.Contains("CoarseRiverRules") && u.Access == "read"),
            "a read of OneBlockStreams, derived from CoarseRiverRules");
        // EarthWeather sets WeatherSettings.Rules from EarthParams.WeatherModelRulesRun (EarthWeather.cs); the weather
        // command reads it in another file (EA-0119 took out WeatherRules.Hail, this check's earlier example). By the file's
        // name: the weather pilot moves it from src to src/Weather
        Check(r.RulesUses.Any(u => u.Symbol == "EarthMap.Core.WeatherSettings.Rules" && u.Access == "read" && u.Roots.Contains("WeatherModelRules") && Path.GetFileName(u.File) == "EarthWeather.Command.cs"),
            "a read of WeatherSettings.Rules traced to WeatherModelRules");
        // TerrainModel.FineRules' setter puts the value into TerrainRules.Fine; FineBounded => Fine >= 5 (EA-0119 took out
        // TerrainRules.DryLandLedge, this check's earlier example)
        Check(r.RulesUses.Any(u => u.Symbol == "EarthMap.Core.TerrainRules.FineBounded" && u.Access == "read" && u.Roots.Contains("FineElevation") && !u.File.EndsWith("TerrainRules.cs", StringComparison.Ordinal)),
            "a read of TerrainRules.FineBounded traced to FineElevation (through the model's setter)");
        // PoolLayoutFacts.RapidsReaches(int layout) is read with EarthParams.RiverPoolLayout
        Check(r.RulesNumbers.Any(n => n.Name == "RiverPoolLayout" && n.DerivedReads > 0), "RiverPoolLayout has reads through its facts");
        Check(r.RulesNumbers.Count >= 80, $"the saved int fields were found ({r.RulesNumbers.Count})");

        // EarthMapSystem.ExecuteOrder is an override (the game calls it): never reported
        Check(!r.Members.Any(m => m.Symbol.EndsWith(".ExecuteOrder", StringComparison.Ordinal)), "overrides are not reported unused");
        // the ratchet's unusedInternalMembers only rejects a rise, so an analysis that found none in Earth would pass it
        int unusedInternal = r.Members.Count(m => m.State == "unused" && (m.Bucket == "internal" || m.Bucket == "tests-only"));
        Check(unusedInternal > 0, $"Earth's own graph reports unused internal members ({unusedInternal})");

        // the components are cycles: every type in one reaches every other (checked by a search on the edge list)
        var adjacency = r.Edges.GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.Select(e => e.To).ToList());
        foreach (var c in r.Components.Take(3))
        {
            var set = new HashSet<string>(c.Types);
            var seen = new HashSet<string> { c.Types[0] };
            var queue = new Queue<string>(seen);
            while (queue.Count > 0)
                foreach (string next in adjacency.TryGetValue(queue.Dequeue(), out var list) ? list : new List<string>())
                    if (set.Contains(next) && seen.Add(next)) queue.Enqueue(next);
            Check(seen.Count == c.Size, $"component {c.Id} is strongly connected from {c.Types[0]} ({seen.Count} of {c.Size})");
        }
    }

    /// <summary>The values that may only go down (plan 5.2), today's against ratchet.json.</summary>
    static Dictionary<string, long> Values(Result r, Layers.Check layers)
    {
        // (gate G3, Codex 5) the largest cycle by types and the largest by lines are taken apart: after a cut they can be
        // different cycles (14 types of 992 lines, 13 of 7,785), and each maximum is its own ratchet value
        var core = r.Components.Where(c => c.Layer == "core").ToList();
        var adapter = r.Components.Where(c => c.Layer != "core").ToList();
        return new Dictionary<string, long>
        {
            ["coreLargestCycleTypes"] = core.Count == 0 ? 0 : core.Max(c => c.Size),
            ["coreLargestCycleLines"] = core.Count == 0 ? 0 : core.Max(c => c.Lines),
            ["adapterLargestCycleTypes"] = adapter.Count == 0 ? 0 : adapter.Max(c => c.Size),
            ["adapterLargestCycleLines"] = adapter.Count == 0 ? 0 : adapter.Max(c => c.Lines),
            ["typesInCycles"] = r.All.CyclicTypes,
            ["coreToAdapterEdges"] = r.CoreToAdapterEdges,
            ["coreTypesUsingGame"] = r.CoreTypesUsingGame,
            ["typesOver800Lines"] = r.All.BigTypes,
            ["largestTypeLines"] = r.Types.Max(t => t.Lines),
            ["unusedInternalMembers"] = r.Members.Count(m => m.Bucket == "internal" || m.Bucket == "tests-only"),
            ["mixedPartialTypes"] = r.MixedTypes.Count,
            // phase 2 (docs/architecture/target.md): edges to a higher layer and their uses, top-level types not in their
            // target folder, edges between mechanic folders (the shared kernel left out), types in cycles across folders
            // (a measure that cannot rise when a knot is cut, gate G3)
            ["layerViolations"] = layers?.Violations.Count ?? long.MaxValue,
            ["layerViolationUses"] = layers?.ViolationUses ?? long.MaxValue,
            ["typesNotInTargetFolder"] = layers?.Misplaced ?? long.MaxValue,
            ["crossMechanicEdges"] = layers?.CrossMechanicEdges ?? long.MaxValue,
            ["typesInCrossFolderCycles"] = layers?.TypesInCrossFolderCycles ?? long.MaxValue,
        };
    }

    /// <summary>
    /// (review 4) The ratchet is enforced: every value must be in ratchet.json and none may be above it; a missing file, a
    /// missing value or a value that is not a number fails. --write is the separate mode that records today's values (into
    /// the source folder's ratchet.json, for a commit of its own); it checks nothing against the old file.
    /// </summary>
    static void Ratchet(Result r, Layers.Check layers, string root, bool write)
    {
        string source = Path.Combine(root, "tests", "DepGraphTests", "ratchet.json");
        var now = Values(r, layers);
        // (coordinator's decision after the second Codex pass) the rules-read count is an inventory for the audit's
        // rules-number table, not a ratchet: a static count cannot be exact (tools/DepGraph/README.md, its blind spots)
        var reads = r.RulesUses.Where(u => u.Access == "read" || u.Access == "readwrite").ToList();
        Console.WriteLine($"advisory, not enforced: {reads.Count} reads of saved rules numbers and values derived from them, in {reads.Select(u => u.File).Distinct().Count()} files (rules-uses.tsv; see tools/DepGraph/README.md for what the count cannot see)");
        if (write)
        {
            var json = new JsonObject
            {
                ["comment"] = "SU-0013 plan 5.2: values of tools/DepGraph that may only go down, enforced by tests/DepGraphTests. Written by tests/DepGraphTests --write; change it in a commit of its own, with the reason.",
                ["commit"] = r.Commit,
                ["sources"] = r.SourceHash,
                ["values"] = new JsonObject(now.Select(kv => new KeyValuePair<string, JsonNode>(kv.Key, JsonValue.Create(kv.Value)))),
                ["inPlaceComment"] = "Top-level types in their target folder (docs/architecture/type-layers.tsv): each must stay there (gate G3).",
                ["inPlace"] = new JsonArray(InPlace(layers).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
                ["todayFilesComment"] = "The files still in today's layout (src, src/Core/...): the list only shrinks; a file there that is not on it fails (gate G3, second round).",
                ["todayFiles"] = new JsonArray(Layers.TodayFiles(r).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
                ["gameFreeComment"] = "Every type compiled game-free (in a Core folder): each must stay game-free (gate G3, second round, Codex 3).",
                ["gameFree"] = new JsonArray(GameFree(r).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
            };
            File.WriteAllText(source, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
            Console.WriteLine("recorded today's values in " + source + " (nothing checked against the ratchet in --write)");
            return;
        }

        // the copy built beside the tests (the ruler's), else the root's
        string path = Path.Combine(AppContext.BaseDirectory, "ratchet.json");
        if (!File.Exists(path)) path = source;
        JsonObject saved = null;
        try { saved = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null; } catch (Exception e) { Console.Error.WriteLine("ratchet.json unreadable: " + e.Message); }
        if (!Check(saved?["values"] is JsonObject, "the ratchet's values (" + path + ")")) return;
        var was = (JsonObject)saved["values"];

        Console.WriteLine();
        Console.WriteLine($"{"ratchet value",-28} {"recorded",10} {"now",10}");
        foreach (var kv in now)
        {
            long? before = null;
            if (was.TryGetPropertyValue(kv.Key, out var node) && node is JsonValue v && v.TryGetValue(out long n)) before = n;
            string mark = before == null ? "MISSING" : kv.Value > before ? "ABOVE" : kv.Value < before ? "below (lower the ratchet with --write)" : "";
            Console.WriteLine($"{kv.Key,-28} {(before?.ToString() ?? "-"),10} {kv.Value,10}  {mark}");
            Check(before != null, $"ratchet value {kv.Key} is recorded");
            if (before != null) Check(kv.Value <= before, $"ratchet value {kv.Key} at most its recorded {before} (now {kv.Value})");
        }
        foreach (var extra in was.Select(x => x.Key).Where(k => !now.ContainsKey(k)))
            Check(false, $"ratchet.json holds {extra}, which the test no longer measures");

        // (gate G3) progress per type, not only as a total: a type recorded in its target folder must still be there
        var inPlace = new HashSet<string>(InPlace(layers));
        if (Check(saved["inPlace"] is JsonArray, "the ratchet's list of types in their target folder"))
            foreach (var node in (JsonArray)saved["inPlace"])
            {
                string n = node?.GetValue<string>();
                Check(n != null && inPlace.Contains(n), $"{n} was in its target folder and is not any more");
            }
        // (gate G3, second round, A) a file in today's layout must be one of the files recorded there
        if (Check(saved["todayFiles"] is JsonArray, "the ratchet's list of files in today's layout"))
            foreach (string f in NotRecorded(Layers.TodayFiles(r), ((JsonArray)saved["todayFiles"]).Select(x => x?.GetValue<string>())))
                Check(false, $"{f} is in today's layout (src, src/Core/...) but not one of the files recorded there: a new or renamed file goes to its mechanic folder");
        // (gate G3, second round, Codex 3) the game-free inventory: a type compiled game-free stays game-free
        if (Check(saved["gameFree"] is JsonArray, "the ratchet's list of game-free types"))
            foreach (string n in NotRecorded(((JsonArray)saved["gameFree"]).Select(x => x?.GetValue<string>()), GameFree(r)))
                Check(false, $"{n} was compiled game-free (in a Core folder) and is not any more, or is gone");
    }

    /// <summary>Files in today's layout that the record does not hold: new ones, or renamed inside today's layout.</summary>
    static List<string> NotRecorded(IEnumerable<string> today, IEnumerable<string> recorded)
    {
        var known = new HashSet<string>(recorded, StringComparer.Ordinal);
        return today.Where(f => !known.Contains(f)).ToList();
    }

    /// <summary>
    /// (gate G3 round 2, Codex 5) docs/architecture/numbers-in-code.tsv stays well formed: every row has the header's
    /// columns, a known action, and a status that fits it (kept for keep; open or "done &lt;commit&gt;" otherwise). Which rows
    /// are done is the areas' reviews' business; that the file cannot rot silently is this test's.
    /// </summary>
    /// <summary>
    /// (SU-0013 weather pilot; target.md section 11 point 4, plan 5.5) The page-names check: every `Type.Member` a mechanic's
    /// page (src/&lt;Mechanic&gt;/README.md) names in backticks exists in the graph. A span whose whole text is a dotted path of
    /// capitalised names (an argument list after it allowed, a leading EarthMap. or Core. dropped) is a name: its first part
    /// must be one of Earth's types, each next part a type nested in it, the last a member or a nested type. Spans of other
    /// shapes (file names, commands, paths, lower-case words) are not names. That a page's words are true stays review.
    /// </summary>
    static void PageChecks(Result r, string root)
    {
        // the check itself, on a page made up here
        var fx = new List<TypeNode>
        {
            new TypeNode { Name = "Fx.Alpha", MemberNames = new List<string> { "Beta", "Gamma" } },
            new TypeNode { Name = "Fx.Alpha.Inner", Outer = "Fx.Alpha", MemberNames = new List<string> { "Field" } },
        };
        var bad = PageNameProblems("`Alpha.Beta` and `Alpha.Beta(x, y)`, `Alpha.Gone`, `Missing.Thing`, `Alpha.Inner.Field`, `Alpha.Inner`, `Alpha.Inner.Nope`, `alpha.cs`, `/earth cost`, `Alpha.Rain.cs`", fx);
        Check(bad.SequenceEqual(new[] { "Alpha.Gone", "Missing.Thing", "Alpha.Inner.Nope" }),
            "page names: a made-up page's missing member, unknown type and missing nested member are found, and only those (found: " + string.Join(", ", bad) + ")");

        // every mechanic has its page, so that a reader can start there (AGENTS.md, "Adding or changing a mechanic")
        var missingFx = PageListProblems(new[] { "Told", "New", "Old", "Done" }, new[] { "Told", "Done" }, new[] { "Old", "Done", "Gone" });
        Check(missingFx.Count == 3 && missingFx[0].StartsWith("src/New has no page", StringComparison.Ordinal) && missingFx[1].StartsWith("src/Done has its page", StringComparison.Ordinal)
            && missingFx[2].StartsWith("src/Gone", StringComparison.Ordinal), "pages: a new folder without a page, and a listed folder that has one or is gone, are found, and only those (found: " + string.Join("; ", missingFx) + ")");
        string src = Path.Combine(root, "src");
        var folders = Directory.GetDirectories(src).Where(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories).Any()).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        foreach (string problem in PageListProblems(folders, folders.Where(n => File.Exists(Path.Combine(src, n, "README.md")) && !string.IsNullOrWhiteSpace(File.ReadAllText(Path.Combine(src, n, "README.md")))), NoPageYet))
            Check(false, "pages: " + problem);
        var pages = Directory.GetDirectories(src).Select(d => Path.Combine(d, "README.md")).Where(File.Exists).OrderBy(p => p, StringComparer.Ordinal).ToList();
        int names = 0;
        foreach (string page in pages)
        {
            string text = File.ReadAllText(page);
            names += PageNames(text).Count();
            foreach (string missing in PageNameProblems(text, r.Types))
                Check(false, $"page names: {Path.GetRelativePath(root, page).Replace(Path.DirectorySeparatorChar, '/')} names `{missing}`, which is not in the graph");
        }
        Console.WriteLine($"page names: {names} Type.Member names on {pages.Count} mechanic pages");
    }

    /// <summary>The folders that had no page when the check came (13 December 2026). The list only shrinks: whoever works in
    /// one of them writes its page and takes it off.</summary>
    static readonly string[] NoPageYet = { "Climate", "Companions", "Data", "Diagnostics", "Kernel", "Looks", "Mod" };

    static List<string> PageListProblems(IReadOnlyCollection<string> folders, IEnumerable<string> withPage, IReadOnlyCollection<string> noPageYet)
    {
        var paged = withPage.ToHashSet(StringComparer.Ordinal);
        var problems = folders.Where(n => !paged.Contains(n) && !noPageYet.Contains(n)).Select(n => $"src/{n} has no page: write src/{n}/README.md before its code").ToList();
        foreach (string n in noPageYet)
            if (paged.Contains(n)) problems.Add($"src/{n} has its page now: take it off NoPageYet");
            else if (!folders.Contains(n)) problems.Add($"src/{n} is gone: take it off NoPageYet");
        return problems;
    }

    static readonly Regex Backticked = new Regex("`([^`\n]+)`", RegexOptions.Compiled);
    static readonly Regex DottedName = new Regex(@"^[A-Z]\w*(\.[A-Z]\w*)+$", RegexOptions.Compiled);

    /// <summary>The names a page gives in backticks (see <see cref="PageChecks"/>), in order.</summary>
    static IEnumerable<string> PageNames(string text)
    {
        foreach (Match m in Backticked.Matches(text))
        {
            string span = m.Groups[1].Value.Trim();
            int paren = span.IndexOf('(');
            if (paren > 0 && span.EndsWith(")", StringComparison.Ordinal)) span = span[..paren];
            if (span.StartsWith("EarthMap.", StringComparison.Ordinal)) span = span["EarthMap.".Length..];
            if (span.StartsWith("Core.", StringComparison.Ordinal)) span = span["Core.".Length..];
            if (DottedName.IsMatch(span)) yield return span;
        }
    }

    /// <summary>The names of a page that are not in the graph: an unknown first type, or a part that is neither a nested
    /// type nor (last) a member of the type before it.</summary>
    static List<string> PageNameProblems(string text, IReadOnlyList<TypeNode> types)
    {
        static string Simple(string full) => full[(full.LastIndexOf('.') + 1)..];
        var bySimple = types.GroupBy(t => Simple(t.Name)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var nested = types.Where(t => t.Outer != null).GroupBy(t => t.Outer).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (string name in PageNames(text))
        {
            var parts = name.Split('.');
            // the first part: a top-level type or a nested one named alone
            if (!bySimple.TryGetValue(parts[0], out var at)) { problems.Add(name); continue; }
            bool ok = true;
            for (int i = 1; i < parts.Length && ok; i++)
            {
                var inner = at.SelectMany(t => nested.TryGetValue(t.Name, out var n) ? n : new List<TypeNode>()).Where(n => Simple(n.Name) == parts[i]).ToList();
                if (inner.Count > 0) { at = inner; continue; }
                ok = i == parts.Length - 1 && at.Any(t => t.MemberNames.Contains(parts[i]));
            }
            if (!ok) problems.Add(name);
        }
        return problems;
    }

    static void NumbersChecks(string root)
    {
        string path = Path.Combine(root, "docs", "architecture", "numbers-in-code.tsv");
        if (!Check(File.Exists(path), "docs/architecture/numbers-in-code.tsv exists")) return;
        var lines = File.ReadAllLines(path).Where(l => !l.StartsWith("#", StringComparison.Ordinal) && l.Length > 0).ToList();
        string[] header = { "area", "number", "meaning", "class", "proposal", "place", "action", "status" };
        if (!Check(lines.Count > 0 && lines[0].Split('\t').SequenceEqual(header), "numbers-in-code.tsv has the columns " + string.Join(", ", header))) return;
        var actions = new Dictionary<string, int>();
        int open = 0, bad = 0;
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i].Split('\t');
            bool ok = c.Length == header.Length && Regex.IsMatch(c[0], "^A[0-3][0-9]$")
                && (c[6] == "move" || c[6] == "name" || c[6] == "decide" || c[6] == "keep")
                && (c[6] == "keep" ? c[7] == "kept" : c[7] == "open" || Regex.IsMatch(c[7], "^done [0-9a-f]{7,40}$") || (c[6] == "decide" && c[7] == "kept"));
            if (!ok && bad++ < 5) Console.Error.WriteLine($"numbers-in-code.tsv row {i}: {lines[i].Substring(0, Math.Min(120, lines[i].Length))}");
            if (c.Length == header.Length) { actions[c[6]] = actions.TryGetValue(c[6], out int n) ? n + 1 : 1; if (c[7] == "open") open++; }
        }
        Check(bad == 0, $"every row of numbers-in-code.tsv has {header.Length} columns, a known action and a status that fits it ({bad} do not)");
        Console.WriteLine($"numbers in code: {lines.Count - 1} rows, {open} open ({string.Join(", ", actions.OrderBy(a => a.Key).Select(a => a.Key + " " + a.Value))})");
    }

    static IEnumerable<string> GameFree(Result r) =>
        r.Types.Where(t => t.Layer == "core").Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal);

    static IEnumerable<string> InPlace(Layers.Check layers) =>
        layers == null ? Enumerable.Empty<string>() : layers.Placements.Where(p => p.Outer == null && p.InPlace).Select(p => p.Type).OrderBy(n => n, StringComparer.Ordinal);
}
