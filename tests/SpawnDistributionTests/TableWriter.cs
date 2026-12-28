using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

/// <summary>
/// (SU-0013 P-D, target.md 18.4 and 17.4 item 9; K3-D) Writes the data files that replace hand-typed arrays, from a built
/// EarthMap.dll (on the base: its compiled-in arrays), in Vo's format: UTF-8 without a BOM, LF, one final LF, comment
/// lines, one header line, then one row per line in array order; each number the shortest text that reads back to the same
/// double; names with no tab, CR or LF.
/// <list type="bullet">
/// <item><c>known-summits-1.tsv</c>: <c>KnownSummits.Peaks</c>, every radius written out.</item>
/// <item><c>spawn-regions-1.tsv</c>: <c>SpawnSearch.StartRegion</c> as ordered first-match rows. The rows are this file's
/// <see cref="Regions"/>, transcribed from the code; they are written only when they give the DLL's StartRegion on every
/// latitude and longitude at 0.25 degrees, each threshold's neighbouring doubles, NaN and both infinities.</item>
/// <item><c>spawn-anchors-1.tsv</c>: <c>EarthSpawn.SpawnAnchors</c>.</item>
/// <item><c>stone-recolour-1.tsv</c>: <c>EarthStoneTextures.Rocks</c> then <c>CrushedTemplates</c>.</item>
/// <item><c>water-catalogue-1.tsv</c>: <c>SeaChannels.KnownCanals</c> and <c>NavigableStraits.Courses</c>.</item>
/// <item><c>river-deltas-1.tsv</c>: <c>RiverDeltas.All</c>.</item>
/// <item><c>lake-area-depths-1.tsv</c>: <c>LakeDepthData.AreaDepths</c>.</item>
/// </list>
/// Usage: SpawnDistributionTests &lt;root&gt; {write-tables|write-k3-tables|write-v-tables} &lt;out dir&gt; &lt;base commit&gt; &lt;EarthMap.dll&gt; [game folder],
/// with DOTNET_ROLL_FORWARD=LatestMajor: the anchors and stone lists sit in types that load the game's assemblies, which
/// are built for a newer runtime than this project's.
/// </summary>
static class TableWriter
{
    /// <summary>StartRegion's tests in their order: name, then the bounds lat from, lat to, lon from, lon to (null: no
    /// test). A row matches when every bound it has holds (from &lt;= x, x &lt; to); the last row has none.</summary>
    static readonly (string Name, double? LatFrom, double? LatTo, double? LonFrom, double? LonTo)[] Regions =
    {
        ("Antarctica", null, -60, null, null),
        ("South America", null, 10, null, -30),
        ("Western North America", null, null, null, -100),
        ("Eastern North America", null, null, null, -30),
        ("Western Europe / Mediterranean", 35, null, null, 15),
        ("Eastern Europe", 35, null, null, 45),
        ("North Africa / West Asia", 7, 35, null, 60),
        ("Sub-Saharan Africa", null, 7, null, 60),
        ("Australia / New Zealand", null, -12, 110, null),
        ("East Asia", 25, null, 100, null),
        ("Central / North Asia", 35, null, 45, null),
        ("South / Southeast Asia", null, null, null, null),
    };

    public static int Run(string[] args)
    {
        if (args.Length < 5) { Console.WriteLine("usage: SpawnDistributionTests <root> {write-tables|write-k3-tables|write-v-tables} <out dir> <base commit> <EarthMap.dll> [game folder]"); return 2; }
        string dir = Path.GetFullPath(args[2]), baseCommit = args[3], dll = Path.GetFullPath(args[4]);
        string game = args.Length > 5 ? args[5] : Environment.GetEnvironmentVariable("VINTAGE_STORY") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            foreach (string folder in new[] { Path.GetDirectoryName(dll), game, Path.Combine(game, "Lib") })
                if (File.Exists(Path.Combine(folder, name))) return Assembly.LoadFrom(Path.Combine(folder, name));
            return null;
        };
        var earth = Assembly.LoadFrom(dll);
        Directory.CreateDirectory(dir);
        if (args[1] == "write-k3-tables") return RunK3(earth, dir, baseCommit);
        if (args[1] == "write-v-tables") return VTableWriter.Run(earth, dir, baseCommit, Path.GetFullPath(args[0]));
        string by = "Written by tests/SpawnDistributionTests write-tables from the compiled-in array of Earth " + baseCommit;

