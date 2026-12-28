# Volcanoes

Earth's geothermal activity comes from real sites: known hot springs and geysers, deep lava near Holocene volcanoes,
and volcano bodies with craters, lava lakes, ash and interiors. The six game-free files are in `Core/`; the server
pass that writes the blocks is `EarthVolcanoes.cs`. Decisions 0057 and 0078 are the design. Section 16 of
`docs/architecture/target.md` records the Vo restructure.

## What the player sees

- Geologic activity near the Smithsonian Global Volcanism Program's Holocene volcanoes, not vanilla's random noise.
  Deep cave lava thins out away from a volcano. Vanilla's lava springs are off.
- Hot springs and geysers only at known OpenStreetMap, GeoNames or Wikidata sites. Vanilla still decides whether the ground
  accepts a pool, so a known site on a slope or in another unsuitable place can have no spring.
- Volcano bodies at the GVP's composite cones, shields and calderas, not at volcanic fields, minor vents or uncertain
  volcanoes. Active and dormant volcanoes have different lava and plug shapes.
- Summit craters in active cones and shields on dry land, lined with scoria. Their edges are not perfect circles.
  Eight volcanoes with persistent lava lakes in the historical record get a lake with its own measured dimensions.
- Fresh ash, Earth's tephra, around active vents on land. It is thickest at the vent and thins to a ragged edge. It
  buries soil, gravel, sand and rock and removes plants, but leaves ice, snow and water alone. Without the tephra
  block there is no fresh ash.
- Interiors in real block proportions: layered composite cones and shields, a lens-shaped magma chamber, a conduit
  with a cupola and funnel, and chilled margins. At 1:50 and finer there can also be dykes, a sill along a cone's
  base, and a ring dyke over a caldera. The rock follows the volcano's magma family.
- No caves or water next to the hot interior. Lava stays inside solid rock until mining opens it; then it can flow
  out, by design. Submarine volcanoes have a chamber and conduit but no crater or ash.
- Loose volcanic ground on upper Holocene stratovolcano slopes changes plants and alpine ground cover. This catalogue
  changes ecology only, never summit heights.
- `/earth volcano` (admins and creative players) reports the nearest body's GVP identity, activity, vent, crater, lava lake, ash, chamber, conduit
  and dykes. When the vent is loaded, it also lists the blocks down the vent or conduit.

## How, step by step

1. **The sites and heat.** The two embedded binary files fill the GVP volcano and spring lists. `Geothermal.Heat`
   gives each volcano a peak and reach by its evidence class, and `Geothermal.Activity` takes the greatest heat at a
   latitude and longitude. The result replaces the climate map's geologic-activity byte. It never exceeds 128.
   Known springs are marked for vanilla's spring generator, and vanilla's lava springs are refused.
2. **The bodies and the ecology catalogue.** `Geothermal.BuildBodies` joins the lava-lake rows to the GVP rows by
   volcano number and keeps the landforms that get a body. Separately, `MountainEcology.LooseVolcanicGround` reads
   the Holocene cones through `HoloceneCones.Near`; tree, shrub and alpine-ground readers use its result.
3. **Set-up and the map hook.** `EarthMapSystem.Start` hands `EarthVolcanoes` the registrar's pass state, `IPassState`,
   through `Wire`. `StartServerSide` registers both handlers through `IPassState.Guarded`, so a throw is a failed pass,
   and `Init` takes the world's terrain model from `IPassState.Current`; it does nothing where Earth's terrain is not
   active. `EarthVolcanoes.Init` resolves the lava, rock and tephra blocks, builds the tables of
   ground and plants, and indexes every body in 512-block cells by its GVP place and greatest possible reach. It hands
   `EarthVolcanoes.MapSurface` to the terrain model's crater hook, so map surface reads include carved craters and lava
   lakes. A map makes a plan only from full heights; a plan that needed built-in heights is not used or kept there.
4. **One plan per body.** The `VolcanoPlan` constructor reads the world's terrain model, finds the vent at the middle
   of the highest ground near the recorded place, and sizes the crater, lake, chamber, conduit and ash. It then makes
   the body's `VolcanoInterior`. Every chunk holding part of the body uses the same plan.
5. **Craters and ash.** In the Terrain pass at ExecuteOrder 0.71, after Earth's terrain and vanilla's caves and soil,
   `EarthVolcanoes.Craters` lays ash first and then carves the crater. `VolcanoPlan.AshDepth` gives each column's ash
   depth. `VolcanoPlan.CraterSurface` gives the floor and wall. The pass writes scoria, seals a lava lake with basalt,
   places still lava in the fluid layer, lights its top and updates the chunk's height maps.
