# Root

The composition state and model builder: what holds one world's Earth on one side, and assembles the model that the
game and offline probes read. `EarthRoot` holds the session; `EarthModelBuilder` builds the model. The small interfaces
beside them let adapters use host services without depending on the host's concrete types.

## What the player sees

Nothing of its own. It gives Earth's terrain, weather, rocks, ores and soil the same world's settings and geography,
and keeps one world's choices separate from the next world opened in the same game.

## How, step by step

1. **Hold the session** (`EarthMapSystem.Start`): the host's field initialiser makes one root per side and world session.
   Start sets the root's `Api` and `Stopping`, `EarthMapSystem.StartServerSide` its `ServerApi`, and world setup its
   `CreatedThisStart`, all through their internal setters. The host fills the other state (`Params`, `Data`, `Model`, `Seasons`,
   `Config` and, at StartServerSide, `NewWorldAtStart`) through their internal setters, and the sky through `EarthRoot.SetSky`.
   Before all that, the host's `StartPre` wires the vertical bootstrap (order -0.05, so its Start comes before the host's):
   `EarthVerticalBootstrap.Wire` takes the root, `PatchVanilla.Binder` of the sea-level table and the season tint's start.
2. **Wire the readers** (`EarthMapSystem.Start`, order 0.05): fauna and plants come first, before any wiring that can throw.
   `EarthFaunaSystem.Wire` receives the root and `PatchVanilla.FaunaBinder`; `EarthPlants.Wire` receives the root,
   `PatchVanilla.PlantsBinder` and the deferred placement-catalogue lookup. These calls only store the root, binder factories
   and lookup: no table is applied and the placement catalogue is not read yet. Thunder, snow light and weather follow through
   `EarthThunder.Wire`, `SnowMeltLight.Wire` and `EarthWeather.Wire`, with the thunder and snow-light binders and the
   seasons report. `EarthElevationSystem.Wire` follows with the root alone (the GLO-90 store reads its config, params and
   stopping token), then `EarthWorldGen.Wire` (the registrar reads the root's state and saves through `EarthRoot.SaveParams`;
   the host keeps no forwarder of it, and `EarthCommands` is built with the root). The following calls run next, in this order; every row receives the root.

   | Call | Other inputs supplied by Start |
   | --- | --- |
   | `EarthGeology.Wire` | pass state, `PatchVanilla.GeologyBinder`, layer and deposit factories, reload pruning, vanilla ore tables |
   | `EarthOres.Wire` | pass state, `PatchVanilla.OresBinder`, the same vanilla ore tables |
   | `EarthDepositDepths.Wire` | `PatchVanilla.DepositDepthsBinder` |
   | `EarthVanillaStrata.Wire` | pass state, `PatchVanilla.VanillaStrataBinder` |
   | `EarthWaterTable.Wire` | pass state |
   | `EarthForestFloorSoilSystem.Wire` | none |

   Wiring sets fields; binding runs when an adapter that was handed a binder invokes it on its own Harmony instance (the
   water table and the forest floor get none). `EarthMapSystem.Start` makes the fauna and plants binders with
   `PatchVanilla.FaunaBinder` and `PatchVanilla.PlantsBinder`, and the thunder and snow-light binders with
   `PatchVanilla.Binder` (each table and feature); the lapse's binder goes to `ClimateLapse.Patch` after all the hand-offs.
   Plants' two bound-table views share one patch-table instance, and only the main view applies it. Server-only systems are
   absent on clients, so their null-conditional calls evaluate no arguments; the forest-floor system receives the root on both sides.
3. **Assemble the model** (`EarthParams.BuildModel`): build from the params, then `EarthModelBuilder.Glo90` attaches
   fine heights and water layers; `EarthModelBuilder.Ecology` attaches rule data; `EarthModelBuilder.RoadLayout` and
   `EarthModelBuilder.RoadMeadows` lay out roads and their meadows. `EarthModelBuilder.Seal` publishes and seals the
   companions' terrain plan and attaches the column store. `ProbeSources.Build` runs these steps for the probes;
   `EarthModelBuilder.Client` builds the client's climate-only model, which no seed decides.
