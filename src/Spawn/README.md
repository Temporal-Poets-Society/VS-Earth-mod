# Spawn

Where players and creatures appear on Earth: a new world's start from the game's Player spawn and death tab, its first
morning at that place, vanilla's land animals by Earth's ranges, climates, habitats and territories, and water creatures by
their depth below their own water's surface. The game-free code (`SpawnSearch`, `SpawnTime`; the animals' in `src/Fauna/Core`)
is in `Core/`; the adapters beside it (`EarthSpawn`, `SpawnRangeGuards`, `AnimalLimits`, `GameAbundance`, `HerdNumbers`, `WaterSpawnDepth`)
read the world and hook the game. The design is in decisions 0023
(the Earth start), 0037 (varied random starts), 0085 (Start on the spawn tab), 0068 (the world's size by its scale,
which `SpawnSearch` also holds), 0031 and 0054 (vanilla animals' ranges), 0123 (their climate, habitat and number), 0125 (lands of few kinds, packs) and 0096
(water animals by depth) under
`docs/decisions/`; the first morning is EA-0141.

## What the player sees

- Earth · Start, below Starting climate: a random place at the starting climate (the default), a capital, or
  "Coordinates (last row)" with Start coordinates, the last row of the Earth tab (degrees, or what Google Maps shows or links).
- A random start is dry, gentle lowland no more than 60 blocks above sea level, whose real yearly mean lies in the
  starting climate's band: hot 28 to 32 °C, warm 19 to 23, temperate 6 to 14, cool -5 to 1, icy -15 to -10. It is never
  a desert: the steppe, the Sahel and the tundra can come, the Sahara, the Karakum and the Gobi cannot. Each broad
  region that has such land has the same chance, in both hemispheres, and not on a small island. The same seed gives
  the same place.
- A capital or coordinates give the nearest dry, gentle land there, at any height, also in a desert. Coordinates that
  cannot be read give a random start, and an admin who joins while the world is made is told why in chat.
- Where AstraTerra's sun follows Earth's meridians, the new world's first day starts at the game's start hour at the
  spawn, not at the calendar's meridian.
- Vanilla land animals do not spawn outside their range of about 1318 (no polar bears in the tropics, no goats in
  Antarctica) and, in worlds with real-altitude ecology, not above their limit in `fauna-vanilla.json` (the tree line
  for most, the snow line for alpine animals, none for goats).
- Inside its range an animal lives wherever the ground's own climate and the country suit it: moose in the forests of
  Latvia, wolves on the steppe, no lowland animal on a peak. The game's own limits on temperature, rain, height above the
  sea and forest no longer count for these animals; its light, time of day, season, ground and herd rules do.
- There are about as many animals as in the game's own temperate land, whatever lives there. Each kind has territories of
  512 blocks: the rare kinds live in all of theirs, the common ones in some, so the animals change as you walk.
- Where few kinds live, as in Africa, each comes in more herds, up to four times the game's, until the land has as many
  animals as middle Europe. Not in deserts or beyond the tree line, where little grows.
- Predators are counted apart, at most one for every five other animals of the place. Spotted hyenas come in packs of four to
  eight, fewer of them than the game's twos and threes.
- `/earth where` and `/earth fauna` name the kinds of the ground you stand on, and those it also suits that live in other
  territories near by.
- Fish and other water creatures live in lakes and rivers above sea level, at the depth below their water's surface
  that vanilla gives them below the sea's. Reef fish keep vanilla's test. Freshwater fish keep to the river basins of their species.
- In very salty lakes, such as the Dead Sea, neither sea fish nor sea plants live (`SaltLakeLife`, decision 0150; new worlds).

## How, step by step

1. **The choice** (`EarthSpawn.Choose`, from `EarthMapSystem.FinishNewWorld`, once in a new world at WorldReady):
   `WorldOptions.Spawn` gives the start. Coordinates are read by `Coordinates.TryParse` (latitude held within
   85°); a capital comes from `WorldOptions.Capitals`.
2. **A random place** (`SpawnSearch.FindClimatePlace`): `SpawnCells`, made once per terrain model, holds the half-degree
   land cells (less than half ocean, at most 2000 m high, enough water) by climate band and broad region
   (`SpawnSearch.StartRegion`); a hemisphere where no half-degree cell passes is searched again at 0.1°. A region is
   drawn with equal chance, then a cell weighted by its area (`SpawnCells.TryDraw`). Only drawn cells get the terrain check
   (`SpawnSearch.RandomSpawnable`); a failing cell or region is put aside and another drawn. Up to 48 jittered points
   in the cell are tried at the band's temperature, with enough water, in the same region; else the cell's centre.
   Enough water (`SpawnSearch.EnoughWater`) is an aridity index, the year's precipitation over what the warmth there can
   evaporate, of at least 0.2 (`SpawnSearch.DriestStart`). The draws come from
   `SpawnRandom`, a SplitMix64 stream seeded by the world's seed. With no cell at all, the climate's anchor
   (`EarthSpawn.SpawnAnchors`: the Upper Rhine, Andalusia, the Sahel, the White Sea coast, the Taymyr lowland).
3. **Dry land** (`SpawnSearch.FindDryLand`): rings outward from the place in 32-block steps up to earth.json's
   `SpawnSearchRadius` (3000 blocks), to the first `SpawnSearch.Spawnable` column: on the map 64 blocks from its edges,
   dry, ice-free, at or above sea level and at most the height limit above it (60 blocks for a random start), within 3
   blocks of the height 12 blocks out on each side, with no water there. `RandomSpawnable` also refuses the islands
   layer's small islands and needs land at 3 of 8 points 128 blocks out and 1 of 8 at 256. With none, the start stays
   at the place.
4. **Saved** (`EarthSpawn.Choose`): `EarthParams.SpawnX`, `SpawnZ`, `SpawnLat`, `SpawnLon` and the save's
   `DefaultSpawn` (no height: the engine puts players on the surface). `EarthMapSystem.FinishNewWorld` then hands the
   spawn to Cylinder World (`CylinderCompat.SetSpawn`), so vanilla's story chain starts there.
5. **The first morning** (`EarthMapSystem.MorningAtSpawn`): where the sky follows the longitude, the calendar moves
   forward by `SpawnTime.MorningShift` (less than a day, never back) and `SpawnTime.LocalHour` checks the result.
6. **The animals' own limits are opened** (`AnimalLimits.Lift`, once `EarthWorldGen` is active, in worlds with ranges): the
   temperature, rain, height, forest and shrub limits on the spawn conditions of every `game` animal whose entry in
   `fauna-vanilla.json` has a climate and a habitat (`VanillaFaunaRanges.Decides`), on each side whose guard is bound. A
   limit that reads the weather of the day or season stays. First `GameAbundance.Measure` reads from the same conditions
   how many of each kind the game means there to be, and how many of all together in its temperate land: those are the
   shares and the budgets of the world's `AnimalTerritories`. The land animals of packs that have a range join them
   (`EarthFaunaSystem.LandAnimals`, decision 0124): they take part of the same budgets and add nothing. Their climate, height and
   forest limits are opened too; what forest they want is asked by `PackAnimalRange`. `AnimalLimits.Restore` puts the limits
   back when Earth goes inactive, at a new set-up and at the end. `HerdNumbers.Set` then changes two of the game's numbers:
   four times the herds tried on new land for the animals that are not predators (`AnimalTerritories.MostHerds`), fewer for
   a kind that alone outnumbers all of the game's temperate land (hyenas, wolves: as many in all, in more territories), and the
   herd of an animal with a `pack` in `fauna-vanilla.json`, with as many fewer tries. `HerdNumbers.Restore` puts them back.
7. **How many herds come** (`SpawnRangeGuards.WorldgenHerdGuard` on GenCreatures.TrySpawnGroupAt, bound by PatchVanilla): before the
   game draws a herd, `AnimalTerritories.HerdComes` lets go the tries the place has no room for: three of four where
   enough kinds live, none where the land is far from full. Without this patch the game's number of tries stays.
8. **Where an animal lives** (`SpawnRangeGuards.WorldgenSpawnRangeGuard` on vanilla's GenCreatures.CanSpawnAtPosition,
   `SpawnRangeGuards.RuntimeSpawnRangeGuard` on the server's `CanSpawnAt_offthread`, bound by PatchVanilla): both ask
   `SpawnRangeGuards.MayLive`. It takes the climate at the spawn's own height (`AnimalPlaces.At`) and asks the range
   and the climate (`AnimalTerritories.InItsCountry`); then the trees that stand there (`ForestLimits.Standing`) and the
   region's shrubs (`SpawnRangeGuards.AddTrees`), the habitat and the territory (`AnimalTerritories.Lives`, in `src/Fauna/Core`).
   The spawner never waits: where the open land isn't worked out yet (`ForestLimits.Ready`) it tries elsewhere. An animal
   without a climate (chickens, butterflies) is asked for its range and `minWarmMonth` only (`SpawnRangeGuards.InsideItsRange`), a freshwater fish for its basin (`RiverFish`, whose temperatures `AnimalLimits.OpenFish` opens).
9. **Water depth** (`WaterSpawnDepth.Widen`, once `EarthWorldGen` is active): each type whose spawn blocks are all
   liquids gets its height band widened to the whole world (0 to 2) on each side whose postfix is bound.
   `WaterSpawnDepth.WorldgenPostfix` and `WaterSpawnDepth.RuntimePostfix` then find the water's surface above the
   place and test vanilla's band below it (`WaterDepthBand.Allows`, in `src/Seas/Core`). `WaterSpawnDepth.Restore` puts the
   bands back when Earth goes inactive; `WaterSpawnDepth.Report` logs the counts at the end of the session.
10. **Reports**: `/earth where` and `/earth fauna` ask the same questions as the guards (`SpawnRangeGuards.Describe`).

## Why

The random start checks terrain only on the cells it draws, and remembers each cell's answer, so a start takes seconds
on full GLO-90 and the same seed draws the same place however many cells were checked before (decisions 0037, 0051).
Equal chance per region keeps large continental interiors from taking most starts. By temperature alone the Gobi is
temperate, and a limit on rain alone would refuse the tundra, so a start needs water for its warmth; 0.2 is the usual
limit between arid and semi-arid land, and below it Earth's ground is sand and gravel, not soil. `SpawnRandom` is its
own stream so that no runtime's random generator moves a seeded start. Vanilla's water band is a height above sea level, which left
every lake and river above the sea without fish; measured from the water's own surface it is vanilla's test at sea
level (decision 0096).

The game's animal limits describe its own made-up climate, not the animals: moose only below -4 °C, wolves only in dense
forest, temperatures read near sea level and heights as shares of the world's height. Behind Earth's ranges they left 1.3
kinds per place where 6.1 belong, and none on a third of the ice-free land (decision 0123 has the numbers after). They are opened on the conditions
objects because the game tests them inside larger methods, one of them inline. The spawner holds chunk locks while it asks,
so the answer comes from loaded data alone. The clock moves only forward because a move back made the world's elapsed time negative.

## Data and sources

- `data/spawn-regions-1.tsv`: the broad regions `SpawnSearch.StartRegion` names, as ordered rows with half-open
  latitude and longitude bounds (from inclusive, to exclusive, an empty bound tests nothing); the first row that holds
  wins, and the last row, without bounds, is the default.
- `data/spawn-anchors-1.tsv`: each climate's anchor (`EarthSpawn.SpawnAnchors`), one row per climate.
- Both are compiled into `EarthMap.dll` as resources (`EarthMap.<file>`) and read once, when their class is first
  used; a missing or malformed file stops the mod with its line number, with no fallback. A changed table gets a new
  file name.
- The climate bands and scales are in code (`SpawnSearch.ClimateBands`); the capitals and the tab's labels are
  `WorldOptions.Capitals` and `assets/game/lang/worldconfig-en.json`.
- `assets/earth/config/fauna-vanilla.json`: vanilla animals' ranges, climates, habitats and `minWarmMonth`, loaded by
  `WorldGenRules` (`src/Fauna/README.md` says how it is made).
- The hyena's `pack` in that file: clans are of 8 to 80, which go about in parts (https://www.hyaenidae.org, spotted hyena,
  social behavior); four to eight is what still reads as a pack in the game.
- The installed game's spawn conditions: how many of each animal, read at every start (`GameAbundance`), so a game update or
  another mod's change to these animals counts.
- The search reads the terrain model's climate (`TerrainModel.ClimateAt`), the aridity index
  (`EarthData.ClimateSample.Aridity`), land data, islands layer and columns.
- `SpawnSearch` also holds the Earth tab's size values (`SpawnSearch.SizeFor`: scales 1:5 to 1:1000, 1:100 by
  default, a seam margin of 16,384 blocks at each side).

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.SpawnLat`, `SpawnLon`, `SpawnX`, `SpawnZ` (21-24) | the spawn, chosen once at creation and never again |
| `EarthParams.VanillaFaunaRanges` (78) | 0 none; 3 (`VanillaFaunaRanges.Version`) for Animals "As around 1318" |
| `EarthParams.RegionalFauna` (41) | with `CreationOptionsVersion` above 0, off means no range or altitude limit |

Water depth and the animals' climates, habitats and territories have no rules version: animals are not terrain, so every
Earth world gets them, in new chunks and in later spawning (decisions 0096, 0002).

## Tests and probes

- `tests/EarthMapTests` (`CheckSpawnSearch`): sizes and scales, coordinates, a place for each climate band and seed,
  the same place again, dry land near given places.
- `tests/SpawnDistributionTests`: where random starts fall by region and hemisphere; `DesertChecks.cs`: places with and
  without enough water, the anchors, and that no random start of 1000 seeds in each climate is a desert.
- `tests/EarthWorldOptionsTests` (`SpawnTimeChecks.cs`, `CoordinateChecks.cs`): the clock's move at Riga, Tokyo and
  Santiago, forward only; the coordinate formats. The climate ruler measures `SpawnTime` too.
- `tests/RegionalFaunaTests`: `WaterDepthBand` against vanilla's test at sea level, and in lakes above it; `VanillaAnimals.cs`:
  where vanilla's animals live, the equal parts and the territories.
- `tests/PatchVanillaTests` (`AnimalLimitsChecks.cs`): the game's own spawn tests with the guards bound, on the real climate and
  ranges: before, with the limits open, and after. `tests/CompositionTests` (`VegetationLifecycleChecks.cs`): the limits come
  back when Earth ends or is set up anew.

## Limits and what comes next

- A river's green belt does not count as water for a random start: the Nile's banks are refused with the desert around
  them. A start just above the limit can have desert in sight.
- A region with little land that passes still gets its equal share: for the warm climate, western Europe and the
  Mediterranean is one half-degree cell in Tunisia.
- Not covered by the animals' ranges and territories: pack animals of the water and the shore or without a range, fish of the sea,
  butterflies, the chickens' "everywhere" choice, and animals of other mods. There is no world setting for how
  many animals there are yet; `AnimalTerritories.Abundance` is the number it would scale.
- Where few kinds suit a place there can still be fewer animals than in the game's temperate land: in deserts and beyond the
  tree line a kind gets no more than the game gives it, elsewhere at most four times that (the Amazon, Madagascar).
- Only new land gets more herds. Later spawning keeps the game's number of each kind near a player, so a land hunted empty fills
  up more slowly than it was.
- Predators count only land animals as prey, so a polar bear's seals don't feed it.
- The start uses the creation seed, not game 1.23's changed world generation seed; the creature hooks bind on 1.23's
  pre-release, but what they mean there is not checked (target.md 18.7).
