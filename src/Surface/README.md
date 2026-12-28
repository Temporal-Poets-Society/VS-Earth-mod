# Surface

What lies on top of the terrain: alpine turf, scree, bare rock, snow and mountain ice; beaches and dry river beds; soil
fertility and tall grass; shore vegetation limits; and warm marine coral. Game-free ecology is in `Core/`.
`AlpineSurfacePass.cs`, `BlockLayerAdjustments.cs` and `EarthCorals.cs` are the game adapters. Decisions 0032, 0033, 0048,
0069, 0070, 0075 and 0105 define the alpine, coral, soil, shore and vanilla-biome behaviour.

## What the player sees

- High ground changes from montane soil to alpine turf, patchy scree, bare rock and snow by real elevation, warmest month,
  physical slope, rain, volcanic substrate and, on last-glacial-maximum ground, ice-sheet scouring. Mapped mountain
  glaciers get glacier ice.
- Beaches use the shore's material, cold coasts can use gravel, and dry river beds get sand with scattered gravel. Ordinary
  plants and tall grass stay off the shore strip; reeds and water plants remain.
- Meadows and prairie have the tall grass of open land, also inside a forest region; so has a dry land river's flood plain (EA-0188).
- The grass on Earth's soil stays as thick as the land was made with. The game alone would slowly bare dry land, block by block (EA-0424).
- Semi-arid land keeps soil where the real aridity rule says it can form, dry land keeps only part of vanilla's tall grass,
  and Earth soil can replace the surface tier after vanilla's layers. Arid basins below sea level are not filled by
  vanilla's rock-fill formula.
- Forest recedes from exposed sea coasts, low river banks and lake sedge shores in real-metre belts. Rugged sheltered
  coasts can keep trees close to the water.
- Coral grows only in the sea, outside rivers and gutters, where yearly mean temperature is at least 18 °C and the warmest
  month at least 20 °C. Fresh and saline lakes do not qualify.

## How, step by step

1. **Prepare rule data and blocks** (`EarthWorldGen.InitWorldGen`, before the first chunk): `WorldGenRules.Load` loads
   `WorldGenRules.IceSheets` when alpine rules use it. `WorldGenBlocks` resolves ice, snow, water and per-rock sand and
   gravel. `BlockLayerAdjustments`' features bind through the host's patch table.
2. **Mark the terrain handoff** (`TerrainModel.ApplyShoreStrip`, then `TerrainChunkWriter.Generate` in the Terrain pass):
   classifies beaches and shore water and writes per-column beach and dry-river flags with ramps for the same chunk's later
   surface work.
3. **Adjust vanilla's layers** (`BlockLayerAdjustments.SoilFertilityAt`, `BlockLayerAdjustments.FloodRainPrefix` and
   `BlockLayerAdjustments.TopsoilChunkPostfix`, in the Terrain pass): replaces vanilla fertility with real aridity and any
   mapped topsoil tier, permits flood soil in arid river valleys, then swaps the tiers vanilla cannot lay.
   `BlockLayerAdjustments.AridFillFactor` disables arid basin fill in an active Earth context.
4. **Shape each surface column** (`AlpineSurfacePass.Begin`, then `AlpineSurfacePass.Columns` after river ramps in the
   Terrain pass): consumes the handoff once, samples chunk and local climate, and calls `AlpineSurfacePass.Column` for all
   1,024 columns. Dry beds and beaches come first, then mapped glaciers, alpine zones or the legacy steep/cold rock test.
   `AlpineSurfacePass.StripColumn` replaces only cover down to rock; `AlpineSurfacePass.Glacier` writes ice.
5. **Keep grass off shores, thin dry grass and let it see the meadows** (`BlockLayerAdjustments.TallGrassCoverPrefix`, in vanilla's block layers and
   structure grass): `BlockLayerAdjustments.OnShoreStrip` reads the column store's kept shore bits;
   `BlockLayerAdjustments.TallGrassShareAt` applies the ground-cover rule; then vanilla places the tuft by the trees that
   stand (`ForestLimits.Standing`, EA-0363) instead of the region's closed forest. `BlockLayerAdjustments.InChunkScope`, or its
   Harmony fallback, supplies the current chunk and restores the outer scope.
