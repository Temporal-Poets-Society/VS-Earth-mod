# How the ore maps are checked, and what the checks found

The marks were set on 14 December 2026, before the first run. They are not moved to let a map pass; a changed mark stands here with its reason.

## Rules of the check

- A fault is mended by a rule that holds everywhere. Never by painting a place or moving a number for one country.
- What tests a map is not drawn in. Mines of the USGS lists (China, Africa, Indo-Pacific, Latin America) are split in two by a fixed throw:
  the open half was used while mending, the closed half was opened once, at the end. Deposits listed together with a belt that is drawn in do not test that ore.
- An ore gets three rounds of mending. If it then still fails, likely ground is only where it was named, unless its forecast finds more far deposits at higher odds than that.

## The checks

| # | Question | Measure | Mark |
|---|---|---|---|
| 1 | Are the great deposits there? | The 20 greatest of each metal in the catalogue, within 25 km of known or likely ground | 90 %, none where the rock "cannot hold it" |
| 2 | Does likely ground find deposits nobody told it of? | Those over 50 km from every named place, within 12 km of likely ground, against random points in the same part of the same country | Odds 2.67 times those of chance (twice a chance of one in five); counted with 20 or more |
| 3 | Is "cannot hold it" true? | Deposits with no possible rock within 12 km | At most 5 % |
| 4 | Is every country right? | Countries, large ones cut into parts, with 3 or more listed deposits: half of them near known or likely ground | 80 % of the parts |
| 5 | Are little-searched lands treated fairly? | Share of possible rock raised to likely, best-known third of the land against the least-known | At most twice |
| 6 | Is any country flooded? | Known and likely ground in countries over 100,000 km2 | None over 40 %, unless its rock explains it |
| 7 | Is it rare enough to be worth finding? | Share of all land | Known 2 %, known with likely 12 % |
| 8 | Would another list give the same map? | Likely ground from each half of the places | Half is shared. Printed, decides nothing |
| 9 | Do map sheets show? | Inland edges that run dead straight for 150 km | None |
| 10 | Does one place make a blob? | Of the ground 60 to 300 km from a place, the share with only one place that near: likely ground against all possible rock | At most 1.1 times |
| 11 | Does it look right? | Two readers, Claude and Gemini, look at every region without seeing each other's notes | No fault both name |
| 12 | Is any country's ore missing? | Every country asked on its own, all ores, by two models | Every place two name, or a source confirms, is on the map |
| 13 | Do countries show? | Border stretches of 2 degrees where a level stops along 70 % of them, 50 km off the line | At most one point above the same borders moved 3 degrees |
| 14 | Does the rock foretell the ore at all? | A fifth of its places hidden at a time, in blocks; hidden ones over 50 km from every shown one | Odds of 1.5 and two standard errors above chance; counted with 20 or more |

What one model alone is sure of was found 14 to 26 % of the time in deposits no model saw, what two named 45 %, random ground 1 %. So it counts half.

## Results with tin held against its region (23 December 2026, these maps)

EA-0440 took two things up that the section below left open: tin in the north of Patagonia, and lone places. No mark was moved. "Before" is the section below.

| | Before | Now |
|---|---|---|
| Likely tin cells, north of Patagonia (36 to 44 S, 62 to 73 W) | 933 | 138 |
| Likely tin cells, all of Argentina and Chile south of 36 S | 1,496 (644 before EA-0438) | 453 |
| Likely tin cells, Deseado massif | 19, with one place taken out by name | 15, with that place in the list |
| Known or likely tin cells, Bolivia's belt | 1,239 | 1,239 |
| Check 2, all metals: 1,557 far deposits | 62.9 % found, by chance 31.6 %: odds 3.66 | The same |
| Check 2, tin | 56 of 72 found, on 9.65 % of the land | 56 of 72, on 8.52 % |
| Closed half of the mines (read again, four times in this round) | Far ones 52.4 % found, by chance 30.5 %: odds 2.51 | 52.4 %, by chance 30.4 %: odds 2.52 |
| Check 6: ore and country over 40 % | 45 | 45, the same ones |
| Check 14: 16,932 hidden places of 60 ores | 47.1 % found, by chance 25.1 %: odds 2.7 | 46.9 %, by chance 25.0 %: odds 2.7. The same two fail, saltpeter and kaolin |
| Check 14, tin: 327 hidden places | 62 % found, by chance 27 %: odds 4.3 | **53 %, by chance 23 %: odds 3.8** |
| Check 14, stream tin: 149 hidden places | 56 %, by chance 26 %: odds 3.7 | 54 %, by chance 25 %: odds 3.6 |
| Check 13, 50 km off | Possible 2.80 % (moved borders 2.49 %), likely 0.83 % (0.79 %) | Possible 2.80 % (2.49 %), likely 0.82 % (0.78 %) |
| Checks 1, 3, 4, 5, 7, 9, 10 | | The same ores pass and fail |

