# The matrix (SU-0013 plan 7.1)

The 131 fixed worlds every full level A comparison runs over, as data (14 quick rows). `matrix.txt` has one row per line:
`name | params file | changes | quick`. The params file is relative to this folder; `changes` sets fields on top of it in
the notation of the params text files (`Field=i:0;Other=b:true`); `quick` marks the per-commit tier.

| Rows | What | Count |
| --- | --- | --- |
| `release-*` | every published 2.x release's saved params (`tests/SavedWorldDigestTests/worlds`; 2.0.2 was published but has no file), plus 2.0.0 at 1:10 and 1:1000 | 11 |
| `new-*` | today's defaults at the five scales (the play styles earth-200, earth, earth-50, earth-25, earth-10) | 5 |
| `tab-*` | each Earth-tab option value the 1:100 play style does not already give (World size 5 and vanilla included; heights built-in, included GLO-90, full GLO-90); `tab-earthNature-vanilla` holds plants and animals both, as worlds made before EA-0381 do | 76 |
| `exp-*` | each experimental switch of earth.json on, plus ground columns at three other depths and with a seam gutter, and the ore maps on regional rock alone and with ground columns (fix window F1, EA-0135; `exp-oremaps` keeps the vanilla-rock worlds made before) | 9 |
| `rules-*` | each saved rules number at each value a 2.x world can hold that no row above holds, on the 1:100 defaults | 27 |
| `k1-*` | coast-free 1:200 channels; 1:25 streams with the two open-land patterns | 3 |

A rules number's values a 2.x world can hold: the values of the nine releases, the newest, 0, and for a family with a
support floor (`EarthParams.RulesAgainstFloor`) every number from the floor to the newest (0 only where the family may be
off). That is wider than what a menu makes: a row that no menu makes may fail in Earth, and then its value is the
exception's type and message, compared like any other value (an `error` line). A row whose data is missing from the store
is a failure, never a value.

## How it was made

1. The five `new-*` rows are real saves: a headless server (`tools/Invoke-Ruler.ps1 -Level Live -Style <style>`, seed
   12345, Cylinder World 1.1.2, Hydrology 0.6.2, the default earth.json) made a new world of each play style, and the
   ruler wrote the save's params as the game's first start left them (spawn, the story locations' flat zones, the 30"
   ground set, the season and weather rules are set at that start, not by WorldParamsBuilder). The same runs checked that
   the server's model and the one model builder's offline model of those params give the same level A (all five: same).
   The rows' text is `dotnet EarthRuler.dll paramstext <the run's params.bin>`: every saved field, the flat zones too
   (4 at 1:100, 5 at the other scales, one `Zones=z:` line each).
2. `dotnet EarthRuler.dll matrix make <earth tree> <store> <this folder> <live saves>` with the ruler commit's own build
   (the second comment line names the DLL) wrote the rest: every `tab-*` and `exp-*` row is the 1:100 save with only the
   fields that option changes in WorldParamsBuilder's params (the builder's params with the option against the builder's
   params without it, the tests/RealWorlds recipe), so each row shows what its option changes; a field an option clears
   is `Field=null`. The `rules-*` rows set one field on the 1:100 save. Every `tab-*`, `exp-*` and `rules-*` row also clears
   the 1:100 save's flat zones (`Zones=null`): a world the game makes with that option places its stories itself, on its
   own terrain, so these rows are worlds before their first start, and the story flattening is measured on the five
   `new-*` rows.
3. Committed: from here the rows are data and change only in a signed commit of their own
   (`tests/Ruler/protected-paths.txt`). A row added later never changes another row.

Until gate 1 (29 November 2026) the params text held no lists, and the five `new-*` rows had lost their saves' flat
zones without a word (the reviews' condition 4 led to it: every live check reported 4 or 5 zones, every row 0). The text
now carries them, and `ParamsText.Write` fails on any saved field it can't write.

Not every row is a measurement of its own: `tests/Ruler/README.md`, "What each option is measured by", lists the rows level
A cannot tell from the default and what measures each option ("nothing yet" included).

The public server's 1:10 settings get their own row, with the densest probes, when they are chosen (plan 7.1).

The K1 rows clear story zones first, like the tab rows, and set only fields differing from their saved params.
Matrix row counts and selection are read dynamically; adding a row leaves every existing row unchanged.

K2 selects `quick` plus `k1-coastfree-200` and `k1-streams-openland-25`. It measures column-store equivalence,
threads/counters and clone identity on every selected row; sea-cache specimens and the 1/8-worker comparison run on
`k1-coastfree-200`, also with `rivers: null` and `canals: ["suez"]`. No new row is needed: the canals-only variant reuses
that row's geography and controlled cache inputs. Each row writes `<row>.k2.txt` and its `.sources` sidecar.
