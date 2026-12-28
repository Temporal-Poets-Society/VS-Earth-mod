using System.Collections.Concurrent;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// Rules that must hold everywhere (plan section 6.6), counted over a world sample of dry land without relief (the
/// relief needs GLO-90 at every point; the reference and places modes have it), and the land's shares by class, recipe and
/// topsoil. Each rule names what breaks it; today's rules are measured, not judged.
/// </summary>
static class Invariants
{
    sealed class Tally
    {
        public double Land, Topsoiled;
        public readonly ConcurrentDictionary<string, double> Main = new(), Recipe = new(), Fertility = new();
        public readonly ConcurrentDictionary<string, double> Broken = new();
        public readonly ConcurrentDictionary<string, ConcurrentDictionary<string, double>> Where = new();
        public void Add(ConcurrentDictionary<string, double> d, string k, double w) => d.AddOrUpdate(k, w, (_, v) => v + w);
        public void Break(string rule, double lat, double lon, double w)
        {
            Add(Broken, rule, w);
            string cell = $"{Math.Floor(lat / 10) * 10:+00;-00}/{Math.Floor(lon / 10) * 10:+000;-000}";
            Add(Where.GetOrAdd(rule, _ => new()), cell, w);
        }
    }

    static readonly object sync = new();

    public static int Run(World w, double step)
    {
        var t = new Tally();
        // 10° blocks, as the ground tiles are cut, so each block's tiles are unpacked once
        var blocks = new List<(int Lat, int Lon)>();
        for (int b = -60; b < 90; b += 10) for (int l = -180; l < 180; l += 10) blocks.Add((b, l));
        Parallel.ForEach(blocks, blk =>
        {
            double land = 0, top = 0;
            for (double lat = blk.Lat + step / 2; lat < blk.Lat + 10; lat += step)
            for (double lon = blk.Lon + step / 2; lon < blk.Lon + 10; lon += step)
            {
                if (lat > 84 || lat < -56) continue;
                double wgt = Math.Cos(lat * Math.PI / 180);
                var place = w.PlaceAt(lat, lon, false);
                var p = w.Build(lat, lon, place);
                if (p == null) continue;
                land += wgt;
                var s = p.Sample;
                string main = p.MainClass(0, 1, Classes.Topsoil) ?? "topsoil only";
                t.Add(t.Main, main, wgt);
                t.Add(t.Recipe, s.Cover ?? "none", wgt);
                string fert = p.Fertility >= 0 ? GroundSoils.Fertility[p.Fertility] : "none";
                t.Add(t.Fertility, fert, wgt);
                if (p.Fertility >= 0) top += wgt;
                string ice = Landscape.Ice(w, lat, lon);
                var cs = w.Data.SampleClimate(lat, lon);
                double tmean = place.HasTemperature ? place.TMean : double.NaN;
                if (ice == "never" && p.HasWithin(Classes.Till, 1e9)) t.Break("till outside the ice limits", lat, lon, wgt);
                if (ice != "never" && (p.HasWithin(Classes.Laterite, 1e9) || p.Layers.Any(l => l.Material is "saprolite" or "saprolite-mafic")))
                    t.Break("deep tropical weathering under ice-age ice", lat, lon, wgt);
                if (RecipeCover.WindSand(s.Cover) && p.Fertility >= 0) t.Break("topsoil on wind sand", lat, lon, wgt);
                if (place.Arid && p.HasWithin(Classes.Peat, 1e9)) t.Break("peat on arid land", lat, lon, wgt);
                if (!place.Arid && !double.IsNaN(tmean) && (p.HasWithin(Classes.Salt, 2) || p.HasWithin(Classes.Gypsum, 2)))
                    t.Break("salt or gypsum crust on land that is not arid", lat, lon, wgt);
                if (!double.IsNaN(tmean) && tmean > 2 && p.Layers.Any(l => l.Material != null && l.Material.StartsWith("permafrost", StringComparison.Ordinal)))
                    t.Break("frozen ground with a yearly mean above +2 °C", lat, lon, wgt);
                if (p.Fertility >= 0 && place.Arid && !place.Floodplain) t.Break("topsoil on arid land outside a river's flood", lat, lon, wgt);
            }
            lock (sync) { t.Land += land; t.Topsoiled += top; }
        });

        Console.WriteLine($"\nLand sampled every {step}° (area-weighted), dry land, no relief: {t.Land:0} units");
        Console.WriteLine("\nRules that must hold (share of land breaking each; where most):");
        foreach (var rule in new[] { "till outside the ice limits", "deep tropical weathering under ice-age ice", "topsoil on wind sand",
                     "peat on arid land", "salt or gypsum crust on land that is not arid", "frozen ground with a yearly mean above +2 °C",
                     "topsoil on arid land outside a river's flood" })
        {
            double b = t.Broken.GetValueOrDefault(rule);
            string where = t.Where.TryGetValue(rule, out var d) ? string.Join(", ", d.OrderByDescending(x => x.Value).Take(5).Select(x => $"{x.Key} {100 * x.Value / Math.Max(1e-9, b):0}%")) : "";
            Console.WriteLine($"  {rule,-48} {100 * b / t.Land,6:0.00} %   {where}");
        }
        void Shares(string title, ConcurrentDictionary<string, double> d, double total)
        {
            Console.WriteLine($"\n{title}:");
            foreach (var kv in d.OrderByDescending(x => x.Value)) if (100 * kv.Value / total >= 0.05) Console.WriteLine($"  {kv.Key,-20} {100 * kv.Value / total,6:0.0} %");
        }
        Shares("Main class of the top metre below the topsoil, share of land", t.Main, t.Land);
        Shares("Topsoil, share of land", t.Fertility, t.Land);
        Shares("Cover recipe, share of land", t.Recipe, t.Land);
        Seams(w, step);
        return 0;
    }

