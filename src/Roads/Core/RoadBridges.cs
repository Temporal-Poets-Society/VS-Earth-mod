using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace EarthMap.Core
{
    public sealed class RoadBridges
    {
        /// <summary>Terrain column heights; WaterTop is -1 without water.</summary>
        public delegate (int Top, int WaterTop) ColumnAt(int x, int z);

        // In stations; islands and gravel bars must not split one river.
        public const int IslandGap = 3;
        // In stations; recorded crossings can lie beside the drawn water.
        public const int WaterSearch = 24;
        // In blocks; shallow edges can support abutments to spare a pier.
        public const int EdgeDepth = 2;

        // Frozen arch fitting keeps saved worlds' bridge shapes.
        const double ArchApexStep = 0.25, ArchFitTolerance = 1e-9;
        // Frozen approaches keep saved worlds' ramps and parapets.
        internal const int ApproachParapetHalfBlocks = 4;
        const int RampPasses = 8, RampSupportClearance = 2;
        const double ApproachRunStep = 0.5;

        /// <summary>Road surface height in half blocks.</summary>
        public static int SurfaceOf(int y, bool slab) => slab ? 2 * y + 1 : 2 * y + 2;

        /// <summary>Converts a surface in half blocks to its block height and slab flag.</summary>
        public static int TopBlock(int surface, out bool slab)
        {
            slab = (surface & 1) == 1;
            return slab ? (surface - 1) / 2 : surface / 2 - 1;
        }

        public enum Part : byte { Approach, Abutment, Pier, Arch }

        /// <summary>StairBack and StairFore put the lower half toward decreasing and increasing stations.</summary>
        public enum Soffit : byte { Full, SlabTop, StairBack, StairFore }

        public sealed class Bridge
        {
            /// <summary>Grid origin in world blocks; UX and UZ are a unit step along x or z.</summary>
            public double X0, Z0;
            public int UX, UZ;
            public int GridLo, GridHi;
            /// <summary>LX and LZ are world blocks; LA is distance in blocks along the centre line from the crossing.</summary>
            public double[] LX, LZ, LA;
            // In blocks.
            public int Width;
            /// <summary>Distance in blocks along the course from the crossing to the first station.</summary>
            public int First;
            // Surface is in half blocks.
            public int[] Surface, Ground;
            public bool[] Water, Parapet;
            public Part[] Parts;
            public int[] SoffitY;
            public Soffit[] SoffitShape;
            /// <summary>River station bounds, water top, minimum arch block height and deck block height.</summary>
            public int Lo, Hi, Level, Spring, Deck;
            // In stations.
            public int[] Arches;
            // Runs are in stations per block of fall; approach lengths are in stations.
            public double RunBefore, RunAfter;
            public int ApproachBefore, ApproachAfter;
            public int AnchorX, AnchorZ, AnchorTop;
            public double MinX, MaxX, MinZ, MaxZ;
            public int Road;
            /// <summary>Rules 4: ramps on the deck's line, whose columns the ground is dug out of.</summary>
            internal bool Straight;
            public int Span => Surface.Length;
            /// <summary>Abutment to abutment, in stations.</summary>
            public int Length => Hi - Lo + 3;
        }

        readonly RoadData data;
        readonly RoadRules rules;
        readonly EarthGeometry geo;
        readonly ColumnAt column;
        // Lazy values prevent concurrent chunk requests from shaping the same tile more than once.
        readonly ConcurrentDictionary<int, Lazy<Bridge[]>> tiles = new();
        readonly int level;
        // Rules 4: the bridges are planned with their roads; null before.
        internal readonly BridgePlans Plans;

        public RoadBridges(RoadData data, RoadRules rules, EarthGeometry geo, ColumnAt column, int level = -1)
        {
            this.data = data;
            this.rules = rules;
            this.geo = geo;
            this.column = column;
            this.level = level;
            if (rules.Rules >= RoadRules.StraightRules) Plans = new BridgePlans(data, rules, geo, column, level);
        }

        public Bridge[] Tile(int tile) => Plans?.BridgesOf(tile) ?? tiles.GetOrAdd(tile, t => new Lazy<Bridge[]>(() => Read(t))).Value;

        public (int Tiles, int Bridges) Loaded()
        {
            if (Plans != null) return (tiles.Count, Plans.Built());
            int n = 0;
            foreach (var t in tiles.Values) if (t.IsValueCreated) n += t.Value.Length;
            return (tiles.Count, n);
        }

        Bridge[] Read(int tile)
        {
            var list = new List<Bridge>();
            foreach (var p in data.Tile(tile))
            {
                var way = rules.For(data.Roads[p.Road]);
                if (way.Surface == RoadRules.None) continue;
                foreach (var c in p.Crossings)
                {
                    if (!rules.Bridges(c.Kind)) continue;
                    if (!RoadData.Kept(p, c.Vertex - 1, level) || !RoadData.Kept(p, c.Vertex, level)) continue;
                    var b = Shape(p, c.Vertex, way.Width);
                    if (b != null)
                    {
                        b.Road = p.Road;
                        list.Add(b);
                    }
                }
            }
            return list.ToArray();
        }

        /// <summary>Arch spans in stations, shared as symmetrically as possible around one-station piers.</summary>
        public static int[] PlanArches(int river, int maxArch)
        {
            int n = Math.Max(1, (river + maxArch + 1) / (maxArch + 1));
            int total = river - (n - 1);
            var gaps = new int[n];
            for (int i = 0; i < n; i++) gaps[i] = total / n;
            int rest = total % n, mid = (n - 1) / 2;
            if (n % 2 == 1 && rest % 2 == 1) { gaps[mid]++; rest--; }
            int d = n % 2 == 1 ? 1 : 0;
            for (; rest >= 2 && d <= mid; d++)
            {
                gaps[mid - d]++;
                gaps[n - 1 - mid + d]++;
                rest -= 2;
            }
            if (rest == 1) gaps[mid - d]++;
            return gaps;
        }

        /// <summary>Fills arch block heights and shapes; returns rise in half blocks, limited by maxRise in blocks.</summary>
        public static int ArchSoffit(int gap, double maxRise, int[] height, Soffit[] shape, int at)
        {
            int rise;
            for (double apex = gap / 2.0; ; apex -= ArchApexStep)
            {
                Segment(gap, Math.Max(apex, ArchApexStep), height, shape, at);
                if (Fits(gap, maxRise, height, shape, at, out rise) || apex <= ArchApexStep) break;
            }
            int lowest = int.MaxValue;
            for (int c = 0; c < gap; c++) lowest = Math.Min(lowest, height[at + c]);
            for (int c = 0; c < gap; c++) height[at + c] -= lowest;
            return rise;
        }

        // Meet piers at a block foot so the rise includes all blocks needed under the deck.
        static bool Fits(int gap, double maxRise, int[] height, Soffit[] shape, int at, out int rise)
        {
            int low = int.MaxValue, high = int.MinValue, prev = -1;
            bool smooth = true;
            for (int c = 0; c < gap; c++)
            {
                int o = 2 * height[at + c];
                var (left, right) = shape[at + c] switch
                {
                    Soffit.SlabTop => (o + 1, o + 1),
                    Soffit.StairBack => (o, o + 1),
                    Soffit.StairFore => (o + 1, o),
                    _ => (o, o),
                };
                foreach (int v in new[] { left, right })
                {
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                    if (prev >= 0 && Math.Abs(v - prev) > 1) smooth = false;
                    prev = v;
                }
            }
            rise = high - low;
            return rise <= 2 * maxRise + ArchFitTolerance && smooth && (gap < 2 || (low & 1) == 0);
        }

        /// <summary>Rise in half blocks capped by half circles so wider arches do not raise the deck; maxRise is in blocks.</summary>
        public static int ArchRise(int river, int maxArch, double maxRise)
        {
            var h = new int[maxArch];
            var s = new Soffit[maxArch];
            int widest = 1;
            while (widest < maxArch)
            {
                Segment(widest + 1, (widest + 1) / 2.0, h, s, 0);
                if (!Fits(widest + 1, maxRise, h, s, 0, out _)) break;
                widest++;
            }
            int rise = 0;
            foreach (int g in PlanArches(river, widest)) rise = Math.Max(rise, ArchSoffit(g, maxRise, h, s, 0));
            return rise;
        }

        static void Segment(int gap, double apex, int[] height, Soffit[] shape, int at)
        {
            double half = gap / 2.0, radius = (half * half + apex * apex) / (2 * apex);
            int Circle(int j)
            {
                double x = (j + 0.5) / 2 - half;
                return (int)Math.Round(2 * Math.Max(0, Math.Sqrt(Math.Max(0, radius * radius - x * x)) - (radius - apex)), MidpointRounding.AwayFromZero);
            }
            int shift = gap >= 2 && (Circle(0) & 1) == 1 && Circle(1) > Circle(0) ? 1 : 0;
            int Half(int j) => Math.Max(0, Circle(j) - shift);
            for (int c = 0; c < gap; c++)
            {
                int a = Half(2 * c), b = Half(2 * c + 1), low = Math.Min(a, b);
                height[at + c] = low / 2;
                // A stair cannot represent a lower half that starts halfway up a block.
                shape[at + c] = a == b || (low & 1) == 1 ? ((low & 1) == 0 ? Soffit.Full : Soffit.SlabTop)
                    : a < b ? Soffit.StairBack : Soffit.StairFore;
            }
        }

        /// <summary>Distance in blocks past each abutment where the approach rejoins the road course.</summary>
        public const double Join = 2;
        // In blocks; absorb coordinate quantization so approaches do not shift parapets sideways.
        public const double GridHold = 1;

        public Bridge Shape(RoadData.Piece p, int vertex, int width)
        {
            if (p.Lon.Length < 2) return null;
            width = Math.Max(width, rules.BridgeMinWidth);
            int side = rules.BridgeMaxSpan / 2 + WaterSearch + rules.MaxApproach + 2;
            var (lx, lz, la) = Course(p, vertex, side + 1);
            if (lx == null) return null;
            int va = Math.Max(0, vertex - 1), vb = Math.Min(p.Lon.Length - 1, vertex + 1);
            geo.FromGeo(p.Lat[va], p.Lon[va], out double ax, out double az);
            geo.FromGeo(p.Lat[vb], p.Lon[vb], out double bx, out double bz);
            if (va == vb || geo.AcrossSeam(ax, bx) || (ax == bx && az == bz)) return null;
            bool roadX = Math.Abs(bx - ax) >= Math.Abs(bz - az);
            // Align even and odd widths so the deck and parapets occupy the intended columns.
            PointAt(lx, lz, la, 0, out double cx, out double cz);
            static double Centre(double v) => Math.Floor(v) + 0.5;
            double Across(double v) => width % 2 == 1 ? Centre(v) : Math.Floor(v + 0.5);
            int reach = rules.BridgeMaxSpan / 2 + WaterSearch + 2, m = 2 * reach + 1;
            PointAt(lx, lz, la, -reach, out double fx, out double fz);
            PointAt(lx, lz, la, reach, out double tx, out double tz);
            var onX = River(true);
            var onZ = River(false);
            if (!onX.Ok && !onZ.Ok) return null;
            bool alongX = !onZ.Ok || onX.Ok && (onX.Hi - onX.Lo < onZ.Hi - onZ.Lo || onX.Hi - onX.Lo == onZ.Hi - onZ.Lo && roadX);
            var on = alongX ? onX : onZ;
            double ux = on.Ux, uz = on.Uz, ox = on.Ox, oz = on.Oz;
            int lo = on.Lo, hi = on.Hi;
            double sideReach = RoadCourses.Reach(width, ux, uz) + 1;
            int UnderLine(int i) => WaterAcross(ox + ux * (i - reach), oz + uz * (i - reach), -uz, ux, sideReach);

            (bool Ok, double Ux, double Uz, double Ox, double Oz, int Lo, int Hi) River(bool x)
            {
                double dx = x ? Math.Sign(tx - fx) : 0, dz = x ? 0 : Math.Sign(tz - fz);
                if (dx == 0 && dz == 0)
                {
                    if (x) dx = Math.Sign(bx - ax) != 0 ? Math.Sign(bx - ax) : 1;
                    else dz = Math.Sign(bz - az) != 0 ? Math.Sign(bz - az) : 1;
                }
                double px = x ? Centre(cx) : Across(cx), pz = x ? Across(cz) : Centre(cz);
                double half = RoadCourses.Reach(width, dx, dz) + 1;
                var lineWater = new int[m];
                for (int i = 0; i < m; i++)
                {
                    var col = column((int)Math.Floor(px + dx * (i - reach)), (int)Math.Floor(pz + dz * (i - reach)));
                    lineWater[i] = col.WaterTop > col.Top ? col.WaterTop : -1;
                }
                int w0 = -1;
                for (int d = 0; d <= WaterSearch && w0 < 0; d++)
                {
                    if (lineWater[reach + d] >= 0) w0 = reach + d;
                    else if (lineWater[reach - d] >= 0) w0 = reach - d;
                }
                if (w0 < 0) return default;
                int first = w0, last = w0;
                while (true)
                {
                    int next = -1;
                    for (int k = 1; k <= IslandGap + 1 && first - k >= 0; k++) if (lineWater[first - k] >= 0) { next = first - k; break; }
                    if (next < 0) break;
                    first = next;
                }
                while (true)
                {
                    int next = -1;
                    for (int k = 1; k <= IslandGap + 1 && last + k < m; k++) if (lineWater[last + k] >= 0) { next = last + k; break; }
                    if (next < 0) break;
                    last = next;
                }
                // A skewed river can extend under the outer deck columns beyond the centre line banks.
                int skew = (int)Math.Ceiling(half);
                int Under(int i) => WaterAcross(px + dx * (i - reach), pz + dz * (i - reach), -dz, dx, half);
                for (int s = 0; s < skew && first > 1 && Under(first - 1) >= 0; s++) first--;
                for (int s = 0; s < skew && last < m - 2 && Under(last + 1) >= 0; s++) last++;
                if (first < 1 || last > m - 2 || last - first + 1 > rules.BridgeMaxSpan) return default;
                return (true, dx, dz, px, pz, first, last);
            }
            int level = -1;
            for (int i = lo; i <= hi; i++) level = Math.Max(level, UnderLine(i));
            int sA = lo - 1 - reach, sB = hi + 1 - reach;
            bool OnLine(int t)
            {
                PointAt(lx, lz, la, t, out double px, out double pz);
                double along = (px - ox) * ux + (pz - oz) * uz, off = Math.Abs((px - ox) * uz - (pz - oz) * ux);
                return off <= GridHold && Math.Abs(along - t) <= GridHold;
            }
            int gA = sA, gB = sB;
            while (gA > sA - rules.MaxApproach - 2 && OnLine(gA - 1)) gA--;
            while (gB < sB + rules.MaxApproach + 2 && OnLine(gB + 1)) gB++;
            var (lineX, lineZ, lineA) = Centreline(lx, lz, la, ox, oz, ux, uz, gA, gB);
            int k0 = sA - rules.MaxApproach - 2, n = sB + rules.MaxApproach + 2 - k0 + 1;
            var top = new int[n];
            var water = new int[n];
            var under = new int[n];
            var sx = new double[n];
            var sz = new double[n];
            for (int i = 0; i < n; i++)
            {
                PointAt(lineX, lineZ, lineA, k0 + i, out sx[i], out sz[i]);
                var col = column((int)Math.Floor(sx[i]), (int)Math.Floor(sz[i]));
                top[i] = col.Top;
                water[i] = col.WaterTop > col.Top ? col.WaterTop : -1;
                PointAt(lineX, lineZ, lineA, k0 + i - 0.5, out double ax0, out double az0);
                PointAt(lineX, lineZ, lineA, k0 + i + 0.5, out double ax1, out double az1);
                double tl = RoadCourses.Dist((ax0, az0), (ax1, az1));
                under[i] = tl > 0 ? WaterAcross(sx[i], sz[i], -(az1 - az0) / tl, (ax1 - ax0) / tl, sideReach) : water[i];
            }
            lo = sA + 1 - k0;
            hi = sB - 1 - k0;
            int river = hi - lo + 1;
            bool Shallow(int i) => water[i] < 0 || water[i] - top[i] <= EdgeDepth;
            int arches0 = PlanArches(river, rules.BridgeMaxArch).Length;
            if (arches0 > 1 && river > 2)
            {
                if (PlanArches(river - 1, rules.BridgeMaxArch).Length < arches0 && (Shallow(lo) || Shallow(hi)))
                {
                    if (Shallow(lo) && (!Shallow(hi) || water[lo] - top[lo] <= water[hi] - top[hi])) lo++;
                    else hi--;
                }
                else if (PlanArches(river - 2, rules.BridgeMaxArch).Length < arches0 && Shallow(lo) && Shallow(hi))
                {
                    lo++;
                    hi--;
                }
                river = hi - lo + 1;
            }

            var arches = PlanArches(river, rules.BridgeMaxArch);
            double rise = ArchRise(river, rules.BridgeMaxArch, rules.BridgeArchRise) / 2.0;
            var parts = new Part[n];
            var soffit = new int[n];
            var shape = new Soffit[n];
            int at = lo;
            for (int a = 0; a < arches.Length; a++)
            {
                ArchSoffit(arches[a], rise, soffit, shape, at);
                for (int c = 0; c < arches[a]; c++) parts[at + c] = Part.Arch;
                at += arches[a];
                if (a < arches.Length - 1) parts[at++] = Part.Pier;
            }
            int lowest = int.MaxValue, highest = int.MinValue;
            for (int i = lo; i <= hi; i++)
                if (parts[i] == Part.Arch)
                {
                    lowest = Math.Min(lowest, soffit[i]);
                    highest = Math.Max(highest, soffit[i]);
                }
            int spring = level + 1 + rules.BridgeClearance - lowest;
            int deck = spring + highest + 1;
            int bank = Math.Min(top[lo - 1], top[hi + 1]);
            if (bank > deck)
            {
                spring += bank - deck;
                deck = bank;
            }
            int s0 = SurfaceOf(deck, false);

            int length = river + 2;
            if (!Approach(top, under, lo - 1, -1, s0, length, out double runBefore, out int meetBefore, out int[] rampBefore)
                || !Approach(top, under, hi + 1, +1, s0, length, out double runAfter, out int meetAfter, out int[] rampAfter)) return null;
            int first = lo - 1 - (meetBefore - 1), last = hi + 1 + (meetAfter - 1);
            int span = last - first + 1;
            var b = new Bridge
            {
                Width = width, First = first + k0, Lo = lo - first, Hi = hi - first, Level = level, Spring = spring, Deck = deck,
                Arches = arches, RunBefore = runBefore, RunAfter = runAfter, ApproachBefore = meetBefore - 1, ApproachAfter = meetAfter - 1,
                Surface = new int[span], Ground = new int[span], Water = new bool[span], Parapet = new bool[span], Parts = new Part[span],
                SoffitY = new int[span], SoffitShape = new Soffit[span],
                AnchorX = (int)Math.Floor(sx[lo - 1]), AnchorZ = (int)Math.Floor(sz[lo - 1]), AnchorTop = top[lo - 1],
            };
            b.X0 = ox;
            b.Z0 = oz;
            b.UX = (int)ux;
            b.UZ = (int)uz;
            b.GridLo = Math.Max(0, gA - k0 - first);
            b.GridHi = Math.Min(span - 1, gB - k0 - first);
            for (int i = first; i <= last; i++)
            {
                int k = i - first;
                b.Ground[k] = top[i];
                b.Water[k] = water[i] >= 0;
                b.SoffitY[k] = -1;
                if (i < lo - 1 || i > hi + 1)
                {
                    int j = i < lo ? lo - 1 - i : i - hi - 1;
                    b.Parts[k] = Part.Approach;
                    b.Surface[k] = Math.Max((i < lo ? rampBefore : rampAfter)[j], SurfaceOf(top[i], false));
                    b.Parapet[k] = b.Surface[k] - SurfaceOf(top[i], false) >= ApproachParapetHalfBlocks;
                }
                else
                {
                    b.Parts[k] = i == lo - 1 || i == hi + 1 ? Part.Abutment : parts[i];
                    b.Surface[k] = Math.Max(s0, SurfaceOf(top[i], false));
                    b.Parapet[k] = true;
                    if (b.Parts[k] == Part.Arch)
                    {
                        b.SoffitY[k] = spring + soffit[i];
                        b.SoffitShape[k] = shape[i];
                    }
                }
            }
            CloseParapetGaps(b);
            Clip(lineX, lineZ, lineA, b.First - 0.5, b.First + span - 0.5, out b.LX, out b.LZ, out b.LA);
            double e = RoadCourses.Reach(b.Width, 1, 1) + 2;
            b.MinX = double.MaxValue; b.MaxX = double.MinValue; b.MinZ = double.MaxValue; b.MaxZ = double.MinValue;
            for (int i = 0; i < b.LX.Length; i++)
            {
                b.MinX = Math.Min(b.MinX, b.LX[i] - e); b.MaxX = Math.Max(b.MaxX, b.LX[i] + e);
                b.MinZ = Math.Min(b.MinZ, b.LZ[i] - e); b.MaxZ = Math.Max(b.MaxZ, b.LZ[i] + e);
            }
            return b;
        }

        // Fill parapet gaps so dips in the ground cannot leave isolated blocks.
        internal static void CloseParapetGaps(Bridge b)
        {
            for (int k = b.Lo - 2; k >= 0; k--) if (b.Parapet[k]) for (int m = k + 1; m < b.Lo - 1; m++) b.Parapet[m] = true;
            for (int k = b.Hi + 2; k < b.Span; k++) if (b.Parapet[k]) for (int m = b.Hi + 2; m < k; m++) b.Parapet[m] = true;
        }

        static (double[] X, double[] Z, double[] A) Centreline(double[] lx, double[] lz, double[] la, double ox, double oz, double ux, double uz, int sA, int sB)
        {
            var x = new List<double>();
            var z = new List<double>();
            for (int i = 0; i < la.Length && la[i] < sA - Join; i++) { x.Add(lx[i]); z.Add(lz[i]); }
            PointAt(lx, lz, la, sA - Join, out double qx, out double qz);
            x.Add(qx); z.Add(qz);
            int first = x.Count;
            x.Add(ox + ux * sA); z.Add(oz + uz * sA);
            x.Add(ox + ux * sB); z.Add(oz + uz * sB);
            PointAt(lx, lz, la, sB + Join, out qx, out qz);
            x.Add(qx); z.Add(qz);
            for (int i = 0; i < la.Length; i++) if (la[i] > sB + Join) { x.Add(lx[i]); z.Add(lz[i]); }
            var a = new double[x.Count];
            a[first] = sA;
            a[first + 1] = sB;
            for (int i = first + 2; i < x.Count; i++) a[i] = a[i - 1] + RoadCourses.Dist((x[i - 1], z[i - 1]), (x[i], z[i]));
            for (int i = first - 1; i >= 0; i--) a[i] = a[i + 1] - RoadCourses.Dist((x[i + 1], z[i + 1]), (x[i], z[i]));
            return (x.ToArray(), z.ToArray(), a);
        }

        /// <summary>A ramp's surface in half blocks, j stations from a deck at s0.</summary>
        internal static int Fall(int s0, int j, double run) => s0 - (int)Math.Floor(2.0 * j / run + 1e-9);

        bool Approach(int[] top, int[] under, int from, int dir, int s0, int length, out double run, out int meet, out int[] surface)
        {
            for (run = rules.ApproachRun; run >= rules.SteepestRun - 1e-9; run -= ApproachRunStep)
            {
                surface = Ramp(top, under, from, dir, s0, run, out meet);
                if (surface != null && meet - 1 <= rules.ApproachLengths * length) return true;
            }
            run = rules.SteepestRun;
            surface = Ramp(top, under, from, dir, s0, run, out meet);
            return surface != null;
        }

        // Water clearance can extend the ramp, so repeat until its ground contact stops moving.
        int[] Ramp(int[] top, int[] under, int from, int dir, int s0, double run, out int meet)
        {
            int max = rules.MaxApproach, wetTo = 0;
            var surface = new int[max + 2];
            meet = -1;
            // wetTo grows every pass that does not break, up to max, so an unbounded loop ends (EA-0291).
            for (int pass = 0; pass < RampPasses || rules.RampUntilClear; pass++)
            {
                for (int j = 1; j <= max + 1; j++) surface[j] = Fall(s0, j, run);
                for (int w = 1; w <= wetTo; w++)
                {
                    int i = from + dir * w;
                    if (i < 0 || i >= under.Length || under[i] < 0) continue;
                    // Leave clearance below the support block as well as the slab deck.
                    int need = Math.Min(s0, SurfaceOf(under[i] + rules.BridgeClearance + RampSupportClearance, true));
                    for (int j = 1; j <= max + 1; j++) surface[j] = Math.Max(surface[j], need - (int)Math.Floor(2.0 * Math.Abs(j - w) / run + 1e-9));
                }
                for (int j = max; j >= 1; j--) surface[j] = Math.Max(surface[j], surface[j + 1]);
                int found = -1;
                for (int j = 1; j <= max + 1 && found < 0; j++)
                {
                    int i = from + dir * j;
                    if (i < 0 || i >= top.Length) break;
                    if (SurfaceOf(top[i], false) >= surface[j]) found = j;
                }
                if (found < 0) { meet = -1; return null; }
                meet = found;
                if (found - 1 <= wetTo) break;
                wetTo = found - 1;
            }
            return surface;
        }

        int WaterAcross(double px, double pz, double nx, double nz, double half)
        {
            int w = -1;
            for (double o = -half - 0.5; o <= half + 0.5 + 1e-9; o += 0.5)
            {
                int x = (int)Math.Floor(px + nx * o), z = (int)Math.Floor(pz + nz * o);
                if (Math.Abs((x + 0.5 - px) * nx + (z + 0.5 - pz) * nz) > half + 1e-9) continue;
                var c = column(x, z);
                if (c.WaterTop > c.Top) w = Math.Max(w, c.WaterTop);
            }
            return w;
        }

        (double[] X, double[] Z, double[] A) Course(RoadData.Piece p, int vertex, double reach)
        {
            var lon = new List<double>(p.Lon);
            var lat = new List<double>(p.Lat);
            int at = vertex;
            double tol = 0.5 / data.Units;
            // Compare endpoints and length because rereading a tile creates new piece objects.
            var used = new List<RoadData.Piece> { p };
            bool Same(RoadData.Piece a, RoadData.Piece b) => a.Road == b.Road && a.Lon.Length == b.Lon.Length
                && a.Lon[0] == b.Lon[0] && a.Lat[0] == b.Lat[0] && a.Lon[^1] == b.Lon[^1] && a.Lat[^1] == b.Lat[^1];
            for (int dir = +1; dir >= -1; dir -= 2)
            {
                int node = dir > 0 ? p.EndNode : p.StartNode;
                for (int joins = 0; joins < 8 && node < 0; joins++)
                {
                    int end = dir > 0 ? lon.Count - 1 : 0;
                    if (Along(lon, lat, at, end) >= reach) break;
                    double eLon = lon[end], eLat = lat[end];
                    RoadData.Piece next = null;
                    bool reversed = false;
                    foreach (int t in TilesAt(eLon, eLat, tol))
                    {
                        foreach (var q in data.Tile(t))
                        {
                            if (q.Road != p.Road || used.Exists(u => Same(u, q))) continue;
                            bool head = Math.Abs(q.Lon[0] - eLon) <= tol && Math.Abs(q.Lat[0] - eLat) <= tol;
                            bool tail = Math.Abs(q.Lon[^1] - eLon) <= tol && Math.Abs(q.Lat[^1] - eLat) <= tol;
                            if (dir > 0 ? head : tail) { next = q; reversed = false; }
                            else if (dir > 0 ? tail : head) { next = q; reversed = true; }
                            if (next != null) break;
                        }
                        if (next != null) break;
                    }
                    if (next == null) break;
                    used.Add(next);
                    int m = next.Lon.Length;
                    var addLon = new List<double>(m - 1);
                    var addLat = new List<double>(m - 1);
                    for (int i = 1; i < m; i++)
                    {
                        int src = dir > 0 ? (reversed ? m - 1 - i : i) : (reversed ? i : m - 1 - i);
                        addLon.Add(next.Lon[src]);
                        addLat.Add(next.Lat[src]);
                    }
                    if (dir > 0)
                    {
                        lon.AddRange(addLon);
                        lat.AddRange(addLat);
                    }
                    else
                    {
                        addLon.Reverse();
                        addLat.Reverse();
                        lon.InsertRange(0, addLon);
                        lat.InsertRange(0, addLat);
                        at += addLon.Count;
                    }
                    node = dir > 0 ? (reversed ? next.StartNode : next.EndNode) : (reversed ? next.EndNode : next.StartNode);
                }
            }
            var x = new List<double>(lon.Count);
            var z = new List<double>(lon.Count);
            int start = 0;
            for (int i = 0; i < lon.Count; i++)
            {
                geo.FromGeo(lat[i], lon[i], out double px, out double pz);
                if (x.Count > 0 && geo.AcrossSeam(x[^1], px))
                {
                    if (i <= at) { x.Clear(); z.Clear(); start = i; }
                    else break;
                }
                if (x.Count > 0 && x[^1] == px && z[^1] == pz) { if (i <= at) start++; continue; }
                x.Add(px);
                z.Add(pz);
            }
            int ci = Math.Min(at - start, x.Count - 1);
            if (x.Count < 2 || ci < 0) return (null, null, null);
            var a = new double[x.Count];
            for (int i = ci + 1; i < x.Count; i++) a[i] = a[i - 1] + RoadCourses.Dist((x[i - 1], z[i - 1]), (x[i], z[i]));
            for (int i = ci - 1; i >= 0; i--) a[i] = a[i + 1] - RoadCourses.Dist((x[i + 1], z[i + 1]), (x[i], z[i]));
            if (a[^1] < reach)
            {
                double dx = x[^1] - x[^2], dz = z[^1] - z[^2], d = Math.Sqrt(dx * dx + dz * dz), more = reach - a[^1] + 1;
                x.Add(x[^1] + dx / d * more); z.Add(z[^1] + dz / d * more);
                a = Append(a, a[^1] + more);
            }
            if (a[0] > -reach)
            {
                double dx = x[0] - x[1], dz = z[0] - z[1], d = Math.Sqrt(dx * dx + dz * dz), more = reach + a[0] + 1;
                x.Insert(0, x[0] + dx / d * more); z.Insert(0, z[0] + dz / d * more);
                var b = new double[a.Length + 1];
                b[0] = a[0] - more;
                Array.Copy(a, 0, b, 1, a.Length);
                a = b;
            }
            return (x.ToArray(), z.ToArray(), a);
        }

        static double[] Append(double[] a, double v)
        {
            var b = new double[a.Length + 1];
            Array.Copy(a, b, a.Length);
            b[^1] = v;
            return b;
        }

        double Along(List<double> lon, List<double> lat, int i, int j)
        {
            if (i > j) (i, j) = (j, i);
            double sum = 0;
            for (int k = i; k < j; k++)
            {
                geo.FromGeo(lat[k], lon[k], out double ax, out double az);
                geo.FromGeo(lat[k + 1], lon[k + 1], out double bx, out double bz);
                if (geo.AcrossSeam(ax, bx)) return double.MaxValue;
                sum += RoadCourses.Dist((ax, az), (bx, bz));
            }
            return sum;
        }

        IEnumerable<int> TilesAt(double lon, double lat, double tol)
        {
            var seen = new HashSet<int>();
            foreach (double dl in new[] { -tol, tol })
                foreach (double dt in new[] { -tol, tol })
                {
                    int t = data.TileAt((int)Math.Floor(lon + dl), (int)Math.Floor(lat + dt));
                    if (t >= 0 && seen.Add(t)) yield return t;
                }
        }

        /// <summary>Point at a distance in blocks along a course, extrapolated past its ends.</summary>
        public static void PointAt(double[] x, double[] z, double[] a, double along, out double px, out double pz)
        {
            int i = 0;
            while (i < a.Length - 2 && a[i + 1] < along) i++;
            double len = a[i + 1] - a[i], t = len > 0 ? (along - a[i]) / len : 0;
            px = x[i] + (x[i + 1] - x[i]) * t;
            pz = z[i] + (z[i + 1] - z[i]) * t;
        }

        static void Clip(double[] x, double[] z, double[] a, double from, double to, out double[] cx, out double[] cz, out double[] ca)
        {
            var lx = new List<double>(); var lz = new List<double>(); var la = new List<double>();
            PointAt(x, z, a, from, out double px, out double pz);
            lx.Add(px); lz.Add(pz); la.Add(from);
            for (int i = 0; i < a.Length; i++)
                if (a[i] > from && a[i] < to) { lx.Add(x[i]); lz.Add(z[i]); la.Add(a[i]); }
            PointAt(x, z, a, to, out px, out pz);
            lx.Add(px); lz.Add(pz); la.Add(to);
            cx = lx.ToArray(); cz = lz.ToArray(); ca = la.ToArray();
        }

        /// <summary>Bridges whose footprints overlap the 32 by 32 block area starting at the given coordinates.</summary>
        public List<Bridge> Near(int x0, int z0)
        {
            if (Plans != null) return Plans.BridgesIn(x0, z0, x0 + 32, z0 + 32);
            var found = new List<Bridge>();
            // Bridges and approaches span less than a degree, so one neighbouring tile covers crossings outside this chunk.
            foreach (int tile in RoadData.TilesIn(data, geo, x0 - 1, z0 - 1, x0 + 33, z0 + 33, 1, true))
                foreach (var br in Tile(tile))
                    if (br.MaxX >= x0 && br.MinX <= x0 + 32 && br.MaxZ >= z0 && br.MinZ <= z0 + 32) found.Add(br);
            return found;
        }

        /// <summary>Clears cached bridge shapes in the box and two surrounding tiles for terrain resampling.</summary>
        public void Forget(double x0, double z0, double x1, double z1)
        {
            foreach (int tile in RoadData.TilesIn(data, geo, Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1), 2, false))
                tiles.TryRemove(tile, out _);
            Plans?.Forget(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1));
        }

        /// <summary>Station index or -1 off the bridge, with the outer flag and local direction.</summary>
        public static int At(Bridge b, double x, double z, out bool outer, out double dx, out double dz)
        {
            double gAlong = (x - b.X0) * b.UX + (z - b.Z0) * b.UZ, gOff = Math.Abs((x - b.X0) * b.UZ - (z - b.Z0) * b.UX);
            int g = (int)Math.Floor(gAlong + 0.5) - b.First;
            double gReach = RoadCourses.Reach(b.Width, b.UX, b.UZ);
            bool onGrid = g >= b.GridLo && g <= b.GridHi && gOff <= gReach + 1;
            // A grid parapet must yield to a turning approach walkway beyond the river.
            if (onGrid && gOff <= gReach)
            {
                outer = false;
                dx = b.UX;
                dz = b.UZ;
                return g;
            }
            int k = Nearest(b, x, z, out outer, out dx, out dz);
            if (onGrid && (k < 0 || outer || (g >= b.Lo && g <= b.Hi)))
            {
                outer = true;
                dx = b.UX;
                dz = b.UZ;
                return g;
            }
            return k;
        }

        static int Nearest(Bridge b, double x, double z, out bool outer, out double dx, out double dz)
        {
            outer = false;
            dx = dz = 0;
            double best = double.MaxValue, along = 0;
            bool beyond = false;
            int last = b.LX.Length - 2;
            for (int i = 0; i <= last; i++)
            {
                double sx = b.LX[i + 1] - b.LX[i], sz = b.LZ[i + 1] - b.LZ[i], len2 = sx * sx + sz * sz;
                if (len2 <= 0) continue;
                double raw = ((x - b.LX[i]) * sx + (z - b.LZ[i]) * sz) / len2, t = Math.Clamp(raw, 0, 1);
                double ex = x - (b.LX[i] + t * sx), ez = z - (b.LZ[i] + t * sz), d2 = ex * ex + ez * ez;
                if (d2 < best)
                {
                    best = d2;
                    beyond = (i == 0 && raw < 0) || (i == last && raw > 1);
                    along = b.LA[i] + t * (b.LA[i + 1] - b.LA[i]);
                    double len = Math.Sqrt(len2);
                    dx = sx / len;
                    dz = sz / len;
                }
            }
            if (best == double.MaxValue || beyond) return -1;
            double reach = RoadCourses.Reach(b.Width, dx, dz), off = Math.Sqrt(best);
            if (off > reach + 1) return -1;
            int k = (int)Math.Floor(along + 0.5) - b.First;
            if (k < 0 || k >= b.Span) return -1;
            outer = off > reach;
            return k;
        }

        /// <summary>Column block placement; TopHalf selects a bottom slab, and TopY of -1 leaves the road on the ground.</summary>
        public readonly struct ColumnPlan
        {
            public readonly int FillFrom, FillTo, SoffitY, TopY;
            public readonly Soffit Shape;
            public readonly bool TopHalf, Parapet;
            public ColumnPlan(int fillFrom, int fillTo, int soffitY, Soffit shape, int topY, bool topHalf, bool parapet)
            {
                FillFrom = fillFrom; FillTo = fillTo; SoffitY = soffitY; Shape = shape; TopY = topY; TopHalf = topHalf; Parapet = parapet;
            }
            public static readonly ColumnPlan Nothing = new(0, -1, -1, Soffit.Full, -1, false, false);
            public int Highest => TopY < 0 ? -1 : Parapet ? TopY + 1 : TopY;
        }

        // Settled chunk ground can differ from the terrain model by a block. An outer column carries the parapet where its
        // station has one, else the deck's block and fill: a shoulder for the embankment, a column wider than the road (EA-0266).
        public static ColumnPlan Plan(Bridge b, int k, bool outer, int ground, bool wet)
        {
            int surface = Math.Max(b.Surface[k], SurfaceOf(ground, false));
            int deck = TopBlock(surface, out bool half);
            if (deck <= ground && !half) return ColumnPlan.Nothing;
            bool parapet = outer && b.Parapet[k];
            int from = ground + 1, soffitY = -1;
            var shape = Soffit.Full;
            switch (b.Parts[k])
            {
                case Part.Approach:
                    if (wet) from = Math.Max(from, deck - 1);
                    break;
                case Part.Arch:
                    if (b.SoffitY[k] > ground + 1)
                    {
                        soffitY = b.SoffitY[k];
                        shape = b.SoffitShape[k];
                        from = soffitY + 1;
                    }
                    break;
            }
            return new ColumnPlan(from, deck - 1, soffitY, shape, deck, half && !parapet, parapet);
        }
    }
}
