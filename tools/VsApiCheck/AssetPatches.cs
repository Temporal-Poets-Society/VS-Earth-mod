using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VsApiCheck
{
    public sealed class AssetPatchResult
    {
        public string At { get; set; }
        public string Op { get; set; }
        public string File { get; set; }
        public string Path { get; set; }
        public string FromPath { get; set; }
        /// <summary>Null when the op applies to this game's asset, else what is wrong; "skipped: ..." when it waits on another
        /// mod or is disabled.</summary>
        public string Problem { get; set; }
    }

    /// <summary>
    /// Earth's JSON patches of the game's assets (assets/*/patches/*.json) replayed on this game's asset files (review 11):
    /// each op in order (files by path, ops in file order, as one mod's patches load), on an in-memory copy of each asset
    /// that earlier ops have already changed. Only add is replayed; the other kinds vanilla knows (ModJsonPatchLoader,
    /// EnumJsonPatchOp) are reported as unverified, and an unknown kind fails (second review, new finding 4). Vanilla's game
    /// domain is assets/game, assets/survival and assets/creative together; a path with * matches every file there.
    /// Ops that depend on another mod, or are disabled, are skipped.
    /// </summary>
    public static class AssetPatches
    {
        static readonly JsonLoadSettings Lenient = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore, DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace };
        static readonly HashSet<string> Kinds = new HashSet<string> { "add", "addeach", "addmerge", "remove", "replace", "copy", "move" };

        /// <summary>The start of a problem for an op of a kind vanilla knows but this check does not replay (second review,
        /// new finding 4): only add is replayed as vanilla (Tavis.JsonPatch) applies it; vanilla's addmerge creates a missing
        /// key, its copy and move merge into an existing object and insert before they remove, which a replay here would get
        /// different. Such an op is reported, not passed. All of Earth's ops are add today.</summary>
        public const string Unverified = "unverified:";

        public static List<AssetPatchResult> Check(string earthRoot, string game)
        {
            var results = new List<AssetPatchResult>();
            var docs = new Dictionary<string, JToken>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(Path.Combine(earthRoot, "assets"), "*.json", SearchOption.AllDirectories)
                .Where(f => f.Replace('\\', '/').Contains("/patches/")).OrderBy(f => f.Replace('\\', '/'), StringComparer.Ordinal))
            {
                string rel = Path.GetRelativePath(earthRoot, file).Replace('\\', '/');
                JToken patches;
                try { patches = Read(file); }
                catch (Exception e) { results.Add(new AssetPatchResult { At = rel, Problem = "unreadable: " + e.Message }); continue; }
                int i = 0;
                foreach (var p in patches is JArray a ? a.Children().ToList() : new List<JToken> { patches })
                {
                    i++;
                    var r = new AssetPatchResult
                    {
                        At = rel + " #" + i, Op = ((string)p["op"])?.ToLowerInvariant(), File = (string)p["file"], Path = (string)p["path"], FromPath = (string)p["fromPath"],
                    };
                    results.Add(r);
                    if (p["enabled"] is JValue en && en.Type == JTokenType.Boolean && !(bool)en) { r.Problem = "skipped: disabled"; continue; }
                    var depends = p["dependsOn"] as JArray;
                    var others = depends?.Select(d => (string)d["modid"]).Where(m => m != null && m != "game" && m != "survival" && m != "creative").ToList();
                    if (others != null && others.Count > 0 && depends.All(d => d["invert"]?.Value<bool>() != true))
                    { r.Problem = "skipped: depends on " + string.Join(", ", others); continue; }
                    if (r.Op == null || !Kinds.Contains(r.Op)) { r.Problem = "unknown op kind '" + r.Op + "' (vanilla knows " + string.Join(", ", Kinds) + ")"; continue; }
                    if (r.Op != "add") { r.Problem = Unverified + " op kind '" + r.Op + "' is not replayed by this check (only add is); check it on the game"; continue; }
                    if (r.File == null || !r.File.StartsWith("game:", StringComparison.Ordinal)) { r.Problem = r.File == null ? "no file" : "skipped: not a game asset"; continue; }
                    var targets = Resolve(game, r.File.Substring(5)).ToList();
                    if (targets.Count == 0) { r.Problem = "the file is not in this game"; continue; }
                    var problems = new List<string>();
                    foreach (string target in targets)
                    {
                        if (!docs.TryGetValue(target, out var doc))
                        {
                            try { doc = Read(target); } catch (Exception e) { problems.Add(Path.GetFileName(target) + " unreadable: " + e.Message); continue; }
                            docs[target] = doc;
                        }
                        string why = Apply(ref doc, r.Op, r.Path, r.FromPath, p["value"]);
                        docs[target] = doc;
                        if (why != null) problems.Add((targets.Count > 1 ? Path.GetFileName(target) + ": " : "") + why);
                    }
                    if (problems.Count > 0) r.Problem = string.Join("; ", problems.Take(3)) + (problems.Count > 3 ? $" (and {problems.Count - 3} files more)" : "");
                }
            }
            return results;
        }

        static JToken Read(string path)
        {
            using var reader = new JsonTextReader(new StreamReader(path));
            return JToken.ReadFrom(reader, Lenient);
        }

        /// <summary>The game's files for a patch's path (a * matches every file in that folder).</summary>
        static IEnumerable<string> Resolve(string game, string path)
        {
            foreach (string domain in new[] { "game", "survival", "creative" })
            {
                string full = Path.Combine(game, "assets", domain, path.Replace('/', Path.DirectorySeparatorChar));
                if (path.Contains('*'))
                {
                    string dir = Path.GetDirectoryName(full);
                    if (Directory.Exists(dir))
                        foreach (string f in Directory.GetFiles(dir, Path.GetFileName(full), SearchOption.AllDirectories)) yield return f;
                }
                else if (File.Exists(full)) yield return full;
            }
        }

        static List<string> Tokens(string path) => path.Split('/').Skip(1).Select(t => t.Replace("~1", "/").Replace("~0", "~")).ToList();

        /// <summary>The token at a path, or why not (RFC 6902 pointers, as vanilla's JsonPatch).</summary>
        static JToken At(JToken doc, List<string> tokens, int count, out string why)
        {
            why = null;
            JToken at = doc;
            for (int i = 0; i < count; i++)
            {
                string t = tokens[i];
                switch (at)
                {
                    case JObject o: at = o[t]; break;
                    case JArray a:
                        if (!int.TryParse(t, out int index) || index < 0 || index >= a.Count) { why = $"no element {t} at /{string.Join("/", tokens.Take(i))} (the array has {a.Count})"; return null; }
                        at = a[index]; break;
                    default: why = $"/{string.Join("/", tokens.Take(i))} is not an object or array"; return null;
                }
                if (at == null) { why = $"no /{string.Join("/", tokens.Take(i + 1))}"; return null; }
            }
            return at;
        }

        /// <summary>Applies an add to the document; null when it applies, else why not (the document unchanged then).</summary>
        static string Apply(ref JToken doc, string op, string path, string fromPath, JToken value)
        {
            if (path == null) return "no path";
            if (op != "add") return Unverified + " op kind " + op + " is not replayed";
            if (value == null) return "add without a value";
            return Insert(doc, Tokens(path), value.DeepClone(), false, path);
        }

        /// <summary>RFC 6902 add (and vanilla's addeach): into an object by key (replacing), into an array at an index or
        /// at its end ("-").</summary>
        static string Insert(JToken doc, List<string> tokens, JToken value, bool each, string path)
        {
            if (tokens.Count == 0) return "path " + path + ": cannot add at the root";
            var parent = At(doc, tokens, tokens.Count - 1, out string why);
            if (parent == null) return "path " + path + ": " + why;
            string last = tokens[^1];
            var items = each ? ((JArray)value).ToList() : new List<JToken> { value };
            switch (parent)
            {
                case JArray a:
                {
                    int index;
                    if (last == "-") index = a.Count;
                    else if (!int.TryParse(last, out index) || index < 0 || index > a.Count) return $"path {path}: index {last} beyond the array ({a.Count})";
                    foreach (var x in items) a.Insert(index++, x);
                    return null;
                }
                case JObject o:
                    if (each) return "path " + path + ": addeach into an object";
                    o[last] = value;
                    return null;
            }
            return "path " + path + ": the parent is not an object or array";
        }
    }
}
