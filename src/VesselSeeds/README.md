# Seeds in loot vessels

The seeds a broken loot vessel gives are of crops people grew in its country around 1318 (EA-0371; the author, 15 December
2026: "Yes, by region"). `Core/SeedOfTheLand.cs` holds the rules without the game, `VesselSeeds.cs` the hook on vanilla's vessel.

## What the player sees

- In worlds with plants as around 1318, unless a server's older key `earthVesselSeeds` asks for the game's (EA-0381), a vessel in Europe
  gives no pumpkin or potato, but carrot, rye or cabbage; one in China rice or soybean; one in Mexico pumpkin.
- Where no crop of the vessels was grown, it gives another crop of the country whose seeds the game or a mod has: cassava,
  peanut or pineapple in Brazil.
- Where Earth knows no crop with a seed, it gives what the game's vessel gives anywhere, cabbage and pumpkin too, so that nobody is
  left without seeds. With the game's seeds alone that is Australia, the Pacific, most of Africa south of the Sahara, Chile, the
  north-west of America, eastern Siberia and the Arctic; a mod with their crops changes it.
- How often a vessel holds seeds and how many, its other contents, a vessel taken whole, and the handbook stay the game's.
  Traders, buried treasure and the stack randomizer are not changed.
- It holds for vessels broken from now on, in old chunks too.

## How, step by step

1. **After vanilla's loot** (`VesselSeeds.DropsPostfix`, on the loot vessel's GetDrops): each seed among the drops is checked;
   other things pass.
2. **Which crop a seed grows** (`SeedOfTheLand.CropOf`): the game's own rule, "seeds-rye" grows "crop-rye"; it also reads a mod's
   "melonseeds-watermelon".
3. **Whether it is of the land** (`EarthPlacement.VesselCrops`, the one question asked of Placement): the botanical country at
   the vessel and the crop's list of 1318. The whole country counts, not the field: a ruin on a mountain holds the seeds of its valleys.
4. **Which seed instead** (`SeedOfTheLand.Choose`): a seed of the land, or one Earth doesn't know, stays. Another is exchanged,
   in the same number, for one of the land's seeds among all vessels' lists (`VesselSeeds.SeedsInVessels`), each as likely; without
   one, among every seed there is (`VesselSeeds.AllSeeds`); without one, it stays.

## Why

The exchange comes after vanilla's draw, so vanilla's chances and what other mods put into the vessels hold. All vessels' lists
count together, because the farming vessel's only seed is cabbage.

## Data and sources

- The crops' countries, periods and sources: `tools/placement-taxa.json`, baked into `assets/earth/config/placement.json` (decision
  0049). Cabbage and pumpkin are there for the vessels: the game places neither in the wild.
- The vessels' lists: the attributes of the game's `blocktypes/clay/lootvessel.json` with the mods' patches, read when a seed is
  exchanged.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.PlacementRules` (91) | 0 the game's vessels, as Earth's lists of crops are not loaded; 1 the land's seeds, unless the next field says otherwise. |
| `EarthParams.VanillaVesselSeeds` (241) | False (every world from before it) the land's seeds; true, where plants go by climate with all of nature or a server asks for it, the game's. |

The hook is feature `VesselSeeds`. It changes no chunk.

## Tests

`tests/PlacementTests`: which crop a seed grows, what stays and what is exchanged, at places from Riga to Sydney.
`tests/PatchVanillaTests`: the hook is bound.

## Limits

- A country is coarse: one list for all of a big country's lands.
- A seed whose crop has no list stays anywhere, such as the garden strawberry of Wildcraft, bred about 1750.
- A mod's vessel that makes its own drops without the game's is not reached; its seeds still count among the vessels'.
