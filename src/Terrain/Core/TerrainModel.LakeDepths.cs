using System;
using System.Collections.Concurrent;

namespace EarthMap.Core
{
    // TerrainModel, part: lake rules 1's lake beds (decision 0100, EA-0184).
    public sealed partial class TerrainModel
    {
        /// <summary>Lake rules 1: each lake's real depth (lake-depths-1.bin, made for this world's lake outlines), or null.</summary>
        public LakeDepthData LakeDepths;

        /// <summary>Lake rules 1: the lowest block a lake's bed reaches, the deepest sea floor's (VerticalScale.Trench), so Baikal's
        /// 1,642 m stay well above the world's rock floor; below sea level the vertical scale is the sea's (logarithmic).</summary>
        int LakeFloorY => Math.Max(2, (int)Math.Ceiling(Vertical.Y(-VerticalScale.Trench)) + 1);

        /// <summary>
        /// Lake rules 1: the shape of a lake's bed. Its depth at a distance d from the shore is Dmax (1 - e^(-d/L)), with L half
        /// the lake's size (its area over its shore's length: about its half width) and Dmax its floor: steep from the shore,
        /// a broad floor in the middle. LakeDepths gives the floor that makes the lake's own mean depth over its own distances
        /// to the shore; a lake it doesn't list takes a mean by its area over this, the curve's mean across a lake as wide
        /// as its size.
        /// </summary>
        public const double LakeShapeMean = 0.5677;
        /// <summary>Lake rules 2: the steepest a lake's bed falls from its shore (blocks per block; LakeBedTop), as a river's
        /// bed rises to the coast (OutlineRiverSlope).</summary>
        public const double LakeShoreSlope = OutlineRiverSlope;
        /// <summary>
        /// Lake rules 1 (decision 0100): the depth (m) of an outline lake's bed at a column, from the lake's floor (LakeDepths,
        /// else by its area) and the column's distance to the shore (<see cref="ShoreDistance"/>), steep from the shore and
        /// flat in the middle. Where ETOPO 2022 holds the lake's bed (Baikal, the Great Lakes) its bathymetry on the 2′ grid
        /// (<paramref name="gridDepth"/>, the whole of it) is the bed: the curve only steepens it from the shore, as the grid's
        /// slope did before lake rules 1, and never takes it deeper than the grid.
        /// </summary>
        double LakeDepthAt(double x, double z, in LakeOutlineLayer.Hit lk, double gridDepth, out double distBlocks, out double outflow)
        {
            double mpb = MetresPerBlock;
            var (floor, size, bathymetry, q) = LakeShape(in lk);
            outflow = q;
            double l = Math.Max(size / 2, mpb);
            distBlocks = ShoreDistance(x, z, in lk);
            double depth = floor * (1 - Math.Exp(-distBlocks * mpb / l));
            if (bathymetry && gridDepth > 0)
            {
                double room = Math.Max(1e-3, 1 - lk.Dist / LakeOutlines.Reach);
                depth = Math.Min(gridDepth, Math.Max(depth, OutlineGridSlope * lk.Dist * mpb / room));
            }
            return depth;
        }

