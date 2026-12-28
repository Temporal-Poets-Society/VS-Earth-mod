using EarthMap.Core;

/// <summary>EA-0188 (flood green rules 3): the flood covers the ground under towns, whose roofs GLO-90 measures, and nothing beside it.</summary>
static class TownFloodChecks
{
    public static void Run(string root, FloodplainGrid grid, Action<bool, string> check)
    {
        FloodplainGrid towns = grid.UnderTowns();
        // GLO-90's height at each place
        foreach (var (name, lat, lon, roofs) in new[] { ("Tanta", 30.80, 31.00, 19.0), ("Mahalla", 30.97, 31.165, 22.0), ("Mansoura", 31.04, 31.38, 13.0), ("Shibin el Kom", 30.554, 31.01, 22.6), ("Hyderabad", 25.39, 68.37, 44.0) })
        {
            check(!grid.Floods(lat, lon, roofs) && towns.Floods(lat, lon, roofs), $"{name}: the ground under the roofs at {roofs} m is in the flood ({grid.Level(lat, lon):0.0} m) by rules 3 alone");
            check(!towns.Floods(lat, lon, grid.Level(lat, lon) + FloodplainGrid.TownHeight + 1), $"{name}: a hill higher than a town stays dry");
        }
        foreach (var (name, lat, lon, height) in new[] { ("Muqattam", 30.02, 31.28, 150.0), ("the hills west of Luxor", 25.74, 32.60, 200.0), ("Wadi Natrun", 30.40, 30.30, 0.0), ("the Suez spot", 30.96, 32.29, 3.0), ("the desert west of Beni Suef", 29.07, 30.2, 100.0) })
            check(!towns.Floods(lat, lon, height), $"{name} stays out of the flood");
        // every cell of the grid: the flood never shrinks, rises by a town's height at most, and grows into gaps, not into the desert
        long cells = 0, gaps = 0, lower = 0, higher = 0, edge = 0, raised = 0;
        foreach (int key in grid.Blocks.Keys)
            for (int i = 0; i < FloodplainGrid.Block * FloodplainGrid.Block; i++)
            {
                int row = key / FloodplainGrid.BlockCols * FloodplainGrid.Block + i / FloodplainGrid.Block, col = key % FloodplainGrid.BlockCols * FloodplainGrid.Block + i % FloodplainGrid.Block;
                double was = grid.CellLevel(row, col), now = towns.CellLevel(row, col);
                if (double.IsNaN(now)) { if (!double.IsNaN(was)) lower++; continue; }
                cells++;
                if (double.IsNaN(was)) { gaps++; continue; }
                if (now < was - .01) lower++;
                if (now > was + FloodplainGrid.TownHeight + .11) higher++;
                if (now > was + .2) raised++;
                // three dry neighbours to one side: the plain's straight edge
                if (now > was + .2 && Enumerable.Range(-1, 3).All(d => double.IsNaN(grid.CellLevel(row - 1, col + d)) && double.IsNaN(grid.CellLevel(row - 2, col + d)) && double.IsNaN(grid.CellLevel(row - 3, col + d)))) edge++;
            }
        Console.WriteLine($"the flood under towns: {cells:N0} cells, {raised:N0} well inside it, {gaps:N0} gaps filled, {edge:N0} at a straight edge raised");
        check(lower == 0 && higher == 0 && gaps < cells / 20 && edge < cells / 1000, $"the flood keeps its outline ({lower} lower, {higher} too high, {gaps} gaps, {edge} at the edge)");

        var reach = FloodReach.Read(File.ReadAllBytes(Path.Combine(root, "assets/earth/config/flood-reach.bin")));
        int differ = 0, filled = 0;
        for (double lat = 30.3; lat < 31.4; lat += .0031)
            for (double lon = 29.6; lon < 32.4; lon += .0043)
            {
                double was = reach.Share(lat, lon), now = reach.UnderTowns().Share(lat, lon);
                if (now < was || now > was && double.IsNaN(towns.Level(lat, lon))) differ++;
                if (now > was) filled++;
            }
        check(differ == 0 && filled > 0, $"the players' part of the grid fills the same gaps ({differ} differ, {filled} filled)");
    }
}