6. **Thin shore trees and shrubs** (`ShoreZones.Keep`, from `EarthTrees.Pick` in Vegetation): returns zero on a beach and a
   keep share from sea, river and lake distances. It takes `IShoreZonesSource`, whose scale, coasts, rivers and lake
   outlines `TerrainModel` forwards explicitly; final-column geometry and data come through its base `IFinalColumns`.
7. **Remove scattered shore plants** (`EarthWorldGen.ClearShorePlants`, PreDone after vanilla creatures and the water
   table): deletes any remaining ordinary plant on a strip column and its block entity, leaving reeds. Road-plant cleanup
   follows in the same pass.
8. **Keep the grass of the soil** (`PlacedGrass.NeverThinner`, on the game's soil ticks in the running game): the game moves a block's grass
   towards what its own layers give the climate; the answer is never less than the block has. Grass still grows over, and still dies
   in the dark, under a block and by heat, as the game does it. `PatchVanilla.UnlessSeasons` leaves it out where Seasons is installed.
9. **Guard every coral target** (`EarthCorals.Attempt`, `EarthCorals.Target`, `EarthCorals.PlantTarget` and
   `EarthCorals.ReadTargets`, in vanilla's underwater generation): takes one live `IPassState.ICurrent` snapshot, evaluates
   `MarineEcology.CoralHabitat`, and checks the initial column, shape neighbours and sea-plant targets before coral or
   replacement saltwater is written. `EarthCorals.EndAttempt` restores nested cache state.

## Why

Widths and slopes belong to geography, not to a world's vertical exaggeration. `AlpineSurfaceFacts.SnowLine` gives both
chunk and local alpine callers the same rain-dependent line; `AlpineSurfaceFacts` also names the ice-sheet samples,
glacier depth and soil-pocket salt. `MarineEcology` owns the coral temperature thresholds. Turf uses `StableHash.Noise`,
the same exact primitive as open-land and fire noise (`docs/architecture/target.md` 20.5 and 20.8).

Similar-looking calculations stay apart where their numbers differ. Turf quantiles use 16,384 deterministic samples, fire's
island threshold 8,192 `Random(53)` samples, and open-land patches a `Random(31)` table. `MountainEcology.Slope` is a
span-four Euclidean slope; the legacy alpine branches use span-two maximum-axis slopes. The soil, plant, fauna and coral
thread caches have different keys and reset rules, so no shared cache replaces them (20.5).

The narrow shore interface avoids making Surface Core depend on the whole concrete model while keeping public terrain
members non-virtual. `EarthCorals` and `EarthTrees` use the context's current registrar rather than a possibly different
model stored in the context. Publication alone is not activation, so the coral path retains its explicit active guard
(20.2 and 20.13).

## Data and sources

- `earthdata/glaciers.bin`: Randolph Glacier Inventory 6 outlines and coverage for mountain glaciers. Terrain and climate
  data supply real elevation, rain, monthly warmth and physical scale.
- `assets/earth/config/ground/global-glaciation.egts`: last-glacial-maximum ground for `MountainEcology.IceSheetGround`;
  loaded from the mod or ground data store by `WorldGenRules.LoadGrid`.
- `data/holocene-cones-1.tsv`: the Holocene cone catalogue behind `MountainEcology.LooseVolcanicGround`, an approximate
  loose-substrate proxy rather than mapped ash.
- `earthdata/shores-osm-1.bin` or its data-store copy: OpenStreetMap beach and shingle surfaces used by the upstream shore
  model. Ground columns supply the fallback beach material and rock's own sand and gravel.
- `assets/earth/config/ground-cover.json`: tall-grass share by real aridity. The soil rules (`Topsoil.RulesAsset`), their soil maps,
  `great-floodplains.bin`, `wetlands.bin` and `floodplains.bin` supply Earth-soil and flood decisions.
- Source and licence details are in decisions 0032, 0033 and 0070, `earthdata/ATTRIBUTION.txt`, and the ground data
  attribution files.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.AlpineSurfaceRules` (82) | 0 legacy branches in `AlpineSurfacePass.AlpineColumn`; 1 or later uses `MountainEcology.Surface2` and can load ice-sheet data. Current saved version is 2; production no longer calls the rules-0 `MountainEcology.Surface`, which only `tests/PlaytestIssuesTests` still exercises. |
| `EarthParams.Glaciers` (81) | 0 no mountain glacier pass; 1 or later writes glacier ice where RGI data and the block exist. |
| `EarthParams.LocalAlpineEcology` (75) | True enables per-column alpine zones; false leaves only the steep/cold exposure branches. |
| `EarthParams.PhysicalRockExposure` (76) | True uses physical rise/run for the non-zone rock-exposure branch; false uses block slope there. |
| `EarthParams.VanillaBiomes` (202) | 0 Earth surface zones; 1 no alpine turf/fell-field/scree zones, while beach, glacier and steep/cold exposure remain. |
| `EarthParams.GroundCoverRules` (120) | 0 vanilla tall-grass density; 1 uses `ground-cover.json` to keep an aridity-dependent share. |
| `EarthParams.Topsoil` (221) | 0 climate-only fertility; 1 mapped soil with vanilla tiers; 2 mapped soil with realistic tiers including black earth. |
| `EarthParams.SoilRules` (92) | Reported by `WorldGenRules.Begin`; current block effects come from `SoilFertility.Apply` and `Topsoil`, not from a branch on this log value. |

`ShoreZones.Keep` itself has no branch on `EarthParams.ShoreZoneRules`; its current rules-2 calculation is used directly.
Beach-shaping versions belong to the terrain model that produced the handoff.

## Tests and probes

- **The vegetation ruler** (`tests/Ruler/Vegetation.cs`): coral water and temperature thresholds with both outcomes,
  snow-line sweep and neighbours, turf quantiles, shared noise and the named surface constants.
- `tests/PlaytestIssuesTests` and `tests/PlaytestReviewTests`: named alpine, glacier, shore and desert cases and predicted
  cover. `tests/TerrainRulesTests` pins the saved rule values and `AlpineSurfaceFacts.Turf`; the other named
  surface constants are pinned by the vegetation ruler's literal checks.
- `tests/PatchVanillaTests`: that the game's own soil code keeps placed grass in an Earth world only (`PlacedGrassChecks.cs`); block-layer and coral binding, transpiler refusal, chunk scopes and tall-grass decisions.
  `tests/ColumnStoreTests` covers retained shore-strip bits after full columns are evicted.
- `tests/CompositionTests/VegetationLifecycleChecks.cs`: current-registrar selection, publication/activation states,
  concurrent hooks, and nested coral cache restoration. Level B replays block-layer, tall-grass, surface and shore-handler
  outputs on its recorded columns; level A measures the model inputs rather than every block write.
- `tests/EarthWorldOptionsTests`: saved surface options and the required assets. The ruler's plant scripts inject lifecycle
  and resource failures for the shared V checks.

## Limits

- The ice-sheet set is Northern Hemisphere data and omits southern mountain ice; it is not a map of every glacier. The
  volcanic-cone rule is an approximate substrate proxy, not surveyed ash depth.
- Dry warm land can still read as too uniformly grassy, with too few sand and gravel patches (EA-0251). Poor-soil grass
  appearance is not decided by this folder's surface pass.
- Coral is marine-only, but vanilla's other underwater plants can still treat an inland salt lake as the sea; that wider
  water and fish question is EA-0206.
- Game 1.23 binding alone does not validate the copied alpine formulas, block-layer replacement or coral target reads;
  runtime and content validation remain in EA-0205.
