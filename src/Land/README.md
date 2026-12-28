# Land

The land shapes Earth's height grids lose, and the outlines of land against sea. A 2′ or included GLO-90 grid averages
a sharp peak away (Fuji's cone loses about 900 m, Everest about 1,400 m on the 2′ grid); listed peaks are lifted back to
their surveyed height. The folder holds only game-free code, in `Core/`: the peak record and the lift (`KnownSummits`),
the catalogue of surveyed peaks (`PeakCatalog`), the coast and island data and queries (`CoastData`, `CoastLayer`,
`IslandData`, `IslandLayer`) and the mapped shore materials (`ShoreMaterialData`, `ShoreMaterial`; see Coasts, islands
and shores below). The terrain model calls them as it builds each column. The design is
decisions 0032 (surveyed summit catalogues) and 0039 (the cutoff) under `docs/decisions/`.

## What the player sees

- On the built-in and included land heights, a listed peak at or above the world's cutoff (3000 m by default) reaches
  its surveyed height on one whole column. The lift is sharpest at the top and gone at the peak's radius (3 km; 1.4 km
  for Everest and Lhotse; with the catalogue, less where another listed peak stands near), so ridges keep their shape.
- Hills below the cutoff keep the grid's height; with the cutoff off no peak is lifted.
- A world made without the catalogue lifts nine built-in peaks: Everest, Lhotse, Makalu, K2, Mont Blanc, Fuji,
  Kilimanjaro, Denali and Aconcagua.
- On full GLO-90 the data's own tops stand; the terrain model lifts only a listed peak's own top to the survey
  (`TerrainModel.FineSummitLift`, outside this folder).

## How, step by step

1. **The world's choice** (`WorldParamsBuilder`): a new world from the menu with the 30″ summit data (`summits.bin`)
   gets summit rules `KnownSummits.Version` (3) and the catalogue's signature (`PeakCatalog.Signature`, the SHA-256 of
   `peaks.json`), and the cutoff from `WorldOptions.SummitMinElevation` (world config `earthSummitCorrection`:
   `off`, or 1000 to 8000 m in steps of 1000; else 3000).
2. **The catalogue** (`EarthParams.LoadPeaks` in `EarthParams.BuildModel`, `EarthData.ReadPeaks`, then the
   `PeakCatalog` constructor): a streaming read of `peaks.json` version 1, each peak's name, latitude, longitude and
   height (above 0 and at most 9000 m), into 0.1° buckets (1,800 rows by 3,600 columns) kept as one array in bucket
   order. Where a world's saved signature names another file, or its file is missing, the server stops before
   generating anything, with a message saying how to restore it.
3. **The peaks near a place** (`PeakCatalog.Near`): the bucket rows round the place and enough buckets east and west
   for its latitude, as a `PeakCatalog.Nearby` enumeration in a fixed order; near the poles it walks only the rows'
   occupied buckets.
4. **The lift** (`KnownSummits.Restore`, from `TerrainModel.GridColumn` on dry built-in land and
   `TerrainModel.CoarseLand` on the included GLO-90 heights, under summit rules 2 or more and a cutoff that is not
   off): each near peak at or above the cutoff, within 0.06° of the place, is anchored on a whole column; its radius
   shrinks to 0.45 of the distance to the nearest other listed peak at or above the cutoff. Each peak's column and
   radius are kept per world (`KnownSummits.SupportCache`).
