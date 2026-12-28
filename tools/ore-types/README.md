# Ore rules: the draft, its numbers and what the game reads

The rules and the settings' names are on the mechanic's page, `src/RealOres/README.md`. Here is the draft in Python that the
author approved them with: it measures what the settings give, draws the pictures and packs the files for the game. A rule
that changes there changes here too, or the measurements no longer tell about the game.

## The settings now

| Setting | Value | Why |
| --- | --- | --- |
| `chances.ground` | 0.25, 0.5, 1 | a quarter of vanilla or less outside known ground (the author) |
| `chances.kinds` | sums to 1 for each ore, with the 0.4 of salt domes on top, since they stand on 1.6 % of the land only; less (0.01 to 0.5) for nine ores, and 0.55 to 0.85 in all for eight others | vanilla hardly has the nine, because its rock for them is rare and Earth's is not: manganese, fluorite, phosphorite, kernite, graphite, lapis, marble, travertine, diamond. The others are alum, obsidian, ruby, iron, white lead, weathered zinc, wulfenite and vanadinite: when their rock lists grew (EA-0443), their chance fell by as much, so the land holds what it held |
| `amounts.scattered` | 1 | as vanilla |
| `amounts.known` | 50,000, 200,000, 800,000 | practically endless for a group of players (the author). At 1:10 the largest is above Kiruna's real size, some 550,000 blocks |
| `amounts.kinds` | 1 scattered; at known places 1 for what is used in bulk, down to 0.01 for gems | gems: 500, 2,000 and 8,000 blocks |
| `shapes` | 0.4, 0.05, 3 | 0 gives plain ovals |
| `leastRock` | half | |

## The numbers, measured

Blocks from a random start on land: half of the starts are nearer than the first number, three quarters than the second, nine
in ten than the third. A scattered spot counts when the ore map is a quarter full or more. The search for spots stops at 4,000
blocks. Scattered numbers move by about a tenth from run to run.

| | Vanilla | Scattered spot | Known place |
| --- | --- | --- | --- |
| Copper, 1:100 | 204 / 400 / 451 | 699 / 1,168 / 1,912 | 2,764 / 4,638 / 7,504 |
| Tin, 1:100 | 145 / 227 / 395 | 719 / 1,162 / 1,952 | 5,229 / 8,268 / 11,004 |
| Iron, 1:100 | 204 / 400 / over 4,000 | 400 / 634 / 951 | 2,825 / 4,843 / 7,022 |
| Coal, 1:100 | 177 / 408 / over 4,000 | 804 / 1,547 / 3,299 | 3,600 / 6,675 / 10,052 |
| Copper, 1:10 | 204 / 400 / 451 | 759 / 1,287 / 2,512 | 27,644 / 46,388 / 75,053 |
| Tin, 1:10 | 145 / 227 / 395 | 688 / 1,168 / 2,991 | 52,297 / 82,695 / 110,062 |
| Iron, 1:10 | 204 / 400 / over 4,000 | 408 / 648 / 928 | 28,253 / 48,440 / 70,234 |
| Coal, 1:10 | 177 / 408 / over 4,000 | 1,009 / over 4,000 / over 4,000 | 36,003 / 66,766 / 100,541 |

The vanilla column is rougher than the others: it gives each start one rock for the whole walk.

The other ores at 1:100. Ore outside known ground is against vanilla's mean; the distances are for half of the starts.

| | Ore outside known ground | Scattered spot | Known place |
| --- | --- | --- | --- |
| Lead | 71% | 719 | 3,829 |
| Zinc | 13% | 848 | 3,905 |
| Silver | 22% | 688 | 4,944 |
| Gold | 23% | 719 | 2,268 |
| Bismuth | 20% | 785 | 9,286 |
| Tungsten | none in vanilla | 688 | 5,191 |
| Grey copper | none in vanilla | 679 | 5,884 |
| Chromium | 2% | over 4,000 | 6,156 |
| Nickel | 8% | 1,052 | 7,422 |
| Titanium | 17% | 656 | 5,602 |
| Manganese | 318% | 2,710 | 5,692 |
| Mercury | 11% | 848 | 13,417 |
| Platinum | none in vanilla | 1,150 | 7,878 |
| White lead | none in vanilla | 897 | 6,010 |
| Weathered zinc | none in vanilla | 618 | 6,346 |
| Wulfenite | none in vanilla | 929 | 18,264 |
| Vanadinite | none in vanilla | 928 | 22,089 |
| Azurite | none in vanilla | 759 | 4,276 |
| Pyrite | none in vanilla | 648 | 4,535 |
| Fluorite | 204% | 1,411 | 7,378 |
| Graphite | 160% | 1,482 | 7,549 |
| Sulfur | 75% | 935 | 7,733 |
| Alum | 26% | 943 | 14,903 |
| Borax | 31% | 1,440 | 22,800 |
| Kernite | 123% | 2,672 | 22,800 |
| Phosphorite | 234% | 1,502 | 4,971 |
| Salt | 28% | 860 | 4,023 |
| Potash | 28% | 935 | 9,888 |
| Gypsum | none in vanilla | 785 | 4,158 |
| Lapis | 248% | 2,530 | 34,796 |
| Diamond | 113% | over 4,000 | 7,610 |
| Emerald | 38% | 669 | 13,887 |
| Topaz | none in vanilla | 640 | 8,861 |
| Tourmaline | none in vanilla | 589 | 8,172 |
| Beryl | none in vanilla | 688 | 7,108 |
| Ruby | none in vanilla | 1,399 | 15,640 |
| Sapphire | none in vanilla | 1,399 | 11,327 |
| Spinel | none in vanilla | 1,136 | 19,306 |
| Garnet | none in vanilla | 272 | 6,965 |
| Peridot | 10% | 4,063 | 13,385 |
| Marble | 208% | 1,181 | 4,835 |
| Travertine | 148% | 3,001 | 9,348 |
| Obsidian | 23% | over 4,000 | 13,114 |

