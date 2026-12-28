using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap.Core;

// ER-10 (code review 14 November 2026): TerrainRules' facts against the comparisons they replaced. Each line says the fact,
// its family and the first version that turns it on, written from the code before it moved (TerrainModel's raw tests, e.g.
// "ChannelRules >= MouthChannelRules" with MouthChannelRules 3). Every version 0..12 of the fact's family, with the other
// families at 0 and at 12, must give exactly "version >= first". A fact added to TerrainRules without a line here fails.
// (Decision 0122) The facts of versions no world this build runs holds are gone with their code: the generation fixes,
// shore material, detail, real lapse, arid rivers, geothermal activity, channel rules 3-5 (one with Dredged), GLO-90 rules 2-4.
int checks = 0, failures = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }

var table = new (string Fact, string Family, int From)[]
{
    ("Dredged", "Channel", 1),
    ("OneLapse", "GenFix", 6), ("DryLandBelowSea", "GenFix", 6),
    ("SeaOf1318", "Works", 3), ("IslandsOf1318", "Works", 4), ("ShoresOf1318", "Works", 6),
    ("FineBounded", "Fine", 5),
    ("SummitRestore", "Summit", 2), ("CoarseHeights", "Coarse", 1),
    ("RealRain", "Climate", 3), ("SolvedFlow", "Flow", 1),
    ("CoursesOffLakes", "Lake", 1), ("RealLakeDepths", "Lake", 1),
    ("LakeSeaDepths", "Lake", 2), ("LakeTroughs", "Lake", 2), ("CourseLakeLevels", "Lake", 3),
};
string[] families = { "Channel", "GenFix", "Works", "Shore", "Fine", "Summit", "Detail", "Coarse", "Climate", "Arid", "Flow", "Geothermal", "Lake" };
TerrainRules Make(string family, int version, int others)
{
    object r = new TerrainRules();
    foreach (var f in families)
        typeof(TerrainRules).GetProperty(f).SetValue(r, f == family ? version : others);
    return (TerrainRules)r;
}
var facts = typeof(TerrainRules).GetProperties().Where(p => p.PropertyType == typeof(bool)).Select(p => p.Name).ToHashSet();
Check(facts.SetEquals(table.Select(t => t.Fact)), "every fact of TerrainRules has a line in the table, and no line names a missing one: "
    + string.Join(", ", facts.Except(table.Select(t => t.Fact)).Concat(table.Select(t => t.Fact).Except(facts))));
Check(families.ToHashSet().SetEquals(typeof(TerrainRules).GetProperties().Where(p => p.PropertyType == typeof(int)).Select(p => p.Name)),
    "the families are TerrainRules' int properties");
foreach (var (fact, family, from) in table)
{
    var prop = typeof(TerrainRules).GetProperty(fact);
    foreach (int others in new[] { 0, 12 })
        for (int v = 0; v <= 12; v++)
        {
            bool got = (bool)prop.GetValue(Make(family, v, others));
            Check(got == v >= from, $"{fact}: {family} {v} (others {others}) gives {got}, expected {v >= from}");
        }
}
// the constants the facts name (the comparisons named them before)
Check(TerrainModel.RealLapseRules == 2 && TerrainRules.RealRainRules == 3 && TerrainModel.GenFixRulesVersion == 6 && TerrainRules.OneLapseGenFix == 6 && TerrainModel.ChannelRulesVersion == 5,
    "the named versions behind the facts");

