using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EarthMap.Core;

namespace EarthRuler;

public static class Vegetation
{
    /// <summary>2 (EA-0450): EvalEarth.anyStand is measured, and the constants' rows follow the code of 27 December 2026.</summary>
    public const int Version = 2;
    const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    const int FirstUseThreads = 32;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly string[] Mixes = { "Boreal", "Hemiboreal", "Broadleaf", "Mediterranean", "Montane", "HotDry", "HemiborealRegional", "BorealRegional" };
    static readonly string[] Covers = { "TextureNames", "RichnessNames", "PermeabilityNames", "SandCovers", "DuneCovers", "PeatCovers", "ClayCovers" };
    static readonly int[] Salts = { 5, 6, 6271, 6287, 7411, 7433, 7457, 7471, 7473, 7477, 7479, 8201, 8202, 8301, 8302, 8401, 8402, 8501, 8502, 8601, 8602, 8801, 8802, 8901, 8902 };
    static readonly (string Key, string Old, string New)[] NameMap =
    {
        ("EiveRegions", "EarthMap.Core.RegionalTreeCatalog.EiveRegions", "EarthMap.Core.RegionalTreeCatalog.EiveRegions"),
        ("legacyGroups", "EarthMap.Core.RegionalTreePicker.legacyGroups", "EarthMap.Core.RegionalTreePicker.legacyGroups"),
        ("ValueNoise", "EarthMap.Core.OpenLandRules.ValueNoise", "EarthMap.Core.StableHash.Noise"),
        ("Noise", "EarthMap.Core.StableHash.Noise", "EarthMap.Core.StableHash.Noise"),
        ("SettingPercent", "EarthMap.Core.OpenLandRules.SettingPercent", "EarthMap.Core.OpenLandRules.SettingPercent"),
        ("FillSetting", "EarthMap.Core.OpenLandRules.FillSetting", "EarthMap.Core.OpenLandRules.FillSetting"),
        ("RangeSetting", "EarthMap.Core.OpenLandRules.RangeSetting", "EarthMap.Core.OpenLandRules.RangeSetting"),
        ("CoralHabitat", "EarthMap.Core.MarineEcology.CoralHabitat", "EarthMap.Core.MarineEcology.CoralHabitat"),
        ("DesertTree", "EarthMap.Core.RegionalTreePicker.DesertTree", "EarthMap.Core.RegionalTreePicker.DesertTree"),
        ("InMask", "EarthMap.Core.RegionalFaunaCatalog.InMask", "EarthMap.Core.RegionalFaunaCatalog.InMask"),
        ("MaskCellCenter", "EarthMap.Core.RegionalFaunaCatalog.MaskCellCenter", "EarthMap.Core.RegionalFaunaCatalog.MaskCellCenter"),
        ("IslandThreshold", "EarthMap.Core.NaturalFire.IslandThreshold", "EarthMap.Core.NaturalFire.IslandThreshold"),
        ("turfQuantiles", "EarthMap.Core.MountainEcology.turfQuantiles", "EarthMap.Core.MountainEcology.turfQuantiles"),
        ("SmoothStep", "EarthMap.Core.Geo.SmoothStep", "EarthMap.Core.Geo.SmoothStep"),
    };

    static Assembly CandidateAssembly(string candidateDir)
    {
        var asm = typeof(EarthData).Assembly;
        if (Program.Sha(Path.Combine(candidateDir, "EarthMap.dll")) != Program.Sha(asm.Location))
            throw new InvalidOperationException("the loaded EarthMap.dll is not the candidate folder's DLL");
        return asm;
    }

    static MemberInfo Find(Assembly asm, string path)
    {
        int dot = path.LastIndexOf('.');
        var type = asm.GetType(path[..dot]);
        if (type == null) return null;
        var matches = type.GetMember(path[(dot + 1)..], Members);
        if (matches.Length > 1) throw new InvalidOperationException("ambiguous name map " + path);
        return matches.SingleOrDefault();
    }

