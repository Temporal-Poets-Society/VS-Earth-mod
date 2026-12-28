using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using Feature = EarthMap.PatchVanilla.Feature;

// (EA-0338, EA-0349) The game's own plant loop with Earth's reeds bound, on a made river two blocks wide with the real climate: the
// game's limits of climate no longer decide, stands lie on the bank, and other plants and other worlds are left alone.
static partial class Checks
{
    sealed class NotedReed : Block
    {
        internal readonly HashSet<(int X, int Y, int Z)> At = new();
        public override bool TryPlaceBlockForWorldGen(IBlockAccessor blocks, BlockPos pos, BlockFacing face, IRandom random, BlockPatchAttributes attributes = null) => At.Add((pos.X, pos.Y, pos.Z));
    }

    static void ReedsChecks()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..")), config = Path.Combine(root, "assets/earth/config");
        var geo = new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400, BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 };
        var model = new TerrainModel(EarthData.LoadFromFolder(root, true), geo, new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43), 12345) { ClimateRules = 3 };
        var lands = new ReedLands(File.ReadAllText(Path.Combine(config, "reeds.json")), BotanicalRegions.Shared(File.ReadAllText(Path.Combine(config, "treeregions.json"))));
        var harmony = new Harmony("earth.reedstest");
        new PatchVanilla(harmony, "test", Game, _ => { }, _ => { }).Apply(PatchVanilla.Table(NewHandlers()).Where(s => s.Feature == Feature.Reeds));
        try
        {
            int[] noRules = Grown(55.2, -104.9, null), canada = Grown(55.2, -104.9, lands), cairo = Grown(30.05, 31.23, lands), greenland = Grown(72, -38, lands);
            Check(noRules.Sum() == 0, "without Earth's reeds the game's limit keeps a lake of Saskatchewan bare: " + string.Join(" ", noRules));
            Check(canada[0] > 40 && canada[1] == 0 && canada[2] > 0, "Saskatchewan: cattail and bulrush, no papyrus: " + string.Join(" ", canada));
            Check(cairo[0] > 20 && cairo[1] > 20, "Cairo: papyrus beside cattail: " + string.Join(" ", cairo));
            Check(greenland.Sum() == 0, "Greenland's ice: none");
            Check(Grown(55.2, -104.9, lands).SequenceEqual(canada), "the same land each time");
            Check(Grown(55.2, -104.9, lands, keepOff: true).Sum() == 0, "a story place keeps the reeds off");
        }
        finally
        {
            WorldGenerationContext.Publish(null);
            harmony.UnpatchAll(harmony.Id);
        }

        // the stems of each kind along 8 chunks of a river whose climate map says the game's coldest, with one other plant that grows anywhere
        int[] Grown(double lat, double lon, ReedLands with, bool keepOff = false)
        {
            var rules = (WorldGenRules)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenRules));
            typeof(WorldGenRules).GetField("<Reeds>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(rules, with);
            WorldGenerationContext.Publish(new WorldGenerationContext(null, model, new EarthParams { NoiseSeed = 77 }, rules, null, null, null));
            geo.FromGeo(lat, lon, out double atX, out double atZ);
            int cx = (int)(atX / 32), cz = (int)(atZ / 32), river = cx * 32 + 14;
            var water = new Block { LiquidCode = "water" };
            var dry = new Block();
            var heights = Enumerable.Repeat((ushort)112, 32 * 32).ToArray();
            var mapChunk = PickFake.Make<IMapChunk>(("get_RainHeightMap", _ => heights), ("get_WorldGenTerrainHeightMap", _ => heights), ("get_TopRockIdMap", _ => new int[32 * 32]));
            var chunk = PickFake.Make<IServerChunk>(("get_MapChunk", _ => mapChunk));
            var blocks = PickFake.Make<IWorldGenBlockAccessor>(("get_MapSizeY", _ => 512), ("GetRainMapHeightAt", _ => 112), ("IsValidPos", _ => true), ("GetChunk", _ => chunk), ("GetMapChunkAtBlockPos", _ => mapChunk),
                ("GetBlock", a => a[0] is BlockPos p && (p.X == river || p.X == river + 1) ? water : dry));
            var reeds = new[] { "coopersreed", "papyrus", "tule" }.Select(n => (Name: n, Block: new NotedReed())).ToArray();
            var fern = new NotedReed();
            BlockPatch Patch(string code, Block block, EnumBlockPatchPlacement placement, int minTemp) => new()
            {
                blockCodes = new[] { new AssetLocation(code) }, Blocks = new[] { block }, BlockCodeIndex = NatFloat.createUniform(0, 0), Chance = 20, Quantity = NatFloat.createGauss(5, 5),
                Placement = placement, MinTemp = minTemp, MaxTemp = 60, MinY = -1,
            };
            var patches = reeds.Select(r => Patch("game:tallplant-" + r.Name + "-land-normal-free", r.Block, EnumBlockPatchPlacement.NearWater, 40)).Append(Patch("game:fern-test", fern, EnumBlockPatchPlacement.Anywhere, -60)).ToArray();
            var gen = new GenVegetationAndPatches { bpc = new BlockPatchConfig { Patches = patches, PatchesNonTree = patches, ChanceMultiplier = NatFloat.createUniform(1, 0) } };
            var manager = FakeGame.Make<IWorldManagerAPI>(m => m == "get_SeedWorldgen" ? 7 : null);
            Set("sapi", FakeGame.Make<ICoreServerAPI>(m => m == "get_WorldManager" ? manager : null));
            Set("blockAccessor", blocks); Set("heightmap", heights); Set("worldheight", 512); Set("regionSize", 512);
            Set("preventBroadly", keepOff);
            Set("patchMod", keepOff ? new[] { PickFake.Make<IBlockPatchModifier>(("PreventPlacementAt", _ => true)) } : Array.Empty<IBlockPatchModifier>());
            foreach (bool post in new[] { false, true })
                for (int i = 0; i < 8; i++) AccessTools.Method(typeof(GenVegetationAndPatches), "genPatches").Invoke(gen, new object[] { cx, cz + i, post });
            Check(keepOff || fern.At.Count > 0, "the game's other plants still grow by its own loop");
            foreach (var r in reeds) Check(r.Block.At.All(p => p.Y == 113 && p.X >= river - 2 && p.X <= river + 3), r.Name + " stands at the water's edge");
            Check(with == null || patches.Take(3).All(p => p.Chance == 0) && patches[3].Chance == 20, "only the reeds' own tries stop");
            return reeds.Select(r => r.Block.At.Count).ToArray();

            void Set(string field, object value) => AccessTools.Field(typeof(GenVegetationAndPatches), field).SetValue(gen, value);
        }
    }
}
