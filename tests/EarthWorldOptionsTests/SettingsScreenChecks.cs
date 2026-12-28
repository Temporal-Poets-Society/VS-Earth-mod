using System.Text.Json;
using EarthMap;
using Newtonsoft.Json;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>
/// (SU-0025, EA-0488, decision 0161) The settings screen: its tabs and rows; each choice that stands for older keys makes the world they
/// made, byte for byte, at every Earth size; a play style, a size chosen by hand and a server's older configuration make the worlds they should.
/// Every configuration is made as the game makes it (SaveGame.SetNewWorldConfig): all declared defaults, the play style's values, then
/// the ones set, of which an undeclared one is dropped. tests/fixtures/worldconfig-before-su-0025.json is the file as it was before.
/// </summary>
static class SettingsScreenChecks
{
    static readonly (string Tab, string Title, string[] Rows)[] Tabs =
    {
        ("earth", "Earth", new[] { "earthWorld", "earthWorldSize", "earthSpawn", "earthWorldHeightFit", "earthHeightCurve", "earthWeather", "earthWindmillWind", "earthGlo90Download", "earthSpawnCoordinates" }),
        ("earthnature", "Earth: nature", new[] { "earthNatureAll", "earthNature", "earthAnimalRanges", "earthIncludeExtinctAnimals", "earthChickensEverywhere", "earthSoil", "earthForestPattern", "earthRiverMeadows",
            "earthMeadowFill", "earthMeadowRange", "earthRoadMeadows", "earthForestFires", "earthBranchHeight" }),
        ("earthland", "Earth: land and water", new[] { "earthRocksAndOres", "earthGroundDepth", "earthRockFloor", "earthVerticalBudget", "earthRiverWidthFit", "earthStreamsFit", "earthRapids", "earthMountainSprings", "earthSurfacePonds", "earthCanals" }),
        ("earthroads", "Earth: roads", new[] { "earthRoadsAll" }),
    };

