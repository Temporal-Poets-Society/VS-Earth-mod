using System.Collections.Concurrent;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// EA-0269: how many layers a column holds (<see cref="GroundColumn.Count"/>, capped at <see cref="GroundColumn.Max"/>), over a
/// world sample of dry land, with the regional rock mapped (the default template hands off) and not (a province's template
/// lays the bedrock). Run with --built (the game's whole-column rounding) and each --preset.
/// </summary>
static class Layers
{
    public static int Run(World w, double step)
    {
        var counts = new ConcurrentDictionary<(bool Regional, int Count), int>();
        var deepest = new ConcurrentBag<(int Count, double Lat, double Lon, bool Regional, string Column)>();
        var blocks = new List<(int Lat, int Lon)>();
        for (int b = -60; b < 90; b += 10) for (int l = -180; l < 180; l += 10) blocks.Add((b, l));
        Parallel.ForEach(blocks, blk =>
        {
            var col = new GroundColumn();
            int most = 0;
            (int, double, double, bool, string) best = default;
            for (double lat = blk.Lat + step / 2; lat < blk.Lat + 10; lat += step)
            for (double lon = blk.Lon + step / 2; lon < blk.Lon + 10; lon += step)
            {
                if (lat > 84 || lat < -56) continue;
                foreach (bool regional in new[] { true, false })
                {
                    var place = w.PlaceAt(lat, lon, false);
                    place.RegionalRock = regional;
                    var s = w.Model.At(lat, lon, place);
                    if (s.Soil == null && s.CoverUnit == null) continue;
                    w.Model.Build(s, GroundSurface.Land, col);
                    counts.AddOrUpdate((regional, col.Count), 1, (_, v) => v + 1);
                    if (col.Count > most) { most = col.Count; best = (col.Count, lat, lon, regional, w.Model.Describe(col)); }
                }
            }
            if (most > 0) deepest.Add(best);
        });
        foreach (bool regional in new[] { true, false })
        {
            var mine = counts.Where(c => c.Key.Regional == regional).OrderBy(c => c.Key.Count).ToList();
            int total = mine.Sum(c => c.Value);
            Console.WriteLine($"regional rock {(regional ? "mapped" : "not mapped")}: {total} columns; layers: " +
                              string.Join(", ", mine.Select(c => $"{c.Key.Count}: {c.Value}")));
        }
        foreach (var d in deepest.OrderByDescending(d => d.Count).Take(5))
            Console.WriteLine($"  {d.Count} layers at {d.Lat:0.###}, {d.Lon:0.###} (regional rock {(d.Regional ? "mapped" : "not mapped")}): {d.Column}");
        int max = deepest.IsEmpty ? 0 : deepest.Max(d => d.Count);
        Console.WriteLine($"most layers in a column: {max} (cap {GroundColumn.Max})");
        return 0;
    }
}
