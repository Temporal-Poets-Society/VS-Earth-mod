using System.Globalization;
using System.Reflection;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;
using Vintagestory.API.MathTools;

namespace EarthRuler;

/// <summary>SU-0013 K3-R0a: offline discovery and live verification of the springs world's finite witnesses.</summary>
static class Springs
{
    public const long Seed = 12345;
    const byte WaterNone = 0;
    const double LapsePerMetre = 0.0065;

    public readonly record struct HeadWitness(string Name, int Id, double Lat, double Lon,
        int X, int Z, int Top, int Y, int Dir, bool Rapid);
    public readonly record struct SeepWitness(string Name, int X, int Z, int Top, int Y, int Dir);
    public readonly record struct PondWitness(string Name, int X, int Y, int Z, bool Accepted, double Share);

    // springs-witnesses on d88ee224, 9 s: world blocks at 1:100, seed 12345.
    // Both plans are verified on every run; on B only 861513 is placed (861514's ground differs from the model, so Place
    // refuses it): the placement check needs at least one pinned head.
    public static readonly HeadWitness[] Heads =
    {
        new("Bernese Oberland head 861513", 861513, 46.84791666666667, 7.702083333333333, 213186, 48017, 186, 187, -1, false),
        new("Bernese Oberland head 861514", 861514, 46.84791666666667, 7.827083333333333, 213324, 48017, 183, 184, -1, true),
    };
    public static readonly SeepWitness[] Seeps =
    {
        new("Gauja at Sigulda try 2 at 232032,36391", 232032, 36391, 117, 117, 1),
        new("Gauja at Sigulda try 1 at 232125,36406", 232125, 36406, 117, 117, 3),
    };
    // x and z from springs-witnesses; Y as vanilla's pond try has it in B's live springs world (8 December, springs-log.txt on
    // d88ee224): the finder estimates it from the model, 2 to 8 blocks low here, so a pond pin's Y comes from a live run.
    public static readonly PondWitness[] Ponds =
    {
        new("Kemeri and Riga surface try 0 refused", 230708, 110, 36568, false, 0.0019228498198060541),
        new("Kemeri and Riga surface try 0 refused", 230746, 110, 36575, false, 0.004786151266315087),
        new("Kemeri and Riga surface try 2 accepted", 231608, 110, 36554, true, 0.08638786886131265),
        new("Kemeri and Riga surface try 3 accepted", 231725, 112, 36558, true, 0.12918581306036206),
    };

    public static IEnumerable<(int X, int Z, string Name)> Columns()
    {
        var roles = new SortedDictionary<(int X, int Z), List<string>>();
        void Add(int x, int z, string role)
        {
            var key = (x >> 5, z >> 5);
            if (!roles.TryGetValue(key, out var list)) roles[key] = list = new List<string>();
            if (!list.Contains(role)) list.Add(role);
        }
        foreach (var w in Heads) Add(w.X, w.Z, "head-" + w.Id);
        foreach (var w in Seeps) Add(w.X, w.Z, "seep");
        foreach (var w in Ponds) Add(w.X, w.Z, w.Accepted ? "pond-accepted" : "pond-refused");
        foreach (var kv in roles) yield return (kv.Key.X, kv.Key.Z, "springs " + string.Join(",", kv.Value));
    }

