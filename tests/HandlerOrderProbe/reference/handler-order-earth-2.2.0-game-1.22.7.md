# Live world generation and patch order (handler-order-earth-2.2.0-game-1.22.7.json)

Recorded by tests/HandlerOrderProbe on a headless server once the game ran: game 1.22.7, world type standard, play style earth.
Mods: creative 1.22.7, cylinderworld 1.1.2, earth 2.2.0, earthhandlerorderprobe 0.0.1, game 1.22.7, hydrology 0.6.2, survival 1.22.7.
Generated from the JSON beside it; do not edit. Server side only: client patches (grass seasons, tints, rain streaks, ...) are not in it.

Known gaps (Codex review of claude/phase0-tools): only the standard and superflat world types; not OnMapRegionNeighborsLoaded, nor the server's SpecialHooks; a wrapper's inner delegates are followed through its fields to depth four, a multicast delegate's invocation list is not expanded; Harmony patches are listed by their index (insertion order) with their priority, before and after lists, not in the order Harmony resolves them to run; one world's settings (the default 1:100 Earth world), so a feature a world option leaves off is not in it.

## Chunk column passes (standard world type)

### Terrain

1. `EarthMap.EarthWorldGen+<>c__DisplayClass98_0.<InPlaceOfGenTerraHere>b__0` wraps `Vintagestory.ServerMods.GenTerra.OnChunkColumnGen`
2. `EarthMap.EarthVanillaStrata+<>c__DisplayClass26_0.<InPlaceOfVanilla>b__0` wraps `Vintagestory.ServerMods.GenRockStrataNew.GenChunkColumn`
3. `Vintagestory.ServerMods.GenPartial.GenChunkColumn` wraps ``
4. `Vintagestory.ServerMods.GenDevastationLayer.OnChunkColumnGeneration` wraps ``
5. `EarthMap.BlockLayerAdjustments+<>c__DisplayClass32_0.<InChunkScope>b__0` wraps `Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration`
6. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `surface pass` wraps `EarthMap.EarthWorldGen.BareRock`
7. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `known hot springs` wraps `EarthMap.EarthWorldGen.KnownHotSprings`
8. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `roads` wraps `EarthMap.EarthWorldGen.LayRoads`
9. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `volcano craters and ash` wraps `EarthMap.EarthVolcanoes.Craters`

### TerrainFeatures

1. `Vintagestory.ServerMods.GenTerraPostProcess.OnChunkColumnGen` wraps ``
2. `Vintagestory.ServerMods.GenHotSprings.GenChunkColumn` wraps ``
3. `Vintagestory.ServerMods.GenDungeons.onChunkColumnGen` wraps ``
4. `Vintagestory.ServerMods.GenDeposits.GenChunkColumn` wraps ``
5. `Vintagestory.ServerMods.GenStructures.OnChunkColumnGen` wraps ``
6. `Vintagestory.ServerMods.GenPonds.OnChunkColumnGen` wraps ``
7. `Vintagestory.ServerMods.GenStructures.OnChunkColumnGenPostPass` wraps ``
8. `CylinderWorld.SeamWorldGen.<StartServerSide>b__73_0` wraps ``
9. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `terrain pass` wraps `EarthMap.EarthWorldGen.SurfacePassRan`
10. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `road surfaces` wraps `EarthMap.EarthWorldGen.RestoreRoadSurfaces`

### Vegetation

1. `Vintagestory.GameContent.GenStoryStructures.OnChunkColumnGen` wraps ``
2. `Vintagestory.ServerMods.GenVegetationAndPatches.OnChunkColumnGen` wraps ``
3. `CylinderWorld.SeamWorldGen.<StartServerSide>b__73_1` wraps ``
4. `CylinderWorld.SeamWorldGen.FinishEarthSnow` wraps ``
5. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `rock floor` wraps `EarthMap.EarthWorldGen.FillRockFloor`
6. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `volcano interiors` wraps `EarthMap.EarthVolcanoes.Depths`
7. `Vintagestory.ServerMods.GenRivulets.OnChunkColumnGen` wraps ``
8. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `springs` wraps `EarthMap.EarthSprings.OnVegetation`
9. `CylinderWorld.SeamWorldGen.ClearRivuletsInIce` wraps ``
10. `Vintagestory.ServerMods.GenLightSurvival.OnChunkColumnGeneration` wraps ``

