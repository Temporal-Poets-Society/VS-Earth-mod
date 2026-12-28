using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// River bend rules (EA-0483): the courses as a river lays them, not as the data's grid does. The river data runs in eight
    /// directions on a 15" or 3" grid, simplified to a vertex every few hundred metres, so at 1:10 a course is straight legs of
    /// 50 to 150 blocks with corners between. The smoothing before these rules (RiverStraighten's cornerSigma, still what older
    /// worlds have) rounds only the corner itself, and not at all at a confluence or at a point the data has in a lake.
    /// <list type="number">
    /// <item><b>Stems.</b> The courses are taken along whole rivers: a reach goes on into the next while it is its largest
    /// inflow, so a river is smooth past its tributaries. A tributary's end follows the place where it joins (<see cref="JoinEnds"/>).</item>
    /// <item><b>Smoothing</b> (<see cref="Smooth"/>): a Gaussian along the stem, longer where the data has lake points: those were
    /// never moved onto the valley's floor and are the 15" grid's own steps. A course the water mask measured moves by no more
    /// than the measured half width.</item>
    /// <item><b>Bends</b> (<see cref="Swing"/>): the swings the data is too coarse to show, a wave about 11 river widths long
    /// (Leopold and Wolman 1960), less where the river falls fast, where it is already curved and where its water is measured.
    /// Their place comes from the stem's lower end and the way along it, so it is the same in whatever order land is made.</item>
    /// <item><b>Widths</b> (<see cref="EaseWidths"/>): along the stem a width changes over a stretch, not at a point.</item>
    /// </list>
    /// Streams of the streams layer go through the same steps (<see cref="BendStreams"/>), and there each point is also held to
    /// ground no higher than the course's own, as the layer can read the land.
    /// </summary>
    internal static class RiverBends
    {
        /// <summary>EarthParams.RiverBendRules' newest. 0: the courses as before (every world made before). 1: gentle bends, the
        /// author's choice from the pictures of 28 December 2026 (decision 0162).</summary>
        public const int RulesVersion = 1;

        /// <summary>The smoothing's sigma (m) where the data runs in 15" steps (its lake points): about one cell.</summary>
        const double GridSmoothMetres = 450;
        /// <summary>How far (m) the course may move where it enters or leaves a lake of the data.</summary>
        const double LakeDoorMetres = 100;
        /// <summary>How far apart (blocks) the line is laid out, before it is thinned (<see cref="Tolerance"/>).</summary>
        const double Step = 4;
        /// <summary>A bend's length in river widths, and the least width (blocks) bends are laid out for: a one-block stream's would
        /// be shorter than blocks can show.</summary>
        const double WaveWidths = 11, LeastWidth = 4;
        /// <summary>A bend's swing in river widths (real rivers' are 1 to 3 at a wave of 11), and the most of it chance gives one.</summary>
        const double SwingWidths = 1.1, MostChance = 1.4;
        /// <summary>The furthest a bend swings from the course (m), and from one through the data's lake points.</summary>
        const double MostSwingMetres = 200, MostSwingInLakeMetres = 100;
        /// <summary>How far, in bends' swings, the whole row of bends wanders to one side and the other over several of them.</summary>
        const double LongShare = 1.1;
        /// <summary>The share of the measured half width a bend may use where the mask draws the river's water, and where the river is
        /// about a pixel of it wide or less; the measured half widths (m) between which the one goes over into the other.</summary>
        const double MeasuredShare = 0.35, NarrowShare = 1.6, NarrowMetres = 50, BroadMetres = 110;
        /// <summary>The falls (m per m) from which a river swings less, and from which it swings least; what is left then.</summary>
        const double SlopeFull = 0.001, SlopeLeast = 0.008, SteepShare = 0.25;
        /// <summary>A bend's swing times the course's own curvature stays under this, so no bend closes on itself.</summary>
        const double CurveShare = 0.3;
        /// <summary>The mean land round a river, metres over it: up to this a valley's floor, from this a slope.</summary>
        const double FloorRise = 8, SlopeRise = 40;
        /// <summary>How far apart along a river (m) the mean land is asked for; its own cells are some 740 m.</summary>
        const double MeanLandStep = 250;
        /// <summary>How fast (blocks per block along) a half width may grow or shrink.</summary>
        const double WidthTaper = 1.0 / 20;
        /// <summary>A stream's bend may climb this many blocks above the ground under its course.</summary>
        const int StreamClimb = 1;

        /// <summary>The courses a set of rules numbers applies to: worlds whose courses are smoothed at all (about 1:50 and
        /// finer; coarser, the water is wider than the data's steps).</summary>
        public static bool Applies(int rules, double blockMetres) =>
            rules > 0 && blockMetres > 0 && RiverNetwork.CourseSmoothMetres / blockMetres >= RiverNetwork.CourseSmoothMinBlocks;

        /// <summary>The courses to bend, per reach (null or shorter than 2 for none), in world blocks; replaced in place.</summary>
        public sealed class Lines
        {
            public IReadOnlyList<RiverReach> Reaches;
            public bool[] Keep;
            public double[][] X, Z, Level;
            public bool[][] Fixed;
            /// <summary>Per vertex, the half width the mask measured (blocks, 0 none); null for none.</summary>
            public double[][] Hold;
            /// <summary>Per vertex, the half width drawn where measured (blocks, 0 the flow's); null where widths stay.</summary>
            public double[][] Width;
            /// <summary>The half width drawn for a discharge.</summary>
            public Func<double, double> HalfWidth;
            /// <summary>The half width drawn for a discharge where measured.</summary>
            public Func<double, double, double> Drawn;
            /// <summary>The land's top (blocks; int.MaxValue in water) the bends are held to; null for none.</summary>
            public Func<double, double, int> Land;
            /// <summary>The land's mean height (m) round a place, some 700 m across (NaN: none); null for none. A bend is held to
            /// the valley's floor with it (<see cref="ValleyShare"/>).</summary>
            public Func<double, double, double> MeanLand;
            public Func<double, double, bool> AcrossSeam;
            public double BlockMetres;
        }

        /// <summary>A river from its head to where it ends or joins a larger one: its reaches, and once laid out how far its
        /// ends are moved to stay joined.</summary>
        sealed class Stem
        {
            public int[] Reaches;
            /// <summary>Its length, and the stretch at its ends that follows where they move (blocks).</summary>
            public double Length, Ease;
            public double StartX, StartZ, EndX, EndZ;
            public bool Laid;
            public int State;
        }

        /// <summary>A place where another course begins or ends on a river's line (a delta's branch, a side arm): the stem it is on,
        /// how far along, and where that point of it went.</summary>
        sealed class Anchor
        {
            public int Stem = int.MaxValue;
            public double S, X, Z;
        }

        public static void Apply(Lines c)
        {
            int nr = c.Reaches.Count;
            var stemOf = new int[nr];
            var stems = Stems(c, stemOf);
            var anchors = new Dictionary<(long, long), Anchor>();
            var firstX = new double[nr]; var firstZ = new double[nr];
            for (int r = 0; r < nr; r++) if (Has(c, r)) { firstX[r] = c.X[r][0]; firstZ[r] = c.Z[r][0]; }
            var ends = new (double X0, double Z0, double X1, double Z1)[stems.Count];
            for (int i = 0; i < stems.Count; i++)
            {
                var rs = stems[i].Reaches;
                int a = rs[0], b = rs[^1];
                ends[i] = (c.X[a][0], c.Z[a][0], c.X[b][^1], c.Z[b][^1]);
                anchors.TryAdd(Key(ends[i].X0, ends[i].Z0), new Anchor());
                anchors.TryAdd(Key(ends[i].X1, ends[i].Z1), new Anchor());
            }
            var room = Rooms(c, stems, stemOf);
            ParallelWork.For(stems.Count, () => new Buffers(), (i, b) => LayOut(c, stems[i], i, b, room, anchors), null, chunk: 4);
            for (int i = 0; i < stems.Count; i++) JoinEnds(c, stems, i, stemOf, anchors, ends, firstX, firstZ, 0);
        }

        static bool Has(Lines c, int r) => c.Keep[r] && c.X[r] != null && c.X[r].Length >= 2;
        static (long, long) Key(double x, double z) => ((long)Math.Round(x * 64), (long)Math.Round(z * 64));

        /// <summary>The rivers: each reach goes on into the next while it is its largest inflow (the first of equals) and ends on
        /// its first vertex.</summary>
        static List<Stem> Stems(Lines c, int[] stemOf)
        {
            int nr = c.Reaches.Count;
            var into = new int[nr];
            Array.Fill(into, -1);
            for (int r = 0; r < nr; r++)
            {
                if (!Has(c, r)) continue;
                int nx = c.Reaches[r].Next;
                if (nx < 0 || nx >= nr || !Has(c, nx) || Key(c.X[r][^1], c.Z[r][^1]) != Key(c.X[nx][0], c.Z[nx][0])) continue;
                if (into[nx] < 0 || c.Reaches[r].Q > c.Reaches[into[nx]].Q) into[nx] = r;
            }
            var stems = new List<Stem>();
            var chain = new List<int>();
            for (int r = 0; r < nr; r++)
            {
                if (!Has(c, r) || into[r] >= 0) continue;
                chain.Clear();
                for (int k = r; ;)
                {
                    chain.Add(k);
                    stemOf[k] = stems.Count;
                    int nx = c.Reaches[k].Next;
                    if (nx < 0 || nx >= nr || into[nx] != k) break;
                    k = nx;
                }
                stems.Add(new Stem { Reaches = chain.ToArray() });
            }
            return stems;
        }

        /// <summary>The width (blocks) a river's bends are laid out for: its real one, or as drawn where the game draws it wider.</summary>
        static double BendWidth(Lines c, double q) => 2 * Math.Max(LeastWidth / 2, Math.Max(c.HalfWidth(q), 0.5 * RiverNetwork.RealWidthMetres(q) / c.BlockMetres));

        /// <summary>The furthest (blocks) a river this wide swings from its course.</summary>
        static double Furthest(Lines c, double wide) => (1 + LongShare) * Math.Min(MostSwingMetres / c.BlockMetres, SwingWidths * MostChance * wide);

        /// <summary>Per reach and piece how far it may swing before it comes near another river (RiverRoom), measured on the courses as
        /// they come, before any of them is laid out.</summary>
        static float[][] Rooms(Lines c, List<Stem> stems, int[] stemOf)
        {
            int nr = c.Reaches.Count;
            var courses = new RiverRoom.Course[nr];
            for (int r = 0; r < nr; r++) courses[r].River = -1;
            var endsOn = new int[stems.Count]; var joins = new double[stems.Count]; var length = new double[stems.Count];
            ParallelWork.For(stems.Count, i =>
            {
                double s = 0, wide = 0;
                foreach (int r in stems[i].Reaches)
                {
                    double q = c.Reaches[r].Q;
                    wide = BendWidth(c, q);
                    courses[r] = new RiverRoom.Course
                    {
                        River = i, Start = s, Half = c.HalfWidth(q), Swing = Furthest(c, wide),
                    };
                    double[] x = c.X[r], z = c.Z[r];
                    for (int k = 1; k < x.Length; k++) if (!c.AcrossSeam(x[k - 1], x[k])) s += Math.Sqrt((x[k] - x[k - 1]) * (x[k] - x[k - 1]) + (z[k] - z[k - 1]) * (z[k] - z[k - 1]));
                }
                int last = stems[i].Reaches[^1], nx = c.Reaches[last].Next;
                endsOn[i] = nx >= 0 && nx < nr && Has(c, nx) && Key(c.X[last][^1], c.Z[last][^1]) == Key(c.X[nx][0], c.Z[nx][0]) ? stemOf[nx] : -1;
                length[i] = s;
                stems[i].Ease = joins[i] = Math.Max(2 * RiverNetwork.CourseSmoothMetres / c.BlockMetres, WaveWidths * wide * 0.5);
            }, chunk: 256);
            var near = new RiverRoom(c.X, c.Z, courses, endsOn, joins, length, c.AcrossSeam);
            var room = new float[nr][];
            ParallelWork.For(nr, r => room[r] = near.Of(r), chunk: 256);
            return room;
        }

        struct Pt
        {
            /// <summary>The course's point, the way along it, its level.</summary>
            public double X, Z, S, Lev;
            /// <summary>The smoothing's sigma, how far the point may move, the mask's half width (0 none), all in blocks.</summary>
            public double Sigma, Limit, Hold;
            /// <summary>How far it may swing before it comes near another river (blocks).</summary>
            public double Room;
            /// <summary>The half width drawn, the flow's, and the river's width bends are laid out for.</summary>
            public double Half, Flow, Wide;
            /// <summary>Smoothed; bent.</summary>
            public double SX, SZ, BX, BZ;
            public bool Fixed, Keep;
            /// <summary>The first vertex of a reach.</summary>
            public bool Start;
        }

        /// <summary>A worker's buffers, reused from stem to stem.</summary>
        sealed class Buffers
        {
            public Pt[] P = new Pt[1024];
            public double[] A = new double[1024], B = new double[1024];
            public int N;
            public readonly Stack<(int, int)> Spans = new Stack<(int, int)>();

            public ref Pt Add()
            {
                if (N == P.Length) Array.Resize(ref P, N * 2);
                P[N] = default;
                return ref P[N++];
            }

            public void Fit()
            {
                if (A.Length < N) { A = new double[P.Length]; B = new double[P.Length]; }
            }
        }

        /// <summary>One river laid out with its ends where they were. A river across the ring's seam is left as it is.</summary>
        static void LayOut(Lines c, Stem stem, int id, Buffers b, float[][] room, Dictionary<(long, long), Anchor> anchors)
        {
            if (!Sample(c, stem, b, room)) return;
            b.Fit();
            stem.Laid = true;
            stem.Length = b.P[b.N - 1].S;
            Smooth(b);
            OwnLoops(c, b);
            if (c.Width != null) EaseWidths(c, b);
            Swing(c, b);
            if (c.Land != null) HoldToLand(c, b);
            for (int i = 0; i < b.N; i++)
            {
                ref var p = ref b.P[i];
                if (!anchors.TryGetValue(Key(p.X, p.Z), out var a)) continue;
                // (the ends of this river itself are where others may begin too; the lowest stem not merely ending there wins)
                if (i == 0 || i == b.N - 1) continue;
                lock (a) if (id < a.Stem) { a.Stem = id; a.S = p.S; a.X = p.BX; a.Z = p.BZ; }
            }
            Write(c, stem, b);
        }

        static bool Sample(Lines c, Stem stem, Buffers b, float[][] rooms)
        {
            b.N = 0;
            double s = 0, grid = GridSmoothMetres / c.BlockMetres, fine = RiverNetwork.CourseSmoothMetres / c.BlockMetres, door = LakeDoorMetres / c.BlockMetres;
            foreach (int r in stem.Reaches)
            {
                double[] x = c.X[r], z = c.Z[r], lev = c.Level[r], w = c.Width?[r], h = c.Hold?[r];
                var f = c.Fixed[r];
                var room = rooms[r];
                double q = c.Reaches[r].Q, flow = c.HalfWidth(q), wide = BendWidth(c, q);
                for (int k = 0; k < x.Length; k++)
                {
                    if (k == 0)
                    {
                        if (b.N > 0) { b.P[b.N - 1].Start = true; continue; }
                        ref var p0 = ref b.Add();
                        p0.X = x[0]; p0.Z = z[0]; p0.Lev = lev[0]; p0.Fixed = f[0];
                        Facts(ref p0, 0, 0, f[0] && f[1]);
                        continue;
                    }
                    if (c.AcrossSeam(x[k - 1], x[k])) return false;
                    double dx = x[k] - x[k - 1], dz = z[k] - z[k - 1], len = Math.Sqrt(dx * dx + dz * dz);
                    int n = Math.Max(1, (int)Math.Ceiling(len / Step));
                    for (int u = 1; u <= n; u++)
                    {
                        double t = (double)u / n;
                        ref var p = ref b.Add();
                        p.X = u == n ? x[k] : x[k - 1] + dx * t; p.Z = u == n ? z[k] : z[k - 1] + dz * t;
                        p.S = s + len * t;
                        p.Lev = lev[k - 1] + (lev[k] - lev[k - 1]) * t;
                        p.Fixed = u == n ? f[k] : f[k - 1] && f[k];
                        Facts(ref p, k - 1, t, f[k - 1] && f[k]);
                    }
                    s += len;
                }

                void Facts(ref Pt p, int k, double t, bool lake)
                {
                    int k1 = Math.Min(k + 1, x.Length - 1);
                    p.Hold = h != null ? RiverStraighten.WidthBetween(h[k], h[k1], t) : 0;
                    double m = w != null ? RiverStraighten.WidthBetween(w[k], w[k1], t) : 0;
                    p.Flow = flow;
                    p.Half = m > 0 ? c.Drawn(q, m) : flow;
                    p.Wide = wide;
                    p.Room = room != null ? room[k] : double.PositiveInfinity;
                    p.Sigma = lake ? grid : fine;
                    p.Limit = p.Hold > 0 ? p.Hold * (3 - 2 * Broad(c, p.Hold)) : double.PositiveInfinity;
                }
            }
            // where the course comes into the data's lake points and leaves them it stays near the lake's shore
            for (int i = 1; i < b.N; i++)
                if (b.P[i].Fixed != b.P[i - 1].Fixed)
                {
                    int at = b.P[i].Fixed ? i : i - 1;
                    b.P[at].Limit = Math.Min(b.P[at].Limit, door);
                }
            return b.N >= 3 && s > 0;
        }

        /// <summary>How far a measured river is one whose water the mask draws (1) and not one about a pixel wide (0), whose place it
        /// gives no better than to a pixel or two.</summary>
        static double Broad(Lines c, double hold) => Geo.SmoothStep((hold * c.BlockMetres - NarrowMetres) / (BroadMetres - NarrowMetres));

        /// <summary>The smoothing's bell by the squared distance in sigmas, out to 2.5 of them, in this many steps a sigma squared.</summary>
        const int BellSteps = 1024;
        static readonly double[] Bell = BellTable();
        static double[] BellTable()
        {
            var bell = new double[(int)(2.5 * 2.5 * BellSteps)];
            for (int i = 0; i < bell.Length; i++) bell[i] = PortableMath.Exp(-0.5 * (i + 0.5) / BellSteps);
            return bell;
        }

        /// <summary>Smoothed along the way by each point's sigma, easing in from the ends, within its limit.</summary>
        static void Smooth(Buffers b)
        {
            var p = b.P;
            int n = b.N;
            // no jump in the smoothing or in the limit from one point to the next
            for (int i = 1; i < n; i++)
            {
                double ds = p[i].S - p[i - 1].S;
                p[i].Sigma = Math.Min(p[i].Sigma, p[i - 1].Sigma + 0.25 * ds);
                p[i].Limit = Math.Min(p[i].Limit, p[i - 1].Limit + 0.5 * ds);
            }
            for (int i = n - 2; i >= 0; i--)
            {
                double ds = p[i + 1].S - p[i].S;
                p[i].Sigma = Math.Min(p[i].Sigma, p[i + 1].Sigma + 0.25 * ds);
                p[i].Limit = Math.Min(p[i].Limit, p[i + 1].Limit + 0.5 * ds);
            }
            double end = p[n - 1].S;
            for (int i = 0; i < n; i++)
            {
                double sg = p[i].Sigma, s = p[i].S, ws = 1, x = p[i].X, z = p[i].Z, per = BellSteps / (sg * sg);
                // (a sample every 0.4 sigma or closer, the same ones to either side)
                int apart = Math.Max(1, (int)(0.4 * sg / Step));
                for (int side = -apart; side <= apart; side += 2 * apart)
                    for (int j = i + side; j >= 0 && j < n; j += side)
                    {
                        double d = p[j].S - s, at = d * d * per;
                        if (at >= Bell.Length) break;
                        double w = Bell[(int)at];
                        ws += w; x += w * p[j].X; z += w * p[j].Z;
                    }
                double k = Geo.SmoothStep(Math.Min(s, end - s) / (2 * sg));
                double mx = (x / ws - p[i].X) * k, mz = (z / ws - p[i].Z) * k, moved = Math.Sqrt(mx * mx + mz * mz), lim = p[i].Limit;
                if (moved > 0 && !double.IsPositiveInfinity(lim)) { double f = lim / Math.Sqrt(lim * lim + moved * moved); mx *= f; mz *= f; }
                p[i].SX = p[i].BX = p[i].X + mx;
                p[i].SZ = p[i].BZ = p[i].Z + mz;
            }
        }

        /// <summary>The room a river has to its own other loops, as smoothed: half the way across a neck, less its water. A neck: more
        /// than a bend on along the river, and less than half that way across.</summary>
        static void OwnLoops(Lines c, Buffers b)
        {
            var p = b.P;
            int n = b.N, from = 0;
            for (int i = 0, every; i < n; i += every)
            {
                double wide = p[i].Wide, water = 2 * p[i].Flow + RiverRoom.Between, near = 2 * Furthest(c, wide) + water;
                every = Math.Max(2, (int)(0.5 * wide / Step));
                while (from < n && p[from].S < p[i].S + WaveWidths * wide) from++;
                for (int j = from; j < n;)
                {
                    double dx = p[j].SX - p[i].SX, dz = p[j].SZ - p[i].SZ, d = Math.Sqrt(dx * dx + dz * dz);
                    // (the course can't be back before it has run what is missing)
                    if (d >= near) { j += Math.Max(1, (int)((d - near) / Step)); continue; }
                    if (d < 0.5 * (p[j].S - p[i].S))
                    {
                        double room = Math.Max(0, 0.5 * (d - water));
                        p[i].Room = Math.Min(p[i].Room, room);
                        p[j].Room = Math.Min(p[j].Room, room);
                    }
                    j += every;
                }
            }
        }

        /// <summary>The bends: a wave across the smoothed course, its crests a little full, as a meander's are.</summary>
        static void Swing(Lines c, Buffers b)
        {
            var p = b.P;
            int n = b.N;
            double most = MostSwingMetres / c.BlockMetres, mostLake = MostSwingInLakeMetres / c.BlockMetres, end = p[n - 1].S;
            var amp = b.A; var phase = b.B;
            int px = (int)Math.Round(p[n - 1].X), pz = (int)Math.Round(p[n - 1].Z);
            long seed = ((long)px << 32) ^ (uint)pz;
            Wander longer = new Wander(seed, 0.5, 484), larger = new Wander(seed, 2.5, 485), aside = new Wander(seed, 4.5, 486);
            // the wave's phase (in waves) from the lower end up, each wave a little longer or shorter than the last
            double at = StableHash.Unit(seed, 0, 0, 0, 483);
            for (int i = n - 1; i >= 0; i--)
            {
                if (i < n - 1) at += (p[i + 1].S - p[i].S) / (WaveWidths * p[i].Wide * (0.6 + 0.9 * longer.At(at * 0.8)));
                phase[i] = at;
            }
            int a = 0, z = 0, e = 0, g = 0;
            double valley = 1, askAt = 0, askStep = MeanLandStep / c.BlockMetres;
            for (int i = 0; i < n; i++)
            {
                double wide = p[i].Wide, wave = WaveWidths * wide, s = p[i].S;
                // the valley's fall over a wave either way
                while (p[a].S < s - wave) a++;
                while (z + 1 < n && p[z].S < s + wave) z++;
                double run = (p[z].S - p[a].S) * c.BlockMetres;
                double fall = run > 0 ? Math.Abs(p[a].Lev - p[z].Lev) / run : 0;
                double k = 1 - (1 - SteepShare) * Geo.SmoothStep((fall - SlopeFull) / (SlopeLeast - SlopeFull));
                double v = SwingWidths * wide * k * (MostChance - 1.2 + 1.2 * larger.At(phase[i] * 0.45));
                v = Math.Min(v, p[i].Fixed ? mostLake : most);
                if (p[i].Hold > 0) v = Math.Min(v, (NarrowShare + (MeasuredShare - NarrowShare) * Broad(c, p[i].Hold)) * p[i].Hold);
                // the smoothed course's own curve over a width either way
                while (p[e].S < s - wide) e++;
                while (g + 1 < n && p[g].S < s + wide) g++;
                if (e < i && g > i)
                {
                    double ax = p[i].SX - p[e].SX, az = p[i].SZ - p[e].SZ, bx = p[g].SX - p[i].SX, bz = p[g].SZ - p[i].SZ;
                    double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
                    double turn = la > 0 && lb > 0 ? Math.Abs(ax * bz - az * bx) / (la * lb) * 2 / (la + lb) : 0;
                    if (ax * bx + az * bz <= 0) v = 0;
                    else if (turn > 0) v = Math.Min(v, CurveShare / turn);
                }
                if (s >= askAt) { valley = ValleyShare(c, p[i]); askAt = s + askStep; }
                v *= valley;
                // a swing much smaller than the river's width shows as nothing but a ragged bank
                v *= Geo.SmoothStep((v / wide - 0.05) / 0.2);
                amp[i] = v * Geo.SmoothStep(Math.Min(s, end - s) / wave);
            }
            for (int i = 1; i < n; i++) p[i].Room = Math.Min(p[i].Room, p[i - 1].Room + 0.3 * (p[i].S - p[i - 1].S));
            for (int i = n - 2; i >= 0; i--) p[i].Room = Math.Min(p[i].Room, p[i + 1].Room + 0.3 * (p[i + 1].S - p[i].S));
            for (int i = 1; i < n; i++) amp[i] = Math.Min(amp[i], amp[i - 1] + 0.12 * (p[i].S - p[i - 1].S));
            for (int i = n - 2; i >= 0; i--) amp[i] = Math.Min(amp[i], amp[i + 1] + 0.12 * (p[i + 1].S - p[i].S));
            for (int i = 0; i < n; i++)
            {
                int i0 = Math.Max(0, i - 2), i1 = Math.Min(n - 1, i + 2);
                double tx = p[i1].SX - p[i0].SX, tz = p[i1].SZ - p[i0].SZ, tl = Math.Sqrt(tx * tx + tz * tz);
                if (tl <= 0 || amp[i] <= 0) continue;
                tx /= tl; tz /= tl;
                // (the phase runs up the river, so the along-way part leans the other way)
                double f = 2 * Math.PI * (phase[i] - Math.Floor(phase[i])), drift = LongShare * (2 * aside.At(phase[i] * 0.31) - 1),
                    across = amp[i] * (PortableMath.Sin(f) + drift), along = 0.35 * amp[i] * PortableMath.Sin(2 * f);
                // (short of the next river: hardly less while it is far, never past the room there is)
                if (!double.IsPositiveInfinity(p[i].Room))
                {
                    double u = across / Math.Max(p[i].Room, 1e-6), less = 1 / Math.Sqrt(Math.Sqrt(1 + u * u * u * u));
                    across *= less; along *= less;
                }
                p[i].BX = p[i].SX - tz * across + tx * along;
                p[i].BZ = p[i].SZ + tx * across + tz * along;
            }
        }

        /// <summary>A number between 0 and 1 that wanders along a river (StableHash.Noise along one line), its two ends kept from point to
        /// point.</summary>
        struct Wander
        {
            readonly long seed;
            readonly double line;
            readonly int salt;
            int at;
            double from, to;

            public Wander(long seed, double line, int salt)
            {
                this.seed = seed; this.line = line; this.salt = salt;
                at = int.MinValue;
                from = to = 0;
            }

            public double At(double x)
            {
                int i = (int)Math.Floor(x);
                if (i != at) { at = i; from = StableHash.Noise(i, line, seed, salt); to = StableHash.Noise(i + 1, line, seed, salt); }
                return from + (to - from) * Geo.SmoothStep(x - i);
            }
        }

        /// <summary>How much of a bend the valley leaves room for: all of it where the land round the river lies as low as the river
        /// (a plain, a broad floor), none where it stands high over it (a gorge, a mountain valley), since the bend would climb
        /// the slope.</summary>
        static double ValleyShare(Lines c, in Pt p)
        {
            if (c.MeanLand == null) return 1;
            double mean = c.MeanLand(p.X, p.Z);
            return double.IsNaN(mean) ? 1 : 1 - Geo.SmoothStep((mean - p.Lev - FloorRise) / (SlopeRise - FloorRise));
        }

        /// <summary>Half widths that change over a stretch: no faster than <see cref="WidthTaper"/> along (the narrower side
        /// widens towards the broad one), then averaged over two widths.</summary>
        static void EaseWidths(Lines c, Buffers b)
        {
            var p = b.P;
            int n = b.N;
            // as shares of the flow's half width: a river does not widen above a confluence for the flow that joins there
            for (int i = 1; i < n; i++) p[i].Half = Math.Max(p[i].Half, p[i].Flow * (p[i - 1].Half - WidthTaper * (p[i].S - p[i - 1].S)) / p[i - 1].Flow);
            for (int i = n - 2; i >= 0; i--) p[i].Half = Math.Max(p[i].Half, p[i].Flow * (p[i + 1].Half - WidthTaper * (p[i + 1].S - p[i].S)) / p[i + 1].Flow);
            Mean();

            void Mean()
            {
                // (over four half widths either way, by sums)
                var sum = b.A; var len = b.B;
                sum[0] = 0;
                for (int i = 1; i < n; i++) sum[i] = sum[i - 1] + 0.5 * (p[i].Half + p[i - 1].Half) * (p[i].S - p[i - 1].S);
                int lo = 0, hi = 0;
                for (int i = 0; i < n; i++)
                {
                    double r = Math.Min(4 * p[i].Half, Math.Min(p[i].S, p[n - 1].S - p[i].S));
                    while (lo > 0 && p[lo].S > p[i].S - r) lo--;
                    while (lo < i && p[lo + 1].S <= p[i].S - r) lo++;
                    if (hi < i) hi = i;
                    while (hi > i && p[hi].S > p[i].S + r) hi--;
                    while (hi + 1 < n && p[hi + 1].S <= p[i].S + r) hi++;
                    double span = p[hi].S - p[lo].S;
                    len[i] = span > 0 ? (sum[hi] - sum[lo]) / span : p[i].Half;
                }
                for (int i = 0; i < n; i++) p[i].Half = len[i];
            }
        }

        /// <summary>Streams: each point only as far from its course as the ground stays about as low as under the course.</summary>
        static void HoldToLand(Lines c, Buffers b)
        {
            var p = b.P;
            int n = b.N;
            var share = b.A;
            for (int i = 0; i < n; i++)
            {
                double dx = p[i].BX - p[i].X, dz = p[i].BZ - p[i].Z;
                share[i] = 1;
                if (dx * dx + dz * dz < 0.25) continue;
                int own = c.Land(p[i].X, p[i].Z);
                if (own == int.MaxValue) continue;
                double k = 1;
                for (; k > 0.2; k -= 0.3)
                    if (c.Land(p[i].X + k * dx, p[i].Z + k * dz) is var top && top != int.MaxValue && top <= own + StreamClimb) break;
                share[i] = k > 0.2 ? k : 0;
            }
            for (int i = 1; i < n; i++) share[i] = Math.Min(share[i], share[i - 1] + 0.06 * (p[i].S - p[i - 1].S));
            for (int i = n - 2; i >= 0; i--) share[i] = Math.Min(share[i], share[i + 1] + 0.06 * (p[i + 1].S - p[i].S));
            for (int i = 0; i < n; i++)
            {
                p[i].BX = p[i].X + share[i] * (p[i].BX - p[i].X);
                p[i].BZ = p[i].Z + share[i] * (p[i].BZ - p[i].Z);
            }
        }

        /// <summary>The bent line back into its reaches: the joints, the ends, the edges of the lake points and their levels, and what
        /// the line and its width need to stay within <see cref="Tolerance"/>.</summary>
        static void Write(Lines c, Stem stem, Buffers b)
        {
            var p = b.P;
            int n = b.N;
            p[0].Keep = p[n - 1].Keep = true;
            for (int i = 1; i < n - 1; i++)
                if (p[i].Start || p[i].Fixed && (!p[i - 1].Fixed || !p[i + 1].Fixed || p[i].Lev != p[i - 1].Lev)) p[i].Keep = true;
            for (int i = 1, from = 0; i < n; i++) if (p[i].Keep) { Thin(b, from, i); from = i; }
            int at = 0;
            foreach (int r in stem.Reaches)
            {
                int end = at + 1;
                while (end < n - 1 && !p[end].Start) end++;
                int count = 0;
                for (int i = at; i <= end; i++) if (p[i].Keep) count++;
                var x = new double[count]; var z = new double[count]; var lev = new double[count]; var fix = new bool[count];
                double flow = c.HalfWidth(c.Reaches[r].Q);
                bool own = false;
                if (c.Width != null) for (int i = at; i <= end && !own; i++) own = Math.Abs(p[i].Half - flow) > 0.03 * flow;
                var w = own ? new double[count] : null;
                for (int i = at, k = 0; i <= end; i++)
                {
                    if (!p[i].Keep) continue;
                    x[k] = p[i].BX; z[k] = p[i].BZ; lev[k] = p[i].Lev; fix[k] = p[i].Fixed;
                    if (w != null) w[k] = p[i].Half;
                    k++;
                }
                c.X[r] = x; c.Z[r] = z; c.Level[r] = lev; c.Fixed[r] = fix;
                if (c.Width != null) c.Width[r] = w;
                at = end;
            }
        }

        /// <summary>How far (blocks) the line may stray from its bends to need fewer pieces: a narrow river's banks hide it, a broad
        /// one's show each corner.</summary>
        static double Tolerance(double half) => Math.Clamp(5 / Math.Max(half, 0.1), 0.9, 1.4);

        /// <summary>Douglas-Peucker between kept points a and b, on place and width.</summary>
        static void Thin(Buffers b, int a0, int b0)
        {
            var p = b.P;
            b.Spans.Push((a0, b0));
            while (b.Spans.Count > 0)
            {
                var (a, e) = b.Spans.Pop();
                if (e <= a + 1) continue;
                double dx = p[e].BX - p[a].BX, dz = p[e].BZ - p[a].BZ, l2 = dx * dx + dz * dz, most = Tolerance(Math.Max(p[a].Half, p[e].Half));
                most *= most;
                int best = -1;
                for (int i = a + 1; i < e; i++)
                {
                    double qx = p[i].BX - p[a].BX, qz = p[i].BZ - p[a].BZ, t = l2 > 0 ? Math.Clamp((qx * dx + qz * dz) / l2, 0, 1) : 0;
                    double ex = qx - t * dx, ez = qz - t * dz, w = p[i].Half - p[a].Half - t * (p[e].Half - p[a].Half);
                    double d = Math.Max(ex * ex + ez * ez, w * w);
                    if (d > most) { most = d; best = i; }
                }
                if (best < 0) continue;
                p[best].Keep = true;
                b.Spans.Push((best, e));
                b.Spans.Push((a, best));
            }
        }

        /// <summary>A river's ends brought to where the rivers they meet went: its mouth to the joint's new place, a branch's or a
        /// side arm's start and end to its river's line; eased out along it. Rivers it depends on first.</summary>
        static void JoinEnds(Lines c, List<Stem> stems, int id, int[] stemOf, Dictionary<(long, long), Anchor> anchors,
            (double X0, double Z0, double X1, double Z1)[] ends, double[] firstX, double[] firstZ, int depth)
        {
            var stem = stems[id];
            if (stem.State != 0) return;
            stem.State = 1;
            int first = stem.Reaches[0], last = stem.Reaches[^1], nx = c.Reaches[last].Next;
            if (nx >= 0 && nx < stemOf.Length && Has(c, nx) && Key(ends[id].X1, ends[id].Z1) == Key(firstX[nx], firstZ[nx]))
            {
                JoinEnds(c, stems, stemOf[nx], stemOf, anchors, ends, firstX, firstZ, depth + 1);
                stem.EndX = c.X[nx][0] - ends[id].X1; stem.EndZ = c.Z[nx][0] - ends[id].Z1;
            }
            else On(ends[id].X1, ends[id].Z1, out stem.EndX, out stem.EndZ);
            On(ends[id].X0, ends[id].Z0, out stem.StartX, out stem.StartZ);
            stem.State = 2;
            if (!stem.Laid || stem.StartX == 0 && stem.StartZ == 0 && stem.EndX == 0 && stem.EndZ == 0) return;
            double s = 0, px = 0, pz = 0, total = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                s = 0;
                bool any = false;
                foreach (int r in stem.Reaches)
                {
                    double[] x = c.X[r], z = c.Z[r];
                    for (int k = 0; k < x.Length; k++)
                    {
                        double ox = x[k], oz = z[k];
                        if (any) s += Math.Sqrt((ox - px) * (ox - px) + (oz - pz) * (oz - pz));
                        any = true;
                        px = ox; pz = oz;
                        if (pass == 0) continue;
                        double e = Math.Min(stem.Ease, total), u = 1 - Geo.SmoothStep(s / e), v = 1 - Geo.SmoothStep((total - s) / e);
                        x[k] = ox + u * stem.StartX + v * stem.EndX;
                        z[k] = oz + u * stem.StartZ + v * stem.EndZ;
                    }
                }
                total = s;
                if (total <= 0) return;
            }

            void On(double x, double z, out double dx, out double dz)
            {
                dx = dz = 0;
                if (!anchors.TryGetValue(Key(x, z), out var a) || a.Stem == int.MaxValue || a.Stem == id) return;
                var o = stems[a.Stem];
                JoinEnds(c, stems, a.Stem, stemOf, anchors, ends, firstX, firstZ, depth + 1);
                double e = Math.Min(o.Ease, o.Length), u = 1 - Geo.SmoothStep(a.S / e), v = 1 - Geo.SmoothStep((o.Length - a.S) / e);
                dx = a.X + u * o.StartX + v * o.EndX - x;
                dz = a.Z + u * o.StartZ + v * o.EndZ - z;
            }
        }

        /// <summary>
        /// A stream system's courses bent (StreamLayer, before its levels are fitted to the land): the same steps on the reaches'
        /// own coordinates, held to the land drawn without the streams.
        /// </summary>
        /// <param name="land">The land's top (blocks; int.MaxValue in water) at a place, x continuous across the ring's seam.</param>
        public static void BendStreams(List<RiverReach> reaches, EarthGeometry geo, double blockMetres, Func<double, double> wrapped,
            Func<double, double, int> land)
        {
            int nr = reaches.Count;
            var c = new Lines
            {
                Reaches = reaches, Keep = new bool[nr], X = new double[nr][], Z = new double[nr][], Level = new double[nr][], Fixed = new bool[nr][],
                HalfWidth = _ => 0.5, Land = land, AcrossSeam = (_, _) => false, BlockMetres = blockMetres,
            };
            Array.Fill(c.Keep, true);
            double x0 = double.NaN;
            for (int r = 0; r < nr; r++)
            {
                var re = reaches[r];
                int n = re.Lon.Length;
                var x = c.X[r] = new double[n]; var z = c.Z[r] = new double[n]; var l = c.Level[r] = new double[n];
                for (int k = 0; k < n; k++)
                {
                    geo.FromGeo(re.Lat[k], re.Lon[k], out x[k], out z[k]);
                    if (double.IsNaN(x0)) x0 = x[k];
                    // (the whole system in one frame across the ring's seam)
                    x[k] = x0 + wrapped(x[k] - x0);
                    l[k] = re.Level[k];
                }
                c.Fixed[r] = re.Fixed;
            }
            Apply(c);
            for (int r = 0; r < nr; r++)
            {
                var re = reaches[r];
                int n = c.X[r].Length;
                if (n < 2) continue;
                var lat = new float[n]; var lon = new float[n]; var lev = new short[n];
                for (int k = 0; k < n; k++)
                {
                    var g = geo.ToGeo(geo.WrapX(c.X[r][k]), c.Z[r][k]);
                    lat[k] = (float)g.Lat; lon[k] = (float)g.Lon; lev[k] = (short)Math.Floor(c.Level[r][k]);
                }
                re.Lat = lat; re.Lon = lon; re.Level = lev; re.Fixed = c.Fixed[r]; re.Width = null;
            }
        }
    }
}
