using EarthMap.Core;
using System.Globalization;
using System.Text.Json;

/// <summary>The maps of our own tree mod's trees (tree-maps.json, SU-0019) and bushes (bush-maps.json, TR-0030), which that mod's rules ask for: every tree and bush has one,
/// each covers what it stands in for, and together the trees leave no forest without one.</summary>
static class OwnTreeChecks
{
    /// <summary>A place counts as reached from here on (tools/ranges/gaps.py, GAP).</summary>
    const double Reached = .1;
    const double Lives = .25, Absent = .05;

    static Dictionary<string, string> Names(string json, string list)
        => JsonDocument.Parse(json).RootElement.GetProperty(list).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());

    /// <summary>Per tree placed in game, its map's key in ranges.bin.</summary>
    public static Dictionary<string, string> Maps(string json) => Names(json, "maps");

    /// <param name="kind">"tree" or "bush".</param>
    public static void Run(string kind, string root, Func<string, string> config, EarthData data, SpeciesRanges ranges, IReadOnlySet<string> earths, Action<bool, string> check)
    {
        string json = config(kind + "-maps.json"), listed = kind == "bush" ? "own-bushes.json" : "own-trees.json", placesFile = kind + "-places.txt";
        var maps = Maps(json);
        var standIns = Names(json, "standIns");

        // ---------------------------------------------------------------- the lists agree
        var placed = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tools/ranges", listed))).RootElement.GetProperty("trees").EnumerateObject()
            .ToDictionary(t => t.Name, t => t.Value.GetProperty("plays").EnumerateObject().Select(p => p.Name).ToArray());
        check(placed.Keys.ToHashSet().SetEquals(maps.Keys), $"{kind}-maps.json has those of {listed} (share.py): " + string.Join(", ", placed.Keys.Except(maps.Keys).Concat(maps.Keys.Except(placed.Keys))));
        check(placed.Sum(t => t.Value.Length) == standIns.Count && placed.All(t => t.Value.All(s => standIns.GetValueOrDefault(s) == t.Key)), "and the species each stands in for");
        check(standIns.Keys.Intersect(maps.Keys).ToArray() is { Length: 0 }, "no species is both placed and drawn as another");
        string[] missing = maps.Where(m => ranges.Find(m.Value) == null).Select(m => m.Key).ToArray();
        check(missing.Length == 0, $"every {kind}'s map is in ranges.bin (pack.py, then add.py for bushes): " + string.Join(", ", missing));
        if (missing.Length > 0) return;

        double Best(IEnumerable<string> keys, double lat, double lon)
        {
            // the best there is within a cell: a valley's floor or its slopes
            double best = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    double y = lat + dy * .1, x = lon + dx * .1, lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(y, x)));
                    var place = ranges.PlaceAt(data, y, x);
                    if (place.Known) foreach (string key in keys) best = Math.Max(best, ranges.Find(key).Suits(place, lapse, 0, false));
                }
            return best;
        }

        // ---------------------------------------------------------------- where each lives (tree-places.txt, bush-places.txt: species|lat|lon|in or out|where)
        string[] Lines(string name) => File.ReadAllLines(Path.Combine(root, "tests/RangesTests", name)).Where(l => l.Length > 0 && l[0] != '#').ToArray();
        double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        foreach (string[] f in Lines(placesFile).Select(l => l.Split('|')))
        {
            if (!maps.TryGetValue(standIns.GetValueOrDefault(f[0], f[0]), out string key)) { check(false, placesFile + " names none of ours: " + f[0]); continue; }
            double best = Best([key], Number(f[1]), Number(f[2]));
            check(f[3] == "in" ? best >= Lives : best < Absent, $"{f[0]} {(f[3] == "in" ? "lives" : "does not live")} in {f[4]} ({best:0.00})");
        }

        if (kind == "bush")
        {
            Console.WriteLine($"Our bushes: {maps.Count} for {maps.Count + standIns.Count} species, {maps.Values.Distinct().Count(earths.Contains)} maps of Earth's and {maps.Values.Distinct().Count(k => !earths.Contains(k))} of their own");
            return;
        }

        // ---------------------------------------------------------------- no forest falls between them (the author, 21 December 2026)
        // (forest.txt: a sample of the world's forest and savanna, tools/ranges/gaps.py --maps)
        string[] all = maps.Values.Distinct().ToArray();
        string[] forest = Lines("forest.txt");
        double[] reached = new double[forest.Length];
        Parallel.For(0, forest.Length, i =>
        {
            string[] at = forest[i].Split(',');
            double lat = Number(at[0]), lon = Number(at[1]), lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(lat, lon)));
            var climate = data.SampleClimate(lat, lon);
            if (climate.TWarm - lapse < 10) { reached[i] = double.NaN; return; }    // above the tree line at the height the game has there
            var place = ranges.PlaceAt(data, climate, lat, lon);
            reached[i] = all.Max(key => ranges.Find(key).Suits(place, lapse, 0, false));
        });
        int warm = reached.Count(r => !double.IsNaN(r));
        check(warm > 5000 && !reached.Any(r => r < Reached), $"every one of {warm} places in forest and savanna has a tree of ours; without: "
            + string.Join("; ", forest.Where((_, i) => reached[i] < Reached).Take(20)));
        Console.WriteLine($"Our trees: {maps.Count} for {maps.Count + standIns.Count} species, {all.Count(earths.Contains)} maps of Earth's and {all.Count(k => !earths.Contains(k))} of their own; forest reached {reached.Where(r => r >= 0).Min():0.00} at least, {reached.Where(r => r >= 0).Average():0.00} on average.");
    }
}