        /// <summary>
        /// Lake rules 2 (EA-0228, decision 0111): the top of a lake's bed lying <paramref name="depthMetres"/> below its water,
        /// as deep in blocks as a sea of that depth: VerticalScale's sea curve (D ln(1 + depth/D0)) below the lake's water top,
        /// the same at every scale, so a lake looks as deep as the sea beside a coast and as the rivers (whose channels are 4 to
        /// 9 blocks at every scale) running in. Lake rules 1 took the land's scale from the lake's level, about a tenth of a
        /// block per metre at 1:10 and 1:100 and a twenty-second at 1:25: Lago di Garlate (17 m) a block deep at 1:25 under
        /// a river 5 blocks deep. The sea's curve is steep in shallow water (about a third of a block per metre), so from the
        /// shore (<paramref name="shoreBlocks"/> away) the bed falls no faster than LakeShoreSlope blocks per block, as a river's
        /// bed rises to the sea's coast (OutlineRiverSlope); before, a deep lake at 1:25 fell several blocks per block from its
        /// shore. At least a block of water; never below the deepest sea floor's block + 1 (LakeFloorY).
        /// </summary>
        int LakeBedTop(int lakeTop, double depthMetres, double shoreBlocks, double riverBlocks)
        {
            double blocks = depthMetres > 0 ? Vertical.SeaLevel - 1 - Vertical.Y(-depthMetres) : 0;
            // (and deeper than the river that carries the lake's water, the author: "we should make lakes deeper than rivers
            // into them"; LakeRiverBlocks, PieceRiverBlocks)
            blocks = Math.Max(blocks, riverBlocks);
            blocks = Math.Min(blocks, 1 + LakeShoreSlope * Math.Max(0, shoreBlocks - 0.5));
            // (as the sea's: its water top SeaLevel - 1, its bed floor(Y), so a depth of x blocks has ceil(x) of water)
            int top = (int)Math.Floor(lakeTop - blocks);
            return Math.Min(Math.Max(top, LakeFloorY), lakeTop - 1);
        }

        /// <summary>
        /// Lake rules 2 (decision 0111): how deep (blocks) a lake with this outflow (m³/s, lake-depths-2.bin: the largest
        /// HydroLAKES Dis_avg on it, at least what any one river brings it) is at least: a block deeper than the channel of a
        /// river of that flow in this world (RiverNetwork.Depth: 4 to 9 blocks, more with wider rivers), so the rivers run
        /// into the lake rather than across its bed (the author, 24 November 2026: "we should make lakes deeper than rivers
        /// into them"). 0 for a lake without an outflow this world draws as a river or stream.
        /// </summary>
        double LakeRiverBlocks(double outflow)
        {
            if (Rivers == null || !(outflow > 0)) return 0;
            if (outflow < (Rivers.StreamMode == "none" ? Rivers.MinQ : Rivers.StreamMinQ)) return 0;
            return Rivers.Depth(outflow) + LakeBelowRiver;
        }

        /// <summary>Lake rules 2: how much deeper (blocks) than a river's channel a lake it runs into is (LakeRiverBlocks,
        /// PieceRiverBlocks, LakeTrough).</summary>
        public const double LakeBelowRiver = 1;

        /// <summary>
        /// Lake rules 2 (decision 0111): how deep (blocks) the deepest course at its level running through this piece of the
        /// water mask's lakes (lk's tile and lake) makes it: a block below the course's channel (LakeBelowRiver), 0 without one.
        /// For a lake the depth file gives no outflow, or a smaller one than its river: Lago di Garlate, which HydroLAKES draws
        /// as part of Como, and the small lakes on rivers it doesn't list. Searched once per piece over its outline's box every
        /// PieceRiverStep blocks (each course is found within its own reach, wider than that), for pieces up to
        /// PieceRiverMaxKm2 (a larger lake the file lists, with its outflow); cached, and the same in any order of generation.
        /// </summary>
        double PieceRiverBlocks(in LakeOutlineLayer.Hit lk)
        {
            if (Rivers == null || LakeOutlines == null || lk.Owner != LakeOutlines || lk.TileKey1 <= 0) return 0;
            int tile = lk.TileKey1 - 1, lake = lk.LakeIndex;
            long key = ((long)tile << 32) | (uint)lake;
            if (pieceRiver.TryGetValue(key, out float known)) return known;
            double result = 0, mpb = MetresPerBlock;
            var box = lake >= 0 && LakeArea(lk) * mpb * mpb <= PieceRiverMaxKm2 * 1e6 ? PieceBox(tile, lake) : null;
            if (box != null)
            {
                int top = WaterTopY(lk.Level);
                for (double x = box[0]; x <= box[2]; x += PieceRiverStep)
                    for (double z = box[1]; z <= box[3]; z += PieceRiverStep)
                    {
                        if (!Rivers.Nearest(x, z, out var hit) || !CourseLake(in hit, out var at)) continue;
                        if (at.Owner != LakeOutlines || at.TileKey1 != lk.TileKey1 || at.LakeIndex != lake) continue;
                        result = Math.Max(result, ChannelDepthExact(in hit, 0) + top - hit.WaterTop + LakeBelowRiver);
                    }
            }
            if (pieceRiver.Count > 1_000_000) pieceRiver.Clear();
            pieceRiver[key] = (float)result;
            return result;
        }

