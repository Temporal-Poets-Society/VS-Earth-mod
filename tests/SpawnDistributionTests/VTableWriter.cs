using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

/// <summary>
/// (SU-0013 V-Data, target.md 20.4 "Data route") Writes V's five data files from a built EarthMap.dll (on the base: its
/// compiled-in tables), in Vo's format (see <see cref="TableWriter"/>). Weights are written as the shortest text that reads
/// back to the same float (binary32), never through a double.
/// <list type="bullet">
/// <item><c>tree-eive-regions-1.tsv</c>: <c>RegionalTreeCatalog.EiveRegions</c>, in array order.</item>
/// <item><c>tree-legacy-groups-1.tsv</c>: <c>RegionalTreePicker.legacyGroups</c>, in insertion order, each group by its
/// <c>GroupNames</c> name.</item>
/// <item><c>tree-forest-mixes-1.tsv</c>: the eight named forest-type arrays, nine weights each in group order.</item>
/// <item><c>tree-desert-taxa-1.tsv</c>: <c>RegionalTreePicker.DesertTree</c>'s taxon tests in their order (the two vanilla
/// generator checks stay in code). Transcribed here and written only when they give the DLL's answer for every taxon of
/// the regional tree catalogue and the near misses below.</item>
/// <item><c>site-soil-lists-1.tsv</c>: <c>SiteSoil</c>'s four cover arrays, then the cover and soil-group lists written
/// inline in <c>SiteSoil.Classify</c>, in the order the expressions read them. Transcribed here and written only when a
/// classifier built from these lists gives the DLL's <c>Classify</c> for every combination of group, cover, clay, pH and
/// Quaternary thickness below (each threshold and its neighbouring doubles, NaN).</item>
/// </list>
/// </summary>
static class VTableWriter
{
    /// <summary>DesertTree's taxon tests in order: genus (the name followed by a space starts the taxon) or exact.</summary>
    static readonly (string Test, string Name)[] DesertTaxa =
    {
        ("genus", "Vachellia"), ("genus", "Acacia"), ("genus", "Tamarix"),
        ("exact", "Olea europaea"), ("exact", "Olea europaea subsp. laperrinei"), ("exact", "Cupressus dupreziana"),
    };

    /// <summary>Classify's inline lists in the order its expressions read them (the four cover arrays are read from the DLL).</summary>
    static readonly (string List, string[] Names)[] InlineLists =
    {
        ("sandy-groups", new[] { "Arenosols", "Podzols" }),
        ("tight-groups", new[] { "Stagnosols", "Planosols", "Vertisols", "Solonetz" }),
        ("sandy-top-groups", new[] { "Arenosols", "Podzols", "Regosols" }),
        ("sandy-top-covers", new[] { "marine", "marine-on-till", "coastal" }),
        ("poor-groups", new[] { "Arenosols", "Podzols", "Ferralsols", "Acrisols", "Plinthosols" }),
        ("moderately-poor-groups", new[] { "Regosols", "Planosols", "Stagnosols", "Umbrisols", "Alisols", "Lixisols", "Leptosols", "Cryosols", "Durisols", "Solonetz", "Solonchaks", "Gypsisols" }),
        ("light-clay-groups", new[] { "Albeluvisols" }),
        ("rich-groups", new[] { "Phaeozems", "Chernozems", "Kastanozems", "Fluvisols", "Vertisols", "Nitisols", "Andosols" }),
        ("rich-if-base-groups", new[] { "Luvisols", "Cambisols", "Gleysols", "Calcisols" }),
        ("peat-groups", new[] { "Histosols" }),
        ("clay-groups", new[] { "Vertisols" }),
    };

    static readonly (string Mix, string Field)[] Mixes =
    {
        ("boreal", "Boreal"), ("hemiboreal", "Hemiboreal"), ("broadleaf", "Broadleaf"), ("mediterranean", "Mediterranean"),
        ("montane", "Montane"), ("hot-dry", "HotDry"), ("hemiboreal-regional", "HemiborealRegional"), ("boreal-regional", "BorealRegional"),
    };

