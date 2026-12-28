using EarthMap.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Every geology rules version pinned (EA-0210, decision 0109): worlds made with rules 2 to 5 and 7 (decisions 0122, 0133) keep their rock,
/// cover and clay, peat and salt choices in new chunks. Here each version's parsed fingerprint (golden-rock.json; rules 4
/// to 7 with the 30″ rock set, EARTH_ROCK_SET, else ModData/earth/ground, else not checked); the per-world rock, cover,
/// deposits and salt are GoldenWorldsAgainstBase's. GOLDEN_ROCK_WRITE=1 writes the file.
/// </summary>
static partial class Program
{
    static void RockGolden()
    {
        string goldenPath = Path.Combine(root, "tests/RegionalGeologyTests/golden-rock.json");
        bool write = Environment.GetEnvironmentVariable("GOLDEN_ROCK_WRITE") == "1";
        if (!write && !File.Exists(goldenPath)) { Check(false, "required golden file is missing: " + goldenPath); return; }
        var golden = File.Exists(goldenPath) ? JsonDocument.Parse(File.ReadAllText(goldenPath)).RootElement : default;
        // Required keys are checked even when this machine has no rock set for rules 4 to 7.
        if (!write)
            foreach (string v in new[] { "v2", "v3", "v4", "v5", "v7" })
                Check(golden.TryGetProperty(v, out _), "required rock golden key exists: " + v);
        var output = new JsonObject();
        var catalogs = FixtureValues.Catalogs(root);
        if (catalogs.Count < 5) Skip(5 - catalogs.Count, "rock fingerprints for rules 4 to 7 need a rock set (EARTH_ROCK_SET)");
        foreach (var cat in catalogs)
        {
            string v = "v" + cat.Version;
            output[v] = new JsonObject { ["fingerprint"] = cat.Fingerprint };
            if (!write && golden.TryGetProperty(v, out var gv))
                Check(cat.Fingerprint == gv.GetProperty("fingerprint").GetString(), v + " rules unchanged (parsed fingerprint)");
        }
        if (write)
        {
            File.WriteAllText(goldenPath, output.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n");
            Info("golden-rock.json written");
        }
    }
}
