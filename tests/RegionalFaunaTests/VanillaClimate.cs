using EarthMap.Core;
using System.Globalization;
using System.Text;

/// <summary>
/// The climate of Earth's land inside each vanilla animal's 1318 range (EA-0346), for tools/build-vanilla-fauna.py, which trims
/// it to the entry's "climate" in fauna-vanilla.json. Measured with Earth's own code and data as a new world reads them: every
/// 0.1° of dry, ice-free land in the range (VanillaFaunaRanges.Allows), above no altitude limit of the entry, by area; the
/// yearly mean at the ground and the rain on the game's scale.
///     dotnet run -c Release --project tests/RegionalFaunaTests -- . --vanilla-climate
/// </summary>
static class VanillaClimate
{
    const double Step = .1, TempMin = -40, TempStep = .5, RainStep = 5, IceMetres = 30;

    public static void Write(string root, string output)
    {
        var data = EarthData.LoadFromFolder(root, true);
        data.SetClimateFix(true); data.SetFineTemperature(true); data.SetPaleo1318(true); data.SetFineRain(true); data.SetPenmanAridity(true);
        data.SetSummits(true); data.SetGlaciers(true); data.SetLakeOverlay(true); data.SetShoreOverlay(true);
        foreach (string error in new[] { data.FineTemperatureError, data.Paleo1318Error, data.FineRainError, data.PenmanError })
            if (error != null) throw new Exception("not a new world's climate: " + error);
        var ranges = new VanillaFaunaRanges(File.ReadAllText(Path.Combine(root, "assets/earth/config/fauna-vanilla.json")),
            BotanicalRegions.Shared(File.ReadAllText(Path.Combine(root, "assets/earth/config/treeregions.json"))));
        var keys = ranges.Keys.ToArray();
        int temps = (int)((50 - TempMin) / TempStep), rains = (int)(255 / RainStep) + 1;
        double[][] Table(int n) => keys.Select(_ => new double[n]).ToArray();
        var temp = Table(temps); var rain = Table(rains);
        Parallel.For(0, (int)(180 / Step), () => (Temp: Table(temps), Rain: Table(rains)), (row, _, mine) =>
        {
            double lat = 90 - (row + .5) * Step, area = Math.Cos(lat * Math.PI / 180);
            for (int col = 0; col < (int)(360 / Step); col++)
            {
                double lon = -180 + (col + .5) * Step;
                var t = data.SampleTerrain(lat, lon);
                if (t.Ocean >= .5 || t.Lake >= .5 || t.Ice > IceMetres) continue;
                var climate = data.SampleClimate(lat, lon);
                double lapse = ClimateSampler.Lapse(Math.Max(0, data.ElevBilinear(lat, lon)));
                var place = new AnimalPlace(lat, lon, ranges.RegionAt(lat, lon), climate.TMean - lapse, climate.TWarm - lapse, climate.Rain);
                int ti = Math.Clamp((int)Math.Floor((place.Mean - TempMin) / TempStep), 0, temps - 1), ri = Math.Clamp((int)(place.Rain / RainStep), 0, rains - 1);
                for (int i = 0; i < keys.Length; i++)
                {
                    if (!ranges.Allows(keys[i], place) || RegionRange.TooCold(ranges.MinWarmMonth(keys[i]), place.Warm)) continue;
                    mine.Temp[i][ti] += area; mine.Rain[i][ri] += area;
                }
            }
            return mine;
        }, mine =>
        {
            lock (temp) for (int i = 0; i < keys.Length; i++)
            {
                for (int k = 0; k < temps; k++) temp[i][k] += mine.Temp[i][k];
                for (int k = 0; k < rains; k++) rain[i][k] += mine.Rain[i][k];
            }
        });
        // bins that hold land, in millionths of the range
        string Bins(double[] table) { double all = table.Sum(); return "[" + string.Join(",", table.Select((w, k) => (w, k)).Where(b => b.w > 0).Select(b => $"[{b.k},{Math.Max(1, (int)Math.Round(b.w / all * 1e6))}]")) + "]"; }
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{{\"version\":1,\"tempMin\":{TempMin},\"tempStep\":{TempStep},\"rainStep\":{RainStep},\"made\":\"tests/RegionalFaunaTests --vanilla-climate\",\"entries\":{{\n");
        sb.Append(string.Join(",\n", keys.Select((key, i) => (key, i)).OrderBy(k => k.key, StringComparer.Ordinal)
            .Select(k => $"\"{k.key}\":{{\"temp\":{Bins(temp[k.i])},\"rain\":{Bins(rain[k.i])}}}")));
        File.WriteAllText(output, sb.Append("\n}}\n").ToString());
        Console.WriteLine($"Climate of {keys.Length} vanilla animals' ranges written to {output}.");
    }
}
