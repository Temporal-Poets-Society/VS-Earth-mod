using EarthMap.Core;
using System.Text.Json;
using Kind = EarthMap.Core.AnimalTerritories.Kind;

/// <summary>
/// EA-0346: where vanilla's land animals live by Earth's own rules: the climate and habitat of fauna-vanilla.json, and the
/// territories that share the land among the kinds of a place. The places are made up (climate, trees), the ranges are real.
/// </summary>
static class VanillaAnimals
{
    public static void Run(Action<bool, string> check, string json, BotanicalRegions regions)
    {
        var ranges = new VanillaFaunaRanges(json, regions);
        AnimalPlace At(double lat, double lon, double mean, double rain, double trees = 0, double shrubs = 0, double warm = 15) => new(lat, lon, ranges.RegionAt(lat, lon), mean, warm, rain, trees, shrubs);
        Data(check, json, ranges);

        // habitat: the open classes of the open land, thinned and closed forest, and a meadow in forest country
        var steppe = At(49.5, 68, 3, 70);
        check(steppe.Offers(AnimalHabitat.Open) && !steppe.Offers(AnimalHabitat.Edge) && !steppe.Offers(AnimalHabitat.Forest) && steppe.Offers(AnimalHabitat.Any), "bare steppe is open land without cover");
        check(OpenLandRules.TreeFactor(OpenLandRules.FreshBurn) < AnimalPlace.ForestFrom * AnimalPlace.ForestFrom && OpenLandRules.TreeFactor(OpenLandRules.GroundFireThinned) > AnimalPlace.ForestFrom * AnimalPlace.ForestFrom,
            "the line between open land and forest lies between the open land's classes");
        var meadow = steppe with { Trees = OpenLandRules.DensityFactor(OpenLandRules.TreeFactor(OpenLandRules.RiverMeadow)) };
        check(meadow.Offers(AnimalHabitat.Open) && meadow.Offers(AnimalHabitat.Edge) && !meadow.Offers(AnimalHabitat.Forest), "a meadow in forest country is open land and forest's edge");
        check((steppe with { Shrubs = .2 }).Offers(AnimalHabitat.Edge) && !(steppe with { Trees = .9 }).Offers(AnimalHabitat.Open) && (steppe with { Trees = .9 }).Offers(AnimalHabitat.Edge), "shrubs are cover too; closed forest is no open land");

        // whole animals: the faults EA-0346 was filed for, and the corners the climate takes off
        check(ranges.Suits("wolf-eurasian-adult-male", steppe) && !ranges.Suits("deer-moose-adult-male", steppe), "the Kazakh steppe has wolves (vanilla's wanted dense forest), no moose");
        var latvia = At(56.9, 25.5, 6.5, 150, trees: .9, warm: 17);
        check(ranges.Suits("deer-moose-adult-male", latvia) && ranges.Suits("bear-brown-adult-male", latvia) && ranges.Suits("pig-eurasian-adult-male", latvia) && !ranges.Suits("horse-light-adult-male", latvia),
            "Latvia's forest has moose (vanilla's only below -4 °C), bears and boar; horses keep to its meadows");
        check(ranges.Suits("horse-light-adult-male", latvia with { Trees = .14 }), "and are there");
        check(!ranges.Suits("cat-lion-adult-male", At(-2.5, 34.9, 4, 120)) && ranges.Suits("cat-lion-adult-male", At(-2.5, 34.9, 21, 120, warm: 23)), "lions on the Serengeti, not on the cold top of a mountain in the same raster cell");
        check(!ranges.Suits("goat-ibexalp-adult-male", At(45.6, 8.6, 13, 160, warm: 23)) && ranges.Suits("goat-ibexalp-adult-male", At(46.0, 7.6, 1, 180, warm: 9)), "the ibex on the Alps, not in the plain at their foot");
        check(!ranges.Suits("deer-moose-adult-male", latvia with { Warm = 5 }) && ranges.Suits("deer-moose-adult-male", latvia with { Warm = double.NaN }), "above the tree line no moose; a world without altitude limits has none");
        check(!ranges.Suits("goat-angora-adult-male", At(72.5, 98, -15, 121, warm: 8)) && ranges.Suits("goat-angora-adult-male", At(47, 105, -1, 80)) && !ranges.Suits("horse-light-adult-male", At(26, 2, 27, 1, warm: 35))
            && !ranges.Suits("sheep-mouflon-adult-male", At(26, 2, 27, 1, warm: 35)) && ranges.Suits("camel-dromedary-adult-male", At(26, 2, 27, 1, warm: 35)) && !ranges.Suits("goat-nubian-adult-male", At(.5, 20, 25, 201, trees: .85)),
            "stock gone wild: goats in Mongolia, not on Taymyr or in the Congo's forest; only the camel in the inner Sahara");
        check(!ranges.Suits("chicken-hen", latvia) && !ranges.Decides("chicken-hen") && !ranges.Decides("butterfly-x") && !ranges.Decides("otheranimal-x") && ranges.KeyOf("cat-leopardsnow-adult-male") == "cat-leopardsnow",
            "chickens, butterflies and unlisted animals are not Earth's to place");
        NewAnimals(check, ranges);
        Share(check);
        Territories(check, ranges, latvia);
        FewKinds(check, ranges, latvia);
    }

