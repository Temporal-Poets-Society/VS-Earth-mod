using System;
using System.Collections.Generic;
using System.IO;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods.NoObf;

static partial class Checks
{
    /// <summary>EA-0206 (decision 0150): the sea's plants and fish stay out of very salty lakes.</summary>
    static void SaltLakeChecks()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var geo = new EarthGeometry { RingStart = 51200, RingLength = 409600, Wraps = true, EquatorZ = 102400, BlocksPerDegreeZ = 204800.0 / 180, SeamLon0 = -169 };
        TerrainModel Model(int rules) => new(EarthData.LoadFromFolder(root, true), geo, new VerticalTerrainOptions().Build(512, 110, .0625, 200, 20, .43), 12345) { ClimateRules = 3, SaltLakeRules = rules };
        var liquid = new Block { Code = new AssetLocation("saltwater-still-7"), MatterState = EnumMatterState.Liquid };
        var air = new Block { Code = new AssetLocation("air") };
        EntityProperties Fish(string code, string water, float to = 1.1f)
        {
            var fish = Animal(code, "passive", .05f, l => (l.MinY, l.MaxY) = (0, to));
            foreach (var c in new BaseSpawnConditions[] { fish.Server.SpawnConditions.Runtime, fish.Server.SpawnConditions.Worldgen }) c.InsideBlockCodes = new[] { new AssetLocation(water) };
            return fish;
        }
        var cod = Fish("fish-saltwater-cod-adult", "saltwater-still-7");
        var shark = Fish("shark-anydepth-adult", "saltwater-still-7", 2);
        var perch = Fish("fish-freshwater-perch-yellow-adult", "water-still-7");
        var accessor = FakeGame.Make<IWorldGenBlockAccessor>(m => m == "GetBlock" ? air : null);
        var world = FakeGame.Make<IServerWorldAccessor>(m => m switch { "get_EntityTypes" => new List<EntityProperties> { cod, perch, shark }, "SearchBlocks" => new[] { liquid }, "get_SeaLevel" => 110, _ => null });
        var manager = FakeGame.Make<IWorldManagerAPI>(m => m == "get_MapSizeY" ? 512 : null);
        var api = FakeGame.Make<ICoreServerAPI>(m => m == "get_World" ? world : m == "get_WorldManager" ? manager : null);
        BlockPos At(double lat, double lon) { geo.FromGeo(lat, lon, out double x, out double z); return new BlockPos((int)x, 110, (int)z, 0); }
        var (dead, urmia, caspian, atlantic) = (At(31.5, 35.49), At(37.7, 45.4), At(41.8, 50.9), At(40, -40));
        try
        {
            foreach (int rules in new[] { 1, 0 })
            {
                var model = Model(rules);
                var now = FakeGame.Make<IPassState.ICurrent>(m => m == "get_Active" ? true : m == "get_Model" ? model : null);
                WorldGenerationContext.Publish(new WorldGenerationContext(api, model, new EarthParams { SaltLakeRules = rules }, null, FakeGame.Make<IPassState>(m => m == "get_Current" ? now : null), null, null));
                Check(WaterSpawnDepth.Widen(api, true, true) == 3, "the three fish live in water");
                bool Placed(EntityProperties fish, BlockPos pos) { bool ok = true; WaterSpawnDepth.WorldgenPostfix(accessor, pos, fish.Server.SpawnConditions.Worldgen, ref ok); return ok; }
                bool Later(EntityProperties fish, BlockPos pos) { var at = pos.ToVec3d(); WaterSpawnDepth.RuntimePostfix(fish.Server.SpawnConditions.Runtime, Array.Empty<IWorldChunk>(), ref at); return at != null; }
                bool Grows(EnumBlockPatchPlacement where, BlockPos pos) => SaltLakeLife.PatchPrefix(new BlockPatch { Placement = where }, pos.X, pos.Z);
                foreach (var (name, pos, sea) in new[] { ("the Dead Sea", dead, rules == 0), ("Lake Urmia", urmia, rules == 0), ("the Caspian", caspian, true), ("the Atlantic", atlantic, true) })
                {
                    Check(Placed(cod, pos) == sea && Later(cod, pos) == sea, $"EA-0206: salt lake rules {rules}: sea fish in {name}: {sea}");
                    Check(Placed(shark, pos) == sea && Later(shark, pos) == sea, $"EA-0206: salt lake rules {rules}: a sea animal of every depth in {name}: {sea}");
                    Check(Grows(EnumBlockPatchPlacement.UnderSeaWater, pos) == sea, $"EA-0206: salt lake rules {rules}: sea plants in {name}: {sea}");
                }
                Check(Placed(perch, dead) && Later(perch, dead) && Grows(EnumBlockPatchPlacement.UnderWater, dead) && Grows(EnumBlockPatchPlacement.OnSurface, dead), "EA-0206: the rule asks only for the sea's own (the game keeps lake fish and lake plants to fresh water itself)");
                WaterSpawnDepth.Restore();
            }
        }
        finally { WaterSpawnDepth.Restore(); WorldGenerationContext.Publish(null); }
    }
}