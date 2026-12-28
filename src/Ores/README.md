# Ores

Earth's ores: vanilla's and Earth's own deposits, and real ore bodies, placed by regional rock, ground layers and mineral evidence.
`Core/` holds the game-free layer, catalogue, heat-map and tuning rules; the adapters that bind them to the game are beside it. The main designs are decisions 0006, 0060 and 0065.

## What the player sees

- Vanilla deposits and rates, with Earth's own ores and gems under either ore choice. New vanilla-ore worlds keep deposits at their usual depth below the local ground rather than sinking below plateaus. New worlds offer vanilla ores on the screen; Earth's ore maps need the development switch (decision 0104).
- Ores in the rocks and layers that form them: placers in river gravel, coal in coal measures, evaporites in salt basins, bauxite in laterite, fire clay under coal, and loose flint and chert where the surface cover supplies them.
- With the ore maps, mineral evidence changes abundance. Catalogue worlds also have real ore bodies at their real places, volumes and grades, as lenses, veins, blankets, stocks and domes; a placer or laterite blanket without its layer nearby can move to the nearest suitable ground. Without the catalogue, strong districts make coal measures and rich ore bodies.
- Real bauxite only at its catalogued deposits when that choice is on, with kyanite, sillimanite and andalusite in suitable metamorphic rock, and bog iron in peat. Unknown ground still has background ore: no survey record does not mean no ore.
- Prospecting estimates the ore that the same placement rules put in the column, including child ores and catalogue bodies. `/earth ores` explains local evidence and nearby bodies; `/earth orelayers` audits layers; `/earth propick` compares readings.

## How, step by step

1. **Start and providers** (`EarthOres.InitWorld`, `EarthOreLayers.PruneDeposits`): keep the layer, ore and gem deposits this world saved, and suppress Earth's copy when another provider defines its code (`EarthOres.DropDuplicateAuthoredDeposits`).
   `GeologyAdditionsGrades.Normalize` pads or drops unsafe child-grade hosts; `VanillaOreHosts.Start` adds crystalline galena and copper-rock malachite hosts in vanilla-ore regional-rock worlds, including the prospecting pick's own generators.
