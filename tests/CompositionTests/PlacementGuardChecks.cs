// (SU-0013 step P, Earth docs/architecture/target.md 18.12, Codex C7) The structure guards read the roads through the
// generation context's pass state (WorldGenerationContext.Passes -> IPassState.Current -> ICurrent.BlocksStructure). On a
// dry synthetic model (no reservation, no water, river or sea floor under any footprint) the road operand decides every
// call, so a counting fake proves the read: a sequential oracle per box, then 8 threads interleaving the surface and village
// guards with the underground guard's prefix -> deferred check -> finalizer, comparing every answer with the oracle. No code
// of the guards, their closures included, reaches the registrar or its roads but through the context.
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

static partial class Checks
{
    /// <summary>A pass state whose road answer is a fixed function of the box, counting its reads; Current null when absent.</summary>
    sealed class RoadPassFake(bool absent) : IPassState
    {
        internal readonly RoadCurrent Road = new();
        public IPassState.ICurrent Current => absent ? null : Road;
        public ChunkColumnGenerationDelegate Guarded(string pass, Action<IChunkColumnGenerateRequest> handler) => throw new NotImplementedException();
        public void FailedPass(string pass, IServerChunk[] chunks, int chunkX, int chunkZ, Exception e) => throw new NotImplementedException();
        public void ThrowIfRefusedChunk(IServerChunk[] chunks, int chunkX, int chunkZ) => throw new NotImplementedException();
        public int RockFloorTop(int x, int z, IMapChunk mapChunk) => throw new NotImplementedException();
        public bool StoppingBeforeRunning => throw new NotImplementedException();
    }

    internal sealed class RoadCurrent : IPassState.ICurrent
    {
        internal long Reads, WrongBox;
        [ThreadStatic] internal static (double X0, double Z0, double X1, double Z1)? Expected;
        public bool Active => true;
        public TerrainModel Model => null;
        public ICoreServerAPI Api => null;
        public long NoiseSeed => 0;
        public RegionalTreeCatalog RegionalTrees => null;
        public RegionalTreeCatalog DesertTreeRanges => null;
        public bool TraceTreeSelections => false;
        public bool TreesOff(int x, int z) => false;
        public IColumnSites WaterTable => null;
        public ILogger Logger => null;
        public bool BlocksStructure(double x0, double z0, double x1, double z1)
        {
            Interlocked.Increment(ref Reads);
            if (Expected != (x0, z0, x1, z1)) Interlocked.Increment(ref WrongBox);
            return Answer(x0, z0, x1, z1);
        }
        /// <summary>The road oracle: blocks about a third of the boxes, and depends on all four bounds.</summary>
        internal static bool Answer(double x0, double z0, double x1, double z1)
            => (((long)Math.Floor(x0 / 16) * 3 + (long)Math.Floor(z0 / 16) * 5 + (long)(x1 - x0) + 2 * (long)(z1 - z0)) % 3 + 3) % 3 == 0;
    }

    const int GuardGridMin = -96, GuardGridMax = 96, GuardChunkReach = 6, WideSide = 24;

    /// <summary>The schematics of the test's structure, one 24 x 8 x 10 block, so its footprint is not the 16-block default.</summary>
    static BlockSchematicStructure[][] wideSchematics;
    static ref BlockSchematicStructure[][] WideSchematics(WorldGenStructure structure) => ref wideSchematics;

