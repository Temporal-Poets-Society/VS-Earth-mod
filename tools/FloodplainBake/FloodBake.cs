using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace FloodplainBake;

/// <summary>
/// The natural flood of the rivers that keep water through the dry season (decision 0048, soil rules 3). From every such
/// course the flood stands <see cref="FloodHeight"/> above the river's water (its "top") and falls <see cref="FallPerKm"/>
/// per km of the way out; it covers the land it reaches without rising (connected land at or below it: closed basins
/// beside a valley stay dry). The highest flood reaching a place counts, but never above the top of the river nearest to
/// the place in a straight line: a flood from far upstream does not run down a valley above the river beside it. Nor does
/// it cover ground more than <see cref="DepthFactor"/> flood heights below that river's water: the lowlands falling away
/// from a river raised on its own silt (the Karakum beside the Amu Darya, the Salton basin beside the Colorado) drain
/// elsewhere and are not its floodplain.
/// Grid: 7.5" cells (480 per degree) in 0.25 degree tiles, loaded on demand; each cell's ground and water from the caller.
/// </summary>
public sealed class FloodBake
{
    public const int CellsPerDegree = 480, TileCells = 120, Cols = 360 * CellsPerDegree, Rows = 180 * CellsPerDegree;
    const int TilesAcross = Cols / TileCells, N = TileCells * TileCells, Bucket = 48;
    public double FallPerKm = 0.15, HeightA = 1.2, HeightB = 0.3, HeightMin = 1.5, HeightMax = 15, DepthFactor = 1, CapSearchKm = 200;

    /// <summary>Beyond the nearest river's <see cref="ReachKm"/> the fall per km grows by this much (m per km) with every km; 0: it is the same
    /// everywhere, and on a level plain a flood creeps along a contour for as long as its height lasts, 190 km from the Sutlej.</summary>
    public double FallGrowth;
    /// <summary>The reach (km) of a river of 1 m³/s, and the most of any river. 22 km for the Sutlej (500 m³/s), 53 for the Nile (2800), 60 from 3600 m³/s:
    /// the widest plains, the Mississippi's and the Nile delta's, reach some 60 to 100 km from their river.</summary>
    public double ReachA = 1, ReachMax = 60;
    /// <summary>How far (km) from a river of mean discharge q (m³/s) its floodplain falls as near it: a river's belt widens with about the square root of its water.</summary>
    double ReachKm(double q) => Math.Min(ReachMax, ReachA * Math.Sqrt(Math.Max(q, 0)));

    /// <summary>The flood's height (m) above a river of mean discharge q (m³/s): Nile 12.6, Euphrates 8.7, 100 m³/s 4.8.</summary>
    public double FloodHeight(double q) => Math.Clamp(HeightA * Math.Pow(Math.Max(q, 0), HeightB), HeightMin, HeightMax);

    sealed class Tile
    {
        public readonly float[] Ground = new float[N], Stage = new float[N], Cap = new float[N], Floor = new float[N];
        public readonly bool[] Blocked = new bool[N];
        /// <summary>How many km a cell lies beyond its river's reach; null without <see cref="FallGrowth"/>.</summary>
        public float[] Beyond;
    }
    /// <summary>A cell's ground (m) and whether water other than a river covers it (sea, lake), by its centre.</summary>
    public delegate (float Ground, bool Blocked) CellSampler(double lat, double lon);

    readonly CellSampler sample;
    readonly Dictionary<int, Tile> tiles = new();
    readonly Dictionary<long, (float Top, float Floor, float Reach)> seeds = new();
    readonly Dictionary<long, List<(int Row, int Col, float Top, float Floor, float Reach)>> buckets = new();
    readonly PriorityQueue<long, float> heap = new();
    public long Pops, FloodedCells;
    public int TileCount => tiles.Count;
    public int SeedCells => seeds.Count;
    public Action<string> Log = Console.WriteLine;

    public FloodBake(CellSampler sampler) { sample = sampler; }

    public static double CentreLat(int row) => 90 - (row + .5) / CellsPerDegree;
    public static double CentreLon(int col) => -180 + (col + .5) / CellsPerDegree;
    public static int RowOf(double lat) => Math.Clamp((int)Math.Floor((90 - lat) * CellsPerDegree), 0, Rows - 1);
    public static int ColOf(double lon) => ((int)Math.Floor((lon + 180) * CellsPerDegree) % Cols + Cols) % Cols;
    static long Cell(int row, int col) => (long)row * Cols + col;
    static int TileOf(int row, int col) => row / TileCells * TilesAcross + col / TileCells;

