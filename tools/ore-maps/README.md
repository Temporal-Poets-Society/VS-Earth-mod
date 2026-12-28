# Ore maps: where each ore is

One map for each of 60 ores and one for coal, on cells of 0.1 degree (11 km), with four levels:

| Level | Meaning | In the pictures |
|---|---|---|
| 0 | The rock cannot hold it | white |
| 1 **Possible rock** | Rock of a family and age that can hold it | pale |
| 2 **Likely ground** | Ground more like the places where it was found than other ground is | orange |
| 3 **Known places** | Named by two models or a written source, or recorded in a deposit list | dark |

The recipes of the ores read these levels: rare on possible rock, usual on likely ground, rich at known places. **Nothing here is read
by the game yet.** Plan: the hub's `overview/proposals/2026-12-13-realistic-ores-analysis-and-plan.md`. Item: EA-0246. How well the
maps do, and what was mended on the way: `CHECKS.md`. Sources and licences: `sources.json`.

## Steps

| Step | File | What it does |
|---|---|---|
| Read once | `read_national_maps.py` | Which rock units of the national geology maps lie in each cell |
| | `read_argentina.py` | Argentina's own map, which Macrostrat does not have, for the step above: its Spanish words put into those that the rules know |
| | `read_open_rock.py` | Draws the atlas's two layers from the public rock set again, from a rock set without the maps Earth must not use |
| | `read_earth_land.py` | Earth's own dry land, with its small islands, and the rock the game knows there |
| | `read_rock_kinds.py` | Turns units and world maps into kinds of rock: source, family, era. A unit's main rock is the one named first; rare rocks named later are kept apart; young beds under loose plains count as loose |
| | `read_published_maps.py` | Published ore belts, porphyry arcs and coal basins as cells |
| | `read_known_places.py` | Brings together what Claude, Codex and Gemini named from memory, each without seeing the others, in two rounds: all countries, then Greenland, Antarctica and the small islands; adds `confirmed-places.json` |
| Build | `borrowed_land.py` | After `read_rock_kinds.py`: for each cell whose rock nobody has mapped, the mapped cell it borrows from |
| | `bare_islands.py` | After it: the same for islands that were on the first maps but left bare. Its result, `borrowed-islands.npz`, is kept here, so that a new rule for an ore does not move the rock of worlds |
| | `island-rocks.json` | The published rock of 34 such islands and groups, each with its source; `bare_islands.py` reads it |
| | `pack_unmapped_rock.py` | After both: the same rock for the game, `rock-unmapped-3.bin` |
| | `build.py` | Draws all maps: `forecast-levels.npz` for the checks, `ore-levels.npz` with the recorded deposits drawn in |
| Draw | `draw.py` | World sheets, region sheets, coal |
| Check | `checks/` | One file per question, below |
| Test | `test_ore_maps.py` | Puts mistakes in and sees the rules catch them |

Beneath them: `layers.py` (the source maps on the grid) and `land_cells.py` (the land cells as a list, what lies near a place, means of the ground round a cell).

## The land

| Rule | Method |
|---|---|
| **Land with known rock** has maps of its own: the countries, and Earth's own land beyond their outlines (small islands, shores, Greenland, Antarctica) where the game has rock | `layers.py` `land` |
| Under the edge of the ice the nearest bare rock goes on for about 30 km; farther in nobody knows it | `read_earth_land.py` `far_under_ice` |
| **Land nobody has mapped** copies mapped land: pieces of about 300 km, each from land whose crust was made the same way and last folded at the same time | `borrowed_land.py` `Pieces` |
| Of 300 pieces tried, the one is taken that fits its kind of crust and the mapped rock within 80 km of its edge best | `borrowed_land.py` `lend` |
| The edges between pieces and between kinds of crust wander in waves of 250, 100 and 40 km, or they would be straight | `borrowed_land.py` `wander` |
| **An island the first maps left bare**, because no rock of it is mapped or none that holds an ore, copies other islands of the same kind of crust, none larger than Iceland, in one piece with its shore. So does any other island without ore, and one whose rock is published but not mapped on all of it. Where its own rock is mapped, it copies the nearest island with the same rock; where its rock is published, as limestone is for most atolls, only land of that rock. The published rock is one for the whole island, with a circle for each large part that differs. Ores that form on islands of that rock are likely on all of it: phosphate and gypsum on coral limestone. So Kerguelen, 1,900 km from any land, gets the rock of Hawaii and not that of a continent | `bare_islands.py` `Islands`, `published_rock`, `lend` |
| What a copy shows as known is only likely: nobody found anything there. The land's own known places are known | `tools/ore-types/pack_for_game.py` `AllLand.levels` |

