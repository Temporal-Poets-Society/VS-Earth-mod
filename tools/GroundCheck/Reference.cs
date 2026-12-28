using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace GroundCheck;

/// <summary>
/// Scores Earth's columns against measured ones (plan section 6.5): the reference set written by
/// tools/ground/build_reference.py, one line per borehole or soil profile:
/// <c>id,source,lat,lon,dtb,dtb_censored,layers,topsoil_m[,coarse_7_5]</c>, where layers is "top-bottom:class;..." in metres
/// and dtb the depth to bedrock (censored: the hole ended in loose ground at that depth, so bedrock is deeper); coarse_7_5,
/// where a source gives it instead of layers (the USGS logs), the percentage of sand and gravel in the top 7.5 m of the
/// loose ground, which is otherwise worked out from the layers.
/// Earth's column at each point is built with GLO-90 relief and the climate, as dry land. Points are thinned to a few per
/// 0.05° cell so dense national archives do not swamp the rest. Writes points.csv (one line per point) and prints the
/// scores per source and per kind of landscape.
/// </summary>
static class Reference
{
    sealed record Point(string Id, string Source, double Lat, double Lon, double Dtb, bool Censored, List<Layer> Layers, double TopsoilM, double CoarsePct);

    /// <summary>The percentage of sand and gravel in the top 7.5 m of a column's loose ground (topsoil and unknown layers
    /// left out), NaN where less than half a metre of it is known.</summary>
    static double CoarseShare(Profile p)
    {
        double coarse = 0, loose = 0;
        foreach (var l in p.Layers)
        {
            double a = Math.Max(0, l.Top), b = Math.Min(7.5, l.Bottom);
            if (b <= a || l.Class is Classes.Topsoil or Classes.Unknown or null) continue;
            if (l.Class == Classes.Bedrock) break;
            loose += b - a;
            if (l.Class is Classes.Sand or Classes.Gravel) coarse += b - a;
        }
        return loose >= 0.5 ? 100 * coarse / loose : double.NaN;
    }

    /// <summary>Families for a looser match: what a player digs looks alike within one.</summary>
    static string Family(string c) => c switch
    {
        Classes.Clay or Classes.Silt => "fine",
        Classes.Sand or Classes.Gravel => "coarse",
        Classes.Till or Classes.Colluvium or Classes.Weathered or "loam" => "mixed",
        Classes.Calcrete or Classes.Gypsum or Classes.Salt or Classes.Laterite => "crust",
        _ => c,
    };

    sealed class Score
    {
        public int N, DtbN, DtbWithin2, DtbCensoredN, DtbCensoredThin;
        public readonly List<double> DtbLog = new();
        public readonly int[] BandN = new int[3], BandExact = new int[3], BandFamily = new int[3];
        public readonly Dictionary<string, int[]> Presence = new(); // [both, earth only, reference only, neither]
        public readonly Dictionary<(string Ref, string Earth), int> Confusion = new();
        public readonly List<double> TopsoilLog = new();
    }

    static readonly (double Top, double Bottom)[] Bands = { (0, 1), (1, 5), (5, 20) };
    static readonly (string Cls, double Depth)[] Presences = { (Classes.Clay, 5), (Classes.Peat, 2), (Classes.Sand, 5), (Classes.Gravel, 5), (Classes.Till, 5) };

    /// <summary>"calibration", "validation" or null (every point).</summary>
    public static string Half;

