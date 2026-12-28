# Ground

Earth's ground: mapped soil, loose deposits, bedrock and groundwater. `Core/` holds the game-free
models and grids; the adapters beside it write blocks and answer queries. `src/Ground/EarthForestFloorSoil.cs` also belongs to ground; GroundColumnFacts is in `src/Ground/Core/GroundColumnFacts.cs`.

## What the player sees

- Peat in bogs, sand on outwash plains and dunes, till where ice lay, loess, lake clay and tropical weathered ground.
- Raw clay (the potter's clay) right under the topsoil where the real soil is clayey, on land never under ice: blue, or red
  under the iron-rich tropical soils (ground rules 5).
- Soil suited to the place, bare deserts, shores of sand, gravel, mud or rock, and mapped sea floors in the shallows.
- Bedrock below the loose ground, at the chosen ground-depth scale, and frozen layers under permafrost.
- With Earth soil selected, forest floors drop the soil grade beneath them.
- With Hydrate or Diedrate, aquifer readings follow saturated ground and its salt; `/earth water` explains the table.

## How, step by step

1. **Load** (`EarthGround.TryCreate`, `GroundColumns.Load`): read the rules and priority-ordered tiles, then resolve
   materials to available blocks. Coarse assets fall back to the data store; the saved data choice gates the 30" files.
2. **Describe the place** (`GroundPass.Place`): combine terrain height, water, river reach and shore with climate,
   surrounding relief, flood levels and mapped peat share. `GroundColumns.At` samples soil, cover, rock and frost fields.
   `GroundColumns.DataFor` selects rules 3's seamless tile stack (rules 4's reads across ±180° and interpolates
   log-coded numbers in their coding); categories use warped positions, worked out once for each cell size in the stack.
3. **Plan the cover** (`GroundRules3.Plan`): events act oldest first, each from its own evidence; younger deposits lie
   above older ones. `CoverThickness.Apply` sets depth and outcrop. Then, from rules 5, `GroundRules3.ClayUnderClayeySoil` adds
   1.5 m of raw clay under the topsoil where the soil map says the soil is clayey (SoilGrids' soil group and clay % at
   15-30 cm; the section `claySubsoil` of `ground-rules-v3.json`), on land never under ice, on weathered rock, loess, slope
   wash and water-laid covers; it changes neither the cover's thickness nor its outcrops. Rules 1-2 use `RecipeCover.Choose` instead.
4. **Build** (`GroundColumns.Build`): soil or floor first, cover next, then bedrock and basement (`Bedrock.Lay`), or a
   hand-off to regional rock. `EventCover.Lay` uses `ThicknessBudget.Apportion` for rules 3's whole-cover rounding (a
   soil horizon's own metres, `underSoil`, count from the topsoil's base, which covers the cover's first metres);
   `GroundFrost.FrozenOf` supplies frozen materials and `DepthCurve.For` chooses the metres-to-blocks curve.
5. **Write** (`EarthGeology.AfterSoil`): after vanilla's soil, `CoverPass.Apply` lays GUM sand or gravel outside ground
   columns; `GroundPass.Apply` lays columns inside their coverage through `EarthGround.Write`. Air, water, caves,
   structures and glacier ice stay. At every hand-off, bare shores and thin inland columns alike, rules 4 turn the natural loose ground an earlier pass left just below it into the rock beneath (the ground data puts rock there); kept blocks such as bauxite stay. After deposits, `CoverPass.ClearGravelUnderPatches` joins gravel to clay or peat.
6. **Keep the host columns** (`GroundHostColumns.Begin`, `GroundHostColumns.Keep`): the pass asks its recorder for a
   table of tops, depths, segment codes and regional/salt flags through `EarthOreLayers.Record`. The store evicts oldest
   tables above its target of 768. A missing table uses `GroundPass.RebuildLayerTable` without writing blocks; from ore
   layers 6 (EA-0294) it reads the top and water the ground pass built on (`GroundSeen`, the map chunk's mod data until
   the deposit pass), so it equals the kept table. `EarthOreLayers.Release` returns finished tables to the pool and drops
   that record. Storage is in `Core/GroundHostColumns.cs`.
