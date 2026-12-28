using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using EarthMap;
using EarthMap.Core;
using EarthMap.Probing;
using Vintagestory.API.MathTools;

namespace EarthRuler;

/// <summary>
/// The placement ruler (SU-0013 step P, target.md 18.8 and 18.12): the output level B does not hold still, measured offline
/// from the candidate's EarthMap.dll for one world (a matrix row).
/// <list type="bullet">
/// <item>The works files (<c>works-1318-2/3/4.bin</c>) read through the works reader, wherever the candidate keeps it and
/// its names (a name map: exactly one of the old and the new place must exist, else the run fails), each dumped whole:
/// every field of the <c>LakeOutlineData</c> it returns, private ones too.</item>
/// <item>The two footprint guards, <c>SurfaceStructureGuard</c> and <c>VillageBuildingGuard</c>, called as vanilla calls
/// them on a fixed grid of boxes round level A's places and the road file's bridges and points, with the world's model,
/// its road pass as the registrar holds it, and a published generation context; then round one synthetic companion
/// reservation, and round one synthetic dry river (a river column always carries water, so without it the river clause
/// never decides alone) planted in the model's column store; both are put back after. Each call's box and answer is
/// hashed. The ruler decides each call's clause itself (reserved terrain, water, river, low ground, road; the far edge;
/// one block past it) and counts it as a witness: a world with roads and none of a kind is a failure, so a plant in any
/// clause must change a measured answer. Calls where the ruler's reading and the guard's answer differ are counted too.</item>
/// <item>The three tables P-Data moves to data files (target.md 18.4, 18.12 item 7): <c>KnownSummits.Peaks</c> and
/// <c>EarthSpawn</c>'s anchors dumped whole in order, and <c>SpawnSearch.StartRegion</c> on every latitude -90..90 and
/// longitude -180..180 at 0.25 degrees, each region threshold's two neighbouring doubles, NaN and both infinities in each
/// coordinate (the whole product, about 1.07 million calls). The readers keep the members' names, so no name map: a
/// missing member, or a reader that throws, fails the run.</item>
/// </list>
/// Output: "placement version", the row's params, one line per measure ("measure name hash count", ordinal by name), the
/// witness counts, then the input fingerprint; the files read go to the .sources beside it.
/// </summary>
public static class Placement
{
    public const int Version = 3;

    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>Where the works reader's names and the reader itself are, before and after P-Works (target.md 18.12 item 1).</summary>
    static readonly (string Key, string OldOwner, string OldName, string NewOwner, string NewName)[] WorksMap =
    {
        ("file2", "EarthMap.Core.Works1318Data", "FileName", "EarthMap.Core.LakeOutlineData", "WorksFileName"),
        ("file3", "EarthMap.Core.Works1318Data", "FileName3", "EarthMap.Core.LakeOutlineData", "WorksFileName3"),
        ("file4", "EarthMap.Core.Works1318Data", "FileName4", "EarthMap.Core.LakeOutlineData", "WorksFileName4"),
        ("magic", "EarthMap.Core.Works1318Data", "Magic", "EarthMap.Core.LakeOutlineData", "WorksMagic"),
        ("read", "EarthMap.Core.Works1318Data", "Read", "EarthMap.Core.LakeOutlineData", "ReadWorks"),
    };

    /// <summary>The grid round each place: offsets in blocks on both axes.</summary>
    static readonly int[] Offsets = { -48, -32, -16, 0, 16, 32, 48 };

    /// <summary>The boxes at each grid point: the surface guard's (a structure without a schematic is 16 blocks) and two
    /// village boxes, one whose far edge lies on the 3-block sampling grid and one whose far edge does not.</summary>
    static readonly int[] VillageSpans = { 15, 16 };

    static readonly string[] Witnesses = { "reserved", "water", "river", "low", "road", "short-circuit", "pass", "far-edge-x", "far-edge-z", "one-past-x", "one-past-z" };

