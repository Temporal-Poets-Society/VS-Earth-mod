using System.Text.Json;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>The named places (places.json) against their expectations; a failing place is printed with its column.</summary>
static class Places
{
    public static int Run(World w, string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        int pass = 0, fail = 0;
        foreach (var e in doc.RootElement.GetProperty("places").EnumerateArray())
        {
            string name = e.GetProperty("name").GetString();
            double lat = e.GetProperty("lat").GetDouble(), lon = e.GetProperty("lon").GetDouble();
            bool river = e.TryGetProperty("river", out var r) && r.GetBoolean();
            var place = w.PlaceAt(lat, lon, true, river);
            var p = w.Build(lat, lon, place);
            var problems = new List<string>();
            if (p == null) problems.Add("no ground built");
            else
            {
                string main = p.MainClass(0, 5, Classes.Topsoil);
                if (e.TryGetProperty("main0to5", out var m) && !Strings(m).Contains(main)) problems.Add($"top 5 m mostly {main}, expected {string.Join("/", Strings(m))}");
                double cover = p.CoverMetres;
                if (e.TryGetProperty("coverMax", out var cx) && cover > cx.GetDouble()) problems.Add($"cover {cover:0.#} m, expected at most {cx.GetDouble()}");
                if (e.TryGetProperty("coverMin", out var cn) && cover < cn.GetDouble()) problems.Add($"cover {cover:0.#} m, expected at least {cn.GetDouble()}");
                string top = p.Fertility >= 0 ? GroundSoils.Fertility[p.Fertility] : "none";
                if (e.TryGetProperty("topsoil", out var ts) && !Strings(ts).Contains(top)) problems.Add($"topsoil {top}, expected {string.Join("/", Strings(ts))}");
                if (e.TryGetProperty("topsoilMin", out var tm))
                {
                    double t = p.Layers.Where(l => l.Class == Classes.Topsoil).Sum(l => l.Bottom - l.Top);
                    if (t < tm.GetDouble()) problems.Add($"topsoil {t:0.##} m thick, expected at least {tm.GetDouble()}");
                }
                foreach (var (key, depth) in new[] { ("has", 2.0), ("hasWithin5", 5.0), ("hasWithin10", 10.0) })
                    if (e.TryGetProperty(key, out var h))
                        foreach (var c in Strings(h)) if (!p.HasWithin(c, depth)) problems.Add($"no {c} within {depth} m");
                if (e.TryGetProperty("frozen", out var fz) && fz.GetBoolean() != p.Sample.Frozen) problems.Add($"frozen {p.Sample.Frozen}");
            }
            if (problems.Count == 0) pass++; else fail++;
            Console.WriteLine($"{(problems.Count == 0 ? "PASS" : "FAIL")} {name} ({lat}, {lon}{(river ? ", river valley" : "")})");
            if (p != null) Console.WriteLine($"     {p.Sample.Cover}, soil {p.Sample.Soil}: {p.Describe(8)}");
            foreach (var x in problems) Console.WriteLine("     - " + x);
        }
        Console.WriteLine($"named places: {pass} pass, {fail} fail");
        return 0; // phase 0 measures: failures are the baseline, not an error
    }

    static List<string> Strings(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()).ToList();
}
