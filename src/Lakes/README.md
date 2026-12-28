# Lakes

Game-free lake and terminal-lake data, world-space outline queries, real-depth records, river-course level corrections and
eased-shore patches. The terrain model consumes these types; this folder does not write game blocks.

## What the player sees

Lakes follow their mapped outlines at their own levels, with beds shaped by measured or area-based depths and nearby land
held above the water. Rivers meet lakes at matching water tops instead of cutting trenches through them. Terminal lakes and
selected lakes of 1318 fill their mapped basins, and eased shores avoid flat plateaux ending in cliffs. In dry land a fresh
lake or pond has a green belt of soil, grass, bushes and trees round it, as a river has; salt lakes, pans and lagoons are bare.

## How, step by step

1. **Read lake outlines** (`LakeOutlineData.Read`): validate the EMLO layout and decode 1° tiles containing lake levels,
   flags and closed rings. `LakeOutlineData.IsExpected` checks the pinned file size and SHA-256 for the saved outline version.
2. **Query water and shores** (`LakeOutlineLayer.At`): project and cache nearby tiles, count ring crossings to find lake
   membership, and measure shore distance in world blocks. Optional predicates filter narrow or off-course pieces; union
   shores suppress edges inside overlapping water. `LakeOutlineLayer.WholeArea` adds matching pieces in neighbouring tiles.
3. **Read real depths** (`LakeDepthData.Read`): decode per-tile lake entries with floor depth, size, bathymetry flag and, in
   layout 2, outflow. `LakeOutlineData.MadeFor` ties the depth file and the course levels to their lake-outline file.
   `LakeDepthData.TryGet` returns one outline piece's record.
4. **Supply an unlisted lake's depth** (`LakeDepthData.MeanDepthForArea`): choose HydroLAKES' median mean depth for the
   lake's area class from `LakeDepthData.AreaDepths`, which is loaded from the embedded table through `TsvTable`.
5. **Align river stations** (`LakeCourseLevels.Read`, `LakeCourseLevels.Apply`): under lake rules 3, read station positions
   and lake levels, verify the matching outline file, set listed course stations to the corresponding river level, and hold
   adjoining upstream and downstream stations so water does not run uphill into or out of a lake.
6. **Read terminal lakes** (`LakeData.Read`): decode terrain-grid patches and lake records with level, seed position, green
   shore reach, revival flag and salt flag. The patches represent filled basins relative to the base terrain grid.
7. **Read eased shores** (`ShoreData.Read`): decode grid patches and per-cell nearness values. Terrain uses those values to
   fade the lake's hold on nearby land instead of applying a uniform three-cell ring.
8. **Read the grid lakes' depths** (`GridLakeDepths.Read`, `GridLakeDepths.At`): under grid lake rules 1, the depth (published
   mean, modelled deepest point) of the lakes the 2′ grid draws whose bed in `terrain.bin` is a formula of the distance to the shore, interpolated between
   cells and 0 elsewhere. The grid draws every lake with included or built-in heights, and the salt lakes and lakes where
   rivers end in every world. `GridLakeShore.Blocks` gives the distance to their shore for the slope of the bed.

9. **Fresh or salt** (`SaltLakes.At`): under salt lake rules 1 (decision 0150) the listed lakes with less than half the sea's salt are
   fresh water; the others stay salt, and `SaltLakeLife` keeps the sea's plants and fish out of all but the Caspian and two lagoons.
10. **A green belt round fresh lakes** (`LakeBelt.At`, under lake belt rules 1 and 2, decision 0157): whole for 8 blocks from the shore, eased out over 20 more, its border wandering by up to 8 blocks. The
    distance is `LakeOutlineLayer.Nearest`'s, to the outlines themselves, so a pond a few blocks wide has its belt at every scale and nothing depends on the order in which land is made.
    `LakeBelt.Farther` says which lakes have one: not those the outlines call salt, those within 2 m of the sea's level without a known outflow, or those too small to show water. `SaltLands.Share` takes the
    belt away where salt pans and salt lakes are mapped. In land without soil its soil thins out over whole, poor and barren (`AridGround`), and under rules 2 its grass too, in tufts and gaps, with a border that wanders farther the farther it is out (`LakeBelt.SoilShare`). Each block of ground more than 3 above the water counts as 2 farther away. No belt in the driest deserts, and it eases out where it rains enough.
    `TerrainModel.RiverBeltWeight` puts it together with the rivers' and the terminal lakes' belts, so soil, forest, shrubs, plants, animals and the climate map follow it as they follow those.

## Data and limits

- `LakeOutlineData.FileVersion` is 5. The current `lakes-glo90-5.bin` comes from Copernicus GLO-90's water-body mask north of
  60°S, uses 4,800 vertex units per degree and follows the pixel-is-point height grid. Reservoirs, glacier lakes and Earth's
  separately handled salt and terminal lakes are excluded. The file is supplied with the GLO-90 data.
