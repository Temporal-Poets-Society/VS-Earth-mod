# Low relief

A prototype (EA-0427): low relief that full GLO-90 really has, made high enough to show where a block is 10 to 22 m high.
**Off:** only a world made with the world setting `earthDeserts` = `real` has it (`EarthParams.DesertRules` 1; else `TerrainModel.LowRelief` is null); it is not on the Earth tab. What it would look like and
what it was measured on: `docs/research/desert-relief-2026-12-20/README.md`.

## What the player sees

- Off: nothing changes.
- On: dunes, wadis, ledges and swells of a few metres to some tens of metres, which a 10 m block flattens to nothing or one step,
  stand two to four blocks high. Salt flats and plains that are flat in the data stay flat. Hills change little, mountains not at all.
- Nothing is made up: a place with no relief in the data gets none. Land is only ever raised, and valley floors and shores hardly, so rivers
  and lakes stay at their heights. A small stream, which finds its way on the finished land, can shift a little.

## How, step by step

1. **Cells** (`ReliefCells`, in `src/Elevation`): each GLO-90 tile once in cells of 12 x 12 points (1.1 km; 12 x 16 on the 800 and 400
   columns of 50-60° and 70-80°, which 12 does not divide): the mean height, the spread of heights, and the
   part of the spread that is the data's own error (from the bend between neighbouring points).
2. **The land round a place** (`LocalRelief.TryAt`): the 4 x 4 cells round it blended, so nothing jumps at a cell, tile or
   column band. An even slope is taken out: a mountainside is no relief of its own.
3. **How much** (`LowRelief.Raise`): many times for relief of a few metres, less the higher it is already, nothing for mountains; nothing
   where the relief is so low, or so much like the data's error, that it may not be real.
4. **The raise** (`LowRelief.Lift`): that factor times the place's height over the low ground around it.
5. **Dry land only** (`LowRelief.Dryness`, when `LowRelief.DryLandOnly`): whole in arid land, none from dry sub-humid land on. GLO-90
   is a surface model: in forest and farmland its low relief is tree tops, hedges and houses, on bare ground it is the ground.
6. **Listed peaks** (`LowRelief.UnderPeak`): within 2 km of a peak that the world keeps at its surveyed height, land is raised less the closer it comes
   to the peak's height, so the peak keeps that height and stays the highest ground.
7. `TerrainModel.FineLand` adds the raise to GLO-90's height in metres, before the vertical scale. All that reads a column's height (ground, ore,
   roads, climate, World Map's `GetColumn`) reads the raised one; `VerticalScale` and its inverse know nothing of it.

## Why

The land is true to scale at 1:10 (10 m across and 9.7 m up a block), and true-to-scale desert is nearly flat. A bent height curve
for all land would lift whole plateaus and shorten the mountains; noise would also make true flats bumpy.

## What it reads, and its limits

- Full GLO-90 only. Worlds on the included or built-in heights have no relief this fine in their data.
- Cost: about 0.5 microseconds a column and 4 % more memory beside each open tile.

## Data and sources

Copernicus GLO-90 (the tiles Earth uses already) and the aridity Earth reads already (`EarthData.SampleClimate`; its limits 0.2 and 0.5 are
UNEP's for arid and dry sub-humid land). The numbers in `LowRelief` come from 29 places; the report has the tables.

## Rules numbers

`EarthParams.DesertRules` (245): 0 off; 1 `LowRelief.Deserts`, together with `src/DesertGround`.

## Tests

`tests/LowReliefTests`: flat, noisy and sloping land gets nothing; dunes are raised, their low ground is not lowered; no jump at tile edges or at 50 degrees.