    /// <summary>A model with no reservation and every column dry, its column store holding the chunks the guards sample.</summary>
    static TerrainModel DryModel()
    {
        var model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
        var t = typeof(TerrainModel);
        t.GetField("reservationLock", Any).SetValue(model, new object());
        var index = t.GetField("reservations", Any);
        index.SetValue(model, index.FieldType.GetField("Empty", BindingFlags.Public | BindingFlags.Static).GetValue(null));
        t.GetField("Vertical", Any).SetValue(model, VerticalScale.ForWorld(384, 165));
        model.SealTerrainReservations();
        var store = ColumnStore.Attach(model, model.PlanSealed, () => model.Fine != null);
        var entries = typeof(ColumnStore).GetField("entries", Any).GetValue(store);
        var entry = typeof(ColumnStore).GetNestedType("Entry", BindingFlags.NonPublic);
        var key = typeof(ColumnStore).GetMethod("Key", Any);
        var tryAdd = entries.GetType().GetMethod("TryAdd");
        int area = (int)typeof(ColumnStore).GetField("Area", Any).GetValue(null);
        var dry = new TerrainModel.Column[area];
        for (int i = 0; i < area; i++) { dry[i].Top = model.SeaLevel + 20; dry[i].WaterTop = -1; dry[i].NearLakeTop = -1; dry[i].IceBottom = int.MaxValue; }
        for (int cx = -GuardChunkReach; cx <= GuardChunkReach; cx++)
            for (int cz = -GuardChunkReach; cz <= GuardChunkReach; cz++)
                tryAdd.Invoke(entries, new[] { key.Invoke(null, new object[] { cx, cz }), Activator.CreateInstance(entry, Any, null, new object[] { dry, 0L }, null) });
        return model;
    }

