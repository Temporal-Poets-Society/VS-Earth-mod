using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using EarthMap;
using EarthMap.Core;
using ProtoBuf;
using Vintagestory.API.Datastructures;

/// <summary>
/// A test fixture that is a world the Earth menu makes (EA-0119, Codex's reviews of a87bf928 and c14ca61b): a play style of
/// worldconfig.json, with what the fixture changes on the Earth tab and in earth.json. Nothing about its shape is given by
/// hand: the size, the height and the sea level come from the creation choices (<see cref="RealWorlds.NewParams"/>).
/// </summary>
sealed class RealFixture
{
    public string Name, Kind, Style = "earth", Variant = "as the style has it";
    public int Seed;
    /// <summary>The Earth tab's World height (earthWorldHeight, 256 to 1024 in steps of 32); 0: the style's.</summary>
    public int Height;
    public Action<TreeAttribute> Tab;
    public Action<EarthMapConfig> Config;
    /// <summary>What the params must show of <see cref="Variant"/> (null: holds; else what is missing), so a change that
    /// a setting no longer makes is caught.</summary>
    public Func<EarthParams, string> Holds;
    /// <summary>Geology fixtures: the contact warp's half-width and the number of sample positions.</summary>
    public double ContactWidth;
    public int Count;
}

/// <summary>A fixture's world: its params, as saved (protobuf), and the shape the creation choices gave it.</summary>
sealed class RealWorld
{
    public RealFixture Fixture;
    public EarthParams Params;
    public byte[] Bytes;
    public int Width, Length, Height, SeaLevel;
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Bytes));
}

/// <summary>
/// A test's terrain as a real 2.x world has it: the params this build's WorldParamsBuilder makes for a new world of the
/// fixture's play style, with its Earth tab and earth.json changes, on the ring Cylinder World lays for the style's size, at
/// the height and sea level the menu gives; and the model EarthParams.BuildModel builds from them, as the server does.
/// Without the GLO-90 store (the tests read the repository's earthdata only): the built-in heights, or the included GLO-90
/// heights without their packs (which are the built-in heights too, a 2.x world made where the packs are missing).
/// <para>The values the tests pin are FixtureValues', compared with base-values.json beside this file, which
/// tools/Compare-BaseBranch.ps1 writes from a build of 5125026b (the commit before decision 0122) fed the same params
/// bytes.</para>
/// </summary>
static class RealWorlds
{
    public static int SkippedChecks;
    public static void Skip(int count, string what)
    {
        SkippedChecks += count;
        Console.WriteLine($"SKIPPED {count}: {what}");
    }

    public static readonly RealFixture[] Fixtures =
    {
        // RegionalGeologyTests' golden worlds
        new RealFixture { Name = "geology-earth-h384", Kind = "geology", Seed = 12345, ContactWidth = 96, Count = 1500 },
        new RealFixture { Name = "geology-earth-h1024-coarse-vanilla", Kind = "geology", Seed = -98765, Height = 1024, ContactWidth = 96, Count = 1000,
            // (the included GLO-90 heights chosen on a server without their packs: the world saves the built-in heights,
            // CoarseElevation 0; the packs' heights are SavedWorldDigestTests' probe-coarse world, which needs the store)
            Variant = "World height 1024, Elevation: included GLO-90 without its packs, vanilla biomes",
            Tab = t => { t.SetString("earthElevation", "glo90coarse"); t.SetString("earthBiomes", "vanilla"); },
            Holds = p => p.CoarseElevation == 0 && p.VanillaBiomes >= 1 ? null : $"included GLO-90 heights {p.CoarseElevation} (0 without the packs), vanilla biomes {p.VanillaBiomes}" },
        new RealFixture { Name = "geology-earth200-h256-norivers-groundcolumns", Kind = "geology", Style = "earth-200", Seed = 424242, Height = 256, ContactWidth = 48, Count = 1500,
            Variant = "World height 256, Rocks: ground columns (the tab's), earth.json rivers off",
            Tab = t => t.SetString("earthRocks", "groundcolumns"), Config = c => c.Rivers = false,
            Holds = p => p.GroundColumns >= 1 && p.GeologyRulesVersion >= 1 && p.RiverPoolLayout == 0 ? null
                : $"ground columns {p.GroundColumns}, geology rules {p.GeologyRulesVersion}, pool layout {p.RiverPoolLayout} (0 without rivers)" },
        // EarthMapTests' lake shores and the Tagus's islands
        new RealFixture { Name = "lakes-tagus-earth200", Kind = "lakes", Style = "earth-200", Seed = 12345 },
        // TerrainExpansionTests
        new RealFixture { Name = "expansion-earth200", Kind = "expansion", Style = "earth-200", Seed = 290142474 },
    };

    public static RealFixture Fixture(string name) => Fixtures.First(f => f.Name == name);