- `earthdata/lake-depths-1.bin` and `earthdata/lake-depths-2.bin` use HydroLAKES mean depths and ETOPO 2022 bathymetry.
  `LakeDepthData.LayoutVersion` is 2. Lake rules 1 select the first file; rules 2 and 3 select the second.
- `earthdata/grid-lake-depths-1.bin` (`GridLakeDepths.FileVersion` 1, decision 0126, `tools/bake_grid_lake_depths.py`) has 2,512
  lakes from HydroLAKES mean depths, and the 18 terminal lakes from ETOPO's basins. Lakes whose floor ETOPO has (the
  Caspian, Baikal, the Great Lakes) have no depth in it. It also has each lake's outflow, so that a lake lies a
  block deeper than its river; salt lakes have none.
- `data/lake-area-depths-1.tsv` supplies mean depths of 3 m below 1 km², 4.2 m below 10 km², 7 m below 100 km² and 12.9 m
  for larger or unbounded areas. These are fallbacks for lakes without a listed record.
- `earthdata/lake-course-levels-1.bin` is version 1 and applies from `LakeCourseLevels.Rules` (3). Its header identifies the
  matching lake outline file.
- `earthdata/lakes-2.bin` holds terminal-lake patches and records in file layout 1. `earthdata/shores.bin` holds eased-shore
  patches and nearness in `ShoreData.FileVersion` 1. Both readers require the base terrain grid width to match.
- `data/modern-reservoirs-1.bin` (`ModernReservoirs`, decision 0156, `tools/ModernReservoirs`): the lakes of outlines 5 that are reservoirs made after 1318 by their code and name in GeoNames, 13,811 that the outlines' own bake
  did not know. Under modern reservoir rules 1 (`EarthParams.ModernReservoirRules`, field 279; new worlds) `LakeOutlineLayer` leaves them out when it decodes a tile; 0 draws them, as in every world made before.
- `data/salt-lands-1.bin` (`SaltLands`, 13 KB, `tools/bake_salt_lands.py`): the saline lakes, salt pans and brackish wetlands of GLWD v2 on a grid of 0.1°, each cell with the eight round it. The outlines call
  salt only the flat water of land with under 250 mm of rain a year.
- `EarthParams.LakeBeltRules` (281): 2 in new worlds with the water mask's lakes, 1 in those made on 26 December 2026; 0 in every world made before, and in worlds with the built-in or included heights, whose lakes are the 2′ grid's.
- `LakeOutlineLayer.ReachFor` scales an 800 m shore reach to 6 through 64 blocks; `LakeOutlineLayer.HoldReach` is 1.5 blocks.
  Decoded tiles are kept up to 64 MB for the lakes, 64 MB for the areas of 1318 and 128 MB for the rivers (`TileCache` with a size); past it those used
  longest ago go. `LakeOutlineLayer.CachedBytes` says what is held. One player's land takes a few MB.
- Outline hits and depth records are queries and preparation data. Bed curves, river troughs and final block columns are in
  the terrain model.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/LakeOutlines.cs` | Lake/works outline format, version identities and tile decoding. |
| `Core/LakeOutlineLayer.cs` | World-space lake membership, shore distance, filtering, caches and whole areas. |
| `Core/LakeDepthData.cs` | Depth-file identities and records, outflows, bathymetry and area-class fallback table. |
| `Core/GridLakeDepths.cs` | Depths of the 2′ grid's lakes with an invented bed: published means, modelled deepest points. |
| `Core/GridLakeShore.cs` | Distance from a place in a grid lake to its shore. |
| `Core/LakeCourseLevels.cs` | Lake-station level file and river-course corrections. |
| `Core/TerminalLakes.cs` | Terminal-lake grid patches and lake metadata reader. |
| `Core/LakeBelt.cs` | The green belt of dry land's fresh lakes: which lakes, how wide, how it ends. |
| `Core/SaltLands.cs` | Where salt pans and salt lakes lie. |
| `Core/ModernReservoirs.cs` | The reservoirs made after 1318 that a world leaves out of the outlines. |
| `Core/SaltLakes.cs` | Which salt lakes are fresh water in the game, and which are as the sea. |
| `Core/LakeShores.cs` | Eased-shore grid patches and nearness reader. |

`tests/DataReadersTests` checks depth and course-level files against lake outlines 5, the modern reservoirs at 13 places (`ReservoirChecks.cs`) and the green belt at nine real lakes (`LakeBeltPlaces.cs`);
`tests/FloodplainTests` checks the belt's rules on lakes made by hand (`LakeBeltChecks.cs`); `tests/DataTablesTests` checks the
area-depth table. `tests/GridLakesTests` checks the grid's lakes, their shores and the rock reference.
`tests/EarthMapTests` exercises lake terrain, and the K3 ruler's M5 checks outline-layer factories and queries (`tests/Ruler/K3.md`).
