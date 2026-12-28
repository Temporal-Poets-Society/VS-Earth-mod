using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EarthMap.Core;
using EarthMap.Tests;

/// <summary>
/// (EA-0341) Every picture the game's blocks and items look up for Earth's own rocks (data/stone-recolour-1.tsv) exists. The
/// rocks join every type that takes its variants from the game's rock lists, so a texture set a game update adds (1.23: the
/// gravel stones, the aged tile) is asked for them too, and the client draws a white "?" without writing a line in its log.
/// The types are read as the game reads them: Earth's patches applied, the variant groups multiplied, "...ByType" resolved by
/// the first pattern that matches, {rock} filled in; then every path under a texture property (base, overlays, alternates,
/// tiles) that names the rock has to be a file of the game's or Earth's. A set the game ships for none of its own rocks either
/// (the wavy sand's block/sandwet) is the game's gap: named, not failed.
/// </summary>
static class RockTextureChecks
{
    /// <summary>One missing picture: the path as the game asks for it (a * at the end: any file that starts so) and who asks.</summary>
    public sealed record Missing(string Path, string Rock, string Type);

    public static void Run(string root, string assets, TestChecks t)
    {
        var rocks = File.ReadLines(Path.Combine(root, "data", "stone-recolour-1.tsv")).Select(l => l.Split('\t')).Where(f => f[0] == "rock").Select(f => f[1].Trim()).ToArray();
        string[] gameFolders = new[] { "game", "survival", "creative" }.Select(d => Path.Combine(assets, d)).ToArray();
        var search = new Search(gameFolders, Path.Combine(root, "assets"), rocks);
        var all = search.Find(search.Files);
        var missing = all.Where(m => search.VanillaRocks.Any(r => search.Has(search.GameFiles, m.Path.Replace(m.Rock, r)))).ToList();
        foreach (string set in all.Except(missing).Select(m => m.Path.Replace(m.Rock, "{rock}")).Distinct()) Console.WriteLine($"  the game ships {set} for none of its own rocks");
        Console.WriteLine($"Rock pictures: {search.Types.Count} block and item types take {string.Join(", ", rocks)} ({search.Variants:N0} variants), {search.Asked.Count:N0} pictures named after them; " +
            $"types without one: {string.Join(", ", search.Types.Where(x => !search.Asked.Any(a => a.Type == x)).Order())}");
        foreach (var set in missing.GroupBy(m => m.Path.Replace(m.Rock, "{rock}")).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  missing: {set.Key} for {string.Join(", ", set.Select(m => m.Rock).Distinct())} (used by {string.Join(", ", set.Select(m => m.Type).Distinct())})");
        t.Check(rocks.Length == 5 && search.Types.Count > 30 && search.Asked.Count > 200 && missing.Count == 0,
            $"EA-0341: every picture the game's blocks and items name for Earth's rocks is a file of the game's or Earth's ({search.Asked.Count} asked, {missing.Count} missing)");

        // the check bites: a picture taken away is found missing, by its full name, by a wildcard and in an item
        string[] Without(string prefix) => search.Find(search.Files.Where(f => !f.StartsWith(prefix, StringComparison.Ordinal)).ToHashSet()).Except(all).Select(m => m.Path).Distinct().ToArray();
        t.Check(Without("game:block/stone/gravel/gravelstone/schist3").SequenceEqual(new[] { "game:block/stone/gravel/gravelstone/schist3" })
            && Without("game:block/stone/drystone/gypsum").SequenceEqual(new[] { "game:block/stone/drystone/gypsum*" })
            && Without("game:block/stone/polishedrock-old/tile/gneiss").Length == 2,
            "EA-0341: pictures taken away are found missing (a gravel alternate, a whole wildcard set, the tile's block and item)");

        // the recolour (StoneRecolour) reads its templates from folders of this game's: a renamed one would leave Earth's plain drawings
        var gone = StoneRecolour.TemplateDirs.Where(d => !search.GameFiles.Any(f => f.StartsWith("game:block/stone/" + d + "/granite", StringComparison.Ordinal))).ToArray();
        var undrawn = StoneRecolour.TemplateDirs.SelectMany(d => rocks.Select(r => d + "/" + r)).Where(p => !search.EarthFiles.Any(f => f.StartsWith("game:block/stone/" + p, StringComparison.Ordinal))).ToArray();
        t.Check(gone.Length == 0 && undrawn.Length == 0, $"EA-0341: every template folder of the stone recolour is in the game, and Earth has a drawing to put each result in ({StoneRecolour.TemplateDirs.Length} folders" +
            (gone.Length == 0 ? "" : "; not in the game: " + string.Join(", ", gone)) + (undrawn.Length == 0 ? ")" : "; no drawing: " + string.Join(", ", undrawn) + ")"));
    }

    /// <summary>The types Earth's rocks join, what each variant asks for, and the picture files there are.</summary>
    sealed class Search
    {
        static readonly JsonNodeOptions AnyCase = new() { PropertyNameCaseInsensitive = true };
        const int MostVariants = 2_000_000;

        public readonly HashSet<string> GameFiles, EarthFiles, Files;
        public readonly List<string> Types = new();
        public readonly HashSet<Missing> Asked = new();
        public int Variants;
        /// <summary>The game's own rocks, read before Earth's patches add Earth's.</summary>
        public readonly string[] VanillaRocks;
        readonly HashSet<string> rocks;
        readonly Dictionary<string, JsonNode> docs = new(StringComparer.Ordinal);

        public Search(string[] gameFolders, string earthAssets, string[] rocks)
        {
            this.rocks = rocks.ToHashSet();
            foreach (string folder in gameFolders) ReadDocs(folder, "game");
            foreach (string domain in new[] { "game", "earth" }) ReadDocs(Path.Combine(earthAssets, domain), domain);
            GameFiles = gameFolders.SelectMany(f => Pictures(f, "game")).ToHashSet();
            EarthFiles = new[] { "game", "earth" }.SelectMany(d => Pictures(Path.Combine(earthAssets, d), d)).ToHashSet();
            Files = GameFiles.Union(EarthFiles).ToHashSet();
            VanillaRocks = docs["game:worldproperties/block/rockwithdeposit.json"]["variants"].AsArray().Select(v => Text(v["code"])).ToArray();
            foreach (string file in Directory.GetFiles(Path.Combine(earthAssets, "earth", "patches"), "*.json")) Patch(Parse(file), Path.GetFileName(file));
            foreach (var (name, doc) in docs.OrderBy(d => d.Key, StringComparer.Ordinal))
                if (!name.Contains(":worldproperties/"))
                    foreach (var type in doc is JsonArray many ? many.ToArray() : new[] { doc })
                        if (type is JsonObject o && o["code"] != null) Ask(o, name[..name.IndexOf(':')], name.Contains(":itemtypes/") ? "item" : "block");
        }

        public List<Missing> Find(HashSet<string> files)
            => Asked.Where(a => !Has(files, a.Path)).OrderBy(a => a.Path, StringComparer.Ordinal).ThenBy(a => a.Type, StringComparer.Ordinal).ToList();

        /// <summary>Whether there is such a picture: by its full name, or with a * at the end one that starts so.</summary>
        public bool Has(HashSet<string> files, string path) => path.EndsWith('*') ? files.Any(f => f.StartsWith(path[..^1], StringComparison.Ordinal)) : files.Contains(path);

        static IEnumerable<string> Pictures(string folder, string domain)
        {
            string dir = Path.Combine(folder, "textures");
            return !Directory.Exists(dir) ? Array.Empty<string>() : Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories)
                .Select(f => domain + ":" + Path.ChangeExtension(Path.GetRelativePath(dir, f), null).Replace('\\', '/').ToLowerInvariant());
        }

        void ReadDocs(string folder, string domain)
        {
            foreach (string kind in new[] { "worldproperties", "blocktypes", "itemtypes" })
            {
                string dir = Path.Combine(folder, kind);
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
                    docs[domain + ":" + Path.GetRelativePath(folder, file).Replace('\\', '/').ToLowerInvariant()] = Parse(file);
            }
        }

        static JsonNode Parse(string file)
        {
            try { return Node(GameCodeChecks.Json5.Parse(File.ReadAllText(file))); }
            catch (Exception e) { throw new InvalidDataException(file + ": " + e.Message, e); }
        }

        /// <summary>The element as nodes one can change, names in any case; of a name written twice the last one counts.</summary>
        static JsonNode Node(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) return new JsonArray(e.EnumerateArray().Select(Node).ToArray());
            if (e.ValueKind != JsonValueKind.Object) return e.ValueKind == JsonValueKind.Null ? null : JsonValue.Create(e);
            var o = new JsonObject(AnyCase);
            foreach (var p in e.EnumerateObject()) o[p.Name] = Node(p.Value);
            return o;
        }