    /// <summary>The play style's world configuration with the built-in heights, then the fixture's tab changes and height.</summary>
    public static TreeAttribute WorldConfig(string root, RealFixture f)
    {
        var wc = new TreeAttribute();
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json"))))
            foreach (var kv in doc.RootElement.GetProperty("playStyles").EnumerateArray().First(s => s.GetProperty("code").GetString() == f.Style).GetProperty("worldConfig").EnumerateObject())
                switch (kv.Value.ValueKind)
                {
                    case JsonValueKind.True: case JsonValueKind.False: wc.SetBool(kv.Name, kv.Value.GetBoolean()); break;
                    case JsonValueKind.Number: wc.SetInt(kv.Name, kv.Value.GetInt32()); break;
                    default: wc.SetString(kv.Name, kv.Value.GetString()); break;
                }
        wc.SetString("earthElevation", "builtin");
        f.Tab?.Invoke(wc);
        if (f.Height > 0) wc.SetInt(WorldOptions.HeightKey, f.Height);
        return wc;
    }

    /// <summary>
    /// The shape the menu gives a world of this configuration: the Earth tab's World size as SpawnSearch.SizeFor reads it
    /// (the width and the Earth band's length; Cylinder World's jump lines SeamMargin in from each side), its World height
    /// (WorldOptions.Height, which the start step writes into the save), and the sea level of its vertical budget
    /// (EarthVerticalBootstrap: WorldOptions.Terrain(..).SeaLevel(height, vanilla's), vanilla's 0.43 of the height).
    /// </summary>
    public static void Shape(TreeAttribute wc, out int width, out int length, out int height, out int sea)
    {
        SpawnSearch.SizeFor(wc.GetAsString(WorldOptions.SizeKey, "100"), out width, out length, out bool badSize);
        if (badSize) throw new InvalidOperationException("the fixture's World size is not one the menu offers: " + wc.GetAsString(WorldOptions.SizeKey));
        height = WorldOptions.Height(wc, out string badHeight);
        if (badHeight != null || height <= 0) throw new InvalidOperationException("the fixture's World height is not one the menu offers: " + (badHeight ?? height.ToString()));
        int vanilla = (int)(0.4313725490196078 * height);
        sea = WorldOptions.Terrain(wc, height).SeaLevel(height, vanilla);
    }

    /// <summary>A new world's params as the menu and this build's WorldParamsBuilder make them, checked against the shape.</summary>
    public static RealWorld NewParams(string root, EarthData data, RealFixture f)
    {
        var wc = WorldConfig(root, f);
        Shape(wc, out int W, out int L, out int H, out int sea);
        var cfg = new EarthMapConfig();
        f.Config?.Invoke(cfg);
        var w = new NewWorld
        {
            MapSizeX = W, MapSizeY = H, SeaLevel = sea, Seed = f.Seed, WorldConfig = wc, HydrologyQuery = 3,
            // Cylinder World 1.1.0's ring for the Earth's size: jump lines SeamMargin in from each side, the seam band 672
            // blocks past them, the seabed at y 70 (its log for a 1:100 world, checked against a real new world's params)
            CwJumpInset = (W - 2 * L) / 2, CwCircumference = 2 * L, CwSeamHalfWidth = (W - 2 * L) / 2 + 672,
            CwEquatorZ = L / 2.0, CwPoleDistance = L / 2.0 - 48, CwSeabedY = 70, CylinderKeepsEarthSeam = () => true,
        };
        var p = WorldParamsBuilder.Build(w, cfg, data, DispatchProxy.Create<Vintagestory.API.Common.ILogger, RealWorldLog>(), out _, out string bad);
        if (bad.Length > 0) throw new InvalidOperationException(f.Name + ": the fixture's settings can't make terrain: " + bad);
        // (EA-0406) the fixtures compared with 5125026b keep its lake beds and rock reference: grid lake rules 1 changes both on
        // purpose (GridLakesTests). By name, as that commit has no such field
        // likewise EA-0185's Damietta branch (delta rules 3; EarthMapTests' DamiettaChecks) and EA-0188's green floods (FloodplainTests), EA-0206's fresh lakes (GridLakesTests) EA-0454's checked hot springs (VolcanoTests) , EA-0467's cover by drought (ZoneTests), EA-0457's desert trees (RegionalTreesTests) and EA-0348's plant limits (PatchVanillaTests), EA-0094's days with rain (WeatherTests), EA-0473's cleared flood plains (WetlandTests), EA-0482's desert borders (FloodplainTests), EA-0483's river bends (RiverWaterTests), EA-0495's rich floodplains (SoilTests), EA-0496's fires in tropical forest (OpenLandTests)
        if (Array.IndexOf(Fixtures, f) >= 0)
            foreach (var (field, was) in new[] { ("GridLakeRules", 0), ("RiverDeltas", 2), ("FloodGreenRules", 0), ("SaltLakeRules", 0), ("GeothermalRules", 3), ("DesertTreeRules", 0), ("WildFruitRules", 0), ("ZoneRules", 2), ("SiteSoilRules", 0), ("SoilEdgeRules", 0), ("PlantLimitRules", 0), ("WeatherModelRules", 11), ("WetlandRules", 1), ("DesertEdgeRules", 0), ("RiverBendRules", 0), ("SoilRules", 4), ("FireRules", 2) })
                if (typeof(EarthParams).GetField(field) is { } rule && (int)rule.GetValue(p) > was) rule.SetValue(p, was);   // a world without rivers has none
        var world = new RealWorld { Fixture = f, Params = p, Bytes = Serialize(p), Width = W, Length = L, Height = H, SeaLevel = sea };
        Check(world);
        return world;
    }

