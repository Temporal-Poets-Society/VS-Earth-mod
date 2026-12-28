# Earth 2.3.0 — Vintage Story 1.23

> **Source for game 1.23, in development - not a release.** This branch holds the code of 2.3.0-rc.5 for the game's 1.23
> pre-release. It changes, and there is no download for it yet. For game 1.22 use the released version: the `main` branch
> and the [releases](https://github.com/Temporal-Poets-Society/VS-Earth-mod/releases). Don't open a world you care about with a build of this branch.
>
> The road file, the ore map and two small road test files are not published yet. A build of this branch makes new worlds
> without the roads of 1318 and with the game's own ores, and the tests that read those files fail.

**2.3.0-rc.5 (24 December 2026) is a test version for game 1.23.0-pre.4; the released version is 2.2.0, for game 1.22.** Earth 2.0 is one mod and makes new worlds. Worlds from older Earth versions (0.x, 1.x
and the 2.0.0 release candidates) are not supported: start a new world. From 2.0.0 on, saves are kept working. 2.2.0
gave new worlds lakes and rivers on GLO-90's own grid, rivers that end at the sea, streams at 1:25 and 1:10,
River width and small streams to choose, lakes at their real depths and the lakes of 1318 (Texcoco, the Aral
at its 14th-century low, the Salton Sea dry), soil from the real soil map (realistic tiers by default), the game's
rock layers and ores below the real ground and a finer map for regional rock, brings fish to lakes and rivers above
sea level in every world, takes ground columns and Earth's ore maps off the world screen, and stops a new world that
can't have a data file it needs instead of making it without. Every version's changes are in
[CHANGELOG.md](CHANGELOG.md).

Earth generates the real Earth in new worlds of its play styles: land and sea floor from real elevation (Copernicus
GLO-90 on land), real rivers, lakes and coasts as they were around 1318, the Greenland and Antarctic ice sheets, the
real climate and Earth's own weather, soil from the real soil map, real rocks and ores to choose (the
game's own by default), and trees, plants and animals where they lived around 1318. The world wraps east–west on
Cylinder World's ring (the seam runs through the Bering Strait, the poles are its walls), at a scale from 1:200 to 1:5.

- **Download:** [Mod DB](https://mods.vintagestory.at/earth) or
  [GitHub releases](https://github.com/Temporal-Poets-Society/VS-Earth-mod/releases) (`earth-<version>.zip`).
- **More detail:** the [wiki](https://github.com/Temporal-Poets-Society/VS-Earth-mod/wiki).

## Requirements

- **Game:** Vintage Story 1.23.0-pre.5 or newer. Earth 2.2 is for game 1.22.
- **Required mods**, on the server and every client:
  - **Cylinder World 1.2.0** or newer (`cylinderworld`; the first for game 1.23; its 1.2.0-rc.1 serves for this test version);
  - **Hydrology 0.7.0** or newer (`hydrology`, its river query version 3; the first for game 1.23; its 0.7.0-rc.1 serves for
    this test version).
- **Recommended:** Sea.
- **New worlds only:** worlds from Earth versions before 2.0.0 (0.x, 1.x, the release candidates) are not supported:
  start a new world. Earth refuses to open such a world and says why; the world is left as it was. Worlds made
  with 2.0.0 and later are kept working.
- **Memory:** a 1:10 server peaks at about 5.5 GB while it starts, then holds 4.5 to 4.8 GB; 1:5 peaks at about 7.2 GB.
- **Data:** the server (or a single-player game) downloads Earth's data from GitHub on its first start, once per
  computer; a game client downloads nothing. See [Data download](#data-download).

## Install and first start

1. **Install** `earth-<version>.zip`, Cylinder World and Hydrology on the server and on every client. Sea is
   recommended. The 1.0.x data-pack mods (Earth Terrain Data, Earth Water Data and the test builds' height, water-fix
   and ground packs) are no longer needed; if they are still installed, Earth copies its files from them instead of
   downloading them.
2. **Create a new world** with one of the Earth play styles: **Earth · 1:100** (the default, 433 152 × 200 192 blocks,
   384 high), 1:200, 1:50, 1:25 or 1:10 (4 040 704 × 2 003 968 blocks, 1024 high); 1:5 is a size on the Earth tab. The world height, mountains and
   rivers follow the size. Where you start and all other choices are on the tabs that begin with **Earth** (see
   [The settings of a new world](#the-settings-of-a-new-world)). Other play styles keep vanilla
   generation.
3. **The first start downloads Earth's data** (see below). A server that can't get the files a world needs stops and
   says which are missing, rather than generate a world with parts of its data missing.
4. Check `server-main.log` for Earth's lines: the data it loaded, the layout, the spawn and where each story location
   went.

A world's slowest map-model results are cached in `VintagestoryData/ModData/earth/cache`, so its later starts are faster
(`ModelCache` in the config).

## Commands

- `/earth`: latitude, longitude, the real elevation and climate where you stand.
- `/earth tp 27.99 86.93`: go to Everest (aboard a boat or ship, or with `water` at the end, you land on the nearest
  open water).
- `/earth map`: renders the whole Earth as this world generates it to `VintagestoryData/EarthMap/earth-<seed>.png`, with
  spawn and the story locations marked. (Cylinder World's `/cyl map` shows vanilla's ocean map, not the Earth.)
- `/earth story`: the story locations with their real coordinates.
- `/earth trees`, `/earth plants`, `/earth placement`, `/earth geology`, `/earth ores`, `/earth fauna`: explain the
  regional data where you stand (botanical region and candidates, rocks and resource eligibility, ore evidence, animal
  ranges).
- `/earth census [radius]`: counts the catalogue plants, other crops and berry bushes, fruit trees and animals generated
  in loaded chunks around you.
- `/earth boattest`: builds four 100-block test canals next to you (ramps, bare steps, a cascade, rapids) to try boats
  upstream and downstream.
- `/earth checkrivers`: walks every river of the world and writes where the water is broken (with map coordinates) to
  `VintagestoryData/EarthMap/`.
- `/earth date 15 jul` (or `/earth date 3 1`, an optional year at the end): jumps forward to that real date; `/earth date`
  alone shows the date. Each month has the world's `daysPerMonth` game days (9 by default), so a real date lands on the
  game day covering it (15 July → July game day 5, real days 15–18). Time only runs forward, through vanilla's
  `/time add`: a date that has passed this year means next year's, and the time of day is kept. Going back is left out,
  since crops, animals, food and weather keep last-update times that would then lie in the future. Needs the `time`
  privilege. The creative panel (WorldEdit's settings, `~` in creative) has the same as Month and Day dropdowns under
  the time slider.
- `/earthweather` (`/ew`): the month's climate and the weather here, including fog; `/ew forecast` the next 24 hours;
  `/ew storms` the nearest storms; `/earthweather hail` when hail next falls where you stand.
- `.earthelevation` (client): opens the GLO-90 download window with its progress.

## Data download

The first start of a server (or a single-player game) downloads Earth's data from GitHub once per computer into
`VintagestoryData/ModData/earth`, shared by every world and every later Earth version. A game client downloads nothing.

- About **300 MB** of data files from the release `ed-v1` of
  [earth-data](https://github.com/Temporal-Poets-Society/earth-data) into `ModData/earth/data`, before the first chunk,
  each checked against its size and SHA-256. This includes about 58 MB of monthly temperatures for worlds made with
  2.1.0 or later (or opted in).
- 30″ ground sets from the release `egts-v1` of
  [earth-ground](https://github.com/Temporal-Poets-Society/earth-ground) into `ModData/earth/ground`, before a new
  world's first chunk: the soil map (`global-soilgroup-30s.egts`, 21 MB) for worlds with Earth soil (the default), the
  rock map (`global-rock-30s-1.egts`, 45 MB) for worlds with regional rock, and about 170 MB of ground sets only for
  worlds with ground columns.
- The **GLO-90 land heights** from the release `egl-v1` of
  [earth-glo90](https://github.com/Temporal-Poets-Society/earth-glo90) into `ModData/earth/glo90`: all of it (8.6 GB) by
  default, starting when the world opens, with its progress in a window (`.earthelevation`); or, by the Earth tab's
  GLO-90 land heights option, all of it before a new single-player world starts (on its loading screen), each square as
  the world reaches it, or Copernicus's originals (about 71 GB, converted on the machine). Beside the heights a new world
  fetches the release's lake and river outlines, river flow and dam files (about 190 MB: `lakes-glo90-5.bin`,
  `rivers-outline-glo90-5.bin`, `rivers-flow-glo90-2.bin`, `dams-glo90-4.bin`), and a world at 1:25 or 1:10 the streams
  layer (`streams-glo90-1.bin`, 65 MB). Worlds made before 2.2.0 read the files they were made with:
  `lakes-glo90-4.bin`, `rivers-outline-glo90-4.bin`, `rivers-flow-glo90-1.bin` and `dams-glo90-3.bin` (before 2.1.1
  `lakes-glo90-2.bin`, with 2.1.1 and 2.1.2 `lakes-glo90-3.bin`).

**Without internet**, put the releases' files into those folders by hand, or set `DataRepo` in `earth.json` to a mirror
or a local folder. A GLO-90 square that can't be downloaded while the game runs leaves its chunks empty, with a chat
line; they are made at the next start, once the square is there.

## What gets generated

### Map and scale

- The map is equirectangular: x is longitude, z is latitude, both linear (exactly Cylinder World's own latitude layout,
  so the sun, day length and seasons match the real place). East–west distances are stretched toward the poles (2× at
  60°); north–south distances are true everywhere.
- Heights are mapped with logarithmic curves by default: lowlands and shallow seas are exaggerated (more relief; the
  Gulf of Riga is a real sea for boats), high mountains are compressed. The Mountain heights option chooses the curve;
  linear keeps proportions, and the 1:25 and 1:10 play styles use it.
- **Terrain:** vanilla's terrain pass is replaced by one that builds each column from the data plus detail noise scaled
  by the local relief. Caves, deposits, vegetation, structures and Cylinder World's seam and walls continue through
  their normal generation passes. Listed peaks get a narrow lift to their surveyed height (Summit height correction).
- **Bare rock:** steep slopes, moderately steep slopes above the tree line, and everything where even the warmest month
  is near freezing lose their soil.
- **Ice sheets:** Greenland and Antarctica get glacier ice from the bedrock up to the real ice surface.

### Coasts, islands and the sea

- **Sea:** salt water down to the real depth; the continental shelves are shallow.
- **Coasts** (1:100 and finer): the big land's coasts follow their GSHHG outlines (headlands, coves, fjords and spits at
  their true size, cliffs on rugged coasts and beaches on flat ones). Fjords stay at least 4 blocks wide.
- **Islands:** islands under 1000 km² come from their real outlines (GSHHG full resolution) at their true size, where
  they are at least `MinIslandBlocks` (4) blocks wide in this world. They rise from a beach to their real height, and
  the sea floor comes up to their shores. ETOPO's false islands on reef rims (the Great Bahama Bank's southern rim,
  Chagos, the Spratlys) are shallow reef.
- **Beaches:** land up to 3 m above the sea or a lake is flush with the water surface and covered with sand of the
  local rock, or gravel on cold coasts; OpenStreetMap's beaches set what a shore is made of.
- **As around 1318:** land reclaimed from the sea is not: without their dikes, the Dutch polders and the IJsselmeer are
  the Zuiderzee again. Canals dug after 1318 are land (the Kiel Canal, the North Sea Canal, the Karakum and others); the
  Suez and Panama canals are off unless chosen on the Earth tab. Every human work Earth undoes or keeps is listed, with its source, in
  [the ledger](docs/works-1318-ledger.md).

### Rivers and lakes

- **Rivers** come from HydroRIVERS and run along the river water of the GLO-90 water mask, smoothed into bends at scales
  finer than about 1:50. In new worlds made with 2.2.0 they sit on GLO-90's own grid and end at the sea. **River width**
  sets how wide they are drawn: at least as wide as boats need and as wide as the real river where that is wider. At
  1:50 and coarser a river is drawn from 100 m³/s, with one-block streams below that down to **Smallest stream**.
- **Streams at 1:25 and 1:10:** the streams from 1 m³/s up to the rivers' 20 m³/s, one block wide, in their real
  valleys, stepping down in single steps and small falls with a plunge pool, joining the rivers, lakes and the sea.
  Summer-dry streams are left out, frozen northern ones kept. `StreamsLayer` in `earth.json` turns them off.
- **Drops follow the real slope:** the water steps down one block at a time where the valley falls, each step with a
  ramp of flowing water below it. A reach is rapids only where the river has the power (valley fall × √discharge), so
  middle-sized rivers on gentle valleys run calm and large rivers in gorges keep their rapids; white water shows only at
  the drops. The **River rapids** option can turn rapids off.
- **Waterfalls:** Victoria, Niagara, Iguazu, Kaieteur, the Rhine Falls, Khone Phapheng, Murchison, Dettifoss, Gullfoss,
  Shoshone, Ruacana, Augrabies, Hukou and Kalandula drop their river at once, as a curtain of falling water, and the
  river below runs in a gorge until its valley comes down to it.
- **River ends:** a river that loses water in dry land (the Darling, the Rio Grande) narrows instead of stopping, and
  is one river where it grows again. Rivers without an outlet end in their terminal lake. Rivers arrive at the exact
  level of the lakes and seas they flow into, and tributaries at the level of the main river. In dry climates a green
  belt follows the river (the Nile valley has soil and grass, scattered acacias, and steppe at its edge, then the
  desert), and fresh lakes and ponds have one too; salt lakes and pans stay bare.
- **No modern dams:** reservoirs are left out and the river levels through them follow the natural slope (Three Gorges,
  Lake Nasser, Kariba, the Volga and Dnieper cascades); natural lakes that are only regulated by a dam (Mjøsa, Inari,
  Cayuga Lake) stay.
- **Lakes** stand at their real levels (Superior 180 m, Baikal 454 m, Titicaca 3 808 m, Geneva 368 m, the Dead Sea
  −427 m), each at its own level, and in new worlds at their real mean depth from HydroLAKES (Lake Geneva averages
  162 m); Baikal and the Great Lakes keep ETOPO's measured beds. The Caspian is a salt lake 27 m below sea level; the
  Dead Sea, Great Salt Lake, Aral, Urmia and Van are salt too. Dry depressions (Qattara, Death Valley) stay dry below sea
  level.
- **The lakes of 1318** (new worlds): lakes people drained or emptied after 1318 are back: Texcoco and the Valley of
  Mexico's other lakes at their old levels, Fucino, Copais, Karla, Amik, Hachirōgata, Antela, Hula and Ogura-ike, and
  the Fens' Whittlesey and Stretham meres. The Aral Sea stands at 29 m, its 14th-century low. The Salton Sea, filled in
  1905, is dry.
- **Fish** spawn by their depth below their own water's surface, so lakes and rivers above sea level have them, in
  every world. Freshwater fish also spawn in flowing river water and rapids.
- **Springs and ponds:** vanilla's cliff-face springs, mountain-side streams and surface ponds are set by the Mountain
  springs and streams and Surface ponds options; ponds in caves stay.

### Climate and seasons

- **Climate:** the climate map gets the real yearly mean temperature and a rainfall value from the real aridity
  (precipitation / potential evaporation), stored so that vanilla's own altitude rules give back the real values at
  the surface. Climates with dry summers (southern Italy, Greece, Spain, California, central Chile) are sparser and
  drier. Live temperatures go beyond vanilla's −20..40 °C where the real climate is that extreme (−50 °C on the
  Antarctic plateau).
- **Seasons:** each place's real seasons replace vanilla's swing by latitude, so continental, maritime and Gulf Stream
  climates come straight from the data. Worlds made with 2.1.0 or later read a monthly temperature layer: each month's
  mean (CHELSA 1981–2010), its day-night range on a day shaped by the sun, and warm and cold spells sized by the place's
  day-to-day spread (ERA5). At 47 GHCN stations the monthly means are off by 0.79 °C rms.
- **The climate as around 1318** (every world): temperatures are moved to 1300–1330 (the Last
  Millennium Reanalysis' level, the CMIP6 past1000 models' split over the months): about −0.5 °C over the globe,
  −1.1 °C at Paris, −1.4 °C at Moscow, −1.8 °C in the Arctic. World generation reads it too (snow, crops, vegetation,
  tree lines, forests).

### Rocks, soil and ores

- **Rocks:** the game's rock layers by default, placed below the real ground so a plateau has a lowland's layers and
  ores within reach; or regional rock from the 30″ rock map (GLiM and Macrostrat), also with ground columns. Clay, peat and salt follow the ground
  they form in. The prospecting pick reads Earth's rock blocks.
- **Soil** (new worlds, the default): the real soil map (SoilGrids' soil groups), from barren on the poorest soils to
  black earth on the steppes' Chernozems. Desert land has topsoil only where a river floods it, ground above the tree
  line is barren, and deserts keep their sand.
- **Ores:** the game's ore deposits, below the real ground, plus Earth's gems (beryl, corundum, garnet, spinel, topaz,
  tourmaline) and added ores, by the game's deposit rules; or, on regional rock, the real distribution of ores.

### Plants and animals

- **As around 1318** (the default): fruit trees, wild crops and berry bushes by their 1318 range and Earth's climate,
  regional trees and real animal ranges. Plants, animals and the seeds in loot vessels each have a choice of their own on
  the Earth tab.
- **Trees and shrubs** follow native botanical regions (WCVP, TDWG regions) as well as climate, with regional stand-ins
  where no installed tree is native, so no forest is left bare. The species mix follows the real forest type: boreal,
  hemiboreal, temperate broadleaf, Mediterranean, montane. Vanilla works alone; Earth supports all eight Floral Zones
  packs and Wildcraft Trees and Herbarium.
- **Forests** follow the real climate: vanilla's forest noise is scaled by a forest potential, so the Amazon and the
  taiga are wooded and the steppe, deserts and tundra are open.
- **Ground plants** from the Floral Zones packs grow only in their native ranges. Vanilla ground plants keep their
  climate rules.
- **Animals:** supported animals (vanilla's land animals and Fauna of the Stone Age) are checked against their range and
  local land, freshwater or coastal habitat, during generation and later natural spawning. As around 1318 each wild animal
  lives where it would without people (aurochs across Europe, lions in Greece), but not where it never came after the Ice
  Age or the climate drove it out (no leopards in Greece, no spotted hyenas outside Africa); domestic animals went feral
  where people kept them. `FaunaRangeProfile` in the config can instead pick PHYLACINE's present-natural ranges as they
  are, or present-day ranges. Extinct animals (mammoths, cave lions) are an option.

### Spawn, story locations and ruins

- **Spawn:** a random dry, gentle lowland at the chosen starting climate and never a desert, one of 36 capitals, or coordinates
  you give (see Where you start on the Earth tab). The same seed and settings give the same place.
- **Story locations:** Earth keeps vanilla's distances from spawn, anchors the chain at the new spawn and moves each
  location to suitable real land nearby, never closer than 75 % of vanilla's distance to spawn or its parent location:
  flat, dry, ice-free lowland for the surface ones (the site is flattened), dry land a few blocks above sea level for
  the underground Resonance Archive. Lower the world's "story structures distance scaling" for a tighter chain.
- **Ruins:** vanilla's surface ruins skip places where the Earth terrain is water, and underground structures are kept
  away from the beds of water bodies.

## Weather

Earth makes the weather of Earth worlds; vanilla's rain, clouds and winds follow it. It is a pure function of the
world's layout, the game time and a random number the game makes with each world, so the server and every client compute
the same weather without any being saved or sent, and a late joiner sees the same sky. Two worlds with the same seed have
the same land but their own weather. `Weather: false` in the config (or the Earth tab's Weather choice)
gives vanilla's weather back.

- **Rain** happens as often as it really does at that place in that month: Mumbai rains about 43 % of July and almost
  never in January, Rome's summer is dry, the Sahara hardly ever sees rain, London gets rain in every season. Fronts and
  rain areas hundreds of kilometres wide and showers a few hundred blocks wide drift with the steering winds; showers
  over land peak in the afternoon. In new worlds rain comes in showers of a few hours, and warm months' rain as a few
  downpours and much light rain, so rainy days come as often as at real stations. Snow where it is cold enough.
- **Clouds** follow Earth's cloud cover (clear desert skies, overcast at fronts and in the wet season); **fog and mist**
  come from Earth's weather (sea fog on the cold coasts, valley fog on clear calm nights after rain); low cloud decks lie
  over the cold seas off Peru and Namibia.
- **Winds:** the month's prevailing winds from the NCEP/NCAR reanalysis: trade winds, the monsoons, the westerlies and
  roaring forties, the winds off the ice sheets, with day-to-day drift and gusts on top. Trees, rain slant, cloud drift
  and wind sound follow them. **Sea** (0.4 and later) takes Earth's wind, so waves and ships follow the same weather.
- **Storms:** about 85 tropical cyclones and 1000 mid-latitude lows a year form where and when they do on the Earth and
  move along real tracks; their winds turn around the centre, strongest at the eyewall, with spiral rain bands.
  Thunderstorms follow Earth's storms, and hail (which hurts) falls from the strongest of them.
- **Scale:** fronts and storms move at their real speed over the map's real kilometres. The game's year is short
  (108 days), so a season has fewer fronts than a real one; `WeatherPace` trades that against how fast the weather at
  one place changes.

## The settings of a new world

Choose an **Earth** play style, then Customize. Four tabs begin with **Earth**: the world itself and where you start; nature; land and water; roads.
Every option, with its key for servers, is on the settings page.

- There is a play style per size: Earth · 1:200 (`earth-200`), 1:100 (`earth`), 1:50 (`earth-50`), 1:25 (`earth-25`) and 1:10 (`earth-10`). Each is
  Standard survival's preset plus its size. World height, mountains, river width and small streams fit the size unless you choose them yourself, so a size chosen
  by hand (1:5 has no play style) makes the same world as its play style.
- Worlds made with any other play style use vanilla generation with Earth installed, unless **Make an Earth world** is on. Existing Earth saves stay Earth
  worlds whatever their play style; existing vanilla saves stay vanilla, even if their style is changed to Earth.
- All Earth choices are fixed when the world is created (saved as `earth-params`), except the windmills' wind; later config edits do not change them.
- **Dedicated servers:** set `WorldConfig.PlayStyle` to one of the codes above and put options that differ from it under
  `WorldConfig.WorldConfiguration`. Keys of earlier versions still work (the settings page lists them).

## Server config: `VintagestoryData/ModConfig/earth.json`

Everything that shapes terrain is frozen into the savegame when the world is created (`earth-params`); settings marked
"at every start" are read again each time.

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | true | allow new worlds in the Earth play style to generate Earth; existing saved Earth worlds stay active |
| `DataRepo` | Earth's releases | where Earth downloads its data from: a mirror or a local folder |
| `ModelCache` | true | keep the slowest results of a world's map model (its river network above all: about 200 MB for a world at 1:10, at most 512 MB for all worlds) in `ModData/earth/cache` and read them back at later starts and after updates, only where this Earth lays rivers out the same way from the same data and world settings. The world is the same either way |
| `RegionalTrees` | true | native botanical regions for new worlds |
| `RegionalPlants` | true | native ranges for Floral Zones ground plants in worlds with regional trees; at every start |
| `RegionalGeology` | true | regional rocks and surface-resource eligibility for new worlds |
| `GeologyTransitionBlocks` | 96 | half-width of the rock-contact transition zone (0..512) |
| `RegionalFauna` | true | range checks for supported animals in new worlds |
| `FaunaRangeProfile` | natural | `natural` (ranges without human impact) or `current` (present-day ranges where known) |
| `IncludeExtinctAnimals` | false | fallback for worlds that don't save their own choice; existing animals remain |
| `Islands` / `MinIslandBlocks` | true / 4 | small islands from their outlines; islands narrower than this many blocks are left out (1..64) |
| `Coasts` / `CoastMinCellBlocks` | true / 32 | the big land's coasts from their outlines, where a 2′ grid cell is at least this many blocks wide (8..1000) |
| `Rivers` | true | carve the rivers |
| `RiverMinDischarge` | 100 | smallest navigable river (m³/s), full width and depth from here; raise it for fewer rivers |
| `RiverWidthScale` | 1.5 | multiplier on river widths |
| `Streams` / `StreamMinDischarge` | auto / 20 | `ends`: each river continues upstream as a stream narrowing to one block; `all`: every stream down to `StreamMinDischarge`; `none`; `auto`: `all` at 1:25 and finer, `ends` in coarser worlds |
| `StreamsLayer` | true | the 1:25 and 1:10 streams layer (`streams-glo90-1.bin`) |
| `RiverStraighten` | 0.5 | 0..1: cut off loops where a widened river would touch itself; 0 keeps every loop |
| `RiverSmoothWidths` | 2 | smooth out bends shorter than this many river widths; 0 keeps the real courses |
| `RiverRelief` | 1 | share of the land's relief the river surface follows; below 1 = deeper valleys and fewer steps |
| `SpawnSearchRadius` | 3000 | blocks to search for gentle dry land around the chosen start |
| `MoveStoryLocations` / `StorySearchRadius` | true / 3000 | move story locations onto suitable land |
| `TopMargin` | 0.0625 | share of the world height above Everest |
| `LandCurve` / `SeaCurve` | 200 / 20 | curve constants (m); smaller = more exaggeration near sea level, more compression higher up |
| `MaxSeaDepth` | 0.43 | deepest floor as a share of the sea level's height |
| `DetailScale` | 1 | strength of the detail noise |
| `GutterMargin` | 512 | open sea beyond Cylinder World's seam band on each side |
| `RealSeasons` | true | each place's real seasons (and, in worlds made with 2.1.0 or later, the monthly temperature layer); false = vanilla's seasons and day-night swing by latitude; at every start |
| `ExtendTemperatureRange` | true | live temperatures below −20 °C / above 40 °C where the real climate is |
| `Weather` | true | Earth's weather; false = vanilla weather (fallback for worlds that don't save their own choice) |
| `WeatherPace` | 1 | weather hours per game hour (0.25..8): 1 = real speeds; higher = more weather per season, faster changes |
| `RainFrequency` / `StormFrequency` | 1 / 1 | multiply how often it rains (0..3) / storms form (0..5, 0 = none) |
| `ExperimentalOreMaps` | false | experimental, for development: Earth's ore maps (deposits where the evidence is) in every new world instead of the game's deposits; said in the server log. Worlds made with them keep them |
| `ExperimentalGroundColumns` | false | experimental, for development: ground columns (soil, sediments in metres, sea-floor sediment; about 172 MB of ground data fetched once) in new worlds with regional rock; said in the server log |
| `RegionalOres` | true | only what `UpgradeExistingWorldOreRules` gives an existing world: its ore maps kept (true) or turned off (false) |
| `Ores` | (built in) | ore-map tuning (background and hotspot chance, frequency, size, depth, per-resource overrides); an example is [docs/regional-ores-config.json](docs/regional-ores-config.json); invalid values fall back to the defaults with an error in the log |
| `UpgradeExistingWorld…` | false | one-shot switches: the next Earth world started takes the named newer rules for chunks generated from then on, and the flag resets itself. Chunks already generated keep their terrain and may meet the new ones with a step. `…Seasons` gives a world made before 2.1.0 the monthly temperature layer; `…ClimateData` the newest climate fix; `…TreeRules`, `…GeologyRules`, `…OreRules`, `…FaunaRules` the matching `Regional…` setting. Others: `…Islands`, `…Coasts`, `…Canals`, `…RiverDeltas`, `…RiverWidths`, `…RiverChannels`, `…RiverEnds`, `…RiverFalls`, `…SeaDepth`, `…LakeShores`, `…GutterBridges` |
| `SelfTest` | off | automated in-game test (see [For modders](#for-modders)) |

## Compatibility

### Cylinder World (required)

- The Earth is placed on Cylinder World's ring with Cylinder World's latitudes, so the sun's height, day length, the
  seasons in both hemispheres and polar day and night are right.
- **Seam:** the Earth is cut along the straight meridian 169.25°W, so every meridian is a straight north–south line in
  the world. It runs through the Bering Strait between Big Diomede and Cape Dezhnev and through open Pacific to the Ross
  Sea; the only land it cuts is St. Lawrence Island and the Antarctic plateau. A strip of open sea (2 240 blocks by
  default) is inserted around the jump line, its floor the seam's real seabed carried across.
- **Antarctica across the seam:** south of 60°S, where the Earth is land or ice on both sides, the gutter carries it
  across instead of cutting a strait through it; the two sides of the jump line match block for block at the surface.
- Earth supplies Cylinder World's temperature and rainfall (geologic activity stays vanilla's) and turns off Cylinder
  World's own temperature extension. Spawn and the story locations are placed after Cylinder World moved them.
- **Without Cylinder World** Earth is not supported. A new world needs Cylinder World active with its planet layout:
  `"Enabled"`, `"PolarWalls"` and `"PolarClimate"` true in `ModConfig/cylinderworld.json` (the defaults), and a map wide
  and long enough that it keeps its seam and walls. Otherwise the log has an error saying what is missing, and the world
  keeps vanilla terrain (create a new one after fixing the config). An Earth world whose Cylinder World has been switched
  off loads with vanilla generation and an error in the log; its save is left unchanged.

### Hydrology (required)

Hydrology runs the water. Earth gives it its river flow, so water wheels in rivers turn faster on steeper, bigger rivers.

### Sea (recommended)

Sea (0.4 and later) takes Earth's wind as its wind provider, so waves and ships follow the same weather. Without Sea,
Earth still makes its own wind and weather.

### Content mods

Supported optional providers: the eight **Floral Zones** packs, **Wildcraft Trees** and **Herbarium** (regional trees
and ground plants), **Fauna of the Stone Age** packs and **Moschidae** (animal ranges), and the plants or animals of **Wildcraft: Fruits and
Nuts**, **De Artibus Rusticis**, **Biodiversity: Crops** and **Orchards**, **Wet Crops**, **More Animals**, **Updated
Hieronymus's reptiles collection**, **Flocks** (with Animals: As around 1318 its birds only spawn, without migrating flocks) and **Feverstone Wilds**. With vanilla rocks, **Hydrate or
Diedrate** keeps its own aquifers. Other installed mods still apply their own rules.

### Terrain Slabs

[Terrain Slabs](https://mods.vintagestory.at/terrainslabs) (with its required
[Place On Slabs](https://mods.vintagestory.at/show/mod/38090)) works on Earth worlds without any Earth code. It turns the
top block of exposed terrain edges into half slabs, so 1-block steps can be walked without jumping; Earth's heights and
slopes stay the same. Its "beach" step also puts a half slab into the first water cell along every shore, which makes
the rim of rivers, lakes and coasts half a block shallower. Earth's bog peat has no slab version and stays a full block.
It is an optional companion, not a dependency; removing it from a world needs its own revert command first. A
server-side test (Earth 0.15.6, Terrain Slabs 1.0.17, game 1.22.7) found no problems; client rendering and water
behaviour at the shore slabs are not checked yet.

### Day and night by longitude (AstraTerra)

The game has one clock for the whole world, best read as UTC; on its own the sun stands at the same hour everywhere.
Earth offers the longitude of every x to **AstraTerra** when an AstraTerra with `SetLongitudeProvider` is installed
(such as Astra Terra for Earth). With its `LongitudeAwareSun: true` (its default), AstraTerra's sun, daylight, local
moon, stars and clock follow the real meridians: noon in Lisbon comes about 3 game hours after noon in Moscow. For a UTC
or zone clock, set AstraTerra's `DisplayedClockTime` to `universal` or `zones`. The released AstraTerra 0.15.0 doesn't
have `SetLongitudeProvider`: Earth then logs that once and AstraTerra keeps its own longitude. Nothing is saved, so
worlds of any Earth version get it.

## Known limitations

- **Vintage Story 1.22 only.** Worlds from Earth versions before 2.0.0 are not supported.
- **Rivers:** the pools are still water, so there is no current except on the ramps; whether a boat gets up a ramp
  depends on the boat (try it with `/earth boattest`). River mouths meet the sea with fresh water next to salt water;
  deltas have only the branches HydroRIVERS lists.
- **Local time:** without an AstraTerra that takes Earth's longitude everyone sees sunrise at the same moment, and even
  with it, animal AI hours and NPC schedules follow the global clock.
- **Cylinder World's ice sheet:** from 85° Cylinder World builds a fixed plateau (70 blocks above sea). The real
  Antarctic plateau at 85°S maps higher, so it is planed down there, leaving a drop of up to about 110 blocks at the
  sheet's edge in a 384-high world.
- **Regional data is coarse:** plant ranges are whole botanical countries (a US state, a Chinese province); animal
  ranges are about 96 km cells.
- **Ores of Earth's ore maps** (experimental, off the world screen) are densest where national surveys are open (USA,
  Europe, Australia); elsewhere an authored best-guess layer of 480 well-known districts, a host-rock background and
  geological priors carry the supply.

## For modders

### Interfaces

- `EarthMapSystem.LongitudeAt(x)`: the longitude of every x, both sides; null when Earth isn't active.
- On an Earth world `api.ObjectCache["seacontracts:weather"]` holds Earth's wind and prevailing wind (m/s, toward, +X
  east, +Z south), storms (presence 0–1, their wind, `hurricane` for a tropical cyclone, `gale` for a low) and rain
  (vanilla's 0–1 cloud overlay and rainfall) as plain .NET delegates, at any place and game hour, the same on every
  side. Vanilla's wind lookups give the wind as a vector (X east, Z south, the length its strength).
- Cylinder World is read by reflection, so Earth doesn't compile against it, and Earth doesn't reference AstraTerra.

### Build

```
dotnet build EarthMap.csproj -c Release
```

This writes `release/earth-<version>.zip`, with the version from `modinfo.json`. An existing zip of that version stops
the build: bump the version, or pass `-p:OverwriteRelease=true` for an unpublished one.

### Tests

```
powershell -File tests/Run-All.ps1 -Quick -Out <folder>
```

`tests/Run-All.ps1` builds the mod once and runs every offline test project under `tests/`, with one log each and a
summary of pass, fail or skip. `-Quick` leaves out the slow ones, `-Only A,B` runs the named projects, `-Python` adds
the ore Python checks, and `-Out` sets where logs go. Some tests need things that are not in this repository: the
installed game (its DLLs; `VINTAGE_STORY` or the default install folder), Earth's raw source data (`EARTH_RAW`) or the
ore research outputs (`EARTH_RESEARCH`). A project whose needs are missing is skipped, not failed.
`tools/run_selftest.sh` creates a fresh world on a local dedicated server, generates a list of places with the full
world-generation pipeline, compares the terrain with the model, and renders images; `SelfTest` in the config drives it.

### Data bakes

The files in `earthdata/` and `data/` and in the data releases are baked by the scripts in `tools/` from the source
datasets, which are not in this repository: `tools/download_data.sh` fetches them (about 87 GB), and the bakes need a
Python environment (`numpy scipy netCDF4 tifffile imagecodecs pyshp pillow brotli`), for example:

```
python -m venv .venv
.venv/Scripts/python -m pip install numpy scipy netCDF4 tifffile imagecodecs pyshp pillow brotli
.venv/Scripts/python tools/bake_earth.py     # terrain.bin, climate.bin, earth.json
.venv/Scripts/python tools/bake_rivers.py 20 # rivers.bin
```

How to read the data files (`.bin`, `.egt`, `.egts`, `.egl`) with tools of your own: [earthdata/README.md](earthdata/README.md).

### Code map

| Where | What it does |
|---|---|
| `src/Host/EarthMapSystem.cs` | config, per-world params, spawn, network sync, temperature extension, latitude, `/earth` |
| `src/Host/EarthWorldGen.cs` | world generation's wiring: which Earth handler runs in which pass and order |
| `src/Host/PatchVanilla.cs` | every Harmony patch, in tables by feature; a missing or changed target turns only its feature off, logged once |
| `src/Terrain/TerrainChunkWriter.cs`, `src/Rivers/Core/ChunkSettler.cs` | the terrain pass (in place of vanilla's GenTerra); the river water settled between columns |
| `src/Data/Core/EarthData*.cs`, `src/Terrain/Core/TerrainModel.cs` | the baked data; one column's terrain |
| `src/Kernel/Core/EarthGeometry.cs`, `VerticalScale.cs`, `src/Root/Core/EarthLayout.cs` | world x/z ↔ latitude/longitude, elevation ↔ block height, the layout on Cylinder World's ring |
| `src/Rivers/Core/RiverNetwork.cs`, `RiverDeltas.cs` | rivers in world coordinates: pools, steps and ramps, widths, depths, banks; delta branches |
| `src/Trees/`, `src/Plants/`, `src/Fauna/`, `src/Geology/`, `src/Ores/` | regional trees, ground plants, animals, rocks, ores |
| `src/Placement/` | the 1318 placement catalogue (`EarthPlacement.cs`); the story locations moved onto suitable real land (`StoryPlacer.cs`) |
| `src/Weather/` (`Core/` the model), `src/Climate/ClimateLapse.cs`, `EarthClimateHooks.cs` | the weather model, and the weather in the game (vanilla patches, Sea's wind provider, `/earthweather`) |
| `src/Companions/CylinderCompat.cs`, `src/Looks/AstraTerraLongitude.cs` | Cylinder World by reflection; the sky longitude handed to AstraTerra |
| `tests/SelfTestProbe/` | the automated in-game test |

## Data sources and licences

Everything comes from free public data. Full citations, licences and how each dataset was changed are in
[earthdata/ATTRIBUTION.txt](earthdata/ATTRIBUTION.txt), in the attribution files in `assets/earth/config/`
([trees](assets/earth/config/TREE-DATA-ATTRIBUTION.txt), [ground plants](assets/earth/config/PLANT-DATA-ATTRIBUTION.txt),
[fauna](assets/earth/config/fauna-attribution.txt), [geology](assets/earth/config/geology-attribution.txt) with
[Macrostrat's source maps](assets/earth/config/geology-macrostrat-sources.txt),
[wetlands](assets/earth/config/wetland-attribution.txt), [floodplains](assets/earth/config/floodplain-attribution.txt),
[ore maps](assets/earth/config/ore-heatmaps-SOURCES.txt), [ore deposits](assets/earth/config/ore-deposits-SOURCES.txt)),
and in the READMEs of the data releases ([earth-data](https://github.com/Temporal-Poets-Society/earth-data),
[earth-glo90](https://github.com/Temporal-Poets-Society/earth-glo90),
[earth-ground](https://github.com/Temporal-Poets-Society/earth-ground)).

| Source | Used for | Licence |
|---|---|---|
| Copernicus DEM GLO-90 (DLR, Airbus; Copernicus, EU and ESA) | land heights, water mask | Licence for Copernicus DEM instance COP-DEM-GLO-90-F (Full, Free & Open); notice below |
| ETOPO 2022 (NOAA NCEI) | sea floor, ice, coarse heights | public domain |
| University of Delaware v5.01, NCEP/NCAR Reanalysis 1, GPCP v2.3 (provided by the NOAA PSL, Boulder, Colorado, USA) | climate normals, prevailing winds | NOAA PSL terms |
| CRU TS 4.08 wet days (Climatic Research Unit, University of East Anglia; Open Government Licence v3) | how many days the rain falls on |
| CHELSA V2.1 (Karger et al. 2017, 2021) | monthly temperatures, day-night range, rainfall, aridity | CC BY 4.0 |
| ERA5 (Copernicus Climate Change Service) | warm and cold spells | CC BY 4.0; notice below |
| Last Millennium Reanalysis v2.1 (Tardif et al. 2019; NOAA NCEI) | the climate as around 1318 | public domain |
| GISTEMP v4 (NASA GISS) | the same | public domain |
| CMIP6 PMIP4 past1000 and historical runs (ACCESS-ESM1-5, MIROC-ES2L, MRI-ESM2-0, INM-CM4-8, EC-Earth3-Veg-LR) | the same, by month | CC BY 4.0 |
| GHCN-Daily (NOAA NCEI), METAR reports of the Iowa Environmental Mesonet (Iowa State University), WGLC lightning climatology (Kaplan and Lau 2021) | fitting the weather's rain spells, rain rate, thunder and fog; none of their data is shipped | — |
| Natural Earth 1:10m lakes | lakes | public domain |
| GSHHG 2.3.7 (Wessel and Smith 1996) | shorelines, islands | GNU LGPL 3 or later |
| HydroRIVERS v1.0 (Lehner and Grill 2013, www.hydrosheds.org) | rivers, streams, stream heads | HydroSHEDS licence (free with attribution) |
| HydroLAKES v1.0 (Messager et al. 2016, www.hydrosheds.org) | lake depths (`Depth_avg`, measured for the largest lakes and modelled for the rest), reservoirs | CC BY 4.0 |
| GIRES v1.0 (Messager et al. 2021) | which rivers and streams run dry | CC BY-SA 4.0; the derived `rivers-nonperennial-2.bin` and `streams-glo90-1.bin` are under the same licence |
| Global Dam Watch v1.0 (Lehner et al. 2024) | reservoirs left out | CC BY 4.0 |
| GLWD v2 (Lehner et al. 2025) | wetlands, salt lakes and pans | CC BY 4.0 |
| HYDE 3.2 (Klein Goldewijk et al. 2017) | crops of 1300: which open wetland people had cleared | CC0 1.0 |
| OpenStreetMap contributors | beaches, canals dug after 1318, Whittlesey Mere, hot springs and geysers | ODbL 1.0; the derived areas in `shores-osm-1.bin`, `works-1318-2.bin`, `works-1318-4.bin` and `geothermal-osm.bin` are derived databases under ODbL |
| OpenHistoricalMap contributors | lakes of 1318 drained later | CC0 1.0 |
| Paleogeographic maps of the Netherlands (RCE, after Vos et al.) | Dutch coasts as of 1318 | CC BY 4.0 |
| Randolph Glacier Inventory 6.0 | glaciers | CC BY 4.0 |
| Wikidata | which lakes are reservoirs | CC0 |
| GeoNames | peaks, hot springs and geysers, modern reservoirs | CC BY 4.0 |
| Viabundus 2 (Holterman et al. 2025) | roads and towns of northern Europe, crossings | CC BY-SA 4.0; `roads-1318-world-23.bin` is under the same licence |
| Itiner-e (de Soto et al. 2025) | Roman roads still in use | CC BY 4.0 |
| al-Ṯurayyā Gazetteer, the Gough Map database (Oksanen and Brookes 2024), VIA-TARIQ (Pažout 2026), three Silk Road data sets (Science Data Bank 587, 611, 622) | roads and routes of the Islamic world, Britain, the Levant and Central Asia | CC BY 4.0 |
| Atlas of Islamic History (Çetinkaya and Gökalp 2026) | Ibn Battuta's journeys | CC BY-SA 4.0 |
| OpenHistoricalMap contributors, Wikidata, Buringh 2020, HYDE 3.2 | a few roads, bridges, towns, land lived on in 1300 | CC0 1.0 |
| Pleiades | ancient bridges | CC BY 3.0 |
| US National Historic Trails; Natchez Trace (Wikimedia Commons) | trails of North America | public domain; CC0 1.0 |
| Qhapaq Ñan (Ministerio de Cultura del Perú) | Inca roads | no licence stated |
| Trans-Saharan routes and the Hajj of Mansa Musa (Harvard WorldMap, S. P. Blier and tforkan99) | roads across the Sahara | no licence stated; https://www.arcgis.com/home/item.html?id=44816254f33245cf8b27dbc0f99b3256 and https://www.arcgis.com/home/item.html?id=7f5f4a27b4da4bcc9d44cde1930b277b |
| 276 routes compiled from texts of the time and published studies | roads outside Europe | each named in `ROUTE-SOURCES-1318.csv` beside the road file; all road credits in `earthdata/ATTRIBUTION.txt` |
| Global Volcanism Program, Smithsonian Institution | volcanoes | see ATTRIBUTION.txt |
| SoilGrids 2.0 (ISRIC) | soil | CC BY 4.0 |
| GLiM (Hartmann and Moosdorf 2012), GUM (Börker et al. 2018) | rocks, surface sediments | CC BY 3.0 |
| Macrostrat | regional rock | CC BY 4.0 |
| WCVP (Royal Botanic Gardens, Kew) | native ranges of trees and plants | CC BY 3.0 |
| TDWG World Geographical Scheme for Recording Plant Distributions (Brummitt 2001; GIS data by Justin Moat, Kew) | botanical regions | no licence stated; published openly by TDWG, used with credit (see `TREE-DATA-ATTRIBUTION.txt`) |
| PHYLACINE 1.2.1 (Faurby et al. 2018) | animal ranges | CC0 1.0; its current ranges derive from IUCN maps |
| Ore evidence: USGS, Geoscience Australia, BGS, Polish Geological Institute PIG-PIB (MIDAS, CC BY 4.0), Saxony LfULG (dl-de/by-2-0) and others | experimental ore maps | per source, in `ore-heatmaps-SOURCES.txt` |

**Copernicus DEM:** Produced using Copernicus WorldDEM(TM)-90 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH
2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved. The organisations in charge of
the Copernicus programme by law or by delegation do not incur any liability for any use of the Copernicus
WorldDEM(TM)-90. Earth is not endorsed by the Copernicus programme, ESA, DLR or Airbus. (The notice is also on the Earth
tab.)

**ERA5:** Contains modified Copernicus Climate Change Service information (2026). Neither the European Commission nor
ECMWF is responsible for any use that may be made of the Copernicus information or data it contains.

## Licence

**AI disclaimer:** All code in this mod was created using AI tools. The ideas and design are mine, and I have put extensive work into testing, refining and improving the mod.

Earth's code is licensed under the GNU General Public License v3; see [LICENSE](LICENSE). The data files keep their
sources' licences (above).

## Versions

Every version's changes are in [CHANGELOG.md](CHANGELOG.md).
