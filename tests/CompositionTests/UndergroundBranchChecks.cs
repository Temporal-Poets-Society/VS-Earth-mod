// (1.23 port P1b, design 3.2, review F3.1) The deferred underground check takes its cave branch from the schematic (pathway
// starts) and a moved position, no longer from a moved position alone: 1.23 moves the direct path's position in place
// (AdjustStartPos) before WouldOverlapAt. On 1.22 the new rule gives the old answer on every call: the call shapes of the
// installed game's WorldGenStructure are read from its IL, and the rule is compared with the old one on each shape.
// (P3b) The build is on 1.23 now: the shapes read are 1.23's, where the direct path moves the position in place; the shape
// table below keeps 1.22's call shapes, on which the new rule must still give the old answer.
using System.Reflection;
using System.Reflection.Emit;
using EarthMap;
using Vintagestory.API.MathTools;
using Vintagestory.Datastructures;
using Vintagestory.ServerMods;

static partial class Checks
{
    internal static void UndergroundBranch()
    {
        var guards = typeof(EarthWorldGen).Assembly.GetType("EarthMap.StructurePlacementGuards", true);
        var rule = guards.GetMethod("CaveBranch", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(BlockPos), typeof(BlockSchematicStructure), typeof(int), typeof(int), typeof(int) }, null);
        Check(rule?.ReturnType == typeof(bool), "StructurePlacementGuards.CaveBranch(pos, schematic, x, y, z) exists");
        bool New(BlockPos pos, BlockSchematicStructure s, int x, int y, int z) => (bool)rule.Invoke(null, new object[] { pos, s, x, y, z });
        // the rule before P1b: any schematic at a position other than the noted one
        static bool Old(BlockPos pos, BlockSchematicStructure s, int x, int y, int z) => pos != null && s != null && (pos.X != x || pos.Y != y || pos.Z != z);

        // 1.23's call shapes, from the installed game's code (port P3b: pre.3 WorldGenStructure.cs:708-737). The position is the
        // placement data's StartPos, which the direct path moves in place before WouldOverlapAt: the reason for the rule above
        var wgs = typeof(WorldGenStructure);
        var underground = wgs.GetMethod("TryGenerateUnderground", Any);
        var cave = wgs.GetMethod("tryGenerateAttachedToCave", Any);
        Check(underground != null && cave != null, "WorldGenStructure has TryGenerateUnderground and tryGenerateAttachedToCave (1.23 shapes)");
        var uIl = Instructions(underground, out bool uComplete);
        Check(uComplete, "TryGenerateUnderground's IL read to the end");
        var parameters = underground.GetParameters();
        int dataArg = Array.FindIndex(parameters, p => p.ParameterType == typeof(SchematicPlacementData)) + 1;
        Check(dataArg == 1 && parameters.Length == 1, "TryGenerateUnderground takes one SchematicPlacementData, argument 1 (1.23)");
        // ldarg data; ldfld StartPos, ending at <at>
        bool LoadsStartPos(int at) => at >= 1 && LoadsArg(uIl[at - 1], dataArg) && uIl[at].Op == OpCodes.Ldfld && SafeField(underground, uIl[at])?.Name == "StartPos";
        var overlaps = uIl.Select((x, i) => (x, i)).Where(p => IsCall(p.x) && Resolve(underground, p.x)?.Name == "WouldOverlapAt").ToList();
        // WouldOverlapAt(blockAccessor, data.StartPos, schematic, data.StoryStructureLocationCode): two loads after the position's
        Check(overlaps.Count == 1 && LoadsStartPos(overlaps[0].i - 4), "the direct path passes data.StartPos to WouldOverlapAt");
        // AdjustStartPos(data.StartPos, Origin) on the checked schematic, before WouldOverlapAt
        int adjust = uIl.FindIndex(x => IsCall(x) && Resolve(underground, x)?.Name == "AdjustStartPos");
        Check(adjust > 0 && overlaps.Count == 1 && adjust < overlaps[0].i && Enumerable.Range(adjust - 4, 4).Any(LoadsStartPos),
            "the direct path moves data.StartPos in place (AdjustStartPos) before WouldOverlapAt (1.23)");
        Check(!uIl.Any(x => x.Op == OpCodes.Stfld && SafeField(underground, x)?.Name == "StartPos"), "TryGenerateUnderground never replaces data.StartPos");
        int toCave = uIl.FindIndex(x => IsCall(x) && Resolve(underground, x) == cave);
        int pathways = uIl.FindIndex(x => x.Op == OpCodes.Ldfld && SafeField(underground, x)?.Name == "PathwayStarts");
        Check(toCave > 0 && pathways >= 0 && pathways < toCave && uIl[pathways + 1].Op == OpCodes.Ldlen,
            "TryGenerateUnderground takes the cave path only after reading the schematic's PathwayStarts length");
        Instructions(cave, out bool cComplete);
        Check(cComplete, "tryGenerateAttachedToCave's IL read to the end");
        // (review P3-4) the schematic WouldOverlapAt checks is the local whose PathwayStarts was indexed, not stored again since;
        // the direct path, whose checked schematic is another local than the one tested, must fail the same test
        Check(IndexesCheckedPathways(cave), "the cave path indexes the checked schematic's own PathwayStarts before WouldOverlapAt (so it has some)");
        Check(!IndexesCheckedPathways(underground), "the same test fails on the direct path (its checked schematic's PathwayStarts is never read)");
        var guard = guards.GetMethod("DeferredUndergroundGuard", Any);
        var gIl = Instructions(guard, out bool gComplete);
        Check(gComplete && gIl.Count(x => IsCall(x) && Resolve(guard, x) == rule) == 1, "DeferredUndergroundGuard decides its branch by CaveBranch");

