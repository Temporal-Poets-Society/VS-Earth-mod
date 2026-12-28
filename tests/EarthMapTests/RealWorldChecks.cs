using System;
using System.Collections.Generic;
using EarthMap;
using EarthMap.Core;

/// <summary>
/// (EA-0119, Codex's reviews of a87bf928 and c14ca61b) The eased lake shores and the Tagus estuary's islands on a real 2.x
/// world: RealWorlds' fixture "lakes-tagus-earth200", a new world of the "earth-200" play style as the menu makes it (size,
/// height and sea level from the creation choices) with the built-in heights, its params from WorldParamsBuilder and its
/// model from EarthParams.BuildModel. Its own data (BuildModel sets the data's overlays as the params say, which the other
/// checks set their own way). Every value (FixtureValues.Lakes) is compared with 5125026b's for the same params
/// (base-values.json, tools/Compare-BaseBranch.ps1), and these hold:
/// <list type="bullet">
/// <item>no lake water stands against lower dry land around any of the seven lakes (eased shores, shores.bin);</item>
/// <item>the river cuts none of the Tagus's island samples (decision 0013, island rules 4), counted apart from the water at
/// their shores, and the islands' interior (an island sample whose four neighbours are island samples too) holds no river
/// and no water.</item>
/// </list>
/// The steepest step between dry neighbours is pinned, not bounded: on a real world it is a river valley or a hillside
/// anywhere in the window. Before, these ran on a bare TerrainModel with every rules number at 0.
/// </summary>
static class RealWorldChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        Console.WriteLine("real 2.x world: eased lake shores and the Tagus's islands");
        var data = EarthData.LoadFromFolder(root, true);
        var w = RealWorlds.NewParams(root, data, RealWorlds.Fixture("lakes-tagus-earth200"));
        Console.WriteLine($"  {w.Fixture.Name}: {w.Width} x {w.Length}, height {w.Height}, sea level {w.SeaLevel}; params {w.Sha256[..16]}: {RealWorlds.Rules(w.Params)}");
        var model = RealWorlds.Model(w, data);
        var v = FixtureValues.Of(w, model, data, root);
        foreach (var kv in v) Console.WriteLine($"  REAL {kv.Key} = {kv.Value}");
        check(v["lakeShores"] == "True", "a new world has the eased lake shores");
        foreach (var (name, _, _, _) in FixtureValues.LakeWindows)
            check(v[$"lake.{name}.spills"] == "0", $"{name}: no lake water against lower dry land ({v[$"lake.{name}.spills"]})");
        check(v["tagus.islandLayer"] == "True", "a new world has the island layer");
        if (v.TryGetValue("tagus.island", out string island))
        {
            check(int.Parse(island) > 50 && v["tagus.river"] == "0", $"the river cuts none of the Tagus's island samples ({v["tagus.river"]} of {island})");
            check(int.Parse(v["tagus.interior"]) > 0 && v["tagus.interiorRiver"] == "0" && v["tagus.interiorWater"] == "0",
                $"no river or water in the islands' interior ({v["tagus.interiorRiver"]}, {v["tagus.interiorWater"]} of {v["tagus.interior"]})");
        }
        int n = RealWorlds.CompareWithBase(root, w, v, check, s => Console.WriteLine("  " + s));
        Console.WriteLine($"  {n} values compared with 5125026b's");
    }
}
