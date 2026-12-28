using EarthMap.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Geology rules v2 pinned (EA-0166, the rocks audit's R7): worlds made with v2 keep v2's rock in their new chunks, so any
/// change to v2's data or code fails here. The cell lookup and the rules' fingerprint do not depend on a world and are
/// pinned in golden-v2.json. The per-world part, with RockGolden's for rules 2 to 5, is GoldenWorldsAgainstBase.
/// </summary>
static partial class Program
{
    static void V2Golden()
    {
        string goldenPath = Path.Combine(root, "tests/RegionalGeologyTests/golden-v2.json");
        bool write = Environment.GetEnvironmentVariable("GOLDEN_V2_REWRITE") == "1";
        if (!write && !File.Exists(goldenPath)) { Check(false, "required golden file is missing: " + goldenPath); return; }
        string cells;
        using (var h = new Hasher())
        {
            for (int z = 0; z < 360; z++) for (int x = 0; x < 720; x++) h.Sample(cat2.At(89.75 - z * .5, -179.75 + x * .5));
            cells = h.Done();
        }
        if (write)
        {
            var output = new JsonObject { ["fingerprint"] = cat2.Fingerprint, ["cells"] = cells };
            File.WriteAllText(goldenPath, output.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n");
            Info("golden-v2.json written");
            return;
        }
        var golden = JsonDocument.Parse(File.ReadAllText(goldenPath)).RootElement;
        Check(cat2.Fingerprint == golden.GetProperty("fingerprint").GetString(), "v2 rules unchanged (parsed fingerprint)");
        Check(cells == golden.GetProperty("cells").GetString(), "v2 categorical lookup at all 259200 cell centres unchanged");
    }

    /// <summary>
    /// The golden worlds (RealWorlds.Fixtures of kind "geology": the "earth" play style as it has it; World height 1024 with
    /// the included GLO-90 heights and vanilla biomes; "earth-200" at World height 256 with rivers off and ground columns):
    /// geology rules 2's reference surface and rules 2 to 5 through the production sampler, beds, cover and deposit site
    /// (FixtureValues), each value as 5125026b gave it for the same params (base-values.json, tools/Compare-BaseBranch.ps1).
    /// </summary>
    static void GoldenWorldsAgainstBase()
    {
        foreach (var f in RealWorlds.Fixtures)
        {
            if (f.Kind != "geology") continue;
            var w = GoldenWorld.Of(root, data, f);
            Info($"{f.Name} ({f.Variant}): {w.W} x {w.L}, height {w.MapHeight}, sea level {w.Sea}; params {w.World.Sha256[..16]}: {RealWorlds.Rules(w.World.Params)}");
            var values = FixtureValues.Of(w.World, Model(w), data, root);
            int n = RealWorlds.CompareWithBase(root, w.World, values, Check, Info);
            Info($"{f.Name}: {n} values compared ({values["v2reference.strataBlocks"]} reference strata blocks)");
        }
    }
}