    static Dictionary<string, MemberInfo> Resolve(Assembly asm)
    {
        var found = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
        foreach (var row in NameMap)
        {
            // (SU-0013 V-R-Final) V's shape only: the new member, and a replaced one gone (ValueNoise since V-Unify-Noise).
            var member = Find(asm, row.New) ?? throw new InvalidOperationException($"name map {row.Key}: {row.New} is missing");
            if (row.Old != row.New && Find(asm, row.Old) != null) throw new InvalidOperationException($"name map {row.Key}: {row.Old} is back");
            found.Add(row.Key, member);
        }
        foreach (string name in Mixes) found.Add(name, Required(asm, "EarthMap.Core.RegionalTreePicker." + name));
        foreach (string name in Covers) found.Add(name, Required(asm, "EarthMap.Core.SiteSoil." + name));
        return found;
    }

    static MemberInfo Required(Assembly asm, string path) => Find(asm, path) ?? throw new MissingMemberException(path);
    static T Read<T>(MemberInfo member) => member is FieldInfo field && field.GetValue(null) is T value
        ? value : throw new InvalidOperationException("null or wrong table type: " + member);
    static T Function<T>(Dictionary<string, MemberInfo> mapped, string key) where T : Delegate
        => ((MethodInfo)mapped[key]).CreateDelegate<T>();

    static string Value(object value) => value switch
    {
        double d => "f64:" + BitConverter.DoubleToInt64Bits(d).ToString("X16", Invariant),
        float f => "f32:" + BitConverter.SingleToInt32Bits(f).ToString("X8", Invariant),
        string s => "str:" + Convert.ToHexString(Encoding.UTF8.GetBytes(s)),
        bool b => b ? "true" : "false",
        int n => "i32:" + n.ToString(Invariant),
        long n => "i64:" + n.ToString(Invariant),
        byte n => "u8:" + n.ToString(Invariant),
        null => "null",
        _ => throw new InvalidOperationException("unsupported canonical value " + value.GetType()),
    };

    static List<string> Tables(Assembly asm, Dictionary<string, MemberInfo> mapped)
    {
        var lines = new List<string>();
        foreach (string name in new[] { "EiveRegions" }.Concat(Mixes).Concat(Covers))
        {
            var array = Read<Array>(mapped[name]);
            lines.Add("table " + name + " count " + array.Length);
            for (int i = 0; i < array.Length; i++) lines.Add("table " + name + "[" + i + "]=" + Value(array.GetValue(i)));
        }
        var groups = Read<IDictionary>(mapped["legacyGroups"]);
        object comparer = groups.GetType().GetProperty("Comparer").GetValue(groups)
            ?? throw new InvalidOperationException("null legacy comparer");
        lines.Add("table legacyGroups comparer " + comparer.GetType().FullName);
        lines.Add("table legacyGroups count " + groups.Count);
        int at = 0;
        foreach (DictionaryEntry pair in groups) lines.Add("table legacyGroups[" + at++ + "]=" + Value(pair.Key) + " " + Value(pair.Value));
        var soil = SoilGroups(asm);
        for (int i = 0; i < soil.Count; i++)
        {
            lines.Add("table SoilGroups" + i + " count " + soil[i].Length);
            for (int j = 0; j < soil[i].Length; j++) lines.Add($"table SoilGroups{i}[{j}]=" + Value(soil[i][j]));
        }
        return lines;
    }

    static readonly string[] SoilNames = { "SandyGroups", "TightGroups", "SandyTopGroups", "PoorGroups", "ModeratelyPoorGroups", "AlbeluvisolGroups", "RichGroups", "BaseRichGroups", "PeatGroups", "ClayGroups" };
    static List<string[]> SoilGroups(Assembly asm)
    {
        var type = asm.GetType("EarthMap.Core.SiteSoil", true);
        var fields = SoilNames.Select(name => type.GetField(name, Members)).ToArray();
        // (SU-0013 V-R-Final) the lists are SiteSoil's fields since V-Readers; Classify's inline arrays are no longer read
        if (fields.Any(f => f == null)) throw new InvalidOperationException("incomplete soil-group name map");
        var result = new List<string[]>(fields.Select(Read<string[]>));
        if (result.Count != SoilNames.Length || result.Any(a => a.Length == 0)) throw new InvalidOperationException("soil-group list shape changed");
        return result;
    }