    /// <summary>Every entry but the chicken's and the butterflies' has both, and the climate leaves most of the range.</summary>
    static void Data(Action<bool, string> check, string json, VanillaFaunaRanges ranges)
    {
        using var doc = JsonDocument.Parse(json);
        var bad = new List<string>();
        foreach (var e in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            string key = e.GetProperty("family").GetString() + (e.TryGetProperty("type", out var t) ? "-" + t.GetString() : "");
            if (ranges.Decides(key) != (key != "chicken" && key != "butterfly") || ranges.KeyOf(key) != key) bad.Add(key);
        }
        check(bad.Count == 0, "every mapped animal but chickens and butterflies has a climate and a habitat: " + string.Join(", ", bad));
        foreach (var (name, broken) in new[] { ("an unknown habitat", json.Replace("\"habitat\":\"edge\"", "\"habitat\":\"swamp\"")), ("the old format", json.Replace("{\"version\":4", "{\"version\":3")),
            ("limits the wrong way round", json.Replace("\"climate\":{\"temp\":[", "\"climate\":{\"temp\":[99,")), ("a pack the wrong way round", json.Replace("\"pack\":[4,8]", "\"pack\":[8,4]")) })
        {
            bool refused = false;
            try { new VanillaFaunaRanges(broken); } catch (FormatException) { refused = true; }
            check(refused && broken != json, "fauna-vanilla.json with " + name + " is refused");
        }
        check(VanillaFaunaRanges.Version == 3, "no new saved rules number (decision 0002: where animals spawn may change in worlds already made)");
    }

