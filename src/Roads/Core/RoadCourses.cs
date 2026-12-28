using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace EarthMap.Core
{
    public sealed class RoadCourses
    {
        // Frozen course shaping keeps saved worlds' road layouts.
        const double TileMargin = 0.75;
        const int WetSamplesPerBlock = 2, StraightenSearchFactor = 4, WetCountMargin = 1, OffWaterMaxHeightDifference = 3,
            WetStretchSearchPoints = 4, ShiftFixedDistanceDivisor = 2, ShiftTaperPerPoint = 1;

        public readonly RoadData Data;
        public readonly RoadRules Rules;
        readonly EarthGeometry geo;
        readonly RoadBridges.ColumnAt column;
        readonly Func<double, double, bool> keepCourse;
        // Lazy values prevent concurrent requests from duplicating a cached tile layout.
        readonly ConcurrentDictionary<int, Lazy<Segment[]>> tiles = new();
        // Rules 4: the straight bridges' plans, which take stretches off the roads and lay new ways; null before.
        readonly BridgePlans plans;
        // In blocks beyond a course.
        readonly double maxReach;
        long straightened, movedOffWater;

        /// <summary>A road column; Height is the top block's y, or -1 when unknown.</summary>
        public struct Cell
        {
            public byte Surface;
            public bool AlongZ;
            public short Height;
            public float Dist2;
        }

        readonly struct Segment
        {
            public readonly double X0, Z0, X1, Z1, Reach;
            public readonly byte Surface;
            public readonly short[] Heights;
            public readonly int Base, C0, Count, Dir;
            public readonly bool AlongZ;
            public Segment(double x0, double z0, double x1, double z1, double reach, byte surface, short[] heights, int bas, int c0, int count, int dir, bool alongZ)
            {
                X0 = x0; Z0 = z0; X1 = x1; Z1 = z1; Reach = reach; Surface = surface;
                Heights = heights; Base = bas; C0 = c0; Count = count; Dir = dir; AlongZ = alongZ;
            }
            public double MinX => Math.Min(X0, X1) - Reach;
            public double MaxX => Math.Max(X0, X1) + Reach;
            public double MinZ => Math.Min(Z0, Z1) - Reach;
            public double MaxZ => Math.Max(Z0, Z1) + Reach;
            public short HeightAt(int bx, int bz)
            {
                if (Heights == null) return -1;
                int i = ((AlongZ ? bz : bx) - C0) * Dir;
                return Heights[Base + Math.Clamp(i, 0, Count - 1)];
            }
        }

        /// <summary>The density level to keep; -1 keeps every road.</summary>
        public readonly int Level;

        public RoadCourses(RoadData data, RoadRules rules, EarthGeometry geo, RoadBridges.ColumnAt column = null, Func<double, double, bool> keepCourse = null, int level = -1)
            : this(data, rules, geo, column, keepCourse, level, column == null ? null : new RoadBridges(data, rules, geo, column, level)) { }

        /// <summary>The courses of roads led to these bridges; under rules 4 they share the bridges' plans.</summary>
        public RoadCourses(RoadData data, RoadRules rules, EarthGeometry geo, RoadBridges.ColumnAt column, Func<double, double, bool> keepCourse, int level, RoadBridges bridges)
        {
            plans = bridges?.Plans;
            Data = data;
            Rules = rules;
            this.geo = geo;
            this.column = column;
            this.keepCourse = keepCourse;
            Level = level;
            int widest = 1;
            foreach (var r in data.Roads) widest = Math.Max(widest, rules.For(r).Width);
            maxReach = (widest - 1) / 2.0 + TileMargin;
        }

        /// <summary>Road reach in blocks, including the column's extent to keep diagonal roads connected.</summary>
        public static double Reach(int width, double dx, double dz)
        {
            double len = Math.Sqrt(dx * dx + dz * dz);
            double h = len > 0 ? 0.5 * (Math.Abs(dx) + Math.Abs(dz)) / len : 0.5;
            return (width - 1) / 2.0 + h;
        }

        Segment[] Read(int tile)
        {
            var list = new List<Segment>();
            var run = new List<(double X, double Z)>();
            var fix = new List<bool>();
            var pieces = Data.Tile(tile);
            bool joinRules = Rules.Rules >= RoadRules.JoinRules;
            // before rules 5 a tile with no road of its own misses a new way from the next one (EA-0359)
            var near = plans == null || pieces.Length == 0 && !joinRules ? null : PlansNear(tile);
            var ends = joinRules ? EndsOf(pieces) : null;
            var joins = joinRules && column != null ? new RoadJoins() : null;
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = pieces[i];
                var way = Rules.For(Data.Roads[p.Road]);
                if (way.Surface == RoadRules.None) continue;
                if (near != null && CutsOf(near, tile, i) is { Count: > 0 } cuts)
                {
                    AddRests(list, p, way, cuts, ends, joins);
                    continue;
                }
                var crossing = new HashSet<int>();
                foreach (var c in p.Crossings) crossing.Add(c.Vertex);
                run.Clear();
                fix.Clear();
                double px = 0;
                for (int k = 0; k < p.Lon.Length; k++)
                {
                    geo.FromGeo(p.Lat[k], p.Lon[k], out double x, out double z);
                    // Joining across the ring seam would draw a road through the world.
                    if (k > 0 && (geo.AcrossSeam(px, x) || !RoadData.Kept(p, k - 1, Level)))
                    {
                        Lay(run, fix, way);
                        run.Clear();
                        fix.Clear();
                    }
                    px = x;
                    bool fixedHere = k == 0 || k == p.Lon.Length - 1 || crossing.Contains(k) || ends?.Contains((p.Lon[k], p.Lat[k])) == true || keepCourse?.Invoke(x, z) == true;
                    if (run.Count > 0 && run[^1].X == x && run[^1].Z == z) fix[^1] |= fixedHere;
                    else
                    {
                        run.Add((x, z));
                        fix.Add(fixedHere);
                    }
                }
                Lay(run, fix, way);
            }
            joins?.LayAll((r, heights) => AddRun(list, r.Points, r.Fixed, r.Way, r.StartY, r.EndY, r.LevelStart, r.LevelEnd, heights));
            if (near != null)
                foreach (var plan in near)
                    foreach (var way in plan.Ways) AddNewWay(list, way, tile);
            return list.ToArray();

            void Lay(List<(double X, double Z)> points, List<bool> fixedAt, RoadRules.Way way)
            {
                if (joins != null) joins.Add(new(new(points), new(fixedAt), way, -1, -1));
                else AddRun(list, points, fixedAt, way);
            }
        }

        // Where the laid roads of a tile end. A road keeps these points of its course: neither straightening nor water takes it off
        // the road that ends there (EA-0356).
        HashSet<(double Lon, double Lat)> EndsOf(RoadData.Piece[] pieces)
        {
            var ends = new HashSet<(double, double)>();
            foreach (var p in pieces)
            {
                if (Rules.For(Data.Roads[p.Road]).Surface == RoadRules.None) continue;
                for (int k = 0; k < p.Lon.Length; k++)
                {
                    bool before = k > 0 && RoadData.Kept(p, k - 1, Level), after = k + 1 < p.Lon.Length && RoadData.Kept(p, k, Level);
                    if (before != after) ends.Add((p.Lon[k], p.Lat[k]));
                }
            }
            return ends;
        }

        List<BridgePlan> PlansNear(int tile)
        {
            // a hair short of the next tile, which at the ring's seam is at its other end
            const double whole = 1 - 1e-9;
            double lon = Data.West + tile % Data.Cols, lat = Data.South + tile / Data.Cols;
            geo.FromGeo(lat, lon, out double x0, out double z0);
            geo.FromGeo(lat + whole, lon + whole, out double x1, out double z1);
            return new(plans.Near(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1)));
        }

        static List<BridgePlan.Cut> CutsOf(List<BridgePlan> near, int tile, int piece)
        {
            var cuts = new List<BridgePlan.Cut>();
            foreach (var plan in near)
                foreach (var c in plan.Cuts) if (c.Tile == tile && c.Piece == piece) cuts.Add(c);
            cuts.Sort((a, b) => a.From.CompareTo(b.From));
            return cuts;
        }

        // What the plans leave of a piece, each rest a run of its own that meets its new way at the way's height.
        void AddRests(List<Segment> list, RoadData.Piece p, RoadRules.Way way, List<BridgePlan.Cut> cuts, HashSet<(double Lon, double Lat)> ends, RoadJoins joins)
        {
            var along = RoadLine.Along(p, geo);
            double from = 0;
            var start = BridgePlan.Joint.None;
            for (int c = 0; c <= cuts.Count; c++)
            {
                AddRest(from, c < cuts.Count ? cuts[c].From : along[^1], start, c < cuts.Count ? cuts[c].Start : BridgePlan.Joint.None);
                if (c < cuts.Count && cuts[c].To >= from) (from, start) = (cuts[c].To, cuts[c].End);
            }

            void AddRest(double a, double b, BridgePlan.Joint first, BridgePlan.Joint last)
            {
                if (b - a <= RoadsToFeet.Hair) return;
                var run = new List<(double X, double Z)>();
                var fix = new List<bool>();
                int startY = -1;
                for (int k = 0; k < along.Length; k++)
                {
                    geo.FromGeo(p.Lat[k], p.Lon[k], out double x, out double z);
                    if (k > 0 && along[k] > a && along[k - 1] < b)
                    {
                        geo.FromGeo(p.Lat[k - 1], p.Lon[k - 1], out double px, out double pz);
                        bool laid = !geo.AcrossSeam(px, x) && RoadData.Kept(p, k - 1, Level);
                        if (!laid) { End(-1); continue; }
                        if (run.Count == 0)
                        {
                            bool atJoint = along[k - 1] <= a && first.Y >= 0;
                            Add(atJoint ? (first.X, first.Z) : On(Math.Max(a, along[k - 1])), true);
                            startY = atJoint ? first.Y : -1;
                        }
                        if (along[k] < b) Add((x, z), p.Crossings.Length > 0 && Array.Exists(p.Crossings, c => c.Vertex == k)
                            || ends?.Contains((p.Lon[k], p.Lat[k])) == true || keepCourse?.Invoke(x, z) == true);
                        else { Add(last.Y >= 0 ? (last.X, last.Z) : On(b), true); End(last.Y); return; }

                        (double, double) On(double t) => (px + (x - px) * (t - along[k - 1]) / (along[k] - along[k - 1]), pz + (z - pz) * (t - along[k - 1]) / (along[k] - along[k - 1]));
                    }
                }
                End(-1);

                void Add((double X, double Z) point, bool fixedHere)
                {
                    if (run.Count > 0 && run[^1] == point) { fix[^1] |= fixedHere; return; }
                    run.Add(point);
                    fix.Add(fixedHere);
                }
                void End(int endY)
                {
                    if (joins != null) joins.Add(new(run, fix, way, startY, endY));
                    else AddRun(list, run, fix, way, startY, endY);
                    run = new();
                    fix = new();
                    startY = -1;
                }
            }
        }

        // A way is in every tile one of its stretches touches, so that a chunk sees it from either side of a tile's edge.
        void AddNewWay(List<Segment> list, BridgePlan.NewWay w, int tile)
        {
            var segs = new List<(int A, int Base, int C0, int Count, int Dir, bool AlongZ)>();
            StationsAlong(w.Points, segs);
            foreach (var s in segs)
            {
                var (a, b) = (w.Points[s.A], w.Points[s.A + 1]);
                var segment = new Segment(a.X, a.Z, b.X, b.Z, Reach(w.Way.Width, b.X - a.X, b.Z - a.Z), w.Way.Surface, w.Heights, s.Base, s.C0, s.Count, s.Dir, s.AlongZ);
                foreach (int t in RoadData.TilesIn(Data, geo, segment.MinX, segment.MinZ, segment.MaxX, segment.MaxZ, 0, true))
                    if (t == tile) { list.Add(segment); break; }
            }
        }

        void AddRun(List<Segment> list, List<(double X, double Z)> run, List<bool> fix, RoadRules.Way way, int startY = -1, int endY = -1,
            int levelStart = 1, int levelEnd = 1, Dictionary<(double X, double Z), int> joinHeights = null)
        {
            if (run.Count < 2) return;
            fix[0] = fix[^1] = true;
            IReadOnlyList<(double X, double Z)> pts = run;
            IReadOnlyList<bool> fixedAt = fix;
            if (column != null && Rules.MaxChord > 0)
            {
                var wet = WetAlong(run);
                var keep = Straighten(run, fix, Rules.MaxChord, Rules.MinRatio, Rules.SharpTurn, Rules.ShortLeg, (i, j) => ChordOk(run[i], run[j], wet, i, j));
                if (keep.Count < run.Count)
                {
                    System.Threading.Interlocked.Add(ref straightened, run.Count - keep.Count);
                    var s = new List<(double X, double Z)>(keep.Count);
                    var f = new List<bool>(keep.Count);
                    foreach (int k in keep) { s.Add(run[k]); f.Add(fix[k]); }
                    pts = s;
                    fixedAt = f;
                }
            }
            if (column != null && Rules.OffShift > 0)
            {
                var moved = KeepOffWater(pts, fixedAt, Reach(way.Width, 1, 0), Rules.OffSpacing, Rules.OffShift, (x, z) => { var (t, w) = column(x, z); return w > t; },
                    (x, z) => column(x, z).Top, out int shifted);
                if (shifted > 0) System.Threading.Interlocked.Add(ref movedOffWater, shifted);
                pts = moved;
            }
            var segs = new List<(int A, int Base, int C0, int Count, int Dir, bool AlongZ)>();
            var stations = StationsAlong(pts, segs);
            short[] heights = null;
            if (column != null && stations.Count > 0)
            {
                var ground = new int[stations.Count];
                var water = new int[stations.Count];
                var byBridge = new bool[stations.Count];
                for (int i = 0; i < stations.Count; i++)
                {
                    var (top, w) = column((int)Math.Floor(stations[i].X), (int)Math.Floor(stations[i].Z));
                    ground[i] = top;
                    water[i] = w;
                    // Bridge approaches, rather than fords, determine heights here.
                    if (w > top) byBridge[i] = keepCourse?.Invoke(stations[i].X, stations[i].Z) == true;
                }
                heights = RoadProfile.Of(ground, water, byBridge, Rules.Smooth, Rules.Flatten, Rules.FordRun, Rules.FordMaxDrop, startY, endY, levelStart, levelEnd);
            }
            foreach (var s in segs)
            {
                var a = pts[s.A];
                var b = pts[s.A + 1];
                if (heights != null && joinHeights != null && s.A > 0) joinHeights[a] = heights[s.Base];
                list.Add(new Segment(a.X, a.Z, b.X, b.Z, Reach(way.Width, b.X - a.X, b.Z - a.Z), way.Surface, heights, s.Base, s.C0, s.Count, s.Dir, s.AlongZ));
            }
        }

        /// <summary>A line's stations, one for each column along x or z, whichever each segment runs along more.</summary>
        internal static List<(double X, double Z)> StationsAlong(IReadOnlyList<(double X, double Z)> pts, List<(int A, int Base, int C0, int Count, int Dir, bool AlongZ)> segs)
        {
            var stations = new List<(double X, double Z)>();
            for (int j = 0; j + 1 < pts.Count; j++)
            {
                var a = pts[j];
                var b = pts[j + 1];
                double dx = b.X - a.X, dz = b.Z - a.Z;
                if (dx == 0 && dz == 0) continue;
                bool alongZ = Math.Abs(dz) > Math.Abs(dx);
                double m0 = alongZ ? a.Z : a.X, m1 = alongZ ? b.Z : b.X;
                int c0 = (int)Math.Floor(m0), c1 = (int)Math.Floor(m1);
                int dir = m1 >= m0 ? 1 : -1, count = Math.Abs(c1 - c0) + 1;
                segs?.Add((j, stations.Count, c0, count, dir, alongZ));
                for (int i = 0; i < count; i++)
                {
                    double t = Math.Clamp((c0 + i * dir + 0.5 - m0) / (m1 - m0), 0, 1);
                    // Pin endpoints so meeting courses share a height.
                    if (j == 0 && i == 0) t = 0;
                    if (j + 2 == pts.Count && i == count - 1) t = 1;
                    stations.Add((a.X + t * dx, a.Z + t * dz));
                }
            }
            return stations;
        }

        (int[] Wet, int[] Deep) WetAlong(List<(double X, double Z)> run)
        {
            var wet = new int[run.Count];
            var deep = new int[run.Count];
            for (int i = 1; i < run.Count; i++)
            {
                var (w, d) = WetOn(run[i - 1], run[i]);
                wet[i] = wet[i - 1] + w;
                deep[i] = deep[i - 1] + d;
            }
            return (wet, deep);
        }

        (int Wet, int Deep) WetOn((double X, double Z) a, (double X, double Z) b)
        {
            int n = Math.Max(1, (int)Math.Ceiling(WetSamplesPerBlock * Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z))));
            int wet = 0, deep = 0;
            for (int i = 1; i <= n; i++)
            {
                var (top, water) = column((int)Math.Floor(a.X + (b.X - a.X) * i / n), (int)Math.Floor(a.Z + (b.Z - a.Z) * i / n));
                if (water > top) wet++;
                if (water - top > Rules.FordDepth) deep++;
            }
            return (wet, deep);
        }

        bool ChordOk((double X, double Z) a, (double X, double Z) b, (int[] Wet, int[] Deep) along, int i, int j)
        {
            double len = Dist(a, b);
            int n = Math.Max(1, (int)Math.Ceiling(len));
            int t0 = column((int)Math.Floor(a.X), (int)Math.Floor(a.Z)).Top, t1 = column((int)Math.Floor(b.X), (int)Math.Floor(b.Z)).Top;
            if (Math.Abs(t1 - t0) > Rules.MaxGrade * len) return false;
            for (int k = 0; k <= n; k++)
            {
                double x = a.X + (b.X - a.X) * k / n, z = a.Z + (b.Z - a.Z) * k / n;
                if (keepCourse?.Invoke(x, z) == true) return false;
                if (Math.Abs(column((int)Math.Floor(x), (int)Math.Floor(z)).Top - (t0 + (t1 - t0) * (double)k / n)) > Rules.MaxCut) return false;
            }
            var (w, d) = WetOn(a, b);
            return w <= along.Wet[j] - along.Wet[i] && d <= along.Deep[j] - along.Deep[i];
        }

        /// <summary>Returns retained vertex indices; lengths are in blocks and sharpTurn is in degrees.</summary>
        public static List<int> Straighten(IReadOnlyList<(double X, double Z)> p, IReadOnlyList<bool> fixedAt, double maxChord, double minRatio,
            double sharpTurn, double shortLeg, Func<int, int, bool> ok)
        {
            var keep = new List<int> { 0 };
            int i = 0, n = p.Count;
            while (i < n - 1)
            {
                int best = -1;
                double path = 0;
                for (int j = i + 1; j < n; j++)
                {
                    path += Dist(p[j - 1], p[j]);
                    if (path > StraightenSearchFactor * maxChord) break;
                    if (j >= i + 2)
                    {
                        double chord = Dist(p[i], p[j]);
                        if (chord <= maxChord && path >= minRatio * chord && ok(i, j)) best = j;
                    }
                    if (fixedAt[j]) break;
                }
                int next = best > 0 ? best : i + 1;
                keep.Add(next);
                i = next;
            }
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int k = 1; k + 1 < keep.Count; k++)
                {
                    var (a, b, c) = (p[keep[k - 1]], p[keep[k]], p[keep[k + 1]]);
                    if (fixedAt[keep[k]] || Turn(a, b, c) < sharpTurn || Math.Min(Dist(a, b), Dist(b, c)) >= shortLeg || !ok(keep[k - 1], keep[k + 1])) continue;
                    keep.RemoveAt(k);
                    changed = true;
                    break;
                }
            }
            return keep;
        }

        internal static double Dist((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));

        // Degrees: 0 straight, 180 back.
        static double Turn((double X, double Z) a, (double X, double Z) b, (double X, double Z) c)
        {
            double ax = b.X - a.X, az = b.Z - a.Z, bx = c.X - b.X, bz = c.Z - b.Z, la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
            return la == 0 || lb == 0 ? 0 : Math.Acos(Math.Clamp((ax * bx + az * bz) / (la * lb), -1, 1)) * 180 / Math.PI;
        }

        /// <summary>Returns road heights per station with smoothed ground and level fords.</summary>
        public static short[] Profile(int[] ground, int[] water, bool[] byBridge, int smooth, int flatten, double fordRun, int fordMaxDrop)
            => RoadProfile.Of(ground, water, byBridge, smooth, flatten, fordRun, fordMaxDrop, -1, -1, 1, 1);

        // reach, spacing and shift are in blocks.
        public static List<(double X, double Z)> KeepOffWater(IReadOnlyList<(double X, double Z)> p, IReadOnlyList<bool> fixedAt, double reach, double spacing,
            int shift, Func<int, int, bool> wetAt, Func<int, int, int> topAt, out int moved)
        {
            var q = new List<(double X, double Z)>();
            var fix = new List<bool>();
            var own = new List<bool>();
            for (int j = 0; j < p.Count; j++)
            {
                if (j > 0)
                {
                    double len = Dist(p[j - 1], p[j]);
                    int k = (int)Math.Ceiling(len / spacing);
                    for (int s = 1; s < k; s++)
                    {
                        q.Add((p[j - 1].X + (p[j].X - p[j - 1].X) * s / k, p[j - 1].Z + (p[j].Z - p[j - 1].Z) * s / k));
                        fix.Add(false);
                        own.Add(false);
                    }
                }
                q.Add(p[j]);
                fix.Add(fixedAt[j]);
                own.Add(true);
            }
            int n = q.Count;
            var along = new double[n];
            for (int i = 1; i < n; i++) along[i] = along[i - 1] + Dist(q[i - 1], q[i]);
            var toFixed = new double[n];
            double last = double.NegativeInfinity;
            for (int i = 0; i < n; i++) { if (fix[i]) last = along[i]; toFixed[i] = along[i] - last; }
            last = double.PositiveInfinity;
            for (int i = n - 1; i >= 0; i--) { if (fix[i]) last = along[i]; toFixed[i] = Math.Min(toFixed[i], last - along[i]); }
            var nx = new double[n];
            var nz = new double[n];
            var wetHere = new int[n];
            // Perpendicular crossings offer no improvement from a sideways shift.
            var bestOff = new int[n, 2];
            var bestWet = new int[n, 2];
            int band = (int)Math.Ceiling(reach + WetCountMargin);
            for (int i = 1; i < n - 1; i++)
            {
                double dx = q[i + 1].X - q[i - 1].X, dz = q[i + 1].Z - q[i - 1].Z, len = Math.Sqrt(dx * dx + dz * dz);
                if (fix[i] || len == 0) continue;
                nx[i] = -dz / len;
                nz[i] = dx / len;
                int Wet(int o)
                {
                    int w = 0;
                    for (int t = -band; t <= band; t++)
                        if (wetAt((int)Math.Floor(q[i].X + (o + t) * nx[i]), (int)Math.Floor(q[i].Z + (o + t) * nz[i]))) w++;
                    return w;
                }
                int here = wetHere[i] = Wet(0);
                bestWet[i, 0] = bestWet[i, 1] = here;
                int limit = Math.Min(shift, (int)(toFixed[i] / ShiftFixedDistanceDivisor));
                if (here == 0 || limit < 1) continue;
                int top0 = topAt((int)Math.Floor(q[i].X), (int)Math.Floor(q[i].Z));
                for (int side = 0; side < 2; side++)
                    for (int d = 1; d <= limit; d++)
                    {
                        int o = side == 0 ? d : -d;
                        if (Math.Abs(topAt((int)Math.Floor(q[i].X + o * nx[i]), (int)Math.Floor(q[i].Z + o * nz[i])) - top0) > OffWaterMaxHeightDifference) break;
                        int w = Wet(o);
                        if (w < bestWet[i, side]) { bestWet[i, side] = w; bestOff[i, side] = o; }
                    }
            }
            // Use one side per wet stretch to avoid zigzagging across the water.
            var need = new int[n];
            for (int a = 0; a < n;)
            {
                if (wetHere[a] == 0) { a++; continue; }
                int b = a;
                for (int k = a + 1; k < n && k <= b + WetStretchSearchPoints; k++) if (wetHere[k] > 0) b = k;
                long[] total = new long[2], moves = new long[2];
                for (int i = a; i <= b; i++)
                    for (int side = 0; side < 2; side++) { total[side] += bestWet[i, side]; moves[side] += Math.Abs(bestOff[i, side]); }
                int pick = total[0] < total[1] || total[0] == total[1] && moves[0] <= moves[1] ? 0 : 1;
                for (int i = a; i <= b; i++) need[i] = bestOff[i, pick];
                a = b + 1;
            }
            // Spread required shifts to neighbouring points so the course bends smoothly.
            var pos = new int[n];
            var neg = new int[n];
            for (int i = 0; i < n; i++) { pos[i] = Math.Max(need[i], 0); neg[i] = Math.Max(-need[i], 0); }
            for (int i = 1; i < n; i++) { pos[i] = Math.Max(pos[i], pos[i - 1] - ShiftTaperPerPoint); neg[i] = Math.Max(neg[i], neg[i - 1] - ShiftTaperPerPoint); }
            for (int i = n - 2; i >= 0; i--) { pos[i] = Math.Max(pos[i], pos[i + 1] - ShiftTaperPerPoint); neg[i] = Math.Max(neg[i], neg[i + 1] - ShiftTaperPerPoint); }
            var sm = new int[n];
            for (int i = 0; i < n; i++)
            {
                int limit = fix[i] ? 0 : Math.Min(shift, (int)(toFixed[i] / ShiftFixedDistanceDivisor));
                sm[i] = Math.Clamp(pos[i] >= neg[i] ? pos[i] : -neg[i], -limit, limit);
            }
            var result = new List<(double X, double Z)>(n);
            moved = 0;
            for (int i = 0; i < n; i++)
            {
                if (sm[i] != 0) moved++;
                bool still = sm[i] == 0 && (i == 0 || sm[i - 1] == 0) && (i == n - 1 || sm[i + 1] == 0);
                if (!own[i] && still) continue;
                result.Add((q[i].X + sm[i] * nx[i], q[i].Z + sm[i] * nz[i]));
            }
            return result;
        }

        /// <summary>Tests whether a road's width reaches the box plus extra blocks.</summary>
        public bool Touches(double x0, double z0, double x1, double z1, double extra)
        {
            int size = (int)Math.Ceiling(Math.Max(x1 - x0, z1 - z0)) + 1;
            foreach (var s in Around((int)Math.Floor(x0), (int)Math.Floor(z0), size, maxReach + extra + 1))
            {
                double r = s.Reach + extra;
                if (s.MaxX + extra < x0 || s.MinX - extra > x1 || s.MaxZ + extra < z0 || s.MinZ - extra > z1) continue;
                if (Crosses(s.X1 - s.X0, s.Z1 - s.Z0, x0 - r - s.X0, x1 + r - s.X0, z0 - r - s.Z0, z1 + r - s.Z0)) return true;
            }
            return false;
        }

        /// <summary>Returns recorded segments as groups of x0, z0, x1, z1, reach in blocks, then surface.</summary>
        public double[] MapSegments(double x0, double z0, double x1, double z1) => Recorded.Listed(x0, z0, x1, z1);

        /// <summary>Returns laid segments as groups of x0, z0, x1, z1, reach in blocks, then surface.</summary>
        public double[] LaidSegments(double x0, double z0, double x1, double z1) => Listed(x0, z0, x1, z1);

        /// <summary>Invalidates cached tiles covering the box so their layouts can be recalculated.</summary>
        public void Forget(double x0, double z0, double x1, double z1)
        {
            if (!(x1 >= x0 && z1 >= z0)) return;
            // the plans first, so that no tile is laid out again from an old one, and then every tile they changed
            if (plans != null) (x0, z0, x1, z1) = plans.Forget(x0, z0, x1, z1);
            int size = (int)Math.Ceiling(Math.Max(x1 - x0, z1 - z0)) + 1;
            foreach (int tile in TilesAround((int)Math.Floor(x0), (int)Math.Floor(z0), size, maxReach + 1)) tiles.TryRemove(tile, out _);
        }

        double[] Listed(double x0, double z0, double x1, double z1)
        {
            var found = new List<double>();
            if (!(x1 >= x0 && z1 >= z0)) return found.ToArray();
            int size = (int)Math.Ceiling(Math.Max(x1 - x0, z1 - z0)) + 1;
            // a new way over a tile's edge is in both tiles
            var listed = plans == null ? null : new HashSet<(double, double, double, double)>();
            foreach (int tile in TilesAround((int)Math.Floor(x0), (int)Math.Floor(z0), size, maxReach + 1))
            {
                foreach (var s in TileSegments(tile))
                {
                    if (s.MaxX < x0 || s.MinX > x1 || s.MaxZ < z0 || s.MinZ > z1) continue;
                    if (listed?.Add((s.X0, s.Z0, s.X1, s.Z1)) == false) continue;
                    found.Add(s.X0); found.Add(s.Z0); found.Add(s.X1); found.Add(s.Z1); found.Add(s.Reach); found.Add(s.Surface);
                }
            }
            return found.ToArray();
        }

        RoadCourses Recorded => column == null && keepCourse == null ? this
            : System.Threading.LazyInitializer.EnsureInitialized(ref recorded, () => new RoadCourses(Data, Rules, geo, null, null, Level));
        RoadCourses recorded;

        /// <summary>Tests whether the point lies within extra blocks of a road's edge.</summary>
        public bool Within(double x, double z, double extra)
        {
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            foreach (var s in Around(bx, bz, 1, maxReach + extra + 1))
            {
                if (x < s.MinX - extra || x > s.MaxX + extra || z < s.MinZ - extra || z > s.MaxZ + extra) continue;
                double dx = s.X1 - s.X0, dz = s.Z1 - s.Z0, len2 = dx * dx + dz * dz, r = s.Reach + extra;
                if (Distance2(x - s.X0, z - s.Z0, dx, dz, len2) <= r * r) return true;
            }
            return false;
        }

        Segment[] TileSegments(int tile) => tiles.GetOrAdd(tile, t => new Lazy<Segment[]>(() => Read(t))).Value;

        public (int Tiles, long Segments, long Straightened, long MovedOffWater) Loaded()
        {
            long n = 0;
            foreach (var t in tiles.Values) if (t.IsValueCreated) n += t.Value.Length;
            return (tiles.Count, n, System.Threading.Interlocked.Read(ref straightened), System.Threading.Interlocked.Read(ref movedOffWater));
        }

        /// <summary>Fills 32 by 32 surfaces, z rows of x columns, and returns the road column count.</summary>
        public int Lay(int x0, int z0, byte[] surface)
        {
            var cells = new Cell[1024];
            int n = Lay(x0, z0, 32, cells);
            for (int i = 0; i < 1024; i++) surface[i] = cells[i].Surface;
            return n;
        }

        /// <summary>Fills square cells, z rows of x columns, and returns the road column count.</summary>
        public int Lay(int x0, int z0, int size, Cell[] cells)
        {
            for (int i = 0; i < size * size; i++) cells[i] = new Cell { Surface = RoadRules.None, Height = -1, Dist2 = float.MaxValue };
            int count = 0;
            foreach (var s in Around(x0, z0, size, maxReach + 1))
            {
                if (s.MaxX < x0 || s.MinX > x0 + size || s.MaxZ < z0 || s.MinZ > z0 + size) continue;
                count += Rasterize(s, x0, z0, size, cells);
            }
            return count;
        }

        /// <summary>Marks 32 by 32 columns within extra blocks of road edges, z rows of x columns.</summary>
        public void Near(int x0, int z0, double extra, bool[] near)
        {
            Array.Clear(near, 0, 1024);
            foreach (var s in Around(x0, z0, 32, maxReach + extra + 1))
            {
                double reach = s.Reach + extra;
                if (s.MaxX + extra < x0 || s.MinX - extra > x0 + 32 || s.MaxZ + extra < z0 || s.MinZ - extra > z0 + 32) continue;
                int lxA = Math.Max(0, (int)Math.Floor(s.MinX - extra - x0)), lxB = Math.Min(31, (int)Math.Floor(s.MaxX + extra - x0));
                int lzA = Math.Max(0, (int)Math.Floor(s.MinZ - extra - z0)), lzB = Math.Min(31, (int)Math.Floor(s.MaxZ + extra - z0));
                double dx = s.X1 - s.X0, dz = s.Z1 - s.Z0, len2 = dx * dx + dz * dz, r2 = reach * reach;
                for (int lz = lzA; lz <= lzB; lz++)
                    for (int lx = lxA; lx <= lxB; lx++)
                    {
                        double cx = x0 + lx + 0.5 - s.X0, cz = z0 + lz + 0.5 - s.Z0;
                        if (Distance2(cx, cz, dx, dz, len2) <= r2) near[lz * 32 + lx] = true;
                    }
            }
        }

        IEnumerable<Segment> Around(int x0, int z0, int size, double margin)
        {
            foreach (int tile in TilesAround(x0, z0, size, margin))
                foreach (var s in TileSegments(tile)) yield return s;
        }

        IEnumerable<int> TilesAround(int x0, int z0, int size, double margin)
            => RoadData.TilesIn(Data, geo, x0 - margin, z0 - margin, x0 + size + margin, z0 + size + margin, 0, true);

        static double Distance2(double cx, double cz, double dx, double dz, double len2)
        {
            double t = len2 > 0 ? Math.Clamp((cx * dx + cz * dz) / len2, 0, 1) : 0;
            double ex = cx - t * dx, ez = cz - t * dz;
            return ex * ex + ez * ez;
        }

        static int Rasterize(in Segment s, int x0, int z0, int size, Cell[] cells)
        {
            int lxA = Math.Max(0, (int)Math.Floor(s.MinX - x0)), lxB = Math.Min(size - 1, (int)Math.Floor(s.MaxX - x0));
            int lzA = Math.Max(0, (int)Math.Floor(s.MinZ - z0)), lzB = Math.Min(size - 1, (int)Math.Floor(s.MaxZ - z0));
            double dx = s.X1 - s.X0, dz = s.Z1 - s.Z0, len2 = dx * dx + dz * dz, r2 = s.Reach * s.Reach;
            int added = 0;
            for (int lz = lzA; lz <= lzB; lz++)
                for (int lx = lxA; lx <= lxB; lx++)
                {
                    double cx = x0 + lx + 0.5 - s.X0, cz = z0 + lz + 0.5 - s.Z0;
                    double e2 = Distance2(cx, cz, dx, dz, len2);
                    if (e2 > r2 && !Crosses(dx, dz, cx - 0.5, cx + 0.5, cz - 0.5, cz + 0.5)) continue;
                    ref var c = ref cells[lz * size + lx];
                    if (c.Surface == RoadRules.None) added++;
                    // Lower surface codes take precedence: paved before trodden.
                    if (c.Surface == RoadRules.None || s.Surface < c.Surface) c.Surface = s.Surface;
                    if (e2 < c.Dist2)
                    {
                        c.Dist2 = (float)e2;
                        c.AlongZ = s.AlongZ;
                        c.Height = s.HeightAt(x0 + lx, z0 + lz);
                    }
                }
            return added;
        }

        static bool Crosses(double dx, double dz, double minX, double maxX, double minZ, double maxZ)
        {
            double t0 = 0, t1 = 1;
            return Clip(-dx, -minX, ref t0, ref t1) && Clip(dx, maxX, ref t0, ref t1) && Clip(-dz, -minZ, ref t0, ref t1) && Clip(dz, maxZ, ref t0, ref t1);
        }

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (p == 0) return q >= 0;
            double r = q / p;
            if (p < 0)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }
    }
}