6. **The depths.** In the Vegetation pass, after the rock floor has been filled, `EarthVolcanoes.Depths` writes the
   interior. `VolcanoInterior.Prepare` prepares a block column, `VolcanoInterior.Layer` chooses a lava-flow or ash
   bed, and `VolcanoInterior.At` chooses the chamber, conduit, dyke, sill, plug, lava or hot-zone part. The pass keeps
   an ore where the game has that ore in the new rock. It fills caves and fluids in the hot zone with nearby host
   rock, so no loose interior blocks remain in a cave.
7. **Inspection.** `EarthVolcanoes.Inspect`, the `/earth volcano` handler, finds the nearest body and uses or makes its
   plan. It reports the planned dimensions and, for a loaded vent, reads the actual solid and fluid blocks down the
   conduit's axis. `EarthCommands` registers it with the other `/earth` commands, for admins and creative players only,
   once in 5 seconds per player (`src/Host/README.md`, EA-0431, EA-0432).

## Why

Vanilla's random activity byte put hot springs and lava where no real geothermal site was known. Earth's byte is
capped at 128 because a higher value makes vanilla create both random hot springs and lava over every deep cave
floor. That would also put magma under spa towns with only deep warm water, such as Bath and Budapest. GeoNames'
own volcano list is not used: it has no ages and includes long-dead volcanoes.

A body's plan comes from the terrain model rather than from the chunk being written, so every chunk agrees on its
shape. Real sizes are kept in metres across the land, with minimum block sizes at coarse scales. Rules 3 keeps real
horizontal sizes but gives the underground parts their real proportions in blocks: scaling every axis in metres had
made wide, thin chambers and long, narrow pipes. The hot zone removes the isolated blocks that caves left in rules
2's shells and sleeves. Caves farther out in the cone stay.

Crater edges have three slow waves so their walls are not rings of perfect circles. Craters and rims refuse vanilla
ponds and springs because those filled Etna's and Vesuvius's craters and ran down Nyiragongo's walls towards its
lake. A lava lake stands below its rim and every neighbouring column so that it cannot spill. Sealed lava is not lit
until opened; a lake's exposed top is lit. Mining into a chamber or conduit is deliberately dangerous.

## Data and sources

- `data/geothermal-sites.bin` is baked by `tools/bake_geothermal_sites.py`. It holds the GVP Holocene volcano list,
  the GVP eruption evidence used for game-time activity, and GeoNames hot springs and geysers that have no
  OpenStreetMap spring within 1 km, and Wikidata's (rules 5) that have neither. It also carries the GVP number, landform, summit elevation and magma family.
- `data/geothermal-osm.bin` holds OpenStreetMap's `natural=hot_spring` and `natural=geyser` rows, with duplicates
  merged and cold-water cases removed. It is a derivative database under ODbL 1.0, copyright OpenStreetMap
  contributors. It is kept in its own embedded file for that licence. Each binary file carries its source notice.
- `data/holocene-cones-1.tsv` holds 712 numeric, terrestrial stratovolcano records. Its source is the SI/USGS
  Holocene list as adapted by Oregon State University Volcano World, retrieved 2026-10-30. The historical source
  coordinates are approximate. `HoloceneCones.Near` enumerates the rows by one-degree latitude bands.
- `data/lava-lakes-1.tsv` holds the eight persistent-lava-lake records, made by hand for decision 0057. It gives the
  lake and crater sizes and the vent-search radius, with a separate position for a lake away from the GVP place.
  `Geothermal.ReadLavaLakes` reads it; the hand-made file is its own source and needs no bake.

All four files are embedded resources. The binary reader checks the resource, magic, version, lengths and final
position. The text readers require UTF-8 without a BOM, LF line ends, exactly one final newline, provenance comments,
an exact header and canonical invariant numbers. They reject empty rows, comments after the header and malformed
fields. A missing or malformed file throws; there is no fallback or default table.

The two text files stay apart because their shapes, sources and readers differ. This also keeps a failure in the
cones file inside mountain ecology instead of making `Geothermal`'s initialisation fail the climate everywhere.

## Rules numbers

`EarthParams.GeothermalRules` (ProtoMember 104) is `Geothermal.RulesVersion` (6) in new worlds and 3 in older worlds this build runs.
Rules 1 and 2 are not reachable.

