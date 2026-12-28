using EarthMap.Core;

/// <summary>src/Species against what world generation uses: every species' share at places all over the world, worked out here the
/// way the plants, trees and animals are placed (written apart from the mod's own reading of a place), and from several threads.</summary>
static class SpeciesChecks
{
    const int Places = 2400, Tile = 1024, Threads = 8, Seed = 20261219;

    public static void Run(string root, Func<string, string> config, EarthData data, SpeciesRanges ranges, PlacementCatalogue placement, RegionalPlantCatalog plants,
        RegionalTreeCatalog trees, VanillaFaunaRanges vanilla, RegionalFaunaCatalog fauna, ICollection<string> alive, IReadOnlySet<string> ourTrees, Action<bool, string> check)
    {
        string[] keys = ranges.Keys.Where(k => !ourTrees.Contains(k)).ToArray();   // (nothing in the game brings those yet)
        string json = config("species.json");
        var list = new SpeciesList(json);
        // ---------------------------------------------------------------- one group each
        static string[] Without(SpeciesList list, string[] keys) => keys.Where(k => list.Find(k) < 0).ToArray();
        check(Without(list, keys) is { Length: 0 } none, "every species has a group (tools/species/taxonomy.json, then build.py): " + string.Join(", ", Without(list, keys)));
        check(list.Ranges.SelectMany(r => r).Count() == keys.Length, "and no more than one, and none is listed that has no range");
        string moose = json.Split('\n').Single(l => l.Contains("\"animal/alces-alces\""));
        check(Without(new SpeciesList(json.Replace(moose + "\n", "")), keys) is ["animal/alces-alces"], "the check finds a species that has no group");
        bool refused = false;
        try { new SpeciesList(json.Replace(moose, moose + "\n" + moose)); } catch (FormatException) { refused = true; }
        check(refused, "a species in two places is refused");
        int top(int g) { while (list.GroupParents[g] >= 0) g = list.GroupParents[g]; return g; }
        string[] kinds = ["animals", "plants", "trees"], prefixes = [RegionalFaunaCatalog.AnimalKey, PlacementCatalogue.RangeKey, RegionalTreeCatalog.RangeKey];
        // (a tree that is also a plant of a pack is among the trees, so its later keys may be a plant's)
        bool Among(int i, string kind) => kind == "trees" ? list.Ranges[i].Any(r => r.StartsWith(RegionalTreeCatalog.RangeKey)) && !list.Ranges[i].Any(r => r.StartsWith(RegionalFaunaCatalog.AnimalKey))
            : list.Ranges[i].All(r => r.StartsWith(prefixes[Array.IndexOf(kinds, kind)]));
        check(Enumerable.Range(0, list.Count).All(i => Among(i, list.GroupIds[top(list.Groups[i])])), "animals are among the animals, trees among the trees");
        string[] twice = Enumerable.Range(0, list.Count).Where(i => list.GroupIds[top(list.Groups[i])] != "animals").GroupBy(i => list.Scientific[i]).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        check(twice.Length == 0 && list.Find("plant/quercus-robur") == list.Find("tree/game:englishoak"), "no plant or tree stands in the list twice (EA-0425): " + string.Join(", ", twice));
        check(Enumerable.Range(0, list.GroupIds.Length).All(g => list.Groups.Contains(g) != list.GroupParents.Contains(g)), "every group holds species or groups, not both");
        check(list.GroupNames[list.Groups[list.Find("animal/panthera-leo")]] == "Cats" && list.Names[list.Find("animal/panthera-leo")] == "Lion", "the lion is a cat");

        // ---------------------------------------------------------------- a world of about 1:100 with its rivers, zones and heights
        var geo = new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400, BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 };
        var model = new TerrainModel(data, geo, new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43), 386217) { LocalAlpineEcology = true, ClimateRules = 3, GenFixRules = TerrainModel.GenFixRulesVersion };
        model.Zones = new ClimateZones(config("zones.json"), true);
        model.Rivers = new RiverNetwork(data.Rivers, geo, 100, 1, model.RiverWaterTop, "ends", 20, 2, 0.65, 0.5);
        var owners = SpeciesOwners.Read(config("placement.json"), config("regionalplants.json"), config("regionaltrees.json"), config("fauna-vanilla.json"), config("fauna-species.json"));
        check(keys.Where(k => !owners.ContainsKey(k) && !placement.Taxa.Any(t => PlacementCatalogue.RangeKey + t.Id == k && t.NoBlock != null)).ToArray() is { Length: 0 } strays, "every species is brought by the game or a mod: " + string.Join(", ", keys.Where(k => !owners.ContainsKey(k))));
        bool Spawns(RegionalFaunaCatalog.Rule r) => !RegionalFaunaCatalog.Blocked(r, false);
        foreach (var r in fauna.Rules) if (r.Extinct && alive.Contains(r.Taxon)) r.AliveIn1318 = true;
        var world = new SpeciesWorld(model, ranges, placement, plants, trees, vanilla, fauna, Spawns, owners, _ => true);
        var answers = new SpeciesAnswers(list, world);
        int[] all = Enumerable.Range(0, list.Count).ToArray();
        check(all.All(answers.Used), "a world with everything uses every species' range");

        var rnd = new Random(Seed);
        var (x, y, z) = (new double[Places], new double[Places], new double[Places]);
        for (int i = 0; i < Places;)
        {
            double lat = Math.Asin(2 * rnd.NextDouble() - 1) * 180 / Math.PI, lon = -180 + 360 * rnd.NextDouble();
            var t = data.SampleTerrain(lat, lon);
            if (t.Ocean >= .5 && i % 20 != 0) continue;   // land, and now and then the sea, as on islands the map doesn't hold
            geo.FromGeo(lat, lon, out double px, out double pz);
            (x[i], z[i]) = (Math.Floor(px), Math.Floor(pz));
            y[i] = model.GetColumn(x[i], z[i]).Top + (i % 3 == 0 ? rnd.Next(60) : 0);   // slopes above the ground too
            i++;
        }
        (x[0], z[0]) = (10, 102400);   // the strip of sea at the seam, outside the Earth

        // ---------------------------------------------------------------- as world generation works it out
        var expected = new double[list.Count * Places];
        Parallel.For(0, Places, p =>
        {
            var here = Generation(model, geo, ranges, placement, plants, trees, vanilla, fauna, Spawns, (int)x[p], (int)y[p], (int)z[p]);
            for (int s = 0; s < list.Count; s++) expected[s * Places + p] = list.Ranges[s].Max(r => here.TryGetValue(r, out double v) ? v : throw new Exception("generation places no " + r));
        });
        var share = new double[list.Count * Places];
        var limit = new byte[list.Count * Places];
        answers.Ask(all, x, y, z, share, limit);
        int wrong = 0, lives = 0, rare = 0, first = -1;
        for (int i = 0; i < share.Length; i++)
        {
            if (BitConverter.DoubleToInt64Bits(share[i]) != BitConverter.DoubleToInt64Bits(expected[i])) { wrong++; if (first < 0) first = i; }
            if (share[i] > 0) lives++;
            if (share[i] > 0 && share[i] < 1) rare++;
        }
        check(wrong == 0 && lives > 10000 && rare > 1000, $"every share is world generation's, bit for bit, at {Places} places ({lives} times a species lives there, {rare} times it is rare)"
            + (wrong == 0 ? "" : $": {wrong} differ, first {list.Ranges[first / Places][0]} at {x[first % Places]}, {z[first % Places]}: {share[first]} for {expected[first]}"));
        check(Enumerable.Range(0, share.Length).All(i => (share[i] >= 1) == (limit[i] == (byte)RangeLimit.None)), "what limits a species is named wherever something does, and nowhere else");
        check(Enum.GetValues<RangeLimit>().Select(l => RangeLimits.Words(l, 0)).Distinct().Count() == Enum.GetValues<RangeLimit>().Length, "every limit has words of its own");
        check(RangeLimits.Words(RangeLimit.Elsewhere, .9) != RangeLimits.Words(RangeLimit.Elsewhere, 0), "a species at the edge of its range isn't called absent");
        Console.WriteLine("What limits the species there: " + string.Join(", ", Enum.GetValues<RangeLimit>().Select(l => $"{l} {100.0 * limit.Count(v => v == (byte)l) / limit.Length:0.0}%")));

        // ---------------------------------------------------------------- from several threads, whole and in pieces
        int different = 0;
        Parallel.For(0, Threads, new ParallelOptions { MaxDegreeOfParallelism = Threads }, thread =>
        {
            var order = new Random(thread);
            for (int k = 0; k < 60; k++)
            {
                int from = order.Next(Places - 8), n = 1 + order.Next(8);
                int[] some = k % 4 == 0 ? all : [order.Next(list.Count), order.Next(list.Count), order.Next(list.Count)];
                var (s, l) = (new double[some.Length * n], new byte[some.Length * n]);
                answers.Ask(some, x[from..(from + n)], y[from..(from + n)], z[from..(from + n)], s, l);
                for (int i = 0; i < some.Length; i++)
                    for (int p = 0; p < n; p++)
                        if (BitConverter.DoubleToInt64Bits(s[i * n + p]) != BitConverter.DoubleToInt64Bits(expected[some[i] * Places + from + p]) || l[i * n + p] != limit[some[i] * Places + from + p]) Interlocked.Increment(ref different);
            }
        });
        check(different == 0, $"{Threads} threads at once get the same answers ({different} differ)");

        // ---------------------------------------------------------------- what this world doesn't use, or doesn't have
        var bare = new SpeciesAnswers(list, world with { Ranges = null, Placement = null, Plants = null, Trees = null, Animals = null, PackAnimals = null });
        var (none1, none2) = (new double[list.Count], new byte[list.Count]);
        bare.Ask(all, x[1..2], y[1..2], z[1..2], none1, none2);
        check(all.All(i => !bare.Used(i) && !bare.InWorld(i)) && none1.All(double.IsNaN), "a world with the game's own plants and animals says 'not used here', not zero");
        var animalsOnly = new SpeciesAnswers(list, world with { Placement = null, Plants = null, Trees = null });
        check(all.All(i => animalsOnly.Used(i) == list.Ranges[i][0].StartsWith(RegionalFaunaCatalog.AnimalKey)), "each of plants, trees and animals is used or not on its own");
        // no mod at all: the game's kinds are here; a pack's answer by their ranges, the same where the map holds the place
        var noMods = world with { Plants = new RegionalPlantCatalog(config("regionalplants.json"), placement.Geography, [], ranges), Installed = _ => false,
            Trees = new RegionalTreeCatalog(config("regionaltrees.json"), config("treeregions.json"), ["vanilla"], ranges), PackAnimals = null };
        var game = new SpeciesAnswers(list, noMods);
        check(all.All(game.Used) && all.Count(game.InWorld) is > 150 and < 500 && game.InWorld(list.Find("animal/alces-alces")) && !game.InWorld(list.Find("animal/rana-arvalis")), $"without mods {all.Count(game.InWorld)} species are in the world");
        check(game.ModsOf(list.Find("animal/rana-arvalis")) is [not SpeciesOwners.Game, ..] && game.ModsOf(list.Find("animal/panthera-leo"))[0] == SpeciesOwners.Game, "a species names the mods that bring it");
        var (absent, why) = (new double[list.Count * Places], new byte[list.Count * Places]);
        game.Ask(all, x, y, z, absent, why);
        var packs = all.Where(i => !game.InWorld(i) && list.Ranges[i][0] is var r && (r.StartsWith(RegionalFaunaCatalog.AnimalKey) || r.IndexOf('/', PlacementCatalogue.RangeKey.Length) > 0 && r.StartsWith(PlacementCatalogue.RangeKey))).ToArray();
        bool[] known = Enumerable.Range(0, Places).Select(p => { var g = geo.ToGeo(PlantCell(x[p]), PlantCell(z[p])); return !g.InGutter && !g.BeyondPole && ranges.PlaceAt(data, g.Lat, g.Lon).Known; }).ToArray();
        int off = packs.Sum(i => Enumerable.Range(0, Places).Count(p => known[p] && absent[i * Places + p] != share[i * Places + p]));
        foreach (int i in packs) for (int p = 0; p < Places; p++) if (known[p] && absent[i * Places + p] != share[i * Places + p]) { Console.WriteLine($"{list.Ranges[i][0]} {x[p]},{z[p]} {absent[i * Places + p]} {share[i * Places + p]} {(RangeLimit)limit[i * Places + p]}"); break; }
        check(packs.Length > 400 && off == 0, $"an animal or a plant of a mod that isn't installed has the share it would have ({packs.Length} species, {off} differ)");

        // ---------------------------------------------------------------- some by name
        (double Share, RangeLimit Limit) In(string key, double lat, double lon)
        {
            geo.FromGeo(lat, lon, out double px, out double pz);
            var (s, l) = (new double[1], new byte[1]);
            answers.Ask([list.Find(key)], [px], [model.GetColumn(px, pz).Top], [pz], s, l);
            return (s[0], (RangeLimit)l[0]);
        }
        void Limited(string key, double lat, double lon, string where, params RangeLimit[] by) { var a = In(key, lat, lon); check(a.Share < 1 && by.Contains(a.Limit), $"{key} at {where}: {a.Share:0.00}, {a.Limit}"); }
        check(In("animal/alces-alces", 56.9, 25.5) == (1, RangeLimit.None), "nothing limits the moose in Latvia");
        Limited("animal/panthera-leo", 56.9, 25.5, "Latvia", RangeLimit.Elsewhere);
        Limited("plant/olea-europaea", 46.8, 9.8, "the high Alps", RangeLimit.WinterTooCold, RangeLimit.SummerTooCool, RangeLimit.Elsewhere);
        Limited("plant/olea-europaea", 27.0, 1.0, "southern Algeria", RangeLimit.Elsewhere, RangeLimit.TooDry);

        // ---------------------------------------------------------------- what an answer costs (printed, not judged: the machine is shared)
        double[] tx = new double[Tile], ty = new double[Tile], tz = new double[Tile];
        geo.FromGeo(48, 11, out double bx, out double bz);
        for (int i = 0; i < Tile; i++) (tx[i], tz[i], ty[i]) = (Math.Floor(bx) + i % 32 * 8, Math.Floor(bz) + i / 32 * 8, 120);
        // (its own reading of the file: nothing of it is unpacked yet, as in a world where nobody has been)
        var cold = new SpeciesRanges(File.ReadAllBytes(Path.Combine(root, "assets/earth/config/ranges.bin")));
        answers = new SpeciesAnswers(list, world with { Ranges = cold });
        (double Ms, double Kb) Cost(int[] species, int n, int times)
        {
            var (s, l) = (new double[species.Length * n], new byte[species.Length * n]);
            double[] cx = tx[..n], cy = ty[..n], cz = tz[..n];
            answers.Ask(species, cx, cy, cz, s, l);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < times; i++) answers.Ask(species, cx, cy, cz, s, l);
            return (clock.Elapsed.TotalMilliseconds / times, (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0 / times);
        }
        foreach (var (what, species, n, times) in new[] { ("all species at one place", all, 1, 20), ("the moose at one place", new[] { list.Find("animal/alces-alces") }, 1, 500),
            ("the moose on a tile of 1,024", new[] { list.Find("animal/alces-alces") }, Tile, 20), ("wheat on a tile of 1,024", new[] { list.Find("plant/triticum-aestivum") is >= 0 and var w ? w : list.Find("plant/secale-cereale") }, Tile, 20),
            ("the English oak on a tile of 1,024", new[] { list.Find("tree/game:englishoak") }, Tile, 20) })
        {
            var c = Cost(species, n, times);
            Console.WriteLine($"  {what}: {c.Ms:0.00} ms, {c.Kb:0} KB of garbage");
        }
    }

    static double PlantCell(double at) => ((int)Math.Floor(at) >> 3 << 3) + 4.0;

    /// <summary>Per range its share at a block as the placing code works it out: EarthPlants (patches), EarthPlacement (fruit trees),
    /// EarthTrees and SpawnRangeGuards, read on 19 December 2026 at baseline/su-0013-62.</summary>
    static Dictionary<string, double> Generation(TerrainModel model, EarthGeometry geo, SpeciesRanges ranges, PlacementCatalogue placement, RegionalPlantCatalog plants, RegionalTreeCatalog trees,
        VanillaFaunaRanges vanilla, RegionalFaunaCatalog fauna, Func<RegionalFaunaCatalog.Rule, bool> spawns, int x, int y, int z)
    {
        var shares = new Dictionary<string, double>();
        void Add(string key, double share) => shares[key] = shares.TryGetValue(key, out double before) ? Math.Max(before, share) : share;

        // plants: a patch by the middle of its 8x8 cell, a fruit tree at its block
        PlantSite Site(EarthGeometry.GeoPos g, double px, double pz)
        {
            var climate = model.Data.SampleClimate(g.Lat, g.Lon);
            return new PlantSite { Place = g.InGutter || g.BeyondPole ? null : ranges.PlaceAt(model.Data, climate, g.Lat, g.Lon), Region = -1, Mean = climate.TMean, Cold = climate.TCold,
                Rain = model.RiparianRain(px, pz, climate.Rain), Watered = model.RiparianWeight(px, pz, climate.Rain), Arable = true };
        }
        double cx = PlantCell(x), cz = PlantCell(z), lapse = ClimateSampler.Lapse(model.Vertical.Elevation(y));
        var cell = geo.ToGeo(cx, cz);
        var patch = Site(cell, cx, cz);
        int Country(bool water) => cell.InGutter || cell.BeyondPole ? -1 : placement.Geography.At(cell.Lat, cell.Lon, water ? BotanicalRegions.Surface.Water
            : model.GetColumn(cx, cz).Water == TerrainColumns.WaterSea ? BotanicalRegions.Surface.Sea : BotanicalRegions.Surface.Land);
        var inWater = patch;
        if (patch.Place is not { Known: true }) { patch.Region = inWater.Region = Country(false); if (inWater.Region < 0) inWater.Region = Country(true); }
        var field = patch;
        field.Arable = model.Zones.ArableShare(model.ZoneDriversAt(cx, cz)) >= .5 || patch.Watered >= .5;
        var at = model.TerrainGeoAt(x, z);
        var block = Site(at, x, z);
        block.Region = placement.RegionAt(at.Lat, at.Lon);
        foreach (var t in placement.Taxa)
            Add(PlacementCatalogue.RangeKey + t.Id, t.Kind == "fruitTree" ? placement.Suits(t, block, lapse) : placement.Suits(t, t.Kind == "crop" ? field : patch, lapse));
        foreach (var r in plants.Rules)
            if (!r.ClimateOnly) Add(PlacementCatalogue.RangeKey + r.Id, plants.RangeOf(r).Suits(r.Water ? inWater : patch, lapse));

        // trees: the months of the chunk's middle, the rest at the block; water and shore as the tree wants them, soil aside
        var middle = geo.ToGeo((x >> 5) * 32 + 16, (z >> 5) * 32 + 16);
        var sky = model.Data.SampleClimate(middle.Lat, middle.Lon);
        double height = Math.Max(0, model.Data.ElevBilinear(middle.Lat, middle.Lon));
        var planting = geo.ToGeo(x, z);
        bool outside = planting.InGutter || planting.BeyondPole;
        var own = model.Data.SampleClimate(planting.Lat, planting.Lon);
        var site = new TreeSite
        {
            Lat = planting.Lat, Lon = planting.Lon, Elevation = model.Vertical.Elevation(y), OutsideEarth = outside, Region = outside ? -1 : trees.Geography.FindBlended(planting.Lat, planting.Lon),
            Place = outside ? null : ranges.PlaceAt(model.Data, planting.Lat, planting.Lon), ColdMonth = (float)(sky.TCold - .0065 * height), WarmMonth = (float)(sky.TWarm - .0065 * height), Wet = true, Shore = true, Marine = true,
        };
        if (site.Place != null && !model.LocalAlpineEcology) site.Watered = model.RiparianWeight(x, z, (float)sky.Rain);
        int mean = (int)Math.Round(own.TMean - .0065 * site.Elevation), rain = (int)Math.Round(model.RiparianRain(x, z, own.Rain));
        foreach (var r in trees.Rules)
        {
            if (r.Cultivated || ranges.Find(RegionalTreeCatalog.KeyOf(r)) == null) continue;
            bool year = r.MinTemperature is not { } cold || r.MaxTemperature is not { } hot || mean >= cold && mean <= hot && (r.Group != null || !(rain < r.MinRain) && !(rain > r.MaxRain));
            Add(RegionalTreeCatalog.KeyOf(r), year && RegionalTreeCatalog.Habitat(r, site, !RegionalTreeCatalog.ByRange(r, site)) ? RegionalTreeCatalog.Native(r, site, site.Region) : 0);
        }

        // animals: the spawner's place, without the trees and shrubs that stand there
        var here = model.Data.SampleClimate(at.Lat, at.Lon);
        double colder = .0065 * Math.Max(model.Vertical.Elevation(y), -500);
        var spot = new AnimalPlace(at.Lat, at.Lon, vanilla.RegionAt(at.Lat, at.Lon), here.TMean - colder, model.LocalAlpineEcology ? here.TWarm - colder : double.NaN, here.Rain,
            Living: ranges.PlaceAt(model.Data, here, at.Lat, at.Lon), Lapse: colder);
        bool nowhere = at.InGutter || at.BeyondPole;
        foreach (string key in vanilla.Keys)
            if (vanilla.RangeOf(key) is { } range) Add(vanilla.RangeKeyOf(key), nowhere ? 0 : range.Country(spot));
        foreach (var r in fauna.Rules)
            if (r.Living != null && spawns(r)) Add(r.RangeKey, nowhere ? 0 : ((IAnimalRange)new PackAnimalRange(r, 0, 1, 0, 1, 0)).Country(spot));
        return shares;
    }
}
