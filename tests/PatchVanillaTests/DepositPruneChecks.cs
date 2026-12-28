using EarthMap;
using EarthMap.Core;
using Vintagestory.ServerMods;
using EarthDeposits = EarthMap.EarthOreLayers.EarthDeposits;

static partial class Checks
{
    /// <summary>Decision 0115 (and 0114's aluminosilicates): which of Earth's own deposits a world keeps, and where bog iron goes
    /// in a world that takes it in vanilla's peat (EarthOreLayers.Pruned).</summary>
    static void DepositPruneChecks()
    {
        DepositVariant V(string code, string file) => new DepositVariant { Code = code, fromFile = file };
        var list = new[]
        {
            V("earth-bauxite", EarthOreLayers.DepositFile), V(EarthOreLayers.BogIronCode, EarthOreLayers.DepositFile),
            V("earth-kyanite", EarthOreLayers.AluminosilicateFile), V("earth-beryl", EarthDepositSet.Files[0]),
            V("peat", "game:worldgen/deposits/soil/peat.json"), V("quartz", "game:worldgen/deposits/mineralore/quartz.json"),
        };
        string[] Codes(EarthDeposits w, bool provider) => EarthOreLayers.Pruned(list, w, provider).Select(v => v.Code).ToArray();
        bool Same(string[] a, params string[] b) => a.SequenceEqual(b);

        // set 1 worlds without ore layers (every 2.2 world): no layer deposit, bog iron neither with the provider nor without
        Check(Same(Codes(new EarthDeposits(0, 1, false, false), false), "earth-beryl", "peat", "quartz")
            && Same(Codes(new EarthDeposits(0, 1, false, false), true), "earth-beryl", "peat", "quartz"), "a set 1 world without ore layers keeps no layer deposit");
        // ore layers v4: bog iron only with Geology Additions' item, as before; v5: without it too (limonite)
        Check(Same(Codes(new EarthDeposits(4, 1, false, false), false), "earth-bauxite", "earth-kyanite", "earth-beryl", "peat", "quartz")
            && Same(Codes(new EarthDeposits(4, 1, false, false), true), "earth-bauxite", EarthOreLayers.BogIronCode, "earth-kyanite", "earth-beryl", "peat", "quartz"),
            "ore layers v4 keep bog iron only with the provider's item, in its place");
        Check(Same(Codes(new EarthDeposits(5, 2, false, false), false), "earth-bauxite", EarthOreLayers.BogIronCode, "earth-kyanite", "earth-beryl", "peat", "quartz"),
            "ore layers v5 keep bog iron without it, in its place");
        // deposit set 2 without ore layers or the ore maps: bog iron alone of the layer file, moved after every other deposit
        Check(Same(Codes(new EarthDeposits(0, 2, false, true), false), "earth-beryl", "peat", "quartz", EarthOreLayers.BogIronCode),
            "set 2: bog iron in vanilla's peat, after vanilla's peat and every other deposit");
        Check(Same(Codes(new EarthDeposits(0, 2, true, true), false), "earth-kyanite", "earth-beryl", "peat", "quartz", EarthOreLayers.BogIronCode),
            "with real bauxite also the aluminosilicates, in their place");
        // (decision 0119) a world that chose its bauxite keeps none of Earth's laterite and terra rossa bauxite under its ground
        // columns: the catalogue's bodies or vanilla's strata instead
        Check(Same(Codes(new EarthDeposits(5, 2, false, false, false), false), EarthOreLayers.BogIronCode, "earth-kyanite", "earth-beryl", "peat", "quartz"),
            "ore layers v5 with the bauxite chosen: no layer bauxite");
        Check(!EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 2, OreLayers = 5, BauxiteRules = 1 }, 5).LayerBauxite
            && !EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 2, OreLayers = 5, BauxiteRules = 1, RealBauxite = true }, 5).LayerBauxite
            && EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 2, OreLayers = 5 }, 5).LayerBauxite,
            "bauxite rules 1 (either choice) take Earth's layer bauxite out; worlds before keep it");
        Check(EarthDeposits.Of(new EarthParams { Enabled = true, RegionalGeology = true, BauxiteRules = 1, RealBauxite = true }, 0).RockAluminosilicates
            && !EarthDeposits.Of(new EarthParams { Enabled = true, RegionalGeology = true, BauxiteRules = 1 }, 0).RockAluminosilicates,
            "the aluminosilicates in regional rock with real bauxite only");
        // the choice from a world's params
        var p = new EarthParams { Enabled = true, DepositSet = 2 };
        Check(EarthDeposits.Of(p, 0).PeatBogIron && !EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 1 }, 0).PeatBogIron,
            "set 2 takes bog iron in vanilla's peat, set 1 doesn't");
        Check(!EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 2, OreLayers = 5 }, 5).PeatBogIron
            && !EarthDeposits.Of(new EarthParams { Enabled = true, DepositSet = 2, RegionalOres = true }, 0).PeatBogIron
            && !EarthDeposits.Of(new EarthParams { Enabled = false, DepositSet = 2 }, 0).PeatBogIron,
            "not with ore layers (their own bog iron), the ore maps (their bog peat) or in a non-Earth world");
        Check(!EarthDepositSet.PeatBogIron(EarthDepositSet.OresAndGems) && EarthDepositSet.Version == EarthDepositSet.PeatBogIronSet,
            "set 1 (worlds of 2.0.0 to 2.2.0) never takes bog iron in peat; new worlds save set 2");
        // (EA-0280) geology's and ores' reload postfixes both prune: the second finds the list already sorted out and leaves
        // it (set 2's bog iron used to make a new array each time); a new list (the next reload) is sorted out again
        var gen = new GenDeposits { Deposits = list.ToArray() };
        var api = VolcanoApi.Make<Vintagestory.API.Server.ICoreServerAPI>();
        var set2 = new EarthDeposits(0, 2, false, true);
        EarthOreLayers.PruneDeposits(api, gen, set2);
        var sorted = gen.Deposits;
        int again = EarthOreLayers.PruneDeposits(api, gen, set2);
        Check(ReferenceEquals(sorted, gen.Deposits) && again == 0 && Same(gen.Deposits.Select(v => v.Code).ToArray(), "earth-beryl", "peat", "quartz", EarthOreLayers.BogIronCode),
            "a second prune of a list already sorted out leaves it as it is (EA-0280)");
        gen.Deposits = list.ToArray();
        Check(EarthOreLayers.PruneDeposits(api, gen, set2) == 2 && !ReferenceEquals(sorted, gen.Deposits)
            && Same(gen.Deposits.Select(v => v.Code).ToArray(), "earth-beryl", "peat", "quartz", EarthOreLayers.BogIronCode),
            "a new deposit list (the next reload) is sorted out again");
        Console.WriteLine("  Earth's own deposits: kept and ordered per world");
    }
}
