using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthMap.Core;

/// <summary>EA-0185: the Nile's Damietta branch, which the river data leaves out, is one river from the split to the sea in worlds of
/// 1:100 and 1:200, beside the Rosetta branch; a world of delta rules 2 keeps its rivers.</summary>
static class DamiettaChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var nile = RiverDeltas.All.Single(d => d.Name == "Nile");
        var branch = nile.Branches.Single();
        var before = RiverDeltas.Apply(data.Rivers, 2);
        var now = RiverDeltas.Apply(data.Rivers);
        check(before.Reaches.Count == data.Rivers.Count && now.Reaches.Count == before.Reaches.Count + 1 && now.Report.TrueForAll(l => !l.Contains("no river")), "EA-0185: one river more");
        var course = now.Reaches[^1];
        float split = now.Reaches[^1].Q / (float)branch.Share;
        check(course.Q > 500 && course.Q < 1100 && now.Reaches.Max(r => Math.Abs(r.Q - split * (1 - (float)branch.Share)) < 1 ? r.Q : 0) > 900, $"EA-0185: Damietta {course.Q:0} m³/s of the Nile's {split:0}, the rest down the Rosetta branch");
        check(course.Level[0] > 0 && course.Level[^1] == 0 && Enumerable.Range(1, course.Level.Length - 1).All(i => course.Level[i] <= course.Level[i - 1]), "EA-0185: its water falls to the sea");
        var wet = now.Reaches.Select(r => r.Q * .5).ToArray();
        RiverDeltas.ShareWetSource(now.Reaches, wet);
        check(Math.Abs(wet[^1] - course.Q * .5) < 1, $"EA-0185: half of a river from moist land is half of its branch's too ({wet[^1]:0} of {course.Q:0} m³/s)");
        foreach (string style in new[] { "earth", "earth-200" })
        {
            var fixture = new RealFixture { Name = "damietta-" + style, Kind = "rivers", Style = style, Seed = 1318 };
            var world = RealWorlds.NewParams(root, data, fixture);
            check(world.Params.RiverDeltas == RiverDeltas.Version, "EA-0185: a new world takes the newest delta rules");
            var p = RealWorlds.FromBytes(root, fixture, world.Bytes).Params;
            var model = p.BuildModel(data);
            p.RiverDeltas = 2;
            var old = p.BuildModel(data);
            bool Water(TerrainModel m, double x, double z)
            {
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) { var c = m.GetColumn(x + i, z + j); if (c.River || c.Water != 0) return true; }
                return false;
            }
            // along the course as drawn, which cuts the finest bends
            int points = 0, has = 0, had = 0;
            foreach (var (x, z) in Drawn(model, branch)) { points++; if (Water(model, x, z)) has++; if (Water(old, x, z)) had++; }
            Console.WriteLine($"  Damietta branch in a new {style} world: water at {had} of {points} points along it before, {has} now");
            check(points > 1400 && has == points && had < points / 4, $"EA-0185: {style}: the Damietta branch runs unbroken ({has} of {points}, {had} before)");
        }
    }

    /// <summary>Points on the branch's drawn middle line, the nearest to each point of its course and to those between.</summary>
    static List<(double X, double Z)> Drawn(TerrainModel model, RiverDeltas.Branch branch)
    {
        var points = new List<(double, double)>();
        int reach = model.Rivers.Reaches.Count - 1;
        for (int i = 0; i + 1 < branch.Via.Length; i++)
            for (double t = 0; t < 1; t += .25)
            {
                var (a, b) = (branch.Via[i], branch.Via[i + 1]);
                model.Geometry.FromGeo(a.Lat + (b.Lat - a.Lat) * t, a.Lon + (b.Lon - a.Lon) * t, out double x, out double z);
                if (model.Rivers.NearestCourse(x, z, 60, out var hit) && hit.Reach == reach) points.Add((hit.CentreX, hit.CentreZ));
            }
        return points;
    }
}