    public static int Run(string mod, string store, EarthParams p, string outFile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
        var sources = new ProbeSources(mod, store);
        TerrainModel model;
        try { model = sources.Build(p); }
        catch (Exception e) when (sources.Failures.Count > 0) { throw new ProbeDataMissing(sources.Failures.First() + " (then " + e.GetType().Name + ")"); }
        void Healthy()
        {
            if (sources.Failures.Count > 0) throw new ProbeDataMissing(sources.Failures.First());
            Probe.Live(model, p).Healthy();
        }
        Healthy();
        var lines = new List<string> { "placement " + Version };
        string D(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");
        lines.Add($"params RoadRules {p.RoadRules} RoadFile {p.RoadFile ?? "null"} Works1318 {p.Works1318} SeaLevel {model.SeaLevel} scale {D(model.Geometry.BlocksPerDegreeZ)}");
        using var m = new Measures();
        var read = new List<(string Path, string Sha256)>();
        Works(m, mod, store, read);
        Combine(m);
        Tables(m);
        var witnesses = Witnesses.SelectMany(w => new[] { "surface." + w, "village." + w }).ToDictionary(k => k, _ => 0L, StringComparer.Ordinal);
        witnesses["disagreements"] = 0;
        Guards(m, witnesses, p, model, sources);
        Healthy();
        lines.AddRange(m.Lines());
        lines.Add("witnesses " + string.Join(" ", witnesses.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)));
        // the ruler's own reading of the boxes must be the guards': a difference is a changed guard or a ruler out of step
        if (witnesses["disagreements"] > 0)
        {
            Console.WriteLine(lines[^1]);
            Console.WriteLine("FAIL placement ruler: " + witnesses["disagreements"] + " guard answers differ from the ruler's reading of their boxes");
            return 1;
        }
        if (p.RoadRules >= 1)
            foreach (var kv in witnesses)
                if (kv.Value <= 0 && kv.Key != "disagreements")
                {
                    Console.WriteLine(lines[^1]);
                    Console.WriteLine("FAIL placement ruler: no witness '" + kv.Key + "' in a world with roads (a plant in that clause could pass unseen)");
                    return 1;
                }
        read.AddRange(sources.Read.Select(r => (r.Path, r.Sha256)));
        string text = string.Join("\n", read.Select(r => r.Path + " " + r.Sha256));
        lines.Add("inputs " + read.Count + " " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        File.WriteAllText(outFile, string.Join("\n", lines) + "\n");
        File.WriteAllLines(outFile + ".sources", read.Select(r => "read " + r.Path + " " + r.Sha256));
        Console.WriteLine($"{Program.Sha(outFile)} {outFile} ({sw.ElapsedMilliseconds} ms)");
        return 0;
    }

    /// <summary>One member of the works map, from the candidate's DLL: exactly one of its two places must hold it.</summary>
    static MemberInfo Mapped(string key)
    {
        var e = WorksMap.Single(w => w.Key == key);
        var asm = typeof(TerrainModel).Assembly;
        MemberInfo Find(string owner, string name)
        {
            var t = asm.GetType(owner);
            if (t == null) return null;
            var found = t.GetMembers(Any).Where(x => x.Name == name && (x is FieldInfo || x is MethodInfo mi && mi.GetParameters().Length == 1 && mi.GetParameters()[0].ParameterType == typeof(byte[]))).ToArray();
            return found.Length switch { 0 => null, 1 => found[0], _ => throw new AmbiguousMatchException(owner + "." + name) };
        }
        var old = Find(e.OldOwner, e.OldName);
        var now = Find(e.NewOwner, e.NewName);
        if ((old == null) == (now == null))
            throw new InvalidOperationException($"name map {key}: expected exactly one of {e.OldOwner}.{e.OldName} and {e.NewOwner}.{e.NewName}, found {(old == null ? 0 : 2)}");
        return old ?? now;
    }

    /// <summary>Works1318Data.Combine (the coast's signed distance with a works hit taken in) over a fixed grid of cases:
    /// coast distances (none, sea, on the line, land), covered or not, a level or none, inside or not, each kind of flags,
    /// hit distances below, at and past the reach, two reaches.</summary>
    static void Combine(Measures m)
    {
        var combine = typeof(Works1318Data).GetMethods(Any).Single(x => x.Name == "Combine" && x.GetParameters().Length == 3 && x.GetParameters()[1].ParameterType == typeof(LakeOutlineLayer.Hit).MakeByRefType());
        byte[] flags = { 0, Works1318Data.Sea, Works1318Data.Land, (byte)(Works1318Data.Sea | Works1318Data.Land), Works1318Data.Lake, (byte)(Works1318Data.Canal | Works1318Data.Land) };
        foreach (double d in new[] { double.NaN, -5.5, 0, 3.25, 40 })
            foreach (bool covered in new[] { false, true })
                foreach (double level in new[] { double.NaN, 2.0 })
                    foreach (bool inside in new[] { false, true })
                        foreach (byte f in flags)
                            foreach (double dist in new[] { 0, 7.5, 100 })
                                foreach (double reach in new[] { 10, 64 })
                                {
                                    var h = new LakeOutlineLayer.Hit { Covered = covered, Level = level, Inside = inside, Flags = f, Dist = dist };
                                    m.Add("works.combine", (double)combine.Invoke(null, new object[] { d, h, reach }));
                                }
    }

    /// <summary>The region thresholds of <c>SpawnSearch.StartRegion</c> at the base (latitudes, longitudes).</summary>
    static readonly double[] RegionLats = { -60, -12, 7, 10, 25, 35 }, RegionLons = { -100, -30, 15, 45, 60, 100, 110 };

    static void Tables(Measures m)
    {
        var asm = typeof(TerrainModel).Assembly;
        Dump(m, "tables.summits", Member(asm, "EarthMap.Core.KnownSummits", "Peaks"), 0);
        Dump(m, "tables.anchors", Member(asm, "EarthMap.EarthSpawn", "SpawnAnchors"), 0);
        var region = (asm.GetType("EarthMap.Core.SpawnSearch", true).GetMethod("StartRegion", Any, new[] { typeof(double), typeof(double) })
            ?? throw new MissingMethodException("SpawnSearch.StartRegion")).CreateDelegate<Func<double, double, string>>();
        static double[] Axis(double from, double to, double[] thresholds)
        {
            var v = new List<double>();
            for (int i = 0; from + i * .25 <= to; i++) v.Add(from + i * .25);
            foreach (double t in thresholds) { v.Add(Math.BitDecrement(t)); v.Add(Math.BitIncrement(t)); }
            v.Add(double.NaN); v.Add(double.NegativeInfinity); v.Add(double.PositiveInfinity);
            return v.ToArray();
        }
        double[] lats = Axis(-90, 90, RegionLats), lons = Axis(-180, 180, RegionLons);
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (double lat in lats)
            foreach (double lon in lons)
            {
                string r = region(lat, lon);
                m.Add("tables.regions", r);
                counts[r] = counts.TryGetValue(r, out long c) ? c + 1 : 1;
            }
        // a measure line is space-separated, so a region's spaces become underscores in its name
        foreach (var kv in counts) m.Add("tables.regions.count." + kv.Key.Replace(' ', '_'), kv.Value);
    }

    /// <summary>A static field's value by its owner's and its own name; the run fails when either is missing.</summary>
    static object Member(Assembly asm, string owner, string name) =>
        (asm.GetType(owner, true).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException(owner, name)).GetValue(null);

    static void Works(Measures m, string mod, string store, List<(string, string)> read)
    {
        var magic = (string)((FieldInfo)Mapped("magic")).GetRawConstantValue();
        var reader = (MethodInfo)Mapped("read");
        m.Add("works.magic", magic);
        foreach (string key in new[] { "file2", "file3", "file4" })
        {
            string name = (string)((FieldInfo)Mapped(key)).GetRawConstantValue();
            string modPath = Path.Combine(mod, "earthdata", name), storePath = store == null ? null : Path.Combine(store, name);
            bool inMod = File.Exists(modPath);
            string path = inMod ? modPath : storePath != null && File.Exists(storePath) ? storePath : throw new ProbeDataMissing("works file " + name);
            byte[] bytes = File.ReadAllBytes(path);
            // a file in the candidate's mod folder by its name there (the folder moves with each run's output), the store's by its path
            string label = inMod ? "mod/earthdata/" + name : path;
            read.Add((label, Convert.ToHexString(SHA256.HashData(bytes))));
            m.Add("works." + key + ".name", name);
            object data;
            try { data = reader.Invoke(null, new object[] { bytes }); }
            catch (TargetInvocationException e) { m.Add("works." + key, "threw " + e.InnerException.GetType().FullName + ": " + e.InnerException.Message); continue; }
            Dump(m, "works." + key, data, 0);
        }
    }

    /// <summary>A value whole: numbers by their bits, strings, arrays item by item, objects by every instance field (private
    /// ones too) in ordinal order of name.</summary>
    static void Dump(Measures m, string key, object v, int depth)
    {
        if (depth > 6) throw new InvalidOperationException("placement ruler: a value nested deeper than 6 at " + key);
        switch (v)
        {
            case null: m.Add(key, "null"); return;
            case string or double or float or int or bool or long: m.Add(key, v); return;
            case byte or sbyte or short or ushort or uint or ulong or char: m.Add(key, Convert.ToInt64(v)); return;
            case Enum e: m.Add(key, Convert.ToInt64(e)); return;
            case Array a:
                m.Add(key + ".length", a.Length);
                foreach (var item in a) Dump(m, key + "[]", item, depth + 1);
                return;
            case System.Collections.IEnumerable en:
                long n = 0;
                foreach (var item in en) { Dump(m, key + "[]", item, depth + 1); n++; }
                m.Add(key + ".count", n);
                return;
        }
        var t = v.GetType();
        m.Add(key + ".type", t.FullName);
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
            Dump(m, key + "." + f.Name, f.GetValue(v), depth + 1);
    }

    static void Guards(Measures m, Dictionary<string, long> witness, EarthParams p, TerrainModel model, ProbeSources sources)
    {
        var asm = typeof(TerrainModel).Assembly;
        var guards = asm.GetType("EarthMap.StructurePlacementGuards", true);
        var surface = guards.GetMethod("SurfaceStructureGuard", Any) ?? throw new MissingMethodException("StructurePlacementGuards.SurfaceStructureGuard");
        var village = guards.GetMethod("VillageBuildingGuard", Any) ?? throw new MissingMethodException("StructurePlacementGuards.VillageBuildingGuard");
        byte waterNone = (byte)asm.GetType("EarthMap.Core.TerrainColumns", true).GetField("WaterNone", Any).GetRawConstantValue();

        // the road pass as RoadPass.For builds it for generation (its courses and bridges laid out as the pass's)
        object roadPass = null;
        MethodInfo blocks = null;
        var places = new List<(string Name, double X, double Z)>();
        if (p.RoadRules >= 1)
        {
            var (json, data) = sources.Roads(p);
            var rules = new RoadRules(json, p.RoadRules);
            var (courses, bridges, _) = EarthModelBuilder.RoadLayout(p, model, rules, data);
            var passType = asm.GetType("EarthMap.RoadPass", true);
            var ctor = passType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Single();
            roadPass = ctor.Invoke(ctor.GetParameters().Select(a =>
                a.ParameterType == typeof(RoadCourses) ? courses : a.ParameterType == typeof(RoadBridges) ? (object)bridges
                : a.ParameterType == typeof(int[]) ? new int[3] : a.ParameterType == typeof(int) ? 0 : null).ToArray());
            blocks = passType.GetMethod("BlocksStructure", Any) ?? throw new MissingMethodException("RoadPass.BlocksStructure");
            places.AddRange(Roads.Places(model, data, rules).Places);
        }
        else
            foreach (var pl in LevelA.Places)
            {
                model.Geometry.FromGeo(pl.Lat, pl.Lon, out double x, out double z);
                places.Add((pl.Name, x, z));
            }

        // the registrar the guards' road read reaches: the static Instance (before P) and the context's pass state (after)
        var genType = asm.GetType("EarthMap.EarthWorldGen", true);
        var gen = RuntimeHelpers.GetUninitializedObject(genType);
        (genType.GetField("roads", Any) ?? throw new MissingFieldException("EarthWorldGen.roads")).SetValue(gen, roadPass);
        var instance = genType.GetField("Instance", Any) ?? throw new MissingFieldException("EarthWorldGen.Instance");
        var ctxType = asm.GetType("EarthMap.WorldGenerationContext", true);
        var ctxCtor = ctxType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Single();
        var ctx = ctxCtor.Invoke(ctxCtor.GetParameters().Select(a =>
            a.ParameterType == typeof(TerrainModel) ? model : a.ParameterType == typeof(EarthParams) ? (object)p
            : a.ParameterType.FullName == "EarthMap.IPassState" ? gen
            : a.ParameterType.IsValueType ? throw new InvalidOperationException("placement ruler: context parameter " + a.Name)
            : null).ToArray());
        var publish = ctxType.GetMethod("Publish", Any);
        var withdraw = ctxType.GetMethod("Withdraw", Any);
        object before = instance.GetValue(null);
        instance.SetValue(null, gen);
        publish.Invoke(null, new[] { ctx });
        var reservationsField = typeof(TerrainModel).GetField("reservations", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException("TerrainModel.reservations");
        object reservationsBefore = reservationsField.GetValue(model);
        bool ownStore = false; long plantKey = 0; System.Collections.IDictionary plantEntries = null; object plantBefore = null;
        try
        {
            foreach (var pl in places) Place(pl.Name, pl.X, pl.Z);
            // one synthetic companion pad beside the first place, so the reserved-terrain clause decides some calls
            var (name0, x0, z0) = places[0];
            int rx = (int)Math.Floor(x0) + 160, rz = (int)Math.Floor(z0) + 160;
            var pad = new TerrainReservation("ruler-placement", rx, rz, rx + 32, rz + 32, model.SeaLevel + 8, 8, 16);
            var indexType = asm.GetType("EarthMap.Core.TerrainReservationIndex", true);
            reservationsField.SetValue(model, indexType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Single()
                .Invoke(new object[] { new[] { pad } }));
            Place("reservation", rx + 16, rz + 16);
            reservationsField.SetValue(model, reservationsBefore);
            // a river column always carries water, so the river clause never decides alone: one synthetic dry river (3 x 3
            // columns, river without water, above the sea) planted in the column store (restored after), on the first clear
            // site near a place (no water, river, low ground, road or reservation within 64 blocks), decides some calls
            var (dx0, dz0) = ClearSite();
            PlantDryRiver(dx0, dz0);
            Place("dry-river", dx0, dz0);
        }
        finally
        {
            Unplant();
            reservationsField.SetValue(model, reservationsBefore);
            withdraw.Invoke(null, new[] { ctx });
            instance.SetValue(null, before);
        }
        // nothing the level set may leak into a later level run in the same process
        if (instance.GetValue(null) != null) throw new InvalidOperationException("placement ruler: EarthWorldGen.Instance is still set after the level");
        if (ctxType.GetProperty("Current", Any)?.GetValue(null) != null) throw new InvalidOperationException("placement ruler: a generation context is still published after the level");

        void PlantDryRiver(int cx, int cz)
        {
            var storeType = typeof(ColumnStore);
            var store = ColumnStore.Of(model);
            if (store == null)
            {
                store = (ColumnStore)storeType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single().Invoke(new object[] { model, ColumnStore.DefaultCapacity });
                var table = (storeType.GetField("stores", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException("ColumnStore.stores")).GetValue(null);
                table.GetType().GetMethod("AddOrUpdate").Invoke(table, new object[] { model, store });
                ownStore = true;
            }
            int chunkX = cx >> 5, chunkZ = cz >> 5;
            var columns = new TerrainModel.Column[32 * 32];
            for (int i = 0; i < columns.Length; i++)
                columns[i] = model.GetColumn((chunkX << 5) + (i & 31), (chunkZ << 5) + (i >> 5));
            for (int z = cz - 1; z <= cz + 1; z++)
                for (int x = cx - 1; x <= cx + 1; x++)
                {
                    if (x >> 5 != chunkX || z >> 5 != chunkZ) throw new InvalidOperationException("placement ruler: the dry river crosses a chunk edge");
                    ref var c = ref columns[(z & 31) * 32 + (x & 31)];
                    c.River = true;
                    c.Water = waterNone;
                    c.WaterTop = -1;
                    c.Top = Math.Max(c.Top, model.SeaLevel + 4);
                }
            var entryType = storeType.GetNestedType("Entry", BindingFlags.NonPublic) ?? throw new MissingMemberException("ColumnStore.Entry");
            var entry = entryType.GetConstructors().Single().Invoke(new object[] { columns, 0L });
            plantKey = (long)storeType.GetMethod("Key", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { chunkX, chunkZ });
            plantEntries = (System.Collections.IDictionary)storeType.GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(store);
            plantBefore = plantEntries.Contains(plantKey) ? plantEntries[plantKey] : null;
            plantEntries[plantKey] = entry;
            ForgetLastChunk();
        }

        // the store keeps the last chunk this thread read; a planted or restored chunk must not be served from it
        void ForgetLastChunk() => (typeof(ColumnStore).GetField("lastColumns", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingFieldException("ColumnStore.lastColumns")).SetValue(null, null);

        void Unplant()
        {
            if (plantEntries == null)
            {
                if (ownStore) ColumnStore.Detach(model);
                return;
            }
            if (plantBefore != null) plantEntries[plantKey] = plantBefore; else plantEntries.Remove(plantKey);
            if (ownStore) ColumnStore.Detach(model);
            ForgetLastChunk();
        }

        void Place(string name, double px, double pz)
        {
            foreach (int dz in Offsets)
                foreach (int dx in Offsets)
                {
                    int x = (int)Math.Floor(px) + dx, z = (int)Math.Floor(pz) + dz;
                    // the surface guard: a structure without a schematic spans 16 blocks from its start; the result starts
                    // true, so only the guard's own write turns it false
                    var sargs = new object[] { null, new BlockPos(x, model.SeaLevel, z), true };
                    bool go = (bool)surface.Invoke(null, sargs);
                    bool kept = (bool)sargs[2];
                    m.Add("surface", x); m.Add("surface", z); m.Add("surface", go); m.Add("surface", kept);
                    // the prefix's return and its result must agree: refusing is returning false and writing false
                    if (go != kept) witness["disagreements"]++;
                    Witness("surface", x, z, x + 16, z + 16, !go);
                    foreach (int span in VillageSpans)
                    {
                        var vargs = new object[] { new Cuboidi(x, model.SeaLevel, z, x + span, model.SeaLevel + 8, z + span), true };
                        village.Invoke(null, vargs);
                        bool allowed = (bool)vargs[1];
                        m.Add("village." + span, x); m.Add("village." + span, z); m.Add("village." + span, allowed);
                        Witness("village", x, z, x + span, z + span, !allowed);
                    }
                }
        }

        bool Road(int x0, int z0, int x1, int z1) => blocks != null && (bool)blocks.Invoke(roadPass, new object[] { (double)x0, (double)z0, (double)x1, (double)z1 });

        (int X, int Z) ClearSite()
        {
            var steps = new[] { (-160, -160), (160, -160), (-160, 160), (160, 160), (-320, 0), (0, -320), (320, 0), (0, 320) };
            foreach (var pl in places)
                foreach (var (ox, oz) in steps)
                {
                    int cx = (((int)Math.Floor(pl.X) + ox) >> 5 << 5) + 16, cz = (((int)Math.Floor(pl.Z) + oz) >> 5 << 5) + 16;
                    if (!Scan(cx - 64, cz - 64, cx + 64, cz + 64).Any && !Road(cx - 64, cz - 64, cx + 64, cz + 64)
                        && !model.IntersectsReservedTerrain(cx - 64, cz - 64, cx + 64, cz + 64))
                        return (cx, cz);
                }
            throw new InvalidOperationException("placement ruler: no clear site for the dry river near any place");
        }

        // the ruler's own reading of each box, counted as witnesses where one clause alone decides it: without that clause
        // the guard's answer would flip (so a plant there changes a measured answer)
        void Witness(string guard, int x0, int z0, int x1, int z1, bool refused)
        {
            bool reserved = model.IntersectsReservedTerrain(x0, z0, x1, z1);
            var s = Scan(x0, z0, x1, z1);
            bool road = Road(x0, z0, x1, z1);
            bool expected = reserved || s.Any || road;
            m.Add(guard + ".agrees", expected == refused);
            if (expected != refused) witness["disagreements"]++;
            if (reserved && !s.Any && !road) witness[guard + ".reserved"]++;
            if (!reserved && !road && s.Water && !s.RiverOrLow) witness[guard + ".water"]++;
            if (!reserved && !road && s.River && !s.WaterOrLow) witness[guard + ".river"]++;
            if (!reserved && !road && s.Low && !s.WaterOrRiver) witness[guard + ".low"]++;
            if (road && !reserved && !s.Any) witness[guard + ".road"]++;
            if ((reserved || s.Any) && road) witness[guard + ".short-circuit"]++;
            if (!expected) witness[guard + ".pass"]++;
            // the far edge per axis: a match only on the extra samples of the x edge (or only of the z edge)
            if (!reserved && !road && s.Any && !s.Inside && s.EdgeX && !s.EdgeZ) witness[guard + ".far-edge-x"]++;
            if (!reserved && !road && s.Any && !s.Inside && s.EdgeZ && !s.EdgeX) witness[guard + ".far-edge-z"]++;
            if (!expected && Scan(x0, z0, x1 + 1, z1).Any) witness[guard + ".one-past-x"]++;
            if (!expected && Scan(x0, z0, x1, z1 + 1).Any) witness[guard + ".one-past-z"]++;
        }

        // the footprint's samples as the guards take them (every 3 blocks and the far edges), each predicate over all of them;
        // Inside: a match off the extra far-edge samples (those not on the 3-block grid)
        Samples Scan(int x0, int z0, int x1, int z1)
        {
            var s = new Samples();
            for (int z = z0; ; z = Math.Min(z + 3, z1))
            {
                for (int x = x0; ; x = Math.Min(x + 3, x1))
                {
                    var c = ColumnStore.Near(model, x, z);
                    bool w = c.Water != waterNone, r = c.River, l = c.Top < model.SeaLevel - 1;
                    s.Water |= w; s.River |= r; s.Low |= l;
                    s.RiverOrLow |= r || l; s.WaterOrLow |= w || l; s.WaterOrRiver |= w || r;
                    bool edgeX = x == x1 && (x1 - x0) % 3 != 0, edgeZ = z == z1 && (z1 - z0) % 3 != 0;
                    if (w || r || l)
                    {
                        if (!edgeX && !edgeZ) s.Inside = true;
                        s.EdgeX |= edgeX; s.EdgeZ |= edgeZ;
                    }
                    if (x >= x1) break;
                }
                if (z >= z1) break;
            }
            return s;
        }
    }

    sealed class Samples
    {
        public bool Water, River, Low, RiverOrLow, WaterOrLow, WaterOrRiver, Inside, EdgeX, EdgeZ;
        public bool Any => Water || River || Low;
    }

    sealed class Measures : IDisposable
    {
        readonly SortedDictionary<string, Digest> all = new(StringComparer.Ordinal);
        public void Add(string name, object value)
        {
            if (!all.TryGetValue(name, out var digest)) all.Add(name, digest = new Digest());
            digest.Value(value);
        }
        public IEnumerable<string> Lines() => all.Select(kv => "measure " + kv.Key + " " + kv.Value.Finish() + " " + kv.Value.Count);
        public void Dispose() { foreach (var d in all.Values) d.Dispose(); }
    }

    sealed class Digest : IDisposable
    {
        readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Count { get; private set; }
        void Word(long bits) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, bits); hash.AppendData(b); }
        public void Value(object value)
        {
            switch (value)
            {
                case double d: Word(BitConverter.DoubleToInt64Bits(d)); break;
                case float f: Word(BitConverter.SingleToInt32Bits(f)); break;
                case int i: Word(i); break;
                case long l: Word(l); break;
                case bool b: Word(b ? 1 : 0); break;
                case string s: { var bytes = Encoding.UTF8.GetBytes(s); Word(bytes.Length); hash.AppendData(bytes); break; }
                default: throw new ArgumentException("placement ruler: no digest for " + value?.GetType().FullName);
            }
            Count++;
        }
        public string Finish() => Convert.ToHexString(hash.GetHashAndReset());
        public void Dispose() => hash.Dispose();
    }
}
