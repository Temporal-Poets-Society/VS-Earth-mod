using EarthMap.Core;

/// <summary>
/// Ground rules 5 (EA-0167): raw clay under the topsoil of a clayey soil on land never under ice (GroundRules3.ClayUnderClayeySoil,
/// ground-rules-v3.json "claySubsoil"), against rules 4 kept as it was: before it, ground columns left the potter's clay only
/// to water-laid deposits, and the clay of weathered rock, loess and slope wash was missing.
/// </summary>
static class Rules5Checks
{
    /// <param name="scales">The model at each scale preset's depth curve (<paramref name="scaleNames"/>), for the rounding.</param>
    public static int Run(GroundColumns model, GroundColumns[] scales, string[] scaleNames)
    {
        int failures = 0;
        void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL rules 5: " + what); } }
        Check(GroundColumns.RulesVersion == 5, "new worlds get ground rules 5");
        Check(!GroundColumnFacts.ClaySubsoil(4) && GroundColumnFacts.ClaySubsoil(5), "the clay subsoil is rules 5's, not rules 4's");
        int blue = Array.IndexOf(model.Materials, "clay-blue"), red = Array.IndexOf(model.Materials, "clay-red");
        GroundPlace P(int rules) => new() { Elevation = 300, Surface = GroundSurface.Land, RegionalRock = true, GroundRules = rules, HasTemperature = true, TMean = 20, TCold = 10 };
        (GroundSample S, GroundColumn Col) Build(double lat, double lon, int rules)
        {
            var s = model.At(lat, lon, P(rules));
            var col = new GroundColumn();
            model.Build(s, GroundSurface.Land, col);
            return (s, col);
        }
        // the raw clay a player digs within the top four blocks: its material, or -1
        int ClayNearTop(GroundColumn col)
        {
            for (int i = 0, prev = 0; i < col.Count && prev < 4; prev = col.End[i], i++)
                if (col.Material[i] == blue || col.Material[i] == red) return col.Material[i];
            return -1;
        }

        // clayey soils on weathered rock and loess, land never under ice, where rules 4 had no raw clay near the top: the Deccan's
        // black cotton soils (Vertisols), Missouri's loess and Burma's weathered rock (Luvisols), and the red clays of the southern
        // Piedmont (Acrisols), Kenya's highlands (Nitisols) and the Cerrado (Ferralsols), as the soil map in the assets has them
        foreach (var (name, lat, lon, colour) in new[]
        {
            ("the Deccan (Vertisols)", 20.5, 76.5, blue), ("the western Deccan (Vertisols)", 18.0, 75.0, blue), ("the Missouri Ozarks' loess (Luvisols)", 38.5, -92.5, blue),
            ("the Shan plateau (Luvisols)", 21.0, 95.5, blue), ("the Georgia Piedmont (Acrisols)", 33.8, -83.5, red), ("Kenya's highlands (Nitisols)", -0.5, 37.0, red),
            ("the Cerrado (Ferralsols)", -15.8, -47.9, red),
        })
        {
            var (s4, c4) = Build(lat, lon, 4);
            var (s5, c5) = Build(lat, lon, 5);
            string why = $"{s5.Soil}, clay {s5.Clay:0} %, cover {s5.Cover}";
            Check(ClayNearTop(c4) < 0, $"{name}: rules 4 (kept) has no raw clay in its top four blocks ({why}: {model.Describe(c4)})");
            Check(ClayNearTop(c5) == colour, $"{name}: rules 5 lays {(colour == red ? "red" : "blue")} raw clay in the top four blocks ({why}: {model.Describe(c5)})");
            Check(c5.Count > 1 && (c5.Material[0] == model.Topsoil ? c5.Material[1] : c5.Material[0]) == colour, $"{name}: the clay lies right under the topsoil ({model.Describe(c5)})");
            Check(s5.Cover == s4.Cover && s5.QuaternaryMetres == s4.QuaternaryMetres, $"{name}: the clay changes neither the cover's name nor its thickness ({s4.Cover} {s4.QuaternaryMetres:0.#} m, {s5.Cover} {s5.QuaternaryMetres:0.#} m)");
        }

        // where it does not reach, rules 5 builds rules 4's column: sand seas, till country (rules 3's own clay), soils below the
        // line (the Pampas' Phaeozems at 21 %, southwest Nigeria's Acrisols at 20 %), shallow soils (Ethiopia's Leptosols at 38 %)
        // and karst's terra rossa (La Mancha's Luvisols at 32 %)
        foreach (var (name, lat, lon) in new[] { ("the Great Victoria Desert", -28.0, 126.0), ("the Rub' al Khali", 20.0, 50.0), ("Uppland", 59.9, 17.55),
            ("the Illinois till plain", 40.0, -89.0), ("the Finnish lakeland", 62.0, 27.0), ("the Pampas", -34.5, -61.0), ("southwest Nigeria", 7.5, 4.5),
            ("the Ethiopian Leptosols", 7.0, 37.5), ("La Mancha's karst", 39.0, -3.0) })
        {
            var (_, c4) = Build(lat, lon, 4);
            var (s5, c5) = Build(lat, lon, 5);
            Check(model.Describe(c4) == model.Describe(c5), $"{name}: rules 5 is rules 4 here ({s5.Soil}, clay {s5.Clay:0} %, cover {s5.Cover}): {model.Describe(c5)}");
        }

        // (Codex's review, 1) neither a thicker clay deeper down (the Cerrado's river valley: alluvium with its blue clay) nor the
        // growth limit, with sand, gravel and clay all kept below, takes the horizon's block or its colour, at every scale
        for (int k = 0; k < scales.Length; k++)
        {
            var m = scales[k];
            var place = P(5); place.NearRiver = true;
            var s = m.At(-15.8, -47.9, place);
            var col = new GroundColumn();
            m.Build(s, GroundSurface.Land, col);
            bool deeperClay = false;
            for (int i = 0; i < s.Plan.Count; i++) deeperClay |= s.Plan.Deposit(i).Name == "alluvium";
            Check(deeperClay && col.Count > 1 && col.Material[0] == m.Topsoil && col.Material[1] == red,
                $"the Cerrado's river valley at {scaleNames[k]}: red clay right under the topsoil above the alluvium's own clay ({s.Plan}: {m.Describe(col)})");
        }
        // (Codex's review, 2) never on karst, its crests' thin regolith included (La Mancha: Luvisols, 32 % clay, GUM Rk)
        {
            var place = P(5); place.HasRelief = true; place.Relief = 80; place.Slope = .3;
            var s = model.At(39.0, -3.0, place);
            bool clay = false;
            for (int i = 0; i < s.Plan.Count; i++) clay |= s.Plan.Deposit(i).Event == GroundEventKind.Soil;
            Check(s.CoverUnit == "Rk" && s.Cover == "thin" && !clay, $"La Mancha's karst crest: thin regolith, no clay subsoil (unit {s.CoverUnit}, {s.Plan})");
        }

        // over the world: rules 4 never plans it; rules 5 only on land never under ice, on a cover that weathers into such a soil,
        // and never where the cover is bare
        int planned = 0, places = 0;
        for (double lat = -55; lat <= 70; lat += 2.5)
            for (double lon = -180; lon < 180; lon += 2.5)
            {
                var place5 = P(5);
                var s4 = model.At(lat, lon, P(4));
                var s5 = model.At(lat, lon, place5);
                if (s5.Plan.Count == 0) continue;
                places++;
                bool clay4 = false, clay5 = false;
                for (int i = 0; i < s4.Plan.Count; i++) clay4 |= s4.Plan.Deposit(i).Event == GroundEventKind.Soil;
                for (int i = 0; i < s5.Plan.Count; i++) clay5 |= s5.Plan.Deposit(i).Event == GroundEventKind.Soil;
                if (clay4) Check(false, $"{lat}, {lon}: rules 4 planned a soil deposit");
                if (!clay5) continue;
                planned++;
                bool glaciated = GroundContext.IceHistory(model.DataFor(5), lat, lon, model.Seed) is "lgm" or "older";
                if (glaciated || !(s5.QuaternaryMetres > 0) || s5.Plan.Youngest.Event != GroundEventKind.Soil)
                    Check(false, $"{lat}, {lon}: the clay subsoil lies only on bare-free cover never under ice, as the youngest deposit (glaciated {glaciated}, {s5.QuaternaryMetres:0.#} m, {s5.Plan})");
            }
        Check(planned > places / 20 && planned < places * 3 / 4, $"the clay subsoil covers a part of the land, not none or all of it ({planned} of {places} places)");
        Console.WriteLine($"  rules 5: clay subsoil at {planned} of {places} land places on a 2.5° grid");
        return failures;
    }
}
