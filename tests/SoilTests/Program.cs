using EarthMap.Core;

// Earth's soil fertility floor (decision 0048): land that isn't arid by the real aridity index has soil.
string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
// soil rules 4 offline census (decision 0105): SoilTests <root> census <ModData/earth> [step in degrees]
// every input along a line: SoilTests <root> probe <ModData/earth> lat0 lon0 lat1 lon1 steps
if (args.Length > 7 && args[1] == "probe")
{
    double A(int i) => double.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
    return Probe.Run(root, args[2], A(3), A(4), A(5), A(6), int.Parse(args[7]));
}
if (args.Length > 2 && args[1] == "census")
    return Census.Run(root, args[2], args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : .25);
int passed = 0;
void Check(bool ok, string msg) { if (!ok) throw new Exception("FAIL: " + msg); passed++; }
bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

// ---------------------------------------------------------------- aridity from Earth's rainfall (tools/bake_rain.py)
Check(Near(ClimateSampler.Aridity(50, 0), .2) && Near(ClimateSampler.Aridity(95, 0), .5) && Near(ClimateSampler.Aridity(15, 0), .05), "Rain knots give their aridity");
Check(Near(ClimateSampler.Aridity(37.5, 1), .2), "Summer drought's 25% rain cut is undone");
Check(ClimateSampler.Aridity(0, 0) == 0 && ClimateSampler.Aridity(255, 0) == 5, "Rain outside the curve is clamped");
Check(ClimateSampler.Aridity(70, 0) > .29 && ClimateSampler.Aridity(70, 0) < .31, "Rain 70 (Earth's hot-desert limit) is an aridity of about 0.3");
Check(!SoilFertility.HasSoil(49, 0, 20) && SoilFertility.HasSoil(50, 0, 20), "Arid below an index of 0.2");
Check(!SoilFertility.HasSoil(200, 0, -10.5) && SoilFertility.HasSoil(200, 0, -10), "Colder than vanilla's grassed topsoil keeps vanilla");
Check(SoilFertility.Apply(40, 60, 0, 18) == SoilFertility.Floor && SoilFertility.Apply(120, 60, 0, 18) == 120 && SoilFertility.Apply(40, 30, 0, 25) == 40,
    "The floor only raises fertility, and only off the deserts");

