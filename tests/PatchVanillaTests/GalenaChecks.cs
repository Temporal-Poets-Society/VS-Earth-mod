using System.Reflection;
using System.Text.Json;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.ServerMods;

static partial class Checks
{
    /// <summary>Decision 0102: the blocks Earth adds for galena in crystalline rock match VanillaOreHosts.Galena's rocks, and vanilla's
    /// galena deposit is as VanillaOreHosts reads it (its codes, its hosts without these rocks, its silver child); the
    /// prospecting pick's own deposits can be read.</summary>
    static void CrystallineGalenaChecks()
    {
        string vs = typeof(Checks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "VintageStoryPath").Value;
        string root = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        Check(VanillaOreHosts.PickReadable, "the prospecting pick's own deposits (ProPickWorkSpace.depositGen) can be read");

        // the patch: every rock's ore, silver, loose-ore and item variants, and no other rock
        var patch = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets", "earth", "patches", "galena-crystalline-ores.json"))).RootElement.EnumerateArray()
            .Select(p => (File: p.GetProperty("file").GetString(), Path: p.GetProperty("path").GetString(), Value: p.GetProperty("value").GetString())).ToList();
        Check(patch.All(p => p.Path == "/allowedVariants/-"), "the galena patch only adds variants");
        var rocks = patch.Select(p => p.Value.Split('-')).Select(s => s[^1] is "free" or "snow" ? s[^2] : s[^1]).Distinct().ToArray();
        Check(rocks.OrderBy(r => r).SequenceEqual(VanillaOreHosts.Galena.Rocks.OrderBy(r => r)), "the patch's rocks are VanillaOreHosts.Galena's: " + string.Join(", ", rocks));
        bool Has(string file, string value) => patch.Any(p => p.File == "game:" + file && p.Value == value);
        foreach (string rock in VanillaOreHosts.Galena.Rocks)
        {
            Check(Has("blocktypes/stone/ore-graded.json", $"ore-poor-galena-{rock}") && Has("blocktypes/stone/ore-graded.json", $"ore-medium-galena-{rock}")
                && Has("blocktypes/stone/ore-graded.json", $"ore-poor-galena_nativesilver-{rock}") && Has("blocktypes/stone/ore-graded.json", $"ore-medium-galena_nativesilver-{rock}")
                && Has("blocktypes/stone/looseores.json", $"looseores-galena-{rock}-free") && Has("blocktypes/stone/looseores.json", $"looseores-galena-{rock}-snow"), rock + ": galena, its silver and its loose ore are blocks");
            Check(Has("itemtypes/resource/ore-graded.json", $"ore-poor-galena-{rock}") && Has("itemtypes/resource/crystalizedore-graded.json", $"crystalizedore-poor-galena-{rock}"), rock + ": its ore items exist");
            int grades = patch.Count(p => p.File == "game:blocktypes/stone/ore-graded.json" && p.Value.EndsWith("-galena-" + rock));
            Check(grades == (rock == "granite" ? 2 : 4), $"{rock}: galena has sphalerite's grades in it ({grades})");
        }

        // vanilla's galena deposit as VanillaOreHosts.AddTo reads it
        string survival = Path.Combine(vs, "assets", "survival");
        var galena = JsonUtil.FromString<DepositVariant[]>(File.ReadAllText(Path.Combine(survival, "worldgen", "deposits", "metalore", "galena.json")))
            .Single(v => v.Code == VanillaOreHosts.Galena.Deposit);
        var a = galena.Attributes;
        Check(a["inblock"]["code"].AsString() == "rock-*" && a["inblock"]["name"].AsString() == "rock" && a["placeblock"]["code"].AsString() == "ore-*-galena-{rock}"
            && a["surfaceBlock"]["code"].AsString() == "looseores-galena-{rock}-free", "vanilla's galena deposit names its blocks as VanillaOreHosts builds them");
        var hosts = a["inblock"]["allowedVariants"].AsArray<string>();
        Check(hosts.Length > 0 && !hosts.Intersect(VanillaOreHosts.Galena.Rocks).Any(), "vanilla's galena names none of the crystalline rocks (" + string.Join(", ", hosts) + ")");
        Check(galena.ChildDeposits?.Length == 1 && galena.ChildDeposits[0].Attributes["placeblock"]["code"].AsString() == "ore-*-galena_nativesilver-{rock}"
            && galena.ChildDeposits[0].Attributes["placeblock"]["allowedVariants"].AsArray<string>().SequenceEqual(new[] { "poor", "medium" }),
            "its silver nests in the host's galena blocks, poor and medium (the patch's two silver grades)");
        Console.WriteLine("  galena in crystalline rock: blocks, rocks and vanilla's deposit checked");

        // decision 0120: malachite in copper rock, the same way (limestone's variants, marble's grades, no child)
        var mpatch = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets", "earth", "patches", "malachite-copper-ores.json"))).RootElement.EnumerateArray()
            .Select(p => (File: p.GetProperty("file").GetString(), Path: p.GetProperty("path").GetString(), Value: p.GetProperty("value").GetString())).ToList();
        Check(mpatch.All(p => p.Path == "/allowedVariants/-"), "the malachite patch only adds variants");
        var mrocks = mpatch.Select(p => p.Value.Split('-')).Select(s => s[^1] is "free" or "snow" ? s[^2] : s[^1]).Distinct().ToArray();
        Check(mrocks.OrderBy(r => r).SequenceEqual(VanillaOreHosts.Malachite.Rocks.OrderBy(r => r)), "the malachite patch's rocks are VanillaOreHosts.Malachite's: " + string.Join(", ", mrocks));
        foreach (string rock in VanillaOreHosts.Malachite.Rocks)
        {
            bool M(string file, string value) => mpatch.Any(p => p.File == "game:" + file && p.Value == value);
            Check(new[] { "poor", "medium", "rich" }.All(g => M("blocktypes/stone/ore-graded.json", $"ore-{g}-malachite-{rock}") && M("itemtypes/resource/ore-graded.json", $"ore-{g}-malachite-{rock}"))
                && !M("blocktypes/stone/ore-graded.json", $"ore-bountiful-malachite-{rock}") && M("blocktypes/stone/looseores.json", $"looseores-malachite-{rock}-free") && M("blocktypes/stone/looseores.json", $"looseores-malachite-{rock}-snow"),
                rock + ": malachite poor to rich, its loose ore and its items");
        }
        var malachite = JsonUtil.FromString<DepositVariant[]>(File.ReadAllText(Path.Combine(survival, "worldgen", "deposits", "metalore", "malachite.json")))
            .Single(v => v.Code == VanillaOreHosts.Malachite.Deposit);
        var ma = malachite.Attributes;
        Check(ma["inblock"]["code"].AsString() == "rock-*" && ma["inblock"]["name"].AsString() == "rock" && ma["placeblock"]["code"].AsString() == "ore-*-malachite-{rock}"
            && ma["surfaceBlock"]["code"].AsString() == "looseores-malachite-{rock}-free" && (malachite.ChildDeposits?.Length ?? 0) == 0,
            "vanilla's malachite deposit names its blocks as VanillaOreHosts builds them, and has no child");
        var mhosts = ma["inblock"]["allowedVariants"].AsArray<string>();
        Check(mhosts.Length > 0 && !mhosts.Intersect(VanillaOreHosts.Malachite.Rocks).Any(), "vanilla's malachite names none of the copper rocks (" + string.Join(", ", mhosts) + ")");
        Check(VanillaOreHosts.For(new EarthMap.EarthParams { Enabled = true, RegionalGeology = true }, 5).SequenceEqual(new[] { VanillaOreHosts.Galena, VanillaOreHosts.Malachite })
            && VanillaOreHosts.For(new EarthMap.EarthParams { Enabled = true, RegionalGeology = true }, 4).SequenceEqual(new[] { VanillaOreHosts.Galena })
            && VanillaOreHosts.For(new EarthMap.EarthParams { Enabled = true, RegionalGeology = true, RegionalOres = true }, 5).Length == 0,
            "geology rules 3 and 4 add galena's hosts, rules 5 malachite's too; never with the ore maps");
        Console.WriteLine("  malachite in copper rock: blocks, rocks and vanilla's deposit checked");
    }
}
