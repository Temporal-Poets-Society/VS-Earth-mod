using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace DepGraph
{
    /// <summary>
    /// SU-0013 phase 0, plan section 5.2: Earth's dependency graph by the compiler.
    /// <code>dotnet run -c Release --project tools\DepGraph -- [root] [--out folder] [--game folder] [--runtime folder] [--config file] [--write-layers]</code>
    /// Writes depgraph.json (everything), depgraph-report.md (the short report), rules-uses.tsv (every read of a saved rules
    /// number with file:line) and unused-members.tsv. Read-only on the sources. Exit 0; 1 when it found a problem (an #if or
    /// #elif, a layer problem, an unexplained violation); 2 when the sources do not compile.
    /// When the root holds docs/architecture/target.md (SU-0013 phase 2) it also checks the graph against that target and
    /// writes layers-report.txt and type-layers.tsv to the output folder; --write-layers writes the table into
    /// docs/architecture/type-layers.tsv of the root as well (a commit of its own, with the target change that made it).
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var options = new Options { Root = null };
            string outDir = null;
            bool writeLayers = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--out": outDir = args[++i]; break;
                    case "--game": options.GamePath = args[++i]; break;
                    case "--runtime": options.RuntimeDir = args[++i]; break;
                    case "--config": options.ConfigPath = args[++i]; break;
                    case "--write-layers": writeLayers = true; break;
                    default: options.Root = args[i]; break;
                }
            }
            options.Root ??= FindRoot();
            options.GamePath ??= DefaultGame(options.Root);
            // output is disposable and stays out of the repository (C:\VS mods\AGENTS.md)
            outDir ??= Directory.Exists(@"C:\VS mods\work") ? Path.Combine(@"C:\VS mods\work", "depgraph-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"))
                : Path.Combine(Path.GetTempPath(), "earth-depgraph");

            Result result;
            var started = DateTime.UtcNow;
            try { result = Analyzer.Run(options); }
            catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); return 2; }
            Write(result, outDir);
            Console.WriteLine(Report.Summary(result));
            foreach (string d in result.ConditionalDirectives)
                Console.WriteLine("PROBLEM conditional compilation, which the tool does not evaluate (it parses without symbols): " + d);
            // (gate G3, round 4, Codex) the standalone run fails like the test does: on conditional compilation, a layer
            // problem or an unexplained violation (exit 1; 2 stays "does not compile")
            bool failed = result.ConditionalDirectives.Count > 0;
            string target = Path.Combine(options.Root, Layers.TargetPath);
            if (File.Exists(target))
            {
                var check = Layers.Run(result, Layers.Read(target), Path.Combine(options.Root, "docs", "REFLECTION-SURFACE.md"));
                string report = Layers.Report(check, Layers.Read(target));
                File.WriteAllText(Path.Combine(outDir, "layers-report.txt"), report + string.Concat(check.Problems.Select(p => "PROBLEM " + p + "\n")));
                File.WriteAllText(Path.Combine(outDir, "type-layers.tsv"), check.Table);
                Console.WriteLine(report.Split('\n')[0]);
                foreach (string p in check.Problems) Console.WriteLine("PROBLEM " + p);
                foreach (var v in check.Violations.Where(v => v.Step == null)) Console.WriteLine($"PROBLEM layer violation with no explanation: {v.From} -> {v.To} at {v.At}");
                failed |= check.Problems.Count > 0 || check.Unexplained > 0;
                if (writeLayers)
                {
                    File.WriteAllText(Path.Combine(options.Root, Layers.TablePath), check.Table);
                    Console.WriteLine("wrote " + Layers.TablePath);
                }
            }
            else if (writeLayers) { Console.Error.WriteLine("no " + Layers.TargetPath + " under " + options.Root); return 2; }
            Console.WriteLine($"written to {outDir} in {(DateTime.UtcNow - started).TotalSeconds:0} s");
            if (failed) Console.WriteLine("FAIL: problems above (exit 1)");
            return failed ? 1 : 0;
        }

        public static void Write(Result result, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var json = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            File.WriteAllText(Path.Combine(outDir, "depgraph.json"), JsonSerializer.Serialize(result, json));
            File.WriteAllText(Path.Combine(outDir, "depgraph-report.md"), Report.Markdown(result));

            var uses = new StringBuilder("file\tline\tkind\taccess\tsymbol\troots\ttype\tmember\tmixed\n");
            foreach (var u in result.RulesUses)
                uses.Append(u.File).Append('\t').Append(u.Line).Append('\t').Append(u.Kind).Append('\t').Append(u.Access).Append('\t').Append(u.Symbol)
                    .Append('\t').Append(string.Join(",", u.Roots)).Append('\t').Append(u.Type).Append('\t').Append(u.Member).Append('\t').Append(u.Mixed ? "mixed" : "").Append('\n');
            File.WriteAllText(Path.Combine(outDir, "rules-uses.tsv"), uses.ToString());

            var members = new StringBuilder("bucket\tstate\tkind\taccess\tsymbol\tat\n");
            foreach (var m in result.Members)
                members.Append(m.Bucket).Append('\t').Append(m.State).Append('\t').Append(m.Kind).Append('\t').Append(m.Access).Append('\t').Append(m.Symbol).Append('\t').Append(m.At).Append('\n');
            File.WriteAllText(Path.Combine(outDir, "unused-members.tsv"), members.ToString());
        }

        static string FindRoot()
        {
            for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "EarthMap.csproj"))) return d.FullName;
            throw new DirectoryNotFoundException("No EarthMap.csproj above the current folder: pass the Earth root.");
        }

        /// <summary>The game as EarthMap.csproj finds it: VINTAGE_STORY, else .local\vs, else %APPDATA%\Vintagestory.</summary>
        public static string DefaultGame(string root)
        {
            string env = Environment.GetEnvironmentVariable("VINTAGE_STORY");
            if (!string.IsNullOrEmpty(env)) return env;
            string local = Path.Combine(root, ".local", "vs");
            if (File.Exists(Path.Combine(local, "VintagestoryAPI.dll"))) return local;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        }
    }

    public static class Report
    {
        public static string Summary(Result r) =>
            $"{r.All.Files} files, {r.All.Types} types, {r.All.Edges} edges. Core: {r.Core.Types} types, largest cycle {r.Core.LargestComponent} types " +
            $"({r.Core.LargestComponentLines} lines). Adapters: {r.Adapter.Types} types, largest cycle {r.Adapter.LargestComponent} " +
            $"({r.Adapter.LargestComponentLines} lines). Saved rules numbers {r.RulesNumbers.Count}, their uses {r.RulesUses.Count}. " +
            $"Unused members {r.Members.Count}.";

        public static string Markdown(Result r)
        {
            var s = new StringBuilder();
            s.AppendLine("# Earth's type graph (tools/DepGraph)");
            s.AppendLine();
            s.AppendLine($"Commit `{r.Commit}`, sources SHA-256 `{r.SourceHash}`. {r.Compiler}; game {r.Game}. Generated; do not edit.");
            s.AppendLine();
            s.AppendLine("## Totals");
            s.AppendLine();
            s.AppendLine("| | Files | Types | Lines in types | Edges inside | Types in cycles | Cycles | Largest cycle (types, lines) | Types over " + "the size limit |");
            s.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            void Row(string name, Totals t) => s.AppendLine($"| {name} | {t.Files} | {t.Types} | {t.TypeLines} | {t.Edges} | {t.CyclicTypes} | {t.Components} | {t.LargestComponent}, {t.LargestComponentLines} | {t.BigTypes} |");
            Row("all", r.All); Row("Core", r.Core); Row("adapters", r.Adapter);
            s.AppendLine();
            s.AppendLine($"Core to adapter edges: **{r.CoreToAdapterEdges}**; Core types using a game assembly: **{r.CoreTypesUsingGame}**; partial types with parts in and outside Core: **{r.MixedTypes.Count}** (all must stay 0; a type with any part in Core gets Core's checks).");
            s.AppendLine();
            s.AppendLine("Every named type is a node, nested types included (an outer type and its nested type can form a cycle). " +
                "A type's lines are its declarations with its nested types; the totals and the cycles add each type's own lines once.");
            s.AppendLine();
            s.AppendLine("### The same sources as other graphs (to say where the numbers come from)");
            s.AppendLine();
            s.AppendLine("| Graph | Nodes | Edges | Core's largest cycle (its own subgraph) | Adapters' largest cycle (their own subgraph) | Largest cycle, both layers |");
            s.AppendLine("| --- | --- | --- | --- | --- | --- |");
            var coreBig = r.Components.Where(c => c.Layer != "adapter").OrderByDescending(c => c.Size).FirstOrDefault();
            var adapterBig = r.Components.Where(c => c.Layer == "adapter").OrderByDescending(c => c.Size).FirstOrDefault();
            s.AppendLine($"| this graph: compiler edges, every named type a node | {r.All.Types} | {r.All.Edges} | {coreBig?.Size ?? 0} types, {coreBig?.Lines ?? 0} lines | {adapterBig?.Size ?? 0} types, {adapterBig?.Lines ?? 0} lines | {r.All.LargestComponent} |");
            foreach (var g in r.Comparison)
                s.AppendLine($"| {g.Graph} | {g.Nodes} | {g.Edges} | {g.CoreLargestCycle} types, {g.CoreLargestCycleLines} lines | {g.AdapterLargestCycle} types, {g.AdapterLargestCycleLines} lines | {g.MixedLargestCycle} |");
            s.AppendLine();

            s.AppendLine("## Cycles (strongly connected components)");
            s.AppendLine();
            foreach (var c in r.Components)
            {
                var shown = c.Types.Take(c.Size > 30 ? 25 : c.Size);
                s.AppendLine($"- **{c.Id}** ({c.Layer}): {c.Size} types, {c.Lines} lines: {string.Join(", ", shown)}{(c.Size > 30 ? $", and {c.Size - 25} more (depgraph.json)" : "")}");
            }
            s.AppendLine();

            s.AppendLine("## Hubs");
            s.AppendLine();
            s.AppendLine("| Used by most types | In | Out | Lines | | Uses most types | Out | In | Lines |");
            s.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            var byIn = r.Types.OrderByDescending(t => t.In).ThenBy(t => t.Name, StringComparer.Ordinal).Take(15).ToList();
            var byOut = r.Types.OrderByDescending(t => t.Out).ThenBy(t => t.Name, StringComparer.Ordinal).Take(15).ToList();
            for (int i = 0; i < 15; i++)
                s.AppendLine($"| `{byIn[i].Name}` | {byIn[i].In} | {byIn[i].Out} | {byIn[i].Lines} | | `{byOut[i].Name}` | {byOut[i].Out} | {byOut[i].In} | {byOut[i].Lines} |");
            s.AppendLine();

            s.AppendLine("## Largest types (all partial files and nested types together)");
            s.AppendLine();
            s.AppendLine("| Type | Layer | Lines | Files | Members | Cycle |");
            s.AppendLine("| --- | --- | --- | --- | --- | --- |");
            foreach (var t in r.Types.OrderByDescending(t => t.Lines).ThenBy(t => t.Name, StringComparer.Ordinal).Take(25))
                s.AppendLine($"| `{t.Name}` | {t.Layer} | {t.Lines} | {t.Files.Count} | {t.Members} | {(t.Component == 0 ? "" : t.Component.ToString())} |");
            s.AppendLine();

            s.AppendLine("## Saved rules numbers and their reads");
            s.AppendLine();
            s.AppendLine("**Advisory, not enforced:** an inventory for the audit's rules-number table. The count cannot be exact: it does not " +
                "follow numbers mixed with data, members of plain structs (SettleRules' flags), strings (RiverFlowData.FileNameFor), objects, " +
                "collections or lambdas, and summarises Earth's methods once for all callers. The audit checks rules use by reading the code. " +
                "tools/DepGraph/README.md lists the blind spots.");
            s.AppendLine();
            int saved = r.RulesUses.Count(u => u.Kind == "saved" && u.Access != "write" && u.Access != "nameof");
            int facts = r.RulesUses.Count(u => u.Kind == "fact" && u.Access != "write");
            int derived = r.RulesUses.Count(u => u.Kind == "derived" && u.Access != "write");
            s.AppendLine($"{r.RulesNumbers.Count} saved int fields ({r.RulesNumbers.Count(n => n.Group == "named")} named Rules or Version). " +
                $"Reads: {saved} of the saved fields themselves, {facts} of rules facts, {derived} of other values computed only from rules numbers, " +
                $"in {r.RulesUses.Where(u => u.Access != "write").Select(u => u.File).Distinct().Count()} files. Every one with file:line: `rules-uses.tsv`.");
            s.AppendLine();
            s.AppendLine("| Number | ProtoMember | Reads of the field | Reads of values from it | Writes | Types reading | Files reading |");
            s.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
            foreach (var n in r.RulesNumbers.OrderByDescending(n => n.SavedReads + n.DerivedReads).ThenBy(n => n.Name, StringComparer.Ordinal))
                s.AppendLine($"| {n.Name} | {n.ProtoMember} | {n.SavedReads} | {n.DerivedReads} | {n.Writes} | {n.ReadingTypes} | {n.ReadingFiles} |");
            s.AppendLine();

            s.AppendLine("## Members nothing in src reads");
            s.AppendLine();
            s.AppendLine("By the compiler, in `src` only. Buckets say why one may still be needed: attributed (serialised, Harmony, ...), " +
                "named-in-string (reflection by name), contract (named in docs/REFLECTION-SURFACE.md), public (another mod may bind it), " +
                "tests-only (named in tests/ or tools/), internal (nothing found: a candidate for removal, after a look). Every one: `unused-members.tsv`.");
            s.AppendLine();
            s.AppendLine("| Bucket | Unused | Write-only |");
            s.AppendLine("| --- | --- | --- |");
            foreach (var g in r.Members.GroupBy(m => m.Bucket).OrderBy(g => g.Key, StringComparer.Ordinal))
                s.AppendLine($"| {g.Key} | {g.Count(m => m.State == "unused")} | {g.Count(m => m.State == "write-only")} |");
            s.AppendLine();
            s.AppendLine($"Top-level types no other type names: {r.UnreferencedTypes.Count} (most are found by the game through their base type).");
            return s.ToString();
        }
    }
}