        // every shape: direct path (no pathway starts, unmoved on 1.22), cave path (pathway starts, moved or not), and the
        // degenerate ones (no position, no schematic); old and new agree on each 1.22 shape
        int[] offsets = { 0, 1, -1, 7, -16, 40 };
        var schematics = new (string Name, BlockSchematicStructure S, bool Pathways)[]
        {
            ("no schematic", null, false),
            ("null pathways", Schematic(null), false),
            ("no pathways", Schematic(Array.Empty<BlockPos>()), false),
            ("one pathway", Schematic(new[] { new BlockPos(2, 0, 3) }), true),
            ("three pathways", Schematic(new[] { new BlockPos(0, 1, 0), new BlockPos(5, 0, 5), new BlockPos(1, 1, 1) }), true),
        };
        int shapes = 0, same = 0;
        (int X, int Y, int Z) entry = (int.MaxValue - 2, -40, int.MinValue + 3);
        foreach (var (name, s, withPathways) in schematics)
            foreach (int dx in offsets) foreach (int dy in offsets) foreach (int dz in offsets)
                    {
                        var pos = new BlockPos(unchecked(entry.X + dx), entry.Y + dy, unchecked(entry.Z + dz));
                        bool moved = dx != 0 || dy != 0 || dz != 0;
                        bool answer = New(pos, s, entry.X, entry.Y, entry.Z);
                        // 1.22 reaches WouldOverlapAt unmoved on the direct path, and with pathway starts on the cave path
                        bool on122 = s != null && (!moved || withPathways);
                        shapes++;
                        if (on122)
                        {
                            Check(answer == Old(pos, s, entry.X, entry.Y, entry.Z), $"{name}, offset ({dx},{dy},{dz}): the new rule gives 1.22's answer");
                            same++;
                        }
                        // 1.23's direct path, moved by AdjustStartPos: the entry position is checked, never the cave box
                        else Check(!answer, $"{name}, offset ({dx},{dy},{dz}): a moved position without pathway starts stays on the direct branch");
                    }
        Check(!New(null, schematics[3].S, entry.X, entry.Y, entry.Z) && !Old(null, schematics[3].S, entry.X, entry.Y, entry.Z), "no position: the direct branch, as before");
        Console.WriteLine($"  underground branch: 1.23 call shapes read from the game; {same} of {shapes} of 1.22's shapes equal to the old rule, the rest stay direct");
    }

    static bool IsCall(Instr x) => x.Op == OpCodes.Call || x.Op == OpCodes.Callvirt;

    /// <summary>The local an ldloc (load) or stloc (store) form names, or null.</summary>
    static int? Local(Instr x, bool load)
    {
        if (load)
        {
            if (x.Op == OpCodes.Ldloc_0) return 0; if (x.Op == OpCodes.Ldloc_1) return 1;
            if (x.Op == OpCodes.Ldloc_2) return 2; if (x.Op == OpCodes.Ldloc_3) return 3;
            return x.Op == OpCodes.Ldloc_S || x.Op == OpCodes.Ldloc ? (int)x.Operand : null;
        }
        if (x.Op == OpCodes.Stloc_0) return 0; if (x.Op == OpCodes.Stloc_1) return 1;
        if (x.Op == OpCodes.Stloc_2) return 2; if (x.Op == OpCodes.Stloc_3) return 3;
        return x.Op == OpCodes.Stloc_S || x.Op == OpCodes.Stloc ? (int)x.Operand : null;
    }

    /// <summary>Whether the method's one WouldOverlapAt(blockAccessor, pos, schematic, locationCode) takes a local schematic
    /// (the last schematic local loaded before the call; 1.23 loads the location code from the placement data) whose
    /// PathwayStarts the method loaded (ldloc; ldfld PathwayStarts) after the local's last store before the call.</summary>
    static bool IndexesCheckedPathways(MethodInfo m)
    {
        var il = Instructions(m, out _);
        var calls = il.Select((x, i) => (x, i)).Where(p => IsCall(p.x) && Resolve(m, p.x)?.Name == "WouldOverlapAt").Select(p => p.i).ToList();
        if (calls.Count != 1 || calls[0] < 2) return false;
        int call = calls[0];
        var locals = m.GetMethodBody().LocalVariables;
        int schematicAt = il.FindLastIndex(call, x => Local(x, true) is int k && k < locals.Count && locals[k].LocalType == typeof(BlockSchematicStructure));
        if (schematicAt < call - 3 || Local(il[schematicAt], true) is not int checkedLocal) return false;
        int lastStore = il.FindLastIndex(call, x => Local(x, false) == checkedLocal);
        for (int k = Math.Max(lastStore, 0); k < call - 1; k++)
            if (Local(il[k], true) == checkedLocal && il[k + 1].Op == OpCodes.Ldfld && SafeField(m, il[k + 1])?.Name == "PathwayStarts") return true;
        return false;
    }

    static BlockSchematicStructure Schematic(BlockPos[] pathways)
    {
        var s = new BlockSchematicStructure { SizeX = 9, SizeY = 5, SizeZ = 7 };
        s.PathwayStarts = pathways;
        return s;
    }
}
