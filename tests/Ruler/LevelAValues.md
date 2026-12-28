# Level A values

`levela-values` records exactly the values that level A hashes, in traversal order, including the column and place of each value. Record field kinds come by reflection from the measured `EarthMap.dll`; ecology and climate-map kinds come from the probe methods' return types. The recording is a streamed, little-endian GZip file (`<out>.values.gz`) with the run's level A text embedded in its header. Place-hash measures store the final hash as one `hash` value; all other measures store every value that feeds FNV-1a.

Run the ruler build beside the EarthMap.dll being measured:

```sh
dotnet EarthRuler.dll levela-values <mod folder> <store|-> <params .txt|.bin> <out .txt>
```

This is the `levela` run with the same `.txt`, `.sources`, `.pin`, and exit behaviour, plus `<out>.values.gz`. The `.txt` is byte-identical to `levela` for the same row and DLL. An unknown record field kind is an error naming the field; it is never guessed.

Compare two recordings:

```sh
dotnet EarthRuler.dll levela-diff <base .values.gz> <candidate .values.gz> <out folder> [--expect <file>]
```

The diff first checks that each recording reproduces its embedded level A measure hashes and counts. It then compares header text and reads the value records in lockstep, without realignment. It writes:

- `values-diff.txt`: every changed value, its measure and place, old and new values, and direction;
- `values-summary.txt`: changed/up/down/other counts per measure and place, sorted ordinal, then a total;
- `text-diff.txt`: differences in the non-measure level A header lines.

Exit 0 means no difference, 1 means a value, text, or structure difference, and 2 means the diff cannot run (unreadable or unknown recording, or `values do not reproduce level A`). A structural difference stops value comparison.

A fix declares its expected difference value by value: the exact expected `values-diff.txt`, passed as `--expect`
(reviewer finding 9). If the header text is expected to change, its exact `text ...` lines come first. An empty file
declares no difference. Exit 0 with `EXPECTED difference matches` means the actual `values-diff.txt` and text diff equal
the declaration line for line; otherwise the first mismatch is printed and the exit is 1. `values-summary.txt` is for
reading only: its counts would pass any changes of any size at any column of a place, so an expect file holding a
`summary`, `total` or any other line is refused (exit 2). The declaration is read whole before anything is written
and compared with each line as it is written
(the output is never read back); a declaration that is the same file as an input or output (by file identity, so links
and junctions count) or lies in the output folder is refused (exit 2); one run at a time may write an output folder
(a lock file). The declaration is opened once: its identity is checked through that handle, the snapshot is read from it,
and no one may write it until the run ends. `--expect` works only on Windows, where the identity checks run (the ruler's
pinned platform); elsewhere it is refused (exit 2). These checks guard against careless use and accidental aliasing, not
against a hostile process racing the tool (the threat model decided on 2 December 2026).

A structural difference (another column, another measure at that position, a value more or fewer) stops the comparison
there, and nothing after it is compared (reviewer finding 10). A fix that changes the structure is measured by level A's
hashes, and its structure change is declared separately.

Run the planted cases without an Earth model or data store:

```sh
dotnet EarthRuler.dll levela-diff-selftest <work folder>
```

The cases are `same`, `one-up` (one double by one ULP), `one-down` (one signed integer), `zero-sign`, `extra-value` (structure), `tampered` (the level A reproduction check), `expect-match`, `expect-mismatch`, `expect-is-output`, `expect-held-open`, `expect-reread-race`, `expect-hardlink`, `expect-junction`, `output-locked`, and `expect-summary-refused`. The self-test checks exit codes and exact output lines, prints a case/expected/got/PASS table, and exits 0 only when every case passes.

`tools/Invoke-Ruler.ps1` does not yet run these commands. Record each side by running `levela-values` with the ruler build beside that side's `EarthMap.dll`, then run `levela-diff` on the two recordings.

## Notes from the owner

- Level A itself is unchanged: on `release-2.1.3` (a quick row) with Earth `baseline/su-0013-6`, the ruler before this
  change (`levela`), after it (`levela`) and `levela-values` wrote the same file, SHA-256 `E9467A28...4753C8`, the value
  baseline `su-0013-1` holds for that row; `levela-diff` of the recording against itself: `RESULT same`. The recording is
  38 MB for that row and the measures took 22.1 s instead of 20.3 s. Records in
  `C:\VS mods\work\su-0013\ruler-tools\realrow`.
- While recording, the values are spooled uncompressed to a temporary file beside the output (several hundred MB on the
  1:10 rows, deleted when the run ends), because the header carries the level A lines, which exist only at the end.
- The diff compares one row's two recordings. Comparing every row of a matrix (and Invoke-Ruler running it) is for the
  fix window's first ruler change, after O2 has merged its changes to `tools/Invoke-Ruler.ps1`.
