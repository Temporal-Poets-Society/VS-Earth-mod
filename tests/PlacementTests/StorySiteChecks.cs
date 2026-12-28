using System.Diagnostics;
using EarthMap.Core;

/// <summary>
/// EA-0446: where the story locations go (StorySites) from a start on an island. Vanilla's chain of offsets is drawn here with a
/// plain random, the buildings have the sizes of game 1.23's schematics.
///   dotnet run -c Release --project tests\PlacementTests -- "repo root" starts 300    random starts, how each place was found
/// </summary>
static class StorySiteChecks
{
    // code, parent, |x| and |z| offsets from the parent (storystructures.json), and the kind, radius and relief StoryPlacer gives it
    static readonly (string Code, string Parent, int X0, int X1, int Z0, int Z1, StorySites.Kind Kind, int Radius, int Relief)[] Story =
    {
        ("resonancearchive", "spawn", -1000, 1000, 4000, 6000, StorySites.Kind.Underground, 200, 0),
        ("lazaret", "spawn", 7000, 8000, 1000, 2000, StorySites.Kind.FlatLocal, 48, 17),
        ("village", "lazaret", 6000, 8000, 0, 2000, StorySites.Kind.FlatLocal, 157, 15),
        ("devastationarea", "village", 1000, 2000, 7000, 8000, StorySites.Kind.Dry, 56, 0),
        ("tobiascave", "village", 2000, 3000, 1000, 2000, StorySites.Kind.Hill, 145, 47),
        ("treasurehunter", "spawn", -900, 900, -1100, 1000, StorySites.Kind.FlatLocal, 24, 10),
    };
    const int W = 512000, L = 204800;
    const double Radius = 3000;

