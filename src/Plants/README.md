# Plants

Where naturally generated ground plants may grow: regional pack patches by their species' native botanical countries, and
mapped crops, berries, flowers and cacti by their range and climate around 1318. `Core/` holds the game-free plant and
placement catalogues and the shared botanical-country lookup. `EarthPlants.cs` is the block-patch and forest-floor adapter;
fruit-tree placement is in `src/Placement`. Decisions 0047 and 0049 define the catalogue and 1318 ranges, 0070 the shore
strip, and 0083 the required-feature check.

## What the player sees

- A reviewed Floral Zones plant appears only in its native part of the world and in the climate it bears (`src/Ranges`,
  decision 0124), with the pack's forest and water rules still applied. A species introduced elsewhere by people does not
  become native there.
- With plants as around 1318, mapped crops and other patches use their native range plus introductions already
  established by then. Later introductions stay out. Player planting and trader stock are not changed; the seeds in loot
  vessels are in `src/VesselSeeds`.
- Where Biodiversity: Crops is installed, wild melons, watermelons and squashes lie in small patches, a plant with a few ripe
  fruits beside it, in the lands that grew them. The mod itself places none.
- The game's cabbage, which the game never places, grows wild in small patches in the lands that grew it by 1318 (EA-0383), as often
  as the onion. It is not ripe: it gives seeds, no heads.
- The game's rice also stands for African rice on the Niger, until Wet Crops is installed, which has a plant of its own for it.
- These ranges replace ordinary patches' vanilla-scale temperature, rain, height and lowest-fertility limits, so raspberry and
  edelweiss grow where they do on Earth. At the edge of its range a plant gets rarer. Crops also need arable zone weight or a
  river's green belt or its flood (decision 0145).
- In new worlds the highest fertility gives way too (plant limit rules 1, EA-0348): heliconia fills the rain forests of the Amazon, which are richer than the
  pack allowed. And three plants no longer have the wrong forest: bush tomato and red mallee grow in open land, king sago in woods of any density.
- Heather, gorse, lupine, bilberry and cloudberry grow on poor ground: low and barren soil, peat, sand, forest floor. Never on
  medium soil or black earth, however dry the place, and on the wettest moors too. Horsetail grows on any soil.
- Unreviewed providers, unknown or mixed patch codes, and climate-only entries keep their own rules. A failed lookup never
  throws into generation; a patch whose original limits were replaced is refused at that position instead.
- Beaches and the shore strip carry no ordinary land plants or tall grass; reeds and water plants keep the water's edge.
- `/earth plants` reports the botanical country, allowed and blocked gates, native names and veto counts. `/earth placement`
  reports the wider placement catalogue.

## How, step by step

1. **Early wiring** (`EarthMapSystem.Start`, order 0.05): `EarthPlants.Wire` receives the root,
   `PatchVanilla.PlantsBinder` and a deferred placement-catalogue lookup before other adapters are wired. The function is
   not called here, so it cannot capture a catalogue before placement loads it.
2. **WorldReady** (`EarthPlants.StartServerSide`, order 0.07): `EarthPlants.Initialize` reads the live root, calls the
   placement lookup, and loads `RegionalPlantCatalog` when regional trees and `RegionalPlants` in earth.json allow it. The
   two catalogue kinds can share one `BotanicalRegions` instance.
3. **Bind once** (`EarthPlants.Initialize`): the host's `PatchVanilla.PlantsBinder` returns two views of one plants table.
   Only the main view applies it; the second reports whether the on-tree feature is bound. The block-patch hooks and the
   independent on-tree result are kept separate.
4. **Build or rebuild gates** (`EarthPlants.InitWorldGenPostfix`, after vanilla loads block patches, or immediately when
   they already exist): `EarthPlants.BuildGates` maps patch objects to immutable `PlantGate` objects. Placement mappings
   take precedence; then pack mappings classify each patch as unrelated, unknown, climate-only or gated. Original limits
   are saved before Earth envelopes replace them (`EarthPlants.LiftClimateLimits`), and restored by `EarthPlants.Deactivate`.
   Height is a share of the world's height and fertility is worked out from rain and warmth, so both are vanilla's climate
   in other words. The game also keeps heather, gorse, lupine, bilberry and cloudberry on poor ground by a highest
   fertility of that kind. There the soil block Earth laid answers instead (`PoorGround`, step 7; EA-0357). The forest limits stay
   too, read against the trees that stand (`ForestLimits`, `src/OpenLand`).
