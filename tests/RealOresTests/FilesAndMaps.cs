using EarthMap.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

// Rules 1, 2 and 8, and the settings.
static partial class Program
{
    static void TheFiles()
    {
        Check(Files.Data.Levels.Matches(File.ReadAllBytes(Files.LevelsFile)), "the levels file is the pinned one, byte for byte");
        foreach (var (name, sha) in new[] { (Files.Data.Directions, "3d33bbca1bfd4176f256d7b6ad875c811585d9ac1b12cff164a43ea0d924259f"), (Files.Data.Places, "a1d9a4258d144ae7cd8499282c306701fff1ad842952da73ec156abd99bfb178") })
            Check(PinnedFile.HashIs(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(Files.Config, name))), sha), $"{name} is as it was: other bytes need another name and other rules, or the ores of saved worlds move");
        string store = Directory.CreateTempSubdirectory("earth-ores-").FullName;
        try
        {
            string own = EarthDataStore.PathOf(store, Files.Data.Levels.Name), missing = null, wrong = null; Directory.CreateDirectory(Path.GetDirectoryName(own));
            try { RealOreLevels.Load(store); } catch (FileNotFoundException e) { missing = e.Message; }
            File.WriteAllBytes(own, new byte[100]); try { RealOreLevels.Load(store); } catch (InvalidDataException e) { wrong = e.Message; }
            // as long as the right one, one bit of it changed: what a file of the same name from an earlier bake would be
            byte[] almost = File.ReadAllBytes(Files.LevelsFile); almost[^1] ^= 1; File.WriteAllBytes(own, almost);
            string sameLength = null; try { RealOreLevels.Load(store); } catch (InvalidDataException e) { sameLength = e.Message; }
            Check(sameLength != null && sameLength.Contains(Files.Data.Levels.Sha256), "a levels file of the same name and length with other bytes is refused, and the message names the right one");
            File.Copy(Files.LevelsFile, own, true);
            Check(missing != null && wrong != null && RealOreLevels.Load(store).IsLand(51.5, 7.2), $"without its levels in the store, or with other bytes, a world is told what is wrong ({missing})");
        }
        finally { Directory.Delete(store, true); }
        // decision 0133: the files made with closed maps stay out of Earth
        var closed = new[] { "ore-levels-2.bin", "ore-levels-4.bin", "ore-directions-1.bin", "ore-directions-2.bin", "rock-unmapped-2.bin" };
        var back = closed.Where(name => File.Exists(Path.Combine(Files.Config, name)) || File.Exists(Path.Combine(Files.Root, "earthdata", name))).ToArray();
        Check(back.Length == 0, $"no file made with the closed maps is in Earth ({string.Join(", ", back)})");
        var kinds = Files.Kinds;
        Check(kinds.Length == 65, $"65 kinds of deposit ({kinds.Length})");
        Check(kinds.Select(k => k.Resource).Distinct().Count() == 47, $"which give 47 ores ({kinds.Select(k => k.Resource).Distinct().Count()})");
        All(kinds, k => k.Name, "every kind reads whole: ore, hosts, two sizes, sensible shares", k =>
        {
            string Wrong(RealOreKind.Size s, bool known)
            {
                foreach (var (what, r, least) in new[] { ("long", s.Long, 1.0), ("broad", s.Broad, 1), ("tall", s.Tall, 1), ("top", s.Top, 0) }) if (r.From < least || r.To < r.From) return what;
                if (s.Filled <= 0 || s.Filled > 1) return "filled";
                if (s.Worn < 0 || s.Worn >= 1) return "worn";
                if (s.Lean < 0 || s.Lean > 2) return "lean";
                return known && s.Apart <= 0 ? "apart" : null;
            }
            if (string.IsNullOrEmpty(k.Ore) || string.IsNullOrEmpty(k.Map) || string.IsNullOrEmpty(k.Resource) || k.Hosts.Length == 0) return "a name is missing";
            if (k.Ore.Contains('*') != k.Grades.Length > 0) return "grades and * do not agree";
            if (Files.KindFiles[k.Name]["sources"] is not JsonArray { Count: > 0 }) return "no sources";
            return Wrong(k.Scattered, false) ?? Wrong(k.Known, true);
        });
        // the file's own words, read a second time: what the reader took for each number
        All(kinds, k => k.Name, "the numbers of every kind are those of its file", k =>
        {
            var f = Files.KindFiles[k.Name];
            foreach (var (name, s) in new[] { ("scattered", k.Scattered), ("known", k.Known) })
            {
                double N(string key) => f[name][key]?.GetValue<double>() ?? 0;
                bool R(string key, FromTo r) => f[name][key][0].GetValue<double>() == r.From && f[name][key][1].GetValue<double>() == r.To;
                if (!R("long", s.Long) || !R("broad", s.Broad) || !R("tall", s.Tall) || !R("top", s.Top) || N("lean") != s.Lean || N("filled") != s.Filled || N("worn") != s.Worn || N("apart") != s.Apart) return name;
            }
            return null;
        });
        All(kinds, k => k.Name, "its map is in the levels file", k => Files.Levels.Map(k.Map) >= 0 ? null : k.Map);
        Check(kinds.Select(k => k.Map).Distinct().Count() == 53, "the kinds follow 53 maps");
        All(kinds, k => k.Name, "vanilla's spots know its ore", k => Files.Vanilla.TryGetValue(k.Resource, out var v) && v.Maps >= 1 && v.Blocks > 0 ? null : k.Resource);
        Check(Files.Vanilla.Keys.ToHashSet().SetEquals(kinds.Select(k => k.Resource)), "and hold no ore without a kind");
        All(kinds, k => k.Name, "kinds that take the same name of coal or the same words are told apart", k => kinds.Count(o => o.Salt == k.Salt) == 1 ? null : "same chance numbers as another kind");

        var settings = JsonNode.Parse(Files.Settings);
        var names = kinds.Select(k => k.Name).ToHashSet();
        Check(names.SetEquals(settings["chances"]["kinds"].AsObject().Select(p => p.Key)), "the settings have a chance for exactly these kinds");
        Check(names.SetEquals(settings["amounts"]["kinds"].AsObject().Select(p => p.Key)), "and amounts for exactly these kinds");
        Check(settings["amounts"]["kinds"].AsObject().All(p => p.Value["scattered"] != null && p.Value["known"] != null), "each amount scattered and known");

        var places = JsonNode.Parse(Files.PlacesText);
        All(kinds, k => k.Name, "known places are listed for it", k => (k.Coal != null ? places["coal"][k.Coal] : places["places"][k.Map]) is JsonArray { Count: > 0 } ? null : "none");
        Check(places["places"].AsObject().All(p => kinds.Any(k => k.Map == p.Key && k.Coal == null)), "and none for a map without a kind");
        var rows = places["places"].AsObject().Concat(places["coal"].AsObject()).SelectMany(p => p.Value.AsArray()).Select(r => r.AsArray()).ToArray();
        Check(rows.All(r => Math.Abs((double)r[1]) <= 90 && Math.Abs((double)r[2]) <= 180 && (double)r[3] > 0 && (int)r[4] is 1 or 2 or 3), "every place has a position, a radius and a size");
        Check(rows.All(r => r.Count < 6 || r[5] == null || (double)r[5] is >= 0 and <= 180), "a direction on record is a compass direction");
        int listed = places["places"].AsObject().Sum(p => p.Value.AsArray().Count), coal = places["coal"].AsObject().Sum(p => p.Value.AsArray().Count), recorded = rows.Count(r => r.Count > 5 && r[5] != null);
        Check(listed == 17071 && coal == 2123 && recorded == 272, $"17,071 places, 2,123 coalfields, 272 directions, as the page says ({listed:N0}, {coal:N0}, {recorded})");
        string[] Salt(string map) => places["places"][map].AsArray().Select(r => (string)r[0]).ToArray();
        Check(Salt("salt-domes").Length == 106 && !Salt("salt-domes").Intersect(Salt("halite")).Any(), $"{Salt("salt-domes").Length} known salt places are domes, and none of them is a flat bed too ({Salt("halite").Length})");
        var sulfur = places["places"]["sulfur"].AsArray(); var active = Geothermal.Bodies.Where(v => v.Active && v.ElevationM > 0).ToArray();
        Check(active.Length > 200, $"Earth has {active.Length} active volcanoes above the sea");
        All(active, v => v.Name, "an active volcano has sulfur", v => sulfur.Any(s => TestWorld.Km(v.Lat, v.Lon, (double)s[1], (double)s[2]) <= 12.1) ? null : "none within 12 km");
    }

    /// <summary>Every deposit of the game and of Earth, also those inside another: either the real ores take it out, or the page names it as kept.</summary>
    static void EveryDeposit()
    {
        var page = File.ReadAllLines(Path.Combine(Files.Root, "src", "RealOres", "README.md")).SkipWhile(l => !l.StartsWith("| Kept |")).Skip(2).TakeWhile(l => l.StartsWith("|")).Select(l => l.Trim('|').Split('|')).ToArray();
        var kept = page.SelectMany(r => System.Text.RegularExpressions.Regex.Matches(r[1], "`([^`]+)`")).Select(m => m.Groups[1].Value).ToHashSet(); var gone = Files.Vanilla.Values.SelectMany(v => v.Deposits).ToHashSet();
        Check(page.Length > 5 && page.All(r => r.Length == 3 && r[2].Trim().Length > 5), $"the page gives a reason for each of its {page.Length} rows of kept ores");
        Check(!kept.Overlaps(gone), "no deposit is both kept and taken out" + string.Concat(kept.Intersect(gone).Select(c => " " + c)));

        var found = new HashSet<string>(); var files = new List<string>();
        void Walk(Newtonsoft.Json.Linq.JToken list, List<string> codes)
        {
            foreach (var d in (Newtonsoft.Json.Linq.JArray)list ?? new())
            {
                Newtonsoft.Json.Linq.JToken Of(string name) => ((Newtonsoft.Json.Linq.JObject)d).GetValue(name, StringComparison.OrdinalIgnoreCase);
                codes.Add((string)Of("code") ?? "a deposit without a code"); Walk(Of("childDeposits"), codes);
            }
        }
        void Read(string folder) { foreach (string f in Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories)) { var codes = new List<string>(); Walk(Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(f)), codes); files.Add(f); found.UnionWith(codes); } }
        string Open(IEnumerable<string> codes) => string.Join(", ", codes.Where(c => !kept.Contains(c) && !gone.Contains(c)).OrderBy(c => c));

        Read(Path.Combine(Files.Root, "assets", "earth", "worldgen", "deposits")); int own = found.Count;
        Check(own > 40 && Open(found) == "", $"Earth's {own} deposits are taken out or kept on purpose" + (Open(found) == "" ? "" : $" (not: {Open(found)})"));
        // Earth's patches must not bring a whole deposit past this list
        var patched = Directory.GetFiles(Path.Combine(Files.Root, "assets"), "*.json", SearchOption.AllDirectories).Where(f => f.Contains("patches")).SelectMany(f => Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(f)) as Newtonsoft.Json.Linq.JArray ?? new())
            .Where(p => ((string)p["file"] ?? "").Contains("worldgen/deposits") && p["value"] is Newtonsoft.Json.Linq.JObject v && v["code"] != null && v["generator"] != null).ToArray();
        Check(patched.Length == 0, $"no patch adds a deposit ({patched.Length})");

        string game = new[] { Environment.GetEnvironmentVariable("VintageStoryPath"), Environment.GetEnvironmentVariable("VINTAGE_STORY") }.Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.Combine(p, "assets", "survival", "worldgen", "deposits")).FirstOrDefault(Directory.Exists);
        if (game == null) { Skip(2, "the game's own deposits need the game (VINTAGE_STORY)"); return; }
        Read(game);
        Check(found.Count > own + 40 && Open(found) == "", $"with the game's, {found.Count} deposits in {files.Count} files are taken out or kept on purpose" + (Open(found) == "" ? "" : $" (not: {Open(found)})"));
        var idle = kept.Concat(gone).Where(c => !found.Contains(c)).OrderBy(c => c).ToArray(); Check(idle.Length == 0, "and every name on the two lists is a deposit" + (idle.Length == 0 ? "" : $" (not: {string.Join(", ", idle)})"));
    }

    /// <summary>One check over many things; the body says what is wrong with one, or null.</summary>
    static void All<T>(IEnumerable<T> things, Func<T, string> name, string what, Func<T, string> wrong)
    {
        var bad = things.Select(t => (t, Wrong: wrong(t))).Where(t => t.Wrong != null).Select(t => name(t.t) + ": " + t.Wrong).ToArray();
        Check(bad.Length == 0, what + (bad.Length == 0 ? "" : $" ({bad.Length} not: {string.Join("; ", bad.Take(6))})"));
    }

    static void OwnSettings()
    {
        (JsonNode Now, List<string> Problems) Merge(string own) { var p = new List<string>(); return (JsonNode.Parse(RealOreSettings.Merge(Files.Settings, own, p)), p); }
        var file = JsonNode.Parse(Files.Settings).AsObject(); file.Remove("says");
        foreach (var (what, own) in new[] { ("nothing", ""), ("no text", null), ("an empty list of changes", "{}") })
        { var (now, p) = Merge(own); Check(JsonNode.DeepEquals(now, file) && p.Count == 0, what + " changes nothing"); }

        var (page, none) = Merge("""{ "chances": { "ground": { "possible": 0.1 } }, "amounts": { "known": { "small": 20000 } } }""");
        Check(none.Count == 0 && page.Number("chances", "ground", "possible") == .1 && page.Number("amounts", "known", "small") == 20000, "the page's own example is taken");
        page["chances"]["ground"]["possible"] = .25; page["amounts"]["known"]["small"] = 50000;
        Check(JsonNode.DeepEquals(JsonNode.Parse(page.ToJsonString()), file), "and changes nothing else");
        Check(Merge("""{ "chances": { "iceLands": 1 } }""") is var (even, ep) && ep.Count == 0 && even.Number("chances", "iceLands") == 1, "how rich Greenland and Antarctica are is a setting like any other");
        Check(Merge("""{ "leastRock": 0, "shapes": { "waves": 5 } }""") is var (l, lp) && lp.Count == 0 && l.Number("leastRock") == 0 && l.Number("shapes", "waves") == 5, "0 is a number like any other");

        foreach (var (own, name) in new[]
        {
            ("""{ "chances": { "ground": { "Possible": 0.1 } } }""", "Possible"), ("""{ "chance": { "ground": { "possible": 0.1 } } }""", "chance"), ("""{ "chances": { "kinds": { "tin": 2 } } }""", "tin"),
            ("""{ "amounts": { "known": { "small": -5 } } }""", "small"), ("""{ "amounts": { "known": { "small": "many" } } }""", "small"), ("""{ "amounts": { "known": { "small": null } } }""", "small"),
            ("""{ "amounts": { "known": { "small": true } } }""", "small"), ("""{ "amounts": { "known": 5 } }""", "known"), ("""{ "leastRock": { "a": 1 } }""", "leastRock"), ("""{ "leastRock": [0.5] }""", "leastRock"),
            ("""{ "amounts": { "known": { "small": 1e999 } } }""", "small"),
        })
        {
            string also = own.TrimEnd()[..^1] + """, "shapes": { "bend": 0.01 } }""";
            var (now, p) = Merge(also);
            bool rest = now.Number("shapes", "bend") == .01; now["shapes"]["bend"] = file.Number("shapes", "bend");
            Check(p.Count == 1 && p[0].Contains(name) && rest && JsonNode.DeepEquals(JsonNode.Parse(now.ToJsonString()), file), $"{own} is named and left out, the rest is taken ({string.Join("; ", p)})");
        }
        var (kept, broken) = Merge("{ broken"); Check(broken.Count == 1 && JsonNode.DeepEquals(kept, file), "a text that cannot be read is named and changes nothing");

        // chances and amounts stay apart
        var tin = Files.Kind("tin-veins");
        RealOreSettings Set(params (string, double)[] c) => RealOreSettings.Read(Files.SettingsWith(c));
        var plain = Set(); var chance = Set(("chances.ground.likely", .9), ("chances.kinds.tin-veins", 3)); var amount = Set(("amounts.scattered", 7), ("amounts.kinds.tin-veins.known", 2), ("amounts.known.middle", 9));
        Check(chance.ScatteredAmount(tin) == plain.ScatteredAmount(tin) && chance.KnownAmount(tin, 2) == plain.KnownAmount(tin, 2) && chance.Chance(tin, RealOreLevel.Likely) == 2.7, "a chance changes no amount");
        Check(amount.Chance(tin, RealOreLevel.Likely) == plain.Chance(tin, RealOreLevel.Likely) && amount.ScatteredAmount(tin) == 7 && amount.KnownAmount(tin, 2) == 18, "an amount changes no chance");
        Check(plain.KnownAmount(tin, 1) == 25000 && plain.KnownAmount(tin, 2) == 100000 && plain.KnownAmount(tin, 3) == 400000, "known tin: 25,000, 100,000 and 400,000 blocks, as the file says");
    }

    static void Levels()
    {
        const RealOreLevel Cannot = RealOreLevel.Cannot, Possible = RealOreLevel.Possible, Likely = RealOreLevel.Likely, Known = RealOreLevel.Known;
        RealOreLevel At(string map, double lat, double lon) => Files.Levels.At(Files.Levels.Map(map), lat, lon);
        foreach (var (what, map, lat, lon, least) in new[]
        {
            ("iron at Kiruna", "magnetite", 67.85, 20.20, Known), ("tin in Cornwall", "cassiterite", 50.23, -5.28, Known), ("gold on the Witwatersrand", "gold", -26.36, 27.40, Known),
            ("coal in the Ruhr", "coal", 51.50, 7.20, Known), ("copper at Chuquicamata", "porphyry", -22.29, -68.90, Known), ("diamonds at Kimberley", "diamond", -28.74, 24.76, Known),
            ("iron at Carajas", "hematite", -6.05, -50.20, Known), ("iron in the Hamersley range", "hematite", -22.70, 117.75, Known), ("salt at Wieliczka", "halite", 49.98, 20.06, Known),
            ("a salt dome at Gorleben", "salt-domes", 53.03, 11.35, Likely), ("on Avery Island", "salt-domes", 29.90, -91.91, Likely), ("in the Zagros", "salt-domes", 28.50, 52.50, Likely),
            ("chromium in the Bushveld", "chromite", -24.80, 30.10, Known), ("platinum at Rustenburg", "platinum", -25.65, 27.30, Known), ("mercury at Almaden", "cinnabar", 38.78, -4.84, Known),
            ("nickel at Norilsk", "pentlandite", 69.33, 88.20, Known), ("nickel at Sudbury", "pentlandite", 46.55, -81.10, Known), ("emeralds at Muzo", "emerald", 5.53, -74.10, Known),
            ("rubies at Mogok", "ruby", 22.92, 96.50, Known), ("lapis at Sar-e-Sang", "lapis", 36.20, 70.80, Likely), ("tungsten in Jiangxi", "wolframite", 25.40, 114.36, Known),
            ("potash in Saskatchewan", "sylvite", 52.10, -106.80, Likely), ("phosphorite at Khouribga", "phosphorite", 32.88, -6.90, Known), ("marble at Carrara", "marble", 44.08, 10.13, Known),
            ("native copper on Keweenaw", "nativecopper", 47.25, -88.45, Known), ("obsidian on Lipari", "obsidian", 38.48, 14.95, Likely), ("bedded copper at Lubin", "sediment", 51.40, 16.20, Known),
            ("lignite and black coal at Newcastle, Australia", "coal", -32.80, 151.60, Likely), ("silver at Potosi", "silver", -19.60, -65.75, Known),
        })
            Check(At(map, lat, lon) >= least, $"{what}: {At(map, lat, lon)}, at least {least}");
        foreach (var (what, map, lat, lon, most) in new[]
        {
            ("salt domes at Wieliczka", "salt-domes", 49.98, 20.06, Cannot), ("in Michigan", "salt-domes", 43.00, -84.50, Cannot), ("in the Punjab's Salt Range", "salt-domes", 32.65, 73.00, Cannot),
            ("tin in the Dutch polders", "cassiterite", 52.50, 5.50, Possible), ("diamonds on Iceland", "diamond", 64.80, -18.50, Cannot), ("coal in the granite of Finland", "coal", 62.00, 28.00, Cannot),
            ("platinum on the Danish islands", "platinum", 55.40, 11.80, Possible), ("emeralds in the Sahara's sand sea", "emerald", 27.00, 1.00, Possible), ("rubies in Estonia", "ruby", 58.80, 25.80, Possible),
        })
            Check(At(map, lat, lon) <= most, $"{what}: {At(map, lat, lon)}, at most {most}");
        var maps = Files.Kinds.Select(k => k.Map).Distinct().ToArray();
        AllLand(maps);
        foreach (var (what, lat, lon) in new[] { ("the Atlantic", 0.0, -30.0), ("the Pacific", -10.0, -140.0), ("the Indian Ocean", -30.0, 80.0), ("the North Pole", 89.99, 10.0) })
            Check(maps.All(m => At(m, lat, lon) == Cannot), $"{what} cannot hold any ore");
        Check(maps.All(m => At(m, 51.5, 7.2) == At(m, 51.5, 367.2) && At(m, 51.5, 7.2) == At(m, 51.5, -352.8)), "a longitude a whole turn away is the same place");
        Check(maps.All(m => At(m, -90, 180) <= Known && At(m, 90, -180) <= Known), "the corners of the map can be asked");

        // a test map whose every cell is known: the reader puts each cell where the writer meant it
        static int Pattern(string map, double lat, double lon) => (lat + 2 * lon) % 5 < -2 ? -1 : (int)Math.Abs(Math.Floor(lat) * 7 + Math.Floor(lon) * 3 + map.Length + map[0]) % 4;
        var made = TestWorld.Levels(Pattern);
        Check(maps.All(m => Enumerable.Range(0, 180 * 360).All(i => (int)made.At(made.Map(m), i / 360 - 89.5, i % 360 - 179.5) == Math.Max(0, Pattern(m, i / 360 - 89.5, i % 360 - 179.5)))), "a made-up map of 53 ores comes back cell for cell");

        var places = JsonNode.Parse(Files.PlacesText)["places"].AsObject();
        long middle = 0, some = 0, all = 0;
        foreach (var (map, list) in places) foreach (var p in list.AsArray()) { var l = At(map, (double)p[1], (double)p[2]); all++; if (l == Known) middle++; if (l > Cannot) some++; }
        Info($"{(double)middle / all:P1} of the known places have known ground at their middle, {(double)some / all:P1} ground that can hold the ore (the rest: coasts and wrong rock)");
        Check(middle > .8 * all, "known places lie on known ground");
    }

    /// <summary>All land is on the maps, also where nobody knows the rock (EA-0407).</summary>
    static void AllLand(string[] maps)
    {
        const RealOreLevel Cannot = RealOreLevel.Cannot, Known = RealOreLevel.Known;
        foreach (var (what, map, lat, lon) in new[]
        {
            ("the iron of Isua", "magnetite", 65.17, -49.82), ("the lead of Maarmorilik", "galena", 71.13, -51.28), ("its zinc", "sphalerite", 71.13, -51.28), ("the fluorite of Ivittuut", "fluorite", 61.20, -48.17),
            ("the gold of Nalunaq", "gold", 60.36, -44.83), ("the rubies of Aappaluttoq", "ruby", 63.03, -50.20), ("the graphite of Amitsoq", "graphite", 60.30, -44.95), ("the zinc of Citronen Fjord", "sphalerite", 83.07, -28.25),
            ("the iron of Mount Ruker", "magnetite", -73.67, 64.50), ("the chromium of the Dufek intrusion", "chromite", -82.60, -52.00), ("its platinum", "platinum", -82.60, -52.00), ("the coal of Mount Buckley", "coal", -84.97, 164.00),
        })
            Check(Files.Levels.At(Files.Levels.Map(map), lat, lon) == Known, $"{what}: {Files.Levels.At(Files.Levels.Map(map), lat, lon)}");

        // Greenland and Antarctica: every piece of land can hold some ore, and only they are the ice lands
        static bool Greenland(double lat, double lon) => lat > 59.5 && lon > -74 && lon < -10 && !(lat < 67 && lon > -25) && !(lat < 75 && lon < -60);
        long land = 0, empty = 0, ice = 0, foreign = 0;
        var numbers = maps.Select(Files.Levels.Map).ToArray();
        Parallel.For(0, 1800, row =>
        {
            for (int col = 0; col < 3600; col++)
            {
                double lat = 89.95 - row / 10.0, lon = col / 10.0 - 179.95; bool now = Files.Levels.IsLand(lat, lon), iced = Files.Levels.IsIceLand(lat, lon);
                if (iced) { Interlocked.Increment(ref ice); if (!now || !(lat < -59.5 || lat > 59 && lon > -75 && lon < -9)) Interlocked.Increment(ref foreign); }
                if (!now) continue;
                Interlocked.Increment(ref land);
                if (iced && numbers.All(m => Files.Levels.At(m, lat, lon) == Cannot)) Interlocked.Increment(ref empty);
            }
        });
        EveryIslandHasOre(numbers);
        foreach (var (what, lat, lon) in new[] { ("Rangiroa", -14.95, -147.65), ("Majuro", 7.1, 171.2), ("Kiritimati", 1.87, -157.4), ("Bermuda", 32.3, -64.78) })
            Check(new[] { "phosphorite", "gypsum" }.All(m => Files.Levels.At(Files.Levels.Map(m), lat, lon) >= RealOreLevel.Likely), $"{what}: phosphate and gypsum are likely on a coral island");
        foreach (var (what, lat, lon) in new[] { ("Kerguelen", -49.35, 69.45), ("Socotra", 12.5, 53.9), ("Samoa", -13.65, -172.45), ("Tahiti", -17.65, -149.45), ("Mahe", -4.68, 55.48), ("Saint Helena", -15.95, -5.75) })
            Check(numbers.Count(m => Files.Levels.At(m, lat, lon) != Cannot) > 5, $"{what} can hold {numbers.Count(m => Files.Levels.At(m, lat, lon) != Cannot)} ores");
        Check(land > 2_200_000 && ice > 600_000 && foreign == 0, $"{land:N0} cells of land, {ice:N0} of them Greenland and Antarctica and none of those elsewhere ({foreign})");
        Check(empty < ice / 100, $"almost every cell of Greenland and Antarctica can hold some ore ({empty:N0} cannot)");
        foreach (var (what, lat, lon) in new[] { ("Tristan da Cunha", -37.11, -12.28), ("Bouvet Island", -54.42, 3.36), ("Laysan", 25.77, -171.73), ("Kerguelen", -49.30, 69.50), ("the Falklands", -51.70, -59.00), ("Easter Island", -27.12, -109.35), ("Svalbard", 78.50, 16.00) })
            Check(Files.Levels.IsLand(lat, lon) && !Files.Levels.IsIceLand(lat, lon), $"{what} is on the maps, and is no ice land");

        var here = JsonNode.Parse(Files.PlacesText)["places"].AsObject().SelectMany(m => m.Value.AsArray().Select(p => (Map: m.Key, Name: (string)p[0], Lat: (double)p[1], Lon: (double)p[2]))).Where(p => Greenland(p.Lat, p.Lon) || p.Lat < -60).ToArray();
        var none = here.Where(p => Files.Levels.At(Files.Levels.Map(p.Map), p.Lat, p.Lon) == Cannot).ToArray();
        Check(here.Length > 150 && none.Length <= here.Length / 8, $"{here.Length - none.Length} of {here.Length} known places of Greenland and Antarctica lie on ground that can hold their ore (not: {string.Join(", ", none.Select(p => p.Map + " " + p.Name))})");
        Check(here.Count(p => Files.Directions.At(p.Lat, p.Lon) != null) > here.Length / 2, "their land has directions");
    }

    /// <summary>No piece of land is without a level for any ore, but for two specks of Antarctica whose mapped rock holds none there.</summary>
    static void EveryIslandHasOre(int[] maps)
    {
        var known = new[] { (What: "Peter I Island", Lat: -68.85, Lon: -90.65), (What: "a speck of the Amundsen Sea", Lat: -74.15, Lon: -103.55) };
        var seen = new bool[1800 * 3600]; int islands = 0, excused = 0; var without = new List<string>(); bool Land(int c) => Files.Levels.IsLand(89.95 - c / 3600 / 10.0, c % 3600 / 10.0 - 179.95);
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || !Land(start)) continue;
            islands++; seen[start] = true; bool ore = false; var open = new Stack<int>(); open.Push(start); var cells = new List<int>();
            while (open.Count > 0)
            {
                int at = open.Pop(); double lat = 89.95 - at / 3600 / 10.0, lon = at % 3600 / 10.0 - 179.95; if (cells.Count < 100) cells.Add(at);
                ore = ore || maps.Any(m => Files.Levels.At(m, lat, lon) != RealOreLevel.Cannot);
                for (int i = 0; i < 9; i++) { int r = at / 3600 + i / 3 - 1, c = (at % 3600 + i % 3 + 3599) % 3600, next = r * 3600 + c; if (r is >= 0 and < 1800 && !seen[next] && Land(next)) { seen[next] = true; open.Push(next); } }
            }
            if (ore) continue;
            if (known.Any(k => cells.Contains((int)((90 - k.Lat) * 10) * 3600 + (int)((k.Lon + 180) * 10)))) excused++; else without.Add($"{89.95 - start / 3600 / 10.0:0.00} {start % 3600 / 10.0 - 179.95:0.00}");
        }
        Check(islands > 1500 && without.Count == 0 && excused == known.Length, $"every island can hold some ore: {islands:N0} islands, {without.Count} without any ({string.Join(", ", without.Take(8))}), but for {string.Join(" and ", known.Select(k => k.What))}");
    }

    static void WhichCoal()
    {
        var places = new RealOrePlaces(Files.PlacesText);
        var coal = new CoalOfBasin(places);
        var fields = JsonNode.Parse(Files.PlacesText)["coal"].AsObject().SelectMany(c => c.Value.AsArray().Select(p => (Coal: c.Key, Lat: (double)p[1], Lon: (double)p[2]))).ToArray();
        (string Coal, double Km) Nearest(double lat, double lon, string other = null) => fields.Where(f => f.Coal != other).Select(f => (f.Coal, TestWorld.Km(lat, lon, f.Lat, f.Lon))).MinBy(f => f.Item2);
        var draw = new Random(8); int wrong = 0; const int Asked = 4000;
        var at = Enumerable.Range(0, Asked).Select(_ => (Lat: Math.Asin(draw.NextDouble() * 2 - 1) * 180 / Math.PI, Lon: draw.NextDouble() * 360 - 180)).ToArray();
        // a tie within a metre may go either way
        Parallel.ForEach(at, p => { var (kind, km) = Nearest(p.Lat, p.Lon); if (coal.At(p.Lat, p.Lon) != kind && Nearest(p.Lat, p.Lon, kind).Km > km + .001) Interlocked.Increment(ref wrong); });
        Check(wrong == 0, $"{Asked:N0} places anywhere take the coal of the nearest coalfield ({wrong} not)");
        Check(coal.At(51.5, 7.2) == "bituminouscoal" && coal.At(50.9, 6.5) == "lignite" && coal.At(40.7, -76.2) == "anthracite", "the Ruhr has black coal, the Rhineland lignite, Pennsylvania's Schuylkill anthracite");

        // in the plan: a spot of coal only where its own coal is the nearest; a corner at sea asks from the nearest land (SmallIslands)
        var kinds = Files.Kinds.Where(k => k.Coal != null).ToArray(); var g = TestWorld.Geometry(TestWorld.At100);
        var plan = TestWorld.Plan(kinds, Files.SettingsWith(("chances.ground.known", 50), ("chances.ground.likely", 50), ("chances.ground.possible", 50)), Files.Levels, places, g);
        int spots = 0, foreign = 0;
        for (int n = 0; n < 30000; n++)
        {
            int i = draw.Next((int)(g.RingLength / 256)), j = draw.Next((int)(150 * g.BlocksPerDegreeZ / 256)); var p = g.ToGeo(i * 256.0, j * 256.0); if (!Files.Levels.IsLand(p.Lat, p.Lon)) continue;
            for (int k = 0; k < plan.Kinds.Length; k++) if (plan.Spots.MapAt(k, i * 256.0, j * 256.0) > 0) { spots++; if (coal.At(p.Lat, p.Lon) != plan.Kinds[k].Coal) foreign++; }
        }
        Check(spots > 300 && foreign == 0, $"{spots:N0} rich corners of coal: each has the coal of its nearest coalfield ({foreign} not)");
    }
}