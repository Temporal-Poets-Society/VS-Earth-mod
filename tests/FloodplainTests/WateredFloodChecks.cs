using System.Text.Json;
using EarthMap;
using EarthMap.Core;

/// <summary>EA-0188 (flood green rules 2): on a dry land river's flood plain the tall grass stands, the months of rain that Seasons reads
/// are a watered plain's, and the flood's own trees grow, scattered. The same world with rules 1 has none of the three, and nothing
/// outside the flood differs between them.</summary>
static class WateredFloodChecks
{
    sealed record Registration(string Provider, string Kind, string Generator, float Weight, string Habitat, int MinTemp, int MaxTemp, int MinRain, int MaxRain,
        int MinFert, int MaxFert, int MinForest, int MaxForest, float MinHeight, float MaxHeight);

    static readonly (string Name, double Lat, double Lon, double Half, string Tree, string Taxon)[] Places =
    {
        ("Beni Suef", 29.07, 31.08, .15, "game:acacia", "vachellia-nilotica"), ("Cairo", 30.05, 31.23, .15, "game:acacia", "vachellia-nilotica"),
        ("Baghdad", 33.31, 44.37, .15, "game:willow", "populus-euphratica"),
    };

    public static void Run(string root, FloodplainGrid grid, Action<bool, string> check)
    {
        string Config(string name) => Path.Combine(root, "assets/earth/config", name);
        var reach = FloodReach.Read(File.ReadAllBytes(Config("flood-reach.bin")));
        CheckReach(grid, reach, check);

        var data = EarthData.LoadFromFolder(Path.Combine(root, "earthdata"), true);
        var fixture = new RealFixture { Name = "watered-floods", Kind = "flood", Style = "earth-10", Seed = 1318 };
        var world = RealWorlds.NewParams(root, data, fixture);
        var zones = new ClimateZones(File.ReadAllText(Config("zones.json")), true);
        TerrainModel Model(bool watered)
        {
            var m = RealWorlds.FromBytes(root, fixture, world.Bytes).Params.BuildModel(data);
            m.Zones = zones; m.Floodplains = grid; m.GreenFloods = true; m.WateredFloods = watered;
            return m;
        }
        TerrainModel now = Model(true), old = Model(false);
        var cover = new GroundCover(File.ReadAllText(Config("ground-cover.json")));
        WeatherModel Weather(bool watered) => new(data.Weather, now.Geometry, new WeatherSettings(), 1318)
        { Ground = data.WeatherGround, Watered = watered ? (lat, lon) => reach.Water(lat, lon, data.SampleClimate(lat, lon).Rain) : null };
        WeatherModel wet = Weather(true), dry = Weather(false);
        var ranges = new SpeciesRanges(File.ReadAllBytes(Config("ranges.bin")));
        var catalog = new RegionalTreeCatalog(File.ReadAllText(Config("regionaltrees.json")), File.ReadAllText(Config("treeregions.json")), Array.Empty<string>(), ranges);
        var registered = JsonSerializer.Deserialize<Registration[]>(File.ReadAllText(Path.Combine(root, "tests/RegionalTreesTests/registrations.json")), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        RegionalTreePicker Picker(RegionalTreeCatalog trees, params string[] providers) => new(trees, registered
            .Where(r => providers.Contains(r.Provider) && r.Kind == "treegens").Select(r => TreeVariantInfo.FromLimits(r.Generator, r.Weight,
                r.Habitat == "water" ? TreeVariantInfo.HabitatWater : r.Habitat == "landwater" ? TreeVariantInfo.HabitatLandWater : TreeVariantInfo.HabitatLand,
                r.MinTemp, r.MaxTemp, r.MinRain, r.MaxRain, r.MinFert, r.MaxFert, r.MinForest, r.MaxForest, r.MinHeight, r.MaxHeight))
            // (game 1.23 brings a willow of its own, which that list is too old for: among its shrubs, so the tree picker borrows it)
            .Append(TreeVariantInfo.FromLimits("game:willow", 0, TreeVariantInfo.HabitatLand, -8, 16, 100, 255, 80, 255, 0, 200, .4f, .47f)).DistinctBy(v => v.Generator).ToArray(), borrowed: providers.Contains("wildcrafttree") ? 0 : 1);
        var picker = Picker(catalog, "vanilla");
        check(catalog.Warnings.Count == 0 && !catalog.Rules.Any(r => r.Range != null), "the flood's trees are read, and are no species of the catalogue: " + string.Join("; ", catalog.Warnings));
        check(catalog.FloodTreeOf("game:willow") && catalog.FloodTreeOf("game:acacia") && !catalog.FloodTreeOf("game:scotspine") && picker.Generator(picker.Count - 1) == "game:willow", "the willow is borrowed");
        // away from a flood a borrowed willow is no candidate, not even by the Daugava, where the game's own willow grows
        var latvia = new float[picker.Count];
        now.Geometry.FromGeo(56.9, 24.2, out double rx, out double rz);
        var riga = TreeSites.At(now, catalog, rx, now.Vertical.Y(now.GetColumn(rx, rz).Elev), rz) with { Wet = true, Forest = 120 };
        check(picker.Expected(riga, latvia) > .5 && latvia[^1] == 0, "a borrowed willow stands in floods alone");
        var share = new float[picker.Count];
        double Grass(TerrainModel m, double x, double z)
        {
            var g = m.TerrainGeoAt(x, z);
            var c = data.SampleClimate(g.Lat, g.Lon);
            return m.TallGrassKept(cover, x, z, c.Rain, c.DrySummer, c.PenmanFactor);
        }
        // what a try for a tree gives there: the chance of any, and of the place's own
        (double Any, double Own) Tree(TerrainModel m, double x, double z, string own)
        {
            var c = ColumnStore.Near(m, x, z);
            var site = TreeSites.At(m, catalog, x, m.Vertical.Y(c.Elev), z);
            var climate = data.SampleClimate(site.Lat, site.Lon);
            (site.DrySummer, site.AmbientRain, site.Forest, site.Wet) = ((float)climate.DrySummer, (float)climate.Rain, (int)(255 * m.ForestPotential(x, z)), site.InFlood);
            site.HeightRel = (float)(m.Vertical.Y(c.Elev) / m.Vertical.MapHeight);
            Array.Clear(share);
            double planted = TreeSites.Planting(site, climate.Rain, climate.DrySummer, false), any = planted * picker.Expected(site, share);
            return (any, planted * Enumerable.Range(0, share.Length).Where(i => picker.Generator(i) == own).Sum(i => (double)share[i]));
        }
        foreach (var (name, lat, lon, half, tree, kind) in Places)
        {
            int flood = 0, outside = 0, dryLand = 0;
            double grass = 0, grassWas = 0, any = 0, anyWas = 0, own = 0;
            for (int i = 0; i <= 200; i++)
            {
                double at = lon + half * (i / 100.0 - 1);
                now.Geometry.FromGeo(lat, at, out double x, out double z);
                var c = now.GetColumn(x, z);
                if (c.Water != 0) continue;
                double kept = Grass(now, x, z), was = Grass(old, x, z);
                var (t, o) = Tree(now, x, z, tree);
                var (tWas, _) = Tree(old, x, z, tree);
                if (!grid.Floods(lat, at, c.Elev)) { dryLand++; if (kept != was || t != tWas) outside++; continue; }
                flood++;
                grass += kept; grassWas += was; any += t; anyWas += tWas; own += o;
            }
            Console.WriteLine($"{name}: {flood} flooded columns; tall grass kept {grassWas / flood:P0} before, {grass / flood:P0} now; a try gives a tree {anyWas / flood:P1} before, {any / flood:P1} now ({tree} {own / flood:P1}); {dryLand} columns outside");
            check(flood > 60 && grass / flood > .35 && grassWas / flood < .1, $"{name}: tall grass stands on the flood plain ({grass / flood:P0}, {grassWas / flood:P0} before)");
            check(own / flood > .4 && anyWas / flood < .05, $"{name}: {kind} grows on the flood plain ({own / flood:P0}, any tree {anyWas / flood:P0} before)");
            check(outside == 0, $"{name}: no grass and no tree changes outside the flood ({outside} of {dryLand})");
        }
        // at the flood's edge, where its water is half; and with a pack whose willow wants a close wood
        now.Geometry.FromGeo(33.31, 44.37, out double bx, out double bz);
        var edge = TreeSites.At(now, catalog, bx, now.Vertical.Y(now.GetColumn(bx, bz).Elev), bz) with { Flooded = .55, Rain = 57, Wet = false };
        check(TreeSites.Planting(edge, 2, 0, false) == 1 && TreeSites.Planting(edge, 2, 0, true) < .1 && TreeSites.Planting(edge with { Flooded = .45 }, 2, 0, false) == MountainEcology.DesertTreeFactor,
            "the desert's limit is off in the flood, for trees alone");
        var packed = new RegionalTreeCatalog(File.ReadAllText(Config("regionaltrees.json")), File.ReadAllText(Config("treeregions.json")), new[] { "wildcrafttree" }, ranges);
        var withPack = Picker(packed, "vanilla", "wildcrafttree");
        var plain = edge with { Flooded = 1, Watered = 1, Rain = 112, Wet = true, AmbientRain = 36, Forest = 53 };
        var packShare = new float[withPack.Count];
        withPack.Expected(plain, packShare);
        double poplar = Enumerable.Range(0, packShare.Length).Where(i => withPack.Generator(i) == "game:willow").Sum(i => (double)packShare[i]);
        check(poplar > .5, $"with Wildcraft Trees the poplar still stands at Baghdad ({poplar:P0} of the tries)");
        string named = catalog.Describe(33.31, 44.37, ranges.PlaceAt(data, 33.31, 44.37), 34, 1, 1), desert = catalog.Describe(33.31, 44.37, ranges.PlaceAt(data, 33.31, 44.37), 34);
        check(named.Contains("Populus euphratica") && !desert.Contains("Populus euphratica"), "/earth trees names the flood's trees on the flood plain alone");
        CheckRiverMaps(ranges, data, check);
        CheckModTrees(Config("regionaltrees.json"), Config("treeregions.json"), ranges, data, edge, check);
        CheckMonths(now, wet, dry, data, check);
    }

    /// <summary>EA-0462: the Nile acacia's map holds the river through the desert, and its climate still ends it off the water.</summary>
    static void CheckRiverMaps(SpeciesRanges ranges, EarthData data, Action<bool, string> check)
    {
        var acacia = ranges.Find("tree/vachellia-nilotica");
        foreach (var (name, lat, lon) in new[] { ("Cairo", 30.05, 31.2), ("Faiyum", 29.3, 30.85), ("Beni Suef", 29.07, 31.08), ("Asyut", 27.18, 31.18), ("Luxor", 25.7, 32.62), ("Aswan", 24.09, 32.9), ("Dongola", 19.17, 30.48) })
        {
            var place = ranges.PlaceAt(data, lat, lon);
            double part = acacia.Part(place), desert = acacia.Suits(place, 0, 0, true);
            check(part >= .5 && desert == 0, $"{name}: the Nile acacia's map holds the river ({part:0.00}), and not the desert beside it ({desert:0.00})");
        }
    }

    /// <summary>EA-0461 (flood green rules 3): a mod's own Euphrates poplar stands in the floods as Earth's does, though Iraq's summers are over
    /// its limits; nowhere else, and its young trees stay among the shrubs.</summary>
    static void CheckModTrees(string rules, string regions, SpeciesRanges ranges, EarthData data, TreeSite flood, Action<bool, string> check)
    {
        const string poplar = "trees:populuseuphratica";
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(rules));
        file["entries"].AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse($$"""
            {"provider": "trees", "generators": ["populus-euphratica", "{{poplar}}", "{{poplar}}-young"], "taxa": ["Populus euphratica"], "taxonIds": ["{{poplar}}"], "regions": [],
             "ignoreHeight": true, "minTemperature": 0, "maxTemperature": 26, "minRain": 5, "maxRain": 137, "climate": "own range", "water": "riparian"}
            """));
        RegionalTreeCatalog Catalog(bool modsInFloods, params string[] mods) => new(file.ToJsonString(), File.ReadAllText(regions), mods, ranges, modsInFloods);
        RegionalTreeCatalog was = Catalog(false, "trees"), now = Catalog(true, "trees");
        TreeVariantInfo[] variants = { TreeVariantInfo.FromLimits(poplar, 56.6f, TreeVariantInfo.HabitatLand, 0, 26, 5, 137, 0, 255, 0, 255, 0, 1) };
        double Share(RegionalTreeCatalog trees, double lat, double lon, bool flooded)
        {
            var climate = data.SampleClimate(lat, lon);
            var site = flood with { Lat = lat, Lon = lon, Place = ranges.PlaceAt(data, lat, lon), DrySummer = (float)climate.DrySummer, AmbientRain = (float)climate.Rain, Forest = 53,
                Flooded = flooded ? 1 : 0, Watered = flooded ? 1 : 0, Rain = flooded ? 112 : (int)climate.Rain, Wet = flooded };
            return new RegionalTreePicker(trees, variants).Expected(site, new float[1]);
        }
        foreach (var (name, lat, lon) in new[] { ("Baghdad", 33.31, 44.37), ("Hilla", 32.48, 44.42), ("Basra", 30.5, 47.8) })
        {
            double before = Share(was, lat, lon, true), after = Share(now, lat, lon, true), beside = Share(now, lat, lon, false);
            check(before == 0 && after > .5 && beside == 0, $"{name}: a mod's own poplar stands in the flood ({after:P0} of the tries, {before:P0} before; {beside:P0} beside it)");
        }
        check(Share(now, 29.07, 31.08, true) == 0, "no Euphrates poplar on the Nile, whoever brings it");
        check(!now.FloodTreeOf(poplar) && !now.FloodTreeOf(poplar + "-young") && !now.FloodTreeOf("game:willow") && Catalog(true).FloodTreeOf("game:willow"),
            "a mod's young trees are not borrowed from the shrubs, and Earth's stand-in goes when the real tree is there");
    }

    /// <summary>The players' file says of every cell what the grid says.</summary>
    static void CheckReach(FloodplainGrid grid, FloodReach reach, Action<bool, string> check)
    {
        int cells = 0, wrong = 0;
        foreach (var (key, levels) in grid.Blocks)
            for (int i = 0; i < levels.Length; i++)
            {
                cells++;
                int row = key / FloodplainGrid.BlockCols * FloodplainGrid.Block + i / FloodplainGrid.Block, col = key % FloodplainGrid.BlockCols * FloodplainGrid.Block + i % FloodplainGrid.Block;
                if (reach.Cell(row, col) != (levels[i] != 0)) wrong++;
            }
        check(cells > 1_000_000 && wrong == 0, $"flood-reach.bin is floodplains.bin's reach ({wrong} of {cells} cells differ): run FloodplainTests <repo> write-reach");
        check(!reach.Cell(-1, 0) && !reach.Cell(FloodplainGrid.Rows, 0) && reach.Share(48.8, 2.4) == 0 && reach.Water(29.07, 31.08, FloodReach.DryRain) == 0, "no flood off the grid, in Paris, or where it rains enough");
    }

    /// <summary>Months of rain as Seasons reads them (its Core/GrowingYear): mm over twice the month's mean in °C, dry below 1; its grass
    /// (Core/GrassYear) is middling from 1.6 and moist from 2.4.</summary>
    static void CheckMonths(TerrainModel model, WeatherModel wet, WeatherModel dry, EarthData data, Action<bool, string> check)
    {
        double[] At(WeatherModel m, double lat, double lon) { model.Geometry.FromGeo(lat, lon, out double x, out double z); return SeasonsContract.MonthlyRain(m, x, z); }
        double Driest(double[] rain, double lat, double lon)
        {
            Span<double> t = stackalloc double[12], mm = stackalloc double[12];
            data.Weather.MonthlyNormals(lat, lon, t, mm);
            double least = 99;
            for (int m = 0; m < 12; m++) least = Math.Min(least, rain[m] / (2 * Math.Max(t[m], 1)));
            return least;
        }
        foreach (var (name, lat, lon, _, _, _) in Places)
        {
            double[] now = At(wet, lat, lon), was = At(dry, lat, lon);
            Console.WriteLine($"{name}: {was.Sum():0} mm a year before, {now.Sum():0} now; the driest month's moisture {Driest(was, lat, lon):0.00} before, {Driest(now, lat, lon):0.00} now");
            check(Driest(now, lat, lon) >= 2.4 && Driest(was, lat, lon) < .2, $"{name}: Seasons reads the flood plain as moist in every month");
        }
        // a river of cold winters (the Syr Darya at Kyzylorda), as if all of it were flooded
        double[] cold = At(new WeatherModel(data.Weather, model.Geometry, new WeatherSettings(), 1318) { Ground = data.WeatherGround, Watered = (_, _) => 1 }, 44.85, 65.5);
        check(Driest(cold, 44.85, 65.5) >= 2.4, $"a flood plain's cold months are moist too ({Driest(cold, 44.85, 65.5):0.00})");
        // off the flood, and where the sky's own seasons rule
        int same = 0, places = 0, eased = 0;
        for (double lat = -40; lat < 60; lat += .73)
            for (double lon = -120; lon < 150; lon += .91)
            {
                double[] now = At(wet, lat, lon), was = At(dry, lat, lon);
                if (now == null) continue;
                places++;
                if (now.SequenceEqual(was)) same++;
                else if (wet.Watered(lat, lon) > 0 && data.SampleClimate(lat, lon).Rain < FloodReach.DryRain) eased++;
            }
        Console.WriteLine($"months of rain: {places} places, {eased} on a dry land river's flood, {same} as before");
        check(places > 30000 && same + eased == places && eased < places / 20, "no month of rain changes off a dry land river's flood");
        foreach (var (name, lat, lon) in new[] { ("the desert west of Beni Suef", 29.07, 30.2), ("Seville", 37.4, -6.0), ("Dhaka", 23.8, 90.4) })
            check(At(wet, lat, lon).SequenceEqual(At(dry, lat, lon)), name + " keeps its wet and dry months");
    }
}
