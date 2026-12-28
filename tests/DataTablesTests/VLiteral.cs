using System.Collections;
using System.Reflection;

/// <summary>
/// (SU-0013 V-R-Tables, target.md 20.4 and 20.7) V's tables that were code, not fields, on 02a9e801, transcribed as literal
/// rows: RegionalTreePicker.DesertTree's taxon tests (a prefix, or an exact name; the two vanilla generator checks stay in
/// code) and the eleven lists SiteSoil.Classify writes inline, in the order its expressions read them. Their dumps pin
/// V-Readers' tables. Two behaviour checks with expectations from the same transcription hold the methods to that code:
/// DesertTree over taxa near each test, and Classify over every combination of the listed groups and covers (plus an
/// unlisted one and null) with clay, pH and Quaternary thickness at each threshold, its neighbouring doubles and NaN. A
/// third checks that the legacy groups dictionary keeps StringComparer.Ordinal.
/// </summary>
static class VLiteral
{
    /// <summary>DesertTree's tests on 02a9e801, in order: (prefix, null) for a StartsWith test, (null, name) for ==.</summary>
    static readonly (string Prefix, string Exact)[] DesertTaxa =
    {
        ("Vachellia ", null), ("Acacia ", null), ("Tamarix ", null),
        (null, "Olea europaea"), (null, "Olea europaea subsp. laperrinei"), (null, "Cupressus dupreziana"),
    };

    /// <summary>Classify's inline lists on 02a9e801, table name and members in the order its expressions read them.</summary>
    static readonly (string Table, string[] Names)[] InlineLists =
    {
        ("soil.sandy-groups", new[] { "Arenosols", "Podzols" }),
        ("soil.tight-groups", new[] { "Stagnosols", "Planosols", "Vertisols", "Solonetz" }),
        ("soil.sandy-top-groups", new[] { "Arenosols", "Podzols", "Regosols" }),
        ("soil.sandy-top-covers", new[] { "marine", "marine-on-till", "coastal" }),
        ("soil.poor-groups", new[] { "Arenosols", "Podzols", "Ferralsols", "Acrisols", "Plinthosols" }),
        ("soil.moderately-poor-groups", new[] { "Regosols", "Planosols", "Stagnosols", "Umbrisols", "Alisols", "Lixisols", "Leptosols", "Cryosols", "Durisols", "Solonetz", "Solonchaks", "Gypsisols" }),
        ("soil.light-clay-groups", new[] { "Albeluvisols" }),
        ("soil.rich-groups", new[] { "Phaeozems", "Chernozems", "Kastanozems", "Fluvisols", "Vertisols", "Nitisols", "Andosols" }),
        ("soil.rich-if-base-groups", new[] { "Luvisols", "Cambisols", "Gleysols", "Calcisols" }),
        ("soil.peat-groups", new[] { "Histosols" }),
        ("soil.clay-groups", new[] { "Vertisols" }),
    };

    /// <summary>The four cover arrays as fields on 02a9e801 (the behaviour check's covers; their dumps are pinned from the build).</summary>
    static readonly (string Table, string[] Names)[] CoverArrays =
    {
        ("soil.sand-covers", new[] { "outwash", "dune", "dune-on-till", "sand-sheet", "sand-on-saprolite", "marine", "marine-on-till", "coastal", "carbonate-shelf" }),
        ("soil.dune-covers", new[] { "dune", "dune-on-till", "sand-sheet" }),
        ("soil.peat-covers", new[] { "peat", "peat-on-till", "mire-peat" }),
        ("soil.clay-covers", new[] { "lakeclay", "lake", "playa", "pelagic-clay" }),
    };

    public static int Dump()
    {
        var desert = Tables.Get("tree.desert");
        IList rows = DesertTaxa.Select(r => (object)(r.Prefix, r.Exact)).ToList();
        Console.WriteLine($"{desert.Name} {rows.Count} {Tables.Sha(desert, rows)}");
        foreach (var (table, names) in InlineLists)
            Console.WriteLine($"{table} {names.Length} {Tables.Sha(Tables.Get(table), names)}");
        return 0;
    }

    static bool Desert(string taxon)
    {
        foreach (var (prefix, exact) in DesertTaxa)
            if (prefix != null ? taxon.StartsWith(prefix, StringComparison.Ordinal) : taxon == exact) return true;
        return false;
    }

    static string[] L(string table) => InlineLists.Concat(CoverArrays).Single(l => l.Table == table).Names;

    /// <summary>Classify on 02a9e801, expression for expression, over the transcribed lists.</summary>
    static (int, int, int, bool) Classify(string group, string cover, double clayIn, double phIn, double quaternary)
    {
        bool Is(string list) => group != null && Array.IndexOf(L(list), group) >= 0;
        bool CoverIn(string list) => cover != null && Array.IndexOf(L(list), cover) >= 0;
        double clay = double.IsNaN(clayIn) ? 0 : clayIn, ph = double.IsNaN(phIn) ? 0 : phIn;
        bool sandy = Is("soil.sandy-groups") && !CoverIn("soil.clay-covers") && clay < 25 || CoverIn("soil.sand-covers");
        bool tight = Is("soil.tight-groups") || CoverIn("soil.clay-covers") || clay >= 30;
        int permeability = sandy ? 2 : tight ? 0 : 1;
        bool sandyTop = sandy && (Is("soil.sandy-top-groups") || CoverIn("soil.dune-covers") || CoverIn("soil.sandy-top-covers"));
        int richness = 2;
        if (Is("soil.poor-groups")) richness = 0;
        else if (Is("soil.moderately-poor-groups")) richness = 1;
        else if (Is("soil.light-clay-groups")) richness = clay <= 17 ? 1 : 2;
        if (Is("soil.rich-groups") || Is("soil.rich-if-base-groups") && (ph >= 6.3 || clay >= 27)) richness = 3;
        int texture;
        if (Is("soil.peat-groups") || CoverIn("soil.peat-covers")) { texture = 3; richness = ph < 5 ? 0 : ph < 6 ? 1 : 2; permeability = 0; }
        else if (quaternary < 0.5) texture = 4;
        else if (sandy) texture = 0;
        else if (clay >= 30 || Is("soil.clay-groups") || CoverIn("soil.clay-covers")) texture = 2;
        else texture = 1;
        return (texture, richness, permeability, sandyTop);
    }