### NeighbourSunLightFlood

1. `Vintagestory.ServerMods.GenSnowLayer.OnChunkColumnGen` wraps ``
2. `CylinderWorld.SeamWorldGen.ClearSeamSpill` wraps ``
3. `CylinderWorld.SeamWorldGen.FinishEarthSnow` wraps ``
4. `CylinderWorld.SeamWorldGen.ForgetColumnCache` wraps ``
5. `Vintagestory.ServerMods.GenLightSurvival.OnChunkColumnGenerationFlood` wraps ``

### PreDone

1. `Vintagestory.ServerMods.GenCreatures.OnChunkColumnGen` wraps ``
2. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `water table (Hydrate or Diedrate's aquifer data)` wraps `EarthMap.EarthWaterTable.OnPreDone`
3. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `shore strip plants` wraps `EarthMap.EarthWorldGen.ClearShorePlants`
4. `EarthMap.EarthWorldGen+<>c__DisplayClass58_0.<Guarded>b__0` `road plants` wraps `EarthMap.EarthWorldGen.ClearRoadPlants`

## Map region handlers

1. `Vintagestory.ServerMods.GenMaps.OnMapRegionGen` wraps ``
2. `Vintagestory.ServerMods.GenRockStrataNew.OnMapRegionGen` wraps ``
3. `Vintagestory.ServerMods.GenCreatures.OnMapRegionGen` wraps ``
4. `Vintagestory.ServerMods.GenDungeons.onMapRegionGen` wraps ``
5. `Vintagestory.ServerMods.GenDeposits.OnMapRegionGen` wraps ``
6. `EarthMap.EarthGeology.MaskSaltMap` wraps ``
7. `Vintagestory.ServerMods.GenVegetationAndPatches.OnMapRegionGen` wraps ``
8. `CylinderWorld.SeamWorldGen.OnMapRegionGen` wraps ``
9. `EarthMap.EarthWorldGen.OnMapRegionGen` wraps ``

## Map chunk handlers

1. `Vintagestory.ServerMods.GenCaves.OnMapChunkGen` wraps ``

## World generator init handlers (InitWorldGenerator)

1. `Vintagestory.ServerMods.GenTerra.initWorldGen` wraps ``
2. `Vintagestory.ServerMods.GenSnowLayer.initWorldGen` wraps ``
3. `CylinderWorld.CylinderWorldCore.<StartServerSide>b__34_0` wraps ``
4. `Vintagestory.ServerMods.GenMaps.initWorldGen` wraps ``
5. `Vintagestory.ServerMods.GenRockStrataNew.initWorldGen` wraps ``
6. `Vintagestory.ServerMods.GenHotSprings.initWorldGen` wraps ``
7. `Vintagestory.ServerMods.GenCreatures.initWorldGen` wraps ``
8. `Vintagestory.ServerMods.GenDungeons.OnInitWorldGenerator` wraps ``
9. `Vintagestory.ServerMods.GenDeposits.initWorldGen` wraps ``
10. `Vintagestory.GameContent.GenStoryStructures.InitWorldGen` wraps ``
11. `Vintagestory.ServerMods.GenCaves.initWorldGen` wraps ``
12. `Vintagestory.ServerMods.GenStructures.initWorldGen` wraps ``
13. `Vintagestory.ServerMods.WgenCommands.InitWorldGen` wraps ``
14. `Vintagestory.ServerMods.WgenCommandsExt.InitWorldGen` wraps ``
15. `Vintagestory.ServerMods.GenDevastationLayer.InitWorldGen` wraps ``
16. `Vintagestory.ServerMods.GenBlockLayers.InitWorldGen` wraps ``
17. `Vintagestory.ServerMods.GenPonds.initWorldGen` wraps ``
18. `EarthMap.EarthOres.AfterNativeWorldGenInit` wraps ``
19. `EarthMap.EarthDepositDepths+<>c__DisplayClass8_0.<StartServerSide>b__0` wraps ``
20. `EarthMap.EarthVanillaStrata.<StartServerSide>b__19_0` wraps ``
21. `Vintagestory.ServerMods.GenVegetationAndPatches.initWorldGen` wraps ``
22. `CylinderWorld.SeamWorldGen.InitWorldGen` wraps ``
23. `EarthMap.EarthWorldGen.InitWorldGen` wraps ``
24. `EarthMap.EarthVolcanoes.Init` wraps ``
25. `Vintagestory.ServerMods.GenRivulets.initWorldGen` wraps ``
26. `EarthMap.EarthSprings.Init` wraps ``

