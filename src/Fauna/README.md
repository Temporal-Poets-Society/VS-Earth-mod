# Fauna

Where animals may spawn naturally: supported provider species by their documented ranges and habitat, and vanilla land
animals by the ranges, climates, habitats and altitude limits in `fauna-vanilla.json`. `Core/` holds the game-free catalogues,
range rasters, habitat tests, vanilla animals' territories and local-climate reader. `EarthFauna.cs` is the provider adapter;
`src/Spawn/SpawnRangeGuards.cs` asks for vanilla's animals. Decisions 0031 and 0054 set the altitude, natural and 1318 ranges,
0123 vanilla animals' climate, habitat and number, 0124 the ranges of `src/Ranges` that land animals live by as around 1318;
0047 supplies the animals still alive in 1318, and 0002 the saved-rule boundary.

## What the player sees

- With regional fauna on, a supported animal spawns naturally only where its range, water habitat, elevation and depth fit.
  Existing animals, breeding, traders, drops and the provider's other spawn conditions are unchanged.
- Worlds placed as around 1318 have wild animals where they would live without people: what people took is theirs again, what
  they never reached or the climate took is not. Domestic animals can be feral where people kept them; an extinct taxon that still lived in 1318 does not require the extinct-animals option.
- The optional range profiles are `natural` (PHYLACINE present-natural), `current` (its current raster where present) and
  `1318`. Unrelated mods keep their own spawning.
- As around 1318 a pack's land animals share the land with vanilla's: an installed pack brings more kinds, not more animals.
  Frogs, geckos and other small species marked `apart` take no room from them: each genus shares the land only with itself.
- A generic carcass can appear wherever any enabled species in its group can appear. Unknown or ambiguous entities from a
  controlled provider do not spawn naturally; held taxa are refused before a site lookup.
- **Flocks**' birds only spawn as around 1318, in their ranges: no flocks pass over or fly in to land. Its geese, mallards and herons
  come in spring and are gone after autumn, turned round south of the equator; its other birds stay all year. With Animals: Vanilla the mod is as it is alone.
- Vanilla land animals also have range checks, and real-altitude worlds apply each entry's warmest-month limit at the
  animal's actual height. The chickens-everywhere choice trades their range limit for a source of feathers.
- Inside its range a vanilla land animal (chickens and butterflies apart) lives where the climate on the ground and the
  country suit it, open land, the forest's edge or forest, and in its own territories of 512 blocks. More kinds in a land
  mean more variety, not more animals (`src/Spawn/README.md`).
- A freshwater fish swims in the river basins its species is native to: pike and perch in Europe, piranhas and arapaima in the Amazon, no alligator gar in
  Africa. Where none of the game's fish is at home (Australia, southern Africa, Chile, inner Asia) the game's nearest to the local fish stands in for them.
- `/earth fauna` explains the active profile, local candidates, ground climate, eligibility counters and the vanilla animals
  of the ground; `/earth where` lists those too.

## How, step by step

1. **Early wiring** (`EarthMapSystem.Start`, mod system order 0.05): the host calls `EarthFaunaSystem.Wire` before the other
   adapters, with the side's root and `PatchVanilla.FaunaBinder`. Wiring only stores them. The root is read later, after its
   params and model exist.
2. **Provider asset repair** (`EarthFaunaSystem.AssetsLoaded`): `EarthFaunaSystem.RepairFelinae` checks the open save before
   Earth resolves its params. Only Felinae 0.2.14 in a regional-fauna Earth world gets the guarded in-memory idle-sound
   repair. The provider id, version, asset path, entity keys and ranges are named in `EarthFaunaSystem.FelinaeRepair`.
   In the same place `FlocksOnlySpawn.Apply` writes into each of Flocks' species files, in memory, that the bird has no passing
   and no landing flocks (`FlocksOnlySpawn.NoFlocks`), and counts the seasons of goose, mallard and heron from spring
   (`FlocksOnlySpawn.SeasonFromSpring`): the mod means them so but reads them on the game's year, which begins on 1 January, so its
   birds came and went 2.6 months early. Only the numbers of 0.22.1 to 0.22.3 are moved; with others the log says so.
   It runs after the game's JSON patches (order 0.05) and
   before Flocks reads the files (0.1). Not a JSON patch: the game lets a patch ask for one world setting, and the Animals choice
   alone doesn't say Earth, since the New world screen writes the Earth tab's defaults into every world.
