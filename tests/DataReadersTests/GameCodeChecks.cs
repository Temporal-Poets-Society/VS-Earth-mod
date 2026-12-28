using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EarthMap.Tests;

/// <summary>
/// (1.23 port P6) Every vanilla code Earth's catalogues name exists in the installed game's assets: the animals of
/// fauna-vanilla.json (entity code family and type), the vanilla tree generators of regionaltrees.json, the vanilla fruit
/// trees, block patches and left-out prefixes of placement.json, and the game: blocks of the geology, ground, ore-layer and
/// road rules. A code the game lacks is a renamed or removed one: Earth's rule for it then does nothing. And every tree
/// generator those rules place has a selection weight, the game's or the rule's own (EA-0377). The game is the
/// one this was built for (-p:VintageStoryPath, as Run-All passes it, else as EarthMap.csproj finds it); without its assets
/// the check is skipped.
/// </summary>
static class GameCodeChecks
{
    const string Freshwater = "fish-freshwater-";

    public static bool Run(string root, TestChecks t)
    {
        // the game this was built for (-p:VintageStoryPath, else VINTAGE_STORY, .local\vs or %APPDATA%\Vintagestory, as the mod)
        string game = System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(GameCodeChecks).Assembly)
            .FirstOrDefault(a => a.Key == "VintageStoryPath")?.Value;
        if (string.IsNullOrEmpty(game)) game = Environment.GetEnvironmentVariable("VINTAGE_STORY");
        if (string.IsNullOrEmpty(game)) game = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        string assets = Path.Combine(game, "assets");
        if (!Directory.Exists(Path.Combine(assets, "survival", "blocktypes")))
        {
            Console.WriteLine("SKIPPED 2: catalogue codes need the game's assets (VINTAGE_STORY or %APPDATA%\\Vintagestory): " + assets);
            return false;
        }
        string version = Directory.GetFiles(assets, "version-*.txt").Select(Path.GetFileNameWithoutExtension).FirstOrDefault() ?? "version unknown";
        var g = GameAssets.Load(assets, Path.Combine(root, "assets", "earth", "patches"));
        Console.WriteLine($"Game assets {assets} ({version}): {g.Blocks.Count:N0} block, {g.Items.Count:N0} item and {g.Entities.Count:N0} entity codes, " +
            $"{g.TreeGenerators.Count} tree generators, {g.FruitTrees.Count} fruit trees");

        var wanted = CatalogueCodes(Path.Combine(root, "assets", "earth", "config"));
        var missing = wanted.Where(w => !g.Has(w.Kind, w.Code)).ToList();
        foreach (var m in missing) Console.WriteLine($"  missing in the game: {m.Kind} {m.Code} ({m.Where})");
        t.Check(wanted.Count > 150 && missing.Count == 0,
            $"P6: every vanilla code in Earth's catalogues is in the game's assets ({wanted.Count} codes, {missing.Count} missing" +
            (missing.Count == 0 ? ")" : ": " + string.Join(", ", missing.Select(m => m.Kind + " " + m.Code).Distinct().Take(12)) + ")"));

        // (EA-0350) and every freshwater fish of the game has its river basins
        var unplaced = g.Entities.Where(c => c.StartsWith(Freshwater, StringComparison.Ordinal) && !wanted.Any(x => x.Kind == "entity" && c.StartsWith(x.Code + "-", StringComparison.Ordinal))).Order().ToList();
        t.Check(unplaced.Count == 0 && g.Entities.Count(c => c.StartsWith(Freshwater, StringComparison.Ordinal)) >= 33, "every freshwater fish of the game is in freshwater-fish.json: " + string.Join(", ", unplaced));

