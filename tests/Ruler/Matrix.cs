using System.Reflection;
using System.Text.Json;
using EarthMap;
using EarthMap.Probing;
using Vintagestory.API.Datastructures;

namespace EarthRuler;

/// <summary>
/// The matrix (SU-0013 plan 7.1): the fixed set of worlds every comparison runs over, as data in tests/Ruler/matrix.
/// <c>matrix.txt</c> holds one row per line, <c>name | params file | changes</c>: the params file relative to the matrix
/// folder (a published release's saved params, or a new world's made once by <see cref="Make"/> and committed), and the
/// fields a row sets on top of it (<c>Field=i:0;Other=b:true</c>, ParamsText's notation). A fourth column holds the row's
/// marks, separated by spaces: <c>quick</c> (the per-commit tier) and <c>refuses</c> (Earth is expected to refuse the
/// world: its error value may be recorded; any other row's error is a failure; none is marked today).
/// <list type="bullet">
/// <item>release-*: every published 2.x release's saved params (tests/SavedWorldDigestTests/worlds; 2.0.2 has none);</item>
/// <item>new-*: today's defaults at the five scales (the play styles), as WorldParamsBuilder makes them for a new world on
/// Cylinder World's ring (the recipe of tests/RealWorlds), with the store's data;</item>
/// <item>tab-*: each Earth-tab option value the play style does not already give, once, on the 1:100 style;</item>
/// <item>exp-*: each experimental switch of earth.json on;</item>
/// <item>rules-*: each saved rules number at each value a 2.x world can hold (the published releases' values, the newest,
/// 0, and the floor up to the newest for a floored family; RulesAgainstFloor) that no other row already holds, on the
/// 1:100 defaults.</item>
/// </list>
/// Built-in and GLO-90 heights are the tab-earthElevation rows and the releases.
/// </summary>
public static class MatrixRun
{
    public static int Run(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "make": return Make(args[1], args[2] == "-" ? null : args[2], args[3], args.Length > 4 ? args[4] : null);
            case "rows": return Rows(args[1], args[2], args.Length > 3 ? args[3] : "all");
            default: Console.WriteLine("usage: matrix make <earth tree> <store> <matrix dir> [live saves] | matrix rows <matrix dir> <out dir> <all|quick|name,...>"); return 1;
        }
    }

    public sealed record Row(string Name, string File, string Changes, bool Quick, bool Refuses = false);

    public static List<Row> Read(string matrixDir)
    {
        var rows = new List<Row>();
        foreach (string raw in File.ReadAllLines(Path.Combine(matrixDir, "matrix.txt")))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var c = line.Split('|').Select(s => s.Trim()).ToArray();
            var marks = c.Length > 3 ? c[3].Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
            foreach (string mark in marks) if (mark is not ("quick" or "refuses")) throw new InvalidDataException("matrix.txt: row " + c[0] + " has an unknown mark " + mark);
            rows.Add(new Row(c[0], c[1], c.Length > 2 ? c[2] : "", marks.Contains("quick"), marks.Contains("refuses")));
        }
        if (rows.Select(r => r.Name).Distinct().Count() != rows.Count) throw new InvalidDataException("matrix.txt names a row twice");
        return rows;
    }

    /// <summary>A row's params: its file with its changes.</summary>
    public static EarthParams ParamsOf(string matrixDir, Row r)
    {
        var p = ParamsText.Read(Path.Combine(matrixDir, r.File));
        foreach (string change in r.Changes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = change.IndexOf('=');
            ParamsText.Set(p, change[..eq], change[(eq + 1)..]);
        }
        return p;
    }

    /// <summary>Each chosen row's params as text (the file with the row's changes), into <paramref name="outDir"/>.</summary>
    static int Rows(string matrixDir, string outDir, string which)
    {
        var rows = Read(matrixDir);
        var names = which.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var chosen = rows.Where(r => names.Contains("all") || (names.Contains("quick") && r.Quick) || names.Contains(r.Name)).ToList();
        foreach (string n in names.Where(n => n != "all" && n != "quick" && rows.All(r => r.Name != n))) throw new InvalidDataException("the matrix has no row " + n);
        Directory.CreateDirectory(outDir);
        foreach (var r in chosen) File.WriteAllText(Path.Combine(outDir, r.Name + ".params.txt"), ParamsText.Write(ParamsOf(matrixDir, r)));
        Console.WriteLine(chosen.Count + " rows");
        return 0;
    }

    // ------------------------------------------------------------------------------------------- making the matrix

    const int Seed = 386217;
    static readonly string[] Styles = { "earth-200", "earth", "earth-50", "earth-25", "earth-10" };

    /// <summary>
    /// Writes the matrix: the new worlds' params (params/*.params.txt) and matrix.txt. Run once, with the ruler commit's
    /// Earth (its WorldParamsBuilder, reached by reflection: it is internal), and committed; the rows are data from then on.
    /// <paramref name="live"/>: a folder of real new worlds' saved params, one per play style (new-&lt;style&gt;.params.txt, from
    /// tools/Invoke-Ruler.ps1 -Level Live -Style &lt;style&gt;, or "dotnet EarthRuler.dll paramstext" of its params.bin): those
    /// are the new-* rows, as the game's first start saves them (spawn, the story locations' flat zones, the 30" ground set,
    /// seasons and weather rules set at the start), and every tab, experimental and rules row is the 1:100 save with only the
    /// fields the option changes in the builder's params (the row's changes) and without the flat zones (Zones=null): a world
    /// the game makes with that option places its stories itself, on its own terrain, so those rows are worlds before their
    /// first start. The flattening is measured on the five new-* rows.
    /// </summary>
    static int Make(string tree, string store, string matrixDir, string live)
    {
        string paramsDir = Path.Combine(matrixDir, "params");
        Directory.CreateDirectory(paramsDir);
        var data = new ProbeSources(Path.Combine(tree, "bin", "Release", "mod"), store).Data;
        var worldconfig = JsonDocument.Parse(File.ReadAllText(Path.Combine(tree, "worldconfig.json")));
        var rows = new List<string>
        {
            "# SU-0013 plan 7.1: the matrix, as data. name | params file (relative to this folder) | changes (ParamsText notation, ;) | quick",
            "# Written by: dotnet EarthRuler.dll matrix make <earth tree> <store> <this folder> (" + Program.Identity() + "), then committed.",
        };
        var held = new List<EarthParams>();
        void Row(string name, string file, string changes, bool quick, EarthParams p)
        {
            rows.Add(name + " | " + file + " | " + changes + (quick ? " | quick" : ""));
            held.Add(p);
        }
        // the published releases
        string releases = Path.Combine(tree, "tests", "SavedWorldDigestTests", "worlds");
        foreach (string f in Directory.GetFiles(releases, "*.params.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            string v = Path.GetFileName(f)[..^".params.txt".Length];
            Row("release-" + v, "../../SavedWorldDigestTests/worlds/" + Path.GetFileName(f), "", true, ParamsText.Read(f));
        }
        // today's defaults at the five scales
        var styleConfig = new Dictionary<string, Dictionary<string, JsonElement>>();
        foreach (var s in worldconfig.RootElement.GetProperty("playStyles").EnumerateArray())
            styleConfig[s.GetProperty("code").GetString()] = s.GetProperty("worldConfig").EnumerateObject().ToDictionary(k => k.Name, k => k.Value.Clone());
        foreach (string style in Styles)
        {
            var p = live != null ? ParamsText.Read(Path.Combine(live, "new-" + style + ".params.txt")) : NewWorld(data, store, styleConfig[style], null, null);
            File.WriteAllText(Path.Combine(paramsDir, "new-" + style + ".params.txt"), ParamsText.Write(p));
            Row("new-" + style, "params/new-" + style + ".params.txt", "", true, p);
        }
        // each Earth-tab option value the 1:100 style does not give
        var baseStyle = styleConfig["earth"];
        var builderDefault = NewWorld(data, store, baseStyle, null, null);
        // a variant row: with real saves, the 1:100 save and what the option changes; else the builder's params as they are
        void Variant(string name, EarthParams p)
        {
            if (live == null)
            {
                File.WriteAllText(Path.Combine(paramsDir, name + ".params.txt"), ParamsText.Write(p));
                Row(name, "params/" + name + ".params.txt", "", false, p);
                return;
            }
            string changes = "Zones=null" + (Changes(builderDefault, p) is { Length: > 0 } ch ? ";" + ch : "");
            var held = ParamsText.Read(Path.Combine(paramsDir, "new-earth.params.txt"));
            foreach (string c in changes.Split(';', StringSplitOptions.RemoveEmptyEntries)) { int eq = c.IndexOf('='); ParamsText.Set(held, c[..eq], c[(eq + 1)..]); }
            Row(name, "params/new-earth.params.txt", changes, false, held);
        }
        foreach (var a in worldconfig.RootElement.GetProperty("worldConfigAttributes").EnumerateArray())
        {
            string code = a.GetProperty("code").GetString();
            if (!code.StartsWith("earth") || code is "earthSpawn" or "earthSpawnCoordinates") continue;
            string type = a.GetProperty("dataType").GetString();
            string current = baseStyle.TryGetValue(code, out var cv) ? Text(cv) : a.TryGetProperty("default", out var dv) ? Text(dv) : "";
            var values = new List<string>();
            if (type == "dropdown") values.AddRange(a.GetProperty("values").EnumerateArray().Select(Text));
            else if (type == "bool") values.AddRange(new[] { "true", "false" });
            else if (type == "intRange") values.AddRange(new[] { Text(a.GetProperty("min")), Text(a.GetProperty("max")) });
            else if (type == "string" && code is "earthRainFrequency") values.AddRange(new[] { "0", "3" });
            else if (type == "string" && code is "earthStormFrequency") values.AddRange(new[] { "0", "5" });
            foreach (string value in values.Distinct())
            {
                if (value == current) continue;
                string name = "tab-" + code + "-" + value;
                EarthParams p;
                try { p = NewWorld(data, store, baseStyle, (code, value, type), null); }
                catch (Exception e) { rows.Add("# " + name + ": the menu can't make this world (" + e.Message.Split('\n')[0] + ")"); continue; }
                Variant(name, p);
            }
        }
        // each experimental switch of earth.json on (with the tab's development choices it opens)
        foreach (var (name, config, tab) in new (string, Action<EarthMapConfig>, (string, string, string)?)[]
        {
            ("exp-groundcolumns", c => Set(c, "ExperimentalGroundColumns", true), ("earthRocks", "groundcolumns", "dropdown")),
            ("exp-regionalrocks", c => Set(c, "ExperimentalGroundColumns", true), ("earthRocks", "regional", "dropdown")),
            ("exp-oremaps", c => Set(c, "ExperimentalOreMaps", true), null),
            // (fix window F1, EA-0135) the ore maps only with regional rock: alone (ore rules 6 without ore layers) and with
            // ground columns (ore rules 6 on ore layers); exp-oremaps' committed row keeps the vanilla-rock worlds made before
            ("exp-oremaps-regionalrocks", c => Set(c, "ExperimentalOreMaps", true), ("earthRocks", "regional", "dropdown")),
            ("exp-oremaps-groundcolumns", c => { Set(c, "ExperimentalOreMaps", true); Set(c, "ExperimentalGroundColumns", true); }, ("earthRocks", "groundcolumns", "dropdown")),
        })
        {
            EarthParams p;
            try { p = NewWorld(data, store, baseStyle, tab, config); }
            catch (Exception e) { rows.Add("# " + name + ": can't be made (" + e.Message.Split('\n')[0] + ")"); continue; }
            Variant(name, p);
        }
        // each rules number at each value a 2.x world can hold, where no row above holds it
        var defaults = ParamsText.Read(Path.Combine(paramsDir, "new-earth.params.txt"));
        var floors = defaults.RulesAgainstFloor().ToDictionary(r => r.Name, r => (r.Floor, r.Off));
        foreach (var (field, _, newest) in defaults.RulesAgainstBuild().ToList())
        {
            var f = typeof(EarthParams).GetField(field);
            // (Version is the record's layout, 11 in every 2.x save, not a rules family)
            if (f == null || f.FieldType != typeof(int) || field == nameof(EarthParams.Version)) continue;
            var values = new SortedSet<int> { newest };
            foreach (var r in held.Take(9)) values.Add((int)f.GetValue(r));
            if (floors.TryGetValue(field, out var fl))
            {
                for (int v = fl.Floor; v <= newest; v++) values.Add(v);
                if (fl.Off) values.Add(0);
            }
            else values.Add(0);
            foreach (int v in values)
            {
                if (floors.TryGetValue(field, out var fl2) && v < fl2.Floor && !(fl2.Off && v == 0)) continue;
                if (held.Any(h => (int)f.GetValue(h) == v)) continue;
                Row("rules-" + field + "-" + v, "params/new-earth.params.txt", "Zones=null;" + field + "=i:" + v, false, null);
                // (a variant row holds only its own value: the next field's check looks at the full rows alone)
                held.RemoveAt(held.Count - 1);
            }
        }
        File.WriteAllLines(Path.Combine(matrixDir, "matrix.txt"), rows);
        Console.WriteLine(rows.Count(r => !r.StartsWith('#')) + " rows written to " + Path.Combine(matrixDir, "matrix.txt"));
        return 0;
    }

    /// <summary>The saved fields where two params differ, as a row's changes (ParamsText notation, a double by its bits).</summary>
    static string Changes(EarthParams from, EarthParams to)
    {
        // (the zones are not an option's: Variant clears them)
        static Dictionary<string, string> Fields(EarthParams p) => ParamsText.Write(p).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.StartsWith("Zones=", StringComparison.Ordinal)).Select(l => (k: l[..l.IndexOf('=')], v: l[(l.IndexOf('=') + 1)..])).ToDictionary(x => x.k, x => x.v.StartsWith("d:") ? x.v[..18] : x.v);
        var a = Fields(from); var b = Fields(to);
        var parts = new List<string>();
        foreach (string k in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            a.TryGetValue(k, out string va); b.TryGetValue(k, out string vb);
            if (va == vb) continue;
            if (vb == null) { parts.Add(k + "=null"); continue; }
            if (vb.Contains(';') || vb.Contains('|')) throw new InvalidDataException("the option's value of " + k + " has a ; or |");
            parts.Add(k + "=" + vb);
        }
        return string.Join(";", parts);
    }

    static string Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => e.GetRawText(),
        _ => e.GetString() ?? "",
    };

    static void Set(EarthMapConfig c, string field, object value)
    {
        var m = (MemberInfo)typeof(EarthMapConfig).GetField(field) ?? typeof(EarthMapConfig).GetProperty(field) ?? throw new MissingMemberException("EarthMapConfig." + field);
        if (m is FieldInfo fi) fi.SetValue(c, value); else ((PropertyInfo)m).SetValue(c, value);
    }

    /// <summary>A new world's params as the menu and WorldParamsBuilder make them (tests/RealWorlds' recipe: the play style's
    /// world configuration, the tab change, Cylinder World 1.1's ring for the size, the store's road file).</summary>
    static EarthParams NewWorld(EarthMap.Core.EarthData data, string store, Dictionary<string, JsonElement> style, (string code, string value, string type)? tab, Action<EarthMapConfig> config)
    {
        var wc = new TreeAttribute();
        foreach (var (k, v) in style)
            switch (v.ValueKind)
            {
                case JsonValueKind.True: case JsonValueKind.False: wc.SetBool(k, v.GetBoolean()); break;
                case JsonValueKind.Number: wc.SetInt(k, v.GetInt32()); break;
                default: wc.SetString(k, v.GetString()); break;
            }
        if (tab is var (code, value, type))
        {
            if (type == "bool") wc.SetBool(code, value == "true");
            else if (type == "intRange") wc.SetInt(code, int.Parse(value));
            else wc.SetString(code, value);
        }
        EarthMap.Core.SpawnSearch.SizeFor(wc.GetAsString(WorldOptions.SizeKey, "100"), out int W, out int L, out bool badSize);
        if (wc.GetAsString(WorldOptions.SizeKey) == "vanilla") { W = 256000; L = 102400; badSize = false; }
        if (badSize) throw new InvalidOperationException("no such World size " + wc.GetAsString(WorldOptions.SizeKey));
        int H = WorldOptions.Height(wc, out string badHeight);
        if (badHeight != null) throw new InvalidOperationException("World height: " + badHeight);
        int sea = WorldOptions.Terrain(wc, H).SeaLevel(H, (int)(0.4313725490196078 * H));
        var asm = typeof(EarthParams).Assembly;
        var newWorldType = asm.GetType("EarthMap.NewWorld", true);
        object w = Activator.CreateInstance(newWorldType, true);
        void F(string n, object v) => newWorldType.GetField(n).SetValue(w, v);
        F("MapSizeX", W); F("MapSizeY", H); F("SeaLevel", sea); F("Seed", Seed); F("WorldConfig", wc); F("HydrologyQuery", 3);
        F("CwJumpInset", (double)((W - 2 * L) / 2)); F("CwCircumference", (double)(2 * L)); F("CwSeamHalfWidth", (double)((W - 2 * L) / 2 + 672));
        F("CwEquatorZ", L / 2.0); F("CwPoleDistance", L / 2.0 - 48); F("CwSeabedY", 70);
        F("CylinderKeepsEarthSeam", (Func<bool>)(() => true));
        F("RoadFile", (Func<(string, string)>)(() =>
        {
            string name = EarthMap.Core.RoadData.Newest.Name;
            try { EarthMap.Core.RoadData.Load(store, name); return (name, null); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return (null, e.Message); }
        }));
        var cfg = new EarthMapConfig();
        config?.Invoke(cfg);
        var build = asm.GetType("EarthMap.WorldParamsBuilder", true).GetMethod("Build", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var log = DispatchProxy.Create<Vintagestory.API.Common.ILogger, QuietLog>();
        object[] a = { w, cfg, data, log, null, null };
        var p = (EarthParams)build.Invoke(null, a);
        if (((string)a[5]).Length > 0) throw new InvalidOperationException("the settings can't make terrain: " + a[5]);
        return p;
    }
}

/// <summary>An ILogger that says nothing.</summary>
public class QuietLog : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
        => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
}
