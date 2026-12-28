using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// Forest rules 1 (EA-0231): natural fire, a steady state (lightning burned the taiga before and after the Rot), over the
    /// last <see cref="Years"/> years, as long as a burn still shows (a ground fire's thinned stand). On a grid of cells about
    /// <see cref="CellMetres"/> wide:
    /// <list type="bullet">
    /// <item>each cell has a spread (standing forest burns, water and open land don't; flammable forest spreads it faster), a
    /// yearly burn rate, a crown-fire chance, the largest fire its forest carries (<see cref="OpenLandRules"/>), the summer's
    /// mean wind, and which of the steps to its neighbours cross a river drawn as water;</item>
    /// <item>lightning fires start in a cell with a chance that gives its burn rate on average; each fire's age, size (a power
    /// law from <see cref="SmallestKm2"/>: most of the burned land lies in the large fires), wind (the summer's wind there,
    /// turned by up to <see cref="WindTurnDegrees"/>) and how far the wind stretches it come from hashes of its cell;</item>
    /// <item>a fire runs fastest downwind, slowest against it (an ellipse <see cref="LeastStretch"/> to <see cref="MostStretch"/>
    /// times as long as it is wide, the rate from its rear focus) and faster uphill, until it reaches its size or runs out of
    /// fuel: it never crosses a drawn river or a lake, nor open land, within <see cref="MaxRadiusKm"/> of its start.</item>
    /// </list>
    /// The author, 28 November 2026 (forest.3 in game): "fire patches are small and looks random and not as burnt area
    /// according to wind and then bound by some water". The first spread drew fires from 0.3 km2 through a fuel patchiness
    /// that changed the cost twelvefold, crossed rivers wherever a cell's centre was land, and drew burns as the cells'
    /// squares; now the wind and the water shape them, and their edges follow the fire's arrival time, read between the cells.
    /// Each fire depends only on itself and the static fuel, so a burn is the same whichever tile asks (no seams); where fires
    /// overlap the youngest counts. (Recent burns don't stop later fires here: that would make a fire depend on the order.)
    /// </summary>
    public sealed class NaturalFire
    {
        /// <summary>Years of fires drawn: the longest a burn shows (<see cref="OpenLandRules.GroundFireYears"/>); older fires have
        /// grown out and leave nothing to see.</summary>
        public const int Years = 40;
        public const double CellMetres = 500;
        /// <summary>Smallest fire drawn (km2), and the farthest a fire reaches from its start (km): the largest fire
        /// (<see cref="OpenLandRules.LargestFireKm2"/>) stretched by the wind.</summary>
        public const double SmallestKm2 = 3, MaxRadiusKm = 80;
        /// <summary>A fire's length (from its start, the ellipse's rear focus, to its head) stays within this share of
        /// <see cref="MaxRadiusKm"/>: the largest fires are stretched less, so none is cut square by the window.</summary>
        public const double FitShare = 0.75;
        /// <summary>How far the wind stretches a fire: its length over its width.</summary>
        public const double LeastStretch = 1.6, MostStretch = 4;
        /// <summary>A fire's wind: the summer's mean wind at its start turned by up to this (degrees); where the summer has no
        /// steady wind, from the west.</summary>
        public const double WindTurnDegrees = 35;
        /// <summary>Fuel patchiness: the cost of a step changes up to this factor across patches about
        /// <see cref="PatchMetres"/> wide, so a fire leaves fingers and unburned islands.</summary>
        public const double PatchFactor = 2.5, PatchMetres = 1500;
        /// <summary>Burn edges wobble about this much (cells), at about a cell's and a fifth of a cell's scale: fingers and
        /// bays, not a drawn outline.</summary>
        public const double EdgeWobble = 0.6, EdgeWobbleFine = 0.25;
        /// <summary>Unburned islands: this share of a burn's inside (wet hollows, rocks, where the wind turned), in patches
        /// about <see cref="IslandCells"/> cells across.</summary>
        public const double IslandShare = 0.1, IslandCells = 1.2;
        /// <summary>Steps that cross a drawn river's water (<see cref="Fuel.Cross"/> bits).</summary>
        public const byte CrossE = 1, CrossS = 2, CrossSE = 4, CrossSW = 8;
        const int TileCells = 64, FuelBlockCells = 64, MaxFuelBlocks = 512, MaxTiles = 2048;
        /// <summary>Margins (cells) recorded beyond a fire's edge, for the edge read between cells.</summary>
        const float OutsideMargin = -1;

        /// <summary>One cell: spread (0 none), yearly burn rate, crown-fire chance, largest fire (km2), ground elevation (m), the
        /// summer's mean wind (blocks: +x east, +z south; length in m/s), and the steps from it that cross a drawn river.</summary>
        public struct Fuel { public float Spread, Rate, Crown, LargestKm2, Elevation, WindX, WindZ; public byte Cross; }

        readonly Func<int, int, Fuel> fuelAt;
        readonly long seed;
        public readonly int CellBlocks;
        readonly double cellKm2, cellMetres;
        readonly int maxRadiusCells;
        readonly TileCache<Fuel[]> fuelBlocks;
        readonly TileCache<Tile> tiles;

        /// <summary>A tile's cells: the youngest fire that burned each (or reached its edge): its age (NaN: none), crown or
        /// ground fire, the margin of its arrival time (cells: 0 or more inside the burn, under 0 beyond its edge) and its id.</summary>
        public sealed class Tile { public float[] Age, Margin; public bool[] Crown; public int[] Id; public int Fires; }

        /// <param name="fuelAt">The fuel of a cell, by cell coordinates (cell = floor(block / CellBlocks)).</param>
        /// <param name="metresPerBlock">Metres a block stands for (north-south).</param>
        public NaturalFire(Func<int, int, Fuel> fuelAt, double metresPerBlock, long seed)
        {
            this.fuelAt = fuelAt;
            this.seed = seed;
            CellBlocks = Math.Max(2, (int)Math.Round(CellMetres / metresPerBlock));
            cellMetres = CellBlocks * metresPerBlock;
            cellKm2 = cellMetres * cellMetres / 1e6;
            maxRadiusCells = (int)Math.Ceiling(MaxRadiusKm * 1000 / cellMetres);
            fuelBlocks = new TileCache<Fuel[]>(k => FuelBlock(KeyX(k), KeyZ(k)), MaxFuelBlocks);
            tiles = new TileCache<Tile>(k => Compute(KeyX(k), KeyZ(k)), MaxTiles);
        }

        /// <summary>Tile coordinates in one int key (16 bits each, signed): far more than a world's tiles of either kind.</summary>
        static int Key(int a, int b) => (a & 0xFFFF) | (b << 16);
        static int KeyX(int k) => (short)(k & 0xFFFF);
        static int KeyZ(int k) => k >> 16;

        Fuel[] FuelBlock(int bx, int bz)
        {
            var b = new Fuel[FuelBlockCells * FuelBlockCells];
            for (int j = 0; j < FuelBlockCells; j++)
                for (int i = 0; i < FuelBlockCells; i++)
                    b[j * FuelBlockCells + i] = fuelAt(bx * FuelBlockCells + i, bz * FuelBlockCells + j);
            return b;
        }
        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        Fuel FuelOf(int cx, int cz)
        {
            int bx = FloorDiv(cx, FuelBlockCells), bz = FloorDiv(cz, FuelBlockCells);
            var a = fuelBlocks.Get(Key(bx, bz));
            return a[(cz - bz * FuelBlockCells) * FuelBlockCells + (cx - bx * FuelBlockCells)];
        }

        /// <summary>Whether the step (di, dj) from cell (ci, cj) crosses a drawn river (8 neighbours).</summary>
        bool Crosses(int ci, int cj, int di, int dj)
        {
            switch (di, dj)
            {
                case (1, 0): return (FuelOf(ci, cj).Cross & CrossE) != 0;
                case (-1, 0): return (FuelOf(ci - 1, cj).Cross & CrossE) != 0;
                case (0, 1): return (FuelOf(ci, cj).Cross & CrossS) != 0;
                case (0, -1): return (FuelOf(ci, cj - 1).Cross & CrossS) != 0;
                case (1, 1): return (FuelOf(ci, cj).Cross & CrossSE) != 0;
                case (-1, -1): return (FuelOf(ci - 1, cj - 1).Cross & CrossSE) != 0;
                case (-1, 1): return (FuelOf(ci, cj).Cross & CrossSW) != 0;
                case (1, -1): return (FuelOf(ci + 1, cj - 1).Cross & CrossSW) != 0;
                default: return false;
            }
        }

        /// <summary>A fire's steps: the 8 neighbours and the 8 knight's moves. Over the 8 neighbours alone a fire stretched by
        /// the wind grew into a polygon whose slow upwind and flank fronts were straight lines kilometres long (central
        /// Finland, 28 November 2026); 16 directions round them.</summary>
        static readonly (int Di, int Dj)[] Steps =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (-1, 1), (1, -1),
            (2, 1), (2, -1), (-2, 1), (-2, -1), (1, 2), (-1, 2), (1, -2), (-1, -2),
        };

        /// <summary>Whether a step can't be taken: it crosses a drawn river, or (a knight's move) passes a cell that doesn't
        /// burn or a river on either of its two ways round (the orthogonal and the diagonal neighbour it passes between).</summary>
        bool Blocked(int ci, int cj, int di, int dj)
        {
            if (Math.Abs(di) <= 1 && Math.Abs(dj) <= 1) return Crosses(ci, cj, di, dj);
            int ai = Math.Abs(di) == 2 ? di / 2 : 0, aj = Math.Abs(dj) == 2 ? dj / 2 : 0;
            int bi = Math.Sign(di), bj = Math.Sign(dj);
            if (FuelOf(ci + ai, cj + aj).Spread < 0.03 || FuelOf(ci + bi, cj + bj).Spread < 0.03) return true;
            return Crosses(ci, cj, ai, aj) || Crosses(ci + ai, cj + aj, di - ai, dj - aj)
                || Crosses(ci, cj, bi, bj) || Crosses(ci + bi, cj + bj, di - bi, dj - bj);
        }

        /// <summary>The cell's record in its tile.</summary>
        (Tile T, int I) Cell(int cx, int cz)
        {
            int tx = FloorDiv(cx, TileCells), tz = FloorDiv(cz, TileCells);
            return (tiles.Get(Key(tx, tz)), (cz - tz * TileCells) * TileCells + (cx - tx * TileCells));
        }

        /// <summary>The last burn at block (x, z): its age in years before the present (NaN: no burn in <see cref="Years"/>
        /// years) and whether it was a crown fire. The burn's edge lies where its arrival time's margin, read between the four
        /// cells around (bilinear) and wobbled, passes 0: it follows the fire's front, not the cells' squares.</summary>
        public (double Age, bool Crown) BurnAt(double x, double z)
        {
            double fx = x / CellBlocks - 0.5, fz = z / CellBlocks - 0.5;
            int i0 = (int)Math.Floor(fx), j0 = (int)Math.Floor(fz);
            double u = fx - i0, v = fz - j0;
            Span<int> id = stackalloc int[4];
            Span<float> age = stackalloc float[4], margin = stackalloc float[4];
            Span<bool> crown = stackalloc bool[4];
            Span<double> w = stackalloc double[4];
            for (int k = 0; k < 4; k++)
            {
                var (t, i) = Cell(i0 + (k & 1), j0 + (k >> 1));
                id[k] = t.Id[i]; age[k] = t.Age[i]; margin[k] = t.Margin[i]; crown[k] = t.Crown[i];
                w[k] = ((k & 1) != 0 ? u : 1 - u) * ((k >> 1) != 0 ? v : 1 - v);
            }
            double wobble = EdgeWobble * (2 * StableHash.Noise(x / CellBlocks, z / CellBlocks, seed, ForestFacts.FireEdgeSalt) - 1)
                + EdgeWobbleFine * (2 * StableHash.Noise(x / (ForestFacts.FireFineEdgeCellScale * CellBlocks), z / (ForestFacts.FireFineEdgeCellScale * CellBlocks), seed, ForestFacts.FireFineEdgeSalt) - 1);
            // the corners' fires, youngest first: the first whose read margin is inside
            Span<bool> tried = stackalloc bool[4];
            for (int pass = 0; pass < 4; pass++)
            {
                int best = -1;
                for (int k = 0; k < 4; k++)
                    if (!tried[k] && id[k] != 0 && (best < 0 || age[k] < age[best])) best = k;
                if (best < 0) break;
                int fire = id[best];
                double m = 0, near = -1;
                int nearest = best;
                for (int k = 0; k < 4; k++)
                {
                    if (id[k] == fire) { tried[k] = true; m += w[k] * margin[k]; if (w[k] > near) { near = w[k]; nearest = k; } }
                    else m += w[k] * OutsideMargin;
                }
                if (m + wobble > 0)
                {
                    // an island the fire left: the island field over its share (two octaves gather near the middle, so
                    // the threshold is the field's own quantile, measured on a fixed sample)
                    double isle = ForestFacts.FireIslandWeight * StableHash.Noise(x / (IslandCells * CellBlocks), z / (IslandCells * CellBlocks), seed + fire, ForestFacts.FireIslandSalt)
                        + ForestFacts.FireFineIslandWeight * StableHash.Noise(x / (ForestFacts.FireFineIslandCellScale * IslandCells * CellBlocks), z / (ForestFacts.FireFineIslandCellScale * IslandCells * CellBlocks), seed + fire, ForestFacts.FireFineIslandSalt);
                    if (isle < IslandThreshold) return (double.NaN, false);
                    return (age[nearest], crown[nearest]);
                }
            }
            return (double.NaN, false);
        }

        /// <summary>The island field's <see cref="IslandShare"/> quantile (it does not depend on the seed in law).</summary>
        static readonly double IslandThreshold = IslandQuantile();
        static double IslandQuantile()
        {
            var v = new double[8192];
            var rnd = new Random(53);
            for (int i = 0; i < v.Length; i++)
                v[i] = ForestFacts.FireIslandWeight * StableHash.Noise(rnd.NextDouble() * 3000, rnd.NextDouble() * 3000, 3, ForestFacts.FireIslandSalt)
                    + ForestFacts.FireFineIslandWeight * StableHash.Noise(rnd.NextDouble() * 3000, rnd.NextDouble() * 3000, 3, ForestFacts.FireFineIslandSalt);
            Array.Sort(v);
            return v[(int)(IslandShare * (v.Length - 1))];
        }

        /// <summary>Hash of a cell and slot, uniform in [0, 1).</summary>
        double H(int cx, int cz, int salt) => StableHash.Unit(seed, cx, salt, cz, ForestFacts.FireHashSalt);

        Tile Compute(int tx, int tz)
        {
            int n = TileCells * TileCells;
            var t = new Tile { Age = new float[n], Margin = new float[n], Crown = new bool[n], Id = new int[n] };
            Array.Fill(t.Age, float.NaN);
            Array.Fill(t.Margin, OutsideMargin);
            int x0 = tx * TileCells, z0 = tz * TileCells, r = maxRadiusCells;
            for (int cz = z0 - r; cz < z0 + TileCells + r; cz++)
                for (int cx = x0 - r; cx < x0 + TileCells + r; cx++)
                {
                    var f = FuelOf(cx, cz);
                    if (f.Rate <= 0 || f.Spread <= 0) continue;
                    // ignitions over the years: a cell's fires burn its rate on average
                    double largest = Math.Max(SmallestKm2, f.LargestKm2);
                    double meanKm2 = 2 * Math.Sqrt(SmallestKm2 * largest) - SmallestKm2;
                    double chance = Math.Min(0.5, f.Rate * Years * cellKm2 / meanKm2);
                    if (H(cx, cz, ForestFacts.FireIgnitionSlot) >= chance) continue;
                    Spread(cx, cz, f, t, x0, z0);
                    t.Fires++;
                }
            return t;
        }

        void Spread(int ix, int iz, Fuel start, Tile t, int x0, int z0)
        {
            float age = (float)(H(ix, iz, ForestFacts.FireAgeSlot) * Years);
            double km2 = Math.Min(Math.Max(SmallestKm2, start.LargestKm2), SmallestKm2 * Math.Pow(Math.Max(1e-9, H(ix, iz, ForestFacts.FireSizeSlot)), -2));
            int cells = Math.Max(1, (int)Math.Round(km2 / cellKm2));
            int id = (int)(H(ix, iz, ForestFacts.FireIdSlot) * int.MaxValue) | 1;
            // crown or ground fire for the whole burn (by its start's forest): a burn reads as one, not a speckle of both
            bool crownFire = H(ix, iz, ForestFacts.FireCrownSlot) < start.Crown;
            // the wind: the summer's mean wind here, turned; where it is calm, from the west (blowing east)
            double a = Math.Atan2(start.WindZ, start.WindX);
            if (!(Math.Sqrt(start.WindX * start.WindX + start.WindZ * start.WindZ) > 0.3)) a = 0;
            a += (2 * H(ix, iz, ForestFacts.FireWindTurnSlot) - 1) * WindTurnDegrees * Math.PI / 180;
            double wx = Math.Cos(a), wz = Math.Sin(a);
            double stretch = LeastStretch + (MostStretch - LeastStretch) * H(ix, iz, ForestFacts.FireStretchSlot);
            // an ellipse of this area and stretch is sqrt(4 A stretch / pi) long: kept within the window
            double fit = FitShare * MaxRadiusKm;
            stretch = Math.Max(1, Math.Min(stretch, fit * fit * Math.PI / (4 * km2)));
            double e = Math.Sqrt(1 - 1 / (stretch * stretch));
            double ox = H(ix, iz, ForestFacts.FireOffsetXSlot) * 1000, oz = H(ix, iz, ForestFacts.FireOffsetZSlot) * 1000;
            int r = maxRadiusCells, w = 2 * r + 1;
            var dist = new Dictionary<int, double>();
            var done = new HashSet<int>();
            var burnedCells = new List<int>(cells);
            var pq = new PriorityQueue<int, double>();
            int Idx(int i, int j) => (j - iz + r) * w + (i - ix + r);
            dist[Idx(ix, iz)] = 0; pq.Enqueue(Idx(ix, iz), 0);
            double reached = 0;
            while (pq.Count > 0 && burnedCells.Count < cells)
            {
                pq.TryDequeue(out int c, out double d);
                if (done.Contains(c) || d > dist[c]) continue;
                done.Add(c);
                burnedCells.Add(c);
                reached = d;
                int ci = c % w - r + ix, cj = c / w - r + iz;
                var here = FuelOf(ci, cj);
                foreach (var (di, dj) in Steps)
                    {
                        int ni = ci + di, nj = cj + dj;
                        if (Math.Abs(ni - ix) > r || Math.Abs(nj - iz) > r) continue;
                        int b = Idx(ni, nj);
                        if (done.Contains(b)) continue;
                        var fb = FuelOf(ni, nj);
                        if (fb.Spread < 0.03 || Blocked(ci, cj, di, dj)) continue;
                        double len = Math.Sqrt(di * di + dj * dj);
                        // the rate in this direction from the ellipse's rear focus: 1 downwind, (1 - e) / (1 + e) against it
                        double cosw = (di * wx + dj * wz) / len;
                        double rate = (1 - e) / (1 - e * cosw);
                        double slope = (fb.Elevation - here.Elevation) / (len * cellMetres);
                        double patch = Patch(ni + ox, nj + oz);
                        double cost = len / (fb.Spread * rate) * Math.Clamp(Math.Exp(-6 * slope), 0.4, 2.5)
                            * Math.Pow(PatchFactor, patch - 0.5) * Math.Exp(0.4 * (StableHash.Unit(seed, ix, ni, iz, nj + ForestFacts.FireStepJitterSalt) - 0.5));
                        double nd = d + cost;
                        if (!dist.TryGetValue(b, out double old) || nd < old) { dist[b] = nd; pq.Enqueue(b, nd); }
                    }
            }
            // the margin of each cell's arrival against the fire's last (cells: the arrival's cost over the mean cost of a
            // cell out from the start), inside the burn and just beyond its front
            double perCell = reached / Math.Max(1, Math.Sqrt(burnedCells.Count / Math.PI));
            if (!(perCell > 0)) perCell = 1;
            void Record(int c, double margin, bool burned)
            {
                int ci = c % w - r + ix, cj = c / w - r + iz;
                if (ci < x0 || ci >= x0 + TileCells || cj < z0 || cj >= z0 + TileCells) return;
                int k = (cj - z0) * TileCells + (ci - x0);
                bool had = t.Id[k] != 0, hadBurn = had && t.Margin[k] >= 0;
                // a burn over an edge; between burns, or between edges, the youngest
                if (had && (hadBurn && !burned || hadBurn == burned && !(age < t.Age[k]))) return;
                t.Age[k] = age;
                t.Id[k] = id;
                t.Margin[k] = (float)Math.Clamp(margin, burned ? 0 : OutsideMargin, 3);
                t.Crown[k] = crownFire;
            }
            foreach (int c in burnedCells) Record(c, (reached - dist[c]) / perCell, true);
            foreach (var kv in dist)
                if (!done.Contains(kv.Key)) Record(kv.Key, (reached - kv.Value) / perCell, false);
        }

        /// <summary>Patchiness 0..1 of fuel (cell coordinates): three octaves of value noise about <see cref="PatchMetres"/> across.</summary>
        double Patch(double x, double z)
        {
            double s = PatchMetres / cellMetres;
            double v = ForestFacts.FireFuelWeight * StableHash.Noise(x / s, z / s, seed, ForestFacts.FireFuelSalt)
                + ForestFacts.FireMediumFuelWeight * StableHash.Noise(x / (s / ForestFacts.FireMediumFuelScale), z / (s / ForestFacts.FireMediumFuelScale), seed, ForestFacts.FireMediumFuelSalt)
                + ForestFacts.FireFineFuelWeight * StableHash.Noise(x / (s / ForestFacts.FireFineFuelScale), z / (s / ForestFacts.FireFineFuelScale), seed, ForestFacts.FireFineFuelSalt);
            // value noise sums gather around 0.5: stretch to about the spread of the uniform
            return Math.Clamp(0.5 + (v - 0.5) * ForestFacts.FireFuelPatchStretch, 0, 1);
        }
    }
}
