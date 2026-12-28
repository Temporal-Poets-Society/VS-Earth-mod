# Host

What knows every mechanic: EarthMapSystem, EarthWorldGen as the registrar, the patch table (PatchVanilla, OreVanilla),
EarthCommands and WhereReport, placed here by `docs/architecture/target.md`; SelfTest, still in `src/`, goes to the
probe project in step B2's probe sub-step. `EarthWorldGen.RegisterPasses` makes the world-generation registrations directly.

## What the player sees

The `/earth` commands (`EarthCommands`). Otherwise nothing of its own: the order in which Earth's world generation runs,
and Earth's patches on vanilla, bound once.

## Who may ask what

`EarthCommands.Register` makes every `/earth` subcommand but `date` (`EarthDate`) and gives each its privilege. Two
rules, as game preconditions, sit in `CommandAccess.cs`:

- **Hidden resources for admins and creative players** (`CommandAccess.AdminOrCreative`; EA-0431, the author's "admin
  and creative", 21 December 2026, for `/earth ores` and every command like it): `ores` (the nearest known ore places with
  their coordinates), `geology` (the blocks down the player's column, ores and caves among them), `water` (the water table
  and the aquifer's rating, which survival players read with a prospecting pick), `volcano` (a vent's place and interior),
  `propick` and `orelayers` (ore around the player), `woods` and `census` (trees, plants and animals in the loaded land),
  and `where`, `trees`, `fauna`, `plants` and `placement` (what may live, grow and spawn here, the animals' territories).
  A caller with `controlserver`, or a player in creative mode, may ask them.
- **Once in 5 seconds per player** (`CommandCooldown`; EA-0432): `site` (its search for the sea reaches 10 km) and
  `volcano` (a plan made from fine heights), both on the main thread.

Open to every player (`chat`): the bare `/earth`, `info`, `forest`, `site` and `elevation`'s status: where the player is,
its climate and what the land around shows anyway. `tp` needs `tp`, `date` needs `time`; every other subcommand (`story`,
`map`, `siterules` and the other test helpers) needs `controlserver`. `tests/CompositionTests` (`CommandChecks.cs`) asks each subcommand as a
survival player, a creative player and an admin.

## What a player's game takes from the server

EA-0432: a player's game checks what the server sends before it builds anything from it, since a broken or hostile
server could otherwise freeze or crash it. `OnParams` asks `EarthParams.ClientRefusal` (world height and sea level within
the game's, a vertical scale with finite heights, a layout that places the Earth) and runs as in a world without Earth
when it refuses; the weather keeps vanilla's past its settings' ranges (`EarthWeather.Watch`, `EarthMapConfig`'s
`MaxStormFrequency` and the others); `SeasonData.AddTile` keeps no tile under a degree across, no tile over twice its
uncoded size and at most 128 MB of tiles (`OnSeasonTile` says once when it drops one).

## How, step by step

1. **The order of EarthWorldGen's registrations** (`EarthWorldGen.RegisterPasses`): twelve registrations made directly,
   in the order the game is asked. They are init, the two RunGame callbacks, the map-region handler, then the chunk
   handlers: the surface pass, known hot springs and roads (Terrain); the terrain pass and road surfaces
   (TerrainFeatures); the rock floor (Vegetation); and the shore strip plants and road plants (PreDone).
2. **The calls** (`EarthWorldGen.RegisterPasses`): each call takes EarthWorldGen's function for its hook. A chunk
   handler is registered in EarthWorldGen's guard, and the surface pass's delegate is kept as the one registered.
   `tests/CompositionTests` pins the order as a literal list.
3. **The patch binders** (`PatchVanilla.Binder`, `PatchVanilla.FaunaBinder`, `PatchVanilla.PlantsBinder`, and
   `GeologyBinder`, `OresBinder`, `DepositDepthsBinder` and `VanillaStrataBinder` for tables with several features):
   `EarthMapSystem.Start` makes each adapter's binder and hands it to the adapter's `Wire`; the lapse's binder goes to
   `ClimateLapse.Patch`. Each binds its table on the Harmony instance the adapter makes with its own id, at the moment the
   adapter binds, and says which features are on. Plants gets two views of one table: only the main view applies it, while
   the second reports the independent on-tree result.
4. **The hand-off** (EarthMapSystem's Start, 0.05): fauna and plants are wired first, before any wiring that can throw.
   `EarthFaunaSystem.Wire` gets the root and fauna binder; `EarthPlants.Wire` gets the root, plants binder and a deferred
   placement-catalogue lookup. The other adapters then get the root (`src/Root/README.md`) and, where they bind a table,
   their binder: thunder, snow light, weather (with the seasons report), geology, ores, deposit depths, vanilla strata,
   water table, ground moisture and the forest floor, in that order. The volcano owner gets the pass state; its bound
   `InCrater` goes to `EarthSprings.Wire` and `EarthWorldGen.Wire`, and `CraterCarves` goes through geology to ground.
   Springs also gets the root and pass state. Then the lapse binds (`ClimateLapse.Patch`).
   Each `WorldGenerationContext` receives `KeepsPondOff` bound to its current road pass and the volcano's `InCrater`
   before publication; regen builds a new binding. `SpringsAndPonds` reads these functions from that context.
5. **The tree coverage bridge** (`PatchVanilla.LoadedTreesPostfix`, vanilla's tree-list load): calls
   `EarthTrees.ReleasePickers`, snapshots `EarthWorldGen.Instance`, reads its live catalogue and calls
   `EarthTrees.ReportCoverage` with that catalogue and logger. It does not test the context or `Active`: vanilla loads trees
   before Earth's generation registrar starts, and delaying the report would lose it.
6. **The live vegetation reads** (`EarthWorldGen`, explicitly through `IPassState.ICurrent`): seven one-call forwarders
   expose `NoiseSeed`, `RegionalTrees`, `DesertTreeRanges`, `TraceTreeSelections`, `TreesOff`, `WaterTable` and `Logger`.
   `EarthTrees.PickPrefix` takes one current snapshot and passes it to `EarthTrees.Pick` and `EarthTrees.ColumnSiteAt`;
   `EarthCorals.Allowed` takes the same kind of snapshot and retains its active/model guard. `WaterTable` stays lazy and
   returns `IColumnSites`, explicitly implemented by `EarthWaterTable`.

## Why

- **Only EarthWorldGen's handlers are registered in one place.** A pass's order is registration order, and vanilla registers between
  Earth's owners: in Vegetation, vanilla's GenRivulets sits between the volcano interiors (EarthVolcanoes, 0.71) and the
  springs (EarthSprings, 0.91). One registration moment cannot reproduce that, so each other owner registers at its own
  start order.
- **The binding stays in the host, the moment stays with the adapter.** The binders do what the adapters did inline, so
  the Harmony ids, the tables and the binding moments are unchanged.
- **The hand-off comes before the lapse binds.** Wiring only sets fields. An exception from Harmony in the lapse bind
  would otherwise leave the adapters unwired; the loader logs a failed Start and goes on.
- **Two dependencies the graph does not see**: the binders (delegates of Harmony to bool) and the seasons report (a
  delegate over EarthMapSystem's own report). The second is a delegate because the climate hook reads the weather: a
  typed edge back would make a cycle across the weather and climate folders.

## The whole order (standard world type, game 1.22.7)

Each pass's handlers as the game holds them (`tests/HandlerOrderProbe/reference`), with Earth's owners and vanilla's and
Cylinder World's between. `tools/HandlerOrderCompare` checks a live record against this whole list.

| Pass | Order |
| --- | --- |
| Terrain | 1 GenTerra replaced by EarthWorldGen (in place); 2 GenRockStrataNew replaced by EarthVanillaStrata (in place, at WorldReady); 3 vanilla GenPartial; 4 vanilla GenDevastationLayer; 5 GenBlockLayers in BlockLayerAdjustments' chunk scope (in place); 6 surface pass, 7 known hot springs, 8 roads (EarthWorldGen); 9 volcano craters and ash (EarthVolcanoes) |
| TerrainFeatures | 1-7 vanilla (terrain post-process, hot springs, dungeons, deposits, structures, ponds, structures' post-pass); 8 Cylinder World's seam; 9 terrain pass, 10 road surfaces (EarthWorldGen) |
| Vegetation | 1 vanilla story structures; 2 vanilla vegetation and patches; 3-4 Cylinder World's seam; 5 rock floor (EarthWorldGen); 6 volcano interiors (EarthVolcanoes); 7 vanilla GenRivulets; 8 springs (EarthSprings); 9 Cylinder World's rivulets in ice; 10 vanilla light |
| PreDone | 1 vanilla creatures; 2 water table (EarthWaterTable); 3 shore strip plants, 4 road plants (EarthWorldGen) |

InitWorldGenerator: EarthOres, EarthDepositDepths and EarthVanillaStrata (18-20), EarthWorldGen (23),
EarthVolcanoes (24), EarthSprings (26). Map regions: EarthGeology's salt mask (6), EarthWorldGen (9, last).

## Data and sources

None.

## Rules numbers

None.

## Tests and probes

- `tests/CompositionTests`: the twelve registrations as a literal list, in order with their world type and pass, each
  chunk handler and its guard name, the surface pass's delegate, the RunGame callbacks and the init and
  map-region handlers by identity. `WireChecks.cs` pins the early fauna/plants wiring and binder application;
  `TreeReadChecks.cs` pins the seven live reads and coverage bridge; `VegetationLifecycleChecks.cs` pins publication,
  activation, replacement and nested scope behavior. `PassStateChecks.cs` pins every forwarder's shape.
- `tools/HandlerOrderCompare`: a live handler-order record against the reference, every list whole.
- `tools/Test-PatchOrder.ps1`: the patches' run order on four starts. `tools/Test-SameProcessReload.ps1`: the same over
  a reload in one process.

## Limits and what comes next

- The patch tables other than the host's binders are bound by their
  adapters through `PatchVanilla.For` until their steps give them binders the same way.
- The weather patches of EarthWeather, RainStreaks and VanillaWindVector bind with their own Harmony, outside the table:
  putting them in the table's form would change how a failed patch is handled (per patch against per feature).
