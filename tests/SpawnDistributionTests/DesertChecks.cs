using System.Globalization;
using EarthMap.Core;

/// <summary>
/// (EA-0362) A random start has enough water for plants: named deserts are refused and dry land that carries plants is
/// kept (SpawnSearch.EnoughWater), the five fallback anchors are no deserts, and no random start of 1000 seeds in each
/// climate is one. Returns the number of failures.
/// </summary>
static class DesertChecks
{
    const int Seeds = 1000;

    static readonly (string Name, double Lat, double Lon, bool Start)[] Places =
    {
        ("Ustyurt (the start EA-0362 reports)", 42.93, 57.10, false), ("Karakum", 39, 60, false), ("Gobi", 43, 105, false),
        ("Taklamakan", 39, 83, false), ("Sahara", 23, 10, false), ("Egypt, the Western Desert", 25, 30.5, false),
        ("Luxor, on the Nile", 25.7, 32.65, false), ("Arabia, near Riyadh", 24, 47, false), ("Namib", -24, 15.5, false),
        ("Atacama", -23.5, -69.5, false), ("central Australia, Uluru", -25.3, 131, false), ("Alice Springs", -23.7, 133.87, false),
        ("Death Valley", 36.5, -116.9, false), ("Balkhash, the south shore", 45, 75, false),
        ("Kazakh steppe", 51, 69.5, true), ("lower Volga steppe", 48, 46, true), ("east Mongolian steppe", 46, 111, true),
        ("Sahel, N'Djamena", 12, 15, true), ("Sahel, the upper Senegal", 15, -12, true), ("Kalahari, Kuruman", -28, 24.5, true),
        ("Iowa", 42, -93.5, true), ("Colorado's plains", 40, -104, true), ("Madrid", 40, -3.5, true), ("Murcia", 38, -1.1, true),
        ("Almeria", 37, -2.4, true), ("Zaragoza", 41.6, -.9, true), ("Taymyr tundra", 72, 102, true),
        ("Prudhoe Bay tundra", 70.2, -148.5, true), ("Cambridge Bay tundra", 69.1, -105.1, true), ("Eureka, Ellesmere", 80, -86, true),
    };

    public static int Check(TerrainModel m, int mapX, int mapZ, string root)
    {
        int failed = 0;
        double Aridity(double lat, double lon) => m.Data.SampleClimate(lat, lon).Aridity;
        void Place(string name, double lat, double lon, bool start)
        {
            bool ok = SpawnSearch.EnoughWater(m, lat, lon) == start;
            if (!ok) failed++;
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: aridity index {Aridity(lat, lon):0.000}, {(start ? "a start" : "a desert")}");
        }
        // new worlds read the Penman-Monteith index; without it the checks would measure another one
        if (!m.Data.PenmanAridity) { failed++; Console.WriteLine("FAIL no aridity.bin: " + m.Data.PenmanError); }
        foreach (var p in Places) Place(p.Name, p.Lat, p.Lon, p.Start);
        var anchors = File.ReadAllLines(Path.Combine(root, "data", "spawn-anchors-1.tsv")).Where(l => l.Length > 0 && l[0] != '#').Skip(1).Select(l => l.Split('\t')).ToArray();
        if (anchors.Length != SpawnSearch.ClimateBands.Length) { failed++; Console.WriteLine($"FAIL {anchors.Length} anchors read"); }
        foreach (var a in anchors)
            Place($"{a[0]} anchor, {a[3]}", double.Parse(a[1], CultureInfo.InvariantCulture), double.Parse(a[2], CultureInfo.InvariantCulture), true);

        foreach (var band in SpawnSearch.ClimateBands)
        {
            int deserts = 0, none = 0, centres = 0;
            double driest = double.MaxValue;
            for (int seed = 0; seed < Seeds; seed++)
            {
                if (!SpawnSearch.FindClimatePlace(m, mapX, mapZ, seed, band.climate, out double lat, out double lon, out _)) { none++; continue; }
                double aridity = Aridity(lat, lon);
                driest = Math.Min(driest, aridity);
                if (aridity < SpawnSearch.DriestStart) deserts++;
                // a half-degree cell's own centre: none of its jittered points passed
                if ((lat * 4) % 2 is 1 or -1 && (lon * 4) % 2 is 1 or -1) centres++;
            }
            bool ok = deserts == 0 && none == 0;
            if (!ok) failed++;
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {band.climate}: {Seeds} random starts, {deserts} deserts, {none} not found, {centres} at a cell's centre; the driest has an index of {driest:0.000}");
        }
        return failed;
    }
}