4. **Publish and persist** (`EarthRoot.RaiseParamsReady`): subscribers through either root or host share one ordered list;
   a throwing handler is logged and the next runs. `EarthRoot.ClearParamsReady` clears it at disposal.
   `EarthRoot.SaveParams` serialises enabled params to the server save when a server API is present. A joining player gets
   `EarthParams.ForPlayers`: a copy without the generation seed and the sites of story places and companion mods (decision 0130).

## Why

- **Downward dependencies.** Adapters read the root's state and interfaces; the host knows which implementations to
  supply. The layer boundary is specified in `docs/architecture/target.md`, sections 14 and 15.
- **One lifetime, one writer.** The root has no static member. Only EarthMapSystem calls its state setters and event
  raiser/clearer; adapters can save changes to the params through the narrow save method (decision 0002).
- **Order matters.** All wiring precedes the lapse bind, so a Harmony exception there cannot leave adapters unwired.
  The shared event list preserves subscription order; pass callbacks can outlive the session that registered them.
- **A world is new once.** A first start that stops before the params are stored leaves the save written, so
  the game's new-save flag is false on the retry; `WorldOptions.IsNewWorld` counts the creating mark
  (`EarthParams.CreatingKey`) instead, but only while the world has no Cylinder World record. That record is saved
  once a world runs, so a mark left behind (Earth removed after a failed first start, the world played, Earth added back)
  never makes a played world new again.
- **Mechanics keep their owners.** The layer/deposit interfaces let layers run under either ore choice (decision 0060)
  and keep decision 0109's rock/ground separation; the root's seasonal layer follows decision 0086.

## Data and sources

No independent file reader. The host supplies the save's `earth-params`, `ModConfig/earth.json`, Earth data and seasons.
The builder's callers supply `earthdata/` and `ModData/earth/` data, Copernicus GLO-90 tiles and water layers, road data, and
`assets/earth/config/zones.json`, `soil-site.bin`, `wetlands.bin`, `wetland-cuts-1.bin`, `wetland-cuts-2.bin` and `floodplains.bin` from that config folder.
`EarthModelBuilder.IGlo90Sources` and `EarthModelBuilder.IEcologySources` are implemented by the elevation system and
world-generation rules; `ProbeSources` implements both directly. Source credits belong to
`earthdata/ATTRIBUTION.txt` and the owning mechanic pages; `seasons-1.bin` uses CHELSA and ERA5 (decision 0086).

## Rules numbers

No saved rule number belongs to the wiring, pass-state interface or binders. The root holds the world's params;
the model builder applies their saved choices. `EarthParams.SeasonRules` (210) is 0 for the climate's season shape,
1 for the monthly layer; `EarthRoot.SeasonLayer` is null without season data. Geology, ground and ore rule values and
branches are documented in `src/Geology/README.md`, `src/Ground/README.md` and `src/Ores/README.md`.

## The seams

- **Host -> Root; adapters -> Root.** The host supplies state; readers depend on this lower folder. Weather reads
  `EarthRoot.Params`, `EarthRoot.Data`, `EarthRoot.Config`, `EarthRoot.Model`, `EarthRoot.LongitudeAt` and
  `EarthRoot.ParamsReady`; thunder and snow light subscribe to the event, and snow light also reads params.
  Fauna and plants keep the wired root and read its params, model and config only at WorldReady or later; plants invokes
  its deferred placement lookup then, not at wiring. Climate reads params, data, model, `EarthRoot.SeasonLayer` and
  `EarthRoot.Api`. The rock/ore/ground adapters read
  params and model as needed; geology also uses `EarthRoot.Config`, `EarthRoot.Stopping`, `EarthRoot.CreatedThisStart`
  and `EarthRoot.SaveParams`. Ores also reads config and saves params. The forest-floor behaviour reads params through
  `EarthForestFloorSoilSystem.Root`. `EarthRoot.ServerApi` supports the save method.
  Params are null before ready; config and the server API are server-only. The client's model is climate-only.
