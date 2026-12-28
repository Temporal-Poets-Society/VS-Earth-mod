using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using EarthMap.Core;
using EarthMap.Probing;
using HarmonyLib;

namespace EarthRuler;

/// <summary>SU-0013 K2-R0: independent reflection probes over the candidate, one process per matrix row.</summary>
public static class K2
{
    public const int Version = 1;
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const int Workers = 8, Rounds = 20;
    sealed class Failure(string message) : Exception(message);
    static void Check(bool ok, string message) { if (!ok) throw new Failure(message); }
    static Type T(string name) => typeof(TerrainModel).Assembly.GetType("EarthMap.Core." + name, true);
    static object Get(object o, string name) => o.GetType().GetField(name, Any) is { } f ? f.GetValue(o)
        : (o.GetType().GetProperty(name, Any) ?? throw new Failure("missing " + o.GetType().Name + "." + name)).GetValue(o);
    static void Set(object o, string name, object value)
    {
        if (o.GetType().GetField(name, Any) is { } f) f.SetValue(o, value);
        else (o.GetType().GetProperty(name, Any) ?? throw new Failure("missing " + name)).SetValue(o, value);
    }
    static object Call(object o, string name, params object[] args) => Binders.Invoke(o.GetType().GetMethods(Any)
        .Single(m => m.Name == name && m.GetParameters().Length == args.Length), o, args);
    static object Static(string type, string name, params object[] args) => Binders.Invoke(T(type).GetMethods(Any)
        .Single(m => m.Name == name && m.GetParameters().Length == args.Length), null, args);
    static object Store(string name, object model, params object[] args) => Binders.StoreCall(name, model, args);
    static object Direct(object model, double x, double z) => Call(model, "GetColumn", x, z);
    static object Clone(object o) => Binders.Invoke(typeof(object).GetMethod("MemberwiseClone", Any), o);
    static void Flags(bool fetch, bool sweep)
    {
        T("FineElevation").GetProperty("FetchAllowed").SetValue(null, fetch);
        T("FineElevation").GetProperty("BuiltInOnly").SetValue(null, sweep);
    }

