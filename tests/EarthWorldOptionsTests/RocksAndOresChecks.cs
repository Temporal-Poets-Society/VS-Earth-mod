using System.Text.Json;
using EarthMap;
using Newtonsoft.Json;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>(EA-0417, decision 0128) "Rocks and ores": each choice makes the world its pair of old keys made, the old keys of a
/// server's config still decide, and their one pair without effect is told.</summary>
static class RocksAndOresChecks
{
    const string New = WorldOptions.RocksAndOresKey, Rocks = WorldOptions.RocksKey, Ores = WorldOptions.OreDepositsKey, Earliest = WorldOptions.OresKey;

    static readonly (string Value, string Rocks, string Ores)[] Pairs =
    {
        ("vanilla", "vanilla", "realbauxite"), ("regional", "regional", "realbauxite"), ("regional-real", "regional", "real"),
        ("groundcolumns", "groundcolumns", "realbauxite"), ("groundcolumns-real", "groundcolumns", "real"),
    };

    public static void Run(string root, Action<bool, string> check)
    {
        string shipped = File.ReadAllText(Path.Combine(root, "assets/earth/config/ore-settings.json"));
        static TreeAttribute Tab(params (string Key, string Value)[] keys)
        {
            var t = new TreeAttribute();
            foreach (var (key, value) in keys) t.SetString(key, value);
            return t;
        }
        EarthParams Params(ITreeAttribute wc, EarthMapConfig cfg = null) => ParamsBuilderChecks.NewParams(wc, cfg ?? new EarthMapConfig(), realOreSettings: shipped);
        string World(ITreeAttribute wc, EarthMapConfig cfg = null)
        {
            using var s = new MemoryStream();
            Serializer.Serialize(s, Params(wc, cfg));
            return Convert.ToHexString(s.ToArray());
        }
        void Same(string what, TreeAttribute wc, TreeAttribute as_, EarthMapConfig cfg = null) => check(World(wc, cfg) == World(as_, cfg), "Rocks and ores: " + what);

        // the five choices, and the old keys as before beside the new one's default
        foreach (var (value, rocks, ores) in Pairs)
        {
            var old = Tab((Rocks, rocks), (Ores, ores));
            Same(value + " makes the world of " + rocks + " + " + ores, Tab((New, value)), old);
            Same(value + " in capitals and spaces is read", Tab((New, " " + value.ToUpperInvariant() + " ")), old);
        }
        check(Pairs.Select(p => World(Tab((New, p.Value)))).Distinct().Count() == Pairs.Length, "Rocks and ores: five choices, five worlds");
        foreach (string rocks in new[] { "vanilla", "regional", "groundcolumns", "bad" })
            foreach (string ores in new[] { "realbauxite", "vanilla", "real", "maps" })
                Same("the old " + rocks + " + " + ores + " decides beside the new default", Tab((New, "vanilla"), (Rocks, rocks), (Ores, ores)), Tab((Rocks, rocks), (Ores, ores)));
        foreach (string earliest in new[] { "vanilla", "regional", "groundcolumns" })
            Same("the earliest key's " + earliest + " decides beside the new default", Tab((New, "vanilla"), (Earliest, earliest)), Tab((Earliest, earliest)));

        // the new key over contradicting old ones
        foreach (var (value, rocks, ores) in Pairs.Skip(1))
            Same(value + " wins over the old keys", Tab((New, value), (Rocks, "vanilla"), (Ores, "vanilla"), (Earliest, "vanilla")), Tab((Rocks, rocks), (Ores, ores)));

        // unknown values and missing keys; earth.json decides only where no key names a rock
        var regionalOff = new EarthMapConfig { RegionalGeology = false };
        Same("an unknown value is the default", Tab((New, "bad")), Tab((New, "vanilla")));
        Same("an unknown value leaves the old keys", Tab((New, "bad"), (Rocks, "regional"), (Ores, "real")), Tab((New, "regional-real")));
        Same("the old ores key alone keeps the new key's vanilla rock", Tab((New, "vanilla"), (Ores, "vanilla")), Tab((New, "vanilla")));
        Same("no key: earth.json's regional rock", Tab(), Tab((New, "regional")));
        Same("no key: earth.json's vanilla rock", Tab(), Tab((New, "vanilla")), regionalOff);
        check(WorldOptions.RocksAndOres(null) == ("", "") && WorldOptions.RocksAndOres(Tab()) == ("", ""), "Rocks and ores: no key names nothing");

        // as the game makes a new world (SaveGame.SetNewWorldConfig): every declared default, the play style's, then the server's
        // keys, of which it takes declared ones alone
        var declared = JsonConvert.DeserializeObject<ModWorldConfiguration>(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        foreach (var style in declared.PlayStyles)
        {
            TreeAttribute Made(params (string Key, string Value)[] server)
            {
                var t = new TreeAttribute();
                foreach (var a in declared.WorldConfigAttributes.Where(a => a.Code is New or Rocks or Ores or Earliest))
                {
                    string value = server.FirstOrDefault(s => s.Key == a.Code).Value;
                    t.SetString(a.Code, value ?? (style.WorldConfig[a.Code].Exists ? style.WorldConfig[a.Code].AsString() : a.Default));
                }
                return t;
            }
            Same(style.Code + " makes vanilla rock and the game's ores", Made(), Tab((New, "vanilla")));
            foreach (var (value, rocks, ores) in Pairs)
            {
                Same(style.Code + " with the server's " + value, Made((New, value)), Tab((New, value)));
                Same(style.Code + " with the server's old " + rocks + " + " + ores, Made((Rocks, rocks), (Ores, ores)), Tab((New, value)));
            }
            Same(style.Code + " with the server's old rock alone", Made((Rocks, "regional")), Tab((New, "regional")));
            Same(style.Code + " with the server's old vanilla bauxite", Made((Rocks, "regional"), (Ores, "vanilla")), Tab((Rocks, "regional"), (Ores, "vanilla")));
            check(Notice(Made((Ores, "real"))) != null, "Rocks and ores: " + style.Code + " with the server's old real ores alone is told");
        }

        // the notice, and the builder's line in the log
        string Notice(ITreeAttribute wc, EarthMapConfig cfg = null) => EarthWorldOptions.RealOresNotice(wc, Params(wc, cfg).RegionalGeology);
        var impossible = Tab((New, "vanilla"), (Rocks, "vanilla"), (Ores, "real"));
        string told = Notice(impossible);
        check(told != null && told.Contains("earthRocksAndOres \"regional-real\" or \"groundcolumns-real\"") && told.Contains("has the game's ores"), "Rocks and ores: real ores on vanilla rock are told what they got and what to choose");
        foreach (var (value, rocks, ores) in Pairs)
            check(Notice(Tab((New, value))) == null && Notice(Tab((Rocks, rocks), (Ores, ores))) == null, "Rocks and ores: " + value + " has nothing to tell");
        check(Notice(Tab()) == null && Notice(Tab((Rocks, "vanilla"), (Ores, "vanilla"))) == null, "Rocks and ores: nothing to tell without real ores");
        check(Notice(Tab((Ores, "real"))) == null && Notice(Tab((Ores, "real")), regionalOff) != null, "Rocks and ores: the notice goes by the rock the world got, also from earth.json");
        foreach (var (wc, lines) in new[] { (impossible, 1), (Tab((New, "regional-real")), 0), (Tab((New, "vanilla")), 0) })
        {
            var (logger, log) = TestLog.Create();
            ParamsBuilderChecks.NewParams(wc, new EarthMapConfig(), log: logger, realOreSettings: shipped);
            check(log.Lines.Count(l => l.Text.Contains("the real distribution of ores needs")) == lines, "Rocks and ores: the log warns of real ores on vanilla rock alone");
        }

        // the screen: the five values in order, short names, Ground depth next
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        using var lang = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/game/lang/worldconfig-en.json")));
        string Text(string key) => lang.RootElement.TryGetProperty(key, out var v) ? v.GetString() : "";
        var shown = doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray()
            .Where(a => !(a.TryGetProperty("onCustomizeScreen", out var on) && !on.GetBoolean())).ToList();
        int at = shown.FindIndex(a => a.GetProperty("code").GetString() == New);
        check(at >= 0 && shown[at + 1].GetProperty("code").GetString() == WorldOptions.GroundDepthKey, "Rocks and ores is on the Earth tab, Ground depth right below it");
        foreach (string list in new[] { "values", "names" })
            check(shown[at].GetProperty(list).EnumerateArray().Select(v => v.GetString()).SequenceEqual(Pairs.Select(p => p.Value)), "Rocks and ores: the five choices in the dropdown's " + list);
        check(shown[at].GetProperty("default").GetString() == "vanilla", "Rocks and ores defaults to vanilla");
        check(Text("worldattribute-" + New) == "Rocks and ores" && Text("worldattribute-" + New + "-desc").Length > 0, "Rocks and ores has its name and a description");
        foreach (var (value, _, _) in Pairs)
            check(Text("worldconfig-" + New + "-" + value) is { Length: > 0 and <= 55 }, "Rocks and ores: the name of " + value + " fits the dropdown");
        Console.WriteLine("  Rocks and ores: five choices equal their old pairs byte for byte; the old keys still decide beside the new default");
    }
}