    public static int Run(Assembly earth, string dir, string baseCommit, string root)
    {
        string by = "# Written by tests/SpawnDistributionTests write-v-tables from the compiled-in tables of Earth " + baseCommit
            + " (SU-0013 V-Data, docs/architecture/target.md 20.4).\n";
        const string catalog = "EarthMap.Core.RegionalTreeCatalog", picker = "EarthMap.Core.RegionalTreePicker";
        var sb = new StringBuilder();

        sb.Append("# EIVE's own range (RegionalTreeCatalog.EiveRegions): the WGSRPD level-3 regions of Europe where a species' soil indicators\n");
        sb.Append("# (EIVE 1.0) sort the trees, in this order.\n").Append(by).Append("code\n");
        foreach (string code in (string[])TableWriter.Static(earth, catalog, "EiveRegions")) sb.Append(TableWriter.Name(code)).Append('\n');
        TableWriter.Write(dir, "tree-eive-regions-1.tsv", sb);

        var groupNames = (string[])TableWriter.Static(earth, picker, "GroupNames");
        if (groupNames.Length != 9) throw new InvalidDataException("expected nine tree groups, found " + groupNames.Length);
        sb.Clear();
        sb.Append("# Pre-0.9 forest-type groups of vanilla tree generators (RegionalTreePicker.legacyGroups), used without a catalogue and by\n");
        sb.Append("# tier 3, in this order; matched exactly (ordinal).\n").Append(by).Append("generator\tgroup\n");
        var legacy = (IDictionary)TableWriter.Static(earth, picker, "legacyGroups");
        var comparer = legacy.GetType().GetProperty("Comparer").GetValue(legacy);
        if (!ReferenceEquals(comparer, StringComparer.Ordinal)) throw new InvalidDataException("legacyGroups' comparer is not StringComparer.Ordinal");
        foreach (DictionaryEntry e in legacy) sb.Append(TableWriter.Name((string)e.Key)).Append('\t').Append(groupNames[(int)e.Value]).Append('\n');
        TableWriter.Write(dir, "tree-legacy-groups-1.tsv", sb);

        sb.Clear();
        sb.Append("# Forest-type weights per tree group (RegionalTreePicker), nine binary32 values each. The legacy rows are the pre-0.9 tables;\n");
        sb.Append("# the two regional rows replace hemiboreal and boreal in regional-trees worlds. Each value is the shortest text that reads\n");
        sb.Append("# back to the same float.\n").Append(by).Append("mix\t").Append(string.Join('\t', groupNames)).Append('\n');
        foreach (var (mix, field) in Mixes)
        {
            var w = (float[])TableWriter.Static(earth, picker, field);
            if (w.Length != groupNames.Length) throw new InvalidDataException(field + " has " + w.Length + " weights");
            sb.Append(mix);
            foreach (float f in w) sb.Append('\t').Append(F(f));
            sb.Append('\n');
        }
        TableWriter.Write(dir, "tree-forest-mixes-1.tsv", sb);

        int taxa = CheckDesertTaxa(earth, root);
        sb.Clear();
        sb.Append("# Taxa that count as trees of hot deserts (RegionalTreePicker.DesertTree), tested in this order: genus, the taxon starts\n");
        sb.Append("# with the name and a space; exact, the taxon is the name. The vanilla acacia generators are checked in code.\n");
        sb.Append("# Transcribed from DesertTree by write-v-tables, which writes it only when the rows give that method's answer on " + taxa.ToString(CultureInfo.InvariantCulture) + " taxa.\n");
        sb.Append(by).Append("test\tname\n");
        foreach (var (test, name) in DesertTaxa) sb.Append(test).Append('\t').Append(TableWriter.Name(name)).Append('\n');
        TableWriter.Write(dir, "tree-desert-taxa-1.tsv", sb);

        const string soil = "EarthMap.Core.SiteSoil";
        var lists = new List<(string List, string[] Names)>
        {
            ("sand-covers", (string[])TableWriter.Static(earth, soil, "SandCovers")),
            ("dune-covers", (string[])TableWriter.Static(earth, soil, "DuneCovers")),
            ("peat-covers", (string[])TableWriter.Static(earth, soil, "PeatCovers")),
            ("clay-covers", (string[])TableWriter.Static(earth, soil, "ClayCovers")),
        };
        lists.AddRange(InlineLists);
        long cases = CheckClassify(earth, lists.ToDictionary(l => l.List, l => l.Names));
        sb.Clear();
        sb.Append("# The cover recipes and WRB soil groups SiteSoil.Classify sorts by, as named lists in the order its expressions read them.\n");
        sb.Append("# Names are ground-rules-v1 cover recipes and SoilGrids group names, matched exactly.\n");
        sb.Append("# The inline lists are transcribed from Classify by write-v-tables, which writes them only when a classifier built from these\n");
        sb.Append("# lists gives that method's answer on " + cases.ToString(CultureInfo.InvariantCulture) + " samples.\n");
        sb.Append(by).Append("list\tname\n");
        foreach (var (list, names) in lists)
            foreach (string n in names) sb.Append(list).Append('\t').Append(TableWriter.Name(n)).Append('\n');
        TableWriter.Write(dir, "site-soil-lists-1.tsv", sb);
        Console.WriteLine($"wrote 5 files to {dir}; desert taxa equal DesertTree on {taxa} taxa, soil lists equal Classify on {cases} samples");
        return 0;
    }

