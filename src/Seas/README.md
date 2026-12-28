# Seas

Game-free river-exit channels, optional sea-level canals, navigable straits, sea-atlas corrections, deep-ocean classification
and water-creature height bands. These types shape supplied columns or answer queries; game block writes and spawn selection
happen in their callers.

## What the player sees

Worlds without outline coasts can have dredged river exits that widen towards open water. Selected Suez and Panama canals
cut sea-level routes with lakes, towpaths and sloping banks. Reviewed straits keep minimum ship clearance without flooding
nearby land. The sea referee reconciles mapped coasts and islands with the water atlas. Deep-ocean columns use oceanic basalt,
and aquatic creatures use depth below their own lake, river or sea surface.

## How, step by step

1. **Read canals and straits** (`SeaChannels.ReadWaterCatalogue`): load both catalogues from the embedded table through
   `TsvTable`. `SeaChannels.CanalsFor` selects saved canal codes, ignoring unknown codes, and `SeaChannels.CanalCourses`
   projects selected courses and lake discs into world coordinates. `NavigableStraits.Courses` receives the strait records
   from the same table.
2. **Collect river exits** (`SeaChannels.Build`): when river exits are enabled and outline coasts are absent, find kept river
   ends near sea cells. Choose depth, width and search reach from each river's flow and depth. Outline-coast worlds retain
   their mapped mouths instead of generated exit channels.
3. **Find and index ways out** (`SeaChannels.Build`): search terrain cells for open deep water, prefer water over low land and
   refine accepted ways on a finer grid using coast and island reads. Accepted ways can come from the model cache. River
   segments, canal segments and lake discs are indexed for column queries.
4. **Shape channels and canals** (`SeaChannels.Apply`): deepen eligible water along a river exit, ease its sides and cut only
   eligible low land near the river end. Existing deeper water stays deep and active island handling preserves islands.
   `SeaChannels.ApplyCanal` cuts canal water and lakes, clears river-flow flags there and shapes towpaths and banks.
5. **Follow and dredge straits** (`NavigableStraits.FollowSea`, `NavigableStraits.Apply`): sample each reviewed course at most
   3 blocks apart and choose nearby sea columns in a 49 by 49 search window. Cacheable routes avoid repeating that search. Applying
   a strait deepens its core to 6 blocks and eases an 8-block bank beyond the 12-block half width.
6. **Apply atlas corrections** (`SeaRefereeData.Read`, `SeaRefereeData.Load`): validate the header and grid layout, then lazily
   unpack terrain patches, island changes and coast tiles. `SeaRefereeData.ApplyTo` returns corrected island or coast data;
   `SeaRefereeData.TerrainPatches` supplies terrain-grid changes.
7. **Classify deep ocean** (`DeepOcean.Plain`): under deep-ocean rules 1, select sea columns whose real seabed elevation is at
   most -200 m. Lakes and dry land below sea level do not qualify. The terrain writer gives qualifying columns oceanic basalt.
8. **Test a spawn height** (`WaterDepthBand.Allows`): translate the candidate height by the difference between its own water
   surface and sea level, then apply vanilla's relative-height interval. Water at sea level therefore keeps vanilla's exact
   test.

## Data and limits

- `data/water-catalogue-1.tsv` contains the Suez and Panama canal courses and lake discs, plus the Bosporus, Dardanelles,
  Kerch, Messina and Menai strait courses. It is embedded and read by `SeaChannels.ReadWaterCatalogue`; there is no separate
  runtime canal list.
- `SeaChannels.Version` is 5. Ship channels have minimum depth `SeaChannels.ShipDepth` (6 blocks) and widen at
  `SeaChannels.FanDegrees` (30°) on each side up to their caps. `SeaChannels.CanalDepth` is 7 blocks. Canal widths scale with
  ring length; depths, towpaths and bank cuts are in blocks.
- `NavigableStraits.Version` is 1 and its cache part is `strait-routes-1`. Physical water outside a reviewed corridor is not
  changed merely to make a route.
- `earthdata/sea-referee.bin` is `SeaRefereeData.FileVersion` 2. Its sources are GSHHG full-resolution outlines and the
  Copernicus GLO-90 water mask. Base and target atlas files are identified by the first 8 bytes of SHA-256, so corrections
  apply only to matching inputs.
- `DeepOcean.RulesVersion` is 1 and `DeepOcean.ShelfBreakMetres` is 200 m. Continental shelves retain their normal rock
  layers. The deep-ocean rule does not reshape the seabed.
- A river search can find no way or find its end already deep enough; neither case creates an exit channel. Fine searches
  limit visits and land crossing. Channels and straits are read-only after construction and do not simulate water flow.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/SeaChannels.cs` | Shared water-catalogue reader, canal selection, exit searches, cached-way codec and column shaping. |
| `Core/NavigableStraits.cs` | Strait courses, sea-following route search, route cache codec and dredging. |
| `Core/SeaRefereeData.cs` | Sea-referee header, lazy decoding and terrain, island and coast corrections. |
| `Core/DeepOcean.cs` | Saved-rule fact for basalt deep-ocean columns at the shelf break. |
| `Core/WaterDepthBand.cs` | Vanilla-compatible aquatic spawn bands measured from local water surfaces. |

`tests/EarthMapTests` and the K2 ruler's M7 cover mouths, coastal terrain and cached ways (`tests/Ruler/K2.md`);
`tests/DataReadersTests` checks sea-referee data and `tests/DataTablesTests` checks the water catalogue.
`tests/TerrainRulesTests` checks deep-ocean classification and `tests/RegionalFaunaTests` checks local-water depth bands.
