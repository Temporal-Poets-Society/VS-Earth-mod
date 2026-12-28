# Species

How much any place suits each plant, tree and animal, and what limits it there: one answer for `/earth where` and for other
mods (World Map's range maps, hub item WM-0083). It also keeps the list of all those species in groups. It decides nothing itself: it asks
the rules that place the plants, trees and animals.

## What the player sees

- `/earth where` names the plants and trees of this world that can live at the spot, the best suited first. One that is rarer
  there has its share and the reason: "Olive 40% (winter too cold)".
- Nothing in the land changes by it, and no world saves anything of it.

## How, step by step

1. **Ask** (`EarthMapSystem.Species`): null until the world runs and where Earth is off. The first one to ask has
   `EarthSpecies.Read` gather the list, the ranges and the catalogues this world places by; nothing is read at the world's start.
2. **The list** (`SpeciesList`): every species with a range map once, with its names, family and group. A species that two
   catalogues have, or a tree with several shapes, is one entry with several keys of the range file: the oak and the plant pack's oak are one, among the trees.
3. **Which rules hold** (the constructor of `SpeciesAnswers`): a species of the game or of a mod in this world has the rules that place it.
   One that only other mods bring answers by its range alone (`SpeciesAnswers.Absent`), so that its map can be seen without them.
   `SpeciesAnswers.InWorld` tells the two apart and `SpeciesAnswers.ModsOf` names the mods (`SpeciesOwners`, from the mods' own lists).
4. **Not used here** (`SpeciesAnswers.Used`): where the world keeps the game's own plants, trees or animals, or that mechanic is
   off, the share is NaN. Nothing is known then; it isn't zero.
5. **Read each place once** (`SpeciesAnswers.PlaceAt`), only what the species asked about want, by the readings world
   generation uses: `PlantSites.OfPatch` (the middle of its 8 by 8 blocks), `PlantSites.OfBlock` (fruit trees), `TreeSites.At`, `AnimalPlaces.At`.
6. **Ask each rule** (`SpeciesAnswers.Ask`): `PlantRange.Suits`, `RegionalTreeCatalog.Country`, `IAnimalRange.Country`. Each gives the
   share and the `RangeLimit` that takes the most. Of several rules the one that gives most counts. Outside a species' part of the world that is
   the answer, whatever the climate. `RangeLimits.Words` has the limits in words.

The share is the part of world generation's tries that the range lets through. What else decides at a block isn't in it: water's
edge, soil, the stand of trees, an animal's habitat, territory and number. The caller leaves out water; a height is the block the plant or
animal stands in, one above the ground.

## Why

A map that worked out ranges with its own copy of the rules would differ from the land sooner or later. So the readings of a place were
taken out of the game adapters (`EarthPlants`, `EarthTrees`, `SpawnRangeGuards`) into classes that both use.

It may be asked by many players at once, so it has no lock and keeps nothing between questions. A species whose range the world
doesn't use is unpacked into lent room (`RangeWorkspace`) and forgotten; all ranges kept would take 93 MB.

Cost (19 December 2026, this PC): all species at one place 0.1 s and 0.7 MB of garbage; one species on 1,024 places 1 to 5 ms and 1 MB.
On a live server the first question, which reads the lists, held the thread for 20 to 40 ms and keeps 2 MB; `/earth where`'s part takes 5 ms
the first time and 1 ms after.

## Data and sources

- `assets/earth/config/species.json`: the list, made by `tools/species/build.py` from `tools/species/taxonomy.json` (by hand: families,
  groups, everyday names) and the catalogues' scientific names. It names no mod: `tools/animals.json` and the catalogues say which animal or plant of which mod a species is.
- Families: flowering plants after APG IV, ferns after PPG I, mammals as in PHYLACINE 1.2 and reptiles as in GARD 1.7 (both CC0); birds
  and amphibians by hand. These are facts sorted by hand; nothing was copied.

A new species with a range: give its genus a family and its family a group in `taxonomy.json`, then `python -I tools/species/build.py`. It stops at a
species without exactly one group.

## Rules numbers

None: it reads and changes nothing.

## Tests

- `tests/RangesTests` (`SpeciesChecks.cs`): every range is in exactly one group, and the check fails when one has none; at 2,400
  places of the world every species' share is the one world generation works out, bit for bit, also from eight threads at once;
  "not used here"; a species of a mod that isn't installed.
- `tests/ReflectionContractTests`: the members World Map reads.

## Limits

- `/earth where` asks on the server's main thread, every plant and tree of the world at one place. A map should ask elsewhere.
- The families of plants, trees, birds and amphibians were sorted by hand and not checked against a data set.
- 41 species, most of them rare frogs and lizards, have no everyday name and go by their scientific one.
- On an island the map of ranges doesn't hold, a species goes by its catalogue's list; one that no mod here brings isn't there. A
  water plant that the game's own patch sets beside water looks for its country further there than this answer does.
- A tree's yearly mean and rain are read at the block; the planter has them from the game's climate map, in the same whole steps but
  blended between its points. At the very edge of a tree's limits the two can differ.