## Mod systems of Earth and its companions, in start order

| Order | System | Mod |
| --- | --- | --- |
| -0.05 | `EarthMap.EarthVerticalBootstrap` | earth |
| 0 | `EarthMap.PackedAssets` | earth |
| 0.01 | `CylinderWorld.CylinderWorldCore` | cylinderworld |
| 0.05 | `EarthMap.EarthMapSystem` | earth |
| 0.06 | `EarthMap.EarthElevationSystem` | earth |
| 0.06 | `EarthMap.EarthFaunaSystem` | earth |
| 0.06 | `EarthMap.EarthWeather` | earth |
| 0.069 | `EarthMap.EarthPlacement` | earth |
| 0.07 | `EarthMap.EarthPlants` | earth |
| 0.07 | `EarthMap.EarthThunder` | earth |
| 0.09 | `CylinderWorld.EarthPolarSystem` | cylinderworld |
| 0.1 | `CylinderWorld.PolarExposureSystem` | cylinderworld |
| 0.1 | `CylinderWorld.SeaIceSystem` | cylinderworld |
| 0.1 | `CylinderWorld.SeamBlocks` | cylinderworld |
| 0.1 | `CylinderWorld.SeamEntities` | cylinderworld |
| 0.1 | `CylinderWorld.SeamWeatherSync` | cylinderworld |
| 0.1 | `CylinderWorld.SeamRainPatch` | cylinderworld |
| 0.1 | `CylinderWorld.SeamWrapSystem` | cylinderworld |
| 0.1 | `Hydrology.HydrologySystem` | hydrology |
| 0.1 | `EarthMap.EarthForestFloorSoilSystem` | earth |
| 0.1 | `EarthMap.EarthGrassWinter` | earth |
| 0.1 | `EarthMap.EarthGroundMoisture` | earth |
| 0.1 | `EarthMap.EarthOreContent` | earth |
| 0.1 | `EarthMap.SnowMeltLight` | earth |
| 0.35 | `EarthMap.EarthGeology` | earth |
| 0.36 | `EarthMap.EarthWaterTable` | earth |
| 0.4 | `EarthMap.EarthOres` | earth |
| 0.41 | `EarthMap.EarthDepositDepths` | earth |
| 0.42 | `EarthMap.EarthVanillaStrata` | earth |
| 0.6 | `CylinderWorld.SeamWorldGen` | cylinderworld |
| 0.7 | `EarthMap.EarthWorldGen` | earth |
| 0.71 | `EarthMap.EarthVolcanoes` | earth |
| 0.91 | `EarthMap.EarthSprings` | earth |
| 0.92 | `CylinderWorld.PolarRivuletGuard` | cylinderworld |
| 1 | `CylinderWorld.PolarTemperatureSystem` | cylinderworld |
| 1.5 | `EarthMap.SelfTest` | earth |
| 10000000000 | `EarthHandlerOrderProbe.HandlerOrderProbe` | earthhandlerorderprobe |

## Harmony patches on every method Earth patches

