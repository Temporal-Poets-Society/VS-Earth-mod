// (1.23 port P3b, design 3.2 and review F3.4) The five structure guard shims, by behaviour: Earth's own table
// (PatchVanilla.Table) binds them with real Harmony on the installed game's WorldGenStructure methods, the patched methods are
// called with a SchematicPlacementData, and each answer must equal the 1.22 answer: the position method called with the
// entry position (on 1.22 Harmony handed it exactly that). A stand-in for vanilla's body, the last prefix, says "placed"
// when the prefixes before it let vanilla run; for the underground entry it moves the position as 1.23 does
// (AdjustStartPos in place on the direct path, the pathway offset on the cave path) and calls the patched WouldOverlapAt,
// so the deferred check runs in 1.23's order. Every place set holds a refusal and an allow. Planted faults (a wrong
// binding, a flipped answer, a position read after the move, true on a null data, a shim calling another guard) must
// each fail. Cylinder World's rule (owner cylinderworld.earthpolar): Earth's prefixes only refuse, leave StartPos alone and
// take no priority, so a refusing prefix of the other owner gives the same outcomes in either order.
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Datastructures;
using Vintagestory.ServerMods;
using Feature = EarthMap.PatchVanilla.Feature;

static partial class Checks
{
    const string CwOwner = "cylinderworld.earthpolar";
    static readonly Feature[] ShimFeatures = { Feature.StructureSizes, Feature.StructuresWherePeopleLived, Feature.SurfaceRuinsOutOfWater,
        Feature.SurfaceStructuresOutOfWater, Feature.ShallowWaterStructures, Feature.UndergroundStructures };

    static MethodInfo Wgs(string name) => AccessTools.Method(typeof(WorldGenStructure), name)
        ?? throw new MissingMethodException("WorldGenStructure." + name);

    // ------------------------------------------------------------------ the stand-in for vanilla's bodies

    [ThreadStatic] static BlockPos standInSaw;
    [ThreadStatic] static BlockSchematicStructure standInSchematic;
    [ThreadStatic] static (int X, int Y, int Z) caveMove;

    static bool StandIn(SchematicPlacementData data, bool __runOriginal, ref bool __result)
    {
        if (!__runOriginal) return false;
        standInSaw = data?.StartPos?.Copy() ?? new BlockPos(int.MinValue, int.MinValue, int.MinValue);
        __result = true;
        return false;
    }

    static bool UndergroundStandIn(WorldGenStructure __instance, SchematicPlacementData data, bool __runOriginal, ref bool __result)
    {
        if (!__runOriginal) return false;
        standInSaw = data?.StartPos?.Copy() ?? new BlockPos(int.MinValue, int.MinValue, int.MinValue);
        __result = true;
        if (data?.StartPos == null) return false;
        var s = standInSchematic;
        // 1.23: tryGenerateAttachedToCave moves the position by the pathway (WorldGenStructure.cs:780-817), the direct path by
        // AdjustStartPos (:720), both in place, before WouldOverlapAt (:826, :734)
        if (s.PathwayStarts?.Length > 0) data.StartPos.Add(caveMove.X, caveMove.Y, caveMove.Z);
        else s.AdjustStartPos(data.StartPos, __instance.Origin);
        __result = !(bool)Wgs("WouldOverlapAt").Invoke(__instance, new object[] { null, data.StartPos, s, null });
        return false;
    }

    static bool OverlapStandIn(bool __runOriginal, ref bool __result)
    {
        if (__runOriginal) __result = false;
        return false;
    }

    // Cylinder World's kind of prefix on TryGenerate: refuses on odd x + z, notes what it read
    [ThreadStatic] static BlockPos cwSaw;
    static bool CwStandIn(SchematicPlacementData data, ref bool __result)
    {
        cwSaw = data?.StartPos?.Copy();
        if (data?.StartPos == null || ((data.StartPos.X + data.StartPos.Z) & 1) == 0) return true;
        __result = false;
        return false;
    }

    // ------------------------------------------------------------------ the planted faults

    static bool PlantFlippedSettlement(SchematicPlacementData data, ref bool __result)
    {
        bool go = StructurePlacementGuards.StructureWherePeopleLivedGuard(data?.StartPos, ref __result);
        if (!go) return true;
        __result = false;
        return false;
    }

    static bool PlantTrueOnNull(SchematicPlacementData data, ref bool __result)
    {
        if (data == null) { __result = true; return false; }
        return StructurePlacementGuards.StructureWherePeopleLivedShim(data, ref __result);
    }

