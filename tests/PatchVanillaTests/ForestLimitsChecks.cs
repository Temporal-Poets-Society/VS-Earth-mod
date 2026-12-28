using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using Feature = EarthMap.PatchVanilla.Feature;

static partial class Checks
{
    /// <summary>EA-0345: vanilla's forest limits, read against the trees that stand: a world whose every column has one class,
    /// or one class at the place asked about and another everywhere else, with the region's forest map at its densest (1).</summary>
    static void ForestLimitsChecks()
    {
        Check(ForestLimits.PatchCallSites > 0 && ForestLimits.SpawnerCallSites > 0,
            "the block patches' and the spawner's forest tests are found (" + ForestLimits.PatchCallSites + ", " + ForestLimits.SpawnerCallSites + ")");
        // (x and z differ, so that a swapped pair is another place)
        var pos = new BlockPos(1000, 110, 1400);
        Check(ForestLimits.Standing(.7f, pos) == .7f, "without an Earth world the map's value stays");

        var config = new BlockPatchConfig();
        var block = new Block { LiquidCode = "water" };
        BlockPatch Patch(float min, float max, EnumBlockPatchPlacement placement = EnumBlockPatchPlacement.OnSurface)
            => new() { MinForest = min, MaxForest = max, Placement = placement, MinTemp = -100, MaxTemp = 100, MinRain = 0, MaxRain = 1, MinY = -1 };
        bool Grows(BlockPatch patch) => ForestLimits.SuitableAt(config, patch, block, 256, 128 << 16 | 128 << 8, 110, 1f, 0f, -1, pos);
        bool Lives(float min, float max) => ForestLimits.AnimalForestSuits(new RuntimeSpawnConditions { MinForest = min, MaxForest = max }, new ClimateCondition { ForestDensity = 1 }, pos);
        float Placed(float max = .5f) { float forest = 1; ForestLimits.WorldgenAnimalPrefix(pos, new WorldGenSpawnConditions { MaxForest = max }, ref forest); return forest; }
        int asked = 0;
        var tiles = new ConcurrentDictionary<(int X, int Z), bool>();      // the open land's tiles the last World was asked for
        bool OnlyHere() => tiles.Keys.SequenceEqual(new[] { (3, 5) });     // (256 blocks each: the one with pos in it)
        // EA-0363: what vanilla's tall grass step is handed for a column whose map says closed forest, through the bound hook
        // (the column is pos: 8, 24 in the chunk 31, 43; vanilla itself doesn't run)
        var grass = new Harmony("earth.meadowgrasstest");
        var place = AccessTools.Method(typeof(GenBlockLayers), nameof(GenBlockLayers.PlaceTallGrass));
        var layers = RuntimeHelpers.GetUninitializedObject(typeof(GenBlockLayers));
        var chunk = FakeGame.Make<IChunkColumnGenerateRequest>(m => m == "get_ChunkX" ? 31 : m == "get_ChunkZ" ? 43 : null);
        float? GrassForest(float mapped = 1)
        {
            grassForest = null;
            BlockLayerAdjustments.GrassChunkPrefix(chunk, out var before);
            try { place.Invoke(layers, new object[] { 8, 110, 24, null, .6f, .5f, 10f, mapped, 0 }); }
            finally { BlockLayerAdjustments.GrassChunkFinalizer(before); }
            return grassForest;
        }
        var crop = Patch(0, .5f);
        var fern = Patch(.5f, 1);
        try
        {
            // (no shore here: the test's world has no terrain)
            grass.Patch(AccessTools.Method(typeof(BlockLayerAdjustments), nameof(BlockLayerAdjustments.OnShoreStrip)), prefix: new HarmonyMethod(typeof(Checks).GetMethod(nameof(NoShore), BindingFlags.Static | BindingFlags.NonPublic)));
            grass.Patch(place, prefix: new HarmonyMethod(typeof(BlockLayerAdjustments), nameof(BlockLayerAdjustments.TallGrassCoverPrefix)));
            grass.Patch(place, prefix: new HarmonyMethod(typeof(Checks).GetMethod(nameof(SeenGrass), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last });
            Check(GrassForest(.7f) == .7f, "tall grass without an Earth world: the map's value stays");
            World(OpenLandRules.ClosedForest);
            Check(GrassForest() == 1, "closed forest: thin, short grass");
            Check(Placed() == 1 && !Grows(crop) && Grows(fern) && !Lives(0, .5f) && Lives(.5f, 1), "closed forest: ferns and forest animals, no crops, no grazers");
            foreach (byte open in new[] { OpenLandRules.Steppe, OpenLandRules.GrazedMeadow, OpenLandRules.RiverMeadow, OpenLandRules.ValleyMeadow, OpenLandRules.FreshBurn })
            {
                World(open);
                Check(Placed() < .25f && Grows(crop) && !Grows(fern) && Lives(0, .5f) && !Lives(.5f, 1), OpenLandRules.ClassNames[open] + ": crops and grazers, no ferns, no forest animals");
                Check(GrassForest() == Placed(), OpenLandRules.ClassNames[open] + ": the tall grass of open land");
                Check(Math.Abs(Placed() * Placed() - OpenLandRules.TreeFactor(open)) < 1e-6, OpenLandRules.ClassNames[open] + ": the density whose square is the share of trees kept");
            }
            float open1 = (float)Math.Sqrt(OpenLandRules.TreeFactor(OpenLandRules.Steppe));
            World(OpenLandRules.ClosedForest, here: OpenLandRules.Steppe);
            Check(Math.Abs(GrassForest().Value - open1) < 1e-6 && OnlyHere(), "a steppe in closed forest: tall grass is placed by the land at its own column");
            Check(Math.Abs(Placed() - open1) < 1e-6 && Grows(crop) && Lives(0, .5f) && OnlyHere(), "a steppe in closed forest: plants and animals are judged at their own place");
            World(OpenLandRules.Steppe, here: OpenLandRules.ClosedForest);
            Check(GrassForest() == 1 && Placed() == 1 && Grows(fern) && Lives(.5f, 1) && OnlyHere(),
                "a grove in the steppe: grass, plants and animals are judged at their own place");
            World(OpenLandRules.Water);
            Check(Grows(Patch(0, .8f, EnumBlockPatchPlacement.NearWater)) && Grows(Patch(.5f, 1, EnumBlockPatchPlacement.NearWater)) && !Grows(fern),
                "the water's edge is open water and wooded bank at once");
            World(OpenLandRules.Steppe, ready: false);
            Check(!Lives(0, .5f) && SpinWait.SpinUntil(() => Lives(0, .5f), 10000), "animals that spawn later wait for open land not worked out yet, without working it out in the spawner");
            World(null);
            Check(Grows(Patch(0, 1)) && Placed(max: 1) == 1 && Lives(0, 1) && asked == 0, "a plant or animal without forest limits does not ask for the open land");
            Check(!Grows(crop) && Grows(fern) && asked > 0, "open land that can't be read: the map's value stays");
        }
        finally
        {
            WorldGenerationContext.Publish(null);
            grass.UnpatchAll(grass.Id);
        }
        RewrittenCalls();

        // an Earth world whose open land is one class everywhere (null: asking for it fails), or another one here: on the 20 by 20
        // blocks from pos, with the samples blended into them
        void World(byte? everywhere, bool ready = true, byte? here = null)
        {
            const int T = OpenLandField.TileSamples, Spacing = 4;
            var read = tiles = new();
            bool Here(int x, int z) => x >= pos.X - Spacing && x < pos.X + 20 + Spacing && z >= pos.Z - Spacing && z < pos.Z + 20 + Spacing;
            byte[] Tile(int key)
            {
                int tx = (short)(key & 0xFFFF), tz = key >> 16;      // (OpenLandField.KeyX, KeyZ)
                read[(tx, tz)] = true;
                if (everywhere is not byte c) throw new Exception("asked for the open land " + ++asked);
                return Enumerable.Range(0, T * T).Select(s => here is byte h && Here((tx * T + s % T) * Spacing, (tz * T + s / T) * Spacing) ? h : c).ToArray();
            }
            var field = (OpenLandField)RuntimeHelpers.GetUninitializedObject(typeof(OpenLandField));
            Set(field, "Spacing", Spacing);
            Set(field, "classes", new TileCache<byte[]>(Tile, 16));
            var model = (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel));
            model.ForestRules = OpenLandRules.RulesVersion;
            model.OpenLand = field;
            WorldGenerationContext.Publish(new WorldGenerationContext(null, model, new EarthParams(), (WorldGenRules)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenRules)), null, null, null));
            if (ready && everywhere != null) ForestLimits.Standing(1, pos);
        }
        static void Set(object on, string field, object value)
            => (Field(on.GetType(), field) ?? throw new Exception("no field " + field)).SetValue(on, value);
        static FieldInfo Field(Type type, string field) => type.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // vanilla's own code as rewritten: genPatches run on a fake chunk hands over its try and its position; the spawner's
        // call gets the spawn position (its third argument) on top of vanilla's two
        static void RewrittenCalls()
        {
            var harmony = new Harmony("earth.forestlimitstest");
            var pv = new PatchVanilla(harmony, "test", Game, _ => { }, _ => { });
            pv.Apply(PatchVanilla.Table(NewHandlers()).Where(s => s.Feature is Feature.OpenLandPlants or Feature.RuntimeOpenLandAnimals));
            harmony.Patch(AccessTools.Method(typeof(ForestLimits), nameof(ForestLimits.SuitableAt)), prefix: new HarmonyMethod(typeof(Checks).GetMethod(nameof(SeenTry), BindingFlags.Static | BindingFlags.NonPublic)));
            try
            {
                var patch = new BlockPatch { Chance = 3 };
                var manager = FakeGame.Make<IWorldManagerAPI>(m => m == "get_SeedWorldgen" ? 7 : null);
                var gen = new GenVegetationAndPatches { bpc = new BlockPatchConfig { PatchesNonTree = new[] { patch }, ChanceMultiplier = NatFloat.createUniform(1, 0) } };
                Set(gen, "sapi", FakeGame.Make<ICoreServerAPI>(m => m == "get_WorldManager" ? manager : null));
                Set(gen, "blockAccessor", FakeGame.Make<IWorldGenBlockAccessor>(m => m == "get_MapSizeY" ? 256 : m == "GetBlock" ? new Block() : null));
                Set(gen, "heightmap", Enumerable.Repeat((ushort)120, 32 * 32).ToArray());
                Set(gen, "worldheight", 256); Set(gen, "regionSize", 512); Set(gen, "preventBroadly", true);
                foreach (string corner in new[] { "forestUpLeft", "forestUpRight", "forestBotLeft", "forestBotRight" }) Set(gen, corner, 204);
                tries.Clear();
                AccessTools.Method(typeof(GenVegetationAndPatches), "genPatches").Invoke(gen, new object[] { 10, 20, false });
                Check(tries.Count >= 3 && tries.All(t => ReferenceEquals(t.Patch, patch) && Math.Abs(t.Forest - .8f) < 1e-4 && t.Y == 120
                    && t.X >= 320 && t.X < 352 && t.Z >= 640 && t.Z < 672) && tries.Select(t => (t.X, t.Z)).Distinct().Count() > 1,
                    "vanilla's patch loop asks Earth with each try's own patch, forest and position (" + tries.Count + " tries)");

                var spawner = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Server.ServerSystemEntitySpawner"), "CanSpawnAt_offthread");
                var code = PatchProcessor.GetCurrentInstructions(spawner);
                int call = code.FindIndex(i => i.Calls(AccessTools.Method(typeof(ForestLimits), nameof(ForestLimits.AnimalForestSuits))));
                Check(call > 2 && code[call - 1].IsLdarg(2) && code[call - 3].IsLdarg(3) && spawner.GetParameters()[1].ParameterType == typeof(BlockPos),
                    "the spawner asks Earth with its conditions, its climate and the spawn position");
            }
            finally { harmony.UnpatchAll(harmony.Id); }
        }
    }

    static bool NoShore(ref bool __result) => __result = false;
    static float? grassForest;
    static bool SeenGrass(float forestRel, bool __runOriginal)
    {
        if (__runOriginal) grassForest = forestRel;
        return false;
    }

    static readonly List<(BlockPatch Patch, float Forest, int X, int Y, int Z)> tries = new();
    static bool SeenTry(BlockPatch patch, float mapped, BlockPos pos, ref bool __result)
    {
        tries.Add((patch, mapped, pos.X, pos.Y, pos.Z));
        return __result = false;
    }
}

/// <summary>A game interface whose members answer by name, else with their type's default.</summary>
class FakeGame : DispatchProxy
{
    System.Func<string, object> answer;
    public static T Make<T>(System.Func<string, object> answer) where T : class { var made = Create<T, FakeGame>(); ((FakeGame)(object)made).answer = answer; return made; }
    protected override object Invoke(MethodInfo method, object[] args)
        => answer(method.Name) ?? (method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType));
}
