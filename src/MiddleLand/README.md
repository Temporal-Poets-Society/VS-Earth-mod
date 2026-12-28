# The land at the middle of the map

At every start the game makes, or loads, 7 by 7 land columns at the middle of the map before anyone can join: its worlds begin
there. Earth's don't, so nobody sees that land. In Earth worlds the game now does this for one column (SU-0022).

## What the player sees

A shorter start: about 9 seconds of a new world's with the whole pack, 5 to 6 of an existing one's (measured on 26 December 2026
at 1:25). Nothing else: the land is the same, and what is not made at the start is made when somebody comes there.

## The rule

**One column in place of 49** (`OneMiddleColumn`). `Ask` sets the game's number for the width of that land from 7 to 1 once the
world is known to be Earth's, just before the game makes the land. `PutBack` sets it back just after, and again when
the server ends, should the start have stopped in between.

- The number belongs to the whole process. In single player the next world opened may be another mod's, which wants its 49.
- It must be back before the world runs: `/serverconfig autosaveintervall` writes all these numbers to
  `servermagicnumbers.json`. Earth never writes that file.
- A width other than 7 is the owner's choice (`SpawnChunksWidth` in that file) and stays.

## Why one and not none

- The game keeps the middle column loaded for as long as the server runs, and Cylinder World looks for it to tell a new world whose
  start was cut short from one that has run.
- With nobody in, the game unloads the other 48 again, and each time collects all memory, 1 to 3 seconds with every thread
  waiting. A column it keeps brings no such stop.

## Who else could need that land

Nobody was found (26 December 2026). In the game the story places and the map's coordinates take the middle or the start
place as numbers only; the search for dry ground round the middle is for worlds from before game 1.20, and Earth's are from 1.22 on. Earth
sets its own start place (`src/Spawn`), and the game makes the land there when the first player comes, as before. In the 43 mods of the
play test's pack none reads that land.

## What it reads and changes

One number of the running server, the static field `SpawnChunksWidth` of the game's class MagicNum, looked up by name. If a game update
moves it, the log says so once and the game makes its 49. No setting, no saved field, no block.

## Tests

`tests/PatchVanillaTests/MiddleLandChecks.cs`, against the game's own class: 7 becomes 1 and comes back, an owner's width stays, and the
game still reads the number where it makes that land.