The other ores moved by some hundred cells of 2.3 million (pentlandite by 1,644), because the place that is back in the list also tells how well its region is searched.

**The rule has a price for tin.** When a whole block of its places is hidden, the region looks empty of tin, and the rule speaks against ground that does hold it: 53 % of the hidden places are found, 62 % before. It is still far above the mark (1.5), and with
all places in the list check 2 loses none. But a tin province that nobody named would be missed more easily than before.

**This was the sixth version, and the rule was meant for every ore.** Marks for all of them were written before the first. In short:

| Version | Numbers | What was wrong |
|---|---|---|
| 1 and 2: a rock is worth what its region has shown, more or less | Odds 3.55 and 3.63 | Below the mark, or an ore failed. Shown to nobody |
| 3: a region only lowers | Odds 3.72 | 60 pairs of ore and country over 40 %. Both readers preferred before in 4 of 15 pairs: ground taken from one region came up in another |
| 4: the ground goes to nobody | Odds 3.68 | Both preferred before in 7 of 15 pairs, in regions few have searched and in regions that plainly have the ore |
| 5: such regions keep silent | Odds 3.69 | Chosen with those pairs in sight, so fresh ones were shown. Better or equal in 9 of 13 (Gemini) and 10 of 13 (Codex), 3 in 4 was the mark. Both preferred before in 3: vein copper in Mongolia, tourmaline in western Canada, hematite in the Sayan |
| 6: version 5 for tin alone | Odds 3.66 | As written down before version 5 was shown. Not shown again: its tin map is version 5's, cell for cell |

Each round had two maps moved aside and one pair of equal maps in it; both readers saw through all of them.

**Why tin alone.** New tin maps against before, each in the version of its round: both readers preferred the new one in 5 of 6 pairs (Patagonia twice, north-east China, the north-west of the USA, the Urals and Kazakhstan).

**The miss that stays: the north of Patagonia is undecided by the eye.** In versions 3 and 4 both readers preferred the new map there. In version 5, with the same 138 cells in the north as version 4 and 111 more cells in the picture as a whole, both preferred before (Gemini fairly, Codex unsure), and against the maps before EA-0438 they were
split. The mark was that nobody does, so it is not met. The numbers speak for the new map: next to no tin is named there, and check 2 loses no deposit. And one reading of such a pair is worth little, since the same readers turned round on so small a change.

## Results with wider rules, Argentina's map and guessed belts (22 December 2026)

EA-0438 filled belts that had gone bare without the closed maps. No mark was moved. "Before" is the section below.

| | Before | Now |
|---|---|---|
| Check 2, all metals: 1,515 far deposits | 61.7 % found, by chance 30.4 %: odds 3.7 | 61.8 %, by chance 31.2 %: odds 3.6 |
| Check 14: 16,932 hidden places of 60 ores | 46.2 % found, by chance 24.6 %: odds 2.6 | 47.1 %, by chance 25.1 %: odds 2.7 |
| Open half of the mines | 93 % of 1,202 on known or likely ground; far ones 54 %, by chance 30 %: odds 2.7 | The same |
| Africa, 275 far deposits | 53.5 %, by chance 26.8 %: odds 3.1 | 54.9 %, by chance 27.3 %: odds 3.3 |
| South America, 48 far deposits | 43.8 %, by chance 27.5 %: odds 2.1 | 43.8 %, by chance 28.1 %: odds 2.0 |
| Check 13, 50 km off | Possible 2.88 % (moved borders 2.55 %), likely 0.83 % (0.79 %) | Possible 2.80 % (2.49 %), likely 0.83 % (0.79 %) |
| Check 6: ore and country over 40 % | 43 | 48. New: tin and tungsten in Kyrgyzstan, tungsten in Tajikistan, cerussite in Guatemala, marble in Honduras, flint in Bulgaria, all 41 to 42 % but marble's 40 |

