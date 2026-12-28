using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class GroundCondition
    {
        sealed class Test { public string Field; public HashSet<string> Values; public double Min = double.NegativeInfinity, Max = double.PositiveInfinity; }
        GroundCondition[] anyOf; double[][] areas; Test[] tests; double[] elevation, absLat, relief, slope, rules, temperature; HashSet<string> surfaces; bool? nearRiver;

        public static GroundCondition Parse(JsonElement e)
        {
            static double[] Pair(JsonElement a) => new[] { a[0].GetDouble(), a[1].GetDouble() };
            static Test TestOf(JsonElement t) => new Test
            {
                Field = t.GetProperty("field").GetString(),
                Values = t.TryGetProperty("values", out var vs) ? new HashSet<string>(vs.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal) : null,
                Min = t.TryGetProperty("min", out var mn) ? mn.GetDouble() : double.NegativeInfinity,
                Max = t.TryGetProperty("max", out var mx) ? mx.GetDouble() : double.PositiveInfinity,
            };
            var tests = new List<Test>();
            if (e.TryGetProperty("field", out _)) tests.Add(TestOf(e));
            if (e.TryGetProperty("fields", out var fs)) tests.AddRange(fs.EnumerateArray().Select(TestOf));
            return new GroundCondition
            {
                areas = e.TryGetProperty("areas", out var ar) ? ar.EnumerateArray().Select(a => a.EnumerateArray().Select(x => x.GetDouble()).ToArray()).ToArray() : null,
                tests = tests.ToArray(),
                elevation = e.TryGetProperty("elevation", out var el) ? Pair(el) : null,
                absLat = e.TryGetProperty("absLat", out var al) ? Pair(al) : null,
                relief = e.TryGetProperty("relief", out var rl) ? Pair(rl) : null,
                slope = e.TryGetProperty("slope", out var sl) ? Pair(sl) : null,
                rules = e.TryGetProperty("rules", out var ru) ? Pair(ru) : null,
                temperature = e.TryGetProperty("temperature", out var te) ? Pair(te) : null,
                anyOf = e.TryGetProperty("anyOf", out var ao) ? ao.EnumerateArray().Select(Parse).ToArray() : null,
                surfaces = e.TryGetProperty("surface", out var sf) ? new HashSet<string>(sf.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal) : null,
                nearRiver = e.TryGetProperty("nearRiver", out var nr) ? nr.GetBoolean() : null,
            };
        }

        internal static (string Name, GroundCondition When, string[] Sources, HashSet<string> Filter,
            double Scale, double MinMetres, double MaxMetres) ParseThicknessRule(JsonElement t, string filterKey) => (
                t.GetProperty("name").GetString(),
                Parse(t),
                t.TryGetProperty("sources", out var so) ? so.EnumerateArray().Select(x => x.GetString()).ToArray() : null,
                t.TryGetProperty(filterKey, out var fs) ? new HashSet<string>(fs.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal) : null,
                t.TryGetProperty("scale", out var sc) ? sc.GetDouble() : 1,
                t.TryGetProperty("minMetres", out var tn) ? tn.GetDouble() : 0,
                t.TryGetProperty("maxMetres", out var tx) ? tx.GetDouble() : double.PositiveInfinity
            );

        internal bool TryThicknessCorrection(string name, string[] sources, double scale, double minMetres, double maxMetres,
            GroundData data, long seed, double lat, double lon, in GroundPlace place, string soil, string qSource,
            ref double metres, ref string appliedRule)
        {
            if (sources != null && (qSource == null || !NamesAny(qSource, sources))) return false;
            if (!Holds(data, seed, lat, lon, place, soil)) return false;
            metres = Math.Clamp(metres * scale, minMetres, Math.Max(minMetres, maxMetres));
            appliedRule = name;
            return true;
        }

        static bool NamesAny(string source, string[] names)
        {
            foreach (string n in names) if (source.Contains(n, StringComparison.Ordinal)) return true;
            return false;
        }

        public bool Holds(GroundData data, long seed, double lat, double lon, in GroundPlace p, string soil)
        {
            // plain loops here and below: this runs for every column of every chunk, and a lambda would allocate each time
            if (areas != null)
            {
                bool inArea = false;
                foreach (var b in areas) if (lon >= b[0] && lon < b[2] && lat >= b[1] && lat < b[3]) { inArea = true; break; }
                if (!inArea) return false;
            }
            if (rules != null && !(p.GroundRules >= rules[0] && p.GroundRules < rules[1])) return false;
            if (temperature != null && !(p.HasTemperature && p.TMean >= temperature[0] && p.TMean < temperature[1])) return false;
            if (absLat != null && (Math.Abs(lat) < absLat[0] || Math.Abs(lat) >= absLat[1])) return false;
            if (elevation != null && !(p.Elevation >= elevation[0] && p.Elevation < elevation[1])) return false;
            if (surfaces != null && !surfaces.Contains(p.SurfaceName)) return false;
            if (nearRiver != null && p.NearRiver != nearRiver.Value) return false;
            // relief and slope: unknown (no terrain, tests) never matches
            if (relief != null && !(p.HasRelief && p.Relief >= relief[0] && p.Relief < relief[1])) return false;
            if (slope != null && !(p.HasRelief && p.Slope >= slope[0] && p.Slope < slope[1])) return false;
            if (anyOf != null)
            {
                bool any = false;
                foreach (var c in anyOf) if (c.Holds(data, seed, lat, lon, p, soil)) { any = true; break; }
                if (!any) return false;
            }
            foreach (var t in tests)
            {
                if (t.Values != null)
                {
                    string v = soil;
                    if (t.Field != GroundFields.Soil) data.TryCategory(t.Field, lat, lon, seed, out v, out _);
                    if (v == null || !t.Values.Contains(v)) return false;
                }
                else if (!data.TryNumber(t.Field, lat, lon, out double x, out _) || x < t.Min || x >= t.Max) return false;
            }
            return true;
        }
    }
}