// ---------------------------------------------------------------- real places
var data = EarthData.LoadFromFolder(root, true);
data.SetClimateFix(true);
data.SetFineRain(true);
// vanilla Climate.GetFertility (VintagestoryAPI 1.22) at the sea-level end of the vertical scale
double Vanilla(double rain, double temp)
{
    double t = Math.Clamp((temp + 20) * 4.25, 0, 255);
    return Math.Min(255, rain / 2 + Math.Max(0, rain * t / 512));
}
(double ai, bool soil, double vanilla, double temp) At(double lat, double lon)
{
    var c = data.SampleClimate(lat, lon);
    double t = c.TMean - .0065 * Math.Max(0, data.SampleTerrain(lat, lon).Elev);
    return (ClimateSampler.Aridity(c.Rain, c.DrySummer), SoilFertility.HasSoil(c.Rain, c.DrySummer, t), Vanilla(c.Rain, t), t);
}
var soil = new (string name, double lat, double lon)[]
{
    ("Athens", 37.98, 23.73), ("Seville", 37.39, -5.98), ("Tunis", 36.81, 10.18), ("Madrid", 40.42, -3.70), ("Murcia", 37.99, -1.13),
    ("Jerusalem", 31.77, 35.21), ("Ankara", 39.93, 32.86), ("Los Angeles", 34.05, -118.24), ("Adelaide", -34.93, 138.60),
    ("Perth", -31.95, 115.86), ("Santiago", -33.45, -70.67), ("Cape Town", -33.92, 18.42), ("Odesa steppe", 46.80, 31.00),
    ("Kazakh steppe", 50.30, 68.00), ("Ulaanbaatar", 47.92, 106.92), ("Amarillo", 35.22, -101.83), ("Denver", 39.74, -104.99),
    ("Bamako", 12.64, -8.00), ("Kano", 12.00, 8.52), ("Dodoma", -6.16, 35.75), ("Mendoza", -32.89, -68.83),
};
var desert = new (string name, double lat, double lon)[]
{
    ("Western Desert", 25.0, 28.0), ("Rub al Khali", 20.0, 50.0), ("Atacama", -23.5, -69.5), ("Taklamakan", 39.0, 83.0),
    ("Death Valley", 36.5, -116.9), ("Namib", -24.0, 15.2), ("Simpson Desert", -25.0, 137.0),
};
foreach (var (name, lat, lon) in soil)
{
    var s = At(lat, lon);
    Console.WriteLine($"{name,-15} aridity {s.ai:F2}  vanilla fertility {s.vanilla / 255:F2}  {s.temp:F1} °C  -> {(s.soil ? "soil" : "vanilla")}");
    Check(s.soil, name + " has soil (aridity " + s.ai.ToString("F2") + ")");
}
foreach (var (name, lat, lon) in desert)
{
    var s = At(lat, lon);
    Console.WriteLine($"{name,-15} aridity {s.ai:F2}  vanilla fertility {s.vanilla / 255:F2}  {s.temp:F1} °C  -> {(s.soil ? "soil" : "vanilla")}");
    Check(!s.soil, name + " stays desert (aridity " + s.ai.ToString("F2") + ")");
}
var athens = At(37.98, 23.73);
Check(athens.vanilla < 64, "Vanilla's own fertility puts Athens below its soil threshold (the reported bug)");
// rules 2: ground columns leave the same deserts without topsoil and keep it on the semi-arid land (no temperature test)
Check(SoilFertility.AridGround(49, 0) && !SoilFertility.AridGround(50, 0) && !SoilFertility.AridGround(37.5, 1), "Real desert below an index of 0.2, summer drought undone");
foreach (var (name, lat, lon) in desert) { var c = data.SampleClimate(lat, lon); Check(SoilFertility.AridGround(c.Rain, c.DrySummer), name + " is a real desert: no topsoil in ground columns"); }
foreach (var (name, lat, lon) in soil) { var c = data.SampleClimate(lat, lon); Check(!SoilFertility.AridGround(c.Rain, c.DrySummer), name + " keeps its topsoil in ground columns"); }
// a river's green belt (TerrainModel.RiparianRain lifts the rain towards 145) is no desert
Check(!SoilFertility.AridGround(5 + (145 - 5) * .5, 0), "Half way into the Nile's green belt is no desert");
// rules 3: arid land in a river's natural flood keeps its topsoil (FloodplainGrid; tests/FloodplainTests checks the grid)
Check(SoilFertility.RulesVersion >= 3, "New worlds get the floodplain rule (soil rules 3) and with it the desert rule (2)");