    static bool PlantRiverCallsSurface(WorldGenStructure __instance, SchematicPlacementData data, ref bool __result)
        => StructurePlacementGuards.SurfaceStructureGuard(__instance, data?.StartPos, ref __result);

    static bool PlantDeferAtOverlap(WorldGenStructure __instance, [HarmonyArgument(1)] BlockPos pos)
    {
        StructurePlacementGuards.DeferUndergroundStructureGuard(__instance, pos, out _);
        return true;
    }

    static void PlantUpFrontLate(WorldGenStructure __instance, SchematicPlacementData data, ref bool __result)
    {
        bool r = __result;
        if (!StructurePlacementGuards.UndergroundStructureGuard(__instance, data?.StartPos, ref r)) __result = false;
    }

    // ------------------------------------------------------------------ the worlds

    /// <summary>The synthetic world of the water guards: dry land, chunk column x 2 (x 64..95) sea, chunk column x -3 (x -96..-65)
    /// a river, each over every z of the store (chunks -6..6).</summary>
    static TerrainModel ShimModel()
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
        TerrainModel.Column[] Fill(System.Func<TerrainModel.Column> make) { var a = new TerrainModel.Column[area]; for (int i = 0; i < area; i++) a[i] = make(); return a; }
        int sea = model.SeaLevel;
        var dry = Fill(() => new TerrainModel.Column { Top = sea + 20, WaterTop = -1, NearLakeTop = -1, IceBottom = int.MaxValue });
        var wet = Fill(() => new TerrainModel.Column { Top = sea - 10, WaterTop = sea, Water = TerrainColumns.WaterSea, NearLakeTop = -1, IceBottom = int.MaxValue });
        var river = Fill(() => new TerrainModel.Column { Top = sea + 15, WaterTop = sea + 18, River = true, NearLakeTop = -1, IceBottom = int.MaxValue });
        for (int cx = -GuardChunkReach; cx <= GuardChunkReach; cx++)
            for (int cz = -GuardChunkReach; cz <= GuardChunkReach; cz++)
                tryAdd.Invoke(entries, new[] { key.Invoke(null, new object[] { cx, cz }),
                    Activator.CreateInstance(entry, Any, null, new object[] { cx == 2 ? wet : cx == -3 ? river : dry, 0L }, null) });
        return model;
    }

    static WorldGenerationContext Context(TerrainModel model, WorldGenRules rules)
        => new WorldGenerationContext(null, model, new EarthParams(), rules, new RoadPassFake(true), null, null);

    static WorldGenStructure Structure(EnumOrigin origin, BlockSchematicStructure schematic)
    {
        var s = (WorldGenStructure)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenStructure));
        s.Origin = origin;
        typeof(WorldGenStructure).GetField("schematicDatas", Any).SetValue(s, new[] { new[] { schematic } });
        return s;
    }

    // ------------------------------------------------------------------ binding and calling

    /// <summary>The shims' features of Earth's own table, each changed by <paramref name="change"/> (a planted fault).</summary>
    static PatchVanilla.Spec[] ShimSpecs(System.Func<PatchVanilla.Spec, PatchVanilla.Spec> change = null)
        => PatchVanilla.Table(null).Where(s => ShimFeatures.Contains(s.Feature)).Select(s => change?.Invoke(s) ?? s).ToArray();

    static PatchVanilla.Spec Rebound(PatchVanilla.Spec s, System.Func<PatchVanilla.Bind[]> binds, bool keepInstead = false)
        => new(s.Feature, s.What, s.Without, binds) { Needs = s.Needs, Instead = keepInstead ? s.Instead : null };

    static int shimRun;

    /// <summary>Binds <paramref name="specs"/> under a fresh Earth owner, runs <paramref name="body"/>, takes the patches back.</summary>
    static List<string> WithShims(PatchVanilla.Spec[] specs, System.Func<Harmony, List<string>> body, List<string> lines = null)
    {
        var harmony = new Harmony("earth.tests.shims." + (++shimRun));
        lines ??= new List<string>();
        var pv = new PatchVanilla(harmony, "test", "1.23-test", lines.Add, lines.Add);
        try
        {
            pv.Apply(specs);
            return body(harmony);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    /// <summary>One call of a patched entry: its answer, and where the stand-in for vanilla saw the position (null: not reached).</summary>
    static (bool Placed, BlockPos Saw, BlockPos After) ShimCall(MethodInfo m, WorldGenStructure s, SchematicPlacementData data)
    {
        standInSaw = null;
        var args = m.GetParameters().Length == 2 ? new object[] { data, 0 } : new object[] { data };
        bool placed = (bool)m.Invoke(s, args);
        return (placed, standInSaw, data?.StartPos?.Copy());
    }

    static SchematicPlacementData Data(BlockPos pos) => new SchematicPlacementData(null, null) { StartPos = pos };

    /// <summary>The cases of one guard: the 1.22 answer (the position method at the entry) against the patched entry's, on every
    /// place; a null data lets vanilla run; a position the stand-in saw is the entry's. Problems as lines (none: pass).</summary>
    static List<string> Compare(string name, MethodInfo entry, IEnumerable<(WorldGenStructure S, BlockPos Pos, string Label)> places,
        System.Func<WorldGenStructure, BlockPos, bool> allows122)
    {
        var problems = new List<string>();
        int allowed = 0, refused = 0;
        foreach (var (s, pos, label) in places)
        {
            bool expect = allows122(s, pos.Copy());
            if (expect) allowed++; else refused++;
            var data = Data(pos.Copy());
            var (placed, saw, after) = ShimCall(entry, s, data);
            if (placed != expect) problems.Add($"{name} at {label} ({pos}): {(placed ? "placed" : "refused")}, 1.22 {(expect ? "allows" : "refuses")}");
            if (saw != null && !saw.Equals(pos)) problems.Add($"{name} at {label}: vanilla saw {saw}, not the entry {pos}");
            if (saw == null && !after.Equals(pos)) problems.Add($"{name} at {label}: the refusal moved the position to {after}");
        }
        if (allowed == 0 || refused == 0) problems.Add($"{name}: the places hold {allowed} allows and {refused} refusals, not both");
        var none = ShimCall(entry, places.First().S, null);
        if (!none.Placed || none.Saw == null) problems.Add($"{name}: a null data {(none.Saw == null ? "did not let vanilla run" : "was refused")}");
        return problems;
    }

    // ------------------------------------------------------------------ the shims, one harness each

    static List<string> SettlementCases(Harmony _, TerrainModel model)
    {
        var s = Structure(EnumOrigin.BottomCenter, Schematic24());
        var places = new List<(WorldGenStructure, BlockPos, string)>();
        foreach (var (label, lat, lon) in new[] { ("Lisbon", 38.72, -9.14), ("Paris", 48.86, 2.35), ("Greenland Summit", 72.58, -38.46),
            ("McMurdo", -77.85, 166.67), ("Antarctic plateau", -80.0, 30.0), ("Lhasa", 29.65, 91.1) })
        {
            model.Geometry.FromGeo(lat, lon, out double x, out double z);
            places.Add((s, new BlockPos((int)x, 140, (int)z), label));
        }
        return Compare("settlement shim", Wgs("TryGenerate"), places, (st, p) => { bool r = true; return StructurePlacementGuards.StructureWherePeopleLivedGuard(p, ref r); });
    }

    static BlockSchematicStructure Schematic24() => new BlockSchematicStructure { SizeX = WideSide, SizeY = 8, SizeZ = 10 };

    static readonly int[] SurfaceXs = { -150, -100, -70, 0, 40, 50, 80, 120 };

    static List<string> SurfaceCases(string entry)
    {
        var s = Structure(EnumOrigin.BottomCenter, Schematic24());
        var places = SurfaceXs.SelectMany(x => new[] { -40, 30 }.Select(z => (s, new BlockPos(x, 180, z), $"x {x} z {z}"))).ToList();
        return Compare($"surface shim on {entry}", Wgs(entry), places, (st, p) => { bool r = true; return StructurePlacementGuards.SurfaceStructureGuard(st, p, ref r); });
    }

    static List<string> RiverCases(TerrainModel model)
    {
        var s = Structure(EnumOrigin.BottomCenter, Schematic24());
        var places = SurfaceXs.Select(x => (s, new BlockPos(x, 180, 7), $"x {x}")).ToList();
        var rivers = model.Rivers;
        model.Rivers = (RiverNetwork)RuntimeHelpers.GetUninitializedObject(typeof(RiverNetwork));
        try { return Compare("river shim", Wgs("TryGenerateInShallowWater"), places, (st, p) => { bool r = true; return StructurePlacementGuards.RiverStructureGuard(st, p, ref r); }); }
        finally { model.Rivers = rivers; }
    }

    static readonly int[] UndergroundXs = { -160, 0, 45, 56, 80, 114, 140 };

    /// <summary>Underground, every origin, the direct path and the cave path. Deferred (WouldOverlapAt, 1.23's order): the 1.22
    /// answer is the deferred check's on 1.22's call (the entry noted, the check at the unmoved position, or on the cave path at the
    /// moved one with the cave schematic). Up front (the Instead spec): the guard at the entry.</summary>
    static List<string> UndergroundCases(bool deferred)
    {
        var problems = new List<string>();
        var cave = new BlockSchematicStructure { SizeX = 12, SizeY = 6, SizeZ = 12, PathwayStarts = new[] { new BlockPos(3, 0, 4) } };
        foreach (EnumOrigin origin in Enum.GetValues(typeof(EnumOrigin)))
            foreach (var (schematic, move) in new[] { (Schematic24(), (0, 0, 0)), (cave, (-9, 1, 6)) })
            {
                standInSchematic = schematic;
                caveMove = move;
                var s = Structure(origin, Schematic24());
                var places = UndergroundXs.Select(x => (s, new BlockPos(x, 160, 11), $"x {x}")).ToList();
                bool isCave = schematic.PathwayStarts?.Length > 0;
                problems.AddRange(Compare($"underground {(deferred ? "deferred" : "up-front")} shim, {origin}, {(isCave ? "cave" : "direct")} path",
                    Wgs("TryGenerateUnderground"), places, (st, entry) =>
                    {
                        if (!deferred || !isCave) { bool r = true; return StructurePlacementGuards.UndergroundStructureGuard(st, entry, ref r); }
                        StructurePlacementGuards.DeferUndergroundStructureGuard(st, entry, out var state);
                        var moved = entry.AddCopy(move.Item1, move.Item2, move.Item3);
                        bool overlap = false;
                        bool go = StructurePlacementGuards.DeferredUndergroundGuard(st, moved, schematic, ref overlap);
                        StructurePlacementGuards.ClearDeferredUndergroundGuard(state);
                        return go && !overlap;
                    }));
            }
        return problems;
    }

    static List<string> AllShims(Harmony h, TerrainModel world, TerrainModel water, WorldGenRules rules, bool upFront)
    {
        var problems = new List<string>();
        var before = WorldGenerationContext.Current;
        try
        {
            WorldGenerationContext.Publish(Context(world, rules));
            problems.AddRange(SettlementCases(h, world));
            WorldGenerationContext.Publish(Context(water, rules));
            problems.AddRange(SurfaceCases("TryGenerateRuinAtSurface"));
            problems.AddRange(SurfaceCases("TryGenerateAtSurface"));
            problems.AddRange(RiverCases(water));
            problems.AddRange(UndergroundCases(!upFront));
        }
        finally { WorldGenerationContext.Publish(before); StructurePlacementGuards.ResetCounters(); }
        return problems;
    }

    static List<string> InContext(TerrainModel model, WorldGenRules rules, System.Func<List<string>> body)
    {
        var before = WorldGenerationContext.Current;
        WorldGenerationContext.Publish(Context(model, rules));
        try { return body(); }
        finally { WorldGenerationContext.Publish(before); StructurePlacementGuards.ResetCounters(); }
    }

    internal static void StructureShims(string root)
    {
        // the stand-ins for vanilla's bodies, last of the prefixes
        var standIns = new Harmony("earth.tests.shims.standin");
        HarmonyMethod Last(string name) => new(typeof(Checks), name) { priority = Priority.Last };
        foreach (var name in new[] { "TryGenerate", "TryGenerateRuinAtSurface", "TryGenerateAtSurface", "TryGenerateInShallowWater" })
            standIns.Patch(Wgs(name), prefix: Last(nameof(StandIn)));
        standIns.Patch(Wgs("TryGenerateUnderground"), prefix: Last(nameof(UndergroundStandIn)));
        standIns.Patch(Wgs("WouldOverlapAt"), prefix: Last(nameof(OverlapStandIn)));

        var data = EarthData.LoadFromFolder(root, true);
        var world = new TerrainModel(data, new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400,
            BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 }, VerticalScale.ForWorld(384, 165), 12345);
        var rules = (WorldGenRules)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenRules));
        typeof(WorldGenRules).GetProperty("People").SetValue(rules, new PeopleRange(File.ReadAllText(Path.Combine(root, "assets/earth/config/people-1318.json")),
            BotanicalRegions.Shared(File.ReadAllText(Path.Combine(root, "assets/earth/config/treeregions.json")))));
        var water = ShimModel();
        var schematicsBefore = StructurePlacementGuards.SchematicsRef;
        try
        {
            // Earth's table on this game: every shim feature binds, without a line, and adds no priority
            var lines = new List<string>();
            var real = WithShims(ShimSpecs(), h =>
            {
                var p = new List<string>();
                foreach (var name in new[] { "TryGenerate", "TryGenerateRuinAtSurface", "TryGenerateAtSurface", "TryGenerateInShallowWater", "TryGenerateUnderground", "WouldOverlapAt" })
                {
                    var mine = Harmony.GetPatchInfo(Wgs(name))?.Prefixes.Where(x => x.owner == h.Id).ToList() ?? new();
                    if (mine.Count != 1) p.Add($"{name}: {mine.Count} Earth prefixes, not one");
                    if (mine.Any(x => x.priority != Priority.Normal || x.before.Length > 0 || x.after.Length > 0)) p.Add($"{name}: an Earth prefix with a priority or an order");
                }
                p.AddRange(AllShims(h, world, water, rules, upFront: false));
                return p;
            }, lines);
            Check(lines.Count == 0, "the shims' features bind on this game without a line: " + string.Join(" | ", lines));
            Check(real.Count == 0, "the shims answer as the 1.22 guards: " + string.Join("; ", real.Take(8)));
            Console.WriteLine("  structure shims: settlement, surface (ruins and other), river and the deferred underground pair answer as on 1.22 through Harmony on this game");

            // the up-front underground guard, where WouldOverlapAt does not bind (the Instead spec)
            var insteadLines = new List<string>();
            var upFront = WithShims(ShimSpecs(s => s.Feature != Feature.UndergroundStructures ? s : Rebound(s, () => new PatchVanilla.Bind[]
                { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "WouldOverlapAtRenamed", prefix: (typeof(StructurePlacementGuards), nameof(StructurePlacementGuards.DeferredUndergroundGuard))) }, keepInstead: true)),
                h => InContext(water, rules, () => UndergroundCases(deferred: false)), insteadLines);
            Check(insteadLines.Count == 1 && insteadLines[0].Contains("it runs before vanilla's own checks instead"), "the up-front underground guard stands in: " + string.Join(" | ", insteadLines));
            Check(upFront.Count == 0, "the up-front underground shim answers as the 1.22 guard: " + string.Join("; ", upFront.Take(8)));

            // Cylinder World's refusing prefix on TryGenerate, patched after Earth's and before it: the same outcomes
            foreach (bool cwFirst in new[] { false, true })
            {
                var cw = new Harmony(CwOwner);
                if (cwFirst) cw.Patch(Wgs("TryGenerate"), prefix: new HarmonyMethod(typeof(Checks), nameof(CwStandIn)));
                try
                {
                    var both = WithShims(ShimSpecs(), h =>
                    {
                        if (!cwFirst) cw.Patch(Wgs("TryGenerate"), prefix: new HarmonyMethod(typeof(Checks), nameof(CwStandIn)));
                        var p = new List<string>();
                        var before = WorldGenerationContext.Current;
                        WorldGenerationContext.Publish(Context(world, rules));
                        try
                        {
                            var s = Structure(EnumOrigin.BottomCenter, Schematic24());
                            int n = 0;
                            foreach (var (lat, lon) in new[] { (38.72, -9.14), (48.86, 2.35), (72.58, -38.46), (-77.85, 166.67), (-80.0, 30.0), (29.65, 91.1) })
                                foreach (int dx in new[] { 0, 1 })
                                {
                                    world.Geometry.FromGeo(lat, lon, out double x, out double z);
                                    var pos = new BlockPos((int)x + dx, 140, (int)z);
                                    bool r = true;
                                    bool earth = StructurePlacementGuards.StructureWherePeopleLivedGuard(pos.Copy(), ref r);
                                    bool cwAllows = ((pos.X + pos.Z) & 1) == 0;
                                    cwSaw = null;
                                    var (placed, _, after) = ShimCall(Wgs("TryGenerate"), s, Data(pos.Copy()));
                                    if (placed != (earth && cwAllows)) p.Add($"{(cwFirst ? "CW first" : "Earth first")} at {pos}: {placed}, expected {earth && cwAllows}");
                                    if (cwSaw != null && !cwSaw.Equals(pos)) p.Add($"Cylinder World's prefix read {cwSaw}, not the entry {pos}");
                                    if (!after.Equals(pos)) p.Add($"the position moved to {after}");
                                    n++;
                                }
                            if (n == 0) p.Add("no CW case");
                        }
                        finally { WorldGenerationContext.Publish(before); }
                        return p;
                    });
                    Check(both.Count == 0, $"Earth's settlement shim and a refusing {CwOwner} prefix ({(cwFirst ? "patched first" : "patched after")}): " + string.Join("; ", both.Take(6)));
                }
                finally { cw.UnpatchAll(CwOwner); }
            }
            Console.WriteLine($"  structure shims: the up-front underground guard as on 1.22; a refusing {CwOwner} prefix gives the same outcomes in either order");

            // the planted faults, each must fail
            var plants = new (string Name, System.Func<PatchVanilla.Spec, PatchVanilla.Spec> Change, bool UpFront, string Fails)[]
            {
                ("settlement answer flipped", s => s.Feature != Feature.StructuresWherePeopleLived ? s : Rebound(s, () => new PatchVanilla.Bind[]
                    { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "TryGenerate", prefix: (typeof(Checks), nameof(PlantFlippedSettlement))) }), false, "settlement shim at "),
                ("settlement true on a null data", s => s.Feature != Feature.StructuresWherePeopleLived ? s : Rebound(s, () => new PatchVanilla.Bind[]
                    { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "TryGenerate", prefix: (typeof(Checks), nameof(PlantTrueOnNull))) }), false, "settlement shim: a null data did not let vanilla run"),
                ("surface shim bound to the shallow-water entry", s => s.Feature != Feature.SurfaceStructuresOutOfWater ? s : Rebound(s, () => new PatchVanilla.Bind[]
                    { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "TryGenerateInShallowWater", prefix: (typeof(StructurePlacementGuards), nameof(StructurePlacementGuards.SurfaceStructureShim))) }), false, "surface shim on TryGenerateAtSurface at "),
                ("river shim calling the surface guard", s => s.Feature != Feature.ShallowWaterStructures ? s : Rebound(s, () => new PatchVanilla.Bind[]
                    { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "TryGenerateInShallowWater", prefix: (typeof(Checks), nameof(PlantRiverCallsSurface))) }), false, "river shim at "),
                ("deferred underground noting the position at WouldOverlapAt (after the move)", s => s.Feature != Feature.UndergroundStructures ? s : Rebound(s, () => new PatchVanilla.Bind[]
                {
                    new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "WouldOverlapAt", new[] { typeof(IBlockAccessor), typeof(BlockPos), typeof(BlockSchematicStructure), typeof(string) },
                        prefix: (typeof(Checks), nameof(PlantDeferAtOverlap))),
                    new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "WouldOverlapAt", new[] { typeof(IBlockAccessor), typeof(BlockPos), typeof(BlockSchematicStructure), typeof(string) },
                        prefix: (typeof(StructurePlacementGuards), nameof(StructurePlacementGuards.DeferredUndergroundGuard))),
                }), false, "BottomCenter, direct path at "),
                ("up-front underground reading the position after the move", s => s.Feature != Feature.UndergroundStructures ? s : Rebound(s, () => new PatchVanilla.Bind[]
                    { new PatchVanilla.PatchMethod(typeof(WorldGenStructure), "TryGenerateUnderground", postfix: (typeof(Checks), nameof(PlantUpFrontLate))) }), true, "BottomCenter, direct path at "),
            };
            foreach (var (name, change, plantUpFront, fails) in plants)
            {
                var found = WithShims(ShimSpecs(change), h => plantUpFront ? InContext(water, rules, () => UndergroundCases(deferred: false)) : AllShims(h, world, water, rules, upFront: false));
                string hit = found.FirstOrDefault(f => f.Contains(fails, StringComparison.Ordinal));
                Check(hit != null, $"planted fault \"{name}\" fails its shim test (\"{fails}\"): " + string.Join("; ", found.Take(3)));
                Console.WriteLine($"  structure shims: planted fault \"{name}\" fails ({found.Count} problems): {hit}");
            }
        }
        finally
        {
            standIns.UnpatchAll(standIns.Id);
            StructurePlacementGuards.SchematicsRef = schematicsBefore;
            ColumnStore.Detach(water);
        }
    }
}
