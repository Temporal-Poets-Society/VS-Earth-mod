# tools/DepGraph

Earth's type graph as the compiler sees it (SU-0013 plan 5.2). It compiles `src` with Roslyn (the SDK's own copy) against
the game's DLLs, as `EarthMap.csproj` does, and reads the semantic model. Nothing is emitted and the mod is not touched.

```powershell
dotnet run -c Release --project tools\DepGraph -- <earth root> --out <folder> [--game <game folder>]
```

Output: `depgraph.json` (everything), `depgraph-report.md`, `rules-uses.tsv` (every read of a saved rules number with
file:line), `unused-members.tsv`. `tests/DepGraphTests` runs it on Earth and on its own fixture tree
(`tests/DepGraphTests/fixture`), and enforces `tests/DepGraphTests/ratchet.json`.

## What is enforced and what is not

Enforced by the ratchet: the largest cycles (types and lines, Core and the adapters), the types in cycles, the edges, layer
direction (no Core type uses an adapter type or the game, no partial type has parts on both sides), type sizes, unused
internal members, total lines. These come from the compiler's bindings and are exact for what they measure.

**Not enforced: the count of rules reads.** It is an inventory for the audit's table of rules numbers (plan 5.3), printed
as advisory. A static count cannot be exact in either direction: taking in every number computed from a rules number and
data counted 18,099 reads in 272 files, most of them terrain data (`TerrainModel.Column.Top`, `GeoPos.Lat`), while the
narrower rule used now misses real rules carriers. The audit checks the use of rules numbers by reading the code; this
number and `rules-uses.tsv` are a starting list, not the answer.

## Blind spots of the rules reads

What the flow (`RulesFlow.cs`) counts: reads of the saved int fields of `EarthParams` with a ProtoMember, of the members
of the rules-facts files (`depgraph.config.json`), and of values computed from them: a boolean or enum when any operand
depends on the rules (and a boolean through the conditions it is decided under, the body's own guards), a number only when
all its operands are rules values or constants. What it does not see:

- **Numbers mixed with data.** A number computed from a rules number and the terrain (a height, a width scaled by a rules
  switch) is not followed, nor is a number set under a rules condition (control dependence is followed for booleans only).
- **Members of plain structs.** Fields and properties of value types other than the facts types are not followed: a
  rules-decided write into a struct is counted where it is written, its later reads are not. So `SettleRules`' boolean
  flags, set from the rules in `src/Rivers/Core/ChunkSettler.cs` and read in `src/Rivers/Core/RiverSettling.cs`, are not counted beyond the
  assignment; moving a selector into a small struct lowers the count without removing the coupling.
- **Strings.** Only scalars (bool, numbers, enums, chars) and the facts types carry a dependency. A string chosen by the
  rules, such as `RiverFlowData.FileNameFor`'s file name (used in `src/EarthElevationSystem.cs`), is not followed.
- **Objects.** An object built from rules values (a `RiverNetwork` from its options) does not carry the dependency, or
  every read of the model would count.
- **Calls.** Earth's own methods are summarised once for all callers (context-insensitive): a helper whose result depends
  on a parameter that some caller feeds a rules value counts at every call.
- **Collections, tuples, ref and out, lambdas' returns, reflection and serialisation** are not followed.
- The guard scan for a boolean's control dependence stops at local functions and lambdas inside the body (it did not
  before the second Codex review; fixture `NotGuarded` in `tests/DepGraphTests/fixture`).

## Comparison graphs

The report also gives the same sources as three other graphs, to say where the numbers come from: compiler edges with
nested types folded into their outer type, name-based edges over top-level types, and name-based edges over file groups
(the Fable plan review's method, which gave 103 and 78).
