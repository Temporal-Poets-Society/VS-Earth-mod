using System.Collections.Concurrent;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// Sea floors near the shore and lake floors (EA-0176): the columns Earth builds under the sea within a few kilometres of
/// land, where a player reaches the floor, and under lakes, counted by their deposits. What breaks the floors' rule: under
/// water, a deposit of an event that works only on dry land (river alluvium, loess, wind, slopes, peat, crusts, ash; under
/// the sea also meltwater). Sea and lake come from Earth's terrain (its sea and lake shares), as the game reads them; GLO-90
/// has no sea floor. Ground rules 3 names each deposit's event; rules 1-2 are counted by recipe only.
/// </summary>
static class Floors
{
    /// <summary>Events whose deposits form only on dry land (and in ice lakes: meltwater).</summary>
    static readonly GroundEventKind[] DryLand =
        { GroundEventKind.ColdGround, GroundEventKind.Rivers, GroundEventKind.Wind, GroundEventKind.Ash, GroundEventKind.Slopes, GroundEventKind.Peat, GroundEventKind.Crusts };

    sealed class Tally
    {
        public double Weight;
        public readonly ConcurrentDictionary<string, double> Top = new(), Unit = new(), Main = new(), Broken = new(), Where = new();
        public static void Add(ConcurrentDictionary<string, double> d, string k, double w) => d.AddOrUpdate(k, w, (_, v) => v + w);
    }

    public static int Run(World w, double step, double coastKm)
    {
        var sea = new Tally(); var lake = new Tally();
        var blocks = new List<(int Lat, int Lon)>();
        for (int b = -60; b < 90; b += 10) for (int l = -180; l < 180; l += 10) blocks.Add((b, l));
        object sync = new();
        Parallel.ForEach(blocks, blk =>
        {
            double ws = 0, wl = 0;
            for (double lat = blk.Lat + step / 2; lat < blk.Lat + 10; lat += step)
            for (double lon = blk.Lon + step / 2; lon < blk.Lon + 10; lon += step)
            {
                if (lat > 84 || lat < -56) continue;
                var t = w.Data.SampleTerrain(lat, lon);
                bool isSea = t.Ocean >= 0.999 && t.Lake <= 0.001, isLake = t.Lake >= 0.999;
                if (!isSea && !isLake) continue;
                if (isSea && !LandWithin(w, lat, lon, coastKm)) continue;
                double wgt = Math.Cos(lat * Math.PI / 180);
                var place = w.FloorAt(lat, lon, t.Elev, isLake);
                var p = w.Build(lat, lon, place);
                if (p == null) continue;
                var tally = isSea ? sea : lake;
                if (isSea) ws += wgt; else wl += wgt;
                var s = p.Sample;
                Tally.Add(tally.Top, s.Cover ?? "none", wgt);
                Tally.Add(tally.Unit, s.CoverUnit ?? "none", wgt);
                Tally.Add(tally.Main, p.MainClass(0, 1) ?? "none", wgt);
                if (!s.Rules3) continue;
                var seen = new HashSet<GroundEventKind>();
                for (int k = 0; k < s.Plan.Count; k++)
                {
                    var ev = s.Plan.Deposit(k).Event;
                    if (Array.IndexOf(DryLand, ev) >= 0 || isSea && ev == GroundEventKind.IceRetreat) seen.Add(ev);
                }
                if (seen.Count == 0) continue;
                Tally.Add(tally.Broken, "any", wgt);
                foreach (var ev in seen) Tally.Add(tally.Broken, GroundEvent.NameOf(ev), wgt);
                Tally.Add(tally.Where, $"{Math.Floor(lat / 10) * 10:+00;-00}/{Math.Floor(lon / 10) * 10:+000;-000}", wgt);
            }
            lock (sync) { sea.Weight += ws; lake.Weight += wl; }
        });
        Report($"sea floor within {coastKm:0.#} km of land", sea);
        Report("lake floors", lake);
        return 0;
    }

    /// <summary>Land (neither sea nor lake for most of the cells) at half the distance or the whole, in eight directions.</summary>
    static bool LandWithin(World w, double lat, double lon, double km)
    {
        double cosL = Math.Max(0.05, Math.Cos(lat * Math.PI / 180));
        foreach (double r in new[] { km / 2, km })
            for (int d = 0; d < 8; d++)
            {
                double a = d * Math.PI / 4, dlat = r * Math.Cos(a) / 111.32, dlon = r * Math.Sin(a) / (111.32 * cosL);
                var t = w.Data.SampleTerrain(lat + dlat, lon + dlon);
                if (t.Ocean <= 0.5 && t.Lake <= 0.5) return true;
            }
        return false;
    }

    static void Report(string what, Tally t)
    {
        Console.WriteLine($"{what}: {t.Weight:0} (cos-weighted points)");
        if (t.Weight <= 0) return;
        void Shares(string name, ConcurrentDictionary<string, double> d, int n)
        {
            Console.WriteLine($"  {name}:");
            foreach (var kv in d.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(n))
                Console.WriteLine($"    {kv.Key,-22} {100 * kv.Value / t.Weight,5:0.0} %");
        }
        Shares("top deposit (rules 3) or recipe", t.Top, 12);
        Shares("main class of the top metre", t.Main, 8);
        Shares("GUM unit read", t.Unit, 8);
        if (t.Broken.IsEmpty) { Console.WriteLine("  dry-land deposits under water: none"); return; }
        Console.WriteLine($"  dry-land deposits under water: {100 * t.Broken["any"] / t.Weight:0.0} %");
        foreach (var kv in t.Broken.Where(x => x.Key != "any").OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal))
            Console.WriteLine($"    {kv.Key,-22} {100 * kv.Value / t.Weight,5:0.0} %");
        Console.WriteLine("    most in: " + string.Join(", ", t.Where.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(6)
            .Select(x => $"{x.Key} {100 * x.Value / t.Weight:0.0} %")));
    }
}
