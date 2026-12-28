using EarthMap;
using EarthMap.Core;

/// <summary>EA-0466 (flood green rules 4): a flood ends in a belt of poor and barren soil and thinning green, the same however the land is
/// made; few trees stand on it away from the banks; a world with rules 3 keeps its sharp edge.</summary>
static class FloodEdgeChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        // a flat flood west of x = 0, its level at block 110; the sea south of z = 1000
        (bool, double) Flat(int x, int z) => z >= 1000 ? (false, double.NaN) : (x < 0, 110);
        FloodEdge Made() => new(Flat, (x, z) => z >= 1000, () => 0, 7);
        var edge = Made();
        int[] Count(int from, int to, double top = 109)
        {
            var n = new int[4];
            for (int x = from; x < to; x++) for (int z = 0; z < 400; z++) n[(int)edge.SoilAt(x, z, edge.Distance(x, z, top))]++;
            return n;
        }
        for (int x = -40; x <= 40; x += 5)
            check(Math.Abs(edge.Distance(x, 100, 109) + x) <= 4.5 || Math.Abs(x) > 40, $"the distance to a straight edge {x} blocks away is {edge.Distance(x, 100, 109):0.0}");
        check(Count(-80, -40)[3] == 40 * 400 && Count(50, 90)[0] == 40 * 400, "whole soil 40 blocks inside the flood, none 50 blocks outside");
        int[] near = Count(-12, 8), far = Count(10, 26);
        check(near[2] > near[1] && near[2] > near[0] && far[1] > far[3] && far[1] > far[2], $"poor soil at the edge ({string.Join("/", near)}), barren soil beyond ({string.Join("/", far)})");
        check(FloodEdge.Green(20) == 1 && FloodEdge.Green(-36) == 0 && FloodEdge.Green(0) is > .5 and < 1 && FloodEdge.Green(-15) is > .2 and < .6, "the green thins out over the same belt");
        check(edge.Distance(20, 100, 130) <= -44 && edge.Distance(20, 100, 112) > -25, "the belt climbs a bank, not a valley's wall");
        check(edge.Distance(-60, 990, 109) > 40, "the flood does not thin out towards the sea");
        Mixed(Flat, edge, check);
        // the same answers whichever place is asked first
        var other = Made();
        var places = Enumerable.Range(0, 4000).Select(i => (X: i * 37 % 260 - 130, Z: i * 91 % 700)).ToArray();
        var first = places.Select(p => edge.Distance(p.X, p.Z, 109)).ToArray();
        check(places.Reverse().Select(p => other.Distance(p.X, p.Z, 109)).Reverse().SequenceEqual(first), "the edge does not depend on the order of the questions");
        double jump = 0;
        string where = "";
        void Walk(FloodEdge e, string name, double top, int x0, int x1, int z0, int z1)
        {
            for (int x = x0; x < x1; x++)
                for (int z = z0; z < z1; z++)
                {
                    double here = e.Distance(x, z, top), most = Math.Max(Math.Abs(e.Distance(x + 1, z, top) - here), Math.Abs(e.Distance(x, z + 1, top) - here));
                    if (most > jump) (jump, where) = (most, $"{name} at {x} {z}, ground {top}: {here:0.0}, east {e.Distance(x + 1, z, top):0.0}, south {e.Distance(x, z + 1, top):0.0}");
                }
        }
        foreach (double top in new[] { 109.0, 117, 121 }) { Walk(edge, "the edge", top, -130, 130, 0, 100); Walk(edge, "the coast", top, -130, 130, 920, 1100); }
        // two floods at different heights, their borders and a lagoon between them at tile corners
        FloodEdge two = new((x, z) => x < 60 && z < 60 ? (true, 110) : x > 90 && z > 40 ? (true, 118) : (false, double.NaN), (x, z) => x is > 60 and < 75, () => 0, 7);
        Walk(two, "two floods", 114, -20, 200, -60, 200);
        check(edge.Distance(-60, 1090, 109) <= -44 && edge.Distance(-60, 1200, 109) <= -44, "far out at sea there is no flood");
        check(jump <= 8, $"no jumps, inside its tiles or between them (the most from block to block {jump:0.00}, {where})");

        foreach (string style in new[] { "earth", "earth-25", "earth-10" }) Real(root, style, check);
    }

    /// <summary>(Flood green rules 5) Sand and soil mix in patches where the flood ends, instead of one hard line of sand; the ways to the edge and the green are those of rules 4.</summary>
    static void Mixed(FloodEdge.Water flat, FloodEdge four, Action<bool, string> check)
    {
        FloodEdge Five() => new(flat, (x, z) => z >= 1000, () => 0, 7, true);
        var five = Five();
        check(five.Mixes && !four.Mixes && TerrainModel.FloodGreenRulesVersion == 5, "flood green rules 5 are the newest; an edge mixes by them alone");
        // by 4 blocks across the edge, 600 along it: how much is bare
        double[] Bare(FloodEdge e) => Enumerable.Range(-16, 32).Select(b => Enumerable.Range(0, 2400).Average(i => e.SoilAt(4 * b + i % 4, i / 4, e.Distance(4 * b + i % 4, i / 4, 109)) == FloodEdge.Soil.None ? 1.0 : 0)).ToArray();
        double[] now = Bare(five), was = Bare(four);
        int Changes(FloodEdge e) => Enumerable.Range(0, 200).Sum(z => Enumerable.Range(-50, 100).Count(x => (e.SoilAt(x, z, e.Distance(x, z, 109)) == FloodEdge.Soil.None) != (e.SoilAt(x + 1, z, e.Distance(x + 1, z, 109)) == FloodEdge.Soil.None)));
        int Band(double[] v) => 4 * v.Count(b => b is > .03 and < .97);
        double Fall(double[] v) => Enumerable.Range(1, v.Length - 1).Max(i => v[i] - v[i - 1]);
        check(Band(now) >= 48 && Band(now) > 1.5 * Band(was) && Fall(now) < .17 && Fall(now) < Fall(was), $"sand and soil mix over {Band(now)} blocks ({Band(was)} with rules 4), by {Fall(now):0.00} from 4 blocks to the next at the most ({Fall(was):0.00})");
        check(Changes(five) > 2.5 * Changes(four), $"in patches: {Changes(five) / 200.0:0.0} changes in a row across the edge, {Changes(four) / 200.0:0.0} with rules 4");
        check(now.Take(4).All(b => b == 0) && now.Skip(28).All(b => b == 1), "whole ground from 48 blocks inside the flood, bare from 48 outside: no holes in the fields, no islands far out in the desert");
        double wide = 4 * (now.Length - now.Sum()), wideWas = 4 * (was.Length - was.Sum());
        check(Math.Abs(wide - wideWas) < 20 && wide > 64, $"the green land reaches {wide - 64:0} blocks beyond the flood's edge in the mean, {wideWas - 64:0} with rules 4");
        check(five.GrassAt(20) == 1 && five.GrassAt(-14) == 0 && five.GrassAt(-8) < .15 && five.GrassAt(4) is > .4 and < .8 && Enumerable.Range(-50, 100).All(d => four.GrassAt(d) == FloodEdge.Green(d) && five.GrassAt(d) <= four.GrassAt(d)),
            "the grass thins before the soil ends: lush from 16 blocks inside the flood, dry from 14 outside, where the patches lie; rules 4 keep theirs");
        // (a distance is asked for with the ground's height, so a valley's wall keeps its bare rock)
        check(Enumerable.Range(0, 400).All(z => five.SoilAt(20, z, five.Distance(20, z, 130)) == FloodEdge.Soil.None), "the mixture climbs no valley's wall");
        var other = Five(); int differ = 0;
        var places = Enumerable.Range(0, 5000).Select(i => (X: i * 37 % 130 - 65, Z: i * 91 % 700)).ToArray();
        var first = places.Select(p => five.SoilAt(p.X, p.Z, five.Distance(p.X, p.Z, 109))).ToArray();
        for (int i = places.Length - 1; i >= 0; i--) if (other.SoilAt(places[i].X + .7, places[i].Z + .3, other.Distance(places[i].X, places[i].Z, 109)) != first[i]) differ++;
        check(differ == 0 && places.All(p => five.Distance(p.X, p.Z, 109) == four.Distance(p.X, p.Z, 109)), $"a block has one soil in any order ({differ} differ), and the distances are those of rules 4");
    }

    static void Real(string root, string style, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var fixture = new RealFixture { Name = "flood-edge-" + style, Kind = "flood", Style = style, Seed = 1318 };
        var world = RealWorlds.NewParams(root, data, fixture);
        var grid = FloodplainGrid.Read(File.ReadAllBytes(Path.Combine(root, "assets/earth/config/floodplains.bin"))).UnderTowns();
        TerrainModel Model(bool soft)
        {
            var m = RealWorlds.FromBytes(root, fixture, world.Bytes).Params.BuildModel(data);
            m.Zones = new ClimateZones(File.ReadAllText(Path.Combine(root, "assets/earth/config/zones.json")), true);
            (m.NoTreeFloor, m.Floodplains, m.GreenFloods, m.WateredFloods) = (true, grid, true, true);
            if (soft) m.FloodEdge = EarthModelBuilder.FloodEdgeOf(m, world.Params.NoiseSeed);
            return m;
        }
        TerrainModel now = Model(true), old = Model(false);
        // west from the delta into the desert, a line of blocks
        now.Geometry.FromGeo(30.6, 30.9, out double x1, out double z);
        now.Geometry.FromGeo(30.6, 30.3, out double x0, out _);
        z = Math.Floor(z);
        var kinds = new int[4];
        int plain = 0;
        double sharpest = 0, sharpestWas = 0, last = double.NaN, lastWas = double.NaN, trees = 0, treesWas = 0;
        for (double x = Math.Floor(x0); x < x1; x++)
        {
            var c = now.GetColumn(x, z);
            if (c.Water != 0) { last = lastWas = double.NaN; continue; }
            var g = now.TerrainGeoAt(x, z);
            double rain = data.SampleClimate(g.Lat, g.Lon).Rain, green = now.FloodWater(x, z, rain), was = old.FloodWater(x, z, rain);
            if (!double.IsNaN(last)) (sharpest, sharpestWas) = (Math.Max(sharpest, Math.Abs(green - last)), Math.Max(sharpestWas, Math.Abs(was - lastWas)));
            (last, lastWas) = (green, was);
            kinds[(int)now.FloodEdge.SoilAt(x, z, now.FloodEdge.Distance(x, z, c.Top))]++;
            if (green < 1 || now.RiverBeltRain(x, z, rain) > rain + 1) continue;
            plain++;
            trees += now.ForestPotential(x, z); treesWas += old.ForestPotential(x, z);
        }
        // rules 5: tall grass ends where the patches lie, and trees, plants and the climate map keep the water of rules 4
        var mixed = Model(false);
        mixed.FloodEdge = EarthModelBuilder.FloodEdgeOf(mixed, world.Params.NoiseSeed, true);
        var cover = new GroundCover(File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-cover.json")));
        int islands = 0, grassy = 0, more = 0, watered = 0, inside = 0, thin = 0;
        foreach (double row in Enumerable.Range(0, 10).Select(k => z + 12 * k))
        for (double x = Math.Floor(x0); x < x1; x++)
        {
            var c = mixed.GetColumn(x, row);
            if (c.Water != 0) continue;
            var g = mixed.TerrainGeoAt(x, row);
            var climate = data.SampleClimate(g.Lat, g.Lon);
            double Grass(TerrainModel m) => m.TallGrassKept(cover, x, row, climate.Rain, climate.DrySummer, climate.PenmanFactor);
            double far = mixed.FloodEdge.Distance(x, row, c.Top), grass = Grass(mixed), four = Grass(now);
            if (mixed.FloodWater(x, row, climate.Rain) != now.FloodWater(x, row, climate.Rain)) watered++;
            if (grass > four) more++;
            if (far >= 16) { inside++; if (grass != four) thin++; }
            else if (far <= -14 && mixed.FloodEdge.SoilAt(x, row, far) != FloodEdge.Soil.None) { islands++; if (grass > cover.TallGrassKept(climate.Rain, climate.DrySummer, climate.PenmanFactor)) grassy++; }
        }
        check(inside > 10 && islands > 0 && grassy + thin + more + watered == 0, $"{style}: rules 5 grow tall grass on none of {islands} columns of soil out in the sand ({grassy}) and as much as rules 4 on the {inside} columns inside ({thin}); more nowhere ({more}); the water of trees is the same ({watered})");
        // what a new tile costs, whole, on the plain and at its edge (a chunk needs a quarter of one)
        var fresh = EarthModelBuilder.FloodEdgeOf(now, 1);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 40; i++) fresh.Distance(x1 - 64 * i, z, 110);
        Console.WriteLine($"{style}: {clock.Elapsed.TotalMilliseconds / 40:0.0} ms for a tile of 64 x 64 blocks");
        Console.WriteLine($"{style}: from the delta west, columns with no/barren/poor/whole soil {string.Join("/", kinds)}; steepest step of green {sharpestWas:0.00} before, {sharpest:0.00} now; "
            + $"forest potential on the plain {treesWas / plain:0.00} before, {trees / plain:0.00} now ({plain} columns)");
        check(kinds.All(k => k > 0) && kinds[1] >= 8 && kinds[2] >= 8, $"{style}: poor and barren soil lie between the delta and the desert");
        check(sharpest < .15 && sharpestWas > sharpest, $"{style}: the green thins out ({sharpest:0.00} a block at most, {sharpestWas:0.00} before)");
        check(plain > 10 && trees / plain is > .08 and < .12 && treesWas / plain > .2, $"{style}: single trees on the plain, not a wood");
    }
}