7. **Groundwater** (`WaterTable.BaseField`, `WaterTable.At`): nearby drainage, top-layer permeability, aridity and wetlands
   set the table. `EarthWaterTable.ProbeAt` converts its depth through the built layers. `EarthWaterTable.OnPreDone`
   writes HoD ratings and salt from saturated blocks only after `EarthWaterTable.CheckHod` verifies its data contract.
8. **Soil without columns** (`SoilFertility.Apply`, `Topsoil.Decide`): give vanilla's layers a fertility floor or mapped
   soil tier; `BlockLayerAdjustments.TopsoilChunkPostfix` supplies the top blocks and the grade beneath forest floors.
   Under soil rules 5 river silt is rich (`Topsoil.RiverSilt`, EA-0495): on a great river's floodplain (`Topsoil.OnGreatFloodplain`, 500 m³/s and more, dry and
   wet land) whatever common soil the map names, and where the map names silt (Fluvisols) in land that is not boreal (`Topsoil.Warmth`).
   `BlockBehaviorEarthForestFloorSoil.GetDrops` reads up to three blocks down to choose the forest floor's soil drop.
   The borders between soils wander by blocks (`Topsoil.AskedAt`, soil edge rules 1, EA-0469): the soil map's cells are 37 blocks wide at 1:25, and
   their own warp bends them too slowly to hide it.
   A dry land river's flood ends in a belt, not a line (`FloodEdge`, flood green rules 4, EA-0466): the whole soil turns to poor soil, then to
   barren crust, then to the desert's sand, over some 45 blocks at every scale, in patches. `FloodEdge.Distance` gives a place's distance to
   the edge from the flood on a lattice of 8 blocks round it, so that it does not depend on the order in which land is made. The belt
   climbs 3 blocks above the flood and is drawn in on steeper ground. The green of `TerrainModel.RiparianWeight` thins out over the same belt.
   Under flood green rules 5 the belt is a mixture: holes of sand in the soil, then islands of thinning soil in the sand (`FloodEdge.Mixed`, which a desert's border uses too),
   for poor and good soil look alike under grass.
9. **Tall grass** (`GroundCover.TallGrassKept`, `GroundCover.Keeps`): when land is made, thin vanilla's tall grass by aridity and
   position. Earth does nothing with it afterwards (decision 0129).

## Why

Decision 0048 uses real aridity so semi-arid land carries soil; decision 0105 adds mapped fertility and soil drops.
Decision 0070 gives shores their own material; decision 0076 separates warm karst's terra rossa from cooler karst.
Decisions 0108 and 0109 make cover events, thickness and rounding agree, with frozen recipe versions kept apart.
Decision 0110 judges surface shares against soil maps and deeper layers against wells; decision 0121 selects rules 3
for new ground-column worlds. Decision 0131 lays raw clay under clayey soils (rules 5): ground columns switch vanilla's clay
deposits off, and before it the potter's clay lay only in water-laid deposits. Decision 0060 keeps deposits in their ground layer. Decision 0059 derives aquifers from
saturated metres rather than block counts, so the ground-depth scale does not multiply the water resource.

## Data and sources

- `assets/earth/config/ground-rules-v1.json` (shared rules, file version 2), `ground-rules-v3.json` (events and rounding),
  `soil-rules-v5.json` (`soil-rules-v4.json` for worlds saved with rules 4: `Topsoil.RulesAsset`), `ground-cover.json`, `water-table-v1.json`, and `assets/earth/patches/forestfloor-soil.json`.
- `assets/earth/config/ground/` and `VintagestoryData/ModData/earth`: SoilGrids, European and Baltic Quaternary maps,
  GLiM/GUM, EMODnet sea floor, Shangguan depth to bedrock, provinces, permafrost and glaciation (Batchelor, GLACIMONTIS,
  Gowan, MRT Tasmania), plus SGU's highest shoreline. Credits: `assets/earth/config/geology-attribution.txt`; bakes:
  `tools/ground/`. Decision 0066's `earth-data` release `ed-v1` supplies coarse sets; `earth-ground` release `egts-v1`
  supplies `ground/global-soilgroup-30s.egts`, `ground/global-shangguan-30s.egts`, `ground/global-permafrost-30s.egts`.
- `assets/earth/config/soil-site.bin` (SoilGrids soil groups and pH), `wetlands.bin`, `wetland-cuts-1.bin` and `wetland-cuts-2.bin` (GLWD v2, `tools/bake_wetlands.py`),
  `floodplains.bin` (Earth's rivers and GLO-90 heights, `tools/FloodplainBake`), and `flood-reach.bin`, its outline without heights
  for players' games (`FloodReach`; `FloodplainTests <repo> write-reach` after a new bake). `great-floodplains.bin`: the outline of the great rivers'
  floodplains in dry and wet land, by the same tool (its head says with which keys). Terrain and climate enter through the
  terrain model. Water-table constants cite Heath, Freeze and Cherry, Krasny.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.GroundColumns` (190) | 0 off; supported worlds use 2 (recipes), 3 (events), 4 (events, with the fix window's ground fixes: `GroundColumnFacts` 4) or 5 (newest: rules 4 with raw clay under clayey soils, EA-0167, decision 0131). Rules 1's code remains in the builder. |
| `EarthParams.GroundDepth` (191) | `terrain`, `log2000`, `log4000` (default), `linear2000`: depth curve. |
| `EarthParams.GroundData` (192) | 0 in a saved world reads whatever 30" sets are installed; 1 coarse 2' sets only; 2 pinned 30" sets (Earth soil alone needs only soil groups). |
| `EarthParams.SoilRules` (92), `EarthParams.Topsoil` (221) | Soil 3: aridity and floodplain soil; 4: mapped tiers; 5: mapped tiers with rich river silt and great floodplains (decision 0164). Topsoil 0: climate only; 1: vanilla tiers; 2: realistic tiers. Ground columns lay their own soil. |
| `EarthParams.SoilEdgeRules` (269) | 0 the soil classes' borders follow the map's cells; 1 they wander by up to 17 blocks (`Topsoil.AskedAt`). Worlds with a Topsoil choice; ground columns keep their own warp. |
| `EarthParams.DesertEdgeRules` (282) | 0 a desert's bare ground ends where the dryness index crosses 0.2, in one even line; 1 it ends in bays of up to 125 blocks and a mixture of sand and thinning soil in patches, by the distance to that line (`DesertEdge.SoilAt`, asked by `AridGround.At` for the topsoil, the ground columns and the desert's ground; decision 0160). Worlds with a Topsoil choice or ground columns; ground columns get the bays and patches, their recipes lay the soil. |
| `EarthParams.FloodGreenRules` (265) | 0: plants of dry land follow a river's belt alone; 1: its whole natural flood too, the same `floodplains.bin` as the soil (`TerrainModel.RiparianWeight`, decision 0145); 2: the tall grass, the months of rain for Seasons and the trees' ranges ask it too, and the flood has trees of its own; 3: it covers the ground under towns; 4: it ends in a belt of thinning soil and green (`FloodEdge`) and has single trees, not a wood, away from its banks; 5: sand and thinning soil mix in patches there, as at a desert's border (`FloodEdge.Mixed`). |
| `EarthParams.WaterTableRules` (194) | 0: queries only; 1: permits HoD writes with regional geology and Earth biomes. The active query version is 1 in either case. |
| `EarthParams.GroundCoverRules` (120) | 0 off; 1 thins the tall grass placed with the land. `EarthParams.MoistureRules` (122) is retired (decision 0129). |
| `EarthParams.WetlandRules` (125) | 0 keeps the zones' vegetation; 1 enables wetland vegetation when zones and grid exist; 2 takes land that people had cleared by 1300 out of the open marsh (`WetlandGrid.OpenShare`, decision 0158); 3 also a river delta where GLO-90 measures treetops (decision 0159; without GLO-90 it is 2). The wetland grid also feeds groundwater independently, without these cuts. |
| Other inputs | `EarthParams.ShoreRules` = 3 shapes shores; `EarthParams.AridityRules` = 0/1 disables/enables Penman aridity; `EarthParams.OreLayers` = 0 off, 4-5 recording and layer gates. |

## The seams

- Root -> Ground: `EarthMapSystem.Start` calls `EarthWaterTable.Wire` and
  `EarthForestFloorSoilSystem.Wire`. EarthRoot supplies params and model; IPassState supplies the guarded water pass.
- Root -> Geology: `EarthGeology.Wire` takes the root, pass state, `PatchVanilla.GeologyBinder`, layer/deposit factories,
  reload-pruning function and vanilla ore tables. Geology -> Ground: GeologySession implements `GroundPass.ISession`, supplying model,
  rock, blocks, ground, rules, samples, coverage and recorder. `GroundPass` also receives the volcano owner's bound
  `CraterCarves` through geology setup and session construction for layer-table rebuilds.
- Ground -> recorder interface: `GroundHostColumns.IRecorder` exposes Store and Record. Ores -> Ground: EarthOreLayers
  implements it through `GeologySession.ILayers`, owns the store and assigns ore codes; Ground owns the table storage.
  The layer factory supplies callbacks to `EarthGeology.RebuildLayerTable` and `EarthGeology.RegionalRock`.
- Ground's water adapter -> Geology: `EarthGeology.GroundColumnAt` and `EarthGeology.RegionalRock` supply layers/rock.
  Trees -> Ground through `EarthWaterTable.SiteGrid`; site commands through `EarthWaterTable.SiteWater`; springs and
  other mods through `EarthWaterTable.WaterTableAt`. `EarthWaterTable.AquiferAt` is the public block query.
  Vegetation reads the soil/wetland grids.

## Tests and probes

- `tests/GroundColumnsTests`: recipe goldens, events, tiles, soils, curves and rounding, rules 4 and 5 against the rules
  before them (`Rules4.cs`, `Rules5.cs`); `tests/OreLayersTests`: layer
  gates; `tests/WaterTableTests`, `tests/SoilTests`, `tests/GroundDownloadTests`: water, soil and data transport.
- `tests/ZoneTests`, `tests/WetlandTests`, `tests/FloodplainTests`: grids; `tests/PatchVanillaTests`: forest-floor drops
  and bindings; `tests/CompositionTests`: wiring and store. `tools/GroundCheck` compares reference ground and named places.
- `tests/Ruler/Ground.cs`: ground columns for rules 0, 2 and 3, tile reads, depth curves and ore-layer codes, exactly.
  Level B (`tests/Ruler/AdapterProbes.cs`): ground-world `geology`, `census`, `codes`, `store`, `treesites`,
  and `regen` families; regional-world `forestfloor`; generation handlers include the water-table PreDone pass.

## Limits

- `tools/GroundCheck reach` measures from dry land only: river banks and lake floors, where more clay lies, are not counted.

- Rules 1-3: `GroundColumn.AddBlocks` extends the last layer beyond 64 layers; segments also merge at 64. Rules 4 hold
  128 and, past them, give the last slot to the new layer so the basement stays last, counting each merge (real columns
  reach 35: `tools/GroundCheck layers`). `GroundPlan.Add` silently refuses a seventh deposit. Missing
  `ground-rules-v3.json` makes rules 3 build as rules 2 without a message.
- The noise of rules 1-3 (category warp, patches, basement bodies, shore stretches) steps at ±180°; rules 4 cut it at the
  world's seam instead (`GroundTile.UnbrokenLongitude`).
- Groundwater is a generated estimate, without pumping or simulated flow; it does not fill dug holes with water.
  HoD data is written only for new columns, after the contract check; incompatible HoD keeps its own aquifers.
- Open: EA-0255 (lapse floors disagree), EA-0278 (duplicate table rebuilds), EA-0294 (kept and rebuilt tables can give
  different deposits). Rules 3 keep EA-0259's metre averaging and EA-0287's earlier soil on bare regional shores; rules 4 fix both.
  EA-0253 awaits the bog-peat look in game.

Restructure: SU-0013 O1/O2 (audits A10/A11); adapters and game-free host-column storage belong to ground.
