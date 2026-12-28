using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

public static class K1
{
    public const int Version = 1;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    sealed class Failure : Exception { public Failure(string message) : base(message) { } }

    sealed class Digest
    {
        readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly byte[] bytes = new byte[8];
        public long Values;
        public void I(long value) { BitConverter.TryWriteBytes(bytes, value); hash.AppendData(bytes); Values++; }
        public void D(double value) => I(BitConverter.DoubleToInt64Bits(value));
        public void S(string value)
        {
            var b = Encoding.UTF8.GetBytes(value ?? "\0null");
            I(b.Length); hash.AppendData(b);
        }
        public string Done() => Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    static string Line(string name, Digest d) => $"{name} {d.Values} {d.Done()}";
    static object Get(object o, string name) => o.GetType().GetField(name, Instance)?.GetValue(o)
        ?? o.GetType().GetProperty(name, Instance)?.GetValue(o)
        ?? throw new Failure(o.GetType().FullName + "." + name + " is missing or null");
    static object Maybe(object o, string name)
    {
        var f = o.GetType().GetField(name, Instance);
        if (f != null) return f.GetValue(o);
        var p = o.GetType().GetProperty(name, Instance) ?? throw new Failure(o.GetType().FullName + "." + name + " is missing");
        return p.GetValue(o);
    }
    static FieldInfo Field(Type t, string name, BindingFlags flags) => t.GetField(name, flags) ?? throw new Failure(t.FullName + "." + name + " is missing");
    static long Id(object model) => Convert.ToInt64(Get(model, "CacheId"));

