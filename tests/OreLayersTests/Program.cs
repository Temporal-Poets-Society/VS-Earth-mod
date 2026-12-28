using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EarthMap.Core;

// Offline probe of decision 0060 (ores in their ground layer): sample ground columns at named sites, every deposit's vanilla
// depth draws and hosts through the layer rules, deposit blocks counted by layer class before (attempted) and after (kept).
// Usage: dotnet run -- [repo root]   (VS_ASSETS: the game's assets folder, default %APPDATA%\Vintagestory\assets)
string root = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
string vsAssets = Environment.GetEnvironmentVariable("VS_ASSETS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory/assets");
string groundRules = File.ReadAllText(Path.Combine(root, "assets/earth/config/ground-rules-v1.json"));
// (decision 0122) v4, the oldest ore layer rules a world of Earth 2.0.0 or later holds; v1 to v3 are gone
string layerRules = File.ReadAllText(Path.Combine(root, "assets/earth/config/ore-layers-v4.json"));
byte[] ReadAsset(string loc) { var p = Path.Combine(root, "assets", loc.Split(':')[0], loc.Split(':')[1]); return File.Exists(p) ? File.ReadAllBytes(p) : null; }
int failures = 0;
void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } else Console.WriteLine("ok   " + what); }
string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

// ---------------------------------------------------------------- deposits (vanilla survival + Earth's)
var deposits = new List<Deposit>();
string depositDir = Path.Combine(vsAssets, "survival/worldgen/deposits");
if (!Directory.Exists(depositDir)) { Console.WriteLine("SKIPPED 1: ore-layer test run needs Vintage Story assets at " + vsAssets + " (set VS_ASSETS)"); return 3; }
foreach (var file in Directory.GetFiles(depositDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
    LoadDeposits(File.ReadAllText(file), "game", Path.GetRelativePath(vsAssets, file));
foreach (var file in Directory.GetFiles(Path.Combine(root, "assets/earth/worldgen/deposits"), "*.json").OrderBy(f => f, StringComparer.Ordinal))
    LoadDeposits(File.ReadAllText(file), "earth", Path.GetRelativePath(root, file));
Console.WriteLine($"{deposits.Count} deposit variants ({deposits.Count(d => d.Parent != null)} children) from {depositDir} and Earth's assets");

void LoadDeposits(string text, string domain, string from)
{
    using var doc = JsonDocument.Parse(Json5(text), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
    foreach (var v in doc.RootElement.EnumerateArray()) Add(v, null);
    void Add(JsonElement v, Deposit parent)
    {
        var d = new Deposit
        {
            Code = Str(v, "code"), Generator = Str(v, "generator") ?? "", Tries = Num(v, "triesPerChunk", 0), Parent = parent, From = from,
            Climate = v.TryGetProperty("climate", out _),
        };
        if (v.TryGetProperty("attributes", out var a))
        {
            if (a.TryGetProperty("inblock", out var ib)) (d.Host, d.HostVariants) = Pattern(ib, domain);
            if (a.TryGetProperty("placeblock", out var pb)) d.Place = Str(pb, "code");
            d.Depth = Nat(a, "depth"); d.YPosRel = Nat(a, "yPosRel"); d.Thickness = Nat(a, "thickness") ?? new NatF("uniform", 2, 0);
            d.Roughness = a.TryGetProperty("maxYRoughness", out _);
        }
        deposits.Add(d);
        if (v.TryGetProperty("childDeposits", out var ch)) foreach (var c in ch.EnumerateArray()) Add(c, d);
    }
}
static (Regex, HashSet<string>) Pattern(JsonElement ib, string domain)
{
    string code = Str(ib, "code");
    if (code == null) return (null, null);
    if (!code.Contains(':')) code = domain + ":" + code;
    var rx = new Regex("^" + Regex.Escape(code).Replace("\\*", "(.*)") + "$");
    HashSet<string> allowed = ib.TryGetProperty("allowedVariants", out var av) ? av.EnumerateArray().Select(e => e.GetString()).ToHashSet() : null;
    return (rx, allowed);
}
static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
static double Num(JsonElement e, string name, double def) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;
static NatF Nat(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
    ? new NatF(Str(v, "dist") ?? "uniform", Num(v, "avg", 0), Num(v, "var", 0)) : null;

// vanilla's asset JSON: unquoted keys and comments
static string Json5(string s)
{
    var sb = new StringBuilder(s.Length + 256);
    bool str = false; char quote = '"';
    for (int i = 0; i < s.Length; i++)
    {
        char c = s[i];
        if (str) { sb.Append(c); if (c == '\\' && i + 1 < s.Length) sb.Append(s[++i]); else if (c == quote) str = false; continue; }
        if (c == '"' || c == '\'') { str = true; quote = c; sb.Append('"'); if (c == '\'') { int j = s.IndexOf('\'', i + 1); sb.Append(s, i + 1, j - i - 1).Append('"'); i = j; str = false; } continue; }
        if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; sb.Append('\n'); continue; }
        if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { i = s.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1; continue; }
        if (char.IsLetter(c) || c == '_')
        {
            int j = i; while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
            int k = j; while (k < s.Length && char.IsWhiteSpace(s[k])) k++;
            string word = s.Substring(i, j - i);
            if (k < s.Length && s[k] == ':') sb.Append('"').Append(word).Append('"'); else sb.Append(word);
            i = j - 1; continue;
        }
        sb.Append(c);
    }
    return sb.ToString();
}

// ---------------------------------------------------------------- worlds
var worlds = new (string Name, VerticalScale Scale, int MapHeight)[]
{
    ("1:10, 1024 high, linear", new VerticalScale(1024, 110, 1022, 1000, 47, 20, true), 1024),
    ("384 high, log1000", new VerticalScale(384, 110, 382, 1000, 47, 20), 384),
};
var sites = new (string Name, double Lat, double Lon, double Elevation, bool River, string Expect)[]
{
    ("Ruhr", 51.45, 7.2, 80, false, "coal"),
    ("Pennsylvania anthracite", 40.8, -76.2, 300, false, "coal"),
    ("Lusatia lignite", 51.55, 14.2, 120, false, "lignite"),
    ("Zechstein salt, Stassfurt", 51.85, 11.58, 100, false, "salt"),
    ("Death Valley", 36.25, -116.85, -80, false, "playa"),
    ("Salar de Uyuni", -20.2, -67.5, 3650, false, "playa"),
    ("Cornwall", 50.3, -5.1, 100, true, "placer"),
    ("Klondike", 63.9, -139.3, 400, true, "placer"),
    ("Kalgoorlie", -30.75, 121.47, 370, false, ""),
    ("Latvia", 56.95, 24.1, 50, false, "peat"),
    ("Boke", 10.95, -14.3, 50, false, "laterite"),
    ("Jamaica", 18.15, -77.3, 300, false, "laterite"),
    ("Canadian Shield", 58.0, -95.0, 250, false, ""),
    ("Amazon", -3.5, -64.0, 60, false, ""),
    ("Aquitaine", 44.87, -0.95, 50, false, ""),
    ("Georgia Piedmont", 33.9, -83.4, 250, false, "saprolite"),
    ("Minas Gerais", -19.9, -43.9, 900, false, "saprolite"),
};
// the classes a site's own layer should have somewhere within reach; looked for in a small box when the point lacks it
var expectClass = new Dictionary<string, OreLayers.Class[]>
{
    ["playa"] = new[] { OreLayers.Class.Playa }, ["placer"] = new[] { OreLayers.Class.Alluvial, OreLayers.Class.Outwash },
    ["peat"] = new[] { OreLayers.Class.Peat }, ["laterite"] = new[] { OreLayers.Class.Laterite }, ["saprolite"] = new[] { OreLayers.Class.Saprolite },
};

// kept blocks by rule name and code, for the checks over all sites
var keptAll = new Dictionary<string, Dictionary<int, long>>();
var tally = new Dictionary<string, (long Attempted, long Kept)>();
var siteKept = new Dictionary<(string World, string Site, string Rule), long>();
var rand = new Random(60);

foreach (var (wname, scale, mapHeight) in worlds)
{
    double mpb = 1 / scale.Slope(0);
    var cv = DepthCurve.For(DepthCurve.Default, mpb, 110);
    var model = GroundColumns.Load(groundRules, ReadAsset, cv, 1234);
    var rules = new OreLayers(layerRules, model);
    var col = new GroundColumn();
    Console.WriteLine($"\n=========== {wname} ({F(mpb)} m per block at sea level; ore layers {rules.Fingerprint})");

    // bookkeeping: the segments are the column's blocks
    int segBad = 0, built = 0;
    for (double la = -50; la <= 70; la += 3.7) for (double lo = -170; lo <= 170; lo += 7.3)
    {
        var sm = model.At(la, lo, new GroundPlace { Elevation = 100, Surface = GroundSurface.Land, RegionalRock = (int)(la + lo) % 2 == 0 });
        if (sm.Cover == null) continue;
        model.Build(sm, GroundSurface.Land, col); built++;
        int depth = Math.Min(col.Depth, 4000);
        // a column with no ground layers (regional rock from the top) has no segments either
        string why = col.Count == 0 ? (col.Segments == 0 ? null : "segments without layers") : col.Segments == 0 ? "no segments" : col.SegEnd[col.Segments - 1] != col.End[col.Count - 1] ? "ends differ" : null;
        for (int d = 0; why == null && d < depth; d++)
            if (col.SegMaterial[col.SegmentAt(d)] != col.MaterialAt(d)) why = $"block {d}: segment {model.Materials[col.SegMaterial[col.SegmentAt(d)]]}, block {model.Materials[col.MaterialAt(d)]}";
        if (why == null) continue;
        if (segBad++ == 0) Console.WriteLine($"  segments differ at ({F(la)}, {F(lo)}): {why}; {col.Count} layers, {col.Segments} segments; {sm.Cover}; {model.Describe(col)}");
    }
    Check(built > 100 && segBad == 0, $"{wname}: segments rebuild the blocks of {built} columns ({segBad} differ)");

    var blockOf = model.Candidates.Select(c => c.Length > 0 ? c[0] : null).ToArray();
    foreach (var site in sites)
    {
        var place = new GroundPlace { Elevation = site.Elevation, Surface = site.River ? GroundSurface.RiverBed : GroundSurface.Land, NearRiver = site.River, RegionalRock = false };
        var sm = model.At(site.Lat, site.Lon, place);
        model.Build(sm, place.Surface, col);
        double lat = site.Lat, lon = site.Lon;
        if (expectClass.TryGetValue(site.Expect, out var want) && !HasClass(col, rules, want))
        {
            // the nearest column within about 50 km that has the site's layer
            bool found = false;
            for (int r = 1; r <= 25 && !found; r++)
                for (int i = -r; i <= r && !found; i++) for (int j = -r; j <= r && !found; j++)
                {
                    if (Math.Max(Math.Abs(i), Math.Abs(j)) != r) continue;
                    double la2 = site.Lat + i * .02, lo2 = site.Lon + j * .02;
                    var s2 = model.At(la2, lo2, place);
                    if (s2.Cover == null) continue;
                    model.Build(s2, place.Surface, col);
                    if (HasClass(col, rules, want)) { sm = s2; lat = la2; lon = lo2; found = true; }
                }
            if (!found) model.Build(sm, place.Surface, col);
        }
        int top = (int)Math.Round(scale.Y(site.Elevation));
        Console.WriteLine($"\n{site.Name} ({F(lat)}, {F(lon)}), top y={top}: {sm.Cover}/{sm.Province}/{sm.Era}; {rules.DescribeColumn(col, sm.Era)}");
        var lines = new List<string>();
        foreach (var dep in deposits)
        {
            if (dep.Host == null || dep.Code == null) continue;
            var root0 = dep; while (root0.Parent != null) root0 = root0.Parent;
            var rule = RuleOf(dep, rules);
            long attempted = 0, kept = 0;
            var keptBy = new SortedDictionary<string, long>(); var lostBy = new SortedDictionary<string, long>();
            var anchor = root0;
            for (int s = 0; s < 400; s++)
            {
                double y0 = anchor.Generator switch
                {
                    "disc-followsurfacebelow" => top - (anchor.Depth?.Next(rand) ?? 0),
                    "disc-followsurface" => (anchor.YPosRel?.Next(rand) ?? 0) * top,
                    "disc-followsealevel" => (anchor.YPosRel?.Next(rand) ?? 0) * 110,
                    "disc-anywhere" => (anchor.YPosRel?.Next(rand) ?? 0) * mapHeight,
                    _ => double.NaN,
                };
                if (double.IsNaN(y0)) break;
                int thick = Math.Max(1, (int)anchor.Thickness.Next(rand));
                for (int k = 0; k < thick; k++)
                {
                    int y = (int)y0 + k;
                    if (y <= 1 || y > top) continue;
                    int d = top - y;
                    int m = col.MaterialAt(d);
                    string block = m >= 0 && m < blockOf.Length ? blockOf[m] : null;
                    // a child sits in its parent's ore: the parent's host here, and the parent's rule must keep it too
                    if (block == null || !Hosts(root0, block)) continue;
                    int code = rules.CodeOf(col, col.SegmentAt(d));
                    string rock = block.StartsWith("game:rock-", StringComparison.Ordinal) ? block.Substring(10) : null;
                    bool ok = OreLayers.Allows(RuleOf(root0, rules), code, d, rock) && OreLayers.Allows(rule, code, d, rock);
                    attempted++;
                    string cls = OreLayers.ClassNames[(int)OreLayers.ClassOf(code)];
                    if (ok)
                    {
                        kept++; keptBy[cls] = keptBy.GetValueOrDefault(cls) + 1;
                        string rn = rule?.Name ?? "(no rule)";
                        if (!keptAll.TryGetValue(rn, out var byCode)) keptAll[rn] = byCode = new();
                        byCode[code] = byCode.GetValueOrDefault(code) + 1;
                        siteKept[(wname, site.Name, rn)] = siteKept.GetValueOrDefault((wname, site.Name, rn)) + 1;
                    }
                    else lostBy[cls] = lostBy.GetValueOrDefault(cls) + 1;
                }
            }
            if (attempted == 0) continue;
            string key = (rule?.Name ?? "(no rule)") + " | " + dep.Code;
            var t = tally.GetValueOrDefault(key); tally[key] = (t.Attempted + attempted, t.Kept + kept);
            lines.Add($"  {dep.Code}{(dep.Parent != null ? " (child of " + dep.Parent.Code + ")" : "")} [{rule?.Name ?? "no rule"}]: {kept * 100 / attempted}% of {attempted} kept"
                + (keptBy.Count > 0 ? "; kept in " + string.Join(", ", keptBy.Select(p => p.Key + " " + p.Value)) : "")
                + (lostBy.Count > 0 ? "; lost in " + string.Join(", ", lostBy.Select(p => p.Key + " " + p.Value)) : ""));
        }
        foreach (var l in lines.Distinct()) Console.WriteLine(l);
    }
}

// ---------------------------------------------------------------- kept blocks follow 0060 section 2, restated
Console.WriteLine("\nKept share by rule and deposit over all sites and worlds:");
foreach (var p in tally.OrderBy(p => p.Key, StringComparer.Ordinal))
    Console.WriteLine($"  {p.Key}: {p.Value.Kept * 100 / Math.Max(1, p.Value.Attempted)}% of {p.Value.Attempted}");
Console.WriteLine();
bool All(string rule, Func<int, bool> ok) => !keptAll.TryGetValue(rule, out var byCode) || byCode.Keys.All(ok);
OreLayers.Class C(int code) => OreLayers.ClassOf(code);
Check(All("hard-rock ores and gems", c => C(c) is OreLayers.Class.Bed or OreLayers.Class.Basement), "no hard-rock ore or gem in cover, deep cover, peat, playa or other loose layers");
Check(All("rock-hosted (default)", c => C(c) is OreLayers.Class.Bed or OreLayers.Class.Basement), "rock-hosted deposits without a rule stay in rock");
Check(All("lignite", c => C(c) == OreLayers.Class.Bed && OreLayers.AgeOf(c) is OreLayers.Age.Cenozoic or OreLayers.Age.Mesozoic or OreLayers.Age.Unknown), "no lignite older than the Mesozoic");
Check(All("bituminous coal", c => C(c) == OreLayers.Class.Bed && OreLayers.AgeOf(c) != OreLayers.Age.Precambrian)
   && All("anthracite", c => C(c) == OreLayers.Class.Bed && OreLayers.AgeOf(c) != OreLayers.Age.Precambrian), "no coal in basement or Precambrian beds");
Check(All("salt", c => C(c) == OreLayers.Class.Bed && OreLayers.IsEvaporite(c)) && All("borates", c => OreLayers.IsEvaporite(c))
   && All("salt flats", c => C(c) == OreLayers.Class.Playa), "salt only in evaporite beds and playas");
Check(All("placers", c => C(c) is OreLayers.Class.Alluvial or OreLayers.Class.Outwash), "placers only in alluvial or outwash layers");
Check(All("bog iron", c => C(c) == OreLayers.Class.Peat), "bog iron only in peat");
Check(All("bauxite", c => C(c) == OreLayers.Class.Laterite), "bauxite only in laterite");
Check(All("fire clay", c => C(c) is OreLayers.Class.Saprolite or OreLayers.Class.Laterite), "fire clay only in saprolite or laterite");

// ---------------------------------------------------------------- the layer deposits find their layers where they belong
long At(string site, string rule) => worlds.Sum(w => siteKept.GetValueOrDefault((w.Name, site, rule)));
Check(At("Death Valley", "salt flats") + At("Salar de Uyuni", "salt flats") > 0, "salt flats in a playa (Death Valley or Uyuni)");
Check(At("Klondike", "placers") + At("Cornwall", "placers") > 0, "placers in river gravel or sand (Klondike or Cornwall)");
Check(At("Boke", "bauxite") + At("Jamaica", "bauxite") > 0, "bauxite in laterite (Boke or Jamaica)");
Check(At("Latvia", "bog iron") > 0, "bog iron in Latvian peat");
// GenDeposits leaves a deposit's centre at y=-99 unless it checks climate, and the disc generator skips every block further
// than maxYRoughness from that centre: without a climate check the deposit would never place a block.
Check(!deposits.Any(d => d.From.Contains("earth") && d.Roughness && !d.Climate), "Earth's deposits set maxYRoughness only with a climate check");
long hard = tally.Where(p => p.Key.StartsWith("hard-rock", StringComparison.Ordinal)).Sum(p => p.Value.Attempted), hardKept = tally.Where(p => p.Key.StartsWith("hard-rock", StringComparison.Ordinal)).Sum(p => p.Value.Kept);
Console.WriteLine($"hard-rock ores and gems: {hardKept * 100 / Math.Max(1, hard)}% of {hard} host blocks kept");
Check(hard > 0 && hardKept * 2 > hard, "most hard-rock host blocks the draws reach are in rock and kept");

// ore layers v4, the oldest this build reads (decision 0122): fire clay also as the underclay of a kept coal block (EA-0059;
// vanilla's BlockBituCoal lays rawclay-fire under coal in sedimentary beds), surface rules (EA-0064) and the aluminosilicates
{
    var cv = DepthCurve.For(DepthCurve.Default, 30, 110);
    var model = GroundColumns.Load(groundRules, ReadAsset, cv, 1234);
    var v4 = new OreLayers(File.ReadAllText(Path.Combine(root, OreLayers.RulesAsset(4).Replace("earth:", "assets/earth/"))), model);
    Check(v4.Version == 4 && OreLayers.RulesVersion == 6 && OreLayers.OldestVersion == 4 && OreLayers.Supported(1) == 6 && OreLayers.Supported(3) == 6
        && OreLayers.Supported(4) == 4 && OreLayers.Supported(5) == 5 && OreLayers.Supported(6) == 6 && OreLayers.AluminosilicateVersion == 4 && OreLayers.FrozenPlacerVersion == 5
        && Enumerable.Range(1, 3).All(v => !File.Exists(Path.Combine(root, OreLayers.RulesAsset(v).Replace("earth:", "assets/earth/")))),
        "ore layers: v4 loads with its version, v4 to v6 are read, v1 to v3 are not shipped; new worlds get v6");
    // v6 (EA-0294) only changes how a host-column table is rebuilt: its rules file is v5's but for its version and header
    static string Body(string text) => string.Join("\n", text.Replace("\r", "").Split('\n').Where(l => !l.TrimStart().StartsWith("//") && !l.Contains("\"version\"")));
    string RulesText(int v) => File.ReadAllText(Path.Combine(root, OreLayers.RulesAsset(v).Replace("earth:", "assets/earth/")));
    string AssetText(string loc) => System.Text.Encoding.UTF8.GetString(ReadAsset(loc));
    Check(Body(RulesText(6)) == Body(RulesText(5)) && new OreLayers(RulesText(6), model, AssetText).Version == 6,
        "ore layers v6: v5's rules, version 6");
    // v4 (EA-0068, decision 0077): one rule for the aluminosilicates in bed and basement rock
    var alu = v4.RuleFor("earth-kyanite", true);
    Check(alu?.Name == "aluminosilicates" && v4.RuleFor("earth-sillimanite", true) == alu && v4.RuleFor("earth-andalusite", true) == alu,
        "ore layers v4: one rule for kyanite, sillimanite and andalusite");
    // EA-0168: the frozen placers are the unfrozen ones (same codes, tries, sizes, depths) in permafrost sand and gravel,
    // placed as frozen placer blocks of the same bed and metal
    {
        static JsonElement[] Read(string path) { using var doc = JsonDocument.Parse(File.ReadAllText(path)); return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray(); }
        var warm = Read(Path.Combine(root, "assets/earth/worldgen/deposits/earth-layers.json")).Where(d => d.GetProperty("code").GetString().StartsWith("earth-placer")).ToArray();
        var cold = Read(Path.Combine(root, "assets/earth/worldgen/deposits/earth-placers-frozen.json"));
        bool same = warm.Length == 6 && cold.Length == warm.Length;
        for (int i = 0; same && i < cold.Length; i++)
        {
            var (w, c) = (warm[i], cold[i]);
            string wb = w.GetProperty("attributes").GetProperty("placeblock").GetProperty("code").GetString(), cb = c.GetProperty("attributes").GetProperty("placeblock").GetProperty("code").GetString();
            string ci = c.GetProperty("attributes").GetProperty("inblock").GetProperty("code").GetString();
            same = w.GetProperty("code").GetString() == c.GetProperty("code").GetString() && w.GetProperty("triesPerChunk").GetDouble() == c.GetProperty("triesPerChunk").GetDouble()
                && w.GetProperty("attributes").GetProperty("depth").ToString() == c.GetProperty("attributes").GetProperty("depth").ToString()
                && w.GetProperty("attributes").GetProperty("radius").ToString() == c.GetProperty("attributes").GetProperty("radius").ToString()
                && cb == wb.Replace("earth:placer-", "earth:frozenplacer-") && ci == (wb.Contains("-gravel-") ? "earth:permafrost-gravel" : "earth:permafrost-sand");
        }
        using var block = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/earth/blocktypes/frozenplacer.json")));
        Check(same && block.RootElement.GetProperty("code").GetString() == "frozenplacer" && OreLayerFacts.FrozenPlacers(5) && !OreLayerFacts.FrozenPlacers(4),
            "ore layers v5: the placers again in permafrost sand and gravel, as frozen placer blocks; v4 worlds do not keep them");
        // EA-0176: the kaolin in laterite is the saprolite kaolin (code, tries, size, block) in the mottled laterite block, and
        // its rule lets fire clay use the laterite class
        var sap = Read(Path.Combine(root, "assets/earth/worldgen/deposits/earth-layers.json")).Single(d => d.GetProperty("code").GetString() == "earth-kaolin");
        var lat = Read(Path.Combine(root, "assets/earth/worldgen/deposits/earth-kaolin-laterite.json"));
        var la = lat.Length == 1 ? lat[0].GetProperty("attributes") : default;
        var sa = sap.GetProperty("attributes");
        string ReadText(string loc) { var p = Path.Combine(root, "assets", loc.Split(':')[0], loc.Split(':')[1]); return File.Exists(p) ? File.ReadAllText(p) : null; }
        var v5 = new OreLayers(File.ReadAllText(Path.Combine(root, OreLayers.RulesAsset(5).Replace("earth:", "assets/earth/"))), model, ReadText);
        var fire = v5.RuleFor("earth-kaolin", false);
        int lateriteCode = OreLayers.Pack(OreLayers.Class.Laterite, OreLayers.Age.Cenozoic, false, Array.IndexOf(model.Materials, "laterite"));
        Check(lat.Length == 1 && lat[0].GetProperty("code").GetString() == "earth-kaolin" && lat[0].GetProperty("triesPerChunk").GetDouble() == sap.GetProperty("triesPerChunk").GetDouble()
              && la.GetProperty("placeblock").ToString() == sa.GetProperty("placeblock").ToString() && la.GetProperty("radius").ToString() == sa.GetProperty("radius").ToString()
              && la.GetProperty("thickness").ToString() == sa.GetProperty("thickness").ToString()
              && la.GetProperty("inblock").GetProperty("code").GetString() == "earth:laterite-*" && la.GetProperty("inblock").GetProperty("allowedVariants").EnumerateArray().Single().GetString() == "mottled"
              && OreLayers.Allows(fire, lateriteCode, 4, null) && OreLayerFacts.LateriteKaolin(5) && !OreLayerFacts.LateriteKaolin(4) && OreLayers.LateriteKaolinVersion == 5,
            "ore layers v5: kaolin also in the mottled zone of laterite (the saprolite kaolin's tries, size and block), which fire clay's rule allows; v4 worlds do not keep it");

        // EA-0176: evaporite beds only where evaporites really lie. v4 calls every non-Precambrian limestone, shale or mudstone
        // bed an evaporite bed; v5 only beds of evaporite-bearing sequences, of gypsum or rock salt, and sedimentary beds inside
        // a real salt basin
        var saltRule = v5.RuleFor("halite", true);
        bool Ev(OreLayers r, string rock, OreLayers.Age age, bool profile, bool basin) => OreLayers.IsEvaporite(r.RegionalCode(rock, age, profile, basin));
        bool AllowsSalt(OreLayers r, string rock, OreLayers.Age age, bool profile, bool basin) => OreLayers.Allows(saltRule, r.RegionalCode(rock, age, profile, basin), 40, rock);
        var M = OreLayers.Age.Mesozoic; var P = OreLayers.Age.Precambrian;
        Check(Ev(v4, "limestone", M, false, false) && Ev(v4, "shale", OreLayers.Age.Paleozoic, false, false) && Ev(v4, "limestone", M, false, true) == Ev(v4, "limestone", M, false, false)
              && v4.Basins == null && !v4.InEvaporiteBasin(51.85, 11.58),
            "ore layers v4 unchanged: every non-Precambrian limestone or shale bed is an evaporite bed, and v4 names no basins");
        Check(!Ev(v5, "limestone", M, false, false) && !Ev(v5, "shale", OreLayers.Age.Paleozoic, false, false) && !AllowsSalt(v5, "mudstone", M, false, false)
              && Ev(v5, "gypsum", M, false, false) && Ev(v5, "limestone", M, true, false) && Ev(v5, "limestone", M, false, true) && AllowsSalt(v5, "mudstone", M, false, true)
              && !Ev(v5, "limestone", P, false, true) && !Ev(v5, "granite", M, false, true),
            "ore layers v5: limestone and shale are evaporite beds only in an evaporite-bearing sequence or a salt basin; gypsum always; not Precambrian beds or basement rock");
        var inside = new (string Place, double Lat, double Lon, string Basin)[]
        {
            ("Stassfurt saddle", 51.85, 11.58, "evap:zechstein-domes"), ("Hanover", 52.37, 9.73, "evap:zechstein"), ("Saskatoon potash", 52.0, -106.9, "evap:elk-point"), ("Carlsbad", 32.4, -103.95, "evap:permian-salado"),
            ("Kalush", 49.03, 24.37, "evap:carpathian"), ("Soligorsk", 52.8, 27.55, "evap:pripyat"), ("Cardona", 41.91, 1.68, "evap:south-pyrenean"),
        };
        var outside = new (string Place, double Lat, double Lon)[] { ("London", 51.5, -0.12), ("Helsinki", 60.17, 24.94), ("Kalgoorlie", -30.75, 121.47), ("Manaus", -3.1, -60.0) };
        var wrong = inside.Where(p => v5.Basins.At(p.Lat, p.Lon)?.Id != p.Basin).Select(p => p.Place + " " + (v5.Basins.At(p.Lat, p.Lon)?.Id ?? "none"))
            .Concat(outside.Where(p => v5.InEvaporiteBasin(p.Lat, p.Lon)).Select(p => p.Place)).ToArray();
        Check(v5.Basins.Basins.Count == 57 && wrong.Length == 0,
            $"ore layers v5: {v5.Basins.Basins.Count} salt basins; the Zechstein (bedded and domes), Elk Point, Salado, Carpathian, Pripyat and Catalan potash places lie in theirs, London, Helsinki, Kalgoorlie and Manaus in none" + (wrong.Length > 0 ? " (wrong: " + string.Join(", ", wrong) + ")" : ""));
        bool missing = false;
        try { new OreLayers(File.ReadAllText(Path.Combine(root, OreLayers.RulesAsset(5).Replace("earth:", "assets/earth/"))), model); }
        catch (FileNotFoundException) { missing = true; }
        bool early = false;
        try { new OreLayers(File.ReadAllText(Path.Combine(root, OreLayers.RulesAsset(4).Replace("earth:", "assets/earth/"))).Replace("\"evaporiteRocks\"", "\"evaporiteBasins\": \"earth:config/evaporite-basins-v1.json\", \"evaporiteRocks\""), model, ReadText); }
        catch (FormatException) { early = true; }
        Check(missing && early, "ore layers: v5 without its basins file fails to load; v4 rules may not name basins");
    }
    // the deposits' host rocks and blocks exist: each placeblock and surface marker is an allowed variant of Earth's blocks
    {
        static HashSet<string> Allowed(string path) { using var doc = JsonDocument.Parse(File.ReadAllText(path)); return doc.RootElement.GetProperty("allowedVariants").EnumerateArray().Select(e => e.GetString()).ToHashSet(); }
        var ores = Allowed(Path.Combine(root, "assets/earth/blocktypes/stone/ore-ungraded.json"));
        var loose = Allowed(Path.Combine(root, "assets/earth/blocktypes/stone/looseores.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/earth/worldgen/deposits/earth-aluminosilicates.json")));
        var hosts = new Dictionary<string, string[]> { ["kyanite"] = new[] { "gneiss", "quartzite", "schist" }, ["sillimanite"] = new[] { "gneiss", "schist" }, ["andalusite"] = new[] { "phyllite", "schist", "slate" } };
        int found = 0;
        foreach (var d in doc.RootElement.EnumerateArray())
        {
            string t = d.GetProperty("code").GetString().Substring("earth-".Length);
            var a = d.GetProperty("attributes");
            var rocks = a.GetProperty("inblock").GetProperty("allowedVariants").EnumerateArray().Select(e => e.GetString()).OrderBy(r => r, StringComparer.Ordinal).ToArray();
            bool blocks = rocks.All(r => ores.Contains(a.GetProperty("placeblock").GetProperty("code").GetString().Replace("earth:", "").Replace("{rock}", r))
                && loose.Contains(a.GetProperty("surfaceBlock").GetProperty("code").GetString().Replace("earth:", "").Replace("{rock}", r)));
            Check(hosts.TryGetValue(t, out var want) && rocks.SequenceEqual(want) && blocks,
                $"aluminosilicates: {t} in {string.Join(", ", rocks)}, ore blocks and loose markers exist");
            found++;
        }
        Check(found == 3 && ores.Count(o => o.StartsWith("ore-kyanite-") || o.StartsWith("ore-sillimanite-") || o.StartsWith("ore-andalusite-")) == 8
            && loose.Count == 16, "aluminosilicates: three deposits, eight ore blocks, sixteen loose markers");
    }
    // (EA-0064) four surface rules
    Check(v4.Surface.Count == 4, "ore layers v4: four surface rules");
    var surfCol = new GroundColumn();
    string SurfaceOf(string cover, GroundSurface surface, byte shore = 0)
    {
        var sm = model.At(54.3, 13.4, new GroundPlace { Elevation = 20, Surface = surface, RegionalRock = true, Shore = shore, ShoreRules = 3 });
        sm.Cover = cover; sm.QuaternaryMetres = 20; sm.Soil = "Luvisols";
        model.Build(sm, surface, surfCol);
        int r = v4.SurfaceRuleOf(surfCol);
        return r == 0 ? "none" : v4.Surface[r - 1].Name;
    }
    foreach (var (cover, surface, shore, want) in new (string, GroundSurface, byte, string)[]
    {
        ("till", GroundSurface.Land, 0, "till flint"), ("thin-till", GroundSurface.Land, 0, "till flint"),
        ("outwash", GroundSurface.Land, 0, "till flint"), ("rendzina", GroundSurface.Land, 0, "karst chert"),
        ("residual-karst", GroundSurface.Land, 0, "karst chert"), ("loess", GroundSurface.Land, 0, "none"),
        ("alluvium", GroundSurface.Land, 0, "none"), ("residual", GroundSurface.Land, 0, "none"),
        ("till", GroundSurface.RiverBed, 0, "river flint"), ("alluvium", GroundSurface.RiverBed, 0, "none"),
        ("marine-on-till", GroundSurface.Beach, ShoreMaterialData.Gravel, "flint shingle"),
        ("marine", GroundSurface.Beach, ShoreMaterialData.Gravel, "none"),
    })
    {
        string got = SurfaceOf(cover, surface, shore);
        Check(got == want, $"ore layers v4: {cover} ({surface}{(shore != 0 ? ", gravel shore" : "")}) lays {want} (got {got}; {model.Describe(surfCol)})");
    }
    bool oldThrew = false;
    try { new OreLayers(layerRules.Replace("\"version\": 4", "\"version\": 3"), model); }
    catch (FormatException) { oldThrew = true; }
    Check(oldThrew, "ore layers: a v3 file is not read (decision 0122)");
    var clay = v4.RuleFor("earth-kaolin", false);
    var coal = v4.Rules.First(r => r.Name == "bituminous coal");
    var anthracite = v4.Rules.First(r => r.Name == "anthracite");
    var salt = v4.Rules.First(r => r.Name == "salt");
    Check(clay?.Name == "fire clay" && OreLayers.AllowsUnder(clay, 1u << coal.Index) && OreLayers.AllowsUnder(clay, 1u << anthracite.Index)
        && !OreLayers.AllowsUnder(clay, 1u << salt.Index) && !OreLayers.AllowsUnder(clay, 0),
        "ore layers v4: fire clay is kept under bituminous coal or anthracite, not under other rules or nothing");
}

// The prospecting pick reads only blocks marked propickable (ItemProspectingPick.isPropickable). Vanilla marks its rock and
// ore blocks (Stone and Ore material) and nothing else; every Earth block variant of those materials must be too (the
// 2.0.1 playtest: Latvia's Devonian marl gave no reading; Fable: laterite-hard, Stone through blockmaterialByType). Each
// variant is resolved as the game's RegistryObjectType.solveByType does: the first matching wildcard of an XByType key,
// attributesByType merged into attributes. A variant group loaded from properties counts as one placeholder state.
{
    static bool Wild(string pattern, string code) => Regex.IsMatch(code, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$");
    static JsonElement? ByType(JsonElement r, string key, string code)
    {
        if (!r.TryGetProperty(key + "ByType", out var bt) || bt.ValueKind != JsonValueKind.Object) return null;
        foreach (var e in bt.EnumerateObject()) if (Wild(e.Name, code)) return e.Value;
        return null;
    }
    int variants = 0, rockVariants = 0;
    foreach (var file in Directory.GetFiles(Path.Combine(root, "assets/earth/blocktypes"), "*.json", SearchOption.AllDirectories))
    {
        using var doc = JsonDocument.Parse(Json5(File.ReadAllText(file)), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var r = doc.RootElement;
        if (!r.TryGetProperty("code", out var codeEl)) continue;
        var codes = new List<string> { codeEl.GetString() };
        if (r.TryGetProperty("variantgroups", out var groups))
            foreach (var g in groups.EnumerateArray())
            {
                var states = g.TryGetProperty("states", out var st) ? st.EnumerateArray().Select(s => s.GetString()).ToList() : new List<string>();
                if (states.Count == 0) states.Add("x");
                codes = codes.SelectMany(c => states.Select(s => c + "-" + s)).ToList();
            }
        foreach (var code in codes)
        {
            variants++;
            string mat = ByType(r, "blockmaterial", code)?.GetString() ?? (r.TryGetProperty("blockmaterial", out var m) ? m.GetString() : null);
            if (mat != "Stone" && mat != "Ore") continue;
            rockVariants++;
            bool pick = r.TryGetProperty("attributes", out var at) && at.TryGetProperty("propickable", out var pp) && pp.ValueKind == JsonValueKind.True;
            var atb = ByType(r, "attributes", code);
            if (atb is JsonElement a && a.TryGetProperty("propickable", out var pb)) pick = pb.ValueKind == JsonValueKind.True;
            if (!pick) Check(false, $"{Path.GetRelativePath(root, file)}: {code} is {mat} but the prospecting pick can't read it (propickable)");
        }
    }
    Check(rockVariants > 0, $"prospecting pick: every one of {rockVariants} Stone or Ore variants of Earth's blocks (of {variants}) is propickable");
}

Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURES");
return failures == 0 ? 0 : 1;

static bool Hosts(Deposit d, string block)
{
    var m = d.Host?.Match(block);
    if (m == null || !m.Success) return false;
    return d.HostVariants == null || m.Groups.Count < 2 || d.HostVariants.Contains(m.Groups[1].Value);
}
static OreLayers.Rule RuleOf(Deposit d, OreLayers rules)
{
    bool rockHosted = (d.Parent == null ? d : Root(d)).Host?.ToString().Contains("rock-") == true;
    for (var cur = d; cur != null; cur = cur.Parent) if (rules.Names(cur.Code)) return rules.RuleFor(cur.Code, rockHosted);
    return rules.RuleFor(d.Code, rockHosted);
}
static Deposit Root(Deposit d) { while (d.Parent != null) d = d.Parent; return d; }
static bool HasClass(GroundColumn col, OreLayers rules, OreLayers.Class[] want)
{
    for (int i = 0; i < col.Segments; i++) if (want.Contains(OreLayers.ClassOf(rules.CodeOf(col, i)))) return true;
    return false;
}

sealed class Deposit
{
    public string Code, Generator, From, Place;
    public double Tries;
    public bool Climate, Roughness;
    public Deposit Parent;
    public Regex Host; public HashSet<string> HostVariants;
    public NatF Depth, YPosRel, Thickness;
}
sealed record NatF(string Dist, double Avg, double Var)
{
    // vanilla's NatFloat distributions (the ones deposits use)
    public double Next(Random r)
    {
        double U() => r.NextDouble();
        return Dist.ToLowerInvariant() switch
        {
            "gaussian" => Avg + ((U() + U() + U()) / 3 - .5) * 2 * Var,
            "narrowgaussian" => Avg + ((U() + U() + U() + U() + U() + U()) / 6 - .5) * 2 * Var,
            "triangle" => Avg + ((U() + U()) / 2 - .5) * 2 * Var,
            "invexp" => Avg + U() * U() * Var,
            "stronginvexp" => Avg + U() * U() * U() * Var,
            "strongerinvexp" => Avg + U() * U() * U() * U() * Var,
            _ => Avg + (U() - .5) * 2 * Var,
        };
    }
}
