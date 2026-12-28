# Geology

Earth's rock: regional bedrock and strata, sand and gravel cover, clay, peat and salt, the alternative placement of
vanilla's rock layers, and the plain rock floor. `Core/` is the game-free catalogue and model; the mod systems, passes,
block resolution, downloads, queries and report sit beside it. Decision 0109 gives the one-mechanic-one-class layout.

## What the player sees

- With regional rocks, the stone and the sequence of beds follow the place on Earth. Contacts wander instead of drawing
  map squares; valleys and cliffs can expose lower beds. Land beyond Earth keeps vanilla's rocks. Where nobody has mapped
  the rock, most of it under the ice of Greenland and Antarctica, Earth lays a plausible one; it is a guess, not a map.
- With regional rocks, the prospecting pick reads the rock the world has there (`StrataPass.PickColumn`).
- Dune sand, gravel lenses, clay, peat and surface salt follow the mapped sediment, climate, water and local relief.
  Ground-column worlds build a fuller soil and sediment sequence instead; the Ground page owns that model.
- With vanilla rocks, plateaus keep sedimentary layers and tall worlds keep the standard game's layer thicknesses. A ridge
  still shows a harder core, and the prospecting pick reads the same layers as the world contains.
- An optional rock floor leaves plain local rock below a chosen depth, without caves, ore or lava; deep readings do not
  report ore that cannot be there. `/earth geology` explains the column, its sources and later changes to its blocks.

## How, step by step

1. **Bind and set up** (`EarthGeology.StartServerSide`, `EarthGeology.InitWorld`, `GeologySetup.Create`): bind the strata, soil and deposit hooks and record them in `EarthGeology.HookState`, then honour the world's switch and saved rules. Setup checks rule support, contact width, competing geology mods, assets and blocks; a failed check leaves the session inactive, and `EarthGeology.FeaturesOff` reports it to generation's all-features check.
2. **Data, blocks and world** (`GeologyDownloads.RockSet`, `RockBlocks.Resolve`, `GeologyVersion.Warp`, `GeologyVersion.Beds`): fetch the fine rock set where required, read the grid and versioned rules, keep a saved world's material blocks where they still exist, and bind cells, warp, beds, cover and deposit footprint to the layout and seed. A new world whose source lacks the set saves rules 3; other fetch failures stop it before the first chunk. `GeologySession` holds that fixed session; `GeologySession.Columns` caches its 1,024 samples per thread and chunk.
3. **Sample a place** (`RockWorld.Sample`, `ContactWarp.At`, `RegionalGeologyCatalog.At`): displace the world position, without borrowing real Earth across a pole or gutter, then choose a jittered half-degree cell or a 30″ rock cell. A reviewed province can replace the class's profile; gap and cover fills borrow a nearby mapped class and say so. Under rules 7 `UnmappedRock.CodeAt` first gives the land that came onto the ore maps with EA-0407 and has no mapped rock a plausible code: each piece of about 300 km copies mapped land with the same kind of crust, the same land its ore maps copy. The 468 islands of `bare_islands.py`, on the old maps but without rock or ore, or with published rock that is not mapped on all of the island, copy other islands; 312 of them have a published rock (`tools/ore-maps/island-rocks.json`) and copy land of that rock. Bare rock, the first 30 km under the edge of the ice and all other land stay with the rock map.
4. **Lay out beds** (`GeologyReference.At`, `ReferenceBeds.Column`, `ReferenceBeds.BedAtHeight`): smooth bedrock elevation over a regional stencil on a 64-block lattice (under grid lake rules 1 a lake counts at its level, not its bed), interpolate it, add the rules' undulation and thickness variation, and hang each profile's beds below that reference. Valleys therefore cut into lower beds; the lowest material is the basement.
5. **Write regional strata** (`EarthGeology.AfterStrata`, `StrataPass.Apply`): after vanilla's pass, replace only rock the rules allow, from the terrain top or beneath glacier ice down to y 1, and update the top-rock map. Preserved rocks stay. `StrataPass.Apply` uses `DeepOcean.Plain` to give a mapped deep-ocean column one rock; uniform deep layers use bulk writes without changing the answer. The prospecting pick simulates its column with vanilla's column method, so `EarthGeology.AfterStrataColumn` has `StrataPass.PickColumn` lay the same beds there before the pick simulates ores (EA-0344); with ground columns the ore layers make that column.
6. **Cover and ground** (`EarthGeology.AfterSoil`, `CoverPass.Apply`, `GroundPass.Apply`, `StrataPass.RestoreTopRock`): after vanilla's soil, lay mapped sand or gravel, build optional ground columns, restore the top-rock map and raise `EarthGeology.AfterGround`. `RockLayers.Apply` and `EarthGeology.AfterBlockLayersInit` give Earth's rocks their rules' stand-ins in vanilla's sand, gravel, beach and lake-bed tables, including after its tables are rebuilt.
7. **Filter deposits** (`EarthGeology.BeforeDeposit`, `DepositFilter.Allow`, `SurfaceDeposits.ClayFactor`, `SurfaceDeposits.PeatFactor`, `SurfaceDeposits.SaltDecision`): keep native attempts by a deterministic frequency or by positive salt evidence, suppress patches that ground columns replace, and apply the layer and aluminosilicate gates. `EarthGeology.MaskSaltMap` zeroes vanilla's salt map beyond Earth through `SurfaceDeposits.SaltMapValue`.
8. **Finish deposits and reloads** (`EarthGeology.AfterDeposits`, `EarthGeology.AfterDepositReload`): clear gravel beneath clay and peat with `CoverPass.ClearGravelUnderPatches`, run `GeologySession.ILayers.Apply`, place real bauxite with `BauxiteDeposits.Place`, raise `EarthGeology.AfterDepositLayers`, then release the column's layer table. A reload prunes through the supplied delegate, unbinds layer blocks, and reapplies `GeologyAdditionsGrades.Normalize` and `VanillaOreHosts.AddAgain`; initial vanilla-ore hosts come from `VanillaOreHosts.Start`.
9. **Place vanilla rocks by local relief** (`EarthVanillaStrata.InitWorld`, `EarthVanillaStrata.Lay`, `VanillaStrataMath.ScratchTop`): in that separate mode, scale region and province thicknesses with `EarthVanillaStrata.ScaleProvinces` and `EarthVanillaStrata.RegionPostfix`, run vanilla's own column generator on a scratch column at sea level plus local relief, and copy its non-default layers beneath the real ground. `EarthVanillaStrata.PickColumn` builds the equivalent prospecting column.
10. **Floor, queries and report** (`RockFloorPass.Fill`, `RockFloorPass.RockFloorReading`, `RockQueries.At`, `GeologyReport.Describe`): turn the recorded mantle depth into the deepest local rock after caves and ores, lower the floor for an intersecting structure, and remove the floor from prospecting readings. Queries reconstruct ground then regional rock, also answering `RockQueries.LayerCodeAt`; the report compares that model with the actual loaded blocks.