    public static int Run(World w, string file, string outDir, int max)
    {
        Directory.CreateDirectory(outDir);
        var points = Read(file);
        Console.WriteLine($"{points.Count} reference points in {file}");
        // thin: at most 3 points per 0.05° cell, in a fixed shuffled order, then at most max overall
        var rnd = new Random(1318);
        var thinned = points.OrderBy(_ => rnd.Next()).GroupBy(p => ((int)Math.Floor(p.Lat * 20), (int)Math.Floor(p.Lon * 20), p.Source))
            .SelectMany(g => g.Take(3)).Take(max).ToList();
        Console.WriteLine($"{thinned.Count} after thinning (3 per 0.05° cell and source, at most {max})");
        // ground rules 3 (phase 1): settings are fitted on one half of the 1° blocks and judged on the other, alternating
        // like a chessboard (plan section 6.3), so a score is never measured on the points it was tuned on
        if (Half != null)
        {
            thinned = thinned.Where(p => (((int)Math.Floor(p.Lat) + (int)Math.Floor(p.Lon)) & 1) == (Half == "calibration" ? 0 : 1)).ToList();
            Console.WriteLine($"{thinned.Count} in the {Half} half (1° blocks alternating)");
        }
        var bySource = new ConcurrentDictionary<string, Score>();
        var byKind = new ConcurrentDictionary<string, Score>();
        var lines = new ConcurrentBag<string>();
        // by 1° cell (a GLO-90 tile), so heights and ground tiles are read once per cell
        var cells = thinned.GroupBy(p => ((int)Math.Floor(p.Lat), (int)Math.Floor(p.Lon))).Select(g => g.ToList()).ToList();
        Parallel.ForEach(cells, cell =>
        {
            foreach (var pt in cell) ScoreOne(pt);
        });
        void ScoreOne(Point pt)
        {
            var place = w.PlaceAt(pt.Lat, pt.Lon, true);
            var e = w.Build(pt.Lat, pt.Lon, place);
            if (e == null) return;
            string kind = Landscape.Kind(w, pt.Lat, pt.Lon, place, e.Sample.Frozen);
            var reference = new Profile { Lat = pt.Lat, Lon = pt.Lon };
            reference.Layers.AddRange(pt.Layers);
            var bands = new string[6];
            foreach (var sc in new[] { bySource.GetOrAdd(pt.Source, _ => new Score()), byKind.GetOrAdd(pt.Source + " | " + kind, _ => new Score()) })
                lock (sc) Add(sc, pt, reference, e, bands);
            lines.Add(string.Join(",", pt.Id, pt.Source, pt.Lat.ToString("0.#####"), pt.Lon.ToString("0.#####"), kind,
                double.IsNaN(pt.Dtb) ? "" : pt.Dtb.ToString("0.##"), pt.Censored ? "1" : "0", e.CoverMetres.ToString("0.##"),
                e.Sample.Cover, string.Join(",", bands), e.Sample.Soil ?? "", double.IsNaN(e.Sample.Clay) ? "" : e.Sample.Clay.ToString("0.#"),
                place.Elevation.ToString("0.#"), w.Model.Data.TryNumber("shoreline_m", pt.Lat, pt.Lon, out double hk, out _) ? hk.ToString("0.#") : "",
                RiverColumns(w, pt.Lat, pt.Lon, place.Elevation), Number(w, "sand_deep_pct", pt), Number(w, "clay_deep_pct", pt), Number(w, "stones_deep_pct", pt),
                Pct(!double.IsNaN(pt.CoarsePct) ? pt.CoarsePct : CoarseShare(reference)), Pct(CoarseShare(e)),
                place.HasRelief ? place.Relief.ToString("0.#") : "", place.HasRelief ? place.Slope.ToString("0.###") : "",
                place.PeatShare.ToString("0.###")));
        }
        File.WriteAllLines(Path.Combine(outDir, "points.csv"),
            new[] { "id,source,lat,lon,kind,dtb_ref,dtb_censored,cover_earth,recipe,ref_0_1,earth_0_1,ref_1_5,earth_1_5,ref_5_20,earth_5_20,soil,clay_pct,elev,shoreline_m,river_m,above_river_m,river_q,sand_deep_pct,clay_deep_pct,stones_deep_pct,ref_coarse_7_5,earth_coarse_7_5,relief,slope,peatland" }
            .Concat(lines.OrderBy(l => l, StringComparer.Ordinal)));
        var report = new StringBuilder();
        foreach (var kv in bySource.OrderBy(k => k.Key)) Print(report, "Source " + kv.Key, kv.Value, true);
        report.AppendLine("\n== By kind of landscape (ice / frozen / climate / landform), at least 200 points");
        foreach (var kv in byKind.Where(k => k.Value.N >= 200).OrderByDescending(k => k.Value.N)) Print(report, kv.Key, kv.Value, false);
        File.WriteAllText(Path.Combine(outDir, "scores.txt"), report.ToString());
        Console.Write(report);
        return 0;
    }

