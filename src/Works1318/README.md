# Works of 1318

Earth's coasts and waters as they were around 1318: where people changed them later (polders, drained lakes, dug lakes,
canals, land made in the sea), a new world gets the sea, lakes and land of 1318 back; natural change after 1318 stays.
The folder holds only game-free code, in `Core/`: the rules (`Works1318Data`) and the answer at a place (`WorksHit`).
The files are lake-outline files read by `LakeOutlineData.ReadWorks` (`src/Lakes/Core/LakeOutlines.cs`), and the terrain model
asks them as it builds each column. The design is decision 0064 (coasts and waters as of 1318), with 0069 rule 6 (the
canals), 0092 (GLO-90's own grid) and 0107 (the lakes of 1318) under `docs/decisions/`.

## What the player sees

- In the Netherlands, the sea of 1318 over today's polders (the Zuiderzee and the IJ, the Lauwerszee), the lakes later
  drained (the Beemster, the Haarlemmermeer) at their levels, and land over the lakes dug for peat (Loosdrecht's).
- Canals dug after 1318 are land, among them the Corinth, White Sea-Baltic and Ismailia canals; land made in the sea
  after 2000 (Maasvlakte 2) is sea.
- Lakes drained after 1318 come back at their levels (the Valley of Mexico's, Fucino, Copais, Hachirōgata and others),
  with the land beside them held at their water top, and the Salton Sea is dry land.
- Only in worlds whose coasts come from their outlines (`EarthParams.Coasts`); elsewhere today's coasts and waters stay.

## How, step by step

1. **The world's choice** (`WorldParamsBuilder`): a new world records works rules 6 when its data has
   `works-1318-4.bin` and its waters are on GLO-90's pixel-is-point grid, 5 with `works-1318-3.bin` there, 4 with
   `works-1318-2.bin` otherwise, and 0 without a file. The world keeps its rules for good.
2. **The file** (`EarthDataset`, `LakeOutlineData.ReadWorks`): magic `EMWK`, versions 1 to 5, in the lake outlines'
   layout of 1° tiles; each area carries its kind in its flags and, for a lake, its level in metres.
   `Works1318Data.FileNameFor` maps a rules version to its file (`EarthData.Works1318For` picks the loaded one).
3. **The layer** (`EarthParams.BuildModel`): with works rules and a coast layer, `TerrainModel.Works` is a
   `LakeOutlineLayer` over the world's file, at the coast's reach, leaving out the flags the world's rules lack
   (`Works1318Data.SkipFor`: canals before rules 2, the `Late` areas before rules 4).
4. **The answer at a place** (`TerrainModel.WorksAt`): the layer's hit as a `WorksHit`. Under rules 3 and later a place
   outside every SEA area but with SEA areas within the coast's reach both ways along one axis is the sea of 1318 too
   (`SeaOf1318.Enclosed`, `WorksHit.Enclosed`).
5. **The column** (`TerrainModel.NaturalColumn`): inside a LAKE area the lake of 1318 is the water, at its level
   (`Works1318Data.IsLake`, `WorksHit.LakeOf1318`); inside a SEA or LAND area none of today's lakes is drawn and on LAND
   the grid's sea goes too (`Works1318Data.Undoes`, `TerrainModel.UndoWater`). Under rules 6 a column beside a lake of
   1318 is held at its water top (`WorksHit.BesideLake1318`, `TerrainModel.ShoreOf1318`).
6. **The coast** (`TerrainModel.CoastDistanceAt`): `Works1318Data.Combine` takes SEA areas' water and LAND areas' land
   into the coast's signed distance, so the ocean map, the islands and the river exits see the coast of 1318.
7. **The rivers and lakes**: river levels, lake depths and shores read the same hit (the `TerrainModel` parts in
   `src/Terrain/Core/TerrainModel.Rivers.cs`, `TerrainModel.LakeDepths.cs` and `TerrainModel.Shore.cs`); under rules 6 rivers
   end in the lakes of 1318 as in terminal lakes (`EarthParams.BuildModel`, `RiverEnds.Prepare`).

## Why

The works are lake-outline areas because they are outlines with levels, like the water mask's lakes, and need the same
tiles, reader and distance queries. `WorksHit` is a type of its own so that a works area can reach the lake rules only
as a LAKE area of 1318 (`WorksHit.LakeOf1318`), never by mistake. One file serves the worlds of several rules
(`works-1318-2.bin` those of rules 1 to 4), each skipping the flags its rules lack, so a saved world keeps the areas it
was made with; a bake that moves areas a saved world has gets a new version and name (decision 0064).

## Data and sources

| File | What | Made by | Sources |
| --- | --- | --- | --- |
| `earthdata/works-1318-2.bin` (file version 3) | step 1's areas, the canals (`Canal`) and works rules 4's (`Late`) | `tools/bake_works_1318.py` | the RCE paleogeographic maps of 1250, 1500 and 2000 AD; OpenStreetMap's canals and the water mask (decisions 0064, 0069) |
| `earthdata/works-1318-3.bin` (file version 4) | rules 4's areas, its canals on GLO-90's pixel-is-point grid | `tools/bake_works_1318.py` | as above (decision 0092) |
| `earthdata/works-1318-4.bin` (file version 5) | `-3`'s areas byte for byte, then the lakes of 1318 and the Salton Sea's LAND | `tools/bake_lakes_1318.py` | OpenHistoricalMap, OpenStreetMap or GLO-90 at the level (decision 0107) |

The files ship in the mod. `tools/works_ledger.py` lists every human work undone, or left on purpose, and writes
`docs/works-1318-ledger.md`.

## Rules numbers

| Number | What it added |
| --- | --- |
| 0 | today's coasts and waters |
| 1 | step 1: the Netherlands' sea, lakes and land of 1318 |
| 2 | and the canals dug after 1318 (`Canal`) |
| 3 | the sea between SEA areas is the sea of 1318, and the sea's coast is measured to the land of 1318 |
| 4 | and the `Late` areas: Maasvlakte 2 as sea, three canals under other names as land; the islands inside the areas |
| 5 | rules 4's areas from `works-1318-3.bin`, on GLO-90's pixel-is-point grid |
| 6 | `works-1318-4.bin`: the lakes of 1318 and the dry Salton Sea, land beside them held at their water top |

`EarthParams.Works1318` (field 106) holds the number; `Works1318Data.RulesVersion` is 6. Area flags: `Sea` 16, `Lake`
32, `Land` 64, `Fen` 128 (not drawn yet), `Canal` 8, `Late` 4.

## Tests and probes

- **The placement ruler** (`tools/Invoke-Ruler.ps1 -Level Placement`, `tests/Ruler/Placement.cs`): the three files read
  through the candidate's works reader and hashed field by field, and `Works1318Data.Combine` over 1,440 cases.
- `tests/EarthMapTests`: `Works1318Data.Combine` cases, and named places as of 1318 (the Lauwerszee, the Beemster, the
  Haarlemmermeer, Loosdrecht's lakes, Hachirōgata, the Salton Sea).
- `tests/DataReadersTests` (`LedgerChecks.cs`): the ledger page's files, areas, levels and rules version against the
  data and the code.

## Limits and what comes next

- `Fen` areas are not drawn. Decision 0064's steps 2 and 4 are not built, so works outside its areas stay as today.
- A world that saved works rules but lacks its file gets today's coasts in new chunks, with a warning
  (`EarthMapSystem.ReportDataMismatch`).