## Why

- Chunks are permanent, so each world keeps its saved geology and material choices (decision 0002); supported geology rules are 2–5 and 7, with 2 the support floor (decisions 0122, 0133). `GeologyVersion` selects each version's mechanics once (decision 0109). `GeologyFingerprint.Of` detects generation-input changes; the saved material entries preserve block choices.
- Real maps locate rock and sediment, but the profiles, thicknesses and reviewed envelopes are authored approximations. Rules 3 fill cover and measure deposit relief over 1.2 km (decision 0101); rules 4 add the fine map (decision 0106); rules 5 correct ophiolites and add layer stand-ins and andalusite profiles (decisions 0118, 0120); rules 7 lay a plausible rock where none is mapped, so that Greenland and Antarctica can hold ore below their ice (decisions 0127, 0132). Rules 6 were in test builds alone: their rock file held closed maps and is gone, and a world that saved 6 is refused (decision 0133).
- Vanilla's height-based strata hide host rock under Earth's plateaus and stretch it in tall worlds; running vanilla's own generator at local relief keeps those hosts reachable without copying its layer rules (decisions 0097, 0099). Deep-ocean columns use one rock to reduce saved data (decision 0117).
- Missing features are named before generation, rather than silently making a different world (decision 0083), and generation errors go through the shared pass referee. The water table, ore layers, catalogue bodies, added vanilla-ore hosts and real bauxite retain their own reasons in decisions 0059, 0060, 0065, 0102, 0119 and 0120.

## Data and sources