    /// <summary>The nearest of Earth's rivers within 10 km: distance (m), the place's height above its water (m), discharge.</summary>
    static string RiverColumns(World w, double lat, double lon, double elev)
        => w.Rivers != null && w.Rivers.Nearest(lat, lon, 10000, out var h)
            ? string.Join(",", h.Metres.ToString("0"), (elev - h.Level).ToString("0.#"), h.Q.ToString("0.#")) : ",,";

    static string Pct(double v) => double.IsNaN(v) ? "" : v.ToString("0.#");

    /// <summary>A number field of the ground tiles at the point, empty where none answers.</summary>
    static string Number(World w, string field, Point pt) => w.Model.Data.TryNumber(field, pt.Lat, pt.Lon, out double v, out _) ? v.ToString("0.#") : "";

    static void Add(Score s, Point pt, Profile reference, Profile e, string[] bands)
    {
        s.N++;
        double cover = e.CoverMetres;
        if (!double.IsNaN(pt.Dtb))
        {
            if (!pt.Censored)
            {
                s.DtbN++;
                double l = Math.Log2(Math.Max(0.1, cover) / Math.Max(0.1, pt.Dtb));
                s.DtbLog.Add(l);
                if (Math.Abs(l) <= 1) s.DtbWithin2++;
            }
            else { s.DtbCensoredN++; if (cover < pt.Dtb) s.DtbCensoredThin++; }
        }
        for (int b = 0; b < Bands.Length; b++)
        {
            var (top, bottom) = Bands[b];
            double covered = pt.Layers.Where(l => l.Class != Classes.Unknown).Sum(l => Math.Max(0, Math.Min(bottom, l.Bottom) - Math.Max(top, l.Top)));
            if (covered < 0.8 * (bottom - top)) continue;
            string r = reference.MainClass(top, bottom, Classes.Topsoil, Classes.Unknown), m = e.MainClass(top, bottom, Classes.Topsoil);
            if (r == null || m == null) continue;
            bands[2 * b] = r; bands[2 * b + 1] = m;
            s.BandN[b]++;
            if (r == m) s.BandExact[b]++;
            if (Family(r) == Family(m)) s.BandFamily[b]++;
            s.Confusion[(r, m)] = s.Confusion.GetValueOrDefault((r, m)) + 1;
        }
        double deepest = pt.Layers.Count > 0 ? pt.Layers.Max(l => l.Bottom) : 0;
        foreach (var (cls, depth) in Presences)
        {
            if (deepest < depth * 0.8) continue;
            bool rp = reference.HasWithin(cls, depth, 0.1), ep = e.HasWithin(cls, depth, 0.1);
            if (!s.Presence.TryGetValue(cls, out var c)) s.Presence[cls] = c = new int[4];
            c[rp && ep ? 0 : ep ? 1 : rp ? 2 : 3]++;
        }
        if (!double.IsNaN(pt.TopsoilM) && pt.TopsoilM > 0)
        {
            double et = e.Layers.Where(l => l.Class == Classes.Topsoil).Sum(l => l.Bottom - l.Top);
            s.TopsoilLog.Add(Math.Log2(Math.Max(0.02, et) / pt.TopsoilM));
        }
    }

