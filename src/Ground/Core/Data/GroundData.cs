using System;
using System.Collections.Generic;
using System.Threading;

namespace EarthMap.Core
{
    /// <summary>The highest-priority tile with a value at a position answers each field; nodata falls through.</summary>
    public sealed class GroundData
    {
        // Field names are salts: a field's length and first character set its category warp.
        const int CategorySaltBase = 4200, CategoryNameLengthWeight = 31, CategorySaltStride = 7;
        readonly Dictionary<string, List<(GroundTile Tile, GroundTile.Field Field, int Priority)>> byField;
        public readonly List<(GroundTile Tile, int Priority)> Tiles;
        readonly bool seamless, acrossDateLine, coded;
        readonly GroundData plain;
        readonly GroundData[] twins;

        public GroundData()
        {
            byField = new(StringComparer.Ordinal);
            Tiles = new();
            twins = new GroundData[4];
        }

        GroundData(GroundData of, bool acrossDateLine, bool coded)
        {
            byField = of.byField; Tiles = of.Tiles; plain = of; seamless = true; this.acrossDateLine = acrossDateLine; this.coded = coded;
        }

        /// <summary>The same tiles with categories and numbers sampled across tile edges for ground rules 3.</summary>
        public GroundData Seamless => SeamlessWith(false, false);

        /// <summary>As <see cref="Seamless"/>; ground rules 4 read the category warp across ±180° (<paramref name="acrossDateLine"/>,
        /// EA-0288) and interpolate log-coded numbers in their coded space, as the plain stack does (<paramref name="coded"/>, EA-0259).</summary>
        public GroundData SeamlessWith(bool acrossDateLine, bool coded)
        {
            if (plain != null) return plain.SeamlessWith(acrossDateLine, coded);
            int k = (acrossDateLine ? 1 : 0) + (coded ? 2 : 0);
            return Volatile.Read(ref twins[k]) ?? Interlocked.CompareExchange(ref twins[k], new GroundData(this, acrossDateLine, coded), null) ?? twins[k];
        }

        public void Add(GroundTile tile, int priority)
        {
            Tiles.Add((tile, priority));
            foreach (var f in tile.Fields)
            {
                if (!byField.TryGetValue(f.Name, out var list)) byField[f.Name] = list = new();
                int at = list.FindIndex(x => x.Priority < priority);   // after every tile of the same or higher priority
                list.Insert(at < 0 ? list.Count : at, (tile, f, priority));
            }
        }

        static readonly List<(GroundTile, GroundTile.Field, int)> none = new();
        public List<(GroundTile Tile, GroundTile.Field Field, int Priority)> Sources(string field) => byField.TryGetValue(field, out var l) ? l : none;

        /// <summary>Bilinearly interpolates a number from the highest-priority tile with data; seamless sampling crosses tile edges.
        /// A log-coded field (<see cref="GroundTile.Field.Log1p"/>): the plain stack and rules 4 interpolate the coded values and
        /// decode the mean; rules 3's seamless read (frozen) averages the decoded metres, which is larger where neighbours differ.</summary>
        public bool TryNumber(string field, double lat, double lon, out double value, out string source)
        {
            var list = Sources(field);
            foreach (var (t, f, p) in list)
            {
                if (f.Category) continue;
                if (!seamless) { if (t.TryLinear(f, lat, lon, out value)) { source = t.Name; return true; } continue; }
                if (!t.Contains(lat, lon)) continue;
                double fx = (lon - t.West) / t.Step - .5, fy = (t.North - lat) / t.Step - .5;
                int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                double tx = fx - x0, ty = fy - y0, sum = 0, weight = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        double w = (dx == 0 ? 1 - tx : tx) * (dy == 0 ? 1 - ty : ty);
                        if (w <= 0) continue;
                        double clat = t.North - (y0 + dy + .5) * t.Step, clon = t.West + (x0 + dx + .5) * t.Step;
                        if (clon >= 180) clon -= 360; else if (clon < -180) clon += 360;
                        double v = coded ? CodedSetCell(list, t, f, p, clat, clon) : SetCell(list, t, f, p, clat, clon);
                        if (double.IsNaN(v)) continue;
                        sum += v * w; weight += w;
                    }
                if (weight < 1e-9) continue;
                value = sum / weight; source = t.Name;
                if (coded && f.Log1p) value = Math.Exp(value) - 1;
                return true;
            }
            value = double.NaN; source = null; return false;
        }

        static double SetCell(List<(GroundTile Tile, GroundTile.Field Field, int Priority)> list, GroundTile t, GroundTile.Field f, int priority, double lat, double lon)
        {
            if (t.TryCell(f, lat, lon, out double v)) return v;
            foreach (var (n, nf, np) in list)
                if (n != t && np == priority && n.Step == t.Step && !nf.Category && n.TryCell(nf, lat, lon, out v)) return v;
            return double.NaN;
        }

        /// <summary>A cell's value in <paramref name="f"/>'s coding: a neighbouring tile's cell of another coding is converted.</summary>
        static double CodedSetCell(List<(GroundTile Tile, GroundTile.Field Field, int Priority)> list, GroundTile t, GroundTile.Field f, int priority, double lat, double lon)
        {
            if (t.TryCellCoded(f, lat, lon, out double v)) return v;
            foreach (var (n, nf, np) in list)
                if (n != t && np == priority && n.Step == t.Step && !nf.Category && n.TryCellCoded(nf, lat, lon, out v))
                    return nf.Log1p == f.Log1p ? v : f.Log1p ? Math.Log(1 + v) : Math.Exp(v) - 1;
            return double.NaN;
        }

        public bool TryCategory(string field, double lat, double lon, long seed, out string name, out string source)
        {
            int salt = CategorySaltBase + (field.Length * CategoryNameLengthWeight + field[0]) * CategorySaltStride;
            var list = Sources(field);
            // the warp depends on the tile's cell size alone: worked out once for each size in the list, not for each tile
            double warpedFor = double.NaN, wt = 0, wl = 0;
            foreach (var (t, f, p) in list)
            {
                if (!f.Category) continue;
                if (t.Step != warpedFor) { t.Warp(lat, lon, seed, salt, acrossDateLine, out wt, out wl); warpedFor = t.Step; }
                if (!seamless) { if (t.TryCategory(f, lat, lon, wt, wl, out name)) { source = t.Name; return true; } continue; }
                if (t.Contains(wt, wl)) { if (t.CategoryAt(f, wt, wl, out name)) { source = t.Name; return true; } continue; }
                // the warp left this tile: the set's tile that holds the warped point answers in its turn; this one only at
                // the set's own edge, unwarped
                if (t.Contains(lat, lon) && !SetHolds(list, t, p, wt, wl) && t.CategoryAt(f, lat, lon, out name)) { source = t.Name; return true; }
            }
            name = null; source = null; return false;
        }

        /// <summary>Another tile of <paramref name="t"/>'s set (same priority and cell size) holds a position.</summary>
        static bool SetHolds(List<(GroundTile Tile, GroundTile.Field Field, int Priority)> list, GroundTile t, int priority, double lat, double lon)
        {
            foreach (var (n, nf, np) in list)
                if (n != t && np == priority && n.Step == t.Step && nf.Category && n.Contains(lat, lon)) return true;
            return false;
        }
    }
}