| Target | Kind | Owner | Priority | Index | After | Patch method |
| --- | --- | --- | --- | --- | --- | --- |
| `FluffyClouds.CloudRendererMap.CloudTick(Single)` | prefixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.CloudTickPrefix` |
| `Vintagestory.API.Common.Block.PerformSnowLevelUpdate(IBlockAccessor, BlockPos, Block, Single)` | prefixe | earth.grasswinter | 400 | 0 |  | `EarthMap.EarthGrassWinter.SnowPrefix` |
| `Vintagestory.API.Common.Block.PerformSnowLevelUpdate(IBlockAccessor, BlockPos, Block, Single)` | postfixe | earth.snowmeltlight | 400 | 0 |  | `EarthMap.SnowMeltLight.SnowPostfix` |
| `Vintagestory.API.Common.Climate.GetAdjustedTemperature(Int32, Int32)` | prefixe | earth.climatelapse | 400 | 0 |  | `EarthMap.ClimateLapse.Adjusted` |
| `Vintagestory.API.Common.Climate.GetRainFall(Int32, Int32)` | prefixe | earth.climatelapse | 400 | 0 |  | `EarthMap.ClimateLapse.Rain` |
| `Vintagestory.API.Common.Climate.GetScaledAdjustedTemperature(Int32, Int32)` | prefixe | earth.climatelapse | 400 | 0 |  | `EarthMap.ClimateLapse.Scaled` |
| `Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(Int32, Int32)` | prefixe | earth.climatelapse | 400 | 0 |  | `EarthMap.ClimateLapse.ScaledFloat` |
| `Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloatClient(Int32, Int32)` | prefixe | earth.climatelapse | 400 | 0 |  | `EarthMap.ClimateLapse.ScaledFloatClient` |
| `Vintagestory.GameContent.BlockCoral.PlaceCoral(IBlockAccessor, BlockPos, IRandom, Int32, Int32, BlockPatchAttributes)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthCorals.Target` |
| `Vintagestory.GameContent.BlockCoral.SpawnSeaPlantWeighted(IBlockAccessor, IRandom, BlockPatchAttributes, BlockPos, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthCorals.PlantTarget` |
| `Vintagestory.GameContent.BlockCoral.TryPlaceBlockForWorldGenUnderwater(IBlockAccessor, BlockPos, BlockFacing, IRandom, Int32, Int32, BlockPatchAttributes)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthCorals.Attempt` |
| `Vintagestory.GameContent.BlockCoral.TryPlaceBlockForWorldGenUnderwater(IBlockAccessor, BlockPos, BlockFacing, IRandom, Int32, Int32, BlockPatchAttributes)` | transpiler | earth | 400 | 0 |  | `EarthMap.EarthCorals.ReadTargets` |
| `Vintagestory.GameContent.BlockCoral.TryPlaceBlockForWorldGenUnderwater(IBlockAccessor, BlockPos, BlockFacing, IRandom, Int32, Int32, BlockPatchAttributes)` | finalizer | earth | 400 | 0 |  | `EarthMap.EarthCorals.EndAttempt` |
| `Vintagestory.GameContent.BlockFruitTreeBranch.TryPlaceBlockForWorldGen(IBlockAccessor, BlockPos, BlockFacing, IRandom, BlockPatchAttributes)` | prefixe | earth.placement | 400 | 0 |  | `EarthMap.EarthPlacement.FruitTreePrefix` |
| `Vintagestory.GameContent.BlockSoil.OnServerGameTick(IWorldAccessor, BlockPos, Object)` | prefixe | earth.grasswinter | 400 | 0 |  | `EarthMap.EarthGrassWinter.OnTickPrefix` |
| `Vintagestory.GameContent.BlockSoil.OnServerGameTick(IWorldAccessor, BlockPos, Object)` | prefixe | earth.groundmoisture | 400 | 1 |  | `EarthMap.EarthGroundMoisture.OnTickPrefix` |
| `Vintagestory.GameContent.BlockSoil.ShouldReceiveServerGameTicks(IWorldAccessor, BlockPos, Random, Object&)` | postfixe | earth.grasswinter | 400 | 0 |  | `EarthMap.EarthGrassWinter.ShouldTickPostfix` |
| `Vintagestory.GameContent.BlockSoil.ShouldReceiveServerGameTicks(IWorldAccessor, BlockPos, Random, Object&)` | postfixe | earth.groundmoisture | 400 | 1 |  | `EarthMap.EarthGroundMoisture.ShouldTickPostfix` |
| `Vintagestory.GameContent.CloudRenderer.CloudTick(Single)` | prefixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.CloudTickPrefix` |
| `Vintagestory.GameContent.WeatherDataReaderBase.pgetBlendedCloudThicknessAt(Int32, Int32)` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.CloudThicknessPostfix` |
| `Vintagestory.GameContent.WeatherSimulationRegion.GetWindSpeed(Double)` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RegionWindPostfix` |
| `Vintagestory.GameContent.WeatherSimulationRegion.RandomWeatherPattern()` | prefixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RandomWeatherPatternPrefix` |
| `Vintagestory.GameContent.WeatherSimulationRegion.TickEvery25ms(Single)` | prefixe | earth.thunder | 400 | 0 |  | `EarthMap.EarthThunder.RegionTickPrefix` |
| `Vintagestory.GameContent.WeatherSimulationRegion.TickEvery25ms(Single)` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RegionClientUpdatePostfix` |
| `Vintagestory.GameContent.WeatherSimulationRegion.TickEvery25ms(Single)` | finalizer | earth.thunder | 400 | 0 |  | `EarthMap.EarthThunder.RegionTickFinalizer` |
| `Vintagestory.GameContent.WeatherSimulationRegion.UpdateWeatherData()` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RegionFogPostfix` |
| `Vintagestory.GameContent.WeatherSystemBase.Event_OnGetWindSpeed(Vec3d, Vec3d&)` | prefixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.VanillaWindHandlerPrefix` |
| `Vintagestory.GameContent.WeatherSystemBase.GetPrecipitationState(Vec3d, Double)` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.PrecipitationStatePostfix` |
| `Vintagestory.GameContent.WeatherSystemBase.GetRainCloudness(ClimateCondition, Double, Double, Double)` | prefixe | cylinderworld.rain | 0 | 0 |  | `CylinderWorld.SeamRainPatch.Fold` |
| `Vintagestory.GameContent.WeatherSystemBase.GetRainCloudness(ClimateCondition, Double, Double, Double)` | prefixe | earth.weather | 400 | 1 |  | `EarthMap.EarthWeather.RainCloudnessSkipPrefix` |
| `Vintagestory.GameContent.WeatherSystemBase.GetRainCloudness(ClimateCondition, Double, Double, Double)` | postfixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RainCloudnessPostfix` |
| `Vintagestory.GameContent.WeatherSystemCommands.RainStopFunc(IPlayer, Boolean)` | prefixe | earth.weather | 400 | 0 |  | `EarthMap.EarthWeather.RainStopPrefix` |
| `Vintagestory.Server.ServerSystemEntitySpawner.CanSpawnAt_offthread(EntityProperties, BlockPos, RuntimeSpawnConditions, IWorldChunk[])` | prefixe | earth | 400 | 0 |  | `EarthMap.SpawnRangeGuards.RuntimeSpawnRangeGuard` |
| `Vintagestory.Server.ServerSystemEntitySpawner.CanSpawnAt_offthread(EntityProperties, BlockPos, RuntimeSpawnConditions, IWorldChunk[])` | postfixe | earth | 400 | 0 |  | `EarthMap.WaterSpawnDepth.RuntimePostfix` |
| `Vintagestory.ServerMods.AnywhereDiscGenerator.GetYMinMax(BlockPos, Double&, Double&)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.AnywhereRange` |
| `Vintagestory.ServerMods.AnywhereDiscGenerator.loadYPosAndThickness(IMapChunk, Int32, Int32, BlockPos, Double)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.AnywhereColumn` |
| `Vintagestory.ServerMods.DiscDepositGenerator.GetPropickReading(BlockPos, Int32, Int32[], Double&, Double&)` | prefixe | earth | 400 | 0 |  | `EarthMap.RockFloorPass.RockFloorReading` |
| `Vintagestory.ServerMods.FollowSealevelDiscGenerator.GetYMinMax(BlockPos, Double&, Double&)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.SealevelRange` |
| `Vintagestory.ServerMods.FollowSealevelDiscGenerator.Init()` | postfixe | earth.sealeveldeposits | 400 | 0 |  | `EarthMap.SealevelDeposits.InitPostfix` |
| `Vintagestory.ServerMods.FollowSealevelDiscGenerator.loadYPosAndThickness(IMapChunk, Int32, Int32, BlockPos, Double)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.SealevelColumn` |
| `Vintagestory.ServerMods.FollowSurfaceDiscGenerator.GetYMinMax(BlockPos, Double&, Double&)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.SurfaceRange` |
| `Vintagestory.ServerMods.FollowSurfaceDiscGenerator.loadYPosAndThickness(IMapChunk, Int32, Int32, BlockPos, Double)` | postfixe | earth.depositdepths | 400 | 0 |  | `EarthMap.DepositDepth.SurfaceColumn` |
| `Vintagestory.ServerMods.ForestFloorSystem.GenPatches(IBlockAccessor, BlockPos, Single, EnumTreeType, IRandom)` | prefixe | earth.regionalplants | 400 | 0 |  | `EarthMap.EarthPlants.ForestFloorPrefix` |
| `Vintagestory.ServerMods.ForestFloorSystem.GenPatches(IBlockAccessor, BlockPos, Single, EnumTreeType, IRandom)` | transpiler | earth.regionalplants | 400 | 0 |  | `EarthMap.EarthPlants.ForestFloorTranspiler` |
| `Vintagestory.ServerMods.ForestFloorSystem.GenPatches(IBlockAccessor, BlockPos, Single, EnumTreeType, IRandom)` | finalizer | earth.regionalplants | 400 | 0 |  | `EarthMap.EarthPlants.ForestFloorFinalizer` |
| `Vintagestory.ServerMods.GenBlockLayers.InitWorldGen()` | postfixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.AfterBlockLayersInit` |
| `Vintagestory.ServerMods.GenBlockLayers.LoadBlockLayers(Double, Single, Single, Int32, Int32, BlockPos, Int32, Boolean, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.FloodRainPrefix` |
| `Vintagestory.ServerMods.GenBlockLayers.LoadBlockLayers(Double, Single, Single, Int32, Int32, BlockPos, Int32, Boolean, Int32)` | transpiler | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.SoilFertilityTranspiler` |
| `Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration(IChunkColumnGenerateRequest)` | prefixe | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.TopsoilChunkPrefix` |
| `Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration(IChunkColumnGenerateRequest)` | postfixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.AfterSoil` |
| `Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration(IChunkColumnGenerateRequest)` | postfixe | earth | 400 | 1 |  | `EarthMap.BlockLayerAdjustments.TopsoilChunkPostfix` |
| `Vintagestory.ServerMods.GenBlockLayers.OnChunkColumnGeneration(IChunkColumnGenerateRequest)` | transpiler | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.AridFillTranspiler` |
| `Vintagestory.ServerMods.GenBlockLayers.PlaceTallGrass(Int32, Int32, Int32, IServerChunk[], Single, Single, Single, Single, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.TallGrassCoverPrefix` |
| `Vintagestory.ServerMods.GenCreatures.CanSpawnAtPosition(IBlockAccessor, EntityProperties, BlockPos, BaseSpawnConditions)` | prefixe | earth | 400 | 0 |  | `EarthMap.SpawnRangeGuards.WorldgenSpawnRangeGuard` |
| `Vintagestory.ServerMods.GenCreatures.CanSpawnAtPosition(IBlockAccessor, EntityProperties, BlockPos, BaseSpawnConditions)` | postfixe | earth | 400 | 0 |  | `EarthMap.WaterSpawnDepth.WorldgenPostfix` |
| `Vintagestory.ServerMods.GenDeposits.GenChunkColumn(IChunkColumnGenerateRequest)` | postfixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.AfterDeposits` |
| `Vintagestory.ServerMods.GenDeposits.GenDeposit(IServerChunk[], Int32, Int32, BlockPos, DepositVariant)` | prefixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.BeforeDeposit` |
| `Vintagestory.ServerMods.GenDeposits.reloadWorldGen()` | postfixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.AfterDepositReload` |
| `Vintagestory.ServerMods.GenDeposits.reloadWorldGen()` | postfixe | earth.depositdepths | 400 | 1 |  | `EarthMap.EarthDepositDepths.AfterReload` |
| `Vintagestory.ServerMods.GenPonds.TryPlacePondAt(Int32, Int32, Int32, Int32, Int32, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.SpringsAndPonds.PondGuard` |
| `Vintagestory.ServerMods.GenRivulets.tryGenMountainSideRivers(IServerChunk[], Int32, Int32, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.SpringsAndPonds.SideRiverGuard` |
| `Vintagestory.ServerMods.GenRivulets.tryGenRivulet(IServerChunk[], Int32, Int32, Single, Boolean)` | prefixe | earth | 400 | 0 |  | `EarthMap.SpringsAndPonds.SpringGuard` |
| `Vintagestory.ServerMods.GenRockStrataNew.GenChunkColumn(IChunkColumnGenerateRequest)` | postfixe | earth.regionalgeology | 400 | 0 |  | `EarthMap.EarthGeology.AfterStrata` |
| `Vintagestory.ServerMods.GenRockStrataNew.OnMapRegionGen(IMapRegion, Int32, Int32, ITreeAttribute)` | postfixe | earth.vanillastrata | 400 | 0 |  | `EarthMap.EarthVanillaStrata.RegionPostfix` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.genShrubs(Int32, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthTrees.ChunkPrefix` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.genShrubs(Int32, Int32)` | finalizer | earth | 400 | 0 |  | `EarthMap.EarthTrees.ChunkFinalizer` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.genTrees(Int32, Int32)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthTrees.ChunkPrefix` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.genTrees(Int32, Int32)` | finalizer | earth | 400 | 0 |  | `EarthMap.EarthTrees.ChunkFinalizer` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.initWorldGen()` | postfixe | earth.placement | 400 | 0 |  | `EarthMap.EarthPlacement.InitWorldGenPostfix` |
| `Vintagestory.ServerMods.GenVegetationAndPatches.initWorldGen()` | postfixe | earth.regionalplants | 400 | 1 |  | `EarthMap.EarthPlants.InitWorldGenPostfix` |
| `Vintagestory.ServerMods.ModStdWorldGen.GenerateGrass(ICoreServerAPI, IChunkColumnGenerateRequest, LCGRandom, GenBlockLayers)` | prefixe | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.GrassChunkPrefix` |
| `Vintagestory.ServerMods.ModStdWorldGen.GenerateGrass(ICoreServerAPI, IChunkColumnGenerateRequest, LCGRandom, GenBlockLayers)` | finalizer | earth | 400 | 0 |  | `EarthMap.BlockLayerAdjustments.GrassChunkFinalizer` |
| `Vintagestory.ServerMods.NoObf.BlockPatch.Generate(IBlockAccessor, IRandom, Int32, Int32, Int32, Int32, ActionBoolReturn`2)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.ReservationPatchGuard` |
| `Vintagestory.ServerMods.NoObf.BlockPatch.Generate(IBlockAccessor, IRandom, Int32, Int32, Int32, Int32, ActionBoolReturn`2)` | prefixe | earth.regionalplants | 400 | 1 |  | `EarthMap.EarthPlants.GeneratePrefix` |
| `Vintagestory.ServerMods.WgenTreeSupplier.GetRandomGenForClimate(LCGRandom, TreeVariant[], Int32, Int32, Int32, Boolean)` | prefixe | earth | 400 | 0 |  | `EarthMap.EarthTrees.PickPrefix` |
| `Vintagestory.ServerMods.WgenTreeSupplier.LoadTrees()` | postfixe | earth | 400 | 0 |  | `EarthMap.EarthTrees.LoadedTreesPostfix` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerate(IBlockAccessor, IWorldAccessor, BlockPos, Int32, Int32, Int32, Int32, Int32, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.StructureWherePeopleLivedGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerate(IBlockAccessor, IWorldAccessor, BlockPos, Int32, Int32, Int32, Int32, Int32, String)` | prefixe | cylinderworld.earthpolar | 400 | 1 |  | `CylinderWorld.EarthPolarSystem.TraderGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerateAtSurface(IBlockAccessor, IWorldAccessor, BlockPos, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.SurfaceStructureGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerateInShallowWater(IBlockAccessor, IWorldAccessor, BlockPos, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.RiverStructureGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerateRuinAtSurface(IBlockAccessor, IWorldAccessor, BlockPos, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.SurfaceStructureGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerateUnderground(IBlockAccessor, IWorldAccessor, BlockPos, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.DeferUndergroundStructureGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.TryGenerateUnderground(IBlockAccessor, IWorldAccessor, BlockPos, String)` | finalizer | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.ClearDeferredUndergroundGuard` |
| `Vintagestory.ServerMods.WorldGenStructure.WouldOverlapAt(IBlockAccessor, BlockPos, BlockSchematicStructure, String)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.DeferredUndergroundGuard` |
| `Vintagestory.ServerMods.WorldGenVillage.CanGenerateStructureAt(BlockSchematicStructure, IBlockAccessor, Cuboidi)` | postfixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.VillageBuildingGuard` |
| `Vintagestory.ServerMods.WorldGenVillage.TryGenerate(IBlockAccessor, IWorldAccessor, BlockPos, Int32, Int32, Int32, Int32, DidGenerate, BlockPos)` | prefixe | earth | 400 | 0 |  | `EarthMap.StructurePlacementGuards.VillageWherePeopleLivedGuard` |

Earth patches 84 times on 61 methods on this server (all owners on those methods listed); 88 methods are patched in all.

V-R-Trees signed identity map: the observed method above may become exactly
`EarthMap.PatchVanilla.LoadedTreesPostfix`. Target, postfix kind, owner `earth`, priority 400 and insertion slot 0 stay
fixed. The raw reference remains the original observation; `tools/HandlerOrderCompare/TreeBridge.psm1` applies only
this pair when comparing records (also used by `Test-PatchOrder.ps1`).