    static int publicationSites, publications;
    static FieldInfo liveFine;
    static bool IsPublish(CodeInstruction i) => i.operand is MethodInfo m && m.Name == "AddOrUpdate"
        && m.DeclaringType.IsGenericType && m.DeclaringType.GetGenericTypeDefinition() == typeof(System.Runtime.CompilerServices.ConditionalWeakTable<,>)
        && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == T("ColumnStore");
    // Observe the value on the evaluation stack immediately before CWT.AddOrUpdate, without changing its arguments.
    // A race stress alone cannot deterministically catch a one-instruction unsafe-publication window.
    static IEnumerable<CodeInstruction> ObservePublication(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var i in instructions)
        {
            if (IsPublish(i))
            {
                var dup = new CodeInstruction(OpCodes.Dup);
                dup.labels.AddRange(i.labels); i.labels.Clear();
                dup.blocks.AddRange(i.blocks); i.blocks.Clear();
                yield return dup;
                yield return new CodeInstruction(OpCodes.Call, typeof(K2).GetMethod(nameof(BeforePublish), Any));
                Interlocked.Increment(ref publicationSites);
            }
            yield return i;
        }
    }
    static void BeforePublish(object value)
    {
        Check(liveFine.GetValue(value) is Func<bool>, "M8 unsafe publication: hasFine is null before stores.AddOrUpdate");
        Interlocked.Increment(ref publications);
    }
    static void WatchPublication()
    {
        var type = T("ColumnStore");
        liveFine = type.GetField("hasFine", Any);
        Check(liveFine?.FieldType == typeof(Func<bool>), "M8 publication: missing live hasFine field");
        var harmony = new Harmony("earthruler.k2.publication");
        foreach (var method in type.GetMethods(Any).Cast<MethodBase>().Concat(type.GetConstructors(Any)))
        {
            if (method.GetMethodBody() == null || !PatchProcessor.GetOriginalInstructions(method).Any(IsPublish)) continue;
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(K2).GetMethod(nameof(ObservePublication), Any)));
        }
        Check(publicationSites > 0, "M8 publication: no stores.AddOrUpdate observation site");
    }

    // Field values, not struct padding, equality operators, or floating point formatting. Names and lengths frame values.
    static byte[] Bytes(object value)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8, true);
        void Write(object v)
        {
            w.Write(v != null); if (v == null) return;
            var t = v.GetType();
            if (t.IsEnum) { Write(Convert.ChangeType(v, Enum.GetUnderlyingType(t))); return; }
            switch (v)
            {
                case bool n: w.Write(n); return;
                case byte n: w.Write(n); return;
                case sbyte n: w.Write(n); return;
                case short n: w.Write(n); return;
                case ushort n: w.Write(n); return;
                case int n: w.Write(n); return;
                case uint n: w.Write(n); return;
                case long n: w.Write(n); return;
                case ulong n: w.Write(n); return;
                case float n: w.Write(BitConverter.SingleToInt32Bits(n)); return;
                case double n: w.Write(BitConverter.DoubleToInt64Bits(n)); return;
                case string s: w.Write(s); return;
                case IEnumerable list:
                    var a = list.Cast<object>().ToArray(); w.Write(a.Length); foreach (var item in a) Write(item); return;
            }
            var fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
            Check(fields.Length > 0, "unmeasured value " + t.FullName);
            w.Write(fields.Length);
            foreach (var f in fields) { w.Write(f.Name); Write(f.GetValue(v)); }
        }
        Write(value); w.Flush(); return ms.ToArray();
    }
    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static void Equal(object expected, object actual, string why) => Check(Bytes(expected).SequenceEqual(Bytes(actual)), why);
    // Independent of ColumnStore.ShoreStrip, so corrupting that helper cannot corrupt the oracle as well.
    static bool Shore(object c) => (bool)Get(c, "Beach") && Convert.ToInt32(Get(c, "Shore")) != 0 && Convert.ToInt32(Get(c, "Water")) == 0;
    readonly record struct Point(int X, int Z);
    static Point Geo(object model, double lat, double lon)
    {
        object[] a = { lat, lon, 0.0, 0.0 }; Call(Get(model, "Geometry"), "FromGeo", a);
        return new Point((int)Math.Round((double)a[2]), (int)Math.Round((double)a[3]));
    }
    static Point[] Grid(object model) => new[] { (50.2, 10.3), (51.95, 4.1), (56.95, 24.1), (46.58, 8.0), (15.0, 0.0), (-3.0, -60.0) }
        .SelectMany(g => { var p = Geo(model, g.Item1, g.Item2); return Enumerable.Range(0, 4)
            .Select(i => new Point((p.X >> 5) * 32 + 3 + i * 7, (p.Z >> 5) * 32 + 5 + i * 6)); }).ToArray();
    readonly record struct Counts(long Served, long Direct, long Filled, long Failed, long Evicted, long Held, long Strip)
    {
        public long Asked => Served + Direct + Strip;
        public static Counts operator -(Counts a, Counts b) => new(a.Served-b.Served, a.Direct-b.Direct, a.Filled-b.Filled,
            a.Failed-b.Failed, a.Evicted-b.Evicted, a.Held-b.Held, a.Strip-b.Strip);
    }
    static Counts Count(object store)
    {
        var c = Get(store, "Counts");
        long N(string name) => Convert.ToInt64(Get(c, name));
        // Tuple element names are compile-time metadata; the reflection names are Item1..Item7.
        return new(N("Item1"), N("Item2"), N("Item3"), N("Item4"), N("Item5"), N("Item6"), Convert.ToInt64(Get(store, "StripServed")));
    }
    static void Valid(object store, long asked, string label)
    {
        var c = Count(store);
        Check(c.Asked == asked, label + " accounting: Served + Direct + StripServed != non-sweep calls");
        Check(c.Failed == 0, label + " Failed != 0");
        Check(c.Held <= Convert.ToInt32(Get(store, "Capacity")), label + " Held > Capacity");
        Check(c.Held == c.Filled - c.Evicted, label + " Held != Filled - Evicted");
        Console.WriteLine(label + " " + c);
    }
    static void Threads(int n, Action<int> body)
    {
        var errors = new Exception[n];
        var threads = Enumerable.Range(0, n).Select(i => new Thread(() =>
        {
            try { Flags(true, false); body(i); }
            catch (Exception e) { errors[i] = e; }
            finally { Flags(false, false); }
        }) { IsBackground = true }).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        if (errors.FirstOrDefault(e => e != null) is { } error) ExceptionDispatchInfo.Capture(error).Throw();
    }
    static void Throws<TException>(Action body, string message) where TException : Exception
    {
        try { body(); } catch (TException) { return; }
        catch (Exception e) { throw new Failure(message + "; got " + e.GetType().Name); }
        throw new Failure(message);
    }
    static void Query(object model, Point p, int kind, object expected, string label)
    {
        if (kind == 2) Check((bool)Store("OnShoreStrip", model, (double)p.X, (double)p.Z) == Shore(expected), label + " shore differs");
        else Equal(expected, Store(kind == 0 ? "At" : "Near", model, (double)p.X, (double)p.Z), label + " column differs");
    }

    static string Sequential(object model, Point[] points, string scratch)
    {
        Store("Detach", model);
        Check(Store("Of", model) == null, "M4 Of auto-attached");
        Equal(Direct(model, points[0].X, points[0].Z), Store("At", model, (double)points[0].X, (double)points[0].Z), "M4 detached At differs");
        Check(Store("Of", model) == null, "M4 At auto-attached");
        Throws<ArgumentNullException>(() => Binders.AttachStore(null, 2), "M4 null Attach did not throw ArgumentNullException before seal check");
        var open = Clone(model); Set(open, "reservationsSealed", false);
        Throws<InvalidOperationException>(() => Binders.AttachStore(open, 2), "M4 unsealed Attach accepted");
        Check(Store("Of", open) == null, "M4 unsealed Attach published a store");
        var s = Binders.AttachStore(model, 2);
        Check(ReferenceEquals(s, Store("Of", model)), "M4 Attach/Of identity differs");
        var oracle = points.Select(p => Direct(model, p.X, p.Z)).ToArray();
        for (int round = 0; round < 2; round++)
            for (int i = 0; i < points.Length; i++)
                for (int k = 0; k < 3; k++) Query(model, points[i], k, oracle[i], "M4 grid/eviction");
        Check(Count(s).Evicted > 0, "M4 eviction inactive");
        var before = Count(s);
        foreach (var p in points.Take(4))
            foreach (double offset in new[] { .5, -.25 })
            {
                var c = Direct(model, p.X + offset, p.Z + offset);
                Equal(c, Store("At", model, p.X + offset, p.Z + offset), "M4 off-grid At differs");
                Equal(c, Store("Near", model, p.X + offset, p.Z + offset), "M4 off-grid Near differs");
                Check((bool)Store("OnShoreStrip", model, p.X + offset, p.Z + offset) == Shore(c), "M4 off-grid shore differs");
            }
        Equal(Direct(model, -0.0, 0.0), Store("At", model, -0.0, 0.0), "M4 negative-zero differs");
        Check(Count(s) == before, "M4 off-grid used store counters");
        Store("Detach", model); Check(Store("Of", model) == null, "M4 Detach kept store");
        Query(model, points[0], 0, oracle[0], "M4 after Detach");
        Check(Store("Of", model) == null, "M4 detached At reattached");
        // Synthetic fine has no tiles, fetcher or fallback callback. Run on a fresh thread: intentional sweep misses
        // must not contaminate the real row's Probe.Healthy thread. The actual row's grid was measured above.
        Dynamic(model, points[0], scratch);
        return "m4 grid " + points.Length + " " + Hash(Bytes(oracle)) + " guards off-grid eviction dynamic-fine ok";
    }

    static void Dynamic(object model, Point p, string scratch)
    {
        object fine = Get(model, "Fine");
        try
        {
            Set(model, "Fine", null);
            var s = Binders.AttachStore(model, 4); // must read Fine after this Attach, never snapshot it
            Set(model, "Fine", Activator.CreateInstance(T("FineElevation"), scratch, new byte[360 * 180 / 8]));
            Threads(1, _ =>
            {
                Flags(false, false); Query(model, p, 0, Direct(model, p.X, p.Z), "M4 dynamic no-fetch");
                Check(Count(s).Direct == 1 && Count(s).Filled == 0, "M4 dynamic hasFine: no-fetch filled");
                Flags(true, false); Query(model, p, 0, Direct(model, p.X, p.Z), "M4 dynamic fetch");
                Check(Count(s).Filled == 1, "M4 dynamic hasFine: fetch did not fill");
                var c = Count(s);
                Flags(true, true);
                for (int k = 0; k < 3; k++) Query(model, p, k, Direct(model, p.X, p.Z), "M4 dynamic sweep");
                Store("At", model, (double)p.X + 32, (double)p.Z);
                Check(Count(s) == c, "M4 dynamic hasFine: sweep used store");
                Set(model, "Fine", null); // BuiltInOnly alone is not a sweep when Fine is absent
                // Changing Fine may also change the model's column. Use a fresh chunk rather than claiming that a
                // column cached before this deliberate mutation is still valid; the branch/counters are the oracle.
                var q = new Point(p.X + 64, p.Z);
                for (int k = 0; k < 3; k++) Query(model, q, k, Direct(model, q.X, q.Z), "M4 dynamic Fine removed");
                Check((Count(s) - c).Asked == 3 && Count(s).Strip > c.Strip, "M4 dynamic hasFine: Fine removed still bypassed store");
            });
        }
        finally { Store("Detach", model); Set(model, "Fine", fine); }
    }

    static string Shared(object[] models, Point[] points)
    {
        var stores = models.Select(m => Binders.AttachStore(m, 4)).ToArray();
        Check(!ReferenceEquals(stores[0], stores[1]), "M5 worlds share a store");
        var oracles = new object[3][][];
        for (int mode = 0; mode < 3; mode++) Threads(1, _ =>
        {
            Flags(mode == 0, mode == 2);
            oracles[mode] = models.Select(m => points.Select(p => Direct(m, p.X, p.Z)).ToArray()).ToArray();
        });
        var asked = new long[2];
        using var start = new Barrier(Workers);
        Threads(Workers, worker =>
        {
            start.SignalAndWait();
            for (int round = 0; round < Rounds; round++)
            {
                int mode = (round + worker) % 3; Flags(mode == 0, mode == 2);
                for (int j = 0; j < points.Length; j++)
                {
                    int i = (j + worker * 7) % points.Length;
                    for (int world = 0; world < 2; world++)
                    {
                        int w = (world + worker) % 2;
                        for (int kind = 0; kind < 3; kind++) Query(models[w], points[i], kind, oracles[mode][w][i], "M5 shared world " + w);
                        if (!(mode == 2 && Get(models[w], "Fine") != null)) Interlocked.Add(ref asked[w], 3);
                    }
                }
            }
        });
        for (int w = 0; w < 2; w++) Valid(stores[w], asked[w], "M5 world " + w);
        foreach (var m in models) Store("Detach", m);
        return $"m5 threads {Workers} rounds {Rounds} answers {Workers * Rounds * points.Length * 2 * 3} " + Hash(Bytes(oracles)) + " accounting ok";
    }

    static string Controlled(object model, Point[] grid)
    {
        var points = grid.GroupBy(p => (p.X >> 5, p.Z >> 5)).Select(g => g.First()).ToArray();
        int capacity = (int)T("ColumnStore").GetField("DefaultCapacity").GetRawConstantValue();
        Check(points.Length <= capacity, "M6 too many fill chunks");
        var s = Binders.AttachStore(model, capacity);
        using var fill = new Barrier(Workers);
        Threads(Workers, worker =>
        {
            fill.SignalAndWait();
            for (int i = worker; i < points.Length; i += Workers) Store("At", model, (double)points[i].X, (double)points[i].Z);
        });
        var before = Count(s);
        Check(before.Filled == points.Length && before.Held == points.Length && before.Failed == 0, "M6 phase1 did not fill disjoint chunks");
        var oracle = points.Select(p => Direct(model, p.X, p.Z)).ToArray();
        void Phase(int worker)
        {
            for (int r = 0; r < Rounds; r++)
                for (int i = worker; i < points.Length; i += Workers)
                    for (int kind = 1; kind < 3; kind++) Query(model, points[i], kind, oracle[i], "M6 phase2");
        }
        using var phase2 = new Barrier(Workers);
        Threads(Workers, worker => { phase2.SignalAndWait(); Phase(worker); });
        var parallel = Count(s) - before;
        before = Count(s);
        for (int worker = 0; worker < Workers; worker++) Phase(worker);
        var serial = Count(s) - before;
        Check(parallel == serial && parallel.Direct == 0 && parallel.Served == Rounds * points.Length
            && parallel.Strip == Rounds * points.Length && parallel.Filled == 0, "M6 phase2 counter deltas differ from sequential (Direct/Served/StripServed)");
        Store("Detach", model);
        return $"m6 chunks {points.Length} served {serial.Served} strip {serial.Strip} direct {serial.Direct}";
    }

    static object Zone(object model, Point p, int top)
    {
        var list = Get(model, "FlatZones");
        var zone = Activator.CreateInstance(list.GetType().GetGenericArguments()[0]);
        foreach (var (name, value) in new (string, object)[] { ("Code", "k2-ruler"), ("X", (double)p.X), ("Z", (double)p.Z),
            ("Radius", 96.0), ("Blend", 8.0), ("TargetTop", top) }) Set(zone, name, value);
        return zone;
    }
    static Point DistinctWorld(object first, object other)
    {
        foreach (var g in new[] { (50.2, 10.3), (48.5, 2.9), (52.0, 38.0), (40.0, -100.0), (-25.0, 135.0) })
        {
            var raw = Geo(first, g.Item1, g.Item2);
            var p = new Point((raw.X >> 5) * 32 + 16, (raw.Z >> 5) * 32 + 16);
            var c = Direct(first, p.X, p.Z); int top = (int)Get(c, "Top");
            if (Convert.ToInt32(Get(c, "Water")) != 0 || top <= Convert.ToInt32(Get(first, "SeaLevel")) + 15) continue;
            var zones = (IList)Activator.CreateInstance(Get(other, "FlatZones").GetType()); zones.Add(Zone(other, p, top + 9));
            Set(other, "FlatZones", zones);
            Check((int)Get(Direct(other, p.X, p.Z), "Top") == top + 9, "M8 distinct-world flat zone inactive");
            return p;
        }
        throw new Failure("M8 no dry land witness for distinct FlatZones");
    }
    static string Identity(object first, object second, Point witness)
    {
        var storeType = T("ColumnStore");
        bool HoldsStore(Type type) => type == storeType || (type.IsArray && HoldsStore(type.GetElementType()))
            || type.GetGenericArguments().Any(HoldsStore);
        IEnumerable<FieldInfo> ModelFields()
        {
            for (var type = T("TerrainModel"); type != null; type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    yield return field;
        }
        var fields = ModelFields().ToArray();
        foreach (var field in fields)
            Check(!HoldsStore(field.FieldType), "M8 TerrainModel holds a ColumnStore field: " + field.Name);
        var a = Binders.AttachStore(first, 4); var b = Binders.AttachStore(second, 4);
        Check(!ReferenceEquals(a, b) && ReferenceEquals(Store("Of", first), a) && ReferenceEquals(Store("Of", second), b), "M8 worlds share store/key");
        Store("At", first, (double)witness.X, (double)witness.Z); // populated BEFORE cloning
        var copy = Clone(first);
        foreach (var field in fields)
            Check(!storeType.IsInstanceOfType(field.GetValue(copy)), "M8 TerrainModel holds a ColumnStore field: " + field.Name);
        var zones = (IList)Activator.CreateInstance(Get(first, "FlatZones").GetType());
        foreach (object z in (IList)Get(first, "FlatZones")) zones.Add(Clone(z));
        Set(copy, "FlatZones", zones);
        Check(Store("Of", copy) == null, "M8 populated MemberwiseClone inherited a store");
        int top = (int)Get(Direct(first, witness.X, witness.Z), "Top"); zones.Add(Zone(copy, witness, top - 9));
        var models = new[] { first, second, copy };
        var oracle = models.Select(m => Direct(m, witness.X, witness.Z)).ToArray();
        Check(oracle.Select(c => Hash(Bytes(c))).Distinct().Count() == 3, "M8 FlatZones witnesses not distinct");
        // No cache id fixup on the clone: reproduce World's Map's populated MemberwiseClone exactly.
        Threads(1, _ =>
        {
            for (int r = 0; r < Rounds; r++)
                for (int w = 0; w < models.Length; w++) Query(models[w], witness, 0, oracle[w], "M8 alternating clone/world lastStore owner");
        });
        Check(Store("Of", copy) == null, "M8 clone At auto-attached");
        var c = Binders.AttachStore(copy, 4);
        Check(!ReferenceEquals(a, c) && !ReferenceEquals(b, c), "M8 attached clone shares store");
        Threads(Workers, _ =>
        {
            for (int r = 0; r < Rounds; r++)
                for (int w = 0; w < models.Length; w++)
                    for (int kind = 0; kind < 3; kind++) Query(models[w], witness, kind, oracle[w], "M8 attached alternating clone/world lastStore owner");
        });
        foreach (var m in models) Store("Detach", m);
        return "m8 distinct stores populated-clone FlatZones alternating ok " + Hash(Bytes(oracle));
    }

    // Stress publication through the real composition root too, before any harness Attach can replace its callback.
    static string Publication(object first, object second, Point p)
    {
        foreach (var m in new[] { first, second })
        {
            var s = Store("Of", m); Check(s != null, "M8 root Seal did not attach");
            object fine = Get(m, "Fine");
            try
            {
                Threads(Workers, _ =>
                {
                    Flags(true, true);
                    var before = Count(s); Query(m, p, 0, Direct(m, p.X, p.Z), "M8 root callback sweep");
                    if (fine != null) Check(Count(s) == before, "M8 root callback read stale Fine on sweep");
                });
                Set(m, "Fine", null);
                long before = Count(s).Asked;
                Threads(Workers, _ => { Flags(true, true); Query(m, p, 0, Direct(m, p.X, p.Z), "M8 root callback Fine removed"); });
                Check(Count(s).Asked - before == Workers, "M8 root callback captured stale model/Fine");
            }
            finally { Set(m, "Fine", fine); }
            Binders.AttachStore(m, 4); // discard columns made during the intentional Fine mutation
        }
        // Attach/Of/query compete without a lock supplied by the harness. A callback published too early may be null.
        Threads(Workers, worker =>
        {
            for (int r = 0; r < Rounds; r++)
            {
                var m = (worker % 2 == 0) ? first : second;
                if (r % 3 == 0) Binders.AttachStore(m, 4);
                Check(Store("Of", m) != null, "M8 publication lost store");
                Query(m, p, r % 3, Direct(m, p.X, p.Z), "M8 concurrent Attach/Of/query");
            }
        });
        return "m8 publication root-callback concurrent-attach ok";
    }

    static int seaWorkersInside, seaWorkersPeak, seaFindWaysCalls;
    static void EnterFindWays() => Interlocked.Increment(ref seaFindWaysCalls);
    static void EnterSeaWorker(out bool __state)
    {
        __state = true;
        int inside = Interlocked.Increment(ref seaWorkersInside);
        int peak;
        do { peak = Volatile.Read(ref seaWorkersPeak); }
        while (inside > peak && Interlocked.CompareExchange(ref seaWorkersPeak, inside, peak) != peak);
    }
    static void LeaveSeaWorker(bool __state)
    {
        if (__state) Interlocked.Decrement(ref seaWorkersInside);
    }
    static void WatchSeaWorkers()
    {
        new Harmony("earthruler.k2.sea-findways").Patch(T("SeaChannels").GetMethod("FindWays", Any),
            prefix: new HarmonyMethod(typeof(K2).GetMethod(nameof(EnterFindWays), Any)));
        // FindWays passes this Action<int, TState> to ParallelWork.For: each worker runs its body for one exit at a time.
        // Bind the actual delegate target in its IL, not a compiler-generated method name or the outer parallel loop.
        var targets = PatchProcessor.GetOriginalInstructions(T("SeaChannels").GetMethod("FindWays", Any))
            .Where(i => i.opcode == OpCodes.Ldftn && i.operand is MethodInfo)
            .Select(i => (MethodInfo)i.operand).Where(m => m.ReturnType == typeof(void)
                && m.GetParameters() is var p && p.Length == 2 && p[0].ParameterType == typeof(int)).Distinct().ToArray();
        Check(targets.Length == 1, "M7 worker observer: expected exactly one FindWays exit body");
        seaWorkersInside = seaWorkersPeak = 0;
        new Harmony("earthruler.k2.sea-workers").Patch(targets[0],
            prefix: new HarmonyMethod(typeof(K2).GetMethod(nameof(EnterSeaWorker), Any)),
            finalizer: new HarmonyMethod(typeof(K2).GetMethod(nameof(LeaveSeaWorker), Any)));
        Console.WriteLine("M7 worker observer bound: " + targets[0]);
    }

    const string Part = "sea-channel-ways-1";
    static int PartCount(object cache, string name) => ((IEnumerable)Get(cache, name)).Cast<object>().Count();
    static byte[] Payload(object cache) => (byte[])((IDictionary)Get(cache, "parts"))[Part];
    static byte[] ChannelBytes(object channels) => Bytes(new[] { Get(channels, "AlreadyDeep"), Get(channels, "NoWay"),
        Get(channels, "NoWayReaches"), Get(channels, "Channels") });
    static readonly HashSet<MethodInfo> seaLogged = new();
    static object BuildSea(object model, bool canalsOnly, object cache, bool callbackWithNull = false)
    {
        var modelCache = T("ModelCache");
        var callbackType = typeof(Action<string, Func<Action<BinaryWriter>>, Func<BinaryReader, bool>>);
        var matches = T("SeaChannels").GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Build"
            && m.GetParameters()[^1].ParameterType == callbackType).ToArray();
        Check(matches.Length == 1, "M7 SeaChannels.Build: expected exactly one cache/callback binding, got " + matches.Length);
        var method = matches[0];
        if (seaLogged.Add(method)) Console.WriteLine("method bound: " + method);
        Func<double, double, (bool, double)> coast = (lat, lon) =>
        {
            object[] a = { lat, lon, 0.0 }; bool result = (bool)Call(model, "CoastSideAt", a); return (result, (double)a[2]);
        };
        Action<string, Func<Action<BinaryWriter>>, Func<BinaryReader, bool>> useCache = (part, build, read) =>
        {
            // Same stream adapter as the selected K2-1 composition-root shape. No private Ways/Exit types escape.
            var use = modelCache.GetMethod("Use").MakeGenericMethod(typeof(Action<BinaryWriter>));
            Binders.Invoke(use, null, cache, part, build, (Action<BinaryWriter, Action<BinaryWriter>>)((w, write) => write(w)),
                (Func<BinaryReader, Action<BinaryWriter>>)(r => read(r) ? _ => { } : null));
        };
        object adapter = cache != null || callbackWithNull ? useCache : null;
        var args = new List<object> { Get(model, "Geometry"), Get(model, "Data"), Get(model, "Vertical"), Get(model, "MinSeaDepth"),
            canalsOnly ? null : Get(model, "Rivers"), canalsOnly ? false : Get(model, "Coasts") != null, Get(model, "Islands"),
            !canalsOnly, canalsOnly ? new[] { "suez" } : null, adapter };
        // builds before EA-0318 also take the coast's side
        if (method.GetParameters().Length == 11) args.Insert(7, coast);
        return Binders.Invoke(method, null, args.ToArray());
    }
    // Keep the correct key/inputs/header and recompute SHA-256, so Ways.Read (rather than the outer hash check) rejects
    // wrong exits, trailing bytes, damaged and truncated parts. Separate damaged/truncated OUTER files test Open as well.
    static void WriteSpecimen(string path, object cache, byte[] payload)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(0x434D4145u); w.Write((int)T("ModelCache").GetField("FormatVersion").GetRawConstantValue());
            w.Write((string)Get(cache, "Key")); var inputs = (byte[])Get(cache, "Inputs"); w.Write(inputs.Length); w.Write(inputs);
            w.Write(1); w.Write(Part); w.Write(payload.Length); w.Write(payload);
        }
        byte[] body = ms.ToArray(); File.WriteAllBytes(path, body.Concat(SHA256.HashData(body)).ToArray());
    }
    static void ProductionSea(TerrainModel model, EarthMap.EarthParams p, ProbeSources sources, bool canalsOnly, string scratch)
    {
        p = (EarthMap.EarthParams)Clone(p);
        if (canalsOnly) { p.Rivers = false; p.RiverChannels = 0; p.Canals = "suez"; }
        // Match ProbeSources.Build's inputs; only the cache argument differs from its production-root call.
        var dams = p.DamRules >= 1 && p.FineElevation >= 1 ? sources.Dams(p) : null;
        var flow = p.FlowRules >= 1 && p.FineElevation >= 1 ? sources.Flow(p) : null;
        byte[] channels = ChannelBytes(canalsOnly ? p.BuildModel(sources.Data, dams, null, flow).Channels : model.Channels);
        string label = canalsOnly ? "canals" : "exits";
        string failure = "M7 " + label + " production root cache: ";
        string folder = Path.Combine(scratch, "production-root-" + Guid.NewGuid().ToString("N"));
        byte[] inputs = Encoding.UTF8.GetBytes("k2-ruler-production-root-inputs-v1/" + label);
        var cold = ModelCache.Open(folder, inputs);
        Interlocked.Exchange(ref seaFindWaysCalls, 0);
        var built = p.BuildModel(sources.Data, dams, cold, flow);
        Check(cold.Built.Count(part => part == Part) == 1 && !cold.Reused.Contains(Part)
            && Volatile.Read(ref seaFindWaysCalls) > 0, failure + "cold part not built");
        Check(ChannelBytes(built.Channels).SequenceEqual(channels), failure + "channel bytes differ");
        Check(cold.Save() == null, "M7 " + label + " save failed");
        var warm = ModelCache.Open(folder, inputs);
        Interlocked.Exchange(ref seaFindWaysCalls, 0);
        var reused = p.BuildModel(sources.Data, dams, warm, flow);
        Check(warm.Reused.Count(part => part == Part) == 1 && !warm.Built.Contains(Part) && warm.Problem == null,
            failure + "warm part not reused");
        Check(Volatile.Read(ref seaFindWaysCalls) == 0, failure + "warm build ran FindWays");
        Check(ChannelBytes(reused.Channels).SequenceEqual(channels), failure + "channel bytes differ");
        byte[] wrong = (byte[])Payload(cold).Clone();
        if (BitConverter.ToInt32(wrong, 0) > 0) BitConverter.GetBytes(BitConverter.ToInt32(wrong, 4) ^ 1).CopyTo(wrong, 4);
        else BitConverter.GetBytes(1).CopyTo(wrong, 0);
        WriteSpecimen(ModelCache.PathOf(folder, cold.Key), cold, wrong);
        var rejected = ModelCache.Open(folder, inputs);
        Check(rejected.Problem == null && Payload(rejected).SequenceEqual(wrong),
            failure + "wrong-exit specimen did not reach expected reader");
        Interlocked.Exchange(ref seaFindWaysCalls, 0);
        TerrainModel rebuilt;
        try { rebuilt = p.BuildModel(sources.Data, dams, rejected, flow); }
        catch (Exception e) { throw new Failure(failure + "wrong-exit part accepted: " + e.GetType().Name); }
        Check(rejected.Built.Count(part => part == Part) == 1 && !rejected.Reused.Contains(Part)
            && Volatile.Read(ref seaFindWaysCalls) > 0 && ChannelBytes(rebuilt.Channels).SequenceEqual(channels),
            failure + "wrong-exit part accepted");
    }
    static List<string> Sea(TerrainModel model, EarthMap.EarthParams p, ProbeSources sources, string scratch)
    {
        string part = (string)T("SeaChannels").GetField("CachePart", Any).GetRawConstantValue();
        Check(part == Part, "M7 sea cache part renamed: " + part);
        var lines = new List<string>();
        foreach (bool canalsOnly in new[] { false, true })
        {
            string label = canalsOnly ? "canals" : "exits";
            string folder = Path.Combine(scratch, label); Directory.CreateDirectory(folder);
            ProductionSea(model, p, sources, canalsOnly, folder);
            byte[] inputs = Encoding.UTF8.GetBytes("k2-ruler-controlled-inputs-v1/" + label);
            object Open() => Static("ModelCache", "Open", folder, inputs);
            void Save(object c) => Check(Call(c, "Save") == null, "M7 " + label + " save failed");
            var cold = Open();
            var built = BuildSea(model, canalsOnly, cold);
            Check(PartCount(cold, "Built") == 1 && PartCount(cold, "Reused") == 0, "M7 " + label + " cold cache ignored (Built/Reused)");
            byte[] ways = Payload(cold), channels = ChannelBytes(built);
            int exits = BitConverter.ToInt32(ways, 0);
            Check(canalsOnly ? exits == 0 : exits >= 8, "M7 " + label + " insufficient exit activity: " + exits);
            var channelList = ((IEnumerable)Get(built, "Channels")).Cast<object>().ToArray();
            Check(canalsOnly ? channelList.Any(c => (bool)Get(c, "Canal")) : channelList.Any(c => !(bool)Get(c, "Canal") && (bool)Get(c, "Fine")),
                "M7 " + label + " no canal/fine-channel activity");
            Save(cold);
            string path = (string)Static("ModelCache", "PathOf", folder, Get(cold, "Key"));
            byte[] goodFile = File.ReadAllBytes(path);
            var warm = Open(); var reused = BuildSea(model, canalsOnly, warm);
            Check(PartCount(warm, "Built") == 0 && PartCount(warm, "Reused") == 1 && Get(warm, "Problem") == null, "M7 " + label + " saved part not reused");
            Check(Payload(warm).SequenceEqual(ways) && ChannelBytes(reused).SequenceEqual(channels), "M7 " + label + " warm ways/channel bytes differ");
            Save(warm);
            Check(File.ReadAllBytes(path).SequenceEqual(goodFile), "M7 " + label + " warm save changed file");
            void Reject(string name, byte[] specimen, bool outer = false)
            {
                if (outer) File.WriteAllBytes(path, specimen); else WriteSpecimen(path, cold, specimen);
                var c = Open();
                Check(outer ? Get(c, "Problem") != null : Get(c, "Problem") == null, "M7 " + label + " " + name + " specimen did not reach expected reader");
                if (!outer)
                {
                    Check(Payload(c).SequenceEqual(specimen), "M7 " + label + " " + name + " specimen part missing");
                    Check(((byte[])Static("ModelCache", "InputsOf", folder, Get(cold, "Key"))).SequenceEqual(inputs), "M7 specimen inputs differ");
                }
                var actual = BuildSea(model, canalsOnly, c);
                Check(PartCount(c, "Built") == 1 && PartCount(c, "Reused") == 0, "M7 " + label + " " + name + " accepted instead of rebuilt");
                Check(Payload(c).SequenceEqual(ways) && ChannelBytes(actual).SequenceEqual(channels), "M7 " + label + " " + name + " rebuild ways/channel bytes differ");
                Save(c);
                var reopen = Open(); var after = BuildSea(model, canalsOnly, reopen);
                Check(PartCount(reopen, "Built") == 0 && PartCount(reopen, "Reused") == 1 && ChannelBytes(after).SequenceEqual(channels), "M7 " + label + " " + name + " repair did not round-trip");
            }
            byte[] wrong = (byte[])ways.Clone();
            // Same count and a different first exit start: Ways.Read must compare starts, not just the count.
            if (exits > 0) BitConverter.GetBytes(BitConverter.ToInt32(wrong, 4) ^ 1).CopyTo(wrong, 4);
            else BitConverter.GetBytes(1).CopyTo(wrong, 0);
            Reject("wrong-exit", wrong);
            Reject("trailing-bytes", ways.Concat(new byte[] { 0xA5 }).ToArray());
            Reject("damaged-part", new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
            Reject("truncated-part", ways.Take(3).ToArray());
            byte[] damaged = (byte[])goodFile.Clone(); damaged[damaged.Length / 2] ^= 0x40;
            Reject("damaged-file", damaged, true); Reject("truncated-file", goodFile.Take(10).ToArray(), true);
            Check(ChannelBytes(BuildSea(model, canalsOnly, null)).SequenceEqual(channels), "M7 " + label + " null cache differs");
            Check(ChannelBytes(BuildSea(model, canalsOnly, null, true)).SequenceEqual(channels), "M7 " + label + " ModelCache.Use(null) differs");
            // The non-null callback also exercises ModelCache.Use(null) with a null cache.
            lines.Add($"m7 {label} exits {exits} ways {ways.Length} {Hash(ways)} channels {Hash(channels)} warm wrong-exit trailing damaged truncated null ok");
        }
        return lines;
    }
    static List<string> SeaWorkers(string mod, string store, string paramsFile, string output)
    {
        string previous = null;
        foreach (int workers in new[] { 1, 8 })
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            // in this row's scratch, which is deleted: outputs\ is hashed into SHA256SUMS and a child's log names its path
            string file = Path.Combine(output + ".scratch", "sea" + workers + ".txt");
            foreach (string a in new[] { typeof(K2).Assembly.Location, "k2-sea", mod, store ?? "-", paramsFile, file }) start.ArgumentList.Add(a);
            // ParallelWork.DefaultWorkers = Clamp(ProcessorCount / 2, 1, 8), so eight workers need 16 processors.
            start.Environment["DOTNET_PROCESSOR_COUNT"] = workers == 1 ? "1" : "16";
            using var child = Process.Start(start);
            var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
            child.WaitForExit(); string log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            File.WriteAllText(file + ".log", log); Console.Write(log);
            if (child.ExitCode == 2) throw new ProbeDataMissing("M7 sequential/parallel child: " + log);
            Check(child.ExitCode == 0, "M7 " + workers + "-worker child failed: " + child.ExitCode);
            Check(File.Exists(file) && File.Exists(file + ".sources"), "M7 child exit 0 without output");
            string actual = File.ReadAllText(file);
            if (previous != null) Check(actual == previous, "M7 8-worker ways/channel bytes differ from 1-worker oracle");
            previous = actual;
        }
        return previous.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.StartsWith("m7 ", StringComparison.Ordinal))
            .Concat(new[] { "m7 workers 1 8 exact" }).ToList();
    }

    public static int Run(string mod, string store, string paramsFile, string output, bool seaOnly = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        File.Delete(output); File.Delete(output + ".sources"); // never leave an earlier successful result on failure
        string scratch = output + ".scratch";
        Directory.CreateDirectory(scratch);
        var sources = new ProbeSources(mod, store);
        var models = new List<TerrainModel>();
        try
        {
            WatchPublication();
            Flags(true, false);
            var p = Program.LoadParams(paramsFile);
            var first = sources.Build(p); models.Add(first);
            Probe.Live(first, p).Healthy();
            var lines = new List<string> { "k2 " + Version };
            if (seaOnly)
            {
                int processors = int.Parse(Environment.GetEnvironmentVariable("DOTNET_PROCESSOR_COUNT") ?? "0");
                int expected = processors == 1 ? 1 : processors == 16 ? 8 : 0;
                int actual = (int)T("ParallelWork").GetProperty("DefaultWorkers", Any).GetValue(null);
                Check(expected is 1 or 8 && actual == expected, "M7 child worker count not pinned");
                WatchSeaWorkers();
                lines.AddRange(Sea(first, p, sources, scratch));
                Console.WriteLine($"M7 {expected}-worker child: peak overlap {seaWorkersPeak}");
                Check(seaWorkersInside == 0, "M7 worker observer: workers still inside after join");
                if (expected == 8) Check(seaWorkersPeak >= 2, "M7 8-worker child: workers never overlapped");
            }
            else
            {
                var second = sources.Build(p); models.Add(second);
                var points = Grid(first);
                lines.Add(Publication(first, second, points[0]));
                lines.Add(Sequential(first, points, scratch));
                var witness = DistinctWorld(first, second);
                // Include exactly the same chunk/coordinate with deliberately different per-world columns.
                points = new[] { witness }.Concat(points).ToArray();
                lines.Add(Shared(new object[] { first, second }, points));
                lines.Add(Controlled(first, points));
                lines.Add(Identity(first, second, witness));
                if (Path.GetFileName(paramsFile).StartsWith("k1-coastfree-200", StringComparison.Ordinal))
                    lines.AddRange(SeaWorkers(mod, store, paramsFile, output));
                else lines.Add("m7 measured on k1-coastfree-200 (including canals-only)");
            }
            foreach (var m in models) Probe.Live(m, p).Healthy();
            Check(publications > 0, "M8 publication: observer never ran");
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            var read = sources.Read;
            lines.Add("inputs " + read.Count + " " + Hash(Encoding.UTF8.GetBytes(string.Join("\n", read.Select(r => r.Path + " " + r.Sha256)))));
            File.WriteAllText(output, string.Join("\n", lines) + "\n");
            File.WriteAllLines(output + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
            Console.WriteLine(Program.Sha(output) + " " + output); return 0;
        }
        catch (Exception e)
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")");
            if (e is ProbeDataMissing) throw;
            Console.WriteLine("FAIL k2 ruler: " + e); return 1;
        }
        finally
        {
            Flags(false, false);
            foreach (var m in models) Store("Detach", m);
            Directory.Delete(scratch, true);
        }
    }
}
