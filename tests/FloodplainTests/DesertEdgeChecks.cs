using EarthMap;
using EarthMap.Core;

/// <summary>EA-0482 (decision 0160, desert edge rules 1): a desert's bare ground ends in bays and a mixture of sand and thinning soil, not in the one straight line where the dryness index crosses its limit.</summary>
static class DesertEdgeChecks
{
    const double Limit = SoilFertility.DryLandAridity;
    const int Side = 640;

    /// <summary>For each row of a square, how far the bare ground reaches (its columns with any soil are counted from the other side).</summary>
    static double[] Border(Func<int, int, FloodEdge.Soil> soil) => Enumerable.Range(0, Side).Select(r => (double)Enumerable.Range(0, Side).Count(c => soil(c, r) == FloodEdge.Soil.None)).ToArray();

    /// <summary>The farthest a border strays from the straight line through its ends.</summary>
    static double Strays(double[] b) => b.Select((v, i) => Math.Abs(v - (b[0] + (b[^1] - b[0]) * i / (b.Length - 1)))).Max();

    /// <summary>The longest run of rows in which a border keeps within a block of one straight line.</summary>
    static int Straight(double[] b)
    {
        int longest = 0;
        for (int i = 0; i < b.Length; i++)
        {
            double low = double.NegativeInfinity, high = double.PositiveInfinity; int n = 1;
            for (int j = i + 1; j < b.Length; j++, n++)
            {
                (low, high) = (Math.Max(low, (b[j] - 1 - b[i]) / (j - i)), Math.Min(high, (b[j] + 1 - b[i]) / (j - i)));
                if (low > high) break;
            }
            longest = Math.Max(longest, n);
        }
        return longest;
    }

    public static void Run(string root, Action<bool, string> check)
    {
        // a climate that grows wetter to the east by so much a block, the limit in the middle of the square
        Func<double, double, double> Even(double slope) => (x, _) => Limit + slope * (x - Side / 2.0);
        FloodEdge.Soil At(DesertEdge e, Func<double, double, double> index, double x, double z) => e.SoilAt(x, z, index(x, z));

        foreach (var (slope, name) in new[] { (4e-5, "1:10, Sonora"), (1e-4, "1:25"), (2.5e-4, "1:50") })
        {
            var index = Even(slope); var edge = new DesertEdge(index, 1318);
            var border = Border((c, r) => At(edge, index, c, r)); var soils = Enumerable.Range(0, Side * Side).GroupBy(i => At(edge, index, i % Side, i / Side)).ToDictionary(g => g.Key, g => g.Count());
            double mean = border.Average();
            var plain = Border((c, r) => SoilFertility.DryLandAridity > index(c, r) ? FloodEdge.Soil.None : FloodEdge.Soil.Full);
            check(Straight(plain) == Side && Strays(plain) == 0, $"{name}: without the rules the limit is one straight line ({Straight(plain)} blocks)");
            check(border.Max() - border.Min() > 60 && Strays(border) > 30 && Straight(border) < 40, $"{name}: the border swings by {border.Max() - border.Min():0} blocks along {Side}, straight for {Straight(border)} at the most");
            check(Math.Abs(mean - Side / 2.0) < 45, $"{name}: it stays about the climate's limit (mean {mean - Side / 2.0:0} blocks off)");
            check(soils.GetValueOrDefault(FloodEdge.Soil.Barren) > 5 * Side && soils.GetValueOrDefault(FloodEdge.Soil.Poor) > 5 * Side, $"{name}: between bare and whole ground lie barren ({soils.GetValueOrDefault(FloodEdge.Soil.Barren) / Side} blocks a row) and poor soil ({soils.GetValueOrDefault(FloodEdge.Soil.Poor) / Side})");
            // the mixture: from square to square of 16 blocks across the border the bare share falls by and by, and both kinds stand side by side
            int changes = 0; var share = new double[Side / 16];
            for (int r = 0; r < 64; r++) for (int c = 0; c < Side; c++)
            {
                bool bare = At(edge, index, c, r) == FloodEdge.Soil.None;
                if (bare) share[c / 16] += 1.0 / (16 * 64);
                if (c > 0 && bare != (At(edge, index, c - 1, r) == FloodEdge.Soil.None)) changes++;
            }
            double fall = Enumerable.Range(1, share.Length - 1).Max(i => share[i - 1] - share[i]); int mixed = share.Count(v => v is > .05 and < .95);
            check(mixed >= 3 && fall < .6 && changes >= 6 * 64, $"{name}: sand and soil mix over {16 * mixed} blocks, {changes / 64.0:0.0} changes in a row, the bare share falls by {fall:0.00} from 16 blocks to the next at the most");
            check(soils.Keys.Contains(FloodEdge.Soil.None) && Enumerable.Range(0, 4000).All(i => At(edge, index, Side / 2 - 210 - i % 60, i / 7) == FloodEdge.Soil.None && At(edge, index, Side / 2 + 210 + i % 60, i / 7) == FloodEdge.Soil.Full), $"{name}: farther than 205 blocks from the limit the ground is bare or whole");
        }

        // where the climate changes within a few hundred blocks, as on a mountain, the border stays by the limit
        {
            var steep = Even(2e-3); var edge = new DesertEdge(steep, 1318); var border = Border((c, r) => At(edge, steep, c, r));
            check(border.Max() - Side / 2.0 < 26 && Side / 2.0 - border.Min() < 26, $"on a steep climate the border keeps within {Math.Max(border.Max() - Side / 2.0, Side / 2.0 - border.Min()):0} blocks of the limit");
        }
        // nothing beyond 0.05 of the limit, whatever the slope
        int wrong = 0;
        foreach (double slope in new[] { 0, 1e-7, 1e-5, 1e-3, .05 })
        {
            var edge = new DesertEdge(Even(slope), 77);
            for (int i = 0; i < 4000; i++) { double x = i * 37 % 5000, z = i * 91 % 7000; if (edge.SoilAt(x, z, Limit + .05) != FloodEdge.Soil.Full || edge.SoilAt(x, z, Limit - .05) != FloodEdge.Soil.None || edge.SoilAt(x, z, .9) != FloodEdge.Soil.Full || edge.SoilAt(x, z, 0) != FloodEdge.Soil.None) wrong++; }
        }
        check(wrong == 0, $"no soil is taken or given farther than 0.05 from the limit ({wrong})");
        check(new DesertEdge((_, _) => double.NaN, 1).SoilAt(5, 5, double.NaN) == FloodEdge.Soil.Full && new DesertEdge((_, _) => double.NaN, 1).SoilAt(5, 5, .19) == FloodEdge.Soil.None, "a place without a climate keeps its soil, as before, and one beside it the plain limit");

        // the same land whichever way it is made
        {
            var index = Even(4e-5); var one = new DesertEdge(index, 5); var two = new DesertEdge(index, 5); var other = new DesertEdge(index, 6); int differ = 0, seeds = 0;
            var first = new FloodEdge.Soil[200 * 200];
            for (int i = 0; i < first.Length; i++) first[i] = At(one, index, 220 + i % 200, i / 200 - 90);
            for (int i = first.Length - 1; i >= 0; i--) { if (At(two, index, 220 + i % 200, i / 200 - 90) != first[i]) differ++; if (At(other, index, 220 + i % 200, i / 200 - 90) != first[i]) seeds++; }
            check(differ == 0 && seeds > 2000, $"the same land in any order ({differ} differ), another in another world ({seeds})");
        }

        Real(root, check);
    }

