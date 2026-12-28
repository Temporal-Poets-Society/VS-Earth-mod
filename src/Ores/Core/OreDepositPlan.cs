using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>A world's Earth geometry and ground depth curve for ore planning.</summary>
    public sealed class OreScale
    {
        const double MinimumLongitudeCosine = .02;
        public const double MetresPerDegree = 111320;
        /// <summary>Background calibration is frozen at 100 metres per block.</summary>
        public const double ReferenceMetresPerBlock = 100;
        public readonly EarthGeometry Geometry;
        public readonly DepthCurve Curve;
        /// <summary>Metres per block north-south.</summary>
        public double Hz => MetresPerDegree / Geometry.BlocksPerDegreeZ;
        /// <summary>Metres per block east-west at a latitude (the cylinder stretches the Earth east-west away from the Equator).</summary>
        public double HxAt(double lat) => MetresPerDegree * Math.Max(MinimumLongitudeCosine, Math.Cos(lat * Math.PI / 180)) / Geometry.BlocksPerDegreeX;
        public OreScale(EarthGeometry geometry, DepthCurve curve)
        {
            Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry)); Curve = curve;
        }
        public OreScale(double ringStart, double ringLength, double gutter, double equatorZ, double blocksPerDegreeZ, double seamLon0, DepthCurve curve)
            : this(new EarthGeometry { RingStart = ringStart, RingLength = ringLength, Wraps = true, Gutter = gutter, EquatorZ = equatorZ, BlocksPerDegreeZ = blocksPerDegreeZ, SeamLon0 = seamLon0 }, curve) { }
        public double ZOf(double lat) { Geometry.FromGeo(lat, 0, out _, out double z); return z; }
        public double XOf(double lon) { Geometry.FromGeo(0, lon, out double x, out _); return x; }
    }

    /// <summary>Whether any sedimentary bed in a basin is allowed, and the body's layer-class mask (0 selects the ore-code table).</summary>
    public readonly struct OreWhere
    {
        public readonly bool Basin;
        public readonly int Classes;
        public OreWhere(bool basin, int classes) { Basin = basin; Classes = classes; }
        public override string ToString()
        {
            int k = Classes;
            return (Basin ? "basin " : "") + (k == 0 ? "code table" : string.Join("/",
                Enumerable.Range(1, OreLayers.ClassNames.Length - 1).Where(c => (k & 1 << c) != 0).Select(c => OreLayers.ClassNames[c])));
        }
    }

    /// <summary>A column for catalogue placement; depths are blocks below its top (0 is the top block).</summary>
    public interface IOreColumn
    {
        int Top { get; }
        /// <summary>Nothing at or below this y (the rock floor, at least 1).</summary>
        int Floor { get; }
        /// <summary>Whether the ore's host and depth are allowed by the selected layers.</summary>
        bool Allows(OreDepositCatalog.Ore ore, int depth, OreWhere where);
        /// <summary>Places the ore at a depth with a grade tier (0..3); false when nothing was placed.</summary>
        bool Place(OreDepositCatalog.Ore ore, int depth, int tier, double roll, OreWhere where);
    }

    /// <summary>Plans catalogue bodies and areas at world scale, deterministically across chunk borders.</summary>
    public sealed class OreDepositPlan
    {
        const double BodyPlanRulesOrdinaryGrowthCap = 1.9;
        const int BodyPlanRulesSemiAxisMetresPerKm = 500;
        const double BodyPlanRulesVeinSheetFill = .6;
        const int BodyPlanRulesMaximumSheets = 12;
        const double BodyPlanRulesMinimumFill = 1e-6;
        const double BodyPlanRulesSteepLensSine = .7;
        const double BodyPlanRulesMinimumLensCosine = .2;
        const double BodyPlanRulesMinimumLensSine = .05;
        const double BodyPlanRulesLensThicknessFactor = 1.5;
        const double BodyPlanRulesEnvelopeSlack = 1.0001, BodyPlanRulesMinimumGrowthStep = 1.0001;
        const double BodyPlanRulesGrowthSlack = 1.03;
        const double BodyPlanRulesLayeredGrowthStepCap = 1.3;
        const int BodyPlanRulesGrowthTargetFloor = 8;
        const int BodyPlanRulesOrdinaryGrowthRounds = 4;
        const int BodyPlanRulesLayeredGrowthRounds = 12;
        const int BodyPlanRulesReachMargin = 2;
        const int BodyPlanRulesFullFill = 1;
        const int BodyPlanRulesCompactTargetThreshold = 1;
        const int BlanketMinimumDepth = 1;
        const int PlacementMinimumWindow = 8;
        const int BlanketBaseDepthMultiplier = 2;
        const int AreaWindowDivisor = 2;
        const int BallTieBreakSeed = 7;
        const int BallTieBreakSalt = 1;
        const double BallTieBreakWeight = .01;
        const int OreSaltsChoice = 11;
        const int OreSaltsGradeFirst = 12;
        const int OreSaltsGradeSecond = 13;
        const int OreSaltsPlacement = 14;
        const int OreSaltsZone = 15;
        const int OreSaltsCompactCount = 0x51ab;
        const int OreSaltsBlanketCount = 0x2b1;
        const int OreSaltsAreaCount = 0x3c1;
        const int OreSaltsAreaBedStride = 31;
        const int OreSaltsBlanketCountDomain = 3;
        const int OreSaltsBlanketChoiceDomain = 5;
        const int AreaPatchMetres = 3000;
        const int AreaPatchMinimumBlocks = 8;
        public readonly OreDepositCatalog Catalog;
        public readonly OreScale Scale;
        public readonly long Seed;
        /// <summary>The world's deposit rate (globalDepositSpawnRate) times any setting: multiplies every body's volume.</summary>
        public readonly double Rate;
        public readonly Body[] Bodies;
        public readonly AreaPlan[] Areas;
        /// <summary>Log lines for bodies and areas omitted so placement cannot wrap or clip them at the ring seam.</summary>
        public readonly List<string> OffRing = new();
        const int Cell = 512;
        readonly Dictionary<long, int[]> index = new();

        /// <summary>Lognormal spread of the grade inside a body (sigma of ln grade).</summary>
        public const double GradeSpread = .5;

        /// <summary>Moves cover-only blankets whose catalogue point lacks suitable ground to the nearest column that has it.</summary>
        public sealed class ValleySearch
        {
            const int ValleyRules5RadiusKm = 30, ValleyRules5StepMetres = 200, ValleyRules5MaxGrowth = 4;
            /// <summary>Rules 6 (EA-0260, EA-0277): about the most columns one body asks in its footprint, its rings and each
            /// growth round of its envelope.</summary>
            public const int FootprintBudget = 2000, RingBudget = 8000, EnvelopeBudget = 8000;
            /// <summary>Counts a column's blocks of the given layer classes between two inclusive depths below its top.</summary>
            public Func<int, int, int, int, int, int> LayerBlocks;
            /// <summary>How far the body may move (real km).</summary>
            public double RadiusKm = ValleyRules5RadiusKm;
            /// <summary>Spacing of the sampled points (real m): the footprint's grid and the rings around it.</summary>
            public double StepMetres = ValleyRules5StepMetres;
            /// <summary>Maximum semi-axis multiplier for a movable blanket seeking enough suitable columns.</summary>
            public double MaxGrowth = ValleyRules5MaxGrowth;
        }
        readonly ValleySearch search;
        /// <summary>The world's ore rules (OreBackground.ValleyRules or Rules6).</summary>
        public readonly int Rules;
        bool R6 => Rules >= OreBackground.Rules6;
        public const int CoverClasses = 1 << (int)OreLayers.Class.Alluvial | 1 << (int)OreLayers.Class.Outwash | 1 << (int)OreLayers.Class.Peat
            | 1 << (int)OreLayers.Class.Laterite | 1 << (int)OreLayers.Class.Saprolite | 1 << (int)OreLayers.Class.Playa;
        /// <summary>Whether the valley search may move a body: a blanket whose own layers are all cover layers.</summary>
        public static bool Movable(Body b) => b.D.Shape == OreDepositCatalog.Shape.Blanket && b.Where.Classes != 0 && (b.Where.Classes & ~CoverClasses) == 0;
        /// <summary>Bodies with an envelope of at most this many columns get their fill from the exact block count.</summary>
        const int ExactColumns = 40000;

        public sealed class Body
        {
            public OreDepositCatalog.Deposit D;
            public int Index, Salt;
            public double X, Z, Hx, Hz;
            /// <summary>Semi-axes along and across strike (m), strike unit vector in world x/z, dip (rad), the lens's half thickness (m).</summary>
            public double A, B, Sx, Sz, Dip, HalfThick, TopM, BaseM, LensMid;
            /// <summary>Real ore volume over the real envelope volume (0..1).</summary>
            public double FillReal;
            /// <summary>Veins: one sheet every this many blocks across strike (1: the whole envelope).</summary>
            public int Sheets = 1;
            /// <summary>Expected blocks (real volume at the world's scale, times the rate).</summary>
            public double Target;
            public int MinX, MaxX, MinZ, MaxZ;
            public OreDepositCatalog.GradeBand Band;
            public int BaseTier;
            /// <summary>The body's layers (its own or its codes' table) and the dome's basin rule.</summary>
            public OreWhere Where;
            public double TopShare, BottomShare;
            public OreDepositCatalog.Ore[] Top, Mid, Bottom;
            volatile bool planned;
            /// <summary>Per-envelope-block chance after discretisation.</summary>
            public double Fill;
            public bool Compact;
            public int CompactX, CompactZ, CompactDepth;
            public long Placed;
            /// <summary>Distance moved by valley search in metres; 0 means not moved.</summary>
            public double MovedM;
            /// <summary>False when no suitable layer lies within the search radius.</summary>
            public bool LayerFound = true;
            /// <summary>Valley-search duration in milliseconds; 0 means it did not run.</summary>
            public double SearchMs;
            /// <summary>The catalogue place and box, never changed: what readers see of a body not planned yet (EA-0313).</summary>
            public HomePlace Home { get; internal set; }
            internal readonly object Gate = new();
            public bool Planned => planned;
            internal void Done() => planned = true;
            internal Body Copy() => (Body)MemberwiseClone();
            // Restores every field a failed valley search may change.
            internal void RestoreFrom(Body s)
            {
                X = s.X; Z = s.Z; A = s.A; B = s.B; Sheets = s.Sheets; Fill = s.Fill;
                MinX = s.MinX; MaxX = s.MaxX; MinZ = s.MinZ; MaxZ = s.MaxZ;
                Compact = s.Compact; CompactX = s.CompactX; CompactZ = s.CompactZ; CompactDepth = s.CompactDepth;
                MovedM = s.MovedM; LayerFound = s.LayerFound; SearchMs = s.SearchMs;
            }
            public override string ToString() => D.ToString();
        }

        public sealed class HomePlace
        {
            public readonly double X, Z;
            public readonly int MinX, MaxX, MinZ, MaxZ;
            internal HomePlace(double x, double z, int minX, int maxX, int minZ, int maxZ) { X = x; Z = z; MinX = minX; MaxX = maxX; MinZ = minZ; MaxZ = maxZ; }
        }

        public sealed class AreaPlan
        {
            public OreDepositCatalog.Area A;
            public int Index, Salt, MinX, MaxX, MinZ, MaxZ;
            /// <summary>Per ring: x (world blocks), lat; x unwrapped from the ring's first point.</summary>
            public double[][] Rings;
            public bool Basin;
            /// <summary>True when rings leave the usable span; the area is omitted.</summary>
            public bool OffRing;
            public int PatchCell;
            public long Placed;
            public double[] Threshold;
            public override string ToString() => A.ToString();
        }

        /// <summary>Rules 5's plan (OreBackground.ValleyRules): the bauxite plan and callers built before rules 6.</summary>
        public OreDepositPlan(OreDepositCatalog catalog, OreScale scale, long seed, double rate, ValleySearch search = null)
            : this(catalog, scale, seed, rate, search, OreBackground.ValleyRules) { }

        public OreDepositPlan(OreDepositCatalog catalog, OreScale scale, long seed, double rate, ValleySearch search, int rules)
        {
            Catalog = catalog; Scale = scale; Seed = seed; Rate = double.IsFinite(rate) && rate > 0 ? rate : 0; Rules = rules;
            this.search = search?.LayerBlocks != null && search.RadiusKm > 0 ? search : null;
            Bodies = new Body[catalog.Deposits.Count];
            var lists = new Dictionary<long, List<int>>();
            for (int i = 0; i < Bodies.Length; i++)
            {
                Bodies[i] = Plan(catalog.Deposits[i], i);
                var b = Bodies[i];
                // Do not index a body whose reach could cross the ring's usable span.
                bool movable = this.search != null && Movable(b);
                double moveX = movable ? this.search.RadiusKm * 1000 / b.Hx + Math.Max(0, this.search.MaxGrowth - BodyPlanRulesOrdinaryGrowthCap) * Reach(b) / b.Hx : 0;
                double moveZ = movable ? this.search.RadiusKm * 1000 / b.Hz + Math.Max(0, this.search.MaxGrowth - BodyPlanRulesOrdinaryGrowthCap) * Reach(b) / b.Hz : 0;
                double room = GrownReachX(b) + moveX;
                if (b.X - room < RingWest || b.X + room > RingEast) { OffRing.Add(b.D.ToString()); continue; }
                // Index room for growth, compact clusters and valley-search movement.
                double mx = Reach(b) / b.Hx * 2 + 20 + moveX, mz = Reach(b) / b.Hz * 2 + 20 + moveZ;
                int ix0 = (int)Math.Floor(b.X - mx), ix1 = (int)Math.Ceiling(b.X + mx), iz0 = (int)Math.Floor(b.Z - mz), iz1 = (int)Math.Ceiling(b.Z + mz);
                for (long cz = Floor(iz0, Cell); cz <= Floor(iz1, Cell); cz++)
                    for (long cx = Floor(ix0, Cell); cx <= Floor(ix1, Cell); cx++)
                    {
                        long key = cx << 32 ^ (uint)cz;
                        if (!lists.TryGetValue(key, out var l)) lists[key] = l = new List<int>();
                        l.Add(i);
                    }
            }
            foreach (var kv in lists) index[kv.Key] = kv.Value.ToArray();
            Areas = catalog.Areas.Select((a, i) => PlanArea(a, i)).ToArray();
            foreach (var a in Areas) if (a.OffRing) OffRing.Add("area " + a.A);
        }
        static long Floor(int v, int cell) => (long)Math.Floor((double)v / cell);
        // Usable x span excludes the gutter halves.
        double RingWest => Scale.Geometry.RingStart + Scale.Geometry.Gutter / 2;
        double RingEast => Scale.Geometry.RingStart + Scale.Geometry.RingLength - Scale.Geometry.Gutter / 2;
        // Maximum east/west reach in blocks after growth or compact-cluster placement.
        static double GrownReachX(Body b) => Math.Max(BodyPlanRulesOrdinaryGrowthCap * Reach(b) / b.Hx + 3, Math.Ceiling(Math.Cbrt(Math.Max(1, b.Target))) + 3);

        /// <summary>Overlapping bodies, planned when possible; startSearch false returns movable blankets unplanned at their catalogue positions.</summary>
        public IEnumerable<Body> BodiesNear(int x0, int z0, int x1, int z1, bool startSearch = true)
        {
            var seen = new HashSet<int>();
            for (long cz = Floor(z0, Cell); cz <= Floor(z1, Cell); cz++)
                for (long cx = Floor(x0, Cell); cx <= Floor(x1, Cell); cx++)
                    if (index.TryGetValue(cx << 32 ^ (uint)cz, out var list))
                        foreach (int i in list)
                        {
                            var b = Bodies[i];
                            if (!seen.Add(i)) continue;
                            bool unsearched = !startSearch && !b.Planned && Searches(b);
                            if (!unsearched && !TryEnsure(b)) continue;   // its final box
                            // a search on another thread may be moving the live box (EA-0313)
                            if (unsearched ? Outside(b.Home.MinX, b.Home.MaxX, b.Home.MinZ, b.Home.MaxZ) : Outside(b.MinX, b.MaxX, b.MinZ, b.MaxZ)) continue;
                            yield return b;
                        }
            bool Outside(int minX, int maxX, int minZ, int maxZ) => maxX < x0 || minX > x1 || maxZ < z0 || minZ > z1;
        }

        /// <summary>Whether this body is a movable blanket with valley search available.</summary>
        public bool Searches(Body b) => search != null && Movable(b);
        public IEnumerable<AreaPlan> AreasNear(int x0, int z0, int x1, int z1)
        {
            foreach (var a in Areas) if (!a.OffRing && !(a.MaxX < x0 || a.MinX > x1 || a.MaxZ < z0 || a.MinZ > z1)) yield return a;
        }


        Body Plan(OreDepositCatalog.Deposit d, int index)
        {
            var b = new Body { D = d, Index = index, Salt = RegionalOreCatalog.StableCode(d.Id) };
            b.X = Scale.XOf(d.Lon); b.Z = Scale.ZOf(d.Lat);
            b.Hx = Scale.HxAt(d.Lat); b.Hz = Scale.Hz;
            double th = d.StrikeDeg * Math.PI / 180;
            b.Sx = Math.Sin(th); b.Sz = -Math.Cos(th);   // north is -z
            b.TopM = d.TopM; b.BaseM = d.BaseM;
            b.A = d.LenKm * BodyPlanRulesSemiAxisMetresPerKm; b.B = d.WidKm * BodyPlanRulesSemiAxisMetresPerKm;
            b.Dip = d.DipDeg * Math.PI / 180;
            double volume = d.Mt * 1e6 / d.Density;
            double depth = b.BaseM - b.TopM;
            double envelope;
            if (d.Shape == OreDepositCatalog.Shape.Lens)
            {
                double sin = Math.Sin(b.Dip), cos = Math.Cos(b.Dip);
                double c = sin > BodyPlanRulesSteepLensSine ? depth / 2 / sin : Math.Max(b.B / Math.Max(BodyPlanRulesMinimumLensCosine, cos), depth / 2 / Math.Max(BodyPlanRulesMinimumLensSine, sin) * (sin > BodyPlanRulesMinimumLensSine ? 1 : 0));
                c = Math.Max(c, 1);
                b.B = c;   // lens: B is the down-dip half-extent
                b.HalfThick = BodyPlanRulesLensThicknessFactor * volume / (Math.PI * b.A * c) / 2;
                if (b.HalfThick > c) { double k = Math.Sqrt(b.HalfThick / c); b.A *= k; b.B *= k; b.HalfThick = c; }
                envelope = 4.0 / 3 * Math.PI * b.A * b.B * b.HalfThick;
                // the lens hangs from its top: its centre deep enough that no part of it reaches above topM (or the surface)
                double hv = Math.Sqrt(Math.Pow(b.B * Math.Sin(b.Dip), 2) + Math.Pow(b.HalfThick * Math.Cos(b.Dip), 2));
                b.LensMid = Math.Max((b.TopM + b.BaseM) / 2, b.TopM + hv);
            }
            else
            {
                envelope = Math.PI * b.A * b.B * depth;
                if (volume > envelope)
                {
                    double k = Math.Sqrt(volume / envelope * BodyPlanRulesEnvelopeSlack);
                    b.A *= k; b.B *= k; envelope = Math.PI * b.A * b.B * depth;
                }
            }
            b.FillReal = Math.Min(1, volume / envelope);
            if (d.Shape == OreDepositCatalog.Shape.Veins) b.Sheets = Math.Clamp((int)Math.Floor(BodyPlanRulesVeinSheetFill / Math.Max(BodyPlanRulesMinimumFill, b.FillReal)), 1, BodyPlanRulesMaximumSheets);
            b.Target = b.FillReal * EnvelopeVolume(b) * Rate;
            Bounds(b);
            b.Home = new HomePlace(b.X, b.Z, b.MinX, b.MaxX, b.MinZ, b.MaxZ);
            b.Band = Catalog.BandFor(d.Layer, d.Unit);
            b.Where = new OreWhere(d.Shape == OreDepositCatalog.Shape.Dome, d.Classes);
            foreach (var o in d.Ores) if (o.Metal != null) o.Band = Catalog.BandFor(o.Metal, null);
            b.BaseTier = OreDepositCatalog.Tier(b.Band, d.Grade);
            b.Top = d.Ores.Where(o => o.Zone > 0).ToArray(); b.Bottom = d.Ores.Where(o => o.Zone < 0).ToArray(); b.Mid = d.Ores.Where(o => o.Zone == 0).ToArray();
            b.TopShare = b.Top.Sum(o => o.Share); b.BottomShare = b.Bottom.Sum(o => o.Share);
            return b;
        }
        static double Reach(Body b) => OreBodyMeasure.Reach(b);
        /// <summary>The body's depth interval (m below the surface) at a horizontal offset (m, world x and z), false outside.</summary>
        public static bool ColumnMetres(Body b, double dx, double dz, out double top, out double bottom) => OreBodyMeasure.ColumnMetres(b, dx, dz, out top, out bottom);
        /// <summary>The body's block interval (block depths below the column's top, continuous) at a column.</summary>
        public bool ColumnBlocks(Body b, int x, int z, out double top, out double bottom)
        {
            top = bottom = 0;
            if (!ColumnMetres(b, (x + .5 - b.X) * b.Hx, (z + .5 - b.Z) * b.Hz, out double t, out double s)) return false;
            top = Scale.Curve.Blocks(t); bottom = Scale.Curve.Blocks(s);
            return bottom > top;
        }
        /// <summary>Veins: whether block depth d of column (x, z) lies on a sheet (steep sheets parallel to strike).</summary>
        public bool OnSheet(Body b, int x, int z, int d)
        {
            if (b.Sheets <= 1) return true;
            double w = ((x + .5 - b.X) * b.Hx * -b.Sz + (z + .5 - b.Z) * b.Hz * b.Sx) / Math.Max(1, Math.Min(b.Hx, b.Hz));
            double p = w - SheetLean(b, d);
            long k = (long)Math.Floor(p);
            return ((k % b.Sheets) + b.Sheets) % b.Sheets == 0;
        }
        /// <summary>Veins: how far (blocks across strike) a sheet has leant at block depth d.</summary>
        public double SheetLean(Body b, int d) => OreBodyMeasure.SheetLean(b, d, Scale.Curve, R6);
        double EnvelopeVolume(Body b) => R6 ? OreBodyMeasure.EnvelopeInFrame(b, Scale.Curve) : OreBodyMeasure.EnvelopeQuadrature(b, Scale.Curve);

        /// <summary>Plans a body, or returns false and restores it when valley search cannot read all heights on this thread.</summary>
        public bool TryEnsure(Body b)
        {
            if (b.Planned) return true;
            lock (b.Gate)
            {
                if (b.Planned) return true;
                bool searches = Searches(b);
                var before = searches ? b.Copy() : null;
                // A failed or interrupted search must leave the body unplanned for the next asker.
                try { return PlanLocked(b, searches, before); }
                catch
                {
                    if (searches) b.RestoreFrom(before);
                    throw;
                }
            }
        }

        bool PlanLocked(Body b, bool searches, Body before)
        {
            {
                int missed = FineElevation.MissedReads;
                bool layered = false;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (search != null && Movable(b))
                {
                    Relocate(b);
                    layered = b.LayerFound;
                }
                double grown = 1, cap = layered ? search.MaxGrowth : BodyPlanRulesOrdinaryGrowthCap;
                var asked = layered ? new Dictionary<long, int>() : null;
                for (int round = 0; ; round++)
                {
                    double envelope = layered ? LayeredEnvelope(b, asked) : Envelope(b);
                    // Fall back to the ordinary envelope when no suitable column is in reach.
                    if (layered && !(envelope > 0)) { layered = false; cap = BodyPlanRulesOrdinaryGrowthCap; envelope = Envelope(b); }
                    b.Fill = envelope > 0 ? b.Target / envelope : double.PositiveInfinity;
                    if (!(b.Fill > BodyPlanRulesFullFill) || b.Target < BodyPlanRulesGrowthTargetFloor || round >= (layered ? BodyPlanRulesLayeredGrowthRounds : BodyPlanRulesOrdinaryGrowthRounds)) break;
                    // the blocks of its envelope hold less than the body: fewer gaps between veins, or a wider body
                    if (b.Sheets > 1) b.Sheets = Math.Max(1, (int)Math.Floor(b.Sheets / b.Fill));
                    else
                    {
                        // Grow layered blankets gradually so a large step cannot overshoot into a distant floodplain.
                        double k = Math.Min(Math.Sqrt(b.Fill * BodyPlanRulesGrowthSlack), Math.Min(cap / grown, layered ? BodyPlanRulesLayeredGrowthStepCap : double.PositiveInfinity));
                        if (k <= BodyPlanRulesMinimumGrowthStep) break;
                        grown *= k; b.A *= k; b.B *= k;
                        Bounds(b);
                    }
                }
                if (search != null && Movable(b))
                    b.SearchMs = Math.Max(1e-3, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                // Keep an overfull layered blanket in its allowed columns instead of making a central cluster.
                if (b.Target < BodyPlanRulesCompactTargetThreshold || b.Fill > BodyPlanRulesFullFill && !layered)
                {
                    b.Compact = true;
                    b.CompactX = (int)Math.Floor(b.X); b.CompactZ = (int)Math.Floor(b.Z);
                    b.CompactDepth = (int)Math.Floor(Scale.Curve.Blocks((b.TopM + b.BaseM) / 2));
                    int reach = (int)Math.Ceiling(Math.Cbrt(Math.Max(1, b.Target))) + BodyPlanRulesReachMargin;
                    b.MinX = Math.Min(b.MinX, b.CompactX - reach); b.MaxX = Math.Max(b.MaxX, b.CompactX + reach);
                    b.MinZ = Math.Min(b.MinZ, b.CompactZ - reach); b.MaxZ = Math.Max(b.MaxZ, b.CompactZ + reach);
                }
                if (searches && FineElevation.MissedReads != missed) { b.RestoreFrom(before); return false; }
                b.Done();
                return true;
            }
        }
        // The blanket's depth window as PlaceBody snaps it: from max(1, floor(top)) over max(8, 2 x ceil(base)) more blocks.
        void Window(Body b, out int from, out int to)
        {
            from = Math.Max(BlanketMinimumDepth, (int)Math.Floor(Scale.Curve.Blocks(b.TopM)));
            int window = Math.Max(PlacementMinimumWindow, BlanketBaseDepthMultiplier * (int)Math.Ceiling(Scale.Curve.Blocks(b.BaseM)));
            // rules 5 ended the window there as an absolute depth (EA-0258)
            to = R6 ? from + window : window;
        }

        // Column by column: a coarse grid would miss narrow valleys; asked keeps each column's count across growth rounds.
        double LayeredEnvelope(Body b, Dictionary<long, int> asked)
        {
            Window(b, out int from, out int to);
            int Room(int x, int z) { long key = (long)x << 32 | (uint)z; if (!asked.TryGetValue(key, out int room)) asked[key] = room = search.LayerBlocks(x, z, b.Where.Classes, from, to); return room; }
            if (R6 && Math.PI * b.A * b.B / (b.Hx * b.Hz) > ValleySearch.EnvelopeBudget) return OreBodyMeasure.SampledLayeredEnvelope(b, Scale.Curve, ValleySearch.EnvelopeBudget, Room, CheckStop);
            double envelope = 0;
            for (int z = b.MinZ; z <= b.MaxZ; z++)
            {
                CheckStop();
                for (int x = b.MinX; x <= b.MaxX; x++)
                {
                    if (!ColumnBlocks(b, x, z, out double t, out double s)) continue;
                    long key = (long)x << 32 | (uint)z;
                    if (!asked.TryGetValue(key, out int room)) asked[key] = room = search.LayerBlocks(x, z, b.Where.Classes, from, to);
                    envelope += Math.Min(s - t, room);
                }
            }
            return envelope;
        }

        // Pool-thread prospecting searches must stop when their world closes; deposit-pass searches do not.
        [ThreadStatic] static Func<bool> stopSearch;

        /// <summary>Runs work with a callback that cancels valley searches by throwing OperationCanceledException.</summary>
        public static T WithStop<T>(Func<bool> stop, Func<T> work)
        {
            var was = stopSearch;
            stopSearch = stop;
            try { return work(); }
            finally { stopSearch = was; }
        }

        static void CheckStop()
        {
            if (stopSearch?.Invoke() == true) throw new OperationCanceledException("the world closed during an ore valley search");
        }

        /// <summary>Ore rules 5's valley search: keeps a cover blanket whose footprint has one of its layers, else moves it to the
        /// nearest sampled point within the radius that has one, else marks it LayerFound false.</summary>
        void Relocate(Body b)
        {
            Window(b, out int from, out int to);
            int classes = b.Where.Classes;
            bool Has(double dxM, double dzM) => search.LayerBlocks((int)Math.Floor(b.X + dxM / b.Hx), (int)Math.Floor(b.Z + dzM / b.Hz), classes, from, to) > 0;
            // the footprint: a grid along and across strike, at most the step apart (at least a block) and two points per semi-axis
            double block = Math.Min(b.Hx, b.Hz);
            double su = Math.Max(Math.Min(search.StepMetres, b.A / 2), block), sw = Math.Max(Math.Min(search.StepMetres, b.B / 2), block);
            if (R6)
            {
                // rules 6 (EA-0277): a wider grid where the footprint would take more than its budget
                double f = Math.Sqrt(Math.PI * b.A * b.B / (su * sw) / ValleySearch.FootprintBudget);
                if (f > 1) { su *= f; sw *= f; }
            }
            for (double u = -Math.Floor(b.A / su) * su; u <= b.A; u += su)
                for (double w = -Math.Floor(b.B / sw) * sw; w <= b.B; w += sw)
                {
                    if (u * u / (b.A * b.A) + w * w / (b.B * b.B) > 1) continue;
                    if (Has(u * b.Sx - w * b.Sz, u * b.Sz + w * b.Sx)) return;
                }
            // rings around the centre, from the footprint's minor axis outwards
            double step = Math.Max(search.StepMetres, block), max = search.RadiusKm * 1000;
            // rules 6 (EA-0277): rules 5's rings out to `fine`, then a step growing with the radius, the rings within the budget
            double fine = R6 ? OreBodyMeasure.FineRingRadius(step, max, ValleySearch.RingBudget) : max;
            double RingStep(double r) => R6 ? Math.Max(step, step * r / fine) : step;
            for (double r = Math.Max(step, Math.Floor(b.B / step) * step); r <= max; r += RingStep(r))
            {
                CheckStop();
                int n = Math.Max(8, (int)Math.Ceiling(2 * Math.PI * r / RingStep(r)));
                for (int k = 0; k < n; k++)
                {
                    double a = 2 * Math.PI * k / n, dx = r * Math.Sin(a), dz = -r * Math.Cos(a);
                    if (!Has(dx, dz)) continue;
                    b.X += dx / b.Hx; b.Z += dz / b.Hz;
                    b.MovedM = r;
                    Bounds(b);
                    return;
                }
            }
            b.LayerFound = false;
        }

        void Bounds(Body b)
        {
            double reachX = Reach(b) / b.Hx + BodyPlanRulesReachMargin, reachZ = Reach(b) / b.Hz + BodyPlanRulesReachMargin;
            b.MinX = (int)Math.Floor(b.X - reachX); b.MaxX = (int)Math.Ceiling(b.X + reachX);
            b.MinZ = (int)Math.Floor(b.Z - reachZ); b.MaxZ = (int)Math.Ceiling(b.Z + reachZ);
        }
        /// <summary>The envelope's blocks (veins: on their sheets), exact for small bodies, else from the quadrature.</summary>
        double Envelope(Body b)
        {
            long columns = (long)(b.MaxX - b.MinX + 1) * (b.MaxZ - b.MinZ + 1);
            if (columns > ExactColumns) return EnvelopeVolume(b) / b.Sheets;
            double envelope = 0;
            for (int z = b.MinZ; z <= b.MaxZ; z++)
                for (int x = b.MinX; x <= b.MaxX; x++)
                {
                    if (!ColumnBlocks(b, x, z, out double t, out double s)) continue;
                    if (b.Sheets <= 1) { envelope += s - t; continue; }
                    for (int d = (int)Math.Floor(t); d < s; d++) if (OnSheet(b, x, z, d)) envelope += Math.Min(s, d + 1) - Math.Max(t, d);
                }
            return envelope;
        }

        const int BallRadius = 14, BallSide = 2 * BallRadius + 1;
        // Compact-cluster offsets are nearest-first, with a fixed hash tie-break.
        static readonly (int X, int Y, int Z)[] Ball = BuildBall(BallRadius);
        static (int, int, int)[] BuildBall(int r)
        {
            var list = new List<(int, int, int, double)>();
            for (int y = -r; y <= r; y++) for (int z = -r; z <= r; z++) for (int x = -r; x <= r; x++)
                    list.Add((x, y, z, x * x + z * z + y * y * 1.0 + StableHash.Unit(BallTieBreakSeed, x, y, z, BallTieBreakSalt) * BallTieBreakWeight));
            return list.OrderBy(t => t.Item4).Select(t => (t.Item1, t.Item2, t.Item3)).ToArray();
        }
        /// <summary>The ball's indices by column (x and z offset), ascending: a column walks only its own blocks, in the ball's order.</summary>
        static readonly int[][] BallColumns = BuildBallColumns();
        static int[][] BuildBallColumns()
        {
            var lists = new List<int>[BallSide * BallSide];
            for (int i = 0; i < Ball.Length; i++) (lists[(Ball[i].X + BallRadius) * BallSide + Ball[i].Z + BallRadius] ??= new List<int>()).Add(i);
            return lists.Select(l => l?.ToArray() ?? Array.Empty<int>()).ToArray();
        }
        /// <summary>Blocks of a compact cluster: its expected size, rounded up or down by chance (the expected value kept).</summary>
        public int CompactCount(Body b)
        {
            double t = b.Target;
            int n = (int)Math.Floor(t);
            if (StableHash.Unit(Seed, b.CompactX, 1, b.CompactZ, b.Salt ^ OreSaltsCompactCount) < t - n) n++;
            return Math.Min(n, Ball.Length);
        }

        double Roll(int x, int y, int z, int salt) => StableHash.Unit(Seed, x, y, z, salt);

        OreDepositCatalog.Ore Choose(Body b, double u, double r)
        {
            OreDepositCatalog.Ore[] set = u < b.TopShare && b.Top.Length > 0 ? b.Top : u > 1 - b.BottomShare && b.Bottom.Length > 0 ? b.Bottom : b.Mid;
            if (set.Length == 0) set = b.Top.Length > 0 ? b.Top : b.Bottom;
            if (set.Length == 1) return set[0];
            double total = 0; foreach (var o in set) total += o.Share;
            double acc = 0; r *= total;
            foreach (var o in set) { acc += o.Share; if (r < acc) return o; }
            return set[^1];
        }
        // Use the ore's own metal grade when available, with mean-preserving lognormal spread.
        int BlockTier(Body b, OreDepositCatalog.Ore ore, double r1, double r2)
        {
            bool own = ore.Band != null;
            var band = own ? ore.Band : b.Band;
            double grade = own ? ore.Grade : b.D.Grade;
            if (band == null || !double.IsFinite(grade)) return own ? 1 : b.BaseTier;
            double n = Math.Sqrt(-2 * Math.Log(Math.Max(1e-12, r1))) * Math.Cos(2 * Math.PI * r2);
            return OreDepositCatalog.Tier(band, grade * Math.Exp(GradeSpread * n - GradeSpread * GradeSpread / 2));
        }

        /// <summary>Returns blocks placed, or expected blocks when place is false, optionally for one ore code.</summary>
        public double PlaceBody(Body b, int x, int z, IOreColumn col, bool place = true, string only = null)
        {
            TryEnsure(b);
            if (x < b.MinX || x > b.MaxX || z < b.MinZ || z > b.MaxZ) return 0;
            double count = 0;
            int top = col.Top, floor = Math.Max(1, col.Floor);
            if (b.Compact)
            {
                int n = place ? CompactCount(b) : 0;
                double each = 1;
                if (!place)
                {
                    // expected: every block of the rounded-up cluster weighted by its chance
                    n = Math.Min(Ball.Length, (int)Math.Ceiling(b.Target));
                    each = n > 0 ? b.Target / n : 0;
                }
                if (n == 0) return 0;
                int radius = Math.Max(1, (int)Math.Ceiling(Math.Cbrt(n * 3 / (4 * Math.PI))));
                int ox = x - b.CompactX, oz = z - b.CompactZ;
                if (ox < -BallRadius || ox > BallRadius || oz < -BallRadius || oz > BallRadius) return 0;
                // the cluster's first n blocks that lie in this column, in the ball's order
                foreach (int i in BallColumns[(ox + BallRadius) * BallSide + oz + BallRadius])
                {
                    if (i >= n) break;
                    var o = Ball[i];
                    int d = b.CompactDepth + o.Y;
                    // a blanket never takes the column's top block (soil or turf)
                    if (d < (b.D.Shape == OreDepositCatalog.Shape.Blanket ? 1 : 0) || top - d <= floor) continue;
                    // a single block takes any of the body's ores by share; a cluster is layered by height
                    double u = n <= 1 ? Roll(x, top - d, z, b.Salt + OreSaltsZone) : (o.Y + radius + .5) / (2.0 * radius + 1);
                    var ore = Choose(b, Math.Clamp(u, 0, .9999), Roll(x, top - d, z, b.Salt + OreSaltsChoice));
                    if (ore.Slot < 0 && place || only != null && ore.Code != only) continue;
                    if (!col.Allows(ore, d, b.Where)) continue;
                    if (!place) { count += each; continue; }
                    if (col.Place(ore, d, BlockTier(b, ore, Roll(x, top - d, z, b.Salt + OreSaltsGradeFirst), Roll(x, top - d, z, b.Salt + OreSaltsGradeSecond)), Roll(x, top - d, z, b.Salt + OreSaltsPlacement), b.Where)) count++;
                }
                return count;
            }
            if (!ColumnBlocks(b, x, z, out double t, out double s)) return 0;
            if (b.D.Shape == OreDepositCatalog.Shape.Blanket)
            {
                // Put the blanket in its first permitted cover layer; its source depth need not match that layer's depth.
                double expected = (s - t) * b.Fill;
                int n = (int)Math.Floor(expected);
                if (Roll(x, OreSaltsBlanketCountDomain, z, b.Salt ^ OreSaltsBlanketCount) < expected - n) n++;
                var first = Choose(b, .5, Roll(x, OreSaltsBlanketChoiceDomain, z, b.Salt + OreSaltsChoice));
                if (only != null && b.D.Ores.All(o => o.Code != only)) return 0;
                // never the column's top block (soil or turf)
                int start = Snap(col, first, Math.Max(BlanketMinimumDepth, (int)Math.Floor(t)), Math.Max(PlacementMinimumWindow, BlanketBaseDepthMultiplier * (int)Math.Ceiling(s)), b.Where, downOnly: true);
                if (start < 0) return 0;
                int m = place ? n : Math.Max(1, (int)Math.Ceiling(expected));
                for (int i = 0; i < m; i++)
                {
                    int d = start + i, y = top - d;
                    if (y <= floor) break;
                    // each block a slot of the profile, jittered inside it: zones keep their order and a thin sheet its shares
                    var ore = Choose(b, Math.Clamp((i + Roll(x, y, z, b.Salt + OreSaltsZone)) / Math.Max(1, m), 0, .9999), Roll(x, y, z, b.Salt + OreSaltsChoice));
                    if (only != null && ore.Code != only) continue;
                    if (!col.Allows(ore, d, b.Where)) continue;
                    if (!place) { count += expected / m; continue; }
                    if (ore.Slot < 0) continue;
                    if (col.Place(ore, d, BlockTier(b, ore, Roll(x, y, z, b.Salt + OreSaltsGradeFirst), Roll(x, y, z, b.Salt + OreSaltsGradeSecond)), Roll(x, y, z, b.Salt + OreSaltsPlacement), b.Where)) count++;
                }
                return count;
            }
            for (int d = (int)Math.Floor(t); d < s; d++)
            {
                int y = top - d;
                if (y <= floor) break;
                double occ = Math.Min(s, d + 1) - Math.Max(t, d);
                if (occ <= 0) continue;
                if (b.Sheets > 1 && !OnSheet(b, x, z, d)) continue;
                double p = occ * b.Fill;
                if (place ? Roll(x, y, z, b.Salt) >= p : false) continue;
                double u = (d + .5 - t) / (s - t);
                var ore = Choose(b, Math.Clamp(u, 0, .9999), Roll(x, y, z, b.Salt + OreSaltsChoice));
                if (only != null && ore.Code != only) continue;
                if (!col.Allows(ore, d, b.Where)) continue;
                if (!place) { count += p; continue; }
                if (ore.Slot < 0) continue;
                if (col.Place(ore, d, BlockTier(b, ore, Roll(x, y, z, b.Salt + OreSaltsGradeFirst), Roll(x, y, z, b.Salt + OreSaltsGradeSecond)), Roll(x, y, z, b.Salt + OreSaltsPlacement), b.Where)) count++;
            }
            return count;
        }


        static readonly double[] NoiseQuantiles = BuildQuantiles();
        /// <summary>Quantiles of OreRules.BlockNoise, so a bed's patches cover exactly its share of the area.</summary>
        static double[] BuildQuantiles()
        {
            var v = new List<double>(1 << 18);
            for (int z = 0; z < 512; z++) for (int x = 0; x < 512; x++) v.Add(OreRules.BlockNoise(12345, x, z, 16, 77));
            v.Sort();
            var q = new double[257];
            for (int i = 0; i <= 256; i++) q[i] = v[Math.Min(v.Count - 1, (int)((long)i * (v.Count - 1) / 256))];
            q[0] = double.NegativeInfinity; q[256] = double.PositiveInfinity;
            return q;
        }
        static double NoiseThreshold(double cover)
        {
            if (cover >= 1) return double.PositiveInfinity;
            double f = cover * 256; int i = (int)Math.Floor(f);
            if (i >= 255) return NoiseQuantiles[255] + (NoiseQuantiles[255] - NoiseQuantiles[254]) * (f - 255);
            double lo = i == 0 ? NoiseQuantiles[1] - (NoiseQuantiles[2] - NoiseQuantiles[1]) : NoiseQuantiles[i];
            return lo + (NoiseQuantiles[i + 1] - lo) * (f - i);
        }

        AreaPlan PlanArea(OreDepositCatalog.Area a, int i)
        {
            var p = new AreaPlan { A = a, Index = i, Salt = RegionalOreCatalog.StableCode(a.Id) };
            p.Basin = a.Beds.Any(b => IsBasinCode(b.Ore.Code));
            foreach (var bed in a.Beds) if (bed.Ore.Metal != null) bed.Ore.Band = Catalog.BandFor(bed.Ore.Metal, bed.Unit);
            p.Rings = a.Rings.Select(r =>
            {
                var o = new double[r.Length];
                double x0 = Scale.XOf(r[0]), span = Scale.Geometry.RingLength - Scale.Geometry.Gutter;
                for (int k = 0; k < r.Length; k += 2)
                {
                    double x = Scale.XOf(r[k]);
                    // keep a ring that crosses the world's seam in one piece (unwrapped next to its first point)
                    if (x - x0 > span / 2) x -= span; else if (x0 - x > span / 2) x += span;
                    o[k] = x; o[k + 1] = Scale.ZOf(r[k + 1]);
                }
                return o;
            }).ToArray();
            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var r in p.Rings) for (int k = 0; k < r.Length; k += 2) { minX = Math.Min(minX, r[k]); maxX = Math.Max(maxX, r[k]); minZ = Math.Min(minZ, r[k + 1]); maxZ = Math.Max(maxZ, r[k + 1]); }
            p.MinX = (int)Math.Floor(minX) - 1; p.MaxX = (int)Math.Ceiling(maxX) + 1; p.MinZ = (int)Math.Floor(minZ) - 1; p.MaxZ = (int)Math.Ceiling(maxZ) + 1;
            // Omit areas whose unwrapped rings leave the usable span.
            p.OffRing = minX < RingWest || maxX > RingEast;
            // patches about 3 km across, at least 8 blocks
            p.PatchCell = Math.Max(AreaPatchMinimumBlocks, (int)Math.Round(AreaPatchMetres / Scale.Hz));
            p.Threshold = a.Beds.Select(b => NoiseThreshold(b.Cover)).ToArray();
            return p;
        }
        /// <summary>Coal and evaporites may use any sedimentary bed inside a catalogue basin or salt dome.</summary>
        public static bool IsBasinCode(string code) => code is "lignite" or "bituminouscoal" or "anthracite" or "halite" or "sylvite" or "earth-gypsum" or "borax" or "kernite" or "sulfur";

        /// <summary>The x spans (world blocks, [x0, x1)) of an area along the block row z (centre z + .5), even-odd over its rings.</summary>
        public void Row(AreaPlan a, int z, List<double> xs)
        {
            xs.Clear();
            double zc = z + .5;
            foreach (var r in a.Rings)
            {
                int n = r.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double xi = r[2 * i], zi = r[2 * i + 1], xj = r[2 * j], zj = r[2 * j + 1];
                    if ((zi > zc) == (zj > zc)) continue;
                    xs.Add(xi + (zc - zi) / (zj - zi) * (xj - xi));
                }
            }
            xs.Sort();
        }
        public static bool Inside(List<double> xs, double xc)
        {
            int n = 0;
            foreach (double v in xs) { if (v > xc) break; n++; }
            return (n & 1) == 1;
        }

        /// <summary>Real block range of a bed at a column: first block and blocks (stochastically rounded, expected value kept).</summary>
        public void BedBlocks(AreaPlan a, int k, int x, int z, out int first, out int count, out double expected)
        {
            var bed = a.A.Beds[k];
            double t = Scale.Curve.Blocks(bed.TopM), s = Scale.Curve.Blocks(bed.TopM + bed.ThickM);
            expected = (s - t) * Rate;
            first = (int)Math.Floor(t);
            count = (int)Math.Floor(expected);
            if (Roll(x, k, z, a.Salt ^ OreSaltsAreaCount) < expected - count) count++;
        }
        /// <summary>Whether a bed is present at a column (its patches cover its share of the area).</summary>
        public bool BedPresent(AreaPlan a, int k, int x, int z)
            => a.Threshold[k] == double.PositiveInfinity || OreRules.BlockNoise(Seed, x, z, a.PatchCell, a.Salt + OreSaltsAreaBedStride * k) < a.Threshold[k];

        /// <summary>Returns blocks placed, or expected blocks when place is false, after snapping each bed to an allowed depth.</summary>
        public double PlaceArea(AreaPlan a, int x, int z, IOreColumn col, bool place = true, string only = null)
        {
            double total = 0;
            var where = new OreWhere(a.Basin, 0);
            int top = col.Top, floor = Math.Max(1, col.Floor);
            for (int k = 0; k < a.A.Beds.Length; k++)
            {
                var bed = a.A.Beds[k];
                if (only != null && bed.Ore.Code != only || place && bed.Ore.Slot < 0) continue;
                if (!BedPresent(a, k, x, z)) continue;
                BedBlocks(a, k, x, z, out int first, out int count, out double expected);
                if (count <= 0 && place) continue;
                int start = Snap(col, bed.Ore, first, Math.Max(PlacementMinimumWindow, first / AreaWindowDivisor), where);
                if (start < 0) continue;
                if (!place)
                {
                    int ok = 0, n = Math.Max(1, (int)Math.Ceiling(expected));
                    for (int i = 0; i < n; i++) if (top - (start + i) > floor && col.Allows(bed.Ore, start + i, where)) ok++;
                    total += expected * ok / n;
                    continue;
                }
                var band = bed.Ore.Band ?? Catalog.BandFor(a.A.Layer, bed.Unit);
                for (int i = 0; i < count; i++)
                {
                    int d = start + i, y = top - d;
                    if (y <= floor) break;
                    if (!col.Allows(bed.Ore, d, where)) continue;
                    int tier = band != null && double.IsFinite(bed.Grade) ? OreDepositCatalog.Tier(band, bed.Grade) : 1;
                    if (col.Place(bed.Ore, d, tier, Roll(x, y, z, a.Salt + OreSaltsPlacement), where)) total++;
                }
            }
            return total;
        }
        static int Snap(IOreColumn col, OreDepositCatalog.Ore ore, int d, int window, OreWhere where, bool downOnly = false)
        {
            int floor = Math.Max(1, col.Floor);
            for (int k = 0; k <= window; k++)
            {
                int down = d + k, up = d - k;
                if (col.Top - down > floor && col.Allows(ore, down, where)) return down;
                if (!downOnly && k > 0 && up >= 0 && col.Allows(ore, up, where)) return up;
            }
            return -1;
        }

        /// <summary>Areas: expected blocks (real volume at the world's scale) over the whole area, by sampling its columns.</summary>
        public double AreaExpected(AreaPlan a)
        {
            double sum = 0;
            var xs = new List<double>();
            for (int z = a.MinZ; z <= a.MaxZ; z++)
            {
                Row(a, z, xs);
                for (int i = 0; i + 1 < xs.Count; i += 2)
                {
                    int x0 = (int)Math.Ceiling(xs[i] - .5), x1 = (int)Math.Ceiling(xs[i + 1] - .5) - 1;
                    for (int k = 0; k < a.A.Beds.Length; k++)
                        sum += Math.Max(0, x1 - x0 + 1) * a.A.Beds[k].Cover * (Scale.Curve.Blocks(a.A.Beds[k].TopM + a.A.Beds[k].ThickM) - Scale.Curve.Blocks(a.A.Beds[k].TopM)) * Rate;
                }
            }
            return sum;
        }
    }
}
