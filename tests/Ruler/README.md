# The ruler (SU-0013 plan 7.1, 7.2)

Every restructure step is judged by this folder. Level A reads Earth through the probe interface
(`src/Probing/Probe.cs`); the area rulers (`Weather.cs`, `Roads.cs`, `Ground.cs`, `Climate.cs`, `Vegetation.cs`) call the candidate's types
directly, by name, from its EarthMap.dll. It is never built from the branch it measures.

## Why it is outside the branch

A branch that could change its own ruler could pass anything. So the ruler (this folder, the matrix and tolerances, the
tools that build and compare) is checked out from the ruler commit, built there against that commit's own
`EarthMap.dll`, and only the candidate's `EarthMap.dll` is put beside it. `tools/Test-ProtectedPaths.ps1` fails a merge
whose commits change a protected path (`protected-paths.txt`, read from the ruler commit) unless the change is alone in
its commit and signed with a line `Ruler-change: <who>: <why>`.

## What it measures

- **Level A** (`LevelA.cs`): one world's model through `Probe`: every column field, the climate map's value and the
  climate sample, the ecology values (forest map, forest and shrub potential, open land, tree keep), over 35 fixed places
  of 128 x 128 columns (and 500 random rows on the built-in heights), each value's exact bits hashed in order. The output
  starts with what the model holds (`model ...` lines), so a missing layer cannot pass as a value. The file's SHA-256 is
  the row's value; equal means bit for bit equal, order kept.
- **The matrix** (`matrix/`, its own README): 131 fixed worlds as data (the published releases, today's defaults at five
  scales, every Earth-tab option value, the experimental switches, every rules number at each value a 2.x world can
  hold). `-Rows quick` is the 14 releases and scales, `-Rows all` the whole matrix (`-Parallel N`: N rows at once, each in
  its own process; the outputs do not depend on it).
- **Variants** (`-Variants`): each row measured again warm, with the places in the opposite order, and under the de-DE and
  tr-TR cultures; each must equal the row's own output (the pin's separate run: cultures, cold and warm, request order).
- **Live check** (`RulerMod.cs`, the same DLL as a server mod): on a headless server the ruler measures the server's own
  model and the one model builder's offline model of the save's params; they must be equal. This is what makes level A
  offline a measurement of what the game generates from.