    /// <summary>The real climate: at 29 N 111 W in Sonora the limit is a line with a few kinks at 1:10; and a world has the new edge by its rules number alone.</summary>
    static void Real(string root, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var p = RealWorlds.NewParams(root, data, new RealFixture { Name = "desert-edge", Kind = "flood", Seed = 1318 }).Params;
        var m = p.BuildModel(data);
        check(m.DesertEdge == null, "a model has no desert edge of its own");
        // the limit nearest to 29 N 111 W, on this fixture's scale
        double Index(double x, double z) { var g = m.TerrainGeoAt(x, z); var c = data.SampleClimate(g.Lat, g.Lon); return SoilFertility.Index(c.Rain, c.DrySummer, c.PenmanFactor); }
        m.Geometry.FromGeo(29.0, -111.0, out double x0, out double z0);
        (x0, z0) = (Math.Floor(x0), Math.Floor(z0));
        FloodEdge.Soil Soil(double x, double z) { var g = m.TerrainGeoAt(x, z); AridGround.At(m, x, z, data.SampleClimate(g.Lat, g.Lon), out var most); return most; }
        int lineWrong = 0, thin = 0, near = 0, edgeWrong = 0; const int Half = 320, Step = 4;
        var before = new Dictionary<(int, int), FloodEdge.Soil>();
        for (int j = -Half; j < Half; j += Step) for (int i = -Half; i < Half; i += Step) { var s = before[(i, j)] = Soil(x0 + i, z0 + j); if (s is FloodEdge.Soil.Barren or FloodEdge.Soil.Poor || s == FloodEdge.Soil.None && Index(x0 + i, z0 + j) >= Limit) lineWrong++; }
        m.DesertEdge = EarthModelBuilder.DesertEdgeOf(m, p.NoiseSeed);
        for (int j = -Half; j < Half; j += Step)
            for (int i = -Half; i < Half; i += Step)
            {
                var s = Soil(x0 + i, z0 + j); double off = Index(x0 + i, z0 + j) - Limit;
                if (s is FloodEdge.Soil.Barren or FloodEdge.Soil.Poor) thin++;
                if (s != before[(i, j)]) near++;
                // away from the limit nothing changes, and water's green is never lost to it
                if (Math.Abs(off) >= .05 && s != before[(i, j)] || off < 0 && s < before[(i, j)] && before[(i, j)] == FloodEdge.Soil.Full && Math.Abs(off) >= .05) edgeWrong++;
            }
        check(lineWrong == 0, $"without the rules the ground is bare or whole, by the limit alone ({lineWrong})");
        check(thin > 200 && near > 500 && edgeWrong == 0, $"Sonora's border thins out ({thin} of {before.Count} places barren or poor, {near} changed), and nothing changes far from the limit ({edgeWrong})");
    }
}
