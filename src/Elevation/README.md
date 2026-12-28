# Elevation

Game-free reads of Copernicus GLO-90 heights and baked corrections that remove modern dams and reservoir surfaces.
`Core/` holds `FineElevation`, `DamRemovalData` and `TileUnavailableException`, and the coarse heights and GLO-90 tile
code (`CoarseElevation`, `DemTiles`, `DemDownloader`, `DownloadFirst`, `Glo90Heights`, and `ReliefCells` and `LocalRelief` for `src/LowRelief`); the adapters
`EarthElevationSystem` and `EarthVerticalBootstrap` sit beside it. The sections below describe the fine heights and dam
corrections.

## What the player sees

GLO-90 supplies detailed land heights where the world uses it. Its smooth interpolation avoids grid-line creases;
dam-removal data lowers mapped dam walls and supplies valley heights beneath modern reservoirs. If a needed tile
cannot be fetched during a chunk pass, the unavailable-tile exception lets the caller defer that chunk.

## How, step by step

1. **Describe coverage** (`FineElevation.SourceHas`): use the supplied bitmap of one-degree squares to distinguish
   GLO-90 coverage from open sea. `FineElevation.SetFallback` restores squares saved as using built-in heights.
2. **Read or fetch a tile** (`FineElevation.TileAt`, `FineElevation.Load`): use the thread's last tile or the shared
   decoded-tile cache, otherwise read an `.egl` file. Check its square and dimensions, invoke the optional verification
   callback, apply `FineElevation.Dams` and then fill the deep canal cuts (`FineElevation.Cuts`, `data/canal-cuts-1.tsv`,
   decision 0146) before caching its heights. A missing tile can be fetched through the
   supplied callback when `FineElevation.FetchAllowed` is set.
3. **Handle unavailable heights** (`FineElevation.MarkFallback`): distinguish permanent fallback from fallback for
   this session. The source-availability and unavailable-tile callbacks decide whether to mark fallback or retry.
   `FineElevation.Generating` scopes permission to fetch; `FineElevation.ChunkPass` marks a chunk pass, where the
   unavailable callback may throw `TileUnavailableException` carrying the square's latitude and longitude.
4. **Sample** (`FineElevation.TryHeight`, `FineElevation.TrySmoothHeight`): return bilinear or bounded Catmull-Rom
   interpolation across tile edges. A square outside source coverage reads as zero metres; an unavailable or fallback
   square returns no fine height for the caller to replace with built-in heights. `FineElevation.TryHighest` searches
   grid points within a radius for summit placement.
5. **Apply dam corrections** (`DamRemovalData.Read`, `DamRemovalData.ApplyTo`): decode the indexed correction file,
   then replace the listed heights when a tile of the matching width is loaded. `DamRemovalData.LowerCourses` checks
   the river-course list's key and lowers eligible, unfixed stations to the file's levels; it never raises them.
6. **Manage the tile store** (`FineElevation.TileArrived`, `FineElevation.ApplyReplacements`): forget a missing tile
   when it arrives, and install staged release tiles before reading heights at session start. Replacements with
   different heights keep the old tile beside them. `FineElevation.SweepLeftovers` removes stale temporary and bad files.

## Data and limits

- Callers supply the tile folder and coverage bitmap. Tiles use GLO-90's three-arc-second grid; dam files contain
  per-square Brotli-compressed height replacements and river-course levels. `DamRemovalData.IsExpected` checks the
  pinned size and hash for the selected dam rules.
- `FineElevation.Version` is 5; smooth interpolation is bounded between neighbouring points. `DamRemovalData.NewestRules`
  is 4, and `DamRemovalData.RulesForCourses` selects compatible dam rules from the river-course rules.
- The decoded-tile cache begins at `FineElevation.Capacity` (24) and grows on recent reloads up to
  `FineElevation.MaxCapacity` (128), with a minimum capacity of four.
- `FineElevation.BuiltInOnly` makes a thread skip fine heights. `FineElevation.MissedReads` lets a caller detect reads
  that used built-in heights where generation would read GLO-90. This folder does not download tiles itself; callers
  provide the fetch, availability and verification callbacks.

## Files and checks

| File | Responsibility |
| --- | --- |
| `Core/FineElevation.cs` | Tile coverage, reads, caching, interpolation, fallback and thread scopes. |
| `Core/DamRemoval.cs` | Dam correction files, tile changes and compatible river-course levels. |
| `Core/TileUnavailableException.cs` | The unavailable square and failure message for a deferred chunk. |

`tests/ElevationTests` checks height sampling and tile behaviour; `tests/ColumnStoreTests` checks how tile-reading modes
interact with stored columns.
