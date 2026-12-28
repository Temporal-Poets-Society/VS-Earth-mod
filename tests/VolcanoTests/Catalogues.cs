using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace VolcanoTests
{
    /// <summary>
    /// (SU-0013 Vo, target.md 16.4) The two tables Vo moves out of code, as a canonical dump. It is the comparison's unit
    /// against the base's compiled-in arrays:
    /// - <c>EarthMap.Core.HoloceneCones.Peaks</c>, each row's Name, Lat, Lon, Height, Radius;
    /// - <c>EarthMap.Core.Geothermal.LavaLakes</c>, each row's Number, Name, Lat, Lon, RadiusM, CraterRadiusM, CraterDepthM,
    ///   SearchM.
    /// All reads are by reflection on a given assembly, so the same code dumps the tables of the test's own compile and of
    /// any other assembly that compiles Earth's Core (the targets, 16.4). Dump format, all little-endian:
    /// - the table's name (as a string), then its row count (int32);
    /// - per row, each field in the order above: a string as its UTF-8 byte length (int32) and the bytes (-1 for null); a
    ///   double as BitConverter.DoubleToInt64Bits; an int32.
    /// The dump's SHA-256 is the value compared (Pinned).
    /// </summary>
    static class Catalogues
    {
        public static readonly string[] PeakFields = { "Name", "Lat", "Lon", "Height", "Radius" };
        public static readonly string[] LakeFields = { "Number", "Name", "Lat", "Lon", "RadiusM", "CraterRadiusM", "CraterDepthM", "SearchM" };

        public sealed class Dump
        {
            public int Rows;
            public string Sha;
            public byte[] Bytes;
            /// <summary>Each row's own bytes, to name the first one that differs.</summary>
            public string[] RowText;
        }

        static Type Find(Assembly a, string name) => a.GetType(name, throwOnError: true);

        /// <summary>The cones' rows (HoloceneCones.Peaks) of an assembly.</summary>
        public static Dump Peaks(Assembly a)
        {
            var t = Find(a, "EarthMap.Core.HoloceneCones");
            var rows = (IList)t.GetField("Peaks", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            return Make("HoloceneCones.Peaks", rows, PeakFields);
        }

        /// <summary>The lava lakes' rows (Geothermal.LavaLakes) of an assembly.</summary>
        public static Dump Lakes(Assembly a)
        {
            var t = Find(a, "EarthMap.Core.Geothermal");
            var rows = (IList)t.GetField("LavaLakes", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            return Make("Geothermal.LavaLakes", rows, LakeFields);
        }

        static Dump Make(string table, IList rows, string[] fields)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, new UTF8Encoding(false));
            WriteString(w, table);
            w.Write(rows.Count);
            var text = new string[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var sb = new StringBuilder();
                foreach (string f in fields)
                {
                    object v = row == null ? null : row.GetType().GetField(f, BindingFlags.Public | BindingFlags.Instance)?.GetValue(row);
                    switch (v)
                    {
                        case string s: WriteString(w, s); sb.Append(s); break;
                        case double d: w.Write(BitConverter.DoubleToInt64Bits(d)); sb.Append(BitConverter.DoubleToInt64Bits(d).ToString("x16")); break;
                        case int n: w.Write(n); sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                        case null:
                            if (row == null) throw new InvalidDataException($"{table}: row {i} is null");
                            WriteString(w, null); sb.Append("null"); break;
                        default: throw new InvalidDataException($"{table}: field {f} is a {v.GetType().Name}, not a string, double or int");
                    }
                    sb.Append('|');
                }
                text[i] = sb.ToString();
            }
            w.Flush();
            var bytes = ms.ToArray();
            return new Dump { Rows = rows.Count, Bytes = bytes, Sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), RowText = text };
        }

        static void WriteString(BinaryWriter w, string s)
        {
            if (s == null) { w.Write(-1); return; }
            var b = Encoding.UTF8.GetBytes(s);
            w.Write(b.Length);
            w.Write(b);
        }

        /// <summary>
        /// Writes the two data files of 16.4's format from an assembly's tables (on the base: the compiled-in arrays): UTF-8
        /// without a BOM, LF, a final LF, the provenance lines, one header line, then one row per line in array order; each
        /// double as ToString("R", invariant), NaN as NaN; names with no tab, CR or LF (refused otherwise).
        /// </summary>
        public static void Write(Assembly a, string dir, string baseCommit)
        {
            Directory.CreateDirectory(dir);
            var cones = (IList)Find(a, "EarthMap.Core.HoloceneCones").GetField("Peaks").GetValue(null);
            var lakes = (IList)Find(a, "EarthMap.Core.Geothermal").GetField("LavaLakes").GetValue(null);
            var sb = new StringBuilder();
            sb.Append("# Holocene stratovolcano summits that mountain ecology reads (Earth's HoloceneCones). They change ecology only, never summit heights.\n");
            sb.Append("# Source: the SI/USGS Holocene list as adapted by Oregon State University Volcano World, https://volcano.oregonstate.edu/volcanoes-2 (retrieved 2026-10-30):\n");
            sb.Append("# all numeric, terrestrial stratovolcano records, not a selection of play-test sites. Historical source coordinates are approximate.\n");
            sb.Append("# Written by tests/VolcanoTests --write-catalogues from the compiled-in array of Earth " + baseCommit + " (SU-0013 step Vo, docs/architecture/target.md 16.4); no bake from the source yet (EA-0301).\n");
            sb.Append("# Columns: name, latitude and longitude (degrees), summit height (m). Each number is the shortest text that reads back to the same double.\n");
            sb.Append("name\tlat\tlon\theight\n");
            foreach (var p in cones)
            {
                sb.Append(Name(Get<string>(p, "Name"))).Append('\t').Append(R(Get<double>(p, "Lat"))).Append('\t').Append(R(Get<double>(p, "Lon")))
                    .Append('\t').Append(R(Get<double>(p, "Height"))).Append('\n');
                if (Get<double>(p, "Radius") != 3000) throw new InvalidDataException("a cone whose radius is not the default 3000: the file has no column for it");
            }
            File.WriteAllText(Path.Combine(dir, "holocene-cones-1.tsv"), sb.ToString(), new UTF8Encoding(false));

            sb.Clear();
            sb.Append("# The volcanoes with persistent lava lakes in the historical record (Earth's Geothermal.LavaLakes; decision 0057 part 2), by hand.\n");
            sb.Append("# Lake and crater radius and crater depth in metres; the vent is searched for within search_m of the GVP's place, or of lat/lon where\n");
            sb.Append("# the lake is elsewhere (NaN: at the GVP's place). Kilauea's lake is Halemaumau, in the southwest of its caldera; Ambrym's is Marum.\n");
            sb.Append("# Written by tests/VolcanoTests --write-catalogues from the compiled-in array of Earth " + baseCommit + " (SU-0013 step Vo, docs/architecture/target.md 16.4).\n");
            sb.Append("number\tname\tlat\tlon\tradius_m\tcrater_radius_m\tcrater_depth_m\tsearch_m\n");
            foreach (var l in lakes)
            {
                sb.Append(Get<int>(l, "Number").ToString(CultureInfo.InvariantCulture)).Append('\t').Append(Name(Get<string>(l, "Name")));
                foreach (string f in new[] { "Lat", "Lon", "RadiusM", "CraterRadiusM", "CraterDepthM", "SearchM" }) sb.Append('\t').Append(R(Get<double>(l, f)));
                sb.Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "lava-lakes-1.tsv"), sb.ToString(), new UTF8Encoding(false));
        }

        static T Get<T>(object row, string field) => (T)row.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance).GetValue(row);

        static string R(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsInfinity(d)) throw new InvalidDataException("an infinite value: the format has no token for it");
            string s = d.ToString("R", CultureInfo.InvariantCulture);
            if (BitConverter.DoubleToInt64Bits(double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture))
                != BitConverter.DoubleToInt64Bits(d)) throw new InvalidDataException(s + " does not read back to the same double");
            return s;
        }

        static string Name(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0) throw new InvalidDataException($"name '{s}' is empty or holds a tab or a line break");
            return s;
        }

        /// <summary>The rows as text lines (table, index, fields; doubles as bit patterns), the form of pinned/catalogue-rows.txt.</summary>
        public static string[] RowLines(Dump peaks, Dump lakes)
        {
            var lines = new string[peaks.Rows + lakes.Rows];
            for (int i = 0; i < peaks.Rows; i++) lines[i] = "cone\t" + i + "\t" + peaks.RowText[i];
            for (int i = 0; i < lakes.Rows; i++) lines[peaks.Rows + i] = "lake\t" + i + "\t" + lakes.RowText[i];
            return lines;
        }

        /// <summary>The first line that differs from the pinned rows (null when none).</summary>
        public static string FirstDifference(string[] got, string[] pinned)
        {
            for (int i = 0; i < Math.Max(got.Length, pinned.Length); i++)
            {
                string g = i < got.Length ? got[i] : "(none)", p = i < pinned.Length ? pinned[i] : "(none)";
                if (g != p) return $"line {i + 1}: pinned {p}; got {g}";
            }
            return null;
        }
    }
}
