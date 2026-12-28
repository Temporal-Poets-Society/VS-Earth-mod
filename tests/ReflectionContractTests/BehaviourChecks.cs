using System.Collections;
using System.Linq.Expressions;
using System.Reflection;

// (SU-0013 phase 0, plan section 6 point 2) What World Map relies on beyond the members' shapes: a behaviour of Earth's real
// objects, exercised on the built EarthMap.dll the way World Map exercises it. The snapshot, the column method's choice and
// the river reader below reproduce World Map's code (Wmap/src/Integrations/Earth/EarthTerrain.cs:17-37 and EarthRivers.cs:21-62
// at Wmap 6136e76); the sampler reads only the three fields these checks need, and problems are reported, not thrown.
// A restructure that keeps every name but turns TerrainModel into a shell over shared inner objects, or moves the river
// segments out of RiverNetwork.segs, fails here while every shape check above still passes.
// The model is the built-in one (earthdata/, as tests/ColumnStoreTests builds it), sealed and with its column store, as the
// server's model is when World Map reads it.

static partial class Program
{
    const string WmapTrunk = "World Map (EarthTerrain, EarthRivers)";

    static void Behaviour(Assembly earth, string root)
    {
        string data = Path.Combine(root, "earthdata");
        if (!File.Exists(Path.Combine(data, "terrain.bin")))
        {
            Check(false, WmapTrunk, "the built-in Earth data (earthdata/terrain.bin) for the behaviour checks");
            return;
        }
        object model;
        try { model = BuiltInModel(earth, data); }
        catch (Exception e)
        {
            Check(false, WmapTrunk, "a TerrainModel built from the built-in data (" + (e.InnerException ?? e).Message + ")");
            return;
        }
        SnapshotWithOtherZones(earth, model);
        RiverSegments(earth, model);
    }

    // -------------------------------------------------------------------- the model, by reflection on the DLL

