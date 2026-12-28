# Real ores

Ore where the Earth has it: rich known places, and rarer spots in the right rock elsewhere. It is a choice of the world,
"real distribution", and needs regional rock. Worlds with another choice keep the ores of `src/Ores`.
`Core/` holds the rules, free of the game; the files beside it bind them to the game. 65 kinds of deposit give 47 ores.

## What the player sees

- Known places, such as Kiruna, Cornwall or the Ruhr, hold more ore than a group of players will ever dig.
- Elsewhere ore is rarer than in vanilla, so there is a reason to travel.
- Each kind of deposit has its own form: a cloud of specks, a rich lens, a wide thin bed, steep veins, seams above each other.
- The prospecting pick shows one line for each kind of deposit, worked out by the same rules as the ground. On soil,
  sand or clay it reads the rock below.
- Vanilla's loose surface copper and tin stay as they are. There are no new signs on the surface.

## The rules

1. **One file for each kind of deposit** (`RealOreKind`, `assets/earth/config/ore-types`): what it is, which map it follows,
   its blocks, the rock it may replace, its shape and depth, its sources. `resource` is what it gives; kinds that give the
   same share its spots.
2. **Where** (`RealOreLevels`). The kind's map has four levels of ground: cannot, possible rock, likely ground, known ground.
   Salt has two maps. Flat beds follow the map of salt; domes follow the same map only in the basins where salt really rose in domes, 1.6 % of
   the land, and only 106 of the known salt places are domes (`tools/ore-types/salt_domes.py`).
   All of Earth's land is on the maps, also Greenland, Antarctica and the small islands; the sea holds no scattered ore. Known places do not ask the maps, only the rock.
   The maps and the kinds' rock lists are made apart, so some likely ground has no rock for its ore, and the pick reads nothing there. `RockUnderLevels` in the tests measures it. What is left, a third or less for borax, lapis, sapphire and
   obsidian, is right for the rock: borax lies in dry lakes between volcanoes, lapis in marble beside granite, both smaller than a cell of the map, and coal does not lie in granite.
   **Where nobody has mapped the rock, the levels are plausible, not mapped.** That is 29 % of the land's cells, nearly all under the ice of Greenland and
   Antarctica. Each piece of it, about 300 km wide, copies mapped land elsewhere with the same kind of crust, with its rock and its levels; known ground comes
   over as likely (`tools/ore-maps/borrowed_land.py`). 468 islands such as Kerguelen, Tahiti and Socotra, copy other islands (`bare_islands.py`), of their own rock where it is published (`island-rocks.json`). On coral islands phosphate and gypsum are likely.
3. **Scattered spots: how often** (`ScatteredSpots.CornerValue`). Rich and poor corners lie by chance every 256 blocks, as
   in vanilla's ore maps, and smooth between them. Each level of ground has its own chance, as a part of vanilla's.
   A corner at sea takes the ground of the nearest land less than 256 blocks to each side of it (`ScatteredSpots.LandOf`, EA-0419), or small islands in a world of 1:100 would have
   hardly any ore and coasts less than the land behind them. The sea itself still gets none: a body begins on land only.
   In Greenland and Antarctica (`RealOreLevels.IsIceLand`) the spots are `iceLands` times as common, because the author wants them rich; each spot holds as much as elsewhere.
4. **Scattered spots: how much** (`ScatteredSpots.BegunIn`). A spot holds what vanilla's spot of that ore holds. For ores that
   Earth adds, "vanilla" means Earth's deposits of today. A body whose chance depth is not its rock is left out, so rare
   rock gives little ore.
5. **Known places are certain** (`KnownFields.RightSpots`). Every named place of the list has its ore, whatever the chances say. It
   lies at the place's middle, or at the nearest ground within the place that has the right rock. A small place at sea, or with none of its
   rock, looks for it up to 16 km away. Volcanoes that were active in the game's time are sulfur places too, because their vents lay
   down sulfur: small ones, unless a named sulfur place is there already. Kinds of one ore that
   follow the same map share a place's amount by the rock each finds there. A kind with `named` words takes the places
   named so: red marble where the marble is called red. A name with none of the words of any kind says nothing, so such a place can hold them
   all, by the rock each finds: "Harsin marble, cream" can be white, red and green.
