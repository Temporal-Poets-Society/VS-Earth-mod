using EarthMap.Core;

// Rule 9 against the maps: does the ground a map calls likely have rock the ore may lie in? The maps and the kinds' hosts are written apart, so
// one can promise what the other does not allow (EA-0441: tin in Bolivia).
static partial class Program
{
    /// <summary>The blocks of one rock profile from the ground down, in a world whose sea level is 110.</summary>
    sealed class ProfileRock : IRockBelow
    {
        const int Deep = 120, SeaLevel = 110;
        readonly bool[][] right = new bool[Files.Kinds.Length][];

        public ProfileRock(RegionalGeologyCatalog catalog, GeologyProfile profile)
        {
            var bounds = new int[BedLayout.MaxBeds]; int beds = ReferenceBeds.Boundaries(profile, 0, catalog.Generation.StrataThicknessPerSeaLevel.Value * SeaLevel, bounds);
            var block = Enumerable.Range(0, Deep).Select(depth => BlockName(catalog.Materials[profile.MaterialOf(ReferenceBeds.BedAtHeight(-depth, bounds, beds, 0))])).ToArray();
            for (int k = 0; k < right.Length; k++) right[k] = block.Select(b => Files.Kinds[k].Hosts.Contains(b)).ToArray();
        }

        public bool IsLand(double x, double z) => true;
        public bool IsRight(int kind, double x, double z, int depth) => depth < Deep && right[kind][depth];
        /// <summary>The share of a kind's scattered bodies that lie in its own rock.</summary>
        public double Share(int kind) => DepthInRightRock.Share(this, kind, Files.Kinds[kind].Scattered, 0, 0);
    }

    static void RockOfLikelyGround()
    {
        var catalog = FixtureValues.Catalogs(Files.Root).Find(c => c.Version == RegionalGeologyCatalog.RulesVersion);
        if (catalog == null) { Skip(3, "the real rock needs the 30\" rock set (EARTH_ROCK_SET, or ModData/earth/ground)"); return; }
        var maps = Files.Kinds.Select(k => k.Map).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToArray();
        var kindsOf = maps.Select(m => Enumerable.Range(0, Files.Kinds.Length).Where(k => Files.Kinds[k].Map == m).ToArray()).ToArray();
        var number = maps.Select(Files.Levels.Map).ToArray();
        var shares = catalog.AllProfiles.AsParallel().ToDictionary(p => p.Id, p => { var rock = new ProfileRock(catalog, p); return kindsOf.Select(kinds => kinds.Max(rock.Share)).ToArray(); });       // of an ore with several kinds the one that fits best

        /// (the mean share of right rock on likely and known ground, the part of it with hardly any) of each map
        (double Mean, double Bare)[] Look(double south, double north, double west, double east, double step)
        {
            var area = new double[maps.Length]; var sum = new double[maps.Length]; var bare = new double[maps.Length];
            Parallel.For(0, (int)((north - south) / step), row =>
            {
                double lat = south + row * step, here = Math.Cos(lat * Math.PI / 180);
                for (double lon = west; lon < east; lon += step)
                {
                    if (!Files.Levels.IsLand(lat, lon) || catalog.At(lat, lon) is not { HasRegionalBedrock: true } ground) continue;
                    for (int m = 0; m < maps.Length; m++)
                    {
                        if (Files.Levels.At(number[m], lat, lon) < RealOreLevel.Likely) continue;
                        double share = shares[ground.Profile.Id][m];
                        lock (area) { area[m] += here; sum[m] += here * share; if (share < .1) bare[m] += here; }
                    }
                }
            });
            return maps.Select((_, m) => (sum[m] / Math.Max(area[m], 1e-9), bare[m] / Math.Max(area[m], 1e-9))).ToArray();
        }

        var world = Look(-59.95, 84, -179.95, 180, .2); var worst = Enumerable.Range(0, maps.Length).OrderBy(m => world[m].Mean).ToArray();
        Info("likely and known ground where hardly any body finds its rock: " + string.Join(", ", Enumerable.Range(0, maps.Length).OrderByDescending(m => world[m].Bare).Take(14).Select(m => $"{maps[m]} {world[m].Bare:P0}")));
        string[] widened = { "alum", "obsidian", "wulfenite", "cerussite", "vanadinite", "smithsonite", "limonite", "graphite", "rhodochrosite", "fluorite", "travertine" };
        double BareOf(string map) => world[Array.IndexOf(maps, map)].Bare; string barest = widened.MaxBy(BareOf);
        Check(widened.All(m => BareOf(m) < .28), $"the {widened.Length} ores whose rock lists were widened have rock on most of their likely ground; least {barest}, {BareOf(barest):P0} of it without (EA-0443)");
        Check(world.All(r => r.Mean > .25), $"on the likely and known ground of every map bodies find their rock; least where the map says {maps[worst[0]]}, {world[worst[0]].Mean:P0} of them, then {maps[worst[1]]}, {world[worst[1]].Mean:P0}");
        var bolivia = Look(-22.45, -15, -69.45, -65, .1); double In(string map) => bolivia[Array.IndexOf(maps, map)].Mean;
        Check(In("cassiterite") > .5 && In("bismuthinite") > .5, $"in the tin belt of Bolivia, where tin lies in shale and sandstone, {In("cassiterite"):P0} of the tin and {In("bismuthinite"):P0} of the bismuth finds its rock (EA-0441)");
    }
}
