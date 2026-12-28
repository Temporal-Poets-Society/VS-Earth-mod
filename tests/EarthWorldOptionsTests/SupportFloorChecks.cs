using System;
using System.Globalization;
using System.IO;
using System.Linq;
using EarthMap;

/// <summary>
/// (EA-0119, decision 0122) The support floor: Earth runs worlds made by 2.0.0 and later, and refuses at load a world made
/// before (EarthParams.OlderThanSupported, EarthMapSystem.InitWorld). Every world a published 2.x release saved (the 1:100
/// worlds SavedWorldDigestTests pins, and the same with every option a 2.x world can have off) runs; the four pre-2.0 worlds
/// that SavedWorldDigestTests pinned before (1.0.2 and three 2.0.0 release candidates, kept here in worlds-before-2) are
/// refused; the version a world names decides where its rules don't. ParamsBuilderChecks checks every new world of this build.
/// </summary>
static class SupportFloorChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        // the published 2.x worlds, as each release saved a new 1:100 world
        string pinned = Path.Combine(root, "tests", "SavedWorldDigestTests", "worlds");
        int published = 0;
        foreach (string file in Directory.GetFiles(pinned, "*.params.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            string version = Path.GetFileName(file)[..^".params.txt".Length];
            var p = Load(file);
            p.CreatedWith = version;
            check(p.OlderThanSupported() == null, $"EA-0119: the world Earth {version} made runs ({p.OlderThanSupported()})");
            check(p.RulesOlderThanFloor().Count == 0, $"EA-0119: Earth {version}'s world holds no rules below the floor");
            // the same world with each option-off family at 0 (an option off, or data it could not have): still runs
            var off = Load(file);
            off.CreatedWith = version;
            foreach (var r in off.RulesAgainstFloor().Where(r => r.Off).ToList())
                typeof(EarthParams).GetField(r.Name).SetValue(off, 0);
            check(off.OlderThanSupported() == null, $"EA-0119: Earth {version}'s world with every option off runs ({off.OlderThanSupported()})");
            // and as a world saved before CreatedWith was recorded (null): its rules alone decide, and they are all run
            p.CreatedWith = null;
            check(p.OlderThanSupported() == null, $"EA-0119: Earth {version}'s world without a recorded version runs");
            published++;
        }
        check(published >= 9, $"EA-0119: every published 2.x world checked ({published})");

        // the worlds before 2.0.0 SavedWorldDigestTests pinned until decision 0122
        string before = Path.Combine(root, "tests", "EarthWorldOptionsTests", "worlds-before-2");
        int refused = 0;
        foreach (string file in Directory.GetFiles(before, "*.params.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file)[..^".params.txt".Length];
            var p = Load(file);
            string why = p.OlderThanSupported();
            check(why != null && why.Contains("before 2.0.0") && why.Contains("decision 0122"),
                $"EA-0119: the world {name} (saved before Earth 2.0.0) is refused: {why}");
            check(p.RulesOlderThanFloor().Count > 0, $"EA-0119: {name}'s rules show it is older than 2.0.0 ({string.Join(", ", p.RulesOlderThanFloor())})");
            refused++;
        }
        check(refused == 4, $"EA-0119: the four pre-2.0 worlds are refused ({refused})");

        // decision 0133: rules that test builds alone had, whose files are gone
        foreach (var (geology, ores, gone) in new[] { (6, 0, true), (5, 1, true), (5, 2, true), (6, 2, true), (7, 3, true), (7, 4, true), (5, 0, false), (7, 0, false), (7, EarthMap.Core.RealOrePlan.RulesVersion, false) })
        {
            var test = Load(Path.Combine(pinned, "2.2.0.params.txt")); test.CreatedWith = "2.3.0-test.1"; test.GeologyRulesVersion = geology; test.RealOres = ores;
            string why = test.OlderThanSupported();
            check(gone ? why != null && why.Contains("test build of Earth (2.3.0-test.1)") && why.Contains("decision 0133") && (geology != 6 || why.Contains("GeologyRulesVersion 6")) && (ores == 0 || ores == EarthMap.Core.RealOrePlan.RulesVersion || why.Contains("RealOres " + ores)) : why == null,
                $"EA-0438: a world of geology rules {geology} and real ores {ores} {(gone ? "is refused: " + why : "runs")}");
        }

        // a world that names a version before 2.0.0 is refused even where its rules would still run
        var named = Load(Path.Combine(pinned, "2.0.0.params.txt"));
        named.CreatedWith = "2.0.0-rc.14";
        check(named.OlderThanSupported() is string n && n.Contains("Earth 2.0.0-rc.14"), "EA-0119: a world made by a 2.0.0 release candidate is refused by its version");
        foreach (var (v, old) in new (string, bool)[]
        {
            ("0.17.0-pre.11", true), ("1.0.0", true), ("1.0.2", true), ("2.0.0-rc.12", true), ("2.0.0-test-x.1", true),
            ("2.0.0", false), ("2.0.1", false), ("2.2.0", false), ("2.2.0-test-main.3", false), ("2.3.0-rc.1", false), ("3.0.0", false),
            (null, false), ("", false), ("not a version", false),
        })
            check(EarthParams.VersionBefore2(v) == old, $"EA-0119: Earth '{v}' is {(old ? "" : "not ")}before 2.0.0");

        // every family a 2.x world sets in every new world has no 0; every option's 0 stays
        var nothing = new EarthParams { Enabled = true, CreatedWith = "2.2.0" };
        check(nothing.RulesOlderThanFloor().Count == nothing.RulesAgainstFloor().Count(r => !r.Off),
            "EA-0119: a record of zeros is below the floor in exactly the families every 2.x world sets");
    }

    /// <summary>A params file as SavedWorldDigestTests reads it: fields the file lacks stay 0.</summary>
    internal static EarthParams Load(string file)
    {
        var p = new EarthParams();
        foreach (string line in File.ReadAllLines(file))
        {
            int eq = line.IndexOf('='); if (eq < 0) continue;
            string name = line[..eq], rest = line[(eq + 1)..]; char t = rest[0]; string val = rest[2..];
            var f = typeof(EarthParams).GetField(name) ?? throw new Exception("this build has no EarthParams." + name);
            object v = t switch
            {
                'd' => BitConverter.Int64BitsToDouble(Convert.ToInt64(val[..16], 16)),
                'i' => int.Parse(val, CultureInfo.InvariantCulture),
                'l' => long.Parse(val, CultureInfo.InvariantCulture),
                'b' => bool.Parse(val),
                's' => val,
                _ => throw new Exception("type " + t),
            };
            f.SetValue(p, v);
        }
        return p;
    }
}
