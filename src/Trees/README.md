# Trees

Which tree or shrub generator each natural attempt uses: native species first, regional analogues where the installed
native pool is thin or empty, then the legacy climate pick, with real climate, water, soil and site constraints. `Core/`
holds the game-free catalogue, picker, forest-type tables and soil fit. `EarthTrees.cs` is the Harmony adapter around
vanilla's tree supplier. Decisions 0049, 0032, 0069, 0070, 0080 and 0112 set the range, alpine, shore, site and forest
designs.

## What the player sees

- Vanilla still chooses where and how often to try trees. Earth chooses the species at the actual planting position, so
  neighbouring natural regions and different water or soil can carry different woods. Towards the edge of its range
  (`src/Ranges`, decision 0124) a species is rarer among the others, not smaller.
- Native candidates get the first choice. Analogues join a thin native pool without making it wholly foreign, and the
  legacy climate pick is the last resort for trees; it asks for no water, so it never takes a tree of wet ground, and it takes no tree
  out of its own land: where nothing else can grow, the land stays bare (EA-0399). Shrubs are native-only, and the kinds below are never shrubs.
- In North and Central America the game's pine, oak and willow stand for 53 American kinds (ponderosa, longleaf, white oak and
  others), each in its own land, until a mod brings that tree (EA-0397). They look like the game's own.
- The game's own willow is a weeping willow, so it stands for white and bay willow and grows only by a river or lake and on wet
  ground (EA-0434). With Wildcraft Trees its willows replace the game's and keep their own rule, dry ground included.
- On the flood plains of dry lands' rivers the desert's limit on trees (`MountainEcology.PlantingSuitability`) is off, a tree's range counts the ground as watered, and two trees grow there alone: the Nile acacia
  as the game's acacia, the Euphrates poplar as its willow (EA-0188, `RegionalTreeCatalog.RuleFile.FloodTrees`; worlds with flood
  green rules 2), or a mod's own trees of these species (EA-0461, rules 3). They use the maps of our own tree mod's trees.
  Away from the banks they stand as single trees over grass (EA-0466, `TerrainModel.FloodForest`; flood green rules 4); by the water in groves.
- No tree or shrub grows in a river channel; shrubs never grow underwater. Freshwater trees, coastal trees, floodplain
  species and beach species keep their own water rules, and hot deserts do not receive temperate stand-ins.
  A mod's own tree stands in a hot desert where its species' map stands the climate without a river's water, whether or not the list of desert
  taxa has it (EA-0457, `RegionalTreeCatalog.StandsInDesert`; desert tree rules 1).
- The game's own olive stands wild among the trees of the Mediterranean's dry-summer lands, about one tree in 18, and in the dry mountain forests of
  East Africa (its African subspecies), one in 33; its mango in the hill forests from Assam to Burma, one in 25 (EA-0467, `WildFruitTrees`, `wild-fruit-trees.json`; wild fruit rules 1).
- In a hot desert only one shrub try in 20 is let through, but the desert's own bushes stand as dense as its zone says, fewer the less rain falls (`MountainEcology.DesertBushShare`): those a mod's rule marks as a bush (`"bush": true`, with a range map), as our own tree mod does in its new
  worlds (TR-0030). Creosote bush in Sonora, jarilla in the Monte. In worlds without regional trees the same mark is read from the list of what is native in hot deserts (TR-0039).
- In Europe, EIVE moisture, nutrient and reaction values reweight suitable species without changing total forest density.
  Site rules use the column's water table, ground and productivity rather than only the coarse soil map.
- Shore belts, roads' cleared verges and open-land classes can refuse an attempt through position hashes, without consuming
  the tree generator's random stream. Alpine suitability can refuse an attempt too.
- Forest trees can have smaller crowns on poor sites and a clear lower trunk for passage. `/earth trees` describes regional
  candidates; `/earth woods trace` counts actual picks and site grids.

## How, step by step

1. **Load the catalogue** (`EarthMapSystem.LoadRegionalTrees`, before generation): `RegionalTreeCatalog.TryLoad` reads the
   version-2 rules and shared botanical regions for installed providers. Without regional trees, the host still loads a
   desert-range catalogue for the legacy hot-desert native check. Failure leaves the legacy picker. A rule with a
   `RegionalTreeCatalog.Rule.Kind` is another tree that a game generator stands for; it is dropped when an installed rule has
   the same taxon.
