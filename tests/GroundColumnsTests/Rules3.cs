using System.Text.Json.Nodes;
using EarthMap.Core;

/// <summary>
/// Ground rules 3 (ground-rules-v3.json; decision 0109 stage B: events only):
/// - the rules file is checked as it loads: every choice leaves a defined deposit, a deposit lies one way (whole, a share
///   or its own metres) and removes only older events' deposits;
/// - with its own changes off (no meltwater patches, the slopes' exponent 1, the sea floor's top from rules 2's zones,
///   categories read as rules 2 reads them, no bare rock, laid layer by layer) a place where one event
///   acts and leaves the deposit rules 2's recipe was gets exactly the rules 2 column over the golden grid: moving rules 2's
///   evidence and numbers to the events lost nothing; the places where two events now act are counted;
/// - with them on: the cover's events lie younger above older, meltwater deposits only on till of formerly glaciated dry
///   land, no deposit of a dry-land event lies under the sea (EA-0176), and whole-column rounding never makes a column deeper in blocks than its real depth and the one block it may
///   grow by, nor shallower than its real depth less one;
/// - the river bed by reach (rules 3) and rules 2's unchanged;
/// - whole-column rounding's apportionment by itself.
/// </summary>
static class Rules3Checks
{
    /// <summary>Rules 2's peat evidence as peat choices (before GLWD decided peat, EA-0176): Histosols and GUM's organic
    /// units, on the till inside the ice limits.</summary>
    const string Rules2Peat = """
        [
          {"glaciated": true, "surface": ["land", "beach", "riverbed"], "field": "soil_group", "values": ["Histosols"], "deposit": "peat-on-till"},
          {"glaciated": true, "units": ["Op", "Ou"], "deposit": "peat-on-till"},
          {"surface": ["land", "beach", "riverbed"], "field": "soil_group", "values": ["Histosols"], "deposit": "peat"},
          {"units": ["Op", "Ou"], "deposit": "peat"}
        ]
        """;

