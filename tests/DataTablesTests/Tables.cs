using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// P-D's five tables, K3's four catalogues and V's vegetation tables, found by reflection on a built assembly: each table's accessor (the
/// static field the code reads) and its reader (the method that parses the file), and a canonical dump. Dump format, all
/// little-endian: the table's name as a string, the row count (int32), then per row each field in the order given: a string
/// as its UTF-8 byte length (int32) and bytes (-1 for null), a double as its 64 bits, a float as its 32 bits, an int as
/// int32. A list or array is its count (int32) followed by its elements in order. A string, double or float is itself; a
/// tuple is its items; a dictionary is its entries in enumeration order, each a (key, value) row; other rows and elements
/// use the per-type field names below. The dump's SHA-256 (lower-case hex) is the value compared.
/// </summary>
static class Tables
{
    public sealed record Table(string Name, string Owner, string Field, string ReaderOwner, string Reader, object[] ReaderArgs, bool Core);

    public static readonly Table[] All =
    {
        new("summits", "EarthMap.Core.KnownSummits", "Peaks", "EarthMap.Core.KnownSummits", "ReadPeaks", Array.Empty<object>(), true),
        new("regions", "EarthMap.Core.SpawnSearch", "regions", "EarthMap.Core.SpawnSearch", "ReadRegions", Array.Empty<object>(), true),
        new("anchors", "EarthMap.EarthSpawn", "SpawnAnchors", "EarthMap.EarthSpawn", "ReadAnchors", Array.Empty<object>(), false),
        new("stone.rock", "EarthMap.EarthStoneTextures", "Rocks", "EarthMap.EarthStoneTextures", "ReadStoneList", new object[] { "rock" }, false),
        new("stone.crushed", "EarthMap.EarthStoneTextures", "CrushedTemplates", "EarthMap.EarthStoneTextures", "ReadStoneList", new object[] { "crushed" }, false),
        new("canals", "EarthMap.Core.SeaChannels", "KnownCanals", "EarthMap.Core.SeaChannels", "ReadCanals", Array.Empty<object>(), true),
        new("straits", "EarthMap.Core.NavigableStraits", "Courses", "EarthMap.Core.NavigableStraits", "ReadStraits", Array.Empty<object>(), true),
        new("deltas", "EarthMap.Core.RiverDeltas", "All", "EarthMap.Core.RiverDeltas", "ReadDeltas", Array.Empty<object>(), true),
        new("lake-areas", "EarthMap.Core.LakeDepthData", "AreaDepths", "EarthMap.Core.LakeDepthData", "ReadAreaDepths", Array.Empty<object>(), true),
        // (SU-0013 V-R-Tables, target.md 20.4 and 20.7 items 6-7) V's five data files: every table V-Readers reads from them
        new("tree.eive", Catalog, "EiveRegions", Catalog, "ReadEiveRegions", Array.Empty<object>(), true),
        new("tree.legacy", Picker, "legacyGroups", Picker, "ReadLegacyGroups", Array.Empty<object>(), true),
        Mix("boreal", "Boreal"), Mix("hemiboreal", "Hemiboreal"), Mix("broadleaf", "Broadleaf"), Mix("mediterranean", "Mediterranean"),
        Mix("montane", "Montane"), Mix("hot-dry", "HotDry"), Mix("hemiboreal-regional", "HemiborealRegional"), Mix("boreal-regional", "BorealRegional"),
        new("tree.desert", Picker, "desertTaxa", Picker, "ReadDesertTaxa", Array.Empty<object>(), true),
        Soil("sand-covers", "SandCovers"), Soil("dune-covers", "DuneCovers"), Soil("peat-covers", "PeatCovers"), Soil("clay-covers", "ClayCovers"),
        Soil("sandy-groups", "SandyGroups"), Soil("tight-groups", "TightGroups"), Soil("sandy-top-groups", "SandyTopGroups"),
        Soil("sandy-top-covers", "SandyTopCovers"), Soil("poor-groups", "PoorGroups"), Soil("moderately-poor-groups", "ModeratelyPoorGroups"),
        Soil("light-clay-groups", "AlbeluvisolGroups"), Soil("rich-groups", "RichGroups"), Soil("rich-if-base-groups", "BaseRichGroups"),
        Soil("peat-groups", "PeatGroups"), Soil("clay-groups", "ClayGroups"),
    };

    const string Catalog = "EarthMap.Core.RegionalTreeCatalog", Picker = "EarthMap.Core.RegionalTreePicker", SiteSoil = "EarthMap.Core.SiteSoil";
    static Table Mix(string mix, string field) => new("tree.mix." + mix, Picker, field, Picker, "ReadForestMix", new object[] { mix }, true);
    static Table Soil(string list, string field) => new("soil." + list, SiteSoil, field, SiteSoil, "ReadSoilList", new object[] { list }, true);

