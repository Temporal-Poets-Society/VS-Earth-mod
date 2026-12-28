using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EarthMap.Core;

/// <summary>
/// EA-0166, ground columns 3 phase 0 (docs/proposals/2026-11-19-ground-columns-3.md): ground rules 1 and 2 are what
/// saved worlds generate with, and every world reads the one rules file (ground-rules-v1.json), so any change to that file
/// or to GroundColumns that moves a column of rules 1 or 2 changes the new chunks of those worlds. This pins them: a hash
/// per depth curve, data, rules version and kind of place over a world grid of places (every 5°), of every layer as the
/// game writes it (material, block depth, metres, segment part and source, topsoil fertility, hand-off). With the 30″ sets
/// (the ground pack new worlds fetch) when they are on this machine (GROUND_DATA_30S, else the player's ModData), else
/// those lines are skipped. A failure is a change to saved worlds' ground: undo it, or put it behind a new rules version.
/// GROUND_GOLDEN=write rewrites golden-rules-1-2.txt (only when a published version's ground is meant to be pinned).
/// </summary>
static class GroundGolden
{
    static readonly (string Name, int Height, bool Linear)[] Curves = { ("1:10", 1024, true), ("1:25", 512, true), ("1:100", 384, false) };

    internal static (string Name, GroundPlace Place)[] Kinds(int rules) => new (string, GroundPlace)[]
    {
        ("dry", new GroundPlace { Elevation = 120, Surface = GroundSurface.Land, RegionalRock = true, GroundRules = rules }),
        ("river", new GroundPlace { Elevation = 60, Surface = GroundSurface.Land, RegionalRock = true, NearRiver = true, GroundRules = rules }),
        ("arid", new GroundPlace { Elevation = 300, Surface = GroundSurface.Land, RegionalRock = true, Arid = true, GroundRules = rules }),
        ("arid-flood", new GroundPlace { Elevation = 40, Surface = GroundSurface.Land, RegionalRock = true, Arid = true, Floodplain = true, NearRiver = true, GroundRules = rules }),
        ("crest", new GroundPlace { Elevation = 400, Surface = GroundSurface.Land, RegionalRock = true, HasRelief = true, Relief = 25, Slope = 0.3, ReliefNorm = 1, GroundRules = rules }),
        ("hollow", new GroundPlace { Elevation = 80, Surface = GroundSurface.Land, RegionalRock = true, HasRelief = true, Relief = -15, Slope = 0.04, ReliefNorm = 1, GroundRules = rules }),
        ("warm", new GroundPlace { Elevation = 200, Surface = GroundSurface.Land, RegionalRock = true, HasTemperature = true, TMean = 16, GroundRules = rules }),
        ("beach", new GroundPlace { Elevation = 1, Surface = GroundSurface.Beach, RegionalRock = true, Shore = 1, ShoreRiseBlocks = 2, ShoreRules = 2, GroundRules = rules }),
        ("sea", new GroundPlace { Elevation = -60, Surface = GroundSurface.Water, RegionalRock = true, GroundRules = rules }),
    };

