# Open land

Where forest closes and where nature keeps it open: climate zones, fire-maintained grassland, river and valley meadows,
grazed clearings, natural burns, and the site drivers behind column habitats. All game-free code is in `Core/`; the one game
adapter, `ForestLimits.cs`, lets plants, grass and animals see the open land. `src/Terrain/Core/TerrainModel.Ecology.cs` supplies
forest values, `src/Trees/EarthTrees.cs` applies them to attempts, and `src/Host/EarthCommands.cs` exposes the reports.
Decisions 0075, 0080 and 0112 set the biome, site and forest designs; 0002 freezes each world's rule choices.

## What the player sees

- Land that can grow undisturbed forest is dense, while floodplains, brook floors, grazed low ground, steppe and burns keep
  different amounts of trees. Groves remain on ravines, rises, poor sand and other suitable refuges.
- Grazing follows forage, winter severity, water and old roads. A meadow fills low ground above the water it drains to,
  grows around herd-gathering places and fades along its drainage rather than ending at a hard line.
- Natural fires follow summer dryness and the forest's fuel. Closed forest in the tropics burns by its dry season instead: rainforest
  never, teak and dipterocarp woods in light ground fires. Fires stretch with the summer wind, run faster uphill, stop at
  drawn rivers, lakes and open land, and leave fresh burns, young thickets or ground-fire-thinned stands by age.
- The Forest pattern choice `vanilla` keeps vanilla's noise and clearings, thinned by climate potential, instead of these
  classes. The tree species pick, site sizes and height to first branches still apply.
- Wild crops, berries, flowers, fruit trees and grazing animals live in the meadows, steppe and burns; plants and animals of
  the deep forest stay in the closed forest.
- Meadows, prairie and burns carry the full grass of open land, as tall as the climate makes it; under the trees of the closed
  forest it is thin and short (the author, 14 December 2026).
- `/earth forest` explains a column's class and inputs. `/earth site` reports heat, clear-sky light, water supply, soil,
  wetness, disturbance and the resulting site type. World Map reads the same forest field at its fine and coarse zooms.

## How, step by step

1. **Build ecology** (`EarthModelBuilder.Ecology`, when params are ready): attaches zones, soil and wetland grids, creates
   `FireRegime` where its rules and data allow, and creates `OpenLandField` for forest rules with zones. Saved percentages,
   fill, range, pattern and crown settings are read here.
2. **Attach roads before the first tile** (`EarthModelBuilder.RoadMeadows`): sets `OpenLandField.RoadSegments` to the
   recorded courses. The setter refuses a change after terrain work starts, so every tile sees the same road field.
   Where part of the year is dry (the zones named in `zones.json` "drought": dry summers, savanna and tropical dry forest) forest and shrub are not one value for the whole zone: they
   follow the aridity index divided by the dry months (`ClimateZones.DroughtWater`), from scattered trees in scrub (Gaza, Los Angeles) over open woodland
   (Attica, Galilee, Seville) to forest (Rome, Antalya, the coast of northern California). In the tropics the curve lies lower, for the grass fires: from the Sahel over the miombo to central
   India's half-closed forest. One curve for each of the two, for the whole world (EA-0467, EA-0468).
3. **Make region maps** (`TerrainModel.ForestMapValue`, during map-region generation): writes closed-forest potential, or
   vanilla noise scaled by `OpenLandRules.VanillaPattern`. `TerrainModel.ForestPotentialBeforeFire` keeps the potential of
   groves separate from the fire regime's open share; `TerrainModel.ForestPotential` includes that cut and open wetlands.
4. **Measure terrain tiles** (`OpenLandField.ComputeTerrain`, on first use of a 64 by 64-sample tile): reads the columns at
   `OpenLandField.Spacing` with 3 km round the tile from `LandSamples`, which keeps them in squares, so neighbouring tiles work
   each out once (a square that met a height still missing is not kept). It finds levels, relief, water distances and old-road distances, and traces drainage with a
   deterministic priority flood. It derives brooks, catchments, drainage height, herd gathering, forage, wetness, grove
   suitability and quantile ranks with margins from neighbouring tiles.
