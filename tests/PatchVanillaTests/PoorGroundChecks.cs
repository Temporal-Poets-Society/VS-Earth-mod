using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    /// <summary>(EA-0357) The game's own patch loop on ground that is half black earth, half low soil: heather takes the low soil only, other
    /// plants and worlds without Earth's plants take both; and the limit of climate it had opens and comes back.</summary>
    static void PoorGroundChecks()
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo state = typeof(EarthPlants).GetField("state", Any);
        BlockPatch Patch(NotedPlant plant, float maxFertility) => new()
        {
            Blocks = new Block[] { plant }, BlockCodeIndex = NatFloat.createUniform(0, 0), Quantity = NatFloat.createUniform(400, 0), Placement = EnumBlockPatchPlacement.OnSurface,
            OffsetX = NatFloat.createUniform(0, 12), OffsetZ = NatFloat.createUniform(0, 12), MaxHeightDifferential = 8, MinTemp = 5, MinFertility = .2f, MaxFertility = maxFertility,
        };
        var heather = new NotedPlant(); var daisy = new NotedPlant();
        BlockPatch heathers = Patch(heather, .4f), daisies = Patch(daisy, 1);

        // black earth west of x = 16, low soil east of it
        Block rich = new() { Fertility = 300 }, low = new() { Fertility = 150 };
        var heights = Enumerable.Repeat((ushort)112, 32 * 32).ToArray();
        var mapChunk = PickFake.Make<IMapChunk>(("get_RainHeightMap", _ => heights));
        var chunk = PickFake.Make<IServerChunk>(("get_MapChunk", _ => mapChunk));
        var blocks = PickFake.Make<IBlockAccessor>(("get_MapSizeY", _ => 512), ("IsValidPos", _ => true), ("GetChunk", _ => chunk), ("GetTerrainMapheightAt", _ => 112),
            ("GetBlock", a => a[0] is BlockPos { Y: 112 } p ? p.X < 16 ? rich : low : null));
        (int Rich, int Low) Grown(BlockPatch patch, NotedPlant plant)
        {
            plant.At.Clear();
            patch.Generate(blocks, new LCGRandom(5), 16, 112, 16, 0, null);
            return (plant.At.Count(p => p.X < 16), plant.At.Count(p => p.X >= 16));
        }

        var harmony = new Harmony("earth.poorgroundtest");
        try
        {
            harmony.Patch(AccessTools.Method(typeof(BlockPatch), nameof(BlockPatch.Generate)), prefix: new HarmonyMethod(typeof(EarthPlants), nameof(EarthPlants.GroundPrefix)));
            var (gameRich, gameLow) = Grown(heathers, heather);
            Check(gameRich > 50 && gameLow > 50, "without Earth's plants the game's own loop takes both soils: " + gameRich + ", " + gameLow);

            var gate = (PlantGate)RuntimeHelpers.GetUninitializedObject(typeof(PlantGate));
            object plants = RuntimeHelpers.GetUninitializedObject(state.FieldType);
            state.FieldType.GetField("Gates", Any).SetValue(plants, new Dictionary<BlockPatch, PlantGate>(ReferenceEqualityComparer.Instance) { [heathers] = gate, [daisies] = gate });
            state.FieldType.GetField("PoorGround", Any).SetValue(plants, new HashSet<BlockPatch>(ReferenceEqualityComparer.Instance) { heathers });
            state.SetValue(null, plants);
            var (heatherRich, heatherLow) = Grown(heathers, heather);
            Check(heatherRich == 0 && heatherLow > 50, "heather keeps off black earth and stays on low soil: " + heatherRich + ", " + heatherLow);
            var (daisyRich, daisyLow) = Grown(daisies, daisy);
            Check(daisyRich > 50 && daisyLow > 50, "a plant of any ground takes both: " + daisyRich + ", " + daisyLow);
        }
        finally
        {
            state.SetValue(null, null);
            harmony.UnpatchAll(harmony.Id);
        }

        var earth = (EarthPlants)RuntimeHelpers.GetUninitializedObject(typeof(EarthPlants));
        FieldInfo own = typeof(EarthPlants).GetField("ownLimits", Any);
        own.SetValue(earth, Activator.CreateInstance(own.FieldType, ReferenceEqualityComparer.Instance));
        MethodInfo lift = typeof(EarthPlants).GetMethod("LiftClimateLimits", Any);
        var grass = Patch(daisy, .8f);
        foreach (var patch in new[] { heathers, grass, heathers }) lift.Invoke(earth, new object[] { patch, NoForest, 0 });
        Check(heathers.MaxFertility == 1 && heathers.MinFertility == 0 && grass.MaxFertility == .8f, "only a plant of poor ground gives up its highest fertility");
        typeof(EarthPlants).GetMethod("Deactivate", Any).Invoke(earth, new object[] { "test" });
        Check(heathers.MaxFertility == .4f && heathers.MinFertility == .2f && heathers.MinTemp == 5, "and has it back when Earth's plants go");

        // (EA-0348) plant limit rules 1: every highest fertility goes, and the forest limits the catalogue names wrong
        foreach (int rules in new[] { 0, 1 })
            foreach (var (forest, least, most) in new[] { (null, .3f, .8f), (RegionalPlantCatalog.Rule.OpenLand, 0f, .8f), (RegionalPlantCatalog.Rule.ClosedForest, .3f, 1f) })
            {
                var bush = Patch(daisy, .7f); bush.MinForest = .3f; bush.MaxForest = .8f;
                lift.Invoke(earth, new object[] { bush, new PlantGate(Array.Empty<PlantRange>(), false, new[] { new RegionalPlantCatalog.Rule { Taxa = new[] { "a bush" }, Forest = forest } }), rules });
                Check(rules == 0 ? (bush.MaxFertility, bush.MinForest, bush.MaxForest) == (.7f, .3f, .8f) : (bush.MaxFertility, bush.MinForest, bush.MaxForest) == (1f, least, most),
                    "plant limit rules " + rules + ", forest " + (forest ?? "as the pack says") + ": " + (bush.MaxFertility, bush.MinForest, bush.MaxForest));
                typeof(EarthPlants).GetMethod("Deactivate", Any).Invoke(earth, new object[] { "test" });
                Check((bush.MaxFertility, bush.MinForest, bush.MaxForest) == (.7f, .3f, .8f), "the pack's limits come back when Earth's plants go");
            }
    }

    static readonly PlantGate NoForest = new(Array.Empty<PlantRange>(), false, Array.Empty<RegionalPlantCatalog.Rule>());

    sealed class NotedPlant : Block
    {
        internal readonly HashSet<(int X, int Y, int Z)> At = new();
        public override bool TryPlaceBlockForWorldGen(IBlockAccessor blocks, BlockPos pos, BlockFacing face, IRandom random, BlockPatchAttributes attributes = null) => At.Add((pos.X, pos.Y, pos.Z));
    }
}