6. **Known places: how much** (`RealOreSettings.KnownAmount`). An amount in ore blocks for small, middle and world-class places, the
   same at every world scale.
   One place may hold half of it or half as much again, because bodies come whole and no two are alike; on average the amount is right.
7. **Known places: form** (`KnownFields.BodiesOf`, `KnownFields.Away`). As many bodies as make up the amount, spread evenly round the middle.
8. **Which coal** (`CoalOfBasin`). A basin holds the kind of coal of its nearest known coalfield.
9. **How deep** (`DepthInRightRock`). The depth of a body is counted from the ground above each of its columns, as the layers of
   rock are, and under an ice sheet from the rock below the ice (`RealOreGround.IceOn`). It looks down the real rock at its middle. Of the depths within its `top` range where nearly as much of it
   as can be lies in its own rock, it takes the one nearest to a depth drawn by chance. Only blocks of the right rock turn into ore.
   In a lake, a river or the sea the ground is the bed, so ore lies in the rock below the bed and never in the water, and a deeper lake has its ore deeper. No scattered body
   begins under water: what lies there belongs to a known place or is the edge of a body that began on the shore. The rock there is that of the strata, which hang from a
   lake's level in worlds with grid lake rules 1 (decision 0126).
10. **What shape** (`BodyShape`). An oval in all three directions: `long`, `broad` and `tall` in blocks, `lean` how far it moves
    sideways for each block down, `filled` the share of its blocks that are ore. The other blocks stay rock, or are the
    block named in `rest`. `worn` is the share of the body's top that has worn away.
11. **No body is a true oval** (`BodyShape`). Its edge goes in and out by up to `uneven` of its size, and beds and veins wave to
    their thin side by up to `bend` of their length, in about `waves` waves. A thin bed stays at least one block thick.
12. **Which way it points** (`DirectionOfLand`). The way the land runs, along mountain chains and bands of rock, turned by up to 30
    degrees by chance for each place. The bodies of one place point alike, within 8 degrees. A mine whose direction is on record uses
    that; where the land has no clear direction, chance decides. The side to which it leans is chance too.
13. **The same land has the same ore** (`JumpLine`). The land just past the jump line is the land of the world's other end, so all rules
    count within the ring, and scattered spots and known places go on across the line.
14. **What the pick reads** (`RealOrePlan.Reading`). The ore to expect in the column, by the same rules: how full the map of scattered spots is, and
    the known places whose field it is in, each by the share of the kind's rock in the column's own depths above the rock floor. A column without
    that rock reads nothing. In a known field the reading is full where the column has as much right rock as the place's middle. Under water only
    known places count, because no scattered body begins there.

## Ores that keep rules of their own

Every deposit of the game and of Earth is either taken out (step 3 below) or named here; `tests/RealOresTests` reads this table.

| Kept | Its deposits | Why |
| --- | --- | --- |
| Loose surface copper and tin, quartz veins, olivine | `surfacecopper`, `surfacecassiterite`, `quartz`, `olivine` | Vanilla lays them evenly, so every start has some. The gold and silver in the quartz and the peridot in the olivine are taken out |
| Kyanite, sillimanite, andalusite | `earth-kyanite`, `earth-sillimanite`, `earth-andalusite` | Bricks that stand great heat need them where there is no bauxite, so they stay near every start, as today |
| Saltpeter | `saltpeter` | Vanilla puts it on cave walls, not in rock |
| Flint | `flint` | It lies near the surface in many rocks, and every start needs it |
| Bauxite, kaolin, bog iron, salt flats | `earth-bauxite`, `earth-kaolin`, `earth-bogiron`, `earth-saltflat`, `earth-saltflat-sylvite` | They lie in loose or rotted ground and follow Earth's ground layers already |
| River gold, tin and platinum | `earth-placergold`, `earth-placertin`, `earth-placerplatinum` | They lie in gravel below their source: the next set of rules, along Earth's rivers |
| Cracked rock, tuff, clay, gravel, peat, soil | `crackedrock`, `tuff`, `clay`, `fireclay`, `redclay`, `gravel`, `peat`, `soil` | No ores |
| Iron from the sky | none | It falls where it falls; vanilla's rule stays |
| Nickel of tropical soil | none | The game has no block for it; its map is not used |
| Corundum, uranium, antimony | none | The game has blocks but no deposits, and there is no map of them yet |

