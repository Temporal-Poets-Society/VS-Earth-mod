# Compiled comparison

Earth SU-0013, plan 13.4 / 13.9 point 2. This standalone .NET 8 tool decides whether two compiled Earth trees qualify for the restructure's **move tier**. It uses only the shared framework and does not run the game, a server, or `tools/Invoke-Ruler.ps1`.

## Commands

```powershell
dotnet build -c Release tests/Ruler/CompiledCompare
dotnet tests/Ruler/CompiledCompare/bin/Release/net8.0/CompiledCompare.dll compare `
  --base <base-dir> --candidate <candidate-dir> --out <report.txt> [--name <AssemblyFile>]
dotnet tests/Ruler/CompiledCompare/bin/Release/net8.0/CompiledCompare.dll selftest --work <empty-dir>
powershell -NoProfile -File tests/Ruler/CompiledCompare/Invoke-CompiledCompare.ps1 `
  -Base <commit> -Candidate <commit> -Out <empty-dir> [-Repo <root>] [-VintageStoryPath <dir>]
```

The default assembly name is `EarthMap.dll`. Each side needs that DLL, its `.pdb`, `compile-items.json` (the JSON from MSBuild `-getItem:Compile`), and `tree.txt` containing the absolute source-tree root. The wrapper refuses to run (exit 2) when `tests/Ruler/CompiledCompare` has uncommitted or untracked files, or when the running script differs from its copy in the ruler commit (`-Ruler`, default `HEAD`). It builds the comparer only from `git archive <ruler> tests/Ruler/CompiledCompare` (into `<Out>uler-src`) and records the ruler commit, the comparer DLL's SHA-256 and both sides' `EarthMap.dll` and `.pdb` SHA-256 in `manifest.txt` (reviewer finding 1). The comparer is built with the same import isolation as Earth (`-noautorsp`, no Directory.Build.* or user-location imports). With `-ComparerOnly`, it records the comparer hash and writes the manifest with exit code 0, skipping the Earth builds and comparison. `Invoke-CompiledCompare.Tests.ps1 -Ruler <commit> -Work <folder>` plants an ancestor `Directory.Build.props` (an extra compile item with `#error`) and `Directory.Build.targets` (an `Error` target) separately, each fatal on its own, and must pass. It creates detached worktrees, builds both sides with the ruler's `SkipPackage` and import-suppression flags, and removes the worktrees in `finally`. It writes `report.txt`, `manifest.txt`, and `SHA256SUMS`. Its default repository is the root containing this script; the default game path is `$env:APPDATA\Vintagestory`.

The build commands use the explicit default target `-t:Build` with `-getItem:Compile`: on the .NET 8 SDK, `-getItem` by itself evaluates and prints items without building the assembly.

## What counts as explained

V-R-Trees adds one exact resolved method identity map in `TreeBridgeMap.cs`:
`EarthMap.EarthTrees.LoadedTreesPostfix(WgenTreeSupplier)` → `EarthMap.PatchVanilla.LoadedTreesPostfix(WgenTreeSupplier)`,
returning `void`, with the supplier from VSEssentials 1.22.7.0. No other member, overload or game assembly version is
substituted. `selftest` checks the pair and five near misses. Metadata, bodies and their owning types still compare;
the new bridge and the extracted `EarthTrees.ReportCoverage` body require the narrow commit's named-method review.
This map grants no move-tier body allowance.
Run `dotnet run -c Release --no-restore --project tests/Ruler/CompiledCompare -- tree-map-selftest <EarthMap.dll>`
to check the map against a real resolved signature and prove a changed mapped body still fails.
The narrow tree read edits are individually reviewed: `Pick`'s `EarthWorldGen.Roads`/`RoadPass.TreesOff` read becomes
`IPassState.ICurrent.TreesOff(int,int)`, and its and `ColumnSiteAt`'s `Mod.Logger` read becomes
`IPassState.ICurrent.Logger`. These are explicit allowed-method edits, with no global operand substitution.

- **A — compile items:** items pair by source SHA-256 in occurrence order. Unpaired content is unexplained. Same-content path changes are `debug-paths`; paired-item index changes are `compile-order` only when D passes.
- **B — portable PDB:** documents pair by checksum. Path-only changes are `debug-paths`; unmatched documents, changed checksum metadata, sequence points, local scopes, variables, or constants are unexplained. Sequence-point documents are identified by checksum, never path.
- **C — assembly:** PE identity fields, assembly/module definitions and attributes, references, ordered manifest resources with content hashes, TypeDefs and all members, and IL are compared. Tokens resolve to full names, branches to instruction indices, and bodies include locals and exception regions. Roslyn member ordinals stay exact. Only compilation-global anonymous types/delegates use shape-based keys. TypeDef order and `<PrivateImplementationDetails>` member order can be `compile-order`; all other member order is exact. Debug-directory data and MVID are `debug-paths` only when B has no unexplained difference.
- **D — multi-file types:** each type's sequence-point documents are ordered by compile-item index. A changed relative fragment order is unexplained and reports the partial type and file order. C's member-order check reports the same fault independently.