    static string Hash(IEnumerable<string> lines) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n")));

    public static int FirstUse(string candidateDir, string culture)
    {
        var selected = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentCulture = selected;
        CultureInfo.DefaultThreadCurrentCulture = selected;
        CultureInfo.CurrentUICulture = selected;
        CultureInfo.DefaultThreadCurrentUICulture = selected;
        var asm = CandidateAssembly(candidateDir);
        var mapped = Resolve(asm);
        using var barrier = new Barrier(FirstUseThreads + 1);
        var hashes = new string[FirstUseThreads];
        var errors = new Exception[FirstUseThreads];
        var threads = Enumerable.Range(0, FirstUseThreads).Select(i => new Thread(() =>
        {
            try
            {
                if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("first-use barrier");
                hashes[i] = Hash(Tables(asm, mapped));
            }
            catch (Exception e) { errors[i] = e; }
        }) { IsBackground = true }).ToArray();
        foreach (var thread in threads) thread.Start();
        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("first-use release");
        var wait = Stopwatch.StartNew();
        foreach (var thread in threads)
            if (!thread.Join((int)Math.Max(0, 40000 - wait.ElapsedMilliseconds))) throw new TimeoutException("first-use join");
        if (errors.Any(e => e != null)) throw new AggregateException(errors.Where(e => e != null));
        string sequential = Hash(Tables(asm, mapped));
        if (hashes.Any(hash => hash != sequential)) throw new InvalidOperationException("first use differs from sequential tables");
        Console.WriteLine("sequential " + sequential);
        foreach (string hash in hashes) Console.WriteLine(hash);
        return 0;
    }

