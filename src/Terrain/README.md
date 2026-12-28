# Terrain

The game-free terrain-column model and its saved-rule facts, companion planning, shared caches and climate/ecology queries,
plus the game writer and the handoff to surface passes. The fifteen `TerrainModel` fragments form one partial type.

## What the player sees

Every chunk column combines real land height, coasts, lakes, rivers, streams, islands, ice and local detail into rock, water
and ice at consistent levels. Companion pads and expanded landscapes apply only within their sealed plans. Caches reuse
columns and expensive model-build results without changing terrain. The writer replaces vanilla's base terrain while leaving
strata, caves, soil, vegetation and structures to their own passes.

## How, step by step

1. **Seal companion planning** (`CompanionPlan.PublishOnce`): let companions register pads and expansions once, then seal the
   model. `TerrainModel.RegisterTerrainReservations` rejects duplicate, overlapping, story-intersecting and seam-intersecting
   pads. `TerrainModel.RegisterTerrainExpansions` validates bounds and overlap. `TerrainModel.PlanSealed` is the column
   store's stability precondition.
2. **Enter the column pipeline** (`TerrainModel.GetColumnWithoutReservations`): find a containing expansion and project the
   physical position to its source geography. `TerrainModel.ColumnForExpansion` wraps the real seam when required and creates
   one `TerrainModel.ColumnWork` for shared works, coast and island lookups.
3. **Build the natural column** (`TerrainModel.NaturalColumn`): sample the terrain grid, apply works-of-1318 water decisions,
   suppress canal-zone water, and choose outline lakes or the grid column. `TerrainModel.GridColumn` combines coarse or fine
   land heights, summit restoration, detail noise, lake holds, coast profiles, sea and lake water, dry land, beaches and ice.
   `TerrainModel.FineLand` selects full GLO-90 with its own summit lift or included coarse GLO-90 where available.
4. **Apply the stages in their fixed order** (`TerrainModel.ColumnForExpansion`): start with `TerrainModel.GutterColumn` or
   `TerrainModel.NaturalColumn`; then run `TerrainModel.ApplyIslands`, `TerrainModel.ApplyRiver`, and
   `TerrainModel.ApplyMouth` for a dredged sea column; then `TerrainModel.ApplyStream`, `WadiFans.Apply`,
   `SeaChannels.Apply`, `NavigableStraits.Apply` and `TerrainModel.ApplyShoreStrip`. Expansion flow transformation and story
   flat zones follow. `TerrainModel.GetColumn` applies eligible companion pads last, but not to water, rivers, beaches or ice.
5. **Shape detail and the seam** (`TerrainModel.Detail`, `TerrainModel.SeamNoise`): use relief-scaled sub-cell noise and blend
   it across a real seam. `TerrainModel.GutterColumn` supplies plain gutter fades, Antarctic land or ice bridges, carried seam
   seabed and carried land according to the saved gutter rules.
6. **Shape lake beds and river mouths** (`TerrainModel.LakeDepthAt`, `TerrainModel.LakeBedTop`,
   `TerrainModel.LakeTrough`): use real or area-derived depths, preserve available ETOPO bathymetry, trace shore distance
   beyond the outline reach and ease river channels into lake beds. River stages also join outline water, blend solved flow,
   form channels, banks, valleys, rapids and dry beds, and reconcile river and sea beds at mouths. Under grid lake rules 1
   `TerrainModel.GridLakeBedTop` gives the grid's lakes the same bed curve at their own depth, inside the shores they had.
7. **Answer climate and ecology queries** (`TerrainModel.ClimatePixel`, `TerrainModel.ClimateCorrection`): pack real surface
   climate for vanilla's map and compensate for its temperature clamps. `TerrainModel.ForestPotential`,
   `TerrainModel.ShrubPotential`, `TerrainModel.TrueTemperature` and `TerrainModel.FrozenAllYear` use real elevation,
   climate, zones, wetlands, fire and river belts, with `ClimateSampler.Lapse` as the one lapse (`TerrainModel.LapseOf` for the
   readers whose floor generation fixes 6 changed, EA-0255).
   The narrow reads do not widen those public
   contracts: `TerrainModel` explicitly implements `ILocalClimate.ClimateAt` and `ILocalClimate.RiparianRain` for
   `RegionalFaunaClimate.At`, and `IShoreZonesSource.MetresPerBlock`, `IShoreZonesSource.Coasts`,
   `IShoreZonesSource.Rivers` and `IShoreZonesSource.LakeOutlines` for `ShoreZones.Keep`. Both interfaces inherit
   `IFinalColumns`, and `RegionalFaunaCatalog.SiteAt` uses that base directly. Explicit forwarding keeps the existing public
   fields and methods non-virtual (`docs/architecture/target.md` 20.2 and 20.13).
