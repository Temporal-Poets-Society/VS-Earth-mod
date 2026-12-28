using System.Text.Json;
using System.Text.RegularExpressions;
using EarthMap.Tests;

/// <summary>
/// (EA-0343) Game 1.23 has each loose ore twice, free and under snow, and turns one into the other by the block's cover. One without its snow
/// form stays a bare spot in the snow. Checked for the ores Earth adds to the game's and for its own (blocktypes/stone/looseores.json): both
/// forms are there, none is there twice, and what they look like and drop is there.
/// </summary>
static class LooseOreChecks
{
    static readonly JsonDocumentOptions Loose = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static void Run(string root, string assets, TestChecks t)
    {
        string earth = Path.Combine(root, "assets", "earth"), game = Path.Combine(assets, "survival");
        var added = Directory.GetFiles(Path.Combine(earth, "patches"), "*.json").SelectMany(f => JsonDocument.Parse(File.ReadAllText(f), Loose).RootElement.EnumerateArray().ToArray())
            .Where(p => p.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String).Select(p => p.GetProperty("value").GetString()).Where(IsLoose).ToList();
        var own = Codes(File.ReadAllText(Path.Combine(earth, "blocktypes", "stone", "looseores.json")));
        // the game's file has unquoted names; its codes are the only quoted words that begin so
        string gameFile = File.ReadAllText(Path.Combine(game, "blocktypes", "stone", "looseores.json"));
        var patterns = Regex.Matches(gameFile[gameFile.IndexOf("allowedVariants", StringComparison.Ordinal)..gameFile.IndexOf("drawtypeByType", StringComparison.Ordinal)], "\"(@?looseores-[^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToList();
        bool Games(string code) => patterns.Any(p => Regex.IsMatch(code, "^" + (p[0] == '@' ? p[1..] : Regex.Escape(p).Replace("\\*", ".*")) + "$"));

        foreach (var (whose, codes, least) in new[] { ("the game's", added, 170), ("its own", own, 16) })
        {
            var alone = Alone(codes);
            t.Check(codes.Count >= least && alone.Count == 0, $"EA-0343: each loose ore Earth adds to {whose} is there free and under snow ({codes.Count} blocks; alone: {string.Join(", ", alone.Take(5))})");
        }
        var twice = added.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key).Concat(added.Where(Games)).ToList();
        t.Check(patterns.Count > 30 && Games("looseores-alum-shale-snow") && Games("looseores-olivine-peridotite-free") && twice.Count == 0,
            $"EA-0343: no loose ore is added twice, or beside the game's own ({string.Join(", ", twice.Take(5))})");

        // a rock's picture is the game's or Earth's; the ore's picture and what it drops go by the ore alone, so an ore the game has loose has both
        bool Picture(string rock) => File.Exists(Path.Combine(game, "textures", "block", "stone", "rock", rock + "1.png"))
            || File.Exists(Path.Combine(root, "assets", "game", "textures", "block", "stone", "rock", rock + "1.png"));
        var strange = added.Where(c => !Picture(c.Split('-')[2]) || !patterns.Any(p => p.TrimStart('@').Split('-')[1] == c.Split('-')[1])).ToList();
        string drops = File.ReadAllText(Path.Combine(earth, "itemtypes", "resource", "ore-ungraded.json"));
        strange.AddRange(own.Where(c => !Picture(c.Split('-')[2]) || !File.Exists(Path.Combine(earth, "textures", "block", "stone", "ore", c.Split('-')[1] + "1.png"))
            || !drops.Contains("\"" + c.Split('-')[1] + "\"", StringComparison.Ordinal)));
        t.Check(strange.Count == 0, $"EA-0343: the pictures and drops of Earth's loose ores exist ({string.Join(", ", strange.Take(5))})");
        t.Check(Alone(new() { "looseores-galena-gneiss-free", "looseores-galena-schist-free", "looseores-galena-schist-snow" }).SequenceEqual(new[] { "looseores-galena-gneiss-free" })
            && !Picture("nosuchrock"), "EA-0343: a missing snow form and a missing picture are found (planted)");
    }

    static bool IsLoose(string code) => code.StartsWith("looseores-", StringComparison.Ordinal);
    static List<string> Codes(string file) => JsonDocument.Parse(file, Loose).RootElement.GetProperty("allowedVariants").EnumerateArray().Select(v => v.GetString()).ToList();
    /// <summary>Those without their other form.</summary>
    static List<string> Alone(List<string> codes)
        => codes.Where(c => !codes.Contains(c.EndsWith("-free", StringComparison.Ordinal) ? c[..^5] + "-snow" : c.Replace("-snow", "-free"))).Order(StringComparer.Ordinal).ToList();
}
