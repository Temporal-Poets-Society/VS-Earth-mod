using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// The ground rules' peat extent against GLWD v2: on a grid of dry-land places in a region, the share where the column
/// starts in peat, against GLWD v2's share of bog and wooded peatland there (WetlandGrid), by landform and over all. The
/// wells cannot judge peat (they are drilled on dry ground: 280 of 758,000 Swedish wells start in peat), so the extent is
/// checked against the peatland map.
/// </summary>
static class PeatShare
{
    public static int Run(World w, double west, double south, double east, double north, double step)
    {
        if (w.Wetlands == null) { Console.Error.WriteLine("peat: no wetlands.bin"); return 2; }
        var places = new List<(double Lat, double Lon)>();
        for (double la = south + step / 2; la < north; la += step)
            for (double lo = west + step / 2; lo < east; lo += step) places.Add((la, lo));
        var byLandform = new System.Collections.Concurrent.ConcurrentDictionary<string, double[]>();   // places, GLWD share sum, peat
        Parallel.ForEach(places.GroupBy(p => ((int)Math.Floor(p.Lat), (int)Math.Floor(p.Lon))), cell =>
        {
            foreach (var (lat, lon) in cell)
            {
                var place = w.PlaceAt(lat, lon, true);
                if (double.IsNaN(w.Elev(lat, lon))) continue;
                var prof = w.Build(lat, lon, place);
                if (prof == null) continue;
                bool peat = prof.Layers.Count > 0 && prof.Layers[0].Class == Classes.Peat;
                double share = w.Wetlands.PeatlandShare(lat, lon);
                foreach (var key in new[] { "all", Landscape.Landform(w, place) })
                {
                    var a = byLandform.GetOrAdd(key, _ => new double[3]);
                    lock (a) { a[0]++; a[1] += share; a[2] += peat ? 1 : 0; }
                }
            }
        });
        Console.WriteLine($"peat at the top against GLWD's bog and wooded peatland, {west}..{east} E, {south}..{north} N, every {step}°:");
        foreach (var (k, a) in byLandform.OrderByDescending(x => x.Value[0]))
            Console.WriteLine($"  {k,-14} {a[0],7:0} places: GLWD {a[1] / a[0]:P1}, Earth {a[2] / a[0]:P1}");
        return 0;
    }
}