// EA-0255: one lapse. Generation fixes 6 take ClimateSampler.Lapse in every reader: land below sea level warmer, down to
// -500 m; before, each reader keeps its own floor exactly (sea level for the ground pass and the open land, none for the
// guards, the ponds and ClimateAt)
{
    double[] elevations = { 1234.5, 300, 1, 0, -0.0, -1e-9, -28, -154, -430, -499.999, -500, -500.001, -1000, -4000, -1e5, double.NaN,
        double.NegativeInfinity, double.PositiveInfinity };
    bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
    foreach (double e in elevations)
    {
        Check(Same(ClimateSampler.Lapse(e, false, ClimateSampler.SeaLevelFloor), 0.0065 * Math.Max(0, e)), $"lapse before fixes 6, sea-level floor, {e} m: as before");
        Check(Same(ClimateSampler.Lapse(e, false, ClimateSampler.NoFloor), 0.0065 * e), $"lapse before fixes 6, no floor, {e} m: as before");
        Check(Same(ClimateSampler.Lapse(e, true, ClimateSampler.SeaLevelFloor), ClimateSampler.Lapse(e))
            && Same(ClimateSampler.Lapse(e, true, ClimateSampler.NoFloor), ClimateSampler.Lapse(e)), $"lapse with fixes 6, {e} m: the one lapse whatever the floor before");
        Check(Same(TerrainModel.MinLandElevation, ClimateSampler.MinLandElevation) && Same(ClimateSampler.Lapse(e), 0.0065 * Math.Max(e, -500)),
            $"the one lapse at {e} m floors at -500 m (TrueTemperature's rule)");
    }
    Check(Math.Abs(ClimateSampler.Lapse(-430) + 2.795) < 1e-12 && ClimateSampler.Lapse(-4000) == ClimateSampler.Lapse(-500),
        "the Dead Sea's shore is 2.8 °C warmer than sea level; the sea floor no warmer than -500 m");
    var m5 = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
    m5.GenFixRules = 5;
    var m6 = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
    m6.GenFixRules = TerrainModel.GenFixRulesVersion;
    // the Dead Sea's shore: before, the ground pass and the open land saw sea level's warmth and the ponds and guards 2.8 °C more
    Check(m5.LapseOf(-430, ClimateSampler.SeaLevelFloor) == 0 && Math.Abs(m5.LapseOf(-430, ClimateSampler.NoFloor) + 2.795) < 1e-12,
        "generation fixes 5: the readers disagree below sea level, as saved worlds keep it");
    Check(m6.LapseOf(-430, ClimateSampler.SeaLevelFloor) == m6.LapseOf(-430, ClimateSampler.NoFloor)
        && m6.LapseOf(-430, ClimateSampler.NoFloor) == ClimateSampler.Lapse(-430) && m6.LapseOf(500, ClimateSampler.SeaLevelFloor) == m5.LapseOf(500, ClimateSampler.SeaLevelFloor),
        "generation fixes 6: every reader takes the same lapse below sea level (EA-0255)");
}