        var sb = new StringBuilder();
        sb.Append("# Earth's built-in summits (KnownSummits.Peaks; decision 0032): peaks the 30 arc-second means lose, raised to their surveyed height\n");
        sb.Append("# by a bounded cap of radius_m metres round lat/lon (degrees), in this order. Height in metres.\n");
        sb.Append("# " + by + " (SU-0013 P-D, docs/architecture/target.md 18.4).\n");
        sb.Append("# Each number is the shortest text that reads back to the same double.\n");
        sb.Append("name\tlat\tlon\theight\tradius_m\n");
        foreach (var p in (IList)Static(earth, "EarthMap.Core.KnownSummits", "Peaks"))
            sb.Append(Name(Get<string>(p, "Name"))).Append('\t').Append(R(Get<double>(p, "Lat"))).Append('\t').Append(R(Get<double>(p, "Lon")))
                .Append('\t').Append(R(Get<double>(p, "Height"))).Append('\t').Append(R(Get<double>(p, "Radius"))).Append('\n');
        Write(dir, "known-summits-1.tsv", sb);

        var startRegion = (Func<double, double, string>)earth.GetType("EarthMap.Core.SpawnSearch", true)
            .GetMethod("StartRegion", new[] { typeof(double), typeof(double) }).CreateDelegate(typeof(Func<double, double, string>));
        long calls = CheckRegions(startRegion);
        sb.Clear();
        sb.Append("# The broad regions a random start is drawn across (SpawnSearch.StartRegion): sampling regions, not borders or a population map.\n");
        sb.Append("# Ordered first-match rows: a place is in the first row whose bounds all hold, lat_from <= lat < lat_to and lon_from <= lon < lon_to\n");
        sb.Append("# (degrees). An empty bound is no test, not an infinity: a NaN coordinate fails every test it meets. The last row, with no\n");
        sb.Append("# bounds, is the default.\n");
        sb.Append("# Transcribed from StartRegion's if-chain of Earth " + baseCommit + " (src/Spawn/Core/SpawnSearch.cs) by tests/SpawnDistributionTests write-tables, which\n");
        sb.Append("# writes it only when the rows give that StartRegion's answer on " + calls.ToString(CultureInfo.InvariantCulture) + " places (SU-0013 P-D, docs/architecture/target.md 18.4).\n");
        sb.Append("name\tlat_from\tlat_to\tlon_from\tlon_to\n");
        foreach (var r in Regions)
            sb.Append(Name(r.Name)).Append('\t').Append(Bound(r.LatFrom)).Append('\t').Append(Bound(r.LatTo)).Append('\t').Append(Bound(r.LonFrom))
                .Append('\t').Append(Bound(r.LonTo)).Append('\n');
        Write(dir, "spawn-regions-1.tsv", sb);

        sb.Clear();
        sb.Append("# The place for each starting climate when no random place matching it is found (EarthSpawn; decision 0023), in fallback order.\n");
        sb.Append("# Latitude and longitude in degrees; the name is what the log says.\n");
        sb.Append("# " + by + " (SU-0013 P-D, docs/architecture/target.md 18.4).\n");
        sb.Append("climate\tlat\tlon\tname\n");
        foreach (var a in (IList)Static(earth, "EarthMap.EarthSpawn", "SpawnAnchors"))
        {
            var t = (System.Runtime.CompilerServices.ITuple)a;
            sb.Append(Name((string)t[0])).Append('\t').Append(R((double)t[1])).Append('\t').Append(R((double)t[2])).Append('\t').Append(Name((string)t[3])).Append('\n');
        }
        Write(dir, "spawn-anchors-1.tsv", sb);