    public static int Run(string root, string rules, Func<string, byte[]> readAsset, out bool partSkipped)
    {
        partSkipped = false;
        string file = Path.Combine(root, "tests", "GroundColumnsTests", "golden-rules-1-2.txt");
        string data30 = Environment.GetEnvironmentVariable("GROUND_DATA_30S")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "ground");
        bool have30 = File.Exists(Path.Combine(data30, "global-soilgroup-30s.egts")) && File.Exists(Path.Combine(data30, "global-shangguan-30s.egts"))
            && File.Exists(Path.Combine(data30, "global-permafrost-30s.egts"));
        var places = Places();
        var lines = new List<string>();
        var col = new GroundColumn();
        foreach (var (cname, h, linear) in Curves)
        {
            double top = 1 / new VerticalScale(h, 110, h - 2, 1000, 47, 20, linear).Slope(0);
            var curve = DepthCurve.For(DepthCurve.Default, top, 110);
            // the 30″ sets at one curve only: the curve's part (metres to blocks) is the same code with either data, and each
            // load of the 30″ sets reads 170 MB
            foreach (string data in have30 && cname == "1:10" ? new[] { "assets", "30s" } : new[] { "assets" })
            {
                var model = data == "30s"
                    ? GroundColumns.Load(rules, readAsset, curve, 1234, f => Path.Combine(data30, Path.GetFileName(f)))
                    : GroundColumns.Load(rules, readAsset, curve, 1234);
                for (int r = 1; r <= 2; r++)
                    foreach (var (kname, place) in Kinds(r))
                    {
                        string text = ColumnsText(model, place, places, col, out int n);
                        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
                        lines.Add($"{cname} {data} rules{r} {kname} {n} {hash}");
                    }
            }
        }
        if (Environment.GetEnvironmentVariable("GROUND_GOLDEN") == "write")
        {
            if (!have30) { Console.WriteLine("FAIL ground golden: write needs the 30\" sets (GROUND_DATA_30S)"); return 1; }
            File.WriteAllText(file, string.Join("\n", new[] { "# EA-0166: ground rules 1 and 2 pinned (tests/GroundColumnsTests/Golden.cs): curve data rules kind places hash" }.Concat(lines)) + "\n");
            Console.WriteLine($"ground golden written: {lines.Count} lines");
            return 0;
        }
        if (!File.Exists(file)) { Console.WriteLine("FAIL ground golden: golden-rules-1-2.txt is missing"); return 1; }
        var expected = File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#')).ToList();
        var got = lines.ToDictionary(l => string.Join(' ', l.Split(' ').Take(4)), l => l);
        var required = new HashSet<string>(got.Keys);
        for (int r = 1; r <= 2; r++)
            foreach (var (kind, _) in Kinds(r)) required.Add($"1:10 30s rules{r} {kind}");
        var seen = new HashSet<string>();
        int failures = 0, skipped = 0, compared = 0;
        foreach (var e in expected)
        {
            string key = string.Join(' ', e.Split(' ').Take(4));
            if (!required.Contains(key) || !seen.Add(key))
            {
                failures++; Console.WriteLine($"FAIL ground golden: unexpected or duplicate row {key}");
                continue;
            }
            if (!got.TryGetValue(key, out var g))
            {
                skipped++; // Only the known 30s keys can be absent from got, when machine data is unavailable.
                continue;
            }
            compared++;
            if (g != e) { failures++; Console.WriteLine($"FAIL ground golden: {key} changed ({e.Split(' ')[4]} places, {e.Split(' ')[5]} -> {g.Split(' ')[4]} places, {g.Split(' ')[5]}): saved worlds' ground would change"); }
        }
        foreach (string key in required.Except(seen)) { failures++; Console.WriteLine($"FAIL ground golden: missing row {key}"); }
        Console.WriteLine($"ground golden (EA-0166): {compared} lines compared, {failures} changed{(skipped > 0 ? $", {skipped} skipped (no 30\" sets here)" : "")}");
        partSkipped = skipped > 0;
        if (partSkipped) Console.WriteLine($"SKIPPED {skipped}: ground golden rows need the 30\" sets in {data30} (GROUND_DATA_30S)");
        if (compared == 0 && !partSkipped) { failures++; Console.WriteLine("FAIL ground golden: zero rows compared"); }
        return failures;
    }

    /// <summary>The golden grid: every 5° (about 1,600 places, 800 of them land) plus a 0.5° line across the Baltic and one
    /// across the Nile, where regional data and the floodplain rules act.</summary>
    internal static List<(double Lat, double Lon)> Places()
    {
        var places = new List<(double Lat, double Lon)>();
        for (double lat = -55; lat <= 80; lat += 5)
            for (double lon = -180; lon < 180; lon += 5) places.Add((lat, lon));
        for (double lon = 20; lon <= 28; lon += 0.5) places.Add((56.9, lon));
        for (double lon = 31; lon <= 34; lon += 0.25) places.Add((25.7, lon));
        return places;
    }

    /// <summary>Every column of one kind of place over the grid, as the game writes it (material, block depth, metres,
    /// segment part and source, topsoil fertility, hand-off), one line per place with ground data.</summary>
    internal static string ColumnsText(GroundColumns model, GroundPlace place, List<(double Lat, double Lon)> places, GroundColumn col, out int n)
    {
        var sb = new StringBuilder();
        n = 0;
        foreach (var (lat, lon) in places)
        {
            var s = model.At(lat, lon, place);
            if (s.Soil == null && s.CoverUnit == null && s.Seabed == null) continue;
            model.Build(s, place.Surface, col);
            n++;
            sb.Append(lat.ToString("0.#", CultureInfo.InvariantCulture)).Append(',').Append(lon.ToString("0.#", CultureInfo.InvariantCulture))
              .Append('|').Append(col.Recipe).Append('|').Append(col.Template).Append('|').Append(col.TopsoilFertility).Append('|').Append(col.HandOff);
            for (int i = 0; i < col.Count; i++)
                sb.Append('|').Append(model.Materials[col.Material[i]]).Append(':').Append(col.End[i]).Append(':')
                  .Append(col.EndMetres[i].ToString("0.######", CultureInfo.InvariantCulture));
            for (int i = 0; i < col.Segments; i++)
                sb.Append('/').Append(col.SegEnd[i]).Append(':').Append(model.Materials[col.SegMaterial[i]]).Append(':').Append(col.SegPart[i]).Append(':').Append(col.SegSource[i]);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
