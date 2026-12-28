using System.Globalization;
using System.Reflection;
using EarthMap;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// The ruler's command line (offline; the same DLL is the server mod, RulerMod). Every command reads Earth only through
/// EarthMap.Probing.Probe, from whatever EarthMap.dll sits beside this DLL (tools/Invoke-Ruler.ps1 puts the candidate's
/// there).
/// <code>
///   dotnet EarthRuler.dll levela &lt;mod folder&gt; &lt;store|-&gt; &lt;params .txt|.bin&gt; &lt;out .txt&gt;   one world's level A lines
///   dotnet EarthRuler.dll levela-values &lt;mod folder&gt; &lt;store|-&gt; &lt;params .txt|.bin&gt; &lt;out .txt&gt;   level A plus its values
///   dotnet EarthRuler.dll levela-diff &lt;base&gt; &lt;candidate&gt; &lt;out folder&gt; [--expect &lt;file&gt;]          value-level diff
///   dotnet EarthRuler.dll levela-diff-selftest &lt;work folder&gt;                                    planted value diffs
///   dotnet EarthRuler.dll levelb-probes &lt;record dir&gt; &lt;replay dir&gt;             compare adapter probes
///   dotnet EarthRuler.dll levelb-decisions &lt;record dir&gt; &lt;replay dir&gt;          compare the decisions by block name (EA-0391)
///   dotnet EarthRuler.dll saved-rings &lt;saved worlds&gt; &lt;1.23&gt; &lt;Saved run's outputs&gt; &lt;why&gt; &lt;column folder&gt;...   the next reference ring of each release, when explained (SavedRings.cs)
///   dotnet EarthRuler.dll saved-rings-selftest &lt;work folder&gt;                                    its planted tests
///   dotnet EarthRuler.dll matrix make|rows ...                                         the matrix (Matrix.cs)
///   dotnet EarthRuler.dll identity                                                    the EarthMap.dll loaded and the probe interface
///   dotnet EarthRuler.dll paramstext &lt;params .bin|.txt&gt; &lt;out .txt&gt;                  saved params as the matrix's text
///   dotnet EarthRuler.dll pin &lt;params&gt; &lt;out&gt;                                         a row's pin (params, the loaded EarthMap.dll's resources)
///   dotnet EarthRuler.dll missing &lt;mod folder&gt; &lt;store&gt; &lt;params&gt; &lt;out .txt&gt;       the missing-file test (Missing.cs)
///   dotnet EarthRuler.dll weather &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;      the weather ruler's lines (Weather.cs)
///   dotnet EarthRuler.dll vegetation &lt;candidateDir&gt; &lt;out .txt&gt;                      the vegetation ruler (Vegetation.cs)
///   dotnet EarthRuler.dll climate &lt;candidateDir&gt; &lt;out .txt&gt;                         the climate ruler's lines (Climate.cs)
///   dotnet EarthRuler.dll roads &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;        the roads ruler's lines (Roads.cs)
///   dotnet EarthRuler.dll placement &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;    the placement ruler's lines (Placement.cs)
///   dotnet EarthRuler.dll k1 &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;           the K1 terrain ruler (K1.cs)
///   dotnet EarthRuler.dll k2 &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;           the K2 state ruler (K2.cs)
///   dotnet EarthRuler.dll k3 &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt; [B record]  K3 M2/M5 (K3.cs)
///   dotnet EarthRuler.dll ground &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt; &lt;out .txt&gt;       the ground and ore ruler's lines (Ground.cs); a sixth argument, an earlier output: exit 0 only when equal
///   dotnet EarthRuler.dll springs-witnesses &lt;mod folder&gt; &lt;store|-&gt; &lt;params&gt;          find the springs world's pinned head, seep and pond places
/// </code>
/// Exit 0 on success, 2 when data the world reads is missing (ProbeDataMissing: a failure, never a value), 3 when levela
/// wrote an error value (Earth refused or failed on the world without missing data: a failure unless the matrix row says it
/// refuses), 1 otherwise.
/// </summary>
static class Program
{
    static int Main(string[] args)
    {
        // EarthMap.dll beside this DLL (the candidate's), the game's DLLs from its folder: nothing is copied into the build
        string here = AppContext.BaseDirectory;
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } v ? v
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (string dir in new[] { here, game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") })
            {
                string f = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(f)) return ctx.LoadFromAssemblyPath(f);
            }
            return null;
        };
        return Run(args);
    }

    static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            switch (args.FirstOrDefault())
            {
                case "levela": return LevelAOne(args[1], args[2] == "-" ? null : args[2], args[3], args[4]);
                case "levela-values": return LevelAValuesOne(args[1], args[2] == "-" ? null : args[2], args[3], args[4]);
                case "levela-diff": return LevelAValues.DiffCommand(args.Skip(1).ToArray());
                case "levela-diff-selftest": return LevelAValues.SelfTest(args[1]);
                case "levelb-probes": return LevelB.ProbesCommand(args[1], args[2]);
            case "levelb-selftest": return LevelB.SelfTest(args[1]);
            case "levelb-decisions": return Decisions.DecisionsCommand(args[1], args[2]);
            case "probe-selftest": return ProbeChecks.Run(args[1], args[2], args[3]);
                case "saved-rings": return SavedRings.Adopt(args[1], args[2], args[3], args[4], args.Skip(5).ToArray());
                case "saved-rings-selftest": return SavedRings.SelfTest(args[1]);
                case "missing": return Missing.Run(args[1], args[2], LoadParams(args[3]), args[4]);
                case "weather": return Weather.Run(args[1], args[2] == "-" ? null : args[2], LoadParams(args[3]), args[4]);
                case "vegetation": return Vegetation.Command(() => Vegetation.Run(args[1], args[2]));
                case "vegetation-first-use": return Vegetation.Command(() => Vegetation.FirstUse(args[1], args[2]));
                case "climate": return Climate.Run(args[1], args[2]);
                case "climate-first-use": return Climate.FirstUse(args[1]);
                case "placement": return Placement.Run(args[1], args[2] == "-" ? null : args[2], LoadParams(args[3]), args[4]);
                case "roads": return Roads.Run(args[1], args[2] == "-" ? null : args[2], LoadParams(args[3]), args[4]);
                case "volcano": return Volcano.Run(args[1], args[2] == "-" ? null : args[2], LoadParams(args[3]), args[4]);
                case "k1": return K1.Run(args[1], args[2] == "-" ? null : args[2], args[3], args[4]);
                case "k1-channels": return K1.Run(args[1], args[2] == "-" ? null : args[2], args[3], args[4], channelsOnly: true);
                case "k3": return K3.Run(args[1], args[2] == "-" ? null : args[2], args[3], args[4], args.Length > 5 ? args[5] : null);
                case "k2": return K2.Run(args[1], args[2] == "-" ? null : args[2], args[3], args[4]);
                case "k2-sea": return K2.Run(args[1], args[2] == "-" ? null : args[2], args[3], args[4], seaOnly: true);
                case "ground": return Ground.Run(args[1], args[2] == "-" ? null : args[2], LoadParams(args[3]), args[4], args.Length > 5 ? args[5] : null);
                case "springs-witnesses": return Springs.Find(args[1], args[2], args[3]);
                case "identity": Console.WriteLine(Identity()); return 0;
                case "paramstext": File.WriteAllText(args[2], ParamsText.Write(LoadParams(args[1]))); return 0;
                case "pin": File.WriteAllLines(args[2], LevelA.Pin(LoadParams(args[1]))); return 0;
                case "matrix": return MatrixRun.Run(args.Skip(1).ToArray());
                case "variants": return Variants(args[1], args[2] == "-" ? null : args[2], args[3], args[4]);
                default: Console.WriteLine("usage: levela <mod> <store|-> <params> <out> | levela-values <mod> <store|-> <params> <out> | levela-diff <base> <candidate> <out> [--expect <file>] | levela-diff-selftest <work> | weather <mod> <store|-> <params> <out> | roads <mod> <store|-> <params> <out> | climate <candidateDir> <out> | vegetation <candidateDir> <out> | k1 <mod> <store|-> <params> <out> | k2 <mod> <store|-> <params> <out> | k3 <mod> <store|-> <params> <out> [baseline] | springs-witnesses <mod> <store|-> <params> | matrix ... | identity"); return 1;
            }
        }
        catch (ProbeDataMissing e) { Console.WriteLine("MISSING DATA (a failure, never a value): " + e.Message); return 2; }
    }

    /// <summary>The Earth build this process measures: its DLL's path, SHA-256 and module id, and the probe interface version.</summary>
    public static string Identity()
    {
        // (by reflection: a build from before the probe interface, frozen main, is named too: "probe none")
        var asm = typeof(EarthMapSystem).Assembly;
        string sha = File.Exists(asm.Location) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(asm.Location))) : "?";
        object version = asm.GetType("EarthMap.Probing.Probe")?.GetField("InterfaceVersion")?.GetRawConstantValue();
        return "earth " + asm.Location + " sha256 " + sha + " mvid " + asm.ManifestModule.ModuleVersionId + " probe " + (version ?? "none");
    }

    public static EarthParams LoadParams(string file)
        => file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ? Probe.ReadParams(File.ReadAllBytes(file)) : ParamsText.Read(file);

    static int LevelAValuesOne(string mod, string store, string paramsFile, string outFile)
    {
        using var values = new LevelAValuesWriter(outFile + ".values.gz");
        return LevelAOne(mod, store, paramsFile, outFile, values);
    }

    static int LevelAOne(string mod, string store, string paramsFile, string outFile, LevelAValuesWriter values = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        Probe probe;
        List<string> lines;
        long build;
        // (the row's params are the ruler's input: one that can't be read fails the run, it is never a value)
        var p = LoadParams(paramsFile);
        var sources = new ProbeSources(mod, store);
        try
        {
            probe = Probe.Offline(p, sources);
            build = sw.ElapsedMilliseconds;
            lines = LevelA.Measure(probe, values: values);
            lines.Add(LevelA.Inputs(probe));
        }
        catch (LevelAValueException e)
        {
            Console.WriteLine(e.Message);
            return 1;
        }
        catch (Exception e)
        {
            // (gate 1 part 2, M1) a failure the sources kept, or ProbeDataMissing anywhere in the exception's chain, is missing
            // data whatever the model threw after it (a reader that swallowed the opener's failure and then met a null, an
            // AggregateException out of a parallel step): exit 2, never a value
            var chain = Chain(e).ToList();
            var missingData = chain.OfType<ProbeDataMissing>().FirstOrDefault();
            if (sources.Failures.Count > 0 || missingData != null)
            {
                string why = sources.Failures.FirstOrDefault() ?? missingData.Message;
                Console.WriteLine("MISSING DATA (a failure, never a value): " + why + (e is ProbeDataMissing ? "" : " (then " + e.GetType().Name + ": " + e.Message.Split('\n')[0].Trim() + ")"));
                return 2;
            }
            // a world Earth refuses or fails on with all its data there (a matrix row no menu makes, say): written as the row's
            // value (the exception's type and first line; a stack would name this machine's paths) and exit 3, which
            // tools/Invoke-Ruler.ps1 counts as a failure unless the matrix row is marked "refuses"
            var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
            string what = inner.GetType().FullName + ": " + inner.Message.Split('\n')[0].Trim();
            File.WriteAllText(outFile, "levela " + LevelA.Version + "\nerror " + what + "\n");
            Console.WriteLine($"{Sha(outFile)} {outFile} (ERROR-VALUE {what})");
            return 3;
        }
        values?.Complete(lines);
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", LevelA.SourceLines(probe));
        File.WriteAllLines(outFile + ".pin", LevelA.Pin(probe));
        Console.WriteLine($"{Sha(outFile)} {outFile} (model {build} ms, measures {sw.ElapsedMilliseconds - build} ms)");
        return 0;
    }

    /// <summary>
    /// The pin's separate run (plan 7.1): one world measured as level A measures it, then the same model measured again
    /// (warm: every cache filled), with the places in the opposite order (request order: each place's own hash must not
    /// change), and models built and measured under other cultures (de-DE's decimal comma, tr-TR's dotless i). Each line of
    /// <paramref name="outFile"/> names a variant and "same" or "DIFFERENT"; exit 1 on any difference.
    /// </summary>
    static int Variants(string mod, string store, string paramsFile, string outFile)
    {
        var lines = new List<string>();
        int bad = 0;
        void Say(string what, bool same) { lines.Add(what + " " + (same ? "same" : "DIFFERENT")); if (!same) bad++; Console.WriteLine(lines[^1]); }
        static IEnumerable<string> Places(List<string> l) => l.Where(x => x.StartsWith("measure place."));
        var p = LoadParams(paramsFile);
        var probe = Probe.Offline(p, mod, store);
        var cold = LevelA.Measure(probe);
        Say("warm (the same model measured again)", LevelA.Measure(probe).SequenceEqual(cold));
        Say("request order (places reversed, per-place hashes)", Places(LevelA.Measure(probe, reversed: true)).OrderBy(x => x, StringComparer.Ordinal)
            .SequenceEqual(Places(cold).OrderBy(x => x, StringComparer.Ordinal)));
        foreach (string culture in new[] { "de-DE", "tr-TR" })
        {
            var was = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(culture);
            try { Say("culture " + culture + " (model built and measured under it)", LevelA.Measure(Probe.Offline(LoadParams(paramsFile), mod, store)).SequenceEqual(cold)); }
            finally { CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = was; }
        }
        File.WriteAllLines(outFile, lines);
        return bad == 0 ? 0 : 1;
    }

    /// <summary>An exception and every exception inside it (inner exceptions, an AggregateException's all).</summary>
    static IEnumerable<Exception> Chain(Exception e)
    {
        if (e == null) yield break;
        yield return e;
        var inner = e is AggregateException a ? a.InnerExceptions : (IEnumerable<Exception>)new[] { e.InnerException };
        foreach (var x in inner) foreach (var y in Chain(x)) yield return y;
    }

    public static string Sha(string file) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
}