| File or input | What it supplies | Source |
| --- | --- | --- |
| `assets/earth/config/geology-grids-v1.json` | 720 × 360 half-degree GLiM lithology and GUM sediment classes, read by every supported version | `tools/bake_geology.py`; GLiM (Hartmann & Moosdorf 2012) and GUM (Börker et al. 2018), CC BY 3.0 |
| `assets/earth/config/geology-rules-v2.json` … `geology-rules-v7.json` | Materials, profiles, class mapping, reviewed provinces, salt sites, preserved blocks and generation constants; fine-map codes from 4, stand-ins and andalusite from 5; 6 and 7 are 5 with their own numbers | Sources in each file and `assets/earth/config/geology-attribution.txt`; envelopes and subsurface sequences are Earth-authored |
| `ModData/earth/ground/global-rock-30s-1.egts` | Lazily read 10° tiles of 30″ GLiM and Macrostrat codes for rules 4–7; GUM cover stays half-degree | `tools/ground/bake_rock_30s.py`, release `egts-v1`; `assets/earth/config/geology-macrostrat-sources.txt` lists the national maps |
| `assets/earth/config/rock-unmapped-3.bin` (rules 7) | The rock code each 0.1° cell of unmapped land borrows. Plausible, not mapped | `tools/ore-maps/borrowed_land.py`, `bare_islands.py` and `pack_unmapped_rock.py`, from GLiM and Macrostrat codes of other land (without the closed maps that `tools/ground/maps_left_out.py` lists) and a map of geological provinces and last mountain building (doi 10.5281/zenodo.5093930, CC BY 4.0) |
| Terrain and climate | Geometry, vertical scale, sea level, sampled terrain and climate, and whole columns | The composition root's model, reached game-free as `IFinalColumns`; no separate geology terrain file |

