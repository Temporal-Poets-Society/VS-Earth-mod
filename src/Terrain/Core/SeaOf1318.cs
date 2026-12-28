using System;
using System.Threading;

namespace EarthMap.Core
{
    /// <summary>
    /// The sea of 1318 (works rules 3, EA-0042) for TerrainModel: whether a place in no area lies between its parts, and how far
    /// it is to the land of 1318. From the works' areas and the big land's outlines alone; the searches' answers are kept per
    /// thread, since neighbouring columns ask about the same places.
    /// </summary>
    internal sealed class SeaOf1318
    {
        readonly LakeOutlineLayer works;
        readonly CoastLayer coasts;
        readonly EarthGeometry geo;
        // the number the threads' answers are kept by: not the object, so a pool thread doesn't keep a closed world's layers
        // alive (ER-22, T-3)
        readonly long id = Interlocked.Increment(ref made);
        static long made;

        public SeaOf1318(LakeOutlineLayer works, CoastLayer coasts, EarthGeometry geo)
        {
            this.works = works;
            this.coasts = coasts;
            this.geo = geo;
        }

        /// <summary>Whether it was made from these layers.</summary>
        public bool IsOf(LakeOutlineLayer works, CoastLayer coasts) => ReferenceEquals(this.works, works) && ReferenceEquals(this.coasts, coasts);

        /// <summary>
        /// Works rules 3: a place outside every SEA area, with a SEA area within the coast's reach both ways along one of four
        /// axes (and no LAND area first), lies between parts of the sea of 1318: the hit of that sea (Inside, Sea), its
        /// distance the nearer of the two. Elsewhere the hit as it was.
        /// </summary>
        public LakeOutlineLayer.Hit Enclosed(double lat, double lon, LakeOutlineLayer.Hit h, bool remember = true)
        {
            var cache = enclosedCache ??= new EnclosedEntry();
            if (cache.Set && cache.Lat == lat && cache.Lon == lon && cache.Owner == id) return cache.Hit;
            double reach = coasts.Reach, step = Math.Max(1, reach / 6);
            geo.FromGeo(lat, lon, out double x, out double z);
            double SeaAlong(double dx, double dz)
            {
                for (double t = step; t <= reach; t += step)
                {
                    var g = geo.ToGeo(x + dx * t, z + dz * t);
                    if (!works.InsideAt(g.Lat, g.Lon, out byte flags)) continue;
                    if ((flags & Works1318Data.Land) != 0) return double.NaN;
                    if ((flags & Works1318Data.Sea) != 0) return t;
                }
                return double.NaN;
            }
            var result = h;
            foreach (var (dx, dz) in EnclosedAxes)
            {
                double a = SeaAlong(dx, dz);
                if (double.IsNaN(a)) continue;
                double b = SeaAlong(-dx, -dz);
                if (double.IsNaN(b)) continue;
                result.Inside = true;
                result.Flags = Works1318Data.Sea;
                result.Dist = Math.Min(a, b);
                break;
            }
            // (EA-0095) a coast search's own points (IsLand) do not take the place of the column's answer
            // these hits are never lakes the area rules read: no layer is kept alive by this thread's cache
            // (Fable re-review of 5d25355)
            result.Owner = null;
            if (remember) { cache.Lat = lat; cache.Lon = lon; cache.Hit = result; cache.Owner = id; cache.Set = true; }
            return result;
        }

        // the four axes, made once (r = 0.70710678 as before)
        static readonly (double, double)[] EnclosedAxes = { (1.0, 0.0), (0.0, 1.0), (0.70710678, 0.70710678), (0.70710678, -0.70710678) };

        sealed class EnclosedEntry { public double Lat, Lon; public LakeOutlineLayer.Hit Hit; public long Owner; public bool Set; }
        [ThreadStatic] static EnclosedEntry enclosedCache;

        /// <summary>
        /// The distance (blocks) from a place in the sea of 1318 to its land, searched in rings up to the coast's reach (the
        /// reach where there is none), and at least <paramref name="near"/> (today's land, where nearer than the areas).
        /// </summary>
        public double LandDistance(double lat, double lon, double near, bool insideArea)
        {
            double reach = coasts.Reach, step = Math.Max(1, reach / 12);
            // (EA-0095) inside a SEA area itself (not one only enclosed by them): no edge of any area lies nearer than its Dist,
            // nor a side of its tile, so every point of a ring within both is in that same sea and no land of 1318: those
            // rings are passed over (the first ring that can hold land is searched as before)
            double clear = 0;
            if (insideArea)
            {
                var own = works.At(lat, lon);
                if (own.Covered && own.Inside && (own.Flags & Works1318Data.Sea) != 0 && (own.Flags & Works1318Data.Land) == 0)
                    clear = Math.Min(own.Dist, works.TileSideDistance(lat, lon)) - 0.01;
            }
            geo.FromGeo(lat, lon, out double x, out double z);
            double found = reach;
            var cells = LandCells();
            for (double r = Math.Max(step, near); r < reach && found >= reach; r += step)
            {
                if (r <= clear) continue;
                var ring = Rings[Math.Clamp((int)Math.Ceiling(2 * Math.PI * r / step), 8, MaxRingPoints)];
                foreach (var (cos, sin) in ring)
                    if (IsLand(cells, x + r * cos, z + r * sin)) { found = r; break; }
            }
            // the land found lies between the last ring and this one; never nearer than today's land
            return found >= reach ? reach : Math.Max(near, found - 0.5 * step);
        }

