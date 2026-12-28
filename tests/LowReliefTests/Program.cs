using EarthMap.Core;

// EA-0427, src/LowRelief: the low-relief rule on made-up GLO-90 tiles (no data needed). usage: LowReliefTests <repo root>
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

string root = args.Length > 0 ? args[0] : ".";
string work = Path.Combine(Path.GetTempPath(), "earth-lowrelief-" + Environment.ProcessId);
Directory.CreateDirectory(work);
try
{
    var rule = new LowRelief(35, 6, false);
    // Four tiles on each side of 25 N 25 E (the Egyptian desert) and of 50 N 25 E, where GLO-90 thins its columns from 1200 to 800.
    FineElevation Land(string name, int north, Func<double, double, double> height)
    {
        string folder = Path.Combine(work, name); Directory.CreateDirectory(folder);
        foreach (int latS in new[] { north - 1, north }) foreach (int lonW in new[] { 24, 25 })
        {
            int rows = DemTiles.Glo90Rows, cols = DemTiles.Glo90Cols(latS);
            var t = new DemTiles.Tile { LatS = latS, LonW = lonW, Rows = rows, Cols = cols, Heights = new short[rows * cols] };
            for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
                t.Heights[r * cols + c] = (short)Math.Round(height((latS + 1 - r / (double)rows) * Geo.MetresPerDegree,
                    (lonW + c / (double)cols) * Geo.MetresPerDegree * Math.Cos(north * Math.PI / 180)));
            t.Min = t.Heights.Min(); t.Max = t.Heights.Max();
            File.WriteAllBytes(Path.Combine(folder, DemTiles.ShortName(latS, lonW) + FineElevation.FileExtension), DemTiles.Encode(t));
        }
        var fine = new FineElevation(folder, File.ReadAllBytes(Path.Combine(root, "data", "glo90-tiles.bin"))) { ReadOnly = true };
        fine.SetFallback(Array.Empty<int>());
        return fine;
    }
    // the lift over 4 km round the corner, every 10 m or so: its least, its most and the biggest change from one point to the next
    (double Least, double Most, double Jump) Around(FineElevation fine, double north)
    {
        double least = double.MaxValue, most = double.MinValue, jump = 0;
        const double step = 1e-4; const int half = 200;
        var above = new double[2 * half + 1];
        for (int j = -half; j <= half; j++)
        {
            double left = double.NaN;
            for (int i = -half; i <= half; i++)
            {
                double v = rule.Lift(fine, north + j * step, 25 + i * step);
                least = Math.Min(least, v); most = Math.Max(most, v);
                if (i > -half) jump = Math.Max(jump, Math.Abs(v - left));
                if (j > -half) jump = Math.Max(jump, Math.Abs(v - above[i + half]));
                left = v; above[i + half] = v;
            }
        }
        return (least, most, jump);
    }
    double Dunes(double y, double x) => 300 + 10 * Math.Sin(2 * Math.PI * x / 1500) * Math.Cos(2 * Math.PI * y / 2500);
    // 71 N: GLO-90's 400 columns; 50 N: its 800, which 12-point cells do not divide (Codex's review, EA-0427)
    foreach (int north in new[] { 25, 50, 71 })
    {
        var random = new Random(1);
        var flat = Around(Land("flat" + north, north, (_, _) => 300), north);
        Check(flat.Most == 0, $"{north} N: a flat plain stays as it is");
        var noise = Around(Land("noise" + north, north, (_, _) => 300 + 2 * (random.NextDouble() + random.NextDouble() - 1)), north);
        Check(noise.Most == 0, $"{north} N: the data's noise (0.8 m) is not raised ({noise.Most:0.00} m)");
        random = new Random(2);
        var trees = Around(Land("trees" + north, north, (_, _) => 300 + 12 * (random.NextDouble() + random.NextDouble() - 1)), north);
        Check(trees.Most == 0, $"{north} N: relief that is all point to point (5 m, tree tops) is not raised ({trees.Most:0.00} m)");
        var slope = Around(Land("slope" + north, north, (y, _) => 300 + 0.1 * (y - (north - 1) * Geo.MetresPerDegree)), north);
        Check(slope.Most < 0.1, $"{north} N: an even slope of 10 % is no local relief ({slope.Most:0.00} m)");
        // with GLO-90's noise: a ramp in whole metres alone steps about 8.9 m a point at 50 N, and its rounding beats with the 16-point cells
        random = new Random(3);
        var east = Land("east" + north, north, (_, x) => 300 + 0.1 * (x - 24 * Geo.MetresPerDegree * Math.Cos(north * Math.PI / 180))
            + 2 * (random.NextDouble() + random.NextDouble() - 1));
        var eastLift = Around(east, north);
        Check(eastLift.Most < 0.1, $"{north} N: an even slope of 10 % to the east is no local relief ({eastLift.Most:0.00} m)");
        double off = 0;
        for (int k = -100; k <= 100; k++)
            off = LocalRelief.TryAt(east, north + 0.01, 25 + k * 1e-3, out var at) ? Math.Max(off, Math.Abs(at.Mean - at.Smooth)) : double.NaN;
        // the noise moves the smooth height by about 1 m at most; cells out of place by 8 points were 35 to 68 m off
        Check(off < 2.5, $"{north} N: on it the cells' mean is the height itself, on both sides of the tile edge ({off:0.00} m)");
        var dunes = Around(Land("dunes" + north, north, Dunes), north);
        Check(dunes.Most is > 20 and < 60, $"{north} N: dunes 20 m high are raised ({dunes.Most:0.0} m at their tops)");
        Check(dunes.Least is >= 0 and < 6, $"{north} N: the low ground between them hardly ({dunes.Least:0.0} m)");
        Check(dunes.Jump < 3, $"{north} N: no jump at the tile edges or the column band ({dunes.Jump:0.00} m in 11 m)");
    }
    Check(rule.Raise(250, 5) == 0 && rule.Raise(20, 1) < rule.Raise(5, 0.5), "mountains get nothing, low relief more than high");
    // a listed peak of 500 m in raised land: its own top, land below it, land above it, and from 2 km on
    bool under = true;
    for (int land = 300; land <= 500; land += 5) for (int away = 0; away <= 1000; away += 100) under &= land + LowRelief.UnderPeak(60, land, 500, away) <= 500;
    Check(LowRelief.UnderPeak(60, 500, 500, 0) == 0 && under, "a listed peak keeps its height, and no land within 1 km of it is raised above it");
    Check(LowRelief.UnderPeak(60, 520, 500, 0) == 0 && LowRelief.UnderPeak(60, 520, 500, 2000) == 60 && LowRelief.UnderPeak(60, 520, 500, 1500) == 30, "the limit fades out between 1 and 2 km");
    Check(LowRelief.Dryness(0.1) == 1 && LowRelief.Dryness(0.6) == 0, "whole in arid land, none in moist land");
}
finally { Directory.Delete(work, true); }
Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILED");
return failures == 0 ? 0 : 1;