## How, step by step

1. **Start** (`EarthRealOres.InitWorld`): read the files and the settings the world saved, and make the `RealOrePlan`. `RealOreWorld` alone reads the world's rules number.
2. **Blocks** (`RealOreBlocks`): find each kind's blocks for every rock it may replace and every grade; a rock without an ore block is named in the log.
3. **Vanilla's deposits** (`VanillaSpot.NotReplaced`, `VanillaOres.TakeOut`): first see that each of the 47 ores has a kind with blocks in this
   game. If one has not, the log names it, nothing is taken out and the world does not start, because that ore would be gone. Then take out the deposits of the 47 ores, named in `ore-vanilla-spots.json`, and leave all others.
   Copper loses a third deposit, Earth's own `chalcopyrite`. It does not count in the amount of copper: vanilla has copper, so a spot is
   measured by vanilla's two copper deposits alone. With it the world would hold more copper than the "part of vanilla's" that the settings name.
4. **Into the ground** (`RealOrePlacer.Place`): after vanilla's deposits and Earth's ground layers, ask the plan which bodies reach into
   the chunk and turn their blocks of right rock into ore. It stops above the rock floor. A body is the same whichever of its chunks
   is made first. Where a known place's ore lies (rule 5) is worked out when it is first needed and then kept: `KnownFields.MayReach` looks only at the
   place's spots near the chunk, and only if one of them has its rock does `KnownFields.PlanOf` look at all of them, up to 240.
5. **The pick** (`RealOreReading`): the game asks one hidden deposit per kind; the answer comes from `RealOrePlan.Reading`.
   That works out all kinds of a column at once, so each thread keeps the column it read last (`RealOreReader`). World Map, which
   wants all kinds of many places, asks once for each (`EarthMapSystem.OresAt`) and gets the same numbers, from any thread (EA-0414).
6. **The command** (`EarthRealOres.Describe`): `/earth ores` names the nearest known places and what the rules expect here.

It reads the rock through `EarthGeology.RegionalRock` and the ground through `ColumnStore`. It changes only rock blocks of
the kinds' own hosts.

## The settings

Every number is in a file, none in the code. Chances and amounts are apart: changing one never changes the other.

| To change | `assets/earth/config/ore-settings.json` |
| --- | --- |
| how often a scattered spot lies on possible, likely and known ground, against vanilla | `chances.ground` |
| how much more often in Greenland and Antarctica than on the same ground elsewhere; a world that saved no such number has 1 | `chances.iceLands` |
| how often one kind of deposit, against the other kinds of its ore | `chances.kinds` |
| how much a scattered spot holds, against vanilla | `amounts.scattered` |
| how many ore blocks a small, middle and world-class known place holds | `amounts.known` |
| how much one kind holds, scattered or at known places | `amounts.kinds` |
| how uneven the edges are, how much beds and veins bend, and in how many waves | `shapes` |
| how much right rock a known place looks for before it takes the nearest ground | `leastRock` |

A server owner writes only the numbers to change, under the same names, in `ModConfig/earth.json`:

    "RealOres": { "chances": { "ground": { "possible": 0.1 } }, "amounts": { "known": { "small": 20000 } } }

No setting gives more than 1,000 scattered bodies begun in a chunk or 2,000 bodies at a known place (`MostBodies`; Earth's own numbers come
to 74 and 88). Beyond that the ground and the pick both stay at the most, and the log names the kinds.

