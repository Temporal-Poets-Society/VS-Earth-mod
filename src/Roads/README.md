# Roads

Earth's roads of 1318: the roads that were in use around 1318, laid as stone paths on the generated land, with stone
bridges where a bridge really stood. The game-free code (the road file, the rules, the courses, the bridges, World Map's
read) is in `Core/`; the pass that writes the blocks into chunks is beside it. Decision 0110
(`docs/decisions/0110-roads-of-1318.md`) is the design; the audit of this code is SU-0013's A12 (the suite's code audit of
November 2026).

## What the player sees

- Roads of stone path (`game:stonepath-free`, its snowy form under snow) along the recorded and modelled courses of 1318:
  built roads 4 blocks wide on main roads and 3 elsewhere, earth roads, tracks and trails 3 blocks. Water routes and
  roads first used after 1318 are not laid.
- A road level across its width that follows the ground smoothly: short rises and dips flattened, at most one block
  between neighbouring stations, a stone-path stair on the higher column of a one-block step where the road lies at its
  course's height (a column raised for water beside it or for a bridge's approach gets none); banks beside it cut or
  filled to a slope of one block per block, air under it filled, cave mouths under it closed.
- Knots and sharp short corners straightened, and roads moved a few blocks off water they run along.
- From roads rules 2 on no road block in any water: the road comes down to a stream's top and the stream keeps its
  bed; deeper water has no road unless a bridge crosses it.
- Stone bridges only where the road file records a bridge: on the grid, of a local rock (aged stone bricks, cobblestone
  stairs and slabs), with arches of up to 12 blocks on piers, at least 4 blocks over the highest water, raised approaches
  and parapets.
- Under roads rules 4 a bridge is straight from end to end: deck and both ramps on one line, at most 45 degrees off square
  to the river, up to 48 blocks from the recorded spot. The roads bend on dry land to meet it and leave its ramps straight
  on. Where a road never changes banks, or no straight bridge has room, there is none and the road stops at the water. In
  worlds of rules 1 to 3 the ramps follow the road's bends.
- Under roads rules 5 a side road that ends on another road reaches it, level with it. In worlds of rules 1 to 4 about half
  of these ends stop beside the road, mostly by 1 to 4 blocks.
- No tree trunk on or right beside a road, no vanilla pond starting near one, no structure or village building on one,
  from rules 3 on no hot spring whose pool reaches one; plants scattered onto road columns removed.