So the maps of Greenland and Antarctica are **plausible, not mapped**, wherever no rock shows, and so are those of 468 islands. For 312 of them the main rock is known and only its ores are copied; for the others the rock is a guess too.
`pack_for_game.py` writes the levels of all land anew.

## Maps that are left out

Four maps that Macrostrat hands out as CC BY 4.0 are closed or non-commercial by their makers' own words, so nothing here may read them (EA-0437, decision 0132):

| Macrostrat | Map |
|---|---|
| 190 | Africa 1:10M, CGMW and BRGM 2016 |
| 1087 | South America 1:5M, CGMW with the surveys of Colombia and Brazil |
| 41 | South Africa 1:1M, Council for Geoscience |
| 125 | Colombia 2015, Servicio Geologico Colombiano |

| Rule | Method |
|---|---|
| The list, with each maker's words, is in one place | `tools/ground/maps_left_out.py` `LEFT_OUT` |
| Whoever reads Macrostrat's tiles drops them | `read_national_maps.py` `units_in_tile`, `tools/ground/macrostrat_units.py` `convert` |
| Whoever reads what was made of the tiles stops with an error if one of them is in it | `layers.py` `national_units`, `read_open_rock.py`, `tools/ground/macrostrat_units.py` `read` |
| The public rock set `global-rock-30s-1.egts` still has 41 and 125 in it, so the ore maps read a set of their own, in which GLiM alone tells of that ground, and draw the atlas's two layers of it again | `read_open_rock.py` |

Open maps take their place where we found one: Argentina's own at 1:2,500,000 (SEGEMAR, CC BY 4.0), read by `read_argentina.py`. A national map from elsewhere than Macrostrat gets a reader like it.
In Africa, and in the rest of South America but for Brazil and Venezuela, the maps rest on the world maps alone: GLiM's rock, Chorlton's ages, Hasterok's provinces. To leave out another map, add
its number to the list and bake everything again, under new file names. That rock set is baked in four minutes (from the root of the repository; `earth-raw` is the folder of source data):

```
python -I tools\ground\macrostrat_units.py <earth-raw>\macrostrat\carto-z7 <work>\macrostrat-units
python -I tools\ground\bake_rock_30s.py "<earth-raw>\glim-full\LiMW_GIS 2015.gdb" <work>\rock-30s-open.egts --macro <work>\macrostrat-units --sources <earth-raw>\macrostrat\sources.json --workers 6
```

## Rules of the ores, in order

The numbers of a rule stand at the top of its file with their reason.

