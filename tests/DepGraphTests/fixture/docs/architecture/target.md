# Fixture target (tests/DepGraphTests)

The layer check of `tools/DepGraph/Layers.cs` on the fixture tree. Not Earth's target. `DepGraphTests` checks what this
file gives, and changes copies of it to see each rule fire:
- three violations: `Plain2 -> Plain1` (explained, planted), `ConstUser -> FxConsts` (constants only, step C0), and
  `Mixed -> Adapter` (left unexplained);
- four problems: `Mixed` uses the game but is placed game-free; `Outer` is named in `contracts.md` but not listed;
  `Stray` sits in `src/Misc`, which is no mechanic's folder and not today's layout; `Mixed`'s two files are in two
  folders;
- one cycle across folders, `Left <-> Right`, listed; `FxConsts` sits in `src/Things` but belongs to `src/Other`
  (a legacy line); `Moved` and `Deep` are in place.

```layers
low  game-free
high game-free
wire game
```

```placement
namespace Fx
low   src/Things  Core.*
high  src/Things  Core.Plain1
high  src/Other   Core.FxConsts
low   src/Other   Core.Right
wire  src/Things  Adapter
```

```explained
Core.Plain2  Core.Plain1  T1  4  planted: a lower type using a higher one
Core.ConstUser  Core.FxConsts  C0  2  constants only
```

```uses
src/Things  src/Other
src/Other   src/Things
```

```cycles
T2  Core.Left,Core.Right  planted: a cycle across two folders
```

```legacy
src/Things/Core/Consts.cs  planted: FxConsts belongs to src/Other
```

```contracts
Core.FxModel  1  the fixture's reader
```