    static void CheckFirstUse(string candidateDir, string oracle, List<string> lines)
    {
        foreach (string culture in new[] { "", "de-DE", "tr-TR" })
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { typeof(Vegetation).Assembly.Location, "vegetation-first-use", Path.GetFullPath(candidateDir), culture }) start.ArgumentList.Add(arg);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("cannot start vegetation-first-use");
            var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
            bool exited = child.WaitForExit(60000);
            if (!exited) { child.Kill(true); child.WaitForExit(); }
            string output = stdout.GetAwaiter().GetResult(), error = stderr.GetAwaiter().GetResult();
            var hashes = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd('\r')).ToArray();
            if (!exited || child.ExitCode != 0 || hashes.Length != FirstUseThreads + 1 || hashes[0] != "sequential " + oracle || hashes.Skip(1).Any(hash => hash != oracle))
                throw new InvalidOperationException("vegetation-first-use " + culture + ": " + output + error);
            lines.Add("first-use " + (culture.Length == 0 ? "invariant" : culture) + " threads 32 hash " + oracle);
        }
    }

    static IEnumerable<double> Neighbours(double value)
    {
        yield return Math.BitDecrement(value); yield return value; yield return Math.BitIncrement(value);
    }

    sealed class Measurements : IDisposable
    {
        readonly SortedDictionary<string, (IncrementalHash Hash, long Count)> all = new(StringComparer.Ordinal);
        public void Add(string name, params object[] values)
        {
            if (!all.TryGetValue(name, out var item)) item = (IncrementalHash.CreateHash(HashAlgorithmName.SHA256), 0);
            item.Hash.AppendData(Encoding.UTF8.GetBytes(string.Join(" ", values.Select(Value)) + "\n"));
            all[name] = (item.Hash, item.Count + 1);
        }
        public IEnumerable<string> Lines() => all.Select(pair => "measure " + pair.Key + " " + pair.Value.Count + " " + Convert.ToHexString(pair.Value.Hash.GetCurrentHash()));
        public void Dispose() { foreach (var item in all.Values) item.Hash.Dispose(); }
    }

    delegate bool Coral(in TerrainModel.Column c, in EarthData.ClimateSample climate);

    public static int Command(Func<int> run)
    {
        try { return run(); }
        catch (Exception e) { Console.WriteLine("FAIL vegetation: " + e); return 1; }
    }

    public static int Run(string candidateDir, string outFile)
    {
        var sw = Stopwatch.StartNew();
        var asm = CandidateAssembly(candidateDir);
        var mapped = Resolve(asm);
        var tables = Tables(asm, mapped);
        var lines = new List<string> { "vegetation-ruler " + Version, Program.Identity() };
        lines.AddRange(tables);
        CheckFirstUse(candidateDir, Hash(tables), lines);
        using var measures = new Measurements();
        var coverage = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void Require(string key) => coverage.TryAdd(key, 0);
        void Hit(string key) => coverage[key] = coverage.GetValueOrDefault(key) + 1;
        void Comparison(string key, bool value) => Hit(key + "." + value);
        void Outcomes(string key) { Require(key + ".False"); Require(key + ".True"); }

        var noise = Function<Func<double, double, long, int, double>>(mapped, "Noise");
        var valueNoise = Function<Func<double, double, long, int, double>>(mapped, "ValueNoise");
        var coords = Enumerable.Range(-32, 65).Select(i => i * .125)
            .Concat(Enumerable.Range(-4, 9).SelectMany(i => Neighbours(i)))
            .Concat(new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity }).Distinct().ToArray();
        foreach (int salt in Salts)
        {
            Require("noise.salt." + salt);
            foreach (long seed in new[] { 0L, 1, -1, long.MinValue, long.MaxValue })
                foreach (double x in coords) foreach (double z in coords)
                {
                    double a = valueNoise(x, z, seed, salt), b = noise(x, z, seed, salt);
                    measures.Add("ValueNoise", x, z, seed, salt, a);
                    measures.Add("Noise", x, z, seed, salt, b);
                    if (Value(a) != Value(b)) throw new InvalidOperationException("noise implementations differ");
                    Hit("noise.salt." + salt);
                }
        }
        foreach (var (name, fallback, maximum) in new[] { ("SettingPercent", 100, 300), ("FillSetting", 10, 20), ("RangeSetting", 80, int.MaxValue) })
        {
            var setting = Function<Func<int, int>>(mapped, name);
            Outcomes(name + ".zero"); Outcomes(name + ".negative");
            if (name != "RangeSetting") Outcomes(name + ".clamp");
            var grid = Enumerable.Range(-1000, 2001).Concat(new[] { int.MinValue, int.MaxValue, fallback - 1, fallback, fallback + 1, maximum - 1, maximum, maximum == int.MaxValue ? maximum : maximum + 1 }).Distinct();
            foreach (int input in grid)
            {
                measures.Add(name, input, setting(input));
                Comparison(name + ".zero", input == 0);
                if (input != 0) Comparison(name + ".negative", input < 0);
                if (input > 0 && name != "RangeSetting") Comparison(name + ".clamp", input > maximum);
            }
        }
        byte waterSea = (byte)((FieldInfo)Required(asm, "EarthMap.Core.TerrainColumns.WaterSea")).GetRawConstantValue();
        Coral coral = Function<Coral>(mapped, "CoralHabitat");
        foreach (string key in new[] { "!Gutter", "!River", "WaterSea", "WaterTop>Top", "warm>=20", "mean>=18" }) Outcomes("coral." + key);
        var temperatures = Enumerable.Range(0, 161).Select(i => i * .25).Concat(Neighbours(20)).Concat(Neighbours(18))
            .Concat(new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity }).Distinct().ToArray();
        void CoralAt(TerrainModel.Column c, double warm, double mean)
        {
            var climate = new EarthData.ClimateSample { TWarm = warm, TMean = mean };
            measures.Add("CoralHabitat", c.Gutter, c.River, c.Water, c.Top, c.WaterTop, warm, mean, coral(c, climate));
            Comparison("coral.!Gutter", !c.Gutter); if (c.Gutter) return;
            Comparison("coral.!River", !c.River); if (c.River) return;
            bool sea = c.Water == waterSea;
            Comparison("coral.WaterSea", sea); if (!sea) return;
            Comparison("coral.WaterTop>Top", c.WaterTop > c.Top); if (c.WaterTop <= c.Top) return;
            Comparison("coral.warm>=20", warm >= 20); if (!(warm >= 20)) return;
            Comparison("coral.mean>=18", mean >= 18);
        }
        var column = new TerrainModel.Column { Water = waterSea, Top = 0, WaterTop = 1 };
        foreach (double warm in temperatures) foreach (double mean in temperatures) CoralAt(column, warm, mean);
        for (int i = 0; i < 4; i++)
        {
            var c = column;
            if (i == 0) c.Gutter = true; if (i == 1) c.River = true; if (i == 2) c.Water = 0; if (i == 3) c.WaterTop = 0;
            CoralAt(c, 30, 30);
        }
        Desert(asm, mapped, candidateDir, measures, coverage);
        Masks(mapped, measures);
        lines.Add("IslandThreshold=" + Value(Read<double>(mapped["IslandThreshold"])));
        var quantiles = Read<Lazy<double[]>>(mapped["turfQuantiles"]).Value;
        lines.Add("table turfQuantiles count " + quantiles.Length);
        for (int i = 0; i < quantiles.Length; i++) lines.Add("table turfQuantiles[" + i + "]=" + Value(quantiles[i]));
        var smooth = Function<Func<double, double>>(mapped, "SmoothStep");
        var snow = ((MethodInfo)Required(asm, "EarthMap.Core.AlpineSurfaceFacts.SnowLine")).CreateDelegate<Func<double, double>>();
        foreach (double rain in Enumerable.Range(-1020, 3061).Select(i => i * .25).Concat(Neighbours(110)).Concat(Neighbours(200))
            .Concat(new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity }).Distinct())
        {
            double reference = .5 + 2.5 * smooth((rain - 110) / 90);
            double actual = snow(rain);
            if (Value(reference) != Value(actual)) throw new InvalidOperationException("SnowLine differs at " + Value(rain));
            measures.Add("SnowLine.reference", rain, reference);
            measures.Add("SnowLine.candidate", rain, actual);
        }
        Evaluators(asm, measures, Outcomes, Comparison);
        Constants(asm, lines);
        var missing = coverage.Where(pair => pair.Value == 0).Select(pair => pair.Key).ToArray();
        if (missing.Length != 0) throw new InvalidOperationException("uncovered " + string.Join(", ", missing));
        lines.AddRange(measures.Lines());
        lines.AddRange(coverage.Select(pair => "coverage " + pair.Key + " " + pair.Value.ToString(Invariant)));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Console.WriteLine($"vegetation: {lines.Count} lines, {sw.ElapsedMilliseconds} ms, {coverage.Count} witnesses, sha256 {Program.Sha(outFile)}");
        return 0;
    }

    /// <summary>(SU-0013 V, target.md 20.5 row 65 and 20.7 "Temperature helper") the three tree evaluators on a grid:
    /// every integer temperature from -50 to 50 against envelopes whose ends are those temperatures and their neighbouring
    /// floats, no envelope, zero and narrow ranges, the arid and ordinary groups with and without height, a desert acacia;
    /// each call's boolean, p and suitability bits.</summary>
    static void Evaluators(Assembly asm, Measurements measures, Action<string> outcomes, Action<string, bool> comparison)
    {
        var picker = asm.GetType("EarthMap.Core.RegionalTreePicker", true);
        const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;
        var group = picker.GetMethod("EvalGroup", S) ?? throw new MissingMethodException("RegionalTreePicker.EvalGroup");
        var vanilla = picker.GetMethod("EvalVanilla", S) ?? throw new MissingMethodException("RegionalTreePicker.EvalVanilla");
        var earth = picker.GetMethod("EvalEarth", S) ?? throw new MissingMethodException("RegionalTreePicker.EvalEarth");
        int arid = (int)picker.GetField("GroupArid", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();
        foreach (string key in new[] { "eval.group", "eval.group.arid", "eval.vanilla", "eval.earth", "eval.envelope.outside" }) outcomes(key);
        static TreeVariantInfo Variant(string generator, int minT, int maxT, int minR = 0, int maxR = 255, float minH = 0, float maxH = 1)
        {
            static float R(int min, int max) { float r = (max - min) / 2; return r == 0 ? 1 : r; }
            float h = (maxH - minH) / 2f;
            return new TreeVariantInfo { Generator = generator, Weight = 1, TempMid = (minT + maxT) / 2, TempRange = R(minT, maxT),
                RainMid = (minR + maxR) / 2, RainRange = R(minR, maxR), FertMid = 128, FertRange = 127, ForestMid = 128, ForestRange = 127,
                HeightMid = (minH + maxH) / 2f, HeightRange = h == 0 ? 1 : h };
        }
        var variants = new[] { Variant("game:oak", -5, 25), Variant("game:fir", 10, 10), Variant("game:larch", -40, 40, 0, 100, .2f, .4f),
            Variant("game:acacia", 20, 40, 0, 60) };
        var envelopes = new List<(float? Min, float? Max)> { (null, null), (-10f, 20f), (5f, 5f), (5f, MathF.BitIncrement(5f)), (0f, .5f) };
        foreach (int t in new[] { -10, 0, 5, 20 })
        {
            envelopes.Add((MathF.BitDecrement(t), t + 10)); envelopes.Add((MathF.BitIncrement(t), t + 10));
            envelopes.Add((t - 10, MathF.BitDecrement(t))); envelopes.Add((t - 10, MathF.BitIncrement(t)));
        }
        long calls = 0;
        foreach (var v in variants)
            foreach (int temp in Enumerable.Range(-50, 101))
                foreach (int rain in new[] { 0, 70, 255 })
                    foreach (float height in new[] { 0f, .5f, 1f })
                        foreach (int fert in new[] { 0, 255 })
                        {
                            var site = new TreeSite { Temp = temp, Rain = rain, HeightRel = height, Fert = fert, Forest = 255 - fert,
                                WarmMonth = 35, ColdMonth = 15, DrySummer = 0, AmbientRain = rain };
                            foreach (var (min, max) in envelopes)
                            {
                                if (min != null) comparison("eval.envelope.outside", temp < min.Value || temp > max.Value);
                                foreach (int g in new[] { arid, 0 })
                                    foreach (bool ignoreHeight in new[] { false, true })
                                    {
                                        var a = new object[] { v, g, min, max, site, null, null, ignoreHeight };
                                        bool ok = (bool)group.Invoke(null, a);
                                        measures.Add("EvalGroup", v.Generator, temp, rain, height, fert, min, max, g, ignoreHeight, ok, a[5], a[6]);
                                        comparison(g == arid ? "eval.group.arid" : "eval.group", ok); calls++;
                                    }
                                var b = new object[] { v, min, max, site, null, null };
                                bool okV = (bool)vanilla.Invoke(null, b);
                                measures.Add("EvalVanilla", v.Generator, temp, rain, height, fert, min, max, okV, b[4], b[5]);
                                comparison("eval.vanilla", okV); calls++;
                                if (min == null) continue;
                                foreach (var (minR, maxR) in new[] { (0f, 255f), (0f, 600f), (60f, 61f) })
                                {
                                    var c = new object[] { v, min.Value, max.Value, minR, maxR, site, null, null, false };
                                    bool okE = (bool)earth.Invoke(null, c);
                                    measures.Add("EvalEarth", v.Generator, temp, rain, height, fert, min, max, minR, maxR, okE, c[6], c[7]);
                                    comparison("eval.earth", okE); calls++;
                                    // (EA-0339) a tree of a mod that stands for a species whatever the forest: a line of its own, so the one above stays the baseline's
                                    c[8] = true;
                                    measures.Add("EvalEarth.anyStand", v.Generator, temp, rain, height, fert, min, max, minR, maxR, (bool)earth.Invoke(null, c), c[6], c[7]);
                                }
                            }
                        }
        measures.Add("eval.calls", calls);
    }

    static void Desert(Assembly asm, Dictionary<string, MemberInfo> mapped, string candidateDir, Measurements measures, SortedDictionary<string, long> coverage)
    {
        var method = (MethodInfo)mapped["DesertTree"];
        var ruleType = asm.GetType("EarthMap.Core.RegionalTreeCatalog+Rule", true);
        var taxaField = ruleType.GetProperty("Taxa", Members) ?? throw new MissingMemberException(ruleType.FullName, "Taxa");
        var taxa = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in new[] { "regionaltrees.json", "treeregions.json" })
        {
            string path = Path.Combine(candidateDir, "assets", "earth", "config", file);
            using var stream = File.Exists(path) ? File.OpenRead(path) : File.OpenRead(path + ".br");
            using var unpacked = File.Exists(path) ? null : new BrotliStream(stream, CompressionMode.Decompress);
            using var json = JsonDocument.Parse((Stream)unpacked ?? stream);
            Collect(json.RootElement, false);
        }
        void Collect(JsonElement element, bool taxon)
        {
            if (element.ValueKind == JsonValueKind.Object)
                foreach (var p in element.EnumerateObject()) Collect(p.Value, taxon || p.Name is "taxa" or "taxon");
            else if (element.ValueKind == JsonValueKind.Array)
                foreach (var e in element.EnumerateArray()) Collect(e, taxon);
            else if (taxon && element.ValueKind == JsonValueKind.String) taxa.Add(element.GetString());
        }
        if (taxa.Count == 0) throw new InvalidOperationException("no catalogue taxa");
        string[] tests = { "Vachellia ", "Acacia ", "Tamarix ", "Olea europaea", "Olea europaea subsp. laperrinei", "Cupressus dupreziana" };
        foreach (string prefix in tests)
        {
            taxa.Add(prefix); taxa.Add(prefix.TrimEnd()); taxa.Add(prefix + "test");
            taxa.Add(prefix.ToLowerInvariant()); taxa.Add(prefix.ToUpperInvariant());
        }
        taxa.Add(""); taxa.Add("unmatched");
        foreach (string key in new[] { "acacia", "deadacacia", "rule-null", "taxa-null" }.Concat(tests.Select((_, i) => "taxon." + i)))
            foreach (bool outcome in new[] { false, true }) coverage.Add("desert." + key + "." + outcome, 0);
        void Hit(string key, bool outcome) => coverage["desert." + key + "." + outcome]++;
        foreach (string generator in new[] { "game:acacia", "game:deadacacia", "", "GAME:ACACIA", null })
            foreach (string taxon in taxa.Concat(new string[] { null }))
                for (int shape = 0; shape < 3; shape++)
                {
                    object rule = shape == 0 ? null : Activator.CreateInstance(ruleType);
                    if (shape == 2) taxaField.SetValue(rule, taxon == null ? Array.Empty<string>() : new[] { taxon });
                    bool actual = (bool)method.Invoke(null, new[] { generator, rule });
                    measures.Add("DesertTree", generator, shape, taxon, actual);
                    Hit("acacia", generator == "game:acacia"); if (generator == "game:acacia") continue;
                    Hit("deadacacia", generator == "game:deadacacia"); if (generator == "game:deadacacia") continue;
                    Hit("rule-null", rule == null); if (rule == null) continue;
                    Hit("taxa-null", shape == 1); if (shape == 1 || taxon == null) continue;
                    for (int i = 0; i < tests.Length; i++)
                    {
                        bool match = i < 3 ? taxon.StartsWith(tests[i], StringComparison.Ordinal) : taxon == tests[i];
                        Hit("taxon." + i, match); if (match) break;
                    }
                }
        // A later matching item witnesses the loop continuation and preserves collection order.
        foreach (string taxon in tests)
        {
            object rule = Activator.CreateInstance(ruleType);
            taxaField.SetValue(rule, new[] { "unmatched", taxon, "unmatched" });
            measures.Add("DesertTree.ordered", taxon, (bool)method.Invoke(null, new object[] { "", rule }));
        }
    }

    static void Masks(Dictionary<string, MemberInfo> mapped, Measurements measures)
    {
        var center = Function<Func<int, int, (double Lat, double Lon)>>(mapped, "MaskCellCenter");
        var mask = Function<Func<byte[], double, double, bool>>(mapped, "InMask");
        byte[][] patterns = { new byte[(360 * 142 + 7) / 8], Enumerable.Repeat((byte)255, (360 * 142 + 7) / 8).ToArray(),
            Enumerable.Range(0, (360 * 142 + 7) / 8).Select(i => (byte)(i * 73 + 19)).ToArray() };
        void At(double lat, double lon)
        {
            for (int i = 0; i < patterns.Length; i++) measures.Add("InMask", i, lat, lon, mask(patterns[i], lat, lon));
        }
        for (int row = 0; row < 142; row++) for (int col = 0; col < 360; col++)
        {
            var c = center(row, col);
            measures.Add("MaskCellCenter", row, col, c.Lat, c.Lon); At(c.Lat, c.Lon);
            if (row % 17 == 0 && col % 41 == 0)
            {
                var next = center(row, col + 1);
                foreach (double lon in Neighbours((c.Lon + next.Lon) / 2)) At(c.Lat, lon);
                // Invert the projection at the row edge, rather than averaging geographic latitudes.
                double lat = BoundaryLatitude(row);
                foreach (double value in Neighbours(lat)) At(value, c.Lon);
            }
        }
        foreach (double lat in new[] { -90.0, 90, -180, 180, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            foreach (double lon in new[] { -360.0, -180, 0, 180, 360, double.NaN, double.NegativeInfinity, double.PositiveInfinity }) At(lat, lon);
    }

    static double BoundaryLatitude(int row)
    {
        const double a = 6378137, e2 = .0066943799901413165;
        double e = Math.Sqrt(e2), k = Math.Cos(Math.PI / 6) / Math.Sqrt(1 - e2 * .25);
        double q = 2 * k * (7348382 - row * 96514.95774647887) / a;
        double phi = Math.Asin(Math.Clamp(q / 2, -1, 1));
        for (int i = 0; i < 20; i++)
        {
            double sin = Math.Sin(phi), d = 1 - e2 * sin * sin;
            double qp = (1 - e2) * (sin / d - Math.Log((1 - e * sin) / (1 + e * sin)) / (2 * e));
            phi += d * d / (2 * Math.Cos(phi)) * (q - qp) / (1 - e2);
        }
        return phi * 180 / Math.PI;
    }

    internal static IEnumerable<(OpCode Op, object Operand)> Instructions(MethodBase method)
    {
        byte[] bytes = method.GetMethodBody()?.GetILAsByteArray() ?? throw new InvalidOperationException("no body: " + method);
        var ops = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => unchecked((ushort)op.Value));
        for (int i = 0; i < bytes.Length;)
        {
            ushort code = bytes[i++]; if (code == 0xfe) code = (ushort)(0xfe00 | bytes[i++]);
            var op = ops[code]; object operand = null;
            int size = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, i),
                _ => 4,
            };
            if (op == OpCodes.Ldc_R8) operand = BitConverter.ToDouble(bytes, i);
            else if (op == OpCodes.Ldc_R4) operand = BitConverter.ToSingle(bytes, i);
            else if (op == OpCodes.Ldc_I4) operand = BitConverter.ToInt32(bytes, i);
            else if (op == OpCodes.Ldc_I4_S) operand = (int)(sbyte)bytes[i];
            else if (op == OpCodes.Ldc_I8) operand = BitConverter.ToInt64(bytes, i);
            else if (op.Value >= OpCodes.Ldc_I4_M1.Value && op.Value <= OpCodes.Ldc_I4_8.Value) operand = op.Value - OpCodes.Ldc_I4_0.Value;
            else if (op == OpCodes.Ldstr) operand = method.Module.ResolveString(BitConverter.ToInt32(bytes, i));
            else if (op.OperandType == OperandType.InlineMethod) operand = method.Module.ResolveMethod(BitConverter.ToInt32(bytes, i), method.DeclaringType.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
            i += size;
            yield return (op, operand);
        }
    }

    static void Constants(Assembly asm, List<string> lines) => VegetationConstants.Check(asm, lines, Value);
}
