using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EarthMap.Core;

/// <summary>
/// The real-world fixtures (tests/RealWorlds) computed by the checkout this build was compiled against. Modes:
/// <list type="bullet">
/// <item><c>make &lt;root&gt; &lt;params dir&gt;</c>: each fixture's params as this checkout's WorldParamsBuilder makes them
/// (root's worldconfig.json and earthdata), written as &lt;fixture&gt;.params.bin;</item>
/// <item><c>values &lt;root&gt; &lt;params dir&gt; &lt;values dir&gt;</c>: each fixture's world from those exact bytes, its model
/// from this checkout's EarthParams.BuildModel and FixtureValues' values, written as &lt;fixture&gt;.json with "params" (the
/// SHA-256 of the bytes it read);</item>
/// <item><c>merge &lt;values dir&gt; &lt;file&gt;</c>: the fixtures' values as one file (tests/RealWorlds/base-values.json);</item>
/// <item><c>check &lt;values dir&gt; &lt;file&gt;</c>: exit 1 unless every fixture's values equal that file's.</item>
/// </list>
/// Each step prints a line per fixture with the SHA-256 of what it wrote. Data are loaded again for each fixture (the model
/// build sets the data's overlays as its params say).
/// </summary>
static class Program
{
    static int Main(string[] args)
    {
        try
        {
            switch (args.Length > 0 ? args[0] : "")
            {
                case "make" when args.Length == 3: Make(args[1], args[2]); return 0;
                case "values" when args.Length == 4: Values(args[1], args[2], args[3]); return 0;
                case "merge" when args.Length == 3: Merge(args[1], args[2]); return 0;
                case "check" when args.Length == 3: return Check(args[1], args[2]);
            }
            Console.Error.WriteLine("usage: make <root> <params dir> | values <root> <params dir> <values dir> | merge <values dir> <file> | check <values dir> <file>");
            return 2;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 3; }
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    static void Make(string root, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in RealWorlds.Fixtures)
        {
            var w = RealWorlds.NewParams(root, EarthData.LoadFromFolder(root, true), f);
            File.WriteAllBytes(Path.Combine(dir, f.Name + ".params.bin"), w.Bytes);
            Console.WriteLine($"params {f.Name} {w.Sha256} ({w.Width} x {w.Length}, height {w.Height}, sea level {w.SeaLevel})");
        }
    }

    static void Values(string root, string paramsDir, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in RealWorlds.Fixtures)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var data = EarthData.LoadFromFolder(root, true);
            var w = RealWorlds.FromBytes(root, f, File.ReadAllBytes(Path.Combine(paramsDir, f.Name + ".params.bin")));
            var values = FixtureValues.Of(w, RealWorlds.Model(w, data), data, root);
            values["params"] = w.Sha256;
            byte[] json = Json(values);
            File.WriteAllBytes(Path.Combine(dir, f.Name + ".json"), json);
            Console.WriteLine($"values {f.Name} {Sha(json)} ({values.Count} values, {clock.Elapsed.TotalSeconds:0} s)");
        }
    }

    static byte[] Json(SortedDictionary<string, string> values)
    {
        var o = new SortedDictionary<string, string>(values, StringComparer.Ordinal);
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n") + "\n");
    }

    static Dictionary<string, SortedDictionary<string, string>> Read(string dir)
        => RealWorlds.Fixtures.ToDictionary(f => f.Name, f => JsonSerializer.Deserialize<SortedDictionary<string, string>>(File.ReadAllText(Path.Combine(dir, f.Name + ".json"))));

    static void Merge(string dir, string file)
    {
        var all = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (name, v) in Read(dir)) all[name] = new SortedDictionary<string, string>(v, StringComparer.Ordinal);
        byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n") + "\n");
        File.WriteAllBytes(file, json);
        Console.WriteLine($"merged {file} {Sha(json)}");
    }

    static int Check(string dir, string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        int differ = 0;
        foreach (var (name, v) in Read(dir))
        {
            if (!doc.RootElement.TryGetProperty(name, out var e)) { Console.WriteLine($"check {name}: not in {file}"); differ++; continue; }
            var want = e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
            var bad = want.Keys.Union(v.Keys).Where(k => !want.TryGetValue(k, out var a) || !v.TryGetValue(k, out var b) || a != b).ToList();
            Console.WriteLine($"check {name}: {(bad.Count == 0 ? "same" : "DIFFERENT in " + string.Join(", ", bad.Take(8)))} ({v.Count} values)");
            if (bad.Count > 0) differ++;
        }
        return differ == 0 ? 0 : 1;
    }
}