`report.txt` starts with both assembly/PDB hashes and compile-item counts, has sections A–D, prints only the first differing IL line per method, and ends with exactly one of:

```text
RESULT identical
RESULT explained: <classes>
RESULT UNEXPLAINED <n>
```

That line also goes to stdout. Exit **0** means identical or explained only, **1** means an unexplained difference, and **2** means the comparison could not run (missing input, unreadable metadata, no items, or a build failure).

## Self-test cases

Fixture cases build against a common base ordered A, B, C, D, E, F, G. The `pid-order-veto` unit case compares in-memory models without a fixture build. Every case keeps `results/<case>/report.txt`:

| Case | Planted change | Required result |
| --- | --- | --- |
| `same` | same sources in another directory | identical |
| `rename` | C.cs moved to Sub/Lit2.cs | explained debug-paths |
| `reorder-plain` | D.cs moved and compiled first; both anonymous types renumber | explained compile-order and debug-paths |
| `reorder-partial` | B, A, C, D, E, F, G | unexplained; part D names Frag |
| `literal` | Lit.Value returns 43 instead of 42 | unexplained; names Lit.Value |
| `resource` | resource LogicalName changes | unexplained manifest-resource difference |
| `overflow` | overflow checking on | unexplained; `add.ovf` in `Frag::First` |
| `field-fragments` | two field-only partial fragments (E.cs, F.cs) swapped | unexplained `Fields` field order; the compile order lines unexplained too |
| `attribute` | `[Obsolete]` on `Lit::Value` | unexplained attribute |
| `const` | a const string's value changed, no IL reads it | unexplained constant blob |
| `debug-only` | only PathMap changed | explained debug-paths |
| `typeref-scope` | `Use::One` and `Use::Two` swap RefA/RefB aliases for `Shared.Thing` | unexplained IL; names the methods and both assembly scopes |
| `generic-attribute` | `[Mark(1)]` becomes `[Mark(2)]` on type and method generic parameters | unexplained attributes; names `Gen` and `Use::M` |
| `pid-order-veto` | `<PrivateImplementationDetails>` fields swapped in two models | returns false with one UNEXPLAINED line when compile order is disallowed; true with one explained compile-order line when allowed |

The self-test prints case, expected result, actual result, and PASS/FAIL. It exits 0 only when all fourteen pass.

## Scope and the owner's decisions

- This is only the compiled half of the move tier. The other half, `git diff -M100% --name-status` showing only R100
  renames, READMEs and path updates in build, test and tool files (never in `src`), is checked beside it (skill
  `restructure-proof`).
- "Compile-item order where no type's fragments span the moved files" is checked by its effect: the relative compile
  order of each multi-file type's fragment files (part D) must not change, and member order inside every type (part C)
  is exact. The same fragment order gives the same field-initialiser order and the same member ordinals, so a renamed
  fragment file that keeps its place among its siblings passes, and one that changes it fails.
- Roslyn's member ordinals are not normalised. On Earth, renaming `src/Core/GeothermalSiteFiles.cs` so that it compiles
  before `Geothermal.cs` turned `Geothermal+<SpringsBetween>d__14` into `d__34`: such a shift is the fault itself.

## What it does not see, and what it would wrongly refuse

Not compared: `ImplMap` (P/Invoke), `ExportedType`, `DeclSecurity`, the PDB's custom debug information (Source Link,
compilation options and metadata references, embedded source), and Win32 resources.

Real moves can be wrongly refused for C# 11 `file` types (their names carry a hash of the file path), a
`[CallerFilePath]` default argument (the path is compiled into the caller's IL), or two anonymous delegates whose
shape keys collide (`Metadata.cs` stops the comparison with exit 2). None of these occurs in Earth today. A grep
under `src` found no `file class`, `file struct`, `file record`, or `CallerFilePath` use.

An explained TypeDef order change changes the order returned by `Assembly.GetTypes()`. The game uses it to break
ties between mod systems with equal `ExecuteOrder` (`ModContainer.cs:614`). `EarthElevationSystem` and `EarthFauna`
are both 0.06. A move-tier record must therefore also quote `tools/ModSystemOrder` and `tools/Test-PatchOrder.ps1`
(D78 point 6).

## Shown on Earth

`baseline/su-0013-6` against: itself (`RESULT identical`); a commit moving `src/Core/AridHydrology.cs` to
`src/Hydrology/` (`RESULT explained: debug-paths, compile-order`); a commit renaming `src/Core/GeothermalSiteFiles.cs`
to `src/Core/AAGeothermalSiteFiles.cs` (`RESULT UNEXPLAINED 103`, part D: `partial type EarthMap.Core.Geothermal:
fragment order`, and part C's field and method order of `Geothermal`). Records in
`C:\VS mods\work\su-0013\ruler-tools\earth-{same,move,partial}`. After the review fixes (ruler `8c96e82b`) the move and the
partial reorder give the same results (`earth-move-v2`, `earth-partial-v2`).