// TerrainModel's int properties read and write the record (as BuildModel, the server's attach steps and the tests set them)
var model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
var pairs = new (string Property, string Family)[]
{
    ("ChannelRules", "Channel"), ("GenFixRules", "GenFix"), ("WorksRules", "Works"), ("ShoreRules", "Shore"), ("FineRules", "Fine"),
    ("SummitRules", "Summit"), ("DetailRules", "Detail"), ("CoarseRules", "Coarse"), ("ClimateRules", "Climate"),
    ("AridRiverRules", "Arid"), ("FlowRules", "Flow"), ("GeothermalRules", "Geothermal"), ("LakeRules", "Lake"),
};
int n = 1;
foreach (var (prop, family) in pairs) typeof(TerrainModel).GetProperty(prop).SetValue(model, n++);
n = 1;
foreach (var (prop, family) in pairs)
{
    int want = n++;
    Check((int)typeof(TerrainModel).GetProperty(prop).GetValue(model) == want && (int)typeof(TerrainRules).GetProperty(family).GetValue(model.Rules) == want,
        $"TerrainModel.{prop} is the record's {family}");
}
// EA-0084: the families read by number outside TerrainModel (the *Facts.cs files in the mechanics' Core folders): each fact against its first version, the
// version written from the comparison it replaced; every public bool fact of those classes has a line
var byNumber = new (Type Family, string Fact, int From)[]
{
    (typeof(PoolLayoutFacts), "Rivers", 1), (typeof(PoolLayoutFacts), "DrawnRapids", 11),
    (typeof(AlpineSurfaceFacts), "Turf", 1),
    (typeof(ZoneFacts), "Zones", 1),
    (typeof(GeologyFacts), "CoveredFill", 3), (typeof(GeologyFacts), "ReliefInMetres", 3), (typeof(GeologyFacts), "CrystallineGalena", 3), (typeof(GeologyFacts), "FineRock", 4),
    (typeof(GeologyFacts), "RockLayers", 5), (typeof(GeologyFacts), "AndalusiteProfiles", 5), (typeof(GeologyFacts), "MalachiteHosts", 5), (typeof(GeologyFacts), "RockWhereUnmapped", 7),
    (typeof(GroundColumnFacts), "Columns", 1), (typeof(GroundColumnFacts), "Events", 3), (typeof(GroundColumnFacts), "RockBelowHandOff", 4),
    (typeof(GroundColumnFacts), "AcrossDateLine", 4), (typeof(GroundColumnFacts), "CodedInterpolation", 4), (typeof(GroundColumnFacts), "WideColumns", 4), (typeof(GroundColumnFacts), "ClaySubsoil", 5),
    (typeof(OreLayerFacts), "Layers", 1), (typeof(OreLayerFacts), "FrozenPlacers", 5), (typeof(OreLayerFacts), "LateriteKaolin", 5),
    (typeof(OreLayerFacts), "EvaporiteBasins", 5), (typeof(OreLayerFacts), "LimoniteBogIron", 5), (typeof(OreLayerFacts), "GroundInputs", 6),
    (typeof(BauxiteFacts), "Chosen", 1), (typeof(BauxiteFacts), "Deposits", 1), (typeof(BauxiteFacts), "RockAluminosilicates", 1), (typeof(BauxiteFacts), "Crafting", 1),
};
foreach (var family in byNumber.Select(b => b.Family).Distinct())
{
    var named = family.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(bool)).Select(m => m.Name).ToHashSet();
    Check(named.SetEquals(byNumber.Where(b => b.Family == family).Select(b => b.Fact)), family.Name + ": every fact has a line, and no line names a missing one");
}
foreach (var (family, fact, from) in byNumber)
    for (int v = 0; v <= 14; v++)
        Check((bool)family.GetMethod(fact).Invoke(null, new object[] { v }) == v >= from, $"{family.Name}.{fact}({v}) is {v >= from}");
for (int v = 0; v <= 14; v++)
    Check(PoolLayoutFacts.RiverQueryVersion(v) == (v >= 11 ? 3 : v >= 1 ? 2 : 0), $"PoolLayoutFacts.RiverQueryVersion({v}): 3 for layout 11, 2 for 10, 0 without rivers");
Check(RiverNetwork.PoolLayoutVersion == 11 && MountainEcology.SurfaceVersion == 2 && ShoreZones.RulesVersion == 2 && ClimateZones.RulesVersion == 5 && Geothermal.RulesVersion == 6
    && ShoreMaterial.RulesVersion == 3 && RegionalGeologyCatalog.RulesVersion == 7 && GroundColumns.RulesVersion == 5 && OreLayers.RulesVersion == 6
    && OreLayers.AluminosilicateVersion == 4 && OreLayers.FrozenPlacerVersion == 5 && OreLayers.LateriteKaolinVersion == 5 && OreLayers.GroundInputsVersion == 6,
    "each family's newest is its last fact's version");
// EA-0182, decision 0117: one rock under the deep ocean, from the shelf break (a seabed 200 m down), not under lakes
Check(DeepOcean.RulesVersion == 1 && DeepOcean.ShelfBreakMetres == 200 && DeepOcean.Plain(1, TerrainColumns.WaterSea, -3326) && DeepOcean.Plain(1, TerrainColumns.WaterSea, -200)
    && !DeepOcean.Plain(1, TerrainColumns.WaterSea, -199) && !DeepOcean.Plain(1, TerrainColumns.WaterLake, -1187) && !DeepOcean.Plain(1, TerrainColumns.WaterNone, -400)
    && !DeepOcean.Plain(0, TerrainColumns.WaterSea, -3326), "deep ocean: sea over a seabed at least 200 m down, under rules 1 only; lakes and dry land below sea level are not");

Console.WriteLine(failures == 0 ? $"TerrainRulesTests: {checks} checks passed" : $"TerrainRulesTests: {failures} of {checks} checks failed");
return failures == 0 ? 0 : 1;
