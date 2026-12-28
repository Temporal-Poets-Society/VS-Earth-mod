using EarthMap.Core;

/// <summary>
/// EA-0483 (decision 0162): river bend rules 1. Made-up rivers of straight legs, as the data has them, on 1:10's ring: the legs
/// bend, joints stay joined, neighbours stay apart, a gorge and measured water hold the course, widths change over a stretch,
/// the same course comes out every time, and the rules reach only the worlds they are for.
/// </summary>
static class RiverBendsChecks
{
    const double BlockMetres = 9.8;

    sealed class World
    {
        public readonly List<RiverReach> Reaches = new();
        public readonly List<double[]> X = new(), Z = new(), Level = new(), Hold = new(), Width = new();
        public Func<double, double, double> MeanLand;

        public int Add(double q, int next, double level, params (double X, double Z)[] pts)
        {
            Reaches.Add(new RiverReach { Q = (float)q, Next = next, Lon = new float[pts.Length], Lat = new float[pts.Length], Level = new short[pts.Length], Fixed = new bool[pts.Length] });
            X.Add(pts.Select(p => p.X).ToArray()); Z.Add(pts.Select(p => p.Z).ToArray());
            Level.Add(Enumerable.Repeat(level, pts.Length).ToArray()); Hold.Add(null); Width.Add(null);
            return Reaches.Count - 1;
        }

        public RiverBends.Lines Bend()
        {
            var c = new RiverBends.Lines
            {
                Reaches = Reaches, Keep = Enumerable.Repeat(true, Reaches.Count).ToArray(), X = X.ToArray(), Z = Z.ToArray(), Level = Level.ToArray(),
                Fixed = Reaches.Select(r => new bool[r.Lon.Length]).ToArray(), Hold = Hold.ToArray(), Width = Width.ToArray(),
                HalfWidth = q => 0.5 * RiverNetwork.RealWidthMetres(q) / BlockMetres, Drawn = (_, m) => m, AcrossSeam = (a, b) => Math.Abs(a - b) > 4000,
                BlockMetres = BlockMetres, MeanLand = MeanLand,
            };
            RiverBends.Apply(c);
            return c;
        }
    }

    /// <summary>A straight course with a vertex every 30 blocks.</summary>
    static (double, double)[] Leg(double x0, double z0, double x1, double z1)
    {
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
        int n = Math.Max(1, (int)Math.Round(len / 30));
        return Enumerable.Range(0, n + 1).Select(k => (x0 + (x1 - x0) * k / n, z0 + (z1 - z0) * k / n)).ToArray();
    }

    public static void Run(Action<bool, string> check)
    {
        // (the worlds the rules are for: those whose courses are smoothed at all)
        check(!RiverBends.Applies(0, 10) && RiverBends.Applies(1, 10) && RiverBends.Applies(1, 25) && RiverBends.Applies(1, 50) && !RiverBends.Applies(1, 51) && !RiverBends.Applies(1, 100),
            "bend rules: worlds with the rules at 1:50 and finer");

        // a plain river: a leg of 1,200 blocks bends, by no more than the most a bend may swing
        World Plain(double land = 0)
        {
            var w = new World { MeanLand = land == 0 ? null : (_, _) => land };
            w.Add(200, -1, 100, Leg(0, 0, 1200, 0));
            return w;
        }
        var plain = Plain().Bend();
        double far = Far(plain, 0, 0), most = 2.1 * 1.4 * 1.1 * 11.6;
        check(far > 5 && far < most, $"a straight leg on a plain bends ({far:0.0} blocks to the side)");
        check(Straight(plain, 0) < 80, $"no straight stretch of 80 blocks is left in it ({Straight(plain, 0):0})");
        check(plain.X[0][0] == 0 && plain.Z[0][0] == 0 && plain.X[0][^1] == 1200 && plain.Z[0][^1] == 0, "its two ends stay where they were");
        var again = Plain().Bend();
        check(plain.X[0].SequenceEqual(again.X[0]) && plain.Z[0].SequenceEqual(again.Z[0]), "the same river comes out the same");

        // the valley: none of it in a gorge, all of it on a floor
        check(Far(Plain(145).Bend(), 0, 0) < 0.5 && Math.Abs(Far(Plain(105).Bend(), 0, 0) - far) < 1e-9, "land 45 m over the river holds it, land 5 m over it does not");

        // measured water: a broad river's bends stay within a share of its half width
        var wide = Plain();
        wide.Hold[0] = Enumerable.Repeat(15.0, wide.X[0].Length).ToArray();
        check(Far(wide.Bend(), 0, 0) < 0.35 * 2.1 * 15 + 0.5, "a course the mask measured stays in its water");

        // a tributary: it still ends on its river, wherever that went, and the river runs on through the joint
        var fork = new World();
        fork.Add(200, 1, 100, Leg(0, 0, 600, 0));
        fork.Add(220, -1, 100, Leg(600, 0, 1200, 0));
        fork.Add(20, 1, 100, Leg(600, 500, 600, 0));
        var joined = fork.Bend();
        check(End(joined, 0) == Start(joined, 1) && End(joined, 2) == Start(joined, 1), "a tributary ends where its river went");
        check(Crossings(joined) == 0, "and does not cross it on the way");

        // two rivers 24 blocks apart for 1,200 blocks: they never meet, and still bend where there is room
        var pair = new World();
        pair.Add(40, -1, 100, Leg(0, 0, 1200, 0));
        pair.Add(40, -1, 100, Leg(0, 24, 1200, 24));
        var two = pair.Bend();
        check(Crossings(two) == 0 && Gap(two, 0, 1) > 2, $"two rivers side by side keep land between them ({Gap(two, 0, 1):0.0} blocks between their lines)");
        check(Far(two, 0, 0) > 1, $"and bend in the room they have ({Far(two, 0, 0):0.0})");
        // a hairpin of one river 20 blocks across never runs into itself
        var pin = new World();
        pin.Add(40, -1, 100, Leg(0, 0, 600, 0).Concat(Leg(600, 20, 0, 20)).ToArray());
        check(Crossings(pin.Bend()) == 0, "a river does not run into its own next loop");

        // widths: from 20 to 5 over a stretch, and no wider than the broad part
        var taper = Plain();
        taper.Width[0] = taper.X[0].Select(x => x < 600 ? 20.0 : 5.0).ToArray();
        var eased = taper.Bend();
        double steepest = 0;
        for (int k = 1; k < eased.X[0].Length; k++)
            steepest = Math.Max(steepest, Math.Abs(eased.Width[0][k] - eased.Width[0][k - 1]) / Math.Sqrt(Sq(eased.X[0][k] - eased.X[0][k - 1]) + Sq(eased.Z[0][k] - eased.Z[0][k - 1])));
        check(steepest < 0.08 && eased.Width[0].Max() <= 20.01 && eased.Width[0][^1] < 5.5, $"a width changes over a stretch ({steepest:0.000} blocks a block)");
    }

