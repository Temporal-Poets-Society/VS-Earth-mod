using System.Reflection;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;

namespace EarthRuler;

/// <summary>
/// The ground and ore ruler (SU-0013 step O1; the coordinator's decision of 29 November 2026 and Fable's W4: before the
/// ground or ore areas move, a level must execute them). Level A reads neither (the model holds no ground column or ore),
/// level B records only the default world (ground columns, ore layers, ore maps and real bauxite all off), so this measures
/// Earth's ground-column and ore Core code itself, from the candidate's EarthMap.dll, exactly, independent of the row's own
/// options: the row gives the geometry, the seed, the depth choice and which ground sets it reads.
/// <list type="bullet">
/// <item>ground columns as EarthGround.TryCreate loads them (the rules asset, the tile sets from the mod or the store, the 30"
/// sets of the store's ground folder when the row reads them), then <c>At</c> and <c>Build</c> on level A's 35 places, a
/// 6 x 9 degree grid and short lines at 0.004 degree steps, for ground rules 0, 2 and 3 and seven kinds of place (land with
/// relief, arid floodplain, beach with a shore code, lake, sea, river bed by reach, the unknown place): every public field of
/// the sample (the rules 3 plan included), the built column's arrays, Describe and the soil; the tile stack's numbers and
/// categories (plain and seamless) on the grid; the depth curves;</item>
/// <item>ore layers v4 and v5 over those columns: each segment's code, the surface rule, the basin, every rule's
/// <c>Allows</c> at a few depths and hosts, the regional codes, the evaporite basins on a grid, the packing helpers;</item>
/// <item>the deposit catalogue (ore-deposits-v1, files in ordinal order) planned at the row's scale with ore rules 4 and 5
/// (the valley search over a fixed synthetic layer field), at rate 1 and 0.5 and with every fourth code not installed, each
/// body's plan and its blocks placed into synthetic columns (bounded per body), each area's beds; real bauxite the same;</item>
/// <item>the regional ore heat maps (v2 and v1), the saved ore tuning (the row's and three fixed ones), profiles, rate
/// rules, bed sets, textures, the background rules and the deposit sets.</item>
/// </list>
/// Output: the row's relevant params, the data's identity, one line per measure ("measure name hash count", ordinal by
/// name), then the input fingerprint. The file's SHA-256 is the row's ground value. Internal members are reached only
/// through the public ones; collections without an order (hash sets) are hashed sorted.
/// </summary>
public static class Ground
{
    /// <summary>2: SHA-256 per measure, readable counts, the reference compare; Codex's review of version 1 answered.
    /// 3 (SU-0013 O2's precondition): the code tables swept whole (<see cref="Tables"/>); the shared helpers' constants and
    /// optional defaults (<see cref="SharedTypes"/>), the packed assets unpacked with the candidate's maxBytes; regional
    /// geology and the vanilla strata's reference over the row's model (<see cref="Geology"/>); every measure of version 2
    /// is unchanged, the new ones have names of their own.
    /// 4 (SU-0013 O2, the geology mutation sample on the base): the bed layout and the reference surface at every geology
    /// sample; columns just inside each pole within the contact warp's reach; the clay and peat factors over synthetic deposit
    /// sites (every flag combination, climates, reliefs, footprints down to 0.24 km); version 3's measures unchanged.
    /// 5 (SU-0013 O2, the geology sample's gk1): columns over the one place near a pole where the catalogue's class changes
    /// within the warp's reach (rules 2-3's nunataks at 88.7 S, 147 W), for the row release-2.0.0-1000.
    /// T2 (SU-0013 O2) checks the geology samples on eight threads with two worlds interleaved, in the side file .threads,
    /// a difference failing the row.
    /// 6 (fix window F1): the catalogue's plan at ore rules 6 (plan.r6) where the Earth measured has it, else a note;
    /// version 5's measures unchanged.</summary>
    public const int Version = 6;

    static List<string> threadsLines = new();
    static string threadsFailure;

    sealed class Reader
    {
        public readonly string Mod, Store;
        public readonly SortedDictionary<string, string> Read = new(StringComparer.Ordinal);
        public Reader(string mod, string store) { Mod = mod; Store = store; }

