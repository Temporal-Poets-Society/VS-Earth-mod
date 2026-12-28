# World generation support

Shared game-bound services: the published world context, rule-asset loading, resolved block ids and terrain-pass diagnosis.
These types use the game API, so there is no game-free `Core/` here. `EarthWorldGen`, which owns the context and registers
passes, is in `src/Host`. Decisions 0083, 0094 and 0105 cover required data, terrain refusal and Earth soil.

## What the player sees

- A world starts with the rule data its saved choices need, or stops with the missing part named. Terrain, surface and
  vegetation share one world's params, model, rules and pass state rather than mixing two worlds.
- A chunk without Earth's terrain gets a refusal naming the handler or mod responsible. Another mod's private preview
  chunks are left alone.

## How, step by step

1. **Begin and load rules** (`EarthWorldGen.InitWorldGen`, at generation set-up): `WorldGenRules.Begin` captures soil
   facts, then `WorldGenRules.Load` attaches ecology and reads each required JSON or binary layer through
   `WorldGenRules.LoadAsset` or `WorldGenRules.LoadGrid`.
2. **Record missing inputs** (`WorldGenRules.LoadAsset`, `WorldGenRules.LoadGrid`): logs what the world loses and adds it
   to `WorldGenRules.Missing` instead of throwing. `EarthWorldGen.CheckFeatures` applies decision 0083 before the first chunk.
3. **Resolve blocks once** (`WorldGenBlocks`, after vanilla's global config): stores ice, snow, ocean basalt, river water
   variants and per-block cover, plant, rock, sand and gravel ids in immutable arrays for worker threads.
4. **Publish one context** (`WorldGenerationContext.Publish`, after every input is ready): the context holds API, model,
   params, rules, `IPassState`, pond and crater predicates. `EarthWorldGen` activates only after publication.
5. **Read live state, then withdraw** (`WorldGenerationContext.Passes`, `WorldGenerationContext.Withdraw`): coral and tree
   hooks require `IPassState.ICurrent.Active`, not mere publication. Withdrawal on refusal, regeneration or disposal clears
   only the expected context; `EarthWorldGen.Dispose` also releases tree pickers.
6. **Diagnose bare terrain** (`EarthWorldGen.BareRock`, in the Terrain pass): `TerrainPassReport.Read` describes handlers,
   `TerrainPassReport.Cause` identifies replacements, foreign chunk sources and patches, and
   `TerrainPassReport.Listing` supplies the ordered pass list.

## Why

Static Harmony callbacks need one ambient entry point, but it is not proof of activation. Publication precedes activation;
deactivation precedes withdrawal. Coral and tree readers therefore retain explicit active guards and use
`IPassState.ICurrent`, not the context's possibly different model (`docs/architecture/target.md` 20.2 and 20.13).
The water-table lookup stays lazy rather than becoming constructor work.

One immutable rule/block setup serves every generation thread. `WorldGenRules` owns input errors and missing-data records;
`WorldGenBlocks` owns asset ids; `TerrainPassReport` explains interference without attempting to repair the handler list
(decision 0094).

## Data and sources

`WorldGenRules` reads zone, ground-cover, people, vanilla-fauna and topsoil assets, plus soil-site, wetland, floodplain and
ice-sheet grids from the mod or ground data store. `WorldGenBlocks` reads vanilla's block registry and global config.
`TerrainPassReport` reads handler delegates, assemblies and the host's mod and Harmony diagnostics, not data files.

## Rules numbers

This folder owns no new saved field. `WorldGenerationContext.Params` exposes existing `EarthParams`; the mechanic pages
document the fields that select each layer. `WorldGenBlocks` and `TerrainPassReport` have no rules-number branch.

## Tests and probes

- `tests/CompositionTests/VegetationLifecycleChecks.cs`, `TreeReadChecks.cs` and `PlacementGuardChecks.cs`: context states,
  registrar identity, lazy sites, successful reads and context-supplied structure services.
- `tests/PatchVanillaTests/TerrainPassChecks.cs`: handler descriptions, causes, advice and listing.
- `tests/HandlerOrderProbe` and level B verify real registration and chunks. `tests/EarthWorldOptionsTests` covers saved
  choices and packaging; level A's input fingerprint records files the model read.

## Limits

- The context is not a general service locator. Static readers must preserve active guards and take one current snapshot
  where consistency matters; missing-file logging alone is not permission to generate.
- `TerrainPassReport` cannot prove which mod changed a handler earlier, and it does not restore Earth's writer.