`GeologyDownloads.GroundSets` also chooses the ground model's packaged 2′ sets or the 30″ soil-group, depth-to-bedrock and
permafrost sets in `ModData/earth/ground`; their sources and filenames are on the Ground page. Real bauxite reads
`assets/earth/config/bauxite-rules-v1.json` and the catalogue it names, as the Ores page describes.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.RegionalGeology` (38), `EarthParams.GeologyRulesVersion` (39) | Off/on; supported 2–7, newest 7. Version 2 supplies the shared cells, warp, reference beds and lenses; 3 to 7 add the changes above |
| `EarthParams.GeologyTransitionBlocks` (48) | Saved contact half-width, finite and 0–512 blocks; with the fine rock set it is capped at one 30″ cell |
| `EarthParams.GeologyProviderSignature` (40), `EarthParams.RockSet` (223) | Material choices plus informational data fingerprint; rock set 0 means undecided or coarse-grid world, 1 pins `global-rock-30s-1.egts` |
| `EarthParams.VanillaStrataRules` (219) | 0 leaves vanilla's own pass alone (including regional-rock worlds); 1 lays its standard layers by local relief |
| `EarthParams.RockFloorDepth` (93) | 0 is off; a positive value is the floor's depth in blocks below the chunk's lowest surface |
| `EarthParams.GroundColumns` (190), `EarthParams.GroundData` (192), `EarthParams.GroundDepth` (191) | Ground 0 is off, 2–3 select the saved ground model; data 0 is undecided/legacy, 1 is 2′ only, 2 is 30″; depth names the saved depth curve |
| `EarthParams.OreLayers` (193) | 0 is off; supported 4–5 select the saved ore-layer file and enable the layer delegate in ground-column worlds |
| `EarthParams.BauxiteRules` (234), `EarthParams.RealBauxite` (237), `EarthParams.DeepOceanRules` (235) | Bauxite 0 follows the other rules, 1 records the Earth-tab choice: false keeps vanilla strata, true places real bodies; deep ocean 0 keeps beds, 1 uses one rock |

## The seams

- **Composition root → Geology:** `EarthMapSystem.Start` calls `EarthGeology.Wire` and `EarthVanillaStrata.Wire`. They receive
  `EarthRoot` (params, model, config, stop token, first-start state and `EarthRoot.SaveParams`), `IPassState` (failure/refusal,
  rock-floor queries and current server state), and the binders `PatchVanilla.GeologyBinder` and `PatchVanilla.VanillaStrataBinder`. The adapters
  receive patch functions rather than finding the host's patch tables themselves.
- **Root and Ores → Geology, with calls back into Ores:** the `EarthGeology.Wire` factories construct `EarthOreLayers` behind
  `GeologySession.ILayers` and `DepositFilter` behind `GeologySession.IDeposits`; other arguments supply
  `EarthOreLayers.PruneDeposits` and `EarthOres.IVanillaTables`. The layer factory receives `EarthGeology.RebuildLayerTable`
  and `EarthGeology.RegionalRock`, so those queries run Ores → Geology. `GeologySession` implements `GroundPass.ISession`;
  Geology constructs Ground's passes, which read the session through that interface. `EarthGeology.Wire` also receives
  the volcano owner's `CraterCarves`, passed through `GeologySetup.Create` and `GeologySession` to `GroundPass`.
- **Geology Core → Terrain Core:** `RockWorld.Model`, `GeologyReference` and `DepositSite.At` read `IFinalColumns`, implemented
  by the terrain model. The game adapters also read the root's concrete model and `ColumnStore` for generated-column details.
- **Other folders → Geology:** Ores reads `EarthGeology.RegionalRock`, `EarthGeology.LayerCodeAt`, its layer interface and
  catalogue, and subscribes to `EarthGeology.AfterGround` and `EarthGeology.AfterDepositLayers`; those event calls run back
  Geology → Ores. `EarthWaterTable` reads `EarthGeology.GroundColumnAt` and regional rock, `AlpineSurfacePass` reads
  `EarthGeology.GroundCovers`, `RoadPass` reads regional rock for bridges, `WhereReport` reads `EarthGeology.SampleColumn`,
  and `EarthCommands.CmdGeology` calls `EarthGeology.Describe`.
- **World generation and other mods:** `EarthWorldGen` constructs and runs `RockFloorPass`, while `TerrainChunkWriter` records
  `RockFloorPass.Moddata`. World Map reads `EarthGeology.RegionalRock`, `EarthWorldGen.RockFloorTop` and
  `RockFloorPass.RockFloorReading` by reflection; their contracted names and signatures are in `docs/REFLECTION-SURFACE.md`.

## Tests and probes

- `tests/RegionalGeologyTests` checks real data and invalid inputs, named places of rules 2–5 and 7, materials, surface resources,
  bauxite, exposure, contact continuity and threading. `golden-v2.json`, `golden-rock.json` and its golden worlds pin the
  supported versions' samples, beds, cover and deposit answers.
- The ground ruler (`tests/Ruler/Ground.cs`, `tools/Invoke-Ruler.ps1 -Level Ground`) measures the game-free rock model,
  constants, reference, beds and threaded samples. Level B (`tests/Ruler/LevelB.cs`) replays default, regional and ground
  worlds; `tests/Ruler/AdapterProbes.cs` covers `/earth geology`, prospecting, layer codes, salt maps and reload, and
  `tests/Ruler/Publication.cs` checks the wired state.
- `tests/PatchVanillaTests` covers the hook tables and vanilla strata; `tests/EarthWorldOptionsTests` and
  `tests/TerrainRulesTests` pin saved choices and rule facts; `tests/CompositionTests` pins wiring and binder order;
  `tests/ReflectionContractTests` pins World Map's reads. `tests/DataReleaseCheck` checks the downloaded files. The server
  self-test (`tools/run_selftest.sh`) includes active vanilla strata and Earth's rock-layer tables.

## Limits

- The rock of `rock-unmapped-3.bin` is made up: the ground under the ice may be anything that the same kind of crust has elsewhere, and so may that of far islands that `island-rocks.json` does not name. `/earth geology` says so for the column. Worlds without the fine rock set (rules 3) keep vanilla's rocks there.
- This is not borehole stratigraphy: bed order, thickness and basement are synthesised, the reference surface is smoothed terrain, and real faults, folds, dips and unconformities are not modelled. Half-degree sediment classes remain coarse even with the fine rock map; a borrowed class is a fill, not new evidence. Clay grade and mineralogy are not identified, and missing salt evidence means unknown rather than absent.
- The ground pass reads water from the chunk while a reconstructed query reads the model, so the two can disagree; decision 0109 records this seam. EA-0294 confirms that an evicted and rebuilt host-column table can differ from the kept one and change deposit blocks. EA-0278: concurrent misses can rebuild the same table twice; no output difference is known.
- EA-0280: geology and ore reload postfixes both prune the deposit list; the second pass is redundant but idempotent.
- EA-0281: `GeologyReference.Node` skips poles but not seam-gutter stencil points, so reference surfaces near a gutter can sample them as real Earth. EA-0282: an unexpected late failure in `GeologySetup.Create` can leave vanilla's tables changed while regional geology is inactive; no such failure has been observed.
- Full-resolution GLiM has no stated licence in its source; decision 0106 leaves confirmation with its authors.
- A chunk without the stored floor height gets a fallback from its lowest terrain height, which can put the floor too high beneath ice. Prospecting fallbacks deliberately keep vanilla's simulated column when an Earth reading cannot be built.