8. **Reuse final columns** (`ColumnStore.Attach`, `ColumnStore.At`): attach only after planning is sealed, build whole 32 by
   32 chunks on threads allowed to fetch fine heights, and return columns by value. `ColumnStore.Near` reuses but never fills
   a chunk. `PackedColumns` keeps a chunk in typically a sixth of its size and gives each column back bit for bit, so that with many
   players far apart a chunk's columns are still there when its last passes ask. `ColumnStore.OnShoreStrip` retains dry, mapped
   shore bits after full columns are evicted.
9. **Reuse model-build parts** (`ModelCache.Open`, `ModelCache.Use`; the settings in the key are `EarthParams.ForKeptRivers`, without the seed; the code in it is `ModelCache.Layout`, not the build): key a file by all supplied input bytes, validate its
   hash, format, key and inputs, and accept a part only when its reader consumes it completely. Invalid or missing parts are
   rebuilt. `ModelCache.Save` writes through a temporary file, renames it and prunes old cache files. The parts are the laid-out rivers
   (`RiverBuild`), the sea channels' ways, and the straits' courses once for each seed, these for the build that made them alone.
   **A change that moves rivers** makes `tests/ModelCacheTests` fail until `ModelCache.LayoutDigest` is the one it prints; a change that moves only rivers its worlds don't have
   needs `ModelCache.LayoutRules` raised by hand (decision 0067).
10. **Write a chunk column** (`TerrainChunkWriter.Generate`): prepare required fine-elevation tiles, settle the chunk and its
    river margin, clamp heights to the map, and fill mantle, default rock or ocean basalt, glacier ice and fresh or salt water.
    Update terrain and rain height maps and rock-floor data. The later strata, cave, soil and vegetation passes remain separate.
11. **Hand surface data to the same chunk's later passes** (`TerrainHandoff.Put`): key flags and ramp words by the bottom
    chunk object as well as coordinates. `TerrainHandoff.TakeFlags` and `TerrainHandoff.TakeRamps` consume their entries once.
    `RampWord.TryOf` packs ramps, falls, edges, spills and source labels; `RampWord.FlowDirIndex` maps flow to eight directions.

## Data and limits

- `TerrainModel.Column` carries solid and water tops, real elevation, water kind, ice, beach and shore classes, island state,
  river flow and water-shape fields, nearby lake holds, outline state and source heights. `TerrainColumns` defines the shared
  water and edge constants and pure helpers; it is internal to the core model.
- `TerrainRules` is the single record of the model's saved channel, generation-fix, works, shore, fine-height, summit, detail,
  coarse-height, climate, arid-river, flow, geothermal and lake rule families. Current named versions include channel rules 5,
  generation fixes 5, lake rules 3 and detail rules 1. `TerrainModel.Rules` exposes the record by readonly reference. Its
  file is `src/Terrain/Core/TerrainRules.cs` (step C).
- The model reads the data and layer objects supplied by its caller: the built-in terrain and climate grids, full or included
  GLO-90, GSHHG coasts and islands, HydroLAKES depths, river and stream networks, OpenStreetMap shores, works and ecology
  layers. These types do not download those inputs.
- Detail rules 1 use a 3,706 m built-in cell scale and wavelengths no finer than 60 m or 3 blocks, whichever is longer.
  `TerrainModel.RealSeamVersion` is 3; real-seam noise blends over 512 blocks and expansions keep 1,280 blocks away from the
  jump line.
- `TerrainColumns.RiverBesideOutline` owns the water-mask river-beside-outline value used by `ShoreZones.Keep`;
  `CoastLayer.FlatShoreRelief` owns the relief threshold. `TerrainModel.RiverBesideOutline` and
  `TerrainModel.FlatShoreRelief` remain aliases for the model's existing readers, without another rule calculation.
- `ColumnStore.MaxBytes` is 64 MB of packed chunks, `ColumnStore.DefaultCapacity` at most 4,096 of them, and
  `ColumnStore.StripCapacity` 16,384 chunks of shore bits. Concurrent fills can briefly exceed the limits. A dropped chunk's columns
  are worked out again, the same: nothing changes a column once the store is attached. A chunk that read a built-in height because
  its GLO-90 tile could not be fetched now (`FineElevation.MissedReads`) is not kept. Repeated reads through a thread's last-chunk shortcut do not refresh that chunk's
  eviction age. Off-grid reads and built-in-height sweep reads go directly to the model.
