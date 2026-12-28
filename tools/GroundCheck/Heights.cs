using System.Text;

namespace GroundCheck;

/// <summary>
/// GLO-90 heights from the store on a latitude/longitude grid (cell centres), for bakes that need the terrain the game
/// reads (tools/ground/bake_shoreline.py). Worked square by square, so each GLO-90 tile is decoded once.
/// </summary>
static class Heights
{
    public static int Run(World w, string outPath, double west, double south, double east, double north, double step)
    {
        int nx = (int)Math.Round((east - west) / step), ny = (int)Math.Round((north - south) / step);
        if (nx <= 0 || ny <= 0 || (long)nx * ny > 400_000_000) { Console.Error.WriteLine("heights: bad grid"); return 2; }
        var grid = new short[(long)nx * ny];
        Array.Fill(grid, short.MinValue);
        var squares = new List<(int Lat, int Lon)>();
        for (int la = (int)Math.Floor(south); la < north; la++)
            for (int lo = (int)Math.Floor(west); lo < east; lo++) squares.Add((la, lo));
        int done = 0;
        Parallel.ForEach(squares, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, sq =>
        {
            int i0 = Math.Max(0, (int)Math.Floor((sq.Lon - west) / step)), i1 = Math.Min(nx, (int)Math.Ceiling((sq.Lon + 1 - west) / step));
            int j0 = Math.Max(0, (int)Math.Floor((north - sq.Lat - 1) / step)), j1 = Math.Min(ny, (int)Math.Ceiling((north - sq.Lat) / step));
            for (int j = j0; j < j1; j++)
            {
                double lat = north - (j + .5) * step;
                if (lat < sq.Lat || lat >= sq.Lat + 1) continue;
                for (int i = i0; i < i1; i++)
                {
                    double lon = west + (i + .5) * step;
                    if (lon < sq.Lon || lon >= sq.Lon + 1) continue;
                    double e = w.Elev(lat, lon);
                    if (!double.IsNaN(e)) grid[(long)j * nx + i] = (short)Math.Clamp(Math.Round(e), -32767, 32767);
                }
            }
            int d = Interlocked.Increment(ref done);
            if (d % 50 == 0) Console.WriteLine($"  {d} of {squares.Count} squares");
        });
        using var f = new BinaryWriter(File.Create(outPath));
        f.Write(Encoding.ASCII.GetBytes("EHGT"));
        f.Write(west); f.Write(north); f.Write(step); f.Write(nx); f.Write(ny);
        var bytes = new byte[grid.Length * 2];
        Buffer.BlockCopy(grid, 0, bytes, 0, bytes.Length);
        f.Write(bytes);
        Console.WriteLine($"heights: {nx} x {ny} cells of {step}° from {west}, {north} written to {outPath}");
        return 0;
    }
}
