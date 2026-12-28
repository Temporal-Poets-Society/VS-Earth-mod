using EarthMap.Core;

/// <summary>
/// The land of 1318 a coast search asks for (SeaOf1318.IsLand), by its cells, against the plain rule at each point: the
/// area at the point, else today's outline, else whether SEA areas enclose it. Points in and round every tile with areas, half
/// of them by an edge, at three scales, from several threads that share no cells.
/// </summary>
static class Land1318Cells
{
    public static void Run(string root, Action<bool, string> check)
    {
        var data = EarthData.LoadFromFolder(root, true);
        foreach (double metres in new[] { 10.0, 25, 100 }) At(data, metres, check);
    }

    static void At(EarthData data, double metres, Action<bool, string> check)
    {
        double ring = Math.Round(Geo.EquatorMetres / metres) + 512;
        var geo = new EarthGeometry { RingStart = 1024, RingLength = ring, Wraps = true, Gutter = 512, EquatorZ = ring / 4, BlocksPerDegreeZ = Geo.MetresPerDegree / metres, SeamLon0 = -169 };
        var coasts = new CoastLayer(data.Coasts, geo, 4);
        int rules = Works1318Data.RulesVersion;
        var layer = new LakeOutlineLayer(data.Works1318For(rules), geo, coasts.Reach, skipFlags: Works1318Data.SkipFor(rules));
        var sea = new SeaOf1318(layer, coasts, geo);
        var works = layer.Data;
        var tiles = Enumerable.Range(0, works.TilesX * works.TilesY).Where(k => works.State(k) == LakeOutlineData.HasLakes).ToArray();
        const int Starts = 1200, Tries = 60000, Walk = 24;
        long points = 0, starts = 0, land = 0, wrong = 0, meeting = 0;
        string first = null;
        Parallel.ForEach(tiles, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            var random = new Random(1318 + k);
            for (int s = 0, tries = 0; s < Starts && tries < Tries; tries++)
            {
                double lat = (k / works.TilesX + random.NextDouble()) * works.TileDeg - 90, lon = (k % works.TilesX + random.NextDouble()) * works.TileDeg - 180;
                var h = layer.At(lat, lon);
                if (s % 2 == 0 ? h.Dist >= 8 : !h.Inside && h.Dist >= coasts.Reach) continue;
                s++;
                Interlocked.Increment(ref starts);
                if (!layer.OnePieceWithin(lat, lon, 1)) Interlocked.Increment(ref meeting);
                geo.FromGeo(lat, lon, out double x, out double z);
                // a place and its neighbours, as a ring's points lie: the same cells asked from several sides
                for (int i = 0; i < Walk; i++)
                {
                    double px = x + (random.NextDouble() - 0.5) * 12, pz = z + (random.NextDouble() - 0.5) * 12;
                    bool got = sea.IsLand(sea.LandCells(), px, pz), want = Plain(layer, coasts, geo, px, pz);
                    Interlocked.Increment(ref points);
                    if (want) Interlocked.Increment(ref land);
                    if (got == want) continue;
                    Interlocked.Increment(ref wrong);
                    var g = geo.ToGeo(px, pz);
                    first ??= $"{g.Lat:0.00000}, {g.Lon:0.00000}: {got}, the rule gives {want}";
                }
            }
        });
        check(wrong == 0, $"the land of 1318 at 1:{metres:0}: {wrong} of {points} points differ from the plain rule ({first})");
        check(land > points / 20 && land < points - points / 20, $"the land of 1318 at 1:{metres:0}: {land} of {points} points are land, the test sees both");
        Console.WriteLine($"land of 1318 at 1:{metres:0}: {points} points in {tiles.Length} tiles, {land} land, {meeting} of {starts} places where areas meet");
    }

    static bool Plain(LakeOutlineLayer works, CoastLayer coasts, EarthGeometry geo, double x, double z)
    {
        var g = geo.ToGeo(x, z);
        var h = works.At(g.Lat, g.Lon);
        if (h.Inside && (h.Flags & Works1318Data.Land) != 0) return true;
        if (h.Inside && (h.Flags & Works1318Data.Sea) != 0) return false;
        double s = coasts.SignedDistance(g.Lat, g.Lon);
        if (double.IsNaN(s) || s < 0) return false;
        return !(h.Covered && !h.Inside && !double.IsNaN(h.Level) && (h.Flags & Works1318Data.Sea) != 0 && Enclosed(works, coasts, geo, g.Lat, g.Lon));
    }

    static bool Enclosed(LakeOutlineLayer works, CoastLayer coasts, EarthGeometry geo, double lat, double lon)
    {
        double reach = coasts.Reach, step = Math.Max(1, reach / 6);
        geo.FromGeo(lat, lon, out double x, out double z);
        bool Sea(double dx, double dz)
        {
            for (double t = step; t <= reach; t += step)
            {
                var g = geo.ToGeo(x + dx * t, z + dz * t);
                var o = works.At(g.Lat, g.Lon);
                if (o.Inside && (o.Flags & Works1318Data.Land) != 0) return false;
                if (o.Inside && (o.Flags & Works1318Data.Sea) != 0) return true;
            }
            return false;
        }
        foreach (var (dx, dz) in new[] { (1.0, 0.0), (0.0, 1.0), (0.70710678, 0.70710678), (0.70710678, -0.70710678) })
            if (Sea(dx, dz) && Sea(-dx, -dz)) return true;
        return false;
    }
}