        sb.Clear();
        sb.Append("# The textures EarthStoneTextures draws from vanilla's shared templates in an Earth palette: rock, Earth's own rocks whose crafted\n");
        sb.Append("# stone (cobblestone, ashlar, drystone ...) is recoloured, in order; crushed, vanilla's crushed minerals whose one shared drawing\n");
        sb.Append("# is recoloured per mineral, in order. Names are vanilla's and Earth's asset codes.\n");
        sb.Append("# " + by + " (SU-0013 L-D, docs/architecture/target.md 17.4 item 9).\n");
        sb.Append("list\tname\n");
        foreach (string rock in (string[])Static(earth, "EarthMap.EarthStoneTextures", "Rocks")) sb.Append("rock\t").Append(Name(rock)).Append('\n');
        foreach (string mineral in (string[])Static(earth, "EarthMap.EarthStoneTextures", "CrushedTemplates")) sb.Append("crushed\t").Append(Name(mineral)).Append('\n');
        Write(dir, "stone-recolour-1.tsv", sb);
        Console.WriteLine($"wrote 4 files to {dir} from {dll}; the region rows equal StartRegion on {calls} places");
        return 0;
    }

    static int RunK3(Assembly earth, string dir, string baseCommit)
    {
        string by = "Written by tests/SpawnDistributionTests write-k3-tables from the compiled-in arrays of Earth " + baseCommit + " (SU-0013 K3-D).";
        var sb = new StringBuilder();
        sb.Append("# The sea-level canals selected by EarthParams.Canals codes (SeaChannels.KnownCanals), and the navigable straits (NavigableStraits.Courses).\n");
        sb.Append("# Rows stay in array order: each canal or strait, its course as point rows, then for a canal its lake discs. A point or lake\n");
        sb.Append("# belongs to the nearest canal or strait row above it. Latitude and longitude are degrees; lake km is the disc radius in kilometres.\n");
        sb.Append("# " + by + "\n");
        sb.Append("kind\tcode\tname\tlat\tlon\tkm\n");
        foreach (object canal in (IEnumerable)Static(earth, "EarthMap.Core.SeaChannels", "KnownCanals"))
        {
            sb.Append("canal\t").Append(Name(Get<string>(canal, "Code"))).Append('\t').Append(Name(Get<string>(canal, "Name"))).Append("\t\t\t\n");
            foreach (var p in Get<(double Lat, double Lon)[]>(canal, "Course"))
                sb.Append("point\t\t\t").Append(R(p.Lat)).Append('\t').Append(R(p.Lon)).Append("\t\n");
            foreach (var p in Get<(double Lat, double Lon, double Km)[]>(canal, "Lakes"))
                sb.Append("lake\t\t\t").Append(R(p.Lat)).Append('\t').Append(R(p.Lon)).Append('\t').Append(R(p.Km)).Append('\n');
        }
        foreach (object strait in (IEnumerable)Static(earth, "EarthMap.Core.NavigableStraits", "Courses"))
        {
            sb.Append("strait\t\t").Append(Name(Get<string>(strait, "Name"))).Append("\t\t\t\n");
            foreach (var p in Get<(double Lat, double Lon)[]>(strait, "Course"))
                sb.Append("point\t\t\t").Append(R(p.Lat)).Append('\t').Append(R(p.Lon)).Append("\t\n");
        }
        Write(dir, "water-catalogue-1.tsv", sb);

        sb.Clear();
        sb.Append("# The river deltas (RiverDeltas.All), applied in order; since is the delta rules version that added the delta.\n");
        sb.Append("# Each delta gives its split point, then each branch gives its mouth and discharge share, followed by the branch's via points\n");
        sb.Append("# from the split toward the branch head. Latitude and longitude are degrees.\n");
        sb.Append("# " + by + "\n");
        sb.Append("kind\tname\tlat\tlon\tshare\tsince\n");
        foreach (object delta in (IEnumerable)Static(earth, "EarthMap.Core.RiverDeltas", "All"))
        {
            sb.Append("delta\t").Append(Name(Get<string>(delta, "Name"))).Append('\t').Append(R(Get<double>(delta, "SplitLat"))).Append('\t')
                .Append(R(Get<double>(delta, "SplitLon"))).Append("\t\t").Append(Get<int>(delta, "Since").ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (object branch in (IEnumerable)Get<Array>(delta, "Branches"))
            {
                sb.Append("branch\t").Append(Name(Get<string>(branch, "Name"))).Append('\t').Append(R(Get<double>(branch, "MouthLat"))).Append('\t')
                    .Append(R(Get<double>(branch, "MouthLon"))).Append('\t').Append(R(Get<double>(branch, "Share"))).Append("\t\n");
                foreach (var p in Get<(double Lat, double Lon)[]>(branch, "Via"))
                    sb.Append("via\t\t").Append(R(p.Lat)).Append('\t').Append(R(p.Lon)).Append("\t\t\n");
            }
        }
        Write(dir, "river-deltas-1.tsv", sb);

        sb.Clear();
        sb.Append("# Lake rules 1: an unlisted lake takes HydroLAKES' median mean depth for its area class (LakeDepthData.AreaDepths).\n");
        sb.Append("# below_km2 is the class's exclusive upper area bound in square kilometres and depth_m is metres; the last row is unbounded.\n");
        sb.Append("# " + by + "\n");
        sb.Append("below_km2\tdepth_m\n");
        var areas = ((double BelowKm2, double Metres)[])Static(earth, "EarthMap.Core.LakeDepthData", "AreaDepths");
        if (areas.Length == 0) throw new InvalidDataException("LakeDepthData.AreaDepths is empty");
        if (!double.IsNaN(areas[^1].BelowKm2)) throw new InvalidDataException("the last lake area bound must be NaN (unbounded)");
        for (int i = 0; i < areas.Length; i++)
            sb.Append(i == areas.Length - 1 ? "" : R(areas[i].BelowKm2)).Append('\t').Append(R(areas[i].Metres)).Append('\n');
        Write(dir, "lake-area-depths-1.tsv", sb);
        Console.WriteLine($"wrote 3 files to {dir} from {earth.Location}");
        return 0;
    }

    /// <summary>The rows' answer against StartRegion's on the ruler's grid (target.md 18.12); throws at the first difference.</summary>
    static long CheckRegions(Func<double, double, string> startRegion)
    {
        double[] Axis(double from, double to, IEnumerable<double> thresholds)
        {
            var v = new List<double>();
            for (int i = 0; from + i * .25 <= to; i++) v.Add(from + i * .25);
            foreach (double t in thresholds) { v.Add(Math.BitDecrement(t)); v.Add(Math.BitIncrement(t)); }
            v.Add(double.NaN); v.Add(double.NegativeInfinity); v.Add(double.PositiveInfinity);
            return v.ToArray();
        }
        var lats = Axis(-90, 90, Regions.SelectMany(r => new[] { r.LatFrom, r.LatTo }).OfType<double>().Distinct());
        var lons = Axis(-180, 180, Regions.SelectMany(r => new[] { r.LonFrom, r.LonTo }).OfType<double>().Distinct());
        long n = 0;
        foreach (double lat in lats)
            foreach (double lon in lons)
            {
                string want = startRegion(lat, lon), got = FirstMatch(lat, lon);
                if (want != got) throw new InvalidDataException($"the region rows give '{got}' at {lat.ToString("R", CultureInfo.InvariantCulture)}, {lon.ToString("R", CultureInfo.InvariantCulture)}; StartRegion gives '{want}'");
                n++;
            }
        return n;
    }

    static string FirstMatch(double lat, double lon)
    {
        foreach (var r in Regions)
            if ((r.LatFrom is not double a || a <= lat) && (r.LatTo is not double b || lat < b) && (r.LonFrom is not double c || c <= lon) && (r.LonTo is not double d || lon < d))
                return r.Name;
        throw new InvalidDataException("no default row");
    }

    internal static object Static(Assembly a, string owner, string field) =>
        (a.GetType(owner, true).GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException(owner, field)).GetValue(null);

    static T Get<T>(object row, string field) => (T)row.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance).GetValue(row);

    internal static void Write(string dir, string name, StringBuilder sb) => File.WriteAllText(Path.Combine(dir, name), sb.ToString(), new UTF8Encoding(false));

    static string Bound(double? v) => v is double d ? R(d) : "";

    static string R(double d)
    {
        if (!double.IsFinite(d)) throw new InvalidDataException("a NaN or infinite value: these files have no token for it");
        string s = d.ToString("R", CultureInfo.InvariantCulture);
        if (BitConverter.DoubleToInt64Bits(double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture))
            != BitConverter.DoubleToInt64Bits(d)) throw new InvalidDataException(s + " does not read back to the same double");
        return s;
    }

    internal static string Name(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) throw new InvalidDataException($"name '{s}' is empty or holds a tab or a line break");
        return s;
    }
}