// ---------------------------------------------------------------- ranges step 5a: tall grass kept on dry land (ground-cover.json)
var cover = new GroundCover(File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-cover.json")));
bool Close(double a, double b) => Math.Abs(a - b) < 1e-9;
Check(Close(cover.TallGrassKept(.2), .15) && Close(cover.TallGrassKept(.3), .3) && Close(cover.TallGrassKept(.5), .7) && Close(cover.TallGrassKept(.75), 1),
    "Ground cover knots read as written");
Check(cover.TallGrassKept(.01) == 0 && cover.TallGrassKept(0) == 0 && cover.TallGrassKept(5) == 1, "End knots hold beyond the ends");
for (double ai = .02; ai < 3; ai *= 1.05) Check(cover.TallGrassKept(ai * 1.05) >= cover.TallGrassKept(ai), "Wetter land never keeps less grass (" + ai.ToString("F3") + ")");
Check(Close(cover.TallGrassKept(50, 0), cover.TallGrassKept(.2)), "Rain 50 is an aridity of 0.2 for the grass, as for the soil");
// the hash keeps the share it is given, and the same columns every time
foreach (double share in new[] { .15, .5, .7 })
{
    int kept = 0, n = 0;
    for (int x = -300; x < 300; x++) for (int z = -300; z < 300; z++) { n++; if (GroundCover.Keeps(x, z, share)) kept++; }
    Check(Math.Abs((double)kept / n - share) < .005, $"Keeps {share:P0} of columns (got {(double)kept / n:P2})");
}
Check(GroundCover.Keeps(1234, -5678, .5) == GroundCover.Keeps(1234, -5678, .5) && GroundCover.Keeps(7, 7, 1) && !GroundCover.Keeps(7, 7, 0), "Same column, same answer");
double Grass(double lat, double lon) { var c = data.SampleClimate(lat, lon); return cover.TallGrassKept(c.Rain, c.DrySummer); }
foreach (var (name, lat, lon, lo, hi) in new (string, double, double, double, double)[]
{
    ("Tucson", 32.22, -110.97, .15, .3), ("El Paso", 31.76, -106.49, .15, .3), ("Alice Springs", -23.7, 133.88, .15, .3), ("Murcia", 37.99, -1.13, .15, .3),
    ("Kazakh steppe", 50.3, 68.0, .4, .6), ("Athens", 37.98, 23.73, .4, .6), ("Madrid", 40.42, -3.70, .55, .75), ("Seville", 37.39, -5.98, .55, .75),
    ("Denver", 39.74, -104.99, .8, .95), ("Crimea steppe", 45.3, 34.0, .8, .95),
    ("Riga", 56.95, 24.1, 1, 1), ("Paris", 48.86, 2.35, 1, 1), ("Pampas", -35.5, -60.0, 1, 1), ("Hungarian Puszta", 47.5, 21.0, 1, 1),
})
{
    double g = Grass(lat, lon);
    Console.WriteLine($"{name,-15} tall grass kept {g:P0}");
    Check(g >= lo - 1e-9 && g <= hi + 1e-9, $"{name} keeps {lo:P0}-{hi:P0} of vanilla's tall grass (got {g:P0})");
}
// ---------------------------------------------------------------- soil rules 4: Earth soil (decision 0105, EA-0199)
{
    string rules4 = File.ReadAllText(Path.Combine(root, "assets/earth/config/soil-rules-v4.json"));
    var ts = new Topsoil(rules4, null, 1);
    const int V = Topsoil.VanillaTiers, R = Topsoil.RealisticTiers;
    Topsoil.Tier D(int tiers, string cls, bool arid = false, bool flood = false, double temp = 10, double wet = 0, bool dune = false, double warm = 20)
        => ts.Decide(tiers, new Topsoil.Place { Class = cls, Arid = arid, Flood = flood, Temperature = temp, Dune = dune, WarmestMonth = warm });
    Check(ts.Version == 4 && Topsoil.RulesAsset(4).EndsWith("/soil-rules-v4.json") && SoilFertility.RulesVersion == 3, "A world saved with soil rules 4 reads its own table; they follow rules 3");
    // the class table of section 4.1 (graded with the author, 19 November 2026)
    Check(D(R, "Chernozems") == Topsoil.Tier.BlackEarth && D(V, "Chernozems") == Topsoil.Tier.High, "Chernozems: black earth (realistic), high (vanilla tiers)");
    Check(D(R, "Phaeozems") == Topsoil.Tier.High && D(V, "Phaeozems") == Topsoil.Tier.High, "Phaeozems high in both");
    Check(D(R, "Nitisols") == Topsoil.Tier.High && D(V, "Nitisols") == Topsoil.Tier.Medium && D(R, "Andosols") == Topsoil.Tier.High && D(V, "Andosols") == Topsoil.Tier.Medium,
        "Nitisols and Andosols high (realistic), medium (vanilla tiers)");
    foreach (var c in new[] { "Cambisols", "Luvisols", "Kastanozems", "Vertisols", "Umbrisols", "Fluvisols" })
        Check(D(R, c) == Topsoil.Tier.Medium && D(V, c) == Topsoil.Tier.Medium, c + " medium in both");
    // Podzols low in both: poor, but farmed for centuries with manure (the author's rc.14 look near Riga, 21 November 2026)
    foreach (var c in new[] { "Acrisols", "Cryosols", "Regosols", "Calcisols", "Albeluvisols", "Gleysols", "Lixisols", "Alisols", "Planosols", "Solonetz", "Stagnosols", "Podzols" })
        Check(D(R, c) == Topsoil.Tier.Low && D(V, c) == Topsoil.Tier.Low, c + " low in both");
    foreach (var c in new[] { "Ferralsols", "Arenosols", "Leptosols", "Plinthosols", "Durisols", "Histosols" })
        Check(D(R, c) == Topsoil.Tier.Barren && D(V, c) == Topsoil.Tier.Low, c + " barren (realistic), low (vanilla tiers)");
    Check(D(R, "Gypsisols") == Topsoil.Tier.Barren && D(V, "Solonchaks") == Topsoil.Tier.Barren, "Gypsum and salt soils barren in both");
    // vanilla tiers: barren only on inhospitable land
    // vanilla tiers: barren only on inhospitable land; polar and alpine ground (beyond the tree line) barren in both sets
    foreach (var c in new[] { "Cambisols", "Leptosols", "Andosols", "Cryosols", "Chernozems" })
        Check(D(V, c, warm: ts.TundraWarmestBelow - .5) == Topsoil.Tier.Barren && D(R, c, warm: ts.TundraWarmestBelow - .5) == Topsoil.Tier.Barren, c + " beyond the tree line barren");
    Check(D(V, "Leptosols", warm: ts.TundraWarmestBelow + .5) == Topsoil.Tier.Low && D(V, "Cryosols", warm: 16) == Topsoil.Tier.Low && D(V, "Andosols", warm: 12) == Topsoil.Tier.Medium,
        "Below the tree line thin soils and permafrost soils keep their class's tier (vanilla tiers)");
    Check(D(V, "Cambisols", warm: double.NaN) == Topsoil.Tier.Medium, "An unknown warmest month never makes barren ground");
    Check(D(V, "Arenosols", dune: true) == Topsoil.Tier.Barren && D(V, "Arenosols") == Topsoil.Tier.Low && D(V, "Cambisols", dune: true) == Topsoil.Tier.Medium,
        "Dune sand barren, other sands low; a mapped dune unit does not touch other classes");
    // deserts, floods and oases
    foreach (var c in new[] { "Calcisols", "Cambisols", "Chernozems", "Leptosols" })
        Check(D(R, c, arid: true) == Topsoil.Tier.None && D(V, c, arid: true) == Topsoil.Tier.None, "Arid " + c + ": no topsoil");
    Check(D(R, "Fluvisols", arid: true, flood: true) == Topsoil.Tier.High && D(V, "Fluvisols", arid: true, flood: true) == Topsoil.Tier.High, "River silt in a flood high");
    foreach (var c in new[] { "Leptosols", "Arenosols", "Calcisols", "Regosols", "Podzols" })
        Check(D(R, c, arid: true, flood: true) == Topsoil.Tier.Medium && D(V, c, arid: true, flood: true) == Topsoil.Tier.Medium, "Fresh river silt at least medium over " + c);
    Check(D(R, "Solonchaks", arid: true, flood: true) == Topsoil.Tier.Low && D(V, "Gypsisols", arid: true, flood: true) == Topsoil.Tier.Low, "Salty silt low");
    Check(D(R, "Chernozems", flood: true) == Topsoil.Tier.BlackEarth && D(R, "Cambisols", flood: true) == Topsoil.Tier.Medium, "A flood never lowers a tier");
    Check(D(R, "Calcisols", arid: true, wet: 1) == Topsoil.Tier.None && D(V, "Fluvisols", arid: true, wet: 1) == Topsoil.Tier.None,
        "Arid ground outside a flood has none, whatever wetland GLWD's 0.1° cell holds (rc.12's oasis rule drew straight edges)");
    // where the rule says nothing: vanilla's rule (soil rules 3)
    Check(D(R, "Cambisols", temp: SoilFertility.MinTemperature - .5) == Topsoil.Tier.Vanilla && D(R, null) == Topsoil.Tier.Vanilla && D(Topsoil.ClimateOnly, "Chernozems") == Topsoil.Tier.Vanilla,
        "Colder than vanilla's grassed topsoil, unmapped or climate only: vanilla's rule");
    Check(D(V, "Nonexistentsols") == Topsoil.Tier.Low && D(R, "Nonexistentsols") == Topsoil.Tier.Low, "An unknown class takes the default");
    // every class SoilGrids maps has its own rule, and vanilla tiers never reach black earth
    var wrb = new[] { "Acrisols", "Albeluvisols", "Alisols", "Andosols", "Arenosols", "Calcisols", "Cambisols", "Chernozems", "Cryosols", "Durisols", "Ferralsols", "Fluvisols",
        "Gleysols", "Gypsisols", "Histosols", "Kastanozems", "Leptosols", "Lixisols", "Luvisols", "Nitisols", "Phaeozems", "Planosols", "Plinthosols", "Podzols", "Regosols",
        "Solonchaks", "Solonetz", "Stagnosols", "Umbrisols", "Vertisols" };
    string unknown = null;
    ts.UnknownClass += n => unknown = n;
    foreach (var c in wrb)
        foreach (bool arid in new[] { false, true }) foreach (bool flood in new[] { false, true }) foreach (bool dune in new[] { false, true }) foreach (double t in new[] { -9.0, -6.0, 0.5, 10.0 }) foreach (double warm in new[] { 5.0, 20.0 })
        {
            var v = D(V, c, arid, flood, t, 0, dune, warm);
            Check(v != Topsoil.Tier.BlackEarth && v != Topsoil.Tier.Vanilla, c + ": vanilla tiers stay within barren to high");
        }
    Check(unknown == null, "Every SoilGrids class has a rule (" + unknown + " has none)");
    // the layers' fertility against vanilla's blocklayers.json (1.22.7): low topsoil from 0.25, low subsoil 0.3, medium topsoil 0.5,
    // medium subsoil 0.6; no soil layer below 0.22
    int F(Topsoil.Tier t) => ts.LayerFertility(t, 0);
    Check(F(Topsoil.Tier.Barren) >= 77 && F(Topsoil.Tier.Barren) < 128 && F(Topsoil.Tier.Low) >= 77 && F(Topsoil.Tier.Low) < 128, "Barren and low are laid as low topsoil over low subsoil");
    Check(F(Topsoil.Tier.Medium) >= 153, "Medium is laid as medium topsoil over medium subsoil (a forest floor lies on medium soil)");
    Check(F(Topsoil.Tier.High) >= 153 && F(Topsoil.Tier.BlackEarth) >= 153, "High and black earth are laid as medium over medium subsoil");
    Check(ts.LayerFertility(Topsoil.Tier.None, 200) < 56 && ts.LayerFertility(Topsoil.Tier.None, 20) == 20 && ts.LayerFertility(Topsoil.Tier.Vanilla, 123) == 123,
        "No topsoil lies below vanilla's soil layer; vanilla's rule passes through");
    Check(Topsoil.Swapped(Topsoil.Tier.Barren) && Topsoil.Swapped(Topsoil.Tier.High) && Topsoil.Swapped(Topsoil.Tier.BlackEarth)
        && !Topsoil.Swapped(Topsoil.Tier.Low) && !Topsoil.Swapped(Topsoil.Tier.Medium) && !Topsoil.Swapped(Topsoil.Tier.None) && !Topsoil.Swapped(Topsoil.Tier.Vanilla),
        "The pass swaps only the tiers vanilla's layers never lay");
    Check(string.Join(",", Topsoil.BlockCodes) == "verylow,low,medium,compost,high", "Tiers in the soil blocks' fertility codes, poorest first");
    Check(ts.FloodRain >= .12 && ts.FloodRain < .33, "A flood's rain lays grassed soil (vanilla's 0.12) without passing for a wet climate (0.33)");
    // the 2' maps and the dune unit come from the data store; the 30" set is optional
    var tiles = Topsoil.TileList(rules4);
    Check(tiles.Count(x => x.File != null) == 1 && tiles.Single(x => x.File != null).Optional && tiles.Where(x => x.Asset != null).All(x => !x.Optional), "Only the 30\" set is optional");
}
// ---------------------------------------------------------------- soil rules 5: great floodplains are rich (decision 0164, EA-0495)
{
    const string GreatPlains = "earth:config/great-floodplains.bin";
    string Rules(int v) => File.ReadAllText(Path.Combine(root, "assets/earth/config/soil-rules-v" + v + ".json"));
    var four = new Topsoil(Rules(4), null, 1);
    var five = new Topsoil(Rules(5), null, 1);
    Check(five.Version == Topsoil.RulesVersion && Topsoil.RulesAsset(Topsoil.RulesVersion).EndsWith("/soil-rules-v5.json"), "New worlds read soil rules 5");
    Topsoil.Place Column(string cls, bool plain, double year = 15, double warm = 25, bool arid = false, bool flood = false, bool dune = false)
        => new() { Class = cls, GreatFloodplain = plain, Temperature = year, WarmestMonth = warm, Arid = arid, Flood = flood, Dune = dune };
    var sets = new[] { Topsoil.VanillaTiers, Topsoil.RealisticTiers };
    var rich = new[] { "Fluvisols", "Cambisols", "Luvisols", "Vertisols", "Kastanozems", "Umbrisols", "Gleysols", "Acrisols", "Alisols", "Lixisols", "Calcisols", "Regosols", "Planosols", "Stagnosols", "Albeluvisols", "Leptosols" };
    var same = new[] { "Chernozems", "Phaeozems", "Solonchaks", "Gypsisols", "Solonetz", "Arenosols", "Histosols", "Podzols", "Ferralsols", "Plinthosols", "Durisols", "Cryosols" };
    foreach (int set in sets)
    {
        foreach (var c in rich)
            Check(five.Decide(set, Column(c, true)) == Topsoil.Tier.High && five.Decide(set, Column(c, true, arid: true, flood: true)) == Topsoil.Tier.High, c + " on a great floodplain high, in wet land and dry");
        foreach (var c in same)
            Check(five.Decide(set, Column(c, true)) == four.Decide(set, Column(c, false)), c + " on a great floodplain as before");
        Check(five.Decide(set, Column("Arenosols", true, dune: true)) == Topsoil.Tier.Barren, "Dunes beside a great river stay barren");
        Check(five.Decide(set, Column("Cambisols", true, arid: true)) == Topsoil.Tier.None, "Desert that the flood does not reach stays bare");
        Check(five.Decide(set, Column("Fluvisols", false)) == Topsoil.Tier.High && five.Decide(set, Column("Fluvisols", false, 0, 18)) == Topsoil.Tier.Medium && five.Decide(set, Column("Fluvisols", false, warm: double.NaN)) == Topsoil.Tier.Medium,
            "River silt high where it is warm, medium in the cold and where the warmest month is unknown");
        var edge = Column("Cambisols", true, arid: true, flood: true); edge.EdgeMost = Topsoil.Tier.Low;
        Check(five.Decide(set, edge) == Topsoil.Tier.Low, "The soil still thins out where a desert river's flood ends");
        // everything else as rules 4 decide it, and rules 4 don't know the new input
        foreach (var c in rich.Concat(same).Append(null)) foreach (bool arid in new[] { false, true }) foreach (bool flood in new[] { false, true }) foreach (bool dune in new[] { false, true })
            foreach (var (year, warm) in new[] { (-12.0, 15.0), (-9, 5), (-5, 12), (0, 18), (9, 18), (26, 28) })
            {
                Topsoil.Tier Four(bool plain) => four.Decide(set, Column(c, plain, year, warm, arid, flood, dune));
                Topsoil.Tier Five(bool plain) => five.Decide(set, Column(c, plain, year, warm, arid, flood, dune));
                Check(Four(true) == Four(false), c + ": soil rules 4 know no great floodplains");
                Check(Five(true) >= Four(false) && Five(false) >= Four(false), c + ": rules 5 never lower a soil");
                if (c != "Fluvisols") Check(Five(false) == Four(false), c + " away from a great river as before");
            }
    }
    // four months of 10 °C: the boreal climate begins there
    foreach (var (name, year, warm) in new[] { ("Surgut", -2.5, 17.5), ("Yakutsk", -9.0, 19.5), ("Fairbanks", -2.5, 17.0), ("Norman Wells", -5.5, 17.0) }) Check(Topsoil.Warmth(year, warm) < five.WarmFrom, name + " is cold");
    foreach (var (name, year, warm) in new[] { ("Riga", 6.5, 18.0), ("Minneapolis", 7.5, 23.0), ("Khabarovsk", 2.5, 21.0), ("Dhaka", 26.0, 29.0) }) Check(Topsoil.Warmth(year, warm) >= five.WarmFrom, name + " is warm");
    Check(!Rules(4).Contains("greatFloodplain") && Rules(5).Contains("\"greatFloodplains\": \"" + GreatPlains + "\""), "Only soil rules 5 name the map of great floodplains");
    // the map itself (tools/FloodplainBake): the middle of the great plains is on it, dry and wet; uplands, deserts and the cold north are not
    var clock = System.Diagnostics.Stopwatch.StartNew();
    byte[] file = File.ReadAllBytes(Path.Combine(root, "assets", "earth", GreatPlains.Split(':')[1]));
    long before = GC.GetTotalMemory(true);
    clock.Restart();
    var plains = FloodReach.Read(file);
    clock.Stop();
    Console.WriteLine($"great-floodplains.bin: {file.Length:N0} bytes, read in {clock.ElapsedMilliseconds} ms, {(GC.GetTotalMemory(true) - before) / 1e6:0.0} MB in memory");
    Check(file.Length < 3_000_000, "The map of great floodplains stays small");
    var ground = new Topsoil(Rules(5), null, 1) { GreatFloodplains = plains };
    foreach (var (name, lat, lon) in new[] { ("Nile delta", 30.85, 31.00), ("Nile delta's east", 30.85, 31.80), ("Beni Suef, Nile", 29.07, 31.08), ("Sindh", 26.00, 68.30), ("Hilla, Mesopotamia", 32.50, 44.60), ("Jianghan", 30.20, 113.00),
        ("Bengal", 23.50, 89.80), ("Mekong delta", 10.20, 105.60), ("Ganges at Patna", 25.68, 85.20), ("Mississippi at Clarksdale", 34.25, -90.70), ("Po at Cremona", 45.05, 10.10) })
        Check(ground.OnGreatFloodplain(lat, lon), name + " is on a great floodplain");
    foreach (var (name, lat, lon) in new[] { ("Poltava", 49.60, 34.55), ("Western Desert", 26.5, 28.5), ("Amazon upland", -5.5, -66.5), ("Deccan", 18.0, 76.0), ("Goettingen", 51.53, 9.93),
        ("Surgut, Ob", 61.20, 73.40), ("Yakutsk, Lena", 62.00, 129.80), ("Fort Yukon", 66.50, -145.20), ("Mackenzie delta", 68.40, -134.50),
        // level land that a flood of an endless reach came to along a contour (FloodBake.FallGrowth): 130 km from the Sutlej, 85 km from the Ravi, 250 km from the Amu Darya
        ("south of the Sutlej", 29.80, 75.20), ("between Ravi and Sutlej", 31.05, 73.34), ("Karakum", 39.40, 58.00) })
        Check(!ground.OnGreatFloodplain(lat, lon), name + " is on none");
}
// ---------------------------------------------------------------- soil edges (EA-0469): the map's straight cell sides wander by blocks
{
    string rules4 = File.ReadAllText(Path.Combine(root, "assets/earth/config/soil-rules-v4.json"));
    Topsoil Soil(bool wanders) => new(rules4, new GroundData(), 7) { WandersAtEdges = wanders };
    Topsoil still = Soil(false), now = Soil(true);
    Check(still.AskedAt(1234, -77, 4447) == (1234, -77), "Soil edge rules 0 ask at the block itself");
    foreach (double perDegree in new[] { 1112.0, 4447, 11119 })
    {
        // a map border along x = 0: how long does the border run straight, and does it stay near its place?
        double most = 0;
        int run = 0, longest = 0, at = int.MinValue, turns = 0;
        for (int z = 0; z < 4000; z++)
        {
            int edge = Enumerable.Range(-40, 80).First(x => now.AskedAt(x, z, perDegree).X >= 0);
            most = Math.Max(most, Math.Abs(edge));
            if (edge != at) turns++; run = edge == at ? run + 1 : 1; at = edge; longest = Math.Max(longest, run);
        }
        double cell = perDegree / 120;
        Console.WriteLine($"cells of {cell:0} blocks: a straight border wanders up to {most:0} blocks, at most {longest} in one line, {4000.0 / turns:0.0} on average");
        Check(longest <= 30 && turns > 1000 && most <= 17 && most >= 3 && most <= .6 * cell + 3.5, $"A straight border wanders ({longest} in line, {most} blocks away, cells of {cell:0})");
    }
}
Console.WriteLine($"SoilTests: {passed} checks passed");
return 0;