    /// <summary>How often two places 0.01° apart get different recipes when a 0.5° cell edge (GUM, GLiM) or a 10° tile edge
    /// lies between them, against when none does: a ratio well above 1 is a seam a player sees.</summary>
    static void Seams(World w, double step)
    {
        var rnd = new Random(1318);
        int[] across = new int[2], acrossDiff = new int[2], inside = new int[2], insideDiff = new int[2];
        // the cover's thickness too: the mean step in metres between the two places of a pair (numbers read across tile edges)
        double[] acrossStep = new double[2], insideStep = new double[2];
        int[] acrossN = new int[2], insideN = new int[2];
        string Recipe(double lat, double lon) => w.Model.At(lat, lon, w.PlaceAt(lat, lon, false)).Cover;
        double Cover(double lat, double lon) => w.Model.At(lat, lon, w.PlaceAt(lat, lon, false)).QuaternaryMetres;
        void Step(double[] steps, int[] n, int scale, double a, double b) { if (double.IsFinite(a) && double.IsFinite(b)) { steps[scale] += Math.Abs(a - b); n[scale]++; } }
        var starts = Enumerable.Range(0, 20000).Select(_ => (Lat: -56 + rnd.NextDouble() * 140, Lon: -180 + rnd.NextDouble() * 360))
            .OrderBy(p => Math.Floor(p.Lat / 10)).ThenBy(p => Math.Floor(p.Lon / 10)).ToList();
        foreach (var (lat, lon) in starts)
        {
            for (int scale = 0; scale < 2; scale++)
            {
                double cell = scale == 0 ? 0.5 : 10;
                // a pair across the nearest cell edge to the east, and a pair inside the cell
                double edge = Math.Ceiling(lon / cell) * cell;
                string a = Recipe(lat, edge - 0.005), b = Recipe(lat, edge + 0.005);
                if (a != null && b != null) { across[scale]++; if (a != b) acrossDiff[scale]++; }
                double mid = Math.Floor(lon / cell) * cell + cell / 2;
                string c = Recipe(lat, mid - 0.005), d = Recipe(lat, mid + 0.005);
                if (c != null && d != null) { inside[scale]++; if (c != d) insideDiff[scale]++; }
                Step(acrossStep, acrossN, scale, Cover(lat, edge - 0.005), Cover(lat, edge + 0.005));
                Step(insideStep, insideN, scale, Cover(lat, mid - 0.005), Cover(lat, mid + 0.005));
            }
        }
        Console.WriteLine("\nSeams: the cover's thickness between places 0.01° apart (mean step)");
        for (int scale = 0; scale < 2; scale++)
            Console.WriteLine($"  across a {(scale == 0 ? "0.5° cell" : "10° tile")} edge {acrossStep[scale] / Math.Max(1, acrossN[scale]):0.00} m of {acrossN[scale]} pairs, inside {insideStep[scale] / Math.Max(1, insideN[scale]):0.00} m of {insideN[scale]}");
        Console.WriteLine("\nSeams: recipe changes between places 0.01° apart");
        for (int scale = 0; scale < 2; scale++)
        {
            double pa = (double)acrossDiff[scale] / Math.Max(1, across[scale]), pi = (double)insideDiff[scale] / Math.Max(1, inside[scale]);
            Console.WriteLine($"  across a {(scale == 0 ? "0.5° cell" : "10° tile")} edge {100 * pa:0.0} % of {across[scale]} pairs, inside {100 * pi:0.0} % of {inside[scale]}: ratio {pa / Math.Max(1e-9, pi):0.0}");
        }
    }
}