        /// <summary>PieceRiverBlocks: its sample spacing (blocks) and the largest piece it searches (km²).</summary>
        public const double PieceRiverStep = 6, PieceRiverMaxKm2 = 50;
        readonly ConcurrentDictionary<long, float> pieceRiver = new();

        /// <summary>A piece's outline box in world blocks (x0, z0, x1, z1), from the lakes file's tile; null for none.</summary>
        double[] PieceBox(int tile, int lake)
        {
            var d = LakeOutlines.Data;
            d.Decode(tile, out _, out _, out int[] ringLake, out int[] ringLength, out int[] vx, out int[] vy);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, v = 0;
            for (int r = 0; r < ringLake.Length; v += ringLength[r], r++)
            {
                if (ringLake[r] != lake) continue;
                for (int k = v; k < v + ringLength[r]; k++)
                {
                    minX = Math.Min(minX, vx[k]); maxX = Math.Max(maxX, vx[k]);
                    minY = Math.Min(minY, vy[k]); maxY = Math.Max(maxY, vy[k]);
                }
            }
            if (minX > maxX) return null;
            int row = tile / d.TilesX, col = tile % d.TilesX;
            double lat0 = row * d.TileDeg - 90, lon0 = col * d.TileDeg - 180, u = d.Unit;
            Geometry.FromGeo(lat0 + minY / u, lon0 + minX / u, out double xa, out double za);
            Geometry.FromGeo(lat0 + maxY / u, lon0 + maxX / u, out double xb, out double zb);
            return new[] { Math.Min(xa, xb), Math.Min(za, zb), Math.Max(xa, xb), Math.Max(za, zb) };
        }

        /// <summary>
        /// Lake rules 2 (EA-0228, decision 0111): a lake a course runs into at its level (within a block) lies below the
        /// river's channel (LakeBelowRiver; the author, 24 November 2026: "we should make lakes deeper than rivers into them").
        /// This holds also where the depth file gives the lake no outflow (LakeRiverBlocks), as for Lago di Garlate, which
        /// HydroLAKES draws as part of Como. Near the course the lake's bed lies a block below the channel's centre, out over
        /// the river's bank and valley width (a basin, not a groove along the course), rising to the lake's own shores at
        /// LakeShoreSlope, along the whole of the course in the lake (a lake the depth file lists already lies below the river
        /// that carries its water). Within the channel's half width the channel itself goes on a block deeper by its own
        /// profile where the shore slope holds the basin up, so where the river comes in it meets the lake without a wall;
        /// that eases away as the course's line goes in from the shore (<paramref name="inFromShore"/>, blocks: the lake
        /// outlines' distance at the line's nearest point, 0 where that point is on land), over the sea mouth's prolongation
        /// length (twice the half width + 40 blocks) or TroughEase blocks per block it adds, whichever is longer. Rounded
        /// through DepthNoise; never shallower than the lake's own bed. Lake rules 1 cut the channel at its full depth within
        /// its channel and bank width of the shore, and nothing beyond: a wall where a river runs into a lake shallower than
        /// its channel (the author, Garlate at 1:25).
        /// </summary>
        void LakeTrough(double x, double z, ref Column c, in RiverNetwork.Hit hit, double inFromShore)
        {
            double hw = Math.Max(hit.HalfWidth, 0.5), own = c.WaterTop - c.Top;
            // (depths below the lake's water top; the course's water may be a block off the lake's)
            double off = c.WaterTop - hit.WaterTop;
            double target = ChannelDepthExact(in hit, 0) + off + LakeBelowRiver;
            if (target <= own) return;
            double w = 1 - Geo.SmoothStep(inFromShore / Math.Max(2 * hw + 40, TroughEase * (target - own)));
            double spread = Math.Max(1, hit.BankWidth + hit.ValleyWidth);
            double basin = target * (1 - Geo.SmoothStep((hit.Dist - hw) / spread));
            basin = Math.Min(basin, 1 + LakeShoreSlope * Math.Max(0, ColumnShore(in c) - 0.5));
            double channel = hit.Dist <= hw ? (ChannelDepthExact(in hit, hit.Dist / hw) + off + LakeBelowRiver) * w : 0;
            double extra = Math.Max(basin, channel) - own;
            if (extra <= 0) return;
            int top = (int)Math.Round(c.Top - extra - DepthNoise(x, z) * Math.Min(1, extra));
            if (top < c.Top) c.Top = Math.Max(top, LakeFloorY);
        }