    /// <summary>No method of StructurePlacementGuards or of its nested and compiler-generated types names a member of
    /// EarthWorldGen or RoadPass: the road is read only through the context's pass state.</summary>
    static void GuardsReachNoRegistrar()
    {
        var banned = new[] { typeof(EarthWorldGen), typeof(EarthWorldGen).Assembly.GetTypes().Single(t => t.Name == "RoadPass") };
        var types = new List<Type> { typeof(StructurePlacementGuards) };
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(Any));
        int scanned = 0;
        foreach (var type in types)
            foreach (var m in type.GetMethods(Any | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Any | BindingFlags.DeclaredOnly)))
            {
                var il = Instructions(m, out bool complete);
                Check(complete, $"{type.Name}.{m.Name}'s body read to the end");
                foreach (var x in il)
                {
                    if (x.Op.OperandType is not (OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok or OperandType.InlineType)) continue;
                    MemberInfo member;
                    try
                    {
                        var t = m.DeclaringType;
                        member = m.Module.ResolveMember((int)x.Operand, t != null && t.IsGenericType ? t.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null);
                    }
                    catch { member = null; }
                    Check(member != null, $"{type.Name}.{m.Name}: the token at IL_{x.Offset:x4} resolves");
                    var owner = member as Type ?? member.DeclaringType;
                    Check(!banned.Contains(owner), $"{type.Name}.{m.Name} names {owner?.Name}.{member.Name} at IL_{x.Offset:x4}: the guards reach the roads only through the context's pass state");
                }
                scanned++;
            }
        Check(scanned > 20, $"the guards' methods were scanned ({scanned})");
        Console.WriteLine($"placement guards: {scanned} methods of the guards and their closures name neither EarthWorldGen nor RoadPass");
    }

    internal static void PlacementGuardReads()
    {
        var ctxType = typeof(EarthWorldGen).Assembly.GetType("EarthMap.WorldGenerationContext", true);
        var passesMember = ctxType.GetMember("Passes", Any).SingleOrDefault();
        var road = typeof(IPassState.ICurrent).GetMethod("BlocksStructure");
        Check(passesMember != null && road != null, "the context has Passes and ICurrent has BlocksStructure (18.12)");
        GuardsReachNoRegistrar();
        var ctor = ctxType.GetConstructors(Any).Single();
        var publish = ctxType.GetMethod("Publish", Any);
        var currentCtx = ctxType.GetProperty("Current", Any);
        object Passes(object ctx) => passesMember is FieldInfo f ? f.GetValue(ctx) : ((PropertyInfo)passesMember).GetValue(ctx);
        Check(passesMember is FieldInfo { IsInitOnly: true, IsStatic: false } pf && pf.FieldType == typeof(IPassState),
            $"the context's Passes is a readonly IPassState instance field ({passesMember.MemberType} {passesMember})");
        TerrainModel model = null;
        object Make(IPassState ps) => ctor.Invoke(ctor.GetParameters().Select(p => p.ParameterType == typeof(IPassState) ? ps
            : p.ParameterType == typeof(TerrainModel) ? model : p.ParameterType == typeof(EarthParams) ? new EarthParams() : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
        var present = new RoadPassFake(false);
        var absent = new RoadPassFake(true);
        var structure = (WorldGenStructure)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenStructure));
        var schematic = (BlockSchematicStructure)RuntimeHelpers.GetUninitializedObject(typeof(BlockSchematicStructure));
        schematic.SizeX = WideSide; schematic.SizeY = 8; schematic.SizeZ = 10;
        wideSchematics = new[] { new[] { schematic } };
        var schematicsBefore = StructurePlacementGuards.SchematicsRef;
        var boxes = new List<(int X, int Z, int Dx, int Dz)>();
        for (int x = GuardGridMin; x < GuardGridMax; x += 16)
            for (int z = GuardGridMin; z < GuardGridMax; z += 16)
                foreach (var (dx, dz) in new[] { (16, 16), (15, 16), (16, 15) }) boxes.Add((x, z, dx, dz));

        object before = currentCtx.GetValue(null);
        StructurePlacementGuards.ResetCounters();
        long calls = 0, wrong = 0, villageBlocked = 0;
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        // a planted fault may call this hook between the context's publication and its pass state's: a guard on another
        // thread then must not find the context published without it
        var hook = ctxType.GetField("PlantHook", Any);
        long halfBuilt = 0;
        if (hook != null) hook.SetValue(null, (Action)(() =>
        {
            var reader = new Thread(() =>
            {
                try
                {
                    var c = currentCtx.GetValue(null);
                    if (c != null && Passes(c) == null) Interlocked.Increment(ref halfBuilt);
                    bool r = true;
                    StructurePlacementGuards.SurfaceStructureGuard(null, new BlockPos(0, 100, 0), ref r);
                }
                catch (Exception e) { Interlocked.Increment(ref halfBuilt); errors.Enqueue(e); }
            }) { IsBackground = true };
            reader.Start();
            if (!reader.Join(TimeSpan.FromSeconds(10))) Interlocked.Increment(ref halfBuilt);
        }));
        object ctxPresent = null, ctxAbsent = null;
        try
        {
            model = DryModel();
            StructurePlacementGuards.SchematicsRef = WideSchematics;
            ctxPresent = Make(present);
            ctxAbsent = Make(absent);
            Check(Interlocked.Read(ref halfBuilt) == 0 && errors.IsEmpty, $"no guard finds a context published before its pass state ({halfBuilt} times)");
            // one call of each guard on one box, checked against the oracle; true when the answer was right
            bool One(bool roads, (int X, int Z, int Dx, int Dz) b, bool withStructure)
            {
                var start = new BlockPos(b.X, 100, b.Z);
                int side = withStructure ? WideSide : 16;
                bool expectSurface = roads && RoadCurrent.Answer(b.X, b.Z, b.X + side, b.Z + side);
                RoadCurrent.Expected = (b.X, b.Z, b.X + side, b.Z + side);
                bool result = true;
                bool go = StructurePlacementGuards.SurfaceStructureGuard(withStructure ? structure : null, start, ref result);
                bool ok = go == !expectSurface && result == !expectSurface;
                bool expectVillage = roads && RoadCurrent.Answer(b.X, b.Z, b.X + b.Dx, b.Z + b.Dz);
                RoadCurrent.Expected = (b.X, b.Z, b.X + b.Dx, b.Z + b.Dz);
                var location = new Cuboidi(b.X, 100, b.Z, b.X + b.Dx, 110, b.Z + b.Dz);
                bool kept = true;
                StructurePlacementGuards.VillageBuildingGuard(location, ref kept);
                ok &= kept == !expectVillage;
                if (expectVillage) Interlocked.Increment(ref villageBlocked);
                bool refused = false;
                StructurePlacementGuards.VillageBuildingGuard(location, ref refused);
                ok &= !refused;
                // the underground guard's prefix, its deferred check at WouldOverlapAt, and its finalizer, around the others
                StructurePlacementGuards.DeferUndergroundStructureGuard(structure, start, out var state);
                bool overlap = false;
                bool underground = StructurePlacementGuards.DeferredUndergroundGuard(structure, start, null, ref overlap);
                StructurePlacementGuards.ClearDeferredUndergroundGuard(state);
                ok &= underground && !overlap;
                RoadCurrent.Expected = null;
                Interlocked.Add(ref calls, 4);
                return ok;
            }

            // the sequential oracle
            publish.Invoke(null, new[] { ctxPresent });
            Check(ReferenceEquals(currentCtx.GetValue(null), ctxPresent) && ReferenceEquals(Passes(ctxPresent), present), "the test context is published with its pass state");
            int seq = 0;
            foreach (var b in boxes) { if (!One(true, b, (seq++ & 1) == 0)) wrong++; }
            Check(wrong == 0, $"sequential oracle: every guard answer follows the road fake ({wrong} of {boxes.Count} boxes wrong)");
            Check(present.Road.Reads == 2L * boxes.Count, $"sequential oracle: one road read per surface and village call that reached the road ({present.Road.Reads} reads, {2 * boxes.Count} expected)");
            publish.Invoke(null, new[] { ctxAbsent });
            foreach (var b in boxes.Take(32)) { if (!One(false, b, false)) wrong++; }
            Check(wrong == 0 && absent.Road.Reads == 0, "with no current registrar the road blocks nothing and is not read");
            publish.Invoke(null, new[] { ctxPresent });

            // 8 threads interleaved
            present.Road.Reads = 0;
            var perThread = new long[8];
            using var startLine = new Barrier(8);
            var threads = Enumerable.Range(0, 8).Select(index => new Thread(() =>
            {
                try
                {
                    if (!startLine.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("guard thread start barrier");
                    var rng = new Random(index);
                    for (int n = 0; n < 2000; n++)
                    {
                        var b = boxes[rng.Next(boxes.Count)];
                        if (!One(true, b, (n & 1) == 0)) Interlocked.Increment(ref wrong);
                        perThread[index]++;
                    }
                }
                catch (Exception e) { errors.Enqueue(e); }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            bool joined = threads.Select(thread => thread.Join(TimeSpan.FromSeconds(60))).ToList().All(j => j);
            Check(joined, "all eight guard threads finished within 60 seconds");
            Check(errors.IsEmpty, "the guard threads saw no exception: " + (errors.TryPeek(out var error) ? error.ToString() : "none"));
            Check(wrong == 0, $"interleaved: every guard answer follows the road fake ({wrong} wrong)");
            Check(perThread.All(n => n == 2000) && present.Road.Reads == 2L * perThread.Sum(), $"interleaved: every thread's surface and village calls read the road ({present.Road.Reads} reads for {perThread.Sum()} boxes)");
            Check(present.Road.WrongBox == 0, $"the road is asked about the guard's own box, x and z apart ({present.Road.WrongBox} wrong boxes)");
            string report = StructurePlacementGuards.Report();
            Check(report.Contains($"village buildings kept out of water: {villageBlocked},", StringComparison.Ordinal),
                $"the village counter counts each refused building once, none already refused ({villageBlocked} expected; {report})");
        }
        finally
        {
            hook?.SetValue(null, null);
            StructurePlacementGuards.SchematicsRef = schematicsBefore;
            publish.Invoke(null, new[] { before });
            if (model != null) ColumnStore.Detach(model);
            StructurePlacementGuards.ResetCounters();
        }
        Check(ReferenceEquals(currentCtx.GetValue(null), before), "the published context is put back");
        Console.WriteLine($"placement guards: {calls} guard calls on 8 threads and in order, {present.Road.Reads} interleaved road reads through ICurrent.BlocksStructure, each answer the road fake's");
    }
}