        /// <summary>
        /// Land of 1318: a LAND area of 0064, or the outline's land outside its SEA areas. The same answer as the works' hit and
        /// then the outline (EA-0095): the enclosure search can only make a place outside every area "inside the sea", so it is
        /// asked only where the outline has land, and its answer for a ring's point is not kept in place of the column's own.
        /// </summary>
        bool IsLand(double lat, double lon)
        {
            bool inside = works.InsideAt(lat, lon, out byte flags);
            if (inside && (flags & Works1318Data.Land) != 0) return true;
            if (inside && (flags & Works1318Data.Sea) != 0) return false;
            if (!coasts.LandAt(lat, lon)) return false;
            if (inside) return true;
            var h = works.At(lat, lon);
            if (h.Covered && !double.IsNaN(h.Level) && (h.Flags & Works1318Data.Sea) != 0)
            {
                var e = Enclosed(lat, lon, h, remember: false);
                if (e.Covered && e.Inside && (e.Flags & Works1318Data.Sea) != 0) return false;
            }
            return true;
        }

        /// <summary><see cref="IsLand(double, double)"/> at a world position, from its cell where the whole cell has one answer.</summary>
        internal bool IsLand(Cells cells, double x, double z)
        {
            int cx = (int)Math.Floor(x / cells.Side), cz = (int)Math.Floor(z / cells.Side);
            ref byte answer = ref cells.At(cx, cz);
            if (answer == Cells.New) answer = CellAnswer((cx + 0.5) * cells.Side, (cz + 0.5) * cells.Side, cells.Side);
            if (answer == Cells.Ask)
            {
                var g = geo.ToGeo(x, z);
                return IsLand(g.Lat, g.Lon);
            }
            return answer == Cells.Land;
        }

        /// <summary>
        /// The one answer of a square cell (blocks) around (x, z), or Ask: where no edge of an area or of the outline and no side of
        /// their tiles comes within its corners, and no two areas meet, every point of it lies in the same area and on the same
        /// side of the coast. Land that SEA areas may enclose is asked point by point.
        /// </summary>
        byte CellAnswer(double x, double z, double side)
        {
            double corner = side * 0.70710678118654757 + 0.01;
            var g = geo.ToGeo(x, z);
            if (Math.Min(works.TileSideDistance(g.Lat, g.Lon), coasts.TileSideDistance(g.Lat, g.Lon)) <= corner) return Cells.Ask;
            var h = works.At(g.Lat, g.Lon);
            if (h.Covered && (h.Dist <= corner || !works.OnePieceWithin(g.Lat, g.Lon, corner))) return Cells.Ask;
            if (h.Inside && (h.Flags & Works1318Data.Land) != 0) return Cells.Land;
            if (h.Inside && (h.Flags & Works1318Data.Sea) != 0) return Cells.Sea;
            double s = coasts.SignedDistance(g.Lat, g.Lon);
            if (double.IsNaN(s)) return Cells.Sea;
            if (Math.Abs(s) <= corner) return Cells.Ask;
            if (s < 0) return Cells.Sea;
            return h.Inside || !h.Covered ? Cells.Land : Cells.Ask;
        }

        /// <summary>This thread's cells of this sea.</summary>
        internal Cells LandCells() => Cells.Of(id, Math.Clamp(coasts.Reach / CellsPerReach, 1, 4));

        /// <summary>The cells a thread asked last, of one sea: neighbouring columns' rings meet the same ones.</summary>
        internal sealed class Cells
        {
            public const byte New = 0, Sea = 1, Land = 2, Ask = 3;
            const int Across = 128;
            [ThreadStatic] static Cells last;
            readonly long owner;
            readonly long[] keys = new long[Across * Across];
            readonly byte[] answers = new byte[Across * Across];
            public readonly double Side;

            Cells(long owner, double side) { this.owner = owner; Side = side; }

            public static Cells Of(long owner, double side) => last != null && last.owner == owner ? last : last = new Cells(owner, side);

            public ref byte At(int cx, int cz)
            {
                int slot = (cz & Across - 1) * Across + (cx & Across - 1);
                long key = (long)cx << 32 | (uint)cz;
                if (keys[slot] != key) { keys[slot] = key; answers[slot] = New; }
                return ref answers[slot];
            }
        }

        const int CellsPerReach = 16, MaxRingPoints = 32;
        // the points of a ring of n points on the unit circle
        static readonly (double Cos, double Sin)[][] Rings = MakeRings();
        static (double, double)[][] MakeRings()
        {
            var rings = new (double, double)[MaxRingPoints + 1][];
            for (int n = 1; n <= MaxRingPoints; n++)
            {
                rings[n] = new (double, double)[n];
                for (int k = 0; k < n; k++)
                {
                    double a = 2 * Math.PI * k / n;
                    rings[n][k] = (Math.Cos(a), Math.Sin(a));
                }
            }
            return rings;
        }
    }
}