namespace EarthMap.Core
{
    /// <summary>
    /// A box [west, south, east, north] in degrees, as the range files write them (tree and fauna envelopes, 1318 losses).
    /// West greater than east crosses the 180° line. Read and checked in one place: four finite numbers, south not above north.
    /// </summary>
    public readonly struct GeoBox
    {
        public readonly double West, South, East, North;

        public GeoBox(double west, double south, double east, double north) { West = west; South = south; East = east; North = north; }

        /// <summary>The box of a range file's four numbers, or false when they are not four finite numbers with south not
        /// above north.</summary>
        public static bool TryFrom(double[] b, out GeoBox box)
        {
            box = default;
            if (b == null || b.Length != 4 || !double.IsFinite(b[0]) || !double.IsFinite(b[1]) || !double.IsFinite(b[2]) || !double.IsFinite(b[3]) || b[1] > b[3]) return false;
            box = new GeoBox(b[0], b[1], b[2], b[3]);
            return true;
        }

        /// <summary>The boxes of a list (null for none), or null and false when one is not a box.</summary>
        public static bool TryFrom(double[][] list, out GeoBox[] boxes)
        {
            boxes = null;
            if (list == null) return true;
            var result = new GeoBox[list.Length];
            for (int i = 0; i < list.Length; i++) if (!TryFrom(list[i], out result[i])) return false;
            boxes = result;
            return true;
        }

        public bool Contains(double lat, double lon) => lat >= South && lat <= North && (West <= East ? lon >= West && lon <= East : lon >= West || lon <= East);

        /// <summary>Whether any of the boxes holds the point (false for none).</summary>
        public static bool Any(GeoBox[] boxes, double lat, double lon)
        {
            if (boxes == null) return false;
            foreach (var b in boxes) if (b.Contains(lat, lon)) return true;
            return false;
        }
    }
}
