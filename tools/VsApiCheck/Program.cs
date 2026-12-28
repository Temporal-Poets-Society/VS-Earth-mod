using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace VsApiCheck
{
    /// <summary>
    /// SU-0013 phase 0 (plan 5.4, 8.2 step 7): Earth's game surface on one game version.
    /// <code>dotnet run -c Release --project tools\VsApiCheck -p:VintageStoryPath=&lt;game&gt; -- --earth-root &lt;root&gt;
    ///   --earth-dll &lt;EarthMap.dll&gt; --base-game &lt;the game Earth is built for&gt; --out &lt;folder&gt;</code>
    /// 1. PatchVanilla's tables, each bound as Earth binds it, on a Harmony id of its own: every line (a target that does not
    ///    bind, a transpiler that misses its code) and the features left off. PatchVanillaTests stops at its first failure;
    ///    this goes on.
    /// 2. The patches outside the tables (harmony.Patch in the weather and elsewhere): read from the sources, patched for real.
    /// 3. Every member of the game Earth looks up by name (AccessTools, Type.Get*, TypeByName): read from the sources, looked
    ///    up in this game's assemblies.
    /// 4. Earth's sources compiled against this game: the errors (what the port must change in code that names the game).
    /// Writes vsapi-&lt;version&gt;.json and .md. Exit 0 (it reports; Check-VsApi.ps1 compares two games).
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var a = new Dictionary<string, string>();
            for (int i = 0; i + 1 < args.Length; i += 2) a[args[i].TrimStart('-')] = args[i + 1];
            string root = Path.GetFullPath(a.GetValueOrDefault("earth-root", Directory.GetCurrentDirectory()));
            string dll = a.GetValueOrDefault("earth-dll", Path.Combine(root, "bin", "Release", "mod", "EarthMap.dll"));
            string game = a.GetValueOrDefault("game", typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(x => x.Key == "VintageStoryPath").Value);
            string baseGame = a.GetValueOrDefault("base-game", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory"));
            string outDir = a.GetValueOrDefault("out", Path.Combine(Path.GetTempPath(), "earth-vsapi"));
            Directory.CreateDirectory(outDir);

            var rt = new Runtime(game, dll);
            if (args.Contains("--asset-self-test"))
            {
                // its fixture goes under the run's own folder, never the system's temporary one
                if (!a.ContainsKey("out")) { Console.Error.WriteLine("--asset-self-test needs --out <folder>"); return 2; }
                return AssetSelfTest.Run(outDir);
            }
            if (args.Contains("--self-test")) return SelfTest.Run(rt);
            string version = rt.GameVersion;
            Console.WriteLine($"game {version} in {game}; Earth {dll}; sources {root}; base game {baseGame}");

            // the sources as Earth is built (base game): what Earth looks up and patches
            var baseCompilation = Static.Compile(root, baseGame, out var rel);
            var baseErrors = Static.Errors(baseCompilation, rel);
            if (baseErrors.Count > 0) Console.Error.WriteLine($"warning: the sources have {baseErrors.Count} errors against the base game; the lookups may be incomplete");
            var lookups = Static.Lookups(baseCompilation, rel, out var unread);
            var direct = Static.DirectPatches(baseCompilation, rel);

            // the same sources against this game
            var target = Static.Compile(root, game, out var relTarget);
            var errors = Static.Errors(target, relTarget);
            var baseObsolete = new HashSet<string>(Static.Errors(baseCompilation, rel, true).Where(e => e.Id != "CS0000").Select(e => e.Id + e.At + e.Message));
            var newObsolete = Static.Errors(target, relTarget, true).Where(e => e.Id == "CS0618" || e.Id == "CS0612").Where(e => !baseObsolete.Contains(e.Id + e.At + e.Message)).ToList();

            // the lookups whose type is not a constant, resolved by hand (dynamic-lookups.json); each listed file must still
            // hold a lookup the reader could not resolve, or the entry is stale
            var dynamic = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "dynamic-lookups.json"))).RootElement;
            var transpilerChecks = new List<(string What, string Problem, int Reads)>();
            foreach (var e in dynamic.GetProperty("lookups").EnumerateArray())
            {
                string file = e.GetProperty("at").GetString();
                var l = new Lookup
                {
                    Kind = e.GetProperty("kind").GetString(), Type = e.GetProperty("type").GetString(), Member = e.GetProperty("member").GetString(),
                    Parameters = e.TryGetProperty("parameters", out var ps) ? ps.EnumerateArray().Select(x => x.GetString()).ToList() : null,
                    FieldType = e.TryGetProperty("fieldType", out var ft) ? ft.GetString() : null,
                    // (review 6) the call Earth makes, replayed as it is
                    Via = e.GetProperty("via").GetString(), Flags = e.TryGetProperty("flags", out var fl) ? fl.GetInt32() : (int?)null,
                    At = file + " (by hand)", Assembly = "by hand",
                };
                bool stale = !unread.Any(u => u.StartsWith(file + ":", StringComparison.Ordinal)) && !direct.Any(d => d.Dynamic != null && d.At.StartsWith(file + ":", StringComparison.Ordinal));
                if (e.TryGetProperty("patch", out var patch))
                {
                    var dp = new DirectPatch { At = file + " (by hand)", Original = l };
                    foreach (var kv in patch.EnumerateObject()) dp.Patches[kv.Name] = kv.Value.GetString();
                    direct.Add(dp);
                }
                else
                {
                    lookups.Add(l);
                    if (stale) l.Problem = "STALE: " + file + " has no lookup left that only a hand entry resolves";
                }
            }
            foreach (var e in dynamic.GetProperty("transpilerChecks").EnumerateArray())
            {
                string reader = e.GetProperty("reader").GetString();
                string problem = rt.WindReads(reader, out int reads, out string readerMethod);
                string what = (readerMethod ?? "?") + " (VanillaWindVector." + reader + ")";
                transpilerChecks.Add((what, problem, reads));
            }

            var assetPatches = AssetPatches.Check(root, game);
            // (review 7) the replaced vanilla handlers, verified in the game's IL before the tables bind to them
            rt.VerifyRegistrations(dynamic.GetProperty("replacedHandlers").EnumerateArray().Select(e => (e.GetProperty("type").GetString(), e.GetProperty("pass").GetString())));
            var tables = rt.Tables();
            foreach (var l in lookups) l.Problem ??= rt.Check(l);
            foreach (var p in direct) p.Problem = rt.Apply(p);

            var result = new
            {
                Game = version, GamePath = game, EarthDll = dll, EarthDllSha256 = Sha(dll), Root = root,
                Tables = tables, DirectPatches = direct, Lookups = lookups, UnreadLookups = unread,
                CompileErrors = errors, NewObsoleteWarnings = newObsolete,
                TranspilerChecks = transpilerChecks.Select(t => new { t.What, t.Problem, t.Reads }).ToList(),
                AssetPatches = assetPatches,
                ReplacedHandlers = rt.Registrations,
            };
            string json = Path.Combine(outDir, "vsapi-" + version + ".json");
            File.WriteAllText(json, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            string md = Path.Combine(outDir, "vsapi-" + version + ".md");
            File.WriteAllText(md, Markdown(version, tables, direct, lookups, unread, errors, newObsolete, transpilerChecks, assetPatches, rt.Registrations));

            int tableLines = tables.Sum(t => t.Lines.Count) + tables.Count(t => t.Error != null);
            int notChecked = tables.Sum(t => t.NotCheckedOffline.Count);
            Console.WriteLine($"tables: {tables.Count}, features {tables.Sum(t => t.Features)}, on {tables.Sum(t => t.FeaturesOn)}, lines {tableLines}, handler-list replacements not checked offline {notChecked} ({tables.Sum(t => t.FeaturesNotChecked)} features off only for that); " +
                $"direct patches {direct.Count} ({direct.Count(p => p.Problem != null)} fail, {direct.Count(p => p.Dynamic != null)} not read); " +
                $"lookups {lookups.Count} ({lookups.Count(l => l.Problem != null && l.Problem != Runtime.OtherMod)} fail, {lookups.Count(l => l.Problem == Runtime.OtherMod)} of other mods; {unread.Count} not constant); " +
                $"wind transpiler checks {transpilerChecks.Count} ({transpilerChecks.Count(t => t.Problem != null)} miss); compile errors {errors.Count}; new obsolete {newObsolete.Count}; " +
                $"asset patch ops {assetPatches.Count} ({assetPatches.Count(p => p.Problem != null && !p.Problem.StartsWith("skipped") && !p.Problem.StartsWith(AssetPatches.Unverified))} fail, {assetPatches.Count(p => p.Problem?.StartsWith(AssetPatches.Unverified) == true)} unverified, {assetPatches.Count(p => p.Problem?.StartsWith("skipped") == true)} skipped)");
            Console.WriteLine("written " + json + " and " + md);
            return 0;
        }

        static string Sha(string path)
        {
            using var s = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)).ToLowerInvariant();
        }

        static string Markdown(string version, List<TableResult> tables, List<DirectPatch> direct, List<Lookup> lookups, List<string> unread,
            List<CompileError> errors, List<CompileError> obsolete, List<(string What, string Problem, int Reads)> transpilers, List<AssetPatchResult> assetPatches,
            IReadOnlyList<Runtime.Registration> registrations)
        {
            var s = new StringBuilder();
            s.AppendLine($"# Earth's game surface on {version} (tools/VsApiCheck)").AppendLine();
            s.AppendLine("## PatchVanilla's tables").AppendLine();
            s.AppendLine("The handler lists the tables bind to are empty: the list vanilla's systems really leave needs a server " +
                "(tests/HandlerOrderProbe records it). So each replacement of a vanilla handler (GenTerra, GenBlockLayers, GenRockStrataNew) " +
                "is not checked here; its feature binds through its fallback (a Harmony prefix on the vanilla method itself) where it has one.").AppendLine();
            s.AppendLine("| Table | Features | On | Patched methods | Lines | Not checked offline |").AppendLine("| --- | --- | --- | --- | --- | --- |");
            foreach (var t in tables) s.AppendLine($"| {t.Table} | {t.Features} | {t.FeaturesOn} | {t.PatchedMethods} | {(t.Error != null ? "ERROR " + t.Error : t.Lines.Count.ToString())} | {t.NotCheckedOffline.Count} |");
            s.AppendLine();
            foreach (var t in tables.Where(t => t.Lines.Count > 0 || t.OffSilently.Count > 0 || t.NotCheckedOffline.Count > 0))
            {
                s.AppendLine($"### {t.Table}").AppendLine();
                foreach (var l in t.Lines) s.AppendLine("- " + l.Replace("Earth check on Vintage Story this game: ", ""));
                foreach (var l in t.NotCheckedOffline) s.AppendLine("- not checked offline: " + l.Replace("Earth check on Vintage Story this game: ", ""));
                foreach (var l in t.OffSilently) s.AppendLine("- off with it: " + l);
                s.AppendLine();
            }
            s.AppendLine("## Where the game registers the vanilla handlers the tables replace (static evidence only)").AppendLine();
            s.AppendLine("Found in the game's IL: a call of ChunkColumnGeneration with that method, pass and world type somewhere in the type's code. " +
                "This does not show the call runs, or runs once; it is not used for binding (second review, finding 7).").AppendLine();
            foreach (var r in registrations) s.AppendLine($"- {r.Type} ({r.Pass}): {r.Found ?? "NOT FOUND: " + r.Problem}");
            s.AppendLine();
            s.AppendLine("## Patches outside the tables").AppendLine();
            s.AppendLine("| At | Target | Patches | Result |").AppendLine("| --- | --- | --- | --- |");
            foreach (var p in direct)
                s.AppendLine($"| {p.At} | {(p.Original == null ? p.Dynamic : p.Original.Type + "." + p.Original.Member + (p.Original.Parameters == null ? "" : "(" + string.Join(", ", p.Original.Parameters) + ")"))} | " +
                    $"{string.Join("; ", p.Patches.Select(kv => kv.Key + " " + kv.Value.Split('.').Last()))} | {(p.Dynamic != null ? "not read statically (see the lookups)" : p.Problem ?? "binds")} |");
            s.AppendLine();
            s.AppendLine("## Transpilers that read vanilla's code before patching (VanillaWindVector)").AppendLine();
            foreach (var t in transpilers) s.AppendLine($"- {t.What}: {(t.Problem ?? t.Reads + " reads found")}");
            s.AppendLine();
            s.AppendLine("## Members looked up by name").AppendLine();
            s.AppendLine($"{lookups.Count} lookups of game or other mods' members ({lookups.Count(l => l.Assembly == "by hand")} of them resolved by hand), " +
                $"{lookups.Count(l => l.Problem != null && l.Problem != Runtime.OtherMod)} not found as asked; {lookups.Count(l => l.Problem == Runtime.OtherMod)} name another mod's types:").AppendLine();
            s.AppendLine("| At | Via | Member | Problem |").AppendLine("| --- | --- | --- | --- |");
            foreach (var l in lookups.Where(l => l.Problem != null && l.Problem != Runtime.OtherMod))
                s.AppendLine($"| {l.At} | {l.Via} | {l.Type}{(l.Kind == "type" ? "" : "." + l.Member)} | {l.Problem} |");
            s.AppendLine();
            s.AppendLine($"Lookups whose type or name is not a constant (not checked here): {unread.Count}.").AppendLine();
            foreach (var u in unread) s.AppendLine("- `" + u.Replace("|", "\\|") + "`");
            s.AppendLine();
            s.AppendLine($"## Earth's JSON patches of game assets: {assetPatches.Count} ops, {assetPatches.Count(p => p.Problem != null && !p.Problem.StartsWith("skipped"))} do not apply, {assetPatches.Count(p => p.Problem?.StartsWith("skipped") == true)} skipped").AppendLine();
            foreach (var p in assetPatches.Where(p => p.Problem != null && !p.Problem.StartsWith("skipped"))) s.AppendLine($"- {p.At} ({p.Op} {p.File} {p.Path}): {p.Problem}");
            s.AppendLine();
            s.AppendLine($"## Compile errors against {version}: {errors.Count}").AppendLine();
            foreach (var g in errors.GroupBy(e => e.Message).OrderBy(g => g.First().At, StringComparer.Ordinal))
                s.AppendLine($"- {g.Key} ({g.First().Id}) at {string.Join(", ", g.Select(e => e.At))}");
            s.AppendLine();
            s.AppendLine($"## Newly obsolete members used: {obsolete.Count}").AppendLine();
            foreach (var g in obsolete.GroupBy(e => e.Message)) s.AppendLine($"- {g.Key} at {string.Join(", ", g.Select(e => e.At))}");
            return s.ToString();
        }
    }
}
