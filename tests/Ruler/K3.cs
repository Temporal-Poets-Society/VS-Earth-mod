using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;
using HarmonyLib;
using Column = EarthMap.Core.TerrainModel.Column;

namespace EarthRuler;

/// <summary>Independent B captures for K3 M2 and M5. No candidate-to-forwarder oracle.</summary>
public static class K3
{
    public const int Version = 1;
    const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
    const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    sealed class Failure(string message) : Exception(message);
    static void Check(bool ok, string why) { if (!ok) throw new Failure(why); }
    static string D(double d) => "d:" + BitConverter.DoubleToInt64Bits(d).ToString("X16");
    static string Value(object v)
    {
        if (v == null) return "null";
        if (v is double d) return D(d);
        if (v is float f) return "f:" + BitConverter.SingleToInt32Bits(f).ToString("X8");
        if (v is bool b) return b ? "true" : "false";
        if (v is Delegate) return "callback"; // field presence; callback behavior is recorded separately
        if (v is Enum) return v + ":" + Convert.ToInt64(v);
        if (v is string s) return s;
        if (v.GetType().IsPrimitive) return Convert.ToString(v, CultureInfo.InvariantCulture);
        if (v is IEnumerable a) return "[" + string.Join(";", a.Cast<object>().Select(Value)) + "]";
        return "{" + string.Join(";", Members(v)) + "}";
    }
    // Include every public field AND readable property, sorted ordinally. Nested Data uses instance metadata:
    // moving FlagNarrow between owners must not introduce a spurious behavioral difference.
    static IEnumerable<string> Members(object v, bool constants = false) => v.GetType().GetMembers(PublicInstance | (constants ? BindingFlags.Static : 0))
        .Where(m => m is FieldInfo || m is PropertyInfo p && p.CanRead && p.GetIndexParameters().Length == 0)
        .OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => m.Name + "=" + Value(m is FieldInfo f ? f.GetValue(v) : ((PropertyInfo)m).GetValue(v)));
    static string Fields(object v) => string.Join(";", v.GetType().GetFields(PublicInstance)
        .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + "=" + Value(f.GetValue(v))));
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    static MethodInfo head, seep, share, factory, settle;
    static bool wholeHead, wholeSeep, wholeShare, wholeSettle;
    static MethodInfo One(Type t, string name, Type[] signature) => t.GetMethods(PublicStatic)
        .SingleOrDefault(m => m.Name == name && !m.IsGenericMethod && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(signature));
    static MethodInfo Forms(string name, Type[] whole, Type[] narrow)
    {
        var a = One(typeof(StreamSprings), name, whole); var b = One(typeof(StreamSprings), name, narrow);
        Check(a == null || b == null, "M2 both " + name + " forms exist");
        Check(a != null || b != null, "M2 no supported " + name + " form");
        Console.WriteLine("M2 bound " + (a ?? b)); return a ?? b;
    }
    static void Bind()
    {
        var col = typeof(Func<double, double, Column>); var frost = typeof(Func<double, double, double, bool>);
        var oi = typeof(int).MakeByRefType(); var table = typeof(StreamSprings.TableAt);
        head = Forms("PlanHead", new[] { typeof(TerrainModel), typeof(int), typeof(double), typeof(double), typeof(double), typeof(bool) },
            new[] { col, typeof(double), typeof(RiverNetwork), frost, typeof(int), typeof(double), typeof(double), typeof(double), typeof(bool) });
        seep = Forms("PlanSeep", new[] { typeof(TerrainModel), typeof(int), typeof(int), table, oi, oi, oi },
            new[] { col, frost, typeof(int), typeof(int), table, oi, oi, oi });
        share = Forms("SeepShare", new[] { typeof(WaterTable), typeof(double), typeof(double) }, new[] { typeof(double), typeof(double), typeof(double) });
        wholeHead = head.GetParameters()[0].ParameterType == typeof(TerrainModel);
        wholeSeep = seep.GetParameters()[0].ParameterType == typeof(TerrainModel);
        wholeShare = share.GetParameters()[0].ParameterType == typeof(WaterTable);
        var fs = new[] { typeof(LakeOutlineData), typeof(EarthGeometry), typeof(bool), typeof(Func<double, double, bool>), typeof(Func<double, double, bool>), typeof(bool) };
        var old = One(typeof(RiverOutlineData), "Layer", fs); var moved = One(typeof(LakeOutlineLayer), "FromRivers", fs);
        Check(old != null || moved != null, "M5 no supported outline factory");
        // K3-F deliberately retains the old forwarder. Never call it when the new owner exists.
        factory = moved ?? old;
        if (old != null && moved != null)
        {
            var il = PatchProcessor.GetOriginalInstructions(old);
            Check(il.Count(i => i.operand is MethodInfo) == 1 && il.Any(i => Equals(i.operand, moved))
                && il.All(i => i.opcode.FlowControl is System.Reflection.Emit.FlowControl.Next or System.Reflection.Emit.FlowControl.Call or System.Reflection.Emit.FlowControl.Return),
                "M5 both factories exist but Layer is not a forwarder");
        }
        Console.WriteLine("M5 bound " + factory.DeclaringType.Name + "." + factory + (old != null && moved != null ? " (old forwarder present; not measured)" : ""));
        settle = One(typeof(TerrainModel), "SettleSteps", new[] { typeof(Column[]), typeof(int), typeof(int), typeof(bool) });
        wholeSettle = settle != null;
        if (!wholeSettle) settle = One(typeof(RiverSettling), "Settle", new[] { typeof(Column[]), typeof(int), typeof(int), typeof(SettleRules).MakeByRefType() });
        Check(settle != null, "M5 no supported settling form"); Console.WriteLine("M5 bound " + settle);
    }

    [ThreadStatic] static bool active, skipColumnEntry, skipFrozenEntry;
    [ThreadStatic] static List<string> trace;
    [ThreadStatic] static Func<double, double, Column> fixture;
    [ThreadStatic] static bool fixtureFrozen;
    static bool ColumnPrefix(double __0, double __1, ref Column __result)
    {
        if (!active) return true;
        if (skipColumnEntry) skipColumnEntry = false; else trace.Add("column " + D(__0) + " " + D(__1));
        if (fixture == null) return true;
        __result = fixture(__0, __1); return false;
    }
    static bool FrozenPrefix(double __0, double __1, double __2, ref bool __result)
    {
        if (!active) return true;
        if (skipFrozenEntry) skipFrozenEntry = false; else trace.Add("frozen " + D(__0) + " " + D(__1) + " " + D(__2));
        if (fixture == null) return true;
        __result = fixtureFrozen; return false;
    }
    static readonly Harmony harmony = new("earthruler.k3.trace");
    static void Watch()
    {
        harmony.Patch(typeof(TerrainModel).GetMethod("GetColumn", new[] { typeof(double), typeof(double) }),
            prefix: new HarmonyMethod(typeof(K3), nameof(ColumnPrefix)));
        harmony.Patch(typeof(TerrainModel).GetMethod("FrozenAllYear", new[] { typeof(double), typeof(double), typeof(double) }),
            prefix: new HarmonyMethod(typeof(K3), nameof(FrozenPrefix)));
    }
    static Func<double, double, Column> ColumnAt(TerrainModel m) => (x, z) =>
    {
        trace.Add("column " + D(x) + " " + D(z)); skipColumnEntry = true; return m.GetColumn(x, z);
    };
    static Func<double, double, double, bool> FrozenAt(TerrainModel m) => (x, z, y) =>
    {
        trace.Add("frozen " + D(x) + " " + D(z) + " " + D(y)); skipFrozenEntry = true; return m.FrozenAllYear(x, z, y);
    };
    static T Traced<T>(Func<T> body, out string calls)
    {
        Check(!active, "M2 nested ruler call"); trace = new(); active = true;
        try { return body(); }
        finally { active = false; skipColumnEntry = skipFrozenEntry = false; calls = string.Join("|", trace); trace = null; }
    }
    static StreamSprings.HeadPlan Head(TerrainModel m, int id, double x, double z, double q, bool rapid, out string calls)
        => Traced(() => (StreamSprings.HeadPlan)Binders.Invoke(head, null, wholeHead
            ? new object[] { m, id, x, z, q, rapid }
            : new object[] { ColumnAt(m), m.MetresPerBlock, m.Rivers, FrozenAt(m), id, x, z, q, rapid }), out calls);
    static string Seep(TerrainModel m, int x, int z, StreamSprings.TableAt table, out string calls, out StreamSprings.SeepResult result)
    {
        StreamSprings.TableAt wrapped = (int px, int pz, out int y, out bool open) =>
        {
            trace.Add("table " + px + " " + pz);
            bool ok = table(px, pz, out y, out open);
            trace.Add("table-result " + Value(ok) + " " + y + " " + Value(open)); return ok;
        };
        object[] args = wholeSeep ? new object[] { m, x, z, wrapped, 0, 0, 0 }
            : new object[] { ColumnAt(m), FrozenAt(m), x, z, wrapped, 0, 0, 0 };
        result = Traced(() => (StreamSprings.SeepResult)Binders.Invoke(seep, null, args), out calls);
        return Value(result) + " top=" + args[^3] + " y=" + args[^2] + " dir=" + args[^1];
    }
    static double Share(WaterTable rules, double precip, double aridity)
    {
        if (wholeShare) return (double)Binders.Invoke(share, null, rules, precip, aridity);
        // The narrowed form takes no rules: a missing table is the adapter's refusal (EarthSprings), not testable here.
        if (rules == null) return 0;
        // NaN and arid get a full surplus, so only SeepShare's own guard can refuse them (Gemini's K3 review P1).
        bool refused = double.IsNaN(aridity) || aridity < StreamSprings.SeepMinAridity;
        return (double)Binders.Invoke(share, null, refused ? rules.SurplusFullMm : rules.Surplus(precip, aridity), rules.SurplusFullMm, aridity);
    }

    static readonly (string Name, double Lat, double Lon)[] Places =
    {
        ("Oberland-west", 46.84791666666667, 7.702083333333333),
        ("Oberland-east", 46.84791666666667, 7.827083333333333),
        ("Gauja", 57.17, 24.85), ("Riga", 56.97, 24.09),
        ("Rhine-falls", 47.677, 8.615), ("Hardanger", 60.25, 6.5),
        ("Sahara", 24, 15), ("Greenland", 75, -40), ("ocean", 0, -30),
    };
    static (int X, int Z) Point(TerrainModel m, double lat, double lon)
    {
        m.Geometry.FromGeo(lat, lon, out double x, out double z); return ((int)Math.Floor(m.Geometry.WrapX(x)), (int)Math.Floor(z));
    }
    static IEnumerable<(string Name, int CX, int CZ)> Windows(TerrainModel m)
    {
        foreach (var p in Places)
        {
            var (x, z) = Point(m, p.Lat, p.Lon);
            // Listed 3x3 chunk windows, not a discovery pass that can silently stop early.
            for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) yield return (p.Name, (x >> 5) + i, (z >> 5) + j);
        }
    }
    static Column Land(double x, double z) => new() { Top = 100 - (int)x, Elev = 1000 - 20 * x, IceBottom = int.MaxValue, WaterTop = -1 };
    static StreamSprings.TableAt SyntheticTable(TerrainModel m, int mode) => (int x, int z, out int y, out bool open) =>
    {
        y = mode == 1 ? int.MinValue : m.GetColumn(x, z).Top - (int)((uint)(x * 73856093 ^ z * 19349663) % 3);
        open = mode == 2; return mode != 3;
    };
    static void SpringsPlans(TerrainModel m, EarthParams p, string mod, StreamWriter w)
    {
        var rules = new WaterTable(File.ReadAllText(Path.Combine(mod, "assets/earth/config/water-table-v1.json")));
        var skips = new HashSet<StreamSprings.Skip>(); var rapids = new HashSet<bool>(); var seeps = new HashSet<StreamSprings.SeepResult>();
        void H(string label, int id, double x, double z, double q, bool rapid)
        {
            var plan = Head(m, id, x, z, q, rapid, out string calls);
            skips.Add(plan.Skip); if (plan.Skip == StreamSprings.Skip.None) rapids.Add(plan.Rapid);
            w.WriteLine("M2 PlanHead " + label + " x=" + D(x) + " z=" + D(z) + " rapid=" + Value(rapid) + " " + Fields(plan)); w.WriteLine("M2 head-trace " + calls);
        }
        void S(string label, int x, int z, StreamSprings.TableAt table)
        {
            string value = Seep(m, x, z, table, out string calls, out var result); seeps.Add(result);
            w.WriteLine("M2 PlanSeep " + label + " " + x + " " + z + " " + value); w.WriteLine("M2 seep-trace " + calls);
        }
        // Supplemental controlled inputs make rare branches finite, even for rows whose real heads cannot lie in a gutter.
        // Prefix substitutes only during this thread's own planner call; production-window measurements below use real columns.
        var rivers = m.Rivers;
        try
        {
            m.Rivers = null;
            foreach (string kind in new[] { "land", "gutter", "water", "ice", "frozen" })
            {
                fixtureFrozen = kind == "frozen";
                fixture = (x, z) => { var c = Land(x, z); c.Gutter = kind == "gutter"; if (kind == "water") c.Water = 1; if (kind == "ice") c.IceBottom = 0; return c; };
                foreach (bool rapid in new[] { false, true }) H("fixture-" + kind, -1, 0, 0, 1000000, rapid);
            }
            foreach (string kind in new[] { "land", "water", "flat", "near-water", "frozen" })
            {
                fixtureFrozen = kind == "frozen";
                fixture = (x, z) => { var c = Land(x, z); if (kind == "flat") c.Top = 100; if (kind == "water" || kind == "near-water" && x == -2 && z == -2) c.Water = 1; return c; };
                for (int mode = 0; mode < 4; mode++) S("fixture-" + kind + "-table" + mode, 0, 0, SyntheticTable(m, mode));
            }
        }
        finally { fixture = null; fixtureFrozen = false; m.Rivers = rivers; }
        // A drawn river is witnessed using a real course coordinate, not a fabricated network answer.
        if (rivers != null)
        {
            foreach (var reach in rivers.Reaches.Take(100))
            {
                var (x, z) = Point(m, reach.Lat[0], reach.Lon[0]);
                var plan = Head(m, -2, x, z, reach.Q, true, out _);
                if (plan.Skip != StreamSprings.Skip.DrawnRiver) continue;
                H("drawn-course", -2, x, z, reach.Q, true); break;
            }
        }
        using var hs = m.Data.OpenOptional(StreamHeads.FileName) ?? throw new ProbeDataMissing(StreamHeads.FileName);
        var heads = StreamHeads.Read(hs); var tableAt = new Springs.OfflineTable(m, p, rules);
        foreach (var window in Windows(m))
        {
            int x0 = window.CX * 32, z0 = window.CZ * 32, r = StreamSprings.SnapRadius(m.MetresPerBlock);
            w.WriteLine($"M2 window {window.Name} {window.CX} {window.CZ} radius={r}");
            var near = new List<(StreamHeads.Head Head, double X, double Z)>();
            StreamSprings.HeadsNear(heads, m.Geometry, x0-r-1, z0-r-1, x0+33+r, z0+33+r, near, new());
            foreach (var h in near.OrderBy(h => h.Head.Id)) foreach (bool rapid in new[] { false, true })
                H("window-" + window.CX + "," + window.CZ, h.Head.Id, m.Geometry.WrapX(h.X), h.Z, heads.Discharge(h.Head.Class), rapid);
            var g = m.Geometry.ToGeo(x0 + 16, z0 + 16);
            if (g.InGutter || g.BeyondPole) continue;
            var climate = m.Data.SampleClimate(g.Lat, g.Lon); double sh = Share(rules, climate.Precip, climate.Aridity);
            ulong hash = StreamSprings.ChunkHash(p.NoiseSeed, window.CX, window.CZ); int tries = StreamSprings.SeepTries(sh, hash);
            w.WriteLine($"M2 tries {hash:X16} {D(sh)} {tries}");
            for (int i = 0; i < tries; i++)
            {
                StreamSprings.SeepColumn(hash, i, out int lx, out int lz); int x = x0 + lx, z = z0 + lz;
                S("production-" + i, x, z, tableAt.At);
                for (int mode = 0; mode < 4; mode++) S("synthetic-" + i + "-table" + mode, x, z, SyntheticTable(m, mode));
            }
        }
        // These two data identities are pinned separately from window enumeration (including q from their actual class).
        foreach (var pin in Springs.Heads)
        {
            var found = new List<StreamHeads.Head>(); heads.Find(pin.Lat-.01, pin.Lat+.01, pin.Lon-.01, pin.Lon+.01, found);
            var h = found.Single(h => h.Id == pin.Id); m.Geometry.FromGeo(h.Lat, h.Lon, out double x, out double z);
            foreach (bool rapid in new[] { false, true }) H("pin-" + pin.Id, h.Id, m.Geometry.WrapX(x), z, heads.Discharge(h.Class), rapid);
        }
        foreach (var kind in Enum.GetValues<StreamSprings.Skip>()) Check(skips.Contains(kind), "M2 no " + kind + " witness");
        foreach (bool rapid in new[] { false, true }) Check(rapids.Contains(rapid), "M2 no Rapid=" + rapid + " witness");
        foreach (var kind in Enum.GetValues<StreamSprings.SeepResult>()) Check(seeps.Contains(kind), "M2 no " + kind + " witness");
        Console.WriteLine("M2 witnesses: all Skip, both placed Rapid, all SeepResult; pinned Oberland heads included");
        bool positive = false; var refusals = new HashSet<string>();
        foreach (bool missing in new[] { false, true })
            foreach (double precip in new[] { double.NaN, -100.0, 0, 1, 100, 1000, 1000000 })
                foreach (double aridity in new[] { double.NaN, -1, 0, .199999, .2, .5, 1, 10, 1000000 })
                {
                    double v = Share(missing ? null : rules, precip, aridity);
                    w.WriteLine("M2 SeepShare " + missing + " " + D(precip) + " " + D(aridity) + " " + D(v));
                    if (v > 0) positive = true;
                    bool refused = double.IsNaN(aridity) || aridity < StreamSprings.SeepMinAridity;
                    // Every refused point, not one of them: a guard on the wrong bound still answers zero somewhere.
                    if (!missing && refused) Check(v == 0, "M2 SeepShare refusal answered " + D(v) + " at aridity " + D(aridity));
                    if (v == 0) refusals.Add(missing ? "null-rules" : double.IsNaN(aridity) ? "NaN-aridity" : refused ? "arid" : "zero-surplus");
                }
        Check(positive, "M2 no positive SeepShare witness");
        // Narrowed SeepShare takes no rules: its null-rules zero is the ruler's own, so it is no witness (Gemini, R0b2 review).
        var reasons = wholeShare ? new[] { "null-rules", "NaN-aridity", "arid", "zero-surplus" } : new[] { "NaN-aridity", "arid", "zero-surplus" };
        foreach (string reason in reasons) Check(refusals.Contains(reason), "M2 no " + reason + " witness");
        Console.WriteLine("M2 SeepShare witnesses: positive, " + string.Join(", ", reasons));
    }

    static LakeOutlineLayer Layer(LakeOutlineData d, EarthGeometry g, bool drop, Func<double, double, bool> course, Func<double, double, bool> keep, bool only)
        => (LakeOutlineLayer)Binders.Invoke(factory, null, d, g, drop, course, keep, only);
    // A real-format independent EMRO fixture: a narrow dead-end canal leaving a wide water.
    static byte[] OutlineFixture(int version)
    {
        var b = new List<byte>();
        void Var(ulong n) { while (n >= 128) { b.Add((byte)(n | 128)); n >>= 7; } b.Add((byte)n); }
        void Zig(long n) => Var((ulong)((n << 1) ^ (n >> 63)));
        Var(2);
        foreach (var (flag, xy) in new[] { (0, new[] { 100,100,2000,100,2000,2000,100,2000 }), (16, new[] { 1990,1500,3000,1500,3000,1540,1990,1540 }) })
        {
            Zig(0); Var((ulong)flag); Var(1); Var(4); int x = 0, y = 0;
            for (int i = 0; i < xy.Length; i += 2) { Zig(xy[i]-x); Zig(xy[i+1]-y); x = xy[i]; y = xy[i+1]; }
        }
        using var body = new MemoryStream(); using (var br = new BrotliStream(body, CompressionLevel.Optimal, true)) br.Write(b.ToArray());
        using var file = new MemoryStream(); using var w = new BinaryWriter(file);
        w.Write("EMRO"u8.ToArray()); foreach (int i in new[] { version, 24000, 1, 360, 180 }) w.Write(i);
        var states = Enumerable.Repeat((byte)255, 360*180).ToArray(); states[(50+90)*360+10+180] = 1; w.Write(states);
        w.Write(24 + states.Length + 8); w.Write((int)body.Length); w.Write(body.ToArray()); w.Flush(); return file.ToArray();
    }
    static void Outlines(TerrainModel m, string mod, string store, StreamWriter w, List<string> inputs)
    {
        // Prove callback liveness through the constructor directly first; the measured factory below has B as oracle.
        var fixtureData = RiverOutlineData.Read(OutlineFixture(3));
        var a = new LakeOutlineLayer(fixtureData, m.Geometry, 4, 32, 16, true, (_, _) => false, (_, _) => true);
        var b = new LakeOutlineLayer(fixtureData, m.Geometry, 4, 32, 16, true, (_, _) => false, null);
        double lat = 50 + 1520 / 24000.0, lon = 10 + 2500 / 24000.0;
        Check(a.At(lat, lon).Inside != b.At(lat, lon).Inside, "M5 callback never mattered");
        Console.WriteLine("M5 witness: keepWhere changes a layer answer (independent fixture, direct constructor)");
        var data = new List<(string Name, LakeOutlineData Data)>();
        var available = new List<int>();
        for (int version = 1; version <= 5; version++)
        {
            string name = RiverOutlineData.FileName(version);
            var paths = new[] { Path.Combine(mod, "earthdata", name), store == null ? "" : Path.Combine(store, "glo90", name) };
            string path = paths.FirstOrDefault(File.Exists);
            if (path == null)
            {
                using var embedded = typeof(TerrainModel).Assembly.GetManifestResourceNames().Contains("EarthMap.earthdata." + name)
                    ? typeof(TerrainModel).Assembly.GetManifestResourceStream("EarthMap.earthdata." + name) : null;
                if (embedded != null) { using var ms = new MemoryStream(); embedded.CopyTo(ms); Add(ms.ToArray()); }
                else w.WriteLine("M5 offline-version " + version + " absent");
            }
            else Add(File.ReadAllBytes(path));
            void Add(byte[] bytes)
            {
                var d = RiverOutlineData.Read(bytes); Check(d.Version == version, "M5 outline file version differs");
                inputs.Add("read k3/outlines/" + name + " " + Sha(bytes)); available.Add(version); data.Add(("file-" + version, d));
            }
            // Exercise every readable schema even when that release's actual bytes are unavailable offline.
            data.Add(("fixture-" + version, RiverOutlineData.Read(OutlineFixture(version))));
        }
        Check(available.Count > 0, "M5 no offline outline data"); Console.WriteLine("M5 offline outline files: " + string.Join(",", available) + "; fixtures 1-5");
        var points = Places.Select(p => (p.Lat, p.Lon)).Concat(new[] { (lat, lon), (50.0, 10.0), (50.000001, 10.0), (57.0, 24.09) }).ToArray();
        foreach (var (name, d) in data)
            foreach (bool drop in new[] { false, true }) foreach (int course in new[] { 0, 1, 2 })
                foreach (bool keep in new[] { false, true }) foreach (bool only in new[] { false, true })
                {
                    var calls = new List<(int Thread, string Text)>(); object gate = new();
                    bool C(double x, double z)
                    {
                        lock (gate) calls.Add((Environment.CurrentManagedThreadId, "course " + D(x) + " " + D(z)));
                        return course == 1 ? m.CourseDrawsAt(x, z) : ((long)Math.Floor(x*24000) ^ (long)Math.Floor(z*24000)) % 3 == 0;
                    }
                    bool K(double x, double z)
                    {
                        lock (gate) calls.Add((Environment.CurrentManagedThreadId, "keep " + D(x) + " " + D(z)));
                        return true;
                    }
                    var layer = Layer(d, m.Geometry, drop, course == 0 ? null : C, keep ? K : null, only);
                    string label = name + " drop=" + drop + " course=" + course + " keep=" + keep + " only=" + only;
                    w.WriteLine("M5 factory " + label + " {" + string.Join(";", Members(layer, true)) + "}");
                    foreach (var point in points)
                    {
                        var hit = layer.At(point.Item1, point.Item2);
                        w.WriteLine("M5 query " + D(point.Item1) + " " + D(point.Item2) + " At=" + Fields(hit)
                            + " WholeArea=" + D(layer.WholeArea(hit)) + " TileSideDistance=" + D(layer.TileSideDistance(point.Item1, point.Item2)));
                    }
                    bool parallel = calls.Select(c => c.Thread).Distinct().Count() > 1;
                    var texts = calls.Select(c => c.Text); if (parallel) texts = texts.OrderBy(c => c, StringComparer.Ordinal);
                    w.WriteLine("M5 callback-trace " + (parallel ? "sorted-multiset" : "ordered"));
                    foreach (string call in texts) w.WriteLine("M5 callback " + call);
                    if (parallel) Console.WriteLine("M5 callbacks on several threads; sorted multiset: " + label);
                }
    }

    static void Settling(TerrainModel m, StreamWriter w)
    {
        var changed = new HashSet<bool>();
        void Area(string name, double x0, double z0, int size, int margin)
        {
            var cols = new Column[size*size];
            for (int z = 0; z < size; z++) for (int x = 0; x < size; x++) cols[z*size+x] = m.GetColumn(x0+x, z0+z);
            foreach (bool rivers in new[] { false, true })
            {
                var result = (Column[])cols.Clone();
                Binders.Invoke(settle, null, wholeSettle ? new object[] { result, size, size, rivers } : new object[] { result, size, size, new SettleRules(rivers) });
                int count = 0;
                for (int i = 0; i < cols.Length; i++) if (Fields(cols[i]) != Fields(result[i])) count++;
                if (count > 0) changed.Add(rivers);
                w.WriteLine($"M5 settling {name} layout={m.Rivers?.PoolLayout ?? 0} x0={D(x0)} z0={D(z0)} size={size} margin={margin} rivers={rivers} changed={count}");
                for (int i = 0; i < result.Length; i++) w.WriteLine("M5 column " + i + " " + Fields(result[i]));
            }
        }
        // EarthMapTests.CheckRiverFalls uses the placed lip (not its catalogue location), including fractional corners.
        // These three names are fixed, not a search that stops on the first successful candidate.
        if (m.Rivers != null)
            foreach (var f in m.Rivers.Falls.Where(f => f.Name is "Rhine Falls" or "Niagara Falls" or "Victoria Falls"))
            {
                int half = (int)(m.Rivers.HalfWidth(f.Q) + 48);
                Area(f.Name, f.X-half, f.Z-half, 2*half, 0);
            }
        // Production 64/16 and 48/8; EarthMapTests E=24, area half=40 => E=105,
        // RiverCheck half=40 => n=80; StreamsTests chunk margin=20 =>72.
        foreach (var place in Places.Take(6))
        {
            var (cx, cz) = Point(m, place.Lat, place.Lon);
            foreach (var (size, margin) in new[] { (64,16), (48,8), (24,0), (105,12), (80,0), (72,20) })
            {
                int x0 = (cx >> 5) * 32 - margin, z0 = (cz >> 5) * 32 - margin;
                if (margin == 0 || size == 105) { x0 = cx - size/2; z0 = cz - size/2; }
                Area(place.Name, x0, z0, size, margin);
            }
        }
        foreach (bool rivers in new[] { false, true }) Check(changed.Contains(rivers), "M5 settling changed nothing (rivers=" + rivers + ")");
        Console.WriteLine("M5 witnesses: settling changes complete model columns for both booleans; layout=" + (m.Rivers?.PoolLayout ?? 0));
    }
    static void Compare(string baseline, string output)
    {
        using var a = File.OpenText(baseline); using var b = File.OpenText(output); int line = 0; string check = "K3 record";
        while (true)
        {
            string x = a.ReadLine(), y = b.ReadLine(); line++;
            if (x?.StartsWith("M2 PlanHead ") == true) check = "M2 PlanHead";
            if (x?.StartsWith("M2 PlanSeep ") == true) check = "M2 PlanSeep";
            if (x?.StartsWith("M2 SeepShare ") == true) check = "M2 SeepShare";
            if (x?.StartsWith("M2 tries ") == true) check = "M2 SeepShare/SeepTries";
            if (x?.StartsWith("M5 factory ") == true) check = "M5 outline factory";
            if (x?.StartsWith("M5 settling ") == true) check = "M5 settling";
            if (x != y) throw new Failure(check + " differs from B at line " + line);
            if (x == null) break;
        }
    }
    public static int Run(string mod, string store, string paramsFile, string output, string baseline = null)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        File.Delete(output); File.Delete(output + ".sources"); File.Delete(output + ".partial");
        var sources = new ProbeSources(mod, store); TerrainModel m = null;
        try
        {
            Bind(); Watch(); FineElevation.FetchAllowed = true; FineElevation.BuiltInOnly = false;
            var p = Program.LoadParams(paramsFile); m = sources.Build(p); Probe.Live(m, p).Healthy();
            var inputs = new List<string>();
            using (var w = new StreamWriter(output + ".partial", false, new UTF8Encoding(false), 65536) { NewLine = "\n" })
            {
                w.WriteLine("k3 " + Version); w.WriteLine("params " + Convert.ToBase64String(Encoding.UTF8.GetBytes(ParamsText.Write(p))));
                SpringsPlans(m, p, mod, w); Outlines(m, mod, store, w, inputs); Settling(m, w);
                Probe.Live(m, p).Healthy();
                inputs.AddRange(sources.Read.Select(r => "read " + r.Path + " " + r.Sha256));
                inputs.Add("read k3/water-table-v1.json " + Sha(File.ReadAllBytes(Path.Combine(mod, "assets/earth/config/water-table-v1.json"))));
                inputs.Sort(StringComparer.Ordinal); w.WriteLine("inputs " + inputs.Count + " " + Sha(Encoding.UTF8.GetBytes(string.Join("\n", inputs))));
            }
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            // Compare only after all positive witnesses; no successful output survives a failed check.
            if (baseline != null) Compare(baseline, output + ".partial");
            File.Move(output + ".partial", output); File.WriteAllText(output + ".sources", string.Join("\n", inputs) + "\n", new UTF8Encoding(false));
            Console.WriteLine(Program.Sha(output) + " " + output + " (" + timer.ElapsedMilliseconds + " ms)"); return 0;
        }
        catch (Exception e)
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")");
            if (e is ProbeDataMissing) throw;
            Console.WriteLine("FAIL k3 ruler: " + e); return 1;
        }
        finally { active = false; fixture = null; harmony.UnpatchAll(harmony.Id); FineElevation.FetchAllowed = false; FineElevation.BuiltInOnly = false; File.Delete(output + ".partial"); }
    }
}
