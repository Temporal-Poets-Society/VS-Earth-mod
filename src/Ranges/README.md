# Ranges

Where every plant, tree and land animal lives: its part of the world and the climate it bears, each from 0 to 1, multiplied.
`Core/SpeciesRanges.cs` reads the map of all of them, `Core/LivingPlace.cs` is what it reads at one place and
`Core/SpeciesRange.cs` answers for one species, with what limits it (`Core/RangeLimit.cs`). `RangeFile.cs` is the only game adapter. Decision 0124 set the layers;
`tools/ranges` works them out.

## What the player sees

- A plant, tree or animal lives in its natural regions (the taiga, the Cape's fynbos, the Mediterranean woods) instead of in
  countries. No species ends along a ruler-straight border any more.
- Inside them it lives where the climate suits it: the coldest month, the warmest month, rain against drying, summer rain.
  The olive keeps to the Mediterranean's mild winters and leaves the Sahara; edelweiss keeps to the mountains' meadows.
- Rainforest trees stand on the rainy coasts, mountain trees on the mountains: a species' climate is that of the places it was
  really found in.
- A species gets rarer towards the edge of its range and then stops; it doesn't end at a line.
- Elephants, rhinos, buffalo and wild cattle, which drink every day, stay within a day's walk (35 km) of a river, a lake or a wetland.
- Height counts through the cold it brings. Rivers and lakes count for plants and trees: the reeds and willows of the Nile
  stand in the desert, on the bank.
- `/earth where` lists what lives at a place with each species' share.

## How, step by step

1. **Load** (`RangeFile.Load`, when world generation's rules and the tree catalogue load): reads `ranges.bin` once for both
   (`SpeciesRanges.Shared`). A file that is missing or damaged (its checksum) is reported; plants, trees and animals then go by
  their old lists.
2. **Read a place** (`SpeciesRanges.PlaceAt`): the sea-level climate there, and the four pieces of the map around it. A piece
   is one natural region inside one square of half a degree. The four are weighed by their distance, so a coarse square
   shows no edge in the game. The place holds nothing of any species, so one reading answers for all.
3. **Ask a species** (`SpeciesRange.Suits`): `SpeciesRange.Part`, the weighed values of its four pieces, times
   `SpeciesRange.Climate`. The temperatures are the ground's (sea level less the cold of the height). The worst of the
   four numbers counts: inside the limits 1, one soft step outside 0. Whoever wants to know is told which of them, or the
   part of the world, takes the most (`RangeLimit`). A range is unpacked when first asked and kept; one asked once in a while
   goes into lent room instead (`SpeciesRange.Passing`, `RangeWorkspace`).
4. **Give way** (inside `SpeciesRange.Climate`): how far the limits open on this spot, from the species' one degree map. It is
   the room a country needs so that a species known from it keeps a place there.
5. **Rain and animals** (`LivingPlace.Tropical`): too much rain keeps an animal out in the tropics alone, where it stands for closed rain forest. It counts
   nothing where the coldest month at sea level is below 8 °C and in full from 14 °C. Animals of dry country (the wettest they live in still dries up more than it gets) mind it everywhere.
6. **Water** (`watered`, from the caller): on a river's bank the dry ends of the two rain numbers don't count.
7. **An unknown place** (`LivingPlace.Known` is false on islands smaller than the map's squares): the caller's own list says
   whether the species is there; the climate still counts.

Who asks: `src/Plants` for wild crops, berries, flowers and the packs' plants, `src/Placement` for fruit trees, `src/Trees`
for the weight of a native tree, `src/Fauna` and `src/Spawn` for the game's and the packs' land animals, and `src/Species` for
`/earth where` and the maps of other mods.

## Why

A country is the wrong shape for a range: Algeria is a strip of olive land and a desert. Natural regions follow the ground.
A list of countries still says which regions: a region is a species' own when enough of it lies in the listed countries.
A real map of the species, where an open one exists, replaces the list, and no climate limit shuts out what that map shows.
Inside the list, finds (GBIF) say where the species is and in what climate. A country's commonest climate is not the
climate of everything in it: the first ranges put the Costa Rican oak in Honduras' lowland and left its summits empty.

An animal's rainy limit is the edge of what was measured, not of what it bears: the wettest 2 % of its land is cut off, and with it went the wolf, the red fox and the
roe deer of the Highlands, western Norway and the other rainy coasts (EA-0408). In the tropics the same number keeps savanna animals out of the rain forest, so there it stays.

The layers are numbers from 0 to 1 and not yes or no, because neither the lists nor the climate are exact to a kilometre, and
because a hard limit is seen in the game as a line. They are multiplied so that each can be checked and corrected alone.

The climate is the game's own at the block. The limits were measured on the same numbers, so a limit means the same in both.

What grows there (forest, open land, soil, water's edge) isn't in the map: it is finer than any map of species, and the game
knows it at the block. How many animals there are is the territories' work (`src/Fauna`, decision 0123).

## Data and sources

- `assets/earth/config/ranges.bin`: all ranges, made by `tools/ranges/pack.py`; its header comment describes the format.
- `tools/ranges/bake.py`: how each species' two layers are made from the catalogues; `tools/ranges/model.py` the method.
- `tools/ranges/known.json`: what a list of countries can't say, by hand with its reason; its note explains each section.
- `tools/ranges/kew.py`: fetches the lands each plant is native to and was brought to (`kew.json`), for entries of several species and for borders.
- `tools/ranges/lone.py`: names a land of our own trees that lies 1,500 km or more from all their others, a mistake of the list or something to look at; `bake.py --trees` asks it first. Known mistakes of Kew's list stand in
  `exclusions` of `tools/tree-taxa.json`, for the game's trees and ours.
- `tools/ranges/finds.py`: fetches the finds; `held.py`: how many of them the ranges hold, the sample for the test, and with `lists`
  every list that leaves out a land full of its finds without a reason in `known.json`;
  `tree_limits.py`: the trees' yearly limits, measured over their own ranges.
- `tools/ranges/prepare.py`: the source maps on the bake's grid, among them water within a day's walk (`water`).
- `tools/animals.json`: which animal of the game and of each mod is which species. An animal's map is its species' (`animal/panthera-leo`),
  one for whoever brings it; what differs between mods is this list, not the maps. Plants and trees are still keyed by their catalogues' entries.
- `tools/fauna-packs.json`: the species outside the mammal inventory (reptiles, frogs, birds, and what single mods add), whose home is, in this order, a place set by hand or a part of an
  older species' map (`known.json`, `places` and `splits`), boxes by hand, the lands people kept it in, a real map (GARD, or PHYLACINE's squares), or their own finds; its note explains each field:
  `also`, `without`, `notIn` and `notRegions` correct a map or the finds where a later source is better.
  `tools/ranges/homes.py` writes the countries of each home into it, `tools/build-fauna-packs.py` puts it into the catalogue.
- `assets/earth/config/tree-maps.json`: which of these maps each tree of our own tree mod uses (SU-0019), by species and never by a mod, and which
  species each is drawn for as well. Nothing in Earth reads it: the tree mod's own rules ask for the maps by name.
  They are made apart from the catalogues' entries, in this order: `own_trees.py` (the tree list of the suite), `bake.py --trees` (every species
  of the list by itself, then the placed trees joined of them; only what a change of the list, the lands or the corrections touches), `gaps.py --write` and the bake again until no forest is left without a tree, `share.py` (trees whose maps are
  about the same use one, Earth's own included), `gaps.py --maps`, then `pack.py` with both bakes and `tools/species/build.py check`.
  `tree-islands.json` names by hand the tree that stands in on an island whose own trees are not ours.
- `assets/earth/config/bush-maps.json`: the same for that mod's bushes (TR-0030), which its rules ask for: `own-bushes.json` (by hand), `bake.py --bushes`, `share.py --bushes`, then `add.py`, which puts new maps into `ranges.bin` without
  touching the others; after `pack.py` too.
- `tools/RangeGrid`: the game's climate on a 0.1° grid, for the bake. Run it again after a change of the climate data.
- RESOLVE Ecoregions 2017 (natural regions), Caudullo and others' maps of European trees, EIVE 1.0 (European plants' warmth):
  all CC BY 4.0; GBIF (finds, records under CC0 and CC BY only); WCVP (native and introduced lands); GARD 1.7 (range maps of reptiles, CC0); HydroRIVERS 1.0 (rivers within reach). `assets/earth/config/ranges-attribution.txt` names them in full.

A tree kind (`kinds` in `tools/tree-taxa.json`, see `src/Trees`) gets its entry by `kinds.py`, run before `bake.py` and again after `tree_limits.py`.
To add a species: give it its entry in its own catalogue, run `kew.py`, `finds.py`, `prepare.py`, `bake.py` (they make only what is missing), for a tree
`tree_limits.py`, then `held.py lists`, `pack.py`, `held.py` and `tests/RangesTests`. The test fails for a species without a range, and for one that can use less than a tenth of its own part
of the world: its limits or its list are then wrong.

To support another mod's animal of a species that has its map: its line in `tools/animals.json`, its mod under `providers` in
`tools/fauna-packs.json`, then `build-fauna-packs.py`; nothing is baked. For a species without a map or a raster, also: its entry under `species` in `tools/fauna-packs.json`, `finds.py`, `prepare.py ... later`, `homes.py`,
`build-fauna-packs.py`, then `bake.py`, `pack.py`, its place among the groups (`src/Species`) and the tests. Names that came after the first bake keep their finds in a file of
their own (`more`): how well a land was searched is measured by the first ones, or every species would move with each new pack.

## Rules numbers

None. As with the lists before, running worlds take the newest ranges in new land (decision 0002).

## Tests

- `tests/RangesTests`: the file refuses damage, every species of the catalogues has its range, named places hold or lack named
  species (`places.txt`), no species loses most of its finds, its wettest or its highest (`finds.txt`, the reasons in
  `losses.txt`), and every species can use a tenth of its part of the world (the limits its catalogue keeps included) or has a
  written excuse. For the trees of our own tree mod: the lists agree, named places hold or lack named trees (`tree-places.txt`),
  and every sampled place of the world's forest and savanna (`forest.txt`) has one.
- `tests/PatchVanillaTests`, `tests/RegionalFaunaTests`: animals with a range inside the territories.

## Limits

- A home from finds alone has no border but the finds': GBIF keeps old names, so a species split off another needs `within` or
  `lands` in `fauna-packs.json`. Homes by hand are boxes, softened at the edge; the weak ones say so in `known.json`.
- Finds are thin in Siberia, the Congo and central Asia, so a species may be rarer there than it should. About 25 entries have
  fewer than eight finds and go by their list, their map or a home set by hand.
- The map's pieces are half a degree. The homes of 16 species are smaller and are regions of their own; a few species of
  tiny islands have none and keep their list.
- The climate is the game's, at its own coarseness: a cool gorge in a hot plain isn't seen.
- Trees keep yearly limits beside the range, because those also set the mix and size of the wood.