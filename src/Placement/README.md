# Placement

Where vanilla's generated things may go on Earth: fruit trees by their range of about 1318, vanilla's story locations on
suitable real ground, vanilla's ruins, trader camps and villages only where people lived around 1318 and out of water,
off roads and off companions' reserved terrain, and vanilla's tiled dungeons sized to the live map. The game-free code
(`RegionRange`, `PeopleRange`, `StorySites`) is in `Core/`; the four adapters beside it hook the game. The design is in decisions 0047
and 0049 (the placement catalogue, plants as around 1318), 0016 (story sites; its history for where people lived), 0026
(the deferred underground guard) and 0083 (a world starts with every part its rules use) under `docs/decisions/`.

## What the player sees

- With Nature · Plants "As around 1318", fruit trees grow where their taxon grew around 1318 and where
  Earth's real climate at the site's height suits them; types the catalogue does not map keep vanilla's climate test.
  The rare fruit tree patches, the game's and a mod's, have no forest minimum, so olive, fig and pomegranate also grow in
  open country.
- The story locations (village, Tobias' cave, lazaret, treasure hunter, devastation area, resonance archive) stand on
  dry, ice-free land, at least 75 % of vanilla's distance from spawn and from their parent. Where a land has no room for
  that (New Zealand), they stand nearer by on it, and only where it has none at all over the sea. Surface buildings take
  even lowland, or even ground at any height where there is no lowland at that distance (the American west). They stand
  on a pad levelled only under their footprint (8 blocks beyond it, then a blend of 32 to 96 blocks), at the ground's
  own mean height. Tobias' cave looks for hills about as high as its own. The devastation area stays on vanilla's spot
  when that is dry land.
- No vanilla ruins, trader camps, structure-placed translocators or villages where nobody lived around 1318
  (Antarctica, Svalbard, islands found later) or where the warmest month at the ground is too cold (ice caps).
- No surface structure or village building over water, a river, sea floor, a road or a companion's reserved terrain;
  no shallow-water structure in a river channel; no underground structure whose box reaches a water body's bed.
- Vanilla's plants, rocks and mushrooms do not scatter onto companions' reserved terrain.
- Loose stones and boulders stay inside the world (`LooseRocks`): the game could put one under its floor, and then no rain or
  snow reached that column (EA-0418).
- Tiled dungeons generate across the whole map of a world whose size Earth set.
- `/earth placement`, `/earth census`, `/earth story`, `/earth where` and the markers of `/earth map` report all this.

## How, step by step

1. **Wiring** (`EarthMapSystem.Start`): the host hands `EarthPlacement.Wire` the root and the binder
   `PatchVanilla.PlacementBinder` makes for its Harmony table.
2. **Dungeon map size** (`DungeonMapSize.Fix`, first in `EarthMapSystem.InitWorld` at WorldReady): binds the generator's
   two field refs through the binder the host passes (`PatchVanilla.DungeonBinder`) and, where the generator kept
   another size, sets the live `MapSize` in its place. Nothing else changes.
3. **The placement catalogue** (`EarthPlacement`, at WorldReady, mod system order 0.069): in a world with placement
   rules it reads `placement.json` and `treeregions.json` into a `PlacementCatalogue` (in `src/Plants/Core`), binds
   the table (feature `Placement1318`, all or none) and, once vanilla's block patch config is loaded
   (`EarthPlacement.InitWorldGenPostfix`), drops the rare fruit tree patch's forest minimum and writes the placement
   inventory (`EarthPlacement.WriteInventory`) to `VintagestoryData/EarthMap/placement-inventory-<seed>.txt`.
4. **Story locations** (`EarthWorldGen.PlaceStories`, at world generation set-up): in a new world, if earth.json's
   `MoveStoryLocations` is on, `StoryPlacer.Place` plans every location first, then applies the moves and adds each
   building's pad to `EarthParams.Zones` and `TerrainModel.FlatZones`. `StorySites.Find` looks for one location's place:
   round the four mirror images of vanilla's offset in three widening passes, for each kind of ground the building takes
   in turn (`StorySites.Kinds`), all of it at 75 %, then 50 %, then 25 % of vanilla's distances
   (`StorySites.DistanceShares`), and at last for the nearest land to its parent anywhere on the map (EA-0446).
   `StorySites.Search` goes over a grid, `StorySites.Evaluate` judges a site on rings of columns, on several cores. The searches read the included heights; the chosen pad's height
   (`StorySites.GroundMean`) reads the world's own. At every start `StoryPlacer.ApplyHeights` sets each zoned
   building's height from its pad. A building's size comes from `StoryPlacer.SchematicRef`, bound by PatchVanilla.
5. **Fruit trees** (`EarthPlacement.FruitTreePrefix`, on vanilla's fruit tree branch, TryPlaceBlockForWorldGen):
   ground of fertility 20 or less gets none; each climate entry is tried from a random start, mapped types by
   `PlacementCatalogue.Suits` (the tree's range and its hand-set limits, 0 to 1, which multiply its chance), the others by
   vanilla's.
6. **Where people lived** (`StructurePlacementGuards.StructureWherePeopleLivedGuard`,
   `StructurePlacementGuards.VillageWherePeopleLivedGuard`): `PeopleRange.Allows` on the place's region
   (`RegionRange.Excluded`) and its warmest month at the ground (`RegionRange.TooCold`).
7. **Footprints** (`StructurePlacementGuards.SurfaceStructureGuard`, `StructurePlacementGuards.VillageBuildingGuard`):
   `SurfaceFootprintBlocked` checks reserved terrain, then water, river or sea floor every 3 blocks and along the far
   edges (`AnyFootprintSample`), then the roads through the context's pass state (`WorldGenerationContext.Passes`,
   `IPassState.ICurrent.BlocksStructure`).
   `StructurePlacementGuards.RiverStructureGuard` keeps shallow-water structures out of river columns.
8. **Underground** (`StructurePlacementGuards.DeferUndergroundStructureGuard` notes an attempt;
   `StructurePlacementGuards.DeferredUndergroundGuard` checks it in vanilla's `WouldOverlapAt`, after vanilla's own
   checks): `UndergroundBlocked` and `ReachesWater` turn away a box that would touch a water body's bed. Where the
   deferred patch cannot bind, `StructurePlacementGuards.UndergroundStructureGuard` checks up front instead.
9. **Block patches** (`StructurePlacementGuards.ReservationPatchGuard`): each scatter target keeps 4 blocks off reserved
   terrain; vanilla's own predicate is kept.

## Why

Every guard reads only the world's model and rule data through `WorldGenerationContext`, so its answer depends on the
position alone: the same in every run and on every thread. The story search runs once, before any chunk exists, and
its planning changes nothing until every location is planned, so a failure leaves vanilla's sites. Pads follow the
building's box because levelling vanilla's landform radius made large round flats (decision 0016). The underground
check runs after vanilla's cheaper checks because it would otherwise run for nearly every attempt (decision 0026).

## Data and sources

- `assets/earth/config/placement.json`, `treeregions.json`: the placement catalogue and the region index (decision
  0049).
- `assets/earth/config/people-1318.json`: the regions not settled by 1318 and `minWarmMonth`, read by `PeopleRange`
  through `WorldGenRules` (ranges proposal, step 4). Its fields and `fauna-vanilla.json`'s are read by `RegionRange`.
- earth.json: `MoveStoryLocations` (on), `StorySearchRadius` (3000 blocks; a value outside 64 to 50,000 is clamped,
  one that is not a positive number gives 3000), `AcceptMissingFeatures` (decision 0083).

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.PlacementRules` (91) | 0 vanilla placement by climate; 1 (`PlacementCatalogue.RulesVersion`) for Plants "As around 1318". |
| `EarthParams.StoryPlaced` (25), `EarthParams.Zones` (20) | the story locations moved once; their pads (`FlatZoneData`), which set their heights at every start. |

The structure, village, patch and dungeon guards have no rules version: every Earth world, new chunks only. A world
with placement rules whose table does not bind is named by `EarthPlacement.FeaturesOff` before the first chunk.

## Tests and probes

- **The placement ruler** (`tools/Invoke-Ruler.ps1 -Level Placement`, `tests/Ruler/Placement.cs`): the two footprint
  guards on a grid of boxes round each place, over the world's model and road pass, with one synthetic reservation and
  one synthetic dry river; witnesses for each clause (reserved, water, river, low, road).
- `tests/CompositionTests`: the road read only through the context, on 8 threads (`PlacementGuardChecks.cs`);
  `EarthPlacement.Wire` keeps the host's root and binder (`WiringChecks.cs`); `DungeonMapSize` binds only through its
  binder (`DungeonChecks.cs`).
- `tests/PatchVanillaTests`: the schematic fields bound, a missing story field named, the underground fallback.
- `tests/PlaytestIssuesTests`: `PeopleRange` at named places.
- `tests/PlacementTests` (`StorySiteChecks.cs`): the story locations of starts in New Zealand, Tasmania, Iceland, Hawaii and
  France; with `starts 300`, how 300 random starts find theirs.

## Limits and what comes next

- Ruins, traders and villages follow the interim "where people lived" rule; the author plans to remake ruins.
- On game 1.23 the structure guards lose their position argument and `EnumStructurePlacement` changes namespace; the
  village, patch, fruit-tree and vegetation hooks bind on its pre-release, but what they mean there is not checked
  (`docs/architecture/target.md` 18.7).
- `EarthPlacement` and `EarthPlants` still read each other (`EarthPlants.Catalog`, `EarthPlacement.Catalogue`).
