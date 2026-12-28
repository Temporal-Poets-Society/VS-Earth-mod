using System.Collections.Concurrent;
using System.Diagnostics;
using EarthMap.Probing;
using EarthRuler;
using Xunit;

/// <summary>
/// What the coverage collector watches (tools/Ruler-Coverage.ps1 sets the environment). Level A over the matrix rows in
/// this process (the collector sees only the test host's own modules: child processes' coverage did not reach its file
/// in this set-up), several rows at once on threads of their own, each row's output compared with the baseline's, so the
/// coverage comes from runs that measured what the baseline holds. Level B's replay runs as a child process when a
/// baseline record is given: it is checked, but its coverage is not collected (see Ruler-Coverage.ps1).
/// </summary>
public class CoverageRuns
{
    static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException(name + " is not set (run tools/Ruler-Coverage.ps1)");

    [Fact]
    public void LevelAOverTheMatrix()
    {
        string matrix = Env("RULER_COVERAGE_MATRIX"), mod = Env("RULER_COVERAGE_MOD"), store = Env("RULER_COVERAGE_STORE");
        string which = Environment.GetEnvironmentVariable("RULER_COVERAGE_ROWS") ?? "all";
        // (SU-0013 O2) a run of the ground ruler alone
        if (which == "none") return;
        string baseline = Environment.GetEnvironmentVariable("RULER_COVERAGE_BASELINE");
        int parallel = int.TryParse(Environment.GetEnvironmentVariable("RULER_COVERAGE_PARALLEL"), out int n) && n > 0 ? n : 1;
        string outDir = Env("RULER_COVERAGE_OUT");
        Directory.CreateDirectory(outDir);
        var rows = MatrixRun.Read(matrix).Where(r => which == "all" || (which == "quick" && r.Quick) || which.Split(',').Contains(r.Name)).ToList();
        Assert.NotEmpty(rows);
        // a row whose params are another's measures the same model: once
        var unique = rows.GroupBy(r => ParamsText.Write(MatrixRun.ParamsOf(matrix, r))).Select(g => g.First()).ToList();
        var results = new ConcurrentDictionary<string, string>();
        Parallel.ForEach(unique, new ParallelOptions { MaxDegreeOfParallelism = parallel }, r =>
        {
            string text;
            // (SU-0013 O2) as the ruler's levela command writes a row (Program.cs): the measures, then the input fingerprint
            // line, which every baseline's .levela.txt ends with
            try
            {
                var probe = Probe.Offline(MatrixRun.ParamsOf(matrix, r), mod, store);
                var measured = LevelA.Measure(probe);
                measured.Add(LevelA.Inputs(probe));
                text = string.Join("\n", measured) + "\n";
            }
            catch (ProbeDataMissing e) { results[r.Name] = "MISSING " + e.Message; return; }
            catch (Exception e) { text = "levela " + LevelA.Version + "\nerror " + e.GetType().FullName + ": " + e.Message.Split('\n')[0].Trim() + "\n"; }
            string want = baseline != null && File.Exists(Path.Combine(baseline, r.Name + ".levela.txt")) ? File.ReadAllText(Path.Combine(baseline, r.Name + ".levela.txt")) : null;
            results[r.Name] = want == null ? "measured (no baseline)" : want == text ? "same" : "DIFFERENT";
        });
        File.WriteAllLines(Path.Combine(outDir, "levela-rows.txt"), results.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + " " + k.Value));
        Assert.DoesNotContain(results.Values, v => v.StartsWith("DIFFERENT") || v.StartsWith("MISSING"));
    }

    /// <summary>(SU-0013 O2's precondition: Codex's and Fable's G4 of O1, "coverage that runs the ground ruler") The ground
    /// ruler (Ground.cs) over the given matrix rows in this process, one after another (it keeps static state), each row's
    /// output compared with the ground baseline's: a row that is not the baseline's fails, so the coverage comes from runs
    /// that measured what the baseline holds. Not run when RULER_COVERAGE_GROUND_ROWS is empty.</summary>
    [Fact]
    public void GroundOverRows()
    {
        string which = Environment.GetEnvironmentVariable("RULER_COVERAGE_GROUND_ROWS");
        if (string.IsNullOrEmpty(which)) return;
        // the game's DLLs from its folder, as the ruler's own Main resolves them (the ground ruler reads every method
        // signature of the measured types, some of which name game libraries such as SkiaSharp)
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } v ? v
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (string dir in new[] { AppContext.BaseDirectory, game, Path.Combine(game, "Lib") })
            {
                string f = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(f)) return ctx.LoadFromAssemblyPath(f);
            }
            return null;
        };
        string matrix = Env("RULER_COVERAGE_MATRIX"), mod = Env("RULER_COVERAGE_MOD"), store = Env("RULER_COVERAGE_STORE");
        string baseline = Env("RULER_COVERAGE_GROUND_BASELINE"), outDir = Path.Combine(Env("RULER_COVERAGE_OUT"), "ground");
        Directory.CreateDirectory(outDir);
        var names = which.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // (Codex's O2 design review, R2) a selection that names no row ("," or blanks) is no run: it fails
        Assert.True(names.Length > 0, "RULER_COVERAGE_GROUND_ROWS names no row: '" + which + "'");
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        var rows = MatrixRun.Read(matrix).Where(r => names.Contains(r.Name)).ToList();
        Assert.Equal(names.Length, rows.Count);
        var results = new List<string>();
        foreach (var r in rows)
        {
            string reference = Path.Combine(baseline, r.Name + ".ground.txt");
            Assert.True(File.Exists(reference), "the ground baseline has no row " + r.Name);
            int code = Ground.Run(mod, store, MatrixRun.ParamsOf(matrix, r), Path.Combine(outDir, r.Name + ".ground.txt"), reference);
            results.Add(r.Name + " exit " + code);
        }
        File.WriteAllLines(Path.Combine(outDir, "ground-rows.txt"), results);
        Assert.All(results, l => Assert.EndsWith(" exit 0", l));
    }

    /// <summary>(SU-0013 Vo, target.md 16.6 "Coverage") The volcano ruler (Volcano.cs) over the given matrix rows in this
    /// process, one after another, each row's output compared with the volcano baseline's, as the ground rows are. Not run
    /// when RULER_COVERAGE_VOLCANO_ROWS is empty.</summary>
    [Fact]
    public void VolcanoOverRows()
    {
        string which = Environment.GetEnvironmentVariable("RULER_COVERAGE_VOLCANO_ROWS");
        if (string.IsNullOrEmpty(which)) return;
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } v ? v
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (string dir in new[] { AppContext.BaseDirectory, game, Path.Combine(game, "Lib") })
            {
                string f = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(f)) return ctx.LoadFromAssemblyPath(f);
            }
            return null;
        };
        string matrix = Env("RULER_COVERAGE_MATRIX"), mod = Env("RULER_COVERAGE_MOD"), store = Env("RULER_COVERAGE_STORE");
        string baseline = Env("RULER_COVERAGE_VOLCANO_BASELINE"), outDir = Path.Combine(Env("RULER_COVERAGE_OUT"), "volcano");
        Directory.CreateDirectory(outDir);
        var names = which.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.True(names.Length > 0, "RULER_COVERAGE_VOLCANO_ROWS names no row: '" + which + "'");
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        var rows = MatrixRun.Read(matrix).Where(r => names.Contains(r.Name)).ToList();
        Assert.Equal(names.Length, rows.Count);
        var results = new List<string>();
        foreach (var r in rows)
        {
            string reference = Path.Combine(baseline, r.Name + ".volcano.txt");
            Assert.True(File.Exists(reference), "the volcano baseline has no row " + r.Name);
            string output = Path.Combine(outDir, r.Name + ".volcano.txt");
            int code = Volcano.Run(mod, store, MatrixRun.ParamsOf(matrix, r), output);
            bool same = code == 0 && File.Exists(output) && File.ReadAllBytes(output).AsSpan().SequenceEqual(File.ReadAllBytes(reference));
            results.Add(r.Name + " exit " + code + (same ? " same" : " DIFFERENT"));
        }
        File.WriteAllLines(Path.Combine(outDir, "volcano-rows.txt"), results);
        Assert.All(results, l => Assert.EndsWith(" exit 0 same", l));
    }

    [Fact]
    public void LevelBReplay()
    {
        string cmd = Environment.GetEnvironmentVariable("RULER_COVERAGE_LEVELB");
        if (string.IsNullOrEmpty(cmd)) return;
        var psi = new ProcessStartInfo("powershell", "-NoProfile -File " + cmd) { UseShellExecute = false };
        using var proc = Process.Start(psi);
        proc.WaitForExit();
        Assert.Equal(0, proc.ExitCode);
    }
}