- `ModelCache.FormatVersion` is 2. The folder keeps the 8 most recently used files (`ModelCache.KeepFiles`) and at most 512 MB
  (`ModelCache.KeepBytes`). Files are named `model-<key>.bin`; unreadable files and save
  failures leave the work to be rebuilt rather than changing terrain answers.
- `RampWord.Bits` uses 32 bits: ramp 0-2, flow 3-5, rapid 6, fall 7-14, edge 15-16, edge depth 17-24, spill 25-27, rapid top
  28 and calm-river source 29. Saved pool-layout rules decide the source labels; callers keep values within their fields.
- The writer clamps solid tops to 1 through map height minus 2 and water tops below map height minus 1. It always creates a
  handoff entry, including one with no flags, so later passes can distinguish Earth's empty entry from missing Earth terrain.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/IFinalColumns.cs` | Final-column interface supplied by the model. |
| `Core/ILocalClimate.cs` | Final columns plus the local climate read used by regional fauna. |
| `Core/TerrainColumns.cs` | Water and edge constants, column hash, lake-ring and ice helpers. |
| `Core/CompanionPlan.cs` | One-time publication and sealing of companion plans. |
| `Core/TerrainModel.cs` | Model state, column record, public reads and top-level stage order. |
| `Core/TerrainModel.ColumnWork.cs` | Per-column memoisation of works, coast and island lookups. |
| `Core/TerrainModel.NaturalColumn.cs` | Works, canal zones, outline lakes, grid columns and lake shores. |
| `Core/TerrainModel.LandHeights.cs` | Full and included GLO-90 land heights and surveyed summit lifts. |
| `Core/TerrainModel.Coasts.cs` | Coast profiles, land/sea decisions, mouths and island profiles. |
| `Core/SeaOf1318.cs` | Places between the parts of the sea of 1318, and their distance to its land. |
| `Core/TerrainModel.Shore.cs` | Beach, foredune, nearshore material and low-shore slopes. |
| `Core/TerrainModel.Rivers.cs` | River carving, outline water, flow, depth, lakes and sea mouths. |
| `Core/TerrainModel.Streams.cs` | Small-stream columns, banks, valleys and stream-water queries. |
| `Core/TerrainModel.Ponds.cs` | Per-reach pond-profile access and trimming constants. |
| `Core/TerrainModel.LakeDepths.cs` | Lake depth curves, sea-scaled beds, shore lattices and river troughs. |
| `Core/TerrainModel.GridLakes.cs` | Grid lake rules: the bed of the 2′ grid's lakes. |
| `Core/TerrainModel.Ecology.cs` | Forest, shrub, zone, temperature, lapse and frozen-ground queries. |
| `Core/TerrainModel.Climate.cs` | Climate-map pixels, corrections, riparian rain and grass seasons. |
| `Core/TerrainModel.Detail.cs` | Relief-scaled detail, sub-cell noise, summit excess and scale. |
| `Core/TerrainModel.Companions.cs` | Reservations, expansions, source projection and plan signature. |
| `Core/TerrainModel.SeamGutter.cs` | Gutter fades, bridges, carried terrain and real-seam rules. |
| `Core/ColumnStore.cs` | Per-model chunk columns, shore bits, thread rules and eviction. |
| `Core/PackedColumns.cs` | One chunk's columns, packed without loss. |
| `Core/RiverBuild.cs` | The laid-out rivers with what was worked out beside them, written and read as one cache part. |
| `Core/ModelCache.cs` | Input-keyed cached model parts, validation, saving and retention. |
| `Core/RampWord.cs` | River surface-word encoding and field decoding. |
| `TerrainHandoff.cs` | Chunk-owned, one-shot flag and ramp transfer between passes. |
| `TerrainChunkWriter.cs` | Settled-column block writing, maps, deep-ocean rock and handoff creation. |

`tests/EarthMapTests`, `tests/TerrainRulesTests` and `tests/TerrainExpansionTests` cover columns, saved facts, stage consumers
and companion plans; the K3 ruler's M5 checks settling (`tests/Ruler/K3.md`). `tests/ColumnStoreTests`,
`tests/ModelCacheTests` and `tests/PatchVanillaTests` cover the stores, cache files, handoff and terrain-pass integration.
`tests/DepGraphTests` pins where the narrow interfaces are declared and who reads them; level A and level B measure what the
forwards return, and no test calls them one by one. The vegetation ruler checks
the shared lapse, lower constants and their consumers without changing the public reflection surface.