    static double Sq(double v) => v * v;
    static (double, double) End(RiverBends.Lines c, int r) => (c.X[r][^1], c.Z[r][^1]);
    static (double, double) Start(RiverBends.Lines c, int r) => (c.X[r][0], c.Z[r][0]);
    static double Far(RiverBends.Lines c, int r, double z) => c.Z[r].Max(v => Math.Abs(v - z));

    /// <summary>The longest stretch whose points stay within a block of the line between its ends.</summary>
    static double Straight(RiverBends.Lines c, int r)
    {
        double[] x = c.X[r], z = c.Z[r];
        double best = 0;
        for (int a = 0; a < x.Length; a++)
            for (int b = a + 1; b < x.Length; b++)
            {
                double dx = x[b] - x[a], dz = z[b] - z[a], len = Math.Sqrt(dx * dx + dz * dz);
                bool line = true;
                for (int k = a + 1; k < b && line; k++) line = Math.Abs((x[k] - x[a]) * dz - (z[k] - z[a]) * dx) <= len;
                if (!line) break;
                best = Math.Max(best, len);
            }
        return best;
    }

    static double Gap(RiverBends.Lines c, int a, int b)
    {
        double best = double.MaxValue;
        for (int i = 0; i < c.X[a].Length; i++)
            for (int j = 1; j < c.X[b].Length; j++)
            {
                double px = c.X[b][j - 1], pz = c.Z[b][j - 1], dx = c.X[b][j] - px, dz = c.Z[b][j] - pz;
                double t = Math.Clamp(((c.X[a][i] - px) * dx + (c.Z[a][i] - pz) * dz) / (dx * dx + dz * dz), 0, 1);
                best = Math.Min(best, Math.Sqrt(Sq(c.X[a][i] - px - t * dx) + Sq(c.Z[a][i] - pz - t * dz)));
            }
        return best;
    }

    /// <summary>Where two pieces of any courses cross, ends that meet left out.</summary>
    static int Crossings(RiverBends.Lines c)
    {
        var s = new List<(double X1, double Z1, double X2, double Z2)>();
        for (int r = 0; r < c.X.Length; r++) for (int k = 1; k < c.X[r].Length; k++) s.Add((c.X[r][k - 1], c.Z[r][k - 1], c.X[r][k], c.Z[r][k]));
        int n = 0;
        for (int i = 0; i < s.Count; i++)
            for (int j = i + 1; j < s.Count; j++)
            {
                double rx = s[i].X2 - s[i].X1, rz = s[i].Z2 - s[i].Z1, sx = s[j].X2 - s[j].X1, sz = s[j].Z2 - s[j].Z1, den = rx * sz - rz * sx;
                if (Math.Abs(den) < 1e-9) continue;
                double t = ((s[j].X1 - s[i].X1) * sz - (s[j].Z1 - s[i].Z1) * sx) / den, u = ((s[j].X1 - s[i].X1) * rz - (s[j].Z1 - s[i].Z1) * rx) / den;
                if (t > 1e-6 && t < 1 - 1e-6 && u > 1e-6 && u < 1 - 1e-6) n++;
            }
        return n;
    }
}
