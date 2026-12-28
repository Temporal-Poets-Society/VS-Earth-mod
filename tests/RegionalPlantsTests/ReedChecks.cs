using EarthMap.Core;

// The game's reeds along the banks (src/Reeds, decision 0136, EA-0338, EA-0349): who lives where, and how stands lie on the bank.
static class ReedChecks
{
    public static int Run(string root, BotanicalRegions geography)
    {
        int passed = 0;
        void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }

        string json = File.ReadAllText(Path.Combine(root, "assets/earth/config/reeds.json"));
        var lands = new ReedLands(json, geography);
        foreach (var bad in new[] { ("\"version\": 1", "\"version\": 2"), ("\"AFG\"", "\"XXX\"") })
        {
            Check(json.Contains(bad.Item1), "the file has " + bad.Item1);
            try { _ = new ReedLands(json.Replace(bad.Item1, bad.Item2), geography); Check(false, "refused: " + bad.Item2); } catch (ArgumentException) { passed++; }
        }
        Check(lands.Kinds.All(k => k.Reason.Length > 20 && k.Plants.Length > 0), "each kind names its plants and the reason of its limits");
        string[] blocks = { "coopersreed", "papyrus", "tule", "brownsedge" };
        for (int k = 0; k < blocks.Length; k++) Check(lands.KindOf("game:tallplant-" + blocks[k] + "-land-normal-free") == k, blocks[k] + " is a kind");
        Check(lands.KindOf("game:flower-lilyofthevalley-free") < 0 && lands.KindOf("wildcraft:tallplant-papyrus-land") < 0 && lands.KindOf(null) < 0, "other blocks are not");

        // who lives at a place with this mean, coldest and warmest month at the water
        string Who(double lat, double lon, double mean, double cold, double warm)
        {
            int region = lands.RegionAt(new EarthGeometry.GeoPos { Lat = lat, Lon = lon });
            return string.Join(' ', blocks.Where((_, k) => lands.Kinds[k].Lives(region, mean, cold, warm)));
        }
        const string North = "coopersreed tule brownsedge", All = "coopersreed papyrus tule brownsedge";
        foreach (var (name, lat, lon, mean, cold, warm, who) in new[]
        {
            ("Lac La Ronge, Saskatchewan", 55.2, -104.9, -.5, -20.0, 17.0, North), ("Yakutsk", 62.0, 129.8, -9, -39, 19, North),
            ("Paijanne, Finland", 61.5, 25.5, 3.5, -8, 17, North), ("Inari, Lapland", 68.9, 27.8, -1, -14, 14, North),
            ("the tundra of Nunavut", 64.3, -96.1, -11, -31, 11, "brownsedge"), ("the ice of Greenland", 72, -38, -28, -42, -11, ""),
            ("Cairo", 30.05, 31.23, 21.5, 13.5, 28, All), ("the Nile delta", 31, 31.4, 20.5, 12.5, 27, All), ("Khartoum", 15.6, 32.5, 29, 23, 34, All),
            ("Lake Fitri in the Sahel", 12.85, 17.5, 28, 23, 33, All), ("Lake Chad", 12.9, 14.7, 28, 22, 33, All),
            ("a high lake of Ethiopia", 11.9, 37.3, 12, 10.5, 12.9, All),
            ("the Lagoa dos Patos, southern Brazil", -30.5, -51.3, 19, 13, 25, All), ("Labrador, where people brought the cattail", 53.3, -60.3, 0, -17, 15.5, "tule brownsedge"),
            ("Lake Titicaca", -15.8, -69.4, 8, 5, 10, North), ("Riga", 56.9, 24.1, 6.5, -4, 17, North), ("the Danube delta", 45.1, 29.5, 11.5, -.5, 23, North),
            ("Baghdad", 33.3, 44.4, 23, 10, 35, North), ("Bengal", 23.7, 90.4, 26, 19, 29, North), ("the Murray", -34.2, 142.2, 17, 10, 24, North),
            ("Manaus", -3.1, -60, 27, 26, 28, "coopersreed papyrus brownsedge"),
        })
        {
            string is_ = Who(lat, lon, mean, cold, warm);
            Check(is_ == who, $"{name}: '{is_}', expected '{who}'");
        }
        Check(!Who(33.1, 35.6, 14, 4, 24).Contains("papyrus"), "frost keeps papyrus away");
        Check(lands.RegionAt(new EarthGeometry.GeoPos { Lat = 55, Lon = -105, InGutter = true }) < 0 && !lands.Kinds[0].Lives(-1, 15, 5, 25), "nothing lives beyond the map");

        // a stream one block wide along x = 5, and a lake over the right half
        const int W = ReedStands.Side + 2;
        var water = new int[W * W];
        var bank = new short[ReedStands.Side * ReedStands.Side];
        int Shore(Func<int, bool> wet)
        {
            for (int i = 0; i < water.Length; i++) water[i] = wet(i % W - 1) ? 100 : ReedStands.None;
            return ReedStands.Bank(water, bank);
        }
        Check(Shore(x => x == 5) == 32 && Enumerable.Range(0, 32).All(z => bank[z] == z * 32 + 5), "each block of a stream is bank");
        Check(Shore(x => x >= 16) == 32 && bank[..32].All(b => b % 32 == 16), "of a lake only its edge");
        Check(Shore(x => true) == 0 && Shore(x => false) == 0, "no bank in open water or on dry land");
        Check(Shore(x => x < 32) == 32 && bank[..32].All(b => b % 32 == 31), "the land of the next chunk makes a bank");

        // the stems tried per block of bank are the same for one kind and four, one patch and two, small stands and big
        foreach (int kinds in new[] { 1, 2, 4 })
        {
            double tried = 0;
            for (int k = 0; k < kinds; k++) foreach (double stems in new[] { 5.0, 25 }) tried += ReedStands.Begins(kinds, 2, stems) * stems;
            Check(Math.Abs(tried - ReedStands.TriedPerBankBlock) < 1e-9, kinds + " kinds: " + tried);
        }

        int Stream(int x, int z) => x == 5 ? 100 : ReedStands.None;
        Check(ReedStands.OnBank(5, 0, 100, Stream) && ReedStands.OnBank(7, 0, 101, Stream) && ReedStands.OnBank(3, 0, 99, Stream), "in the water and up to two blocks from it");
        Check(!ReedStands.OnBank(8, 0, 100, Stream) && !ReedStands.OnBank(6, 0, 102, Stream), "not farther, not up a high bank");
        return passed;
    }
}