5. **Assign raw classes** (`OpenLandField.ComputeRawClasses` and `OpenLandField.ClassAt`): applies river and stream meadow
   tests, fire-kept steppe and grove rank, grazed fill and road belts, then natural burns and gaps in standing forest.
6. **Grow and read burns** (`OpenLandField.FireFuel`, then `NaturalFire.BurnAt` on the class query): builds fire-cell fuel,
   rate, crown chance, wind and river-crossing bits. `OpenLandField.FireOf` works out dryness, fuel and crown chance: by summer and tree
   mix, or in closed tropical forest (`TropicalForestFire.Closed`) by what its dry season asks back from the ground
   (`TropicalForestFire.DrySeasonDebt`, `TropicalForestFire.Dryness`), with the fuel of broad leaves whatever the soil, and a fire
   that comes into rainforest goes out. `NaturalFire.Compute` ignites and spreads independent fires;
   `NaturalFire.BurnAt` interpolates arrival margins, adds edge noise and unburned islands, and returns the youngest burn.
7. **Generalise for play** (`OpenLandField.ComputeClasses`): joins short gaps in meadow lines, removes short fragments,
   widens the lines one sample, takes a local majority for other classes and removes isolated specks. Raw and finished
   classes are cached separately, so request order cannot change the result.
8. **Keep tree attempts and answer maps** (`OpenLandField.TreeKeep`, during `EarthTrees.Pick`): bilinearly blends each
   class's squared tree factor. The vanilla pattern returns 1. `OpenLandField.ExpectedTreeKeep` gives World Map a cheaper
   average without building terrain tiles or fires; `OpenLandField.Identity` keys its cache.