3. **WorldReady** (`EarthFaunaSystem.StartServerSide`, order 0.060001): registers `EarthFaunaSystem.Initialize`.
   `EarthFaunaSystem.InitializeOrDisable` checks the saved choices and installed providers, loads the catalogue, resolves
   entity codes and marks taxa still alive in 1318 through `PlacementCatalogue.ReadAliveIn1318`.
4. **Publish, then bind** (`EarthFaunaSystem.InitializeOrDisable`): one complete immutable state is published before the
   host-made fauna table is applied. A failed bind deactivates regional fauna and leaves provider spawning alone. No table
   is constructed or applied by `EarthFaunaSystem.Wire` itself.
5. **Classify a candidate** (`RegionalFaunaCatalog.SiteAt`, on each worldgen or runtime candidate): reads only
   `IFinalColumns` for geometry and columns, classifies land, sea, fresh or saline water and depth, and probes nearby
   columns when a rule needs a coast. A `waterside` animal (a pond frog, a mangrove monitor) finds its place on land, in fresh
   water and in the sea at its shore (`RegionalFaunaCatalog.InHabitat`); the pack's own block list says in which of them it
   stands. `RegionalFaunaCatalog.Allows` then checks the selected profile, region, raster,
   boxes, water and limits. `EarthFaunaSystem.CachedSite` caches by epoch, position and coast mode on each thread.
6. **Use ground climate** (`RegionalFaunaClimate.At`): takes `ILocalClimate`, converts the position to geographic
   coordinates, calls `ILocalClimate.ClimateAt` and `ILocalClimate.RiparianRain`, then clamps rain and, unless temperature
   extension is on, temperature. `TerrainModel` implements that interface explicitly, so its public climate members do not
   become virtual.
