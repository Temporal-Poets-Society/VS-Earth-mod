# Rivers

Game-free river-water outlines, delta corrections and named facts for saved pool layouts. All of the river code is in
this folder: the game-free network, courses, pools, falls, settling, queries and data readers in `Core/`, and the
adapter `RiverBlockPass` beside it. The sections below describe the outline and delta readers and the pool-layout facts.

## What the player sees

River water follows the GLO-90 water mask where the world's outlines are active. The Mekong and Mississippi keep their
mapped distributaries instead of sending every drop down one branch. Saved pool-layout rules decide whether rivers exist,
which rapids sources are drawn and which river-query version other mods receive.

Rivers and streams run in gentle bends (new worlds, about 1:50 and finer). They stay in their valley, keep to their own side of
other rivers, meet their tributaries and lakes where they did, and widen or narrow over a stretch.

## How, step by step

1. **Choose the outline file** (`RiverOutlineData.VersionForDams`): match the saved dam rules to outline rules 1 through 5.
   `RiverOutlineData.FileName` gives that version's file name, and `RiverOutlineData.IsExpected` checks its pinned size and
   SHA-256.
2. **Read the outlines** (`RiverOutlineData.Read`): accept an EMRO file of a supported version and decode it through the shared
   lake-outline layout. Each piece carries its median GLO-90 water-surface height. `LakeOutlineLayer.FromRivers` supplies
   world-space water, shore and course filtering queries to the terrain model.
3. **Read the delta catalogue** (`RiverDeltas.All`): load ordered delta, branch and via rows from the embedded table through
   `TsvTable`. `RiverDeltas.Version` is 3, and each delta's `since` value controls which saved worlds apply it.
4. **Split a river's flow** (`RiverDeltas.Apply`): find the largest course near the split, trace each branch upstream from its
   mouth and add its share of the split discharge. Lead the branch head to the split at that level, cap branch levels against
   it and leave the remaining discharge on the main stem. Changed reaches are copied; the source list is not mutated.
5. **Bend the courses** (`RiverBends.Apply`, called by `RiverCoursePreparer.Prepare` before the pools; streams:
   `RiverBends.BendStreams`, called by `StreamLayer`; decision 0162). The data's courses are straight legs with corners, for
   its grid and its thinning leave no more. Whole rivers are taken as one line (`RiverBends.Stems`), past their tributaries.
   `RiverRoom.Of` and `RiverRoom.ToPiece` say how far each piece may move before it nears another river, and
   `RiverBends.OwnLoops` before it nears a loop of its own. `RiverBends.Smooth` takes the grid's corners out,
   `RiverBends.EaseWidths` spreads a change of width along the river, `RiverBends.Swing` lays the bends (some 11 river widths long),
   less where the river falls fast, where the valley is narrow, where it is already curved and where the water mask shows its real
   shape. `RiverBends.JoinEnds` brings tributaries and branches to where their river went. Where the mask's broad water ends,
   `PondProfileBuilder` narrows the river over a stretch too (`PondFunnel`).
6. **Interpret pool layouts** (`PoolLayoutFacts.Rivers`, `PoolLayoutFacts.DrawnRapids`): distinguish worlds without rivers,
   layout 10 and layout 11. `PoolLayoutFacts.RiverQueryVersion` answers 0 without rivers, 2 at layout 10 and 3 at layout 11.

## Data and limits

- `rivers-outline-glo90-1.bin` through `rivers-outline-glo90-5.bin` contain Copernicus GLO-90 river water north of 60°S.
  `RiverOutlineData.FileVersion` is 5. Versions 1 and 2 use 2,400 vertex units per degree; versions 3 through 5 use 24,000.
  Version 5 follows GLO-90's pixel-is-point grid and dam rules 4. Reservoir handling and dam corridors follow the selected
  outline version.
- `data/river-deltas-1.tsv` lists the Mekong's Tiền branch at share 0.5 under delta rules 1, and the Mississippi's
  Atchafalaya branch at share 0.3 under rules 2. Rules 3 add the Nile's Damietta branch at 0.35 as a `course` row: the river data
  lacks it, so its via rows (`tools/delta_branch.py`) become a reach of its own, which takes its share of the river's flow
  from moist catchments too (`ShareWetSource`), or it would dry up in the desert. Splits search within 0.05° and mouths within 0.08° of the listed points.
- `EarthParams.RiverBendRules` (283): 0 only each corner is rounded (worlds made before), 1 gentle bends. A bend's place comes from
  the river's lower end and the way along it, not from the world's seed: every world of a size and river choice has the same rivers, so the
  model cache still serves them all. Coarser than about 1:50 the rule does nothing.
- These types prepare data and adjust river reaches. The terrain model and surface passes draw the water; this folder does
  not write blocks or solve a general hydrodynamic model.

## How the rivers lie in memory

A 1:10 world holds 12.5 million pieces of river, and each square of streams a network of its own, so every byte of a piece
counts (`RiverPieces.cs`, EA-0492: 565 MB at 1:10, 902 before).

- A piece (`Seg`) is 36 bytes. X1, Z1, X2, Z2 and Q keep their names and types: World Map reads them by reflection
  (`docs/REFLECTION-SURFACE.md`). The 128-block cells it reaches are counted from its own ends, a byte a side.
- Measured widths (`PieceWidths`) are a list beside the pieces, one number each: a piece starts as wide as the one before it
  ends, and the exceptions stand in a table. Streams have none.
- The index lists runs of up to 16 pieces that follow each other (`PieceRun`), with the cells each run covers, so a lookup
  passes over most pieces without reading them.
- The model cache's file holds the same bytes as before (`RiverNetwork.Kept.cs`), so files made earlier are still read.

`tools/SpeedBench` measures it: the part `rivers` gives the bytes, the time of each question and a hash of all answers, to compare two builds.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/RiverOutlines.cs` | Versioned GLO-90 river-outline file selection, identity checks and reading. |
| `Core/RiverPieces.cs` | How the laid-out pieces, their widths and the index's runs lie in memory. |
| `Core/RiverBends.cs` | The courses smoothed and bent along whole rivers, and their widths eased (river bend rules). |
| `Core/RiverRoom.cs` | How far each piece of a river may move before it nears another river. |
| `Core/RiverDeltas.cs` | Embedded delta catalogue and discharge/course corrections. |
| `Core/PoolLayoutFacts.cs` | Named saved-rule facts for rivers, drawn rapids and the river-query version. |

`tests/RiverWaterTests` checks the bends (`RiverBendsChecks`): no long straight legs, joints kept, two rivers side by side apart, a gorge and
measured water hold the course, the same river every time. `tests/RiverIndexTests` checks the index against reading every piece. `tests/DataTablesTests` checks the delta table, and the K3 ruler's M5 checks outline versions, factories and queries
(`tests/Ruler/K3.md`). `tests/EarthMapTests` exercises river terrain and `tests/TerrainRulesTests` checks the pool-layout facts.
