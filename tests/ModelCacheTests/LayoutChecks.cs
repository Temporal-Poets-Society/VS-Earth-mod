using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Datastructures;

/// <summary>
/// EA-0479: rivers kept by one build of Earth are used by the next one, as long as both lay them out the same. What says so is ModelCache.Layout in the cache's key: a number, and the digest of what the worlds below keep. The digest is worked out
/// here from the code as it is; where it is not the one written there, some river has moved and a kept file would put old rivers into new land. So this fails until ModelCache.LayoutDigest is the one it prints.
/// <para>Each world is a whole planet with the data store's files (the river courses, the dams, the flow), as a server has them: today's new worlds at each size, one with the unusual choices, and saved worlds of two releases, whose older rules still run (those of 2.0.1 to 2.1.4 lay out the rivers of 2.0.0). Without the
/// store (EARTH_STORE, else the player's or the AgentBridge bench's ModData\earth) the check is skipped and said. The arithmetic is Windows x64's on the game's .NET 10, as in SavedWorldDigestTests; another runtime has another key anyway.</para>
/// </summary>
static class LayoutChecks
{
    static readonly string[] Released = { "2.0.0", "2.2.0" };
    static readonly RealFixture[] New =
    {
        new() { Name = "earth-200", Style = "earth-200" }, new() { Name = "earth-100", Style = "earth" }, new() { Name = "earth-50", Style = "earth-50" },
        new() { Name = "earth-25", Style = "earth-25" }, new() { Name = "earth-10", Style = "earth-10" },
        new() { Name = "unusual", Style = "earth", Height = 1024, Tab = t => { t.SetBool("earthCanals", true); t.SetInt("earthRiverWidth", 1000); t.SetString("earthRiverRapids", "off"); t.SetString("earthHeightCurve", "log250"); },
            Config = c => { c.RiverMinDischarge *= 3; c.RiverRelief = 2; c.RiverStraighten = 0; } },
    };

