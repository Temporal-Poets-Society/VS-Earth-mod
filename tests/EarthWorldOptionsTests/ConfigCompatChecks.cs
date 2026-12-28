using EarthMap;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

/// <summary>
/// (F4: EA-0283) earth.json as Earth 1.0.2, 2.0.0, 2.1.0 and 2.2.0 wrote it with their defaults (earth-json-releases, made by
/// compiling each tag's EarthMapConfig), read and written back as before the fix (the .written.json beside each, written by
/// baseline/su-0013-24 with EARTH_CONFIG_GOLDEN=write); and a newer Earth's file, whose settings this build does not know.
/// </summary>
static class ConfigCompatChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        string fixtures = Path.Combine(root, "tests", "EarthWorldOptionsTests", "earth-json-releases");
        string folder = Path.Combine(Path.GetTempPath(), "earth-config-compat-" + Environment.ProcessId);
        string file = Path.Combine(folder, EarthConfigStore.FileName);
        bool writeGolden = Environment.GetEnvironmentVariable("EARTH_CONFIG_GOLDEN") == "write";
        void Fresh(string text)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            if (text != null) File.WriteAllText(file, text);
        }
        var known = new HashSet<string>(typeof(EarthMapConfig).GetFields().Select(f => f.Name), StringComparer.Ordinal);
        try
        {
            int releases = 0;
            foreach (string release in Directory.GetFiles(fixtures, "earth-*.json").Where(f => !f.EndsWith(".written.json")).OrderBy(f => f, StringComparer.Ordinal))
            {
                string name = Path.GetFileNameWithoutExtension(release), golden = Path.Combine(fixtures, name + ".written.json");
                string text = File.ReadAllText(release);
                Fresh(text);
                var (logger, log) = TestLog.Create();
                EarthConfigStore.Load(folder, logger, out string unreadable);
                string written = File.ReadAllText(file);
                releases++;
                if (writeGolden) { File.WriteAllText(golden, written); continue; }
                check(unreadable == null && log.Count(EnumLogType.Error) == 0, $"F4: {name} reads without an error");
                var unknown = JObject.Parse(text).Properties().Where(p => !known.Contains(p.Name)).ToList();
                var got = JObject.Parse(written);
                check(unknown.All(p => JToken.DeepEquals(p.Value, got[p.Name])),
                    $"F4 (EA-0283): {name}'s settings this Earth doesn't know are written back as they were ({string.Join(", ", unknown.Select(p => p.Name))})");
                foreach (var p in unknown) got.Remove(p.Name);
                check(JToken.DeepEquals(JObject.Parse(File.ReadAllText(golden)), got), $"F4: {name} is written back with every setting as before the fix");
                if (unknown.Count == 0)
                    check(written.Replace("\r\n", "\n") == File.ReadAllText(golden).Replace("\r\n", "\n"), $"F4: {name} is written back byte for byte as before the fix");
                EarthConfigStore.Load(folder, TestLog.Create().Logger, out _);
                check(File.ReadAllText(file) == written, $"F4: {name}, once written back, is written the same at the next start");
            }
            check(releases == 4, $"F4: the four releases' earth.json read ({releases})");
            if (writeGolden) return;

            // EA-0283: a newer Earth's file is read but never written back (its ranges and settings are that Earth's)
            const string newer = "{\n  \"ConfigVersion\": 99,\n  \"Enabled\": false,\n  \"WeatherPace\": 12.0,\n  \"FutureSetting\": \"kept\",\n  \"FutureBlock\": { \"A\": 1 }\n}";
            Fresh(newer);
            var (newerLogger, newerLog) = TestLog.Create();
            var cfg = EarthConfigStore.Load(folder, newerLogger, out string newerUnreadable);
            check(newerUnreadable == null && !cfg.Enabled, "F4 (EA-0283): a newer Earth's earth.json is read");
            check(cfg.WeatherPace == new EarthMapConfig().WeatherPace, "F4 (EA-0283): a newer file's value out of this build's range is the default in this session");
            check(File.ReadAllText(file) == newer && !File.Exists(file + ".tmp"), "F4 (EA-0283): a newer Earth's earth.json is not written back");
            check(newerLog.Says(EnumLogType.Notification, "newer Earth"), "F4 (EA-0283): the log says a newer Earth's file is left as it is");
            // a one-shot flag reset still writes it (else the flag would act again), keeping what this build doesn't know
            EarthConfigStore.ResetFlags(folder, cfg, c => c.UpgradeExistingWorldCoasts = false, "UpgradeExistingWorldCoasts", TestLog.Create().Logger);
            var reset = JObject.Parse(File.ReadAllText(file));
            check((string)reset["FutureSetting"] == "kept" && (int)reset["FutureBlock"]["A"] == 1 && (int)reset["ConfigVersion"] == 99 && (double)reset["WeatherPace"] == 12,
                "F4 (EA-0283): a flag reset keeps a newer file's settings, version and values");

            // a later release's setting in a file of this ConfigVersion (releases add settings without a new version)
            Fresh("{ \"ConfigVersion\": 5, \"WeatherPace\": 2.0, \"SettingOfALaterRelease\": true, \"SelfTest\": { \"RadiusChunks\": 2, \"LaterSelfTestSetting\": 3 } }");
            var (laterLogger, laterLog) = TestLog.Create();
            cfg = EarthConfigStore.Load(folder, laterLogger, out _);
            var later = JObject.Parse(File.ReadAllText(file));
            check(cfg.WeatherPace == 2 && (bool?)later["SettingOfALaterRelease"] == true && (double)later["WeatherPace"] == 2,
                "F4 (EA-0283): a later release's setting is kept when the file is written back");
            check(cfg.SelfTest.RadiusChunks == 2 && (int?)later["SelfTest"]["LaterSelfTestSetting"] == 3, "F4 (EA-0283): a later release's SelfTest setting is kept too");
            check(laterLog.Says(EnumLogType.Notification, "SettingOfALaterRelease, SelfTest.LaterSelfTestSetting not read by this Earth"), "F4 (EA-0283): the log names the settings this Earth doesn't read");
            // names as Newtonsoft reads them, case aside: a lower-case known setting is read, not kept twice
            Fresh("{ \"ConfigVersion\": 5, \"weatherPace\": 3.0 }");
            cfg = EarthConfigStore.Load(folder, TestLog.Create().Logger, out _);
            var cased = JObject.Parse(File.ReadAllText(file));
            check(cfg.WeatherPace == 3 && cased["weatherPace"] == null && (double)cased["WeatherPace"] == 3, "F4 (EA-0283): a known setting in another case is not kept as an unknown one");
            // the ore overrides are the admin's list: an invalid one, dropped for the defaults, is not merged back
            Fresh("{ \"ConfigVersion\": 5, \"Ores\": { \"BackgroundChance\": -4.0, \"LaterOreSetting\": 1 } }");
            cfg = EarthConfigStore.Load(folder, TestLog.Create().Logger, out _);
            var ores = JObject.Parse(File.ReadAllText(file))["Ores"];
            check((double)ores["BackgroundChance"] == new EarthMap.Core.OreTuning().BackgroundChance && (int?)ores["LaterOreSetting"] == 1,
                "F4 (EA-0283): an invalid ore value is replaced as before, a later release's ore setting kept");

            // EA-0274: the start-up reader (fauna, ExpectsEarth, the weather): the file as it is, the defaults without one or
            // when it can't be read, never written
            Fresh(null);
            check(EarthConfigStore.ForStartup(folder, out string u1) is { Enabled: true } d && d.RegionalFauna == new EarthMapConfig().RegionalFauna && u1 == null && !File.Exists(file),
                "F4 (EA-0274): no earth.json: the defaults, nothing written");
            Fresh("{ \"Enabled\": false, \"RegionalFauna\": false }");
            check(EarthConfigStore.ForStartup(folder, out string u2) is { Enabled: false, RegionalFauna: false } && u2 == null, "F4 (EA-0274): earth.json's Enabled and RegionalFauna as the file has them");
            const string broken = "{ \"Enabled\": false \"RegionalFauna\": false }";
            Fresh(broken);
            check(EarthConfigStore.ForStartup(folder, out string u3) is { Enabled: true } && u3 != null && File.ReadAllText(file) == broken,
                "F4 (EA-0274): an unreadable earth.json: the defaults, the parser's error, the file left as it is");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        SavedParams(root, check);
    }

    /// <summary>(EA-0273) The guarded reader of a save's earth-params (EarthFaunaSystem, EarthMapSystem.ExpectsEarth) on every
    /// world a published release saved (SavedWorldDigestTests' 2.x worlds, worlds-before-2): the same params as the plain
    /// reader; and on damaged bytes, unreadable instead of an exception.</summary>
    static void SavedParams(string root, Action<bool, string> check)
    {
        var files = Directory.GetFiles(Path.Combine(root, "tests", "SavedWorldDigestTests", "worlds"), "*.params.txt")
            .Concat(Directory.GetFiles(Path.Combine(root, "tests", "EarthWorldOptionsTests", "worlds-before-2"), "*.params.txt"))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (string f in files)
        {
            byte[] bytes = Vintagestory.API.Util.SerializerUtil.Serialize(SupportFloorChecks.Load(f));
            var plain = Vintagestory.API.Util.SerializerUtil.Deserialize<EarthMap.EarthParams>(bytes);
            var p = WorldOptions.TryRead(bytes, out bool unreadable);
            check(!unreadable && p != null && Vintagestory.API.Util.SerializerUtil.Serialize(p).AsSpan().SequenceEqual(bytes)
                && p.Enabled == plain.Enabled && p.RegionalFauna == plain.RegionalFauna,
                $"F4 (EA-0273): {Path.GetFileName(f)} reads through the guarded reader as before");
        }
        check(files.Count >= 13, $"F4 (EA-0273): every pinned world's params read ({files.Count})");
        check(WorldOptions.TryRead(null, out bool none) == null && !none, "F4 (EA-0273): a world without params: none, not unreadable");
        // a length-delimited field running past the end, as a cut-off save
        byte[] damaged = { 0x0A, 0x7F, 0x01 };
        bool threw = false;
        try { Vintagestory.API.Util.SerializerUtil.Deserialize<EarthMap.EarthParams>(damaged); } catch (Exception) { threw = true; }
        check(threw, "F4 (EA-0273): the plain reader (EarthFaunaSystem's before the fix) throws on damaged params");
        check(WorldOptions.TryRead(damaged, out bool bad) == null && bad, "F4 (EA-0273): the guarded reader says damaged params are unreadable, without throwing");
    }
}