        // ------------------------------------------------------------ Earth's patches

        /// <summary>Earth's patches to block types, item types and property lists, as with no other mod installed.</summary>
        void Patch(JsonNode patches, string from)
        {
            foreach (var op in patches.AsArray().Select(p => p.AsObject()))
            {
                string file = Text(op["file"]).ToLowerInvariant();
                if (!file.EndsWith(".json", StringComparison.Ordinal)) file += ".json";
                if (!Regex.IsMatch(file, "^[a-z]+:(blocktypes|itemtypes|worldproperties)/")) continue;
                if (op["dependsOn"] is JsonArray needs && needs.Any(n => n["invert"] is not { } i || !i.GetValue<JsonElement>().GetBoolean())) continue;
                if (!docs.TryGetValue(file, out var at)) throw new InvalidDataException(from + ": patches " + file + ", which the game lacks");
                string[] path = Text(op["path"]).Trim('/').Split('/');
                foreach (string step in path[..^1])
                    at = (at is JsonArray list ? list[int.Parse(step)] : at[step]) ?? throw new InvalidDataException($"{from}: {file} has no {Text(op["path"])}");
                string last = path[^1], what = Text(op["op"]).ToLowerInvariant();
                var value = op["value"]?.DeepClone();
                switch (what, at)
                {
                    case ("add", JsonArray l) when last == "-": l.Add(value); break;
                    case ("add", JsonArray l): l.Insert(int.Parse(last), value); break;
                    case ("add" or "replace", JsonObject o): o[last] = value; break;
                    case ("replace", JsonArray l): l[int.Parse(last)] = value; break;
                    case ("remove", JsonObject o): o.Remove(last); break;
                    case ("remove", JsonArray l): l.RemoveAt(int.Parse(last)); break;
                    case ("addmerge", JsonObject o) when o[last] is not JsonObject && value is JsonArray more:
                        if (o[last] is JsonArray had) foreach (var v in more) had.Add(v?.DeepClone()); else o[last] = value;
                        break;
                    default: throw new InvalidDataException($"{from}: this check does not know the patch '{what}' at {Text(op["path"])}");
                }
            }
        }

