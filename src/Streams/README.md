# Streams

Small perennial streams fitted to GLO-90 valleys, deterministic spring and seep plans, dry sediment fans, and the game
adapters that place sources and guard vanilla's water features. The model code is in `Core/`; the adapters sit beside it.

## What the player sees

At 1:25 and finer scales, mapped small streams join Earth's larger rivers, lakes and sea with channels, pools, steps and
falls. Perennial stream heads can issue still or rapid water, and water-table seeps can emerge from suitable slopes. Dry
drainage ends can leave small sediment fans. Known hot springs use vanilla's hot-spring pools: a wide one
(16 blocks across) at the spring where the ground is nearly level, else a small one (8 across) on the nearest such ground within
16 blocks, else none; surface ponds follow the
wetland rules and vanilla's other springs and mountain-side streams are restricted by the saved spring rules.

## How, step by step

1. **Read stream systems** (`StreamData.Read`): validate the EMST header and tile index. `StreamData.Decode` decompresses one
   1° tile into reaches in flow order, with discharge, downstream links, positions and levels. A tile lists both its own
   systems and the home tiles whose systems visit it.
2. **Build networks on demand** (`StreamLayer.Nearest`): decode the home tiles relevant to a query, bend the courses in worlds with
   river bend rules (`RiverBends.BendStreams`, decision 0162: never onto ground higher than the course's own), fit their levels to the
   land generation reads, join outlets to the water already drawn and cache each completed network. A square is
   built on the thread that asks first (`ParallelWork.OnThisThread`, EA-0494): the others that ask wait for it, and were they pool
   threads, a build with pool helpers of its own could wait minutes for them. `StreamLayer.SmallestQ`
   removes unwanted headwaters while preserving a kept reach's connection to its outlet.
3. **Answer a column query** (`StreamLayer.Nearest`): compare the nearby networks and return the nearest stream whose water,
   bank or valley reaches the position. A built-in-height sweep gets no streams. A network built with missed GLO-90 reads is
   not retained, so a later generation thread can build it from the proper heights. Past `StreamLayer.DefaultTileBudgetBytes`
   the networks asked longest ago are let go and built again, the same, when next needed. Those built before a new world
   levels its story locations' ground are built again on it (`StreamLayer.LandChanged`), as every later start builds them.
4. **Find perennial heads** (`StreamHeads.Read`, `StreamHeads.Find`): read the discharge-class grid and return heads whose
   15-arc-second cell centres lie in the requested geographic box. `StreamHeads.Discharge` converts a class to Q10 in m³/s.
5. **Plan a head spring** (`StreamSprings.PlanHead`): search up to 450 m for the valley floor, counting distance as extra
   height with `StreamSprings.SnapPenalty` (0.15). Reject drawn water, frozen ground and unsuitable land; choose a surface or
   slope-face source and mark it rapid where the down-valley slope and discharge call for rapids.
6. **Plan water-table seeps** (`StreamSprings.SeepShare`, `StreamSprings.SeepTries`, `StreamSprings.PlanSeep`): scale hashed
   per-chunk tries by climatic water surplus, then look for a water table exposed above a lower land neighbour.
   `StreamSprings.SeepSpacing` keeps accepted sources at least 8 blocks apart within a chunk.
7. **Place the sources** (`EarthSprings.Generate`): run in the vegetation pass after vanilla's cave springs, reuse the pure
   plans, respect structures and craters, and write one fluid source with a scheduled liquid update. `EarthSprings.Report`
   counts placements and refusals.
8. **Guard vanilla features** (`SpringsAndPonds.KnownHotSprings`, `SpringsAndPonds.PondGuard`,
   `SpringsAndPonds.SpringGuard`, `SpringsAndPonds.SideRiverGuard`): mark known hot-spring sites, restrict surface ponds to
   mapped wetlands when selected, preserve cave ponds, and reject frozen, crater, lava or surface spring cases required by
   the world's rules without disturbing vanilla's random-draw order.
9. **Find a hot spring's pool** (`SpringPools.Place`, from geothermal rules 6): vanilla makes no pool where the ground under it
   differs by 4 blocks or more, holds water or lies at sea level. Take the wide pool at the spring if the ground, the roads and the
   chunk's other pools allow it, else the nearest small one within `SpringPools.Reach`. `SpringsAndPonds.MarkWherePoolsFit` asks it
   for each of the chunk's springs, leaving out one within 16 blocks of a spring that has its pool. Rules 5 and older mark the wide
   pool and let vanilla refuse it.
10. **Shape dry fans** (`WadiFans.Apply`): at eligible arid drainage ends on land, ease the column towards the fan's level and
   mark the affected channel as a dry river bed rather than a beach.

## Data and limits

- `streams-glo90-1.bin` is EMST version 1. Its HydroRIVERS v1.0 reaches cover 1 to 20 m³/s, omit reaches dry for at least
  30 days a year unless frost causes the stoppage, and carry levels snapped to GLO-90 valley floors. `StreamData.FileVersion`
  is 1 and the reader pins the expected bytes and SHA-256.
- `earthdata/stream-heads-1.bin` is version 1. Its heads come from HydroRIVERS and HydroSHEDS cells with Q10 at least
  0.032 m³/s. The file indexes 180 by 360 one-degree tiles; `StreamHeads.ClassZero` is 0.001 m³/s.
- `StreamLayer.RulesVersion` is 1. Stream fitting cuts reaches that cross ground more than 120 m above their water and searches
  up to 1,000 m for a large-river join. It requires the stream data and GLO-90 heights; included-height worlds do not get the
  layer.
- Head snapping is bounded by `StreamSprings.MaxSnapBlocks` (80). Seeps need aridity at least `StreamSprings.SeepMinAridity`
  (0.2) and make at most `StreamSprings.SeepTriesFull` (4) tries per chunk at full surplus. Missing head data or water-table
  rules disable only the corresponding source kind.
- Wadi fans use the existing river, climate and terrain samples. Their widths are clamped to 6 through 40 blocks and their
  lengths are three widths. They do not add water.
- The game adapter checks the generated height map and actual blocks before placing a source. Liquid movement after placement
  is vanilla's; this folder does not simulate a continuous water table or stream flow.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/StreamData.cs` | Versioned stream-tile reader and system/visitor decoding. |
| `Core/StreamHeads.cs` | Perennial-head file reader, spatial lookup and discharge classes. |
| `Core/StreamLayer.cs` | Lazy per-tile networks, land fitting, outlet joins, filtering and nearest queries. |
| `Core/StreamSprings.cs` | Pure head-spring and seep plans, hashes, spacing and refusal results. |
| `Core/SpringPools.cs` | Pure choice of a known hot spring's pool: its size and place. |
| `Core/WadiFans.cs` | Arid drainage-end fan index and column shaping. |
| `EarthSprings.cs` | Vegetation-pass source placement, data loading, guards and counters. |
| `SpringsAndPonds.cs` | Known hot-spring markers and vanilla pond, spring and side-stream guards. |

`tests/StreamsTests` checks stream files, filtering, hot-spring pools and real-world layer probes; the K3 ruler's M2 checks spring plans and
traces (`tests/Ruler/K3.md`). `tests/PatchVanillaTests` checks the vanilla guards.