They are read when a world is made and saved with it (`EarthParams.RealOreSettings`), so a world never changes its ore
half way. Shape and depth are in each kind's own file. What the numbers give, measured: `tools/ore-types/README.md`.

## Data and sources

| File | What | Made by |
| --- | --- | --- |
| `ore-types/*.json` | the kinds of deposit, with the sources of their rock, shape and depth | by hand |
| `ore-settings.json` | the settings | by hand |
| `ore-levels-7.bin` | the four levels of ground for 53 maps, and which land is Greenland and Antarctica, 0.1 degrees | `tools/ore-types/pack_for_game.py levels`, from the maps of `tools/ore-maps` |
| `ore-directions-3.bin` | which way the land runs, 0.25 degrees; half of its guesses are within 29 degrees of 228 recorded mines | the same, `directions` |
| `ore-places-2.json` | 17,071 known places, 300 of them volcanoes for sulfur, and 2,123 coalfields, 272 with a direction on record | the same, `places` |
| `ore-vanilla-spots.json` | what a spot of vanilla's holds, and the deposits taken out | the same, `spots` |
| `patches/real-ores-rocks.json` | blocks of an ore in rocks that had none of it, such as magnetite in granite | `tools/make_rock_ore_patches.py real-ores` |

The files are in `assets/earth/config`, except the patch and the `ore-levels`. Only the server reads those, and with them the mod would be
larger than the Mod DB's 40 MB, so they belong in Earth's data store (decision 0066; here: `earthdata/`). **They are not in the data release
yet.** Until they are, copy them by hand to `ModData/earth/data`. A new world that asks for real ores without `ore-levels-7.bin` gets the game's ores
and the log says so; a world that has real ores does not start without it. Once released, they join `EarthDataStore.Files`.
No level comes from the four maps whose makers forbid commercial use, and some likely ground is a guess: `tools/ore-maps/README.md` lists which ("Which ground is guessed").

Credits: `earthdata/ATTRIBUTION.txt`.

## Rules numbers

`EarthParams.RealOres` (242): 0 another choice, 6 these rules. The number stands for the files a world reads (`RealOreFiles.Shipped`).

Rules 1 to 4 were in test builds alone, 4 also in the release candidate 2.3.0-rc.1. The files of 1 and 2 held levels from closed maps, that of 3 left belts bare (decision 0134), and with 4 tin found no rock in Bolivia's beds and too much ground in Patagonia
(decision 0135); all are gone, so a world that saved 1 to 4 is refused when it is opened (`EarthParams.RulesWithdrawn`, decision 0133).
The numbers are never used again.

Rules 6 widened the rock lists of 12 kinds (EA-0443, decision 0137); the maps are those of rules 5. A world of rules 5, which 2.3.0-rc.2 alone made, opens and goes on with the new lists and
the chances it saved: in new chunks those 12 are up to 1.9 times as common outside known ground, and a known place that chunks were already made of may show a seam.

`EarthParams.RealOreSettings` (243): the settings of the world.
Worlds made before have 0 and their chunks come out as before. One thing reaches worlds with Earth's ore layers (`src/Ores`): their pick
counts an ore only where its block exists in the rock there, and `real-ores-rocks.json` adds some, so it may read a little more of those.
A change to a kind's file, a map, a list or a rule that moves ore needs a new number. Once a release has made worlds with a number, its files stay for them.

## Tests

`RealOreReadingChecks` (in `tests/EarthWorldOptionsTests`) asks 3,000 places over the world kind by kind, all at once and from 8 threads, and wants the same
numbers to the last bit. `tests/RealOresTests` checks the files, each rule and the amounts without the game, and that a known place comes out the same whichever chunk or pick asks for it first; `tests/EarthWorldOptionsTests` (`RealOreWorldChecks`) makes a
world and lays its ore in chunks with and without ice and on the shores of lakes. `tools/ore-types/measure.py` is the draft
the rules were approved with; the tests compare the code with its numbers.