        // ------------------------------------------------------------ variants, as ModRegistryObjectTypeLoader.GatherVariants

        void Ask(JsonObject type, string domain, string kind)
        {
            if (type["enabled"] is { } on && on.ToJsonString() is "false" or "0") return;
            string code = StripDomain(Text(type["code"]));
            var variants = new List<Dictionary<string, string>> { new() };
            var alone = new List<Dictionary<string, string>>();
            bool joins = false;
            var groups = new List<(string Code, List<string> States)>();
            foreach (var group in (type["variantgroups"] as JsonArray ?? new JsonArray()).Select(g => g.AsObject()))
            {
                string combine = Text(group["combine"])?.ToLowerInvariant() ?? "multiply", name = Text(group["code"]);
                var states = new List<string>();
                foreach (string list in new[] { Text(group["loadFromProperties"]) }.Concat((group["loadFromPropertiesCombine"] as JsonArray ?? new JsonArray()).Select(Text)).Where(x => x != null))
                {
                    var property = docs.GetValueOrDefault("game:worldproperties/" + StripDomain(list) + ".json") ?? throw new InvalidDataException(code + ": no worldproperties " + list);
                    name ??= Text(property["code"]);
                    states.AddRange(property["variants"].AsArray().Select(v => StripDomain(Text(v["code"]))));
                }
                if (group["states"] is JsonArray own) states.AddRange(own.Select(Text));
                bool hasRocks = states.Any(rocks.Contains);
                joins |= hasRocks;
                if (combine == "add") alone.AddRange(states.Select(s => new Dictionary<string, string> { [name] = s }));
                else if (combine is "multiply" or "multiplicative")
                {
                    int same = groups.FindIndex(g => g.Code == name);
                    if (same >= 0) groups[same].States.AddRange(states); else groups.Add((name, states));
                }
                else if (hasRocks || joins) throw new InvalidDataException(code + ": this check does not know the combination " + combine);
            }
            if (!joins) return;
            foreach (var (name, states) in groups)
            {
                variants = variants.SelectMany(v => states.Distinct().Select(s => new Dictionary<string, string>(v) { [name] = s })).ToList();
                if (variants.Count > MostVariants) throw new InvalidDataException(code + ": too many variants");
            }
            Regex[] Patterns(string list) => (type[list] as JsonArray)?.Select(x => GameCodeChecks.GameAssets.Wildcard(StripDomain(Text(x)))).ToArray();
            var keep = Patterns("allowedVariants");
            var drop = Patterns("skipVariants");
            int before = Variants;
            foreach (var v in variants.Concat(alone))
            {
                string rock = v.Values.FirstOrDefault(rocks.Contains);
                if (rock == null) continue;
                string full = code + string.Concat(v.Values.Select(s => "-" + s));
                if (drop != null && drop.Any(p => p.IsMatch(full)) || keep != null && !keep.Any(p => p.IsMatch(full))) continue;
                Variants++;
                foreach (var property in type) Collect(property.Key, property.Value, false);

                void Collect(string key, JsonNode node, bool inTextures)
                {
                    if (key.EndsWith("byType", StringComparison.OrdinalIgnoreCase) && node is JsonObject byType)
                    {
                        // (the first pattern that matches; what it gives is merged with the plain property, so both are read)
                        key = key[..^"byType".Length];
                        node = byType.FirstOrDefault(p => GameCodeChecks.GameAssets.Wildcard(StripDomain(p.Key)).IsMatch(full)).Value;
                    }
                    inTextures |= key.Contains("texture", StringComparison.OrdinalIgnoreCase);
                    if (node is JsonObject o) foreach (var p in o) Collect(p.Key, p.Value, inTextures);
                    else if (node is JsonArray l) foreach (var x in l) Collect(key, x, inTextures);
                    else if (inTextures && Text(node) is { } path && path.Contains('/'))
                    {
                        foreach (var (name, state) in v) path = path.Replace("{" + name + "}", state);
                        path = path.ToLowerInvariant();
                        if (Regex.IsMatch(path, "(^|[^a-z])" + rock + "($|[^a-z])")) Asked.Add(new Missing(path.Contains(':') ? path : domain + ":" + path, rock, kind + " " + code));
                    }
                }
            }
            if (Variants > before) Types.Add(kind + " " + code);
        }

        static string Text(JsonNode n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        static string StripDomain(string code) => code?[(code.IndexOf(':') + 1)..];
    }
}