| Rule | Method |
|---|---|
| **What is known.** Answers of different models within 75 km, or half the sum of their radii, mean one place. A written source takes the place of one model's word | `read_known_places.py` `bring_together`, `with_confirmed` |
| Two models or a written source make a place known; what one model is sure or fairly sure of counts half; what it doubts, nothing | `known_places.py` `trust` |
| An ore found in the same rock as another borrows its places at half weight | `ore_levels.py` `places_of` |
| A named district is mostly barren: it marks 12, 25 or 50 km by its size, never more than was named, and always at least one cell | `known_places.py` `known_radius`, `land_cells.py` `circles` |
| **Possible rock.** Families and eras that hold the ore, with the reason for each | `ores.py` `ORES`, `holds` |
| Nickel of tropical soil is not where the last ice lay; diamonds only in crust unbroken for 1,000 million years; loose ground holds river ores only within 60 km of rock that does | `ore_levels.py` `fitting_rock` |
| Beds of sandstone, shale and limestone by turns ("mixed") hold what both sandstone and limestone hold. Copper beds of the Proterozoic have been baked a little since, so what the world map calls metamorphic of that age holds them too | `ores.py` `ORES`, `BAKED_SINCE` |
| **Sand on old crust.** Where the age map gives Precambrian bedrock and the world rock map shows sand, the sand is a thin cover: the old crust counts beside it | `read_rock_kinds.py` `add_old_crust_below_sand` |
| Copper of volcanic belts only inside the arcs its survey outlined; ores in bodies too small for any map also within 30 km of mapped ones | `ore_levels.py` `possible_ground` |
| Round a known place the ground can hold the ore, whatever a map says: as wide as named, at most 60 km | `ore_levels.py` `of` |
| **Lift.** Rock is worth what it has shown nearby, against its area there and how well known the region is; far from every place, what it has shown worldwide | `lift.py` `of` |
| One place is no pattern: it makes nothing near it richer than its rock is worth far from every place. Two close together do, and the less the farther they are | `lift.py` `one_place_is_no_pattern` |
| **Likely ground.** What counts as named: round a place its rock within 16 km and the better half of it farther out; in an area wider than 60 km only its best rock; the better rock of a published belt | `ore_levels.py` `named_ground` |
| Named ground counts double, and still has to win its place under the three limits below | `ore_levels.py` `likely_from` |
| No region is all hotspot: at most 35 % of it, 60 % for ores that lie in beds | `likely_ground.py` `no_region_is_all_hotspot` |
| A rare ore gets little: by its number of places, at most 40 times its known ground, and never more than 10 % of the land | `ore_levels.py` `land_share` |
| Little-searched land gets its fair share, judged by its rock alone | `likely_ground.py` `fair_to_little_searched` |
| **What the region speaks against.** Only for tin, last: ground that is among the world's best by its rock is taken away where the wide region, some 500 km round it, has shown too little: fewer places of the ore than its rocks promise by their worldwide worth and by how well it is searched. So old granite is tin ground in Bohemia and hardly in Patagonia. Nobody gets the ground instead. A region keeps silent where few have searched, and where it plainly has the ore | `lift.py` `what_the_region_shows`, `likely_ground.py` `doubted` |
| Potash falls out last, so most salt beds hold none: its rock alone makes nothing likely, only places near each other do | `ores.py` `ONLY_A_PATTERN` |
| Six ores whose rock foretells nothing (`NOT_FORETOLD`) are likely only where they were named, without the three limits; there the ground swells and thins, or it would be a plain disc | `ore_levels.py` `likely_where_named`, `likely_ground.py` `uneven` |
| **Guessed belts.** Where no open map draws a belt that geology speaks for, a short table names it with its reason. It is laid over the finished forecast as likely ground, never known, only where its rock can hold the ore; its outline swells and thins | `guessed_belts.py`, `guessed-belts.json`; `ore_levels.py` `guessed_ground` |
| **Map seams.** Where source maps meet, the lift passes from one to the other: over 40 km at sheet edges, over 120 km at borders | `map_seams.py` `blended` |
| Where a source map ends ground in a straight line or at a border, the limit is drawn wavy | `map_seams.py` `wavy_where_straight` |
| A patch of 3,000 km2 or more shaped like a map, with no known place in it, is dropped | `map_seams.py` `fenced_by_maps` |
| **Recorded deposits** make their own cell known, after the checks have used them | `recorded_deposits.py` `drawn_in` |
| A list names a metal, not our ore: its type or list decides, else the ore of that metal whose ground fits best there, then the nearest named place | `recorded_deposits.py` `ore_of` |

## Which ground is guessed

Three sorts of ground on these maps are a guess and not a finding. The levels do not tell them from other likely ground, so they are listed here:

