# Earth's data file formats

This page describes the binary files Earth reads, so that you can open them with your own tools.

**Most files cannot be unpacked as they are.** A file starts with a header. The packed data comes after it, often as many small packed blocks. If you give a
whole file to a brotli decoder, it fails. Read the header first, then unpack the part it points to. [Example 1](#example-1-the-height-at-a-place) does this in
34 lines.

- **The formats belong to the mod and may change between versions.** Check the signature and the version before you read a file, and stop if you do not know
  them.
- A file in the data downloads is never replaced under the same name. New data gets a new name, usually with a higher number (`lakes-glo90-4.bin`,
  `lakes-glo90-5.bin`). The number in the name and the version in the header can differ. Files inside the mod itself (the climate files, `ranges.bin`) can
  change under the same name.
- Licences and sources are in the [README](../README.md#data-sources-and-licences) and in the attribution files: [ATTRIBUTION.txt](ATTRIBUTION.txt) here, and in
  `assets/earth/config/` those for [trees](../assets/earth/config/TREE-DATA-ATTRIBUTION.txt), [plants](../assets/earth/config/PLANT-DATA-ATTRIBUTION.txt),
  [animals](../assets/earth/config/fauna-attribution.txt), [ranges](../assets/earth/config/ranges-attribution.txt),
  [geology](../assets/earth/config/geology-attribution.txt) ([source maps](../assets/earth/config/geology-macrostrat-sources.txt)),
  [wetlands](../assets/earth/config/wetland-attribution.txt), [floodplains](../assets/earth/config/floodplain-attribution.txt), [ore
  maps](../assets/earth/config/ore-heatmaps-SOURCES.txt) and [ore deposits](../assets/earth/config/ore-deposits-SOURCES.txt). Some files are under ODbL or CC
  BY-SA. Read these before you publish anything made from the data.

Where the files are: some in the repository, some on a server in the game's data folder under `ModData/earth`, many in both. The table in [All
files](#all-files) says where each one is. Not described here: `ModData/earth/cache` (the mod's own cache, which changes freely), test files, and the `.json`
and `.tsv` files, which are plain text.

**Contents:** [Shared parts](#shared-parts) | [All files](#all-files) | [Tiled world grids](#tiled-world-grids) | [Climate and weather](#climate-and-weather) |
[Grid patches, islands and lakes](#grid-patches-islands-and-lakes) | [Coasts](#coasts) | [Lake, river and works outlines](#lake-river-and-works-outlines) |
[River courses](#river-courses) | [River flow](#river-flow) | [Streams](#streams) | [Beaches](#beaches) | [Lake depths and levels](#lake-depths-and-levels) |
[Dams](#dams) | [GLO-90 heights](#glo-90-heights) | [Coarse heights](#coarse-heights) | [Ground layers](#ground-layers) | [Floodplains](#floodplains) | [Soil
site and wetlands](#soil-site-and-wetlands) | [Species ranges](#species-ranges) | [Ores](#ores) | [Volcanoes and springs](#volcanoes-and-springs) |
[Roads](#roads) | [Examples](#examples)

## Shared parts

### Numbers

- All numbers are little-endian. Types are written `u8`, `i8`, `u16`, `i16`, `u32`, `i32`, `u64`, `i64`, `f32`, `f64`. `f32 x 2` means two in a row.
- "Offset" in a field table is the byte position from the start of the file. Offsets stored in a file also count from the start of the file, unless the section
  says otherwise.
- There is no padding between fields.
- Latitude and longitude are degrees, north and east positive. "Row 0 in the north, column 0 at 180° W" means that the cell (row, column) of a grid with `R`
  cells per degree covers latitude `90 - row/R` down to `90 - (row+1)/R` and longitude `-180 + column/R` to `-180 + (column+1)/R`. Its centre is at
  `90 - (row+0.5)/R`, `-180 + (column+0.5)/R`.
- Grids are stored row by row: index = `row * columns + column`.

### Signature and version word

Nearly every file starts with four ASCII letters (the signature), then an `i32` version. Three things to know:

- Files with the signatures EMTR, EMTP, EMRN, EMAI, EMSU, EMGL, EMSN, EMCL, EMCF and EMWX have a **version word**: the low 16 bits are the version, the high 16
  bits are the coding. Coding 0 means the planes are stored as they are. Coding 1 means [predicted planes](#predicted-planes). For example, 65537 is version 1,
  coding 1.
- **EMSH is used by three different formats.** `shores.bin`, `shores-osm-1.bin` and `stream-heads-1.bin` all start with EMSH and version 1. Tell them apart by
  the file name.
- ESS1, EWL1, ERG1, EOL1, EOD1, ERU1, EGT1, EGTS, EGLO, EGCI and EGCP have no `i32` version. `glo90-tiles.bin` has no signature at all.

### Packing

| Name here | What it is |
| --- | --- |
| brotli | one plain brotli stream (RFC 7932) |
| deflate | raw deflate, without a zlib header (Python: `zlib.decompress(data, -15)`) |
| zlib | deflate with the zlib header (Python: `zlib.decompress(data)`) |

### Varint and zigzag

A **varint** is an unsigned LEB128 number: each byte gives 7 bits, the lowest bits first, and the top bit (128) is set when another byte follows.

A **zigzag** number is a signed number stored as an unsigned one: 0, -1, 1, -2, 2 are stored as 0, 1, 2, 3, 4. To undo it: `(v >> 1) ^ -(v & 1)`.

**Steps** means that each value is stored as the difference from the value before it. The first value is the difference from 0 unless the section says
otherwise.

### Predicted planes

This coding is used by the climate and weather files (version word with coding 1). A block holds several planes (grids) of the same width and height. Its plane
types, such as `i16, i16, u8`, are fixed for each format. First unpack the block with brotli. The result is:

1. For each plane, three bytes: predictor, step, reference. All planes' bytes come first, so this is `3 * planes` bytes.
2. For each plane in order, its residuals, row by row:
   - 8-bit plane: one byte a cell, used as it is (no zigzag).
   - 16-bit plane: all the low bytes, then all the high bytes. Together they make a `u16`, which is a zigzag number.

Then rebuild each plane `p` in order. `west`, `north` and `corner` (north-west) are the neighbouring `q` values of the same plane:

```
guess    = 0                              if predictor is 0, or for the first cell (row 0, column 0)
           west                           for the rest of row 0
           north                          for column 0 of the other rows
           by the predictor (below)       for all other cells
q        = wrap(guess + residual)
value    = wrap(q * step)
value    = wrap(value + final value of plane (reference - 1) at the same cell)     if reference is not 0
```

| Predictor | Guess |
| --- | --- |
| 0 | 0 |
| 1 | west |
| 2 | north |
| 3 | median edge: if `corner >= max(west, north)` then `min(west, north)`; else if `corner <= min(west, north)` then `max(west, north)`; else `west + north - corner` |
| 4 | `(west + north) >> 1`, rounded down, also for negative sums |
| 5 | planar: `west + north - corner` |

`wrap` cuts the result to the plane's own type (`u8`, `i8`, `i16` or `u16`), as a normal integer overflow does. The prediction works on `q`, not on the final
value. A reference always names an earlier plane of the same type. The step is never 0. The result is the same as with coding 0: the planes one after another,
16-bit numbers little-endian. [Example 2](#example-2-undo-predicted-planes) shows it. Reader: [PlaneCoding.cs](../src/Kernel/Core/PlaneCoding.cs).

### One-degree tile table

The outline files, the flow file and the stream file divide the world into tiles of one degree. **Here row 0 is in the south**: tile =
`(south edge + 90) * 360 + (west edge + 180)`. After the header come:

1. 64,800 state bytes, one for each tile.
2. For each tile that has data, in tile order: `i32` offset, `i32` length. Tiles without data have **no** entry, so count the tiles with data to find the right
   one. The section says which states mean data.

Each tile's block is one brotli stream.

## All files

The column "Repository" is the folder in the repository: earthdata is `earthdata/`, data is `data/`, config is `assets/earth/config/`, ground is
`assets/earth/config/ground/`, and "no" means that the file is not in the repository.

The column "Server" is the place on a server: data, glo90 and ground are the folders `ModData/earth/data`, `ModData/earth/glo90` and `ModData/earth/ground`;
"mod" means inside the mod's zip, and "dll" inside the mod's dll. A server may not have the older versions of a file.

| Files | Signature | What they hold | Packing | Repository | Server | Section |
| --- | --- | --- | --- | --- | --- | --- |
| `terrain.bin` | EMTR | heights, sea and lake levels, ice | brotli per tile | earthdata | data | [Terrain](#terrain) |
| `temperature-1318.bin`, `temperature.bin` | EMTP | yearly, coldest and warmest temperature | brotli per tile, predicted planes | earthdata | mod (only `temperature-1318.bin`) | [Temperature](#temperature) |
| `rain.bin` | EMRN | rainfall on the game's scale, summer dryness | brotli per tile, predicted planes | earthdata | mod | [Rain](#rain) |
| `aridity.bin` | EMAI | correction to the aridity index | brotli per tile, predicted planes | earthdata | mod | [Aridity](#aridity) |
| `summits.bin` | EMSU | summit heights above the 2′ terrain | brotli per tile | earthdata | data | [Summits](#summits) |
| `glaciers.bin` | EMGL | share of each cell under glaciers | brotli per tile | earthdata | data | [Glaciers](#glaciers) |
| `seasons-1.bin` | EMSN | temperature for each month | brotli per tile, predicted planes | no | data | [Seasons](#seasons) |
| `climate.bin` | EMCL | coarse climate | one brotli, predicted planes | earthdata | mod | [Climate](#climate) |
| `climatefix.bin`, `climatefix2.bin`, `climatefix3.bin`, `climatefix4.bin` | EMCF | corrected cells of the climate | one brotli | earthdata | mod | [Climate fixes](#climate-fixes) |
| `weather.bin` | EMWX | monthly rain, temperature, wind and cloud | one brotli, predicted planes | earthdata | mod | [Weather](#weather) |
| `weatherground.bin` | EMWG | ground height for the weather grid | one brotli | earthdata | mod | [Weather ground](#weather-ground) |
| `weatherwetdays.bin` | EMWD | how many days the rain falls on (weather rules 12) | one brotli | earthdata | mod | [Wet days](#wet-days) |
| `islands.bin` | EMIS | small islands as outlines | one brotli | earthdata | data | [Islands](#islands) |
| `lakes.bin`, `lakes-2.bin` | EMLK | lakes where rivers end | one brotli | earthdata | data, `lakes-2.bin` mod | [Terminal lakes](#terminal-lakes) |
| `shores.bin` | EMSH | ground round lakes | one brotli | earthdata | data | [Lake shores](#lake-shores) |
| `outlets.bin` | EMOT | land at lake outlets | one brotli | earthdata | mod | [Lake outlets](#lake-outlets) |
| `grid-lake-depths-1.bin` | EMGD | depths of the lakes in `terrain.bin` | one brotli | earthdata | mod | [Depths of the grid's lakes](#depths-of-the-grids-lakes) |
| `sea-referee.bin` | EMSR | changes to terrain, islands and coasts | one brotli | earthdata | data | [Sea corrections](#sea-corrections) |
| `coasts.bin` | EMCO | coast outlines of the large land | brotli per tile | earthdata | data | [Coasts](#coasts) |
| `lakes-glo90-2.bin` to `-5.bin` | EMLO | lake outlines with levels | brotli per tile | no | glo90 | [Outlines](#lake-river-and-works-outlines) |
| `rivers-outline-glo90-4.bin`, `-5.bin` | EMRO | river water as outlines | brotli per tile | no | glo90 | [Outlines](#lake-river-and-works-outlines) |
| `works-1318-2.bin`, `-3.bin`, `-4.bin` | EMWK | areas where land and water differed in 1318 | brotli per tile | earthdata | mod | [Outlines](#lake-river-and-works-outlines) |
| `rivers.bin`, `rivers-glo90.bin` | EMRV | river courses | one brotli | earthdata (only `rivers.bin`) | data | [Courses](#river-courses) |
| `rivers-glo90-snap.bin`, `-snap-2.bin`, `-snap-3.bin` | EMRP | moved courses and river widths | one brotli | earthdata (not `-snap-3.bin`) | data | [Snap files](#snap-files) |
| `rivers-glo90-arms.bin`, `-arms-2.bin`, `-arms-3.bin` | EMRA | side arms of rivers | one brotli | earthdata (not `-arms-3.bin`) | data | [Arms files](#arms-files) |
| `rivers-nonperennial-2.bin`, `-3.bin` | EMNP | which rivers run dry | one brotli | earthdata | mod | [Dry rivers](#dry-rivers) |
| `rivers-flow-glo90-1.bin`, `-2.bin` | EMFL | speed and direction of river water | brotli per tile | no | glo90 | [River flow](#river-flow) |
| `streams-glo90-1.bin` | EMST | streams of 1 to 20 m³/s | brotli per tile | no | glo90 | [Streams](#streams) |
| `stream-heads-1.bin` | EMSH | where the smallest streams start | one brotli | earthdata | data | [Stream heads](#stream-heads) |
| `shores-osm-1.bin` | EMSH | beaches and their material | brotli per tile | earthdata | data | [Beaches](#beaches) |
| `lake-depths-1.bin`, `lake-depths-2.bin` | EMLD | lake depths | one brotli | earthdata | mod | [Lake depths](#lake-depths-and-levels) |
| `lake-course-levels-1.bin` | EMLC | lake levels on river courses | one brotli | earthdata | mod | [Lake depths](#lake-depths-and-levels) |
| `dams-glo90-1.bin` to `-4.bin` | EMDM | heights with modern dams taken out | brotli per tile | no | glo90 | [Dams](#dams) |
| `N60E006.egl` and so on | EGLO | GLO-90 heights, one degree a file | brotli | no | glo90 | [GLO-90 heights](#glo-90-heights) |
| `glo90-tiles.bin` | none | which GLO-90 tiles exist | none | data | dll | [GLO-90 lists](#lists-of-the-tiles) |
| `glo90-heights.bin` | EGLH | checksums of the GLO-90 tiles | none | data | dll | [GLO-90 lists](#lists-of-the-tiles) |
| `glo90c-index.bin` | EGCI | index of the coarse heights | one brotli | no | data | [Coarse heights](#coarse-heights) |
| `glo90c-1.bin` to `-4.bin` | EGCP | coarse heights | arithmetic coder | no | data | [Coarse heights](#coarse-heights) |
| `*.egt` | EGT1 | ground layers, one area | zlib | ground | data; `sgu-shoreline-1.egt` mod | [Ground layers](#ground-layers) |
| `*.egts` | EGTS | ground layers, many tiles | zlib per tile | ground (not the four `-30s` files) | data; the `-30s` files ground; `global-glaciation-mountains`, `-patagonia` and `-tasmania` mod | [Ground layers](#ground-layers) |
| `floodplains.bin` | EFP1 | flood levels | one deflate | config | data | [Floodplains](#floodplains) |
| `great-floodplains.bin` | EFR1 | where great rivers' floodplains lie | one deflate | config | mod | [Floodplains](#floodplains) |
| `soil-site.bin` | ESS1 | grass, wet and poor soils, pH | one deflate | config | data | [Soil site](#soil-site-and-wetlands) |
| `wetlands.bin` | EWL1 | shares of wetland | one deflate | config | data | [Wetlands](#soil-site-and-wetlands) |
| `wetland-cuts-1.bin` | EWL1 | marsh of the map that is none | one deflate | config | mod | [Wetlands](#soil-site-and-wetlands) |
| `wetland-cuts-2.bin` | EWL1 | the same, and the outlines of large deltas | one deflate | config | mod | [Wetlands](#soil-site-and-wetlands) |
| `ranges.bin` | ERG1 | where plants and animals live | deflate per part | config | mod | [Ranges](#species-ranges) |
| `ore-levels-7.bin` | EOL1 | where each ore can be | one brotli | earthdata | data | [Ores](#ores) |
| `ore-directions-3.bin` | EOD1 | direction of mountain chains | one brotli | config | mod | [Ores](#ores) |
| `rock-unmapped-3.bin` | ERU1 | plausible rock where none is mapped | one brotli | config | mod | [Ores](#ores) |
| `geothermal-sites.bin` | EGEO | volcanoes and hot springs | none | data | dll | [Volcanoes](#volcanoes-and-springs) |
| `geothermal-osm.bin` | EGOS | hot springs from OpenStreetMap | none | data | dll | [Volcanoes](#volcanoes-and-springs) |
| `roads-1318-*.bin` | EMRD | roads around 1318 | brotli per block and tile | no | data | [Roads](#roads) |

## Tiled world grids

Seven files share one container. Reader: [TiledGrid.cs](../src/Data/Core/TiledGrid.cs).

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | signature |
| 4 | i32 | version word (see [above](#signature-and-version-word)) |
| 8 | i32 | width in cells |
| 12 | i32 | height in cells |
| 16 | i32 | tile side in cells |
| 20 | i32 | number of tiles |
| 24 | (i32, i32) x tiles | tile index: offset and length of each tile |

Row 0 is in the north, column 0 at 180° W. Cells per degree = width / 360. Tiles go row by row from the north-west: tile =
`(row / side) * (width / side) + column / side`, with whole-number division. A tile of length 0 has no data.

Each tile is one brotli stream of its planes, one plane after another, each `side * side` cells from the north-west corner of the tile. With coding 1 the stream
is a block of [predicted planes](#predicted-planes) with width and height equal to the tile side.

| File | Version, coding | Width x height | Cell | Tile side | Tiles |
| --- | --- | --- | --- | --- | --- |
| `terrain.bin` | 2, 0 | 10800 x 5400 | 1/30° (2′) | 180 | 1,800 |
| `temperature-1318.bin`, `temperature.bin` | 1, 1 | 10800 x 5400 | 1/30° | 180 | 1,800 |
| `rain.bin` | 1, 1 | 10800 x 5400 | 1/30° | 180 | 1,800 |
| `aridity.bin` | 1, 1 | 10800 x 5400 | 1/30° | 180 | 1,800 |
| `seasons-1.bin` | 1, 1 | 10800 x 5400 | 1/30° | 90 | 7,200 |
| `summits.bin` | 2, 0 | 43200 x 21600 | 1/120° (30″) | 360 | 7,200 |
| `glaciers.bin` | 1, 0 | 43200 x 21600 | 1/120° | 360 | 7,200 |

### Terrain

Heights of land and sea floor, water levels and ice, 7 bytes a cell. Planes in order:

| Plane | Type | Meaning |
| --- | --- | --- |
| height code | i16 | stored as planar residuals, see below |
| water level | i16 | metres; -32768 is none |
| flags | u8 | added together: 1 sea, 2 lake, 4 salt lake, 8 ice |
| ice thickness | i16 | stored as planar residuals; one unit is 4 m |

For the first and last plane: `value = residual + west + north - corner`, where neighbours outside the tile are 0. The residual is a plain `i16`, not zigzag.
Keep the sums in 32 bits.

A height code `q` gives metres: `50 * (exp(q / 700) - 1)` for `q >= 0`, and `-50 * (exp(-q / 150) - 1)` for `q < 0`. Under ice it is the top of the ice.

In a lake the height is the lake bed, but **only a few beds are real**, mainly those of the Caspian Sea and of the lakes with flag 1 in
[lake-depths-2.bin](#lake-depths-and-levels), such as Baikal and the Great Lakes of North America. The source has only a flat water surface for most other
lakes. Their bed is made up from the distance `d` to the shore in km: `6 + 14 * d^0.7` metres below the water, at most 400. It can be far from the truth. Lake
Victoria has water at 1,133 m and a bed down to about 860 m here, but the real lake is about 80 m deep. For depths use
[grid-lake-depths-1.bin](#depths-of-the-grids-lakes) on this grid, or `lake-depths-2.bin` with the lake outlines.

The cells are about 3.7 km, so peaks are lower than in reality: the cell of Mount Everest has 7,467 m. [summits.bin](#summits) adds the peaks back. Reader:
`EarthDataset.cs`, [DecodeTile](../src/Data/Core/EarthDataset.cs).

### Temperature

Air temperature at sea level. `temperature-1318.bin` is the climate around 1318. `temperature.bin` is the climate of 1981 to 2010; the game does not use it.

| Plane | Type | Meaning |
| --- | --- | --- |
| yearly mean | i16 | 0.1 °C |
| coldest month | i16 | 0.1 °C |
| warmest month | i16 | 0.1 °C |
| data | u8 | 1 has data, 0 no data (north of 84° N) |

For the temperature at a real height, subtract 0.0065 °C for each metre above the sea. Reader: [FineTemperature.cs](../src/Climate/Core/FineTemperature.cs).

### Rain

| Plane | Type | Meaning |
| --- | --- | --- |
| rainfall | u8 | the game's rainfall, 0 to 255 |
| summer dryness | u8 | 0 to 255 for 0 to 1 |
| data | u8 | 1 has data, 0 no data |

The rainfall is not in millimetres. It comes from the aridity index `A` (yearly precipitation / possible evaporation) by this table, interpolated in the
logarithm of `A`:

| A | 0.01 | 0.05 | 0.2 | 0.5 | 0.75 | 1 | 1.5 | 2 | 3 | 5 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| rainfall | 0 | 15 | 50 | 95 | 115 | 130 | 150 | 170 | 200 | 235 |

The stored value is that number times `1 - 0.25 * summer dryness`. The wet tropics got up to 60 more in the source data before this. Tiles north of 84° N have
length 0. Reader: [ClimateSampler.cs](../src/Data/Core/ClimateSampler.cs).

### Aridity

One `u8` plane: how much to correct the aridity index that the rainfall gives. 0 is no data. Otherwise the factor is `2 ^ ((value - 128) / 64)`, so 128 is no
change and 192 doubles the index. A higher index is wetter. Reader: [ClimateSampler.cs](../src/Data/Core/ClimateSampler.cs).

### Summits

One `u8` plane: how far the ground rises above a smooth 2′ surface, in steps of 8 m. Only mountains above about 3,000 m have data (475 of the 7,200 tiles).

`ground = smooth surface + 8 * value`. The smooth surface is the mean height of each 2′ cell, interpolated bilinearly between the cell centres. `terrain.bin` is
close to it. At Mount Everest the value is 152, so 1,216 m on top of about 7,467 m. Reader: [TiledGrid.cs](../src/Data/Core/TiledGrid.cs).

### Glaciers

One `u8` plane: the share of the cell under mountain glaciers, 0 to 255 for 0 to 1. Tiles without glaciers have length 0. Reader:
[TiledGrid.cs](../src/Data/Core/TiledGrid.cs).

### Seasons

Temperature for each month around 1318, 37 planes. Month 1 is January.

| Planes | Type | Meaning |
| --- | --- | --- |
| 1 to 12 | i16 | mean temperature of the month at sea level, 0.1 °C |
| 13 to 24 | u8 | mean difference between day and night, 0.2 °C |
| 25 to 36 | u8 | how much the daily means vary (standard deviation), 0.1 °C |
| 37 | u8 | which values are measured, added together: 1 means, 2 day-night difference, 4 variation; a missing bit means filled in |

Reader: [SeasonData.cs](../src/Climate/Core/SeasonData.cs).

## Climate and weather

### Climate

`climate.bin` (EMCL, version 3, coding 1) is a coarse climate grid of 1440 x 720 cells of 0.25°, row 0 in the north, column 0 at 180° W.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMCL |
| 4 | i32 | version word |
| 8 | i32 | width, 1440 |
| 12 | i32 | height, 720 |
| 16 | brotli | one block of [predicted planes](#predicted-planes), to the end of the file |

| Plane | Type | Meaning |
| --- | --- | --- |
| yearly mean | i16 | 0.01 °C at sea level |
| coldest month | i16 | 0.01 °C |
| warmest month | i16 | 0.01 °C |
| precipitation | u16 | mm a year |
| rainfall | u8 | the game's rainfall, as in [rain.bin](#rain) |
| summer dryness | u8 | 0 to 255 for 0 to 1 |

Versions before 3 have no summer dryness plane. Reader: `EarthDataset.cs`, [ReadClimate](../src/Data/Core/EarthDataset.cs).

### Climate fixes

These files (EMCF) replace some cells of the climate grid. The newest climate is `climate.bin` with `climatefix2.bin`, then `climatefix3.bin`, then
`climatefix4.bin`.

| File | Version, coding | Cells | Starts from |
| --- | --- | --- | --- |
| `climatefix.bin` | 1, 1 | 57,480 | `climate.bin` |
| `climatefix2.bin` | 2, 1 | 334,733 | `climate.bin` (not `climatefix.bin`) |
| `climatefix3.bin` | 3, 0 | 43,914 | the result of `climatefix2.bin` |
| `climatefix4.bin` | 4, 0 | 7,756 | the result of `climatefix3.bin` |

All start with the signature, the version word, `i32` width, `i32` height and `i32` number of cells `n` (offset 16). Then:

**Versions 1 and 2, coding 1.** Offset 20 is a `u64`: the first 8 bytes of the SHA-256 of `climate.bin`'s planes after decoding (the six planes one after
another in their order, each in its own type, little-endian, without the header). Offset 28 is one brotli stream:

1. A bitmap of 1440 x 720 bits, 129,600 bytes. Cell `i` is bit `128 >> (i % 8)` of byte `i / 8`. A set bit is a changed cell.
2. For each of the six planes, in the order of `climate.bin`, the difference from `climate.bin` for the `n` changed cells in order. 8-bit planes: `n` bytes.
   16-bit planes: `n` low bytes, then `n` high bytes of a zigzag `u16`. Add the difference to the old value and wrap to the plane's type.

**Versions 3 and 4, coding 0.** Offset 20 is an `i32` that says which planes are in the file: bit 0 for the first plane, bit 1 for the second, and so on. It is
56 in both files: precipitation, rainfall and summer dryness. Offset 24 is one brotli stream:

1. `n` x `i32`: cell indices as steps (add them up).
2. For each plane in the file, `n` new values in the plane's type. These replace the old values; they are not differences.

Reader: [EarthDataset.cs](../src/Data/Core/EarthDataset.cs).

### Weather

`weather.bin` (EMWX, version 2, coding 1) holds monthly averages on 720 x 360 cells of 0.5°, row 0 in the north, column 0 at 180° W.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMWX |
| 4 | i32 | version word |
| 8 | i32 | width, 720 |
| 12 | i32 | height, 360 |
| 16 | i32 | months, 12 |
| 20 | u64 | fingerprint of the data, used by the mod |
| 28 | u64 | first 8 bytes of the SHA-256 of the decoded planes |
| 36 | brotli | one block of [predicted planes](#predicted-planes), to the end of the file |

| Planes | Type | Meaning |
| --- | --- | --- |
| 1 to 12 | u8 | precipitation: `exp(value / 32) - 1` mm a day |
| 13 to 24 | u8 | temperature at sea level: `value / 2 - 50` °C |
| 25 | u8 | share of the cell that is land, 0 to 255 for 0 to 1 |
| 26 to 37 | i8 | wind towards the east at 10 m: `value / 8` m/s |
| 38 to 49 | i8 | wind towards the north at 10 m: `value / 8` m/s |
| 50 to 61 | u8 | cloud cover: `value / 2.5` percent |

Version 1 has only the first 25 planes. A file with coding 0 has a 20-byte header: the brotli stream starts at offset 20. Reader:
[WeatherData.cs](../src/Weather/Core/WeatherData.cs).

### Wet days

`weatherwetdays.bin` (EMWD, version 1): the wet-day lever of weather rules 12 (decision 0147), 2° cells from the north-west.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMWD |
| 4 | i32 | version, 1 |
| 8 | i32 | width, 180 |
| 12 | i32 | height, 90 |
| 16 | i32 | cell size in hundredths of a degree, 200 |
| 20 | brotli | [month][row][column] u8: b / 125 - 1 is the lever (-1 to 1), 255 none |

### Weather ground

`weatherground.bin` (EMWG, version 1): the ground height from which the temperatures of `weather.bin` were taken down to sea level, on the same grid.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMWG |
| 4 | i32 | version, 1 |
| 8 | i32 x 2 | width 720, height 360 |
| 16 | i32 | metres per unit, 50 |
| 20 | brotli | 720 x 360 x i16, to the end of the file |

The `i16` values are steps along each row. Each row starts again from 0. Height = sum x 50 m. 0 at sea. Reader:
[WeatherGround.cs](../src/Weather/Core/WeatherGround.cs).

## Grid patches, islands and lakes

Several files change cells of the 2′ grid of `terrain.bin`. They all store the changed cells the same way. A **patch list** of `n` cells is:

1. `n` varints: cell indices as steps. Cell = `row * 10800 + column`, row 0 in the north.
2. `n` x `i16`: height codes, as in [terrain.bin](#terrain).
3. `n` x `i16`: water levels in metres, -32768 for none.
4. `n` x `u8`: flags, as in `terrain.bin`.

These values replace those of `terrain.bin`.

### Islands

`islands.bin` (EMIS, version 1): 179,541 islands smaller than 1,000 km², as outlines. The patch list takes these islands out of the grid, so that they can be
drawn from the outlines.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMIS |
| 4 | i32 | version, 1 |
| 8 | i32 | grid width, 10800 |
| 12 | i32 | number of patches |
| 16 | i32 | number of islands `m` |
| 20 | brotli | to the end of the file |

After unpacking: the patch list; `m` x `f32` area in km²; `m` x `f32` highest point in metres; `m` x `f32` width in km (twice the distance from the shore to the
innermost point); `m` x `i32` number of vertices; then the vertices of all islands. A vertex is two zigzag varints: longitude step, latitude step, in units of
0.00001°. **The steps run on from one island to the next**; only the very first starts from 0. The last vertex of an island is the same as its first. Reader:
[Islands.cs](../src/Land/Core/Islands.cs).

### Terminal lakes

`lakes.bin` and `lakes-2.bin` (EMLK, version 1): 18 lakes and salt pans in basins without an outlet. `lakes-2.bin` has the Aral Sea at its level around 1318 (29
m instead of 53 m).

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMLK |
| 4 | i32 | version, 1 |
| 8 | i32 | grid width, 10800 |
| 12 | i32 | number of patches |
| 16 | i32 | number of lakes |
| 20 | brotli | to the end of the file |

After unpacking: the patch list, then for each lake: `f32` level in metres, `f32` latitude, `f32` longitude (a point in the lake), `f32` width of the greener
shore in km, `u8` 1 for a lake that dried up in the 20th century and 2 for one that fills only in wet years, `u8` 1 for salt water, `u8` length of the name, the
name in UTF-8. Reader: [TerminalLakes.cs](../src/Lakes/Core/TerminalLakes.cs).

### Lake shores

`shores.bin` (EMSH, version 1): the real ground round lakes, where `terrain.bin` has raised it to the lake's level.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMSH |
| 4 | i32 | version, 1 |
| 8 | i32 | grid width, 10800 |
| 12 | i32 | number of patches |
| 16 | i32 | number of near cells `k` |
| 20 | brotli | to the end of the file |

After unpacking: the patch list (only the height changes; leave level and flags as they are), then `k` varints (cell indices as steps), then `k` x `u8` how near
the cell is to the lake, 0 to 254 of 255. A cell that is not listed counts as 255. Reader: [LakeShores.cs](../src/Lakes/Core/LakeShores.cs).

### Lake outlets

`outlets.bin` (EMOT, version 1): cells that are a river below a lake, not the lake itself (the Niagara River below Lake Erie). Header of 16 bytes: EMOT, `i32`
version, `i32` grid width 10800, `i32` number of patches. At offset 16 one brotli stream with the patch list. Reader:
[LakeOutlets.cs](../src/Data/Core/LakeOutlets.cs).

### Depths of the grid's lakes

`grid-lake-depths-1.bin` (EMGD, version 1): the depth of each lake cell of `terrain.bin` whose bed there is made up, and the outflow of each lake. Lakes with a
real bed in `terrain.bin` (Baikal, the Great Lakes of North America) have depth 0 here: take the depth from `terrain.bin`. The Caspian Sea is not in it.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMGD |
| 4 | i32 | version, 1 |
| 8 | i32 | grid width, 10800 |
| 12 | i32 | `n`, number of cells |
| 16 | brotli | to the end of the file |

After unpacking: `n` varints, the cell indices (`row * 10800 + column`) as steps, the first from 0. Then `n` bytes, one `code` per cell in the same order: depth in metres =
`exp(code / 32) - 1`. Then `n` bytes more: outflow of the cell's lake in m³/s = `exp(code / 20) - 1`, 0 for salt lakes. Depths are not soundings: each lake has HydroLAKES' mean depth, and the shape is modelled, deeper away from the shore. So the deepest points of deep lakes fall short (Tanganyika about 880 m, really 1,470). Reader:
[GridLakeDepths.cs](../src/Lakes/Core/GridLakeDepths.cs).

### Sea corrections

`sea-referee.bin` (EMSR, version 2): changes to `terrain.bin`, `islands.bin` and `coasts.bin` that bring their coasts closer to the GLO-90 water mask.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMSR |
| 4 | i32 | version, 2 |
| 8 | i32 | grid width, 10800 |
| 12 | u64 x 3 | first 8 bytes of the SHA-256 of the `terrain.bin`, `islands.bin` and `coasts.bin` it applies to |
| 36 | u64 x 3 | the same for the changed files |
| 60 | brotli | to the end of the file |

After unpacking, in order:

1. Varint `n`, then a patch list for `terrain.bin`.
2. Varint `n`, then `n` varints (cell indices as steps): patches to delete from the patch list of `islands.bin`.
3. Varint `n`, then a patch list to add to that of `islands.bin`, or to replace the same cells in it.
4. Varint number of islands in the new list. For each, a varint `tag`:
   - `tag > 0`: an old island. Its number is the number of the last old island plus `tag`, starting from -1.
   - `tag = 0`: a new island: `f32` area, `f32` height, `f32` width (as in `islands.bin`), then its outline as pieces.
5. Varint number of coast tiles. For each: varint step of the tile number (the first step from 0; tiles are numbered as in [coasts.bin](#coasts)), `u8` new
   state (as there). If the state is not 255 and has flag 2: varint number of lines, and for each line its vertices as pieces. This replaces the whole tile.

**Pieces** put a line together from stretches of the old data and from new vertices. Varint number of pieces, then for each a varint `tag`:

- `tag = 0`: varint `n`, then `n` pairs of zigzag varints: steps from the vertex before, or from 0 at the start of the line.
- `tag > 0`: copy from line `tag - 1` of the old tile, or from old island `tag - 1`. Varint `start` (first vertex), varint `len`. The count is `len >> 1`. If
  `len` is odd, go backwards from `start`. The vertex before the next piece is the last one copied.

Units are those of the file that is changed. Reader: [SeaRefereeData.cs](../src/Seas/Core/SeaRefereeData.cs).

## Coasts

`coasts.bin` (EMCO, version 1): coast lines of land of 1,000 km² and more, in 1° tiles.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMCO |
| 4 | i32 | version, 1 |
| 8 | i32 | units per degree, 20000 |
| 12 | i32 | tile size in degrees, 1 |
| 16 | i32 x 2 | tiles across 360, tiles down 180 |
| 24 | i32 | margin round each tile in units, 1000 |
| 28 | | [one-degree tile table](#one-degree-tile-table) |

State: 255 no data (south of 60° S). Otherwise two flags, added together: 1 the centre of the tile is land, 2 the tile has lines. Only tiles with lines have an
index entry. A tile without lines is all land or all sea, as its centre is.

A tile after unpacking: varint number of lines; a varint number of vertices for each line; then for each line its vertices as pairs of zigzag varints (x step
east, y step north) in units from the tile's south-west corner. Each line starts again from 0. A tile holds all edges within the margin round it, so
neighbouring tiles repeat some, and vertices can lie outside the tile. Reader: [Coasts.cs](../src/Land/Core/Coasts.cs).

## Lake, river and works outlines

Three signatures share one layout: `lakes-glo90-*.bin` (EMLO) lakes with their levels; `rivers-outline-glo90-*.bin` (EMRO) river water; `works-1318-*.bin`
(EMWK) areas that were different in 1318.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMLO, EMRO or EMWK |
| 4 | i32 | version |
| 8 | i32 | units per degree |
| 12 | i32 | tile size in degrees, 1 |
| 16 | i32 x 2 | tiles across 360, tiles down 180 |
| 24 | | [one-degree tile table](#one-degree-tile-table) |

State: 255 no data, 0 nothing here, 1 has data. Only state 1 has an index entry.

A tile after unpacking: varint number of areas. For each area:

1. Zigzag varint: water level in units of 0.1 m.
2. Varint: flags, added together (below).
3. Varint: number of rings. For each ring: varint number of vertices, then pairs of zigzag varints (x step east, y step north) in units. The first vertex of an
   area counts from the tile's south-west corner. **The steps run on from ring to ring** inside one area.

A ring is closed: its last vertex joins its first, which is not repeated. An area with holes has several rings; fill them with the even-odd rule. Areas are cut
at the edges of the tile. An edge that lies on the side of the tile is such a cut, not a shore.

| Flag | Lakes | Rivers | Works |
| --- | --- | --- | --- |
| 1 | salt water | | salt water |
| 2 | raised by a dam | | |
| 4 | not in the 2′ grid | | added in the later files (the mod skips it in old worlds) |
| 8 | | | canal |
| 16 | | narrow, under three cells of the source across | sea in 1318, land today |
| 32 | | | lake in 1318 at the given level, land today |
| 64 | | | land in 1318, water today |
| 128 | | | fen (not used in these files) |

Canals have 8 and 64 together: land in 1318, a canal today.

| File | Version | Units per degree | What differs |
| --- | --- | --- | --- |
| `lakes-glo90-2.bin` | 2 | 2400 | outlines lie half a source cell (1/2400° north-south) too far south and east |
| `lakes-glo90-3.bin` | 3 | 2400 | as 2; a lake's parts now meet at tile edges |
| `lakes-glo90-4.bin` | 4 | 2400 | as 3; joined lakes with different levels are separate |
| `lakes-glo90-5.bin` | 5 | 4800 | as 4; outlines are in the right place |
| `rivers-outline-glo90-4.bin` | 4 | 24000 | half a source cell too far south and east |
| `rivers-outline-glo90-5.bin` | 5 | 24000 | in the right place |
| `works-1318-2.bin` | 3 | 2400 | |
| `works-1318-3.bin` | 4 | 4800 | the canals and the areas with flag 4 are in the right place; in `-2` they lie half a source cell too far south and east |
| `works-1318-4.bin` | 5 | 4800 | all areas of `-3`, then more lakes of 1318 after them in each tile |

Read the units from the header; do not assume them. Readers: [LakeOutlines.cs](../src/Lakes/Core/LakeOutlines.cs),
[RiverOutlines.cs](../src/Rivers/Core/RiverOutlines.cs), [Works1318.cs](../src/Works1318/Core/Works1318.cs).

## River courses

`rivers.bin` (EMRV, version 2) holds the courses of the world's rivers: 619,723 reaches. `rivers-glo90.bin` has the same reaches, laid on the valley floors of
the GLO-90 heights.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMRV |
| 4 | i32 | version, 2 |
| 8 | i32 | number of reaches |
| 12 | brotli | to the end of the file |

After unpacking, for each reach:

| Type | Field |
| --- | --- |
| f32 | mean flow in m³/s |
| i32 | number of the reach it flows into, -1 for none (not in version 1). It is always a later one. |
| i32 | number of vertices `n` |
| n vertex records | f32 **longitude**, f32 latitude, i16 level in metres, u8 lake mark: 1 if the point is held at the level of a lake or the sea (not in version 1) |

So a vertex record is 11 bytes, and it has no width. Only in arms files of version 2 (below) it has a 12th byte, a `u8` **width**: half the river's width in
units of 5 m, 0 for unknown, 255 for 1,275 m or more.

The vertices go downstream. Reader: [RiverNetwork.cs](../src/Rivers/Core/RiverNetwork.cs).

The three pairs of snap and arms files change `rivers-glo90.bin`. Use files of one pair together: first the snap file, then the arms file of the same number.
The result is a **course list**, and other files name the reaches by their number in it. Those files store a **course key** to say which list they mean:

| Snap and arms files | Reaches in the list | Course key | Used by |
| --- | --- | --- | --- |
| `-snap.bin`, `-arms.bin` | 623,995 | `9573d2e3e5bfbb59` | `dams-glo90-1.bin` |
| `-snap-2.bin`, `-arms-2.bin` | 624,024 | `9693b65a3a265a62` | `dams-glo90-2.bin`, `-3.bin`, `rivers-flow-glo90-1.bin`, `rivers-nonperennial-2.bin` |
| `-snap-3.bin`, `-arms-3.bin` | 624,037 | `33db5a66e690d520` | `dams-glo90-4.bin`, `rivers-flow-glo90-2.bin`, `rivers-nonperennial-3.bin` |

You can check your own list with the key. It is the 64-bit FNV-1a hash (start 14695981039346656037, for each byte: XOR, then multiply by 1099511628211) of:
`i32` number of reaches; for each reach `f32` flow, `i32` next, `i32` number of vertices; for each vertex `f32` longitude, `f32` latitude, then the level as 4
bytes: the two bytes of the `i16` as they are in the file, read as a `u16`, then two zero bytes. So -5 is `FB FF 00 00`.

### Snap files

`rivers-glo90-snap.bin` (EMRP, version 1), `-snap-2.bin` and `-snap-3.bin` (both version 2): courses moved onto the river water of the GLO-90 water mask.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMRP |
| 4 | i32 | version |
| 8 | i32 | number of reaches in `rivers-glo90.bin` |
| 12 | i32 | number of moved reaches `m` |
| 16 | u64 | first 8 bytes of the SHA-256 of `rivers-glo90.bin` |
| 24 | u64 | the same for the result; the arms file repeats it |
| 32 | i32 | version 2 only: reaches that only get widths, `w` |
| 36 | i32 | version 2 only: steps per degree, 65536 |
| 32 or 40 | brotli | to the end of the file |

Version 1 after unpacking: `m` varints (reach numbers as steps), then `m` whole reaches as in `rivers.bin`: `f32` flow, `i32` next reach, `i32` `n`, then `n`
vertex records of 11 bytes, without widths. They replace the old ones.

Version 2 after unpacking:

1. `m` varints: numbers of the moved reaches, as steps.
2. `w` varints: numbers of the reaches that only get widths, as steps.
3. `m` varints: number of vertices `n` of each moved reach. Its flow, its next reach, and the position and lake mark of its first and last vertex stay as in
   `rivers-glo90.bin`.
4. Longitudes of all moved reaches, one reach after another: `n - 2` zigzag varints for the vertices between the ends. Each reach starts from
   `floor(longitude of its first vertex * 65536)`; add the steps and divide by 65536. Store the result as `f32`.
5. Latitudes in the same way.
6. Levels: for each moved reach `n - 1` zigzag varints, steps from the level of its first vertex, which stays.
7. Lake marks: for each moved reach `n - 2` x `u8`, for the vertices between the ends.
8. Widths: for each moved reach `n` x `u8`, half the width in units of 5 m as above.
9. Widths of the `w` other reaches: one `u8` for each vertex the reach has in `rivers-glo90.bin`.

Reader: [WaterOverlays.cs](../src/Rivers/Core/WaterOverlays.cs).

### Arms files

`rivers-glo90-arms.bin` (EMRA, version 1), `-arms-2.bin` and `-arms-3.bin` (both version 2): side arms round river islands.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMRA |
| 4 | i32 | version |
| 8 | i32 | number of reaches in `rivers-glo90.bin` |
| 12 | i32 | number of arms `a` |
| 16 | i32 | number of reaches that are cut `s` |
| 20 | u64 | the snap file's result (its field at offset 24) |
| 28 | u64 | first 8 bytes of the SHA-256 of the result |
| 36 | brotli | to the end of the file |

After unpacking: for each of the `s` cut reaches a varint step of its number, a varint number of cuts `c`, and `c` varints: the vertices where it is cut, as
steps from 0. Then `a` reaches, the arms: `f32` flow, `i32` next reach, `i32` `n`, then `n` vertex records. A record is 11 bytes in file version 1, and 12 bytes
(with the width) in file version 2.

To build the new list: the arms come first. Then comes each old reach in order; a cut reach becomes `c + 1` reaches that share the vertex at each cut. They keep
the flow of the old reach, and each flows into the next. The "next" numbers of the old reaches must be changed to the new number of the first part of the old
target. The "next" numbers of the arms already are numbers in the new list. Reader: [WaterOverlays.cs](../src/Rivers/Core/WaterOverlays.cs).

### Dry rivers

`rivers-nonperennial-2.bin` and `-3.bin` (EMNP, version 2 and 3, same layout): which rivers stop flowing in a normal year.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMNP |
| 4 | i32 | version |
| 8 | u64 | course key |
| 16 | i32 | number of reaches |
| 20 | brotli | one u8 for each reach, to the end of the file |

Values: 0 flows all year, or not known; 1 dry for 1 to 29 days a year; 2 dry for 30 days or more. Reader:
[NonPerennialData.cs](../src/Rivers/Core/NonPerennialData.cs).

## River flow

`rivers-flow-glo90-1.bin` and `-2.bin` (EMFL, version 1 and 2, same layout): how fast and where the water moves inside the wide rivers.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMFL |
| 4 | i32 | version |
| 8 | i32 | tile size in degrees, 1 |
| 12 | i32 x 2 | tiles across 360, tiles down 180 |
| 20 | u64 | course key |
| 28 | i32 | offset of the new river ends (below) |
| 32 | | [one-degree tile table](#one-degree-tile-table) |

State: 255 no data, 0 no flowing water, 1 has flow. Only state 1 has an index entry.

A tile after unpacking: `i32` height `h` (1200), `i32` width `w` (1200, 800, 600 or 400, as [GLO-90](#glo-90-heights) has), then `h * w` x `u8` speed in cm/s,
then `h * w` x `u8` direction. Row 0 is in the north. Speed 0 is no flow. The direction is in 1/256 of a full turn, anticlockwise from east: 0 east, 64 north,
128 west, 192 south.

In version 2 the cell (i, j) is centred on latitude `south edge + 1 - i/h`, longitude `west edge + j/w`. In version 1 it is centred half a cell further south
and east.

At the offset of the new river ends, not packed, to the end of the file: `i32` count; for each `i32` reach number, `i32` the vertex after which the new end
starts, `i32` number of points, and for each point `f32` **latitude**, `f32` longitude. These lead some rivers to the sea through their own water. Reader:
[RiverFlow.cs](../src/Rivers/Core/RiverFlow.cs).

## Streams

`streams-glo90-1.bin` (EMST, version 1): streams with a mean flow of 1 to 20 m³/s, as lines with levels.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMST |
| 4 | i32 | version, 1 |
| 8 | i32 | units per degree, 100000 |
| 12 | i32 | tile size in degrees, 1 |
| 16 | i32 x 2 | tiles across 360, tiles down 180 |
| 24 | | [one-degree tile table](#one-degree-tile-table) |

State: 0 no data, 1 has data. Only state 1 has an index entry.

A stream system is stored whole, in the tile where it ends. Its lines can run far outside that tile. A tile after unpacking:

1. Varint number of systems. For each system: varint how it ends (0 the data stops, 1 a large river, 2 the sea or an inland sink), varint number of reaches. For
   each reach:
   - varint flow in 0.01 m³/s;
   - varint: 0 if it is the last, else 1 + the number, within the system, of the reach it flows into;
   - varint number of vertices `n`;
   - `n` pairs of zigzag varints (x step east, y step north) in units; each reach starts from the tile's south-west corner;
   - `n` zigzag varints: levels in metres as steps from 0.
2. Varint number of other tiles whose systems reach into this tile. For each, two zigzag varints: how many tiles to the east and to the north that tile is.

Reader: [StreamData.cs](../src/Streams/Core/StreamData.cs).

### Stream heads

`stream-heads-1.bin` (EMSH, version 1): 3,040,058 cells where the smallest streams that flow all year start.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMSH |
| 4 | i32 | version, 1 |
| 8 | i32 | cells per degree, 240 |
| 12 | i32 | number of heads `n` |
| 16 | i32 | lowest flow class in the file, 40 |
| 20 | i32 | classes for each doubling of the flow, 8 |
| 24 | brotli | to the end of the file |

After unpacking:

1. 64,800 varints: the number of heads in each 1° tile. **Here row 0 is in the north**, column 0 at 180° W.
2. `n` varints: cells, tile after tile. The first of a tile is the cell itself, the others are steps. Cell = `row * 240 + column` in the tile, from its
   north-west corner.
3. `n` x `u8` flow class: `0.001 * 2 ^ (class / 8)` m³/s.

Reader: [StreamHeads.cs](../src/Streams/Core/StreamHeads.cs).

## Beaches

`shores-osm-1.bin` (EMSH, version 1): beaches from OpenStreetMap and their material, on cells of 6″.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMSH |
| 4 | i32 | version, 1 |
| 8 | i32 | cells per degree, 600 |
| 12 | i32 | number of tiles |
| 16 | 12 bytes x tiles | i16 south edge, i16 west edge, i32 offset, i32 length |

Each tile is one brotli stream of 600 x 600 x `u8`, row 0 in the north: 0 no beach, 1 sand, 2 gravel, 3 mixed, 4 rock, 5 mud, 6 beach of unknown material.
Reader: [ShoreMaterialData.cs](../src/Land/Core/ShoreMaterialData.cs).

## Lake depths and levels

Both formats belong to one exact lake file. Their headers store the size and SHA-256 of `lakes-glo90-5.bin`.

`lake-depths-1.bin` and `lake-depths-2.bin` (EMLD, version 1 and 2): depths of lakes.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMLD |
| 4 | i32 | version |
| 8 | i32 x 2 | tiles across 360, tiles down 180 |
| 16 | i64 | size of the lake file in bytes |
| 24 | 32 bytes | SHA-256 of the lake file |
| 56 | brotli | to the end of the file |

After unpacking: varint number of tiles. For each tile: varint step of the tile number (as in the lake file, row 0 in the south), varint number of lakes. For
each lake: varint step of its place in the tile of the lake file (from 0 in each tile), varint depth far from the shore in 0.1 m, varint size in 10 m (area /
shore length), `u8` flags (1: `terrain.bin` has the real lake bed), and in **version 2 only** a varint outflow in 0.1 m³/s. Reader:
[LakeDepthData.cs](../src/Lakes/Core/LakeDepthData.cs).

`lake-course-levels-1.bin` (EMLC, version 1): which lake level a point of a river course has.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMLC |
| 4 | i32 | version, 1 |
| 8 | i32 | number of points |
| 12 | i64 | size of the lake file in bytes |
| 20 | 32 bytes | SHA-256 of the lake file |
| 52 | brotli | for each point f32 latitude, f32 longitude, i32 level in 0.1 m; to the end of the file |

Reader: [LakeCourseLevels.cs](../src/Lakes/Core/LakeCourseLevels.cs).

## Dams

`dams-glo90-1.bin` to `-4.bin` (EMDM, version 1 to 4, same layout): new heights for GLO-90 cells where modern dams and reservoirs are, and lower river levels
through them.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMDM |
| 4 | i32 | version |
| 8 | i32 | number of 1° tiles |
| 12 | u64 | course key |
| 20 | i32 | number of river levels `k` |
| 24 | 16 bytes x tiles | i16 south edge, i16 west edge, i32 columns in the tile, i32 offset, i32 length |

Each tile is one brotli stream: varint `n`; `n` varints of cell gaps: cell = cell before + 1 + gap, starting from -1; then `n` zigzag varints, steps of the
height in metres, starting from 0. The sum is the **new height**, not the change. Cell = `row * columns + column`, on the grid of the [GLO-90
tile](#glo-90-heights).

After the last tile, to the end of the file, is one brotli stream with the `k` river levels. For each: a varint `gap`. If `gap > 0`, the reach number goes up by
`gap` and a varint gives the vertex. If `gap = 0`, the reach is the same and the vertex goes up by 1 + the next varint. Then a zigzag varint with the level in
metres (not a step). Reach numbers start from 0. They are numbers in the [course list](#river-courses) with the file's course key. The level is used only where
it is lower than the old one.

The versions differ only in the data: 3 and 4 take out more reservoirs than 1 and 2, and only 4 was made with the heights in their exact place (1 to 3 are half
a cell off). Reader: [DamRemoval.cs](../src/Elevation/Core/DamRemoval.cs).

## GLO-90 heights

One `.egl` file (EGLO) holds the Copernicus GLO-90 heights of one degree. The name is the south-west corner: `N60E006.egl`, `S81E072.egl`. Degrees without land
have no file.

| Type | Field |
| --- | --- |
| 4 letters | EGLO |
| u8 | format, 1 |
| u8 | source, 1 for GLO-90 |
| u16 | converter version, 1 |
| i16 | south edge |
| i16 | west edge |
| u16 | columns |
| u16 | rows, 1200 |
| i16 | lowest height |
| i16 | highest height |
| i64 | size of the source file in bytes |
| u8 | length of the source file's ETag |
| ASCII | the ETag |
| u64 | 64-bit FNV-1a hash of the heights, as little-endian i16 (constants as [above](#river-courses)) |
| i32 | length of the packed data |
| brotli | to the end of the file |

After unpacking: `columns * rows` low bytes, then as many high bytes, of zigzag `u16` residuals. Height = residual + median edge guess. That is [predictor
3](#predicted-planes) with neighbours outside the tile as 0, which gives the same as the edge rules there. Heights are whole metres. 0 is the sea (and land at
exactly 0 m).

Rows go from north to south. A height is the height **at a point**, not of a cell: row `r`, column `c` is at latitude `south edge + 1 - r / rows` and longitude
`west edge + c / columns`. So row 0 lies on the north edge and column 0 on the west edge. The south and east edges are in the next tiles.

| Edge nearer the equator | 0° to 49° | 50° to 59° | 60° to 69° | 70° to 79° | 80° to 84° | 85° to 89° |
| --- | --- | --- | --- | --- | --- | --- |
| Columns | 1200 | 800 | 600 | 400 | 240 | 120 |

Reader: [DemTiles.cs](../src/Elevation/Core/DemTiles.cs).

### Lists of the tiles

`glo90-tiles.bin` has no header. It is a bitmap of 360 x 180 bits, 8,100 bytes: which tiles exist (26,475). Index = `(89 - south edge) * 360 + west edge + 180`,
so row 0 is in the north. The bit is `128 >> (index % 8)` of byte `index / 8`.

`glo90-heights.bin`:

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EGLH |
| 4 | u32 | version, 1 |
| 8 | u32 | number of tiles, 26475 |
| 12 | 8 bytes | first 8 bytes of the SHA-256 of `glo90-tiles.bin` |
| 20 | u64 x tiles | for each tile in the order of the bitmap, the FNV-1a hash that its `.egl` file also has |

Reader: [Glo90Heights.cs](../src/Elevation/Core/Glo90Heights.cs).

## Coarse heights

`glo90c-index.bin` and `glo90c-1.bin` to `-4.bin` hold the mean land heights on a grid of 24″ (about 740 m), and how rough the ground is on a grid of 72″.

**The index** (EGCI): 4 letters, `u8` version 1, then from offset 5 one brotli stream:

| Type | Field |
| --- | --- |
| u8 | number of part files |
| u16, UTF-8 | length of a note, the note |
| u16 | height grid: rows per degree, 150 |
| 180 x (u16, u16) | for each degree of latitude from 90° S: columns of the GLO-90 tiles, columns of this grid |
| u8 | number of height ranges |
| (f32, f32) x ranges | start of the range in metres, step in metres |
| u16 | number of height codes |
| u8 x 3 | predictor (2), context rule (1), shift (5) |
| u8, i16 x 5 | number of weights (5), the weights: 36, -15, 14, -9, -12 |
| u16 | roughness grid: rows per degree, 50; 0 if there is no roughness. Then the next three fields are missing. |
| 180 x (u16, u16) | the same as for the height grid |
| u8 | number of roughness values |
| f32 x values | roughness of each code, in metres |
| i32 | number of tiles |
| 17 bytes x tiles | i16 south edge, i16 west edge, u8 part file (from 1), i32 offset in that file, i32 height bytes, i32 roughness bytes |

**A part file** (EGCP) has a header of 8 bytes: 4 letters, `u8` version 1, `u8` number of the part, two bytes 0. The tiles follow. The roughness bytes of a tile
come straight after its height bytes.

A tile has rows per degree x columns cells, row 0 in the north. Its cell (r, c) is centred on latitude `south edge + 1 + 1/2400 - (r + 0.5) / rows`, longitude
`west edge - 0.5 / GLO-90 columns + (c + 0.5) / columns`.

**From code to metres.** Range 0 starts at code 0. Range `s` starts at code `start(s-1) + (metres(s) - metres(s-1)) / step(s-1)`. In a range, height =
`metres(s) + (code - start(s)) * step(s)`. In the present files the steps are 1 m from -512 m, 2 m from 64 m, 4 m from 256 m and 8 m from 1,536 m. A cell
without land has no height. A roughness code is a place in the table of roughness values.

**The coder** is an adaptive binary range coder. All counters are unsigned; `code` and `range` have 32 bits; bytes past the end of the data are 0:

```
start:   range = 0xFFFFFFFF; code = the first 5 bytes, each shifted in from the right (the first one drops out)
bit(p):  bound = (range >> 12) * p
         if code < bound:  range = bound;                        p = p + ((4096 - p) >> shift);  result 0
         else:             code = code - bound; range = range - bound;  p = p - (p >> shift);    result 1
         while range < 2^24:  range = range << 8;  code = (code << 8) | next byte
```

Every `p` is a probability that the coder keeps and changes. At the start of each tile's heights, and again at the start of its roughness, all are 2048. These
are needed: `zero[20]`, `sign[20]`, `len[20][20]`, `first[20][20]`, `second[20][20]`, `low[20][20]` and `mask[16]`.

The **heights** of a tile: byte 0 is 1 if all cells are land. The coder starts at byte 1. For each cell, row by row, with `v` the codes so far and `err` the
sizes of the residuals so far (0 outside the tile):

1. If not all cells are land: `m` = 1 if the west cell is land + 2 if north + 4 if north-west + 8 if north-east (0 for those outside the tile). If
   `bit(mask[m])` is 0, the cell has no land: set `v` to the median edge guess (predictor 3, 0 outside the tile), `err` to 0, and go to the next cell.
2. The guess. In rows 0 and 1, columns 0 and 1 and the last column: the median edge. Else, with predictor 2:
   `w + ((36*(n-w) - 15*(nw-w) + 14*(ne-w) - 9*(ww-w) - 12*(nn-w) + 32) >> 6)`, with the weights of the index; `ww` is two cells west, `nn` two cells north.
   Predictor 1 is `w + n - nw`, predictor 0 always the median edge.
3. The context. `a = 2*(err west + err north) + err north-west + err north-east`. If the context rule is 1 and the cell is not in row 0, column 0 or the last
   column, add `|w-nw| + |n-nw| + |ne-n|`. Then `a = a >> 1`. If `a < 2` the context `x` is `a`. Else `b = floor(log2(a))` and
   `x = min(19, 2*b + ((a >> (b-1)) & 1))`.
4. The residual. If `bit(zero[x])` is 0 it is 0. Else read `bit(sign[x])` (1 is negative). Count `k`: start at 0, and while `k < 19` and `bit(len[x][k])` is 1,
   add 1. Then the size starts as 1, and for `i` from `k-1` down to 0 becomes `size * 2 + bit(p)`, where `p` is `first[x][k]` for `i = k-1`, `second[x][k]` for
   `i = k-2`, and `low[k][i]` for the rest.
5. `v = guess + residual`, and `err` is the size of the residual.

The **roughness** works the same way with three differences: the coder starts at the first roughness byte, there is no land test, and the guess is always the
median edge.

Reader: [CoarseElevation.cs](../src/Elevation/Core/CoarseElevation.cs).

## Ground layers

An `.egt` file is one tile (EGT1). An `.egts` file holds many: the letters EGTS, `u32` number of tiles, then for each a `u32` length and a whole EGT1 tile.

An EGT1 tile: the letters EGT1, `u32` length of the JSON text, the JSON text in UTF-8, then one **zlib** stream to the end of the tile.

| JSON key | Meaning |
| --- | --- |
| `name`, `source`, `licence` | text |
| `west`, `north` | the north-west corner, degrees |
| `step` | size of a cell in degrees |
| `nx`, `ny` | columns and rows |
| `fields` | list of the layers, in the order they are stored |
| `fields[].name` | name of the layer |
| `fields[].type` | `u8`, `u16`, `i16` or `f32` |
| `fields[].nodata` | raw value that means no data; a text means that NaN is no data |
| `fields[].scale`, `offset` | first step: value = raw x scale + offset (1 and 0 if missing) |
| `fields[].curve` | second step, after scale and offset: with `log1p` the real value is `exp(value) - 1` |
| `fields[].interp` | `linear` for amounts, `category` for classes |
| `fields[].legend` | for classes: the raw value is the place in this list, from 0 |

After unpacking, the layers follow one another, each `nx * ny` values from the north-west corner. The cell (row j, column i) covers longitude `west + i * step`
to `west + (i+1) * step` and latitude `north - j * step` down to `north - (j+1) * step`. Places without a tile have no data. Tiles of the world files are 10°
wide and high.

| File | Cell | Area | Layers |
| --- | --- | --- | --- |
| `baltic-basement.egt` | 0.05° | 20 to 29° E, 53.5 to 60° N | `basement_m` depth to the basement rock, m |
| `baltic-emodnet-seabed.egt` | 0.01° | the same | `seabed` class |
| `baltic-soilgrids.egt` | 0.01° | the same | `soil_group` class, `clay_pct` %, `ph` |
| `europe-igme5000.egt` | 0.05° | the same | `subcrop` age class, `subcrop_lith` rock class |
| `latvia-quaternary.egt` | 0.01° | 20.8 to 28.4° E, 55.5 to 58.2° N | `quaternary_m` depth of loose ground, m |
| `sgu-shoreline-1.egt` | 0.05° | 3° W to 36° E, 52 to 73° N | `shoreline_m` height of the highest shore line since the ice age, m |
| `global-chorlton.egts` | 1/30° | world | `bedrock_era`, `bedrock_class` |
| `global-crust1.egt` | 1° | world | `basement_m` thickness of the sediments, m |
| `global-glaciation.egts` | 1/30° | north of 30° N | `glaciation`: the last ice age (`lgm`) or only older ones (`older`) |
| `global-glaciation-mountains.egts` | 1/30° | mountains | `mountain_glaciation`, the same classes |
| `global-glaciation-patagonia.egts` | 1/30° | Patagonia | `patagonian_glaciation`, the same classes |
| `global-glaciation-tasmania.egts` | 1/30° | Tasmania | `tasmanian_glaciation`, the same classes |
| `global-gum.egt` | 0.5° | world | `cover_unit` class of loose ground |
| `global-permafrost.egts`, `global-permafrost-30s.egts` | 1/30°, 1/120° | north of 20° N | `permafrost_pct` chance of permafrost, % |
| `global-provinces.egts` | 1/30° | world | `province`, `last_orogen`, `crust_type` classes |
| `global-rock-30s-1.egts` | 1/120° | world | `litho`, `macro`, `bedrock` rock classes, `source` map class |
| `global-shangguan.egts`, `global-shangguan-30s.egts` | 1/30°, 1/120° | north of 60° S | `quaternary_m` depth of loose ground, m (the 1/120° file with the `log1p` curve) |
| `global-soilgrids.egts` | 1/30° | north of 60° S | `soil_group` class, `clay_pct` %, `ph` |
| `global-soilgroup-30s.egts` | 1/120° | north of 60° S | `soil_group` class |

Reader: [GroundTile.cs](../src/Ground/Core/Data/GroundTile.cs).

## Floodplains

`floodplains.bin` (EFP1, version 1): how high river floods rise **in dry land**, on cells of 1/240° (15″). Only blocks with floods are stored.

This is a model, not a map of measured floods, and not a map of all floodplains. It has only rivers of 10 m³/s or more, with at least 10 m³/s of that from moist
lands, and only where they run through dry land (aridity index below 0.3). Examples are the Nile, Mesopotamia and the Indus. Rivers in moist land, such as the
Rhine, the Amazon, the Ganges delta and the lower Mississippi, have no blocks. No block does not mean that a place has no floods.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EFP1 |
| 4 | i32 | version, 1 |
| 8 | i32 | cells per degree, 240 |
| 12 | i32 | block side in cells, 16 |
| 16 | i32 | number of blocks `n` |
| 20 | deflate | to the end of the file |

After unpacking: `n` x `i32` block numbers, rising: `block row * 5400 + block column`, row 0 in the north, column 0 at 180° W. Then for each block 256 x `u16`,
its cells row by row as steps from the cell before; each block starts from 0 and the sums wrap at 65,536. Value 0 is no flood. Otherwise the level of the flood
water is `(value - 1) / 10 - 1000` metres above the sea. Reader: [FloodplainGrid.cs](../src/Ground/Core/FloodplainGrid.cs).

`great-floodplains.bin` (EFR1): where the natural floodplains of great rivers lie, **in dry and in moist land**, on the same cells, without heights. It has rivers of
500 m³/s or more, in warm and temperate land only (the mean of the year's and the warmest month's temperature is 10 °C or more), so not the Ob, the Lena or the Yukon.
It is a model from heights and rivers too, not a map of measured floods. Nine tenths of it lie within 40 km of their river, all of it within 100 km. After the 4 letters EFR1 and an `i32` number of blocks `n`, one deflate to the end: `n` x `i32`
block numbers as above, then for each block 32 bytes, one bit per cell row by row, the lowest bit first: 1 is floodplain. `flood-reach.bin` has the same layout: the cells
of `floodplains.bin` that have a level. Reader: [FloodReach.cs](../src/Ground/Core/FloodReach.cs).

## Soil site and wetlands

`soil-site.bin` (ESS1), `wetlands.bin`, `wetland-cuts-1.bin` and `wetland-cuts-2.bin` (EWL1) share one layout. There is no version field.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | ESS1 or EWL1 |
| 4 | f64 | west edge, -180 |
| 12 | f64 | north edge, 84 |
| 20 | f64 | cell size in degrees, 0.1 |
| 28 | i32 x 2 | columns 3600, rows 1440 |
| 36 | i32 | number of layers |
| 40 | per layer | u8 length, name in ASCII |
| after the names | deflate | to the end of the file |

After unpacking: the layers one after another, each 3600 x 1440 x `u8`, row 0 in the north.

| File | Layers | Values |
| --- | --- | --- |
| `soil-site.bin` | `grass` grassland soils, `wet` wet soils, `poor` poor soils, `ph` | shares are value / 250; pH is value / 20; 255 is no data |
| `wetlands.bin` | `bog`, `peatforest`, `swampforest`, `marsh`, `mangrove`, `saltmarsh`, `damp` | share of the cell, value / 250; 0 also where there is no data |
| `wetland-cuts-1.bin` | `delta`, `cleared`, `coast` | parts of `marsh` that people had cleared by 1300: in the outlines of large deltas, on flood plains, on coasts; share of the cell, value / 250 |
| `wetland-cuts-2.bin` | `delta`, `cleared`, `coast`, `outline` | the three of `wetland-cuts-1.bin`, and the part of `marsh` that is only the outline of a large delta (GLWD class 30), people or not; worlds with wetland rules 3 |

Readers: [SoilSiteGrid.cs](../src/Ground/Core/SoilSiteGrid.cs), [WetlandGrid.cs](../src/Ground/Core/WetlandGrid.cs).

## Species ranges

`ranges.bin` (ERG1): where 1,053 plants and animals lived around 1318, and the climate they stand. There is no version field.

| Type | Field |
| --- | --- |
| 4 letters | ERG1 |
| i32 | side of a square in cells, 5 |
| f32 x 4 | how softly the four climate limits end: 2.5 °C, 1.5 °C, 0.2, 0.25 |
| i32 | number of species |
| i32 | packed length of the region map |
| deflate | region map: 3600 x 1800 x u16 |
| for all species, one after another | u8 length, key in ASCII; f32 x 8 limits; i32 packed length of the shares; i32 packed length of the allowances |
| then for all species, in the same order | deflate: shares; deflate: allowances (nothing if the length is 0) |
| 32 bytes | SHA-256 of everything before it |

**Region map:** cells of 0.1°, row 0 in the north, column 0 at 180° W. 0 is no region (sea). Other values are the region number + 1.

**Shares:** how much of each piece of land belongs to the species, in fifteenths (0 to 15), 4 bits each, the low half of a byte first. A piece is one region
inside one square of 5 x 5 cells (0.5°). To number the pieces, list all pairs (region, square) that occur in the map and sort them by region, then by square,
where square = `(row / 5) * 720 + column / 5`. All species use the same numbers.

**Limits:** low and high for each of four numbers, all at sea level: temperature of the coldest month (°C), of the warmest month (°C), the natural logarithm of
the aridity index, and the natural logarithm of (rain in the three summer months in mm + 10).

**Allowances:** 180 x 360 x `u8`, cells of 1°, row 0 in the north: by how many quarters of a soft step the limits are wider there.

Readers: [SpeciesRanges.cs](../src/Ranges/Core/SpeciesRanges.cs), [SpeciesRange.cs](../src/Ranges/Core/SpeciesRange.cs).

## Ores

`ore-levels-7.bin` (EOL1): what the ground is for each of 53 ores and minerals, on cells of 0.1°. Worlds with real ores read it. No level comes from the four national and continental maps whose makers forbid commercial use (`tools/ore-maps/README.md`). The letters EOL1, `i32` length of the JSON text, the JSON
text, then one brotli stream to the end of the file. The JSON has `rows` (1800), `cols` (3600), `land` (number of land cells), `maps` (the names of the maps,
in order) and `iceLands` (the countries in the second bitmap).

After unpacking: a bitmap of the land cells, 810,000 bytes. Cell `i` is bit `1 << (i % 8)` of byte `i / 8` (**the lowest bit first**), row 0 in the north,
column 0 at 180° W. A second bitmap of the same size follows: the land of Greenland and Antarctica. Then for each map `(land + 3) / 4` bytes: 2 bits for each land cell in order, the lowest bits first. To get the level of a land cell:

```
level = ((west == corner ? north : west) + stored bits) & 3
```

`west`, `north` and `corner` (north-west) are the levels of those cells, 0 for cells that are not land and outside the map. Levels: 0 cannot be here, 1
possible, 2 likely, 3 known.

**`ore-levels-7.bin` is part plausible, not mapped.** Its 2,269,755 land cells are all of Earth's own dry land and the countries of the country map, most lakes
among them. 667,524 cells have rock that nobody has mapped, nearly all under the ice of Greenland and Antarctica. They copy the levels of mapped land elsewhere with
the same kind of crust, and known ground comes over as likely; only their own known places are known. The same holds for 468 islands, 2,447 cells, which copy other
islands. The file does not mark these cells; `rock-unmapped-3.bin`
does. The game reads only the file whose size and SHA-256 it has pinned, and names the file when it finds other bytes. In seven belts of Africa and Arabia the likely ground of some ores is a guess, with the reason beside each: `tools/ore-maps/guessed-belts.json`. The file does not mark those either. The sea and the Caspian Sea are not land.

`ore-directions-3.bin` (EOD1): which way mountain chains and bands of rock run. The letters EOD1, `u16` rows 720, `u16` columns 1440, then from offset 8 one
brotli stream of one `u8` for each cell of 0.25°, row 0 in the north. Direction = value x 0.75 compass degrees (0 to 180); 255 is none.

Reader: [RealOreMaps.cs](../src/RealOres/Core/RealOreMaps.cs).

`rock-unmapped-3.bin` (ERU1): the rock that the game lays where nobody has mapped any (geology rules 7), **plausible, not mapped**. The letters ERU1, `i32` length of the
JSON text, the JSON text, then one brotli stream of one `u8` for each cell of 0.1°, row 0 in the north, column 0 at 180° W. The JSON has `rows` (1800), `cols` (3600) and
`codes`. Values: 0 is the sea, or land where the rock map alone decides; 1 is mapped rock on land beyond the country map or on those islands; `n` from 2 on
is the rock `codes[n - 2]`, a code of `global-rock-30s-1.egts`. Where that map shows bare rock, it wins over this file.

Reader: [UnmappedRock.cs](../src/Geology/Core/Data/UnmappedRock.cs).

## Volcanoes and springs

`geothermal-sites.bin` (EGEO) and `geothermal-osm.bin` (EGOS), both version 1, are not packed. Both start with the 4 letters, `i32` version, `i32` length of a
notice about the sources, and the notice in UTF-8.

A **spring list** is: `i32` count `m`; `m` x (`f32` latitude, `f32` longitude); `m` x `u8` kind.

`geothermal-osm.bin` has one spring list after the notice. `geothermal-sites.bin` has the volcanoes first, then a spring list:

| Type | Field |
| --- | --- |
| i32 | number of volcanoes `n` |
| (f32, f32) x n | latitude, longitude |
| u8 x n | kind |
| n x (i32, UTF-8) | length of the name, name |
| i32 x n | number in the Smithsonian's volcano list |
| u8 x n | shape: 0 composite, 1 shield, 2 caldera, 3 cluster, 4 minor |
| i16 x n | height of the summit in metres |
| u8 x n | 1 if taken as active in the centuries after 1300 |
| u8 x n | magma: 0 not known, 1 basaltic, 2 intermediate, 3 silicic (dacite, rhyolite) |

Kinds: 0 active (erupted in the last 2,000 years), 1 erupted in the last 12,000 years, 2 uncertain, 3 hot spring, 4 geyser. A spring's kind can carry one more bit: 128 not in worlds of
geothermal rules 4 or later, 64 not from rules 5 on, 32 only from rules 5 on. Reader:
[GeothermalSiteFiles.cs](../src/Volcanoes/Core/GeothermalSiteFiles.cs).

## Roads

`roads-1318-*.bin` (EMRD): roads and paths around 1318. `roads-1318-world-9.bin` is the newest. `roads-1318-alps-13.bin` is version 1; `-europe-3`, `-europe-7`,
`-europe-17`, `-europe-21`, `-world-3` and `-world-9` are version 2.

The world files cover 112° W to 141° E and 23° S to 66° N. `-world-9` has roads in 2,639 of the tiles: in Europe, in Africa north of 7° N with a few tiles
further south in the Horn, in the Middle East, in Central, South and East Asia and a little of South-East Asia. In the Americas there are only modelled paths,
in two areas: the Andes and the coast of Peru (23° S to 3° S, 81° W to 68° W, 45 tiles) and the south of North America (31° N to 39° N, 112° W to 84° W, 34
tiles). Mexico, Brazil, Africa south of the equator and Australia have none. An empty tile means that the file knows no road there, not that there was none.

| Offset | Type | Field |
| --- | --- | --- |
| 0 | 4 letters | EMRD |
| 4 | i32 | version |
| 8 | i32 | units per degree, 12000 |
| 12 | i32 x 2 | west edge and south edge of the tile grid, degrees |
| 20 | i32 x 2 | columns and rows of the tile grid, tiles of 1° |
| 28 | i32 x 3 | number of roads, of nodes, of texts |
| 40 | i32 x 3 | packed length of the text block, the node block and the road block |
| 52 | i32, f32 x levels | **version 2 only**: number of detail levels, then each level's scale in metres, finest first |
| next | (i32, i32) x tiles | offset and length of each tile, row by row **from the south-west**; length 0 is an empty tile |
| next | brotli x 3 | the text block, the node block, the road block |
| next | brotli each | the tiles |

- **Text block:** for each text a varint length in bytes, then UTF-8.
- **Node block:** for each node two zigzag varints (steps of longitude and latitude in units from the node before, the first from 0; so the sums are the
  position itself, longitude x 12000 and latitude x 12000, not counted from a tile), varint name (0 for none, else 1 + the text number), `u8` 0 for a junction
  or 1 for a loose end.
- **Road block:** for each road `u8` state, `u8` kind, `u8` rank, `u8` how it is placed (0 road, 1 trail, 2 Roman line), varint source (text number), varint
  name (0 for none, else 1 + the text number).
- **Tile:** varint number of pieces. For each piece:
  1. varint road number; varint start node and varint end node (0 for none, as where the road is cut at the edge of the tile, else 1 + the node number);
  2. varint number of vertices `n`, then `n` pairs of zigzag varints (x step east, y step north) in units from the vertex before, the first from the tile's
     south-west corner;
  3. varint number of river crossings; for each a varint vertex number, `u8` kind of crossing, varint river flow in m³/s;
  4. version 2 only: varint number of runs; for each a varint number of segments and a varint bit set. Bit `k` set means that these segments are drawn at detail
     level `k`. A segment joins two neighbouring vertices, and the runs together cover all `n - 1`.

| Value | State | Kind | Rank | Crossing |
| --- | --- | --- | --- | --- |
| 0 | in use in 1318 | built road | main | bridge |
| 1 | probably in use in 1318 | earth road | secondary | ferry |
| 2 | probably a path by 1318 | track or trail | local | crossing place |
| 3 | route recorded before 1318 | water | | ford |
| 4 | minor route recorded before 1318 | course not recorded | | crossing of a recorded road |
| 5 | road known, course not located | modelled trail | | |
| 6 | out of use before 1318 | | | |
| 7 | first used after 1318 | | | |
| 8 | waterway, ferry, portage or winter road | | | |
| 9 | long-distance route travelled 1325 to 1354 | | | |
| 10 | modelled path | | | |
| 255 | | | | not known |

Reader: [RoadData.cs](../src/Roads/Core/RoadData.cs).

## Examples

Both examples need Python 3 and the `brotli` package (`pip install brotli`).

### Example 1: the height at a place

Usage: `python height.py terrain.bin 27.988 86.925`. This prints `height 7467 m, water level none, flags 0` (the 2′ cell of Mount Everest; see
[Terrain](#terrain)). At 31.5, 35.48 it prints `height -490 m, water level -427, flags 6`: the (made up) bed of the Dead Sea, its water level, and the flags for
a salt lake (2 + 4).

```python
import math, struct, sys
import brotli

def open_tile(data, signature, lat, lon):
    """The unpacked tile that holds a place, the tile's side in cells, and the place's cell in it."""
    assert data[:4] == signature
    version, width, height, side, count = struct.unpack_from("<5i", data, 4)
    row = min(int((90 - lat) * width / 360), height - 1)
    col = int((lon + 180) * width / 360) % width
    tile = row // side * (width // side) + col // side
    offset, length = struct.unpack_from("<2I", data, 24 + 8 * tile)
    block = brotli.decompress(data[offset:offset + length]) if length else None
    return version, block, side, row % side * side + col % side

def undo_steps(residuals, side):
    """value = residual + west + north - north-west, with 0 outside the tile."""
    v = list(residuals)
    for i in range(side * side):
        west = v[i - 1] if i % side else 0
        north = v[i - side] if i >= side else 0
        corner = v[i - side - 1] if i % side and i >= side else 0
        v[i] += west + north - corner
    return v

def metres(q):
    return 50 * math.expm1(q / 700) if q >= 0 else -50 * math.expm1(-q / 150)

path, lat, lon = sys.argv[1], float(sys.argv[2]), float(sys.argv[3])
version, block, side, cell = open_tile(open(path, "rb").read(), b"EMTR", lat, lon)
n = side * side
codes = undo_steps(struct.unpack_from(f"<{n}h", block, 0), side)
level = struct.unpack_from("<h", block, 2 * (n + cell))[0]
flags = block[4 * n + cell]
print(f"height {metres(codes[cell]):.0f} m, water level {'none' if level == -32768 else level}, flags {flags}")
```

### Example 2: undo predicted planes

Usage: `python temperature.py temperature-1318.bin 56.95 24.1`. This prints `year 6.0 C, coldest month -5.0 C, warmest month 17.5 C, at sea level` (Riga).
`undo_planes` works for every block of [predicted planes](#predicted-planes): give it the unpacked block, one letter for each plane (`h` i16, `H` u16, `b` i8,
`B` u8), the width and the height.

```python
import struct, sys
import brotli

def wrap(v, kind):
    """v as an 8- or 16-bit number: b, B, h or H, as in Python's struct."""
    bits = 8 if kind in "bB" else 16
    v &= (1 << bits) - 1
    return v - (1 << bits) if kind in "bh" and v >> (bits - 1) else v

def predict(k, west, north, corner):
    if k == 1: return west
    if k == 2: return north
    if k == 3:
        low, high = min(west, north), max(west, north)
        return low if corner >= high else high if corner <= low else west + north - corner
    if k == 4: return (west + north) >> 1
    if k == 5: return west + north - corner
    raise ValueError(f"unknown predictor {k}")

def undo_planes(block, kinds, width, height):
    """The planes of a block that is already brotli-unpacked; kinds has one letter (b, B, h, H) for each plane."""
    n, at, planes = width * height, 3 * len(kinds), []
    for p, kind in enumerate(kinds):
        k, step, ref = block[3 * p:3 * p + 3]
        if kind in "bB":
            residual = block[at:at + n]
            at += n
        else:
            zigzag = [lo | hi << 8 for lo, hi in zip(block[at:at + n], block[at + n:at + 2 * n])]
            residual = [(z >> 1) ^ -(z & 1) for z in zigzag]
            at += 2 * n
        q = [0] * n
        for i in range(n):
            x, y = i % width, i // width
            if k == 0 or i == 0: guess = 0
            elif y == 0: guess = q[i - 1]
            elif x == 0: guess = q[i - width]
            else: guess = predict(k, q[i - 1], q[i - width], q[i - width - 1])
            q[i] = wrap(guess + residual[i], kind)
        base = planes[ref - 1] if ref else [0] * n
        planes.append([wrap(wrap(a * step, kind) + b, kind) for a, b in zip(q, base)])
    assert at == len(block)
    return planes

path, lat, lon = sys.argv[1], float(sys.argv[2]), float(sys.argv[3])
data = open(path, "rb").read()
assert data[:4] == b"EMTP"
version, width, height, side, count = struct.unpack_from("<5i", data, 4)
assert version >> 16 == 1, "not predicted planes"
row, col = int((90 - lat) * width / 360), int((lon + 180) * width / 360)
offset, length = struct.unpack_from("<2I", data, 24 + 8 * (row // side * (width // side) + col // side))
mean, coldest, warmest, has_data = undo_planes(brotli.decompress(data[offset:offset + length]), "hhhB", side, side)
cell = row % side * side + col % side
if has_data[cell]:
    print(f"year {mean[cell] / 10} C, coldest month {coldest[cell] / 10} C, warmest month {warmest[cell] / 10} C, at sea level")
```