    static void Members(Digest d, object value, int depth)
    {
        if (depth > 32) throw new Failure("recursive public members of " + value.GetType().FullName);
        var members = new List<(string Name, Func<object> Read)>();
        foreach (var f in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public))
            members.Add((f.Name, () => f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(f.IsStatic ? null : value)));
        foreach (var p in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public))
            if (p.GetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0) members.Add((p.Name, () => p.GetValue(value)));
        d.I(members.Count);
        foreach (var m in members.OrderBy(m => m.Name, StringComparer.Ordinal)) { d.S(m.Name); Value(d, m.Read(), depth + 1); }
    }

    static void Value(Digest d, object value, int depth = 0)
    {
        switch (value)
        {
            case null: d.S(null); break;
            case double v: d.D(v); break;
            case float v: d.I(BitConverter.SingleToInt32Bits(v)); break;
            case bool v: d.I(v ? 1 : 0); break;
            case char v: d.I(v); break;
            case ulong v: d.I(unchecked((long)v)); break;
            case byte or sbyte or short or ushort or int or uint or long: d.I(Convert.ToInt64(value)); break;
            case string v: d.S(v); break;
            case Enum v: Value(d, Convert.ChangeType(v, Enum.GetUnderlyingType(v.GetType())), depth); break;
            case IEnumerable list:
                int count = 0;
                foreach (var item in list) { Value(d, item, depth + 1); count++; }
                d.I(count); break;
            default: Members(d, value, depth); break;
        }
    }

    static string Constants(Dictionary<string, long> activity)
    {
        var d = new Digest();
        foreach (string name in new[] { "TerrainModel", "TerrainColumns" })
        {
            var type = typeof(TerrainModel).Assembly.GetType("EarthMap.Core." + name);
            var fields = type?.GetFields(Static).Where(f => f.Name.StartsWith("Water", StringComparison.Ordinal)
                && f.FieldType.IsPrimitive && (f.IsLiteral || f.IsInitOnly)).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray() ?? Array.Empty<FieldInfo>();
            if (name == "TerrainColumns" && fields.Length == 0) throw new Failure("TerrainColumns has no Water constants");
            activity[name + "Water"] = fields.Length;
            foreach (var f in fields)
            {
                d.S(name + "." + f.Name); d.S(f.FieldType.FullName);
                Value(d, f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null));
            }
        }
        return Line("constants", d);
    }

    static string Channels(TerrainModel model, EarthParams p, Dictionary<string, long> activity)
    {
        var channels = Maybe(model, "Channels");
        bool required = p.Rivers && p.RiverChannels > 0 && p.Coasts == 0;
        if (channels == null)
        {
            if (required) throw new Failure("no river-exit channels");
            return "channels none";
        }
        var list = ((IEnumerable)Get(channels, "Channels")).Cast<object>().ToArray();
        activity["channels"] = list.Length;
        activity["riverExits"] = list.Count(c => !(bool)Get(c, "Canal"));
        activity["fineCourses"] = list.Count(c => !(bool)Get(c, "Canal") && (bool)Get(c, "Fine"));
        if (required && (activity["riverExits"] == 0 || activity["fineCourses"] == 0))
            throw new Failure("no river exit or fine-grid course (Channel.Canal / Channel.Fine)");
        if (list.Length == 0 && Convert.ToInt32(Get(channels, "AlreadyDeep")) == 0 && Convert.ToInt32(Get(channels, "NoWay")) == 0
            && !((IEnumerable)Get(channels, "NoWayReaches")).Cast<object>().Any()) return "channels none";
        var d = new Digest();
        foreach (string name in new[] { "AlreadyDeep", "NoWay", "NoWayReaches", "Channels" }) { d.S(name); Value(d, Get(channels, name)); }
        return Line("channels", d);
    }

    static int Workers()
    {
        var type = typeof(TerrainModel).Assembly.GetType("EarthMap.Core.ParallelWork", true);
        return (int)(type.GetProperty("DefaultWorkers", Static) ?? throw new Failure("ParallelWork.DefaultWorkers missing")).GetValue(null);
    }

    static void SequentialChannels(string mod, string store, string paramsFile, string output, string expected)
    {
        if (expected == "channels none") return;
        if (Workers() <= 1) throw new Failure("parallel channels not measured: ParallelWork.DefaultWorkers <= 1");
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { typeof(K1).Assembly.Location, "k1-channels", mod, store ?? "-", paramsFile, output + ".channels" }) start.ArgumentList.Add(arg);
        start.Environment["DOTNET_PROCESSOR_COUNT"] = "1";
        using var child = Process.Start(start);
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        child.WaitForExit();
        string log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        File.WriteAllText(output + ".channels.log", log);
        Console.Write(log);
        if (child.ExitCode == 2) throw new ProbeDataMissing("sequential channels: " + log);
        if (child.ExitCode != 0) throw new Failure("sequential channels child exited " + child.ExitCode);
        string actual = File.ReadAllText(output + ".channels");
        if (actual != expected + "\n") throw new Failure("sequential channels differ: " + actual.Trim() + " / " + expected);
        Console.WriteLine("sequential channels equal: " + expected);
    }

    readonly record struct Answer(bool Result, long Side);
    static Answer Coast(TerrainModel model, double lat, double lon)
    {
        var method = model.GetType().GetMethod("CoastSideAt", new[] { typeof(double), typeof(double), typeof(double).MakeByRefType() })
            ?? throw new Failure("CoastSideAt signature missing");
        object[] args = { lat, lon, 0.0 };
        bool result = (bool)method.Invoke(model, args);
        return new Answer(result, BitConverter.DoubleToInt64Bits((double)args[2]));
    }

    static string Coast1318(TerrainModel model, TerrainModel other, Dictionary<string, long> activity)
    {
        if (Id(model) == Id(other)) throw new Failure("coast models share CacheId");
        var works = Get(model, "Works");
        var at = works.GetType().GetMethod("At", new[] { typeof(double), typeof(double) }) ?? throw new Failure("Works.At missing");
        int sea = Convert.ToInt32(Field(typeof(Works1318Data), "Sea", Static).GetRawConstantValue());
        var points = new List<(double Lat, double Lon)>();
        for (int y = 0; y <= 15; y++)
            for (int x = 0; x <= 35; x++) points.Add((51.8 + y * .02, 3.9 + x * .02));
        // Add SEA-covered samples further along the North Sea coast, chosen from the works data.
        for (int y = 0; y <= 40; y++)
            for (int x = 0; x <= 30; x++)
            {
                double lat = 52.1 + y * .02, lon = 4.0 + x * .02;
                var hit = at.Invoke(works, new object[] { lat, lon });
                if ((bool)Get(hit, "Covered") && (Convert.ToInt32(Get(hit, "Flags")) & sea) != 0) points.Add((lat, lon));
            }
        var oracle = new Answer[points.Count];
        var d = new Digest();
        long ring = 0, covered = 0;
        var ringPoints = new List<int>();
        for (int i = 0; i < points.Count; i++)
        {
            var (lat, lon) = points[i];
            oracle[i] = Coast(model, lat, lon);
            if (Coast(other, lat, lon) != oracle[i]) throw new Failure("second model differs at coast point " + i);
            d.D(lat); d.D(lon); d.I(oracle[i].Result ? 1 : 0); d.I(oracle[i].Side);
            var hit = at.Invoke(works, new object[] { lat, lon });
            bool seaHit = (bool)Get(hit, "Covered") && (Convert.ToInt32(Get(hit, "Flags")) & sea) != 0;
            if (seaHit) covered++;
            // A memo entry is written only after the 1318 ring search decides, including its no-land result.
            var memo = (double[])Field(model.GetType(), "coast1318Memo", Static).GetValue(null);
            var owners = (long[])Field(model.GetType(), "coast1318Owners", Static).GetValue(null);
            if (seaHit && model.Rules.SeaOf1318 && oracle[i].Result && BitConverter.Int64BitsToDouble(oracle[i].Side) < 0 && memo != null && owners != null
                && Enumerable.Range(0, owners.Length).Any(k => owners[k] == Id(model) && memo[3 * k] == lat && memo[3 * k + 1] == lon))
            {
                ring++; ringPoints.Add(i);
            }
        }
        activity["coastPoints"] = points.Count; activity["seaCovered"] = covered; activity["ringSearch"] = ring;
        if (ring < 20) throw new Failure("coast1318 ring search decided at only " + ring + " points (need 20)");
        // Read thread-static fields on a fresh thread, before any call can populate them there.
        // Equal answers from equal models alone cannot prove that the memo checks its owner.
        Exception freshError = null;
        var fresh = new Thread(() =>
        {
            try
            {
                var memoField = Field(model.GetType(), "coast1318Memo", Static);
                var ownersField = Field(model.GetType(), "coast1318Owners", Static);
                if (memoField.GetValue(null) != null || ownersField.GetValue(null) != null)
                    throw new Failure("coast1318 memo is shared between threads (not thread-static)");
                foreach (int i in ringPoints)
                {
                    var (lat, lon) = points[i];
                    Coast(model, lat, lon);
                    if (Coast(other, lat, lon) != oracle[i]) throw new Failure("second model differs at coast point " + i);
                    var memo = (double[])memoField.GetValue(null);
                    var owners = (long[])ownersField.GetValue(null);
                    if (memo == null || owners == null || !Enumerable.Range(0, owners.Length)
                        .Any(k => owners[k] == Id(other) && memo[3 * k] == lat && memo[3 * k + 1] == lon))
                        throw new Failure("coast1318 owner check: second model reused another model's memo entry at point " + i);
                }
            }
            catch (Exception e) { freshError = e; }
        });
        fresh.Start(); fresh.Join();
        if (freshError != null) ExceptionDispatchInfo.Capture(freshError).Throw();
        var errors = new string[8];
        var threads = Enumerable.Range(0, 8).Select(worker => new Thread(() =>
        {
            try
            {
                for (int step = 0; step < points.Count * 2; step++)
                {
                    int i = (step + worker * 97) % points.Count;
                    var q = points[i];
                    var first = worker % 2 == 0 ? model : other;
                    var second = worker % 2 == 0 ? other : model;
                    if (Coast(first, q.Lat, q.Lon) != oracle[i] || Coast(second, q.Lat, q.Lon) != oracle[i])
                        throw new Failure("coast answer differs on thread " + worker + " point " + i);
                    // Repeat the first owner after switching models, exercising the thread-static owner check.
                    if (Coast(first, q.Lat, q.Lon) != oracle[i]) throw new Failure("coast owner switch differs at " + i);
                }
            }
            catch (Exception e) { errors[worker] = e.ToString(); }
        })).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        if (errors.Any(e => e != null)) throw new Failure(errors.First(e => e != null));
        activity["coastThreadAnswers"] = 8L * points.Count * 2 * 3;
        return Line("coast1318", d);
    }

    static string Sites(TerrainModel model, string member, string listMember, string name, bool required, Dictionary<string, long> activity)
    {
        var value = Maybe(model, member);
        long count = value == null ? 0 : ((IEnumerable)Get(value, listMember)).Cast<object>().LongCount();
        activity[name] = count;
        if (required && count == 0) throw new Failure("no activity " + name);
        if (value == null) return name + " none";
        var d = new Digest(); Members(d, value, 0);
        return Line(name, d);
    }

    static string Metres(TerrainModel model)
    {
        var clone = typeof(object).GetMethod("MemberwiseClone", Instance);
        var copy = clone.Invoke(model, null);
        var geometry = clone.Invoke(Get(model, "Geometry"), null);
        Field(geometry.GetType(), "BlocksPerDegreeZ", Instance).SetValue(geometry, 0.0);
        Field(copy.GetType(), "Geometry", Instance).SetValue(copy, geometry);
        double fallback = (double)Get(copy, "MetresPerBlock");
        if (BitConverter.DoubleToInt64Bits(fallback) != BitConverter.DoubleToInt64Bits(100.0)) throw new Failure("MetresPerBlock fallback is not exactly 100");
        var d = new Digest(); d.D((double)Get(model, "MetresPerBlock")); d.D(fallback);
        return Line("metresperblock", d);
    }

    public static int Run(string mod, string store, string paramsFile, string outFile, bool channelsOnly = false)
    {
        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var p = Program.LoadParams(paramsFile);
        var sources = new ProbeSources(mod, store);
        var models = new List<TerrainModel>();
        TerrainModel Build()
        {
            try { var m = sources.Build(p); models.Add(m); return m; }
            catch (Exception e) when (sources.Failures.Count > 0) { throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")"); }
        }
        void Healthy()
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            foreach (var m in models) Probe.Live(m, p).Healthy();
        }
        try
        {
            var model = Build(); Healthy();
            var activity = new Dictionary<string, long>(StringComparer.Ordinal);
            if (channelsOnly)
            {
                if (Environment.GetEnvironmentVariable("DOTNET_PROCESSOR_COUNT") != "1" || Workers() != 1) throw new Failure("channels child is not sequential");
                string line = Channels(model, p, activity); Healthy();
                File.WriteAllText(outFile, line + "\n"); Console.WriteLine(line); return 0;
            }
            var lines = new List<string> { "k1 " + Version, Constants(activity) };
            string channels = Channels(model, p, activity); lines.Add(channels);
            SequentialChannels(mod, store, paramsFile, outFile, channels);
            lines.Add(p.Coasts > 0 && p.Works1318 >= 3 ? Coast1318(model, Build(), activity) : "coast1318 none");
            lines.Add(Sites(model, "DryFans", "Sites", "fans", p.Rivers && p.AridRiverRules > 0, activity));
            lines.Add(Sites(model, "Straits", "WorldCourses", "straits", p.StraitRules > 0, activity));
            lines.Add(Metres(model)); Healthy();
            lines.Add("activity " + string.Join(" ", activity.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));
            var read = sources.Read;
            string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
            lines.Add("inputs " + read.Count + " " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
            File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
            File.WriteAllLines(outFile + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
            Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
            return 0;
        }
        catch (Exception e)
        {
            Healthy();
            if (e is ProbeDataMissing) throw;
            Console.WriteLine("FAIL k1 ruler: " + e); return 1;
        }
    }
}