9. **Show plants, grass and animals the open land** (`ForestLimits`, in each of vanilla's own forest tests): the region's forest map
   holds the closed forest, also where a meadow lies, so a limit read against it finds no meadow.
   `ForestLimits.Standing` gives the density of the trees that stand there: the map's value times
   `OpenLandRules.DensityFactor` of `TerrainModel.TreeKeep`, the square root of the share of trees kept, because vanilla keeps
   a tree try with the square of the map. It is read in four places:
   - `ForestLimits.SuitableAt`, for every block patch of vanilla and other mods (vanilla's GenVegetationAndPatches.genPatches). A
     plant of the water's edge may take the open water's density or the closed forest's on the bank.
   - `ForestLimits.WorldgenAnimalPrefix`, for animals placed with the land (vanilla's GenCreatures.CanSpawnAtConditions).
   - `ForestLimits.AnimalForestSuits`, for animals that spawn later (CanSpawnAt_offthread of the server's spawner).
   - `BlockLayerAdjustments.TallGrassCoverPrefix`, for the tall grass placed with the land (EA-0363).

   A plant or animal without forest limits asks nothing. Where the open land can't be read, the map's value stays. The
   spawner never waits for it: on land made in an earlier session the open land is worked out beside the
   game (`ForestLimits.Ready`), and animals with a forest limit come once it is there.
10. **Read a column site** (`EarthWaterTable.SiteGrid`, for site-rule tree picks and reports): uses `SiteSoil.Classify`,
   `SiteWetness.FromTable` and `SiteNiche.From` to turn water table, drainage, ground and aridity into moisture, nutrients,
   reaction and productivity. `SiteDrivers.Compute` additionally evaluates heat, light and disturbance for `/earth site`;
   `SiteTerrain.PlaneSlope` supplies its slope and aspect.

## Why

The field is a pure function of position, saved settings, road courses and seed, not of chunk order. Fire independence is
what lets burns cross tile boundaries without a simulation or saved fire list. The generalisation is deliberate: ecological
samples must still read as meadows, burns and groves at game scales (decision 0112).

The region's forest map stays the closed forest because the tree pick and World Map read it with the kept share beside it;
the map has one value per 32 blocks, and a meadow is mostly 35 to 45 blocks across. Measured in Saxony, Latvia and Ohio
(1:100): with the open land written into the map a tenth of it would still read as forest, and the closed forest beside it
would lose 30 % of its trees, the groves of Iowa's prairie 65 %. So the readers get the standing density instead (EA-0345,
EA-0363).

The V shared code is narrow. `StableHash.Noise` supplies the exact open-land and fire lattice noise; `OpenLandRules.ReadSetting`
shares default-at-zero, zero-for-negative and optional clamping; `OpenLandField.SummerDrynessAt` shares only the
summer-to-dryness sequence; `FireInputsOfCell` gives `/earth forest` the fire cell's inputs as `FireFuel` reads them (EA-0328).
The lapse is `ClimateSampler.Lapse`: with generation fixes 6 (`OneLapse`, EA-0255) the one floor at -500 m, before it sea level.
`ForestFacts` names the seed salts, patch and fire slots, noise weights, fuel and wooded-spread facts, rather than scattering
those numbers through the algorithms (`docs/architecture/target.md` 20.5 and 20.8).

The three quantile tables stay separate on purpose: natural fire uses 8,192 samples of its island field, turf 16,384 hash
samples of another field, and open-land patches a `Random(31)` sample reduced to 101 ranks. Their thresholds are not
interchangeable. The four soil, plant, fauna and coral thread caches also keep their own keys and reset scopes; this field's
terrain, raw-class and finished-class caches are a separate lifetime again (20.5).

## Data and sources

- `assets/earth/config/zones.json`: soft climate-zone envelopes, forest and shrub densities, tree mixes and arable flags.
- `assets/earth/config/soil-site.bin`, `wetlands.bin` with `wetland-cuts-1.bin` or `-2`, and `floodplains.bin`: soil shares, open and wooded wetlands, and
  flood levels. `WorldGenRules` loads them from the mod or the ground data store.
- `earthdata/climate.bin` and `earthdata/weather.bin`: yearly and monthly climate, summer heat, rain and wind. The fire
  regime was fitted against RESOLVE Ecoregions with WGLC lightning as a check; those reference datasets are not shipped.
- `data/site-soil-lists-1.tsv`: ordered cover recipes and WRB group lists for `SiteSoil.Classify`, read by
  `SiteSoil.ReadSoilList`; classification thresholds stay named on `SiteSoil`.
- The terrain model supplies real columns, rivers and lakes. `RoadCourses.MapSegments` supplies recorded old-road courses
  when the world has roads. No farmland thins the natural forest pattern (decision 0112). The crops of 1300 (HYDE)
  only say, in `wetland-cuts-1.bin`, where an open flood plain was cleared by people and is no marsh; `wetland-cuts-2.bin` (wetland rules 3) also has the outlines of large deltas.
- The ground columns and soil grid supply the WRB groups and cover names used by the site classifiers; EIVE 1.0 supplies
  the niche scales. Habitat sources are cited in decision 0080 and the ground attribution files.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.ZoneRules` (121) | 0 single rain curve and vanilla's tree floor; 1 or later loads zones and sets `NoTreeFloor` where zone data loads; 3 lets the cover of lands with dry summers follow their drought (`ClimateZones.DroughtWater`, decision 0154); 4 also that of the savanna and the tropical dry forest. |
| `EarthParams.FireRules` (124) | 0 no `FireRegime`; 1 or later creates it where zones and soils exist. The implemented cut is `FireRegime.ForestCutFor` (rules 2); no separate rules-1 calculation remains. 3: closed tropical forest burns by its dry season (`TropicalForestFire`, decision 0165). |
| `EarthParams.WetlandRules` (125) | 0 no open-wetland cut; 1 or later removes the mapped open share where zones and wetland data exist; 2 not where people farmed in 1300, on flood plains, coasts above the tide and the higher ground of deltas, which the map calls open too (`WetlandGrid.WithCuts`, decision 0158); 3 nor in a delta where GLO-90 measures treetops, 7 to 12 m (`TerrainModel.DeltaTreetops`, decision 0159). |
| `EarthParams.AridityRules` (128) | 0 Holdridge aridity; 1 CHELSA Penman-Monteith aridity and any zone limits' `penman` blocks. |
| `EarthParams.SiteRules` (204) | 0 coarse soil shares; 1 column water table, ground and EIVE site values for tree picks and productivity. |
| `EarthParams.SiteSoilRules` (278) | Without ground columns: 0 every site is the same fertile loam; 1 it has the soil class its topsoil is laid by, with the soil grid's pH (`EarthWaterTable.SoilAt`, EA-0472). |
| `EarthParams.ForestRules` (227) | 0 legacy potential-scaled noise; 1 the natural open-land field, or the selected vanilla pattern. |
| `EarthParams.ForestPattern` (240) | 0 nature classes; 1 vanilla noise with climate scaling and no class computation. |
| `EarthParams.BranchRaise` (229) | 0 full crowns as generated; a positive percent clears that share of a forest tree's lower leaves, capped at 80. |
| `EarthParams.RiverMeadows` (231), `GrazedMeadows` (232), `ForestFires` (233), `RoadMeadows` (236) | Stored 0 means the 100 default, a negative means 0, and positives clamp to 300. They scale river features, grazed fill, fires and road belts respectively. |
| `EarthParams.MeadowFill` (238) | Stored 0 means 10 m, a negative means no fill, and positives clamp to 20 m. |
| `EarthParams.MeadowRange` (239) | Stored 0 means 80 blocks, a negative means unlimited, and a positive is used without an upper clamp. |

## Tests and probes

- `tests/OpenLandTests`: class rules, settings, meadow and fire formulas, wind and river barriers, real-Earth tiles, equal
  classes and burns under changed request order and threads.
- `tests/ZoneTests`: zone envelopes, density and tree mixes. `tests/SiteDriversTests`: solar integration and table error,
  heat, soil classification, wetness, site types and productivity.
- `tests/DataTablesTests`: the site-soil lists and classification combinations, exact table dumps and publication.
- **Level A** (`tests/Ruler/LevelA.cs`): forest map, forest and shrub potential, open-land values and tree keep on its fixed
  places. **The vegetation ruler** (`tests/Ruler/Vegetation.cs`): the shared lattice noise (`StableHash.Noise`), settings ladders, quantiles,
  summer and fire constants and the extracted soil lists.
- `tests/PatchVanillaTests/ForestLimitsChecks.cs`: the three hooks find their code in the installed game, a patch and an
  animal with forest limits pass and fail by the standing density, and tall grass is placed and grows back by it.
- `tests/CompositionTests` and level B cover the tree/water-table seam, recorded open-land decisions and block output.
  The named `ForestFacts` constants are pinned by the vegetation ruler's literal checks, not by `tests/TerrainRulesTests`.

## Limits

- Windthrow is disabled by `OpenLandRules.GapShare` being 0. Burns change tree counts and stages, not trunks or ground into
  charred remains; coastal meadows and alvars have no dedicated rule. These and the current visual review belong to EA-0231.
- `OpenLandField.ExpectedTreeKeep` is deliberately only an average: it leaves out river and brook meadow placement and the
  exact grazed fill, so coarse maps cannot reproduce every local clearing.
- Vanilla's forest floor and the plants it grows under each tree still read the region's forest map, so a lone tree in a
  meadow has the floor of a dense forest around its trunk.
- Meadows grazed by wild herds have the same grass as other open land; a shorter, cropped one was drawn and not chosen
  (EA-0363).
- `/earth forest` computes diagnostic summer dryness from drainage-relative height and fuel with zero lapse, unlike
  generation's surface-elevation lapse. The generated world is unaffected; this is EA-0328.
- The full light and disturbance report does not itself place ground plants or create wetland surfaces. Those habitat steps,
  and fauna by habitat, remain in EA-0054.