    /// <returns>How many checks were skipped.</returns>
    public static int Run(string root, Action<bool, string> check)
    {
        var worlds = New.Select(f => (f.Name, Params: (Func<EarthData, EarthParams>)(d => Params(root, d, f))))
            .Concat(Released.Select(v => (Name: "saved by " + v, Params: (Func<EarthData, EarthParams>)(_ => Saved(Path.Combine(root, "tests", "SavedWorldDigestTests", "worlds", v + ".params.txt")))))).ToArray();
        if (!OperatingSystem.IsWindows() || Store() is not { } store)
        {
            Console.WriteLine("SKIPPED 1: that the rivers' digest is that of this code needs Windows and a data store with the river, dam and flow files (EARTH_STORE or ModData\\earth)");
            return 1;
        }
        var data = EarthData.Load(name => ModelCache.NeverReads(name) ? null : Open(Path.Combine(root, "earthdata", name)) ?? Open(Path.Combine(store, "data", name)), true);
        check(data.Weather == null && new[] { "rivers.bin", "coasts.bin", "lakes-2.bin", "works-1318-4.bin", "river-deltas-1.tsv", "modern-reservoirs-1.bin", "climate.bin" }.All(f => !ModelCache.NeverReads(f)), "only files that rivers never read are missing here and from the key");
        var all = new StringBuilder();
        foreach (var (name, make) in worlds)
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            var p = make(data);
            check(p.RiverCourses >= 4 && p.DamRules >= 1 && p.FlowRules >= 1 && p.RiverChannels > 0, name + ": the rivers of a world with the store's files");
            string g = Path.Combine(store, "glo90");
            var dams = DamRemovalData.Read(File.ReadAllBytes(Path.Combine(g, DamRemovalData.FileNameFor(Math.Min(p.DamRules, DamRemovalData.NewestRules)))));
            var flow = RiverFlowData.Read(File.ReadAllBytes(Path.Combine(g, RiverFlowData.FileNameFor(Math.Min(p.FlowRules, RiverFlowData.FileVersion)))));
            var parts = Parts(p, data, dams, flow);
            check(p.DamCourseLevels > 0 && p.FlowReroutes > 0, $"{name}: {p.DamCourseLevels} stations lowered by the dam file, {p.FlowReroutes} mouths rerouted by the flow file");
            var mine = parts.Where(k => !k.Key.Contains(ModelCache.OneOf)).OrderBy(k => k.Key, StringComparer.Ordinal).ToArray();
            // (at 1:200 there are no coast outlines: such a world keeps no rivers, only the sea channels' ways, and those follow its rivers)
            check(string.Join(" ", mine.Select(k => k.Key.Split('-')[0])) == (p.Coasts > 0 ? "rivers sea" : "sea"), name + ": what is kept: " + string.Join(", ", mine.Select(k => k.Key)));
            foreach (var (part, bytes) in mine)
            {
                string line = name + " " + part + " " + Convert.ToHexString(SHA256.HashData(bytes));
                all.Append(line).Append('\n');
                Console.WriteLine($"  {line[..(line.Length - 48)]}  {bytes.Length:N0} bytes");
            }
            Console.WriteLine($"  {name}: {time.Elapsed.TotalSeconds:0.0} s");
            data.ReleaseRivers();
        }
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())))[..16].ToLowerInvariant();
        check(digest == ModelCache.LayoutDigest, $"this code lays out other rivers, or keeps them in another way, than the ones ModelCache.LayoutDigest stands for (\"{ModelCache.LayoutDigest}\"). If that is meant, put \"{digest}\" there; "
            + "kept rivers of earlier builds are then laid out again. If not, something moved rivers by mistake");
        return 0;
    }

    static Stream Open(string path) => File.Exists(path) ? File.OpenRead(path) : null;

    static string Store()
    {
        string env = Environment.GetEnvironmentVariable("EARTH_STORE"), appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (env == "none") return null;
        string[] need = { @"data\rivers-glo90.bin", @"data\rivers-glo90-snap-3.bin", @"glo90\dams-glo90-3.bin", @"glo90\dams-glo90-4.bin", @"glo90\rivers-flow-glo90-1.bin", @"glo90\rivers-flow-glo90-2.bin" };
        return new[] { env, Path.Combine(appData, "VintagestoryData", "ModData", "earth"), Path.Combine(appData, "VintagestoryData-agentbridge", "ModData", "earth") }
            .FirstOrDefault(s => !string.IsNullOrEmpty(s) && need.All(f => File.Exists(Path.Combine(s, f))));
    }

    /// <summary>A new world as the menu makes it, with GLO-90's full heights (RealWorlds' own fixtures have the built-in ones, so that they need no store).</summary>
    static EarthParams Params(string root, EarthData data, RealFixture f)
    {
        var wc = RealWorlds.WorldConfig(root, f);
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json"))))
            wc.SetString("earthElevation", doc.RootElement.GetProperty("playStyles").EnumerateArray().First(s => s.GetProperty("code").GetString() == f.Style).GetProperty("worldConfig").GetProperty("earthElevation").GetString());
        RealWorlds.Shape(wc, out int W, out int L, out int H, out int sea);
        var cfg = new EarthMapConfig();
        f.Config?.Invoke(cfg);
        var w = new NewWorld
        {
            MapSizeX = W, MapSizeY = H, SeaLevel = sea, Seed = 1318, WorldConfig = wc, HydrologyQuery = 3,
            CwJumpInset = (W - 2 * L) / 2, CwCircumference = 2 * L, CwSeamHalfWidth = (W - 2 * L) / 2 + 672,
            CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwSeabedY = 70, CylinderKeepsEarthSeam = () => true,
        };
        var p = WorldParamsBuilder.Build(w, cfg, data, DispatchProxy.Create<Vintagestory.API.Common.ILogger, RealWorldLog>(), out _, out string bad);
        return bad.Length == 0 ? p : throw new InvalidOperationException(f.Name + ": the settings can't make terrain: " + bad);
    }

    /// <summary>A saved world's settings (SavedWorldDigestTests' files): each line a field, its kind and its value; a double by its bits.</summary>
    static EarthParams Saved(string file)
    {
        var p = new EarthParams();
        foreach (string line in File.ReadAllLines(file))
        {
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string value = line[(eq + 3)..];
            typeof(EarthParams).GetField(line[..eq]).SetValue(p, line[eq + 1] switch
            {
                'd' => BitConverter.Int64BitsToDouble(Convert.ToInt64(value[..16], 16)), 'i' => int.Parse(value), 'l' => long.Parse(value), 'b' => bool.Parse(value), 's' => value,
                _ => throw new InvalidDataException(file + ": " + line),
            });
        }
        return p;
    }

    /// <summary>What a start keeps for the next one.</summary>
    public static Dictionary<string, byte[]> Parts(EarthParams p, EarthData data, DamRemovalData dams = null, RiverFlowData flow = null)
    {
        var cache = ModelCache.Open(Path.Combine(Path.GetTempPath(), "earth-kept-rivers-" + Guid.NewGuid().ToString("N")), new byte[] { 1 });
        p.BuildModel(data, dams, cache, flow);
        return new((Dictionary<string, byte[]>)typeof(ModelCache).GetField("parts", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(cache));
    }
}
