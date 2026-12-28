# Busy servers

Keeps a server with many players running where the game's own server code stops it, throws a joining player out or lets
everyone wait: guards around six places of the game's chunk thread and save database (SU-0009, SU-0010, SU-0011, SU-0018,
EA-0433; decision 0140). They belong to Earth because Earth's columns, 1,024 blocks high at 1:10, take the chunk
thread far longer than the game's own and so bring these faults out. Only in Earth worlds, on the server's side.

## What the player sees

- Joining while the server saves no longer ends in a disconnect.
- A join, a respawn or a translocator into land nobody has made takes a few seconds, not a minute, and holds others up less.
- The save every five minutes doesn't fail several times in a row, each a freeze of about five seconds, while players
  join or jump; twenty such failures stopped the server.
- The land made is the same. In which order columns are made depended on timing before and still does.

## The rules

1. **One at a time in the save** (`DatabaseTurns`). The game's threads share one connection to the save. Most of its writes take
   a lock; of those used in play, reading a player, writing a player, reading one chunk and moving the half-made chunks don't. Inside another thread's
   transaction SQLite refuses them, which throws the player out. These take the same lock now. A write holds it for about 300
   chunks, some hundredths of a second.
2. **Paused means paused** (`HonestPause`). A server thread says it is paused until its first round after a pause has ended. If
   that round is long, the next save believes it and writes while the thread still changes chunks. A thread now
   takes the word back before each round, and doesn't begin a round once a pause is asked for.
3. **One load at a time, and it gives way** (`LoadTurns`). Land a player waits for (a join, a teleport) is made at once,
   before anything else, and the game makes all such land of the queue in one go, without looking whether the save asks for a
   pause. Now the thread makes one, then does its other work, then the next. When a pause is asked for, or the queue was
   emptied under it, it leaves the load and begins it again afterwards, once the main thread has put the finished columns in
   place; columns it has begun stay in the queue (since 1.23.0-pre.5; before, a pause emptied the queue). A queue emptied under the same load a fourth time is left to the game.
   A save's chunks are written by this same thread after the pause, so no load begins until they are: else a load that gave way
   went on first, and the save was whole only a minute later. That is one round's wait; a flag that
   stays set holds each load for a second, not for good.
4. **Only the land the load needs** (`LoadTurns.Needs`). During such a load the game moves every column of the queue on, for
   all players. A column is finished only when the ring around it is one step behind, so a load needs four rings, each a
   step less, and only these are made. If nothing moves for a second, the load goes on in the game's way. With several
   generation threads (`MaxWorldgenThreads`) the game's way stays.
5. **A request removes only itself** (`OwnQueueEntry`). A finished column takes its place out of the queue's index a little later, on
   the main thread. If the queue, being full, was emptied in between and the column was asked for again, it took out the
   new request's place, and the queue then no longer matched its index: in 1.22 the server crashed, in 1.23 it logs the whole queue.
6. **Room for the requests** (`RoomForRequests`). The game's queue holds 2,000 columns, seven players' worth at Earth's heights. When full it is
   emptied, and the server may stop. A dedicated server gets at least 20,000, unless its `servermagicnumbers.json` has more.

## What it reads and changes

It reads and changes only the running server: no setting, no saved field, no block. `BusyServer` starts it when an Earth world is
ready and takes it out when the server ends. The members of the game it needs are in `PatchVanilla.BusyServerTable`; one
that a game update changed turns off its rule alone, with a line in the log.

## Sources

The game's server code, 1.23.0-pre.5 (`ServerSystemSupplyChunks`, `ServerThread`, the pause in `ServerMain`,
`SQLiteDbConnectionv2`), and runs with 30-60 bot players (`backlog/media/EA-0413-measuring-plan-100-players.md`,
`backlog/media/SU-0010-jump-storm-2026-11-19.md` in the suite's folder).

## Tests

`tests/PatchVanillaTests/BusyServerChecks.cs`: each rule against the game's own classes, and that the fault is there without it.

## Limits

- Several generation threads (`MaxWorldgenThreads`) are not safe: six stopped a test server after 38 seconds, and the game still goes through its whole queue before it writes a save's land (SU-0020). The log says so at the start.
- A server short of the processor for everyone's new land stays short of it: this makes no land faster.
- If the game's authors mend a fault, take its rule out.