    static void NewAnimals(Action<bool, string> check, VanillaFaunaRanges r)
    {
        check(r.Allows("cat-lion-adult-male", -2.5, 34.9) && r.Allows("cat-lion-adult-male", 26, 73) && !r.Allows("cat-lion-adult-male", 40, -100) && !r.Allows("cat-lion-adult-male", 46, 25), "1318 lions: the Serengeti and Rajasthan; not the Great Plains or the Balkans");
        check(r.Allows("cat-tiger-adult-male", 22, 80) && r.Allows("cat-tiger-adult-male", 45, 135) && !r.Allows("cat-tiger-adult-male", -2, 36) && !r.Allows("cat-tiger-adult-male", 0, 114), "tigers: India and the Amur; not Africa or Borneo");
        check(r.Allows("cat-leopard-adult-male", 0, 20) && r.Allows("cat-leopard-adult-male", 12, 76) && !r.Allows("cat-leopard-adult-male", 48, 2), "leopards: the Congo and India, not France");
        check(r.Allows("cat-jaguar-adult-male", -3, -60) && !r.Allows("cat-jaguar-adult-male", 0, 20) && r.Allows("cat-leopardsnow-adult-male", 42, 78) && !r.Allows("cat-leopardsnow-adult-male", 46, 8), "jaguars in the Amazon; snow leopards in the Tien Shan, not the Alps");
        check(r.Allows("horse-light-adult-male", 49, 68) && r.Allows("horse-light-adult-male", 64.5, -19) && !r.Allows("horse-light-adult-male", 40, -100) && !r.Allows("horse-light-adult-male", -30, 25) && !r.Allows("horse-light-adult-male", 72, 70),
            "1318 horses: the steppe and Iceland; not the Americas, South Africa or the Yamal tundra");
        check(r.Allows("camel-dromedary-adult-male", 26, 2) && r.Allows("camel-dromedary-adult-male", 22, 46) && r.Allows("camel-dromedary-adult-male", 27, 72) && !r.Allows("camel-dromedary-adult-male", 13, 77) && !r.Allows("camel-dromedary-adult-male", 20.5, 78.5) && !r.Allows("camel-dromedary-adult-male", -25, 134),
            "1318 dromedaries: the Sahara, Arabia and Rajasthan; not south India or Australia");
        check(r.Allows("hyena-striped-adult-male", 9, 42) && r.Allows("hyena-striped-adult-male", 34, 5) && r.Allows("hyena-striped-adult-male", 26, 73) && !r.Allows("hyena-striped-adult-male", -24, 31.5) && !r.Allows("hyena-striped-adult-male", 40, -100)
            && !r.Allows("hyena-striped-adult-male", -25, 134), "striped hyenas: the Horn, the Maghreb and Rajasthan; not the Kruger, the Great Plains or Australia (EA-0205)");
        check(r.Allows("cat-cheetah-adult-male", -2.5, 34.9) && r.Allows("cat-cheetah-adult-male", -22, 24) && r.Allows("cat-cheetah-adult-male", 35, 57) && !r.Allows("cat-cheetah-adult-male", .5, 20) && !r.Allows("cat-cheetah-adult-male", 41, -100)
            && !r.Allows("cat-cheetah-adult-male", 48, 2), "cheetahs: the Serengeti, Botswana and Iran; not the Congo's forest, the Great Plains or France");
        check(r.Allows("cat-puma-adult-male", 44, -110) && r.Allows("cat-puma-adult-male", -3, -60) && r.Allows("cat-puma-adult-male", -50, -72) && !r.Allows("cat-puma-adult-male", 56.9, 25.5) && !r.Allows("cat-puma-adult-male", 64, -150)
            && !r.Allows("cat-puma-adult-male", 21.5, -78), "pumas: the Rockies, the Amazon and Patagonia; not Latvia, Alaska's interior or Cuba");
    }

    /// <summary>The equal part: nobody takes more than it, what the small leave goes to the others, and the sum is the budget.</summary>
    static void Share(Action<bool, string> check)
    {
        check(double.IsPositiveInfinity(AnimalTerritories.EqualPart(new[] { .2, .3, .5 }, default, 1)), "kinds that ask for no more than the budget live everywhere");
        check(double.IsPositiveInfinity(AnimalTerritories.EqualPart(default, default, 1)), "no kinds, no limit");
        var random = new Random(3);
        double worst = 0;
        for (int round = 0; round < 1000; round++)
        {
            var shares = Enumerable.Range(0, random.Next(2, 30)).Select(_ => random.NextDouble() * random.NextDouble() * 3).Order().ToArray();
            var costs = shares.Select(_ => random.NextDouble()).ToArray();
            double budget = .2 + random.NextDouble();
            foreach (var each in new[] { null, costs })
            {
                double part = AnimalTerritories.EqualPart(shares, each, budget);
                double Spent(double most) => shares.Select((s, i) => Math.Min(s, most) * (each?[i] ?? 1)).Sum();
                worst = Math.Max(worst, Math.Abs(Spent(part) - Math.Min(budget, Spent(double.PositiveInfinity))));
            }
        }
        check(worst < 1e-9, "the parts cost the budget, or all that is asked for");
    }

