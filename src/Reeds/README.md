# Reeds along the banks

Cattail, papyrus, bulrushes and sedges stand along fresh water, each kind in the lands and the warmth where it really grows (EA-0338,
EA-0349, decision 0136). `Core/` holds the rules without the game, `ReedsAtWaterEdge.cs`
the hook on the game's plants.

## What the player sees

- In worlds with plants as around 1318, on land made from now on: reeds along nearly every river, stream and lake that is not frozen, a stem for
  every three to five blocks of bank. Before, a cold lake had none and a narrow river few.
- Cattail stands in Canada, Siberia and Lapland up to the tundra; on the tundra only sedge.
- Papyrus stands in Africa and by the Nile to its delta; its giant kin in tropical America. Asia and Europe have none.
- Lake shores of the Sahel have reeds, however dry the land.
- The blocks, their growth, what they drop and what is made of them stay the game's. Baskets and rope take cattail or papyrus.

## How, step by step

1. **The game's reed patches make no tries of their own** (`ReedsAtWaterEdge.Take`): the patches of one block of `reeds.json` placed near
   water. Their stand's size and spread stay the game's. A mod's own reeds keep their own rules.
2. **Where the bank is** (`ReedStands.Bank`): the chunk's columns of fresh water that have a neighbour without it. Ice, salt water and dry
   beds have none.
3. **Which kinds live there** (`ReedLands.Kind.Lives`): the botanical country, and the coldest month, warmest month and mean at the water's height,
   read once per 8 blocks (`ReedsAtWaterEdge.LivingAt`).
4. **Where a stand begins** (`ReedStands.Begins`): at each block of bank by chance, so that a length of bank gets as many stems beside a stream as beside
   a lake. The kinds that live there share it alike.
5. **Where a stem stands** (`ReedStands.OnBank`): at most 2 blocks from fresh water and 1 above it. The game's own block then asks for soil and
   shallow water, and Earth's roads and story places keep theirs off.

All this comes before the chunk's other plants, so the bank is free.

## Why

The game tries a reed at random columns of a chunk and drops it where no water is near. A lake's middle gets most tries, a river of a few blocks next
to none, and its limits of climate (a mean of 3 °C or more for every reed) are made for the game's own climates. Rain is not asked, as a reed stands in
water. How warm a summer is says where reeds end in the north, not the winter: Yakutsk has both cattail and common reed.

## Numbers

`ReedStands.TriedPerBankBlock` is 1. Measured at 29 places at 1:100 with the real terrain and four draws each, 18 to 48 stems stand per 100
blocks of bank, and 58 to 95 % of the bank has one within 8 blocks. The game's own best places had 21 to 31 stems and 60 to 70 %.

## Data and sources

`assets/earth/config/reeds.json`, made by `tools/bake_reeds.py`: the plants each block stands for, their native lands from Kew's World
Checklist (CC BY), the few countries the checklist lacks though GBIF has the plant's finds there (such as cattail in southern Brazil), and the limits
of warmth, set by hand with the reason beside each. The limits were held against GBIF's finds: common reed at 68-70° N,
cattail and reed at Yakutsk, bulrush at Lake Titicaca, water sedge at 76° N and beyond, papyrus at Cairo and in the Hula valley.

They are not in `placement.json`: a plant there needs a map of its range in `ranges.bin`, and reeds have none yet.

## Rules numbers

None of its own: with `EarthParams.PlacementRules` (91) 0 the game places its reeds; with 1 Earth does, on new land of old worlds too. The feature
is `Reeds`. It changes no terrain, soil or water.

## Tests

`tests/RegionalPlantsTests/ReedChecks.cs`: who lives where, the bank, the chance and the edge. `tests/PatchVanillaTests/ReedsChecks.cs`: the game's own
plant loop with Earth's hook on a made river.

## Limits

- A botanical country is coarse, and one list serves several plants of a block.
- Lakes that are frozen when the land is made stay without reeds, as before.
- The land round a Sahel lake stays dry: only the reeds are green.
