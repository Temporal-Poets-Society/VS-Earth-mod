using EarthMap.Core;

/// <summary>EA-0350: the game's freshwater fish live in the river basins their species is native to; where none of them does, the
/// nearest of them to what swims there.</summary>
static class RiverFishChecks
{
    public static void Run(Action<bool, string> check, string json)
    {
        var fish = new RiverFish(json);
        void Has(string place, double lat, double lon, string all) => check(string.Join(" ", fish.At(lat, lon).Order()) == all, $"the fish of {place}: {string.Join(" ", fish.At(lat, lon).Order())}, expected {all}");
        Has("the Daugava at Riga", 56.9, 24.1, "chub-river perch-european pike-northern trout-brown");
        Has("the Amazon at Manaus", -3, -60, "arapaima-arapaima arapaima-gigas bass-peacock knifefish-ghost piranha-black piranha-red");
        Has("the Congo", 0, 18, "carp-labeoblack perchnile-common tigerfish-goliath tilapia-red");
        Has("the Murray, by its own perches, catfish and galaxias", -34.5, 142, "catfish-channel perch-yellow trout-brown");
        Has("Lake Texcoco, by its chubs", 19.5, -99, "chub-river");
        Has("Cuba, which the source leaves out", 22, -79, "bass-peacock gar-alligator");
        Has("Greenland's ice", 72, -40, "");

        bool Lives(string name, double lat, double lon) => fish.Lives("fish-freshwater-" + name + "-adult", lat, lon);
        check(Lives("gar-alligator", 35, -90) && !Lives("gar-alligator", 15, -4) && !Lives("gar-alligator", 45, 20), "the alligator gar swims in the Mississippi, not in the Niger or the Danube");
        check(!Lives("piranha-red", -14, 23) && Lives("piranha-red", -18, -57), "piranhas in the Pantanal, none in western Zambia");
        check(!Lives("tilapia-nile", 11.5, -85.4) && Lives("tilapia-nile", 13, 14.3), "the Nile tilapia in Lake Chad, not in Nicaragua (a slip of the source)");
        check(Lives("carp-grass", 30, 112) && !Lives("carp-grass", 41, 82) && !Lives("carp-grass", 48, 10), "the grass carp in the Yangtze, not in the Tarim or the Danube");
        check(fish.At(56.9, 24.1 + 360).SequenceEqual(fish.At(56.9, 24.1)) && fish.At(66, 180).SequenceEqual(fish.At(66, -180)) && !fish.At(-90, 0).Any(), "a longitude is read all the way round, and the pole");
        check(fish.Knows("fish-freshwater-perch-yellow-adult") && fish.Knows("fish-freshwater-perch-yellow") && !fish.Knows("fish-freshwater-perch-yellowtail-adult") && !fish.Knows("fish-saltwater-perch-yellow-adult") && !fish.Knows("wolf-eurasian-adult-male"),
            "it knows the game's freshwater fish and no other animal");
        foreach (string f in fish.Fish)
            check(Enumerable.Range(0, 170 * 360).Any(i => fish.Lives("fish-freshwater-" + f + "-adult", 80 - i / 360, i % 360 - 179.5)), f + " lives somewhere");
        bool Refuses(string bad) { try { _ = new RiverFish(bad); return false; } catch (Exception e) when (e is FormatException or InvalidDataException) { return true; } }
        check(Refuses(json.Replace("\"perDegree\": 4", "\"perDegree\": 5")) && Refuses(json.Replace("\"version\": 1", "\"version\": 2")), "a file of another size or version is refused");

        var path = "fish-freshwater-perch-yellow-adult";
        fish.Lives(path, 0, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) fish.Lives(path, i % 80, i % 180);
        check(GC.GetAllocatedBytesForCurrentThread() == before, "asking allocates nothing");
    }
}