5. **Rules 3** (with the ground at the peak's column before any lift, `TerrainModel.PeakBase` or `CoarseBase`): the
   column's ground rises by the survey's height less that ground, times (1 - r)², r the distance over the radius; the
   rise is held within -0.3 and 1.0 times the radius. **Rules 2**: a rounded cap, the survey's height less 1,200 m × r²,
   blended into the ground over the outer three quarters.

## Why

Rules 2's round caps made domes with flat tops and dug moats round low hills (round pits near Burgas); rules 3 lifts
the ground's own shape by what the grid lost at the summit, and lowers ground only where it stands above the survey
(decision 0032). The cutoff keeps well-known mountains and leaves small named hills alone (the hills round Canberra,
decision 0039). The radius shrinks before another peak so caps do not flatten each other's tops. Every value is pure
in the peak, the catalogue and the cutoff, so every thread and every run gets the same column. The catalogue is one
array in bucket order, so a column's lookup walks a few buckets and, away from the poles, allocates nothing.

## Data and sources

- `earthdata/peaks.json`: GeoNames' surveyed elevations (CC BY 4.0), never a DEM's estimate; baked by
  `tools/bake_peaks.ps1` (`tools/PeakBake`). It is in the data store's list (`EarthDataStore.Files`, size and SHA-256).
- `data/known-summits-1.tsv`: the nine fallback peaks with their radii (`KnownSummits.Peaks`), compiled into
  `EarthMap.dll` as a resource and read once, when the class is first used; a missing or malformed file stops the mod
  with its line number. A changed list gets a new file name.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.Summits` (80) | 0 none; 1 the 30″ residual grid only (decision 0031, not this folder); 2 rounded caps; 3 the lift (`KnownSummits.Version`, new worlds) |
| `EarthParams.SummitMinElevation` (89) | -1 off; 0 every peak (saves without the field); else the cutoff in metres (3000 in new worlds) |
| `EarthParams.PeakCatalogSignature` (83) | the SHA-256 of the world's `peaks.json`; none: the nine built-in peaks |

earth.json's `UpgradeExistingWorldMountainTerrain` moves a world on rules 1 or 2 to rules 3 for chunks made from then
on, and takes the installed catalogue's signature.

## Tests and probes

- `tests/EarthWorldOptionsTests` (`SummitChecks.cs`): the cutoff at its boundary, off, the spacing that leaves out peaks
  below the cutoff, and `KnownSummits.Restore`'s shorter form against the long one for rules 2 and 3.
- `tests/PlaytestReviewTests`: the peak bake on a fixture, reference peaks reaching their surveyed block without a
  single-column spike, the Burgas hills under rules 2 and 3, and no allocation per column in the lookup and lift.
- `tests/PlaytestIssuesTests` (`Regression.cs`): the built-in peaks on the terrain model.

## Coasts, islands and shores

Game-free coast and island data and queries in world coordinates (`CoastData`, `CoastLayer`, `CoastLayer.Tile`,
`IslandData`, `IslandLayer`, `IslandLayer.Shape`, `IslandLayer.Edges`, `IslandLayer.Hit`), and the mapped material of
sea and large-lake shores (`ShoreMaterialData`, `ShoreMaterial`).

### What the player sees

Large land masses and smaller islands follow their mapped outlines. Coast distances guide shoreline profiles, while
islands too narrow for the world's scale are left out. Islands crossing the world's seam can keep a continuous coast.
Sea and large-lake shores have mapped sand, gravel, mixed sediment, rock or mud where OpenStreetMap maps a beach, and
the ground's own rule elsewhere.

### How, step by step

1. **Read the files** (`CoastData.Read`, `IslandData.Read`): check the coast file's version and tile layout and decode
   each tile's runs and centre land state; decode the islands' outlines, area, height and width, and the terrain-grid
   patches that take out the coarse grid's island blobs.
2. **Scale the coast** (`CoastLayer`): project coast tiles using world geometry and the requested minimum channel width.
   `CoastLayer.ReachFor` sets the coastal profile's reach in blocks.
3. **Read the coast** (`CoastLayer.SignedDistance`): decode and cache nearby tiles, count crossings from their known
   land state and find the nearest coast edge. The distance is positive on land and negative at sea.
4. **Select islands** (`IslandLayer`): keep islands wide enough for the scale, project their outlines and apply the
   supplied saved island rules.
5. **Read an island** (`IslandLayer.Query`, `IslandLayer.IsLand`): find nearby shapes, build their edge indexes on first
   use and return membership and coast distance. Discard old indexes when their shared memory budget is exceeded.
6. **Read a shore's material** (`ShoreMaterialData.Read`, `ShoreMaterialData.At`): index the file's compressed 1°
   squares, decompress a square on first use and return the cell's beach class or none. `ShoreMaterial.OfSurface` maps
   OSM surface tags to the same classes.
7. **Size the shore strip** (`ShoreMaterial.WidthMetres`): a real-world width by class; the terrain model halves it on
   lake shores. Unmapped shores take the ground's rule.

### Data and limits

- `earthdata/coasts.bin` and `earthdata/islands.bin` (`CoastData.FileVersion`, `IslandData.FileVersion` 1) hold GSHHG
  full-resolution outlines: the coasts of land of 1,000 km² and more, with no data south of 60°S, and the smaller
  islands. The layers read them through these readers and do not fetch files.
- `CoastLayer.ReachFor` scales a 640 m reach to 8 through 64 blocks. `CoastLayer.SmoothCut` and
  `CoastLayer.SmoothPasses` round corners by at most 0.0015 degrees over 2 passes.
- `IslandLayer.RulesVersion` is 4: the saved rules retain earlier outline and smoothing behaviour, preserve islands
  under river exits from rule 3, and remove false coast edges at the 180-degree cut from rule 4.
- `IslandLayer.DefaultEdgeBudgetBytes` is 64 MiB. Eviction reduces held indexes to three quarters of the budget;
  a later query rebuilds an evicted index. `IslandLayer.ApronBlocks` is 24 blocks.
- `earthdata/shores-osm-1.bin` (`ShoreMaterialData.FileVersion` 1) maps OpenStreetMap `natural=beach` and
  `natural=shingle` features; the reader keeps at most 48 decompressed squares. `ShoreMaterial.RulesVersion` is 3. Sea
  strips are 8 m (rock) to 40 m (sand) wide, varied by up to 35%; lakes under `ShoreMaterial.LakeMinKm2` (1 km²) get none.
- These readers and layers answer queries and keep indexes. Terrain shaping and game block writes happen elsewhere.

### Files and checks

| File | Responsibility |
| --- | --- |
| `Core/Coasts.cs` | Coast file: version and layout checks, tile runs. |
| `Core/CoastLayer.cs` | Coast tile cache, membership and signed distance. |
| `Core/Islands.cs` | Island file: records, outlines and terrain-grid patches. |
| `Core/IslandLayer.cs` | Scale-based island selection, edge indexes, membership and distance. |
| `Core/ShoreMaterialData.cs` | OSM shore file: square index, lazy decoding, class lookup. |
| `Core/ShoreMaterial.cs` | Shore classes, surface tags, rules version and strip widths. |

`tests/EarthMapTests` exercises coasts and islands. The K1 ruler checks the shared outline geometry; the K2 ruler
checks cache eviction and repeated reads (`tests/Ruler/K1.cs`, `tests/Ruler/K2.md`).