    /// <summary>A fixture's world from params saved before (tools/Compare-BaseBranch.ps1 feeds both builds the same bytes).</summary>
    public static RealWorld FromBytes(string root, RealFixture f, byte[] bytes)
    {
        Shape(WorldConfig(root, f), out int W, out int L, out int H, out int sea);
        var world = new RealWorld { Fixture = f, Params = Serializer.Deserialize<EarthParams>(new MemoryStream(bytes)), Bytes = bytes, Width = W, Length = L, Height = H, SeaLevel = sea };
        Check(world);
        return world;
    }

    /// <summary>The params hold the shape the menu gave the world, no GLO-90 full heights (no store here), and are a world
    /// this build runs (decision 0122; found by name, as the commit before it has no support floor).</summary>
    static void Check(RealWorld w)
    {
        var p = w.Params;
        string F(string what) => w.Fixture.Name + ": " + what;
        if (p.MapHeight != w.Height || p.SeaLevel != w.SeaLevel) throw new InvalidOperationException(F($"height {p.MapHeight} and sea level {p.SeaLevel}, the menu's {w.Height} and {w.SeaLevel}"));
        if (p.RingLength != 2.0 * w.Length || p.RingStart != (w.Width - 2 * w.Length) / 2) throw new InvalidOperationException(F($"ring {p.RingStart} + {p.RingLength}, Cylinder World's {(w.Width - 2 * w.Length) / 2} + {2 * w.Length}"));
        if (p.FineElevation >= 1) throw new InvalidOperationException(F("GLO-90's full heights need the data store"));
        if (w.Fixture.Holds?.Invoke(p) is string missing) throw new InvalidOperationException(F($"the params don't hold \"{w.Fixture.Variant}\": {missing}"));
        if (typeof(EarthParams).GetMethod("OlderThanSupported") is MethodInfo floor)
        {
            string was = p.CreatedWith;
            p.CreatedWith = "2.2.0";
            var refused = (string)floor.Invoke(p, null);
            p.CreatedWith = was;
            if (refused != null) throw new InvalidOperationException(F("not a world this build runs: " + refused));
        }
    }

    public static byte[] Serialize(EarthParams p)
    {
        using var s = new MemoryStream();
        Serializer.Serialize(s, p);
        return s.ToArray();
    }

    /// <summary>The server's model for these params (EarthMapSystem's build without the GLO-90 store).</summary>
    public static TerrainModel Model(RealWorld w, EarthData data) => w.Params.BuildModel(data);

    /// <summary>The rules a fixture runs (every family above 0), for the log.</summary>
    public static string Rules(EarthParams p) => string.Join(" ", p.RulesAgainstBuild().Where(r => r.Saved > 0).Select(r => r.Name + "=" + r.Saved));

    /// <summary>base-values.json: per fixture, the SHA-256 of its params ("params") and FixtureValues' values, as 5125026b
    /// gave them for the same params bytes.</summary>
    public static Dictionary<string, string> Expected(string root, string fixture)
    {
        string file = Path.Combine(root, "tests", "RealWorlds", "base-values.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.GetProperty(fixture).EnumerateObject().ToDictionary(e => e.Name, e => e.Value.GetString());
    }

    /// <summary>A fixture's values against base-values.json, one check per value ("skipped: ..." on either side is said, not
    /// checked: a rock set this machine lacks). Returns the number compared.</summary>
    public static int CompareWithBase(string root, RealWorld w, IDictionary<string, string> values, Action<bool, string> check, Action<string> info)
    {
        var expected = Expected(root, w.Fixture.Name);
        check(expected["params"] == w.Sha256, $"{w.Fixture.Name}: params as the menu and this build make them are the compared bytes ({w.Sha256[..16]}, base {expected["params"][..16]})");
        int n = 0;
        foreach (var (key, want) in expected)
        {
            if (key == "params") continue;
            values.TryGetValue(key, out string got);
            if (want.StartsWith("skipped") || got?.StartsWith("skipped") == true) { Skip(1, $"{w.Fixture.Name}: {key} not compared ({got ?? "missing"} / base {want})"); continue; }
            check(got == want, $"{w.Fixture.Name}: {key} = {got} as on 5125026b ({want})");
            n++;
        }
        check(values.Keys.All(k => expected.ContainsKey(k)), $"{w.Fixture.Name}: no value without its base value ({string.Join(", ", values.Keys.Where(k => !expected.ContainsKey(k)))})");
        return n;
    }
}

/// <summary>An ILogger that says nothing.</summary>
public class RealWorldLog : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
        => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
}