    static void Print(StringBuilder o, string title, Score s, bool full)
    {
        o.AppendLine($"\n== {title}: {s.N} points");
        if (s.DtbN > 0)
        {
            var l = s.DtbLog.OrderBy(x => x).ToList();
            o.AppendLine($"  depth to bedrock, {s.DtbN} holes that reached it: Earth within a factor 2 at {100.0 * s.DtbWithin2 / s.DtbN:0}%, median Earth/measured x{Math.Pow(2, l[l.Count / 2]):0.00} (quartiles x{Math.Pow(2, l[l.Count / 4]):0.00} to x{Math.Pow(2, l[3 * l.Count / 4]):0.00})");
        }
        if (s.DtbCensoredN > 0) o.AppendLine($"  {s.DtbCensoredN} holes ended in loose ground: Earth's cover thinner than the hole at {100.0 * s.DtbCensoredThin / s.DtbCensoredN:0}%");
        for (int b = 0; b < Bands.Length; b++)
            if (s.BandN[b] > 0) o.AppendLine($"  main class {Bands[b].Top}-{Bands[b].Bottom} m (below topsoil): same class {100.0 * s.BandExact[b] / s.BandN[b]:0}%, same family {100.0 * s.BandFamily[b] / s.BandN[b]:0}% of {s.BandN[b]}");
        foreach (var kv in s.Presence)
        {
            var c = kv.Value; int refYes = c[0] + c[2], earthYes = c[0] + c[1];
            o.AppendLine($"  {kv.Key} within {Presences.First(p => p.Cls == kv.Key).Depth} m: measured in {refYes}, Earth in {earthYes}, both {c[0]} (Earth finds {(refYes == 0 ? 0 : 100.0 * c[0] / refYes):0}% of the measured; {(earthYes == 0 ? 0 : 100.0 * c[0] / earthYes):0}% of Earth's are measured) of {c.Sum()}");
        }
        if (s.TopsoilLog.Count > 0)
        {
            var l = s.TopsoilLog.OrderBy(x => x).ToList();
            o.AppendLine($"  topsoil thickness, {l.Count} profiles: median Earth/measured x{Math.Pow(2, l[l.Count / 2]):0.00}");
        }
        if (full && s.Confusion.Count > 0)
        {
            // ties in name order: the counts are filled in parallel, so their order alone would differ run to run
            o.AppendLine("  what Earth puts where the measured column has (all bands, most common first):");
            foreach (var g in s.Confusion.GroupBy(k => k.Key.Ref).OrderByDescending(g => g.Sum(x => x.Value)).ThenBy(g => g.Key, StringComparer.Ordinal).Take(10))
            {
                int tot = g.Sum(x => x.Value);
                o.AppendLine($"    {g.Key,-10} ({tot}): " + string.Join(", ", g.OrderByDescending(x => x.Value).ThenBy(x => x.Key.Earth, StringComparer.Ordinal).Take(5).Select(x => $"{x.Key.Earth} {100.0 * x.Value / tot:0}%")));
            }
        }
    }

    static List<Point> Read(string file)
    {
        var list = new List<Point>();
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = line.Split(',');
            if (f.Length < 8) continue;
            var layers = new List<Layer>();
            foreach (var part in f[6].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.IndexOf(':'), dash = part.IndexOf('-');
                if (colon < 0 || dash <= 0 || dash > colon) continue;
                if (!double.TryParse(part[..dash], NumberStyles.Float, CultureInfo.InvariantCulture, out double top)
                    || !double.TryParse(part[(dash + 1)..colon], NumberStyles.Float, CultureInfo.InvariantCulture, out double bottom)) continue;
                if (bottom > top) layers.Add(new Layer(top, bottom, part[(colon + 1)..], null));
            }
            double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
            double lat = Num(f[2]), lon = Num(f[3]);
            if (double.IsNaN(lat) || double.IsNaN(lon)) continue;
            list.Add(new Point(f[0], f[1], lat, lon, Num(f[4]), f[5] == "1", layers, Num(f[7]), f.Length > 8 ? Num(f[8]) : double.NaN));
        }
        return list;
    }
}