    static MethodInfo Planner(string name)
    {
        Type columnAt = typeof(Func<double, double, TerrainModel.Column>), frozenAt = typeof(Func<double, double, double, bool>);
        Type outInt = typeof(int).MakeByRefType();
        (Type[] Whole, Type[] Narrow) signatures = name switch
        {
            nameof(StreamSprings.PlanHead) => (
                new[] { typeof(TerrainModel), typeof(int), typeof(double), typeof(double), typeof(double), typeof(bool) },
                new[] { columnAt, typeof(double), typeof(RiverNetwork), frozenAt, typeof(int), typeof(double), typeof(double), typeof(double), typeof(bool) }),
            nameof(StreamSprings.PlanSeep) => (
                new[] { typeof(TerrainModel), typeof(int), typeof(int), typeof(StreamSprings.TableAt), outInt, outInt, outInt },
                new[] { columnAt, frozenAt, typeof(int), typeof(int), typeof(StreamSprings.TableAt), outInt, outInt, outInt }),
            nameof(StreamSprings.SeepShare) => (
                new[] { typeof(WaterTable), typeof(double), typeof(double) },
                new[] { typeof(double), typeof(double), typeof(double) }),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown springs planner")
        };
        var methods = typeof(StreamSprings).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == name && !m.IsGenericMethod &&
                (m.GetParameters().Select(p => p.ParameterType).SequenceEqual(signatures.Whole)
                || m.GetParameters().Select(p => p.ParameterType).SequenceEqual(signatures.Narrow))).ToArray();
        return methods.Length == 1 ? methods[0]
            : throw new InvalidOperationException($"level B springs: expected exactly one supported StreamSprings.{name} signature, found {methods.Length}");
    }

    static Func<double, double, TerrainModel.Column> ColumnAt(TerrainModel model)
        => (x, z) => model.GetColumn(x, z);

    static Func<double, double, double, bool> FrozenAt(TerrainModel model) => model.FrozenAllYear;

    public static StreamSprings.HeadPlan PlanHead(TerrainModel model, int id, double x, double z, double q, bool rapids)
    {
        var method = Planner(nameof(StreamSprings.PlanHead));
        object[] args = method.GetParameters()[0].ParameterType == typeof(TerrainModel)
            ? new object[] { model, id, x, z, q, rapids }
            : new object[] { ColumnAt(model), model.MetresPerBlock, model.Rivers, FrozenAt(model), id, x, z, q, rapids };
        return (StreamSprings.HeadPlan)Binders.Invoke(method, null, args);
    }

    public static StreamSprings.SeepResult PlanSeep(TerrainModel model, int x, int z, StreamSprings.TableAt table,
        out int top, out int y, out int dir)
    {
        var method = Planner(nameof(StreamSprings.PlanSeep));
        object[] args = method.GetParameters()[0].ParameterType == typeof(TerrainModel)
            ? new object[] { model, x, z, table, 0, 0, 0 }
            : new object[] { ColumnAt(model), FrozenAt(model), x, z, table, 0, 0, 0 };
        var result = (StreamSprings.SeepResult)Binders.Invoke(method, null, args);
        top = (int)args[^3]; y = (int)args[^2]; dir = (int)args[^1];
        return result;
    }

    public static double SeepShare(WaterTable rules, double precip, double aridity)
    {
        var method = Planner(nameof(StreamSprings.SeepShare));
        object[] args = method.GetParameters()[0].ParameterType == typeof(WaterTable)
            ? new object[] { rules, precip, aridity }
            // NaN and arid get a full surplus, so only SeepShare's own guard can refuse them.
            : double.IsNaN(aridity) || aridity < StreamSprings.SeepMinAridity
                ? new object[] { rules.SurplusFullMm, rules.SurplusFullMm, aridity }
                : new object[] { rules.Surplus(precip, aridity), rules.SurplusFullMm, aridity };
        return (double)Binders.Invoke(method, null, args);
    }

    static StreamHeads ReadHeads(TerrainModel model)
    {
        using var stream = model.Data.OpenOptional(StreamHeads.FileName)
            ?? throw new InvalidDataException("level B springs: " + StreamHeads.FileName + " is missing");
        return StreamHeads.Read(stream);
    }

    static StreamHeads.Head HeadById(StreamHeads heads, HeadWitness w)
    {
        var found = new List<StreamHeads.Head>();
        heads.Find(w.Lat - .01, w.Lat + .01, w.Lon - .01, w.Lon + .01, found);
        return found.SingleOrDefault(h => h.Id == w.Id);
    }

    static void RequireRecordedColumn(IReadOnlyCollection<(int X, int Z)> recorded, int x, int z, string role)
    {
        if (recorded != null && !recorded.Contains((x >> 5, z >> 5)))
            throw new InvalidOperationException($"level B springs: the record has no pinned {role} column {x >> 5},{z >> 5}");
    }

    public static void VerifyPins(TerrainModel model, EarthParams p, EarthWaterTable table,
        IReadOnlyCollection<(int X, int Z)> recorded)
    {
        if (model == null || p?.Enabled != true) throw new InvalidOperationException("level B springs: Earth has no active model");
        if (p.SpringRules != EarthParams.SpringRulesStreams || p.PondRules != EarthParams.PondRulesWetlands
            || p.WaterTableRules != WaterTable.RulesVersion)
            throw new InvalidOperationException("level B springs: expected SpringRules 2, PondRules 1 and WaterTableRules 1");
        if (p.NoiseSeed != Seed) throw new InvalidOperationException($"level B springs: expected noise seed {Seed}, got {p.NoiseSeed}");
        if (model.Wetlands == null) throw new InvalidOperationException("level B springs: the model has no wetland data");
        if (Heads.Length < 2 || Seeps.Length < 2 || Ponds.Count(w => w.Accepted) < 2 || Ponds.Count(w => !w.Accepted) < 2)
            throw new InvalidOperationException("level B springs: fewer than two pinned witnesses of a required kind");
        var heads = ReadHeads(model);
        foreach (var w in Heads)
        {
            RequireRecordedColumn(recorded, w.X, w.Z, "head " + w.Id);
            var h = HeadById(heads, w);
            if (h.Id != w.Id) throw new InvalidOperationException($"level B springs: pinned head {w.Id} is not in {StreamHeads.FileName}");
            model.Geometry.FromGeo(w.Lat, w.Lon, out double hx, out double hz);
            var plan = PlanHead(model, w.Id, model.Geometry.WrapX(hx), hz, heads.Discharge(h.Class), !p.NoRiverRapids);
            if (plan.Skip != StreamSprings.Skip.None || plan.X != w.X || plan.Z != w.Z || plan.Top != w.Top
                || plan.Y != w.Y || plan.Dir != w.Dir || plan.Rapid != w.Rapid)
                throw new InvalidOperationException($"level B springs: head {w.Id} plan changed: {Describe(plan)}; pinned {Describe(w)}");
        }
        StreamSprings.TableAt tableAt = (int x, int z, out int y, out bool open)
            => table.WaterTableAt(x, z, out y, out _, out open);
        foreach (var w in Seeps)
        {
            RequireRecordedColumn(recorded, w.X, w.Z, "seep");
            var result = PlanSeep(model, w.X, w.Z, tableAt, out int top, out int y, out int dir);
            if (result != StreamSprings.SeepResult.Seep || top != w.Top || y != w.Y || dir != w.Dir)
                throw new InvalidOperationException($"level B springs: seep {w.X},{w.Z} plan changed: {result} top {top} y {y} dir {dir}; pinned top {w.Top} y {w.Y} dir {w.Dir}");
        }
        foreach (var w in Ponds) RequireRecordedColumn(recorded, w.X, w.Z, w.Accepted ? "accepted pond" : "refused pond");
    }

    static string Describe(StreamSprings.HeadPlan p)
        => $"skip {p.Skip} x {p.X} z {p.Z} top {p.Top} y {p.Y} dir {p.Dir} rapid {p.Rapid}";
    static string Describe(HeadWitness p)
        => $"skip None x {p.X} z {p.Z} top {p.Top} y {p.Y} dir {p.Dir} rapid {p.Rapid}";

    internal sealed class OfflineTable
    {
        readonly TerrainModel model;
        readonly WaterTable rules;
        readonly DepthCurve curve;
        readonly double[] weights;

        public OfflineTable(TerrainModel model, EarthParams p, WaterTable rules)
        {
            this.model = model; this.rules = rules;
            curve = DepthCurve.For(p.GroundDepth, 1 / model.Vertical.Slope(0), model.SeaLevel);
            weights = rules.WetlandWeights(model.Wetlands.Layers);
        }

        WaterTable.Node NodeAt(double x, double z)
        {
            var c = ColumnStore.Near(model, x, z);
            if (c.Gutter) return new WaterTable.Node { Level = double.NaN };
            if (c.Water == WaterNone && !(c.River && !c.DryRiver))
                return new WaterTable.Node { Level = c.Elev, Kind = WaterTable.Land };
            byte kind = c.Water == 1 ? WaterTable.Sea : c.Water == 2 ? WaterTable.Lake : c.Water == 3 ? WaterTable.SaltLake : WaterTable.River;
            return new WaterTable.Node { Level = c.Water == 1 ? 0 : model.Vertical.Elevation(c.WaterTop), Kind = kind };
        }

        double MetresXAt(double z)
        {
            var g = model.Geometry;
            double lat = Math.Clamp((g.EquatorZ - z) / g.BlocksPerDegreeZ, -90, 90);
            return Math.Max(1e-3, Geo.MetresPerDegree * Math.Cos(lat * Math.PI / 180) / g.BlocksPerDegreeX);
        }

        public bool At(int x, int z, out int tableY, out bool openWater)
        {
            tableY = 0; openWater = false;
            double px = x + .5, pz = z + .5;
            var g = model.Geometry.ToGeo(px, pz);
            if (g.InGutter || g.BeyondPole) return false;
            var bases = new WaterTable.Base[1];
            double mz = Geo.MetresPerDegree / model.Geometry.BlocksPerDegreeZ;
            rules.BaseField(Math.Floor(px), Math.Floor(pz), 1, 1, NodeAt, MetresXAt, mz, bases);
            var b = bases[0];
            var c = model.GetColumn(px, pz);
            int top = Math.Min(c.Top, c.IceBottom - 1);
            double ground = c.IceBottom <= c.Top ? model.Vertical.Elevation(top) : c.Elev;
            var climate = model.Data.SampleClimate(g.Lat, g.Lon);
            var input = new WaterTable.Column
            {
                Elevation = ground, Base = b.Level, Aridity = climate.Aridity, TopK = double.NaN, PerchedTop = double.NaN,
                Water = c.Water != WaterNone || (c.River && !c.DryRiver),
                WaterSurface = c.Water == 1 ? 0 : model.Vertical.Elevation(c.WaterTop),
                Wetland = WaterTable.WetlandShare(model.Wetlands, weights, g.Lat, g.Lon),
            };
            var t = rules.At(input);
            double baseY = double.IsInfinity(b.Level) || double.IsNaN(b.Level) ? double.NaN : model.Vertical.Y(b.Level) - 1;
            tableY = WaterTable.BlockY(t, top, WaterTable.BlocksAt(null, t.Depth, curve), baseY, c.WaterTop);
            openWater = t.Water;
            return true;
        }
    }

    readonly record struct Window(string Name, double LatS, double LatN, double LonW, double LonE);

    static readonly Window[] HeadWindows =
    {
        new("Bernese Oberland", 46.35, 46.85, 7.45, 8.35),
        new("Gauja at Sigulda", 56.90, 57.30, 24.60, 25.30),
        new("Alps around Bolzano", 46.25, 46.85, 11.00, 11.75),
        new("southern Norway (Hardanger)", 59.85, 60.65, 5.80, 7.20),
    };
    static readonly Window[] SeepWindows =
    {
        new("Gauja at Sigulda", 56.90, 57.30, 24.60, 25.30),
        new("Kemeri and Riga", 56.70, 57.15, 23.45, 24.45),
        new("southern Norway (Hardanger)", 59.85, 60.65, 5.80, 7.20),
    };
    static readonly Window[] PondWindows =
    {
        new("Kemeri and Riga", 56.70, 57.15, 23.45, 24.45),
        new("Gauja at Sigulda", 56.90, 57.30, 24.60, 25.30),
        new("Pripyat wetlands", 51.55, 52.10, 27.20, 28.20),
        new("Amazon wetlands", -3.55, -2.75, -60.55, -59.55),
    };

    static IEnumerable<(int X, int Z)> WindowChunks(TerrainModel model, Window w)
    {
        model.Geometry.FromGeo(w.LatN, w.LonW, out double x0, out double z0);
        model.Geometry.FromGeo(w.LatS, w.LonE, out double x1, out double z1);
        int cx0 = (int)Math.Floor(Math.Min(x0, x1)) >> 5, cx1 = (int)Math.Floor(Math.Max(x0, x1)) >> 5;
        int cz0 = (int)Math.Floor(Math.Min(z0, z1)) >> 5, cz1 = (int)Math.Floor(Math.Max(z0, z1)) >> 5;
        for (int cz = cz0; cz <= cz1; cz++) for (int cx = cx0; cx <= cx1; cx++) yield return (cx, cz);
    }

    static List<(int X, int Z)> HeadUses(TerrainModel model, EarthParams p, StreamHeads heads, int cx, int cz)
    {
        int x0 = cx * 32, z0 = cz * 32, r = StreamSprings.SnapRadius(model.MetresPerBlock);
        var near = new List<(StreamHeads.Head Head, double X, double Z)>();
        StreamSprings.HeadsNear(heads, model.Geometry, x0 - r - 1, z0 - r - 1, x0 + 33 + r, z0 + 33 + r,
            near, new List<StreamHeads.Head>());
        var used = new List<(int X, int Z)>();
        foreach (var (h, hx, hz) in near.OrderBy(h => h.Head.Id))
        {
            var plan = PlanHead(model, h.Id, model.Geometry.WrapX(hx), hz, heads.Discharge(h.Class), !p.NoRiverRapids);
            if (plan.Skip != StreamSprings.Skip.None || plan.X < x0 || plan.X >= x0 + 32 || plan.Z < z0 || plan.Z >= z0 + 32) continue;
            if (used.Any(u => u.X == plan.X && u.Z == plan.Z)) continue;
            used.Add((plan.X, plan.Z));
        }
        return used;
    }

    static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    public static int Find(string mod, string store, string paramsFile)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var p = Program.LoadParams(paramsFile);
        p.SpringRules = EarthParams.SpringRulesStreams;
        p.PondRules = EarthParams.PondRulesWetlands;
        if (p.NoiseSeed != Seed || p.WaterTableRules != WaterTable.RulesVersion || p.RegionalGeology || p.GroundColumns != 0)
            throw new InvalidOperationException("springs-witnesses requires the default 1:100 params: seed 12345, water table 1, no regional geology or ground columns");
        var sources = new ProbeSources(mod, store == "-" ? null : store);
        var model = sources.Build(p);
        Console.WriteLine($"model built in {watch.Elapsed.TotalSeconds:0.0} s; scale {model.MetresPerBlock:R} m/block, seed {p.NoiseSeed}");
        if (model.Wetlands == null) throw new InvalidOperationException("springs-witnesses: the model has no wetland grid");
        var rules = new WaterTable(File.ReadAllText(Path.Combine(mod, "assets", "earth", "config", "water-table-v1.json")));
        var table = new OfflineTable(model, p, rules);
        var heads = ReadHeads(model);
        Console.WriteLine($"data: {heads.Count} stream heads, wetland layers {string.Join(",", model.Wetlands.Layers)}, water rules {rules.Fingerprint}");

        var foundHeads = new List<HeadWitness>();
        var headColumns = new HashSet<(int X, int Z)>();
        foreach (var window in HeadWindows)
        {
            var candidates = new List<StreamHeads.Head>();
            heads.Find(window.LatS, window.LatN, window.LonW, window.LonE, candidates);
            int accepted = 0;
            foreach (var h in candidates.OrderBy(h => h.Id))
            {
                model.Geometry.FromGeo(h.Lat, h.Lon, out double hx, out double hz);
                var plan = PlanHead(model, h.Id, model.Geometry.WrapX(hx), hz, heads.Discharge(h.Class), !p.NoRiverRapids);
                if (plan.Skip != StreamSprings.Skip.None || !headColumns.Add((plan.X >> 5, plan.Z >> 5))) continue;
                foundHeads.Add(new HeadWitness($"{window.Name} head {h.Id}", h.Id, h.Lat, h.Lon,
                    plan.X, plan.Z, plan.Top, plan.Y, plan.Dir, plan.Rapid));
                accepted++;
                if (foundHeads.Count == 2) break;
            }
            Console.WriteLine($"heads {window.Name}: {candidates.Count} in file, {accepted} new pinned columns, {foundHeads.Count}/2 pinned");
            if (foundHeads.Count == 2) break;
        }

        var foundSeeps = new List<SeepWitness>();
        foreach (var window in SeepWindows)
        {
            int chunks = 0, tries = 0;
            foreach (var (cx, cz) in WindowChunks(model, window))
            {
                chunks++;
                var g = model.Geometry.ToGeo(cx * 32 + 16, cz * 32 + 16);
                if (g.InGutter || g.BeyondPole) continue;
                var climate = model.Data.SampleClimate(g.Lat, g.Lon);
                double share = SeepShare(rules, climate.Precip, climate.Aridity);
                ulong hash = StreamSprings.ChunkHash(p.NoiseSeed, cx, cz);
                int n = StreamSprings.SeepTries(share, hash);
                var used = HeadUses(model, p, heads, cx, cz);
                for (int i = 0; i < n; i++)
                {
                    StreamSprings.SeepColumn(hash, i, out int lx, out int lz);
                    int x = cx * 32 + lx, z = cz * 32 + lz;
                    tries++;
                    var result = PlanSeep(model, x, z, table.At, out int top, out int y, out int dir);
                    if (result != StreamSprings.SeepResult.Seep) continue;
                    if (used.Any(u => Math.Abs(u.X - x) < StreamSprings.SeepSpacing && Math.Abs(u.Z - z) < StreamSprings.SeepSpacing)) continue;
                    if (y < 2 || y + 3 >= model.Vertical.MapHeight) continue;
                    foundSeeps.Add(new SeepWitness($"{window.Name} try {i} at {x},{z}", x, z, top, y, dir));
                    break;
                }
                if (foundSeeps.Count == 2) break;
            }
            Console.WriteLine($"seeps {window.Name}: {chunks} chunks, {tries} tries, {foundSeeps.Count}/2 pinned");
            if (foundSeeps.Count == 2) break;
        }

        var roadData = p.RoadRules >= 1 ? sources.Roads(p) : default;
        RoadCourses roads = p.RoadRules >= 1
            ? EarthModelBuilder.RoadLayout(p, model, new RoadRules(roadData.rules, p.RoadRules), roadData.data).courses : null;
        var foundPonds = new List<PondWitness>();
        foreach (var window in PondWindows)
        {
            int chunks = 0, surfaceTries = 0;
            foreach (var (cx, cz) in WindowChunks(model, window))
            {
                if (foundPonds.Count(w => w.Accepted) >= 2 && foundPonds.Count(w => !w.Accepted) >= 2) break;
                chunks++;
                int pixel = model.ClimatePixel(cx * 32 + 16, cz * 32 + 16, 0, 1, 1);
                int rain = (pixel >> 8) & 255, temp = (pixel >> 16) & 255;
                float density = Math.Max(0, 4 * (rain - 10) / 255f);
                density -= Math.Max(0, 5 - Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(temp, 0));
                float maxTries = density * 10;
                int stableTries = Math.Min(4, (int)Math.Floor(maxTries) - 2);
                if (stableTries < 1) continue;
                var rand = new LCGRandom(p.NoiseSeed - 12);
                rand.InitPositionSeed(cx, cz);
                for (int i = 0; i < stableTries; i++)
                {
                    int dx = rand.NextInt(32), dz = rand.NextInt(32);
                    int x = cx * 32 + dx, z = cz * 32 + dz;
                    surfaceTries++;
                    var c = ColumnStore.Near(model, x, z);
                    int y = c.Top + 1;
                    if (model.IntersectsReservedTerrain(x - 16, z - 16, x + 16, z + 16)
                        || (roads != null && roads.Within(x, z, roads.Rules.PondsOff))
                        || c.IceBottom <= c.Top || c.River || y < c.Top) continue;
                    var geo = model.TerrainGeoAt(x, z);
                    double share = model.Wetlands.PondShare(geo.Lat, geo.Lon);
                    bool keeps = WetlandGrid.KeepsPond(share, p.NoiseSeed, x, z);
                    if (!keeps)
                    {
                        if (foundPonds.Count(w => !w.Accepted) >= 2 || foundPonds.Any(w => !w.Accepted && (w.X >> 5) == cx && (w.Z >> 5) == cz)) continue;
                        foundPonds.Add(new PondWitness($"{window.Name} surface try {i} refused", x, y, z, false, share));
                    }
                    else
                    {
                        double warm = model.Data.SampleClimate(geo.Lat, geo.Lon).TWarm
                            - LapsePerMetre * model.Vertical.Elevation(y);
                        if (warm < .5 || foundPonds.Count(w => w.Accepted) >= 2
                            || foundPonds.Any(w => w.Accepted && (w.X >> 5) == cx && (w.Z >> 5) == cz)) continue;
                        foundPonds.Add(new PondWitness($"{window.Name} surface try {i} accepted", x, y, z, true, share));
                    }
                }
            }
            Console.WriteLine($"ponds {window.Name}: {chunks} chunks, {surfaceTries} stable surface tries, accepted {foundPonds.Count(w => w.Accepted)}/2, refused {foundPonds.Count(w => !w.Accepted)}/2");
            if (foundPonds.Count(w => w.Accepted) >= 2 && foundPonds.Count(w => !w.Accepted) >= 2) break;
        }

        if (foundHeads.Count < 2 || foundSeeps.Count < 2 || foundPonds.Count(w => w.Accepted) < 2 || foundPonds.Count(w => !w.Accepted) < 2)
        {
            Console.WriteLine("RESULT incomplete: discovery failed; do not record the springs world");
            return 1;
        }
        Console.WriteLine("public static readonly HeadWitness[] Heads =");
        Console.WriteLine("{");
        foreach (var w in foundHeads)
            Console.WriteLine($"    new({Q(w.Name)}, {w.Id}, {F(w.Lat)}, {F(w.Lon)}, {w.X}, {w.Z}, {w.Top}, {w.Y}, {w.Dir}, {w.Rapid.ToString().ToLowerInvariant()}),");
        Console.WriteLine("};");
        Console.WriteLine("public static readonly SeepWitness[] Seeps =");
        Console.WriteLine("{");
        foreach (var w in foundSeeps)
            Console.WriteLine($"    new({Q(w.Name)}, {w.X}, {w.Z}, {w.Top}, {w.Y}, {w.Dir}),");
        Console.WriteLine("};");
        Console.WriteLine("public static readonly PondWitness[] Ponds =");
        Console.WriteLine("{");
        foreach (var w in foundPonds)
            Console.WriteLine($"    new({Q(w.Name)}, {w.X}, {w.Y}, {w.Z}, {w.Accepted.ToString().ToLowerInvariant()}, {F(w.Share)}),");
        Console.WriteLine("};");
        Console.WriteLine($"columns: {string.Join(", ", ColumnsFor(foundHeads, foundSeeps, foundPonds).Select(c => $"{c.X},{c.Z}"))}");
        Console.WriteLine($"RESULT found 2 heads, 2 seeps, 2 accepted ponds and 2 refused ponds in {watch.Elapsed.TotalSeconds:0.0} s");
        if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
        Probe.Live(model, p).Healthy();
        return 0;
    }

    static IEnumerable<(int X, int Z)> ColumnsFor(IEnumerable<HeadWitness> heads, IEnumerable<SeepWitness> seeps, IEnumerable<PondWitness> ponds)
        => heads.Select(w => (w.X >> 5, w.Z >> 5)).Concat(seeps.Select(w => (w.X >> 5, w.Z >> 5)))
            .Concat(ponds.Select(w => (w.X >> 5, w.Z >> 5))).Distinct().OrderBy(c => c.Item1).ThenBy(c => c.Item2);
}