        /// <summary>Lake rules 2: a lake column's distance (blocks) from its lake's shore, up to the outlines' reach: a lake of
        /// 1318 where there is one (WorksAt), else the water mask's (LakeTrough).</summary>
        double ColumnShore(in Column c)
        {
            var wk = WorksAt(c.Lat, c.Lon);
            if (Works1318Data.IsLake(wk)) return wk.LakeOf1318.Dist;
            if (LakeOutlines == null) return 0;
            var lk = LakeOutlines.At(c.Lat, c.Lon);
            return lk.Inside ? lk.Dist : 0;
        }

        /// <summary>Lake rules 1: a lake's floor depth (m), its size (m: area over shore length) and whether ETOPO holds its bed:
        /// LakeDepths' where it lists the lake, else HydroLAKES' median depth for its area (over LakeShapeMean) and a compact
        /// lake's size.</summary>
        (double Floor, double Size, bool Bathymetry, double Outflow) LakeShape(in LakeOutlineLayer.Hit lk)
        {
            if (LakeDepths != null && lk.TileKey1 > 0 && lk.Owner == LakeOutlines && LakeDepths.TryGet(lk.TileKey1 - 1, lk.LakeIndex, out var known))
                return (known.FloorMetres, known.SizeMetres, known.Bathymetry, known.OutflowM3s);
            // (a compact lake's area over its shore's length is a quarter of its diameter: 0.28 √A)
            double mpb = MetresPerBlock, areaM2 = LakeArea(lk) * mpb * mpb, km2 = areaM2 / 1e6;
            double mean = LakeDepthData.MeanDepthForArea(km2);
            return (mean / LakeShapeMean, 0.28 * Math.Sqrt(Math.Max(areaM2, 1)), false, 0);
        }

        /// <summary>
        /// Lake rules 1: a column's distance (blocks) to its lake's shore. Within the outlines' reach their own distance; beyond
        /// it, where the outlines stop measuring, traced: on a lattice of points a reach apart, each the shortest of 16 rays
        /// stepping out by the outlines' distance (never past the shore), up to 5 times its own lake's L (the depth no longer
        /// changes past it), cached per world; the column takes its four lattice points' blend, at least the reach. Each
        /// lattice point's value depends on its own place alone, so a world generates the same bed in any order.
        /// </summary>
        double ShoreDistance(double x, double z, in LakeOutlineLayer.Hit lk)
        {
            double reach = LakeOutlines.Reach;
            if (lk.Dist < reach - 0.5) return lk.Dist;
            double s = reach;
            double fx = x / s, fz = z / s;
            long ix = (long)Math.Floor(fx), iz = (long)Math.Floor(fz);
            double tx = fx - ix, tz = fz - iz;
            Func<long, long, double, float> at = Rules.LakeSeaDepths ? LatticeShoreBounded : LatticeShore;
            double d00 = at(ix, iz, s), d10 = at(ix + 1, iz, s);
            double d01 = at(ix, iz + 1, s), d11 = at(ix + 1, iz + 1, s);
            double d = (d00 * (1 - tx) + d10 * tx) * (1 - tz) + (d01 * (1 - tx) + d11 * tx) * tz;
            return Math.Max(reach, d);
        }