        byte[] File(string rel, string path)
        {
            if (!System.IO.File.Exists(path)) throw new ProbeDataMissing(rel + " is missing (" + path + ")");
            byte[] b = System.IO.File.ReadAllBytes(path);
            Read[rel] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b));
            return b;
        }

        /// <summary>A mod asset ("earth:config/x.json"): the mod folder's file, else its brotli-packed copy; null when neither.</summary>
        public byte[] Asset(string location)
        {
            int colon = location.IndexOf(':');
            string domain = location.Substring(0, colon), path = location.Substring(colon + 1);
            string rel = "mod/assets/" + domain + "/" + path;
            string file = Path.Combine(Mod, "assets", domain, path.Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(file)) return File(rel, file);
            // (SU-0013 O2's precondition, Codex's G4 re-check of O1 point 4) production's PackedAssets.Unpack leaves maxBytes out,
            // so it gets the candidate's default: the ruler passes the candidate's, and Constants measures it
            if (System.IO.File.Exists(file + K<string>(typeof(PackedAssets), "Suffix")))
                return EarthBinary.UnbrotliAll(File(rel + K<string>(typeof(PackedAssets), "Suffix"), file + K<string>(typeof(PackedAssets), "Suffix")), 0, "packed asset", UnbrotliMaxBytes);
            return null;
        }

        public string Text(string location)
        {
            byte[] d = Asset(location) ?? throw new ProbeDataMissing("mod/assets/" + location.Replace(':', '/') + " is missing from " + Mod);
            return d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF ? System.Text.Encoding.UTF8.GetString(d, 3, d.Length - 3) : System.Text.Encoding.UTF8.GetString(d);
        }

        /// <summary>The asset files of a folder ("config/ore-deposits-v1/") as the game lists them: .json (packed or not), ordinal by
        /// location path; each (location, text).</summary>
        public List<(string Location, string Text)> Folder(string domain, string folder)
        {
            string dir = Path.Combine(Mod, "assets", domain, folder.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir)) throw new ProbeDataMissing("mod/assets/" + domain + "/" + folder + " is missing from " + Mod);
            var names = Directory.GetFiles(dir).Select(Path.GetFileName)
                .Select(n => n.EndsWith(K<string>(typeof(PackedAssets), "Suffix"), StringComparison.Ordinal) ? n.Substring(0, n.Length - K<string>(typeof(PackedAssets), "Suffix").Length) : n)
                .Where(n => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(n => folder + n, StringComparer.Ordinal).ToList();
            return names.Select(n => (domain + ":" + folder + n, Text(domain + ":" + folder + n))).ToList();
        }

        /// <summary>A ground set as EarthGround.TryCreate reads it: the mod's asset, else the store's data file of that name,
        /// which must be the release's.</summary>
        public byte[] GroundAsset(string asset)
        {
            byte[] own = Asset(asset);
            if (own != null) return own;
            string name = asset.Substring(asset.LastIndexOf('/') + 1);
            if (Store == null) throw new ProbeDataMissing(asset + " is in the data store and no store was given");
            var f = Array.Find(EarthDataStore.Files, x => x.Name == name) ?? throw new ProbeDataMissing("data/" + name + " is not a file of this build's data store");
            string rel = "store/" + K<string>(typeof(EarthDataStore), "Subfolder") + "/" + name;
            byte[] b = File(rel, EarthDataStore.PathOf(Store, name));
            if (b.LongLength != f.Bytes || !string.Equals(Read[rel], f.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new ProbeDataMissing(rel + " is not the release's");
            return b;
        }

        /// <summary>A 30" set in the store's ground folder: hashed here (GroundTile reads it itself, lazily).</summary>
        public string DataFile(string file)
        {
            if (Store == null) throw new ProbeDataMissing("ground/" + file + " is in the data store and no store was given");
            string path = Path.Combine(Store, file);
            if (System.IO.File.Exists(path)) File("store/" + file.Replace('\\', '/'), path);
            return path;
        }
    }

    /// <summary>Measures one row into <paramref name="outFile"/> (and its .sources). Exit codes: without a reference 0 when the
    /// run completed; with <paramref name="reference"/> (an earlier output of this ruler) 0 only when both files equal the
    /// reference's byte for byte, 1 when they differ (the lines that differ are printed). 2 when data is missing
    /// (<see cref="ProbeDataMissing"/>, from Program), 3 when the run was empty: a required count is 0 (<see cref="Required"/>).</summary>
    public static int Run(string mod, string store, EarthParams p, string outFile, string reference = null)
    {
        threadsLines = new() { "threads not run (no regional geology in this row)" };
        threadsFailure = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // (Codex's second review) the reference is never the output: refused before anything is written
        if (reference != null && Refused(outFile, reference) is { } why) { Console.WriteLine("REFUSED: " + why); return 1; }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var r = new Reader(mod, store);
        List<string> lines;
        try { lines = Measure(p, r); }
        catch (EmptyRun e) { Console.WriteLine("EMPTY RUN (a failure, never a value): " + e.Message); return 3; }
        catch (CasesChanged e) { Console.WriteLine("CASES CHANGED (the candidate's case set is not the ruler's): " + e.Message); return 1; }
        string text = string.Join("\n", r.Read.Select(kv => kv.Key + " " + kv.Value));
        lines.Add("inputs " + r.Read.Count + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", r.Read.Select(kv => "read " + kv.Key + " " + kv.Value));
        File.WriteAllText(outFile + ".threads", string.Join("\n", threadsLines) + "\n");
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        if (threadsFailure != null) { Console.WriteLine("THREADS DIFFER: " + threadsFailure); return 1; }
        return reference == null ? 0 : Compare(outFile, reference);
    }

    /// <summary>Why the output may not be written beside this reference, or null: paths are literal (a wildcard is refused),
    /// and the output's folder, links and junctions resolved, may be neither the reference's folder nor inside it, so a run
    /// can never write over the reference it is compared with (as tools/Test-PatchOrder.ps1 refuses -Out).</summary>
    static string Refused(string outFile, string reference)
    {
        foreach (string path in new[] { outFile, reference })
            if (path.IndexOfAny(new[] { '*', '?' }) >= 0) return "a wildcard in " + path + " (paths are literal)";
        string outPath = Physical(outFile), refPath = Physical(reference);
        if (string.Equals(outPath, refPath, StringComparison.OrdinalIgnoreCase)) return "the output " + outFile + " is the reference " + reference;
        string outDir = Physical(Path.GetDirectoryName(Path.GetFullPath(outFile))), refDir = Physical(Path.GetDirectoryName(Path.GetFullPath(reference)));
        string sep = Path.DirectorySeparatorChar.ToString();
        if (string.Equals(outDir, refDir, StringComparison.OrdinalIgnoreCase) || outDir.StartsWith(refDir + sep, StringComparison.OrdinalIgnoreCase))
            return "the output's folder " + outDir + " is the reference's folder " + refDir + " or inside it";
        return null;
    }

    /// <summary>A path with every link and junction on it resolved, component by component (the parts that exist).</summary>
    static string Physical(string path)
    {
        string full = Path.GetFullPath(path), root = Path.GetPathRoot(full), cur = root;
        foreach (string part in full.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
        {
            cur = Path.Combine(cur, part);
            FileSystemInfo fi = Directory.Exists(cur) ? new DirectoryInfo(cur) : File.Exists(cur) ? new FileInfo(cur) : null;
            if (fi?.LinkTarget != null && fi.ResolveLinkTarget(true) is { } target) cur = Path.GetFullPath(target.FullName);
        }
        return cur.TrimEnd(Path.DirectorySeparatorChar);
    }

    /// <summary>0 when the output and its .sources equal the reference's byte for byte; else 1, with the lines that differ.</summary>
    static int Compare(string outFile, string reference)
    {
        if (!File.Exists(reference) || !File.Exists(reference + ".sources")) { Console.WriteLine("REFERENCE MISSING: " + reference); return 1; }
        bool same = File.ReadAllBytes(outFile).AsSpan().SequenceEqual(File.ReadAllBytes(reference))
            && File.ReadAllBytes(outFile + ".sources").AsSpan().SequenceEqual(File.ReadAllBytes(reference + ".sources"));
        if (same) { Console.WriteLine("RESULT same as " + reference); return 0; }
        foreach (string suffix in new[] { "", ".sources" })
        {
            var was = File.ReadAllLines(reference + suffix);
            var now = File.ReadAllLines(outFile + suffix);
            var wasSet = new HashSet<string>(was, StringComparer.Ordinal);
            var nowSet = new HashSet<string>(now, StringComparer.Ordinal);
            foreach (string l in now.Where(l => !wasSet.Contains(l)).Take(40)) Console.WriteLine("  now " + l);
            foreach (string l in was.Where(l => !nowSet.Contains(l)).Take(40)) Console.WriteLine("  was " + l);
        }
        Console.WriteLine("RESULT DIFFERENT from " + reference);
        return 1;
    }

    /// <summary>A run in which something that must happen did not: a failure (exit 3), never a value.</summary>
    sealed class EmptyRun : Exception { public EmptyRun(string m) : base(m) { } }

    /// <summary>(Codex's review) Each of these counts must be above 0, or the run is empty and fails: a candidate whose
    /// placement or search does nothing must not compare equal to a reference that also measured nothing.</summary>
    static string[] RequiredCounts => new[]
    {
        "ground.columns", "ground.rules3.deposits", "ground.segments", "layers.v4.codes", "layers.v5.codes",
        "deposits.r4.blocks", "deposits.r5.blocks", "deposits.half.blocks", "deposits.some.blocks", "deposits.r5.moved",
        "deposits.areas.blocks", "deposits.bauxite.blocks", "deposits.r4.planned", "deposits.r5.planned", "deposits.half.planned",
        "deposits.some.planned", "deposits.bauxite.planned",
        "heat.v1.reads", "heat.v2.reads", "constants", "constants.defaults", "constants.shared.defaults", "ground.tilecells", "ground.shore.shallows", "ground.shore.cliff.ran",
        "ground.shore.strip", "ground.shore.mappedseabed", "ground.unknown.names", "tables.density", "tables.similar.members", "ground.soilsweep",
    }
    // (Codex's second review, point 3) every subcase, not only the totals: each rules 3 event leaves segments, and each
    // ground rules number builds each kind of place
    .Concat(Enums.First(e => e.Type == typeof(GroundEventKind)).Names.Select(k => "ground.rules3.events." + k.ToLowerInvariant()))
    .Concat(new[] { 0, 2, 3 }.SelectMany(r => KindNames.Select(k => "ground.columns.r" + r + "." + k)))
    .ToArray();

    /// <summary>The kinds of place <see cref="Kinds"/> yields, in its order.</summary>
    static readonly string[] KindNames = { "land", "arid", "beach", "lake", "sea", "river", "unknown" };

    static void Required(Measures m)
    {
        var empty = RequiredCounts.Where(c => m.CountOf(c) <= 0).ToList();
        if (empty.Count > 0) throw new EmptyRun("nothing counted for " + string.Join(", ", empty));
    }

    static List<string> Measure(EarthParams p, Reader r)
    {
        var m = new Measures();
        var lines = new List<string> { "ground " + Version };
        string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");
        var geo = p.BuildGeometry();
        double mpb = 1 / p.BuildVertical().Slope(0);
        var curve = DepthCurve.For(p.GroundDepth, mpb, p.SeaLevel);
        lines.Add($"params NoiseSeed {p.NoiseSeed} GroundDepth {p.GroundDepth ?? "-"} GroundData {p.GroundData} SeaLevel {p.SeaLevel} mpb {D(mpb)} curve {D(curve.Top)} {D(curve.D0)}");
        lines.Add($"geometry {D(geo.RingStart)} {D(geo.RingLength)} {geo.Wraps} {D(geo.Gutter)} {D(geo.EquatorZ)} {D(geo.BlocksPerDegreeZ)} {D(geo.SeamLon0)}");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Stage(string what) => Console.Error.WriteLine($"ground ruler: {what} at {sw.ElapsedMilliseconds} ms");
        CheckCases();
        Constants(m);
        Curves(m, p);
        var ground = GroundModel(m, r, p, curve, lines); Stage("ground model and tiles");
        var columns = Columns(m, ground, p); Stage("columns");
        foreach (int v in new[] { 4, 5 }) Layers(m, r, ground, v, columns);
        Stage("ore layers");
        UnknownNames(m, "ground.unknown.columns");
        Deposits(m, r, p, new OreScale(geo, curve)); Stage("deposits");
        Regional(m, r, p); Stage("heat maps and tuning");
        Geology(m, r, p); Stage("geology");
        Required(m);
        long excluded = m.CountOf("deposits.r5.stopped") + m.CountOf("deposits.some.stopped");
        m.Note(excluded == 0
            ? "acceptance covers every catalogue body's complete plan at this scale (none passed the search budget) and its placement at sampled columns (a stride grid of at most 600 or 150 columns a body)"
            : $"acceptance covers the other bodies' complete plans at this scale and their placement at sampled columns (a stride grid of at most 600 or 150 columns a body); it does NOT cover the {excluded} excluded bodies' plans and blocks at this scale (listed above; outside acceptance, SU-0013)");
        lines.AddRange(m.NoteLines());
        lines.AddRange(m.CountLines());
        lines.AddRange(m.Lines());
        return lines;
    }

    // ------------------------------------------------------------------ places

    static IEnumerable<(string Set, double Lat, double Lon)> Places()
    {
        foreach (var pl in LevelA.Places) yield return ("places", pl.Lat, pl.Lon);
        for (int lat = -84; lat <= 84; lat += 6)
            for (int lon = -180; lon < 180; lon += 9)
                yield return ("grid", lat + 0.37, lon + 0.61);
        // (Codex's review, point 7) the Baltic, where EMODnet maps the sea floor: the shallows' mapped classes
        for (double lat = 56.85; lat < 60.1; lat += 0.31)
            for (double lon = 19.13; lon < 30; lon += 0.53)
                yield return ("baltic", lat, lon);
        foreach (var pl in LevelA.Places.Where((_, i) => i % 3 == 0))
            for (int k = 0; k < 48; k++)
                yield return ("lines", pl.Lat + k * 0.004, pl.Lon + k * 0.0031);
        // (the mutation sample's survivor m11) the glaciated Precambrian shields, where ground rules 3's thickness rules ask
        // which source gave the thickness (Fennoscandia's national surveys beside Shangguan's), and the Canadian shield
        for (double lat = 60.21; lat < 70; lat += .83)
            for (double lon = 12.37; lon < 31.5; lon += 1.13)
                yield return ("shields", lat, lon);
        for (double lat = 46.43; lat < 60; lat += 1.51)
            for (double lon = -99.7; lon < -66; lon += 2.47)
                yield return ("shields", lat, lon);
    }

    /// <summary>(Codex's second review, point 4) The synthetic inputs' hash: the ruler's own copy of the 0.12.2 ore hash
    /// (a splitmix64 finaliser, as Earth's StableHash.Unit at bf20780f), so a candidate cannot move the inputs it is
    /// measured on. The candidate's StableHash is measured as output where Earth's code calls it.</summary>
    static double U(int a, int b, int c, int salt)
    {
        unchecked
        {
            ulong v = 20261129UL ^ (uint)a * 0x9E3779B185EBCA87UL ^ (uint)b * 0xC2B2AE3D27D4EB4FUL ^ (uint)c * 0x165667B19E3779F9UL ^ (uint)salt;
            v ^= v >> 30; v *= 0xbf58476d1ce4e5b9UL; v ^= v >> 27; v *= 0x94d049bb133111ebUL; v ^= v >> 31;
            return (v >> 11) * (1.0 / 9007199254740992.0);
        }
    }

    /// <summary>The ruler's own code of a string (FNV-1a, standard basis) for the synthetic inputs: which codes count as
    /// installed and the synthetic columns' salts.</summary>
    static int Code(string code)
    {
        unchecked { uint h = 2166136261; foreach (char c in code ?? "") h = (h ^ c) * 16777619; return (int)(h & 0x7FFFFFFF); }
    }

    // ------------------------------------------------------------------ the cases, a fixed list in the ruler

    /// <summary>(Codex's second review, point 4) The cases are enumerated from these lists, not from the candidate; the
    /// candidate's enums, depth choices and ground field names must equal them, or the run fails (the case set changed,
    /// which a move never does).</summary>
    static readonly string[] DepthChoices = { "log4000", "terrain", "log2000", "linear2000" };
    static readonly (Type Type, string[] Names)[] Enums =
    {
        (typeof(GroundSurface), new[] { "Land", "Beach", "Water", "RiverBed" }),
        (typeof(ReachWater), new[] { "Unknown", "Slack", "Flowing", "Rapid" }),
        (typeof(GroundPart), new[] { "Top", "Cover", "DeepCover", "Bed", "Basement" }),
        (typeof(GroundEventKind), new[] { "Bedrock", "Weathering", "Glaciation", "IceRetreat", "ColdGround", "Rivers", "LakesSeas", "Wind", "Ash", "Slopes", "Peat", "Crusts", "Soil" }),
        (typeof(OreClass), new[] { "Standard", "Progression", "Surface", "Soil", "Veins" }),
        (typeof(OreAnchor), new[] { "SurfaceFraction", "BelowSurface", "AbsoluteY" }),
        (typeof(OreLayers.Class), new[] { "None", "Alluvial", "Outwash", "Peat", "Laterite", "Saprolite", "Playa", "Cover", "DeepCover", "Bed", "Basement" }),
        (typeof(OreLayers.Age), new[] { "Unknown", "Cenozoic", "Mesozoic", "PaleozoicLate", "Paleozoic", "PaleozoicEarly", "Precambrian" }),
        (typeof(OreDepositCatalog.Shape), new[] { "Stock", "Lens", "Veins", "Blanket", "Dome" }),
    };
    static int ClassCount => Enums.First(e => e.Type == typeof(OreLayers.Class)).Names.Length;
    static int AgeCount => Enums.First(e => e.Type == typeof(OreLayers.Age)).Names.Length;
    static readonly string[] GroundFieldNames =
    {
        "quaternary_m", "basement_m", "cover_unit", "subcrop", "subcrop_lith", "soil_group", "clay_pct", "ph", "seabed",
        "basement_rock", "province", "bedrock_era", "glaciation", "mountain_glaciation", "patagonian_glaciation",
        "tasmanian_glaciation", "shoreline_m",
    };

    /// <summary>The run fails (exit 1) when the candidate's case set is not the ruler's.</summary>
    sealed class CasesChanged : Exception { public CasesChanged(string m) : base(m) { } }

    static void CheckCases()
    {
        if (!DepthCurve.Choices.SequenceEqual(DepthChoices))
            throw new CasesChanged("DepthCurve.Choices is " + string.Join(",", DepthCurve.Choices) + ", the ruler's " + string.Join(",", DepthChoices));
        foreach (var (type, names) in Enums)
        {
            var candidate = Enum.GetNames(type);
            bool same = candidate.SequenceEqual(names) && names.Select((n, i) => Convert.ToInt64(Enum.Parse(type, n)) == i).All(x => x);
            if (!same) throw new CasesChanged(type.FullName + " is " + string.Join(",", candidate) + ", the ruler's " + string.Join(",", names) + " (values 0, 1, ...)");
        }
        var fields = typeof(GroundFields).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()).OrderBy(f => f, StringComparer.Ordinal);
        if (!fields.SequenceEqual(GroundFieldNames.OrderBy(f => f, StringComparer.Ordinal)))
            throw new CasesChanged("GroundFields names " + string.Join(",", fields) + ", the ruler's " + string.Join(",", GroundFieldNames));
    }

    /// <summary>Seven kinds of place at one point for one ground rules number, every field set deterministically.</summary>
    static IEnumerable<(string Kind, GroundPlace Place)> Kinds(int i, double lat, int rules)
    {
        double u = U(i, rules, 0, 1), v = U(i, rules, 0, 2), w = U(i, rules, 0, 3);
        double tmean = 27 - 0.55 * Math.Abs(lat) + 4 * (u - .5), tcold = tmean - 8 - 0.35 * Math.Abs(lat);
        GroundPlace Land() => new GroundPlace
        {
            Elevation = 20 + 1800 * u * u, Surface = GroundSurface.Land, NearRiver = v < .2, RegionalRock = w < .5, GroundRules = rules,
            ShoreRules = 3, HasTemperature = true, TMean = tmean, TCold = tcold, HasRelief = v < .8,
            Relief = (w - .5) * 60, Slope = u * .6, ReliefNorm = (v - .5) * 2, PeatShare = w * w,
        };
        // (the mutation sample's survivor m26) every seventh land place flat: relief and its norm exactly 0
        var land = Land();
        if (i % 7 == 0) { land.Relief = 0; land.ReliefNorm = 0; }
        yield return ("land", land);
        var arid = Land(); arid.Arid = true; arid.Floodplain = u < .5; arid.HasRelief = false;
        yield return ("arid", arid);
        // (Codex's review, point 7) shore codes 0 to 8 (0: no shore class, the beach's floor), slopes up to 1.6 (above the
        // cliff slope 1) and unknown
        var beach = Land(); beach.Surface = GroundSurface.Beach; beach.Elevation = 1 + 3 * u; beach.Shore = (byte)(i % 9);
        beach.ShoreRiseBlocks = i % 9; beach.Slope = (i % 5 == 0) ? double.NaN : v * 1.6;
        yield return ("beach", beach);
        // water with a shore class (the shallows, shore rules 2) on two places of three, and without
        var lake = Land(); lake.Surface = GroundSurface.Water; lake.Lake = true; lake.HasTemperature = false; lake.Elevation = 50 + 400 * u;
        lake.Shore = (byte)(i % 3 == 0 ? 0 : 1 + i % 8);
        yield return ("lake", lake);
        var sea = lake; sea.Lake = false; sea.Elevation = -5 - 300 * v; sea.Shore = (byte)((i + 1) % 3 == 0 ? 0 : 1 + (i + 4) % 8);
        yield return ("sea", sea);
        var river = Land(); river.Surface = GroundSurface.RiverBed; river.NearRiver = true; river.Reach = (ReachWater)(1 + i % 3);
        yield return ("river", river);
        var unknown = GroundPlace.Unknown; unknown.GroundRules = rules;
        yield return ("unknown", unknown);
    }

    // ------------------------------------------------------------------ ground

    static void Curves(Measures m, EarthParams p)
    {
        foreach (string choice in DepthChoices.Concat(new[] { (string)null, "nonsense" }))
            foreach (double mpb in new[] { 0.5, 1, 7.3, 25, 100 })
                foreach (int sea in new[] { 63, 110, p.SeaLevel })
                {
                    var c = DepthCurve.For(choice, mpb, sea);
                    m.Add("curve.for", c.Top); m.Add("curve.for", c.D0); m.Add("curve.for", c.Linear); m.Add("curve.for", c.ToString());
                    foreach (double metres in new[] { 0, .4, 1, 3.7, 12, 50, 199, 1000, 2000, 4000, 9000, -3 }) m.Add("curve.blocks", c.Blocks(metres));
                    foreach (double blocks in new[] { 0, .5, 1, 4, 17, 60, 140, 400, -1 }) m.Add("curve.metres", c.Metres(blocks));
                }
        foreach (var (top, d0) in new[] { (0.0, 0.0), (-1.0, -5.0), (double.NaN, double.NaN), (double.PositiveInfinity, 1.0), (1.0, double.PositiveInfinity), (2.5, 4000.0) })
        {
            var c = new DepthCurve(top, d0);
            m.Add("curve.new", c.Top); m.Add("curve.new", c.D0); m.Add("curve.new", c.Linear); m.Add("curve.new", c.Blocks(37)); m.Add("curve.new", c.Metres(9));
        }
        foreach (double top in new[] { .3, 1, 5 }) foreach (double floor in new[] { 2000.0, 4000 }) foreach (double blocks in new[] { 60.0, 110, 300 })
                { var c = DepthCurve.Fit(top, floor, blocks); m.Add("curve.fit", c.Top); m.Add("curve.fit", c.D0); }
        // (the mutation sample's survivor m20) each of Fit's guards alone: no top, no blocks, a floor no deeper than linear
        foreach (double top in new[] { 0, -1, double.NaN, .3 }) foreach (double floor in new[] { 10.0, 2000 }) foreach (double blocks in new[] { 0, 1, 60.0 })
                { var c = DepthCurve.Fit(top, floor, blocks); m.Add("curve.fit.guards", c.Top); m.Add("curve.fit.guards", c.D0); }
    }

    static GroundColumns GroundModel(Measures m, Reader r, EarthParams p, DepthCurve curve, List<string> lines)
    {
        string rules = r.Text(K<string>(typeof(GroundColumns), "RulesAsset"));
        foreach (var t in GroundColumns.TileList(rules)) { m.Add("ground.tilelist", t.Asset); m.Add("ground.tilelist", t.File); m.Add("ground.tilelist", (long)t.Priority); m.Add("ground.tilelist", t.Optional); }
        // the 30" sets when the row reads them (EarthParams.GroundData, GeologyDownloads.GroundSets); every pinned one must be there
        bool sets = p.GroundData != 0;
        if (sets)
        {
            if (r.Store == null) throw new ProbeDataMissing("the row reads the 30\" ground sets and no store was given");
            var missing = GroundDownloader.Missing(r.Store, true);
            if (missing.Count > 0) throw new ProbeDataMissing("ground sets missing or damaged in the store: " + string.Join(", ", missing.Select(s => s.Name)));
        }
        var g = GroundColumns.Load(rules, r.GroundAsset, curve, p.NoiseSeed, sets ? r.DataFile : null);
        unknownNames.Clear();
        g.UnknownName += n => { lock (unknownNames) unknownNames.Add(n); };
        lines.Add($"ground {g.Fingerprint} tiles {g.Data.Tiles.Count} missing {string.Join(",", g.MissingTiles)} missing3 {string.Join(",", g.MissingRules3Tiles)} rules3 {g.Rules3 != null}");
        m.Add("ground.extent", g.ExtentWest); m.Add("ground.extent", g.ExtentSouth); m.Add("ground.extent", g.ExtentEast); m.Add("ground.extent", g.ExtentNorth);
        m.Add("ground.minlayer", g.MinLayerMetres); m.Add("ground.curve", g.Curve.Top); m.Add("ground.curve", g.Curve.D0);
        foreach (var t in g.Data.Tiles) { m.Add("ground.tiles", t.Tile.Name); m.Add("ground.tiles", (long)t.Priority); }
        for (int ti = 0; ti < g.Data.Tiles.Count; ti++)
        {
            var tile = g.Data.Tiles[ti].Tile;
            m.Add("ground.tilemeta", tile.Name); m.Add("ground.tilemeta", tile.Source); m.Add("ground.tilemeta", tile.Licence);
            m.Add("ground.tilemeta", tile.West); m.Add("ground.tilemeta", tile.North); m.Add("ground.tilemeta", tile.Step);
            m.Add("ground.tilemeta", (long)tile.Nx); m.Add("ground.tilemeta", (long)tile.Ny);
            foreach (var f in tile.Fields)
            {
                m.Add("ground.tilefields", f.Name); m.Add("ground.tilefields", f.Category); m.Add("ground.tilefields", f.Scale); m.Add("ground.tilefields", f.Offset);
                m.Add("ground.tilefields", f.Log1p); m.Add("ground.tilefields", f.Legend == null ? null : string.Join("|", f.Legend));
                if (ti % 25 != 0) continue;
                foreach (int i in new[] { -1, 0, tile.Nx / 4, tile.Nx / 2, tile.Nx - 1, tile.Nx })
                    foreach (int j in new[] { -1, 0, tile.Ny / 3, tile.Ny - 1, tile.Ny })
                    {
                        // each field by its own kind, as the readers ask (CategoryAtCell needs the legend a category has)
                        if (f.Category) m.Add("ground.tilecells.category", tile.CategoryAtCell(f, i, j));
                        else m.Add("ground.tilecells.value", tile.ValueAtCell(f, i, j));
                        m.Count("ground.tilecells");
                    }
            }
        }
        // the reference classes of every material, and rules 3's deposits by name
        for (int i = 0; i < g.Materials.Length; i++)
        {
            string mat = g.Materials[i], cls = MaterialClasses.Of(mat);
            m.Add("ground.materialclass", cls); m.Add("ground.materialclass", MaterialClasses.Loose(cls));
            m.Add("ground.materialclass", MaterialClasses.Same(mat, g.Materials[(i + 1) % g.Materials.Length]));
        }
        foreach (string c in MaterialClasses.OfAll(g.Materials)) m.Add("ground.materialclass.all", c);
        if (g.Rules3 != null)
            foreach (var kv in g.Rules3.Deposits.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { m.Add("ground.rules3.deposits", kv.Key); m.Record("ground.rules3.deposits", kv.Value); }
        for (int i = 0; i < g.Materials.Length; i++) { m.Add("ground.materials", g.Materials[i]); foreach (string c in g.Candidates[i]) m.Add("ground.candidates", c); }
        m.Add("ground.special", (long)g.Topsoil); m.Add("ground.special", (long)g.Peat); m.Add("ground.special", (long)g.BeachSand);
        foreach (var pr in g.FrozenPairs()) { m.Add("ground.frozen", (long)pr.Material); m.Add("ground.frozen", (long)pr.Frozen); }
        foreach (double rel in new[] { -80, -20, -3, 0, 2.5, 15, 70, double.NaN }) m.Add("ground.reliefweight", g.ReliefWeight(rel));
        m.Add("ground.reliefradius", g.ReliefRadiusMetres);
        foreach (string s in GroundSoils.Fertility) m.Add("ground.fertility", s);
        foreach (string s in GroundSoils.FertilityBlockCodes) m.Add("ground.fertility", s);
        foreach (string s in GroundColumn.PartNames) m.Add("ground.parts", s);

        // the tile stack, plain and seamless, every field on the grid
        var fields = GroundFieldNames.Concat(g.Data.Tiles.SelectMany(t => FieldNames(t.Tile))).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (var (name, data) in new[] { ("plain", g.Data), ("seamless", g.Data.Seamless), ("rules3", g.DataFor(3)), ("rules2", g.DataFor(2)) })
            foreach (var pl in Places().Where(q => q.Set != "places"))
                foreach (string f in fields)
                {
                    bool n = data.TryNumber(f, pl.Lat, pl.Lon, out double value, out string src);
                    m.Add("tiles." + name + ".number", n); if (n) { m.Add("tiles." + name + ".number", value); m.Add("tiles." + name + ".number", src); }
                    bool c = data.TryCategory(f, pl.Lat, pl.Lon, p.NoiseSeed, out string cat, out string csrc);
                    m.Add("tiles." + name + ".category", c); if (c) { m.Add("tiles." + name + ".category", cat); m.Add("tiles." + name + ".category", csrc); }
                }
        UnknownNames(m, "ground.unknown.tiles");
        return g;
    }

    /// <summary>A tile's field names (its public Fields, whatever their collection), for the stack's reads.</summary>
    static IEnumerable<string> FieldNames(GroundTile t)
    {
        var f = typeof(GroundTile).GetField("Fields", BindingFlags.Public | BindingFlags.Instance);
        if (f?.GetValue(t) is System.Collections.IEnumerable e)
            foreach (object o in e)
            {
                var n = o?.GetType().GetField("Name", BindingFlags.Public | BindingFlags.Instance)?.GetValue(o) as string;
                if (n != null) yield return n;
            }
    }

    /// <summary>(Codex's review, point 6) The names the ground rules met without a rule (GroundColumns.UnknownName), in the
    /// order they came and each time it came; measured after the tile reads and again after the columns and the ore layers,
    /// so the ones raised while sampling and building are in it.</summary>
    static readonly List<string> unknownNames = new();

    static void UnknownNames(Measures m, string n)
    {
        lock (unknownNames)
        {
            m.Add(n + ".count", (long)unknownNames.Count);
            foreach (string name in unknownNames) { m.Add(n, name); m.Count("ground.unknown.names"); }
            unknownNames.Clear();
        }
    }

    sealed record Built(double Lat, double Lon, GroundSample Sample, GroundColumn Column, int Rules = -1);

    static List<Built> Columns(Measures m, GroundColumns g, EarthParams p)
    {
        var kept = new List<Built>();
        var places = Places().ToList();
        foreach (int rules in new[] { 0, 2, 3 })
            for (int i = 0; i < places.Count; i++)
            {
                var pl = places[i];
                if (!g.Covers(pl.Lat, pl.Lon)) { m.Add("ground.covers", false); continue; }
                foreach (var (kind, place) in Kinds(i, pl.Lat, rules))
                {
                    string n = "ground.r" + rules + "." + kind + ".";
                    var s = g.At(pl.Lat, pl.Lon, place);
                    m.Record(n + "sample", s);
                    m.Add(n + "sample.text", s.ToString());
                    Plan(m, n + "plan", s.Plan);
                    var soil = g.SoilOf(s); m.Add(n + "soil", (long)soil.Fertility); m.Add(n + "soil", soil.Metres); m.Add(n + "soil", soil.Peat);
                    if (s.Cover != null) m.Add(n + "hasrecipe", g.HasRecipe(s.Cover));
                    var col = new GroundColumn();
                    g.Build(s, place.Surface, col);
                    Column(m, n + "column", col);
                    m.Count("ground.columns"); m.Count("ground.columns.r" + rules + "." + kind); m.Count("ground.segments", col.Segments);
                    for (int k = 0; k < col.Segments; k++)
                    {
                        string src = col.SegSource[k] ?? "";
                        if (src.StartsWith("shallows ", StringComparison.Ordinal)) m.Count("ground.shore.shallows");
                        if (src.StartsWith("shore ", StringComparison.Ordinal)) m.Count("ground.shore.strip");
                    }
                    // the cliff branch lays no layer (bare rock): counted by the inputs that reach it (a beach whose shore class is not an explicit material or an OSM beach,
                    // steeper than the cliff slope 1)
                    if (place.Surface == GroundSurface.Beach && place.Shore is 7 or 8 && place.HasRelief && place.Slope > 1)
                    {
                        m.Count("ground.shore.cliff.inputs");
                        // the branch ran: the column is bare to the rock (no top, no cover: its first segment is bedrock)
                        if (col.Segments > 0 && col.SegPart[0] is GroundPart.Bed or GroundPart.Basement) m.Count("ground.shore.cliff.ran");
                    }
                    if (place.Surface == GroundSurface.Water && place.Shore != 0 && s.Seabed != null && s.SeabedSource != null) m.Count("ground.shore.mappedseabed");
                    if (rules == 3) m.Count("ground.rules3.deposits", s.Plan.Count);
                    for (int k = 0; k < col.Segments; k++)
                        if (col.SegEvent[k] > 0) m.Count("ground.rules3.events." + ((GroundEventKind)(col.SegEvent[k] - 1)).ToString().ToLowerInvariant());
                    m.Add(n + "describe", g.Describe(col));
                    foreach (int d in Depths(col)) { m.Add(n + "materialat", (long)d); m.Add(n + "materialat", (long)col.MaterialAt(d)); m.Add(n + "segmentat", (long)col.SegmentAt(d)); }
                    if (kind is "land" or "beach" or "river" or "lake" && (i % 2 == 0 || pl.Set != "grid")) kept.Add(new Built(pl.Lat, pl.Lon, s, col, rules));
                }
            }
        // (Codex's review, point 6) names the rules do not know, so the fallbacks and the UnknownName notifications run: real
        // samples of the first places with one name each replaced, their soil and column measured
        var odd = kept.Where(k => k.Sample.Rules3 || k.Sample.Cover != null).Take(24).ToList();
        string[] fieldsToBreak = { "Soil", "Cover", "Seabed", "SubcropLith", "BasementRock", "Province", "Era", "CoverUnit", "Subcrop" };
        for (int k = 0; k < odd.Count; k++)
        {
            foreach (string field in fieldsToBreak)
            {
                object boxed = odd[k].Sample;
                typeof(GroundSample).GetField(field).SetValue(boxed, "ruler-unknown-" + field.ToLowerInvariant() + "-" + (k % 3));
                var s = (GroundSample)boxed;
                string n = "ground.unknownnames." + field.ToLowerInvariant() + ".";
                var soil = g.SoilOf(s); m.Add(n + "soil", (long)soil.Fertility); m.Add(n + "soil", soil.Metres); m.Add(n + "soil", soil.Peat);
                foreach (var surface in new[] { GroundSurface.Land, GroundSurface.Water })
                {
                    var col = new GroundColumn();
                    // a name At never hands Build (it maps unknown names to the rules' defaults) may throw: the exception's
                    // type is the measured result of these synthetic inputs, beside what the column holds by then
                    try { g.Build(s, surface, col); m.Add(n + "build", "ok"); }
                    catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException or NullReferenceException or IndexOutOfRangeException)
                    { m.Add(n + "build", e.GetType().Name); }
                    Column(m, n + "column", col);
                }
            }
        }
        // (the mutation sample's survivor m22) every soil group the tiles' legends name, on land samples of each ground rules
        // number, through the soil and the land column: a peat soil's top under rules 0 and 2, the topsoil under all
        var soils = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var t in g.Data.Tiles)
            foreach (var f in t.Tile.Fields)
                if (f.Name == K<string>(typeof(GroundFields), "Soil") && f.Legend != null) foreach (string l in f.Legend) if (!string.IsNullOrEmpty(l)) soils.Add(l);
        m.Add("ground.soilsweep.groups", (long)soils.Count);
        foreach (int rules in new[] { 0, 2, 3 })
            foreach (var b in kept.Where(k => k.Rules == rules && k.Sample.Soil != null).Take(4))
                foreach (string soil in soils)
                {
                    object boxed = b.Sample;
                    typeof(GroundSample).GetField("Soil").SetValue(boxed, soil);
                    var s = (GroundSample)boxed;
                    var so = g.SoilOf(s); m.Add("ground.soilsweep.soil", (long)so.Fertility); m.Add("ground.soilsweep.soil", so.Metres); m.Add("ground.soilsweep.soil", so.Peat);
                    var col = new GroundColumn();
                    g.Build(s, GroundSurface.Land, col);
                    Column(m, "ground.soilsweep.r" + rules, col);
                    m.Count("ground.soilsweep");
                }
        UnknownNames(m, "ground.unknown.soilsweep");
        // the unknown place of the two-argument At
        foreach (var pl in LevelA.Places) if (g.Covers(pl.Lat, pl.Lon)) m.Record("ground.at2", g.At(pl.Lat, pl.Lon));
        return kept;
    }

    /// <summary>(Codex's review, point 5) The depths a column's lookups are asked at: every 7 blocks down to its last finite
    /// end + 3 (at most 200), each layer's and segment's end and the blocks either side of it, and the basement below the last
    /// finite end down to the world's bottom (a column whose basement runs to int.MaxValue is measured too: the old loop's
    /// Depth + 3 overflowed there). Ascending and distinct.</summary>
    static IEnumerable<int> Depths(GroundColumn col)
    {
        var set = new SortedSet<long>();
        long last = 0;
        for (int i = 0; i < col.Count; i++) if (col.End[i] != int.MaxValue) last = Math.Max(last, col.End[i]);
        for (long d = 0; d < Math.Min(last + 3, 200); d += 7) set.Add(d);
        void Edge(long e) { if (e == int.MaxValue) return; for (long d = e - 1; d <= e + 1; d++) if (d >= 0) set.Add(d); }
        for (int i = 0; i < col.Count; i++) Edge(col.End[i]);
        for (int i = 0; i < col.Segments; i++) Edge(col.SegEnd[i]);
        foreach (long d in new[] { last + 10, last + 1000, 100_000L, int.MaxValue - 1L, int.MaxValue }) set.Add(d);
        return set.Select(d => (int)d);
    }

    static void Plan(Measures m, string n, GroundPlan plan)
    {
        m.Add(n + ".count", (long)plan.Count);
        for (int k = 0; k < plan.Count; k++) { m.Record(n + ".deposit", plan.Deposit(k)); m.Add(n + ".share", plan.ShareOf(k)); }
        m.Add(n + ".text", plan.ToString());
    }

    static void Column(Measures m, string n, GroundColumn c)
    {
        m.Add(n + ".count", (long)c.Count); m.Add(n + ".segments", (long)c.Segments); m.Add(n + ".depth", (long)c.Depth);
        for (int i = 0; i < c.Count; i++) { m.Add(n + ".end", (long)c.End[i]); m.Add(n + ".material", (long)c.Material[i]); m.Add(n + ".endmetres", c.EndMetres[i]); }
        for (int i = 0; i < c.Segments; i++)
        {
            m.Add(n + ".seg", (long)c.SegEnd[i]); m.Add(n + ".seg", (long)c.SegMaterial[i]); m.Add(n + ".seg", (long)c.SegPart[i]);
            m.Add(n + ".seg", c.SegSource[i]); m.Add(n + ".seg", (long)c.SegEvent[i]);
        }
        m.Add(n + ".fertility", (long)c.TopsoilFertility); m.Add(n + ".handoff", c.HandOff); m.Add(n + ".surface", (long)c.Surface);
        m.Add(n + ".recipe", c.Recipe); m.Add(n + ".template", c.Template);
    }

    // ------------------------------------------------------------------ ore layers

    static readonly string[] Rocks = { "granite", "basalt", "limestone", "sandstone", "shale", "claystone", "chalk", "conglomerate", "andesite",
        "peridotite", "slate", "phyllite", "chert", "kimberlite", "halite", "suevite", "bauxite", "marble", "unknown-rock" };

    static void Layers(Measures m, Reader r, GroundColumns g, int version, List<Built> columns)
    {
        string n = "layers.v" + version + ".";
        string rulesText = r.Text(OreLayers.RulesAsset(version));
        var L = new OreLayers(rulesText, g, loc => r.Text(loc));
        m.Add(n + "version", (long)L.Version); m.Add(n + "fingerprint", L.Fingerprint);
        foreach (var rule in L.Rules.Append(L.RockHostedDefault)) Rule(m, n + "rule", rule);
        foreach (var rule in L.Rules) m.Add(n + "rule.text", rule.ToString());
        foreach (var s in L.Surface)
        {
            m.Add(n + "surface", s.ToString()); m.Add(n + "surface", s.Name); m.Add(n + "surface", s.Block); m.Add(n + "surface", (long)s.Index); m.Add(n + "surface", s.Chance); m.Add(n + "surface", s.InWater);
            m.Add(n + "surface", Sorted(s.Covers)); m.Add(n + "surface", Sorted(s.Tops));
            if (s.Materials != null) foreach (bool b in s.Materials) m.Add(n + "surface.materials", b);
        }
        if (L.Basins != null)
        {
            foreach (var b in L.Basins.Basins) { m.Record(n + "basins", b); m.Add(n + "basins.text", b.ToString()); }
            for (double lat = -60; lat <= 80; lat += 0.75) for (double lon = -180; lon < 180; lon += 0.75)
                { var b = L.Basins.At(lat, lon); m.Add(n + "basins.at", b?.Id); m.Add(n + "basins.contains", L.Basins.At(lat, lon) != null); }
        }
        var rules = L.Rules.Append(L.RockHostedDefault).ToList();
        foreach (var c in columns)
        {
            bool basin = L.InEvaporiteBasin(c.Lat, c.Lon);
            m.Add(n + "inbasin", basin);
            m.Add(n + "surfacerule", (long)L.SurfaceRuleOf(c.Column));
            m.Add(n + "ageofera", (long)L.AgeOfEra(c.Sample.Era));
            m.Add(n + "ageofunit", (long)L.AgeOfUnit(c.Sample.CoverUnit));
            m.Add(n + "profile", L.IsEvaporiteProfile(c.Sample.Province));
            m.Add(n + "ageofsubcrop", (long)L.AgeOfUnit(c.Sample.Subcrop));
            m.Add(n + "describecolumn", L.DescribeColumn(c.Column, c.Sample.Era, L.Basins?.At(c.Lat, c.Lon)));
            for (int i = 0; i < c.Column.Segments; i++)
            {
                int code = L.CodeOf(c.Column, i, basin), plain = L.CodeOf(c.Column, i);
                m.Count(n + "codes");
                m.Add(n + "code", (long)code); m.Add(n + "code.nobasin", (long)plain); m.Add(n + "describe", L.Describe(code));
                foreach (var rule in rules)
                    foreach (int depth in new[] { 0, 3, 40 })
                        m.Add(n + "allows", OreLayers.Allows(rule, code, depth, Rocks[(i + depth) % Rocks.Length]));
            }
        }
        foreach (string rock in Rocks)
            for (int a = 0; a < AgeCount; a++)
                foreach (bool evap in new[] { false, true })
                    foreach (bool inBasin in new[] { false, true })
                        m.Add(n + "regional", (long)L.RegionalCode(rock, (OreLayers.Age)a, evap, inBasin));
        foreach (string rock in Rocks) m.Add(n + "sedimentary", L.IsSedimentary(rock));
        foreach (var rule in rules)
            foreach (uint above in new uint[] { 0, 1, 2, 5, 0xFFFFFFFF }) m.Add(n + "under", OreLayers.AllowsUnder(rule, above));
        m.Add(n + "allows.null", OreLayers.Allows(null, 0, 0, null));
        foreach (string code in rules.Select(q => q.Name).Concat(new[] { "nonsense", null }))
        {
            m.Add(n + "names", L.Names(code));
            foreach (bool rh in new[] { false, true }) m.Add(n + "rulefor", L.RuleFor(code, rh)?.Name);
        }
        // (Codex's review, point 2) the deposit codes the rules index (each rule's "codes"; production asks RuleFor by code,
        // src/EarthOreDeposits.cs:100): read from the rules file by the ruler itself, each code's rule and what it allows on
        // the first columns' layers
        var codes = DepositCodes(rulesText);
        m.Count(n + "depositcodes", codes.Count);
        var someCodes = columns.Take(40).SelectMany(c => Enumerable.Range(0, c.Column.Segments).Select(i => L.CodeOf(c.Column, i, L.InEvaporiteBasin(c.Lat, c.Lon)))).ToList();
        foreach (string code in codes)
        {
            m.Add(n + "code.names", code); m.Add(n + "code.names", L.Names(code));
            foreach (bool rh in new[] { false, true })
            {
                var rule = L.RuleFor(code, rh);
                m.Add(n + "code.rulefor", rule?.Name); m.Add(n + "code.rulefor", (long)(rule?.Index ?? -1));
                if (rule == null) continue;
                foreach (int layerCode in someCodes)
                    foreach (int depth in new[] { 0, 5 })
                        m.Add(n + "code.allows", OreLayers.Allows(rule, layerCode, depth, "granite"));
            }
        }
        for (int c = 0; c < ClassCount; c++)
            for (int a = 0; a < AgeCount; a++)
                foreach (bool e in new[] { false, true })
                    foreach (int mat in new[] { -1, 0, 7, 300 })
                    {
                        int code = OreLayers.Pack((OreLayers.Class)c, (OreLayers.Age)a, e, mat);
                        m.Add("layers.pack", (long)code); m.Add("layers.pack", (long)OreLayers.ClassOf(code)); m.Add("layers.pack", (long)OreLayers.AgeOf(code));
                        m.Add("layers.pack", OreLayers.IsEvaporite(code)); m.Add("layers.pack", (long)OreLayers.MaterialOf(code));
                    }
        for (int saved = -1; saved < 8; saved++) { m.Add("layers.supported", (long)OreLayers.Supported(saved)); m.Add("layers.asset", OreLayers.RulesAsset(saved)); }
    }

    /// <summary>Every deposit code the ore-layer rules file names ("deposits"[].codes), ordinal and distinct, read by the ruler.</summary>
    static List<string> DepositCodes(string rulesJson)
    {
        var options = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
        using var doc = System.Text.Json.JsonDocument.Parse(rulesJson, options);
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var d in doc.RootElement.GetProperty("deposits").EnumerateArray())
            if (d.TryGetProperty("codes", out var list))
                foreach (var c in list.EnumerateArray()) codes.Add(c.GetString());
        if (codes.Count == 0) throw new EmptyRun("the ore-layer rules name no deposit code");
        return codes.ToList();
    }

    static void Rule(Measures m, string n, OreLayers.Rule rule)
    {
        m.Add(n, rule.Name); m.Add(n, (long)rule.Index); m.Add(n, rule.Any); m.Add(n, (long)rule.Classes); m.Add(n, (long)rule.Ages);
        m.Add(n, rule.Evaporite); m.Add(n, Sorted(rule.Rocks)); m.Add(n, (long)rule.MinDepth); m.Add(n, (long)rule.Under);
    }

    static string Sorted(IEnumerable<string> s) => s == null ? null : string.Join(",", s.OrderBy(x => x, StringComparer.Ordinal));

    // ------------------------------------------------------------------ deposits

    /// <summary>A block column the catalogue places into: its top and what it allows from the position alone.</summary>
    sealed class Col : IOreColumn
    {
        public readonly Measures M; public readonly string N, Label; public int X, Z;
        /// <summary>Whether the blocks being placed are an area's beds (counted apart from bodies).</summary>
        public bool Area;
        public Col(Measures m, string n, string label) { M = m; N = n; Label = label; }
        public int Top => 40 + (int)(U(X >> 3, 0, Z >> 3, 11) * 160);
        public int Floor => 1 + (int)(U(X >> 4, 1, Z >> 4, 12) * 4);
        public bool Allows(OreDepositCatalog.Ore ore, int depth, OreWhere where)
            => U(X, depth, Z, 13 + Code(ore.Code) % 97 + (where.Basin ? 1 : 0) + where.Classes % 31 + 131 * ore.Slot) < .7;
        public bool Place(OreDepositCatalog.Ore ore, int depth, int tier, double roll, OreWhere where)
        {
            M.Add(N + ".place", (long)X); M.Add(N + ".place", (long)Z); M.Add(N + ".place", (long)depth); M.Add(N + ".place", (long)tier);
            M.Add(N + ".place", roll); M.Add(N + ".place", ore.Code); M.Add(N + ".place", where.ToString());
            // (Codex's second review, point 2) the slot the game resolves the block from: a bed or ore moved to another slot shows
            M.Add(N + ".place", (long)ore.Slot);
            bool placed = U(X, depth, Z, 17) < .95;
            if (placed) M.Count(Area ? "deposits.areas.blocks" : "deposits." + Label + ".blocks");
            return placed;
        }
    }

    static OreDepositCatalog Catalogue(Reader r, string folder)
    {
        var cat = new OreDepositCatalog();
        foreach (var (loc, text) in r.Folder("earth", folder)) cat.AddFile(loc, text);
        return cat;
    }

    static void Deposits(Measures m, Reader r, EarthParams p, OreScale scale)
    {
        var g0 = scale.Geometry;
        var numeric = new OreScale(g0.RingStart, g0.RingLength, g0.Gutter, g0.EquatorZ, g0.BlocksPerDegreeZ, g0.SeamLon0, scale.Curve);
        m.Add("scale.numeric", numeric.Hz); m.Add("scale.numeric", numeric.Geometry.BlocksPerDegreeX);
        for (double lat = -85; lat <= 85; lat += 5) { m.Add("scale.numeric", numeric.HxAt(lat)); m.Add("scale.numeric", numeric.ZOf(lat)); }
        for (double lon = -180; lon < 180; lon += 7.5) m.Add("scale.numeric", numeric.XOf(lon));
        m.Add("scale", scale.Hz); m.Add("scale", scale.Geometry.RingLength); m.Add("scale", scale.Geometry.Gutter); m.Add("scale", scale.Geometry.BlocksPerDegreeX); m.Add("scale", scale.Geometry.BlocksPerDegreeZ);
        for (double lat = -85; lat <= 85; lat += 5) { m.Add("scale.hx", scale.HxAt(lat)); m.Add("scale.z", scale.ZOf(lat)); }
        for (double lon = -180; lon < 180; lon += 7.5) m.Add("scale.x", scale.XOf(lon));
        for (int rules = -1; rules < 8; rules++) { m.Add("catalogue.version", (long)OreDepositCatalog.VersionFor(rules)); m.Add("catalogue.folder", OreDepositCatalog.FolderFor(rules)); }
        string folder = OreDepositCatalog.FolderFor(OreDepositCatalog.VersionFor(K<int>(typeof(OreBackground), "CurrentRules")));

        var all = Catalogue(r, folder);
        CatalogueMeasures(m, "catalogue", all);
        Tables(m, all);
        m.Add("catalogue.dropped.all", string.Join("\n", all.DropOres(_ => true)));
        BindSlots(m, "catalogue.slots", all, _ => true);
        Func<string, bool> someInstalled = code => Code(code) % 4 != 0;
        var some = Catalogue(r, folder);
        m.Add("catalogue.dropped.some", string.Join("\n", some.DropOres(someInstalled)));
        BindSlots(m, "catalogue.some.slots", some, someInstalled);
        CatalogueMeasures(m, "catalogue.some", some);

        var counter = new SearchCounter();
        var search = new OreDepositPlan.ValleySearch
        {
            LayerBlocks = (x, z, classes, from, to) => { counter.Calls++; return U(x >> 6, classes, z >> 6, 21) < .12 ? Math.Max(0, (to - from + 1) / 2) : 0; },
        };
        m.Note("search budget " + SearchBudget + " columns a body");
        long seed = p.NoiseSeed ^ 0x0de9051;
        PlanMeasures(m, "plan.r4", "r4", new OreDepositPlan(all, scale, seed, 1), 600);
        PlanMeasures(m, "plan.r5", "r5", new OreDepositPlan(all, scale, seed, 1, search), 600, counter);
        PlanMeasures(m, "plan.half", "half", new OreDepositPlan(all, scale, seed, .5), 150);
        PlanMeasures(m, "plan.some", "some", new OreDepositPlan(some, scale, seed, 1, search), 150, counter);
        // (fix window F1) the plan at ore rules 6 (bounded valley search, exact envelopes, sheets by the depth curve), where the
        // Earth measured has it: found by reflection, so the ruler still runs on an Earth before it
        var r6 = typeof(OreDepositPlan).GetConstructor(new[] { typeof(OreDepositCatalog), typeof(OreScale), typeof(long), typeof(double), typeof(OreDepositPlan.ValleySearch), typeof(int) });
        var rules6 = typeof(OreBackground).GetField("Rules6", BindingFlags.Public | BindingFlags.Static);
        if (r6 != null && rules6 != null)
            PlanMeasures(m, "plan.r6", "r6", (OreDepositPlan)r6.Invoke(new object[] { all, scale, seed, 1.0, search, (int)rules6.GetValue(null) }), 600, counter);
        else m.Note("plan.r6: this Earth has no ore rules 6");

        // real bauxite (decision 0119): the rules, the catalogue's bauxite only, its own seed
        var bx = new RealBauxite(r.Text(RealBauxite.RulesAsset(K<int>(typeof(RealBauxite), "RulesVersion"))));
        m.Add("bauxite.rules", (long)bx.Version); m.Add("bauxite.rules", (long)bx.Catalogue); m.Add("bauxite.rules", bx.Code);
        m.Add("bauxite.asset", RealBauxite.RulesAsset(1)); m.Add("bauxite.salt", K<long>(typeof(RealBauxite), "SeedSalt"));
        var bcat = Catalogue(r, OreDepositCatalog.FolderFor(bx.Catalogue));
        m.Add("bauxite.kept", (long)bx.KeepBauxite(bcat));
        CatalogueMeasures(m, "bauxite.catalogue", bcat);
        PlanMeasures(m, "bauxite.plan", "bauxite", new OreDepositPlan(bcat, scale, p.NoiseSeed ^ K<long>(typeof(RealBauxite), "SeedSalt"), 1), 600);

        // the ore rules' background switches and the deposit sets
        var classes = Enumerable.Range(0, 5).Select(i => (OreClass)i).ToArray();
        foreach (int rules in new[] { 0, 3, 4, 5, 6 })
        {
            m.Add("background.bodies", OreBackground.CatalogueBodies(rules));
            foreach (string res in new[] { "Cu", "Fe", "clay", "peat", "earth-bogiron", "earth-saltflat", "C_coal", "Au" })
                foreach (var cls in classes)
                    foreach (double heat in new[] { 0, .2, .7, 1 })
                        foreach (string dep in new[] { null, "earth-bogiron", "ore-chalcopyrite" })
                            m.Add("background.evidence", OreBackground.Evidence(rules, res, cls, heat, dep));
            foreach (double mpb in new[] { .5, 1, 5, 10, 25, 98, 100, 101.9, 200 })
                foreach (double radius in new[] { .3, 1, 3, 8, 30 })
                {
                    m.Add("background.radius", OreBackground.RadiusScale(rules, mpb, radius));
                    m.Add("background.radius", OreBackground.RadiusScale(rules, mpb, radius, 10));
                }
        }
        m.Add("background.rules", (long)K<int>(typeof(OreBackground), "CatalogueRules")); m.Add("background.rules", (long)K<int>(typeof(OreBackground), "CurrentRules"));
        for (int set = -1; set < 4; set++)
        {
            foreach (string f in EarthDepositSet.Files.Append("game:worldgen/deposits/ore-graded.json").Append(null)) m.Add("depositset.keeps", EarthDepositSet.Keeps(f, set));
            m.Add("depositset.peat", EarthDepositSet.PeatBogIron(set));
        }
        m.Add("depositset.version", (long)K<int>(typeof(EarthDepositSet), "Version"));
    }

    /// <summary>(Codex's review, point 1) Each catalogue ore's slot as EarthOreDeposits binds it (src/EarthOreDeposits.cs:89-96):
    /// the deposits' ores, then the areas' beds, one slot per installed code in the order first met, -1 for a code without a
    /// generator. PlaceBody and PlaceArea place only bound ores, so without this the probe placed no catalogue block.</summary>
    static void BindSlots(Measures m, string n, OreDepositCatalog c, Func<string, bool> installed)
    {
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var ore in c.Deposits.SelectMany(d => d.Ores).Concat(c.Areas.SelectMany(a => a.Beds.Select(b => b.Ore))))
        {
            if (!used.TryGetValue(ore.Code, out int slot)) used[ore.Code] = slot = installed(ore.Code) ? used.Values.Count(v => v >= 0) : -1;
            ore.Slot = slot;
            m.Add(n, ore.Code); m.Add(n, (long)slot);
        }
        m.Count(n.Replace(".slots", "") + ".codes.bound", used.Values.Count(v => v >= 0));
    }

    static void CatalogueMeasures(Measures m, string n, OreDepositCatalog c)
    {
        m.Add(n + ".hash", c.ContentHash); m.Add(n + ".skipped", (long)c.Skipped);
        foreach (string f in c.Files) m.Add(n + ".files", f);
        foreach (string q in c.Problems) m.Add(n + ".problems", q);
        foreach (var d in c.Deposits) m.Record(n + ".deposit", d);
        foreach (var a in c.Areas) m.Record(n + ".area", a);
        foreach (var kv in c.Bands.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { m.Add(n + ".bands", kv.Key); m.Record(n + ".bands", kv.Value); }
        foreach (var d in c.Deposits.Take(400))
        {
            var band = c.BandFor(d.Layer, d.Unit);
            m.Record(n + ".bandfor", band);
            foreach (double grade in new[] { double.NaN, 0, .1, 1, 3, 10, 50 }) m.Add(n + ".tier", (long)OreDepositCatalog.Tier(band, grade));
        }
    }

    /// <summary>(Codex's review, point 4) The work one body's valley search may do in a row: this many columns asked of the
    /// layer field. At 1:100 and coarser no body comes near it (the most, Bangka onshore, asks 473,342), so every body's plan is
    /// complete there (its placement is measured at sampled columns, as every body's is); at 1:10 a placer asks up to 15 million, which the game pays only for the bodies its
    /// chunks meet. A body that reaches it is stopped through the game's own <c>OreDepositPlan.WithStop</c> (its cancel
    /// path, which puts the body back unplanned): deterministic, the same point for every candidate, its state before and
    /// after measured, and named in a readable "excluded" line.</summary>
    public const long SearchBudget = 1_000_000;

    /// <summary>The columns the valley search asked of the layer field, for <see cref="SearchBudget"/>.</summary>
    sealed class SearchCounter { public long Calls; }

    static void PlanMeasures(Measures m, string n, string label, OreDepositPlan plan, int maxColumns, SearchCounter counter = null)
    {
        bool Within(Func<bool> work, out bool stopped)
        {
            stopped = false;
            if (counter == null) return work();
            counter.Calls = 0;
            try { return OreDepositPlan.WithStop(() => counter.Calls > SearchBudget, work); }
            catch (OperationCanceledException) { stopped = true; return false; }
        }
        foreach (string s in plan.OffRing) m.Add(n + ".offring", s);
        var col = new Col(m, n, label);
        foreach (var b in plan.Bodies)
        {
            if (b == null) continue;
            bool searches = plan.Searches(b);
            m.Add(n + ".searches", searches); m.Add(n + ".movable", OreDepositPlan.Movable(b));
            bool ok = Within(() => plan.TryEnsure(b), out bool stopped);
            if (stopped)
            {
                // over the search budget: put back unplanned by the game's cancel path; its state measured, its name printed
                Body(m, n + ".stopped.body", b);
                m.Add(n + ".stopped.planned", b.Planned);
                m.Count("deposits." + label + ".stopped");
                m.Note($"excluded {label} {b.D.Id} box {((long)b.MaxX - b.MinX + 1) * ((long)b.MaxZ - b.MinZ + 1)}: its valley search passed {SearchBudget} columns and was stopped (WithStop); its plan and blocks at this scale are NOT measured (outside acceptance, SU-0013; the rows at 1:100 and coarser plan it completely, which does not establish this scale)");
                continue;
            }
            m.Add(n + ".ensured", ok);
            if (ok) m.Count("deposits." + label + ".planned");
            if (b.MovedM > 0) m.Count("deposits." + label + ".moved");
            Body(m, n + ".body", b);
            m.Add(n + ".compact", (long)plan.CompactCount(b));
            long w = (long)b.MaxX - b.MinX + 1, h = (long)b.MaxZ - b.MinZ + 1;
            int stride = (int)Math.Max(1, Math.Ceiling(Math.Sqrt((double)w * h / maxColumns)));
            for (int z = b.MinZ; z <= b.MaxZ; z += stride)
                for (int x = b.MinX + (z / stride) % stride; x <= b.MaxX; x += stride)
                {
                    col.X = x; col.Z = z;
                    bool cb = plan.ColumnBlocks(b, x, z, out double t, out double s);
                    m.Add(n + ".columnblocks", cb); if (cb) { m.Add(n + ".columnblocks", t); m.Add(n + ".columnblocks", s); m.Add(n + ".onsheet", plan.OnSheet(b, x, z, (int)t + 1)); }
                    m.Add(n + ".placebody", plan.PlaceBody(b, x, z, col, place: PlaceBodyPlace, only: PlaceBodyOnly));
                    m.Add(n + ".expected", plan.PlaceBody(b, x, z, col, place: false));
                    if (b.D.Ores.Length > 0) m.Add(n + ".expected.only", plan.PlaceBody(b, x, z, col, place: false, only: b.D.Ores[0].Code));
                }
            m.Add(n + ".placed", b.Placed);
            if (OreDepositPlan.ColumnMetres(b, 0, 0, out double tm, out double bm)) { m.Add(n + ".columnmetres", tm); m.Add(n + ".columnmetres", bm); }
        }
        // the spatial index: a few windows across the world
        for (int k = 0; k < 24; k++)
        {
            var b = plan.Bodies.Length == 0 ? null : plan.Bodies[(k * 37) % plan.Bodies.Length];
            if (b == null) continue;
            // with the search started only where the plan has none (a started search would plan the capped bodies)
            var near = new List<string>();
            Within(() => { foreach (var q in plan.BodiesNear(b.MinX - 600, b.MinZ - 600, b.MinX + 600, b.MinZ + 600)) near.Add(q.D.Id); return true; }, out bool nearStopped);
            foreach (string id in near) m.Add(n + ".near", id);
            m.Add(n + ".near.stopped", nearStopped);
            foreach (var q in plan.BodiesNear(b.MinX - 600, b.MinZ - 600, b.MinX + 600, b.MinZ + 600, startSearch: false)) m.Add(n + ".near.nosearch", q.D.Id);
            foreach (var a in plan.AreasNear(b.MinX - 5000, b.MinZ - 5000, b.MinX + 5000, b.MinZ + 5000)) m.Add(n + ".areasnear", a.A.Id);
        }
        var xs = new List<double>();
        foreach (var a in plan.Areas)
        {
            AreaRecord(m, n + ".area", a);
            if (a.OffRing) continue;
            m.Add(n + ".areaexpected", plan.AreaExpected(a));
            long w = (long)a.MaxX - a.MinX + 1, h = (long)a.MaxZ - a.MinZ + 1;
            int stride = (int)Math.Max(1, Math.Ceiling(Math.Sqrt((double)w * h / (maxColumns * 4))));
            for (int z = a.MinZ; z <= a.MaxZ; z += stride)
            {
                xs.Clear();
                plan.Row(a, z, xs);
                foreach (double xv in xs) m.Add(n + ".row", xv);
                for (int x = a.MinX + (z / stride) % stride; x <= a.MaxX; x += stride)
                {
                    bool inside = OreDepositPlan.Inside(xs, x + .5);
                    m.Add(n + ".inside", inside);
                    if (!inside) continue;
                    col.X = x; col.Z = z;
                    col.Area = true;
                    m.Add(n + ".placearea", plan.PlaceArea(a, x, z, col, place: PlaceAreaPlace, only: PlaceAreaOnly));
                    col.Area = false;
                    m.Add(n + ".areaexpected.column", plan.PlaceArea(a, x, z, col, place: false));
                    if (a.A.Beds.Length > 0) m.Add(n + ".areaexpected.only", plan.PlaceArea(a, x, z, col, place: false, only: a.A.Beds[0].Ore.Code));
                    for (int k = 0; k < a.A.Beds.Length; k++)
                    {
                        plan.BedBlocks(a, k, x, z, out int first, out int count, out double expected);
                        m.Add(n + ".bed", (long)first); m.Add(n + ".bed", (long)count); m.Add(n + ".bed", expected); m.Add(n + ".bed", plan.BedPresent(a, k, x, z));
                    }
                }
            }
            m.Add(n + ".areaplaced", a.Placed);
        }
        m.Add(n + ".basin", string.Join(",", new[] { "lignite", "bituminouscoal", "anthracite", "halite", "earth-gypsum", "ore-chalcopyrite", "borax", null }.Select(c => OreDepositPlan.IsBasinCode(c))));
        m.Add(n + ".cover", (long)K<int>(typeof(OreDepositPlan), "CoverClasses"));
    }

    // ------------------------------------------------------------------ the tables in code, whole (SU-0013 O2's precondition)

    /// <summary>(Fable's G4 of O1, plants pB and pE; SU-0013 O2's precondition) The deposit codes the ruler asks the code tables
    /// about: every arm of <c>OreDepositCatalog.DefaultDensity</c> and <c>OreDepositPlan.IsBasinCode</c> at baseline/su-0013-6,
    /// a fixed list in the ruler (the catalogue's own codes are added at run time), so an arm no catalogue body reaches is
    /// still asked.</summary>
    static readonly string[] TableCodes =
    {
        "lignite", "bituminouscoal", "anthracite", "peat", "halite", "sylvite", "earth-saltflat", "earth-saltflat-sylvite",
        "earth-gypsum", "gypsum", "earth-bauxite", "earth-placergold", "earth-placertin", "earth-placerplatinum", "earth-bogiron",
        "earth-kaolin", "hematite", "magnetite", "limonite", "chromite", "ilmenite", "borax", "kernite", "phosphorite", "sulfur",
        "ore-chalcopyrite", "ore-gold", "clay-blue", "nonsense", "",
    };

    /// <summary>The rock names the ruler asks <c>OreRules.SimilarHost</c> about: every key and family member of its table
    /// (<c>SimilarRocks</c>) at baseline/su-0013-6, the vanilla rocks and <see cref="Rocks"/>, a fixed list in the ruler.</summary>
    static readonly string[] HostRocks =
    {
        "andesite", "basalt", "bauxite", "chalk", "chert", "claystone", "conglomerate", "diorite", "dolostone", "gneiss", "granite",
        "halite", "kimberlite", "limestone", "marble", "obsidian", "peridotite", "phyllite", "quartzite", "sandstone", "schist",
        "scoria", "shale", "slate", "suevite", "tuff", "whitemarble", "redmarble", "greenmarble", "unknown-rock",
    };

    /// <summary>The density table and the basin codes over every shape and every code (the ruler's list and the catalogue's),
    /// and each rock's family order in <c>SimilarHost</c>, read out by asking it again and again with the answer taken away:
    /// a changed value, arm, member or order changes a measure, whether or not a catalogue body or a measured column reaches
    /// it. Required counts: tables.density, tables.similar.members.</summary>
    static void Tables(Measures m, OreDepositCatalog catalogue)
    {
        var codes = new SortedSet<string>(TableCodes, StringComparer.Ordinal);
        foreach (var o in catalogue.Deposits.SelectMany(d => d.Ores).Concat(catalogue.Areas.SelectMany(a => a.Beds.Select(b => b.Ore))))
            codes.Add(o.Code);
        var list = codes.Cast<string>().Append(null).ToList();
        m.Add("tables.codes", (long)list.Count);
        var shapes = Enums.First(e => e.Type == typeof(OreDepositCatalog.Shape)).Names;
        foreach (string code in list)
        {
            m.Add("tables.codes", code);
            for (int s = 0; s < shapes.Length; s++) { m.Add("tables.density", OreDepositCatalog.DefaultDensity((OreDepositCatalog.Shape)s, code)); m.Count("tables.density"); }
            m.Add("tables.basin", OreDepositPlan.IsBasinCode(code));
        }
        const string none = "ruler-no-family-member";
        foreach (string rock in HostRocks.Append(null))
        {
            m.Add("tables.similar.rock", rock);
            m.Add("tables.similar.self", OreRules.SimilarHost(rock, new[] { none, rock }));
            m.Add("tables.similar.nohosts", OreRules.SimilarHost(rock, Array.Empty<string>()));
            m.Add("tables.similar.nullhosts", OreRules.SimilarHost(rock, null));
            var hosts = new List<string> { none };
            hosts.AddRange(HostRocks.Where(h => h != rock));
            for (int k = 0; k <= HostRocks.Length; k++)
            {
                string answer = OreRules.SimilarHost(rock, hosts);
                m.Add("tables.similar.family", answer);
                if (answer == none) break;
                m.Count("tables.similar.members");
                hosts.Remove(answer);
            }
        }
    }

    static void Body(Measures m, string n, OreDepositPlan.Body b)
    {
        m.Add(n, b.D.Id); m.Add(n, (long)b.Index); m.Add(n, (long)b.Salt);
        foreach (double v in new[] { b.X, b.Z, b.Hx, b.Hz, b.A, b.B, b.Sx, b.Sz, b.Dip, b.HalfThick, b.TopM, b.BaseM, b.LensMid, b.FillReal, b.Target, b.TopShare, b.BottomShare, b.Fill, b.MovedM }) m.Add(n, v);
        foreach (long v in new long[] { b.Sheets, b.MinX, b.MaxX, b.MinZ, b.MaxZ, b.BaseTier, b.CompactX, b.CompactZ, b.CompactDepth }) m.Add(n, v);
        m.Add(n, b.Compact); m.Add(n, b.LayerFound); m.Add(n, b.Planned); m.Add(n, b.Where.ToString()); m.Add(n, (long)b.Where.Classes); m.Add(n, b.Where.Basin);
        m.Record(n + ".band", b.Band);
        foreach (var o in b.D.Ores) { m.Add(n + ".ores", o.Code); m.Add(n + ".ores", (long)o.Slot); }
        m.Add(n + ".text", b.ToString());
        foreach (var set in new[] { b.Top, b.Mid, b.Bottom }) m.Add(n + ".zones", set == null ? null : string.Join(",", set.Select(o => o.Code + ":" + o.Share.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + o.Slot)));
    }

    static void AreaRecord(Measures m, string n, OreDepositPlan.AreaPlan a)
    {
        m.Add(n, a.A.Id); foreach (long v in new long[] { a.Index, a.Salt, a.MinX, a.MaxX, a.MinZ, a.MaxZ, a.PatchCell }) m.Add(n, v);
        m.Add(n, a.Basin); m.Add(n, a.OffRing); m.Add(n + ".text", a.ToString());
        // each bed's ore and slot as planned (after PlanArea)
        foreach (var bed in a.A.Beds) { m.Add(n + ".beds", bed.Ore.Code); m.Add(n + ".beds", (long)bed.Ore.Slot); m.Add(n + ".beds", bed.Ore.Share); }
        if (a.Rings != null) foreach (var ring in a.Rings) foreach (double v in ring) m.Add(n + ".rings", v);
        if (a.Threshold != null) foreach (double v in a.Threshold) m.Add(n + ".threshold", v);
    }

    // ------------------------------------------------------------------ regional ores (the ore maps)

    static void Regional(Measures m, Reader r, EarthParams p)
    {
        foreach (string asset in new[] { "earth:config/ore-heatmaps-v2.json", "earth:config/ore-heatmaps-v1.json" })
        {
            string n = "heat." + asset.Substring(asset.LastIndexOf('-') + 1, 2) + ".";
            var cat = new RegionalOreCatalog(r.Text(asset));
            m.Add(n + "id", cat.DatasetId); m.Add(n + "hash", cat.ContentHash); m.Add(n + "count", (long)cat.LayerCount);
            var codes = cat.Layers.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            foreach (string code in codes)
            {
                var layer = cat.Layers[code];
                m.Add(n + "layer", code); m.Add(n + "layer", (long)cat.LayerIndex(code)); m.Add(n + "layer", Sorted(layer.Deposits)); m.Add(n + "layer", layer.Label);
                foreach (string dep in layer.Deposits ?? Array.Empty<string>()) m.Add(n + "resourcefor", cat.ResourceFor(dep));
                for (double lat = -89.3; lat < 90; lat += 1.7)
                    for (double lon = -179.6; lon < 180; lon += 2.3)
                    {
                        var e = cat.At(code, lat, lon);
                        m.Count(n + "reads");
                        m.Add(n + "at", e.Observed); m.Add(n + "at", e.Potential); m.Add(n + "at", e.Deep); m.Add(n + "at", (long)e.MinimumMetres);
                        m.Add(n + "accessible", e.Accessible(12, 5)); m.Add(n + "any", e.Any);
                    }
                foreach (var pl in LevelA.Places)
                    foreach (double depth in new[] { 0, 3, 20, 120 })
                        foreach (double mpb in new[] { 1, 5, 100 })
                            m.Add(n + "heat", cat.Heat(cat.LayerIndex(code), pl.Lat, pl.Lon, depth, mpb));
                m.Add(n + "outside", cat.At(code, 95, 200, true).Observed);
                // (the mutation sample's survivor m32) the grid's first and last rows and columns: the poles and the date line
                foreach (double lat in new[] { -90, -89.99, -89.6, 89.6, 89.99, 90 })
                    foreach (double lon in new[] { -180, -179.99, 0, 179.6, 179.99, 180 })
                    { var e = cat.At(code, lat, lon); m.Add(n + "at.edges", e.Observed); m.Add(n + "at.edges", e.Potential); m.Add(n + "at.edges", e.Deep); m.Add(n + "at.edges", (long)e.MinimumMetres); }
            }
            m.Add(n + "resourcefor.none", cat.ResourceFor("nonsense")); m.Add(n + "layerindex.none", (long)cat.LayerIndex(null));
            if (n.StartsWith("heat.v2")) Tuning(m, p, codes);
        }
        for (int i = 0; i < 400; i++) m.Add("heat.random", StableHash.Unit(p.NoiseSeed, i * 7, i % 13, -i * 3, i % 5));
        foreach (string s in new[] { "Cu", "Fe", "C_coal", "earth-bauxite", "", "ore-chalcopyrite" }) m.Add("heat.stablecode", (long)RegionalOreCatalog.StableCode(s));
        for (double u = 0; u <= 1; u += .05) for (double e = 0; e <= 1; e += .25) foreach (double bias in new[] { -1, 0, .5, 1 })
                { double q = RegionalOreCatalog.GradeQuantile(u, e, bias); m.Add("heat.grade", q); m.Add("heat.gradeindex", (long)RegionalOreCatalog.GradeIndex(q, 4)); }
        m.Add("heat.incolumn", RegionalOreCatalog.InColumn(40, 70, 1, 2)); m.Add("heat.incolumn", RegionalOreCatalog.InColumn(-1, 5, -1, 0));
    }

    static void Tuning(Measures m, EarthParams p, List<string> codes)
    {
        var jsons = new List<(string Name, string Json)>
        {
            ("row", p.OreSettingsJson), ("empty", "{}"), ("null", null), ("bad", "{ not json"),
            ("over", "{\"BackgroundChance\":0.12,\"FrequencyMultiplier\":0.7,\"CoalBasins\":2,\"Resources\":{\"Cu\":{\"RadiusMultiplier\":2.5,\"DistrictFrom\":0.4,\"DistrictTo\":0.8,\"Richness\":2},\"nonsense\":{\"HotspotChance\":0.5}}}"),
            ("invalid", "{\"RadiusMultiplier\":40,\"IronFormations\":9}"),
        };
        var classes = Enumerable.Range(0, 5).Select(i => (OreClass)i).ToArray();
        foreach (var (name, json) in jsons)
        {
            string n = "tuning." + name + ".";
            var t = OreTuning.Load(json, codes, out string problem);
            m.Add(n + "problem", problem);
            m.Record(n + "settings", t);
            foreach (var kv in t.Resources.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { m.Add(n + "resources", kv.Key); m.Record(n + "resources", kv.Value); }
            m.Add(n + "valid", t.TryValidate(codes, out string error)); m.Add(n + "valid", error);
            try { t.Validate(codes); m.Add(n + "validate", "ok"); } catch (ArgumentException e) { m.Add(n + "validate", e.Message); }
            foreach (string code in codes)
            {
                foreach (var cls in classes)
                    foreach (bool child in new[] { false, true })
                    {
                        var pr = t.For(code, cls, child);
                        m.Record(n + "profile", pr);
                        m.Add(n + "profile.valid", pr.IsValid(out string pe)); m.Add(n + "profile.valid", pe);
                        foreach (double e in new[] { 0, .3, 1, 1.5 }) { m.Add(n + "chance", pr.Chance(e)); m.Add(n + "ratio", pr.Ratio(e)); }
                        foreach (double d in new[] { -5, 0, 12, 80 }) m.Add(n + "depth", pr.Depth(d));
                        m.Add(n + "off", t.OreBodiesOff(code, cls));
                        foreach (double h in new[] { 0, .5, .9 }) m.Add(n + "childratio", OreRules.ChildRatio(pr, h, .05));
                    }
                var ramp = t.DistrictRamp(code); m.Add(n + "ramp", ramp.From); m.Add(n + "ramp", ramp.To);
                foreach (double f in new[] { 0, 1, 2.5 }) m.Add(n + "richness", t.DistrictRichness(code, f));
            }
            foreach (var set in new[] { OreRules.CoalMeasures, OreRules.IronFormations, OreRules.District("Cu", "ore-chalcopyrite", 40) }) m.Record(n + "districtset", t.DistrictSet(set));
        }
        Rates(m, p, codes);
    }

    static void Rates(Measures m, EarthParams p, List<string> codes)
    {
        var anchors = Enumerable.Range(0, 3).Select(i => (OreAnchor)i).ToArray();
        var profile = new OreTuning().For("Cu", OreClass.Standard);
        foreach (var a in anchors)
            foreach (double pos in new[] { -2, 0, .3, 1, 7, 40 })
                foreach (int top in new[] { 60, 140 })
                {
                    m.Add("rules.nativedepth", OreRules.NativeDepth(a, pos, top));
                    foreach (bool keep in new[] { false, true }) m.Add("rules.burial", OreRules.Burial(a, pos, top, profile, keep));
                }
        foreach (string dep in new[] { "ore-chalcopyrite", "clay-blue", "peat", "surface-flint", "earth-bauxite", "ore-quartz", "ore-cassiterite", "ore-coal" })
            foreach (string res in codes.Take(12).Append("clay").Append("peat").Append("C_coal"))
            {
                var cls = OreRules.Classify(dep, res);
                m.Add("rules.classify", (long)cls); m.Add("rules.keepsnative", OreRules.KeepsNativeDepth(dep, cls));
            }
        foreach (string res in codes.Append("Cu").Append("Sn").Append("Fe").Append("C_coal").Append("X")) { var pr = OreRules.ProgressionRule(res); m.Add("rules.progression", pr.Background); m.Add("rules.progression", pr.Frequency); }
        foreach (double a in new[] { .5, 1.9, 2, 4 }) foreach (double b in new[] { 1, 1.6 }) m.Add("rules.radius", OreRules.EffectiveRadiusMultiplier(a, b));
        foreach (var v in new[] { (1.0, 1.0, 0.0), (1.5, 1.5, 40.0), (2.0, 1.0, 0.0) }) m.Add("rules.vanillamean", OreRules.VanillaOreMapMean(v.Item1, v.Item2, v.Item3));
        for (int cx = -40; cx < 40; cx += 3)
            for (int cz = -30; cz < 30; cz += 4)
                foreach (int salt in new[] { 0, 9100, 77 })
                {
                    m.Add("rules.chunknoise", OreRules.ChunkNoise(p.NoiseSeed, cx, cz, salt));
                    m.Add("rules.soft", OreRules.SoftTexture(p.NoiseSeed, cx, cz, salt, K<double>(typeof(OreRules), "SoftAmplitude")));
                    m.Add("rules.clustered", OreRules.ClusteredTexture(p.NoiseSeed, cx, cz, salt));
                    m.Add("rules.blocknoise", OreRules.BlockNoise(p.NoiseSeed, cx * 11, cz * 13, 64, salt));
                }
        var hosts = new[] { new[] { "granite" }, new[] { "basalt", "andesite" }, new[] { "limestone", "chalk", "marble" }, Array.Empty<string>() };
        foreach (string rock in Rocks) foreach (var h in hosts) m.Add("rules.similarhost", OreRules.SimilarHost(rock, h));
        Span<OreRules.Bed> beds = new OreRules.Bed[K<int>(typeof(OreRules), "MaxBeds")];
        foreach (var set in new[] { OreRules.CoalMeasures, OreRules.IronFormations, OreRules.District("Cu", "ore-chalcopyrite", 40), OreRules.District("Au", "ore-gold", 400) })
        {
            m.Record("rules.bedset", set);
            foreach (double heat in new[] { 0, .5, .6, .8, 1 }) m.Add("rules.bedstrength", OreRules.BedStrength(set, heat));
            for (int x = -3000; x < 3000; x += 97)
                for (int z = -2000; z < 2000; z += 211)
                    foreach (double s in new[] { .2, .7, 1 })
                        foreach (double rich in new[] { 1, 2.5 })
                        {
                            int k = OreRules.BedsAt(set, p.NoiseSeed, x, z, s, rich, beds);
                            m.Add("rules.beds", (long)k);
                            for (int i = 0; i < k; i++) { m.Add("rules.beds", (long)beds[i].Depth); m.Add("rules.beds", (long)beds[i].Thickness); m.Add("rules.beds", (long)beds[i].Index); }
                        }
        }
        foreach (string l in new[] { "C_coal", "Fe", "Cu", "X" }) { var rr = OreRules.DistrictRamp(l); m.Add("rules.ramp", rr.From); m.Add("rules.ramp", rr.To); }
        for (int dx = -9; dx <= 9; dx += 2) for (int dz = -9; dz <= 9; dz += 3) foreach (int rad in new[] { 2, 3, 6 })
                { double e = OreRules.DiscEdge(dx, dz, rad, rad + 1, rad, .2); m.Add("rules.disc", e); m.Add("rules.taper", OreRules.Taper(e)); }
    }

    // ------------------------------------------------------------------ regional geology and the vanilla strata's reference

    /// <summary>(SU-0013 O2) The rocks O2's geology adapters read: when the row has regional geology, the catalogue
    /// (geology-grids-v1 and the row's rules file from the mod, the 30" rock map from the store where the rules read it)
    /// and the RockWorld a world builds (GeologySetup: the row's seed and contact width), over the places: each sample
    /// (rock, cover, profile, province, source), the warped position and the deposit site with its model column; when the
    /// row lays vanilla's strata (VanillaStrataRules 1), their reference surface as EarthVanillaStrata builds it, at the same
    /// places. Both read the TerrainModel the shared model builder makes for the row (as level A's
    /// offline probe does; its inputs are level A's, pinned by the store's manifest). Required: geology.samples with regional
    /// geology, geology.reference with the vanilla strata. The model's sources are checked after the last sample, and its
    /// inputs go into the row's .sources (R1).</summary>
    static void Geology(Measures m, Reader r, EarthParams p)
    {
        bool regional = p.RegionalGeology, strata = p.VanillaStrataRules >= 1;
        m.Add("geology.switches", regional); m.Add("geology.switches", strata); m.Add("geology.switches", (long)p.GeologyRulesVersion);
        if (!regional && !strata) return;
        // (Codex's O2 design review, R1) the model's sources are kept: their failures, the data readers' errors and the
        // GLO-90 reads that took other heights are checked after the last sample (the samples read lazily), and every file
        // the model read, its GLO-90 layers and the embedded resources are part of the row's inputs (.sources)
        var sources = new ProbeSources(r.Mod, r.Store);
        var model = sources.Build(p);
        var health = Probe.Live(model, p);
        var places = Places().Where(q => q.Set != "lines").ToList();
        var xz = new List<(double X, double Z)>();
        foreach (var pl in places)
        {
            model.Geometry.FromGeo(pl.Lat, pl.Lon, out double x, out double z);
            // the place and two offsets across a contact's width
            xz.Add((x, z)); xz.Add((x + 37.5, z - 11.25)); xz.Add((x - 401, z + 263));
        }
        // (the mutation sample's survivor gRef) places at and next to the poles, where a reference node's whole stencil can
        // lie beyond the pole and the sea-level fallback runs
        foreach (double lat in new[] { 89.999, 89.99, 89.9, 89.5, -89.5, -89.9, -89.99, -89.999 })
            foreach (double lon in new[] { -170.3, -60.1, 0.7, 95.2 })
            {
                model.Geometry.FromGeo(lat, lon, out double x, out double z);
                xz.Add((x, z));
            }
        // and past them, in the polar gutters the game generates too (a whole stencil beyond the pole)
        var gm = model.Geometry;
        // (Fable's O2 design review, C12: survivor g7) a seam gutter's edges (a world made with earth.json's SeamGutter): its
        // edges found along the ring, then columns on both sides within the contact warp's reach, at a spread of latitudes
        var gutterEdges = new List<double>();
        if (gm.Gutter > 0)
        {
            gm.UAt(gm.RingStart - 1, out bool before, out _);
            for (double gx = gm.RingStart; gx < gm.RingStart + gm.RingLength + 1; gx += 1)
            {
                gm.UAt(gx, out bool inside, out _);
                if (inside != before) gutterEdges.Add(gx);
                before = inside;
            }
            m.Add("geology.gutter.edges", (long)gutterEdges.Count);
            foreach (double ex in gutterEdges) m.Add("geology.gutter.edges", ex);
        }
        foreach (double past in new[] { 40, 300, 1500, 6000 })
            foreach (double x in new[] { gm.RingStart + 1000.5, gm.RingStart + gm.RingLength * .37 })
            {
                xz.Add((x, gm.EquatorZ - 90 * gm.BlocksPerDegreeZ - past));
                xz.Add((x, gm.EquatorZ + 90 * gm.BlocksPerDegreeZ + past));
            }
        // (version 4; the geology sample's gk1, Fable's g7p) columns just inside each pole, within the contact warp's reach of
        // it, along the ring: a warped position past the pole takes RockWorld.Sample's fallback to the column's own place
        foreach (double sign in new[] { -1.0, 1.0 })
            for (int i = 0; i < 48; i++)
            {
                double px = gm.RingStart + (i + .37) * gm.RingLength / 48;
                foreach (double k in new[] { .5, 1, 2, 3, 5, 8, 13, 21 })
                    xz.Add((px, gm.EquatorZ + sign * (90 * gm.BlocksPerDegreeZ - k)));
            }
        // (version 5; gk1) the only cells near a pole whose class differs from the pole's own (every rules version's band,
        // work\su-0013\o2\gk1-polarband: rules 2-3's nunataks, filled from the nearest mapped cells, 1.3 degrees from the south
        // pole); a world whose warp reaches that far (release-2.0.0-1000) takes some of them past the pole
        for (double lat = -88.62; lat >= -88.91; lat -= .04)
            for (double lon = -149.5; lon <= -144.49; lon += .25)
            {
                gm.FromGeo(lat, lon, out double nx, out double nz);
                xz.Add((nx, nz));
            }
        RegionalGeologyCatalog catalog = null;
        RockWorld rock = null;
        if (regional)
        {
            // GeologySetup.Create: a newer world's rules clamped to this build's newest
            int version = Math.Min(p.GeologyRulesVersion, K<int>(typeof(RegionalGeologyCatalog), "RulesVersion"));
            m.Add("geology.version", (long)version);
            if (!RegionalGeologyCatalog.IsSupportedRulesVersion(version)) { m.Add("geology.unsupported", true); }
            else
            {
                catalog = new RegionalGeologyCatalog(r.Text(K<string>(typeof(RegionalGeologyCatalog), "GridAsset")), r.Text(RegionalGeologyCatalog.RulesAsset(version)));
                m.Add("geology.catalogue", (long)catalog.Version);
                if (GeologyVersion.ReadsRockSet(version))
                {
                    var set = GroundDownloader.RockSets[0];
                    string path = r.DataFile(K<string>(typeof(GroundDownloader), "Subfolder") + Path.DirectorySeparatorChar + set.Name);
                    if (!File.Exists(path)) throw new ProbeDataMissing("the 30\" rock map " + set.Name + " is missing from the store");
                    var map = new RockMap(set.Name, GroundTile.ReadAllFromFile(path));
                    m.Add("geology.rockmap", set.Name); m.Add("geology.rockmap", (long)map.Count);
                    // EA-0407: geology rules 6 also read the rock of unmapped land; found by name, as builds before it have no such file
                    var unmapped = typeof(RegionalGeologyCatalog).Assembly.GetType("EarthMap.Core.UnmappedRock");
                    var reads = typeof(GeologyVersion).GetMethod("ReadsUnmappedRock");
                    object land = null;
                    if (reads != null && (bool)reads.Invoke(null, new object[] { version }))
                    {
                        // EA-0437: builds since geology rules 7 name one file for each rules number
                        var of = typeof(GeologyVersion).GetMethod("UnmappedRockAsset"); string asset = of != null ? (string)of.Invoke(null, new object[] { version }) : K<string>(unmapped, "Asset"), file = asset[(asset.LastIndexOf('/') + 1)..]; land = Construct(unmapped, file, r.Asset(asset));
                        m.Add("geology.unmapped", file);
                    }
                    var attach = typeof(RegionalGeologyCatalog).GetMethod("AttachRocks");
                    attach.Invoke(catalog, attach.GetParameters().Length == 1 ? new object[] { map } : new object[] { map, land });
                }
                rock = (RockWorld)Construct(typeof(RockWorld), catalog, model, p.NoiseSeed, p.GeologyTransitionBlocks);
                m.Add("geology.footprint", (long)rock.FootprintBlocks);
                // within the warp's reach (it moves a column a few blocks) on both sides of each edge, along the seam's land (latitudes
                // stepped from -89.9 by .02 as work\su-0013\o2\scan2 did, which found the rock different across the edge at 53.40,
                // 57.76 and 62.00 N): only the sample (rock, cover, profile), the warped position's fallback measured
                for (double lat = -89.9; lat < 89.9; lat += .02)
                {
                    if (!(lat >= 50 && lat <= 72 || lat <= -60)) continue;
                    model.Geometry.FromGeo(lat, 0.5, out _, out double gz);
                    foreach (double ex in gutterEdges)
                        for (double d = -30; d <= 30; d += 3)
                        {
                            var gs = rock.Sample(ex + d, gz, out var go);
                            m.Add("geology.gutter.sample", (long)gs.Lithology); m.Add("geology.gutter.sample", (long)gs.Sediment);
                            m.Add("geology.gutter.sample", gs.Profile?.Id); m.Add("geology.gutter.sample", gs.Province); m.Add("geology.gutter.sample", gs.OutsideEarth);
                            m.Add("geology.gutter.original", go.Lat); m.Add("geology.gutter.original", go.Lon);
                            m.Count("geology.gutter.samples");
                        }
                }
                var bounds = new int[64];
                var sweepSamples = new List<GeologySample>();
                m.Add("geology.rock", rock.Seed); m.Add("geology.rock", rock.CellBlocks); m.Add("geology.rock", rock.SavedWidth); m.Add("geology.rock", rock.ContactWidth);
                m.Add("geology.rock", rock.Reference != null); m.Add("geology.rock", (long)catalog.SaltSites.Count);
                foreach (int mv in new[] { -3, 0, 7, 255 }) foreach (bool outside in new[] { false, true }) m.Add("geology.surface.saltmap", (long)SurfaceDeposits.SaltMapValue(mv, outside));
                foreach (var (x, z) in xz)
                {
                    var sample = rock.Sample(x, z, out var original);
                    m.Add("geology.sample", (long)sample.Lithology); m.Add("geology.sample", (long)sample.Sediment); m.Add("geology.sample", sample.Profile?.Id);
                    m.Add("geology.sample", sample.Province); m.Add("geology.sample", sample.Source); m.Add("geology.sample", sample.OutsideEarth); m.Add("geology.sample", sample.Filled);
                    m.Record("geology.original", original);
                    m.Record("geology.blended", rock.Blended(x, z));
                    var site = rock.Site(x, z, out var center);
                    m.Record("geology.site", site);
                    m.Record("geology.site.column", center);
                    // (Codex's O2 design review, coverage) the deposit site from the centre alone (its water codes are what O2-1
                    // re-reads), and what the deposit filter derives from a sample and its site: clay, peat, salt, the salt sites
                    m.Record("geology.site.centre", DepositSite.AtCentre(center));
                    m.Add("geology.surface.clay", SurfaceDeposits.ClayFactor(sample, site)); m.Add("geology.surface.peat", SurfaceDeposits.PeatFactor(sample, site));
                    foreach (bool evidence in new[] { false, true }) foreach (bool surfaceBed in new[] { false, true })
                        m.Add("geology.surface.salt", (long)SurfaceDeposits.SaltDecision(sample, site, evidence, surfaceBed));
                    m.Add("geology.surface.claytext", SurfaceDeposits.ClayInterpretation(sample, site));
                    m.Add("geology.surface.saltsite", catalog.SaltOccurrence(original.Lat, original.Lon)?.Id);
                    // (version 4; the geology sample's g28 and g12) the beds under the sample (the reference's datum and thickness
                    // through the profile's fractions) and the reference surface itself
                    if (rock.Beds != null && sample.Profile?.Beds is { Length: > 0 } profileBeds)
                    {
                        int nb = rock.Beds.Column(sample.Profile, center.Top, x, z, original.Lat, original.Lon, bounds.AsSpan(0, Math.Min(bounds.Length, profileBeds.Length)));
                        m.Add("geology.beds", (long)nb);
                        for (int i = 0; i < nb; i++) m.Add("geology.beds", (long)bounds[i]);
                    }
                    if (rock.Reference is { } reference)
                    {
                        reference.At(x, z, out double datum, out double thick);
                        m.Add("geology.beds.reference", datum); m.Add("geology.beds.reference", thick);
                    }
                    if (!sample.OutsideEarth && sweepSamples.Count < 40 && sweepSamples.All(s => s.Profile?.Id != sample.Profile?.Id || s.Lithology != sample.Lithology || s.Sediment != sample.Sediment))
                        sweepSamples.Add(sample);
                    m.Count("geology.samples");
                }
                if (m.CountOf("geology.samples") == 0) throw new EmptyRun("regional geology sampled no place");
                // (version 4; the geology sample's g27 and g13) the clay and peat factors over synthetic sites: every flag
                // combination, climates, reliefs and footprint spans down to rules 2's 12 blocks at 1:10 (0.24 km), with the
                // distinct samples above
                foreach (var s in sweepSamples)
                    for (int f = 0; f < 32; f++)
                        foreach (double t in new[] { -20.0, -8, 2, 12, 26 })
                            foreach (double pr in new[] { 150.0, 700, 2400 })
                                foreach (double relief in new[] { 0.0, 30, 250 })
                                    foreach (double span in new[] { .24, .6, 2.4 })
                                    {
                                        var site = new DepositSite((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, t, pr, relief / 4, relief, span, Math.Clamp(pr / 900, 0, 1));
                                        m.Add("geology.sweep.clay", SurfaceDeposits.ClayFactor(s, site));
                                        m.Add("geology.sweep.peat", SurfaceDeposits.PeatFactor(s, site));
                                    }
                m.Add("geology.sweep.samples", (long)sweepSamples.Count);
            }
        }
        if (strata)
        {
            // EarthVanillaStrata.InitWorld's reference: half a degree cells, its radius, thickness .6 a sea level, no undulation or variation
            var reference = (GeologyReference)Construct(typeof(GeologyReference), model, p.NoiseSeed, model.Geometry.BlocksPerDegreeZ * .5, K<double>(typeof(EarthMapSystem).Assembly.GetType("EarthMap.VanillaStrataMath", true), "RadiusCells"), .6, 0.0, 0.0);
            m.Add("geology.reference.scale", reference.ThicknessScale);
            foreach (var (x, z) in xz)
            {
                reference.At(x, z, out double datum, out double thick);
                m.Add("geology.reference", datum); m.Add("geology.reference", thick);
                m.Count("geology.reference");
            }
        }
        // (R1) after the last sample: a source that failed, a data reader that substituted, a GLO-90 read that missed fail the
        // row as missing data (exit 2), never a value
        if (sources.Failures.Count > 0) throw new ProbeDataMissing("the geology model's sources: " + sources.Failures.First() + (sources.Failures.Count > 1 ? " (and " + (sources.Failures.Count - 1) + " more)" : ""));
        health.Healthy();
        foreach (var (path, sha) in sources.Read) r.Read["model/" + path] = sha;
        r.Read["model/glo90 layers"] = string.Join(",", sources.Layers);
        var asm = typeof(EarthMapSystem).Assembly;
        foreach (string name in asm.GetManifestResourceNames().OrderBy(n => n, StringComparer.Ordinal))
        {
            using var st = asm.GetManifestResourceStream(name);
            using var ms = new MemoryStream();
            st.CopyTo(ms);
            r.Read["resource/" + name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ms.ToArray()));
        }
        // (T2) after the input snapshot: these reads must not change the measured output or its .sources.
        if (rock == null) return;
        if (xz.Count == 0) throw new EmptyRun("threaded regional geology sampled no place");
        int failuresBefore = sources.Failures.Count;
        var rock2 = (RockWorld)Construct(typeof(RockWorld), catalog, model, p.NoiseSeed + 1, p.GeologyTransitionBlocks);
        string V(RockWorld w, double x, double z)
        {
            var mm = new Measures();
            var sample = w.Sample(x, z, out var original);
            mm.Add("sample", (long)sample.Lithology); mm.Add("sample", (long)sample.Sediment); mm.Add("sample", sample.Profile?.Id);
            mm.Add("sample", sample.Province); mm.Add("sample", sample.Source); mm.Add("sample", sample.OutsideEarth); mm.Add("sample", sample.Filled);
            mm.Record("original", original);
            mm.Record("blended", w.Blended(x, z));
            var site = w.Site(x, z, out var center);
            mm.Record("site", site);
            mm.Record("site.column", center);
            mm.Record("site.centre", DepositSite.AtCentre(center));
            if (w.Beds != null && sample.Profile?.Beds is { Length: > 0 } profileBeds)
            {
                var bounds = new int[64];
                int nb = w.Beds.Column(sample.Profile, center.Top, x, z, original.Lat, original.Lon, bounds.AsSpan(0, Math.Min(bounds.Length, profileBeds.Length)));
                mm.Add("beds", (long)nb);
                for (int i = 0; i < nb; i++) mm.Add("beds", (long)bounds[i]);
            }
            if (w.Reference is { } reference)
            {
                reference.At(x, z, out double datum, out double thick);
                mm.Add("beds.reference", datum); mm.Add("beds.reference", thick);
            }
            return string.Join("\n", mm.Lines());
        }
        var worlds = new[] { rock, rock2 };
        var oracle = new string[2][];
        // Each world gets a fresh thread and thus an empty per-thread node cache, in place order.
        for (int w = 0; w < worlds.Length; w++)
        {
            int world = w;
            oracle[world] = new string[xz.Count];
            var thread = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < xz.Count; i++)
                {
                    var (x, z) = xz[i];
                    try { oracle[world][i] = V(worlds[world], x, z); }
                    // V never returns null: an oracle exception must differ in every repetition too.
                    catch (Exception) { oracle[world][i] = null; }
                }
            });
            thread.Start();
            thread.Join();
        }
        threadsLines = new() { $"threads places {xz.Count} workers 8 repeats 5 seeds {p.NoiseSeed} {p.NoiseSeed + 1}" };
        var differences = new System.Collections.Concurrent.ConcurrentBag<string>();
        int failing = 0;
        for (int k = 1; k <= 5; k++)
        {
            int repeat = k, before = differences.Count;
            using var barrier = new System.Threading.Barrier(8);
            var workers = new System.Threading.Thread[8];
            for (int t = 0; t < workers.Length; t++)
            {
                int worker = t;
                workers[t] = new System.Threading.Thread(() =>
                {
                    barrier.SignalAndWait();
                    for (int i = worker; i < xz.Count; i += 8)
                    {
                        var (x, z) = xz[i];
                        for (int w = 0; w < worlds.Length; w++)
                        {
                            bool different;
                            try { different = V(worlds[w], x, z) != oracle[w][i]; }
                            catch (Exception) { different = true; }
                            if (different) differences.Add($"repeat {repeat} thread {worker} place {i} world {w + 1}");
                        }
                    }
                });
                workers[t].Start();
            }
            foreach (var worker in workers) worker.Join();
            int differing = differences.Count - before;
            threadsLines.Add($"repeat {repeat} differing {differing}");
            if (differing > 0) failing++;
        }
        if (sources.Failures.Count > failuresBefore) throw new ProbeDataMissing("the geology model's sources: " + sources.Failures.First() + (sources.Failures.Count > 1 ? " (and " + (sources.Failures.Count - 1) + " more)" : ""));
        health.Healthy();
        threadsLines.AddRange(differences.OrderBy(d => d, StringComparer.Ordinal).Take(20));
        threadsLines.Add($"failing {failing} of 5");
        if (failing > 0) threadsFailure = $"{failing} of 5 repeats differed";
    }

    /// <summary>(Codex's O2 design review, D4) A geology constructor bound by its arguments, not by the signature this ruler was
    /// compiled against: step O2 narrows RockWorld's and GeologyReference's model parameter from TerrainModel to a read the
    /// model implements, and the trusted ruler must measure both builds. The one public constructor whose parameters take these
    /// arguments (each parameter's type assignable from the argument's), else the run fails (exit 1, the case set changed).</summary>
    static object Construct(Type type, params object[] args)
    {
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Where(c => c.GetParameters() is var ps && ps.Length == args.Length && ps.Zip(args).All(z => z.Second == null ? !z.First.ParameterType.IsValueType : z.First.ParameterType.IsAssignableFrom(z.Second.GetType())))
            .ToList();
        if (ctors.Count != 1) throw new CasesChanged(type.FullName + " has " + ctors.Count + " public constructors that take (" + string.Join(", ", args.Select(a => a?.GetType().Name ?? "null")) + ")");
        try { return ctors[0].Invoke(args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    // ------------------------------------------------------------------ the candidate's constants

    /// <summary>(G4, Codex P1) The default an optional parameter of a method has in the candidate's EarthMap.dll. A call that
    /// leaves the argument out gets the default of the DLL the caller was compiled against, so the ruler would use the
    /// default of the Earth it was built against. Production leaves <c>place</c> and <c>only</c> out of PlaceBody and
    /// PlaceArea (src/EarthOreDeposits.cs, src/Geology/BauxiteDeposits.cs), so the ruler passes the candidate's values
    /// there. The other calls that leave an optional argument out (OreDepositPlan's search, BodiesNear's startSearch,
    /// RadiusScale's cap, CodeOf's inBasin, RegionalOreCatalog.At's outside, OreTuning.For's child) are covered by
    /// <see cref="Constants"/>, which measures every optional default of O1's types, so a changed one fails the
    /// comparison.</summary>
    static T DefaultOf<T>(Type owner, string method, string parameter)
    {
        var ps = owner.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Where(x => x.Name == method).SelectMany(x => x.GetParameters()).Where(x => x.Name == parameter).ToList();
        if (ps.Count != 1 || !ps[0].HasDefaultValue)
            throw new InvalidOperationException("the candidate has no single optional " + owner.FullName + "." + method + "(" + parameter + ")");
        return (T)ps[0].RawDefaultValue;
    }

    /// <summary>The default of one overload's optional parameter, the overload named by its parameter types.</summary>
    static T DefaultOf<T>(Type owner, string method, Type[] signature, string parameter)
    {
        var mb = owner.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, signature, null)
            ?? throw new InvalidOperationException("the candidate has no " + owner.FullName + "." + method + "(" + string.Join(",", signature.Select(t => t.Name)) + ")");
        var p = mb.GetParameters().SingleOrDefault(x => x.Name == parameter);
        if (p == null || !p.HasDefaultValue) throw new InvalidOperationException("the candidate's " + owner.FullName + "." + method + " has no optional " + parameter);
        return (T)p.RawDefaultValue;
    }

    /// <summary>(SU-0013 O2's precondition) <c>EarthBinary.UnbrotliAll(byte[], int, string, int maxBytes)</c>'s default in the
    /// candidate: the packed assets are unpacked with it (src/PackedAssets.cs leaves it out).</summary>
    static readonly int UnbrotliMaxBytes = DefaultOf<int>(typeof(EarthBinary), nameof(EarthBinary.UnbrotliAll), new[] { typeof(byte[]), typeof(int), typeof(string), typeof(int) }, "maxBytes");

    static readonly bool PlaceBodyPlace = DefaultOf<bool>(typeof(OreDepositPlan), nameof(OreDepositPlan.PlaceBody), "place");
    static readonly string PlaceBodyOnly = DefaultOf<string>(typeof(OreDepositPlan), nameof(OreDepositPlan.PlaceBody), "only");
    static readonly bool PlaceAreaPlace = DefaultOf<bool>(typeof(OreDepositPlan), nameof(OreDepositPlan.PlaceArea), "place");
    static readonly string PlaceAreaOnly = DefaultOf<string>(typeof(OreDepositPlan), nameof(OreDepositPlan.PlaceArea), "only");

    /// <summary>(Codex's review, point 3) A constant as the candidate's EarthMap.dll declares it: a C# const is compiled into its
    /// reader, so the ruler would otherwise use the value of the Earth it was built against, not the candidate's.</summary>
    static T K<T>(Type owner, string name)
    {
        var f = owner.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("the candidate has no constant " + owner.FullName + "." + name);
        return (T)Convert.ChangeType(f.GetRawConstantValue(), typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The top-level types of O1's files (src/Ground/Core and the five ore files in src/Ores/Core): every constant they and their nested
    /// types declare, public or not, is measured by name and value, so a changed constant shows whether or not a measured
    /// call reads it.</summary>
    static readonly string[] O1Types =
    {
        "GroundData", "GroundFields", "GroundTile", "DepthCurve", "GroundColumn", "GroundPart", "GroundColumns", "GroundPlace",
        "GroundSurface", "ReachWater", "GroundSample", "LayerWriter", "MaterialClasses", "Bedrock", "GroundCondition",
        "GroundFloors", "GroundFrost", "GroundLayer", "GroundMaterials", "GroundReliefRules", "GroundSoils", "RecipeCover",
        "CoverThickness", "EventCover", "IceRetreat", "Peat", "Slopes", "EventChoice", "EvidenceEvent", "GroundContext",
        "GroundDeposit", "GroundEvent", "GroundEventKind", "GroundPlan", "GroundRules3", "Outcrop", "Patches", "ThicknessBudget",
        "EarthDepositSet", "IOreColumn", "OreBackground", "OreDepositCatalog", "OreDepositPlan", "OreScale", "OreWhere",
        "OreLayers", "RealBauxite", "OreAnchor", "OreClass", "OreOverride", "OreProfile", "OreRules", "OreTuning",
        "RegionalOreCatalog", "EvaporiteBasins",
    };

    /// <summary>(SU-0013 O2's precondition; Codex's G4 re-check of O1, point 4) Helpers outside O1's files that the measured
    /// path calls with an argument left out (<c>EarthBinary.UnbrotliAll</c>'s maxBytes, from PackedAssets.Unpack) or whose
    /// constants it reads (<c>PackedAssets.Suffix</c>): their constants and optional defaults are measured too, under
    /// constants.shared.</summary>
    static readonly string[] SharedTypes = { "EarthMap.Core.EarthBinary", "EarthMap.PackedAssets" };

    /// <summary>(SU-0013 O2) The game-free geology types (src/Core/Geology at baseline/su-0013-6): their constants and optional
    /// defaults, under constants.geology, beside <see cref="Geology"/>'s samples.</summary>
    static readonly string[] GeologyTypes =
    {
        "BedLayout", "ContactWarp", "DepositSite", "GeologyBed", "GeologyCells", "GeologyFingerprint", "GeologyGeneration",
        "GeologyGrid", "GeologyMaterial", "GeologyProfile", "GeologyProvince", "GeologyReference", "GeologyRules", "GeologySample",
        "GeologyVersion", "GlimClass", "GravelLenses", "GumClass", "JitteredCells", "LithoTable", "ReferenceBeds",
        "RegionalGeologyCatalog", "RegionalGeologyCompatibility", "RockMap", "RockWorld", "SaltSite", "SurfaceCover",
        "SurfaceDeposits", "WarpRulesTwo",
    };

    static void Constants(Measures m)
    {
        var asm = typeof(GroundColumns).Assembly;
        foreach (string name in O1Types) ConstantsOf(m, asm.GetType("EarthMap.Core." + name), name, "constants");
        foreach (string name in SharedTypes) ConstantsOf(m, asm.GetType(name), name, "constants.shared");
        foreach (string name in GeologyTypes) ConstantsOf(m, asm.GetType("EarthMap.Core." + name), name, "constants.geology");
    }

    static void ConstantsOf(Measures m, Type t, string name, string n)
    {
        IEnumerable<Type> WithNested(Type t) => new[] { t }.Concat(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested));
        {
            m.Add(n + ".types", name); m.Add(n + ".types", t != null);
            if (t == null) return;
            foreach (var nt in WithNested(t).OrderBy(x => x.FullName, StringComparer.Ordinal))
                foreach (var f in nt.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(f => f.IsLiteral).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    object v = f.GetRawConstantValue();
                    m.Add(n, nt.FullName + "." + f.Name);
                    m.Add(n, v switch
                    {
                        double d => BitConverter.DoubleToInt64Bits(d).ToString("X16"),
                        float x => BitConverter.SingleToInt32Bits(x).ToString("X8"),
                        _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) + ":" + v?.GetType().Name,
                    });
                    m.Count(n);
                }
            // (G4, Codex P1) every optional parameter's default, of methods and constructors, public or not, by signature
            foreach (var nt in WithNested(t).OrderBy(x => x.FullName, StringComparer.Ordinal))
                foreach (var (sig, d) in nt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                    .Concat(nt.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    .SelectMany(mb => mb.GetParameters().Where(q => q.HasDefaultValue).Select(q => (nt.FullName + "." + mb.Name + "(" + string.Join(",", mb.GetParameters().Select(x => x.ParameterType.FullName)) + ")." + q.Name, q.RawDefaultValue)))
                    .OrderBy(x => x.Item1, StringComparer.Ordinal))
                {
                    m.Add(n + ".defaults", sig);
                    m.Add(n + ".defaults", d switch
                    {
                        null => "(null)",
                        double v => BitConverter.DoubleToInt64Bits(v).ToString("X16"),
                        float v => BitConverter.SingleToInt32Bits(v).ToString("X8"),
                        _ => Convert.ToString(d, System.Globalization.CultureInfo.InvariantCulture) + ":" + d.GetType().Name,
                    });
                    m.Count(n + ".defaults");
                }
        }
    }

    // ------------------------------------------------------------------ the hash of all values

    /// <summary>Every measure's values in the order they came, as SHA-256 over their 8-byte little-end words (Codex's review:
    /// no 64-bit summary), with their count; and the readable counts of what actually happened (<see cref="Count"/>).</summary>
    sealed class Measures
    {
        sealed class Entry
        {
            public readonly System.Security.Cryptography.IncrementalHash H = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            public readonly byte[] Buffer = new byte[8192];
            public int Used;
            public long N;
        }
        readonly Dictionary<string, Entry> all = new(StringComparer.Ordinal);
        readonly SortedDictionary<string, long> counts = new(StringComparer.Ordinal);

        public void Add(string name, ulong bits)
        {
            if (!all.TryGetValue(name, out var e)) all[name] = e = new Entry();
            if (e.Used == e.Buffer.Length) { e.H.AppendData(e.Buffer); e.Used = 0; }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(e.Buffer.AsSpan(e.Used), bits);
            e.Used += 8; e.N++;
        }

        /// <summary>A readable count of something that happened (a block placed, a body moved, an event's deposit): printed as
        /// "count name n" and checked by <see cref="Ground.Required"/>, so an empty run cannot pass as equal.</summary>
        public void Count(string name, long k = 1) => counts[name] = counts.GetValueOrDefault(name) + k;
        public long CountOf(string name) => counts.GetValueOrDefault(name);
        public IEnumerable<string> CountLines() => counts.Select(kv => "count " + kv.Key + " " + kv.Value);

        readonly List<string> notes = new();
        /// <summary>A readable line of the output (in order): the search budget, each body it excluded.</summary>
        public void Note(string line) => notes.Add(line);
        public IEnumerable<string> NoteLines() => notes.Select(l => "note " + l);
        public void Add(string name, long v) => Add(name, (ulong)v);
        public void Add(string name, double v) => Add(name, (ulong)BitConverter.DoubleToInt64Bits(v));
        public void Add(string name, bool v) => Add(name, v ? 1UL : 0UL);
        public void Add(string name, string s)
        {
            if (s == null) { Add(name, 0xFFFF_FFFF_FFFF_FFFFUL); return; }
            Add(name, (ulong)s.Length);
            foreach (char c in s) Add(name, (ulong)c);
        }

        /// <summary>An object's public instance fields and properties of Earth's records by name (ordinal), recursively: numbers,
        /// strings, enums, arrays and Earth's own types. A collection that is not an array is hashed only when it has an order
        /// (a list); a set or dictionary of another kind is refused (its order is not stable across processes).</summary>
        public void Record(string name, object v, int depth = 0)
        {
            switch (v)
            {
                case null: Add(name, 0xFFFF_FFFF_FFFF_FFFEUL); return;
                case double d: Add(name, d); return;
                case float f: Add(name, (ulong)BitConverter.SingleToInt32Bits(f)); return;
                case int i: Add(name, (long)i); return;
                case long l: Add(name, l); return;
                case uint ui: Add(name, (long)ui); return;
                case short sh: Add(name, (long)sh); return;
                case sbyte sb: Add(name, (long)sb); return;
                case byte by: Add(name, (long)by); return;
                case bool b: Add(name, b); return;
                case string s: Add(name, s); return;
                case Enum en: Add(name, Convert.ToInt64(en)); return;
                case Array a:
                    Add(name + ".length", (long)a.Length);
                    foreach (object o in a) Record(name + "[]", o, depth + 1);
                    return;
                case System.Collections.IList list:
                    Add(name + ".count", (long)list.Count);
                    foreach (object o in list) Record(name + "[]", o, depth + 1);
                    return;
                case System.Collections.IDictionary dict:
                    var keys = dict.Keys.Cast<object>().Select(k => k?.ToString()).OrderBy(k => k, StringComparer.Ordinal).ToList();
                    Add(name + ".count", (long)keys.Count);
                    foreach (string k in keys) { Add(name + ".key", k); Record(name + "[]", dict[k], depth + 1); }
                    return;
            }
            var t = v.GetType();
            if (v is System.Collections.IEnumerable)
            {
                // a set without an order: its elements sorted, which is exact only for strings and numbers (Codex's review)
                var raw = ((System.Collections.IEnumerable)v).Cast<object>().ToList();
                if (raw.Any(o => o != null && o is not string && !o.GetType().IsPrimitive))
                    throw new InvalidOperationException("the ground ruler cannot record an unordered set of " + raw.First(o => o != null).GetType().FullName + " at " + name);
                var items = raw.Select(o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture)).OrderBy(o => o, StringComparer.Ordinal).ToList();
                Add(name + ".set", (long)items.Count);
                foreach (string s in items) Add(name + ".set", s);
                return;
            }
            // (Codex's review) a type that is neither a number, a string, a collection nor Earth's: refused, never a type name
            if (t.Assembly != typeof(GroundColumns).Assembly) throw new InvalidOperationException("the ground ruler cannot record " + t.FullName + " at " + name);
            if (depth > 6) throw new InvalidOperationException("the ground ruler's record of " + name + " goes too deep");
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
                Record(name + "." + f.Name, f.GetValue(v), depth + 1);
            foreach (var pr in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(q => q.GetIndexParameters().Length == 0 && q.CanRead && q.Name != "EqualityContract").OrderBy(q => q.Name, StringComparer.Ordinal))
                Record(name + "." + pr.Name, pr.GetValue(v), depth + 1);
        }

        public IEnumerable<string> Lines() => all.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
        {
            var e = kv.Value;
            e.H.AppendData(e.Buffer, 0, e.Used); e.Used = 0;
            return "measure " + kv.Key + " " + Convert.ToHexString(e.H.GetHashAndReset()) + " " + e.N;
        });
    }
}