    public static int Run(string root, string rules, Func<string, byte[]> readAsset)
    {
        int failures = 0;
        void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL rules 3: " + what); } }
        string v3 = File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-rules-v3.json"));
        double top10 = 1 / new VerticalScale(1024, 110, 1022, 1000, 47, 20, true).Slope(0);
        var curve = DepthCurve.For(DepthCurve.Default, top10, 110);

        GroundColumns Load(string v3Text) => GroundColumns.Load(rules, a => a == GroundRules3.Asset ? (v3Text == null ? null : System.Text.Encoding.UTF8.GetBytes(v3Text)) : readAsset(a), curve, 1234);
        string Edited(Action<JsonObject> edit) { var o = JsonNode.Parse(v3)!.AsObject(); edit(o); return o.ToJsonString(); }
        string Refused(string v3Text) { try { Load(v3Text); return null; } catch (Exception e) when (e is FormatException or KeyNotFoundException) { return e.Message; } }

        // the file as shipped loads; damaged ones are refused, saying why
        var model = Load(v3);
        Check(model.Rules3 != null && model.Rules3.Events.Length == 11, "ground-rules-v3.json loads with its eleven events");
        Check(Refused(Edited(o => o["rivers"]!["choices"]![0]!["deposit"] = "gravel-bar")) is string m1 && m1.Contains("gravel-bar"), "a choice leaving an undefined deposit is refused");
        Check(Refused(Edited(o => o["deposits"]!["alluvium"]!["share"] = 0.5)) is string m2 && m2.Contains("alluvium"), "a deposit that lies two ways is refused");
        Check(Refused(Edited(o => o["deposits"]!["till"]!["removes"] = JsonNode.Parse("[\"rivers\"]"))) is string m3 && m3.Contains("till"), "a deposit that removes a younger event's is refused");
        Check(Refused(Edited(o => o.Remove("wind"))) != null, "rules without an event's section are refused");
        Check(Refused(Edited(o => o["rounding"]!["keepMetres"]!["pebbles"] = 1)) != null, "rounding that keeps an unknown class is refused");
        Check(Refused(Edited(o => o.Remove("kinds"))) != null, "rules without their kinds of landscape are refused");
        Check(Refused(Edited(o => o["wind"]!["surfaces"] = JsonNode.Parse("[\"land\", \"shelf\"]"))) is string m4 && m4.Contains("shelf"), "an event on an unknown surface is refused");
        Check(Refused(Edited(o => o["lakesSeas"]!["floorNeeds"] = JsonNode.Parse("{\"carbonate sand\": [\"reef\"]}"))) is string m5 && m5.Contains("reef"), "a floor that needs an undefined deposit is refused");
        Check(Refused(Edited(o => o["lakesSeas"]!["floorNeeds"] = JsonNode.Parse("{\"coral\": [\"carbonate-shelf\"]}"))) is string m6 && m6.Contains("coral"), "a floor class the seabed table lacks is refused");
        Check(Refused(Edited(o => o["thickness"]!["outcrop"]!["deposits"] = JsonNode.Parse("[\"bare-till\"]"))) is string m7 && m7.Contains("bare-till"), "an outcrop on an undefined deposit is refused");
        Check(Refused(Edited(o => o["thickness"]!["outcrop"]!["byMetres"] = JsonNode.Parse("[[2, 0.3], [1, 0.5]]"))) != null, "outcrop rows that do not rise in metres are refused");
        Check(GroundColumns.Load(rules, a => a == GroundRules3.Asset ? null : readAsset(a), curve, 1234).Rules3 == null, "a build without ground-rules-v3.json has no rules 3");

        // with its own changes off, a place where one event leaves rules 2's recipe gets rules 2's column
        var off = Load(Edited(o =>
        {
            o["iceRetreat"]!["priors"] = new JsonObject();
            o["slopes"]!["reliefExponent"] = 1;
            o["lakesSeas"]!["floorNeeds"] = new JsonObject();
            o["categories"]!["acrossTileEdges"] = false;
            o["thickness"]!["outcrop"]!["byMetres"] = new JsonArray();
            // peat by rules 2's evidence (SoilGrids' Histosols, GUM's organic units) instead of GLWD's peatland
            o["peat"]!.AsObject().Remove("peatland");
            o["peat"]!["soilPeatTop"] = true;
            o["peat"]!["surfaces"] = JsonNode.Parse("[\"land\", \"beach\", \"riverbed\"]");
            o["peat"]!["choices"] = JsonNode.Parse(Rules2Peat);
        }));
        off.LayerRounding = true;
        var places = GroundGolden.Places();
        var col = new GroundColumn();
        var two = GroundGolden.Kinds(2);
        var three = GroundGolden.Kinds(3);
        for (int k = 0; k < two.Length; k++)
        {
            int same = 0, differ = 0, both = 0, other = 0;
            foreach (var place in places)
            {
                var one = new List<(double, double)> { place };
                var s3 = off.At(place.Lat, place.Lon, three[k].Place);
                var s2 = off.At(place.Lat, place.Lon, two[k].Place);
                string a = GroundGolden.ColumnsText(off, two[k].Place, one, col, out int na);
                string b = GroundGolden.ColumnsText(off, three[k].Place, one, col, out int nb);
                if (na == 0 && nb == 0) continue;
                if (s3.Plan.Count != 1) { both++; continue; }
                if (s3.Cover != s2.Cover) { other++; continue; }
                if (a == b) same++;
                else { differ++; if (differ <= 3) Console.WriteLine($"  {two[k].Name} {place.Lat},{place.Lon} {s2.Cover}:\n    rules 2 {a}    rules 3 {b}"); }
            }
            Console.WriteLine($"rules 3, {two[k].Name}: {same} places of one event as rules 2, {both} where two or more events act, {other} where one event reads its evidence otherwise than rules 2's first match");
            Check(differ == 0 && same > 0, $"{two[k].Name}: a place where one event leaves rules 2's recipe gets rules 2's column ({differ} differ)");
        }

        // with them on
        int meltwater = 0, deeper = 0, shallow = 0, order = 0, wrongMelt = 0, columns = 0, dryUnderSea = 0;
        foreach (var (kname, place3) in three)
        {
            foreach (var (lat, lon) in places)
            {
                var s = model.At(lat, lon, place3);
                if (s.Soil == null && s.CoverUnit == null && s.Seabed == null) continue;
                columns++;
                model.Build(s, place3.Surface, col);
                if (place3.Surface == GroundSurface.Water && !place3.Lake)
                    for (int k = 0; k < s.Plan.Count; k++)
                        if (s.Plan.Deposit(k).Event is GroundEventKind.ColdGround or GroundEventKind.Rivers or GroundEventKind.Wind or GroundEventKind.Ash
                            or GroundEventKind.Slopes or GroundEventKind.Peat or GroundEventKind.Crusts or GroundEventKind.IceRetreat) { dryUnderSea++; break; }
                for (int k = 0; k < s.Plan.Count; k++)
                {
                    var d = s.Plan.Deposit(k);
                    if (d.Name is not ("esker-gravel" or "outwash-sand" or "ice-lake-clay")) continue;
                    meltwater++;
                    bool glaciated = GroundContext.IceHistory(model.DataFor(GroundRules3.Version), lat, lon, model.Seed) is "lgm" or "older";   // rules 3's ice: sheets and mountain glaciers
                    if (place3.Surface != GroundSurface.Land || !glaciated || s.Plan.Deposit(0).Name is not ("till" or "thin-till" or "knob-till")) wrongMelt++;
                }
                // younger above older in the cover
                int last = int.MaxValue;
                for (int i = 0; i < col.Segments; i++)
                {
                    if (col.SegPart[i] is not (GroundPart.Cover or GroundPart.DeepCover)) continue;
                    if (col.SegEvent[i] > last) { order++; break; }
                    last = col.SegEvent[i];
                }
                // the cover's blocks: no deeper than its real depth on the curve (at least the top's blocks and one of cover)
                // and the one block it may grow by, nor shallower than its real depth less one
                int coverEnd3 = CoverEnd(col), topEnd = TopEnd(col);
                int real = (int)Math.Round(model.Curve.Blocks(Math.Max(0, s.QuaternaryMetres)), MidpointRounding.AwayFromZero);
                if (coverEnd3 > Math.Max(real, topEnd + 1) + model.Rules3.MaxGrowBlocks) deeper++;
                if (coverEnd3 < real - 1) shallow++;
            }
        }
        Console.WriteLine($"rules 3: {columns} columns, {meltwater} with a meltwater deposit");

        Check(meltwater > 0 && wrongMelt == 0, $"meltwater deposits only on till of formerly glaciated dry land ({wrongMelt} of {meltwater} elsewhere)");
        Check(order == 0, $"the cover's events lie younger above older ({order} columns out of order)");
        Check(dryUnderSea == 0, $"no deposit of a dry-land event lies under the sea ({dryUnderSea} sea columns)");
        Check(deeper == 0, $"whole-column rounding never makes the cover deeper than its real depth and the block it may grow by ({deeper} columns)");
        Check(shallow == 0, $"whole-column rounding never makes the cover shallower than its real depth less one block ({shallow} columns)");

        // a thin till keeps one block (EA-0234): at 1:25 (22.1 m a block at the top) a till cover under half a block shows one
        // block of till, not none and not one for each of the till's layers
        var model25 = GroundColumns.Load(rules, a => a == GroundRules3.Asset ? System.Text.Encoding.UTF8.GetBytes(v3) : readAsset(a), DepthCurve.For(DepthCurve.Default, 22.1, 110), 1234);
        int thinTill = 0, thinTillWrong = 0;
        foreach (var (lat, lon) in places)
        {
            var s = model25.At(lat, lon, three[0].Place);
            if (s.Plan.Count != 1 || s.Plan.Deposit(0).Name is not ("till" or "thin-till" or "knob-till") || s.QRule == "outcrop") continue;
            if (!(model25.Curve.Blocks(s.QuaternaryMetres) < 0.5)) continue;
            // the till below the soil in real metres (laid layer by layer, so a till that lost its block cannot hide in the soil's)
            model25.LayerRounding = true;
            model25.Build(s, GroundSurface.Land, col);
            model25.LayerRounding = false;
            if (!(s.QuaternaryMetres - col.EndMetres[0] >= 0.5)) continue;   // at least rules 2's 0.5 m
            thinTill++;
            model25.Build(s, GroundSurface.Land, col);
            int tillBlocks = 0, prev = 0;
            for (int i = 0; i < col.Count; i++)
            {
                if (MaterialClasses.Of(model25.Materials[col.Material[i]]) == "till") tillBlocks += col.End[i] - prev;   // frozen till too
                prev = col.End[i];
            }
            if (tillBlocks != 1) { thinTillWrong++; if (thinTillWrong <= 6) Console.WriteLine($"  thin till {lat},{lon} {s.Plan.Deposit(0).Name} {s.QuaternaryMetres:0.00} m frozen {s.Frozen}: {tillBlocks} till blocks; " + string.Join(" | ", Enumerable.Range(0, col.Count).Select(i => model25.Materials[col.Material[i]] + ":" + col.End[i]))); }
        }
        Check(thinTill > 0 && thinTillWrong == 0, $"at 1:25 a till cover under half a block keeps one block of till ({thinTillWrong} of {thinTill} columns otherwise)");

        // peat follows GLWD's peatland (EA-0176): none where the share is 0, on every dry-land column where it is 1 (the dry
        // place has no relief: the "unknown" landform's factor 1; a younger playa may bury it), and near the share between,
        // one draw per patch
        int peatAt0 = 0, peatAt1 = 0, peatAtPart = 0, landColumns = 0;
        foreach (var (lat, lon) in places)
        {
            int Peats(double share)
            {
                var p = three[0].Place; p.PeatShare = share;
                var s = model.At(lat, lon, p);
                for (int k = 0; k < s.Plan.Count; k++) if (s.Plan.Deposit(k).Event == GroundEventKind.Peat) return 1;
                return 0;
            }
            var bare = model.At(lat, lon, three[0].Place);
            if (bare is { Soil: null, CoverUnit: null }) continue;
            landColumns++;
            // a younger deposit that buries the whole cover (a playa's salt flat) takes the peat too
            bool buried = bare.Plan.Youngest is { Whole: true } y && y.Event > GroundEventKind.Peat;
            peatAt0 += Peats(0); peatAt1 += buried ? 1 : Peats(1); peatAtPart += Peats(0.3);
        }
        Console.WriteLine($"rules 3 peat: {landColumns} dry-land columns, peat at {peatAt0} with no peatland, {peatAt1} with all peatland, {peatAtPart} with 30 %");
        Check(peatAt0 == 0, $"no peat where GLWD maps no peatland ({peatAt0} columns)");
        Check(peatAt1 == landColumns, $"peat on every dry-land column where GLWD maps only peatland ({peatAt1} of {landColumns})");
        Check(Math.Abs(peatAtPart - 0.3 * landColumns) < 0.05 * landColumns, $"peat on about 30 % of the columns where GLWD maps 30 % peatland ({peatAtPart} of {landColumns})");

        // the river bed by reach (EA-0168): rules 3 by the water, rules 2 silt everywhere
        string Bed(int rules, ReachWater reach)
        {
            var place = new GroundPlace { Elevation = 40, Surface = GroundSurface.RiverBed, RegionalRock = true, NearRiver = true, GroundRules = rules, Reach = reach };
            var bed = new GroundColumn();
            model.Build(model.At(56.95, 24.10, place), GroundSurface.RiverBed, bed);
            return model.Materials[bed.Material[0]];
        }
        Check(Bed(3, ReachWater.Rapid) == "gravel" && Bed(3, ReachWater.Flowing) == "sand" && Bed(3, ReachWater.Slack) == "silt" && Bed(3, ReachWater.Unknown) == "sand",
            $"rules 3's river bed by reach: rapid {Bed(3, ReachWater.Rapid)}, flowing {Bed(3, ReachWater.Flowing)}, slack {Bed(3, ReachWater.Slack)}, unknown {Bed(3, ReachWater.Unknown)}");
        Check(Bed(2, ReachWater.Rapid) == "silt" && Bed(2, ReachWater.Slack) == "silt", "rules 2's river bed stays silt whatever the reach");

        // apportionment
        Span<int> b3 = stackalloc int[3];
        Check(ThicknessBudget.Apportion(new[] { 0.9, 0.31, 0.64 }, new double[3], 2, 0, b3) == 2 && b3[0] == 1 && b3[1] == 0 && b3[2] == 1, "two blocks to the two largest remainders");
        Check(ThicknessBudget.Apportion(new[] { 2.6, 0.3, 0.1 }, new[] { 0, 3.0, 0 }, 3, 0, b3) == 3 && b3[0] == 2 && b3[1] == 1 && b3[2] == 0, "a layer that matters in play takes its block from the thickest");
        Check(ThicknessBudget.Apportion(new[] { 0.9, 0.3, 0.2 }, new[] { 0, 3.0, 2.0 }, 1, 1, b3) == 2 && b3[0] == 1 && b3[1] == 1 && b3[2] == 0, "the column grows by at most one block, for the thickest layer that matters");
        Check(ThicknessBudget.Apportion(new[] { 0.5, 0.5 }, new double[2], 1, 0, b3[..2]) == 1 && b3[0] == 1 && b3[1] == 0, "the upper layer first among equal remainders");
        // EA-0253, the author's Kurpie bog at 1:25: 2.7 m of peat on outwash sand and gravel on till, one block of cover
        Span<int> b4 = stackalloc int[4];
        double[] kurpieIdeal = { 0.122, 0.651, 0.216, 0.182 }, kurpieKeep = { 2.7, 17.17, 5.24, 7.02 };
        Check(ThicknessBudget.Apportion(kurpieIdeal, kurpieKeep, 1, 2, b4) == 3 && b4[0] == 0 && b4[1] == 1 && b4[2] == 1 && b4[3] == 1,
            "without a surface the thinnest kind that matters (the bog's peat) gets no block when the growth runs out");
        Check(ThicknessBudget.Apportion(kurpieIdeal, kurpieKeep, 1, 2, b4, 0) == 4 && b4[0] == 1 && b4[1] == 1 && b4[2] == 1 && b4[3] == 1,
            "a peat surface keeps its block first, outside the growth, and the kinds below keep theirs");
        Check(ThicknessBudget.Apportion(new[] { 0.05, 2.9 }, new double[2], 3, 0, b3[..2], 0) == 3 && b3[0] == 1 && b3[1] == 2,
            "a surface thinner than any threshold takes its block from the layer holding the most");
        Check(ThicknessBudget.ColumnBlocks(0.12, 1.16, 1) == 2 && ThicknessBudget.ColumnBlocks(0.12, 0.43, 1) == 1 && ThicknessBudget.ColumnBlocks(0.12, 2.7, 1) == 3,
            "a column holds its real depth in blocks, at least the soil's block, and one of cover where the cover is half a block");
        return failures;
    }

    /// <summary>The block below the column's top (soil, peat, beach or floor).</summary>
    static int TopEnd(GroundColumn col)
    {
        int end = 0;
        for (int i = 0; i < col.Segments; i++) if (col.SegPart[i] == GroundPart.Top) end = col.SegEnd[i];
        return end;
    }

    /// <summary>The block below the column's top and cover (where the bedrock or the regional rock starts).</summary>
    static int CoverEnd(GroundColumn col)
    {
        int end = 0;
        for (int i = 0; i < col.Segments; i++)
            if (col.SegPart[i] is GroundPart.Top or GroundPart.Cover or GroundPart.DeepCover) end = col.SegEnd[i];
        return end;
    }
}
