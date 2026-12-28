using EarthMap.Core;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Regional geology tests on the real shipped data and real Earth terrain.
//   dotnet run -c Release -- [repoRoot] [quick]
// "quick" skips the terrain-model sections (golden output, eligibility rates, exposure, anti-grid). Rules 2 to 5 only: rules 1
// (0.12) was taken out with its golden file by decision 0122.
static partial class Program
{
    static int passed, failed, skipped;
    static void Skip(int count, string what)
    {
        skipped += count;
        Console.WriteLine($"SKIPPED {count}: {what}");
    }
    static void Check(bool ok, string msg)
    {
        if (ok) passed++;
        else { failed++; Console.WriteLine("  FAIL " + msg); }
    }
    static void Info(string s) => Console.WriteLine("  " + s);
    static string root;
    static RegionalGeologyCatalog cat2, cat3, cat4, cat5, cat7;
    static string gridText, rules2Text, rules3Text, rules4Text, rules5Text, rules7Text;
    static EarthData data;

    static int Main(string[] args)
    {
        root = args.Length > 0 && !args[0].Equals("quick", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(args[0]) : FindRoot();
        bool quick = args.Any(a => a.Equals("quick", StringComparison.OrdinalIgnoreCase));
        string config = Path.Combine(root, "assets/earth/config");
        gridText = File.ReadAllText(Path.Combine(config, "geology-grids-v1.json"));
        rules2Text = File.ReadAllText(Path.Combine(config, "geology-rules-v2.json"));
        rules3Text = File.ReadAllText(Path.Combine(config, "geology-rules-v3.json"));
        cat2 = new RegionalGeologyCatalog(gridText, rules2Text);
        cat3 = new RegionalGeologyCatalog(gridText, rules3Text);
        rules4Text = File.ReadAllText(Path.Combine(config, "geology-rules-v4.json"));
        cat4 = new RegionalGeologyCatalog(gridText, rules4Text);
        rules5Text = File.ReadAllText(Path.Combine(config, "geology-rules-v5.json"));
        cat5 = new RegionalGeologyCatalog(gridText, rules5Text);
        rules7Text = File.ReadAllText(Path.Combine(config, "geology-rules-v7.json"));
        cat7 = new RegionalGeologyCatalog(gridText, rules7Text);
        var sw = Stopwatch.StartNew();
        Section("Data, versions and save safety", DataAndSaveSafety);
        Section("Material codes against installed vanilla blocks", VanillaMaterials);
        Section("Rules v2 categories (coastal fill, pyroclastics, chalk, preserved rocks)", V2Categories);
        Section("Surface resource rules (unit)", ResourceUnits);
        Section("Rules v3 categories (envelopes, covered fill, basements, rock salt)", V3Categories);
        Section("Rules v4: GLiM's codes to profiles, the 30\" rock set (EA-0198)", V4Rocks);
        Section("Rules v5: ophiolite outlines over the 30\" rock set (EA-0243, decision 0118)", V5Ophiolites);
        Section("Rules v7: a plausible rock where none is mapped (EA-0407, EA-0437, decisions 0127 and 0132)", () => Unmapped(cat5, rules5Text, cat7, rules7Text));
        Section("Real bauxite (EA-0244, decision 0119): the catalogue's bauxite bodies at their real places", BauxiteRules);
        if (!quick)
        {
            data = EarthData.LoadFromFolder(root, true);
            Section("v2 golden output (pinned 18 November 2026, EA-0166)", V2Golden);
            Section("Rules 2 to 7 pinned: rock, cover, clay, peat and salt (EA-0210)", RockGolden);
            Section("Golden worlds against 5125026b: rules 2's reference surface, rules 2 to 5 per world (EA-0119)", GoldenWorldsAgainstBase);
            Section("Clay/peat eligibility on real terrain", Eligibility);
            Section("v2 strata exposure and reference surface", V2Exposure);
            Section("v2 anti-grid and warp continuity", AntiGrid);
            Section("Threaded determinism", Threads);
            Section("Performance", Performance);
        }
        else Section("Terrain-model checks omitted by quick", () =>
        {
            int golden = RealWorlds.Fixtures.Where(f => f.Kind == "geology")
                .Sum(f => RealWorlds.Expected(root, f.Name).Count + 1); // params, each value, no extra values
            // Two v2 goldens, five rock fingerprints, 20 eligibility, six exposure, two anti-grid, one thread and three performance checks.
            Skip(golden + 40, "terrain-model checks omitted by quick (goldens, eligibility, exposure, anti-grid, determinism, performance)");
        });
        Console.WriteLine(failed == 0 ? $"PASS {passed} checks in {sw.Elapsed.TotalSeconds:0.0}s" : $"FAILED {failed} of {passed + failed} checks");
        return failed > 0 ? 1 : skipped > 0 || RealWorlds.SkippedChecks > 0 ? 3 : 0;
    }
    static void Section(string name, Action body)
    {
        Console.WriteLine("== " + name);
        try { body(); }
        catch (Exception e) { failed++; Console.WriteLine("  FAIL exception: " + e); }
    }
    static string FindRoot()
    {
        var d = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (d != null && !File.Exists(Path.Combine(d.FullName, "EarthMap.csproj"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }

    // ------------------------------------------------------------------------------------------------ data

    static void DataAndSaveSafety()
    {
        Check(cat2.Version == 2 && cat3.Version == 3 && cat4.Version == 4 && cat5.Version == 5 && cat7.Version == 7 && RegionalGeologyCatalog.RulesVersion == 7, "v2 to v5 and v7 rule files load as their own versions; new worlds get v7");
        Check(!RegionalGeologyCatalog.IsSupportedRulesVersion(6) && !File.Exists(Path.Combine(root, "assets/earth/config/geology-rules-v6.json")), "rules 6, of test builds alone, are gone (decision 0133)");
        Check(!File.Exists(Path.Combine(root, "assets/earth/config/geology-rules-v1.json")), "rules 1 (0.12) is not shipped (decision 0122)");
        var source = JsonSerializer.Deserialize<GeologyGrid.GridFile>(gridText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Check(source.Lithology.Count(b => b == 2) == 2560 && source.Sediment.Count(b => b == 24) == 439 && source.Sediment.Count(b => b == 28) == 125, "GLiM/GUM class counts preserved by the bake");
        // fingerprint: generation-relevant content only
        string noteEdited = rules2Text.Replace("Vanilla carbonate-category proxy; not chemical equivalence.", "Edited wording.").Replace("https://whc.unesco.org/en/list/32/maps/", "https://example.org/");
        Check(noteEdited != rules2Text && new RegionalGeologyCatalog(gridText, noteEdited).Fingerprint == cat2.Fingerprint, "Notes/URLs do not change the data fingerprint");
        string reformatted = JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(rules2Text), new JsonSerializerOptions { WriteIndented = false });
        Check(new RegionalGeologyCatalog(gridText, reformatted).Fingerprint == cat2.Fingerprint, "Whitespace/formatting does not change the data fingerprint");
        string fractionEdited = rules2Text.Replace("{\"material\":\"sandstone\",\"fraction\":0.14}", "{\"material\":\"sandstone\",\"fraction\":0.15}");
        Check(fractionEdited != rules2Text && new RegionalGeologyCatalog(gridText, fractionEdited).Fingerprint != cat2.Fingerprint, "A bed thickness change changes the data fingerprint");
        Check(cat2.Fingerprint != cat3.Fingerprint, "v2 and v3 fingerprints differ");
        // validation
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules2Text.Replace("\"version\": 2", "\"version\": 999"))), "Unsupported rules version rejected (caller logs and disables, never crashes)");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules2Text.Replace("\"version\": 2", "\"version\": 1"))), "Rules 1 (0.12, decision 0122) rejected");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules2Text.Replace("\"polygon\":[[22.5,56.2]", "\"polygonX\":[[22.5,56.2]"))), "Province without polygon rejected");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules2Text.Replace("[[22.5,56.2],[24.0,55.9],[27.8,56.1],[28.2,57.4],[26.0,57.9],[24.1,57.6],[22.5,56.2]]", "[[22.5,56.2],[24.0,55.9]]"))), "Degenerate province polygon rejected");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, "{not json")), "Corrupt rules rejected as ArgumentException-family");
        Check(Throws(() => new RegionalGeologyCatalog(gridText.Substring(0, gridText.Length / 2), rules2Text)), "Truncated grid rejected");
        Check(!RegionalGeologyCatalog.IsSupportedRulesVersion(1) && RegionalGeologyCatalog.IsSupportedRulesVersion(2) && RegionalGeologyCatalog.IsSupportedRulesVersion(3) && RegionalGeologyCatalog.IsSupportedRulesVersion(4) && RegionalGeologyCatalog.IsSupportedRulesVersion(5) && !RegionalGeologyCatalog.IsSupportedRulesVersion(6) && RegionalGeologyCatalog.IsSupportedRulesVersion(7) && !RegionalGeologyCatalog.IsSupportedRulesVersion(0) && !RegionalGeologyCatalog.IsSupportedRulesVersion(8), "Supported rules versions are exactly 2..5 and 7");
        Check(ContactWarp.IsValidWidth(96) && !ContactWarp.IsValidWidth(double.NaN) && !ContactWarp.IsValidWidth(600), "Contact width validation");
        // GA child-grade adapter helper
        Check(RegionalGeologyCompatibility.PadChildGrades<string>(null, 3).Length == 0 && RegionalGeologyCompatibility.PadChildGrades(new[] { "poor", "medium" }, 3).SequenceEqual(new[] { "poor", "medium", "medium" }), "Child grades clamp like the native parent generator");
        Check(cat2.At(57, 25).Province == "baltic-devonian-interior-pilot", "Latvia pilot province");
        Check(!cat2.At(57, 25, true).HasRegionalBedrock && cat2.At(91, 25).OutsideEarth && cat2.At(double.NaN, 25).OutsideEarth, "Outside-Earth samples never borrow real rock");
        Check(cat2.SaltOccurrence(49.9791667, 20.0638889)?.Id == "wieliczka" && cat2.SaltOccurrence(57, 25) == null, "Salt kernels are local");
    }
    static bool Throws(Action a)
    {
        try { a(); return false; } catch (ArgumentException) { return true; }
    }

    /// <summary>EA-0198, decision 0106: the litho table, and with the baked set (EARTH_ROCK_SET, else ModData/earth/ground)
    /// the districts the rebuild set out to fix.</summary>
    static void V4Rocks()
    {
        foreach (var (code, want) in new[] { ("mtpu__", "marble"), ("mtam__", "mafic-metamorphic"), ("mtgr__", "greenstone-belt"), ("ssmxfe", "iron-formation"),
            ("scpuch", "carbonate-pure"), ("scshvr", "carbonate-shaly"), ("scssch", "carbonate-sandy"), ("scmxev", "carbonate-evaporite"), ("scmx__", "carbonate"),
            ("smmxmt", "mixed-sedimentary"), ("ssmxmt", "siliciclastic"), ("smmxev", "mixed-evaporite"), ("smmxcl", "coal-measures"), ("sssh__", "siliciclastic-fine"),
            ("ssss__", "siliciclastic-coarse"), ("sspy__", "volcaniclastic"), ("sumx__", "basin-fill"), ("pa____", "felsic-plutonic"), ("ig____", "unknown"), ("wb____", "unknown") })
            Check(cat4.ProfileOfCode(code).Id == want, $"v4 code {code} -> {want} (got {cat4.ProfileOfCode(code).Id})");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules4Text.Replace("\"litho\"", "\"lithoX\""))), "v4 rules without a litho table rejected");
        bool refused = false;
        try { cat3.AttachRocks(null); } catch (InvalidOperationException) { refused = true; }
        Check(refused, "only v4 catalogues take a rock set");
        // a v4 catalogue without its set answers as v3 (tools only; the game never generates v4 without it)
        Check(cat4.At(51.5, -0.1).Profile.Id == cat3.At(51.5, -0.1).Profile.Id && cat4.Fingerprint != cat3.Fingerprint, "v4 without a set answers from the 0.5-degree grid; its fingerprint is its own");
        string set = Environment.GetEnvironmentVariable("EARTH_ROCK_SET");
        if (string.IsNullOrEmpty(set))
            set = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "ground", "global-rock-30s-1.egts");
        if (!File.Exists(set)) { Skip(15, "rock-set fingerprint and 14 district checks; no rock set at " + set + " (EARTH_ROCK_SET)"); return; }
        var c = new RegionalGeologyCatalog(gridText, rules4Text);
        string before = c.Fingerprint;
        c.AttachRocks(new RockMap(Path.GetFileName(set), GroundTile.ReadAllFromFile(set)));
        Check(c.Fingerprint != before, "the rock set joins the fingerprint");
        foreach (var (name, lat, lon, want) in new[] {
            ("Mednorudyansk, Urals", 57.93, 60.03, "+carbonate"), ("Dartmoor", 50.57, -3.92, "felsic-plutonic"), ("Viburnum Trend", 37.6, -91.1, "+carbonate"),
            ("Bisbee", 31.44, -109.91, "+carbonate"), ("Hamersley", -22.6, 118.0, "iron-formation"), ("Donbas", 48.0, 38.0, "coal-measures"),
            ("Peak District", 53.25, -1.75, "+carbonate"), ("Pine Point", 60.85, -114.45, "+carbonate"), ("Burra", -33.68, 138.93, "+carbonate"),
            ("Broken Hill", -31.96, 141.47, "mafic-metamorphic"), ("Kitwe, Copperbelt", -12.80, 28.21, "copperbelt-roan"), ("Kolwezi", -10.72, 25.47, "copperbelt-roan"),
            ("Tsumeb", -19.24, 17.71, "otavi-dolomite"), ("Carrara", 44.08, 10.13, "marble") })
        {
            var s = c.At(lat, lon);
            // "+carbonate": any profile with carbonate beds (limestone, dolostone, marble or chalk), the deposit test's measure
            bool ok = want == "+carbonate" ? s.Profile.Beds.Any(b => b.Material is "limestone" or "dolostone" or "marble" or "chalk") : s.Profile.Id == want;
            Check(ok, $"{name}: {s.Profile.Id} ({s.Source})");
        }
        var sw = Stopwatch.StartNew(); int n = 0;
        for (double lat = 40; lat < 50; lat += .01) for (double lon = 0; lon < 1; lon += .1) { c.At(lat, lon); n++; }
        Info($"{n} lookups in {sw.Elapsed.TotalMilliseconds:0} ms with a cold tile");
    }

    /// <summary>EA-0243, decision 0118: rules 5 is rules 4 with the ophiolite outlines holding over the 30" map's felsic and
    /// intermediate plutonic rock and four outlines redrawn around their massifs; and (EA-0190, EA-0242, EA-0205, decision
    /// 0120) the materials' layer stand-ins, the andalusite profiles and tuff at the top of pyroclastic country; everything
    /// else is rules 4's.</summary>
    static void V5Ophiolites()
    {
        var v4 = JsonNode.Parse(rules4Text)!.AsObject();
        var v5 = JsonNode.Parse(rules5Text)!.AsObject();
        var ophiolites = v5["provinces"]!.AsArray().Where(p => (string)p!["profile"] == "ophiolite").ToList();
        Check(ophiolites.Count == 9 && ophiolites.All(p => p!["lithology"]!.AsArray().Select(n => (int)n!).SequenceEqual(new[] { 2, 4, 8, 9, 13 })),
            "the nine ophiolite outlines allow mafic volcanic, mafic, felsic and intermediate plutonic and metamorphic rock");
        var redrawn = new[] { "troodos-ophiolite", "vourinos-ophiolite", "kempirsai-massif", "bay-of-islands-ophiolite" };
        var p4 = v4["provinces"]!.AsArray(); var p5 = v5["provinces"]!.AsArray();
        bool same = p4.Count == p5.Count;
        for (int i = 0; same && i < p5.Count; i++)
        {
            var a = p4[i]!.AsObject(); var b = p5[i]!.AsObject();
            same = (string)a["id"] == (string)b["id"] && (string)a["profile"] == (string)b["profile"];
            if (!same) break;
            bool ophiolite = (string)b["profile"] == "ophiolite", moved = redrawn.Contains((string)b["id"]);
            foreach (var key in b.Select(kv => kv.Key).Union(a.Select(kv => kv.Key)))
            {
                if (ophiolite && key is "lithology" or "note") continue;
                if (moved && key is "polygon" or "source") continue;
                if (!JsonNode.DeepEquals(a[key], b[key])) { same = false; Info("rules 5 changes " + b["id"] + " " + key); }
            }
        }
        foreach (var key in v5.Select(kv => kv.Key).Union(v4.Select(kv => kv.Key)))
            if (key is not ("version" or "provinces" or "materials" or "profiles") && !JsonNode.DeepEquals(v4[key], v5[key])) { same = false; Info("rules 5 changes " + key); }
        // the materials: only their layer stand-ins; the profiles: only the andalusite flags and the pyroclastic one's beds and label
        static JsonNode Without(JsonNode n, params string[] keys) { var o = n.DeepClone().AsObject(); foreach (var k in keys) o.Remove(k); return o; }
        var m4 = v4["materials"]!.AsArray(); var m5 = v5["materials"]!.AsArray();
        same &= m4.Count == m5.Count && m4.Zip(m5).All(z => JsonNode.DeepEquals(z.First, Without(z.Second, "layers")));
        var q4 = v4["profiles"]!.AsArray(); var q5 = v5["profiles"]!.AsArray();
        same &= q4.Count == q5.Count && q4.Zip(q5).All(z => (string)z.Second!["id"] == "pyroclastic"
            ? JsonNode.DeepEquals(Without(z.First, "beds", "label"), Without(z.Second, "beds", "label"))
            : JsonNode.DeepEquals(z.First, Without(z.Second, "andalusite")));
        Check(same, "rules 5 differs from rules 4 only in the ophiolites' classes, notes and four outlines, the layer stand-ins, the andalusite profiles and the pyroclastic profile");
        // EA-0190: every material whose block is not one of vanilla's strata rocks names a stand-in that is one, and only those
        string[] strata = { "andesite", "basalt", "chalk", "chert", "claystone", "conglomerate", "granite", "limestone", "peridotite", "phyllite", "sandstone", "shale", "slate" };
        var standIns = cat5.Materials.Where(m => m.Layers != null).ToDictionary(m => m.Id, m => m.Layers);
        Check(standIns.Values.All(s => strata.Contains(s)) && cat5.Materials.Where(m => m.Layers == null).All(m => strata.Contains(m.Id) || m.Id is "halite" or "mudstone"),
            "rules 5: the layer stand-ins are vanilla strata rocks, given to every other material but halite (" + string.Join(", ", standIns.Select(kv => kv.Key + " " + kv.Value)) + ")");
        Check(cat2.Materials.Concat(cat3.Materials).Concat(cat4.Materials).All(m => m.Layers == null)
            && Throws(() => new RegionalGeologyCatalog(gridText, rules4Text.Replace("\"id\": \"tuff\",", "\"id\": \"tuff\", \"layers\": \"andesite\","))),
            "rules 1 to 4 have no stand-ins and refuse one");
        // EA-0242: andalusite in the metamorphic profiles only
        var anda = cat5.AllProfiles.Where(p => p.Andalusite).Select(p => p.Id).OrderBy(x => x).ToArray();
        Check(anda.SequenceEqual(new[] { "greenstone-belt", "iron-formation", "mafic-metamorphic", "marble", "metacarbonate", "metamorphic", "metasedimentary" })
            && !cat5.ProfileById("siliciclastic").Andalusite && !cat5.ProfileById("chalk-cretaceous").Andalusite,
            "rules 5: andalusite in the metamorphic profiles, not in a sedimentary sequence's slate (" + string.Join(", ", anda) + ")");
        Check(Throws(() => new RegionalGeologyCatalog(gridText, rules5Text.Replace("\"andalusite\": true", "\"andalusite\": false"))), "rules 5 without andalusite profiles are refused");
        // EA-0205: tuff at the top of pyroclastic country, under it the andesite and tuff of rules 4
        var pyro = cat5.ProfileById("pyroclastic");
        Check(pyro.Beds[0].Material == "tuff" && pyro.Beds.Select(b => b.Material).OrderBy(x => x).SequenceEqual(cat4.ProfileById("pyroclastic").Beds.Select(b => b.Material).OrderBy(x => x)),
            "rules 5: pyroclastic country starts with tuff (" + string.Join(", ", pyro.Beds.Select(b => b.Material)) + ")");
        string set = Environment.GetEnvironmentVariable("EARTH_ROCK_SET");
        if (string.IsNullOrEmpty(set))
            set = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "ground", "global-rock-30s-1.egts");
        if (!File.Exists(set)) { Skip(18, "ophiolite and unchanged-place checks; no rock set at " + set + " (EARTH_ROCK_SET)"); return; }
        var map = new RockMap(Path.GetFileName(set), GroundTile.ReadAllFromFile(set));
        var c4 = new RegionalGeologyCatalog(gridText, rules4Text); c4.AttachRocks(map);
        var c5 = new RegionalGeologyCatalog(gridText, rules5Text); c5.AttachRocks(map);
        // the massifs: under rules 4 granite, diorite, schist or plain gabbro; under rules 5 their ophiolite
        foreach (var (name, lat, lon, was) in new[] {
            ("Mount Olympus, Troodos (GLiM pa)", 34.936, 32.863, "felsic-plutonic"), ("Kakopetria, Troodos", 34.99, 32.90, "felsic-plutonic"),
            ("Skouriotissa pillow lavas, Troodos", 35.09, 32.89, "felsic-plutonic"), ("Limassol Forest, Troodos", 34.75, 33.25, "felsic-plutonic"),
            ("Xerolivado, Vourinos", 40.17, 21.75, "mafic-plutonic"), ("Khromtau, Kempirsai", 50.26, 58.45, "mafic-metamorphic"),
            ("Kempirsai main ore field", 50.30, 58.30, "mafic-plutonic"), ("Lewis Hills, Bay of Islands", 48.83, -58.48, "mafic-plutonic"),
            ("Massif du Sud, New Caledonia (GLiM pi)", -22.20, 166.70, "intermediate-plutonic") })
        {
            var s4 = c4.At(lat, lon); var s5 = c5.At(lat, lon);
            Check(s4.Profile.Id == was && s5.Profile.Id == "ophiolite", $"{name}: rules 4 {s4.Profile.Id}, rules 5 {s5.Profile.Id} ({s5.Province})");
        }
        // unchanged: the ophiolites rules 4 already had, the cover sediments, real granite next to a layered intrusion
        foreach (var (name, lat, lon) in new[] {
            ("North Arm Mountain, Bay of Islands", 49.35, -58.05), ("Wadi Tayin, Semail", 23.05, 58.30), ("Coto mine, Zambales", 15.55, 120.10),
            ("Bowutu, Papuan belt", -8.45, 147.70), ("Lefkara chalk, Cyprus", 34.87, 33.30), ("Grevena, Mesohellenic molasse", 40.08, 21.43),
            ("Mednorudyansk carbonate, Urals", 57.93, 60.03), ("Lebowa granite, Bushveld", -24.9, 29.6), ("Ibra carbonate, Oman", 22.72, 58.53) })
        {
            var s4 = c4.At(lat, lon); var s5 = c5.At(lat, lon);
            Check(s4.Profile.Id == s5.Profile.Id && s4.Province == s5.Province, $"{name}: {s5.Profile.Id} under rules 4 and 5");
        }
    }

    /// <summary>Each island of tools/ore-maps/island-rocks.json has its published rock in the file the game reads: the rock the table names there on
    /// most of it (contacts are irregular, and a cell whose rock is mapped keeps that), and each of its parts where the table puts it.</summary>
    static void PublishedIslands(UnmappedRock rock)
    {
        using var table = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tools/ore-maps/island-rocks.json"))); int rows = 0; var islands = table.RootElement.GetProperty("islands").EnumerateArray().ToArray();
        static bool Holds(JsonElement row, double lat, double lon) { var b = row.GetProperty("box").EnumerateArray().Select(v => v.GetDouble()).ToArray(); return lat > b[0] && lat < b[1] && lon > b[2] && lon < b[3]; }
        foreach (var row in islands)
        {
            string name = row.GetProperty("name").GetString(), main = row.GetProperty("rock").GetString(); var box = row.GetProperty("box").EnumerateArray().Select(v => v.GetDouble()).ToArray(); rows++;
            var parts = row.TryGetProperty("parts", out var p) ? p.EnumerateArray().Select(q => (Rock: q.GetProperty("rock").GetString(), Lat: q.GetProperty("lat").GetDouble(), Lon: q.GetProperty("lon").GetDouble(), Km: q.GetProperty("km").GetDouble())).ToArray() : [];
            int land = 0, right = 0; var seen = new HashSet<string>();
            for (int r = (int)Math.Floor((90 - box[1]) * 10); r <= (90 - box[0]) * 10; r++)
                for (int c = (int)Math.Floor((box[2] + 180) * 10); c <= (box[3] + 180) * 10; c++)
                {
                    double lat = 89.95 - r / 10.0, lon = c / 10.0 - 179.95; if (!ReferenceEquals(null, rock.CodeAt(lat, lon, default)) && islands.First(i => Holds(i, lat, lon) || i.Equals(islands[^1])).GetProperty("name").GetString() == name && Holds(row, lat, lon))
                    {
                        string has = rock.CodeAt(lat, lon, default)[..2], want = main;
                        foreach (var q in parts) if (Math.Sqrt(Math.Pow(lat - q.Lat, 2) + Math.Pow((lon - q.Lon) * Math.Cos(q.Lat * Math.PI / 180), 2)) * 111.2 <= q.Km) want = q.Rock;
                        land++; seen.Add(has); if (has == want) right++;
                    }
                }
            Check(land > 0 && right >= .7 * land && seen.Contains(main) && parts.All(q => seen.Contains(q.Rock)) && row.GetProperty("sources").GetArrayLength() > 0, $"{name}: {right} of {land} places have the published rock ({string.Join(", ", seen.Order())})");
        }
        Check(rows >= 30, $"{rows} islands and groups have a published rock");
    }

    /// <summary>Whether this cell lies on land of at most so many cells.</summary>
    static bool OnIsland(RealOreLevels land, int row, int col, int most)
    {
        var seen = new HashSet<(int, int)> { (row, col) }; var open = new Queue<(int Row, int Col)>(seen.Select(c => (c.Item1, c.Item2)));
        while (open.Count > 0 && seen.Count <= most)
        {
            var (r, c) = open.Dequeue();
            for (int i = 0; i < 9; i++) { int nr = r + i / 3 - 1, nc = (c + i % 3 - 1 + 3600) % 3600; if (nr is >= 0 and < 1800 && land.IsLand(89.95 - nr / 10.0, nc / 10.0 - 179.95) && seen.Add((nr, nc))) open.Enqueue((nr, nc)); }
        }
        return seen.Count <= most;
    }

    static UnmappedRock RockOfUnmapped(out byte[] file)
    {
        string asset = UnmappedRock.Asset; file = File.ReadAllBytes(Path.Combine(root, "assets", "earth", asset["earth:".Length..]));
        return new UnmappedRock(Path.GetFileName(asset), file);
    }

    /// <summary>EA-0407, decision 0127: rules 7 are rules 5 with a plausible rock on added land that has none on the map. All other land keeps
    /// the rock of rules 5, place for place.</summary>
    static void Unmapped(RegionalGeologyCatalog cat5, string rules5Text, RegionalGeologyCatalog cat, string rulesText)
    {
        int v = cat.Version;
        Check(rulesText.Replace("\"version\": " + v, "\"version\": 5") == rules5Text, $"the file of rules {v} differs from rules 5 in its number alone");
        var rock = RockOfUnmapped(out byte[] file);
        // where it borrows without any map: the ice lands and small islands (the largest is Kerguelen), hardly any other land, and never the sea
        var all = new RealOreLevels(File.ReadAllBytes(Path.Combine(root, "earthdata", RealOreFiles.Shipped.Levels.Name)));
        int had = 0, wrong = 0, bareIslands = 0, sea = 0, ice = 0, iceRock = 0; var none = default(RockMap.Cell); var draw = new Random(6); var kinds = new HashSet<string>();
        for (int row = 0; row < 1800; row++)
            for (int col = 0; col < 3600; col++)
            {
                double lat = 90 - (row + .02 + .96 * draw.NextDouble()) / 10, lon = (col + .02 + .96 * draw.NextDouble()) / 10 - 180; string code = rock.CodeAt(lat, lon, none);
                if (!all.IsLand(lat, lon)) { if (code != null) sea++; }
                else if (all.IsIceLand(lat, lon)) { ice++; if (code != null) { iceRock++; kinds.Add(code); } }
                else { had++; if (code != null) { if (OnIsland(all, row, col, 200)) bareIslands++; else wrong++; } }
            }
        Check(had > 1_400_000 && wrong < had / 100 && sea == 0, $"of {had:N0} places on other land {wrong:N0} borrow a rock, and none at sea ({sea})");
        Check(bareIslands is > 1000 and < 10_000, $"and {bareIslands:N0} on small islands");
        PublishedIslands(rock);
        Check(iceRock > .9 * ice && kinds.Count > 60 && kinds.All(k => cat.ProfileOfCode(k).Regional), $"without any map {(double)iceRock / ice:P1} of Greenland and Antarctica has a rock (the rest is bare rock, which the map knows), of {kinds.Count} kinds, each with a profile");
        var bare = new RockMap.Cell("pa____", "pa____", "glim", false); var loose = new RockMap.Cell("ig____", null, "glim", false);
        Check(rock.CodeAt(-80, 20, bare) == null && rock.CodeAt(-80, 20, loose) is string deep && deep == rock.CodeAt(-80, 20, none), "where rock shows through the ice the map decides; ice alone is no rock");
        Check(Throws(() => cat.AttachRocks(null)) && cat.Fingerprint != cat5.Fingerprint, $"rules {v} needs the rock of unmapped land, and has a fingerprint of its own");

        byte[] other = (byte[])file.Clone(); other[^1] ^= 1;
        bool Refuses(string name, byte[] data) { try { new UnmappedRock(name, data); return false; } catch (InvalidDataException) { return true; } }
        Check(Refuses(rock.Name, other) && Refuses("rock-unmapped-1.bin", file),
            "no other bytes under that name, and no other name: worlds save the name alone");

        string set = Environment.GetEnvironmentVariable("EARTH_ROCK_SET");
        if (string.IsNullOrEmpty(set)) set = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth", "ground", "global-rock-30s-1.egts");
        if (!File.Exists(set)) { Skip(4, $"rules {v} against rules 5; no rock set at " + set + " (EARTH_ROCK_SET)"); return; }
        var map = new RockMap(Path.GetFileName(set), GroundTile.ReadAllFromFile(set));
        var c5 = new RegionalGeologyCatalog(gridText, rules5Text); c5.AttachRocks(map); var c6 = new RegionalGeologyCatalog(gridText, rulesText); c6.AttachRocks(map, rock);
        int asked = 0, differ = 0, under = 0, mapped5 = 0, mapped6 = 0;
        // one tile of the rock set after the other: it keeps only a few unpacked
        foreach (var (lat, lon) in Enumerable.Range(0, 400_000).Select(_ => (Lat: Math.Asin(draw.NextDouble() * 2 - 1) * 180 / Math.PI, Lon: draw.NextDouble() * 360 - 180)).OrderBy(p => (Math.Floor(p.Lat / 10), Math.Floor(p.Lon / 10))))
        {
            var a = c5.At(lat, lon); var b = c6.At(lat, lon);
            if (all.IsIceLand(lat, lon)) { under++; if (a.HasRegionalBedrock) mapped5++; if (b.HasRegionalBedrock) mapped6++; }
            else if (rock.CodeAt(lat, lon, default) == null) { asked++; if (a.Profile.Id != b.Profile.Id || a.Lithology != b.Lithology || a.Sediment != b.Sediment || a.Province != b.Province || a.Filled != b.Filled || a.Source != b.Source) differ++; }
        }
        Check(differ == 0, $"{asked:N0} places that borrow no rock have the same rock under rules 5 and {v} ({differ} not)");
        Check(mapped6 > .97 * under && mapped5 < .4 * under, $"of {under:N0} places in Greenland and Antarctica {(double)mapped5 / under:P0} had rock under rules 5 and {(double)mapped6 / under:P0} have it under rules {v}");
        var guess = c6.At(72, -40); Check(guess.Source.StartsWith("nobody has mapped the rock here", StringComparison.Ordinal) && !guess.Filled, "under the ice the rock is said to be a guess, and not the nearest mapped cell's");
        Check(c6.At(65.17, -49.82).Profile.Id == c5.At(65.17, -49.82).Profile.Id, "Isua's bare rock stays as the map has it");
    }

    static void VanillaMaterials()
    {
        string assets = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory", "assets", "survival", "worldproperties", "block");
        string withDeposit = Path.Combine(assets, "rockwithdeposit.json"), plain = Path.Combine(assets, "rock.json");
        if (!File.Exists(withDeposit) || !File.Exists(plain))
        {
            Skip(new[] { cat2, cat3, cat4, cat5, cat7 }.Sum(c => c.Materials.Count()) + cat2.Preserve.Count() + 2,
                "vanilla material checks need installed game assets: " + withDeposit + " and " + plain);
            return;
        }
        var rockCodes = Regex.Matches(File.ReadAllText(withDeposit), "\"?[Cc]ode\"?\\s*:\\s*\"([a-z]+)\"").Select(m => "game:rock-" + m.Groups[1].Value).ToHashSet();
        var looseCodes = Regex.Matches(File.ReadAllText(plain), "\"?[Cc]ode\"?\\s*:\\s*\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var cat in new[] { cat2, cat3, cat4, cat5, cat7 })
            foreach (var m in cat.Materials)
                Check(rockCodes.Contains(m.Vanilla), $"v{cat.Version} {m.Id} -> {m.Vanilla} exists in the installed game");
        foreach (string p in cat2.Preserve) Check(rockCodes.Contains("game:" + p), "preserved " + p + " is a real rock block");
        Check(looseCodes.Contains("chalk") && looseCodes.Contains("chert") && !looseCodes.Contains("tuff"), "chalk/chert have sand+gravel variants; tuff has none (never a top bed)");
        Check(cat2.Materials.All(m => m.Asset != "game:rock-mudstone"), "GA mudstone (bauxite recipe) never selected");
    }

    // ------------------------------------------------------------------------------------------------ v2 categories

    static void V2Categories()
    {
        // 0.12's rules 1 had regional bedrock in 46707 cells (its grid unfilled)
        const int known1 = 46707;
        int known2 = 0, filled = 0;
        for (int z = 0; z < 360; z++) for (int x = 0; x < 720; x++)
        {
            double lat = 89.75 - z * .5, lon = -179.75 + x * .5;
            var s = cat2.At(lat, lon);
            if (s.HasRegionalBedrock) known2++;
            if (s.Filled) filled++;
        }
        Info($"cells with regional bedrock: v2 {known2} ({filled} v2 cells borrow a neighbour's category; 0.12's v1 had {known1})");
        Check(known2 > known1 + 5000, "v2 fills coastal/no-data and pyroclastic cells");
        foreach (var (name, lat, lon) in new[] { ("Bergen", 60.39, 5.32), ("Hawaii Hilo", 19.72, -155.08), ("Hawaii Kona", 19.64, -155.99) })
        {
            int v2 = 0, n = 0;
            for (double dy = -.06; dy <= .061; dy += .03) for (double dx = -.06; dx <= .061; dx += .03)
            { n++; if (cat2.At(lat + dy, lon + dx).HasRegionalBedrock) v2++; }
            Info($"{name}: regional bedrock at {v2}/{n} (v2)");
            Check(v2 == n, name + " coast gets regional bedrock in v2");
        }
        foreach (var (name, lat, lon) in new[] { ("Ecuador Andes (py cell)", -0.25, -78.75), ("Kyushu (py cell)", 32.75, 131.25), ("Kamchatka (py cell)", 58.25, 159.25), ("Taupo NZ (py cell)", -38.25, 176.25), ("Sierra Madre Occidental (py cell)", 22.75, -104.25) })
        {
            var s2 = cat2.At(lat, lon, false);
            // use the exact centre of a known pyroclastic cell; the Voronoi owner may be a neighbour, so search the cell
            bool any = false;
            for (double dy = -.2; dy <= .2; dy += .1) for (double dx = -.2; dx <= .2; dx += .1)
            { var t = cat2.At(lat + dy, lon + dx); if (t.Lithology == 12 && t.Profile.Id == "pyroclastic") any = true; }
            Info($"{name}: v2 profile={s2.Profile.Id}");
            Check(any, name + " maps to the pyroclastic (andesite/tuff) profile in v2");
        }
        foreach (var (name, lat, lon) in new[] { ("Dover cliffs", 51.13, 1.32), ("Champagne (Reims)", 49.25, 4.03), ("Salisbury Plain", 51.2, -1.8), ("Stevns Klint", 55.3, 12.4), ("Austin chalk", 30.3, -97.75), ("Selma chalk", 32.4, -87.0) })
        {
            var s = cat2.At(lat, lon);
            Info($"{name}: v2 profile={s.Profile.Id} province={s.Province} lith={s.Lithology}");
            Check(s.Profile.Id == "chalk-cretaceous" && s.Profile.Beds[0].Material == "chalk" && s.Profile.Beds.Any(b => b.Material == "chert"), name + " has a chalk-with-flint sequence in v2");
        }
        Check(cat2.At(48.0, -3.5).Profile.Id != "chalk-cretaceous", "Armorican crystalline Brittany is not chalk");
        Check(cat2.ProfileById("carbonate").Beds.Any(b => b.Material == "chert"), "Carbonate sequence carries chert bands");
        Check(cat2.Preserve.Contains("rock-kimberlite") && cat2.Preserve.Contains("rock-suevite") && cat2.Preserve.Contains("rock-bauxite"), "v2 keeps vanilla kimberlite/suevite (diamond hosts) and bauxite");
        foreach (var p in cat2.AllProfiles) if (p.Beds.Length > 0) Check(p.Beds[0].Material != "tuff", p.Id + " never starts with tuff (no tuff sand/gravel; rules 5 give it a stand-in's)");
    }

    // ------------------------------------------------------------------------------------------------ resources (unit)

    static void ResourceUnits()
    {
        var basalt = new GeologySample(2, 0, cat2.ProfileById("mafic-volcanic"), null, "fixture");
        var granite = new GeologySample(9, 0, cat2.ProfileById("felsic-plutonic"), null, "fixture");
        var lake = new GeologySample(3, 22, cat2.ProfileById("siliciclastic"), null, "fixture");
        var dune = new GeologySample(3, 11, cat2.ProfileById("siliciclastic"), null, "fixture");
        var peat = new GeologySample(1, 24, cat2.ProfileById("covered"), null, "fixture");
        DepositSite S(double slope, double t = 12, double wet = .6, bool fresh = false, bool marine = false, bool ice = false, bool under = false)
            => new(marine, false, ice, under || marine, fresh, t, 800, 0, slope * 2.4, 2.4, wet);
        Check(SurfaceDeposits.ClayFactor(basalt, S(5)) >= 1, "Weathered basalt keeps full clay frequency (Deccan black soils)");
        Check(SurfaceDeposits.ClayFactor(granite, S(5, 25, .8)) >= .9, "Tropical crystalline saprolite keeps clay");
        Check(SurfaceDeposits.ClayFactor(granite, S(500)) is > 0 and < .6, "Steep ground reduces but never vetoes clay");
        Check(SurfaceDeposits.ClayFactor(lake, S(5)) > SurfaceDeposits.ClayFactor(dune, S(5)), "Lacustrine clay favoured over dune sand");
        Check(SurfaceDeposits.ClayFactor(lake, S(5, marine: true)) == 0 && SurfaceDeposits.ClayFactor(lake, S(5, ice: true)) == 0, "No clay on the sea floor or glaciers");
        Check(SurfaceDeposits.ClayFactor(lake, S(5, fresh: true, under: true)) > .9, "River/lake-bed centres keep clay (bank patches)");
        // peat
        Check(SurfaceDeposits.PeatFactor(peat, S(3, -3.7, .5)) > 0, "Mapped Hudson Bay Lowland peat allowed (cold, modest precipitation)");
        Check(SurfaceDeposits.PeatFactor(peat, S(3, -9, .55)) > 0, "Permafrost peat plateau allowed (-9 C)");
        Check(SurfaceDeposits.PeatFactor(peat, S(3, -19, .6)) == 0 && SurfaceDeposits.PeatFactor(granite, S(3, -14, .6)) == 0, "Polar desert has no peat");
        Check(SurfaceDeposits.PeatFactor(peat, S(3, 27, .9)) > 0, "Tropical peat swamp allowed (no 18 C ceiling)");
        Check(SurfaceDeposits.PeatFactor(granite, S(3, 10, .2)) == 0, "Dry unmapped ground has no peat");
        Check(SurfaceDeposits.PeatFactor(granite, S(3, 6, .7)) > 0, "Wet flat boreal rock (Shield) can hold peat");
        Check(SurfaceDeposits.PeatFactor(granite, S(300, 6, .7)) == 0 && SurfaceDeposits.PeatFactor(granite, S(120, 9, .97)) > 0, "No peat cliffs; hyper-oceanic blanket bog on moderate slopes");
        Check(SurfaceDeposits.PeatFactor(peat, S(3, 10, .9, under: true)) == 0, "No peat centred under water");
        // salt
        var salt = new GeologySample(14, 28, cat2.ProfileById("evaporitic"), null, "fixture");
        var none = new GeologySample(3, 0, cat2.ProfileById("siliciclastic"), null, "fixture");
        var dry = S(2, 20, .1);
        Check(SurfaceDeposits.SaltDecision(salt, dry, true, true) == SurfaceDeposits.SaltPermission.Favoured, "Evidence-positive surface salt flat favoured (skips the warm-desert gate)");
        Check(SurfaceDeposits.SaltDecision(none, dry, false, true) == SurfaceDeposits.SaltPermission.Native, "Missing evidence keeps native surface attempts");
        Check(SurfaceDeposits.SaltDecision(none, dry, false, false) == SurfaceDeposits.SaltPermission.Native && SurfaceDeposits.SaltDecision(salt, dry, true, false) == SurfaceDeposits.SaltPermission.Native, "Buried salt keeps native behaviour with or without evidence");
        Check(SurfaceDeposits.SaltDecision(salt, S(2, 20, .1, marine: true), true, true) == SurfaceDeposits.SaltPermission.Deny && SurfaceDeposits.SaltDecision(salt, S(2, -20, .1, ice: true), true, false) == SurfaceDeposits.SaltPermission.Deny, "No salt beds under the sea or ice even with evidence");
        Check(SurfaceDeposits.SaltMapValue(1234, false) == 1234 && SurfaceDeposits.SaltMapValue(1234, true) == 0, "Native salt map values survive on Earth");
    }

    // ------------------------------------------------------------------------------------------------ eligibility

    static readonly Dictionary<string, TerrainModel> models = new();
    /// <summary>Terrain models are expensive (river index); share them between sections.</summary>
    static TerrainModel Model(GoldenWorld w)
    {
        string key = w.Name + "," + w.Seed;
        return models.TryGetValue(key, out var m) ? m : models[key] = w.Build(data);
    }
    static readonly Dictionary<(RegionalGeologyCatalog, string), RockWorld> rocks = new();
    /// <summary>The production sampler, beds, cover and deposit site of a catalogue on a layout (RockWorld), shared like the models.</summary>
    static RockWorld Rock(RegionalGeologyCatalog cat, GoldenWorld w)
    {
        string key = w.Name + "," + w.Seed + "," + w.Width.ToString("R", CultureInfo.InvariantCulture);
        var model = Model(w);
        lock (rocks) return rocks.TryGetValue((cat, key), out var r) ? r : rocks[(cat, key)] = new RockWorld(cat, model, w.Seed, w.Width);
    }

    static readonly Dictionary<string, GoldenWorld> userWorlds = new();
    /// <summary>A new 1:100 world of the "earth" play style at this World height (the Earth tab's), as the menu makes it.</summary>
    static GoldenWorld UserWorld(int height, int seed = 12345)
    {
        string name = "user-h" + height + "-s" + seed;
        return userWorlds.TryGetValue(name, out var w) ? w : userWorlds[name] = GoldenWorld.Of(root, data,
            new RealFixture { Name = name, Kind = "user", Seed = seed, Height = height, ContactWidth = 96 });
    }

    static void Eligibility()
    {
        var means = new List<double>();
        foreach (int h in new[] { 256, 384, 1024 })
        {
            var w = UserWorld(h);
            var model = Model(w);
            double cellBlocks = model.Geometry.BlocksPerDegreeZ * .5;
            var rnd = new Random(7);
            int eligible = 0, allowed = 0, nearFresh = 0, freshAllowed = 0; double sum = 0;
            while (eligible < 12000)
            {
                double x = rnd.NextDouble() * w.W, z = rnd.NextDouble() * w.L;
                var c = model.GetColumn(x, z);
                if (c.Gutter || c.Water != 0 || c.IceBottom <= c.Top) continue;
                var cl = data.SampleClimate(c.Lat, c.Lon);
                if (cl.Rain / 255.0 < 0.27 || cl.TMean - 0.0065 * Math.Max(0, c.Elev) < -10) continue;
                var s = Rock(cat2, w).Sample(x, z, out _);
                if (s.OutsideEarth) continue;
                eligible++;
                var site = DepositSite.At(model, x, z, out _, DepositSite.RulesTwoFootprintBlocks);
                double f = SurfaceDeposits.ClayFactor(s, site);
                if (f > 0) allowed++;
                sum += Math.Min(1, f);
                if (site.NearFreshWater) { nearFresh++; if (f > 0) freshAllowed++; }
            }
            double mean = sum / eligible;
            means.Add(mean);
            Info($"h{h}: clay allowed on {100.0 * allowed / eligible:0.0}% (v2) of {eligible} vanilla-eligible land columns; mean multiplier {mean:0.000}; near fresh water {freshAllowed}/{nearFresh} allowed  [baseline 0.12.2: 64.5% / 57.1% / 33.1% at h256/384/1024, near-water 63/408 .. 25/408]");
            Check(allowed >= .85 * eligible, $"h{h}: clay attempts allowed on >= 85% of vanilla-eligible land");
            Check(mean >= .8, $"h{h}: clay multiplier averages >= 0.8");
            Check(freshAllowed == nearFresh, $"h{h}: river/lake water depth never vetoes clay");
            if (h == 384) PeatChecks(w, model, cellBlocks);
        }
        Check(means.Max() - means.Min() < .05, $"clay frequency independent of world height (means {string.Join(" / ", means.Select(m => m.ToString("0.000", CultureInfo.InvariantCulture)))})");
    }

    static void PeatChecks(GoldenWorld w, TerrainModel model, double cellBlocks)
    {
        var g = JsonSerializer.Deserialize<GeologyGrid.GridFile>(gridText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        int cells = 0, land = 0, ok = 0; double sum = 0;
        var failures = new List<string>();
        for (int zc = 0; zc < 360; zc++) for (int xc = 0; xc < 720; xc++)
        {
            if (g.Sediment[zc * 720 + xc] != 24) continue;
            cells++;
            double lat = 89.75 - zc * .5, lon = -179.75 + xc * .5;
            model.Geometry.FromGeo(lat, lon, out double px, out double pz);
            var site = DepositSite.At(model, px, pz, out var c, DepositSite.RulesTwoFootprintBlocks);
            if (site.Underwater || site.Ice || site.Marine) continue;
            land++;
            var s = Rock(cat2, w).Sample(px, pz, out _);
            double f = SurfaceDeposits.PeatFactor(s, site);
            sum += f;
            if (f > 0) ok++; else if (failures.Count < 6) failures.Add($"{lat},{lon} T={site.Temperature:0.0} wet={site.Wetness:0.00} slope={site.Slope:0} sed={s.Sediment}");
        }
        Info($"mapped peat cells: {cells}, dry-land centres {land}, peat eligible at {ok} ({100.0 * ok / land:0.0}%), mean factor {sum / land:0.00} [baseline 0.12.2: 139/415 = 33.5%]" + (failures.Count > 0 ? "; e.g. not eligible: " + string.Join("; ", failures) : ""));
        Check(ok >= .9 * land, "mapped peat is eligible on >= 90% of its dry-land cells");
        foreach (var (name, lat, lon) in new[] { ("Latvia", 57.0, 25.0), ("Lithuania", 55.5, 24.0), ("Finland", 63.0, 26.0), ("West Siberian Lowland", 61.0, 75.0), ("Hudson Bay Lowlands", 54.0, -84.0), ("Ireland midlands", 53.3, -7.8), ("Scotland Flow Country", 58.4, -3.8), ("Central Kalimantan", -2.5, 114.0), ("Riau, Sumatra", 0.5, 102.0) })
        {
            int n = 0, eligible = 0; double mean = 0;
            for (double dy = -.3; dy <= .31; dy += .15) for (double dx = -.3; dx <= .31; dx += .15)
            {
                model.Geometry.FromGeo(lat + dy, lon + dx, out double px, out double pz);
                var site = DepositSite.At(model, px, pz, out _, DepositSite.RulesTwoFootprintBlocks);
                if (site.Underwater || site.Marine) continue;
                n++;
                double f = SurfaceDeposits.PeatFactor(Rock(cat2, w).Sample(px, pz, out _), site);
                if (f > 0) eligible++;
                mean += f;
            }
            Info($"{name}: peat eligible at {eligible}/{n} land points, mean factor {(n > 0 ? mean / n : 0):0.00}");
            Check(n > 0 && eligible >= .6 * n, name + ": peat eligible across the region");
        }
    }

    // ------------------------------------------------------------------------------------------------ v2 strata

    static void V2Exposure()
    {
        var w = UserWorld(384);
        var model = Model(w);
        var geo = model.Geometry;
        double cellBlocks = geo.BlocksPerDegreeZ * .5;
        var gs = cat2.Generation;
        var reference = new GeologyReference(model, w.Seed, cellBlocks, gs.DatumRadiusCells.Value, gs.StrataThicknessPerSeaLevel.Value, gs.DatumUndulation.Value, gs.ThicknessVariation.Value);
        Info($"thickness scale {reference.ThicknessScale:0} blocks at height 384 (sea {model.SeaLevel})");
        Span<int> b = stackalloc int[BedLayout.MaxBeds];
        // canyon/valley transects: distinct surface rocks within one profile
        foreach (var (name, lat, lon0, lon1) in new[] { ("Grand Canyon", 36.10, -112.45, -111.85), ("Rhine gorge (Middle Rhine)", 50.15, 7.45, 7.85), ("Alps, Rhone valley (Valais)", 46.25, 7.0, 7.7), ("Dover cliffs coast", 51.13, 1.0, 1.45) })
        {
            var byProfile = new Dictionary<string, HashSet<string>>();
            int steps = 400;
            for (int i = 0; i <= steps; i++)
            {
                geo.FromGeo(lat, lon0 + (lon1 - lon0) * i / steps, out double x, out double z);
                var c = model.GetColumn(x, z);
                var s = Rock(cat2, w).Sample(x, z, out _);
                if (s.HasRegionalBedrock)
                {
                    int top = Math.Min(c.Top, c.IceBottom - 1);
                    reference.At(x, z, out double datum, out double thick);
                    int beds = ReferenceBeds.Boundaries(s.Profile, datum, thick, b);
                    string m = cat2.Materials[s.Profile.MaterialOf(ReferenceBeds.BedAtHeight(top, b, beds, 0))].Id;
                    (byProfile.TryGetValue(s.Profile.Id, out var set) ? set : byProfile[s.Profile.Id] = new()).Add(m);
                }
            }
            int best = byProfile.Count == 0 ? 0 : byProfile.Values.Max(v => v.Count);
            Info($"{name}: surface beds per profile v2 {{{string.Join("; ", byProfile.Select(p => p.Key + ": " + string.Join(",", p.Value)))}}}");
            if (name != "Dover cliffs coast") Check(best >= 2, name + ": v2 valley/canyon exposes >= 2 beds of one sequence");
            else Check(byProfile.TryGetValue("chalk-cretaceous", out var chalk) && chalk.Contains("chalk"), "Dover: chalk at the surface");
        }
        // global statistics over random regional land columns
        var rnd = new Random(11);
        int n = 0, deeper = 0, basement = 0; var thickRatio = new List<double>();
        var mountain = new List<double>(); var lowland = new List<double>();
        while (n < 6000)
        {
            double x = rnd.NextDouble() * w.W, z = rnd.NextDouble() * w.L;
            var c = model.GetColumn(x, z);
            if (c.Gutter || c.Water != 0 || c.IceBottom <= c.Top) continue;
            var s = Rock(cat2, w).Sample(x, z, out _);
            if (!s.HasRegionalBedrock || s.Profile.Beds.Length < 2) continue;
            n++;
            reference.At(x, z, out double datum, out double thick);
            int beds = ReferenceBeds.Boundaries(s.Profile, datum, thick, b);
            int bed = ReferenceBeds.BedAtHeight(c.Top, b, beds, 0);
            if (bed > 0) deeper++;
            if (bed >= beds) basement++;
            // first-bed thickness does not grow with local height
            (c.Top - model.SeaLevel > 90 ? mountain : lowland).Add(s.Profile.Beds[0].Fraction * thick);
        }
        double mMean = mountain.Count > 0 ? mountain.Average() / 1 : 0, lMean = lowland.Count > 0 ? lowland.Average() : 0;
        Info($"v2: {100.0 * deeper / n:0.0}% of regional land columns expose a bed below the first ({100.0 * basement / n:0.0}% basement); Normalised first-bed thickness/fraction: mountains {mMean:0.0} vs lowlands {lMean:0.0} blocks");
        Check(deeper > n * .1 && deeper < n * .8, "v2 surface shows lower beds in a minority-to-majority of columns, not everywhere");
        Check(mountain.Count == 0 || Math.Abs(mMean - lMean) < .25 * lMean, "v2 bed thickness does not scale with local column height");
    }

    // ------------------------------------------------------------------------------------------------ anti-grid

    static void AntiGrid()
    {
        var w = UserWorld(384);
        var model = Model(w);
        var geo = model.Geometry;
        double cellBlocks = geo.BlocksPerDegreeZ * .5;
        var gs = cat2.Generation;
        // displacement stats and continuity
        var rnd = new Random(3);
        var d1 = new List<double>(); var d2 = new List<double>(); double maxJump = 0, maxJumpV1 = 0, maxRate = 0;
        (double X, double Z) V2(double x, double z) => ContactWarp.RulesTwo(x, z, w.Seed, w.Width, cellBlocks, gs.WarpLowWavelengthCells.Value, gs.WarpLowAmplitudeCells.Value);
        double Step((double X, double Z) a, (double X, double Z) b, double dx, double dz) => Math.Abs(b.X - a.X - dx) + Math.Abs(b.Z - a.Z - dz);
        for (int i = 0; i < 100000; i++)
        {
            double x = rnd.NextDouble() * w.W, z = rnd.NextDouble() * w.L;
            var a = ContactWarp.RulesOne(x, z, w.Seed, w.Width);
            var v = V2(x, z);
            d1.Add(Math.Sqrt((a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z)));
            d2.Add(Math.Sqrt((v.X - x) * (v.X - x) + (v.Z - z) * (v.Z - z)));
            maxJump = Math.Max(maxJump, Math.Max(Step(v, V2(x + 1, z), 1, 0), Step(v, V2(x, z + 1), 0, 1)));
            maxJumpV1 = Math.Max(maxJumpV1, Math.Max(Step(a, ContactWarp.RulesOne(x + 1, z, w.Seed, w.Width), 1, 0), Step(a, ContactWarp.RulesOne(x, z + 1, w.Seed, w.Width), 0, 1)));
            // continuity: the change over a tiny step shrinks with the step (no discontinuity anywhere)
            maxRate = Math.Max(maxRate, Math.Max(Step(v, V2(x + 1e-3, z), 1e-3, 0), Step(v, V2(x, z + 1e-3), 0, 1e-3)) / 1e-3);
        }
        d1.Sort(); d2.Sort();
        Info($"cell = {cellBlocks:0} blocks; warp displacement v1 median {d1[d1.Count / 2]:0} p90 {d1[d1.Count * 9 / 10]:0} max {d1[^1]:0}; v2 median {d2[d2.Count / 2]:0} p90 {d2[d2.Count * 9 / 10]:0} max {d2[^1]:0}; largest change per block step v1 {maxJumpV1:0.00}, v2 {maxJump:0.00}; largest local rate {maxRate:0.00}");
        Check(maxRate < 1.25 * maxJump + .5 && maxJump < maxJumpV1 + 2.5, "v2 warp is continuous and only modestly steeper than v1");
        // boundary offsets from the source grid lines, along east-west and north-south transects
        double M2 = GridOffset(cat2, geo, w, cellBlocks, out int b2);
        Info($"category contacts: mean distance to the nearest 0.5-degree grid line = {M2:0.000} cell (v2, {b2} contacts); 0 = pure grid, 0.25 = no grid trace");
        Check(M2 >= .18, "v2 contacts do not follow the 0.5-degree grid");
    }
    static double GridOffset(RegionalGeologyCatalog cat, EarthGeometry geo, GoldenWorld w, double cellBlocks, out int count)
    {
        double sum = 0; count = 0;
        var rnd = new Random(19);
        for (int t = 0; t < 120; t++)
        {
            bool eastWest = t % 2 == 0;
            double lat = -50 + rnd.NextDouble() * 115, lon = -170 + rnd.NextDouble() * 330;
            geo.FromGeo(lat, lon, out double x0, out double z0);
            GeologySample prev = default; bool has = false;
            for (int i = 0; i < 6000; i += 2)
            {
                double x = eastWest ? x0 + i : x0, z = eastWest ? z0 : z0 + i;
                var s = Rock(cat, w).Sample(x, z, out var o);
                if (o.InGutter) break;
                if (has && (s.Lithology != prev.Lithology || s.Sediment != prev.Sediment) && s.Lithology != 0 && prev.Lithology != 0)
                {
                    // where is this contact relative to the source grid lines (in cell units)?
                    double coord = eastWest ? (o.Lon + 180) * 2 : (90 - o.Lat) * 2;
                    double frac = coord - Math.Floor(coord);
                    sum += Math.Min(frac, 1 - frac);
                    count++;
                }
                prev = s; has = true;
            }
        }
        return count > 0 ? sum / count : 0;
    }

    // ------------------------------------------------------------------------------------------------ threads

    static void Threads()
    {
        var w = UserWorld(384);
        var model = Model(w);
        var geo = model.Geometry;
        double cellBlocks = geo.BlocksPerDegreeZ * .5;
        var gs = cat2.Generation;
        var reference = new GeologyReference(model, w.Seed, cellBlocks, gs.DatumRadiusCells.Value, gs.StrataThicknessPerSeaLevel.Value, gs.DatumUndulation.Value, gs.ThicknessVariation.Value);
        int count = 20000;
        var xs = new double[count]; var zs = new double[count];
        var rnd = new Random(23);
        for (int i = 0; i < count; i++) { geo.FromGeo(rnd.NextDouble() * 120 - 55, rnd.NextDouble() * 340 - 170, out xs[i], out zs[i]); xs[i] = Math.Floor(xs[i]); zs[i] = Math.Floor(zs[i]); }
        string Eval(int i)
        {
            Span<int> b = stackalloc int[BedLayout.MaxBeds];
            var s = Rock(cat2, w).Sample(xs[i], zs[i], out _);
            reference.At(xs[i], zs[i], out double datum, out double thick);
            int beds = ReferenceBeds.Boundaries(s.Profile, datum, thick, b);
            return s.Profile.Id + ":" + datum.ToString("R", CultureInfo.InvariantCulture) + ":" + string.Join(",", b.Slice(0, beds).ToArray());
        }
        var sequential = new string[count];
        for (int i = 0; i < count; i++) sequential[i] = Eval(i);
        var parallel = new string[count];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => parallel[i] = Eval(i));
        // shuffled order across threads exercises the per-thread lattice cache
        var order = Enumerable.Range(0, count).OrderBy(i => (i * 7919) % count).ToArray();
        var shuffled = new string[count];
        Parallel.ForEach(order, i => shuffled[i] = Eval(i));
        Check(sequential.SequenceEqual(parallel) && sequential.SequenceEqual(shuffled), $"v2 samples/reference/boundaries identical across {Environment.ProcessorCount} threads and evaluation orders");
    }

    // ------------------------------------------------------------------------------------------------ performance

    static void Performance()
    {
        var w = UserWorld(384);
        var model = Model(w);
        var geo = model.Geometry;
        double cellBlocks = geo.BlocksPerDegreeZ * .5;
        var gs = cat2.Generation;
        var reference = new GeologyReference(model, w.Seed, cellBlocks, gs.DatumRadiusCells.Value, gs.StrataThicknessPerSeaLevel.Value, gs.DatumUndulation.Value, gs.ThicknessVariation.Value);
        Span<int> b = stackalloc int[BedLayout.MaxBeds];
        int chunks = 40; long sink = 0;
        double[] cxs = new double[chunks], czs = new double[chunks];
        for (int k = 0; k < chunks; k++) { geo.FromGeo(45 + k * .3, 5 + k * .4, out double x, out double z); cxs[k] = Math.Floor(x / 32) * 32; czs[k] = Math.Floor(z / 32) * 32; }
        // warm caches
        for (int k = 0; k < chunks; k++) model.GetColumn(cxs[k], czs[k]);
        var sw = Stopwatch.StartNew();
        for (int k = 0; k < chunks; k++) for (int zz = 0; zz < 32; zz++) for (int xx = 0; xx < 32; xx++) sink += model.GetColumn(cxs[k] + xx, czs[k] + zz).Top;
        double getColumn = sw.Elapsed.TotalMilliseconds / chunks;
        sw.Restart();
        for (int k = 0; k < chunks; k++) for (int zz = 0; zz < 32; zz++) for (int xx = 0; xx < 32; xx++)
        {
            var s = Rock(cat2, w).Sample(cxs[k] + xx, czs[k] + zz, out _);
            reference.At(cxs[k] + xx, czs[k] + zz, out double datum, out double thick);
            int beds = ReferenceBeds.Boundaries(s.Profile, datum, thick, b), bed = 0;
            for (int y = 200; y > 0; y--) { bed = ReferenceBeds.BedAtHeight(y, b, beds, bed); sink += s.Profile.MaterialOf(bed); }
        }
        double v2Strata = sw.Elapsed.TotalMilliseconds / chunks;
        Info($"per 32x32 chunk, 200 rock blocks per column: GetColumn alone {getColumn:0.00} ms (0.12.2 called it 2-3x per column in the geology passes; now only for cover candidates); v2 strata {v2Strata:0.00} ms (sink {sink % 7})");
        // gravel lens coverage
        foreach (byte cls in new byte[] { 2, 15, 19 })
        {
            double cov = Rock(cat2, w).Cover.Lenses.Coverage(cls), t = GravelLenses.Threshold(cov), core = GravelLenses.Threshold(cov * .4);
            int hit = 0, two = 0, total = 40000; var r = new Random(cls);
            for (int i = 0; i < total; i++) { double m = GravelLenses.Mask(r.NextDouble() * 1e6, r.NextDouble() * 1e6, w.Seed); if (m >= t) { hit++; if (m >= core) two++; } }
            Info($"GUM class {cls}: v2 gravel lenses on {100.0 * hit / total:0.0}% of columns (target {100 * cov:0}%), 2 blocks thick on {100.0 * two / total:0.0}%");
            Check(Math.Abs((double)hit / total - cov) < .05, $"gravel coverage for class {cls} near its target");
        }
    }
}