- Meadows along the roads (with Earth's forest): grazers keep a belt open along the recorded courses.
- World Map draws the roads: as laid when zoomed in, as recorded when zoomed out.
- Options, at world creation only: Roads of 1318 (all, half, few or none; a server's older keys give any share from 25 to 100 %), Width of
  meadows along roads (0 to 300 %).

## How, step by step

1. **The world's choice** (`WorldParamsBuilder.RoadFileFor`): a new world with roads on gets the newest pinned road file
   (`RoadData.Newest`) if the data store holds it, the newest rules version (`RoadRules.Version`, 5) and the density
   factor; without the file it gets no roads (rules 0). The world keeps its file and rules for good.
2. **The road file** (`RoadData.Load`): a pinned file (`RoadData.Files`, size and SHA-256 checked) of 1° tiles, each with
   the pieces of roads that cross it, their river crossings and, from format 2, each segment's density levels. A world
   lays the level nearest its own metres a block over its density (`RoadData.LevelFor`, `RoadData.Kept`).
3. **The rules** (`RoadRules.Asset`, `RoadRules.For`): `roads-rules-vN.json` gives the widths and surfaces by kind and
   rank, the road's profile, the guards' distances, the straightening and the bridges' numbers; `RoadRules.Bridges` says
   which crossings get a bridge (only recorded bridges).
4. **The layout** (`EarthModelBuilder.RoadLayout`, the one model builder's, shared with the probes and the ruler): the
   level, then the bridges (`RoadBridges`) and the courses (`RoadCourses`), which keep their recorded line within 4 blocks
   of a bridge (`EarthModelBuilder.ByBridge`). The model's columns come in through `EarthModelBuilder.RoadColumn`, a
   `RoadBridges.ColumnAt`. The meadows along roads get the recorded courses (`EarthModelBuilder.RoadMeadows`).
5. **The courses** (`RoadCourses`), per 1° tile on first use: each piece read and cut into runs at the seam and where the
   world's density leaves a segment out (`RoadCourses.Read`; pieces are joined across tile edges only for a bridge's
   course), each run straightened (`RoadCourses.Straighten`), moved off water (`RoadCourses.KeepOffWater`) and given
   heights (`RoadProfile.Of`). From rules 5 (`RoadRules.JoinRules`) a road keeps the points of its course where other
   roads end (`RoadCourses.EndsOf`), and those roads wait for it and end at its height, level over their last 4 blocks at most
   (`RoadJoins.LayAll`, EA-0356). `RoadCourses.Lay` fills a chunk's cells (`RoadCourses.Cell`): every column whose
   centre lies within a course's half width (`RoadCourses.Reach`) and every column the course passes through, paved over
   trodden, the nearest course's height.
6. **The bridges** (`RoadBridges`), per tile on first use. Rules 4 plan each bridge first and lead the roads to it (next
   section). Rules 1 to 3 shape each recorded bridge crossing on the road's own line (`RoadBridges.Shape`): its span over
   the drawn water, arches and piers (`RoadBridges.PlanArches`, `RoadBridges.ArchSoffit`, `RoadBridges.ArchRise`), deck
   and approaches. A column asks `RoadBridges.Near`,
   `RoadBridges.At` and `RoadBridges.Plan` (a `RoadBridges.ColumnPlan`: what to build from where to where).
7. **Into the chunk** (`RoadPass.For` at world start, then three handlers): `RoadPass.Lay` runs in the terrain pass after
   Earth's surface, vanilla's caves and Earth's known hot springs; Earth's volcano craters and ash come after it (`EarthVolcanoes.Craters`,
   EA-0263): a crater takes the road, ash is gravel that `RoadPass.RestoreSurface` lays the road over again.
   `RoadPass.LayRoads` cuts or raises each road column by the chunk's own heightmap, ground, water, snow and caves, and
   sets the surface, stairs and shoulders; `RoadPass.LayBridges` builds the bridge columns on the chunk's heightmap and
   fluids, of one rock a bridge (`RoadPass.StoneFor`: the geology's rock at the first abutment, else the first rock
   under the column of the chunk made first, kept in the savegame by `BridgeRocks.Of`; a `columnRock` false takes the rules'
   fallback rock instead), and from rules 3 on
   records them in the chunk. Under rules 4 it first digs away the ground that stands in a ramp (`StraightBridge.DugTo`).
   After deposits, ruins, ponds and ash `RoadPass.RestoreSurface` puts back road blocks they overwrote, and from rules 3 on the bridge blocks they wrote soil, gravel or sand over (EA-0290); after the plants `RoadPass.ClearPlants` clears the
   road. The guards (trees, ponds, structures) ask `RoadCourses.Near`, `RoadCourses.Within` and `RoadCourses.Touches`.
8. **World Map** (`RoadMapRead.Segments`, through `EarthWorldGen.MapRoadSegments`): up to `RoadMapRead.LaidUpTo` blocks a
   texel, the courses as laid (`RoadCourses.LaidSegments`), cut where no road is laid (ice, deep water without a bridge);
   above it the recorded courses (`RoadCourses.MapSegments`). It keeps its own courses and bridges, and drops them
   (`RoadCourses.Forget`) when a read fell back to coarse heights.

## Straight bridges (from rules 4), rule by rule

The bridge is placed first, as one straight piece, and then the roads are led to its two ends (its feet). The code is in
`Core/Straight/`. Everything is worked out from the road file and the model's columns. Numbers stand at the top of their
rule, with the reason; those in the rules file (spans, clearance, ramps) stay there. A cost is in blocks of road.

| Rule | Where |
| --- | --- |
| Recorded bridges up to 380 blocks apart along x and z (two plan windows), also through a third, form a group in order of road rank, river flow and position | `BridgePlans.BridgesNearby` |
| A group is planned one bridge after the other; the later ones keep off the earlier ones' bridges and ways and see the roads without what those took off | `BridgePlans.Plan` |
| A recorded bridge within 24 blocks of one already planned gets none of its own | `BridgePlans.SharesBridge` |
| Roads with any recorded crossing of this river within 24 blocks are led to the bridge too | `BridgePlans.Sharing` |
| Of all places the cheapest is taken: near the recorded spot, square to the river, short, with gentle ramps, little new road and no road left unled; the likeliest are tried first, only so many, none beside one already tried | `BridgePlans.BestPlace` |
| The river is the water nearest the crossing, at most 24 blocks off, with all water joined to it | `BridgePlaces.RiverAtCrossing` |
| A bridge may stand on any x or z line within 48 blocks that runs from bank to bank; its deck runs on over dry ground of up to 24 blocks between two arms | `BridgePlaces.PlacesAcrossRiver` |
| Its water is at most three times as wide as at the crossing: a lagoon or the sea is not the river | `BridgePlaces.NotWiderThanRiver` |
| It crosses at most 45 degrees off square | `BridgePlaces.SquareEnoughToRiver` |
| Its feet stand on two banks: no dry walk of less than 2.5 times the distance between its landings joins them, hills not counted | `BridgePlaces.FeetOnTwoBanks` |
| Deck, arches, abutments and both ramps on one line, dry ground under the ramps and 4 level blocks past each foot, no ground more than 2 blocks over the deck | `StraightBridge.Build` |
| Each half of the road takes the cheapest dry way to its foot, leaving its old line at most 140 blocks back. Where that costs the bridge's own road over 100 blocks (turns, slopes and water's edge cost extra), it does not change banks and there is no bridge | `RoadsToFeet.RoadToFoot` |
| A junction (or a town's streets, 12 blocks) that the road reaches before it has a way, or just past the ramp, moves to the foot: every road that met there gets its own way, through at most 6 junctions. A road that only ends there ends at the foot | `RoadsToFeet.JunctionToFoot` |
| If it costs less new road, a junction on dry ground stays and one link leads to the foot from one of the roads that meet there | `RoadsToFeet.JunctionToFoot` |
| A road the bridge would cover is cut there and led round to a foot | `RoadsToFeet.RoadInTheWay` |
| A road that ended on a stretch now taken off gets its own way to a foot | `RoadsToFeet.RoadsThatEndedOnCuts` |
| Two ways to one foot are one road until they part | `NewWays.SharedStart` |
| A way's small steps are drawn as straight stretches where the ground allows, its corners cut | `NewWays.Straightened` |
| A dead end of up to 30 blocks that the move leaves is taken out, also where the road data ends the road: it ends at the foot. A stretch another road ends on stays; a way to a stretch taken off since goes too | `RoadsToFeet.DropDeadEnds` |
| So is a rest of up to 30 blocks between two cuts that no way leads to | `RoadsToFeet.DropShortRests` |
| A way from a foot turns at most 45 degrees a step, climbs at most 2 blocks at once and pays for turns, climbs and the water's edge | `DryWays.Step` |
| Within a road's half width and one column more of water only columns that already carry a road take one | `PlanWindow.TakesRoad` |
| A way starts level with the ramp for 4 blocks and meets its old road at the ground's height there | `NewWays.Draw`, `NewWays.Heights` |
| Between them it follows the ground, at most a block a block, level at its turns | `WayHeights.Of` |

The courses leave out the stretches a plan takes off a road (`BridgePlan.Cut`) and lay its new ways
(`BridgePlan.NewWay`), in every tile they touch. The deck is part of the road's line, without a height of its own, so World
Map shows no gap and trees, ponds and buildings keep off it.

## Why

The courses and the bridges' shapes are worked out from the road file and the terrain model's columns, never from the
chunk being generated, so a road's line and height and a bridge's shape are the same in every chunk they cross and in
every run. Placing them is the chunk's own: the pass reads the chunk's heightmap, ground, fluids, snow and caves for each
column, and plans a bridge column on the chunk's ground. A bridge's rock is the model's regional rock under its first
abutment where Earth's geology is active, the same for every chunk; otherwise (the game's own rock, the default) it is the
first rock under the column of whichever chunk of the bridge asks first. That one is kept with the world
(`BridgeRocks.SaveKey`), so chunks made after a restart build the same bridge (EA-0264); a rock without the three blocks takes the
rules' substitute or the fallback rock. Tiles are read on first use and cached per instance (thread-safe), and the map
reads its own instances, so a map thread never lays a tile into the pass's cache. A world keeps its road file and rules
version, so its later chunks match its first; a file baked again gets a new name. Roads are laid late in the terrain
pass, on the surface Earth and vanilla's caves have made. Bridges stand only where one stood in 1318, of the local stone
(decision 0110).

## Data and sources

| File | What | Made by | Sources |
| --- | --- | --- | --- |
| `roads-1318-world-23.bin` (the newest; fourteen earlier files stay pinned for the worlds that hold them) | the roads of 1318 as courses, with state, kind, rank, junctions, river crossings and density levels ("EMRD" format 2) | the Earth Data Atlas, `devtools\EarthAtlas\scripts\roads-places` (`bake_roads.py`, `density.py`) | Itiner-e, OpenHistoricalMap, Viabundus, the Gough Map, al-Thurayya, HYDE, Buringh's places, the Harvard WorldMap's Trans-Saharan routes, routes compiled from the texts of the time, China's towns from the Yuan history (Yuanshi), placed with GeoNames; nothing from OpenStreetMap; bridges from Wikidata and Pleiades (decision 0110) |
| `assets/earth/config/roads-rules-v1.json` to `-v5.json` | the rules | by hand | — |

The road file is not in the data release yet: it is put in `ModData/earth/data` by hand, and a new world without it gets no
roads.

## File format

Format EMRD, little-endian, in the conventions of Earth's other data files (EarthBinary).

| Offset | Type | Field |
| --- | --- | --- |
| 0 | char[4] | Magic: "EMRD" |
| 4 | int32 | Version: 1 (version 2 additions below) |
| 8 | int32 | U, coordinate units per degree (12,000: about 9 m) |
| 12 | int32 × 2 | West, south: tile grid's south-west corner in whole degrees; tiles are 1 degree |
| 20 | int32 × 2 | Cols, rows of the tile grid |
| 28 | int32 × 3 | Road, node and string counts |
| 40 | int32 × 3 | Byte lengths of the strings, nodes and roads blocks |
| 52 (version 1) | cols × rows × (int32, int32) | Tile index: offset from the file's start and byte length, row by row from the south-west; length 0 means no roads |

After the tile index come the strings, nodes and roads blocks, then the tiles' blocks; each block is brotli-compressed.

- **Strings**, per string: varint byte length, then UTF-8 bytes.
- **Nodes**, per node: zigzag lon and lat in U, each the change from the previous node (the first from 0); varint name
  (string index + 1, 0 none); byte kind (0 junction of two or more roads, 1 road's loose end).
- **Roads**, per road: byte state (index in `RoadData.States`), byte ground kind (index in `RoadData.Kinds`), byte rank
  (0 main, 1 secondary, 2 local), byte use (how placed: 0 road, 1 trail, 2 Roman alignment), varint source (string index),
  varint name (string index + 1, 0 none).
- **Tiles**: varint piece count; per piece (a road cut at the tile's edges): varint road index, varint start and end node
  index + 1 (0 tile edge or no node), varint vertex count, zigzag lon and lat of the first vertex in U from the tile's
  south-west corner, then zigzag changes; varint crossing count, per crossing varint vertex index (a vertex on the river),
  byte kind (index in `RoadData.CrossingKinds`, 255 none known), varint flow in m³/s.
- **Version 2 density levels**: after the 52 header bytes, int32 level count and a float32 per level giving its spacing
  unit in metres (a world's metres per block times its density setting's spacing factor), finest first; the tile index
  follows them. Each piece, after its crossings, has varint run count, then per run varint segment count and varint
  bitmask (bit k: the segment is kept at level k). A world keeps segments at the level nearest its own unit
  (`RoadData.LevelFor`, `RoadData.Kept`).

## Rules numbers

| Number | Values in worlds | Where |
| --- | --- | --- |
| `EarthParams.RoadRules` (field 224) | 0 (no roads: every world made before 28 November 2026, and every new world with roads off or without the file), 5 (new worlds), 4 (worlds made before side roads reached their road), 3 (worlds made before straight bridges), 2 (worlds made before the F5 fixes); 1 only in development worlds | the rules file of that number; the JSON's `version` must match |
| `EarthParams.RoadFile` (225) | the pinned file's name | `RoadData.Load` |
| `EarthParams.RoadDensity` (226) | the density factor (1 at 100 %); 0 lays every road | `RoadData.LevelFor` over the world's metres a block |
| `EarthParams.RoadMeadows` (236) | the meadows' percent (0 = 100 %) | the open land's belt along roads |

Rules 1 and 2 differ only in `fordDepth`: 1 (a stone path on the bed of water a block deep) and 0 (no road block in any
water, EA-0252); the difference is in the JSON. Rules 5 (`RoadRules.JoinRules`, EA-0356) are rules 4 with the same numbers;
a tile of the road file without roads also lays a bridge's new way that comes in from the next one (EA-0359). Rules 4 (`RoadRules.StraightRules`, EA-0237) are rules 3 with the same
numbers and straight bridges. Rules 3 are rules 2 with four keys the
earlier files lack (`RoadRules.RestoreRules`): `springsOff` 2 (EA-0235), `bridges.restore` (EA-0290), `bridges.columnRock`
(true; false would give every bridge without a geology rock the fallback rock, and worlds on vanilla's rock layers,
the default, have none) and `bridges.approach.untilClear` (EA-0291: a ramp that cannot clear the water under it within `max`
gives no bridge). Main values (rules 5): widths 4/3/3
(built roads) and 3/3/3, profile smooth 2, flatten 12, shoulder 2, verge 4, ponds off 16, structures off 2, a bridge's
river span up to 160 blocks (abutments and approaches extra), clearance 4, arches up to 12, approaches up to 96 a side. Fixed in code: `RoadBridges.IslandGap` (3),
`RoadBridges.WaterSearch` (24), `RoadBridges.EdgeDepth` (2), `RoadBridges.Join` (2), `RoadBridges.GridHold` (1),
`RoadMapRead.LaidUpTo` (16), `RoadMapRead.MinStep` (0.5).

## Tests and probes

- **The roads ruler** (`tools/Invoke-Ruler.ps1 -Level Roads`, `tests/Ruler/Roads.cs`): every public member of the five
  Core types on chosen inputs, bit for bit, on seven rows (five scales, a lower density, roads off): the file, both rules versions in full,
  the courses, bridges and map read at 83 places, every bridge of the file's crossings with its footprint, the shaper on
  shifted water, the static maths, the caches after `RoadCourses.Forget`, and every constant read from the candidate's
  DLL. Built from a ruler commit and fed only the candidate's DLL.
- `tests/RoadsTests` (the file and its refusals, density levels, rules 1, courses in blocks, the profile,
  `RoadCourses.KeepOffWater`, `RoadCourses.Straighten`, bridges on made-up crossings; in `StraightBridges.cs` rules 4 on made-up rivers through
  recorded crossings: one straight bar, square enough, every old road reached on foot, the same from any chunk;
  in `RoadJoinChecks.cs` rules 5: every road that ends on another reaches it without a step), on the
  ruler's protected list.
- `tools/RoadProbe` (roads over a new world's water; the rivers' courses and the drawn water for the atlas; maps). When a
  rule moves new worlds' rivers or lakes, the road courses are laid anew with it (decision 0163). It is on the protected list too.
- Level B (version 14) replays `RoadPass`'s handlers in the default world's eight chunk columns, which lay roads, and in
  a ninth at a built bridge (Magdeburg at 1:100).

## Limits and what comes next

- `RoadPass` is not measured by the offline ruler (internal, game-bound); level B measures it in its columns, the built
  bridge included.
- Vanilla lays its snow after the roads (NeighbourSunLightFlood), so at generation a road takes its snowy form only where another mod
  has put snow on the ground before. No level B column holds one (EA-0312).
- `RoadCourses` and `RoadBridges` are one cycle (courses read the bridges' column delegate, bridges the courses'
  `RoadCourses.Reach`), inside this folder; when `RoadBridges` is split, a shared columns type can take both. `BridgePlans` and its folder
  are in the same cycle: it makes `RoadBridges.Bridge`s from the courses' stations, and both ask it for its plans.
- The roads are experimental: no ferry landings, so deep water without a recorded bridge has no road; Roman surfaces are
  not told apart. Open items: EA-0211, EA-0222, EA-0232, EA-0233, EA-0236 to EA-0239, EA-0252, EA-0256,
  EA-0261 to EA-0266.
- The pinned files' list (`RoadData.Files`) goes to the data store's one catalogue in step B2. A12's other open rows of
  `docs/architecture/numbers-in-code.tsv` (13 `name` rows, and `RoadBridges.IslandGap`, `RoadBridges.WaterSearch` and
  `RoadBridges.EdgeDepth` into a next rules version's JSON) wait until after the restructure.