    static readonly Dictionary<string, string[]> FieldNames = new()
    {
        ["Peak"] = new[] { "Name", "Lat", "Lon", "Height", "Radius" },
        ["Canal"] = new[] { "Code", "Name", "Course", "Lakes" },
        ["Strait"] = new[] { "Name", "Course" },
        ["Delta"] = new[] { "Name", "SplitLat", "SplitLon", "Branches", "Since" },
        ["Branch"] = new[] { "Name", "MouthLat", "MouthLon", "Share", "Via" },
    };

    public static Table Get(string name) => All.SingleOrDefault(t => t.Name == name) ?? throw new ArgumentException("no table " + name);

    const BindingFlags Statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    public static FieldInfo Accessor(Assembly a, Table t) =>
        a.GetType(t.Owner, true).GetField(t.Field, Statics) ?? throw new MissingFieldException(t.Owner, t.Field);

    public static MethodInfo ReaderMethod(Assembly a, Table t) =>
        a.GetType(t.ReaderOwner, true).GetMethod(t.Reader, Statics) ?? throw new MissingMethodException(t.ReaderOwner, t.Reader);

    /// <summary>The table's rows through its accessor (this runs the owner's type initialiser on first use).</summary>
    public static IList Rows(Assembly a, Table t) => AsRows(Accessor(a, t).GetValue(null));

    /// <summary>A table as rows: a list itself, a dictionary as its (key, value) entries in enumeration order.</summary>
    public static IList AsRows(object table)
    {
        if (table is IList list) return list;
        if (table is IDictionary d)
        {
            var rows = new List<object>();
            foreach (DictionaryEntry e in d) rows.Add((e.Key, e.Value));
            return rows;
        }
        throw new InvalidDataException("a table of type " + (table?.GetType().Name ?? "null"));
    }

    public static string Sha(Table t, IList rows)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms, new UTF8Encoding(false));
        Str(w, t.Name);
        w.Write(rows.Count);
        foreach (var row in rows)
        {
            if (row == null) throw new InvalidDataException($"{t.Name}: a null row");
            foreach (var v in Fields(t, row))
                Value(w, t, v);
        }
        w.Flush();
        return Convert.ToHexString(SHA256.HashData(ms.ToArray())).ToLowerInvariant();
    }

    static void Value(BinaryWriter w, Table t, object value)
    {
        switch (value)
        {
            case string s: Str(w, s); break;
            case double d: w.Write(BitConverter.DoubleToInt64Bits(d)); break;
            case float f: w.Write(BitConverter.SingleToInt32Bits(f)); break;
            case int n: w.Write(n); break;
            case null: Str(w, null); break;
            case IList list:
                w.Write(list.Count);
                foreach (var element in list) Value(w, t, element);
                break;
            case ITuple:
                foreach (var item in Fields(t, value)) Value(w, t, item);
                break;
            default:
                if (!FieldNames.ContainsKey(value.GetType().Name))
                    throw new InvalidDataException($"{t.Name}: a field of type {value.GetType().Name}");
                foreach (var field in Fields(t, value)) Value(w, t, field);
                break;
        }
    }

    static IEnumerable<object> Fields(Table t, object row)
    {
        if (row is string or float) { yield return row; yield break; }
        if (row is ITuple tuple) { for (int i = 0; i < tuple.Length; i++) yield return tuple[i]; yield break; }
        if (!FieldNames.TryGetValue(row.GetType().Name, out var fields))
            throw new InvalidDataException($"{t.Name}: rows of type {row.GetType().Name} need field names");
        foreach (string f in fields)
            yield return (row.GetType().GetField(f, BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingFieldException(row.GetType().Name, f)).GetValue(row);
    }

    static void Str(BinaryWriter w, string s)
    {
        if (s == null) { w.Write(-1); return; }
        var b = Encoding.UTF8.GetBytes(s);
        w.Write(b.Length);
        w.Write(b);
    }

    /// <summary>An assembly in a fresh load context; its references from its own folder, then the game's and the game's Lib.</summary>
    public static Assembly Load(string path, string game)
    {
        string full = Path.GetFullPath(path), dir = Path.GetDirectoryName(full);
        var alc = new AssemblyLoadContext("table-target", isCollectible: false);
        alc.Resolving += (ctx, name) =>
        {
            foreach (string folder in new[] { dir, game, Path.Combine(game, "Lib") })
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                if (File.Exists(candidate)) return ctx.LoadFromAssemblyPath(candidate);
            }
            return null;
        };
        return alc.LoadFromAssemblyPath(full);
    }

    /// <summary>The innermost exception of a type initialiser or a reflected call.</summary>
    public static Exception Inner(Exception e)
    {
        while (e is TypeInitializationException or TargetInvocationException && e.InnerException != null) e = e.InnerException;
        return e;
    }
}