        readonly ConcurrentDictionary<(long, long), float> shoreLattice = new(), shoreBounded = new();
        static readonly double[] RayX = Rays(true, 16), RayZ = Rays(false, 16), RayX2 = Rays(true, LakeShoreRays2), RayZ2 = Rays(false, LakeShoreRays2);
        static double[] Rays(bool x, int n)
        {
            var r = new double[n];
            for (int k = 0; k < n; k++) r[k] = x ? Math.Cos(k * 2 * Math.PI / n) : Math.Sin(k * 2 * Math.PI / n);
            return r;
        }

        /// <summary>Lake rules 2: how many rays LatticeShore traces (16 before; a small island between two rays was missed, and
        /// the distance beyond the outlines' reach jumped where it met theirs).</summary>
        public const int LakeShoreRays2 = 64;

        /// <summary>
        /// Lake rules 2: LatticeShore bounded by its eight neighbours' (each at most its own value plus the distance between:
        /// the shore is no further from a point than from a neighbour plus the way there, and a neighbour outside the lake has
        /// 0). Rays that missed an island are corrected by a neighbour whose rays found it, so the blend beyond the outlines'
        /// reach meets their own distance without a jump: before, Great Slave's East Arm at 1:100 had steps of 3 to 5 blocks
        /// in its bed there, which the shore slope (LakeBedTop) made worse than lake rules 1's. Each value still depends on
        /// its own place alone (and its neighbours' places), so the bed is the same in any order of generation.
        /// </summary>
        float LatticeShoreBounded(long ix, long iz, double s)
        {
            if (shoreBounded.TryGetValue((ix, iz), out float v)) return v;
            double best = LatticeShore(ix, iz, s);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if ((dx != 0 || dz != 0) && best > 0)
                        best = Math.Min(best, LatticeShore(ix + dx, iz + dz, s) + s * Math.Sqrt(dx * dx + dz * dz));
            if (shoreBounded.Count > 4_000_000) shoreBounded.Clear();
            shoreBounded[(ix, iz)] = (float)best;
            return (float)best;
        }

        /// <summary>The distance (blocks) from lattice point (ix, iz) to its lake's shore, at most 5 times its lake's L and at
        /// least twice the reach (0 outside every lake).</summary>
        float LatticeShore(long ix, long iz, double s)
        {
            if (shoreLattice.TryGetValue((ix, iz), out float v)) return v;
            double px = ix * s, pz = iz * s;
            var g = Geometry.ToGeo(px, pz);
            float result = 0;
            if (!g.InGutter)
            {
                var h0 = LakeOutlines.At(g.Lat, g.Lon);
                if (h0.Inside)
                {
                    double mpb = MetresPerBlock;
                    double best = Math.Max(5 * Math.Max(LakeShape(in h0).Size / 2, mpb) / mpb, 2 * LakeOutlines.Reach);
                    var rx = Rules.LakeSeaDepths ? RayX2 : RayX;
                    var rz = Rules.LakeSeaDepths ? RayZ2 : RayZ;
                    for (int k = 0; k < rx.Length && best > h0.Dist; k++)
                    {
                        double t = 0;
                        for (int step = 0; step < 4096 && t < best; step++)
                        {
                            var q = Geometry.ToGeo(px + rx[k] * t, pz + rz[k] * t);
                            if (q.InGutter) break;
                            var h = LakeOutlines.At(q.Lat, q.Lon);
                            if (!h.Inside || Math.Abs(h.Level - h0.Level) > 0.05) break;
                            if (h.Dist < 1) { t += h.Dist; break; }
                            t += h.Dist;
                        }
                        best = Math.Min(best, t);
                    }
                    // (lake rules 2: a lattice point within the outlines' reach takes their exact distance, which the rays
                    // overshoot where a small island lies between them; so the blend meets the outlines' own distance at the
                    // reach without a jump, which the shore slope (LakeBedTop) turned into steps of 3 to 5 blocks round the
                    // islands of Great Slave's East Arm at 1:100)
                    if (Rules.LakeSeaDepths && h0.Dist < LakeOutlines.Reach - 0.5) best = Math.Min(best, h0.Dist);
                    result = (float)best;
                }
            }
            if (shoreLattice.Count > 4_000_000) shoreLattice.Clear();
            shoreLattice[(ix, iz)] = result;
            return result;
        }
    }
}