        // (for the reader, not checked) the game's natural content no catalogue names: it keeps vanilla's own placement
        var trees = wanted.Where(w => w.Kind == "treegen").Select(w => w.Code[5..]).ToHashSet();
        var animals = wanted.Where(w => w.Kind == "entity").Select(w => w.Code).ToList();
        Console.WriteLine("Not in the catalogues: tree generators " + string.Join(", ", g.TreeGenerators.Where(x => !trees.Contains(x)).Order()));
        Console.WriteLine("Not in the catalogues: land animals " + string.Join(", ", g.LandAnimals
            .Where(c => !animals.Any(a => c == a || c.StartsWith(a + "-", StringComparison.Ordinal)))
            .Select(c => string.Join("-", c.Split('-').Take(2))).Distinct().Order()));
        Console.WriteLine("Not in the catalogues: fruit trees " + string.Join(", ", g.FruitTrees.Where(f => !wanted.Any(w => w.Kind == "fruittree" && w.Code == f)).Order()));

        // the check bites: a renamed animal, block, generator and fruit tree are each found missing
        var planted = new[] { ("entity", "bear-grizzly"), ("block", "rock-notarock"), ("block", "sand-{rock}-wet"), ("blockprefix", "flower-notaflower-"),
            ("treegen", "game:notatree"), ("fruittree", "notafruit") };
        t.Check(planted.All(p => !g.Has(p.Item1, p.Item2)) && g.Has("entity", "bear-polar") && g.Has("block", "rock-{rock}") && g.Has("treegen", "game:scotspine"),
            "P6: codes the game lacks are found missing (a planted animal, block, block template, patch prefix, tree generator and fruit tree)");

        // (EA-0377) a generator the game registers with weight 0 grows nowhere, whatever Earth's rule for it says
        var treeRules = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets", "earth", "config", "regionaltrees.json"))).RootElement;
        var off = g.TreeWeights.Where(x => !(x.Value > 0)).Select(x => "game:" + x.Key).Order(StringComparer.Ordinal).ToList();
        var lost = Weightless(treeRules, off);
        t.Check(g.TreeWeights.Count > 30 && lost.Count == 0,
            $"EA-0377: every generator Earth's tree rules place has a weight ({g.TreeWeights.Count} registered, weight 0 in the game: {(off.Count == 0 ? "none" : string.Join(", ", off))}; " +
            (lost.Count == 0 ? "none of them without a weightWhenOff)" : "no weightWhenOff in regionaltrees.json for " + string.Join(", ", lost) + ")"));
        t.Check(Weightless(treeRules, new[] { "game:scotspine", "game:nosuchrule" }).SequenceEqual(new[] { "game:scotspine" }),
            "EA-0377: a ruled generator the game switches off is found (planted: the Scots pine; one no rule names may stay off)");

