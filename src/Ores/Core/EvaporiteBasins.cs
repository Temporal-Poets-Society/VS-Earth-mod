using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    public sealed class EvaporiteBasins
    {
        public sealed class Basin
        {
            public string Id, Name, Age, Src;
            /// <summary>Rings as lon, lat pairs, outer and holes alike (even-odd).</summary>
            public double[][] Rings;
            public double West, East, South, North;
            public override string ToString() => Id + " " + Name;
        }

        public readonly IReadOnlyList<Basin> Basins;

        public EvaporiteBasins(string json)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != 1) throw new FormatException("evaporite basins: version " + root.GetProperty("version") + " is not 1");
            var list = new List<Basin>();
            foreach (var e in root.GetProperty("basins").EnumerateArray())
            {
                var b = new Basin
                {
                    Id = e.GetProperty("id").GetString(), Name = e.GetProperty("name").GetString(),
                    Age = e.TryGetProperty("age", out var a) ? a.GetString() : null, Src = e.TryGetProperty("src", out var s) ? s.GetString() : null,
                    West = double.MaxValue, East = double.MinValue, South = double.MaxValue, North = double.MinValue,
                };
                var rings = new List<double[]>();
                foreach (var r in e.GetProperty("rings").EnumerateArray())
                {
                    var pts = new double[r.GetArrayLength()];
                    int i = 0;
                    foreach (var v in r.EnumerateArray()) pts[i++] = v.GetDouble();
                    if (pts.Length < 6 || pts.Length % 2 != 0) throw new FormatException("evaporite basin " + b.Id + ": a ring needs three or more lon, lat pairs");
                    for (int k = 0; k < pts.Length; k += 2)
                    {
                        b.West = Math.Min(b.West, pts[k]); b.East = Math.Max(b.East, pts[k]);
                        b.South = Math.Min(b.South, pts[k + 1]); b.North = Math.Max(b.North, pts[k + 1]);
                    }
                    rings.Add(pts);
                }
                if (rings.Count == 0) throw new FormatException("evaporite basin " + b.Id + " has no ring");
                b.Rings = rings.ToArray();
                list.Add(b);
            }
            Basins = list;
        }

        /// <summary>The basin a place lies in, null outside every basin.</summary>
        public Basin At(double lat, double lon)
        {
            foreach (var b in Basins)
            {
                if (lon < b.West || lon > b.East || lat < b.South || lat > b.North) continue;
                bool inside = false;
                foreach (var r in b.Rings)
                    for (int i = 0, j = r.Length - 2; i < r.Length; j = i, i += 2)
                        if ((r[i + 1] > lat) != (r[j + 1] > lat) && lon < (r[j] - r[i]) * (lat - r[i + 1]) / (r[j + 1] - r[i + 1]) + r[i]) inside = !inside;
                if (inside) return b;
            }
            return null;
        }
    }
}