    static double[] Around(params double[] v) =>
        v.SelectMany(x => new[] { Math.BitDecrement(x), x, Math.BitIncrement(x) }).Append(double.NaN).Append(-1).Append(100).ToArray();

    public static void Behaviour(Assembly a, Action<string, Action> check)
    {
        const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        check("RegionalTreePicker.legacyGroups keeps StringComparer.Ordinal", () =>
        {
            var d = a.GetType("EarthMap.Core.RegionalTreePicker", true).GetField("legacyGroups", statics)?.GetValue(null)
                ?? throw new MissingFieldException("RegionalTreePicker", "legacyGroups");
            var comparer = d.GetType().GetProperty("Comparer").GetValue(d);
            if (!ReferenceEquals(comparer, StringComparer.Ordinal)) throw new InvalidDataException("comparer " + comparer);
        });
        int taxa = 0;
        check("RegionalTreePicker.DesertTree (taxa near each test, both vanilla generators)", () =>
        {
            var picker = a.GetType("EarthMap.Core.RegionalTreePicker", true);
            var method = picker.GetMethod("DesertTree", statics) ?? throw new MissingMethodException("RegionalTreePicker", "DesertTree");
            var ruleType = a.GetType("EarthMap.Core.RegionalTreeCatalog+Rule", true);
            object Rule(string[] t) { var r = Activator.CreateInstance(ruleType); ruleType.GetProperty("Taxa").SetValue(r, t); return r; }
            bool Call(string generator, object rule) => (bool)method.Invoke(null, new[] { generator, rule });
            foreach (string g in new[] { "game:acacia", "game:deadacacia" })
                if (!Call(g, null) || !Call(g, Rule(new[] { "Pinus sylvestris" }))) throw new InvalidDataException(g + " is not a desert tree");
            if (Call("game:other", null) || Call("game:other", Rule(null)) || Call("game:acaciax", null)) throw new InvalidDataException("a non-desert generator or a rule without taxa counted");
            var names = new List<string> { "Pinus sylvestris", "Quercus robur", "Vachellia tortilis", "Acacia senegal", "Tamarix aphylla", "Faidherbia albida" };
            foreach (var (prefix, exact) in DesertTaxa)
            {
                string n = (prefix ?? exact).TrimEnd();
                names.AddRange(new[] { n, n + " ", n + " x", n + "x", " " + n, n.ToLowerInvariant(), n.ToUpperInvariant(), n[..^1], n + " subsp. x", "x " + n });
            }
            foreach (string t in names.Distinct())
            {
                bool want = Desert(t), got = Call("game:other", Rule(new[] { t }));
                if (got != want) throw new InvalidDataException($"taxon '{t}': expected {want}, got {got}");
                taxa++;
            }
            if (!Call("game:other", Rule(new[] { "Pinus sylvestris", "Tamarix aphylla" }))) throw new InvalidDataException("a desert taxon after another did not count");
        });
        long samples = 0;
        check("SiteSoil.Classify (every listed group and cover, thresholds and neighbours)", () =>
        {
            var soil = a.GetType("EarthMap.Core.SiteSoil", true);
            var inputType = a.GetType("EarthMap.Core.SiteSoil+Input", true);
            var classify = soil.GetMethod("Classify", BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException("SiteSoil", "Classify");
            var all = InlineLists.Concat(CoverArrays).ToList();
            var groups = all.Where(l => l.Table.EndsWith("-groups")).SelectMany(l => l.Names).Append("Other").Distinct().Append(null).ToArray();
            var covers = all.Where(l => l.Table.EndsWith("-covers")).SelectMany(l => l.Names).Append("till").Distinct().Append(null).ToArray();
            double[] clays = Around(17, 25, 27, 30), phs = Around(5, 6, 6.3), qs = Around(0.5);
            var fields = new[] { "Known", "Group", "Cover", "Clay", "Ph", "QuaternaryMetres" }.Select(f => inputType.GetField(f)).ToArray();
            foreach (string g in groups) foreach (string c in covers) foreach (double clay in clays) foreach (double ph in phs) foreach (double q in qs)
            {
                object input = Activator.CreateInstance(inputType);
                fields[0].SetValue(input, true); fields[1].SetValue(input, g); fields[2].SetValue(input, c);
                fields[3].SetValue(input, clay); fields[4].SetValue(input, ph); fields[5].SetValue(input, q);
                object r = classify.Invoke(null, new[] { input });
                var t = r.GetType();
                var got = (Convert.ToInt32(t.GetField("Texture").GetValue(r)), (int)t.GetField("Richness").GetValue(r),
                    (int)t.GetField("Permeability").GetValue(r), (bool)t.GetField("SandyTop").GetValue(r));
                var want = Classify(g, c, clay, ph, q);
                if (got != want) throw new InvalidDataException($"{g ?? "null"}/{c ?? "null"} clay {clay:R} pH {ph:R} q {q:R}: expected {want}, got {got}");
                samples++;
            }
        });
        Console.WriteLine($"v behaviour: {taxa} taxa, {samples} soil samples");
    }
}