| Number | What it added |
| --- | --- |
| 1 | Real volcano heat in the climate map, known hot springs and geysers only, and no vanilla lava springs. |
| 2 | Volcano bodies: chambers and conduits, craters, the eight lava lakes and fresh ash. |
| 3 | Layered cones, shaped chambers and conduits, magma-family rock, dykes, sills, ring dykes and the hot zone. |
| 4 | No hot springs that only a doubtful map tag vouches for, from Iraq to Tunisia (`Site.LastRules`, EA-0454). |
| 5 | The same check in the other lands, and Wikidata's springs where no other is within 1 km (`Site.FirstRules`, EA-0454). |
| 6 | The same springs; one whose ground is too steep for the wide pool gets a small one nearby (`src/Streams`, `SpringPools.Place`, EA-0454). |

Activity peaks at 128 and reaches 30 km for an active volcano, 128 and 20 km for an older Holocene one, and 96 and
10 km for an uncertain one. Heat falls linearly to zero. Springs add no heat. The activity byte controls cave-bottom
lava, but it is never high enough to make vanilla's random hot springs.

## Tests and probes

- `tests/VolcanoTests` keeps the original checks: every body is planned at 1:200, 1:100, 1:50, 1:25, 1:10 and 1:5
  on the built-in heights; chambers fit under their conduits; plans stay inside the server index's reach; wet,
  crater-less vents keep their conduits under the column top. For twelve named volcanoes it checks that lava touches
  only lava or solid rock and that every dyke and sill is joined to the conduit or chamber. It draws cross-sections.
- Its full run's **catalogues** check compares the 712 cone rows and eight lake rows with pinned canonical dumps,
  SHA-256 values and every pinned row. **Targets** loads both tables from the built zip's `EarthMap.dll`,
  the Core test assembly, `FixtureCompare`, `FloodplainBake` and `Glo90Convert`, each in a fresh child process and
  load context. It also checks that the zip's DLL is the measured build.
- The **plans digest** hashes every public plan and interior member and bounded per-column reads. Its sparse tier
  covers every body at 1:100 and 1:25; its dense tier covers twelve chosen bodies at 1:25. The digest and value count
  are pinned, its census must meet every part, layer and plan case, and it must finish within 120 seconds.
- The **init** checks scan IL to require static stores in the owning type's initialiser and read-only static fields,
  with no exceptions (`Geothermal.bodies` is read-only since V2-H). Then 20 fresh processes each start 32 threads behind one barrier. Every
  thread first touches a catalogue type and must see the sequential catalogue dumps.
- `tests/CompositionTests` checks that `EarthMapSystem.Start` wires `EarthVolcanoes`, that both handlers go through
  the pass state's guard, and the system's lifecycle from `StartServerSide` to `Dispose`.
- The ruler's **volcano level** (`-Level Volcano`) hashes, per release and scale, the catalogues, the activity grids,
  the springs, the cones' ecology, every body's plan and interior, and the ring dyke's witness blocks. It fails when
  it measured nothing: no plan, no lava lake, a part or layer never made, or no ring witness at 1:50 and finer.
- Level A checks the climate map's activity byte at its 35 places, Etna and Santorini among them. Level B's default
  world has an Etna column that carries both volcano handlers, `EarthVolcanoes.Craters` and `EarthVolcanoes.Depths`.
- Level B's **volcanic world** generates five bodies at 1:25 with the ground world's options: Nyiragongo, Kilauea,
  Chaiten, Pinatubo and Vesuvius. It counts lake lava, intermediate and silicic rock, ring-dyke rock and ores kept in
  volcanic rock, and a zero fails the run. Its rebuilt host-column path runs at the crater columns.
- The **hand-off family** of level B's probes, in the default and volcanic worlds, reads what one handler leaves for
  the next: the map hook (its target must be the live `EarthVolcanoes` mod system), `InCrater` as the spring guards ask
  it, and `CraterCarves` as the ground rebuild asks it. Production callers receive owner-bound functions through
  `EarthMapSystem.Start`: `InCrater` goes to springs and the registrar's context, and `CraterCarves` goes through
  geology setup and its session to `GroundPass`. Both queries return false after that owner is disposed, even after Init.

## Limits and what comes next

- `VolcanoPlan` and `VolcanoInterior` still read the wide `TerrainModel`. K1 owns the narrowing to the stage reads.
  Their cycle also stays inside this folder: the plan owns its interior, and the interior reads the plan back.
- EA-0300 owns the dead rules-2 fields in `VolcanoPlan`, the `it == null` branches and other unused members. Their
  removal is a behaviour change checked against rules reachability, not part of the restructure.
- EA-0301 owns baking the Holocene cones from their source. The OSU list is not on disk; fetching it is a download,
  and its licence must first be checked against the rule against non-commercial data, with the author's call.
- Until EA-0293, the restructure's records quote Run-All's result table and `SKIPPED` lines because its summary does
  not count skips.
