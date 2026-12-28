# Probing: the one model builder and the probe interface (SU-0013 plan 7.1)

## Why

The restructure is judged by measured output: every reference value must come from the very object world generation
reads. Before this, the game set the terrain model's layers in four places (`EarthParams.BuildModel`,
`EarthElevationSystem.AttachServer`, `WorldGenRules.Load`, `EarthWorldGen`'s road and seal steps), and each offline test
copied the parts it knew of. They had drifted: `SavedWorldDigestTests` and its copies never attach the streams layer or
the lakes' depths, so their digests of a GLO-90 world with lake rules measured a model no server builds.

## How

- `src/Root/EarthModelBuilder.cs` holds every step that sets something on the model, moved there unchanged, in the game's
  order: `EarthParams.BuildModel`, `Glo90`, `Ecology`, `RoadLayout` + `RoadMeadows`, `Seal`; and `Client` for the client's
  climate-only model. The game calls each step where it called its own code; the steps read files through the game's
  sources (`EarthElevationSystem`, `WorldGenRules` implement the interfaces, with their release-file policy and logging).
  `ProbeSources.Build` runs the same steps in the same order for a probe.
- `Probe` (this folder) is the stable interface every reference output reads Earth through: `Height`, `Column`,
  `SettledColumn`, `ColumnWithoutReservations`, `ClimatePixel`, `Climate`, `ForestMap`, `ForestPotential`, `ShrubPotential`,
  `OpenLandClass`, `TreeKeep`, and the frame (`FromGeo`, `ToGeo`, `MapHeight`, `SeaLevel`). Records come back as
  `ProbeValues`: every field by name with its exact bits. `Describe()` states what the model holds and every file read.
- `Probe.Offline(params, modRoot, store)` builds the model with `ProbeSources`: the mod folder (an unpacked Earth zip or
  the build's mod folder) and the data store (`VintagestoryData\ModData\earth`), the game's own readers and checks, no
  model cache, no companions, nothing fetched, and the store only read (nothing set aside or fetched again). Every file
  the model asks for, when it is built or at any later read, must be there and be the release's: a missing,
  unreadable or substituted one is kept in `ProbeSources.Failures` and throws `ProbeDataMissing`, also where the game's
  own reader would take it as an optional file that isn't there (climatefix, temperature-1318.bin, the decision 0031 grids)
  or catch what was thrown; after that every read of the probe throws (gate 1 condition 1). Each GLO-90 tile is
  checked at its first read against the release's heights checksum compiled into Earth (as the game's
  `DemDownloader.KeptMatches`) and recorded; a damaged tile is left where it is (`FineElevation.ReadOnly`). A GLO-90 read that took
  other heights for a missing tile, on any thread, fails the probe's next read too (the model's own count,
  `FineElevation.MissedReadsHere`, never reset; no check to call or skip; gate 1 condition 3). That is the environment pin's rule: missing data is a failure, never a reference
  value. `ProbeSources.Read` lists every file read by its path relative to the mod folder (`mod/...`) or the store
  (`store/...`) with its SHA-256.
- `Probe.Live(model, params)` wraps a running server's model (the probe mod beside Earth).

## Rules for the restructure

- Members of `Probe` keep their names, arguments and the meaning of each value. Only the wiring behind them changes,
  in commits that change nothing else. A new member raises `InterfaceVersion`; none is ever changed or removed.
- The layers and rules fields of a world's model are set by `EarthModelBuilder`'s steps (and `EarthParams.BuildModel`).
  These other writes are known, each with how the probes stand to it (gate 1 condition
  4; a check that enforces the list is an open point of the gate):
  - `StoryPlacer.cs:228-229`, a new world's first start, before `Seal`: a story location moved to fit the ground gets a
    flat zone in the model and in the params (`p.Zones`), which the save keeps; `BuildModel` adds the params' zones, so a
    probe of the saved params has them (the live check compares the server's model with one built from its save).
  - `TerrainPlanning` handlers (Earth Ruins, Underground Cities), before `Seal`: companions' reservations. No probe runs
    them; `ColumnWithoutReservations` is the column without any.
  - `EarthCommands.cs:133`, `/earth siterules` (an admin's command, refused on a non-creative world unless `anyway`):
    `TerrainModel.SiteRules` for the chunks made after it. Not a world's saved state; no probe runs it.
  - `EarthVolcanoes.cs:317`, when the volcano plans are published: `TerrainModel.Carved`'s Craters, read by
    `TerrainModel.GetSurfaceColumn` (maps) only, not by `GetColumn`. Level A does not read surface columns.
  - `EarthMapSystem.cs:451`, after start-up: `RiverNetwork.ReleaseStartupData` frees the reaches; `Describe` says only whether
    the model has rivers, which both sides agree on.
- `Height`, `Column` and `ColumnWithoutReservations` are the model's columns (what the column store holds and later passes
  read); `SettledColumn` is the column as the terrain pass draws it, settled with its neighbours (`ChunkSettler`).
- Ground columns (rock layers and soil), regional rocks, ores and ore maps, ore layers, the rock floor, trees, plants and
  fauna have no `Probe` member. **Decision, signed by the SU-0013 coordinator, 29 November 2026 (gate 1 part 2,
  Fable W4):** ground columns are measured by no level today: level A does not read them, and level B records one world,
  the default (`GroundColumns=0`, `RegionalGeology=False`, `RegionalOres=False`, `OreLayers=0`, `RockFloorDepth=0`), so the
  matrix rows that turn them on (`exp-*`, `tab-earthRocks-*`, `tab-earthRockFloor-*`, `tab-earthSoil-vanilla`, the ore
  and geology rules rows) give level A the default's value. That is acceptable for gate 1 and for the weather pilot.
  Before the ground, geology, ore, soil or rock-floor areas move, a `Probe` member for ground columns (GroundColumn, interface 4, dense over the
  matrix's ground rows; `tests/GroundColumnsTests` shows they can be built offline from `GroundColumns.Load` and a site)
  or level B recorded on worlds with each of those options on must exist. Trees, plants and fauna: level B's tree,
  layer and tall-grass decisions on the default world only.