    /// <summary>
    /// Seeds the flood along a course piece of mean discharge q (m³/s) from (lat0, lon0) to (lat1, lon1), its water going
    /// from water0 to water1 (m). Its reach goes by <paramref name="most"/>, the most water its river has carried so far.
    /// </summary>
    public void SeedSegment(double lat0, double lon0, double water0, double lat1, double lon1, double water1, double q, double most)
    {
        double h = FloodHeight(q);
        float reach = (float)ReachKm(most);
        double dLat = (lat1 - lat0) * CellsPerDegree, dLon = (lon1 - lon0) * CellsPerDegree;
        int n = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dLat), Math.Abs(dLon)) * 2));
        for (int k = 0; k <= n; k++)
        {
            double t = (double)k / n;
            long cell = Cell(RowOf(lat0 + t * (lat1 - lat0)), ColOf(lon0 + t * (lon1 - lon0)));
            double water = water0 + t * (water1 - water0);
            float top = (float)(water + h), floor = (float)(water - DepthFactor * h);
            if (!seeds.TryGetValue(cell, out var old) || top > old.Top) seeds[cell] = (top, floor, reach);
        }
    }

    /// <summary>The top, floor and reach of the seed nearest to a cell in a straight line, NaN when none is within CapSearchKm.</summary>
    (float Top, float Floor, float Reach, double Km) Nearest(int row, int col)
    {
        double kmZ = 111.32 / CellsPerDegree, kmX = kmZ * Math.Max(.05, Math.Cos(CentreLat(row) * Math.PI / 180));
        double bucketKm = Bucket * Math.Min(kmZ, kmX) * .95;
        int br = row / Bucket, bc = col / Bucket, across = Cols / Bucket;
        double best = double.MaxValue;
        float top = float.NaN, floor = float.NaN, reach = 0;
        for (int ring = 0; ring <= 1000 && (ring - 1) * bucketKm <= Math.Min(best, CapSearchKm); ring++)
            for (int dr = -ring; dr <= ring; dr++)
                for (int dc = -ring; dc <= ring; dc++)
                {
                    if (Math.Max(Math.Abs(dr), Math.Abs(dc)) != ring) continue;
                    if (!buckets.TryGetValue((long)(br + dr) * across + ((bc + dc) % across + across) % across, out var list)) continue;
                    foreach (var s in list)
                    {
                        double dz = (s.Row - row) * kmZ, dx = Math.Abs(s.Col - col);
                        dx = Math.Min(dx, Cols - dx) * kmX;
                        double d = Math.Sqrt(dz * dz + dx * dx);
                        if (d < best - 1e-9 || (d < best + 1e-9 && s.Top > top)) { best = d; top = s.Top; floor = s.Floor; reach = s.Reach; }
                    }
                }
        return best <= CapSearchKm ? (top, floor, reach, best) : (float.NaN, float.NaN, reach, best);
    }

    /// <summary>The nearest river's top, floor and reach jump on the line half way between two rivers, and a flood that ends there ends in a straight
    /// line. True: they change by and by, each place taking the mean of those round it, over <see cref="EaseShare"/> of its distance to the river.</summary>
    public bool EasedCaps;
    const double EaseShare = .6, EaseFromKm = 1;
    const int NodeCells = 4, NodesAcross = TileCells / NodeCells;
    /// <summary>The directions and shares of the radius at which <see cref="Eased"/> looks.</summary>
    static readonly (double Row, double Col)[] EaseAt = (from ring in Enumerable.Range(1, 3) from k in Enumerable.Range(0, 12)
        let turn = (k + ring / 3.0) * Math.PI / 6 select (Math.Sin(turn) * ring / 3, Math.Cos(turn) * ring / 3)).ToArray();
    readonly ConcurrentDictionary<int, Lazy<(float Top, float Floor, float Reach)[]>> nodes = new();

    (float Top, float Floor, float Reach) Node(int row, int col)
    {
        row = Math.Clamp(row, 0, Rows - 1); col = (col % Cols + Cols) % Cols;
        int key = TileOf(row, col);
        var tile = nodes.GetOrAdd(key, k => new(() =>
        {
            var at = new (float, float, float)[NodesAcross * NodesAcross];
            for (int i = 0; i < at.Length; i++)
            {
                var near = Nearest(k / TilesAcross * TileCells + i / NodesAcross * NodeCells + NodeCells / 2, k % TilesAcross * TileCells + i % NodesAcross * NodeCells + NodeCells / 2);
                at[i] = (near.Top, near.Floor, near.Reach);
            }
            return at;
        })).Value;
        return tile[row % TileCells / NodeCells * NodesAcross + col % TileCells / NodeCells];
    }

    (float Top, float Floor, double Beyond) Eased(int row, int col)
    {
        var (top, floor, reach, km) = Nearest(row, col);
        double radius = EaseShare * km;
        if (!EasedCaps || float.IsNaN(top) || radius < EaseFromKm) return (top, floor, km - reach);
        double kmZ = 111.32 / CellsPerDegree, kmX = kmZ * Math.Max(.05, Math.Cos(CentreLat(row) * Math.PI / 180)), tops = top, floors = floor, reaches = reach;
        int n = 1;
        foreach (var at in EaseAt)
        {
            var node = Node(row + (int)Math.Round(at.Row * radius / kmZ), col + (int)Math.Round(at.Col * radius / kmX));
            if (float.IsNaN(node.Top)) continue;
            tops += node.Top; floors += node.Floor; reaches += node.Reach; n++;
        }
        return ((float)(tops / n), (float)(floors / n), km - reaches / n);
    }

    Tile Get(int row, int col)
    {
        int key = TileOf(row, col);
        if (tiles.TryGetValue(key, out var t)) return t;
        t = new Tile { Beyond = FallGrowth > 0 ? new float[N] : null };
        Array.Fill(t.Stage, float.NegativeInfinity);
        int tr = key / TilesAcross * TileCells, tc = key % TilesAcross * TileCells;
        Parallel.For(0, TileCells, r =>
        {
            for (int c = 0; c < TileCells; c++)
            {
                int i = r * TileCells + c;
                (t.Ground[i], t.Blocked[i]) = sample(CentreLat(tr + r), CentreLon(tc + c));
                (t.Cap[i], t.Floor[i], double beyond) = Eased(tr + r, tc + c);
                if (t.Beyond != null) t.Beyond[i] = (float)Math.Max(0, beyond);
            }
        });
        tiles[key] = t;
        return t;
    }

    /// <summary>Offers a cell the flood of a neighbour <paramref name="km"/> away, or its own river's (<paramref name="seed"/>).</summary>
    void Offer(int row, int col, float stage, double km, bool seed)
    {
        var t = Get(row, col);
        int i = row % TileCells * TileCells + col % TileCells;
        if (!seed) stage = (float)(stage - (t.Beyond == null ? FallPerKm : FallPerKm + FallGrowth * t.Beyond[i]) * km);
        if (!float.IsNaN(t.Cap[i]) && stage > t.Cap[i]) stage = t.Cap[i];
        if (!seed && (t.Blocked[i] || stage < t.Ground[i] || t.Ground[i] < t.Floor[i])) return;
        if (stage <= t.Stage[i]) return;
        t.Stage[i] = stage;
        heap.Enqueue(Cell(row, col), -stage);
    }

    /// <summary>Lists the seeds by place, for <see cref="Nearest"/>.</summary>
    public void IndexSeeds()
    {
        foreach (var (cell, s) in seeds)
        {
            int row = (int)(cell / Cols), col = (int)(cell % Cols);
            long b = (long)(row / Bucket) * (Cols / Bucket) + col / Bucket;
            if (!buckets.TryGetValue(b, out var list)) buckets[b] = list = new();
            list.Add((row, col, s.Top, s.Floor, s.Reach));
        }
    }

    /// <summary>The distance (km) from a place to the nearest seed.</summary>
    public double KmToRiver(double lat, double lon) => Nearest(RowOf(lat), ColOf(lon)).Km;

    /// <summary>Spreads the flood from every seed (label-correcting: a place improved later is spread again).</summary>
    public void Run()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        IndexSeeds();
        // seed order by place, so neighbouring tiles load together and the result does not depend on hashing
        foreach (var (cell, s) in seeds.OrderBy(kv => kv.Key)) Offer((int)(cell / Cols), (int)(cell % Cols), s.Top, 0, true);
        Log($"  {seeds.Count} seed cells, {tiles.Count} tiles, {sw.Elapsed.TotalSeconds:0} s");
        long next = 5_000_000;
        while (heap.TryDequeue(out long cell, out float neg))
        {
            Pops++;
            int row = (int)(cell / Cols), col = (int)(cell % Cols);
            float stage = -neg;
            if (Get(row, col).Stage[row % TileCells * TileCells + col % TileCells] > stage) continue;
            double kmZ = 111.32 / CellsPerDegree, kmX = kmZ * Math.Cos(CentreLat(row) * Math.PI / 180);
            for (int dr = -1; dr <= 1; dr++)
            {
                int r2 = row + dr;
                if (r2 < 0 || r2 >= Rows) continue;
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0) continue;
                    Offer(r2, ((col + dc) % Cols + Cols) % Cols, stage, Math.Sqrt(dr * dr * kmZ * kmZ + dc * dc * kmX * kmX), false);
                }
            }
            if (Pops >= next) { Log($"  {Pops / 1_000_000}M spread, {tiles.Count} tiles, {sw.Elapsed.TotalSeconds:0} s"); next += 5_000_000; }
        }
        foreach (var t in tiles.Values) for (int i = 0; i < N; i++) if (!float.IsNegativeInfinity(t.Stage[i])) FloodedCells++;
        Log($"  flood done: {FloodedCells} cells flooded, {Pops} spread, {tiles.Count} tiles, {sw.Elapsed.TotalSeconds:0} s");
    }

    /// <summary>Every flooded cell (row, column, flood level m), in place order.</summary>
    public IEnumerable<(int Row, int Col, float Stage)> Flooded()
    {
        foreach (var key in tiles.Keys.OrderBy(k => k))
        {
            var t = tiles[key];
            int tr = key / TilesAcross, tc = key % TilesAcross;
            for (int i = 0; i < N; i++)
                if (!float.IsNegativeInfinity(t.Stage[i])) yield return (tr * TileCells + i / TileCells, tc * TileCells + i % TileCells, t.Stage[i]);
        }
    }
}
