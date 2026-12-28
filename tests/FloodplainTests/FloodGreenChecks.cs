using EarthMap;
using EarthMap.Core;

/// <summary>EA-0188 (flood green rules 1): in a new world plants follow a dry land river's natural flood; the same world with rules 0
/// (one made before) keeps the belt alone; the soil's belt, deserts and wet lands are the same under both.</summary>
static class FloodGreenChecks
{
    public static void Run(string root, FloodplainGrid grid, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var fixture = new RealFixture { Name = "flood-green", Kind = "flood", Style = "earth-10", Seed = 1318 };
        var world = RealWorlds.NewParams(root, data, fixture);
        check(world.Params.FloodGreenRules == TerrainModel.FloodGreenRulesVersion, "a new world takes the newest flood green rules");
        TerrainModel Model(bool green)
        {
            var m = RealWorlds.FromBytes(root, fixture, world.Bytes).Params.BuildModel(data);
            m.Floodplains = grid; m.GreenFloods = green;
            return m;
        }
        TerrainModel now = Model(true), old = Model(false);
        const double dry = 5;
        foreach (var (name, lat, lon, half) in new[] { ("Beni Suef", 29.07, 31.08, .25), ("the delta", 30.85, 31.2, .3), ("Hilla", 32.5, 44.6, .3), ("Sindh", 26.0, 68.4, .4) })
        {
            int flood = 0, was = 0, green = 0, soil = 0, outside = 0;
            for (int i = 0; i <= 400; i++)
            {
                double at = lon + half * (i / 200.0 - 1);
                now.Geometry.FromGeo(lat, at, out double x, out double z);
                var c = now.GetColumn(x, z);
                if (c.Water != 0) continue;
                double before = old.RiparianWeight(x, z, dry), after = now.RiparianWeight(x, z, dry);
                if (now.RiverBeltRain(x, z, dry) != old.RiparianRain(x, z, dry)) soil++;
                if (!grid.Floods(lat, at, c.Elev)) { if (after != before) outside++; continue; }
                flood++;
                if (before >= .5) was++;
                if (after >= .5) green++;
            }
            Console.WriteLine($"{name}: of {flood} flooded columns {was} green before, {green} now");
            check(flood > 100 && green > flood * .7 && green > was * 1.5, $"{name}: the flood is green ({green} of {flood}, {was} before)");
            check(outside == 0 && soil == 0, $"{name}: nothing outside the flood ({outside}) and not the soil's belt ({soil}) changes");
        }
        now.Geometry.FromGeo(29.07, 31.08, out double wx, out double wz);
        check(now.RiparianWeight(wx, wz, 150) == old.RiparianWeight(wx, wz, 150), "where it rains enough, nothing changes");
    }
}
