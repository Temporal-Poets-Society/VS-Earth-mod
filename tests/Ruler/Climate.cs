using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace EarthRuler;

public static class Climate
{
    /// <summary>4: without the inverse of the aridity and the grass colour's formulas, calendars and shader edit, which Earth no
    /// longer has (decision 0129).</summary>
    public const int Version = 4;

    static readonly (string Name, string OldOwner, string NewOwner, int Arity)[] NameMap =
    {
        ("HotDesert", "EarthMap.Core.MountainEcology", "EarthMap.Core.ClimateSampler", 3),
        ("Aridity", "EarthMap.Core.SoilFertility", "EarthMap.Core.ClimateSampler", 2),
        ("Ai", "EarthMap.Core.SoilFertility", "EarthMap.Core.ClimateSampler", -1),
        ("Rain", "EarthMap.Core.SoilFertility", "EarthMap.Core.ClimateSampler", -1),
    };

    const string ThresholdCrossGrid = "rain=0,50,70,95,255;warm=-30,15,20,45;dry=0,0.25,0.3,1";
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
    const int FirstUseProcesses = 20, FirstUseThreads = 32;

    public static int Run(string candidateDir, string outFile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var asm = CandidateAssembly(candidateDir);
        var mapped = Resolve(asm);
        string oracle = AridityHash(mapped, InvokeAridity(mapped));
        CheckFirstUse(candidateDir, oracle);
        var hot = ((MethodInfo)mapped["HotDesert"]).CreateDelegate<System.Func<double, double, double, bool>>();
        var aridity = ((MethodInfo)mapped["Aridity"]).CreateDelegate<System.Func<double, double, double>>();
        var ai = Read<double[]>((FieldInfo)mapped["Ai"]);
        var rain = Read<double[]>((FieldInfo)mapped["Rain"]);
        CheckKnots(ai, "Ai"); CheckKnots(rain, "Rain");
        if (ai.Length != rain.Length) throw new InvalidOperationException("Ai/Rain lengths differ");

        using var inputs = new Digest();
        using var measures = new Measures();
        measures.Add("Aridity.tables.shape", "Ai static initonly double[]; Rain static initonly double[]");
        measures.Add("Aridity.oracle.hash", oracle);
        measures.Add("Aridity.first-use.processes", FirstUseProcesses);
        measures.Add("Aridity.first-use.threads-per-process", FirstUseThreads);
        measures.Add("Aridity.first-use.hashes", FirstUseProcesses * FirstUseThreads);
        measures.Add("Aridity.first-use.hash", oracle);
        var coverage = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void Hit(string name) => coverage[name] = coverage.GetValueOrDefault(name) + 1;
        void Require(string name) => coverage.TryAdd(name, 0);
        foreach (string comparison in new[] { "rain<70", "warm>15", "dry<0.25" })
            foreach (bool outcome in new[] { false, true }) Require("HotDesert." + comparison + "." + outcome);
        Require("Aridity.lower"); Require("Aridity.upper"); Require("Aridity.NaN");
        for (int i = 1; i < rain.Length; i++) Require("Aridity.interval." + i);

        void Hot(double r, double w, double d)
        {
            inputs.Value("HotDesert"); inputs.Value(r); inputs.Value(w); inputs.Value(d);
            measures.Add("HotDesert", hot(r, w, d));
            bool a = r < 70, b = w > 15, c = d < .25;
            Hit("HotDesert.rain<70." + a);
            if (a) Hit("HotDesert.warm>15." + b);
            if (a && b) Hit("HotDesert.dry<0.25." + c);
        }
        for (int r = 0; r <= 510; r++)
            for (int w = 0; w <= 300; w++)
                for (int d = 0; d <= 20; d++) Hot(r * .5, -30 + w * .25, d * .05);

        inputs.Value(ThresholdCrossGrid);
        var coarse = ThresholdCrossGrid.Split(';').Select(part => part.Split('=')[1].Split(',')
            .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray();
        foreach (double r in Neighbours(70)) foreach (double w in coarse[1]) foreach (double d in coarse[2]) Hot(r, w, d);
        foreach (double w in Neighbours(15)) foreach (double r in coarse[0]) foreach (double d in coarse[2]) Hot(r, w, d);
        foreach (double d in Neighbours(.25)) foreach (double r in coarse[0]) foreach (double w in coarse[1]) Hot(r, w, d);

        void Interval(string name, double value, double[] knots, double lower)
        {
            if (double.IsNaN(value)) { Hit(name + ".NaN"); return; }
            if (!(value > lower)) { Hit(name + ".lower"); return; }
            if (value >= knots[^1]) { Hit(name + ".upper"); return; }
            int i = 1;
            while (value > knots[i]) i++;
            Hit(name + ".interval." + i);
        }
        void Arid(double r, double d)
        {
            inputs.Value("Aridity"); inputs.Value(r); inputs.Value(d);
            measures.Add("Aridity", aridity(r, d));
            Interval("Aridity", r / Math.Max(.75, 1 - .25 * Math.Clamp(d, 0, 1)), rain, 0);
            foreach (double factor in new[] { 0.0, -1, 1, .7, 1.4, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            {
                inputs.Value("ClimateSample.AridityOf"); inputs.Value(r); inputs.Value(d); inputs.Value(factor);
                var sample = new EarthData.ClimateSample { Rain = r, DrySummer = d, PenmanFactor = factor };
                measures.Add("ClimateSample.AridityOf", sample.AridityOf(r));
            }
        }
        var special = new[] { 0.0, -1, -100, double.NaN, double.NegativeInfinity, double.PositiveInfinity };
        foreach (double knot in ai.Concat(rain).Concat(special))
            foreach (double value in Neighbours(knot))
            {
                foreach (double d in new[] { 0.0, .3, 1 }) Arid(value, d);
            }
        for (int r = 0; r <= 30000; r++)
            foreach (double d in new[] { 0.0, .3, 1 })
                Arid(r * .01, d);

        Dump(measures, inputs, "Ai", ai); Dump(measures, inputs, "Rain", rain);
        foreach (var (owner, fields) in new (string, string[])[]
        {
            ("EarthMap.Core.SeasonCurve", new[] { "Kernel" }),
            ("EarthMap.Core.DayShape", new[] { "plMean", "plRange", "mean", "range" }),
            ("EarthMap.Core.ClimateCodes", new[] { "Hundredths", "DrynessOf" }),
            ("EarthMap.Core.SkyLook", new[] { "Settings" }),
            ("EarthMap.Core.StoneRecolour", new[] { "TemplateDirs" }),
            ("EarthMap.EarthStoneTextures", new[] { "Rocks", "CrushedTemplates" }),
            ("EarthMap.EarthDate", new[] { "MonthCodes", "RealMonthDays" }),
        })
        {
            var type = asm.GetType(owner, throwOnError: true);
            foreach (string name in fields)
            {
                var field = type.GetField(name, Static) ?? throw new MissingFieldException(owner, name);
                Dump(measures, inputs, type.Name + "." + name, Read<object>(field));
            }
        }
        for (int lon = -360; lon <= 360; lon++)
            foreach (double hours in new[] { 24.0, 18 })
            {
                inputs.Value("SpawnTime.MorningShift"); inputs.Value(lon * .5); inputs.Value(hours);
                measures.Add("SpawnTime.MorningShift", SpawnTime.MorningShift(lon * .5, hours));
                for (int hour = 0; hour <= 23; hour++)
                {
                    inputs.Value("SpawnTime.LocalHour"); inputs.Value(hour); inputs.Value(lon * .5); inputs.Value(hours);
                    measures.Add("SpawnTime.LocalHour", SpawnTime.LocalHour(hour, lon * .5, hours));
                }
            }
        SeasonCallers(candidateDir, measures, inputs, coverage);
        var observations = BindingCallers(asm, measures, inputs);
        var missing = coverage.Where(kv => kv.Value == 0).Select(kv => "uncovered " + kv.Key).ToList();
        foreach (string line in missing) Console.WriteLine(line);
        if (missing.Count > 0) throw new InvalidOperationException(string.Join("; ", missing));
        var lines = new List<string> { "climate-ruler " + Version, Program.Identity() };
        lines.Add("aridity-oracle sha256 " + oracle);
        lines.AddRange(measures.Lines());
        lines.AddRange(coverage.Select(kv => "coverage " + kv.Key + " " + kv.Value));
        lines.AddRange(observations);
        lines.Add("inputs " + inputs.Count + " " + inputs.Finish());
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    static Assembly CandidateAssembly(string candidateDir)
    {
        var asm = typeof(EarthData).Assembly;
        if (Program.Sha(Path.Combine(candidateDir, "EarthMap.dll")) != Program.Sha(asm.Location))
            throw new InvalidOperationException("the loaded EarthMap.dll is not the candidate folder's DLL");
        return asm;
    }

    static double InvokeAridity(Dictionary<string, MemberInfo> mapped)
        => (double)((MethodInfo)mapped["Aridity"]).Invoke(null, new object[] { 95.0, .5 });

    static string AridityHash(Dictionary<string, MemberInfo> mapped, double first)
    {
        var ai = Read<double[]>((FieldInfo)mapped["Ai"]);
        var rain = Read<double[]>((FieldInfo)mapped["Rain"]);
        CheckKnots(ai, "Ai"); CheckKnots(rain, "Rain");
        if (ai.Length != rain.Length) throw new InvalidOperationException("Ai/Rain lengths differ");
        var dump = new StringBuilder();
        string Hex(double value) => BitConverter.DoubleToInt64Bits(value).ToString("X16", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (name, knots) in new[] { ("Ai", ai), ("Rain", rain) })
        {
            dump.Append(name).Append('\n');
            foreach (double knot in knots) dump.Append(Hex(knot)).Append('\n');
        }
        // Retain the first return too, so a later successful read cannot hide a bad first call.
        dump.Append("Aridity first ").Append(Hex(95)).Append(' ').Append(Hex(.5)).Append(' ').Append(Hex(first)).Append('\n');
        var values = ai.Concat(rain)
            .Concat(ai.Zip(ai.Skip(1), (a, b) => (a + b) / 2))
            .Concat(rain.Zip(rain.Skip(1), (a, b) => (a + b) / 2))
            .Concat(new[] { 0.0, -1, -100, double.NaN, double.NegativeInfinity, double.PositiveInfinity }).ToArray();
        foreach (double value in values)
            foreach (double drySummer in new[] { 0.0, .5, 1 })
            {
                double result = (double)((MethodInfo)mapped["Aridity"]).Invoke(null, new object[] { value, drySummer });
                dump.Append("Aridity ").Append(Hex(value)).Append(' ').Append(Hex(drySummer)).Append(' ').Append(Hex(result)).Append('\n');
            }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dump.ToString())));
    }

    public static int FirstUse(string candidateDir)
    {
        // Metadata alone keeps candidate code and field reads behind the barrier.
        var mapped = Resolve(CandidateAssembly(candidateDir));
        using var barrier = new Barrier(FirstUseThreads + 1);
        var hashes = new string[FirstUseThreads];
        var failures = new Exception[FirstUseThreads];
        var threads = new Thread[FirstUseThreads];
        for (int i = 0; i < threads.Length; i++)
        {
            int index = i;
            threads[i] = new Thread(() =>
            {
                try
                {
                    if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("first-use barrier timed out");
                    double first = InvokeAridity(mapped);
                    hashes[index] = AridityHash(mapped, first);
                }
                catch (Exception e) { failures[index] = e; }
            }) { IsBackground = true };
            threads[i].Start();
        }
        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("first-use release barrier timed out");
        var wait = Stopwatch.StartNew();
        foreach (var thread in threads)
            if (!thread.Join((int)Math.Max(0, 40000 - wait.ElapsedMilliseconds)))
                throw new TimeoutException("first-use thread timed out");
        if (failures.Any(e => e != null)) throw new AggregateException(failures.Where(e => e != null));
        foreach (string hash in hashes) Console.WriteLine(hash);
        return 0;
    }

    static void CheckFirstUse(string candidateDir, string oracle)
    {
        for (int i = 0; i < FirstUseProcesses; i++)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            start.ArgumentList.Add(typeof(Climate).Assembly.Location);
            start.ArgumentList.Add("climate-first-use");
            start.ArgumentList.Add(Path.GetFullPath(candidateDir));
            using var child = Process.Start(start) ?? throw new InvalidOperationException("cannot start climate-first-use");
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            bool exited = child.WaitForExit(60000);
            if (!exited) { child.Kill(entireProcessTree: true); child.WaitForExit(); }
            string output = stdout.GetAwaiter().GetResult(), error = stderr.GetAwaiter().GetResult();
            var hashes = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd('\r')).ToArray();
            if (!exited || child.ExitCode != 0 || hashes.Length != FirstUseThreads || hashes.Any(hash => hash != oracle))
                throw new InvalidOperationException($"climate-first-use process {i + 1}: {(exited ? "exit " + child.ExitCode : "timed out after 60 seconds")}; expected {FirstUseThreads} hashes of {oracle}\nstdout:\n{output}\nstderr:\n{error}");
        }
    }

    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    static MethodInfo Method(Type type, string name, params Type[] args)
        => type.GetMethod(name, Instance, null, args, null) ?? throw new MissingMethodException(type.FullName, name);

    static PropertyInfo Property(Type type, string name)
        => type.GetProperty(name, Instance) ?? throw new MissingMemberException(type.FullName, name);

    static FieldInfo Field(Type type, string name)
        => type.GetField(name, Instance) ?? throw new MissingFieldException(type.FullName, name);

    static void SeasonCallers(string candidateDir, Measures measures, Digest inputs, SortedDictionary<string, long> coverage)
    {
        Stream Open(string name)
        {
            // Only the base climate is needed; terrain and optional overlays cannot affect these callers.
            if (name is not ("earth.json" or "climate.bin")) return null;
            byte[] bytes = File.ReadAllBytes(Path.Combine(candidateDir, "earthdata", name));
            inputs.Value(name); inputs.Value(Convert.ToHexString(SHA256.HashData(bytes)));
            return new MemoryStream(bytes, false);
        }
        var data = EarthData.Load(Open, false);
        var geometry = new EarthGeometry
        {
            RingStart = 0, RingLength = 36000, Wraps = true, Gutter = 0,
            EquatorZ = 10000, BlocksPerDegreeZ = 100, SeamLon0 = -180,
        };
        var model = new TerrainModel(data, geometry, VerticalScale.ForWorld(384, 165), 12345);
        var asm = typeof(EarthData).Assembly;
        var rootType = asm.GetType("EarthMap.EarthRoot", true);
        var root = Activator.CreateInstance(rootType, true);
        Property(rootType, "Data").SetValue(root, data);
        Property(rootType, "Model").SetValue(root, model);
        Property(rootType, "Params").SetValue(root, new EarthParams());
        var hooksType = asm.GetType("EarthMap.EarthClimateHooks", true);
        var constructor = hooksType.GetConstructor(Instance, null, new[] { rootType }, null)
            ?? throw new MissingMethodException(hooksType.FullName, ".ctor");
        var hooks = constructor.Invoke(new[] { root });
        var vanilla = Method(hooksType, "VanillaSeasonDay", typeof(ClimateCondition), typeof(BlockPos), typeof(double), typeof(IGameCalendar));
        var correction = Method(hooksType, "SeasonCorrection", typeof(BlockPos), typeof(double));
        // A normal constructor without Start leaves both noise fields null, while retaining the real vanilla system.
        var temperatureType = Assembly.Load("VSSurvivalMod").GetType("Vintagestory.GameContent.ModTemperature", true);
        var temperature = Activator.CreateInstance(temperatureType);
        foreach (string field in new[] { "YearlyTemperatureNoise", "DailyTemperatureNoise" })
            if (Field(temperatureType, field).GetValue(temperature) != null)
                throw new InvalidOperationException("ModTemperature constructor initialized " + field);
        int temperatureRequests = 0;
        var loader = Fake<IModLoader>((method, args) =>
        {
            if (method.Name == "GetModSystem" && method.IsGenericMethod && method.GetGenericArguments().Single() == temperatureType)
            { temperatureRequests++; return temperature; }
            throw new NotSupportedException("season loader: " + method.Name);
        });
        foreach (string caller in new[] { "VanillaSeasonDay", "SeasonCorrection" })
            foreach (string branch in new[] { "override.True", "override.False", "latitude>0.True", "latitude>0.False" })
                coverage.Add(caller + "." + branch, 0);
        foreach (int days in new[] { 108, 365 })
            foreach (int latitude in new[] { -60, -30, -1, 0, 1, 30, 60 })
                foreach (float? over in new float?[] { null, 0, .25f, .5f, .99f })
                {
                    double lat = latitude / 90.0;
                    string activeCaller = null;
                    GetLatitudeDelegate latitudeAt = _ =>
                    {
                        if (!over.HasValue) coverage[activeCaller + ".latitude>0." + (lat > 0)]++;
                        return lat;
                    };
                    object SeasonOverride()
                    {
                        coverage[activeCaller + ".override." + over.HasValue]++;
                        return over;
                    }
                    var calendar = Fake<IGameCalendar>((method, args) => method.Name switch
                    {
                        "get_DaysPerYear" => days,
                        "get_HoursPerDay" => 24f,
                        "get_DaysPerMonth" => 9,
                        "get_OnGetLatitude" => latitudeAt,
                        "get_SeasonOverride" => SeasonOverride(),
                        _ => throw new NotSupportedException("calendar: " + method.Name),
                    });
                    var world = Fake<IWorldAccessor>((method, args) => method.Name == "get_Calendar" ? calendar
                        : throw new NotSupportedException("season world: " + method.Name));
                    var api = Fake<ICoreAPI>((method, args) => method.Name switch
                    {
                        "get_World" => world,
                        "get_ModLoader" => loader,
                        _ => throw new NotSupportedException("season api: " + method.Name),
                    });
                    Property(rootType, "Api").SetValue(root, api);
                    geometry.FromGeo(latitude, 15, out double x, out double z);
                    var pos = new BlockPos((int)Math.Round(x), 120, (int)Math.Round(z), 0);
                    var geo = geometry.ToGeo(pos.X, pos.Z);
                    var sample = data.SampleClimate(geo.Lat, geo.Lon);
                    if (latitude == 0 && sample.TWarm == sample.TCold)
                        throw new InvalidOperationException("equatorial season probe needs a nonzero real swing");
                    for (int day = 0; day < days; day++)
                    {
                        double totalDays = day + .375;
                        inputs.Value("season"); inputs.Value(days); inputs.Value(latitude); inputs.Value(lat);
                        inputs.Value(over.HasValue); if (over.HasValue) inputs.Value(over.Value);
                        inputs.Value(totalDays); inputs.Value(pos.X); inputs.Value(pos.Y); inputs.Value(pos.Z);
                        var climate = new ClimateCondition { Rainfall = .4f, WorldgenRainfall = .6f };
                        inputs.Value(climate.Rainfall); inputs.Value(climate.WorldgenRainfall);
                        activeCaller = "VanillaSeasonDay";
                        double a = (double)vanilla.Invoke(hooks, new object[] { climate, pos, totalDays, calendar });
                        activeCaller = "SeasonCorrection";
                        double b = (double)correction.Invoke(hooks, new object[] { pos, totalDays });
                        measures.Add("VanillaSeasonDay", a); measures.Add("SeasonCorrection", b);
                        double s = over.HasValue
                            ? GameMath.Smootherstep(Math.Abs(GameMath.CyclicValueDistance(.5f, over.Value * 12f, 12f) / 6f))
                            : GameMath.Smootherstep(Math.Abs(GameMath.CyclicValueDistance(lat > 0 ? .5 : 6.5, totalDays / days % 1 * 12, 12.0) / 6));
                        measures.Add("season.expected-s", s);
                        double swing = Math.Abs(lat) * 65;
                        double expectedVanilla = -swing / 2;
                        expectedVanilla += swing * s;
                        double dayRange = 18f - climate.WorldgenRainfall * 13f;
                        expectedVanilla += (GameMath.SmoothStep(Math.Abs(GameMath.CyclicValueDistance(4.0, totalDays % 1 * 24, 24.0) / 12)) - .5) * dayRange;
                        double expectedCorrection = (sample.TWarm - sample.TCold - swing) * (s - .5)
                            + ((sample.TWarm + sample.TCold) / 2 - sample.TMean);
                        if (BitConverter.DoubleToInt64Bits(a) != BitConverter.DoubleToInt64Bits(expectedVanilla)
                            || BitConverter.DoubleToInt64Bits(b) != BitConverter.DoubleToInt64Bits(expectedCorrection))
                            throw new InvalidOperationException($"season caller differs: days={days}, latitude={latitude}, override={over}, day={day}");
                    }
                }
        if (temperatureRequests != 1) throw new InvalidOperationException("VanillaSeasonDay did not resolve ModTemperature exactly once");
    }

    public class FakeProxy : DispatchProxy
    {
        public System.Func<MethodInfo, object[], object> Call;
        protected override object Invoke(MethodInfo method, object[] args) => Call(method, args);
    }

    static T Fake<T>(System.Func<MethodInfo, object[], object> call) where T : class
    {
        var fake = DispatchProxy.Create<T, FakeProxy>();
        ((FakeProxy)(object)fake).Call = call;
        return fake;
    }

    public class BindingTarget : ModSystem
    {
        public readonly List<string> Calls = new();
    }

    public class BindingOk : BindingTarget
    {
        public object config = new SunConfig();
        public void SetLongitudeProvider(System.Func<double, double?> provider)
            => Calls.Add("longitude " + (provider == null ? "clear" : provider(123.0)?.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        public bool SuggestSetting(string name, string value)
        {
            bool applied = name != "MoonSizeDeg";
            Calls.Add("suggest " + name + "=" + value + " " + applied);
            return applied;
        }
    }

    public class SunConfig { public bool LongitudeAwareSun => true; }

    public class BindingThrows : BindingTarget
    {
        public void SetLongitudeProvider(System.Func<double, double?> provider)
        { Calls.Add("longitude throws"); throw new InvalidOperationException("longitude unavailable"); }
        public bool SuggestSetting(string name, string value)
        { Calls.Add("suggest throws " + name + "=" + value); throw new InvalidOperationException("suggestion unavailable"); }
    }

    public class BindingVoid : BindingTarget
    {
        public void SuggestSetting(string name, string value)
        { Calls.Add("void " + name + "=" + value); throw new InvalidOperationException("void suggestion called"); }
    }

    static List<string> BindingCallers(Assembly asm, Measures measures, Digest inputs)
    {
        var lines = new List<string>();
        foreach (string scenario in new[] { "absent", "binding", "missing", "throws", "void" })
            foreach (string path in new[] { "AstraTerraLongitude", "AstraTerraLook", "SkyLook.binding" })
            {
                inputs.Value(path); inputs.Value(scenario);
                var logs = new List<(string Level, string Text)>();
                var logger = Fake<ILogger>((method, args) =>
                {
                    int offset = method.Name == "Log" ? 1 : 0;
                    string level = offset == 1 ? args[0].ToString() : method.Name;
                    string text = (string)args[offset];
                    if (args.Length > offset + 1)
                        text = string.Format(System.Globalization.CultureInfo.InvariantCulture, text, (object[])args[offset + 1]);
                    logs.Add((level, text));
                    return null;
                });
                BindingTarget target = null;
                if (scenario != "absent")
                {
                    // The lookup matches the full type name; separate fake assemblies allow every API shape.
                    Type parent = scenario switch
                    {
                        "binding" => typeof(BindingOk), "throws" => typeof(BindingThrows),
                        "void" => typeof(BindingVoid), _ => typeof(BindingTarget),
                    };
                    var dynamicAssembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ClimateFake" + path + scenario), AssemblyBuilderAccess.Run);
                    var builder = dynamicAssembly.DefineDynamicModule("fake").DefineType("AstraTerra.AstraTerraModSystem", TypeAttributes.Public, parent);
                    builder.DefineDefaultConstructor(MethodAttributes.Public);
                    target = (BindingTarget)Activator.CreateInstance(builder.CreateType());
                }
                var loader = Fake<IModLoader>((method, args) => method.Name switch
                {
                    "get_Systems" => target == null ? Array.Empty<ModSystem>() : new ModSystem[] { target },
                    "GetMod" => null,
                    _ => throw new NotSupportedException("binding loader: " + method.Name),
                });
                var api = Fake<ICoreAPI>((method, args) => method.Name switch
                {
                    "get_ModLoader" => loader, "get_Logger" => logger,
                    _ => throw new NotSupportedException("binding api: " + method.Name),
                });
                string label = path + "." + scenario;
                void Record(string name, object value)
                {
                    measures.Add(label + "." + name, value);
                    lines.Add("observation " + label + "." + name + " " + System.Text.Json.JsonSerializer.Serialize(value));
                }
                bool longitude = path == "AstraTerraLongitude";
                var type = asm.GetType("EarthMap." + (longitude ? path : "AstraTerraLook"), true);
                var caller = Activator.CreateInstance(type, true);
                var method = longitude ? Method(type, "Bind", typeof(ICoreAPI), typeof(System.Func<double, double?>), typeof(ILogger))
                    : Method(type, "Suggest", typeof(ICoreAPI), typeof(ILogger));
                var arguments = longitude ? new object[] { api, (System.Func<double, double?>)(x => x / 1000), logger } : new object[] { api, logger };
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    object result = method.Invoke(caller, arguments);
                    Record("return", method.ReturnType == typeof(void) ? "void" : result ?? "null");
                    if (longitude)
                    {
                        Record("bound", Field(type, "bound").GetValue(caller) != null);
                        Record("Bound", Property(type, "Bound").GetValue(caller));
                        Record("reported", Field(type, "reported").GetValue(caller));
                        Record("SunFollowsLongitude", Property(type, "SunFollowsLongitude").GetValue(caller));
                    }
                }
                if (longitude)
                {
                    Record("clear.return", Method(type, "Clear").Invoke(caller, null) ?? "void");
                    Record("clear.bound", Field(type, "bound").GetValue(caller) != null);
                    Record("clear.reported", Field(type, "reported").GetValue(caller));
                }
                Record("calls.count", target?.Calls.Count ?? 0);
                if (target != null) foreach (string call in target.Calls) Record("call", call);
                Record("logs.count", logs.Count);
                foreach (var log in logs) { Record("log.level", log.Level); Record("log.text", log.Text); }
            }
        return lines;
    }

    static Dictionary<string, MemberInfo> Resolve(Assembly asm)
    {
        var found = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
        foreach (var row in NameMap)
        {
            var choices = new List<MemberInfo>();
            foreach (string owner in new[] { row.OldOwner, row.NewOwner })
            {
                var type = asm.GetType(owner);
                if (type == null) continue;
                MemberInfo member = row.Arity < 0 ? type.GetField(row.Name, Static | BindingFlags.Instance)
                    : type.GetMethod(row.Name, Static, null, Enumerable.Repeat(typeof(double), row.Arity).ToArray(), null);
                if (member != null) choices.Add(member);
            }
            if (choices.Count != 1)
                throw new InvalidOperationException($"name map {row.Name}: expected exactly one of {row.OldOwner}, {row.NewOwner}; found {choices.Count}");
            if (choices[0] is FieldInfo f && (!f.IsStatic || !f.IsInitOnly || f.FieldType != typeof(double[])))
                throw new InvalidOperationException("name map " + row.Name + " must be static initonly double[]: " + f.DeclaringType.FullName);
            found.Add(row.Name, choices[0]);
        }
        return found;
    }

    static T Read<T>(FieldInfo field)
        => field.GetValue(null) is T value ? value : throw new InvalidOperationException("null or wrong type: " + field.DeclaringType.FullName + "." + field.Name);

    static IEnumerable<double> Neighbours(double value)
    {
        yield return Math.BitDecrement(value); yield return value; yield return Math.BitIncrement(value);
    }

    static void CheckKnots(double[] knots, string name)
    {
        if (knots.Length < 2 || knots.Any(x => !double.IsFinite(x)) || knots.Zip(knots.Skip(1)).Any(p => p.First >= p.Second))
            throw new InvalidOperationException("invalid knots: " + name);
    }

    static void Dump(Measures measures, Digest inputs, string name, object value)
    {
        inputs.Value(name);
        if (value is Array a)
        {
            inputs.Value(a.Rank);
            for (int i = 0; i < a.Rank; i++) { inputs.Value(a.GetLowerBound(i)); inputs.Value(a.GetLength(i)); }
            foreach (object item in a) measures.Add(name, item);
        }
        else if (value is IReadOnlyList<KeyValuePair<string, string>> settings)
        {
            inputs.Value(settings.Count);
            foreach (var pair in settings) measures.Add(name, pair);
        }
        else throw new InvalidOperationException("unsupported table " + name);
    }

    sealed class Measures : IDisposable
    {
        readonly SortedDictionary<string, Digest> all = new(StringComparer.Ordinal);
        public void Add(string name, object value)
        {
            if (!all.TryGetValue(name, out var digest)) all.Add(name, digest = new Digest());
            digest.Value(value);
        }
        public IEnumerable<string> Lines()
            => all.Select(kv => "measure " + kv.Key + " " + kv.Value.Finish() + " " + kv.Value.Count);
        public void Dispose() { foreach (var digest in all.Values) digest.Dispose(); }
    }

    sealed class Digest : IDisposable
    {
        readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly byte[] buffer = new byte[8192];
        int used;
        public long Count { get; private set; }
        void Bytes(ReadOnlySpan<byte> bytes)
        {
            while (!bytes.IsEmpty)
            {
                int n = Math.Min(bytes.Length, buffer.Length - used);
                bytes[..n].CopyTo(buffer.AsSpan(used)); used += n; bytes = bytes[n..];
                if (used == buffer.Length) { hash.AppendData(buffer); used = 0; }
            }
        }
        void Word(long bits)
        {
            Span<byte> bytes = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(bytes, bits); Bytes(bytes);
        }
        void String(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value); Word(bytes.Length); Bytes(bytes);
        }
        public void Value(object value)
        {
            switch (value)
            {
                case double d: Word(BitConverter.DoubleToInt64Bits(d)); break;
                case float f:
                    Span<byte> bytes = stackalloc byte[4];
                    BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(f)); Bytes(bytes); break;
                case int i: Word(i); break;
                case bool b: Word(b ? 1 : 0); break;
                case string s: String(s); break;
                case KeyValuePair<string, string> pair: String(pair.Key); String(pair.Value); break;
                default: throw new InvalidOperationException("null or unsupported climate value");
            }
            Count++;
        }
        public string Finish()
        {
            hash.AppendData(buffer, 0, used); used = 0;
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        public void Dispose() => hash.Dispose();
    }
}
