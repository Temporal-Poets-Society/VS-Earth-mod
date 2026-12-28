using System.Collections.Concurrent;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// The materials contract's census (ground columns 3 plan, section 6.8; the author, 19 November 2026: no reach targets, "such
/// is life", clay reported): from random dry-land spawns, how far to the nearest column that holds a material class within its
/// top blocks as built (run with --built and a --preset), searched on rings every <c>step</c> metres out to <c>max</c>. Prints
/// the distances' quantiles and shares within a few distances, over all spawns, by ice history (glaciated or not) and by aridity, so two
/// ground rules versions or presets can be set side by side.
/// </summary>
static class Reach
{
    public static int Run(World w, string cls, int spawns, int topBlocks, double stepMetres, double maxMetres)
    {
        if (!World.Built) { Console.Error.WriteLine("reach: run with --built (the top blocks as built)"); return 2; }
        // "pottery": the materials laid as vanilla's raw clay blocks, the clay a player can shape (EA-0167); "redclay",
        // "blueclay": one of them; else a reference class (MaterialClasses), which also counts marl, terra rossa and frozen clay
        var materials = cls switch { "pottery" => new[] { "clay-blue", "clay-red" }, "redclay" => new[] { "clay-red" }, "blueclay" => new[] { "clay-blue" }, _ => null };
        double? soilClayMin = cls.StartsWith("soilclay:", StringComparison.Ordinal) ? double.Parse(cls.Substring(9), System.Globalization.CultureInfo.InvariantCulture) : null;
        bool Counts(string material) => materials != null ? Array.IndexOf(materials, material) >= 0 : Classes.OfEarth(material) == cls;
        var rnd = new Random(1318);
        var starts = new List<(double Lat, double Lon)>();
        while (starts.Count < spawns)
        {
            // even by area between 56 S and 72 N (the land players spawn on)
            double lat = Math.Asin(Math.Sin(-56 * Math.PI / 180) + rnd.NextDouble() * (Math.Sin(72 * Math.PI / 180) - Math.Sin(-56 * Math.PI / 180))) * 180 / Math.PI;
            double lon = -180 + rnd.NextDouble() * 360;
            double e = w.Elev(lat, lon);
            if (double.IsNaN(e) || e <= 0) continue;
            if (w.Build(lat, lon, w.PlaceAt(lat, lon, true)) == null) continue;
            starts.Add((lat, lon));
        }
        bool Holds(double lat, double lon)
        {
            double e = w.Elev(lat, lon);
            if (double.IsNaN(e) || e <= 0) return false;
            var p = w.Build(lat, lon, w.PlaceAt(lat, lon, true));
            if (p?.Column == null) return false;
            // "soilclay:<min>": SoilGrids' clay % at the place (15-30 cm) at least min, where a column is built: the most a rule
            // by that field alone could reach
            if (soilClayMin is double min) return p.Sample.Clay >= min;
            var col = p.Column;
            for (int i = 0, prev = 0; i < col.Count && prev < topBlocks; prev = col.End[i], i++)
                if (Counts(w.Model.Materials[col.Material[i]])) return true;
            return false;
        }
        var found = new ConcurrentBag<(double Metres, bool Glaciated, bool Arid)>();
        // GROUNDCHECK_THREADS caps the threads on a shared PC
        var po = new ParallelOptions { MaxDegreeOfParallelism = int.TryParse(Environment.GetEnvironmentVariable("GROUNDCHECK_THREADS"), out int th) && th > 0 ? th : -1 };
        Parallel.ForEach(starts, po, s =>
        {
            bool glaciated = GroundContext.IceHistory(w.Model.DataFor(w.GroundRules), s.Lat, s.Lon, w.Model.Seed) is "lgm" or "older";
            double metresPerDegLat = 111320, metresPerDegLon = 111320 * Math.Cos(s.Lat * Math.PI / 180);
            double hit = double.PositiveInfinity;
            for (double r = 0; r <= maxMetres && double.IsInfinity(hit); r += stepMetres)
            {
                int n = r == 0 ? 1 : Math.Max(6, (int)Math.Round(2 * Math.PI * r / stepMetres));
                for (int k = 0; k < n; k++)
                {
                    double a = 2 * Math.PI * k / n;
                    if (Holds(s.Lat + r * Math.Cos(a) / metresPerDegLat, s.Lon + r * Math.Sin(a) / metresPerDegLon)) { hit = r; break; }
                }
            }
            found.Add((hit, glaciated, w.PlaceAt(s.Lat, s.Lon, false).Arid));
        });
        Console.WriteLine($"reach of {cls} within the top {topBlocks} blocks as built, from {spawns} dry-land spawns (rings every {stepMetres:0} m to {maxMetres / 1000:0} km)");
        // arid ground apart: Earth's random start is never in a desert (Spawn)
        foreach (var (name, pick) in new (string, Func<(double Metres, bool Glaciated, bool Arid), bool>)[] { ("all", _ => true), ("glaciated", x => x.Glaciated),
            ("never glaciated", x => !x.Glaciated), ("not arid", x => !x.Arid), ("unglaciated, not arid", x => !x.Glaciated && !x.Arid), ("arid", x => x.Arid) })
        {
            var d = found.Where(pick).Select(x => x.Metres).OrderBy(x => x).ToList();
            if (d.Count == 0) continue;
            string Q(double q) { double v = d[Math.Min(d.Count - 1, (int)(q * (d.Count - 1)))]; return double.IsInfinity(v) ? $"> {maxMetres / 1000:0} km" : $"{v / 1000:0.0} km"; }
            string Within(double m) => $"{100.0 * d.Count(x => x <= m) / d.Count:0}%";
            Console.WriteLine($"  {name,-22} {d.Count,4} spawns: median {Q(.5)}, 75 % {Q(.75)}, 90 % {Q(.9)}; within 1 km {Within(1000)}, 5 km {Within(5000)}, 20 km {Within(20000)}, 50 km {Within(50000)}, 100 km {Within(100000)}");
        }
        return 0;
    }
}