5. **Resolve a position** (`EarthPlants.Suits`, on each patched generation attempt): an 8 by 8-block cell gets its
   botanical country from `BotanicalRegions.At`. Land outside a polygon takes the nearest land region; aquatic patches can
   search near water, while open sea beyond the search has no region. `EarthPlants.ChunkCells` caches land, water, climate
   and arability per thread, chunk, cell and published state.
6. **Check range and climate** (`EarthPlants.Veto`): `PlantRange.Suits` says from 0 to 1 how well the place, a `PlantSite`,
   read by `PlantSites`, suits the plant: by its range in `ranges.bin`, with the surface-height lapse and the river belt, and by the limits the
   catalogue sets by hand with a reason, the coolest and the hottest summer among them. A plant without such a range has its list of countries and its envelope instead
   (`PlantRange.Countries`). The cell grows it when a hash of the cell and the plant falls below that share, so
   a patch is whole or absent. `PlantSites.Arable` applies the crop habitat thresholds in `RegionalPlantCatalog`.
7. **Ordinary patches** (`EarthPlants.GeneratePrefix`, inside vanilla's vegetation pass): refuses shore-strip land plants,
   then a gate veto. Ungated patches continue to vanilla and any competing guard. `EarthPlants.GroundPrefix` looks at the
   ground under each block of a patch: plants of poor ground take no medium or better soil, and a crop patch's loose fruit
   only fertile ground (a plant checks the soil itself, a fruit would lie on rock or on a lake).
8. **On and under trees** (`EarthPlants.ForestFloorPrefix`, `EarthPlants.ForestFloorTranspiler` and
   `EarthPlants.SuitableUnderTree`): records the tree position with nesting restored by `EarthPlants.ForestFloorFinalizer`,
   rewrites the suitability call sites, and evaluates both the original suitability and Earth's gate at that tree. A
   patch that grows only there keeps its own climate limits as well as the catalogue checks; one that also grows in the open
   has the catalogue's alone.
9. **Final shore cleanup** (`EarthWorldGen.ClearShorePlants`, PreDone): removes land plants a scattered patch put on a shore
   column even when its centre was inland. The PreDone water table runs before this cleanup; road cleanup follows it.

## Why

One botanical geography serves trees, ground plants, placement and both fauna catalogues, so a range border cannot mean one
thing in one mechanic and another elsewhere. Land and water have different fallback reaches because a small island still
needs a region but open ocean must not inherit a whole continent. `BotanicalRegions.BorderOffset` keeps its own periodic
longitude wrapping, hash and weighted interpolation; it is not interchangeable with `StableHash.Noise`.

The V wiring removes Plants' dependency on the concrete host and on Placement. Only the deferred lookup crosses back to the
live placement catalogue; Placement can still inspect the completed plant catalogue for its inventory. The host owns both
binder views and the binding moment stays with Plants (`docs/architecture/target.md` 20.2). The plant cache remains separate
from soil, fauna and coral caches because their keys and reset scopes differ (20.5). `RegionalPlantCatalog` names the cell
shift and centre and the separate arable and riparian thresholds, rather than repeating literals (20.8).

## Data and sources

- `assets/earth/config/regionalplants.json`: reviewed providers, block-code rules, pack-region fallbacks, climate-only
  entries and the patch inventory, file/rules version 1. `tools/bake_plant_regions.py` builds it from pack inventories,
  `tools/plant-taxa.json` and WCVP native, non-doubtful records.
- `assets/earth/config/placement.json`: taxa, 1318 native and introduced ranges, climate envelopes and asset mappings;
  `PlacementCatalogue.RulesVersion` is 1. Its provenance is in decisions 0047 and 0049. `tools/bake_placement.py` makes it from
  `tools/placement-taxa.json`, where each land a crop was brought to by 1318 has its period and source; `--lands` does so without
  the WCVP and TDWG files, from the lands `tools/ranges/kew.py` fetched. A mapping's `also` names a second taxon its block
  stands for, `unless` the mod with a block for it is there. A taxon with `noBlock` has a range and waits for a mod's plant.
- `assets/earth/patches/vine-crops.json`: the wild melon and squash patches, added to Earth's own empty
  `worldgen/blockpatches/vine-crops.json` with Biodiversity: Crops alone. Their own limits fit nowhere, so without Earth's
  gates they never grow.
- `assets/earth/worldgen/blockpatches/cabbage.json`: the game's cabbage gone wild, in the same way.
- `assets/earth/config/treeregions.json`: WGSRPD level-3 polygons, shared by all range catalogues. The source and licensing
  notes are in `assets/earth/config/PLANT-DATA-ATTRIBUTION.txt` and `TREE-DATA-ATTRIBUTION.txt`.
- `assets/earth/config/zones.json`: arable-zone weights. The model's climate and river layers supply temperature, rain and
  green belts; the terrain column chooses land, shore or open-water lookup.
- `earth.json`: `RegionalPlants`, read at every server start. Existing chunks and player-placed blocks are not rewritten.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.RegionalTrees` (36) | False disables regional pack gates unless placement supplies its own; true allows them when `RegionalPlants` is also on. |
| `EarthParams.PlacementRules` (91) | 0 no placement gates; 1 loads the version-1 catalogue for mapped patches and their 1318 climate envelopes. |
| `EarthParams.PlantLimitRules` (280) | 0 a plant's own highest fertility above 0.5 and all its forest limits hold; 1 its range replaces that fertility, and the lowest or highest forest limit goes where a rule of `regionalplants.json` says `forest` `open` or `closed`, with its reason in `forestWhy` (`EarthPlants.LiftClimateLimits`); 2 Floral Zones' common gorse and Iceland moss, whose patches name no highest fertility, ask the soil block like the game's own plants of poor ground, and take a better one where the soil is sour (pH up to 5.5, `soil-site.bin`; `PoorGround.Wants`, `PoorGround.Sour`, EA-0489). |
| `EarthParams.ZoneRules` (121) | 0 no zone model, so crops count every place as arable; 1 or later uses arable zone weights, with a river belt as the other way in. |

`RegionalPlantCatalog.RulesVersion` is the asset format version, not an `EarthParams` field. New provider codes and new
plant groups do not acquire a saved rules number by being added to a catalogue.

## Tests and probes

- `tests/RegionalPlantsTests`: catalogue parsing, exact provider inventory, native and aquatic ranges, unknown and mixed
  patches, botanical lookup parity, concurrency and lookup cost.
- `tests/PlacementTests`: the placement catalogue, mapped block patches, climate envelopes and 1318 placement behaviour.
- `tests/CompositionTests/WireChecks.cs`: deferred catalogue lookup, one application of the shared table, independent
  on-tree status, complete published state and restoration on disposal. `tests/PatchVanillaTests` checks the patch hooks
  and on-tree transpiler.
- **The vegetation ruler** (`tests/Ruler/Vegetation.cs`): shared tables and named values used by plants, not a replay of
  every patch. Level B compares the block-layer and patch decisions it records; the plant scripts under `tests/Ruler`,
  including `VegetationPlants.ps1`, `VegetationLifecyclePlants.ps1`, `WirePlants.ps1` and `VDataPlants.ps1`, plant faults
  in the tables, resources, lifecycle and wiring.

## Limits

- Forest is the limit that decides most (measured 26 December 2026 at 1:25, 24 places in the range of each of 255 patches): under rules 1, 24 of them can use less than a
  tenth of their range. They are plants of open ground in wooded lands, or of one island or valley, and that is right for most. Earth's land is either wooded or open (a third of the
  places have a standing forest above 0.9, a third below 0.1), so a plant that asks for half a forest finds it at the edges only.
  Lifting such a limit also spreads the plant at its pack's full number: sand ixodia, China aster, goji and the red pitahaya keep theirs, as without it ixodia
  stood with 35 plants in every chunk of western Victoria, and the others at least twice as thick as any other plant of their kind there. Count before you add one.

- Botanical countries are coarse, and tiny islands must exist at the world's scale. Non-vascular organisms use pack regions
  or literature-based fallbacks where WCVP has no record. New pack releases need review (EA-0156).
- Grasses, ferns, mushrooms and other unmapped plant groups, the GBIF range audit and traders remain in EA-0128.
  Ground plants do not yet use the column-site fit or have the planned ground-layer habitats (EA-0054).
- Vanilla treats inland salt water as sea for many aquatic patches. `SaltLakeLife` (`src/Spawn`, decision 0150) keeps them out of very
  salty lakes in worlds with salt lake rules 1; worlds made before have sea plants there. Corals have a guard of their own.
