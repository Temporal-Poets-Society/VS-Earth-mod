# Ore checks

Measures whether ore lies where it should. It changes nothing in the game: each check reads a map, a catalogue or a generated
world and prints numbers with a pass or a fail. The plan behind it is `overview/proposals/2026-12-13-realistic-ores-analysis-and-plan.md`
in the suite's hub (section 3.3); a pass mark is changed there first.

Whoever writes an ore rule does not write or change its check, and a rule is never tuned on the test countries below.

## The checks

One check, one file. Each has a test that puts the old fault back and must see it fail.

| Check | Asks | File | Needs |
|---|---|---|---|
| Deposit score | Does a richness map put the known deposits of a type on its richest land? | `deposit_score.py` | a map |
| Rich land | Is a type's rich land a small part of the world, with its great districts inside? | `rich_land.py` | a map |
| Searched and unsearched | Is a country richer only because it was searched? | `survey_fairness.py` | a map, the geology alone |
| Basin spread | Is a basin's ore kept to the basin? | `basin_spread.py` | a map |
| Replay of vanilla's loop | Is the asked number of tries really made, at every scale and world height? | `attempts_replay.py` | the game's files |
| Every body is placed | Does each known deposit give the blocks its tonnage asks for? | `BodiesPlaced/` | nothing |
| Count in a generated world | Blocks, depth, seam shape, pick against count, time per chunk, the forty places | to build | a game server |

`land_grid.py` is the 0.1 degree grid the map checks share; `game_json.py` reads the game's loose JSON.

## Deposit score

What it reads: a map of richness (an atlas layer or an array of 1800 x 3600 cells of 0.1 degree), the known deposits in
`assets/earth/config/ore-deposits-v1/`, the deposit types in `deposit-types.json`, and country outlines (Natural Earth, in
`rawdata/ore/coal-evaporites`).

| Rule | Method |
|---|---|
| A deposit belongs to a type by its source, metal and type words | `deposits_of_type` |
| Countries are split once into a half to work on and a half to test on, by a fixed hash of their code | `is_test_country` |
| A deposit's rank is the share of land poorer than its own cell; cells of equal richness share their rank | `land_rank` |
| A country counts as at most 20 deposits, so the United States does not decide a type alone | `country_weights` |
| The score is the mean rank; 0.5 is what a map without knowledge gets | `score` |
| How sure the score is comes from drawing the countries again, not the deposits | `score_range` |
| Pass marks | `verdict` |

Pass marks, set on 13 December 2026 before any recipe was refined: a score above 0.65 in the test countries, at least 0.1
above the host-rock map, and in every well-known region (United States with Canada, Europe without Russia, Australia) that has ten deposits or
more, the richest tenth of that region's land holds at least a fifth of them. With fewer than five test countries a type is
"too few to judge", which is not a pass. Chromite is such a type today: its 869 deposits lie in 8 countries, 2 of them test
countries, so more countries are needed before it can be judged.

What it cannot say: it compares places, not amounts, and only where people have found deposits. A deposit type with no sourced
list (iron, tin and gold are typed from the literature) gets a score, marked as resting on typed data.

## Rich land

| Rule | Method |
|---|---|
| Land is rich where the map is at least twice the land's mean | `rich_land` |
| The great districts are the ten largest known deposits at least 300 km apart, taken from the catalogue so that nobody picks them | `great_districts` |
| A district is inside when rich land lies within 25 km | `is_near` |

Pass: rich land is at most a fifth of all land, and every district is inside.

## Searched and unsearched

| Rule | Method |
|---|---|
| Land is sorted by its geology value into twenty equal parts | `kind_of_ground` |
| Each cell's richness is divided by the mean of all land of its kind: 1 means only geology counts | `against_like_ground` |
| Searched land, where any of nine metals has a record near, is compared with the rest | `searched_over_unsearched` |
| Each continent is compared with the world, Russia apart | `by_region` |
| Strips 1 degree wide on both sides of a border are compared where one side was searched much more | `border_strips`, `across_borders` |

Pass: searched land, every continent and the middle border are within 10 % of 1. Finds may move ore about inside searched land
without failing. It needs the geology alone beside the finished map, so it is worth only as much as that geology map is.

## Basin spread

| Rule | Method |
|---|---|
| Mapped areas that touch are one basin | `basins_of` |
| Ground is raised where the map is at least twice the land's mean | `measure` |
| Raised ground belongs to the nearest basin within 200 km | `nearest_basin` |

Pass, per basin of coal, salt and potash: raised ground is at most 1.25 times the basin, and at least half the basin is raised (else an
even map would pass). Basins under 2,500 km2 are too small for the grid: counted, not judged. A coalfield missing from the
catalogue and near a mapped one counts as that one's spread, so a failure is looked at before it is believed.

## Replay of vanilla's loop

| Rule | Method |
|---|---|
| Vanilla makes the whole tries, then one more when a draw from 0 to 99 is below 100 times the rest | `tries_made` |
| The ore map is drawn as vanilla draws it, with spots more often where the land is richer | `ore_map` |
| Vanilla's deposits are asked what a standard vanilla world gives, Earth's the number in their file | `made_over_asked` |
| Every deposit is replayed at 1:100, 1:25 and 1:10, in land of a quarter, one and four times the mean rate | `replay` |

Pass: within 15 % everywhere. `--vanilla-height` leaves out Earth's deposit depth rules 1 and shows the old fault of tall worlds.

## Every body is placed

| Rule | Method |
|---|---|
| The blocks asked for come from tonnage, density and the stated depth, without Earth's planner | `ExpectedBlocks.Of` |
| The planner lays the body in rock that holds every ore, and the blocks are counted | `Lay` |
| A count may stray by 20 %, or by three times the square root of what is asked, which is chance; a body asked for fewer than 7 blocks may come out empty by chance | `Judge` |
| A body ends at most 1.25 times, and one block, below its stated base | the comparison of `Deepest` with the base |

Pass, at each of 1:100, 1:25 and 1:10: no body asked for 7 blocks or more is empty, 95 % are right, and none ends far too deep.
Bodies smaller than a block are counted, not judged. `--rules 5` puts the old fault back (EA-0286) and shows the 40 empty
bodies; `--list <file>` writes every body. The rock holds every ore, so this does not say whether the right host rock is there:
that is for the count in a world.

## Run them, from the repository's root

```
set PY=.venv\Scripts\python.exe
%PY% tools\ore-checks\deposit_score.py --host            today's host-rock maps; or --maps maps.npz, an array per type id
%PY% tools\ore-checks\rich_land.py                       the same; or --maps maps.npz
%PY% tools\ore-checks\survey_fairness.py                 the old ore maps; --richness and --geology name other atlas layers
%PY% tools\ore-checks\basin_spread.py                    the old ore maps; --richness names other atlas layers
%PY% tools\ore-checks\attempts_replay.py                 --game <folder> for another game version
dotnet run -c Release --project tools\ore-checks\BodiesPlaced -- .
%PY% tools\ore-checks\test_deposit_score.py              and the other test_*.py: no data needed
```