    static TerrainModel Model(string root)
    {
        var data = EarthData.LoadFromFolder(root, true);
        data.SetClimateFix(true); data.SetFineTemperature(true); data.SetFineRain(true);
        data.SetPaleo1318(true); data.SetPenmanAridity(true);
        data.SetIslandOverlay(true); data.SetLakeOverlay(true); data.SetShoreOverlay(true);
        data.SetSummits(true); data.SetGlaciers(true); data.SetReservoirExclusions(true);
        var geo = EarthLayout.Build(new LayoutInput { WorldWidth = W, CwRingStart = W / 10, CwRingLength = W * 4 / 5,
            CwEquatorZ = L / 2, CwPoleDistance = L / 2 - 48, CwBandInner = 608, Gutter = false }, data, out _);
        var vertical = new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43);
        var model = new TerrainModel(data, geo, vertical, 12345) { ClimateRules = TerrainRules.RealRainRules, LocalAlpineEcology = true,
            AlpineSurfaceRules = MountainEcology.SurfaceVersion, Summits = true, SummitRules = KnownSummits.Version, Islands = new IslandLayer(data.Islands, geo, 4),
            LakeShores = true, GutterSeabed = TerrainModel.RealSeamVersion, MinSeaDepth = TerrainModel.ShipSeaDepth };
        var ends = RiverEnds.Prepare(data, data.Rivers);
        model.Rivers = new RiverNetwork(RiverDeltas.Apply(ends.Reaches).Reaches, geo, 100, 1, model.RiverWaterTop, "ends", 20, 2, 0.65, 0.5,
            falls: RiverFalls.All, continueDownstream: true, fadeEnds: ends.Fade, geometrySeams: true, widthRules: RiverNetwork.WidthRulesVersion,
            poolLayout: RiverNetwork.PoolLayoutVersion);
        return model;
    }

    /// <summary>The story locations of a start, as StoryPlacer.Place goes through them.</summary>
    static List<(string Code, StorySites.Site Site, double FromSpawn, double FromParent, bool Sea)> Places(TerrainModel m, double sx, double sz, int seed)
    {
        var rnd = new Random(seed);
        var sites = new StorySites(m, W, L, sx, sz, Radius);
        var old = new Dictionary<string, (double X, double Z)> { ["spawn"] = (sx, sz) };
        var now = new Dictionary<string, (double X, double Z)> { ["spawn"] = (sx, sz) };
        var east = new Dictionary<string, int>();
        var list = new List<(string, StorySites.Site, double, double, bool)>();
        foreach (var s in Story)
        {
            int dirX = east.TryGetValue(s.Parent, out int d) ? d : rnd.Next(2) * 2 - 1, dirZ = rnd.Next(2) * 2 - 1;
            east[s.Code] = dirX;
            double vx = dirX * rnd.Next(s.X0, s.X1 + 1), vz = dirZ * rnd.Next(s.Z0, s.Z1 + 1);
            var o = (X: old[s.Parent].X + vx, Z: old[s.Parent].Z + vz);
            old[s.Code] = o;
            var parent = now[s.Parent];
            double fromSpawn = Dist(o, (sx, sz));
            var site = sites.Find(s.Kind, s.Radius, s.Relief, o.X, o.Z, parent.X, parent.Z, vx, vz, fromSpawn);
            now[s.Code] = site == null ? o : (site.X, site.Z);
            if (site != null) sites.Take(site.X, site.Z, s.Radius);
            list.Add((s.Code, site, Dist(now[s.Code], (sx, sz)) / fromSpawn, Dist(now[s.Code], parent) / Math.Sqrt(vx * vx + vz * vz),
                m.GetColumn(o.X, o.Z).Water != TerrainColumns.WaterNone));
        }
        return list;
    }

    static double Dist((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    static string Text((string Code, StorySites.Site Site, double FromSpawn, double FromParent, bool Sea) p, TerrainModel m)
    {
        if (p.Site == null) return p.Code + ": no land";
        var g = m.Geometry.ToGeo(p.Site.X, p.Site.Z);
        return $"{p.Code}: {g.Lat:0.00} {g.Lon:0.00}{(p.Site.Far ? ", far" : p.Site.Share < 0.75 ? $", held to {p.Site.Share:0.00}" : "")}, {p.Site.Kind}, {p.FromSpawn:0.00} of vanilla's way from spawn, {p.FromParent:0.00} from its parent";
    }

    public static void Check(string root, Action<bool, string> check)
    {
        var m = Model(root);
        // starts on New Zealand's South Island, Tasmania, Iceland, Hawaii (too small for the chain) and in France
        foreach (var (name, lat, lon, home) in new[] { ("New Zealand", -46.0, 169.5, true), ("Tasmania", -42.0, 147.3, false), ("Iceland", 64.0, -20.5, false),
            ("Hawaii", 19.8, -155.5, false), ("France", 47.0, 2.5, false) })
        {
            m.Geometry.FromGeo(lat, lon, out double ax, out double az);
            check(SpawnSearch.FindDryLand(m, W, L, ax, az, 3000, 400, out int sx, out int sz), "EA-0446: dry land to start on in " + name);
            if (name == "France")
            {
                // a map whose land lies all closer to the start than a quarter of vanilla's distance (a small one)
                var last = new StorySites(m, W, L, sx, sz, Radius).Find(StorySites.Kind.FlatLocal, 48, 17, sx + 5000, sz, sx, sz, 5000, 0, 1e7);
                check(last != null && last.Far && last.Share == 0 && Dry(m, last), "EA-0446: land nearer than every share of vanilla's distance is still taken");
            }
            for (int seed = 1; seed <= 3; seed++)
            {
                var places = Places(m, sx, sz, seed);
                foreach (var p in places)
                    check(p.Site != null && Dry(m, p.Site), $"EA-0446: a start in {name}, seed {seed}: the place is on dry land ({Text(p, m)})");
                if (name == "France")
                    check(places.All(p => p.Site.Share == 0.75 && !p.Site.Far && p.FromSpawn > 0.74), "EA-0446: on a mainland every place keeps three quarters of vanilla's distances");
                if (home)
                    check(places.All(p => !p.Site.Far), $"EA-0446: a start in {name}, seed {seed}: no place over the ocean ({string.Join("; ", places.Select(p => Text(p, m)))})");
            }
        }
    }

    static bool Dry(TerrainModel m, StorySites.Site s)
    {
        var c = m.GetColumn(s.X, s.Z);
        return c.Water == TerrainColumns.WaterNone && !c.Gutter;
    }

    /// <summary>How often a random temperate start leaves vanilla's distances (what stayed in the sea before EA-0446).</summary>
    public static int Starts(string root, int count)
    {
        var m = Model(root);
        int starts = 0, high = 0, near = 0, far = 0, none = 0, wet = 0;
        double slowest = 0;
        var usual = new List<double>();
        for (int seed = 1; seed <= count; seed++)
        {
            if (!SpawnSearch.FindClimatePlace(m, W, L, seed, "temperate", out double lat, out double lon, out _)) continue;
            m.Geometry.FromGeo(lat, lon, out double ax, out double az);
            if (!SpawnSearch.FindDryLand(m, W, L, ax, az, 3000, SpawnSearch.LowlandAboveSea, out int sx, out int sz)) continue;
            starts++;
            var clock = Stopwatch.StartNew();
            var places = Places(m, sx, sz, seed);
            double took = clock.Elapsed.TotalSeconds;
            slowest = Math.Max(slowest, took);
            var left = places.Where(p => p.Site == null || p.Site.Far || p.Site.Share < 0.75 || p.Site.Kind == StorySites.Kind.Even).ToList();
            if (left.Count == 0) { usual.Add(took); continue; }
            if (left.Any(p => p.Sea)) wet++;
            if (left.Any(p => p.Site == null)) none++;
            else if (left.Any(p => p.Site.Far)) far++;
            else if (left.All(p => p.Site.Share == 0.75)) high++;
            else near++;
            Console.WriteLine($"start {seed} at {lat:0.0} {lon:0.0} ({took:0.0} s): {string.Join("; ", left.Select(p => Text(p, m)))}");
        }
        Console.WriteLine($"{starts} random temperate starts: {high + near + far + none} with a place that stayed at vanilla's spot before, {wet} of them with one in water; now {high} have it on higher ground, {near} nearer by, {far} over the sea, {none} nowhere. Slowest start {slowest:0.0} s, the {usual.Count} that search as before {usual.Order().ElementAtOrDefault(usual.Count / 2):0.0} s (median).");
        return 0;
    }
}