2. **Bind and scope vanilla** (`EarthTrees.BeginBinding`, then the host's TreeSpecies patch table): binds the supplier
   fields, pick prefix and chunk scopes. `EarthTrees.ChunkPrefix` records owner and chunk on the thread;
   `EarthTrees.ChunkFinalizer` restores the outer scope. Player planting is outside these generation scopes.
3. **Report adapter coverage** (`PatchVanilla.LoadedTreesPostfix`, vanilla's tree-list load): releases compiled pickers,
   snapshots `EarthWorldGen.Instance`, and calls `EarthTrees.ReportCoverage` with that registrar's live catalogue and
   logger. It deliberately does not require a published context or an active registrar because vanilla loads trees first.
   Two rules for one generator are told only where that generator grows, and a mod that takes most of the game's trees out is told in one line (EA-0458).
4. **Take one live registrar** (`EarthTrees.PickPrefix`, on each supplier pick): reads
   `WorldGenerationContext.Current?.Passes.Current` once, keeps the old scope and active guards, and passes the same
   `IPassState.ICurrent` through the attempt. Its seven forwarders on `EarthWorldGen` expose the noise seed, both
   catalogues, trace switch, road veto, lazy water table and logger. A failure falls back to vanilla and logs once.
5. **Apply placement vetoes** (`EarthTrees.Pick`): checks reserved terrain and `IPassState.ICurrent.TreesOff`, then
   `ShoreZones.Keep`, the no-floor share and open-land keep with position hashes and
   `IPassState.ICurrent.NoiseSeed`. It detects fluid above the attempt and rejects river channels and unsuitable underwater
   sites before spending picker random draws.
6. **Build the site** (`EarthTrees.Pick`): samples climate and forest-type factors, geography, water and soil. Regional
   positions use `BotanicalRegions.FindBlended`; local alpine ecology uses per-column elevation and
   `TreeSites.Planting`. The chunk's climate and the spot's country are read by `TreeSites`, which
   `src/Species` asks too. `EarthTrees.ColumnSiteAt` gets a 4 by 4 grid through
   `IPassState.ICurrent.WaterTable`; `EarthWaterTable` explicitly implements `IColumnSites.SiteGrid`, and the lookup stays
   lazy until a site-rule cache miss.
7. **Compile and pick** (`EarthTrees.GetPicker`, once per variant list and catalogue): copies registered variants into a
   `RegionalTreePicker`. A generator the game registers with weight 0 is switched off and never picked, unless its rule
   names the weight it has on Earth (`RegionalTreeCatalog.Rule.WeightWhenOff`); a weight the game gives always counts.
   The native candidates are the trees whose range comes near the place (kept per thread while its four
   pieces of the map stay the same); `RegionalTreeCatalog.Native` says how well it suits each, and that share multiplies its
   weight. `RegionalTreeCatalog.Habitat` keeps the limits set by hand; `RegionalTreeCatalog.Rule.TooWarm` is the warmest month's, with a
   higher one in one part of the world for a rule whose species differ (the momi fir of Japan). Where the map doesn't know the place, the region's list gives the candidates. `RegionalTreePicker.Pick` evaluates
   native, analogue and legacy tiers (`RegionalTreePicker.Foreign` keeps a tree the legacy tier would take out of its own land out of it), shares aliases of one
   species, applies forest-type and soil-fit weights, and uses `ITreeRandom` for rejection and weighted choice.
   `EarthTrees.LcgSource` is the adapter's `ITreeRandom` implementation over vanilla's random source.
   How dry a native tree of hot deserts (the umbrella thorn) may stand is its range's to say, not the game's rain limit; the wet side
   stays the game's.
   A kind is one more native candidate of its generator, with its own key in the map (`RegionalTreeCatalog.KeyOf`), limits and
   weight. It has no analogues, no legacy tier and no forest-type factor: those factors go by the winters of Europe and would
   call Ohio a northern pine forest, so each kind's weight is set by hand (`weightScale`).
   A tree of the game that stands for several species (its fir: every fir and spruce) makes room where a mod's tree for one of them lives
   (`RegionalTreeCatalog.StandIns`, `StandIns.HandOver`): the real ones together get at least its weight, and grow at any forest density as it did.
   Between two mods nobody steps aside, so Wildcraft Trees' yew stays beside Floral Zones'.
8. **Return generator parameters** (`EarthTrees.Pick`): resolves the chosen generator, applies productivity and suitability
   size, vanilla-compatible vine and moss formulas, and optionally the `EarthTrees.CrownBase` wrapper. The wrapper removes
   only plain leaves this tree grew below the configured crown base; logs, branchy leaves and neighbours' crowns stay. Trees of our Trees mod
   (domain `trees`) are never wrapped: they are ready shapes with bare trunks of their own (EA-0486, `OpenLandRules.RaisesBranches`).
9. **Release world-owned picks** (`EarthTrees.ReleasePickers`, on tree-list reload and registrar disposal): drops compiled
   references to catalogues and variant arrays so a later world cannot inherit them.

## Why

Species selection and tree density are separate decisions. Soil fit redistributes weight inside a pool instead of creating
or removing forest; aliases share a species' weight instead of multiplying it. Provider bands retain their relative shape
inside an Earth envelope. `RegionalTreePicker.TemperatureDistance` shares only the common distance calculation of the group
and vanilla evaluators. `RegionalTreePicker.EvalEarth` keeps its different range floors and divisor, and the group/vanilla
suitability formulas stay distinct (`docs/architecture/target.md` 20.5).

The four embedded tree tables are fixed version-1 data for current and legacy behaviour, not a rebake of the regional
catalogue. `RegionalTreeCatalog.ReadEiveRegions`, `RegionalTreePicker.ReadLegacyGroups`,
`RegionalTreePicker.ReadForestMix` and `RegionalTreePicker.ReadDesertTaxa` build complete tables and publish them once;
malformed resources throw. `RegionalTreePicker` also owns the position salts, chunk and shore thresholds, acacia limits and
evaluator tolerances. The water-table read is narrow and lazy, and all registrar-backed values stay live rather than being
captured at wiring (20.2).

## Data and sources

- `assets/earth/config/regionaltrees.json`: version-2 native rules, climate and water limits, analogues, EIVE indicators and
  optional chorological masks. `tools/bake_tree_regions.py` builds it from `tools/tree-taxa.json`, WCVP, TDWG boundaries,
  Earth climate and the reviewed auxiliary maps; `docs/research/tree-range-provenance.json` records provenance.
- `kinds` in `tools/tree-taxa.json`: the American kinds with their weight, and for Mexico's mountain trees the lowest height.
  `tools/ranges/kinds.py` writes them into the catalogue; their planted land is cut off in `tools/ranges/known.json` (`only`).
- `assets/earth/config/treeregions.json`: shared botanical-country boundaries and names.
- `data/tree-eive-regions-1.tsv`: European regions where EIVE sorts species, read by `RegionalTreeCatalog`.
- `data/tree-legacy-groups-1.tsv`: generator-to-forest-group mapping for the legacy picker and fallback, read by
  `RegionalTreePicker` with ordinal matching and insertion order.
- `data/tree-forest-mixes-1.tsv`: eight named mixes of nine binary32 weights, legacy and regional rows kept distinct.
- `data/tree-desert-taxa-1.tsv`: ordered genus-prefix and exact-name desert tests; the two vanilla acacia checks remain in
  code.
- `weightWhenOff` in `tools/tree-taxa.json`: only the willow's, 30. Game 1.23.0-pre.4 set its willow from 30 to 0, so
  its own worlds grow none; the old weight keeps the willow's share among Earth's trees (EA-0377).
- The model's `soil-site.bin`, `wetlands.bin` (`wetland-cuts-1.bin`, `-2`), water table, ground columns, rivers, lakes and climate supply site facts.
  EIVE 1.0 underlies the soil fit; its scale conversion is in `SoilNiche`. Source credits are in
  `assets/earth/config/TREE-DATA-ATTRIBUTION.txt`.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.RegionalTrees` (36) | False uses the legacy picker plus the desert native veto; true enables the three-tier catalogue when its data and hooks bind. |
| `EarthParams.TreeRulesVersion` (37) | New regional worlds record 2. The regional choice gates loading; the shipped asset itself must declare version 2. Every regional world adopts the newest rules (`WorldUpgrades.Regional`). |
| `EarthParams.DesertTreeRules` (267) | 0 lets only the taxa of `data/tree-desert-taxa-1.tsv` into hot deserts; 1 also a mod's tree whose own range map stands the climate there. New worlds record 1. |
| `EarthParams.WildFruitRules` (268) | 0 leaves fruit trees to the game's rare patch; 1 makes olive and mango a share of the wild trees of their own lands (`EarthTrees.PlantFruitTree` in place of the picked tree). New worlds with regional trees and plants of 1318 record 1. |
| `EarthParams.ZoneRules` (121) | 0 uses coded climate forest types and keeps vanilla's floor; 1 or later uses zone densities and mixes and sets `NoTreeFloor` where zone data loads. `ClimateZones.RulesVersion` is 2. |
| `EarthParams.SiteRules` (204) | 0 uses coarse soil shares and no column productivity; 1 uses column sites, EIVE fit and productivity on land. |
| `EarthParams.ForestRules` (227) | 0 no open-land class veto or crown wrapper; 1 applies open-land keep, its productivity size limit and crown settings. |
| `EarthParams.ForestPattern` (240) | 0 nature classes; 1 vanilla noise for the forest map, with every try vanilla keeps kept by the open-land field. |
| `EarthParams.BranchRaise` (229) | 0 no clearing; a positive percent clears that share of a forest tree's height, clamped to 80. Shrubs are excluded. |
| `EarthParams.LocalAlpineEcology` (75) | True uses column climate, real elevation and alpine planting suitability; false uses the chunk climate cache. |

## Tests and probes

- `tests/RegionalTreesTests` and `tests/SpawnDistributionTests`: synthetic tiers, aliases, climate envelopes, water and
  desert cases, real regional distributions, allocation and table generation. `tests/RegionalTreesTests/registrations.json`
  pins the provider registrations used by the harness. It also covers a generator the game switched off, the
  game's willow by water and away from it in seven places of Europe, and
  `tests/DataReadersTests` (`GameCodeChecks`) reads the installed game's weights and fails where a ruled one is 0 without
  a weight of Earth's own. The kinds: each in its land, the East's pines and oaks and its willows by water with and without tree mods (by the real ranges), no
  shrub changed by them, and dropped for a real tree. The Sahel's umbrella thorn, and no tree outside its own land from the climate pick. `tests/RangesTests/places.txt` has places inside and outside single kinds' land.
- `tests/DataTablesTests`: all four embedded tree tables, ordered rows and exact float bits, cold and concurrent reads,
  publication, target loading, desert predicates and the ordinal legacy comparer.
- `tests/CompositionTests/TreeReadChecks.cs`: successful production picks, live catalogue replacement, the coverage bridge
  and its exact logs, lazy sites and `IColumnSites` forwarding. `VegetationLifecycleChecks.cs` adds lifecycle, concurrency
  and nested scopes; `PassStateChecks.cs` pins all seven forwarders.
- **The vegetation ruler** (`tests/Ruler/Vegetation.cs`): embedded tables, evaluator grids and both outcomes,
  `RegionalTreePicker.TemperatureDistance`'s callers through the evaluator probes, noise, desert tests and named constants.
- `tests/PatchVanillaTests`, `tests/ZoneTests`, `tests/PlaytestIssuesTests` and level B cover binding, zone interaction,
  named terrain cases and recorded tree inputs. Level B is not a complete tree-pick replay.

## Limits

- Botanical countries and many analogue ranges are coarse; an analogue is a documented stand-in, not evidence of nativeness.
  Catalogue unification and the GBIF audit remain in EA-0128, and the current forest look in EA-0231.
- The kinds' weights are judgement, held against what is written of the old forests, not measured shares (EA-0339 for shared weights).
  On plains with hardly a tree, the few that grow are whatever kind still reaches them. China, the
  Himalaya, the Mediterranean and the Zagros still lack their own pines and oaks (EA-0398): on dry Mediterranean hills the
  game's oak and pine stand in for holm oak, cork oak and the southern pines.
- Goat willow, which grows on dry slopes too, has no tree without Wildcraft Trees: the game's one willow has another shape.
- EIVE sorts only its European regions. Ground-plant site selection and richer wetland surfaces are separate habitat work
  (EA-0054).
- New provider or game generators without a mapping keep their provider rules and are named by the coverage report. Game
  1.23's willow has a rule of its own; with Wildcraft Trees, whose `game:willow` treegen file replaces
  the game's, Wildcraft's rule holds it, at Wildcraft's own weight. 1.23's `truemulga` and `oldkapok` (also in 1.22.7) have no rule; changed hooks
  need validation in EA-0205.
- The pick preserves vanilla-compatible vine, moss and size behaviour rather than redirecting to a different vanilla random
  path. Generated shapes are still the provider generators', with only the documented size and crown adjustments.