By metal, check 2: better for lead (3.0 to 3.7), tin (6.7 to 7.3), copper (4.0 to 4.4) and beryllium (4.5 to 4.9); worse for tungsten (23 to 17, one deposit of 42), nickel (3.4 to 2.9), zinc (3.7 to 3.4), silver (3.9 to 3.6),
mercury (5.9 to 5.6), phosphate (3.3 to 3.1), gypsum (8.3 to 8.0) and gold (2.5 to 2.3). The same metals pass and fail; nickel now passes check 1 too. Check 14 fails for the same two, saltpeter and kaolin.
So the maps as a whole tell as much as before, and the bare belts are filled. For the pictures see below.

**Those maps were the second try.** The first had the three rules and Argentina's map alone, and check 2 fell for gold (2.5 to 2.1) and nickel (3.4 to 2.3). Two causes were found and mended, after seeing that:
an ore's share of land gave way in steps of 10 %, so a hair more land took a tenth of its ground everywhere (it is now found exactly); and the old crust below sand counted as the same rock as bare old crust, and thinned out what that had shown (it
is now a kind of its own). Both hold for all ores, but they were chosen with this check in sight, so its figures may be a little kind. That is why the maps were judged once more:

**Judged on 23 December 2026** (the author: "you compare and judge based - decide method to check"), with marks written before:

| Test | Mark | Result |
|---|---|---|
| The closed half of the mines, 1,338, never tuned on (read a third time) | No harm: odds at least 2.0, and no more than one standard error less above chance than before | Pass. Far ones 50.0 to 52.4 % found, by chance 29.9 to 30.5 %: odds 2.35 to 2.51, 6.7 to 7.2 errors above chance. Near known or likely ground 93.6 to 93.7 % |
| 18 pairs, before and new, in random order and without names, read by Codex and by Gemini apart from each other. Traps: two maps moved 8 degrees aside, one pair of equal maps | A reader counts who rejects both moved maps. New better or equal in 3 of 4 pairs; no pair where both prefer before | Both count, and both called the equal pair equal. New better or equal in 16 of 18 for each. **One miss:** both prefer before for tin in southern Patagonia |
| Each guessed belt: a written source for the ore there, or both readers call it likely with a reason, asked without the map and with three invented belts among them | A reader counts who doubts two of the invented ones | Both doubted all three. Seven belts stay; copper north of the Congo basin, and beryl and tourmaline in Ouaddai and Darfur, had neither and are out again |
| Claude's own look at nine sheets | No line along a border, no plain disc, no strip with ruler edges | Pass |

**The miss in Patagonia was looked into, and half of it is mended.** Of the 622 likely tin cells on the Deseado massif 603 hung on one place, "Pinguino", which one unsure model had named. Papers on the deposit (2011, read as search extracts) tell of traces
of cassiterite in its silver, lead and zinc veins, but of no tin ground. It was taken out of the list by name (since EA-0440 a rule does that work, see above), and the massif had 19 such cells, 11 before EA-0438. Then the pair was shown again, new against before, with five others and new traps.
Both readers count again (they rejected both moved maps and called the equal pair equal), and neither names that massif any more. **But both still prefer before in the north of Patagonia, 39 to 43 S** (Gemini sure, Codex unsure), so this mark is not met: the rules hold old granite
for tin ground all over the world, and Argentina's map shows more of it there. South of 36 S 1,496 cells are likely, 644 before. That and a rule for lone places were left to EA-0440, above. In the same round both preferred the new map for tin in Bolivia; on tungsten in the north of Argentina they were split.

