using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace EarthMap.Core
{
    /// <summary>
    /// Forest rules 1 (EA-0231, decision 0112): the class of every column (<see cref="OpenLandRules"/>), for the tree pick.
    /// Worked out on tiles of <see cref="TileSamples"/> x <see cref="TileSamples"/> samples a few blocks apart, from the
    /// terrain model alone, so a column's class is the same whichever chunk asks first:
    /// <list type="number">
    /// <item>terrain: each sample's level (ground, or the water's surface as the land at its banks stands: a river's or lake's
    /// block height is too coarse in metres where a block is tens of metres high), the lowest and highest level and the lowest river within
    /// <see cref="OpenLandRules.DrainageRadiusMetres"/>, the mean ground within <see cref="OpenLandRules.HollowRadiusMetres"/>,
    /// the slope, the distance to a river, to still water and to an old road;</item>
    /// <item>site: the potential before the fire regime's cut and the share it leaves wooded, forage, wetness, the share
    /// grazers keep open, and how suitable the place is for grazers and for groves, with the tile's distribution of each;</item>
    /// <item>classes: river meadows and valley floors; steppe and its groves, on the land most suited to them measured against
    /// the distributions of the four tiles around (blended, so no tile edges show); grazed meadows in belts out from rivers,
    /// lakes and brooks and along the old roads (<see cref="RoadSegments"/>); fire (<see cref="NaturalFire"/>) and windthrow
    /// gaps in standing forest;</item>
    /// <item>generalised for the game (the author, 27 November 2026: "less small and more large open patches"): river and
    /// valley meadows one sample wider, then each other sample takes the class most common within <see cref="SmoothRadius"/>
    /// samples, so specks and ragged edges go and patches read at the game's scale. Worked from the tiles' first classes and
    /// their neighbours', so the same whichever tile asks.</item>
    /// </list>
    /// </summary>
    public sealed class OpenLandField
    {
        public const int TileSamples = 64;
        /// <summary>Sample spacing: about this many metres, never under <see cref="MinSpacingBlocks"/> blocks.</summary>
        public const double SpacingMetres = 60;
        public const int MinSpacingBlocks = 4;
        const int CdfPoints = 33, MaxTerrainTiles = 192, MaxClassTiles = 4096;
        /// <summary>Sample squares kept: 38 MB (37 kB each). Forty players walking apart need about 700 at once.</summary>
        const int MaxSampleSquares = 1024;
        /// <summary>Patch sizes (m, and never under so many blocks so they read in game at any scale): groves, the frayed edges
        /// of meadows, windthrow gaps. The floors in blocks set the look at 1:25 and coarser (350 m is 14 blocks at 1:25);
        /// raised on 27 November 2026 when the author found the clearings tiny in game.</summary>
        const double GroveMetres = 350, EdgeMetres = 100, GapMetres = 300;
        const double GroveBlocks = 48, EdgeBlocks = 12, GapBlocks = 64;
        /// <summary>Stretches of a brook's course in forest or open are at least this many blocks long.</summary>
        const double StretchBlocks = 160;
        /// <summary>Radius (samples) of the generalisation's majority: a patch narrower than about this many samples goes
        /// to the classes around it.</summary>
        public const int SmoothRadius = 3;
        /// <summary>A meadow line along water or a hollow needs at least this many of its samples within 2 samples of each
        /// other, after its gaps of a sample or two are joined: shorter bits are specks, not valleys.</summary>
        public const int MinLineSamples = 7;
        /// <summary>Samples of the neighbours' first classes the generalisation reads: joining (2), the length test (2),
        /// widening (1), the majority (<see cref="SmoothRadius"/>) one sample round the tile (1).</summary>
        const int Margin = SmoothRadius + 6;

        readonly EarthData data;
        readonly EarthGeometry geometry;
        readonly VerticalScale vertical;
        readonly ClimateZones zones;
        readonly SoilSiteGrid soils;
        readonly RiverNetwork rivers;
        readonly Func<double, double, TerrainModel.Column> columnNear;
        readonly Func<double, double, EarthGeometry.GeoPos> terrainGeoAt;
        readonly Func<double, double, double> forestPotential;
        readonly Func<double, double, (double Potential, double FireKept)> forestBeforeFire;
        readonly long seed;
        public readonly int Spacing;
        readonly double mZ;
        public readonly NaturalFire Fire;
        /// <summary>The world's Earth-tab settings (EarthParams.RiverMeadows, GrazedMeadows, ForestFires, RoadMeadows, %; 100 = the
        /// rules as set), read when the field is made. "Meadows along roads" sets the width of the grazed belts along roads in
        /// step (200 % twice as wide); "Grazed meadows" (off the tab since the fill height came, test worlds of 27-28 November
        /// 2026 keep theirs) scales the fill height.</summary>
        public readonly int RiverMeadowPercent, GrazedMeadowPercent, FirePercent, RoadMeadowPercent;
        /// <summary>The world's "Meadow fill height" (m above the water the land drains to, EarthParams.MeadowFill) and "Meadow
        /// range" (blocks along the drainage, 0 for no limit; EarthParams.MeadowRange).</summary>
        public readonly int FillMetres, RangeBlocks;
        /// <summary>The world's "Forest pattern" (EarthParams.ForestPattern): vanilla's forest noise instead of the open land
        /// from nature (<see cref="OpenLandRules.VanillaPattern"/>). Then no class is worked out: every tree try vanilla keeps
        /// is kept, and only the forest map (TerrainModel.ForestMapValue) shapes the forest.</summary>
        public readonly bool VanillaPattern;
        readonly double riverScale, grazeScale, fireScale, roadScale;
        /// <summary>The world's Earth-tab Height to first branches (EarthParams.BranchRaise): the share of each forest tree's
        /// height clear of leaves (%).</summary>
        public int ClearTrunkPercent;
        /// <summary>The world's generation fixes (EarthParams.GenFixRules). 6: the one lapse (TerrainRules.OneLapse, EA-0255) and dry land
        /// below sea level as land (TerrainRules.DryLandBelowSea, EA-0340); before, the lapse stops at sea level and a column whose top is
        /// below sea level counts as water.</summary>
        public int GenFixRules { get; init; }
        /// <summary>The world's fire rules (EarthParams.FireRules). 3: closed tropical forest burns by its own dry season (<see cref="TropicalForestFire"/>).</summary>
        public int FireRules { get; init; }
        bool OneLapse => GenFixRules >= TerrainRules.OneLapseGenFix;
        bool DryLandBelowSea => GenFixRules >= TerrainRules.OneLapseGenFix;
        readonly TileCache<LandSamples> samples;
        readonly TileCache<TerrainTile> terrain;
        readonly TileCache<byte[]> raw, classes;
        readonly ConcurrentDictionary<int, float[]> groveCdfs = new();
        readonly double[] patchQuantiles;
        Func<double, double, double, double, double[]> roadSegments;

        /// <summary>
        /// The world's old roads, for the meadows grazers keep along them: the recorded courses in a box (x0, z0, x1, z1), six
        /// numbers a segment (its ends, reach and surface, as RoadCourses.MapSegments gives them), or null: a world without
        /// roads. Thread-safe, and the same whenever asked (the courses as recorded, not as laid). Set once, before the first
        /// class is asked for; the field's <see cref="Identity"/> names it.
        /// </summary>
        public Func<double, double, double, double, double[]> RoadSegments
        {
            get => roadSegments;
            set
            {
                if (terrainStarted) throw new InvalidOperationException("the roads are set before the open land's first tile");
                roadSegments = value;
            }
        }
        volatile bool terrainStarted;

        public OpenLandField(EarthData data, EarthGeometry geo, VerticalScale vertical, ClimateZones zones, SoilSiteGrid soils, RiverNetwork rivers,
            Func<double, double, TerrainModel.Column> columnNear, Func<double, double, EarthGeometry.GeoPos> terrainGeoAt,
            Func<double, double, double> forestPotential, Func<double, double, (double Potential, double FireKept)> forestBeforeFire,
            long seed, int riverMeadowPercent = OpenLandRules.NatureDefault,
            int grazedMeadowPercent = OpenLandRules.NatureDefault, int firePercent = OpenLandRules.NatureDefault,
            int roadMeadowPercent = OpenLandRules.NatureDefault, int fillMetres = OpenLandRules.FillDefault, int rangeBlocks = OpenLandRules.RangeDefault,
            bool vanillaPattern = false)
        {
            this.data = data ?? throw new ArgumentNullException(nameof(data));
            geometry = geo ?? throw new ArgumentNullException(nameof(geo));
            this.vertical = vertical ?? throw new ArgumentNullException(nameof(vertical));
            this.zones = zones;
            this.soils = soils;
            this.rivers = rivers;
            this.columnNear = columnNear ?? throw new ArgumentNullException(nameof(columnNear));
            this.terrainGeoAt = terrainGeoAt ?? throw new ArgumentNullException(nameof(terrainGeoAt));
            this.forestPotential = forestPotential ?? throw new ArgumentNullException(nameof(forestPotential));
            this.forestBeforeFire = forestBeforeFire ?? throw new ArgumentNullException(nameof(forestBeforeFire));
            this.seed = seed;
            RiverMeadowPercent = Math.Clamp(riverMeadowPercent, 0, OpenLandRules.NatureMax);
            GrazedMeadowPercent = Math.Clamp(grazedMeadowPercent, 0, OpenLandRules.NatureMax);
            FirePercent = Math.Clamp(firePercent, 0, OpenLandRules.NatureMax);
            RoadMeadowPercent = Math.Clamp(roadMeadowPercent, 0, OpenLandRules.NatureMax);
            riverScale = RiverMeadowPercent / 100.0; grazeScale = GrazedMeadowPercent / 100.0; fireScale = FirePercent / 100.0;
            roadScale = RoadMeadowPercent / 100.0;
            FillMetres = Math.Clamp(fillMetres, 0, OpenLandRules.FillMax);
            RangeBlocks = Math.Max(0, rangeBlocks);
            VanillaPattern = vanillaPattern;
            mZ = Geo.MetresPerDegree / geometry.BlocksPerDegreeZ;
            Spacing = Math.Max(MinSpacingBlocks, (int)Math.Round(SpacingMetres / mZ));
            Fire = new NaturalFire(FireFuel, mZ, seed + ForestFacts.FireSeedSalt);
            patchQuantiles = PatchQuantiles();
            samples = new TileCache<LandSamples>(MakeSamples, MaxSampleSquares, keeps: s => s.OnFinalHeights);
            terrain = new TileCache<TerrainTile>(k => ComputeTerrain(KeyX(k), KeyZ(k)), MaxTerrainTiles);
            raw = new TileCache<byte[]>(k => ComputeRawClasses(KeyX(k), KeyZ(k)), MaxClassTiles);
            classes = new TileCache<byte[]>(k => ComputeClasses(KeyX(k), KeyZ(k)), MaxClassTiles);
        }

        double MetresX(double z)
        {
            double lat = Math.Clamp((geometry.EquatorZ - z) / geometry.BlocksPerDegreeZ, -89.5, 89.5);
            return Math.Max(1e-3, Geo.MetresPerDegree * Math.Cos(lat * Math.PI / 180) / geometry.BlocksPerDegreeX);
        }

        /// <summary>Tile coordinates in one int key (16 bits each, signed).</summary>
        static int Key(int a, int b) => (a & 0xFFFF) | (b << 16);
        static int KeyX(int k) => (short)(k & 0xFFFF);
        static int KeyZ(int k) => k >> 16;
        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        // ------------------------------------------------------------------ patches: value noise made uniform

        /// <summary>Two octaves of value noise, 0..1 but gathered around the middle.</summary>
        double RawPatch(double x, double z, int salt) => ForestFacts.PatchCoarseWeight * StableHash.Noise(x, z, seed, salt)
            + ForestFacts.PatchFineWeight * StableHash.Noise(x * ForestFacts.PatchFineFrequency + ForestFacts.PatchFineOffsetX,
                z * ForestFacts.PatchFineFrequency + ForestFacts.PatchFineOffsetZ, seed, salt + 1);

        /// <summary>The raw patch value's distribution (it does not depend on the seed's value in law): from a fixed sample.</summary>
        double[] PatchQuantiles()
        {
            var v = new double[16384];
            var rnd = new Random(31);
            for (int i = 0; i < v.Length; i++) v[i] = ForestFacts.PatchCoarseWeight * StableHash.Noise(rnd.NextDouble() * 4000, rnd.NextDouble() * 4000, 1, 5)
                + ForestFacts.PatchFineWeight * StableHash.Noise(rnd.NextDouble() * 4000, rnd.NextDouble() * 4000, 1, 6);
            Array.Sort(v);
            var q = new double[101];
            for (int i = 0; i <= 100; i++) q[i] = v[Math.Min(v.Length - 1, i * (v.Length - 1) / 100)];
            return q;
        }

        /// <summary>A patch field uniform in 0..1 (patches about <paramref name="metres"/> across, at least <paramref name="minBlocks"/>).</summary>
        double Patch(double x, double z, double metres, double minBlocks, int salt)
        {
            double s = Math.Max(metres / mZ, minBlocks);
            double v = RawPatch(x / s, z / s, salt);
            int lo = 0, hi = 100;
            if (v <= patchQuantiles[0]) return 0;
            if (v >= patchQuantiles[100]) return 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (patchQuantiles[mid] <= v) lo = mid; else hi = mid; }
            double span = patchQuantiles[hi] - patchQuantiles[lo];
            return (lo + (span > 0 ? (v - patchQuantiles[lo]) / span : 0)) / 100;
        }

        // ------------------------------------------------------------------ terrain tiles

        sealed class TerrainTile
        {
            public bool[] Land;
            public float[] Hand, Relief, HandRiver, Tpi, Slope, RiverM, StillM, RoadM, P, Kept, Graze, GroveSuit, Forage, Wet;
            // the brook a sample drains to: its height above it (m), the path's length to it (m), its catchment (km2)
            public float[] BrookHand, BrookM, BrookKm2;
            // the water of any kind a sample drains to (brook, river, lake): its height above it (m), its catchment (km2;
            // infinite for a river or lake), and the distance to the nearest place herds gather (m)
            public float[] DrainHand, DrainKm2, DrainM, GatherM, Poor;
            // the land samples' grove suitability at CdfPoints quantiles (null: no land)
            public float[] GroveCdf;
        }

        bool IsWater(VerticalScale vertical, in TerrainModel.Column c)
            => c.Water != TerrainColumns.WaterNone || !DryLandBelowSea && c.Top < vertical.SeaLevel || c.River && !c.DryRiver;
        static double Level(VerticalScale vertical, in TerrainModel.Column c, bool water) => !water ? c.Elev : c.Water == 1 ? 0 : vertical.Elevation(c.WaterTop);

        TerrainTile TerrainOf(int tx, int tz)
        {
            return terrain.Get(Key(tx, tz));
        }

        LandSamples MakeSamples(int key)
        {
            int missed = FineElevation.MissedReads;
            var s = new LandSamples(KeyX(key), KeyZ(key), Spacing, SampleAt);
            s.OnFinalHeights = FineElevation.MissedReads == missed;
            return s;
        }

        /// <summary>A sample's level and water: land at its height, the sea at 0 m, rivers and lakes without a level (NaN; ComputeTerrain
        /// takes their banks'), outside the world neither.</summary>
        (double Level, LandSamples.Water Water) SampleAt(double x, double z)
        {
            var c = columnNear(x, z);
            if (c.Gutter) return (double.NaN, LandSamples.Water.None);
            if (!IsWater(vertical, c)) return (c.Elev, LandSamples.Water.None);
            bool sea = c.Water == TerrainColumns.WaterSea;
            return (sea ? 0 : double.NaN, (c.River && !c.DryRiver ? LandSamples.Water.River : LandSamples.Water.Still) | (sea ? LandSamples.Water.None : LandSamples.Water.Inland));
        }

        /// <summary>The lowest value within rx columns and rz rows of each sample (NaN left out; infinite where there is none): along the
        /// rows, then the columns.</summary>
        internal static double[] WindowLowest(double[] value, int width, int height, int rx, int rz)
        {
            var row = new double[value.Length];
            var all = new double[value.Length];
            var ahead = new double[Math.Max(width, height)];
            for (int j = 0; j < height; j++) SlidingLowest(value, j * width, 1, width, rx, row, ahead);
            for (int i = 0; i < width; i++) SlidingLowest(row, i, width, height, rz, all, ahead);
            return all;
        }

        /// <summary>One line of <see cref="WindowLowest"/>, three comparisons a sample whatever the radius (van Herk): the line is cut
        /// into blocks as long as the window, and each window is the end of one block and the start of the next.</summary>
        static void SlidingLowest(double[] from, int start, int step, int n, int radius, double[] to, double[] ahead)
        {
            int window = 2 * radius + 1;
            double At(int k) { double v = from[start + k * step]; return double.IsNaN(v) ? double.PositiveInfinity : v; }
            // ahead[k]: the lowest from k to the end of its block
            for (int k = n - 1; k >= 0; k--)
                ahead[k] = k == n - 1 || k % window == window - 1 ? At(k) : Math.Min(At(k), ahead[k + 1]);
            double behind = double.PositiveInfinity; // the lowest from the start of the block to the window's last sample
            for (int last = 0; last < n + radius; last++)
            {
                if (last % window == 0) behind = double.PositiveInfinity;
                if (last < n) behind = Math.Min(behind, At(last));
                int k = last - radius;
                if (k < 0) continue;
                // near the line's start the window begins before it, and lies in the first block alone
                to[start + k * step] = k < radius ? behind : Math.Min(ahead[k - radius], behind);
            }
        }

        TerrainTile ComputeTerrain(int tx, int tz)
        {
            terrainStarted = true;
            using var fetch = FineElevation.Generating();
            int T = TileSamples, g = Spacing;
            double x0 = (double)tx * T * g, z0 = (double)tz * T * g;
            double mX = MetresX(z0 + T * g / 2.0);
            int mx = Math.Max(1, (int)Math.Ceiling(OpenLandRules.DrainageRadiusMetres / (g * mX))), mzR = Math.Max(1, (int)Math.Ceiling(OpenLandRules.DrainageRadiusMetres / (g * mZ)));
            // the window's margin: the drainage radius, or as far upstream as a brook's water is traced
            int fx = Math.Max(mx, (int)Math.Ceiling(OpenLandRules.StreamContextMetres / (g * mX))), fz = Math.Max(mzR, (int)Math.Ceiling(OpenLandRules.StreamContextMetres / (g * mZ)));
            int W = T + 2 * fx, H = T + 2 * fz, N = W * H;
            var level = new double[N];
            var water = new LandSamples.Water[N];
            LandSamples.Read((sx, sz) => samples.Get(Key(sx, sz)), tx * T - fx, tz * T - fz, W, H, level, water);
            var river = new bool[N];
            var still = new bool[N];
            var inland = new bool[N];
            for (int k = 0; k < N; k++)
            {
                river[k] = (water[k] & LandSamples.Water.River) != 0;
                still[k] = (water[k] & LandSamples.Water.Still) != 0;
                inland[k] = (water[k] & LandSamples.Water.Inland) != 0;
            }
            // A river's or lake's surface in metres: the lowest land at its banks (the samples beside it). Its block height
            // is too coarse for that where a block is tens of metres high (1:25 worlds: about 22 m), so the Daugava's banks
            // at Livani read 40 m above it and no floodplain was found (27 November 2026). Water with no land beside it stays
            // unknown (NaN): the windows read its banks instead.
            var bank = new double[N];
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    int k = j * W + i;
                    bank[k] = double.NaN;
                    if (!inland[k]) continue;
                    double m = double.PositiveInfinity;
                    for (int b = Math.Max(0, j - 1); b <= Math.Min(H - 1, j + 1); b++)
                        for (int a = Math.Max(0, i - 1); a <= Math.Min(W - 1, i + 1); a++)
                        {
                            int q = b * W + a;
                            if (!river[q] && !still[q] && !double.IsNaN(level[q])) m = Math.Min(m, level[q]);
                        }
                    if (double.IsFinite(m)) bank[k] = m;
                }
            for (int k = 0; k < N; k++) if (inland[k]) level[k] = bank[k];
            // the lowest and highest level and the lowest river within the drainage radius
            var lo = WindowLowest(level, W, H, mx, mzR);
            var hi = WindowLowest(Array.ConvertAll(level, v => -v), W, H, mx, mzR);
            for (int k = 0; k < N; k++) hi[k] = -hi[k];
            var riverLevel = new double[N];
            for (int k = 0; k < N; k++) riverLevel[k] = river[k] ? level[k] : double.NaN;
            var riverLo = WindowLowest(riverLevel, W, H, mx, mzR);
            // mean ground within the hollow radius (summed-area table over the levels, gutter counted as its neighbours' mean)
            int rtx = Math.Max(1, (int)Math.Round(OpenLandRules.HollowRadiusMetres / (g * mX))), rtz = Math.Max(1, (int)Math.Round(OpenLandRules.HollowRadiusMetres / (g * mZ)));
            var sat = new double[(W + 1) * (H + 1)];
            var cnt = new double[(W + 1) * (H + 1)];
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    double v = level[j * W + i]; bool ok = !double.IsNaN(v);
                    sat[(j + 1) * (W + 1) + i + 1] = (ok ? v : 0) + sat[j * (W + 1) + i + 1] + sat[(j + 1) * (W + 1) + i] - sat[j * (W + 1) + i];
                    cnt[(j + 1) * (W + 1) + i + 1] = (ok ? 1 : 0) + cnt[j * (W + 1) + i + 1] + cnt[(j + 1) * (W + 1) + i] - cnt[j * (W + 1) + i];
                }
            // distances (m) to a river and to still water (two-pass chamfer)
            double[] Distance(bool[] src)
            {
                var d = new double[N];
                double dx = g * mX, dz = g * mZ, dd = Math.Sqrt(dx * dx + dz * dz);
                for (int k = 0; k < N; k++) d[k] = src[k] ? 0 : 1e12;
                for (int j = 0; j < H; j++)
                    for (int i = 0; i < W; i++)
                    {
                        int k = j * W + i;
                        if (i > 0) d[k] = Math.Min(d[k], d[k - 1] + dx);
                        if (j > 0) d[k] = Math.Min(d[k], d[k - W] + dz);
                        if (i > 0 && j > 0) d[k] = Math.Min(d[k], d[k - W - 1] + dd);
                        if (i < W - 1 && j > 0) d[k] = Math.Min(d[k], d[k - W + 1] + dd);
                    }
                for (int j = H - 1; j >= 0; j--)
                    for (int i = W - 1; i >= 0; i--)
                    {
                        int k = j * W + i;
                        if (i < W - 1) d[k] = Math.Min(d[k], d[k + 1] + dx);
                        if (j < H - 1) d[k] = Math.Min(d[k], d[k + W] + dz);
                        if (i < W - 1 && j < H - 1) d[k] = Math.Min(d[k], d[k + W + 1] + dd);
                        if (i > 0 && j < H - 1) d[k] = Math.Min(d[k], d[k + W - 1] + dd);
                    }
                return d;
            }
            var dRiver = Distance(river);
            var dStill = Distance(still);
            // the old roads' courses, drawn into the window's samples, and the distance to them
            double[] dRoad = null;
            bool[] roadMask = null;
            if (roadSegments != null)
            {
                var road = roadMask = new bool[N];
                double wx0 = x0 - fx * g, wz0 = z0 - fz * g;
                var segs = roadSegments(wx0, wz0, wx0 + W * g, wz0 + H * g);
                bool any = false;
                for (int s = 0; segs != null && s + 5 < segs.Length; s += 6)
                {
                    double ax = segs[s], az = segs[s + 1], bx = segs[s + 2], bz = segs[s + 3];
                    int steps = (int)Math.Ceiling(Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)) / (0.5 * g)) + 1;
                    for (int q = 0; q <= steps; q++)
                    {
                        double f = (double)q / steps;
                        int i = (int)Math.Floor((ax + f * (bx - ax) - wx0) / g), j = (int)Math.Floor((az + f * (bz - az) - wz0) / g);
                        if (i < 0 || j < 0 || i >= W || j >= H) continue;
                        road[j * W + i] = any = true;
                    }
                }
                if (any) dRoad = Distance(road); else roadMask = null;
            }

            // Water traced over the terrain: a priority flood from the window's edge and from every water sample fills the
            // hollows and gives each land sample the neighbour it drains to (flats and pits drain too); summed downstream, each
            // sample's catchment. Samples with OpenLandRules.StreamCatchmentKm2 and more are brooks, the valleys' lines; every
            // land sample then knows the brook it drains to, the path's length to it and its height above it. Ties go by index,
            // so the tracing is the same on every run.
            double sx = g * mX, sz = g * mZ, sd = Math.Sqrt(sx * sx + sz * sz), cellKm2 = sx * sz / 1e6;
            var parent = new int[N];
            var order = new int[N];
            var queued = new bool[N];
            var filled = new double[N];
            int popped = 0;
            var flood = new PriorityQueue<int, (double, int)>();
            for (int k = 0; k < N; k++)
            {
                parent[k] = -1;
                int i = k % W, j = k / W;
                bool sink = river[k] || still[k] || double.IsNaN(level[k]);
                if (!sink && i > 0 && j > 0 && i < W - 1 && j < H - 1) continue;
                queued[k] = true;
                filled[k] = sink ? double.NegativeInfinity : level[k];
                flood.Enqueue(k, (filled[k], k));
            }
            while (flood.TryDequeue(out int c, out _))
            {
                order[popped++] = c;
                int ci = c % W, cj = c / W;
                for (int b = -1; b <= 1; b++)
                    for (int a = -1; a <= 1; a++)
                    {
                        int ni = ci + a, nj = cj + b;
                        if ((a | b) == 0 || ni < 0 || nj < 0 || ni >= W || nj >= H) continue;
                        int q = nj * W + ni;
                        if (queued[q]) continue;
                        queued[q] = true;
                        parent[q] = c;
                        filled[q] = Math.Max(level[q], filled[c]);
                        flood.Enqueue(q, (filled[q], q));
                    }
            }
            var catchment = new double[N];
            for (int k = 0; k < N; k++) catchment[k] = river[k] || still[k] || double.IsNaN(level[k]) ? 0 : cellKm2;
            for (int o = popped - 1; o >= 0; o--) { int k = order[o]; if (parent[k] >= 0) catchment[parent[k]] += catchment[k]; }
            var brookLevel = new double[N];
            var brookM = new double[N];
            var brookKm2 = new double[N];
            for (int o = 0; o < popped; o++)
            {
                int k = order[o];
                brookLevel[k] = double.NaN; brookM[k] = double.PositiveInfinity;
                if (river[k] || still[k] || double.IsNaN(level[k])) continue;
                if (catchment[k] >= OpenLandRules.StreamCatchmentKm2) { brookLevel[k] = level[k]; brookM[k] = 0; brookKm2[k] = catchment[k]; continue; }
                int p = parent[k];
                if (p < 0 || double.IsNaN(brookLevel[p])) continue;
                bool di = p % W != k % W, dj = p / W != k / W;
                brookLevel[k] = brookLevel[p]; brookKm2[k] = brookKm2[p];
                brookM[k] = brookM[p] + (di && dj ? sd : di ? sx : sz);
            }
            // The water each land sample drains to, of any kind: the first brook, river or lake its path meets (not the sea: low
            // shores have no rule yet), its level, the path's length to it and the catchment there (a river's or lake's
            // infinite). The meadows grazers keep fill the land up to a height above it (OpenLandRules.FillHeight).
            var drainLevel = new double[N];
            var drainM = new double[N];
            var drainKm2 = new double[N];
            for (int o = 0; o < popped; o++)
            {
                int k = order[o];
                drainLevel[k] = double.NaN; drainM[k] = double.PositiveInfinity;
                if (inland[k]) { if (!double.IsNaN(level[k])) { drainLevel[k] = level[k]; drainM[k] = 0; drainKm2[k] = double.PositiveInfinity; } continue; }
                if (river[k] || still[k] || double.IsNaN(level[k])) continue;
                if (catchment[k] >= OpenLandRules.StreamCatchmentKm2) { drainLevel[k] = level[k]; drainM[k] = 0; drainKm2[k] = catchment[k]; continue; }
                int p = parent[k];
                if (p < 0 || double.IsNaN(drainLevel[p])) continue;
                bool di = p % W != k % W, dj = p / W != k / W;
                drainLevel[k] = drainLevel[p]; drainKm2[k] = drainKm2[p];
                drainM[k] = drainM[p] + (di && dj ? sd : di ? sx : sz);
            }
            // Where herds gather: a brook's mouth into a river or lake, two brooks joining, a road at the water (a ford or a
            // bridge's end). The meadows grow larger round them.
            var gather = new bool[N];
            var brooksIn = new int[N];
            bool anyGather = false;
            for (int k = 0; k < N; k++)
            {
                if (river[k] || still[k] || double.IsNaN(level[k]) || !(catchment[k] >= OpenLandRules.StreamCatchmentKm2)) continue;
                int p = parent[k];
                if (p < 0) continue;
                if (inland[p]) gather[k] = anyGather = true;
                else if (catchment[p] >= OpenLandRules.StreamCatchmentKm2) brooksIn[p]++;
            }
            for (int k = 0; k < N; k++) if (brooksIn[k] >= 2) gather[k] = anyGather = true;
            if (roadMask != null)
                for (int j = 1; j < H - 1; j++)
                    for (int i = 1; i < W - 1; i++)
                    {
                        int k = j * W + i;
                        if (!roadMask[k] || inland[k]) continue;
                        for (int b = -1; b <= 1 && !gather[k]; b++)
                            for (int a = -1; a <= 1; a++) if (inland[k + b * W + a]) { gather[k] = anyGather = true; break; }
                    }
            var dGather = anyGather ? Distance(gather) : null;

            int n = T * T;
            var t = new TerrainTile
            {
                Land = new bool[n], Hand = new float[n], Relief = new float[n], HandRiver = new float[n], Tpi = new float[n], Slope = new float[n],
                RiverM = new float[n], StillM = new float[n], RoadM = new float[n], P = new float[n], Kept = new float[n], Graze = new float[n],
                GroveSuit = new float[n], Forage = new float[n], Wet = new float[n],
                BrookHand = new float[n], BrookM = new float[n], BrookKm2 = new float[n],
                DrainHand = new float[n], DrainKm2 = new float[n], DrainM = new float[n], GatherM = new float[n], Poor = new float[n],
            };
            var groveSuits = new List<float>(n);
            for (int j = 0; j < T; j++)
                for (int i = 0; i < T; i++)
                {
                    int e = (j + fz) * W + (i + fx), s = j * T + i;
                    double lv = level[e];
                    if (double.IsNaN(lv) || river[e] || still[e]) continue;
                    double x = x0 + (i + 0.5) * g, z = z0 + (j + 0.5) * g;
                    var geo = terrainGeoAt(x, z);
                    if (geo.InGutter || geo.BeyondPole) continue;
                    t.Land[s] = true;
                    double hand = double.IsFinite(lo[e]) ? Math.Max(0, lv - lo[e]) : double.NaN;
                    double relief = double.IsFinite(hi[e]) && double.IsFinite(lo[e]) ? hi[e] - lo[e] : double.NaN;
                    double handRiver = double.IsFinite(riverLo[e]) ? Math.Max(0, lv - riverLo[e]) : double.NaN;
                    int ia = Math.Max(0, i + fx - rtx), ib = Math.Min(W, i + fx + rtx + 1), ja = Math.Max(0, j + fz - rtz), jb = Math.Min(H, j + fz + rtz + 1);
                    double sum = sat[jb * (W + 1) + ib] - sat[ja * (W + 1) + ib] - sat[jb * (W + 1) + ia] + sat[ja * (W + 1) + ia];
                    double count = cnt[jb * (W + 1) + ib] - cnt[ja * (W + 1) + ib] - cnt[jb * (W + 1) + ia] + cnt[ja * (W + 1) + ia];
                    double tpi = count > 0 ? lv - sum / count : 0;
                    double L(int a, int b) { double v = level[Math.Clamp(b, 0, H - 1) * W + Math.Clamp(a, 0, W - 1)]; return double.IsNaN(v) ? lv : v; }
                    double gx = (L(i + fx + 1, j + fz) - L(i + fx - 1, j + fz)) / (2 * g * mX), gz = (L(i + fx, j + fz + 1) - L(i + fx, j + fz - 1)) / (2 * g * mZ);
                    double slope = Math.Atan(Math.Sqrt(gx * gx + gz * gz)) * 180 / Math.PI;
                    var cs = data.SampleClimate(geo.Lat, geo.Lon);
                    double lapse = Lapse(lv);
                    double poor = Nz(soils?.Value(SoilSiteGrid.Poor, geo.Lat, geo.Lon)), grass = Nz(soils?.Value(SoilSiteGrid.Grass, geo.Lat, geo.Lon));
                    double wetSoil = Nz(soils?.Value(SoilSiteGrid.Wet, geo.Lat, geo.Lon));
                    double forage = OpenLandRules.Forage(poor, grass, cs.TWarm - lapse, cs.Aridity, OpenLandRules.Low(hand));
                    double landForage = OpenLandRules.Forage(poor, grass, cs.TWarm - lapse, cs.Aridity, 0);
                    double wet = OpenLandRules.Wetness(wetSoil, cs.TMean - lapse);
                    var (p, fireKept) = forestBeforeFire(x, z);
                    double groveSuit = OpenLandRules.GroveSuitability(slope, tpi, handRiver, dRiver[e], poor, Patch(x, z, GroveMetres, GroveBlocks, ForestFacts.PatchGroveSalt));
                    t.Hand[s] = (float)hand; t.Relief[s] = (float)relief; t.HandRiver[s] = (float)handRiver; t.Tpi[s] = (float)tpi; t.Slope[s] = (float)slope;
                    t.RiverM[s] = (float)dRiver[e]; t.StillM[s] = (float)dStill[e];
                    t.RoadM[s] = dRoad != null ? (float)dRoad[e] : float.PositiveInfinity;
                    t.BrookHand[s] = (float)(double.IsNaN(brookLevel[e]) ? double.NaN : Math.Max(0, lv - brookLevel[e]));
                    t.BrookM[s] = (float)brookM[e]; t.BrookKm2[s] = (float)brookKm2[e];
                    t.DrainHand[s] = (float)(double.IsNaN(drainLevel[e]) ? double.NaN : Math.Max(0, lv - drainLevel[e]));
                    t.DrainKm2[s] = (float)drainKm2[e]; t.DrainM[s] = (float)drainM[e];
                    t.GatherM[s] = dGather != null ? (float)dGather[e] : float.PositiveInfinity;
                    t.Poor[s] = (float)poor;
                    t.P[s] = (float)p; t.Kept[s] = (float)OpenLandRules.GroveShare(fireKept, relief);
                    // the climate's grazing alone: the settings widen the belts (ClassAt)
                    t.Graze[s] = (float)OpenLandRules.GrazedShare(landForage, cs.TCold - lapse, 1);
                    t.GroveSuit[s] = (float)groveSuit;
                    t.Forage[s] = (float)forage; t.Wet[s] = (float)wet;
                    groveSuits.Add((float)groveSuit);
                }
            t.GroveCdf = Quantiles(groveSuits);
            groveCdfs[Key(tx, tz)] = t.GroveCdf;
            return t;
        }

        static float[] Quantiles(List<float> values)
        {
            if (values.Count == 0) return null;
            values.Sort();
            var q = new float[CdfPoints];
            for (int k = 0; k < CdfPoints; k++) q[k] = values[Math.Min(values.Count - 1, (int)Math.Round(k * (values.Count - 1.0) / (CdfPoints - 1)))];
            return q;
        }

        static double Nz(double? v) => v is double d && double.IsFinite(d) ? d : 0;

        /// <summary>The share (0..1) of a tile's land less suited to groves than <paramref name="suit"/>; NaN when the tile has no land.</summary>
        double CdfOf(int tx, int tz, double suit)
        {
            if (!groveCdfs.TryGetValue(Key(tx, tz), out var c)) c = TerrainOf(tx, tz).GroveCdf;
            if (c == null) return double.NaN;
            if (suit <= c[0]) return 0;
            if (suit >= c[CdfPoints - 1]) return 1;
            int lo = 0, hi = CdfPoints - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (c[mid] <= suit) lo = mid; else hi = mid; }
            double span = c[hi] - c[lo];
            return (lo + (span > 0 ? (suit - c[lo]) / span : 0.5)) / (CdfPoints - 1);
        }

        /// <summary>The rank (0..1) of a sample's grove suitability among the land around it: the four nearest tiles'
        /// distributions blended by distance to their centres, so the opened share changes smoothly across tile edges.</summary>
        double Rank(int tx, int tz, int i, int j, double suit)
        {
            double fx = (i + 0.5) / TileSamples - 0.5, fz = (j + 0.5) / TileSamples - 0.5;
            int ax = fx < 0 ? tx - 1 : tx, az = fz < 0 ? tz - 1 : tz;
            double u = fx < 0 ? fx + 1 : fx, v = fz < 0 ? fz + 1 : fz;
            double sum = 0, wsum = 0;
            void Add(int x, int z, double w)
            {
                if (w <= 0) return;
                double r = CdfOf(x, z, suit);
                if (double.IsNaN(r)) return;
                sum += r * w; wsum += w;
            }
            Add(ax, az, (1 - u) * (1 - v)); Add(ax + 1, az, u * (1 - v)); Add(ax, az + 1, (1 - u) * v); Add(ax + 1, az + 1, u * v);
            return wsum > 0 ? sum / wsum : 0.5;
        }

        // ------------------------------------------------------------------ classes

        byte[] ClassesOf(int tx, int tz)
        {
            return classes.Get(Key(tx, tz));
        }

        /// <summary>A tile's first classes, sample by sample (<see cref="ClassAt"/>), before the generalisation.</summary>
        byte[] ComputeRawClasses(int tx, int tz)
        {
            using var fetch = FineElevation.Generating();
            var t = TerrainOf(tx, tz);
            int T = TileSamples, g = Spacing;
            var cls = new byte[T * T];
            for (int j = 0; j < T; j++)
                for (int i = 0; i < T; i++)
                {
                    int s = j * T + i;
                    if (!t.Land[s]) { cls[s] = OpenLandRules.Water; continue; }
                    double x = ((double)tx * T + i + 0.5) * g, z = ((double)tz * T + j + 0.5) * g;
                    cls[s] = ClassAt(t, tx, tz, i, j, x, z);
                }
            return cls;
        }

        static bool Lined(byte c) => c == OpenLandRules.RiverMeadow || c == OpenLandRules.ValleyMeadow;

        /// <summary>
        /// A tile's classes as the game gets them: its first classes and its neighbours' within <see cref="Margin"/> samples,
        /// generalised. The meadows along water and in hollows are lines: (1) gaps of a sample or two along them are joined,
        /// (2) bits with fewer than <see cref="MinLineSamples"/> samples close together go (to forest, which (4) then gives
        /// the class around), (3) the rest spread one sample into the land beside them, so a floodplain or gully a sample
        /// wide reads as a strip of meadow. (4) Every other land sample takes the class most common among the other land
        /// samples within <see cref="SmoothRadius"/> (its own on a tie): grazed meadows, steppe and groves, burns, gaps and
        /// forest lose their specks and ragged edges, while the lines keep the terrain's courses.
        /// </summary>
        byte[] ComputeClasses(int tx, int tz)
        {
            int T = TileSamples, M = Margin, W = T + 2 * M;
            var tiles = new byte[9][];
            for (int b = -1; b <= 1; b++) for (int a = -1; a <= 1; a++) tiles[(b + 1) * 3 + a + 1] = raw.Get(Key(tx + a, tz + b));
            var src = new byte[W * W];
            for (int j = 0; j < W; j++)
                for (int i = 0; i < W; i++)
                {
                    int si = i - M, sj = j - M;
                    int a = si < 0 ? -1 : si >= T ? 1 : 0, b = sj < 0 ? -1 : sj >= T ? 1 : 0;
                    src[j * W + i] = tiles[(b + 1) * 3 + a + 1][(sj - b * T) * T + (si - a * T)];
                }
            var line = new byte[W * W];
            for (int k = 0; k < line.Length; k++) if (Lined(src[k])) line[k] = src[k];
            // (1) joined: land beside a line, then back off where it isn't surrounded (a closing); the lines themselves stay
            var near = Spread(line, src, W);
            var joined = (byte[])line.Clone();
            for (int j = 1; j < W - 1; j++)
                for (int i = 1; i < W - 1; i++)
                {
                    int k = j * W + i;
                    if (near[k] == 0 || joined[k] != 0) continue;
                    bool inside = true;
                    for (int b = -1; b <= 1 && inside; b++)
                        for (int a = -1; a <= 1; a++)
                        {
                            int q = k + b * W + a;
                            if (near[q] == 0 && src[q] != OpenLandRules.Water) { inside = false; break; }
                        }
                    if (inside) joined[k] = near[k];
                }
            // (2) long enough
            var kept = new byte[W * W];
            for (int j = 2; j < W - 2; j++)
                for (int i = 2; i < W - 2; i++)
                {
                    int k = j * W + i;
                    if (joined[k] == 0) continue;
                    int n = 0;
                    for (int b = -2; b <= 2; b++) for (int a = -2; a <= 2; a++) if (joined[k + b * W + a] != 0) n++;
                    if (n >= MinLineSamples) kept[k] = joined[k];
                }
            // (3) one sample wider
            var lines = Spread(kept, src, W);
            for (int k = 0; k < lines.Length; k++) if (kept[k] != 0) lines[k] = kept[k];
            var wide = new byte[W * W];
            for (int k = 0; k < wide.Length; k++)
                wide[k] = lines[k] != 0 ? lines[k] : Lined(src[k]) ? OpenLandRules.ClosedForest : src[k];
            // (4) the majority of the other land classes around each sample (over the tile and one sample round it, for (5))
            int R = SmoothRadius;
            var major = new byte[W * W];
            Span<int> votes = stackalloc int[OpenLandRules.ClassNames.Length];
            for (int j = M - 1; j <= M + T; j++)
                for (int i = M - 1; i <= M + T; i++)
                {
                    int k = j * W + i;
                    byte c = wide[k];
                    if (c == OpenLandRules.Water || Lined(c)) { major[k] = c; continue; }
                    votes.Clear();
                    for (int b = -R; b <= R; b++)
                        for (int a = -R; a <= R; a++)
                        {
                            byte n = wide[k + b * W + a];
                            if (n != OpenLandRules.Water && !Lined(n)) votes[n]++;
                        }
                    byte best = c;
                    for (byte v = 1; v < votes.Length; v++) if (votes[v] > votes[best]) best = v;
                    major[k] = best;
                }
            // (5) a sample the majority left with no neighbour of its class (nor water or a line beside it) takes its
            // neighbours' most common class: no speck of one sample stays
            var cls = new byte[T * T];
            for (int j = 0; j < T; j++)
                for (int i = 0; i < T; i++)
                {
                    int k = (j + M) * W + i + M;
                    byte c = major[k];
                    cls[j * T + i] = c;
                    if (c == OpenLandRules.Water || Lined(c)) continue;
                    votes.Clear();
                    bool company = false;
                    for (int b = -1; b <= 1 && !company; b++)
                        for (int a = -1; a <= 1; a++)
                        {
                            if ((a | b) == 0) continue;
                            byte n = major[k + b * W + a];
                            if (n == c || n == OpenLandRules.Water || Lined(n)) { company = true; break; }
                            votes[n]++;
                        }
                    if (company) continue;
                    byte best = 0;
                    for (byte v = 1; v < votes.Length; v++) if (votes[v] > votes[best]) best = v;
                    if (best != 0) cls[j * T + i] = best;
                }
            return cls;
        }

        /// <summary>The land samples beside a line (8 neighbours) with its class, a river meadow over a valley floor; 0 elsewhere
        /// (and on the line itself, and on water).</summary>
        static byte[] Spread(byte[] line, byte[] src, int W)
        {
            var o = new byte[W * W];
            for (int j = 1; j < W - 1; j++)
                for (int i = 1; i < W - 1; i++)
                {
                    int k = j * W + i;
                    if (line[k] != 0 || src[k] == OpenLandRules.Water) continue;
                    byte to = 0;
                    for (int b = -1; b <= 1 && to != OpenLandRules.RiverMeadow; b++)
                        for (int a = -1; a <= 1; a++)
                        {
                            byte n = line[k + b * W + a];
                            if (n == OpenLandRules.RiverMeadow) { to = n; break; }
                            if (n == OpenLandRules.ValleyMeadow) to = n;
                        }
                    o[k] = to;
                }
            return o;
        }

        /// <summary>The last burn at block (x, z) (<see cref="NaturalFire.BurnAt"/>: its edge read between the fire cells).</summary>
        (double Age, bool Crown) BurnAt(double x, double z) => Fire.BurnAt(x, z);

        /// <summary>A grazed belt's half width at full grazing (m): the kind's metres, or its floor in blocks where that is wider.</summary>
        double Belt(double metres, double blocks) => Math.Max(metres, blocks * mZ);

        byte ClassAt(TerrainTile t, int tx, int tz, int i, int j, double x, double z)
        {
            int s = j * TileSamples + i;
            double forage = t.Forage[s], wet = t.Wet[s];
            double edge = Patch(x, z, EdgeMetres, EdgeBlocks, ForestFacts.PatchEdgeSalt);
            byte c = OpenLandRules.ClosedForest;
            if (OpenLandRules.IsRiverMeadow(forage, wet, t.HandRiver[s], t.RiverM[s], riverScale, edge))
                c = Patch(x, z, GroveMetres, GroveBlocks, ForestFacts.PatchFloodplainGroveSalt) < OpenLandRules.FloodplainGroves ? OpenLandRules.ClosedForest : OpenLandRules.RiverMeadow;
            else if (OpenLandRules.IsStreamMeadow(forage, wet, t.BrookHand[s], t.BrookM[s], t.BrookKm2[s], t.RiverM[s], t.StillM[s], riverScale, edge)
                && Patch(x, z, OpenLandRules.StreamStretchMetres, StretchBlocks, ForestFacts.PatchStreamStretchSalt) >= OpenLandRules.StreamForested)
                c = OpenLandRules.ValleyMeadow;
            // the forest-steppe: groves on the land most suited to them, steppe on the rest
            double kept = t.Kept[s];
            if (c == OpenLandRules.ClosedForest && kept < ForestFacts.SteppeKeptThreshold && Rank(tx, tz, i, j, t.GroveSuit[s]) < 1 - kept)
                c = OpenLandRules.Steppe;
            // wild grazers keep the low ground open up to a height above the water it drains to, higher round the places herds
            // gather, and a belt along the old roads; groves stand on rises and poor soil. The climate's grazing sets how hard
            double reach = OpenLandRules.GrazingReach(OpenLandRules.GrazedBeyondSteppe(t.Graze[s], kept));
            if (c == OpenLandRules.ClosedForest && reach > 0)
            {
                double strength = OpenLandRules.GrazingStrength(reach, t.Slope[s], forage, Patch(x, z, OpenLandRules.HerdMetres, OpenLandRules.HerdBlocks, ForestFacts.PatchHerdSalt), edge);
                double gather = float.IsFinite(t.GatherM[s]) ? Math.Exp(-t.GatherM[s] / Belt(OpenLandRules.GatherMetres, OpenLandRules.GatherBlocks)) : 0;
                // the range tapers the fill height to nothing far along the drainage (blocks: the same look at every scale)
                double taper = OpenLandRules.RangeTaper(t.DrainM[s] / mZ, RangeBlocks, t.DrainKm2[s], gather);
                double fillTo = taper * OpenLandRules.FillHeight(FillMetres * grazeScale, strength, t.DrainKm2[s], gather);
                // under OpenLandRules.MinFill nothing opens (a brook's own line stands 0 m above itself, and coarse heights lie
                // flat over whole terraces)
                bool filled = fillTo >= OpenLandRules.MinFill && float.IsFinite(t.DrainHand[s]) && t.DrainHand[s] <= fillTo;
                bool byRoad = t.RoadM[s] <= roadScale * Belt(OpenLandRules.GrazedRoadMetres, OpenLandRules.GrazedRoadBlocks) * strength;
                if ((filled || byRoad) && Patch(x, z, GroveMetres, GroveBlocks, ForestFacts.PatchFillGroveSalt) >= OpenLandRules.FillGroves(t.Tpi[s], t.Poor[s]))
                    c = OpenLandRules.GrazedMeadow;
            }
            if (c == OpenLandRules.ClosedForest && t.P[s] > OpenLandRules.ForestFrom)
            {
                var (age, crown) = BurnAt(x, z);
                c = OpenLandRules.AfterFire(c, age, crown);
                if (c == OpenLandRules.ClosedForest && Patch(x, z, GapMetres, GapBlocks, ForestFacts.PatchGapSalt) < OpenLandRules.GapShare)
                    c = OpenLandRules.WindthrowGap;
            }
            return c;
        }

        /// <summary>The class of the sample nearest block (x, z).</summary>
        public byte ClassOf(double x, double z)
        {
            int g = Spacing, T = TileSamples;
            int si = (int)Math.Floor(x / g), sj = (int)Math.Floor(z / g);
            int tx = FloorDiv(si, T), tz = FloorDiv(sj, T);
            return ClassesOf(tx, tz)[(sj - tz * T) * T + (si - tx * T)];
        }

        /// <summary>The share of a tree try kept at block (x, z): the four samples' classes' keeps around it
        /// (<see cref="OpenLandRules.TreeFactor"/>), blended.</summary>
        public double TreeKeep(double x, double z)
        {
            if (VanillaPattern) return 1;
            int g = Spacing;
            double fx = x / g - 0.5, fz = z / g - 0.5;
            int i0 = (int)Math.Floor(fx), j0 = (int)Math.Floor(fz);
            double u = fx - i0, v = fz - j0;
            double F(int i, int j) => OpenLandRules.TreeFactor(ClassOf((i + 0.5) * g, (j + 0.5) * g));
            return (1 - v) * ((1 - u) * F(i0, j0) + u * F(i0 + 1, j0)) + v * ((1 - u) * F(i0, j0 + 1) + u * F(i0 + 1, j0 + 1));
        }

        /// <summary>Whether <see cref="TreeKeep"/> at block (x, z) answers at once, its samples' classes worked out already.</summary>
        public bool TreeKeepReady(double x, double z)
        {
            if (VanillaPattern) return true;
            int i0 = (int)Math.Floor(x / Spacing - 0.5), j0 = (int)Math.Floor(z / Spacing - 0.5);
            bool Ready(int i, int j) => classes.Has(Key(FloorDiv(i, TileSamples), FloorDiv(j, TileSamples)));
            return Ready(i0, j0) && Ready(i0 + 1, j0) && Ready(i0, j0 + 1) && Ready(i0 + 1, j0 + 1);
        }

        /// <summary>What shapes the classes (rules, the world's settings, the field's seed), for a map's cache identity.</summary>
        public string Identity => VanillaPattern
            ? string.Format(CultureInfo.InvariantCulture, "forest-rules-{0}|pattern vanilla|closed {1}", OpenLandRules.RulesVersion, OpenLandRules.Closed)
            : string.Format(CultureInfo.InvariantCulture,
            "forest-rules-{0}|river {1}|graze {2}|fire {3}|seed {4}|brooks {5} km2|lines {6}|majority {7}|groves {8}|gaps {9} {10}" +
            "|fill {11} m, range {12} blocks tapered, gather x{13} {14} m|road belts {15} m {16} blocks herd {17}|roads {18} at {22}" +
            "|fires from {19} km2 x{20}-{21} wind, rivers stop them, islands {23}",
            OpenLandRules.RulesVersion, RiverMeadowPercent, GrazedMeadowPercent, FirePercent, seed, OpenLandRules.StreamCatchmentKm2,
            MinLineSamples, SmoothRadius, GroveBlocks, OpenLandRules.GapShare, GapBlocks,
            FillMetres, RangeBlocks, OpenLandRules.GatherBoost, OpenLandRules.GatherMetres,
            OpenLandRules.GrazedRoadMetres, OpenLandRules.GrazedRoadBlocks, OpenLandRules.HerdMetres, roadSegments != null ? "on" : "off",
            NaturalFire.SmallestKm2, NaturalFire.LeastStretch, NaturalFire.MostStretch, RoadMeadowPercent, NaturalFire.IslandShare)
            + (FireRules >= TropicalForestFire.FromFireRules ? "|fire rules 3" : "")
            + (GenFixRules >= TerrainRules.OneLapseGenFix ? "|generation fixes 6" : "");

        /// <summary>
        /// The share of tree tries kept on average around block (x, z), from the shares the classes take there, without placing
        /// any (no terrain tile, no fire grown; WM-0063): the fire regime's steppe with its groves at their share
        /// (<see cref="OpenLandRules.GroveShare"/> without the relief), grazed meadows beyond the steppe with their groves, and
        /// in the forest fire's stages at the shares a steady fire rate leaves and windthrow gaps
        /// (<see cref="OpenLandRules.ExpectedForestKeep"/>). Meadows along rivers and valley floors are left out: they follow
        /// the river courses and hollows, which only the classes place. For maps coarser than the class samples; water 0.
        /// </summary>
        public double ExpectedTreeKeep(double x, double z)
        {
            if (VanillaPattern) return 1;
            using var fetch = FineElevation.Generating();
            var c = columnNear(Math.Floor(x), Math.Floor(z));
            if (c.Gutter || IsWater(vertical, c)) return 0;
            var geo = terrainGeoAt(x, z);
            if (geo.InGutter || geo.BeyondPole) return 0;
            var (cs, lapse, poor, grass, sandy, p, fireKept) = FireSite(x, z, c, geo);
            double kept = OpenLandRules.GroveShare(fireKept, double.NaN);
            double graze = OpenLandRules.GrazedBeyondSteppe(
                OpenLandRules.GrazedShare(OpenLandRules.Forage(poor, grass, cs.TWarm - lapse, cs.Aridity, 0), cs.TCold - lapse, grazeScale), kept);
            double forest = 1;
            if (p > OpenLandRules.ForestFrom)
            {
                var fire = FireOf(geo, lapse, sandy, cs.TCold - lapse, p);
                forest = OpenLandRules.ExpectedForestKeep(OpenLandRules.FireRate(p, fire.Fuel, fire.Dryness, fireScale), fire.Crown);
            }
            double open = OpenLandRules.TreeFactor(OpenLandRules.Steppe);
            double meadow = (1 - OpenLandRules.MeadowGroves) * open + OpenLandRules.MeadowGroves * forest;
            return (1 - kept) * open + graze * meadow + Math.Max(0, kept - graze) * forest;
        }

        // ------------------------------------------------------------------ fire fuel

        /// <summary>The forest's fuel here from the zones' tree mixes by weight (<see cref="OpenLandRules.FuelOf"/>), with its
        /// spruce-and-fir and larch shares; pine on sand burns as pine.</summary>
        double FuelAt(double lat, double lon, double lapse, bool sandy, out double firShare, out double larchShare)
        {
            firShare = larchShare = 0;
            double fuel = ForestFacts.DefaultFuel;
            if (zones != null)
            {
                var d = ZoneDrivers.From(data, lat, lon, lapse);
                Span<double> w = stackalloc double[zones.Zones.Length];
                zones.Weights(d, w);
                Span<float> mix = stackalloc float[OpenLandRules.GroupFuel.Length];
                for (int z = 0; z < w.Length; z++)
                {
                    var trees = zones.Zones[z].Trees;
                    double weight = w[z] * zones.Zones[z].Forest;
                    if (trees == null || weight <= 0) continue;
                    double tot = 0;
                    for (int k = 0; k < trees.Length && k < mix.Length; k++) tot += Math.Max(0, trees[k]);
                    if (tot <= 0) continue;
                    for (int k = 0; k < trees.Length && k < mix.Length; k++) mix[k] += (float)(weight * Math.Max(0, trees[k]) / tot);
                }
                fuel = OpenLandRules.FuelOf(mix, out firShare, out larchShare);
            }
            return sandy ? Math.Max(fuel, OpenLandRules.GroupFuel[RegionalTreePicker.GroupPine] * ForestFacts.SandPineFuelFactor) : fuel;
        }

        (EarthData.ClimateSample cs, double lapse, double poor, double grass, bool sandy, double p, double fireKept) FireSite(
            double x, double z, in TerrainModel.Column c, in EarthGeometry.GeoPos geo)
        {
            var cs = data.SampleClimate(geo.Lat, geo.Lon);
            double lapse = Lapse(c.Elev);
            double poor = Nz(soils?.Value(SoilSiteGrid.Poor, geo.Lat, geo.Lon)), grass = Nz(soils?.Value(SoilSiteGrid.Grass, geo.Lat, geo.Lon));
            bool sandy = poor > ForestFacts.SandyPoorThreshold;
            var (p, fireKept) = forestBeforeFire(x, z);
            return (cs, lapse, poor, grass, sandy, p, fireKept);
        }

        double Lapse(double elevation) => ClimateSampler.Lapse(elevation, OneLapse, ClimateSampler.SeaLevelFloor);

        /// <summary>How dry the forest gets in summer at a place (<see cref="OpenLandRules.SummerDryness"/>), from its three
        /// warmest months lowered by the caller's lapse (°C).</summary>
        double SummerDrynessAt(double lat, double lon, double lapse)
        {
            FireRegime.Summer(data.Weather, lat, lon, lapse, out double summerT, out double summerRain);
            return OpenLandRules.SummerDryness(summerT, summerRain);
        }

        /// <summary>The fire a place's forest carries: how dry it gets, its fuel, the chance of a crown fire, and what its spread is multiplied with (0
        /// where a fire goes out). By summer and tree mix; closed tropical forest by its dry season and as broad leaves (<see cref="TropicalForestFire"/>).</summary>
        (double Dryness, double Fuel, double Crown, double Spread) FireOf(in EarthGeometry.GeoPos geo, double lapse, bool sandy, double coldMonth, double p)
        {
            double dryness = SummerDrynessAt(geo.Lat, geo.Lon, lapse);
            double fuel = FuelAt(geo.Lat, geo.Lon, lapse, sandy, out double firShare, out double larchShare);
            double crown = OpenLandRules.CrownChance(firShare, larchShare, sandy);
            double tropical = FireRules >= TropicalForestFire.FromFireRules && data.Weather != null ? TropicalForestFire.Closed(coldMonth, p) : 0;
            if (!(tropical > 0)) return (dryness, fuel, crown, 1);
            Span<double> t = stackalloc double[ForestFacts.MonthsPerYear], rain = stackalloc double[ForestFacts.MonthsPerYear];
            data.Weather.MonthlyNormals(geo.Lat, geo.Lon, t, rain);
            for (int m = 0; m < t.Length; m++) t[m] -= lapse;
            double season = TropicalForestFire.Dryness(TropicalForestFire.DrySeasonDebt(t, rain));
            if (double.IsNaN(season)) return (dryness, fuel, crown, 1);
            double Mix(double open, double closed) => open + tropical * (closed - open);
            return (Mix(dryness, season), Mix(fuel, OpenLandRules.GroupFuel[0]), Mix(crown, OpenLandRules.CrownChance(0, 0, false)), Mix(1, season));
        }

        internal NaturalFire.Fuel FireFuel(int cx, int cz)
        {
            using var fetch = FineElevation.Generating();
            int cb = Fire.CellBlocks;
            double x = (cx + 0.5) * cb, z = (cz + 0.5) * cb;
            var c = columnNear(Math.Floor(x), Math.Floor(z));
            if (c.Gutter) return default;
            bool water = IsWater(vertical, c);
            var geo = terrainGeoAt(x, z);
            if (water || geo.InGutter || geo.BeyondPole) return new NaturalFire.Fuel { Elevation = (float)Level(vertical, c, water) };
            var (cs, lapse, poor, grass, sandy, p, fireKept) = FireSite(x, z, c, geo);
            var (dryness, fuel, crown, spread) = FireOf(geo, lapse, sandy, cs.TCold - lapse, p);
            // the expected open share here carries no forest fire: steppe and grazed meadow
            double graze = OpenLandRules.GrazedShare(OpenLandRules.Forage(poor, grass, cs.TWarm - lapse, cs.Aridity, 0), cs.TCold - lapse, grazeScale);
            double wooded = Math.Min(Math.Clamp(fireKept, 0, 1), 1 - graze);
            var (windX, windZ) = SummerWind(geo.Lat, geo.Lon);
            return new NaturalFire.Fuel
            {
                Spread = (float)(p * wooded * (ForestFacts.WoodedSpreadBase + ForestFacts.WoodedSpreadFuelShare * fuel) * spread),
                Rate = (float)OpenLandRules.FireRate(p, fuel, dryness, fireScale),
                Crown = (float)crown,
                LargestKm2 = (float)OpenLandRules.LargestFireKm2(fuel, dryness),
                Elevation = (float)c.Elev,
                WindX = (float)windX, WindZ = (float)windZ,
                Cross = RiverCrossings(cx, cz),
            };
        }

        /// <summary>The summer's mean wind (m/s; +x east, +z south): the three summer months' mean 10 m wind of Earth's weather
        /// normals (June to August north of the equator, December to February south of it); none without the reanalysis
        /// data.</summary>
        (double X, double Z) SummerWind(double lat, double lon)
        {
            var w = data.Weather;
            if (w == null || !w.HasWindsAndClouds) return (0, 0);
            double e = 0, n = 0;
            for (int k = 0; k < ForestFacts.SummerMonthCount; k++)
            {
                int month = lat >= 0 ? ForestFacts.NorthernSummerFirstMonth + k : (ForestFacts.SouthernSummerFirstMonth + k) % ForestFacts.MonthsPerYear;
                var nm = w.Sample(lat, lon, (month + 0.5) / ForestFacts.MonthsPerYear);
                e += nm.WindE; n += nm.WindN;
            }
            return (e / ForestFacts.SummerMonthCount, -n / ForestFacts.SummerMonthCount);
        }

        /// <summary>Which steps from fire cell (cx, cz) cross a river drawn as water (<see cref="NaturalFire.CrossE"/> and the
        /// rest): the nearest river course to each step's middle, taken as a straight line there, has the two cells' centres on
        /// either side. A fire stops at such a river (the author: burns "bound by some water").</summary>
        byte RiverCrossings(int cx, int cz)
        {
            if (rivers == null) return 0;
            int cb = Fire.CellBlocks;
            double ax = (cx + 0.5) * cb, az = (cz + 0.5) * cb;
            byte cross = 0;
            void Step(int di, int dj, byte bit)
            {
                double bx = ax + di * cb, bz = az + dj * cb, mx = (ax + bx) / 2, mz = (az + bz) / 2;
                if (!rivers.NearestCourse(mx, mz, cb, out var hit) || hit.Mouth || hit.HalfWidth < ForestFacts.FireRiverMinimumHalfWidth) return;
                // drawn as water where the course passes (a course's straight line through a lake's land, or one not drawn
                // at this scale, stops nothing)
                var at = columnNear(Math.Floor(hit.CentreX), Math.Floor(hit.CentreZ));
                if (at.Gutter || !IsWater(vertical, at)) return;
                double sa = hit.DirX * (az - hit.CentreZ) - hit.DirZ * (ax - hit.CentreX);
                double sb = hit.DirX * (bz - hit.CentreZ) - hit.DirZ * (bx - hit.CentreX);
                if (sa * sb < 0) cross |= bit;
            }
            Step(1, 0, NaturalFire.CrossE); Step(0, 1, NaturalFire.CrossS); Step(1, 1, NaturalFire.CrossSE); Step(-1, 1, NaturalFire.CrossSW);
            return cross;
        }

        // ------------------------------------------------------------------ /earth forest

        /// <summary>What decides a column's forest (the /earth forest command).</summary>
        public string Describe(double x, double z)
        {
            if (VanillaPattern)
                return string.Format(CultureInfo.InvariantCulture,
                    "Forest rules 1 at {0:0},{1:0}, forest pattern vanilla: vanilla's forest noise x the climate's forest potential {2:0.00} (x{3:0}),"
                    + " every tree try vanilla keeps is kept; trunks clear of leaves to {4} % of their height.",
                    x, z, forestPotential(x, z), OpenLandRules.Closed, ClearTrunkPercent);
            int g = Spacing, T = TileSamples;
            int si = (int)Math.Floor(x / g), sj = (int)Math.Floor(z / g);
            int tx = FloorDiv(si, T), tz = FloorDiv(sj, T), i = si - tx * T, j = sj - tz * T, s = j * T + i;
            var t = TerrainOf(tx, tz);
            byte c = ClassesOf(tx, tz)[s];
            var (age, crown) = BurnAt(x, z);
            var inv = CultureInfo.InvariantCulture;
            if (!t.Land[s]) return "Forest rules 1: water here.";
            // (EA-0328) the fire's numbers as generation has them: at the centre of this fire cell, as FireFuel reads it
            var (dryness, fuel, rate) = FireInputsOfCell((int)Math.Floor(x / Fire.CellBlocks), (int)Math.Floor(z / Fire.CellBlocks));
            return string.Format(inv,
                "Forest rules 1 at {0:0},{1:0} (sample every {2} blocks): {3}; tree tries kept x{4:0.00}.\n" +
                "Potential {5:0.00} (forest map {6:0}); forage {7:0.00}, wetness {8:0.00}.\n" +
                "Height above the drainage {9:0.0} m, above the nearest river {10}, relief {11:0} m, hollow {12:0.0} m, slope {13:0.0} deg; river {14}, still water {15}.\n" +
                "Brook: {16}.\n" +
                "Wooded share of the steppe here {17:0%} (grove rank {18:0%}); grazing x{20:0.00} (share {19:0%}); road {28}.\n" +
                "Drains to: {30}.\n" +
                "Fire, in this {33}-block fire cell: dryness {21:0.00}, fuel {22:0.00}, {23:0.00} % burned a year; last fire: {24}.\n" +
                "Settings: river meadows {25} %, meadow fill height {31} m, meadow range {32}, meadows along roads {29} %, forest fires {27} %" +
                " (grazed meadows {26} %).",
                x, z, g, OpenLandRules.ClassNames[c], OpenLandRules.TreeFactor(c), t.P[s], Math.Min(255, t.P[s] * OpenLandRules.Closed), t.Forage[s], t.Wet[s],
                t.Hand[s], float.IsFinite(t.HandRiver[s]) ? t.HandRiver[s].ToString("0.0", inv) + " m" : "none within 1.5 km", t.Relief[s], -t.Tpi[s], t.Slope[s],
                t.RiverM[s] < 1e11 ? (t.RiverM[s] / 1000).ToString("0.0", inv) + " km" : "far", t.StillM[s] < 1e11 ? (t.StillM[s] / 1000).ToString("0.0", inv) + " km" : "far",
                float.IsFinite(t.BrookHand[s]) ? string.Format(inv, "{0:0.0} km2 caught, {1:0} m along the water's path, {2:0.0} m above it", t.BrookKm2[s], t.BrookM[s], t.BrookHand[s])
                    : "none this water reaches (it runs to a river, a lake or the sea first)",
                t.Kept[s], Rank(tx, tz, i, j, t.GroveSuit[s]), t.Graze[s], OpenLandRules.GrazingReach(OpenLandRules.GrazedBeyondSteppe(t.Graze[s], t.Kept[s])),
                dryness, fuel, 100 * rate,
                double.IsNaN(age) ? "none in " + NaturalFire.Years + " years" : string.Format(inv, "{0:0} years ago, {1} fire", age, crown ? "crown" : "ground"),
                RiverMeadowPercent, GrazedMeadowPercent, FirePercent,
                roadSegments == null ? "none in this world" : float.IsFinite(t.RoadM[s]) && t.RoadM[s] < 1e11 ? (t.RoadM[s] / 1000).ToString("0.0", inv) + " km" : "far",
                RoadMeadowPercent,
                float.IsFinite(t.DrainHand[s])
                    ? string.Format(inv, "{0}, {1:0} blocks along its way, {2:0.0} m above it; herds gather {3}",
                        float.IsPositiveInfinity(t.DrainKm2[s]) ? "a river or lake" : string.Format(inv, "a brook of {0:0} km2", t.DrainKm2[s]),
                        t.DrainM[s] / mZ, t.DrainHand[s],
                        float.IsFinite(t.GatherM[s]) ? (t.GatherM[s] / mZ).ToString("0", inv) + " blocks away" : "far away")
                    : "no brook, river or lake within reach (the sea, or beyond the window)",
                FillMetres, RangeBlocks > 0 ? RangeBlocks + " blocks" : "unlimited", Fire.CellBlocks);
        }

        /// <summary>The dryness, fuel and yearly burned share the fire model reads at fire cell (cx, cz)
        /// (<see cref="FireFuel"/>); on water, the seam or beyond a pole no dryness or fuel (NaN) and no fire, as FireFuel has it.</summary>
        internal (double Dryness, double Fuel, double Rate) FireInputsOfCell(int cx, int cz)
        {
            int cb = Fire.CellBlocks;
            double x = (cx + 0.5) * cb, z = (cz + 0.5) * cb;
            var c = columnNear(Math.Floor(x), Math.Floor(z));
            var geo = terrainGeoAt(x, z);
            if (c.Gutter || IsWater(vertical, c) || geo.InGutter || geo.BeyondPole) return (double.NaN, double.NaN, 0);
            var (cs, lapse, _, _, sandy, p, _) = FireSite(x, z, c, geo);
            var (dryness, fuel, _, _) = FireOf(geo, lapse, sandy, cs.TCold - lapse, p);
            return (dryness, fuel, OpenLandRules.FireRate(p, fuel, dryness, fireScale));
        }
    }
}