2. **Activation and binding** (`EarthOres.Activate`, `EarthOres.PatchHooks`): load the heat maps and saved tuning, require the attempt-factor hook and provider host tables (plus geology's deposit-column hook and layers for the catalogue), then `OreBinder.Bind` makes an `OreSession`, adds Earth's missing-resource adapters and wraps supported disc and child generators in `EarthOreGenerator`.
   `EarthOres.Hooks` records factor, reload and strata hooks; a failed binding restores vanilla's generators.
3. **Layer tables and the layer pass** (`EarthOreLayers.Record`, `EarthOreLayers.Apply`): `OreLayers.CodeOf` packs each ground segment's class, age, evaporite flag and material, and `OreLayers.RegionalCode` covers regional rock below it. The tables live in `EarthOreLayers.Store` and can be rebuilt.
   After vanilla's deposits, the pass applies `OreLayers.RuleFor` and `OreLayers.Allows`, puts disallowed deposit blocks back as the column's own material, removes orphaned loose indicators and lays surface stones.
4. **Evidence and ordinary deposits** (`RegionalOreCatalog.Heat`, `OreTuning.For`, `OreSession.AttemptFactor`): class rules and saved tuning turn depth-accessible heat into each chunk's attempt factor, returned by `EarthOres.FactorPostfix`. `EarthOreGenerator.GenDeposit` makes a seeded plan per deposit centre from provider blocks resolved through `ProviderBlocks.Of`.
   `EarthOreGenerator.GenerateDisc` and `EarthOreGenerator.GenerateChild` apply host, depth, layer, concentration and grade rules; unsupported provider generator types keep their native behaviour.
5. **Bodies and the background** (`V3OreBodies.Place`, `OreBackground.Evidence`): saved rules 0 use heat-driven coal measures, iron formations and rich districts, with `BauxiteStrata.Replace` removing unrestricted vanilla bauxite under the ore maps. Rules 4 and 5 replace those bodies with the catalogue and leave a host-gated class floor everywhere; heat raises only quartz veins, clay, peat, bog iron and salt flats.
   The passes run through `EarthOres.AfterStrata` and `EarthOres.AfterGround`.
6. **The catalogue** (`EarthOreDeposits.TryCreate`, `EarthOreDeposits.Place`): read every file with `OreDepositCatalog.AddFile`, drop codes without an installed generator (`OreDepositCatalog.DropOres`), and plan real volumes at world scale through `OreScale` and `OreDepositPlan.TryEnsure`. Rules 5's `OreDepositPlan.ValleySearch` asks `EarthOreDeposits.LayerBlocks` for suitable cover.
   `EarthOres.AfterDepositLayers` places bodies and basin beds with `OreDepositPlan.PlaceBody` and `OreDepositPlan.PlaceArea`, after the layer pass, using each provider's own ore blocks and the same layer gate.
7. **Real bauxite** (`RealBauxite.KeepBauxite`, `BauxiteDeposits.TryCreate`): keep only the catalogue's bauxite bodies and plan them with their own seed. Within `EarthGeology.AfterDeposits`, `BauxiteDeposits.Place` lays them after the layer pass and before the other catalogue bodies, replacing stone, soil, sand or gravel; bauxite is an ungraded rock, not a host-gated ore.
8. **Surface-deposit filtering** (`EarthGeology.BeforeDeposit`, `DepositFilter.Allow`): `DepositFilter`, as `GeologySession.IDeposits`, decides which attempts `DepositFilter.Decides` handles. It prevents duplicate clay, peat, soil and gravel inside ground columns, admits Earth's layer deposits only in their proper settings, filters andalusite and tuff, and applies Earth's clay, peat and salt evidence. `DepositFilter.MaskSaltMap` zeroes vanilla's salt map beyond the Earth.
9. **Prospecting and reports** (`EarthOreGenerator.GetPropickReading`, `OreProspecting.Reading`): sum expected blocks from the same attempts, depth draws, hosts and layers as placement, plus non-catalogue bodies and `EarthOreDeposits.ColumnBlocks`. `EarthOreLayers.Reading` filters vanilla's simulated column for unwrapped generators. Several codes at one place (`OreProspecting.Readings`, for World Map through `EarthMapSystem.OresAt`, EA-0414) are the same sums with the place's surface and rock floor looked up once; any thread may ask.
   `EarthOres.Describe`, `EarthOreLayers.Census` and `EarthOres.GenerationTotals` supply the commands and self-test.
10. **Heights and reloads** (`SealevelDeposits.Rescale`, `EarthDepositDepths.InitWorld`): rescale sea-level deposits to Earth's sea level (decision 0045). With vanilla ores and deposit depth rules 1, `DepositDepth.SealevelColumn`, `DepositDepth.SurfaceColumn` and `DepositDepth.AnywhereColumn` preserve vanilla-standard burial below local ground, while `DepositDepth.TakeOutHeightFactor` removes the world-height attempt factor (decision 0097).
    `EarthOres.AfterReload`, `OreBinder.AfterNativeInit` and `EarthGeology.AfterDepositReload` rebind, measure vanilla map means and restore provider changes after `/wgen regen`.

## Why

Decision 0006 makes prospecting and placement agree and gives ore evidence a tunable gameplay rate. Decision 0060 separates
where ore may form from how much forms, under either ore choice. Decision 0065 replaces smeared hotspot bodies with real
volumes and grades, while keeping a background floor because survey coverage is uneven. Decisions 0076 and 0077 add surface
stones and refractory minerals; decision 0115 makes bog iron yield limonite without another mod. Decision 0119 makes the
bauxite choice real bodies or vanilla strata. Decisions 0102 and 0120 supply missing vanilla hosts in real copper, lead and
silver districts. Decisions 0045 and 0097 keep deposits reachable at real heights. Saved numbers freeze each world's rules
for new chunks (decision 0002); the 2.x support floor is decision 0122.

## Data and sources

| Files | What they supply | Sources |
| --- | --- | --- |
| `assets/earth/config/ore-layers-v4.json`, `ore-layers-v5.json`, `ore-layers-v6.json` | layer classes, deposit gates and surface finds | authored rules; v5 adds frozen placers, laterite kaolin, salt basins and limonite bog iron; v6 is v5's rules with rebuilt host-column tables read from the ground pass's view (EA-0294) |
| `assets/earth/config/evaporite-basins-v1.json` | real salt-basin outlines | frozen from the catalogue by `tools/ore-data/bake_evaporite_basins.py` |
| `assets/earth/config/ore-heatmaps-v1.json`, `ore-heatmaps-v2.json` | 44 half-degree observed, potential and deep-evidence layers | `tools/bake_ore_heatmaps.py`: USGS MRDS, geological surveys and `tools/ore-data/*/evidence.geojson` |
| `assets/earth/config/ore-deposits-v1/*.json`, `bauxite-rules-v1.json` | bodies, basins, tonnage, geometry, grades and the bauxite selection | USGS, national surveys and literature; per-file credits and `tools/ore-data/` attribution |
| `assets/earth/worldgen/deposits/*.json` | Earth's layer, ore and gem deposits | authored assets; vanilla and other providers supply their own deposit assets |
| `assets/earth/patches/galena-crystalline-ores.json`, `malachite-copper-ores.json` | ore, loose-ore and item variants for added hosts | `tools/make_rock_ore_patches.py` |
| `assets/earth/patches/xskills-ores.json` | mining experience for Earth's own ore blocks with XSkills or its fork | the values XSkills gives the game's ore blocks (its `patches/mining.json`) |
| vanilla `worldgen/deposits.json`, saved tuning | global deposit rate and per-resource amounts, sizes, depths and quality | `EarthOres.IVanillaTables.DepositRate`; `ModConfig/earth.json`'s Ores settings frozen in `EarthParams.OreSettingsJson` |

There is no ore-specific data-store file. The ground and regional-rock setups supply their own store data through the seams.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.OreLayers` (193) | 0 off, 4 or 5 (`OreLayers.Supported`; newest 5). Version 5 adds real salt basins, frozen placers, laterite kaolin and limonite bog iron. |
| `EarthParams.OreRules` (195) | 0, 5 or 6 in accepted saves (`OreBackground.CurrentRules` = 6): 0 is the heat/body model called rules v3; at least 4 enables the catalogue, 5 adds valley search and frozen-ground placement, 6 (fix window F1) bounds the valley search and searches PlaceBody's window, measures envelopes in the body's frame, leans vein sheets by the depth curve and keeps vanilla's attempts at their true rate. The ground ruler also measures 4. |
| `EarthParams.DepositSet` (107) | 1 or 2 (`EarthDepositSet.Keeps`): Earth's ores and gems; 2 also puts bog iron in vanilla peat where neither ore layers nor ore maps supply it. |
| `EarthParams.BauxiteRules` (234), `EarthParams.RealBauxite` (237) | 0 leaves bauxite to the other rules; 1 saves the choice: real catalogue bodies when true, vanilla strata when false (decision 0119). |
| `EarthParams.DepositDepthRules` (218) | 0 vanilla heights; 1 (`EarthParams.DepositDepthRulesVersion`) vanilla-standard burial below local ground without height-scaled attempts. |
| `EarthParams.RegionalOres` (44), `EarthParams.OreRulesVersion` (45), `EarthParams.OreSettingsJson` (46) | false vanilla deposits, true Earth's ore maps; fix level 3 (`RegionalOreCatalog.Version`), which gates nothing; and the saved tuning, loaded by `OreTuning.Load`. |

`OreLayerFacts` and `BauxiteFacts` in `src/Ores/Core` name the feature gates; `OreBackground.CatalogueBodies` names
the catalogue gate. `EarthParams.OreDataSignature` (47) records content and provider mappings for warnings, not rule branches.

## The seams

- **Composition root → ore adapters:** `EarthMapSystem.Start` calls `EarthOres.Wire` with `EarthRoot`, `IPassState`, the
  `PatchVanilla.OresBinder` hook factory and one `EarthOres.IVanillaTables` (`OreVanilla.Tables`); it calls
  `EarthDepositDepths.Wire` with the root and its patch binder. The binder applies `PatchVanilla.OreTable`; the pass state
  supplies rock floors and failure handling.
- **Composition root → geology → ore implementations:** `EarthGeology.Wire` receives factories that construct
  `EarthOreLayers` as `GeologySession.ILayers` and `DepositFilter` as `GeologySession.IDeposits`, plus its prune delegate and
  the same vanilla table. The layer factory hands it `EarthGeology.RebuildLayerTable` and `EarthGeology.RegionalRock`.
- **Geology → ore passes:** `EarthGeology.AfterDeposits` invokes the layer interface, real bauxite and
  `EarthGeology.AfterDepositLayers`, then releases `EarthOreLayers.Store`; `EarthGeology.AfterGround` feeds old-rule bodies.
  `RockFloorPass.RockFloorReading` sends prospecting columns through `GeologySession.ILayers.Reading`.
- **Ore side → geology:** `OreSession` keeps the active `EarthGeology` and casts its layer interface to `EarthOreLayers`;
  `EarthOreDeposits` makes the same cast for table access. Generators and prospecting call `EarthGeology.LayerCodeAt` and
  `EarthGeology.RegionalRock`.
- **Other folders and mods → ore side:** `EarthCommands` and the self-test read `EarthOres` and `EarthOreLayers`;
  `EarthWorldGen` calls `EarthOres.FeaturesOff` before the first chunk. World Map matches `EarthOreGenerator` by type name.
  The vanilla table supplies providers' resolved hosts, indicators, parents and deposit rate to both ore and geology adapters.

## Tests and probes

- `tests/RegionalOresTests`, `tests/OreDepositsTests`, `tests/OreLayersTests` and `tests/RegionalGeologyTests` cover heat,
  tuning, catalogue planning and placement, layer rules and real bauxite. `tests/EarthWorldOptionsTests` covers saved choices;
  `tests/PatchVanillaTests` covers hook contracts, deposit pruning, added hosts and depth arithmetic, and (`OreReadingChecks`) that all codes
  in one question read as one by one, to the last bit, in ore rules 3 and 6 without ore layers.
- `tests/CompositionTests` checks wiring, store ownership and the single `GeologySession.ILayers` implementation;
  `tests/ReflectionContractTests` checks World Map's ore-facing types; `tests/HandlerOrderProbe` records pass and session order.
- The ground ruler (`tests/Ruler/Ground.cs`) executes the game-free layers v4/v5, catalogue rules 4/5, real bauxite, heat maps
  and tuning exactly. At 1:10 it names bodies whose valley search exceeds its acceptance budget (EA-0260).
- Level B (`tests/Ruler/LevelB.cs`) covers the ore-map ground world, regional real-bauxite world and vanilla-depth default.
  `tests/Ruler/AdapterProbes.cs` measures pick readings, censuses, layer codes, the store and `/wgen regen`;
  `tests/Ruler/HostPaths.cs`, `tests/Ruler/Publication.cs` and the store-thread family cover table paths, publication and races.

## Limits

- Earth's ore maps are experimental and absent from new-world choices (decision 0104); EA-0177 is the accepted next model.
  Background grade, bog-iron and quartz evidence still carry survey bias (EA-0171). Unsupported generators and missing hooks
  or provider tables retain vanilla behaviour or disable the affected Earth feature, with a log line.
- The catalogue is incomplete, especially for small deposits, and uses pre-mining endowment without subtracting extraction
  before 1318; background deposits fill the gaps. Coarse worlds represent many single bodies by only a few blocks.
- Lazy valley searches can stall generation at 1:10 (EA-0260), and a Bangka search at 1:100 can block the chunk thread
  until the server stops (EA-0277). The search window is narrower than placement's (EA-0258); vein dip uses surface block
  height at depth (EA-0257).
- A missed layer table can be rebuilt twice (EA-0278), and rebuilt and kept tables can differ and change deposit blocks with
  eviction (EA-0294). A generator reload prunes Earth's deposits twice, idempotently but wastefully (EA-0280).

Restructure: SU-0013 O1 shaped `Core/`; O2 put the adapters beside it.