7. **World generation** (`EarthFaunaSystem.WorldgenPrefix`, in vanilla's creature pass): vetoes an ineligible candidate and
   lets the game try another place. `EarthFaunaSystem.WorldgenClimatePrefix` replaces the reference-height rain and
   temperature with the local sample; `EarthFaunaSystem.WorldgenPostfix` counts accepted eligibility checks, not completed
   herds.
8. **Runtime spawning** (`EarthFaunaSystem.RuntimePrefix`, `EarthFaunaSystem.RuntimePostfix`): checks both the candidate and
   the position vanilla returns. `EarthFaunaSystem.RuntimeFinalizer` restores nested climate scope. Inside a mapped spawn,
   `EarthFaunaSystem.RuntimeClimatePrefix` supplies the same ground climate and preserves provider-requested seasonal
   callbacks.
9. **Vanilla ranges** (`WorldGenRules.Load`, during world-generation set-up): loads `VanillaFaunaRanges` when ranges or local
   alpine ecology need it. `SpawnRangeGuards.WorldgenSpawnRangeGuard` and
   `SpawnRangeGuards.RuntimeSpawnRangeGuard` ask for a place, described by an `AnimalPlace` (region, climate at the ground,
   standing trees, shrubs): `VanillaFaunaRanges.Suits` is its range, climate, warmest month and habitat
   (`AnimalPlace.Offers`). As around 1318 the range and the climate are the species' own in
   `ranges.bin` (`SpeciesRange.Suits`), a share from 0 to 1.
10. **Vanilla territories** (`AnimalTerritories.Lives`): the kinds that suit a place share a budget of 1, the game's own
    number of animals in temperate land; predators have one of their own. `AnimalTerritories.EqualPart` gives every kind the
    same part: one that asks for less gets all it asks for, and the rest goes to the others. A kind settles its part divided
    by its share of its territories, chosen by a hash of the world's seed, the kind and the square; every kind's squares
    start elsewhere. Nothing is stored. Each kind answers as an `IAnimalRange`: `VanillaFaunaRanges.RangeOf` for the game's,
    `PackAnimalRange` for a pack's. Where a place suits a kind only in part, it asks for that part of its share.
    Predators are then held to one for every five of the place's other animals (`AnimalTerritories.PreyPerPredator`): the same
    equal part, counted in the animals that come (`AnimalTerritories.MostPredators`); and where those are few, more herds of them come with new land
    (`AnimalTerritories.HerdComes`, decision 0125).
11. **Pack animals in the territories** (`EarthFaunaSystem.InTerritories`, told by `AnimalLimits`): for the packs' land animals
    with a range `EarthFaunaSystem` then checks only that they stand on land within their height; range, climate, forest and
    number are the territories'. A species marked `apart` has a budget of its own (`AnimalTerritories.Kind`): alone in a place
    a kind settles it all, and where several live each settles an equal part. Animals of the water and the shore, generic carcasses and the other profiles keep steps 5-8.

12. **River fish** (`RiverFish.Lives`, asked by `SpawnRangeGuards`): the place's basin on a quarter-degree grid says which of the game's freshwater fish live
    there. No climate is asked, and the game's own temperatures for these fish are opened (`AnimalLimits.OpenFish`): some want water warmer than nearly any on Earth. Depth, light and number stay the game's.

## Why

Range gating stays out of generic entity creation: it must reject a position, not a whole herd after vanilla has assembled
it. Provider state is complete before publication and immutable afterwards; only counters and thread-local scopes change.
The per-thread site cache distinguishes land from coast lookups, so request order cannot change an answer.

The V seams keep Core independent of the concrete terrain model. `RegionalFaunaCatalog.SiteAt` uses `IFinalColumns`;
`RegionalFaunaClimate.At` uses the two-member `ILocalClimate`, which also inherits those final-column reads. The adapter
gets its root and binder from the host rather than finding `EarthMapSystem` or constructing patch tables. These boundaries,
and the separate Felinae constants rather than a one-row data file, are specified in `docs/architecture/target.md` 20.2,
20.5 and 20.8.

Vanilla animals' climates are measured over their ranges, not typed in: the limits can then never empty a range, and they
only take off what the 96 km cells hold by mistake, such as summits over a lowland animal's land. The territories let
an animal be common where it lives and absent in the next valley; thinning every herd everywhere would have left all kinds
everywhere and each of them rare.

## Data and sources

- `assets/earth/config/fauna-species.json`: providers (one per entity domain; `mod` names the collection that brings several),
  their versions, entity tokens, ranges, habitats, quarantine and profile data;
  version 4. `tools/build-fauna-catalog.py` builds it from the reviewed taxon inputs; `tools/build-fauna-packs.py` adds the packs of
  `tools/fauna-packs.json` (reptiles, frogs, birds, and the animals of Flocks and Feverstone Wilds), which carry no raster. PHYLACINE 1.2.1 supplies living-mammal
  rasters; other taxa use the cited regional, fossil or historical evidence.
- `tools/animals.json`: which animal of the game and of each mod is which species; the tools write it into both catalogues as
  `species`, by which `RegionalFaunaCatalog.Rule.RangeKey` and `VanillaFaunaRanges.RangeKeyOf` find the species' one map. In the
  territories two mods' animals of one species stay two kinds (`RegionalFaunaCatalog.Rule.KindKey`).
- `tools/fauna-1318.json`: the land wild animals never reached or the climate took (`lost1318...`, names from before decision
  0054 changed) and the domestic ranges around 1318, with evidence. The reconciliation notes were
  removed from the tree in 0d0dbd0e; Git history keeps them.
- `assets/earth/config/fauna-vanilla.json`: vanilla ranges, 1318 additions and losses, climates, habitats and warmest-month
  limits; built by `tools/build-vanilla-fauna.py`, file version 4. The tool holds each species' habitat with its reason.
- `tools/fauna-climate.json`: how much of each 1318 range lies in every half degree of yearly mean temperature and every 5 of
  the game's 255 of rain, on the ground, from Earth's own climate on a 0.1° grid. `tests/RegionalFaunaTests` with
  `--vanilla-climate` measures it; the tool trims the ends (1 % at each, 30 % at the warm end of mountain animals, whose
  cells take in the plains at the mountains' foot; stock gone wild, whose ranges are whole countries, keeps out of hyper-arid
  land and of land with a yearly mean below -8 °C). After a new animal or a changed range: build, measure, build again.
- `assets/earth/config/freshwater-fish.json`: the basins of the game's 33 freshwater fish, made by `tools/fish/build.py` from Tedesco et al. 2017 (CC0), native fish only. The tool
  holds which real species each game fish is, which local fish it stands in for, and the few corrections, each with its reason.
- `assets/earth/config/treeregions.json`: the shared WGSRPD level-3 region index through `BotanicalRegions.Shared`.
- `assets/earth/config/placement.json`: the taxa marked alive in 1318, not a second fauna catalogue.
- `earthdata/climate.bin` and the model's river and terrain layers: the local climate, elevation, water class and depth.
  Source and licence notes are in `assets/earth/config/fauna-attribution.txt` and `earthdata/ATTRIBUTION.txt`.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.RegionalFauna` (41) | False leaves provider and vanilla range integration off; true enables it subject to data and hooks. |
| `EarthParams.FaunaRulesVersion` (42) | Current catalogue rules are 4. Another saved value logs a warning and the current rules govern future natural spawns only. |
| `EarthParams.VanillaFaunaRanges` (78) | 0 loads no vanilla range gate; 1 or later loads file version 4 and applies range, climate, habitat, territories and any altitude limits. |
| `EarthParams.PlacementRules` (91) | 1 or later (plants as around 1318) selects `1318` for animals too, for the worlds saved before they had a choice of their own; `current`, where deliberate, stays. |
| `EarthParams.FaunaRangeProfile` (88) | `natural`, `current` or `1318` (the Earth tab's Animals, EA-0381; it also admits taxa alive in 1318, and vanilla's animals take their 1318 ranges); an unknown value falls back to `natural` with a catalogue warning. |
| `EarthParams.IncludeExtinctAnimals` (43) | False refuses extinct taxa except those alive in 1318; true admits enabled extinct rules. Existing entities are unaffected. |
| `EarthParams.ChickensByRange` (99) | True keeps chickens to their range; false uses the everywhere-but-excluded-regions entry. |
| `EarthParams.LocalAlpineEcology` (75) | True applies vanilla entries' warmest-month limits at real elevation; false leaves those limits out. |
| `EarthParams.ExtendTemperature` (26) | True keeps the local temperature unclamped; false clamps it to -20..40 °C for provider climate tests. |

## Tests and probes

- `tests/RegionalFaunaTests`: data and provider inventory, unique token mapping, profiles, extinct and held rules, generic
  carcasses, real-terrain habitat and range feasibility, vanilla 1318 ranges, and vanilla animals' climates, habitats, shares and
  territories (`VanillaAnimals.cs`).
- `tests/CompositionTests/WireChecks.cs`: early wiring, late root reads, one table application, complete state publication,
  bind failure and disposal. `tests/CompositionTests/VegetationLifecycleChecks.cs` covers concurrent registrar changes.
- `tests/RequiredModsTests` (`FlocksChecks.cs`): Flocks' species files, as a text with its fields and values, before and after.
- `tests/PatchVanillaTests`: the natural-spawn hook shapes and runtime climate adapter. `tests/SelfTestProbe/SelfTest.cs`
  includes the detached patched-helper probe through `EarthFaunaSystem.VerifyRuntimeClimateAdapter`.
- `RiverFishChecks.cs` in `tests/RegionalFaunaTests` (named rivers), `AnimalLimitsChecks.cs` in `tests/PatchVanillaTests` (the game's own spawn tests) and
  `tests/DataReadersTests` (every freshwater fish of the installed game has its basins).
- **The vegetation ruler** (`tools/Invoke-Ruler.ps1 -Level Vegetation`, `tests/Ruler/Vegetation.cs`): every PHYLACINE mask
  cell centre and sampled boundaries, named constants and the extracted tables. It is not a full spawn replay.
- `tests/EarthWorldOptionsTests`: saved fauna choices and upgrades. Level B records spawn decisions but does not fully replay
  the runtime animal population.

## Limits

- This is not a complete animal catalogue or population model. Climate, forest, collision, light, altitude, population and
  depletion rules from the game and providers still run; eligibility counts are not observed animals.
- Vanilla's horses and dromedaries have no raster: 1318 regions and boxes where people kept them, from general knowledge.
- Range gaps, coarse fossil boxes and held taxa remain. The steppe's sparse animal life needs investigation in EA-0304;
  habitat selection beyond the current range and water rules is part of EA-0054.
- Reviewed provider updates still need an in-game spawn check in EA-0156. Game 1.23's new animals and changed asset layout
  need mapping and provider validation in EA-0205.
- Flocks' seasons at 50° N: geese from 30 March to 30 October, mallards from 20 March to 6 December, herons from 20 March to the end of
  December (the mod's season can't run past 1 January). Within about 10 degrees of the equator they never leave. Were the mod to
  correct its reading of the year and keep its numbers, they would come 2.6 months late: look here at each new version.
- When its season ends a group flies off and is removed 360 blocks from every player, after about 20 to 55 seconds. Only birds within 128
  blocks of a player do so; others wait, saved with their chunk, until a player comes, and stay if it is their season again by then.
- A flock of Flocks disturbed too often still flies off for good. Its admin commands `/flocks send` and `/flocks arrive` still bring flocks,
  and its handbook still tells of migration. Not seen in game.
- The Felinae repair is deliberately exact-version and temporary. Biomes can impose a second, conflicting geographic veto.