    static void Territories(Action<bool, string> check, VanillaFaunaRanges ranges, AnimalPlace latvia)
    {
        var kinds = new[] { new Kind("wolf-eurasian", true, 1.5), new Kind("bear-brown", true, .25), new Kind("deer-moose", false, .1), new Kind("pig-eurasian", false, .6), new Kind("fox-red", false, 1.2), new Kind("deer-elk", false, .8), new Kind("cat-lion", true, .2) };
        var t = new AnimalTerritories(ranges, 42, kinds);
        double Chance(string key) => t.Chance(key, latvia);
        // moose .1 and boar .6 (elk is not in range): the fox gets what is left
        check(Chance("bear-brown") == 1 && Math.Abs(Chance("wolf-eurasian") - .75 / 1.5) < 1e-9 && Chance("cat-lion") == 0, "predators share their own budget: the rare bear everywhere, wolves in half of their territories, no lion");
        check(!ranges.Suits("deer-elk", latvia) && Chance("deer-moose") == 1 && Math.Abs(Chance("pig-eurasian") * .6 - Chance("fox-red") * 1.2) < 1e-9 && Math.Abs(.1 + Chance("pig-eurasian") * .6 + Chance("fox-red") * 1.2 - 1) < 1e-9,
            "the others theirs: moose everywhere, boar and foxes take equal parts of the rest, together the whole budget");
        check(AnimalTerritories.Abundance == 1, "as many animals as the game's own temperate land");

        // as many territories settled as the chance says, each whole, and the same for every caller
        const int side = 60, size = AnimalTerritories.TerritoryBlocks;
        int Settled(string key, AnimalTerritories by) => Enumerable.Range(0, side * side).Count(i => by.Lives(key, i % side * size + 7, i / side * size + 7, latvia));
        double wolves = Settled("wolf-eurasian", t) / (double)(side * side);
        check(Math.Abs(wolves - .5) < .03 && Settled("deer-moose", t) == side * side, $"wolves settle {wolves:0.000} of the territories (asked: 0.500), moose all");
        var again = new AnimalTerritories(ranges, 42, kinds.Reverse().ToArray());
        var other = new AnimalTerritories(ranges, 43, kinds);
        bool Same(AnimalTerritories a, AnimalTerritories b, string key1, string key2) => Enumerable.Range(0, 2000).All(i => a.Lives(key1, i * 97, i * 31, latvia) == b.Lives(key2, i * 97, i * 31, latvia));
        check(Same(t, again, "wolf-eurasian", "wolf-eurasian") && Same(t, again, "fox-red-adult-male", "fox-red"), "the same answer after a restart, whatever order the animals come in, for a whole herd");
        check(!Same(t, other, "wolf-eurasian", "wolf-eurasian") && !Same(t, t, "wolf-eurasian", "fox-red"), "other worlds and other kinds have other territories");
        // edges: on a line across the land the wolf's territories change only at multiples of the size from its own first edge
        List<int> Edges(string key)
        {
            var edges = new List<int>(); bool was = t.Lives(key, -50000, 900, latvia);
            for (int x = -49999; x < 50000; x++) { bool now = t.Lives(key, x, 900, latvia); if (now != was) edges.Add(x); was = now; }
            return edges;
        }
        var wolf = Edges("wolf-eurasian"); var fox = Edges("fox-red");
        check(wolf.Count > 40 && wolf.All(x => (x - wolf[0]) % size == 0), "a territory is whole: " + wolf.Count + " edges, all on its own squares, also west of the map's origin");
        check((wolf[0] - fox[0]) % size != 0, "no line in the land changes every animal at once");
        // one kind says nothing about another: foxes settle as much of the wolves' land as of all land
        double both = Enumerable.Range(0, side * side).Count(i => t.Lives("wolf-eurasian", i % side * size, i / side * size, latvia) && t.Lives("fox-red", i % side * size, i / side * size, latvia)) / (double)(side * side);
        check(Math.Abs(both - .5 * Chance("fox-red")) < .03, $"wolves and foxes settle apart from each other: {both:0.000} of the land has both, by chance {.5 * Chance("fox-red"):0.000}");
        // more room in one corner of a territory only adds to it
        var crowded = latvia; var roomy = latvia with { Rain = 50 };   // too dry for nothing but the boar and the moose
        check(Enumerable.Range(0, 2000).All(i => !t.Lives("fox-red", i * 97, 5, crowded) || t.Chance("fox-red", roomy) < t.Chance("fox-red", crowded) || t.Lives("fox-red", i * 97, 5, roomy)), "a kind with a better chance keeps the territories it had");

        // decision 0124: a place that suits a kind in part gives it that part, whether the game's or a pack's
        var half = new AnimalTerritories(ranges, 42, new[] { new Kind("a", false, .6, new Partly(.5)), new Kind("b", false, .6, new Partly(1)), new Kind("c", false, .6, new Partly(0)), new Kind("d", true, .6, new Partly(1)) });
        check(half.Chance("a", latvia) == .5 && half.Chance("b", latvia) == 1 && half.Chance("c", latvia) == 0 && half.Chance("d", latvia) == 1, "half suited, half of its territories; what it leaves is there for the others");
        check(half.InItsCountry("a", latvia) && !half.InItsCountry("c", latvia) && !half.Covers("e") && half.Chance("e", latvia) == 0, "and a kind nobody told of isn't there");
        // the frogs of a pack share the land among themselves and take nothing from the deer, nor from another pack's geckos
        var ponds = new AnimalTerritories(ranges, 42, new[] { new Kind("deer", false, 1, new Partly(1)), new Kind("frog1", false, 1, new Partly(1), "frogs"), new Kind("frog2", false, 1, new Partly(1), "frogs"), new Kind("frog3", false, 1, new Partly(0), "frogs"), new Kind("gecko", false, 1, new Partly(1), "geckos") });
        check(ponds.Chance("deer", latvia) == 1 && ponds.Chance("frog1", latvia) == .5 && ponds.Chance("frog2", latvia) == .5 && ponds.Chance("frog3", latvia) == 0 && ponds.Chance("gecko", latvia) == 1, "a pack apart shares only with itself");
        var tight = new AnimalTerritories(ranges, 42, new[] { new Kind("a", false, 1, new Partly(.5)), new Kind("b", false, 1, new Partly(1)) });
        check(Math.Abs(tight.Chance("a", latvia) - .5) < 1e-9 && Math.Abs(tight.Chance("b", latvia) - .5) < 1e-9, "together never more than the budget");

        var full = new AnimalTerritories(ranges, 42, ranges.Keys.Where(ranges.Decides).Select(k => new Kind(k, false, .2)).ToArray());
        void Ask() { for (int i = 0; i < 10000; i++) full.Lives("fox-red-adult-male", i, i, latvia); }
        double each = EarthMap.Tests.Measure.Cost(Ask, 10000).Micros;
        check(EarthMap.Tests.Measure.LeastBytes(Ask) == 0, "asking allocates nothing (the spawner asks very often)");
        Console.WriteLine($"Vanilla animals: {full.Kinds.Count} kinds, {each:0.0} us to ask whether one lives at a place that suits it.");
    }