    static string F(float f)
    {
        if (!float.IsFinite(f)) throw new InvalidDataException("a NaN or infinite weight");
        string s = f.ToString("R", CultureInfo.InvariantCulture);
        if (BitConverter.SingleToInt32Bits(float.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture))
            != BitConverter.SingleToInt32Bits(f)) throw new InvalidDataException(s + " does not read back to the same float");
        return s;
    }

    static bool DesertByRows(string taxon)
    {
        foreach (var (test, name) in DesertTaxa)
            if (test == "genus" ? taxon.StartsWith(name + " ", StringComparison.Ordinal) : taxon == name) return true;
        return false;
    }

    /// <summary>Every taxon of the shipped regional tree catalogue, each row's name and its near misses, against DesertTree.</summary>
    static int CheckDesertTaxa(Assembly earth, string root)
    {
        var desert = earth.GetType("EarthMap.Core.RegionalTreePicker", true).GetMethod("DesertTree", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException("RegionalTreePicker", "DesertTree");
        var ruleType = earth.GetType("EarthMap.Core.RegionalTreeCatalog+Rule", true);
        var taxa = new SortedSet<string>(StringComparer.Ordinal);
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "assets", "earth", "config", "regionaltrees.json"))))
            foreach (var entry in doc.RootElement.GetProperty("entries").EnumerateArray())
                if (entry.TryGetProperty("taxa", out var t)) foreach (var x in t.EnumerateArray()) taxa.Add(x.GetString());
        int fromCatalogue = taxa.Count;
        foreach (var (_, name) in DesertTaxa)
            foreach (string v in new[] { name, name + " ", name + " x", name + "x", " " + name, name.ToLowerInvariant(), name.ToUpperInvariant(),
                name.Substring(0, name.Length - 1), name + " subsp. x", "x " + name }) taxa.Add(v);
        if (fromCatalogue < 100) throw new InvalidDataException("only " + fromCatalogue + " taxa in the catalogue");
        int desertCount = 0;
        foreach (string taxon in taxa)
        {
            var rule = Activator.CreateInstance(ruleType);
            ruleType.GetProperty("Taxa").SetValue(rule, new[] { taxon });
            bool dll = (bool)desert.Invoke(null, new object[] { "game:other", rule });
            if (dll != DesertByRows(taxon)) throw new InvalidDataException($"the desert rows and DesertTree differ on '{taxon}' (DesertTree {dll})");
            if (dll) desertCount++;
        }
        if (desertCount == 0) throw new InvalidDataException("no desert taxon found: the check is vacuous");
        return taxa.Count;
    }

    /// <summary>Classify written from the lists, expression for expression.</summary>
    static (int Texture, int Richness, int Permeability, bool SandyTop) ClassifyByLists(Dictionary<string, string[]> l, string group, string cover,
        double clayIn, double phIn, double quaternary)
    {
        bool Is(string list) => group != null && Array.IndexOf(l[list], group) >= 0;
        bool CoverIn(string list) => cover != null && Array.IndexOf(l[list], cover) >= 0;
        double clay = double.IsNaN(clayIn) ? 0 : clayIn, ph = double.IsNaN(phIn) ? 0 : phIn;
        bool sandy = Is("sandy-groups") && !CoverIn("clay-covers") && clay < 25 || CoverIn("sand-covers");
        bool tight = Is("tight-groups") || CoverIn("clay-covers") || clay >= 30;
        int permeability = sandy ? 2 : tight ? 0 : 1;
        bool sandyTop = sandy && (Is("sandy-top-groups") || CoverIn("dune-covers") || CoverIn("sandy-top-covers"));
        int richness = 2;
        if (Is("poor-groups")) richness = 0;
        else if (Is("moderately-poor-groups")) richness = 1;
        else if (Is("light-clay-groups")) richness = clay <= 17 ? 1 : 2;
        if (Is("rich-groups") || Is("rich-if-base-groups") && (ph >= 6.3 || clay >= 27)) richness = 3;
        int texture;
        if (Is("peat-groups") || CoverIn("peat-covers")) { texture = 3; richness = ph < 5 ? 0 : ph < 6 ? 1 : 2; permeability = 0; }
        else if (quaternary < 0.5) texture = 4;
        else if (sandy) texture = 0;
        else if (clay >= 30 || Is("clay-groups") || CoverIn("clay-covers")) texture = 2;
        else texture = 1;
        return (texture, richness, permeability, sandyTop);
    }

    static double[] Around(params double[] v) => v.SelectMany(x => new[] { Math.BitDecrement(x), x, Math.BitIncrement(x) }).Append(double.NaN).Append(-1).Append(100).ToArray();

    static long CheckClassify(Assembly earth, Dictionary<string, string[]> lists)
    {
        var soil = earth.GetType("EarthMap.Core.SiteSoil", true);
        if ((double)soil.GetField("AlbeluvisolLightClay").GetValue(null) != 17) throw new InvalidDataException("AlbeluvisolLightClay is not 17");
        var inputType = earth.GetType("EarthMap.Core.SiteSoil+Input", true);
        var classify = soil.GetMethod("Classify", BindingFlags.Public | BindingFlags.Static);
        var groups = lists.Where(l => l.Key.EndsWith("-groups")).SelectMany(l => l.Value).Append("Other").Distinct().Cast<string>().Append(null).ToArray();
        var covers = lists.Where(l => l.Key.EndsWith("-covers")).SelectMany(l => l.Value).Append("till").Distinct().Cast<string>().Append(null).ToArray();
        double[] clays = Around(17, 25, 27, 30), phs = Around(5, 6, 6.3), quaternary = Around(0.5);
        long n = 0;
        foreach (string g in groups) foreach (string c in covers) foreach (double clay in clays) foreach (double ph in phs) foreach (double q in quaternary)
        {
            object input = Activator.CreateInstance(inputType);
            inputType.GetField("Known").SetValue(input, true);
            inputType.GetField("Group").SetValue(input, g); inputType.GetField("Cover").SetValue(input, c);
            inputType.GetField("Clay").SetValue(input, clay); inputType.GetField("Ph").SetValue(input, ph);
            inputType.GetField("QuaternaryMetres").SetValue(input, q);
            object r = classify.Invoke(null, new[] { input });
            var t = r.GetType();
            var dll = (Convert.ToInt32(t.GetField("Texture").GetValue(r)), (int)t.GetField("Richness").GetValue(r),
                (int)t.GetField("Permeability").GetValue(r), (bool)t.GetField("SandyTop").GetValue(r));
            var mine = ClassifyByLists(lists, g, c, clay, ph, q);
            if (dll != mine) throw new InvalidDataException($"the soil lists and Classify differ on {g ?? "null"}/{c ?? "null"} clay {clay} pH {ph} q {q}: {dll} vs {mine}");
            n++;
        }
        return n;
    }
}
