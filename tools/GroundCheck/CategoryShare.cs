using System.Text;

namespace GroundCheck;

/// <summary>
/// The share of a category of a ground field in each cell of a grid (GroundCheck share), sampled as the game reads the
/// field at a place (warped edges and all), for bakes: ground rules 3's peat thins the soil map's Histosols to GLWD's
/// peatland by the cell's share of rules 2's peat: the field "rules2-peat" (any value) is the share where rules 2 lays
/// peat, Histosols or an organic map unit's peat recipe, on dry land. Writes "ESHR", west, north, step (doubles), columns,
/// rows (ints), then one byte
/// per cell by rows from the north: the share in 250ths, 255 where no sample has the field.
/// </summary>
static class CategoryShare
{
    /// <summary>Dry land of rules 2 for the "rules2-peat" field: the share of a cell where rules 2 lays peat.</summary>
    static readonly EarthMap.Core.GroundPlace rules2Land = new() { Elevation = 100, Surface = EarthMap.Core.GroundSurface.Land, RegionalRock = true, GroundRules = 2 };

    public static int Run(World w, string field, string value, double west, double south, double east, double north, double cell, int side, string outPath)
    {
        int nx = (int)Math.Round((east - west) / cell), ny = (int)Math.Round((north - south) / cell);
        var grid = new byte[(long)nx * ny];
        int rowsDone = 0;
        Parallel.For(0, ny, j =>
        {
            double top = north - j * cell;
            for (int i = 0; i < nx; i++)
            {
                double left = west + i * cell;
                int have = 0, hit = 0;
                for (int a = 0; a < side; a++)
                    for (int b = 0; b < side; b++)
                    {
                        double lat = top - (a + .5) * cell / side, lon = left + (b + .5) * cell / side;
                        if (field == "rules2-peat")
                        {
                            // where rules 2 lays peat: Histosols (the peatland regions, a peat top) or an organic map unit
                            var s = w.Model.At(lat, lon, rules2Land);
                            if (s.Soil == null && s.CoverUnit == null) continue;
                            have++;
                            if (s.Soil == "Histosols" || s.Cover is "peat" or "peat-on-till") hit++;
                            continue;
                        }
                        if (!w.Model.Data.TryCategory(field, lat, lon, w.Model.Seed, out var name, out _)) continue;
                        have++;
                        if (name == value) hit++;
                    }
                grid[(long)j * nx + i] = have == 0 ? (byte)255 : (byte)Math.Round(250.0 * hit / have);
            }
            int d = Interlocked.Increment(ref rowsDone);
            if (d % 200 == 0) Console.WriteLine($"  {d} of {ny} rows");
        });
        using var f = new BinaryWriter(File.Create(outPath));
        f.Write(Encoding.ASCII.GetBytes("ESHR"));
        f.Write(west); f.Write(north); f.Write(cell); f.Write(nx); f.Write(ny);
        f.Write(grid);
        Console.WriteLine($"share of {field} = {value}: {nx} x {ny} cells of {cell}° ({side}x{side} samples each) written to {outPath}");
        return 0;
    }
}
