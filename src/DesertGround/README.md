# Desert ground

What lies on top in deserts (EA-0251, with EA-0427's low relief): yellow sand, and the local rock bare where the land stands out.
**Off:** only a world made with the world setting `earthDeserts` = `real` has it (`EarthParams.DesertRules` 1); it is not on the Earth tab.

## What the player sees

- Off: vanilla's sand of the rock below on warm deserts (black over basalt), gravel on every column of cold ones.
- On: sand is yellow (`sand-sandstone`) whatever rock lies below. Sand seas are all sand. In rocky deserts the rock lies bare on
  high ground and on the edges of steps, with sand in the low ground. Deserts of other soils have sand with a little rock on
  the highest ground, or sand alone. No gravel.
- On bauxite the red sand or gravel stays: the game's fire clay forms only in it (`clay.json`, deposits `fireclay`), and no player should lose it to a look.
- Beaches, dry river beds, river floods, ground near young volcanoes, mountains above the tree line and all land that isn't desert stay as they are.

## How, step by step

1. **Which columns** (`DesertGroundPass.Columns`, after the surface pass in the terrain pass): dry columns whose top is vanilla's sand or gravel,
   arid by rain and by a river's green belt (`AridGround.At`, `SoilFertility.AridGround`; its border by desert edge rules 1, decision 0160), and none of the exceptions above.
2. **Which desert** (`DesertGround.KindAt`): wind-blown sand on the sediment map is a sand sea, whatever the soil. Sandy soil is one too,
   unless the map has bare rock there. Thin soil on rock, or sandy soil on mapped rock, is rocky. Any other soil on mapped rock has some rock; the rest is a sand plain.
3. **High or low** (`DesertGround.Standing`): the place's height over the mean of the land within about 1.5 km, in spreads of
   that land (`LocalRelief`, shared with `src/LowRelief`).
4. **Rock or sand** (`DesertGround.BareRock`): rock from a height that depends on the kind of desert, lower down on the edge of a step,
   never in the low ground. Smooth noise of a few blocks only roughens the border; it decides nothing away from it.
5. **The blocks** (`DesertGroundPass.Lay`): the sand and gravel of the column down to its rock become yellow sand or that rock; a tuft of grass on bared sand goes with it.

## What it reads

Terrain heights through the surface pass, `LocalRelief` on full GLO-90 (without it only the edges of steps are bare), the climate, and
the soil and sediment maps of Earth soil (`Topsoil.ClassAt`, `Topsoil.CoverAt`). It needs Earth soil: a world with vanilla's climate soil or with ground columns keeps its own ground.

## What it changes

Only blocks: the top sand and gravel, and grass tufts on ground it makes rock. No height, no climate, no soil; trees and shrubs come later by their own rules. 

For a player: panning takes any sand and gives the same finds, with sandstone's stones; plaster, mortar, mud brick and cobble take any sand. Coloured daub asks for
its own rock's sand, which beaches, river beds and gravel country still have. The game's ores lie in rock, never in sand, and Earth's gold, tin and platinum in
`sand-sandstone` only where ground columns own the ground, which this rule leaves alone. Nothing grows on bare rock (fertility 0): shrubs and cacti keep to the sand
between, so a rocky desert has about half as many. Loose stones, flint, termite mounds and animals don't ask what block they stand on.

## Data and sources

SoilGrids 2.0 soil groups and GUM's sediment units, as listed on `src/Ground`'s page. Sampled over the world's arid land they have sand on 45 % and thin soil on rock
on 29 %; vanilla's layers lay sand on 97 % (`docs/research/desert-relief-2026-12-20/README.md`, section 7). How much of a rocky desert is bare
(about half) is chosen by look, not taken from a source.

## Rules numbers

| Saved field | Values and effect |
| --- | --- |
| `EarthParams.DesertRules` (245) | 0 off, and every world made before; 1 this ground, and low relief made to show (`src/LowRelief`). |

## Tests

`tests/DesertGroundTests`: each kind of desert from its maps; sand in the low ground and rock on the high; sand seas without rock.