- **Adapters -> pass interface; host implements it.** EarthWorldGen explicitly implements `IPassState`.
  `IPassState.Guarded` wraps a handler on the held registrar. `IPassState.FailedPass`, `IPassState.ThrowIfRefusedChunk`
  and `IPassState.RockFloorTop` forward to static paths. `IPassState.Current` reads the running registrar, possibly null;
  hold that nested `ICurrent` for consistent reads of `ICurrent.Active`, `ICurrent.Model`
  and `ICurrent.Api` across a world change. Springs use this current-world view.
  V adds seven live tree reads to that view: `ICurrent.NoiseSeed`, `ICurrent.RegionalTrees`, `ICurrent.DesertTreeRanges`,
  `ICurrent.TraceTreeSelections`, `ICurrent.TreesOff`, `ICurrent.WaterTable` and `ICurrent.Logger`, each a one-call
  forwarder on EarthWorldGen. `EarthTrees.PickPrefix` snapshots Current once and passes it to `EarthTrees.Pick` and
  `EarthTrees.ColumnSiteAt`; `EarthCorals.Allowed` uses the same view for its active/model guard.
- **Trees -> column sites; Ground implements them.** `ICurrent.WaterTable` returns `IColumnSites`, looked up only on a
  site-grid cache miss. `EarthWaterTable` explicitly implements `IColumnSites.SiteGrid` as one call to its existing grid
  builder, so Root does not depend on Ground's concrete water-table system and the tree pick need not construct it.
- **Adapters -> binding interface; host -> patch tables.** Geology and ores receive binder functions that return their hook records, moisture one that returns a success flag.
  Deposit depths and vanilla strata receive `IBoundTable`: `IBoundTable.Apply` binds, `IBoundTable.On` reports success,
  `IBoundTable.StillInPlace` checks the binding, and `IBoundTable.Release` restores replaced handlers. The strata binder
  reads registered handlers at Apply, so it includes registrations after Start. `EarthMapSystem.Start` makes the thunder,
  snow-light and ground-moisture binders with `PatchVanilla.Binder` (each table and feature) and hands them to the adapters'
  `Wire`.
- **Host -> factories; Geology -> ore services.** Start supplies factories for `EarthOreLayers` as `GeologySession.ILayers`
  and `DepositFilter` as `GeologySession.IDeposits`, plus the `EarthOreLayers.PruneDeposits` reload delegate.
  Layer callbacks run Ores -> Geology through `EarthGeology.RebuildLayerTable` and `EarthGeology.RegionalRock`.
  One `OreVanilla.Tables` implements `EarthOres.IVanillaTables` for both adapters' host, indicator, parent and rate reads.
- **Other mods -> host forwarders -> Root.** The host's params, model, data, config, seasons, params-ready event and
  longitude members forward here; `docs/REFLECTION-SURFACE.md` lists the external contracts. Probes -> builder use the
  source interfaces above; the builder calls those sources, which own file access.

## Tests and probes

- `tests/CompositionTests`: root lifetime, event order/errors/clear, forwarders, writer scan, Start and binder order;
  pass-state forwarding and calls across no/current/replaced sessions, layer implementations and column-store ownership.
- `tests/ReflectionContractTests` pins the host's external forwarders; `tests/PatchVanillaTests` checks patch contracts.
- `tests/Ruler/Publication.cs` checks wired roots/pass references at startup and generation/soil-tick entries, including
  worker threads; the forest-floor root is checked at report time.
  Level B's default/regional/ground worlds and `tests/Ruler/AdapterProbes.cs` cover regions, forestfloor, geology, pick,
  census, codes, store, moisture, treesites and regen families; `tests/Ruler/HostPaths.cs` and `tests/Ruler/StoreThreads.cs`
  cover table paths and races. `tests/Ruler/Ground.cs` measures the model and rule queries through the shared builder.
- `tools/Test-PatchOrder.ps1`, `tests/HandlerOrderProbe` and `tools/Test-SameProcessReload.ps1` cover order and reloads.

## Limits

- World setup, params resolution/repair, model caching and upgrades belong to EarthMapSystem in `src/Host`.
- Other adapters also read EarthMapSystem; these interfaces cover only the services described above.
- Adapter mechanics' open issues are listed beside their mechanics, rather than owned by this folder.

Restructure: SU-0013's model builder (phase 0b), root (B1) and adapter seams (O2); `docs/architecture/target.md`.
