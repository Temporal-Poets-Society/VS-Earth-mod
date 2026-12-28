using EarthMap.Core;

namespace GroundCheck;

/// <summary>
/// The reference classes a column is compared in (plan section 6.1): every Earth material and every source's layer words
/// map to one of them. The measured sources are mapped in tools/ground/build_reference.py; Earth's materials in Core's
/// <see cref="MaterialClasses"/>, the one table the game's ground rules 3 rounds by too.
/// </summary>
static class Classes
{
    public const string Topsoil = MaterialClasses.Topsoil, Peat = MaterialClasses.Peat, Clay = MaterialClasses.Clay, Silt = MaterialClasses.Silt,
        Sand = MaterialClasses.Sand, Gravel = MaterialClasses.Gravel, Till = MaterialClasses.Till, Colluvium = MaterialClasses.Colluvium,
        Weathered = MaterialClasses.Weathered, Laterite = MaterialClasses.Laterite, Calcrete = MaterialClasses.Calcrete,
        Gypsum = MaterialClasses.Gypsum, Salt = MaterialClasses.Salt, Ash = MaterialClasses.Ash, Ooze = MaterialClasses.Ooze,
        Bedrock = MaterialClasses.Bedrock, Unknown = MaterialClasses.Unknown;

    public static readonly string[] All = MaterialClasses.All;

    /// <summary>The class of one of Earth's ground materials (ground-rules-v1.json "materials"); rocks are bedrock.</summary>
    public static string OfEarth(string material) => MaterialClasses.Of(material);

    /// <summary>Whether a class is loose ground a player digs with a shovel (everything but bedrock).</summary>
    public static bool Loose(string cls) => MaterialClasses.Loose(cls);
}

/// <summary>
/// The kinds of landscape scores are added up by (plan section 6.2), computed from the same data the generator reads:
/// ice history, permafrost, climate group and landform.
/// </summary>
static class Landscape
{
    /// <summary>The ice the world's rules read: rules 1 and 2 the ice sheets only, rules 3 the mountain glaciers too.</summary>
    public static string Ice(World w, double lat, double lon)
    {
        string g = GroundColumnFacts.Events(w.GroundRules) ? GroundContext.IceHistory(w.Model.DataFor(w.GroundRules), lat, lon, w.Model.Seed)
            : w.Model.Data.TryCategory(GroundFields.Glaciation, lat, lon, w.Model.Seed, out var s, out _) ? s : null;
        return g is "lgm" or "older" ? g : "never";
    }

    public static string Climate(World w, double lat, double lon, double elev)
    {
        var cs = w.Data.SampleClimate(lat, lon);
        if (double.IsNaN(cs.TMean)) return "unknown";
        double lapse = 0.0065 * Math.Max(0, elev);
        double warm = cs.TWarm - lapse, cold = cs.TCold - lapse;
        if (warm < 10) return "polar";
        if (SoilFertility.AridGround(cs.Rain, cs.DrySummer, cs.PenmanFactor)) return "arid";
        if (cold >= 18) return "tropical";
        if (cold < -3) return "cold";
        return "temperate";
    }

    /// <summary>Crest (well above the ground around it or steep), valley floor (well below it), slope, plain.</summary>
    public static string Landform(World w, in GroundPlace p) => w.Model.Rules3.LandformOf(p);

    public static string Kind(World w, double lat, double lon, in GroundPlace p, bool frozen)
        => $"{Ice(w, lat, lon)}/{(frozen ? "frozen" : "unfrozen")}/{Climate(w, lat, lon, p.Elevation)}/{Landform(w, p)}";
}