| Guessed ground | Why there | Where to read it |
|---|---|---|
| Greenland and Antarctica below the ice, and other land nobody has mapped | A copy of mapped land with the same kind of crust | "The land", above |
| 468 small islands | A copy of islands of the same kind | "The land", above |
| Seven belts: obsidian in Tibesti, Afar and Yemen; garnet in Ouaddai and Darfur and east of Yaounde; copper beds on the south-west rim of the Taoudeni basin; phosphate in the coast basin of the Western Sahara | Each belt's own reason and a source stand beside it | `guessed-belts.json` |

To add a belt, give it a line, a width, a reason that would stand if no older map had ever been drawn, and a written source for the ore there. Two guesses without a source, which two models could not vouch for either, were taken out again (CHECKS.md). A map that `maps_left_out.py` lists may not be the reason, the shape or the test.

## Rules of coal

Coal lies in wide beds that surveys have outlined, so its ground comes from outlines first and rock second. Only fields that two models named count.

| Rule | Method |
|---|---|
| **Outlines.** A single field and a wide basin are told apart: Soviet basins are fields only with counted reserves; gaps between mining parcels close | `coal_surveys.py` `fields_and_basins` |
| **Possible:** beds younger than land plants, by age and by what the national map says (coal named, laid down on land or in lakes, or neither) | `coal_beds.py` `possible` |
| and every outlined or known ground | `coal_levels.py` `levels` |
| **Known:** surveyed ground round a named field, 60 to 100 km; a field no survey drew is a circle | `coal_levels.py` `known_coal` |
| **Likely:** the outlined ground richest in named fields; beds outside every outline only in countries whose coal no map covers whole | `coal_levels.py` `likely_coal` |
| and the beds within 60 km of a named field, in any country: a field goes on below younger rock | `coal_levels.py` `levels` |
| How much coal each kind of bed has shown, nearby and worldwide | `coal_beds.py` `rate` |

Straight limits are drawn wavy and patches shaped like a map dropped, as for the ores; nothing is blended, since the outlines are one map.

## Checks

| File | Question |
|---|---|
| `checks/check_maps.py` | 1 to 10: great deposits there? deposits nobody named found? every country right? little-searched land fair? no country flooded? rare enough? steady? no straight edges, no blobs? |
| `checks/check_borders.py` | 13: do countries show? |
| `checks/check_hidden_places.py` | 14: does the rock foretell the ore at all? |
| `checks/check_named_only.py` | Which ores should be likely only where named? |
| `checks/check_far_mines.py` | The last test: mines the maps were never told of |
| `checks/yardstick.py` | What they measure with |

## Run it, from the repository's root

```
set PY=.venv\Scripts\python.exe
%PY% tools\ore-maps\read_national_maps.py     once, some minutes
%PY% tools\ore-maps\read_earth_land.py        once, some seconds; reads terrain.bin, islands.bin and the rock set of ModData\earth
%PY% tools\ore-maps\read_rock_kinds.py        after both, half a minute
%PY% tools\ore-maps\read_published_maps.py    after the land changed, half a minute
%PY% tools\ore-maps\borrowed_land.py          after the land changed, two minutes
%PY% tools\ore-maps\bare_islands.py           after it, and only then, some seconds
%PY% tools\ore-maps\pack_unmapped_rock.py     after both, some seconds
%PY% tools\ore-maps\read_known_places.py      after the answers or confirmed-places.json changed
%PY% tools\ore-maps\build.py                  all maps, three at a time, about a quarter of an hour; with names only those, into the last build
%PY% tools\ore-maps\draw.py [--regions]
%PY% tools\ore-maps\checks\check_maps.py      and the others
%PY% tools\ore-maps\test_ore_maps.py          seconds; one check reads the Soviet coal survey
```

Output goes to `work/ore-maps/`, which is not in Git. The source files are in `data/earth-raw` and `data/earth-research`, the world maps in the atlas.