    public static void Run(string root, Action<bool, string> check)
    {
        ModWorldConfiguration Read(string file) => JsonConvert.DeserializeObject<ModWorldConfiguration>(File.ReadAllText(Path.Combine(root, file)));
        var now = Read("worldconfig.json");
        var before = Read("tests/fixtures/worldconfig-before-su-0025.json");
        using var lang = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets/game/lang/worldconfig-en.json")));
        string Text(string key) => lang.RootElement.TryGetProperty(key, out var v) ? v.GetString() : null;

        // ---- the screen: a tab stands where its first row does, and lists its rows in their order
        var shown = now.WorldConfigAttributes.Where(a => a.OnCustomizeScreen).ToList();
        check(shown.Select(a => a.Category).Distinct().SequenceEqual(Tabs.Select(t => t.Tab)), "SU-0025: Earth's tabs in their order");
        foreach (var (tab, title, rows) in Tabs)
        {
            var codes = shown.Where(a => a.Category == tab).Select(a => a.Code).ToList();
            check(codes.SequenceEqual(rows), "SU-0025: the rows of " + title + ": " + string.Join(", ", codes));
            check(Text("worldconfig-category-" + tab) == title, "SU-0025: the tab " + tab + " is called " + title);
        }
        foreach (var a in shown)
        {
            string name = Text("worldattribute-" + a.Code), help = Text("worldattribute-" + a.Code + "-desc");
            check(name is { Length: > 0 and <= 42 } && help is { Length: > 0 and <= 480 } && !help.Contains("Used by the Earth play style"), "SU-0025: " + a.Code + " has a short name and help");
            if (a.DataType == EnumDataType.IntRange) check(Text("worldattribute-" + a.Code + "-unit")?.Contains("{0}") == true, "SU-0025: " + a.Code + "'s slider shows its unit");
        }
        check(now.WorldConfigAttributes.Select(a => a.Code).Distinct().Count() == now.WorldConfigAttributes.Length, "SU-0025: every setting is declared once");
        check(before.WorldConfigAttributes.All(a => now.WorldConfigAttributes.Any(b => b.Code == a.Code && b.DataType == a.DataType)), "SU-0025: every older setting is still declared, as the kind it was");

        // ---- a new world's configuration, as the game makes it
        static void Put(TreeAttribute t, WorldConfigurationAttribute a, object value)
        {
            string text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            switch (a.DataType)
            {
                case EnumDataType.Bool: t.SetBool(a.Code, bool.TryParse(text, out bool b) && b); break;
                case EnumDataType.IntRange: case EnumDataType.IntInput: t.SetInt(a.Code, int.Parse(text)); break;
                default: t.SetString(a.Code, text); break;
            }
        }
        TreeAttribute Made(ModWorldConfiguration file, string style, params (string Key, object Value)[] set)
        {
            var t = new TreeAttribute();
            var values = style == null ? null : file.PlayStyles.Single(p => p.Code == style).WorldConfig;
            foreach (var a in file.WorldConfigAttributes)
            {
                object value = set.LastOrDefault(s => s.Key == a.Code).Value;
                Put(t, a, value ?? (values?[a.Code].Exists == true ? values[a.Code].Token.ToString() : a.Default));
            }
            foreach (var (key, _) in set) check(file.WorldConfigAttributes.Any(a => a.Code == key), "SU-0025: " + key + " is declared, or the game drops it");
            return t;
        }
        string World(TreeAttribute wc)
        {
            using var s = new MemoryStream();
            Serializer.Serialize(s, ParamsBuilderChecks.FromMenu(wc));
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s.ToArray()));
        }
        int compared = 0;
        void Same(string what, TreeAttribute a, TreeAttribute b) { compared++; check(World(a) == World(b), "SU-0025: " + what); }
        void Differ(string what, TreeAttribute a, TreeAttribute b) { compared++; check(World(a) != World(b), "SU-0025: " + what); }
        static (string, object)[] With((string, object)[] a, params (string, object)[] b) => a.Concat(b).ToArray();

        // ---- every play style as before; an older style's whole list, as a server may hold it, still makes its world
        foreach (var style in before.PlayStyles)
        {
            Same(style.Code + " makes the world it made before", Made(now, style.Code), Made(before, style.Code));
            var listed = style.WorldConfig.Token.ToObject<Dictionary<string, object>>().Where(k => k.Key.StartsWith("earth", StringComparison.Ordinal)).Select(k => (k.Key, k.Value)).ToArray();
            Same(style.Code + "'s older list in a server's configuration makes its world", Made(now, "earth", listed), Made(before, "earth", listed));
        }

        // ---- a size chosen by hand is the size's play style, from any other style and under the box (EA-0488); 1:5 has 1:10's height and mountains
        foreach (string size in new[] { "200", "100", "50", "25", "10" })
        {
            string style = size == "100" ? "earth" : "earth-" + size;
            foreach (string from in new[] { "earth", "earth-10", null })
                Same("1:" + size + " chosen by hand from " + (from ?? "another play style") + " is the play style of 1:" + size, Made(now, from, ("earthWorldSize", size)), Made(now, style));
        }
        var five = ParamsBuilderChecks.FromMenu(Made(now, null, ("earthWorldSize", "5")));
        check(five.MapHeight == 1024 && five.LinearLand && five.RiverWidthMultiplier == 0, "EA-0488: 1:5 is 1,024 high, in real proportions, with 1:10's rivers (" + five.MapHeight + ", " + five.LinearLand + ", " + five.RiverWidthMultiplier + ")");

        // ---- each choice against the older keys it stands for, at every size; compared in the file as it was before
        foreach (var style in before.PlayStyles)
        {
            string s = style.Code, size = style.WorldConfig["earthWorldSize"].AsString();
            bool fine = size is "25" or "10";
            int fits = style.WorldConfig["earthRiverWidth"].AsInt(), streams = style.WorldConfig["earthSmallestStream"].AsInt();
            void Is(string key, object value, params (string, object)[] older)
                => Same(s + ": " + key + " = " + value + " is " + string.Join(", ", older.Select(o => o.Item1 + " " + o.Item2)), Made(now, s, (key, value)), Made(before, s, older));
            foreach (int height in new[] { 256, 384, 512, 640, 768, 896, 1024 }) Is("earthWorldHeightFit", height.ToString(), ("earthWorldHeight", height));
            foreach (string curve in new[] { "log1000", "log2000", "log500", "log250", "linear" }) Is("earthHeightCurve", curve, ("earthHeightCurve", curve));
            foreach (int share in new[] { 50, 75, 125, 150 }) if (fits * share % 100 == 0 && fits * share / 100 is >= 50 and <= 1000) Is("earthRiverWidthFit", share, ("earthRiverWidth", fits * share / 100));
            Is("earthStreamsFit", "more", ("earthSmallestStream", fine ? 1 : Math.Max(20, streams / 2)));
            Is("earthStreamsFit", "fewer", ("earthSmallestStream", fine ? 5 : Math.Min(100, streams * 2)));
            Is("earthStreamsFit", "none", ("earthSmallestStream", 100));
            Is("earthRapids", false, ("earthRiverRapids", "off"));
            Is("earthRoadsAll", "half", ("earthRoadDensity", 50));
            Is("earthRoadsAll", "few", ("earthRoadDensity", 25));
            Is("earthRoadsAll", "none", ("earthRoads", false));
            // nature: the one choice, then a mix below it
            var climate = new (string, object)[] { ("earthNature", "vanilla"), ("earthAnimalRanges", "vanilla"), ("earthBiomes", "vanilla"), ("earthVesselSeeds", "vanilla") };
            Is("earthNatureAll", "climate", climate);
            void Mix((string, object)[] set, params (string, object)[] older)
                => Same(s + ": " + string.Join(", ", set.Select(o => o.Item1 + " " + o.Item2)), Made(now, s, set), Made(before, s, older));
            var anywhere = new (string, object)[] { ("earthNatureAll", "climate") };
            Mix(With(anywhere, ("earthNature", "1318")), ("earthAnimalRanges", "vanilla"), ("earthBiomes", "vanilla"));
            Mix(With(anywhere, ("earthAnimalRanges", "1318")), ("earthNature", "vanilla"), ("earthBiomes", "vanilla"), ("earthVesselSeeds", "vanilla"));
            Mix(With(anywhere, ("earthForestPattern", "nature")), ("earthNature", "vanilla"), ("earthAnimalRanges", "vanilla"), ("earthVesselSeeds", "vanilla"));
            Mix(With(anywhere, ("earthForestPattern", "vanilla")), climate);
            Mix(With(anywhere, ("earthNature", "vanilla"), ("earthAnimalRanges", "vanilla")), climate);
            Mix(new (string, object)[] { ("earthNature", "vanilla") }, ("earthNature", "vanilla"));
            Mix(new (string, object)[] { ("earthAnimalRanges", "vanilla") }, ("earthAnimalRanges", "vanilla"));
            Mix(new (string, object)[] { ("earthForestPattern", "vanilla") }, ("earthForestPattern", "vanilla"));
            Mix(new (string, object)[] { ("earthNature", "1318"), ("earthAnimalRanges", "1318"), ("earthForestPattern", "nature") });

            // ---- the older keys of a server's configuration decide beside the new defaults; a new choice wins over them
            void Older(params (string, object)[] older) => Same(s + ": a server's " + string.Join(", ", older.Select(o => o.Item1 + " " + o.Item2)), Made(now, s, older), Made(before, s, older));
            Older(("earthWorldHeight", 640)); Older(("earthWorldHeight", 0)); Older(("earthRiverWidth", 250)); Older(("earthSmallestStream", 30)); Older(("earthRiverRapids", "off"));
            Older(("earthRoads", false)); Older(("earthRoadDensity", 75)); Older(("earthBiomes", "vanilla")); Older(("earthVesselSeeds", "vanilla")); Older(climate);
            Same(s + ": a chosen height wins over an older one", Made(now, s, ("earthWorldHeightFit", "768"), ("earthWorldHeight", 640)), Made(before, s, ("earthWorldHeight", 768)));
            Same(s + ": no roads wins over an older density", Made(now, s, ("earthRoadsAll", "none"), ("earthRoadDensity", 75)), Made(before, s, ("earthRoads", false)));
            Same(s + ": a chosen width wins over an older one", Made(now, s, ("earthRiverWidthFit", 50), ("earthRiverWidth", 1000)), Made(now, s, ("earthRiverWidthFit", 50)));
            Same(s + ": chosen streams win over an older smallest one", Made(now, s, ("earthStreamsFit", "none"), ("earthSmallestStream", 20)), Made(now, s, ("earthStreamsFit", "none")));
            Differ(s + ": three times as wide is another world", Made(now, s, ("earthRiverWidthFit", 300)), Made(now, s));
        }

        // ---- what other mods read of the choice (TR-0038): the world's own params, not the key
        var p = ParamsBuilderChecks.FromMenu(Made(now, "earth"));
        var c = ParamsBuilderChecks.FromMenu(Made(now, "earth", ("earthNatureAll", "climate")));
        check(p.RegionalTrees && !c.RegionalTrees && c.PlacementRules == 0 && !c.RegionalFauna && c.VanillaBiomes > 0 && c.VanillaVesselSeeds, "SU-0025: nature by climate saves no range maps for trees (RegionalTrees), plants or animals, the game's biomes and vessel seeds");
        check(!ParamsBuilderChecks.FromMenu(Made(now, "earth", ("earthNature", "vanilla"))).RegionalTrees && ParamsBuilderChecks.FromMenu(Made(now, "earth", ("earthNatureAll", "climate"), ("earthNature", "1318"))).RegionalTrees,
            "SU-0025: RegionalTrees goes by Plants and trees where that is chosen on its own");
        Console.WriteLine("  SU-0025: " + compared + " pairs of worlds compared: the play styles, sizes by hand, every new choice and a server's older keys");
    }
}
