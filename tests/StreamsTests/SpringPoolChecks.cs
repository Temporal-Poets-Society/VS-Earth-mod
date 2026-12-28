using EarthMap.Core;
using Pool = EarthMap.Core.SpringPool;

/// <summary>(EA-0454, geothermal rules 6) Where a hot spring's pool goes, on made-up ground: sea level 110, a world 384 high.</summary>
static class SpringPoolChecks
{
    public static void Run(Action<bool, string> check)
    {
        const int Sea = 110, World = 384;
        static bool Anywhere(Pool p) => true;
        Pool? On(Func<int, int, int?> ground, Func<Pool, bool> free = null) => SpringPools.Place(5, 7, ground, Sea, World, free ?? Anywhere);
        void Is(Pool? got, Pool? want, string what) => check(got == want, $"{what}: {got?.ToString() ?? "no pool"}, not {want?.ToString() ?? "no pool"}");
        Pool wide = new(5, 7, 8), small = new(5, 7, 4);

        Is(On((x, z) => 150), wide, "level ground takes the wide pool at the spring");
        // vanilla refuses 4 blocks of relief: 15 columns of a slope of 1 in 5 differ by 3 at most, of 1 in 3 by more, 7 of 1 in 3 by 2 or 3
        Is(On((x, z) => 150 + (int)Math.Floor((x - 5 + 7) / 5.0)), wide, "a slope of 1 in 5 takes the wide pool");
        Is(On((x, z) => 150 + (int)Math.Floor(x / 3.0)), small, "a slope of 1 in 3 takes the small pool at the spring");
        Is(On((x, z) => 150 + 2 * x), null, "a slope of 2 in 1 takes none");
        // a level shelf 9 blocks wide whose middle is 10 blocks east, and another 12 blocks west
        Is(On((x, z) => x is >= 11 and <= 19 ? 170 : x is >= -11 and <= -3 ? 130 : 200 + 5 * x), new Pool(14, 7, 4), "the small pool goes to the nearer shelf");
        Is(On((x, z) => x is >= 24 and <= 40 ? 170 : 200 + 5 * x), null, "a shelf farther than 16 blocks is out of reach");
        // water, the sea's level and the top of the world, as vanilla has them
        Is(On((x, z) => x == 5 && z == 7 ? null : 150), new Pool(5, 3, 4), "no pool over water: the small one stands beside it");
        Is(On((x, z) => Sea), null, "no pool at sea level");
        Is(On((x, z) => Sea + 1), wide, "a pool one block above sea level");
        Is(On((x, z) => (int)(World * .88f)), wide, "a pool at 88 % of the world's height");
        Is(On((x, z) => (int)(World * .88f) + 1), null, "none above it");
        // roads and other pools
        Is(On((x, z) => 150, p => p.Radius < 8), small, "a road beside the spring leaves room for the small pool");
        Is(On((x, z) => 150, p => false), null, "none where nothing is free");
        var other = new Pool(5, 20, 8);
        var beside = On((x, z) => 150, p => !p.Overlaps(other));
        check(beside is { Radius: 4 } b && b.Z + b.Radius <= other.Z - other.Radius, $"the small pool stands clear of another pool ({beside})");
        check(new Pool(0, 0, 8).Overlaps(new Pool(15, 0, 8)) && !new Pool(0, 0, 8).Overlaps(new Pool(16, 0, 8)) && !new Pool(0, 0, 8).Overlaps(new Pool(12, 0, 4)), "wide pools stand 16 blocks apart, a wide and a small one 12");
        // whatever it says, vanilla's own test agrees: rough ground, every pool given takes its place
        int pools = 0, bad = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            int? Rough(int x, int z) { double h = 128 + 14 * Math.Sin((x + seed * 7) * .13) + 11 * Math.Cos((z - seed * 3) * .17); return h < 112 && (x + z) % 5 == 0 ? null : (int)h; }
            if (On(Rough) is not { } p) continue;
            pools++;
            var under = (from x in Enumerable.Range(p.X - 8, 17) from z in Enumerable.Range(p.Z - 8, 17) where (x - p.X) * (x - p.X) + (z - p.Z) * (z - p.Z) < p.Radius * p.Radius select Rough(x, z)).ToArray();
            if (under.Any(h => h == null) || under.Max() - under.Min() >= 4 || under.Min() <= Sea || Math.Max(Math.Abs(p.X - 5), Math.Abs(p.Z - 7)) > 16) bad++;
        }
        check(pools > 100 && bad == 0, $"every pool stands where vanilla makes one ({bad} of {pools} don't)");
    }
}