**What the rules rest on** (named places against the land's share, weighted by how well it is known):

| Rule | Evidence |
|---|---|
| Copper beds of the Proterozoic may be lightly baked | On what the world map calls metamorphic: Neoproterozoic 3.3 times chance, older Proterozoic 1.4, unbaked beds 1.4. Archean 0.8 and younger 0.6 stay out |
| Sand on Precambrian bedrock is a thin cover | Gold, tourmaline, garnet, tin and malachite are named there 1.3 to 1.8 times chance, on sand over younger rock 0.2 to 0.4. Where a national map shows bedrock below such sand, it is mostly Precambrian |
| Mixed beds hold what sandstone and limestone hold | Tin, tungsten, bismuth and emerald on mixed beds: 1.0 times chance, on the two they were already allowed on 0.3 to 0.8. No other ore had the two without the third |

The guessed belts are tested by the sources and readers above alone: few deposits are listed there. Checks 8 and 14 do not see them, the others do.

## Results without the four closed maps (22 December 2026, the maps before)

EA-0437 took Macrostrat's maps 190, 1087, 41 and 125 out and changed no rule or number. The marks above were read again:

| # | Against the results of 16 December below |
|---|---|
| 1 to 4 | The same metals pass and fail, but lead now passes check 2 (odds 3.0) and kaolin check 4. Gold 2.5 and platinum 1.6 fail as before. Among the lowest that pass: phosphate 3.3, nickel 3.4, zinc 3.7, copper 4.0 |
| 5 to 10 | The same fail: potash and coal (5), coal (7), obsidian (10), countries inside one belt or sea (6), and 23 ores for steadiness (8; 20 before), which decides nothing |
| 13 | Passes: possible rock stops at 2.88 % of border stretches (moved borders 2.55 %), likely ground at 0.83 % (0.79 %) |
| 14 | 2 of 60 fail, saltpeter and kaolin, as before; vanadinite passes now |
| 11, 12 | 11: not read by two readers again; Claude looked over 5 of the 28 sheets of Africa and South America, old beside new. 12: the list of places is the same |
| Open half of the mines | 93 % of 1,202 on known or likely ground; of 203 far ones 54 % found, by chance 30 %: odds 2.7, 7.9 errors above chance |

Africa and South America alone, the deposits over 50 km from every named place:

| | Deposits | On known or likely ground, old → new | Far ones | Found, old → new | By chance, old → new | Odds, old → new |
|---|---|---|---|---|---|---|
| Africa | 1,545 | 90.9 → 88.2 % | 275 | 62.9 → 53.5 % | 32.4 → 26.8 % | 3.5 → 3.1 |
| South America | 342 | 91.2 → 90.6 % | 48 | 47.9 → 43.8 % | 28.2 → 27.5 % | 2.3 → 2.1 |

So the coarser maps still tell far more than chance, and a little less than the closed ones did.

## Results (16 December 2026, the maps with the closed ones)

**The sealed test** was opened once, on 15 December, with its marks written before. It read 1,338 mines the maps were never told of and never tuned on.

| | Closed half | Mark | Open half |
|---|---|---|---|
| On known or likely ground, within 25 km | 93 % | | 93 % of 1,202 |
| Where the ore "cannot be" | 0.4 % | at most 5 % | 0.8 % |
| Mines over 50 km from every named place | 50 % of 209 found, by chance 30 % | | 52 % of 203, by chance 30 % |
| Odds | 2.3 | 2.0 | 2.5 |
| Standard errors above chance | 6.5 | 3 | 7.2 |

Since then these things changed, none to improve a result: holes in rock units are respected (64,929 of 1.58 million cells hold other rock), coal reads the finished
list of coalfields, one source was taken out, and a reader who had not seen the code found faults in it: 18 of 21,062 known places drew no ground, wide areas in the far north lost
their sides, and Britain stood among the countries without a coal map. On average 0.5 % of cells have another level (coal 3.7 %). Read again, the closed half gives the same numbers.
What the test does not prove: mines of one district can be in both halves; the 93 % is mostly named places, not forecast; the lists hold no mines of Europe, Russia or North America.

| # | Result |
|---|---|
| 1 | Passes but for nickel: Weda Bay and Jacaré were named by nobody. They are in the final maps, from the recorded deposits |
| 2 | Pass: copper 4.0, iron 6.1, tin 9.8, tungsten 10.2, zinc 3.6, silver 4.2, nickel 2.9, chromium 4.8, manganese 5.1, mercury 5.6, phosphate 3.9, gypsum 11.3, graphite 6.5, beryllium 5.2. **Fail: gold 2.1, lead 2.2, platinum 2.2**; they keep their forecast, which finds 39, 50 and 61 % of far deposits against 12, 9 and 4 % for named ground only. Aluminium 1.5, named ground only |
| 3 | Fails narrowly for chromium (5 %) and platinum (6 %) |
| 4 | Fails for phosphate (76 %), beryllium (71 %), platinum (57 %), kaolin (its one part, Egypt) |
| 5 | Fails for potash, and for coal (30 % against 7 %): its fields are outlined by surveys, and surveys were made in well-known lands |
| 6 | Over 40 %: countries on beds of one sea (salt, gypsum, phosphate) and small ones inside one belt, such as Nepal and Malawi. Coal: Mongolia 46 %, Ukraine 44 % |
| 7 | Passes but for coal: known 2.5 %, with likely 11.5 %. Accepted, since coal lies in wide beds; its recipe should count with it |
| 8 | 20 ores below half: where rock tells little, the forecast follows whichever places happen to be listed |
| 9 | Passes for all |
| 10 | Passes but for obsidian (27 % against 23 %) |
| 11 | Read by both readers on 15 December, before the changes above; looked over again by Claude on the world sheets and coal's |
| 13 | Passes: possible rock stops at 2.86 % of border stretches (moved borders 2.49 %), likely ground at 0.81 % (0.78 %) |
| 14 | Fails for vanadinite (odds 2.0, but 1.7 errors), saltpeter (1.7, 1.0) and kaolin (1.3); lapis has too few places. All four have no forecast. The weakest that pass: limonite 1.5, cinnabar 1.6, gypsum 1.7 |

## What the checks taught, and the rule it led to

| Fault | Found by | Rule now |
|---|---|---|
| Latvia's iron was missing: one model had named it, and the map had dropped it with 10,753 of 24,529 places | The author | A sure word of one model counts half; a written source makes a place known |
| Rings round rich districts: a crowded region was lowered by a factor, its middle below its edges | Looking | A region keeps its best ground above a local limit |
| Plain discs round named places | Both readers | The better half of the rock round a place, and a small core |
| Rare ores as wide as iron | Both readers | At most 40 times the known ground. At 16 and 25 mercury was no better than chance; at 40 every metal that passed still passes |
| Straight seams, and blocks shaped like countries | Check 9, looking, then check 13 | Seams fade and are drawn wavy; patches shaped like a map are dropped. This hides the line. It does not tell which country's map is right |
| Check 13 looked one cell off the border and did not see edges that were only pushed aside | Looking | Looked at 50 km off; the mend works at 30 |
| Swelling and thinning made maps prettier and less true: copper fell from 3.9 to 2.3, gypsum from 10.8 to 2.8 | Check 2 | Only maps without a forecast swell, and coal inside its wide outlines. Soft round shapes on even rock are accepted in the others |
| Keeping the better half of widely named areas took mercury from 4.3 to 1.3 | Check 2 | Only in maps without a forecast |
| Check 2 took the chance of one metal for another, by an array number that is given again | Reading the code | The chance is remembered by the map's content |

A reader's "missing" is worth little: of 79 districts Gemini called missing, 71 were known ground on the map. Only "too much" and "wrong shape" are weighed.

**Ores without a forecast** (`NOT_FORETOLD` in `ores.py`): kaolin, saltpeter and vanadinite fail check 14, lapis has too few places. Bauxite and diamond pass it narrowly, but
both readers named their forecasts as faults twice (whole cratons of diamond, bauxite across the Sahara). Potash has none either: without two known places near, its rock makes nothing likely.