- **Outside known ground** the land holds 15 % of vanilla's copper, 21 % of its tin, 40 % of its iron and 32 % of its coal. Tin had 15 % before it could lie in sandstone and shale.
  Iron and coal are above vanilla's mean on 4 to 5 % of land, because vanilla has little rock that can hold them.
- **Above vanilla** outside known ground are the nine ores whose chance is lowered. Vanilla has next to none of them, so even
  a few spots are more. Lower `chances.kinds` to make them rarer.
- **Chromium** has 2 % of vanilla's amount, because only 11 % of land has rock that can hold it. A higher chance hardly
  helps: at four times, half of starts at 1:100 still walk 3,700 blocks, and at 1:10 over 8,000. Vanilla's sturdy leather
  (sturdy backpack, mining bag, riding tack) can only be made with it. The author keeps it so, as a reason to travel;
  alum as a second way is an idea in the backlog (EA-0380).
- **A middle place** holds about 37,000 ingots of copper (porphyry), 13,000 of tin or 50,000 of iron (magnetite), with
  the game's rock and the grades equally common.
- **Depth by rock** (rule 9): at a depth by chance, 73 % of a body at a known place lies in its right rock; at a depth
  chosen by rock, 92 %. Black coal goes from 46 to 96 %, bedded copper from 54 to 100 %. At 4 % of places there is no right
  rock within reach at all, and they stay empty.
- **Salt domes** stand on 1.6 % of land, before on 77 %. Over 20,000 random chunks the land holds as much salt as before: 94 blocks a chunk
  at 1:100 (before 108) and 88 at 1:10 (before 86), nearly all of it in flat beds.
- **The pick reads what is there**: over the same chunks the ground holds 97 % (1:100) and 99 % (1:10) of what the pick says in sum, salt beds 96 and
  99 %. A single small area may hold none of it or twice as much, because bodies are few. Where several known places share the same rock, the
  smaller ones hold less than the pick says: grey copper at Falun 61 %, the lowest of the larger ores there.
- **Direction by land** (rule 12), against 242 deposits with a recorded direction: half of the guesses from rock and heights
  within 25 km are off by 31 degrees or less (veins within 60 km: 29). Directions by chance are off by 47.
- **Known places hold what the settings say** within 32 % less and 39 % more, 2 to 10 % off on average, because bodies come
  whole and no two are alike. The distances above were measured with plain ovals; they do not depend on the shape.
- **Vanilla's best copper spots** are rich too, some 150,000 blocks, but spread over 500 by 500 blocks.
- **Known places without the right rock** stay empty: vanadinite and alum 15 %, azurite 12 %, white lead 11 %, wulfenite
  10 %, weathered zinc 9 %, obsidian and spinel 8 %, borax and kernite 7 %, sapphire 6 %, coal, graphite and phosphorite
  5 %, iron and sulfur 4 %, the rest 3 % or less. Bedded ores find right rock in about half of their depth, so they hold
  about half of their amount.

## What is not settled

- **Sizes.** Few sources gave the size of a body, and most were read as search excerpts, not whole pages; each file says
  which. Many sizes are Earth's own estimate, and so are all amounts at known places.
- **Blocks, not metal.** Amounts count ore blocks. Porphyry copper is poor ore and gives less metal for each block.
- **Taller worlds.** The rock is read for a sea level of 110. Other world heights are not measured yet.

## How to run

    ..\..\..\.venv\Scripts\python.exe tools\ore-types\measure.py                                 # the settings as they are
    ..\..\..\.venv\Scripts\python.exe tools\ore-types\measure.py chances.ground.possible=0.1     # with a number changed
    ..\..\..\.venv\Scripts\python.exe tools\ore-types\pictures.py                                # shapes and spots, two sheets each
    ..\..\..\.venv\Scripts\python.exe tools\ore-types\test_ore_types.py                          # is every file whole?
    ..\..\..\.venv\Scripts\python.exe tools\ore-types\pack_for_game.py                           # the files the game reads

They need the final maps (`work\ore-maps\ore-levels.npz`), the rock download and the atlas's copy of the geology rules
(`earth_rock.py`), and the game's files. Pictures go to `work\ore-types`.