        LooseOreChecks.Run(root, assets, t);
        RockTextureChecks.Run(root, assets, t);
        return true;
    }

    /// <summary>The generators the game switched off (weight 0) that a vanilla rule places in nature, or an analogue uses, and
    /// that have no weight of Earth's own (weightWhenOff).</summary>
    static List<string> Weightless(JsonElement rules, IEnumerable<string> off)
    {
        static IEnumerable<string> Generators(JsonElement r) => r.GetProperty("generators").EnumerateArray().Select(x => x.GetString());
        static bool Vanilla(JsonElement r) => r.GetProperty("provider").GetString() == "vanilla";
        var entries = rules.GetProperty("entries").EnumerateArray().Where(Vanilla).ToList();
        var placed = entries.Where(r => !(r.TryGetProperty("cultivated", out var c) && c.GetBoolean())).SelectMany(Generators)
            .Concat(rules.GetProperty("analogues").EnumerateArray().SelectMany(a => a.GetProperty("members").EnumerateArray()).Where(Vanilla).SelectMany(Generators)).ToHashSet();
        var own = entries.Where(r => r.TryGetProperty("weightWhenOff", out var w) && w.GetDouble() > 0).SelectMany(Generators).ToHashSet();
        return off.Where(x => placed.Contains(x) && !own.Contains(x)).ToList();
    }

    public record Wanted(string Kind, string Code, string Where);

    /// <summary>The vanilla codes the catalogues name, each with the kind of game object it must be.</summary>
    public static List<Wanted> CatalogueCodes(string config)
    {
        var list = new List<Wanted>();
        JsonElement Read(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(config, name))).RootElement;

        foreach (var e in Read("fauna-vanilla.json").GetProperty("entries").EnumerateArray())
        {
            string key = e.GetProperty("family").GetString();
            if (e.TryGetProperty("type", out var type)) key += "-" + type.GetString();
            list.Add(new Wanted("entity", key, "fauna-vanilla.json"));
        }
        foreach (var f in Read("freshwater-fish.json").GetProperty("fish").EnumerateArray()) list.Add(new Wanted("entity", Freshwater + f.GetString(), "freshwater-fish.json"));

        var trees = Read("regionaltrees.json");
        IEnumerable<JsonElement> treeRules = trees.GetProperty("entries").EnumerateArray();
        if (trees.TryGetProperty("analogues", out var analogues))
            treeRules = treeRules.Concat(analogues.EnumerateArray().SelectMany(a => a.TryGetProperty("members", out var m) ? m.EnumerateArray() : Enumerable.Empty<JsonElement>()));
        foreach (var r in treeRules)
            if (r.GetProperty("provider").GetString() == "vanilla")
                foreach (var gen in r.GetProperty("generators").EnumerateArray()) list.Add(new Wanted("treegen", gen.GetString(), "regionaltrees.json"));

        var placement = Read("placement.json");
        foreach (var m in placement.GetProperty("mappings").EnumerateArray())
        {
            if (m.GetProperty("provider").GetString() != "game") continue;
            string path = m.GetProperty("path").GetString();
            if (path == "fruitTree") list.Add(new Wanted("fruittree", m.GetProperty("key").GetString(), "placement.json"));
            else if (path == "blockPatch") list.Add(new Wanted("blockprefix", m.GetProperty("prefix").GetString(), "placement.json"));
        }
        foreach (string section in new[] { "notOrganisms", "controlledElsewhere" })
            foreach (var m in placement.GetProperty(section).EnumerateArray())
                if (m.GetProperty("provider").GetString() == "game") list.Add(new Wanted("blockprefix", m.GetProperty("prefix").GetString(), "placement.json " + section));

        // the rules files' game: blocks ({rock}, {side} and the like: any state), but the rocks the geology rules name as another
        // mod's ("provider": "geoaddons"), which the ground rules list before their vanilla stand-in
        var gameCode = new Regex("\"game:([a-z0-9{}*-]+)\"");
        var rules = Directory.GetFiles(config, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .Where(f => Regex.IsMatch(f, "^(geology-rules|ground-rules|ore-layers|roads-rules)-v\\d+\\.json$")).ToList();
        var modRocks = new HashSet<string>();
        void ModRocks(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) ModRocks(x);
            if (e.ValueKind != JsonValueKind.Object) return;
            if (e.TryGetProperty("provider", out var p) && p.GetString() is not ("vanilla" or "game") && e.TryGetProperty("asset", out var a) && a.GetString() is string s && s.StartsWith("game:"))
                modRocks.Add(s[5..]);
            foreach (var x in e.EnumerateObject()) ModRocks(x.Value);
        }
        foreach (string file in rules.Where(f => f.StartsWith("geology-rules"))) ModRocks(Read(file));
        foreach (string file in rules)
            foreach (string code in gameCode.Matches(File.ReadAllText(Path.Combine(config, file))).Select(x => x.Groups[1].Value).Distinct())
                if (!modRocks.Contains(code)) list.Add(new Wanted("block", code, file));
        return list.DistinctBy(w => (w.Kind, w.Code)).ToList();
    }

    /// <summary>The game's block, item and entity codes (every variant), tree generators and fruit trees, read from its
    /// asset folders (game, survival, creative: the game domain) as the game expands them.</summary>
    public sealed class GameAssets
    {
        public HashSet<string> Blocks = new(), Items = new(), Entities = new(), TreeGenerators = new(), FruitTrees = new();
        /// <summary>The wild land animals' codes (entities/animal without fish and tamed types).</summary>
        public HashSet<string> LandAnimals = new();
        /// <summary>The selection weight of each registered tree and shrub generator (the largest of its registrations; none given: 0).</summary>
        public Dictionary<string, double> TreeWeights = new();
        readonly Dictionary<string, Dictionary<string, List<string>>> bySegment = new();
        readonly string[] domains;

        GameAssets(string assets) { domains = new[] { "game", "survival", "creative" }.Select(d => Path.Combine(assets, d)).Where(Directory.Exists).ToArray(); }

        /// <param name="earthPatches">Earth's patches: the rocks they add to the game's property lists count as the game's.</param>
        public static GameAssets Load(string assets, string earthPatches)
        {
            var g = new GameAssets(assets);
            if (Directory.Exists(earthPatches))
                foreach (string file in Directory.GetFiles(earthPatches, "*.json"))
                {
                    var doc = Json5.Parse(File.ReadAllText(file));
                    if (doc.ValueKind != JsonValueKind.Array) continue;
                    foreach (var op in doc.EnumerateArray())
                    {
                        string target = Prop(op, "file")?.GetString() ?? "", path = Prop(op, "path")?.GetString() ?? "";
                        var m = Regex.Match(target, "^game:worldproperties/(.+)\\.json$");
                        if (Prop(op, "op")?.GetString() != "add" || !m.Success || path != "/variants/-" || Prop(op, "value") is not { } value
                            || Prop(value, "code") is not { ValueKind: JsonValueKind.String } code) continue;
                        if (!g.patchedProperties.TryGetValue(m.Groups[1].Value, out var l)) g.patchedProperties[m.Groups[1].Value] = l = new List<string>();
                        l.Add(code.GetString());
                    }
                }
            g.ReadTypes("blocktypes", g.Blocks, true);
            g.ReadTypes("itemtypes", g.Items, false);
            g.ReadTypes("entities", g.Entities, false);
            foreach (string d in g.domains)
            {
                string treegen = Path.Combine(d, "worldgen", "treegen");
                if (Directory.Exists(treegen)) foreach (string f in Directory.GetFiles(treegen, "*.json")) g.TreeGenerators.Add(Path.GetFileNameWithoutExtension(f));
                string props = Path.Combine(d, "worldgen", "treengenproperties.json");
                if (File.Exists(props))
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(props), "\\bgenerator\"?\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase)) g.TreeGenerators.Add(m.Groups[1].Value);
                    var registered = Json5.Parse(File.ReadAllText(props));
                    foreach (string list in new[] { "treegens", "shrubgens" })
                        foreach (var r in Prop(registered, list)?.EnumerateArray().ToArray() ?? Array.Empty<JsonElement>())
                        {
                            string name = StripDomain(Prop(r, "generator")?.GetString() ?? "");
                            g.TreeWeights[name] = Math.Max(g.TreeWeights.GetValueOrDefault(name), Prop(r, "weight")?.GetDouble() ?? 0);
                        }
                }
            }
            foreach (var kind in new[] { ("block", g.Blocks), ("item", g.Items), ("entity", g.Entities) })
            {
                var index = g.bySegment[kind.Item1] = new Dictionary<string, List<string>>();
                foreach (string code in kind.Item2)
                {
                    string first = code.Split('-')[0];
                    if (!index.TryGetValue(first, out var l)) index[first] = l = new List<string>();
                    l.Add(code);
                }
            }
            return g;
        }

        /// <summary>Whether the game has it. block: a code, {x} for any one state; blockprefix: some block starts with it;
        /// entity: a code or its family-type prefix; treegen: game:name; fruittree: a type of the fruit tree branch.</summary>
        public bool Has(string kind, string code)
        {
            switch (kind)
            {
                case "treegen": return code.StartsWith("game:", StringComparison.Ordinal) && TreeGenerators.Contains(code[5..]);
                case "fruittree": return FruitTrees.Contains(code);
                case "entity": return Entities.Contains(code) || Candidates("entity", code).Any(c => c.StartsWith(code + "-", StringComparison.Ordinal));
                case "blockprefix": return Candidates("block", code).Any(c => c.StartsWith(code, StringComparison.Ordinal));
                case "block":
                    if (!code.Contains('{') && !code.Contains('*')) return Blocks.Contains(code);
                    var re = new Regex("^" + string.Join("[^-]+", Regex.Split(code, "\\{[a-z]+\\}|\\*").Select(Regex.Escape)) + "$");
                    return Candidates("block", code).Any(c => re.IsMatch(c));
                default: throw new ArgumentException(kind);
            }
        }

        IEnumerable<string> Candidates(string kind, string code)
        {
            var index = bySegment[kind];
            string first = code.Split('-')[0];
            if (first.Contains('{') || first.Contains('*') || !code.Contains('-')) return index.Values.SelectMany(l => l);
            return index.TryGetValue(first, out var l) ? l : Enumerable.Empty<string>();
        }

        void ReadTypes(string folder, HashSet<string> into, bool blocks)
        {
            foreach (string d in domains)
            {
                string dir = Path.Combine(d, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
                {
                    JsonElement doc;
                    try { doc = Json5.Parse(File.ReadAllText(file)); }
                    catch (Exception e) { throw new InvalidDataException(file + ": " + e.Message, e); }
                    foreach (var type in doc.ValueKind == JsonValueKind.Array ? doc.EnumerateArray().ToArray() : new[] { doc })
                    {
                        if (type.ValueKind != JsonValueKind.Object || !type.TryGetProperty("code", out var c)) continue;
                        if (Prop(type, "enabled") is { ValueKind: JsonValueKind.False }) continue;
                        bool landAnimal = folder == "entities" && file.Contains(Path.DirectorySeparatorChar + "animal" + Path.DirectorySeparatorChar)
                            && !file.Contains(Path.DirectorySeparatorChar + "fish" + Path.DirectorySeparatorChar) && !Path.GetFileName(file).StartsWith("animalbot");
                        foreach (string code in Expand(type, StripDomain(c.GetString())))
                        {
                            into.Add(code);
                            if (landAnimal && !code.StartsWith("tamed", StringComparison.Ordinal)) LandAnimals.Add(code);
                        }
                        if (blocks && Prop(type, "attributes") is { ValueKind: JsonValueKind.Object } attrs && (Prop(attrs, "worldgen") ?? Prop(attrs, "worldgenConds")) is { ValueKind: JsonValueKind.Array } conds)
                            foreach (var cond in conds.EnumerateArray())
                                if (Prop(cond, "type") is { ValueKind: JsonValueKind.String } t) FruitTrees.Add(t.GetString());
                    }
                }
            }
        }

        /// <summary>The codes of a type with its variant groups: multiplicative groups multiply, additive ones add their
        /// states alone; allowedVariants keeps, skipVariants removes (wildcards).</summary>
        IEnumerable<string> Expand(JsonElement type, string code)
        {
            var codes = new List<string> { code };
            var added = new List<string>();
            if (Prop(type, "variantgroups") is { ValueKind: JsonValueKind.Array } groups)
                foreach (var group in groups.EnumerateArray())
                {
                    var states = States(group);
                    string combine = Prop(group, "combine")?.GetString()?.ToLowerInvariant() ?? "multiplicative";
                    if (combine == "additive") { added.AddRange(states.Select(s => code + "-" + s)); continue; }
                    codes = codes.SelectMany(c => states.Select(s => c + "-" + s)).ToList();
                    if (codes.Count > 5_000_000) throw new InvalidDataException(code + ": too many variants");
                }
            codes.AddRange(added);
            if (Prop(type, "allowedVariants") is { ValueKind: JsonValueKind.Array } allowed)
            {
                var keep = allowed.EnumerateArray().Select(a => Wildcard(StripDomain(a.GetString()))).ToArray();
                codes = codes.Where(c => keep.Any(k => k.IsMatch(c))).ToList();
            }
            if (Prop(type, "skipVariants") is { ValueKind: JsonValueKind.Array } skip)
            {
                var drop = skip.EnumerateArray().Select(a => Wildcard(StripDomain(a.GetString()))).ToArray();
                codes = codes.Where(c => !drop.Any(k => k.IsMatch(c))).ToList();
            }
            return codes;
        }

        List<string> States(JsonElement group)
        {
            var states = new List<string>();
            if (Prop(group, "states") is { ValueKind: JsonValueKind.Array } s) states.AddRange(s.EnumerateArray().Select(x => x.GetString()));
            if (Prop(group, "loadFromProperties") is { ValueKind: JsonValueKind.String } p) states.AddRange(Properties(p.GetString()));
            if (Prop(group, "loadFromPropertiesCombine") is { ValueKind: JsonValueKind.Array } pc)
                foreach (var x in pc.EnumerateArray()) states.AddRange(Properties(x.GetString()));
            return states.Distinct().ToList();
        }

        readonly Dictionary<string, string[]> properties = new();
        readonly Dictionary<string, List<string>> patchedProperties = new();

        string[] Properties(string path)
        {
            path = StripDomain(path);
            if (properties.TryGetValue(path, out var known)) return known;
            var codes = new List<string>();
            foreach (string d in domains)
            {
                string file = Path.Combine(d, "worldproperties", path.Replace('/', Path.DirectorySeparatorChar) + ".json");
                if (!File.Exists(file)) continue;
                var doc = Json5.Parse(File.ReadAllText(file));
                if (Prop(doc, "variants") is { ValueKind: JsonValueKind.Array } v)
                    codes.AddRange(v.EnumerateArray().Select(x => Prop(x, "code")?.GetString()).Where(x => x != null));
            }
            if (patchedProperties.TryGetValue(path, out var patched)) codes.AddRange(patched);
            if (codes.Count == 0) throw new InvalidDataException("worldproperties " + path + " not found");
            return properties[path] = codes.Distinct().ToArray();
        }

        static string StripDomain(string code) => code.Contains(':') ? code[(code.IndexOf(':') + 1)..] : code;

        public static Regex Wildcard(string pattern)
            => pattern.StartsWith('@') ? new Regex("^" + pattern[1..] + "$", RegexOptions.IgnoreCase)
            : new Regex("^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$", RegexOptions.IgnoreCase);

        /// <summary>A property by name, ignoring case (the game's asset JSON does).</summary>
        static JsonElement? Prop(JsonElement o, string name)
        {
            if (o.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in o.EnumerateObject()) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
            return null;
        }
    }

    /// <summary>The game's asset JSON (unquoted keys, single quotes, comments, trailing commas) made strict JSON.</summary>
    public static class Json5
    {
        static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

        public static JsonElement Parse(string text) => JsonDocument.Parse(Strict(text), Options).RootElement;

        static string Strict(string s)
        {
            var b = new StringBuilder(s.Length + s.Length / 8);
            for (int i = 0; i < s.Length;)
            {
                char c = s[i];
                if (c == '"' || c == '\'')
                {
                    char q = c;
                    b.Append('"');
                    for (i++; i < s.Length && s[i] != q; i++)
                    {
                        if (s[i] == '\\' && i + 1 < s.Length) { b.Append(s[i]).Append(s[i + 1]); i++; }
                        else if (s[i] == '"') b.Append("\\\"");
                        else if (s[i] == '\n') b.Append("\\n");
                        else if (s[i] == '\r') { }
                        else if (s[i] == '\t') b.Append("\\t");
                        else b.Append(s[i]);
                    }
                    b.Append('"'); i++;
                }
                else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; }
                else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; }
                else if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    int start = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '$' || s[i] == '-' || s[i] == '.')) i++;
                    string word = s[start..i];
                    b.Append(word is "true" or "false" or "null" ? word : "\"" + word + "\"");
                }
                else if (char.IsDigit(c))
                {
                    // a number, its exponent included (1e-5)
                    int start = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || (s[i] == '-' || s[i] == '+') && (s[i - 1] == 'e' || s[i - 1] == 'E'))) i++;
                    b.Append(s, start, i - start);
                }
                else if (c == '+' && i + 1 < s.Length && char.IsDigit(s[i + 1])) i++;
                else if (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]) && (b.Length == 0 || !char.IsDigit(b[^1]))) { b.Append("0."); i++; }
                else { b.Append(c); i++; }
            }
            return b.ToString();
        }
    }
}
