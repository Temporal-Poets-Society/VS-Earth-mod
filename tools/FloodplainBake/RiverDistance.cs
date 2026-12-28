using System.IO.Compression;
using System.Text;
using EarthMap.Core;

namespace FloodplainBake;

/// <summary>How far from the seeded rivers an outline (FloodReach's file) lies.</summary>
static class RiverDistance
{
    const double StepKm = 10, FarKm = 40;

    /// <summary>The cells of an outline.</summary>
    public static List<(int Row, int Col)> Cells(byte[] file)
    {
        const int Side = FloodplainGrid.Block;
        var reach = FloodReach.Read(file);
        var keys = new byte[4 * BitConverter.ToInt32(file, 4)];
        using (var z = new DeflateStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress)) z.ReadExactly(keys);
        var cells = new List<(int, int)>();
        for (int n = 0; n < keys.Length; n += 4)
        {
            int key = BitConverter.ToInt32(keys, n), row = key / FloodplainGrid.BlockCols * Side, col = key % FloodplainGrid.BlockCols * Side;
            for (int i = 0; i < Side * Side; i++) if (reach.Cell(row + i / Side, col + i % Side)) cells.Add((row + i / Side, col + i % Side));
        }
        return cells;
    }

    static double Lat(int row) => 90 - (row + .5) / FloodplainGrid.CellsPerDegree;
    static double Lon(int col) => -180 + (col + .5) / FloodplainGrid.CellsPerDegree;
    static double Km2(int row) => Math.Pow(111.32 / FloodplainGrid.CellsPerDegree, 2) * Math.Cos(Lat(row) * Math.PI / 180);

    public static string Report(FloodBake bake, List<(int Row, int Col)> cells)
    {
        var km = new double[cells.Count];
        Parallel.For(0, km.Length, i => km[i] = bake.KmToRiver(Lat(cells[i].Row), Lon(cells[i].Col)));
        var steps = new SortedDictionary<int, double>();
        var far = new Dictionary<(int Row, int Col), double>();
        for (int i = 0; i < km.Length; i++)
        {
            int step = (int)Math.Min(km[i] / StepKm, 20);
            steps[step] = steps.GetValueOrDefault(step) + Km2(cells[i].Row);
            if (km[i] > FarKm) far[cells[i]] = km[i];
        }
        double all = steps.Values.Sum(), beyond = all;
        var text = new StringBuilder("distance to the nearest seeded river (km from, km², % of the map from here on):\n");
        foreach (var (step, km2) in steps) { text.Append($"  {step * StepKm,4:0} {km2,9:0} {100 * beyond / all,7:0.00}\n"); beyond -= km2; }
        var areas = new List<(double Km2, double Lat, double Lon, double Most, double MostLat, double MostLon)>();
        while (far.Count > 0)
        {
            var open = new Stack<(int Row, int Col)>();
            open.Push(far.Keys.First());
            double km2 = 0, lat = 0, lon = 0, most = 0;
            (int Row, int Col) at = default;
            while (open.TryPop(out var c))
            {
                if (!far.Remove(c, out double d)) continue;
                double a = Km2(c.Row);
                km2 += a; lat += a * Lat(c.Row); lon += a * Lon(c.Col);
                if (d > most) { most = d; at = c; }
                for (int k = 0; k < 9; k++) open.Push((c.Row + k / 3 - 1, c.Col + k % 3 - 1));
            }
            areas.Add((km2, lat / km2, lon / km2, most, Lat(at.Row), Lon(at.Col)));
        }
        text.Append($"areas over {FarKm} km from a river: {areas.Count}, {areas.Sum(a => a.Km2):0} km²; the largest (km², middle, farthest km and where):\n");
        foreach (var a in areas.OrderByDescending(a => a.Km2).Take(25)) text.Append($"  {a.Km2,8:0}  {a.Lat,6:0.00} N {a.Lon,7:0.00} E  {Math.Min(a.Most, 999),5:0} km at {a.MostLat,6:0.00} N {a.MostLon,7:0.00} E\n");
        return text.ToString();
    }
}
