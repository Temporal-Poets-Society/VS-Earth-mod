// What the game reads of Earth's land on a 0.1 degree grid, for tools/bake_ranges.py: RangeGrid <earthdata folder> <output folder> <repo>.
// The climate is the game's own (ClimateSampler, the weather's monthly normals), at sea level, so that limits measured here
// hold at a block as PlaceClimate reads them there.
using EarthMap.Core;
string root = args[0], outp = args[1], rep = args[2];
const double Step = .1;
var data = EarthData.LoadFromFolder(root, true);
data.SetClimateFix(true); data.SetFineTemperature(true); data.SetPaleo1318(true); data.SetFineRain(true); data.SetPenmanAridity(true);
data.SetSummits(true); data.SetGlaciers(true); data.SetLakeOverlay(true); data.SetShoreOverlay(true);
foreach (var (what, error) in new[] { ("fine temperature", data.FineTemperatureError), ("1318", data.Paleo1318Error), ("fine rain", data.FineRainError), ("aridity", data.PenmanError), ("weather", data.WeatherError) })
    if (error != null) { Console.Error.WriteLine(what + ": " + error); return 1; }
var regs = BotanicalRegions.Shared(File.ReadAllText(Path.Combine(rep, "assets/earth/config/treeregions.json")));
int cols = (int)Math.Round(360 / Step), rows = (int)Math.Round(180 / Step);
// "near": the cell holds some land at one of 25 points, where its middle is sea (small islands, coasts); its region is that land's
var names = new[] { "land", "near", "elevation", "mean", "rain", "cold", "warm", "aridity", "summerrain", "region" };
var f = names.ToDictionary(n => n, _ => new float[rows * cols]);
Parallel.For(0, rows, r =>
{
    double lat = 90 - (r + .5) * Step;
    for (int c = 0; c < cols; c++)
    {
        double lon = -180 + (c + .5) * Step; int i = r * cols + c;
        var t = data.SampleTerrain(lat, lon);
        // 0 sea, 1 land, 2 lake, 3 ice, 4 salt lake
        int land = t.Ocean >= .5 ? 0 : t.Lake >= .5 ? (t.SaltLake ? 4 : 2) : t.Ice > 30 ? 3 : 1;
        f["land"][i] = land; f["elevation"][i] = land == 0 ? 0 : (float)data.ElevBilinear(lat, lon);
        double rlat = lat, rlon = lon; bool near = land != 0;
        for (int k = 0; !near && k < 25; k++)
        {
            double y = lat + (k / 5 - 2) * Step / 5, x = lon + (k % 5 - 2) * Step / 5;
            if (data.SampleTerrain(y, x).Ocean < .5) { near = true; rlat = y; rlon = x; }
        }
        f["near"][i] = near ? 1 : 0;
        f["region"][i] = near ? regs.FindLand(rlat, rlon) : -1;
        var cs = data.SampleClimate(lat, lon);
        FireRegime.Summer(data.Weather, lat, lon, 0, out _, out double summer);
        f["mean"][i] = (float)cs.TMean; f["rain"][i] = (float)cs.Rain; f["cold"][i] = (float)cs.TCold; f["warm"][i] = (float)cs.TWarm; f["aridity"][i] = (float)cs.Aridity; f["summerrain"][i] = (float)summer;
    }
});
Directory.CreateDirectory(outp);
foreach (var n in names) { var b = new byte[rows * cols * 4]; Buffer.BlockCopy(f[n], 0, b, 0, b.Length); File.WriteAllBytes(Path.Combine(outp, n + ".f32"), b); }
File.WriteAllLines(Path.Combine(outp, "regions.txt"), Enumerable.Range(0, regs.Count).Select(i => regs.Code(i) + "\t" + regs.Name(i)));
Console.WriteLine($"{rows} x {cols} written");
return 0;