- **Level B** (`LevelB.cs`, `-Level B`): on a headless server, every Earth chunk handler (each delegate of the EarthMap
  assembly in a pass's list, Earth's wrappers of vanilla's GenTerra, GenRockStrataNew and GenBlockLayers included; 15 on
  2.2.0) for eight fixed chunk columns (deltas, mountains, a lake, arid land, a volcano, taiga, the tropics, the Baltic),
  plus each world's own places.
  The record (on the baseline) keeps each handler's input and output state: every chunk's blocks and fluids and mod data,
  the map chunk's heights, rain heights, top rock and mod data, the request's neighbour heights. The replay (on the
  branch) puts the recorded input back before the handler runs and compares the output: exactly equal, whatever vanilla
  did before. The handlers are patched around their methods (Harmony), not replaced in the lists, so Earth's own check of
  its Terrain entry is not set off; the Guarded lambda, which Harmony cannot patch, is wrapped in the list. The decisions
  Earth makes inside vanilla's handlers (the tree pick, the deposit filter, the spawn check, the block-layer choice, the
  tall grass) are recorded in every chunk by their inputs and outcome after Earth's patches; every input both runs met must
  have the same outcome (inputs only one run met, through vanilla's randomness around them, are counted, not compared; the
  spawn check compares Earth's own answer, not vanilla's). A replay is a comparison only on the record's world.
  Since gate 1 part 2 (LevelB version 2) a replay also fails on a recorded call it never made, on another list of
  handlers, on a decision family with no vanilla method or with 0 inputs compared, on unkeyed or unreadable decisions,
  on another data store (the record's `store.txt`) and on an Earth warning or error the record's server did not give
  (`messages.txt`); the snapshot holds the map chunk's `YMax`, and each handler's output the block entities it added or removed (by
  position and type; they can't be put back, so the input may hold vanilla's of another run).
  Since gate 1 round 3: a measured decision family (deposit, block layers, tall grass) is replayed whole: an input only
  one run met, or an ambiguous key, fails; the server's data health is checked before and after generating (a missed
  GLO-90 read or a data reader's failure: nothing is recorded, a replay fails); no model cache is used.
  **Not measured** (listed in every `levelb.txt`): the spawn check (vanilla picks its inputs at random, so two runs share
  almost none), the tree pick as a replay (about 170 of 10,800 inputs per run are met by one run only, as vanilla's tree
  attempts follow the neighbouring chunks' state; the outcomes of inputs both runs met are compared and fail), the block
  entities' contents, and the region maps (Earth's `MapRegionGeneration` handlers; only through what
  the columns' handlers read from them). Level B runs five worlds, each its own record and baseline (SU-0013 O2, LevelB
  version 3; the third from version 5; volcanic from 13 and springs from 17): the default 1:100 one; with `-World regional`
  the same with the Earth tab's rocks "regional" (regional rock without ground columns, vanilla's deposits with real bauxite:
  the bauxite and cover passes run only there), whose columns are the eight places and three real bauxite bodies
  (`RegionalPlaces`); with `-World volcanic` the 1:25 ground-column world over five pinned volcanic bodies; with `-World
  springs` the default 1:100 world's streams and wetland ponds over eight pinned witness chunks; and with `-World ground` the
  ruler's world of ground columns and ores (the Earth tab's rocks "groundcolumns", earth.json's `ExperimentalGroundColumns`
  and `ExperimentalOreMaps`, the fork's Hydrate or Diedrate 2.5.8 pinned by SHA-256), whose columns are the eight places, five
  more on catalogue bodies that do not search (`GroundPlaces`; a placer or laterite blanket's valley search can stop the
  server, EA-0277) and (version 4) a karst column of the Franconian Jura where the place's own yearly mean decides the ground
  (rendzina or residual karst either side of 12 °C). Since version 4 the ground world also compares the `earth-params` the world stored (read from
  the save after generating, bytes and fields, with no fallback: a world that stored none is not recorded and fails a
  replay). Since version 5 the ground world runs the adapter probes after its columns (`AdapterProbes.cs`, R-B): the
  prospecting pick's reading at three places of each column as vanilla's pick makes it and for every deposit and child
  deposit, as now and as before ore layers (`/earth propick old`); `/earth geology` and the ore layer census there; the
  forest floor's drop above the ground and its grade table (in the regional world, version 3 of the probes: the ground
  world's topsoil is off, so the forest floor keeps vanilla's drop there; the regional world runs these and `/earth geology`); the layer codes at every boundary of each column's ground
  layers, through the ore layers' table and through geology's queries (a hash per column); the host-column store's trace
  (a fresh `EarthOreLayers` driven through `Begin`, `Keep` past 768 tables, `TableAt` hits and misses, `Release` and the
  pool, each table by ordinal; version 4: the kept keys read newest first, and the store's own count of rebuilt tables
  in `Counts()` equal to the rebuilds that succeeded); the census with a deposit block put at the first column's terrain top (version 4); the trees' read of the water table (version 5, target.md 15.15's X2: `EarthWaterTable.SiteGrid` at the trees' grid size for each column, every cell hashed, and `WaterTableAt` at the places); and, last, `/wgen regen`'s
  reload (vanilla's steps, the postfixes on `reloadWorldGen` by owner in order, the deposit list after it, the pick and
  `/earth geology` again). Earth's members are reached by reflection on the running types. `probes.txt` is compared line
  by line; a record refuses a family that failed or did nothing. In the ground world (in both worlds since version 5,
  where the default world's deposits handler carries the deposit depths' patches)
  vanilla's deposits handler (and vanilla's strata handler where it is a list entry of its own) is recorded too, from
  before vanilla to after the last of Earth's postfixes, which is where Earth's geology, ground and ore passes run;
  every handler must be called (ground world), those carriers must change a column (both worlds), and the Earth handlers that changed none are named
  ("idle in these columns"). `owners.txt` names what each guarded entry calls. What only other options turn on is not
  run by it (see "What each option is measured by").
  Since version 6 (target.md 15.15's X1) all three worlds run the adapter probes: the region family hashes the live
  regions' halite maps in every world and their `RockStrata` maps in the default world, and in the ground and regional
  worlds calls geology's map-region handler on stand-in regions with a fixed halite pattern (each recorded column's
  region, the row past each pole, and each pole's row at 64 map sizes). Since version 7 (15.15 revisions 3 and 3.1):
  `attributed.txt` holds the cells `BauxiteDeposits.Place` and `CoverPass.Apply` changed in each recorded column (a
  regional record is refused unless each changed one; a replay compares the lines), and `publication.txt` the adapters'
  publication (`Publication.cs`): each member `EarthMapSystem.Start` hands an adapter, as the build's stage expects it, read
  at the adapter's `StartServerSide` and at the first call on each thread of its generation entries; a member missing, unset or
  another session's, or a required entry never called, fails record and replay, and a
  reading that fails is also logged at once (`EARTHRULER publication:`), so a run that stops before its report names it. A record counts only after two self-replays
  pass. Versions 5 to 20 also probed the ground moisture: its value and the patched soil tick's decision on each column's
  surface soil, a sweep whose soils a neighbouring column's growth could reach, so versions 8 and 18 left such soils out
  (EA-0299). Earth's decision 0129 took the grass mechanics out, and level B 21 (probes 10) the family with them: a record
  of 19 or 20 is replayed without its moisture lines, and its world's two retired grass fields (1 there, 0 in a new world)
  are not compared.
  `levelb-probes <record dir> <replay dir>` runs the same comparison offline. From probes 11 on a hash over block ids is
  followed by one over the blocks' codes, and two such lines are compared by the codes, so a build with more blocks can be
  replayed against an older one's record (EA-0391). `levelb-decisions <record dir> <replay dir>` compares two runs'
  decisions the same way, by code. Since version 9 the recorded columns'
  eight neighbours each are loaded and fully generated before the probes (their handlers are not recorded), so a
  neighbour's growth into a recorded column has settled the same way in every run; `levelb.txt` states how many and how
  long ("neighbours settled"). Level B 10 (T1, before O2-6) runs the ground world's host-column store through eight
  threads on 480 disjoint keys for 20 repetitions, compares every key and the rebuilt counts with a sequential oracle,
  requires nonzero distinct `Kept` stamps and both successful and failed rebuilds, and writes the schedule-independent
  results to `threads.txt`, with any failure failing a replay or refusing a record.
  Level B 11 (X3) hashes every recorded ground column's kept and rebuilt layer-table content into `paths.txt`, checks each
  hand-off against its own path, and compares the kept and rebuilt lines exactly with the record when it has them.
  Level B 12 requires a live-game hand-off per X3 column, hashes only meaningful slots, compares with `EARTH_X3_BASE` (a `paths.txt` file path) when the record has none or reports X3 as not measured, and fills and compares every T1 table field.
  Level B 13 adds the volcanic world: five bodies at 1:25 on the ground world's options, with positive counts required of lake lava, intermediate and silicic rock, ring-dyke rock and ore in volcanic rock. The volcano hand-off family runs in the default and volcanic worlds.
  Level B 14 (SU-0013 Rr-2) adds a built-bridge column at 1:100 (`RoadPlaces`; Cologne, Magdeburg since the road file world-21, EA-0352) to the default world, so
  `RoadPass`'s bridge code runs in a recorded column; a record of version 13 lacks it.
  Level B 15 (EA-0324) names the default world `default`: `Invoke-Ruler.ps1` sets `EARTH_RULER_LEVELB_WORLD` for every world, and level B refuses a missing or unknown name. The default world's adapter probes and Publication's required entries now run; a default-world record from before version 15 has no `probes.txt` and must be recorded again.
  Level B 17 (SU-0013 K3-R0a) adds the standing `springs` world: `-World springs` changes only the Earth tab's
  `earthMountainSprings=streams` and `earthSurfacePonds=wetlands` (`SpringRules` 2, `PondRules` 1). The default supplies the
  required decoration pass, active model, `WaterTableRules` 1, water-table rules asset, stream-head file and wetland grid;
  it does not enable regional rocks, ground columns, ore maps or Hydrate or Diedrate. `--style earth` is forced and the
  temporary candidate package carries the ruler's `worldconfig.json`, so none of the other world choices comes from the
  candidate. `Springs.cs` pins two Oberland stream
  heads, two Gauja seeps and four Ķemeri/Riga vanilla surface-pond tries (two accepted in wetlands, two refused outside), in
  eight chunk columns. `dotnet EarthRuler.dll springs-witnesses <mod> <store> <params>` reruns the offline discovery from the
  model, production planners and vanilla's seeded surface-attempt inputs; on `d88ee224` it prints all eight initializers in
  about 9 seconds. Record and replay both verify the saved `earth-params`, the pinned plans through either the current or K3's
  narrowed signatures (exactly one supported parameter list must match). Replay compares `springs.txt` exactly: handler,
  head and seep call counts, seep tries, head/seep placement totals and witness counts, every head/seep placement event,
  and one occurrence line per pinned pond, matched by kind, chunk, x, Y and z without comparing multiplicity.
  `springs-log.txt` is written in record and replay but never compared: pond acceptance/refusal totals and witness counts,
  all pond events with counts, and cave pond/spring counts. Vanilla's GenPonds is not replayed and its fills depend on
  neighbouring chunks. Head/seep placement reads blocks and fluids only in the request column, restored by level B;
  seep planning and water-table queries read the model, not live neighbouring blocks. At least one pinned head, seep,
  accepted pond and refused pond must occur, plus a cave pond or spring from the logged counts; zero gives
  `level B springs: no spring head placed`, `no seep placed`, `no wetland pond accepted` or `no pond refused`.
  Every pinned pond must also occur in both record and replay; absence fails with
  `level B springs: pinned pond <name> at x y z not <accepted|refused>`.
  Level B 18 (fix window T1). A replay refuses a record whose `levelb.txt` does not begin `levelb <version> record` (19 now)
  (`Invoke-Ruler.ps1` before the server starts, level B again in its report), so an older record's column set cannot
  pass for this one (EA-0325). The settled neighbours still grew into recorded columns differently from run to run (their
  own trees follow the second ring and the order the vegetation passes ran; EA-0299), so the record keeps, in
  `growth.txt`, every cell at the ground (each column's surface and the block above it) whose solid block is not the
  column's own handlers' output, and a replay puts the record's blocks back (and the column's own where only the replay
  has growth) before the probes, then checks that the cells are the record's. Every cell put back is listed in
  `putback.txt`. Vanilla's loose decoration (a block the game may replace freely, Replaceable 3000 or more, not a liquid
  or leaves: mushrooms, tallgrass, loose sticks and stones) differs run to run in whole patches and is put back without a
  count; any other cell is counted (at most 2 per world), and a cell holding an `earth:` block fails.
  `EARTH_RULER_PLANT_NEIGHBOUR_LEAF=before` plants the leaf before the put-back (the replay
  must stay the record's). `EARTH_RULER_PLANT_FULL_DISK=1` fails the decisions' file as a full disk does: the run must end
  by itself with an ERROR in `levelb.txt` and no RESULT same (EA-0391). `RoadPass.LayBridges` and
  `RoadPass.RestoreSurface` are attributed (`attributed.txt`; RestoreSurface's line counts the paved stairs it laid), the
  default world's built-bridge column must have LayBridges change cells, and each `RestoredStairPlaces` column must have
  RestoreSurface lay a paved stair, in record and replay (`roads.txt`). `EARTH_RULER_LEVELB_SEARCH="lat,lon;..."` adds
  candidate places to a default-world record, lists what each restored in `roads.txt`, and is never kept as a record
  (EA-0314: the search that finds a restored-stair place). Level B 19 records the place the search found, north of Paris
  (49.1367, 2.3004, column 6474_1421: RestoreSurface changed 2 cells, 1 paved stair; `tools\RoadProbe --stairs` chose the
  candidates), and refuses records of 18, which lack it. The place depends on the game (`RestoredStairPlacesFor`): 1.22.x
  records keep Paris; vanilla 1.23's soil discs no longer bury it (`work\port\p3b\stair-diagnosis.md`), so 1.23 records take
  `RestoredStairPlaces123`, chosen by a 1.23 search, and a default-world record on a game without a chosen place is refused
  before the server makes the world. The record's `columns.txt` names the place it used, and a replay checks the record's
  (a default-world `columns.txt` naming none fails, but in a search run). A probe line's session-wide total (the census's "Layer pass this
  session ..." tail, which sums every chunk the session made, settled neighbours included) is reported, not compared;
  the rest of the line is compared exactly, and a line that gains or loses such a total still differs.
  The springs adapter-probe family reads the default world's live region maps; `AdapterProbes.Version` stays 9
  because no existing world's probe output changes.
  Level B 20 (port step P0, `overview/proposals/2026-12-12-earth-1-23-port-design.md` section 5), the kit for measuring
  Earth on game 1.23 against 1.22.7 records:
  - **By code.** A record writes the server's id table (`blocks.txt`) and game (`game.txt`). A replay whose table names
    an id of the record otherwise translates the record's states (blocks, fluids, top rock, the road bridges' mod data) and
    the block layers' outcome into its own ids by code before it puts back or compares; a code the game lacks never
    compares equal, and an input holding one is not put back (DIFFERENT). The same table, or a record without one, is
    compared as ids.
  - **Block entities** are read from the chunk's own field under its `packUnpackLock` (`blockEntities` on 1.23,
    `BlockEntities` on 1.22.7), never through the 1.23 getter, which creates the dictionary without the lock; positions
    from `BlockEntity.Pos`, so both games write the same lines.
  - **The structure-guard family** (`StructureGuards.cs`, `structures.txt`): every answer of Earth's structure guards in
    every chunk the server generates, keyed by the guard, the vanilla entry point that called it (a prefix before every
    other on each entry notes it), the structure's code and the position the guard read (the deferred underground check:
    the attempt's entry position and pathway count, and on the cave path the position at `WouldOverlapAt` and the size).
    Compared on the keys both runs met: another outcome, a guard at an entry point the record never met, a key newly
    ambiguous and a guard reading another position than its entry's fail; each guard and entry point the record met
    `MinKeys` (5) times with a skip and an allow must compare `MinKeys` and `OverlapFloor` (0.4) of the record's keys,
    with a skip and an allow. A default-world record must measure the settlement, surface and deferred underground
    guards at each entry point; the default world gains Svalbard (nobody lived there in 1318) for the settlement guard's
    skip, and the Azores (warm, settled in the 1430s) for its region rule: every settlement decision in either place's
    column and the eight around it must be a skip, at least one. Each guard lists the entry points Earth binds it to;
    a witnessed guard must be measured at each, and on the record's game a guard and entry point the record met must be
    met again (a dropped binding). Both constants are provisional until the first 1.22.7 record's two self-replays (R1)
    set the floor to half their lower overlap.
  - **A bridge replay** (the record's game is not this one): the deposit, block-layer and tall-grass families are
    compared on the inputs both runs met: the shared inputs must be more than half the record's and more than half
    this run's (`Decisions.BridgeFloor`); on the record's game they are replayed whole as before. A record of 19 is
    refused on another game than 1.22.
  A record of 19 is still replayed, as 19 (raw ids, no structure family, said in `levelb.txt`); a record of 20 lacking
  `blocks.txt`, `game.txt` or `structures.txt` fails. `-RulerGame` (Invoke-Ruler) builds the ruler side against another
  game than the candidate, which the run uses.
- **Saved worlds** (`SavedWorlds.cs`, `-Level Saved`): a small saved world per published 2.x release (the ten zips in
  `Earth\release`), made once by that release (`C:\VS mods\work\su-0013\saved-worlds\<version>`), loaded by the branch and
  by the release, each generating the same ring of new columns 7 out from spawn (past the 7 x 7 spawn area and its
  neighbours); the Terrain pass compared column by column with the release's. The branch's Earth warnings and errors are
  kept with its outputs: one the baseline's load did not give fails; one the release's load did not give is said (a newer
  Earth tells an older world what it keeps).
  The releases run on game 1.22 only, so on 1.23 the ring is compared with a 1.23 reference (EA-0355), the last of
  `ring-1.23-<n>-r7.txt` beside the release's `ring-release-r7.txt`; without one the release fails, and its ring is only
  kept in the outputs. A reference is made by
  `dotnet <run>\ruler-bin\EarthRuler.dll saved-rings <saved-worlds folder> 1.23 <run>\outputs "<why>" <folder with col_*.gz>...`
  (`SavedRings.cs`), which compares the run's ring with the reference before it and writes nothing unless every differing
  column is explained by both columns' own bytes (a run writes them beside `candidate-<version>\ring.txt`): for the first
  reference the game's lowered ground height under an open cave, for a later one a change of the ground's top block and the
  block on it. Its `.proof.txt` names both rings by SHA-256 and lists the blocks that changed; read that list before the
  reference is used. Take the first one from the earliest build on the new game, not from the newest: a later Earth's own
  changes then show as differences and need a reason of their own.
- **Level B in an old world** (`tools/Invoke-Ruler.ps1 -Level B -Baseline <record> -WorldFrom record`, EA-0469): a candidate with
  new rules for new worlds differs from its record at every place that they touch, so a plain replay cannot tell them from
  a fault. With `-WorldFrom` the record's own build makes the world: its zip, named by path or found through the record's
  manifest (`record`), must have the manifest's SHA-256 and the EarthMap.dll of `levelb.txt`. It makes the land of the start
  and saves, as level Saved's create step does; the candidate loads the save and replays the record in it. The rules come
  from the save alone, as in a player's world, so nothing in Earth or in the test mod is switched. The run fails unless every
  param of the record holds and every newer one is off, the recorded columns lie away from the old build's land, and every
  recorded handler call is made again. The game makes 15 x 15 columns at the map's middle whenever a world starts; the record
  holds vanilla's decisions there, and the candidate finds that land made. The create step lists it (`made.txt`), and only
  inputs in its columns are left out, each family's count in `levelb.txt` ("old land"). Two servers instead of one. What the new rules change is a second run without `-WorldFrom`.
- **Coverage** (`Coverage/`, `tools/Ruler-Coverage.ps1`): level A over the matrix under Microsoft's coverage collector in
  the test process (rows on threads of their own, each row's output compared with the baseline's), everything from the
  local NuGet cache, nothing downloaded; per-file coverage in `C:\VS mods\work\su-0013\coverage`. With `-GroundRows`
  (SU-0013 O2) the ground ruler runs there too, its rows one after another, each against `-GroundBaseline`'s output;
  `-Rows none` leaves level A out. Level B's replay
  runs beside it and must pass, but its coverage is not collected: child processes' data did not reach the collector's
  file in this set-up (the dotnet-coverage tool would collect it, and it is a download, the author's call).
- **The weather ruler** (`Weather.cs`, `-Level Weather`; SU-0013 weather pilot, gate 1 Fable W5): a world's weather is
  computed when the game asks, not held in the model, so level A cannot see it. For each row (default: the quick rows and
  the five weather rows of the Earth tab) the weather data as the game loads it (through the probe's sources, every file
  recorded) and the weather model built as `EarthWeather.Watch` builds it from the row's params, then every public value
  of the weather code at fixed places and times, each value's exact bits hashed in order: the model's full sample and its
  parts (rain, clouds, fog, wind, prevailing wind, thunder, hail, thunder days, the shower field, the temperature anomaly
  and season weather, the place), on level A's 35 places, a 15 x 30 degree grid and short lines at block steps, at 54
  times over two years; the storms alive at 18 times with every field and their influence; each delegate of the weather
  role (`seacontracts:weather`); the data's and the ground's readers, the thunder climatology, the weather noise and the
  model's static formulas over grids; and the model again with the local sun, pace 2.5 and no ground. Version 2 (G4): a
  `const`, an enum member or a default argument is copied into the caller when it compiles, so the ruler would keep the
  reference DLL's values: it passes the defaults the candidate's DLL declares and hashes every constant of the weather's
  types read from that DLL by reflection (117 today). Not reachable from
  outside the DLL (internal): the draw cache and the patches' formulas; they are moved, not changed, and the start and
  patch orders are what `tools/ModSystemOrder` and `tools/Test-PatchOrder.ps1` check. Its reference is
  `C:\VS mods\work\su-0013\baselines\weather-su-0013-2b`, recorded from `baseline/su-0013-2` (main `bf20780f`) with version 2 (version 1's, `weather-su-0013-2`, proved the moves up to `c66981df`).
- **The roads ruler** (`Roads.cs`, `-Level Roads`, or `dotnet EarthRuler.dll roads <mod> <store|-> <params> <out>`;
  SU-0013 step R, revised after Codex's review of `1e02c6da`): level A sees the roads only through the open land's meadows
  along the recorded courses, and level B lays them in its chunk columns, including a built bridge in the default world
  (version 14). For each row,
  the road file and both road rules (1 and 2) as the game loads them (through the probe's sources, every file recorded),
  the model as the one model builder makes it, the courses and bridges as `EarthModelBuilder.RoadLayout` lays them out
  and World Map's read as `RoadPass.For` builds it, then every public value of the five Core road types, each value's
  exact bits hashed in order, records with each member's kind, name and type, a thrown exception by its type and
  message:
  - every constant of the road types (and `RoadPass`'s) read from the candidate's DLL by reflection: C# copies a `const`
    into the code that names it, so a constant the ruler named would be the ruler's own build's value;
  - the file: header, strings, nodes, roads, every tile's pieces, each segment's kept levels, `TileAt`, `HasTile`,
    `LevelFor` over a range and on a fixture (levels [1, 4] at 2 and its neighbouring doubles, other lists, zero, negative,
    NaN and infinite units), `RoadData.Load` from the store and its refusal of a name it does not pin;
  - the rules: every field, `Describe`, `For`, `Bridges`, `BridgeCode`, and their refusals (another number, `{}`, no JSON);
  - at 83 places (level A's 35, 24 bridges and 24 road points picked evenly from the file), for **both rules versions in
    full**: the cells of 3 x 3 chunks, the guards' reads (`Near`, `Within`, `Touches`), the bridges reaching each chunk and
    each column's station, side, direction, reach and plan; World Map's segments at six fixed texels, and at every fourth
    place at 25 more (invalid ones, below the finest step, round `LaidUpTo` and `MinStep` and the candidate's own values
    of both with their neighbouring doubles); the recorded and laid segments;
  - every bridge of the 1° tiles round the places and of the tiles of the file's bridge crossings
    (`roads-1318-world-3.bin` has 90 crossings, so every bridge it builds), each with its **whole footprint** and a column
    round it: station, side, direction, reach and three plans; the shaper on every crossing with the water a block lower and
    one to three higher (where the real columns meet no shallow edge or island);
  - the caches: what is loaded after the census, **right after each `Forget`** and after laying the places again; World
    Map's read with a missed-read counter that moves on every look (it drops the box's tiles), its segments and what its
    caches hold right after;
  - the static functions over fixed inputs: `Reach`, `Profile` (the four-argument form through the seven-argument one
    with its inputs), `Straighten` (also with short chords),
    `KeepOffWater`, the arch maths, `SurfaceOf`, `TopBlock`, `PointAt`.

  Version 4 (SU-0013 Rr-2): the four-argument `Profile` and the bridge's `Reach` measured through what they forwarded to
  (both removed in Rr-2), and exact-boundary cases for `Within` and `Near`: a point and a cell centre at exactly a segment's
  reach, and just inside it; a world with roads needs a decisive one of each per rules version.

  **Minimum activity**: a world with roads that laid no road cell, met no bridge, covered no footprint, read no map
  segment, dropped no tile, shaped no bridge or found no decisive boundary case for either `Within` or `Near` per rules
  version is the ruler's exit 1, never a value. A world without roads measures the
  file and the rules only. 1 to 5 minutes a row.

  **What it does not prove**: `RoadPass` (internal, game-bound: the three handlers' block writes, stairs, fluids, height
  maps, the bridge rock and its substitutes) is not reachable here; this ruler alone supports only a byte-identical rename
  of `RoadPass.cs` (R100). Level B (version 14) records a column at a built bridge (Magdeburg at 1:100) in its default world,
  so `RoadPass`'s bridge code is replayed there.
- **The placement ruler** (`Placement.cs`, `-Level Placement`, or `dotnet EarthRuler.dll placement <mod> <store|-> <params>
  <out>`; SU-0013 step P, target.md 18.12): offline, per row (default `new-earth`):
  - the works files (`works-1318`, `-3`, `-4`) read through the candidate's works reader, found by a name map that fails
    unless exactly one of `Works1318Data` or `LakeOutlineData` holds each member (step P-Works moves them), and the whole
    read outline hashed field by field (the files' paths in the mod folder are recorded by name, so the output does not
    depend on where a run puts its trees); and `Works1318Data.Combine` over a fixed grid of 1,440 cases;
  - (version 3, step P-D) the three tables P-D moves to data files (target.md 18.4): `KnownSummits.Peaks` and
    `EarthSpawn.SpawnAnchors` dumped whole in order, and `SpawnSearch.StartRegion` on the whole product of latitudes
    -90..90 and longitudes -180..180 at 0.25 degrees, each region threshold's two neighbouring doubles, NaN and both
    infinities (1,073,088 calls), with a count per region. The readers keep these names, so a missing one or a reader that
    throws fails the run. The stone lists (`EarthStoneTextures.Rocks`, `CrushedTemplates`) are the climate ruler's;
  - the two footprint guards (`SurfaceStructureGuard`, `VillageBuildingGuard`) on a 7 x 7 grid of boxes 16 blocks apart
    round every place (the roads' places, or level A's without roads), boxes of 15 and 16 blocks for villages, over the
    candidate's world context and its road pass built as the game builds it, plus one synthetic reservation and one
    synthetic dry river (3 x 3 river columns without water, planted in the model's column store: a real river column
    always carries water, so the river clause would never decide alone), both put back after;
  - witnesses: the ruler counts, with its own copy of the footprint sampling, the boxes where one clause alone decides
    (reserved, water, river, low, road: without it the answer would flip), the short circuit on an earlier refusal,
    passes, the far edge and one block past it on each axis, and the calls where its reading and the guard's answer
    differ (`disagreements`). A world with roads lacking any witness, or any disagreement, is the ruler's exit 1, never
    a value. The surface guard's result starts true, so only the guard's own write turns it false. About 30 seconds a
    row.

  Planted faults (P-R1a, on `cc06b66e`): the village guard's road clause removed, the surface guard's river clause
  removed, the footprint sampled one block past its far edge, and the works magic changed; each must change the output
  or fail the run. Version 2 (after Gemini's review of P-R1) drops the context's constructor shape from
  the output (P-Narrow-d changes it), measures `Combine`, splits the edge witnesses by axis and records mod files by name.

  **What it does not prove**: the dungeon and story-structure patches' game calls; the IL check bounds those paths.
- **The volcano ruler** (`Volcano.cs`, `-Level Volcano`; SU-0013 step Vo, Earth docs/architecture/target.md 16.6): offline, per row:
  the peak and lava-lake catalogues, every volcanic body and its geothermal activity, the cones' ecology, every body's plan
  and interior, and the ring dyke's witnesses, hashed by section and body. It fails when it measured nothing: no plan, no
  lava lake, a census zero, or no ring witness at 1:50 and finer.
- **The K1 ruler** (`K1.cs`, `-Level K1`, or `dotnet EarthRuler.dll k1 <mod> <store|-> <params> <out>`):
  offline, uncached models; candidate `Water*` constants, all channels and their counters (equal to a one-worker child),
  the 1318 coast answers (sequential oracle, then eight threads alternating two model ids), fan sites, strait courses,
  and metres per block including its exact 100 fallback. Coast-free river rows require a river exit and a `Fine` course;
  coast/1318 rows require 20 negative SEA answers recorded in the ring-search memo; enabled fans and straits require a
  site/course, and `TerrainColumns` must have water constants. Default: the three `k1-*` rows, `new-earth-25`, `new-earth`.
  Since K1-R-pin, the ruler binds only the post-K1 `VolcanoPlan` constructor (geometry, vertical scale, column delegate, metres per block).
- **Timing** (`tools/Ruler-Timing.ps1`): branch and main interleaved, at least five pairs, medians, the noise.
- **The K2 ruler** (`K2.cs`, `-Level K2`, or `dotnet EarthRuler.dll k2 <mod> <store|-> <params> <out>`):
  M4 columns bit for bit against direct calls, attach guards, post-attach Fine switches, off-grid/shore/eviction;
  M5 eight threads, two distinguishable worlds, three fetch/sweep modes, 20 rounds; M6 barrier-filled chunks and exact
  phase-two counter deltas against a serial oracle; M8 root publication, populated clones and independent FlatZones.
  M7 on `k1-coastfree-200`: production-root cold/warm cache, saved/reopened sea ways, valid-envelope bad parts,
  damaged files, canals-only and null cache, compared in pinned 1/8-worker children; the 8-worker child must observe
  at least two overlapping exit bodies (peak logged only).
  Since K2-R-pin, the ruler binds only the post-K2 `ColumnStore` and `SeaChannels.Build` signatures.
  Outputs `<row>.k2.txt` and `.sources`; defaults are `quick` plus
  `k1-coastfree-200` and `k1-streams-openland-25` (no new rows). [K2.md](K2.md) describes checks, faults and lifecycle limits.
  Level B's existing regen probe in the ground world checks persistent model/store identities (version 16; adapter probes 9).
  Reload records include terrainModelId/columnStoreId (fresh in A again, zero in V), the live Fine answer, and hasFine closure
  owner identity (true or null in A); today's root captures model directly. An offline K2 pass does not imply a live reload run.

- **The K3 ruler** (`K3.cs`, `-Level K3`, or `dotnet EarthRuler.dll k3 <mod> <store|-> <params> <out>`):
  M2 complete head/seep plans, ordered column/frost/table traces, and share bits with positive/refusal witnesses;
  M5 complete outline factory fields, callback traces and query answers, plus complete settled columns for both booleans.
  Measures the loaded candidate against an independent B (`d88ee224`) record. Defaults are the K2 rows plus the
  existing `rules-RiverPoolLayout-10` row; `new-earth` already supplies 1:100 rivers and the pinned Oberland heads.
  Outputs `<row>.k3.txt` and `.sources`. [K3.md](K3.md) lists bindings, fixed windows, sizes, failures and plants.

## What each option is measured by (from baseline su-0013-1, 29 November 2026)

118 rows are not 118 measurements. From `su-0013-1`'s level A files (equal files, other params):

- 13 rows have the very params of another row and are its copy: `exp-regionalrocks` and `tab-earthRocks-groundcolumns`
  = `exp-groundcolumns`; `release-2.0.3` = `2.0.1`, `2.1.2` = `2.1.1`, `2.1.4` = `2.1.3`; `tab-earthGlo90Download-*`,
  `tab-earthGroundDepth-*`, `tab-earthOreDeposits-vanilla`, `tab-earthRockFloor-off` = `tab-earthElevation-glo90` (the
  options save nothing the model reads, or the menu gives the default's params).
- 39 rows give one and the same level A value, that of the 1:100 world before its first start (`new-earth` without its
  flat zones), so level A cannot tell any of them from the default or from each other. What else measures each option:

| Rows | What the option changes | Measured by |
| --- | --- | --- |
| no rows (once per candidate) | vegetation tables, predicates and named values | the vegetation ruler (`Vegetation.cs`, version 2; `dotnet EarthRuler.dll vegetation <candidateDir> <out>`, or `-Level Vegetation`): ordered EIVE, legacy groups and comparer, eight forest mixes, soil covers and groups; constant values from the candidate; both noise implementations on every V salt, negative/positive coordinates and lattice neighbours with extreme seeds; settings ladders, coral and desert comparisons with both outcomes witnessed, all fauna-mask cell centres and sampled boundary neighbours, fire island threshold, turf quantiles and the snow-line reference; first table reads on 32 threads in one fresh process per culture (invariant, de-DE, tr-TR), every dump equal to the sequential oracle. No model, world or data store |
| no rows (once per candidate) | climate formulas and tables | the climate ruler (`Climate.cs`, version 4; `dotnet EarthRuler.dll climate <candidateDir> <out>`, or `-Level Climate`): HotDesert's full grid and threshold neighbours, aridity at every knot and neighbour, exceptional inputs and the rain grid; static readonly double[] shape of both aridity tables, their sequential canonical hash and cold first use on 32 threads in each of 20 fresh processes (all 640 hashes must match); ClimateSample.AridityOf, the season kernel, day shapes, climate code tables, sky settings, stone lists, spawn time and date tables; both season callers on every day of 108- and 365-day years, both hemispheres and season overrides; AstraTerra longitude and sky-look callers with absent, binding, missing, throwing and void-returning fakes, exact ordered logs and binding flags. Missing name-map members, duplicate owners or uncovered comparison outcomes and knot intervals fail the run |
| `exp-groundcolumns`, `exp-groundcolumns-terrain/linear2000/log2000/seamgutter`, `exp-regionalrocks`, `tab-earthRocks-*`, `tab-earthRockFloor-*`, `tab-earthGroundDepth-*`, `tab-earthSoil-vanilla`, `rules-GeologyRulesVersion-3/4`, `rules-RockSet-1` | ground columns, rocks, soil, the rock floor | ground columns (`src/Ground/Core`), the ores' Core (`src/Ores/Core`) and regional geology: the ground ruler, `Ground.cs` (`dotnet EarthRuler.dll ground <mod> <store> <params> <out> [<reference>]`, SU-0013 O1, version 3 for O2, version 4 for the geology mutation sample: the bed layout and reference surface at each sample, columns just inside the poles, the clay and peat factors over synthetic sites, and the row `release-2.0.0-10` (a rules 2 world at 1:10); version 5: columns over rules 2-3's polar nunataks (88.7 S, 147 W, the only class change near a pole) and the row `release-2.0.0-1000` (the 2.0.0 world at 1:1000 with the widest transition, 512 blocks, whose warp takes them past the pole); exit 0 only when equal to the reference, 1 different or refused, 2 missing data, 3 an empty subcase; through `tools/Invoke-Ruler.ps1 -Level Ground`, the ruler's build with only the candidate's DLL, against a baseline's SHA256SUMS; eleven rows by default). Since version 3: the code tables (`DefaultDensity`, `IsBasinCode`, `SimilarHost`'s families) swept whole; ground columns on at every depth choice (`exp-groundcolumns-*`: the linear curves through the columns, the rounding and the ore plans); the packed assets unpacked with the candidate's `maxBytes`, and the shared helpers' and geology Core's constants and optional defaults measured; regional geology (`RockWorld` over the places, the poles and the polar gutters, the seam gutter's edges with the sample's fallback beside them (`exp-groundcolumns-seamgutter`), deposit sites and their model columns) and the vanilla strata's reference over the row's model (`ProbeSources.Build`). T2 (SU-0013 O2, version 5 unchanged) checks the geology samples on eight threads with two worlds interleaved, writes `.threads`, and fails the row on a difference. **Its acceptance does not cover the catalogue bodies whose ore rules 5 valley search passes its budget** (1,000,000 columns): none at 1:100 and coarser, about 80 a plan at 1:10, each named in a `note excluded` line of the output; their plans and blocks at that scale are outside its acceptance (SU-0013); every other body's plan is measured whole and its placement at sampled columns (a stride grid aiming at 600 or 150 columns a body); in chunks, ground columns, rocks and the ores' passes: level B's ground world (`-World ground`); the rock floor: level B's default world; soil (topsoil, block layers): level B, both worlds |
| `exp-oremaps`, `exp-oremaps-regionalrocks`, `exp-oremaps-groundcolumns`, `tab-earthOreDeposits-vanilla`, `rules-OreRules-5` | ores and ore maps | the ore Core code (ore layers, the deposit catalogue and plan, real bauxite, the heat maps and ore tuning): the ground ruler, `Ground.cs`, as above; the ore adapters in chunks: level B's ground world (14 columns, five on catalogue bodies, one karst column where the temperature decides; since version 5 the prospecting pick, the commands and the reload after `/wgen regen` by its adapter probes) |
| `rules-WaterTableRules-0` | the water table under the ground | Hydrate or Diedrate's aquifer data as Earth writes it: level B's ground world (its PreDone handler, with the fork's Hydrate or Diedrate); the water table's other readers (springs, trees): only through their own handlers |
| `tab-earthNature-vanilla`, `tab-earthAnimalRanges-vanilla`, `tab-earthVesselSeeds-vanilla`, `tab-earthBranchHeight-0/80`, `tab-earthChickensEverywhere-false`, `tab-earthIncludeExtinctAnimals-true` | trees, plants, fauna | **nothing yet** for these values: level B's layer and tall-grass decisions (and the tree pick's shared inputs) run on the default world only |
| `tab-earthMountainSprings-*`, `tab-earthSurfacePonds-*` | springs and ponds (chunk handlers) | level B's `springs` world (version 17): real head/seep placement and wetland acceptance/refusal in eight pinned columns, plus cave paths; other values remain covered by the matrix's params and default-world guards |
| `tab-earthWeather-vanilla`, `tab-earthRainFrequency-0/3`, `tab-earthStormFrequency-0/5` | the weather | the weather ruler (`-Level Weather`); `tab-earthWeather-vanilla` measures the model the row would build, the switch itself is the adapter's (level B and the live check run the default) |
| `tab-earthElevation-glo90`, `tab-earthGlo90Download-*` | where heights are fetched from, not what they are | the default's measurement (they are the default world) |

Also equal to each other, not to the default: `rules-RiverPoolLayout-0` and `rules-RiverPoolLayout-10` (both values give
the same columns at level A's places). Since the settled columns (level A version 3), `rules-Glaciers-0`,
`rules-ReservoirRules-0` and `rules-PerennialRules-0` differ from the default, which they did not in `trial-1`. Every other
row's value is its own. A restructure step's review (gate G4) needs, for each option its area owns, a row or record whose
value differs from the default.

## How to run

```powershell
# level A of a candidate with the ruler of main, over params files
powershell -File tools\Invoke-Ruler.ps1 -Ruler main -Candidate claude/topic -Params tests\SavedWorldDigestTests\worlds\2.2.0.params.txt
# the live check on a headless server (never the author's screen)
powershell -File tools\Invoke-Ruler.ps1 -Ruler main -Candidate claude/topic -Level Live
# against a stored baseline; or record a new one (never overwritten)
powershell -File tools\Invoke-Ruler.ps1 ... -Baseline "C:\VS mods\work\su-0013\baselines\<name>"
powershell -File tools\Invoke-Ruler.ps1 ... -Record <name>
```

Each run writes into a fresh folder under `C:\VS mods\work\su-0013\ruler-runs\` (never the repo): `manifest.txt` (both
commits, every DLL's SHA-256, the probe interface, runtime, processor count, `DOTNET_` variables, the data store's
manifest hash), `SHA256SUMS`, the outputs and logs. Exit 0: everything ran and matched; 1: a difference or failure; 2:
data missing (never a reference value).

## The environment pin

Windows x64, the game's .NET 10, the data store identified by `tools/Ruler-StoreManifest.ps1` (every file of `data`,
`glo90`, `ground` with its SHA-256), no model cache, nothing downloaded, one reading thread. `-Workers 1` sets
`DOTNET_PROCESSOR_COUNT=1` (the model build's parallel steps on one worker); the default leaves it unset: both must give
the same bytes. A file the model asks for that is missing, not the release's, or a GLO-90 tile the store lacks fails
the row (`ProbeDataMissing`, exit 2), also where the game's own reader would take the file as optional; the row's params
file must be readable (else exit 1, never an error value). The missing-file test proves it for a world: `dotnet
EarthRuler.dll missing <mod> <store> <params> <out>` lists the files a short level A reads, then hides each one in turn
(`ProbeSources.Hidden`; GLO-90 tiles: a sample of 8) and expects `ProbeDataMissing` naming it, then reads a probe whose
tiles come from an empty folder on another thread than the one that built it, which must fail on the model's count of
missed tile reads (exit 0 when every absence failed the probe).

Every level A file ends with the input fingerprint (`inputs <n> <sha256>`, `LevelA.Inputs`): the files read (earthdata,
assets, the store's data and GLO-90 layer files, the road file, each GLO-90 tile), by path relative to the mod folder or
the store, with the SHA-256 over their `path sha256` lines; the list itself is the row's `.sources` file. A substituted
input changes the row's value even where the values measured happen to stay.

Baselines live in `C:\VS mods\work\su-0013\baselines\<name>\` (outside every worktree) with their `SHA256SUMS`, whose
SHA-256 is recorded in the hub item SU-0013.

The vegetation ruler writes table elements individually in order, binary32/binary64 values as raw hex bits and strings
as exact UTF-8 hex. Grid measures hash canonical input/result lines in traversal order and record their call counts.
`VegetationConstants.cs` holds the base DLL's literal values, occurrence counts and traversal order, indexed by the 20.8 ledger row,
owner and method; it reads the candidate IL, including private members and compiler-generated local functions. This
also detects changed caller salts even when the noise function itself is unchanged. Explicitly named constants have
old/new field maps or an inline-base/new-field map. The two retained terrain aliases are checked together. No source
file is used as the measured value, and no missing member becomes an empty measurement.

The counts pin how the code is written, so an honest change of a listed method makes its row stale. The check lists every row
that no longer fits in one run (EA-0450). For each one, find the commit that changed the method and follow the number to its
new home; a reader that gave up its own copy for a shared method gets 0 occurrences. Only then write the new count, in a signed ruler
commit. No test runs this level by itself: run it before trusting it.

Since V-R-Final (SU-0013 V, target.md 20.4 step 20) every map row requires V's shape alone: the new owner/member,
and a replaced one gone. The noise row is StableHash.Noise and OpenLandRules.ValueNoise must be absent (V-Unify-Noise);
the snow line is AlpineSurfaceFacts.SnowLine; the soil group lists are SiteSoil's fields SandyGroups, TightGroups,
SandyTopGroups, PoorGroups, ModeratelyPoorGroups, AlbeluvisolGroups, RichGroups, BaseRichGroups, PeatGroups, ClayGroups,
in that order; each named constant is read from its new owner (the two terrain aliases from both). This level can
therefore no longer measure a build from before V: V's base-to-tip proof runs with the ruler of the commit before
V-R-Final, and V-R-Final itself is proved by both rulers giving the tip the same output. Candidate taxa are read from regionaltrees.json and treeregions.json
(their packed .br forms are supported), with explicit prefix, exact-name, case and empty-string edge cases added.

The hidden `vegetation-first-use <candidateDir> <culture>` command resolves metadata before releasing 32 threads at
a barrier. Each thread makes its first table read after release and dumps all tables; a sequential read follows the
joins. Every hash must equal the parent's sequential oracle. The parent starts exactly one child per culture;
barriers have ten-second timeouts, joins share a forty-second budget and each child has a sixty-second timeout.

`powershell -File tests/Ruler/VegetationPlants.ps1 -RulerBin <built ruler from before V-R-Final> -BaselineFile <baseline/su-0013-20's
vegetation.txt> -Scratch <empty folder>` first builds the unplanted git archive of baseline/su-0013-20 and requires the
ruler to measure it as the baseline file, then makes six source copies of it,
plants one changed mix ulp, swapped legacy entries, a strict coral threshold, a shortened desert prefix, a changed
caller noise salt and a misspelt name-map entry, builds them and requires every plant to fail the level or its baseline
comparison. It executes the runner's actual comparison block. `tools/Invoke-Ruler.Tests.ps1` also exercises that block,
its identity exclusions, ordering and SHA256SUMS checks, missing rows, and the actual record/refusal block.

`powershell -File tests/Ruler/VUnifyPlants.ps1 [-Ref <commit>] -Scratch <empty folder>` proves 20.5's unification
probes: it plants eleven faults, one per git-archive copy of the ref, in the unified bodies and at their calls (the tree
temperature distance three ways, the noise smoothing, the meadow range clamp, the snow line's rain range and the rain
each of its two callers hands it, and each of the three summer dryness lapses), measures each copy with this checkout's ruler (the vegetation level, or level A on
new-earth-200) against the unplanted copy, and requires every plant to change its probe's measure line or fail on its
named check. The snow line's callers are pinned by the constants check itself (`VegetationConstants.SnowCalls`: the
four instructions that build each call's argument), because level B's chunks never reach a snow line and level A does
not run the alpine pass.

The climate ruler hashes exact double and float bits in little endian order and strings as length-prefixed UTF-8,
one line per measure in ordinal order, with a call count and a final input fingerprint. Its name map accepts exactly
one old or new owner for each moved member. ClimateSample values are constructed directly with Rain, DrySummer and
PenmanFactor set. The threshold cross grid is fixed by Climate.cs's ThresholdCrossGrid constant.

Version 3 requires Ai and Rain to be static, initonly double[] fields and measures that shape. The sequential oracle
hashes a canonical UTF-8 dump: both arrays' double bits as 16-digit hex, then Aridity with inputs
and results in the same format. It takes the fixed traversal of both tables' knots and adjacent midpoints,
0, -1, -100, NaN and both infinities, with drySummer 0, 0.5 and 1. The first Aridity(95, 0.5) result is retained
too. The oracle hash is printed and measured, together with the process, thread and matching-hash counts.

The hidden climate-first-use command checks the candidate DLL's SHA and resolves only type and member metadata
before starting 32 threads at a barrier. No candidate delegate is created, method invoked or field read before the
barrier releases; each thread invokes Aridity first, then builds the same canonical dump and prints its hash.
The parent starts 20 fresh processes in sequence with its own ruler DLL and candidate directory. A barrier wait over
10 seconds, a child over 60 seconds, a failed child, a missing hash or any unequal hash fails the level; child failures
include stdout and stderr. This covers either owner accepted by the name map without warming the owner first.

Version 2 builds a real climate-only EarthData from the candidate's earth.json and climate.bin, a TerrainModel and
EarthRoot. The fake calendar returns geographic latitude divided by 90, 24 hours per day and either 108 or 365 days
per year. Each day is sampled at hour 9 with no season override and with 0, 0.25, 0.5 and 0.99 as floats. The fake mod
loader returns a real ModTemperature made with its normal constructor without Start, leaving its two noise fields
null. Both private callers' returned degrees are hashed separately and checked bit for bit against the season
formula, with its float override and double calendar paths; the expected season factor is also hashed. Calendar
callbacks count each caller's override and hemisphere branches, and zero coverage fails. The latitude plant changes
SeasonCorrection: its equatorial real swing must be nonzero, since VanillaSeasonDay's zero latitude swing alone
cannot reveal that change.

The AstraTerra fakes have its full system type name and exercise Bind, Clear and Suggest, including repeated calls.
SkyLook's binding path goes through AstraTerraLook.Suggest and records every setting argument and bool outcome;
SkyLook itself has only the settings table. Only longitude owns bound/reported flags. Observations retain return
values, those flags and every formatted log's exact text and level in order. The missing-member and void-return
cases both refuse a suggestion method with the wrong shape. Reflection on required caller members fails loudly.
The shader probe resolves the same game folder as the ruler, expands the four chunk vertex shaders' installed
includes and hashes Patch output at map places 0, 26 and 39; missing files or an unapplied patch fail.

## The tools (each script's own help has every parameter)

| Tool | Why | How |
| --- | --- | --- |
| `tools/Invoke-Ruler.ps1` | the one way a candidate is measured: the ruler from one commit, only the DLL from the other | `-Level A` (offline, `-Rows`/`-Params`, `-Variants`, `-Workers 1`), `-Level Live`, `-Level B` (record, or `-Baseline` to replay; `-WorldFrom` in the record's own old world), `-Level Saved` (`-Releases`), `-Level Missing` (the missing-file test), `-Level Roads` (the roads ruler), `-Level Placement` (the placement ruler); `-Baseline` compares, `-Record` stores |
| `tools/Test-ProtectedPaths.ps1` | a branch must not change its own ruler unnoticed | `-Base <ruler commit> -Tip <branch>`; exit 1 on a ruler change mixed with other files or unsigned |
| `tools/Ruler-StoreManifest.ps1` | the data store is part of the pinned environment | prints the store's identity (SHA-256 over every file's path, size and SHA-256); cached by size and time |
| `tools/Invoke-Ruler.ps1 -Level Weather` | the weather is computed on request, so level A cannot see it (Fable W5) | the weather ruler over the quick and weather rows (`-Rows` for others), against `-Baseline` or `-Record` |
| `tools/Invoke-Ruler.ps1 -Level Vegetation` | offline vegetation members can move while their values stay fixed | one run per candidate, no rows, params or store; `outputs/vegetation.txt` against `-Baseline`'s `vegetation.txt`, or stored by `-Record`. The baseline must match SHA256SUMS; comparison excludes only the single DLL identity line |
| `tools/Invoke-Ruler.ps1 -Level Climate` | climate members can move between owners while their exact values stay fixed | one run per candidate, no rows, params or store; `outputs/climate.txt` against `-Baseline`'s `climate.txt`, or stored by `-Record`. The baseline file is verified against SHA256SUMS; comparison excludes only the DLL identity line |
| `tools/Start-ReloadBench.ps1` and `tools/Test-SameProcessReload.ps1` | the same-process reload A, V, A on the bench (SU-0013 B1, target.md 14.13): what one client process keeps across worlds | the bench, on the author's word: `-PrepareWorlds` once into a new folder, then the base's and the candidate's run on it from one tree; the checker compares the two (exit 0 same, 1 FAIL, 2 cannot run, 3 PARTIAL). **Dialogs:** AgentBridge closes none (`AGENT_BRIDGE_KEEP_DIALOGS=1`). The fixture worlds hold the player's character, kept only on the server's own record of it for each save's hash. The bench requires `pauseGameOnLostFocus` false. The remaining vanilla startup dialogs (first-launch hint, remapping, story generation failed) do not pause. Any pause before a session's record fails the run (the probe's `.paused` marker); nothing is closed or unpaused |
| `tools/Ruler-Coverage.ps1` | every line a restructure moves must have been executed by the probes first (plan 7.2) | level A under Microsoft's coverage collector on one commit, each row checked against the baseline, level B's replay checked beside it; `per-file.tsv` in `C:\VS mods\work\su-0013\coverage` |

## The tiers (plan 7.2, 8.2 step 8), from one full measurement on 29 November 2026

Measured on this PC (32 threads, 63 GB) with other sessions running (the times are upper bounds, not benchmarks):

| Run | Time | What it needs |
| --- | --- | --- |
| level A, quick rows (14: releases and scales), 4 at once | 5 min | the store |
| level A, all 118 rows, 6 at once | 36 min | the store; open land is about 3.5 s of tile work per place |
| variants (warm, reversed order, de-DE, tr-TR) on 4 rows, 4 at once | 25 min | |
| one worker against the default, quick rows | 5 min | |
| live check, one scale (headless server) | 2.5 to 8.5 min | Cylinder World, Hydrology |
| level B, record or replay (headless server, 8 columns) | 3 min | a baseline record |
| saved worlds, the branch's loads of all ten releases (fixtures and the releases' own rings are kept) | 10 min | `C:\VS mods\work\su-0013\saved-worlds` |
| full `tests/Run-All.ps1` | 38 min | |
| coverage, level A over all rows (in one process, 6 threads, instrumented) and level B's replay | over 2 hours (see SU-0013 for the measured time) | |
| timing, five interleaved pairs over 3 rows (base and tip each built once) | 22 min | |

- **Per commit** of a restructure step: `Test-ProtectedPaths`, level A over the quick rows against the baseline,
  `Run-All -Quick` (DepGraph's ratchet is in it). About 10 minutes.
- **Per pushed step**: the above, level A over all 129 rows, level B's replay, the live check at 1:100 and the
  missing-file test (`-Level Missing`: new-earth and release-2.2.0, every file hidden and every mod file damaged in turn,
  a sample of tiles; about 30 minutes each, run beside level A). About 75 minutes.
- **Per area, before its review**: the above, the saved worlds, the full Run-All, the variants, one worker against the
  default, the live check at all five scales, coverage on main before the area moves, and timing against main. About
  three hours, most of it unattended.

Performance noise, measured with `tools/Ruler-Timing.ps1 -Base 582abfe6 -Tip 582abfe6` (the same code on both sides,
five interleaved pairs over release-2.0.0, release-2.2.0 and new-earth-200, no run started with the processors at 30 %
or more): the pairs' tip/base totals were 0.986, 1.000, 1.004, 0.988 and 0.982, median 0.988. A branch whose median
tip/base lies between 0.98 and 1.01 is inside the noise; outside it, run the pairs again in a quieter hour before
judging, and say the load beside the number. Per row, the model's build varied by up to 5 % and the measures by 1 %
between pairs. The rows' cost is uneven: release rows about 15 s, today's 1:200 world about 120 s (open land), the
built-in heights row about 6 minutes (its random rows reach open land all over the world), so timing uses the three.
(`C:\VS mods\work\su-0013\timing\aa-582abfe6`)