    /// <summary>EA-0385: a land of few kinds is filled with more herds of them, and predators are held to the prey of the place.</summary>
    static void FewKinds(Action<bool, string> check, VanillaFaunaRanges ranges, AnimalPlace bare)
    {
        check(ranges.PackOf("hyena-spotted-adult-male") == (4, 8) && ranges.PackOf("wolf-eurasian-adult-male") == null, "spotted hyenas come in packs of four to eight; the wolf's are the game's");
        // the game's temperate land has 0.4 animals on a chunk, so a full land here 0.3
        const double temperate = .4;
        var feeds = bare with { Feeds = true };
        AnimalTerritories With(double placed) => new(ranges, 42, new[] { new Kind("goat", false, .2, new Partly(1), Placed: placed), new Kind("hyena", true, 1, new Partly(1), Placed: .1), new Kind("frog", false, 1, new Partly(1), "frogs", .2) }, temperate);
        double Come(AnimalTerritories t, string key, AnimalPlace place) => Enumerable.Range(0, 20000).Count(i => t.HerdComes(key, i % 200, i / 200, place)) / 20000.0;
        // of the four times as many herds the game tries: all where four times its goats still leave room, three where that fills it, one where there are enough
        foreach (var (placed, herds) in new[] { (.05, 4.0), (.1, 3.0), (.3, 1.0), (.5, 1.0) })
        {
            double come = Come(With(placed), "goat", feeds), prey = placed * herds;
            check(Math.Abs(come * AnimalTerritories.MostHerds - herds) < .05, $"{placed} goats on a chunk: {come * AnimalTerritories.MostHerds:0.00} herds for one of the game's (asked: {herds})");
            check(Math.Abs(With(placed).Chance("hyena", feeds) - Math.Min(1, prey / AnimalTerritories.PreyPerPredator / .1)) < 1e-9, $"and a hyena for every {AnimalTerritories.PreyPerPredator} of them");
        }
        check(Math.Abs(Come(With(.05), "goat", bare) * AnimalTerritories.MostHerds - 1) < .05 && Math.Abs(With(.05).Chance("hyena", bare) - .1) < 1e-9, "a desert or tundra gets no more than the game's herds, and predators for those");
        check(Come(With(.05), "hyena", feeds) == 1 && Come(With(.05), "frog", feeds) == 1 && !With(.05).ComesInMore("hyena") && !With(.05).ComesInMore("frog") && With(.05).ComesInMore("goat"), "predators and packs apart come as the game means them");
        // where there is prey for half of them, the rare lion keeps all its land and the hyenas make room
        var pride = new AnimalTerritories(ranges, 42, new[] { new Kind("goat", false, .2, new Partly(1), Placed: .05), new Kind("lion", true, .2, new Partly(1), Placed: .02), new Kind("hyena", true, .8, new Partly(1), Placed: .06) }, temperate);
        check(pride.Chance("lion", feeds) == 1 && Math.Abs(pride.Chance("hyena", feeds) - (.04 - .02) / .06) < 1e-9, "the commonest predator makes room first");
        var alone = new AnimalTerritories(ranges, 42, new[] { new Kind("hyena", true, 1, new Partly(1), Placed: .1), new Kind("frog", false, 1, new Partly(1), "frogs", .2) }, temperate);
        // a place of few predators, which ask for less than their budget (the puma and the jaguar on the Amazon), is held to its prey too
        var random = new Random(7);
        double most = 0, least = double.MaxValue;
        for (int round = 0; round < 1000; round++)
        {
            var some = Enumerable.Range(0, random.Next(2, 12)).Select(i => new Kind("k" + i, i % 2 == 1, .02 + random.NextDouble() * .4, new Partly(random.NextDouble()), Placed: random.NextDouble() * .1)).ToArray();
            var land = new AnimalTerritories(ranges, 42, some, temperate);
            double Sum(bool predators) => some.Where(k => k.Predator == predators).Sum(k => land.Chance(k.Key, bare) * k.Placed);
            double all = some.Where(k => k.Predator).Sum(k => k.Placed * k.Range.Country(bare)), fed = Sum(false) / AnimalTerritories.PreyPerPredator;
            most = Math.Max(most, Sum(true) - fed);
            if (all < fed) least = Math.Min(least, Sum(true) - all);
        }
        check(most < 1e-9 && Math.Abs(least) < 1e-9, $"never more than a predator for {AnimalTerritories.PreyPerPredator} others, however few there are, and no fewer than the place has where that is less");
        check(alone.Chance("hyena", feeds) == 0 && alone.Chance("frog", feeds) == 1, "no prey, no predators; frogs are none");
    }

    sealed record Partly(double Share) : IAnimalRange
    {
        public SpeciesRange Living => null;
        public double Country(in AnimalPlace place, SpeciesRange living, out RangeLimit limit) { limit = RangeLimit.None; return Share; }
        public bool Offers(in AnimalPlace place) => true;
    }
}
