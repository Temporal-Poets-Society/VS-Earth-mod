using EarthMap;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

/// <summary>(EA-0246) "Ores: real distribution": which new worlds get it, and the settings they save (src/RealOres/README.md).</summary>
static class RealOresChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        string shipped = File.ReadAllText(Path.Combine(root, "assets/earth/config/ore-settings.json"));
        EarthParams New(string rocks, string ores, EarthMapConfig cfg = null, string settings = null)
        {
            var tab = new TreeAttribute(); tab.SetString("earthRocks", rocks); tab.SetString("earthOreDeposits", ores);
            return ParamsBuilderChecks.NewParams(tab, cfg ?? new EarthMapConfig(), realOreSettings: settings ?? shipped);
        }
        double Number(EarthParams p, string path) => (double)JObject.Parse(p.RealOreSettings).SelectToken(path);

        foreach (string rocks in new[] { "regional", "groundcolumns" })
        {
            var p = New(rocks, "real");
            check(p.RealOres == EarthMap.Core.RealOrePlan.RulesVersion && p.RealBauxite && !p.RegionalOres, rocks + ": real ores, with real bauxite and without the ore maps");
            check(Number(p, "chances.ground.possible") == .25 && Number(p, "amounts.known.worldClass") == 800000, rocks + ": the world saves Earth's own numbers");
            foreach (string other in new[] { "realbauxite", "vanilla" })
            {
                var q = New(rocks, other);
                check(q.RealOres == 0 && q.RealOreSettings == null, rocks + ", Ores " + other + ": no real ores");
            }
        }
        var bare = New("vanilla", "real");
        check(bare.RealOres == 0 && bare.RealOreSettings == null && !bare.RealBauxite, "vanilla rock: no real ores, whatever the choice");
        check(New("regional", "real", new EarthMapConfig { ExperimentalOreMaps = true }).RealOres == 0, "the ore maps switch wins: never both");
        var tabOnly = new TreeAttribute(); tabOnly.SetString("earthRocks", "regional"); tabOnly.SetString("earthOreDeposits", "real");
        var without = ParamsBuilderChecks.NewParams(tabOnly, new EarthMapConfig());
        check(without.RealOres == 0 && without.RealOreSettings == null, "no map of ores in the store: the game's ores");
        var cfg = new EarthMapConfig { RealOres = JObject.Parse("{\"chances\":{\"ground\":{\"possible\":0.1}},\"amounts\":{\"known\":{\"small\":-5}},\"nonsense\":1}") };
        var own = New("regional", "real", cfg);
        check(Number(own, "chances.ground.possible") == .1 && Number(own, "chances.ground.likely") == .5, "earth.json changes the numbers it names and no others");
        check(Number(own, "amounts.known.small") == 50000 && JObject.Parse(own.RealOreSettings)["nonsense"] == null, "a bad number and an unknown name are left out");
    }
}
