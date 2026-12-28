using EarthMap.Core;

/// <summary>EA-0123: the deep cuts of canals dug after 1318 are filled from the ground beside them, and nothing else changes.</summary>
static class CanalCutChecks
{
    public static void Run(string store, Action<bool, string> check)
    {
        var cuts = CanalCuts.Load();
        check(cuts.Stations.Select(s => s.Cut).Distinct().Count() == 6 && cuts.Stations.All(s => s.Left > -5 && s.Left < 300 && s.Right > -5 && s.Right < 300), "canal cuts: six cuts with ground on both sides");
        // a straight north-south cut: the left rim (west, going north) 60 m, the right 80 m
        var one = new CanalCuts(new[] { new CanalCuts.Station("a", 0.2, 0.5, 60, 80), new CanalCuts.Station("a", 0.8, 0.5, 60, 80), new CanalCuts.Station("b", 0.8, 0.9, 5, 5) });
        double east = 100 / 111320.0;
        check(Math.Abs(one.FillAt(.5, .5) - 70) < 1e-9 && Math.Abs(one.FillAt(.5, .5 + east) - (70 + 10 * 100 / 150.0)) < .01 && Math.Abs(one.FillAt(.5, .5 - east) - (70 - 10 * 100 / 150.0)) < .01,
            "canal cuts: the straight line between the two sides, the left one to the left");
        check(double.IsNaN(one.FillAt(.5, .5 + 2 * east)) && double.IsNaN(one.FillAt(.8, .7)) && double.IsNaN(one.FillAt(.9, .5)), "canal cuts: nothing past the sides, between two cuts or past an end");
        var tile = new DemTiles.Tile { LatS = 0, LonW = 0, Cols = 1200, Rows = 1200, Heights = new short[1200 * 1200] };
        Array.Fill(tile.Heights, (short)75);
        for (int r = 0; r < 1200; r++) for (int c = 599; c <= 601; c++) tile.Heights[r * 1200 + c] = 3;
        int raised = one.ApplyTo(tile);
        check(tile.Heights[600 * 1200 + 600] == 70 && tile.Heights[600 * 1200 + 599] == 64 && tile.Heights[600 * 1200 + 601] == 76 && tile.Heights[600 * 1200 + 602] == 75 && tile.Heights[100 * 1200 + 600] == 3 && raised > 2000,
            $"canal cuts: a tile's trench is filled, higher ground and the canal past the cut stay ({raised} cells)");
        foreach (var (name, latS, lonW, lat, lon) in new[] { ("Corinth", 37, 22, 37.9335, 22.9856), ("the Danube-Black Sea Canal", 44, 28, 44.1560, 28.4240), ("the Albert Canal", 50, 5, 50.8170, 5.6580) })
        {
            string file = store == null ? null : Path.Combine(store, DemTiles.ShortName(latS, lonW) + ".egl");
            if (!File.Exists(file)) { Console.WriteLine("  canal cuts: no " + DemTiles.ShortName(latS, lonW) + " in the store, " + name + " not looked at"); continue; }
            var t = DemTiles.Decode(File.ReadAllBytes(file));
            var was = (short[])t.Heights.Clone();
            int n = cuts.ApplyTo(t), lowered = 0, deepest = 0;
            for (int i = 0; i < was.Length; i++) { if (t.Heights[i] < was[i]) lowered++; deepest = Math.Max(deepest, t.Heights[i] - was[i]); }
            int k = (int)Math.Round((latS + 1 - lat) * t.Rows) * t.Cols + (int)Math.Round((lon - lonW) * t.Cols);
            Console.WriteLine($"  {name}: {n} cells raised, by {deepest} m at most; the middle {was[k]} m before, {t.Heights[k]} m now");
            check(lowered == 0 && n > 100 && n < 3000 && deepest >= 40 && t.Heights[k] - was[k] >= 20, $"canal cuts: {name} is filled");
        }
    }
}