    static object Call(Type t, string name, params object[] args)
    {
        var m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
            .Where(x => x.Name == name && x.GetParameters().Length >= args.Length
                && x.GetParameters().Skip(args.Length).All(p => p.HasDefaultValue)
                && x.GetParameters().Take(args.Length).Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i]) || p.ParameterType.IsByRef).All(ok => ok))
            .OrderBy(x => x.GetParameters().Length).First();
        var all = args.Concat(m.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)).ToArray();
        return m.Invoke(null, all);
    }

    static void Set(object o, string name, object value)
    {
        var t = o.GetType();
        if (t.GetField(name) is FieldInfo f) f.SetValue(o, Convert.ChangeType(value, f.FieldType));
        else t.GetProperty(name).SetValue(o, Convert.ChangeType(value, t.GetProperty(name).PropertyType));
    }

    static object Get(object o, string name) => o.GetType().GetField(name)?.GetValue(o) ?? o.GetType().GetProperty(name)?.GetValue(o);

    static object BuiltInModel(Assembly earth, string data)
    {
        var tData = earth.GetType("EarthMap.Core.EarthData", true);
        object earthData = Call(tData, "LoadFromFolder", data, true);
        var layout = Activator.CreateInstance(earth.GetType("EarthMap.Core.LayoutInput", true));
        // the standard 1:100 world on Cylinder World's ring (tests/ColumnStoreTests)
        Set(layout, "WorldWidth", 256000); Set(layout, "CwRingStart", 25600); Set(layout, "CwRingLength", 204800); Set(layout, "CwEquatorZ", 51200);
        Set(layout, "CwPoleDistance", 51152); Set(layout, "CwBandInner", 608); Set(layout, "GutterMargin", 512);
        var build = earth.GetType("EarthMap.Core.EarthLayout", true).GetMethod("Build", new[] { layout.GetType(), tData, typeof(string).MakeByRefType() });
        object geo = build.Invoke(null, new[] { layout, earthData, null });
        object vertical = Call(earth.GetType("EarthMap.Core.VerticalScale", true), "ForWorld", 384, 165);
        var tModel = earth.GetType("EarthMap.Core.TerrainModel", true);
        object model = Activator.CreateInstance(tModel, earthData, geo, vertical, 290142474L);
        tModel.GetMethod("SealTerrainReservations").Invoke(model, null);
        Call(earth.GetType("EarthMap.Core.ColumnStore", true), "Attach", model, Get(model, "PlanSealed"), (Func<bool>)(() => Get(model, "Fine") != null));
        return model;
    }

    // -------------------------------------------------------------------- World Map's code (EarthTerrain.Snapshot, SurfaceColumnMethod)

    static object WmapSnapshot(object model)
    {
        var clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance);
        object snapshot = clone.Invoke(model, null);
        var zones = model.GetType().GetField("FlatZones");
        if (zones?.GetValue(model) is IList list)
        {
            var copied = (IList)Activator.CreateInstance(list.GetType());
            foreach (object zone in list) copied.Add(clone.Invoke(zone, null));
            zones.SetValue(snapshot, copied);
        }
        return snapshot;
    }

    static MethodInfo WmapSurfaceColumnMethod(Type model)
    {
        var column = model.GetMethod("GetColumn", new[] { typeof(double), typeof(double) });
        var surface = model.GetMethod("GetSurfaceColumn", new[] { typeof(double), typeof(double) });
        return surface != null && (column == null || surface.ReturnType == column.ReturnType) ? surface : column;
    }

    /// <summary>World Map's sampler: the column's Top, WaterTop, Water through compiled field reads (EarthTerrain.Sampler).</summary>
    static Func<double, double, (int Top, int WaterTop, byte Water)> WmapSampler(object model)
    {
        var method = WmapSurfaceColumnMethod(model.GetType());
        ParameterExpression x = Expression.Parameter(typeof(double)), z = Expression.Parameter(typeof(double));
        var column = Expression.Variable(method.ReturnType);
        var tuple = typeof(ValueTuple<int, int, byte>);
        var body = Expression.Block(new[] { column }, Expression.Assign(column, Expression.Call(Expression.Constant(model), method, x, z)),
            Expression.New(tuple.GetConstructor(new[] { typeof(int), typeof(int), typeof(byte) }),
                Expression.Field(column, "Top"), Expression.Field(column, "WaterTop"), Expression.Field(column, "Water")));
        return Expression.Lambda<Func<double, double, (int, int, byte)>>(body, x, z).Compile();
    }

    // -------------------------------------------------------------------- 1. the snapshot with other flat zones

    static void SnapshotWithOtherZones(Assembly earth, object model)
    {
        var geo = Get(model, "Geometry");
        var fromGeo = geo.GetType().GetMethod("FromGeo", new[] { typeof(double), typeof(double), typeof(double).MakeByRefType(), typeof(double).MakeByRefType() });
        var live = WmapSampler(model);
        // a dry land place away from rivers and the sea: the first of these the built-in model has as land
        double px = double.NaN, pz = double.NaN;
        int top = 0;
        foreach (var (lat, lon) in new[] { (50.2, 10.3), (48.5, 2.9), (52.0, 38.0), (40.0, -100.0), (-25.0, 135.0) })
        {
            var args = new object[] { lat, lon, 0.0, 0.0 };
            fromGeo.Invoke(geo, args);
            var c = live((double)args[2], (double)args[3]);
            if (c.Water == 0 && c.Top > 170) { px = (double)args[2]; pz = (double)args[3]; top = c.Top; break; }
        }
        if (!Check(!double.IsNaN(px), WmapTrunk, "a dry land place in the built-in model for the snapshot check")) return;

        var zonesField = model.GetType().GetField("FlatZones");
        var zoneType = zonesField.FieldType.GetGenericArguments()[0];
        object Zone(int target)
        {
            var zone = Activator.CreateInstance(zoneType);
            Set(zone, "Code", "su0013-contract"); Set(zone, "X", px); Set(zone, "Z", pz); Set(zone, "Radius", 24.0); Set(zone, "Blend", 8.0);
            Set(zone, "TargetTop", target);
            return zone;
        }
        var liveZones = (IList)zonesField.GetValue(model);
        int before = liveZones.Count;

        // a) a snapshot of the model as it is answers as the model does
        var snapshot = WmapSnapshot(model);
        var copy = WmapSampler(snapshot);
        Check(copy(px, pz).Top == top, WmapTrunk, $"a snapshot (MemberwiseClone with its own FlatZones) gives the live model's column ({copy(px, pz).Top} vs {top})");

        // b) a zone added to the live model later moves the live column, not the snapshot's (World Map's reason to copy)
        liveZones.Add(Zone(top + 15));
        bool liveMoved = live(px, pz).Top == top + 15, snapshotKept = copy(px, pz).Top == top;
        liveZones.RemoveAt(liveZones.Count - 1);
        Check(liveMoved, WmapTrunk, "a flat zone in the live model's FlatZones changes the live model's column (TerrainModel.GetColumn reads this.FlatZones)");
        Check(snapshotKept, WmapTrunk, "the same zone added to the live model after the snapshot leaves the snapshot's column as it was");

        // c) the snapshot with another FlatZones list gives other columns, and the live model keeps its own
        var other = (IList)Activator.CreateInstance(zonesField.FieldType);
        other.Add(Zone(top - 9));
        zonesField.SetValue(snapshot, other);
        int snap = copy(px, pz).Top, still = live(px, pz).Top;
        Check(snap == top - 9, WmapTrunk, $"the snapshot with another FlatZones gives another column ({snap}, its zone's {top - 9}; the live model's {top})");
        Check(still == top && ((IList)zonesField.GetValue(model)).Count == before, WmapTrunk, "the live model's column and zone list are unchanged by the snapshot's");
        Console.WriteLine($"behaviour: snapshot at ({px:0}, {pz:0}): live top {top}, live with a zone {(liveMoved ? top + 15 : -1)}, snapshot with its own zone {snap}");
    }

    // -------------------------------------------------------------------- 2. Rivers.segs through World Map's reader

    /// <summary>
    /// World Map's EarthRivers.Reader (Wmap 6136e76, EarthRivers.cs:21-62), reproduced whole: it checks the network once and
    /// returns a reader that reads the private segs again each time it runs, refuses an array of another type, and takes
    /// each segment's half width from HalfWidth(Q), once per distinct discharge. The only change: a problem is returned as
    /// text instead of thrown.
    /// </summary>
    static Func<List<(double X1, double Z1, double X2, double Z2, double HalfWidth, double Q)>> WmapRiverReader(object network, out int count, out string problem)
    {
        count = 0; problem = null;
        var field = network.GetType().GetField("segs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Array Segments() => field?.GetValue(network) as Array;
        var segments = Segments();
        if (segments == null) { problem = "RiverNetwork.segs not found"; return null; }
        var halfWidth = network.GetType().GetMethod("HalfWidth", new[] { typeof(double) });
        if (halfWidth == null) { problem = "RiverNetwork.HalfWidth(double) not found"; return null; }
        var arrayType = segments.GetType();
        var type = arrayType.GetElementType();
        FieldInfo F(string n) => type.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (string n in new[] { "X1", "Z1", "X2", "Z2", "Q" }) if (F(n) == null) { problem = "RiverNetwork.Seg." + n + " not found"; return null; }
        var array = Expression.Parameter(typeof(Array));
        var index = Expression.Parameter(typeof(int));
        var segment = Expression.Variable(type);
        Expression Read(string n) => Expression.Convert(Expression.Field(segment, F(n)), typeof(double));
        var tuple = typeof(ValueTuple<double, double, double, double, double>);
        var body = Expression.Block(new[] { segment },
            Expression.Assign(segment, Expression.ArrayIndex(Expression.Convert(array, arrayType), index)),
            Expression.New(tuple.GetConstructor(new[] { typeof(double), typeof(double), typeof(double), typeof(double), typeof(double) }),
                Read("X1"), Read("Z1"), Read("X2"), Read("Z2"), Read("Q")));
        var read = Expression.Lambda<Func<Array, int, (double, double, double, double, double)>>(body, array, index).Compile();
        count = segments.Length;
        return () =>
        {
            var now = Segments();
            if (now == null || now.GetType() != arrayType) throw new MissingFieldException("RiverNetwork.segs changed type to " + now?.GetType().FullName);
            var widths = new Dictionary<double, double>();
            var result = new List<(double, double, double, double, double, double)>(now.Length);
            for (int i = 0; i < now.Length; i++)
            {
                var (x1, z1, x2, z2, q) = read(now, i);
                if (!widths.TryGetValue(q, out double hw)) widths[q] = hw = Convert.ToDouble(halfWidth.Invoke(network, new object[] { q }), System.Globalization.CultureInfo.InvariantCulture);
                if (double.IsFinite(x1 + z1 + x2 + z2 + hw)) result.Add((x1, z1, x2, z2, hw, q));
            }
            return result;
        };
    }

    static void RiverSegments(Assembly earth, object model)
    {
        var tReach = earth.GetType("EarthMap.Core.RiverReach", true);
        var tNetwork = earth.GetType("EarthMap.Core.RiverNetwork", true);
        var geo = Get(model, "Geometry");
        var fromGeo = geo.GetType().GetMethod("FromGeo", new[] { typeof(double), typeof(double), typeof(double).MakeByRefType(), typeof(double).MakeByRefType() });
        // two courses of 21 vertices west to east, 1000 and 300 m^3/s, falling 2 m a vertex (EarthMapTests' synthetic course,
        // on the standard world's ring), far enough apart that a segment belongs to one of them
        int n = 21;
        var courses = new[] { (Lat: 50.1f, Q: 1000f), (Lat: 50.6f, Q: 300f) };
        var reaches = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tReach));
        var points = new List<List<(double X, double Z)>>();
        foreach (var c in courses)
        {
            var reach = Activator.CreateInstance(tReach);
            float[] lat = new float[n], lon = new float[n];
            short[] level = new short[n];
            for (int k = 0; k < n; k++) { lat[k] = c.Lat; lon[k] = (float)(10.0 + k * 0.02); level[k] = (short)(240 - 2 * k); }
            Set(reach, "Q", c.Q); Set(reach, "Next", -1);
            tReach.GetField("Lat").SetValue(reach, lat); tReach.GetField("Lon").SetValue(reach, lon);
            tReach.GetField("Level").SetValue(reach, level); tReach.GetField("Fixed").SetValue(reach, new bool[n]);
            reaches.Add(reach);
            var line = new List<(double, double)>();
            for (int k = 0; k < n; k++)
            {
                var a = new object[] { (double)lat[k], (double)lon[k], 0.0, 0.0 };
                fromGeo.Invoke(geo, a);
                line.Add(((double)a[2], (double)a[3]));
            }
            points.Add(line);
        }
        Func<double, int> waterTop = l => 165 + (int)Math.Floor(l / 8);
        object network;
        try
        {
            var ctor = tNetwork.GetConstructors().Single(c => c.GetParameters().Length > 5 && c.GetParameters()[2].ParameterType == typeof(double));
            var ps = ctor.GetParameters();
            var args = new object[ps.Length];
            args[0] = reaches; args[1] = geo; args[2] = 100.0; args[3] = 1.5; args[4] = waterTop;
            for (int i = 5; i < ps.Length; i++) args[i] = ps[i].DefaultValue;
            network = ctor.Invoke(args);
        }
        catch (Exception e) { Check(false, WmapTrunk, "a RiverNetwork from two courses (" + (e.InnerException ?? e).Message + ")"); return; }

        var reader = WmapRiverReader(network, out int count, out string problem);
        if (!Check(reader != null, Wmap, "World Map's river reader binds RiverNetwork (segs, the segment's X1, Z1, X2, Z2, Q, HalfWidth(double))" + (problem == null ? "" : ": " + problem))) return;
        var first = reader();

        double Off(List<(double X, double Z)> line, double x, double z)
        {
            double best = double.MaxValue;
            for (int k = 0; k + 1 < line.Count; k++)
            {
                var (ax, az) = line[k]; var (bx, bz) = line[k + 1];
                double dx = bx - ax, dz = bz - az, t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz), 0, 1);
                best = Math.Min(best, Math.Sqrt(Math.Pow(ax + t * dx - x, 2) + Math.Pow(az + t * dz - z, 2)));
            }
            return best;
        }
        double Length(List<(double X, double Z)> line) => Enumerable.Range(0, line.Count - 1).Sum(k => Math.Sqrt(Math.Pow(line[k + 1].X - line[k].X, 2) + Math.Pow(line[k + 1].Z - line[k].Z, 2)));

        // each segment on one course, with that course's discharge, and its width that discharge's (World Map takes it per Q)
        double worst = 0;
        var length = new double[courses.Length];
        bool ownQ = true, ownWidth = true;
        foreach (var s in first)
        {
            int c = Off(points[0], s.X1, s.Z1) <= Off(points[1], s.X1, s.Z1) ? 0 : 1;
            worst = Math.Max(worst, Math.Max(Off(points[c], s.X1, s.Z1), Off(points[c], s.X2, s.Z2)));
            length[c] += Math.Sqrt(Math.Pow(s.X2 - s.X1, 2) + Math.Pow(s.Z2 - s.Z1, 2));
            ownQ &= Math.Abs(s.Q - courses[c].Q) < 1e-3;
            ownWidth &= Math.Abs(s.HalfWidth - Convert.ToDouble(tNetwork.GetMethod("HalfWidth", new[] { typeof(double) }).Invoke(network, new object[] { (double)courses[c].Q }))) < 1e-9;
        }
        var widths = first.Select(s => s.HalfWidth).Distinct().ToList();
        Check(first.Count == count && count > 0, Wmap, $"RiverNetwork.segs holds the laid courses, read through World Map's reader ({count} segments)");
        Check(worst < 2, Wmap, $"every segment's ends lie on its course (at most {worst:0.00} blocks off)");
        Check(Enumerable.Range(0, courses.Length).All(c => Math.Abs(length[c] - Length(points[c])) / Length(points[c]) < 0.02), Wmap,
            $"the segments cover both courses ({length[0]:0} of {Length(points[0]):0}, {length[1]:0} of {Length(points[1]):0} blocks)");
        Check(ownQ, Wmap, "each segment's Q is its own course's discharge (1000 and 300)");
        Check(ownWidth && widths.Count == 2 && widths.All(w => w > 0), Wmap, $"each segment's half width is HalfWidth of its own discharge, two widths ({string.Join(", ", widths.Select(w => w.ToString("0.0")))})");

        // the reader reads segs again when it runs (World Map keeps the reader and runs it later): an array put in its place
        // is what the next read returns
        var field = tNetwork.GetField("segs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var original = (Array)field.GetValue(network);
        var shorter = Array.CreateInstance(original.GetType().GetElementType(), original.Length / 2);
        Array.Copy(original, shorter, shorter.Length);
        field.SetValue(network, shorter);
        int again = reader().Count;
        field.SetValue(network, original);
        Check(again == shorter.Length, Wmap, $"the reader reads segs again each time it runs ({again} after the array was replaced by one of {shorter.Length})");
        Console.WriteLine($"behaviour: two river courses as {count} segments (ends at most {worst:0.00} off), half widths {string.Join(" and ", widths.Select(w => w.ToString("0.0")))}; re-read {again} of {shorter.Length}");
    }
}
