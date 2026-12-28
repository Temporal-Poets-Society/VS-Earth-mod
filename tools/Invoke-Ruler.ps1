<#
.SYNOPSIS
(SU-0013 plan 7.1 and 7.2) Measures a candidate Earth with the ruler of another commit: the ruler (tests/Ruler, the matrix,
the tools) is built from -Ruler, only EarthMap.dll comes from -Candidate. Level A offline over matrix rows, or the live
check on a headless server (the server's own model against the one model builder's, same params).

.DESCRIPTION
1. Refuses a non-empty -Out. Fresh detached worktrees of -Ruler and -Candidate (one if they are the same commit) under -Out.
   Refuses to go on unless this script is the ruler commit's own tools/Invoke-Ruler.ps1 (path and SHA-256 in the manifest).
2. tools/Test-ProtectedPaths.ps1 of the ruler side on Ruler..Candidate when the candidate descends from the ruler: a ruler
   change in the candidate that is not alone in its commit and signed stops the run (exit 1), and so does any other exit
   than 0 (2: the ruler has no list). A candidate that does not descend from the ruler stops the run unless every
   protected path is the same in both trees, or the candidate is an ancestor of the ruler whose protected paths that its
   build reads (src/Probing, src/Root/EarthModelBuilder.cs, EarthMap.csproj, tools/package-earth.py) are the ruler's: a
   reference recorded from main with a ruler made after it (the weather ruler's from baseline/su-0013-2). On that route every
   commit from the candidate to the ruler is audited by Test-ProtectedPaths (signed and alone), whatever the two ends hold. The manifest says whether the probe's own sources (src/Probing,
   src/Root/EarthModelBuilder.cs, EarthMap.csproj) differ between the two, and lists the signed ruler changes.
3. Builds Earth in both worktrees (EarthMap.csproj, Release, SkipPackage: no packer of either tree runs), checks that the
   mod folder's EarthMap.dll is the compiler's own output (obj\Release), zips each mod folder itself (a server run's mod),
   builds the ruler from the ruler worktree against the ruler's own EarthMap.dll, then puts the candidate's EarthMap.dll
   beside the ruler (nothing else of the candidate).
4. -Level A: for each row (-Rows: matrix row names; -Params: params files, .txt or .bin) the ruler's level A lines from the
   candidate's mod folder and the data store, into -Out\levela\<row>.txt.
   -Level Missing: the missing-file test (dotnet EarthRuler.dll missing) of the candidate on -Rows (default new-earth and
   release-2.2.0): every file a short level A reads, hidden in turn, and every mod file served damaged, must fail the probe;
   tiles a sample and all at once on another thread. Part of the per-pushed-step tier (tests/Ruler/README.md).
   -Level Vegetation: once per candidate, offline tables, predicates, constants and first-use concurrency,
   into -Out\outputs\vegetation.txt. No rows, params, model, world or store; -Record and -Baseline as Climate.
   -Level Climate: once per candidate, the climate ruler's lines (dotnet EarthRuler.dll climate), into
   -Out\outputs\climate.txt. Offline, one thread, no rows, params, world or data store. -Baseline compares climate.txt
   after validating its SHA256SUMS entry; only the DLL identity line is excluded from value comparison.
   -Level Weather (the weather ruler, SU-0013 weather pilot, Fable W5): for each row (default: the quick rows and the
   weather tab rows, $WeatherRows) the ruler's weather lines (dotnet EarthRuler.dll weather): the weather model, storms,
   thunder, the weather role's functions and the data's weather readers over fixed places and times, from the
   candidate's mod folder and the data store, into -Out\outputs\<row>.weather.txt (with its .sources). Offline, no model
   is built, seconds a row.
   -Level Roads (the roads ruler, SU-0013 step R): for each row (default: the five new-earth scales,
   tab-earthRoadDensity-25 and tab-earthRoads-false, $RoadsRows) the ruler's roads lines (dotnet EarthRuler.dll roads): the
   road file, both road rules, the courses, bridges and World Map's read laid out as the pass's, over fixed places, from the
   candidate's mod folder and the data store, into -Out\outputs\<row>.roads.txt (with its .sources). A row whose world has
   roads and that laid, met or read nothing is the ruler's exit 1 (minimum activity), a failure. Offline, minutes a row.
   -Level Placement (the placement ruler, SU-0013 step P, target.md 18.12): for each row (default: new-earth, $PlacementRows)
   the ruler's placement lines (dotnet EarthRuler.dll placement): the works files through the works reader and the two
   footprint guards on a grid of boxes, with every deciding clause witnessed, into -Out\outputs\<row>.placement.txt (with
   its .sources). A world with roads lacking a witness is the ruler's exit 1. Offline, minutes a row.
   -Level K3: offline M2 springs plans and callback traces, M5 outline factory and complete settled columns,
   into <row>.k3.txt (K2 rows plus rules-RiverPoolLayout-10; new-earth already supplies 1:100 rivers/heads).
   -Level K2: offline column-store exactness, eight threads/two worlds, controlled counters, sea-cache corruption
   and 1/8-worker oracles, populated-clone isolation, into <row>.k2.txt (quick plus two K1 rows).
   -Level K1: offline terrain helpers, channels (one-worker child oracle), the 1318 coast memo on eight threads
   with two models, fans, straits and the metres-per-block fallback, into <row>.k1.txt (five rows by default).
   -Level Volcano (the volcano ruler, SU-0013 step Vo, target.md 16.6): for each row (default: the quick rows and
   release-2.0.0-1000) the candidate DLL's catalogues, geothermal activity, cones' ecology, every body's plan and interior
   and the ring dyke's witnesses, hashed by section and body.
   -Level Ground (the ground ruler, SU-0013 step O1): for each row (default: $GroundRows, exp-groundcolumns, release-2.0.0,
   new-earth-200, tab-earthGroundDepth-terrain, new-earth-10 (the 1:10 scale) and exp-groundcolumns at the depths terrain,
   linear2000 and log2000, and exp-groundcolumns-seamgutter with the seam gutter on) the ruler's ground lines (dotnet
   EarthRuler.dll ground): ground columns of rules 0, 2 and 3, ore layers, the deposit catalogue, plans and placement, real
   bauxite, heat maps and tuning, and the candidate's constants and optional defaults, from the candidate's mod folder and
   the data store, into -Out\outputs\<row>.ground.txt (with its .sources). The ruler's exit 3 (a required subcase that did
   not happen) and exit 1 (its case lists changed) are failures. Offline; the 1:10 row takes about half an hour.
   -World ground (SU-0013 O2; levels B and Live): the server makes the world of ground columns and ores instead of the
   play style's default: the Earth tab's rocks "groundcolumns" (ground columns, ore layers, regional geology, real
   bauxite), earth.json's ExperimentalGroundColumns and ExperimentalOreMaps on (the ore maps), and level B records the
   ground world's columns too (tests/Ruler/LevelB.cs GroundPlaces; every handler must be called there, and the vanilla
   handlers carrying Earth's postfixes must change a column), with the fork's Hydrate or Diedrate 2.5.8 (pinned by SHA-256), so Earth writes its aquifer data. The settings are
   the ruler's, never the candidate's. A level B baseline is of one world: a record of the
   ground world is replayed with -World ground.
   -World springs (SU-0013 K3, level B): the default 1:100 world except for the Earth tab's
   earthMountainSprings=streams and earthSurfacePonds=wetlands (SpringRules 2, PondRules 1). Decoration stays on and the
   default already supplies WaterTableRules 1, an active model, the stream-head file and wetland grid; no experimental rock,
   ore or Hydrate or Diedrate setting is added. --style earth (1:100) is forced and the temporary candidate zip carries the
   ruler's worldconfig.json, so every other choice is the ruler's too. Level B records the pinned head, seep, accepted-pond and refused-pond chunks,
   verifies the saved params and planner outputs, and requires positive placement and guard counts on record and replay.
   The offline `EarthRuler.dll springs-witnesses <mod> <store> <params>` mode finds and prints those pins (about 9 seconds).
   -Level Live: one headless server (tools/run_selftest.sh, the candidate's zip, Cylinder World, Hydrology, the ruler as a
   mod) makes a new world of -Style; the ruler writes the live model's and the offline model's level A; they must be equal.
5. manifest.txt: both commits, every DLL's SHA-256, the probe interface, the runtime, the processor count and DOTNET_
   variables, the store's manifest hash (the environment pin); SHA256SUMS of every output.
6. -Baseline <folder>: every output compared with the stored baseline's (its SHA256SUMS, whose own hash the manifest
   prints); any difference, missing or extra row is a failure, and the differing measure lines are listed. A row's .sources
   (the files read and the GLO-90 layers) is compared too, and with -Rows all every row of the baseline must be in the run.
   Rows are named by their params file; two -Params files of one name are refused. -Record <name>: the outputs become a new baseline in
   C:\VS mods\work\su-0013\baselines\<name> (refused if it exists).
Exit 0 when everything ran and matched, 1 on a difference or failure, 2 when data was missing (never a reference value).
A row Earth refuses or fails on with its data all there (the ruler's exit 3, an "error" value) is marked ERROR-ROW and is a
failure, so -Record refuses it, unless its matrix row carries the mark "refuses" (none does today).
-Parallel N runs N rows at once, each in its own process (the results do not depend on it; the full matrix takes about
3 hours on one, open land costing about 3.5 s of tile work per place).
-Variants also measures each row warm, in the opposite request order and under the de-DE and tr-TR cultures (the pin's
separate run): each must equal the row's own output. -Rows takes matrix row names, 'quick' (the per-commit tier) or 'all'.
-Workers 1 runs the ruler with one worker (DOTNET_PROCESSOR_COUNT=1); the default leaves the processor count as it is.
-RulerGame <game folder> (port step P0, design 2026-12-12 section 5): the game the ruler side is built against (the ruler
commit's own EarthMap.dll and EarthRuler); -VintageStoryPath stays the game the candidate is built against and every run
uses (VINTAGE_STORY). The default is -VintageStoryPath, one game for both as before. With two games and one commit the
candidate gets a worktree of its own, so each side is built against its own game.
-CylinderWorldZip <zip> -HydrologyZip <zip> (port step P3a): the companions every server level (Live, B, Saved) loads beside
Earth. Without them the newest cylinderworld-*.zip and hydrology-*.zip of the player's VintagestoryData\Mods are taken, but
only when the run's game is 1.22.x; on any other game a server level without both is refused before anything is built. A
level B record keeps both zips' SHA-256 (levelb\companions.txt; an older record's are read from its manifest-levelb.txt),
and a replay with other companions is refused unless -AllowOtherCompanions (the bridge: a 1.22 record replayed on 1.23).
-WorldFrom <Earth zip>|record (EA-0469): a level B replay in a world that the record's own build made, for a candidate whose
new worlds have newer rules. The zip must be the one the record's manifest names by SHA-256 and hold the EarthMap.dll its
levelb.txt names ('record': the path in that manifest). That build makes the land of the start and saves; the candidate loads
that save and replays the record there. So it runs with the old rules as a player's world does, by the save alone, and the
run shows two things: worlds made before keep their land, and a new world's changes come from its new rules. It fails if a
param of the record is not the run's, if a newer param is not off, if a recorded column lies in or beside land the old build
made, or if a recorded handler call is not made again. The decisions inside vanilla's handlers are compared but for those
in the old build's land (made.txt of its run: the game's start land), which the candidate finds there.

.EXAMPLE
powershell -File tools\Invoke-Ruler.ps1 -Ruler main -Candidate claude/weather-pilot -Rows release-2.2.0 -Baseline "C:\VS mods\work\su-0013\baselines\su-0013-1"
#>
param(
    [string]$Ruler = 'HEAD',
    [string]$Candidate = 'HEAD',
    [ValidateSet('A', 'Live', 'B', 'Saved', 'Missing', 'Weather', 'Roads', 'Ground', 'Volcano', 'Climate', 'Vegetation', 'Placement', 'K1', 'K2', 'K3')][string]$Level = 'A',
    [string[]]$Rows = @(),
    [string[]]$Params = @(),
    [string]$Out,
    [string]$Store = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [string]$Baseline,
    [string]$Record,
    [int]$Workers = 0,
    [string]$Style = 'earth',
    [ValidateSet('default', 'ground', 'regional', 'volcanic', 'springs')][string]$World = 'default',
    [string]$Repo,
    [string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [string]$RulerGame,
    [string]$CylinderWorldZip,
    [string]$HydrologyZip,
    [switch]$AllowOtherCompanions,
    [string]$WorldFrom,
    [switch]$Variants,
    [int]$Parallel = 1,
    [string]$ReleaseDir = 'C:\VS mods\Earth\release',
    [string[]]$Releases = @(),
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
# (Windows PowerShell 5.1 leaves $PSScriptRoot empty in an advanced script's parameter defaults)
if (-not $Repo) { $Repo = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path) }
# (gate 1 round 3, Fable C2) this script must be the ruler commit's own: checked once the ruler's tree is out
$selfPath = $MyInvocation.MyCommand.Path
# the weather ruler's rows when -Rows is not given: the releases and scales, and every weather option of the Earth tab
$WeatherRows = @('quick', 'tab-earthWeather-vanilla', 'tab-earthRainFrequency-0', 'tab-earthRainFrequency-3', 'tab-earthStormFrequency-0', 'tab-earthStormFrequency-5')
$BaselineRoot = 'C:\VS mods\work\su-0013\baselines'
# the roads ruler's rows when -Rows is not given: every scale with roads, a lower road density, and a world without roads
$RoadsRows = @('new-earth', 'new-earth-200', 'new-earth-50', 'new-earth-25', 'new-earth-10', 'tab-earthRoadDensity-25', 'tab-earthRoads-false')
$VolcanoRows = @('quick', 'release-2.0.0-1000')
# the placement ruler's row when -Rows is not given: the default world (it has roads, rivers, coasts and the works files)
$PlacementRows = @('new-earth')
$K1Rows = @('k1-coastfree-200', 'k1-streams-openland-25', 'k1-streams-openland-25-vanilla', 'new-earth-25', 'new-earth')
$K3Rows = @('quick', 'k1-coastfree-200', 'k1-streams-openland-25', 'rules-RiverPoolLayout-10')
$K2Rows = @('quick', 'k1-coastfree-200', 'k1-streams-openland-25')
# the ground ruler's rows when -Rows is not given: rules 0-2 columns, a 2.0.0 world, two scales (1:200 and 1:10, where ore
# rules 5's valley search meets its budget), tab-earthGroundDepth-terrain (ground columns off there, so it holds no depth
# choice and measures the default curve) and (SU-0013 O2) ground columns on at the other three depth choices, so the
# linear curves (terrain, linear2000) and log2000 run through the columns, the rounding and the ore plans; and (O2, Fable's
# g7) ground columns with the seam gutter on, so the gutter's edges and the rock sample's fallback beside them are measured
$GroundRows = @('exp-groundcolumns', 'release-2.0.0', 'new-earth-200', 'tab-earthGroundDepth-terrain', 'new-earth-10',
    'exp-groundcolumns-terrain', 'exp-groundcolumns-linear2000', 'exp-groundcolumns-log2000', 'exp-groundcolumns-seamgutter',
    'release-2.0.0-10', 'release-2.0.0-1000')
# (a list through powershell -File arrives as one string)
$Rows = @($Rows | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Params = @($Params | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Releases = @($Releases | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Level -in @('Climate', 'Vegetation') -and ($Rows.Count -gt 0 -or $Params.Count -gt 0)) { throw ($Level + ' takes no rows or params') }
if ($WorldFrom -and ($Level -ne 'B' -or -not $Baseline)) { Write-Host "refused: -WorldFrom is for a level B replay (-Level B -Baseline)"; exit 1 }
if ($World -ne 'default' -and $Level -notin @('B', 'Live')) { Write-Host "refused: -World is for levels B and Live"; exit 1 }
# (SU-0013 O2) the ground world's Hydrate or Diedrate: the ruler's pinned file, missing data when it is not there
$HodZip = 'C:\VS mods\forks\HydrateOrDiedrate\Releases\hydrateordiedrate_2.5.8.zip'
$HodSha = 'C99523E96D66FE38DCC87C3C30B4509ED7FCD1C18E1A80BD5DCAEC628CAC6449'
if ($World -in @('ground', 'volcanic') -and -not (Test-Path -LiteralPath $HodZip)) { Write-Host "MISSING: $HodZip (the ground world's Hydrate or Diedrate)"; exit 2 }
if ($World -in @('ground', 'volcanic') -and (Get-FileHash -Algorithm SHA256 -LiteralPath $HodZip).Hash -ne $HodSha) { Write-Host "MISSING: $HodZip is not the pinned file (SHA-256 $HodSha)"; exit 2 }
if (-not $Out) { $Out = Join-Path 'C:\VS mods\work\su-0013\ruler-runs' ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $Level) }
if ((Test-Path $Out) -and @(Get-ChildItem $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty"; exit 1 }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$manifest = Join-Path $Out 'manifest.txt'
function Say([string]$l) { Write-Host $l; Add-Content -Path $manifest -Value $l -Encoding UTF8 }
function Run([string]$exe, [string[]]$arguments, [string]$log) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & $exe @arguments *> $log
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code -ne 0) { Get-Content $log -Tail 20 | Write-Host; throw "$exe $($arguments -join ' ') failed ($code), log $log" }
}
function Sha([string]$f) { (Get-FileHash -Algorithm SHA256 -LiteralPath $f).Hash }
# (port P0) The game each side builds against: the ruler's (-RulerGame, else the candidate's) and the candidate's, which
# every run also uses; Split when they are two folders (then one commit still gets two worktrees, one per game).
function Get-BuildGames([string]$CandidateGame, [string]$RulerGame) {
    if (-not $CandidateGame) { throw 'no game folder for the candidate (-VintageStoryPath)' }
    if (-not $RulerGame) { $RulerGame = $CandidateGame }
    function Norm([string]$p) { [IO.Path]::GetFullPath($p).TrimEnd('\', '/') }
    $split = (Norm $CandidateGame) -ine (Norm $RulerGame)
    # (a hashtable: the build lines index it by side, $games[$side], which a PSCustomObject answers with nothing)
    return @{ ruler = $RulerGame; candidate = $CandidateGame; Split = $split }
}
# (port P0) A game folder's VintagestoryAPI.dll: assembly and file version, for the manifest.
function Get-GameApiVersion([string]$Game) {
    $api = Join-Path $Game 'VintagestoryAPI.dll'
    if (-not (Test-Path -LiteralPath $api)) { throw "no VintagestoryAPI.dll in the game folder $Game" }
    return "{0} (file {1})" -f [Reflection.AssemblyName]::GetAssemblyName($api).Version, [Diagnostics.FileVersionInfo]::GetVersionInfo($api).FileVersion
}
function Get-GameAssemblyVersion([string]$Game) {
    $api = Join-Path $Game 'VintagestoryAPI.dll'
    if (-not (Test-Path -LiteralPath $api)) { throw "no VintagestoryAPI.dll in the game folder $Game" }
    return [Reflection.AssemblyName]::GetAssemblyName($api).Version
}
# (port P3a) The Cylinder World and Hydrology zips a server run loads beside Earth: -CylinderWorldZip and -HydrologyZip, or,
# only when the run's game is 1.22.x, the newest of each in the player's Mods (the 1.22 builds the player plays with). On any
# other game a missing one refuses the run: the player's 1.22 Cylinder World does not start on 1.23.
function Get-Companions([Version]$GameVersion, [string]$CwZip, [string]$HyZip, [string]$PlayerMods) {
    $on122 = $GameVersion.Major -eq 1 -and $GameVersion.Minor -eq 22
    $result = @{}
    foreach ($c in @(@{ Key = 'cw'; Given = $CwZip; Filter = 'cylinderworld-*.zip'; Param = '-CylinderWorldZip' }, @{ Key = 'hy'; Given = $HyZip; Filter = 'hydrology-*.zip'; Param = '-HydrologyZip' })) {
        if ($c.Given) {
            if (-not (Test-Path -LiteralPath $c.Given -PathType Leaf)) { throw "$($c.Param) $($c.Given): no such file" }
            $result[$c.Key] = (Resolve-Path -LiteralPath $c.Given).Path
        }
        elseif ($on122) {
            $found = @(Get-ChildItem -LiteralPath $PlayerMods -Filter $c.Filter -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
            if ($found.Count -eq 0) { throw "no $($c.Filter) in ${PlayerMods}: give $($c.Param)" }
            $result[$c.Key] = $found[0].FullName
        }
        else { throw "the run's game is $GameVersion, not 1.22.x: give $($c.Param) (the player's Mods hold the 1.22 builds)" }
    }
    $result.Source = if ($CwZip -and $HyZip) { 'given' } elseif ($CwZip -or $HyZip) { 'given and the player''s Mods' } else { 'the player''s Mods (game 1.22.x)' }
    return $result
}
# (port P3a) Why a level B replay's companions are not its record's, or $null: the record's companions.txt (from P3a on), else
# the cylinder world and hydrology lines of the baseline's manifest-levelb.txt beside it; a record naming neither differs.
function Get-CompanionProblem([string]$LevelBDir, [string]$CwSha, [string]$HySha) {
    $rec = @{}
    $file = Join-Path $LevelBDir 'companions.txt'
    if (Test-Path -LiteralPath $file) {
        foreach ($l in Get-Content -LiteralPath $file) { if ($l -match '^(cylinderworld|hydrology) ([0-9A-F]{64})( |$)') { $rec[$Matches[1]] = $Matches[2] } }
    }
    else {
        $man = Join-Path (Split-Path -Parent $LevelBDir) 'manifest-levelb.txt'
        if (Test-Path -LiteralPath $man) {
            foreach ($l in Get-Content -LiteralPath $man) {
                if ($l -match '^cylinder world ([0-9A-F]{64}) ') { $rec.cylinderworld = $Matches[1] }
                elseif ($l -match '^hydrology\s+([0-9A-F]{64}) ') { $rec.hydrology = $Matches[1] }
            }
        }
    }
    $diff = @()
    if ($rec.cylinderworld -cne $CwSha) { $diff += "Cylinder World (record $(if ($rec.cylinderworld) { $rec.cylinderworld } else { 'unknown' }), this run $CwSha)" }
    if ($rec.hydrology -cne $HySha) { $diff += "Hydrology (record $(if ($rec.hydrology) { $rec.hydrology } else { 'unknown' }), this run $HySha)" }
    if ($diff.Count -eq 0) { return $null }
    return "the level B record was made with other companions: $($diff -join '; ')"
}
# (EA-0469, -WorldFrom) The "candidate zip" of a level B record's manifest: its SHA-256 and path, or $null.
function Get-RecordBuild([string]$LevelBDir) {
    $man = Join-Path (Split-Path -Parent $LevelBDir) 'manifest-levelb.txt'
    if (Test-Path -LiteralPath $man) {
        foreach ($l in Get-Content -LiteralPath $man) { if ($l -match '^candidate zip\s+([0-9A-F]{64}) (.+)$') { return [pscustomobject]@{ Sha256 = $Matches[1]; Path = $Matches[2].Trim() } } }
    }
    return $null
}
# (EA-0469) Why a zip is not the build a level B record was made with, or $null: its bytes are the manifest's, and its
# EarthMap.dll is the one levelb.txt names, which the record's SHA256SUMS covers (the manifest lies outside it).
function Get-RecordBuildProblem([string]$LevelBDir, [string]$Zip) {
    $rec = Get-RecordBuild $LevelBDir
    if (-not $rec) { return "the record's manifest-levelb.txt names no candidate zip" }
    if (-not (Test-Path -LiteralPath $Zip)) { return "there is no $Zip" }
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $Zip).Hash
    if ($sha -cne $rec.Sha256) { return "$Zip is not the record's build (its SHA-256 $sha, the manifest's $($rec.Sha256))" }
    $named = Select-String -LiteralPath (Join-Path $LevelBDir 'levelb.txt') -Pattern 'EarthMap\.dll sha256 ([0-9A-F]{64})' | Select-Object -First 1
    if (-not $named) { return "the record's levelb.txt names no EarthMap.dll" }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        $entry = $z.GetEntry('EarthMap.dll')
        if (-not $entry) { return "$Zip holds no EarthMap.dll" }
        $s = $entry.Open(); $h = [Security.Cryptography.SHA256]::Create()
        try { $dll = [BitConverter]::ToString($h.ComputeHash($s)).Replace('-', '') } finally { $s.Dispose(); $h.Dispose() }
    }
    finally { $z.Dispose() }
    if ($dll -cne $named.Matches[0].Groups[1].Value) { return "the EarthMap.dll in $Zip is not the one the record was made with ($dll, the record's $($named.Matches[0].Groups[1].Value))" }
    return $null
}
# (EA-0469) Why the land an old build made may reach a recorded column, or $null: made.txt lists its columns (the create step:
# the game's start land and the start's); a recorded column and what grows into it lie closer than $Clear to none.
function Get-OldWorldProblem([string]$Made, [string]$Columns, [int]$Clear = 5) {
    $list = @(if (Test-Path -LiteralPath $Made) { Get-Content -LiteralPath $Made })
    if (-not $list.Count) { return 'the old build listed no land (made.txt)' }
    $land = @{}
    foreach ($l in $list) { if ($l -notmatch '^-?\d+ -?\d+$') { return "made.txt holds '$l'" }; $land[$l] = $true }
    foreach ($l in Get-Content -LiteralPath $Columns) {
        $a = $l -split ' ', 3
        foreach ($dx in (1 - $Clear)..($Clear - 1)) { foreach ($dz in (1 - $Clear)..($Clear - 1)) {
            if ($land.ContainsKey("$([int]$a[0] + $dx) $([int]$a[1] + $dz)")) { return "the recorded column $l lies within $Clear chunks of land the old build made ($([int]$a[0] + $dx) $([int]$a[1] + $dz))" }
        } }
    }
    return $null
}
# (EA-0469) A run's params against its record's, every line: how many hold, the ones only the run has (rules newer than the
# record's build), and what is wrong: a param of the record that is missing or differs, or a newer one that is not off (0). A
# param with several values has a line for each, in their order (Zones).
function Compare-OldParams([string]$Record, [string]$Run) {
    function Read-Params([string]$File) { $p = [ordered]@{}; foreach ($l in Get-Content -LiteralPath $File) { $k, $v = $l -split '=', 2; if (-not $p.Contains($k)) { $p[$k] = @() }; $p[$k] += $v }; return $p }
    $was = Read-Params $Record; $now = Read-Params $Run; $held = 0; $wrong = @()
    foreach ($k in $was.Keys) {
        if ($now.Contains($k) -and ($now[$k] -join "`n") -ceq ($was[$k] -join "`n")) { $held++ } else { $wrong += "$k is $(if ($now.Contains($k)) { $now[$k] -join ', ' } else { 'missing' }), the record's $($was[$k] -join ', ')" }
    }
    $newer = @($now.Keys | Where-Object { -not $was.Contains($_) } | Sort-Object)
    foreach ($k in $newer) { if (($now[$k] -join ', ') -cne 'i:0') { $wrong += "$k, newer than the record, is $($now[$k] -join ', ') and not off" } }
    return [pscustomobject]@{ Held = $held; Newer = $newer; Wrong = $wrong }
}
# (EA-0355) The ring a release's new columns are compared with: on game 1.22 the release's own; on another game, which the
# releases do not run on, that game's last reference, ring-<major.minor>-<n>-r<ring>.txt. Each is written by EarthRuler.dll
# saved-rings with a .proof.txt naming it and the ring before it by SHA-256, back to the release's own. Problem: why there is
# none; File is still given when the candidate's ring can be made (for saved-rings), $null when the fixture itself is missing.
function Get-SavedReference([Version]$GameVersion, [string]$Dir, [int]$Ring) {
    $last = Join-Path $Dir "ring-release-r$Ring.txt"
    if ($GameVersion.Major -eq 1 -and $GameVersion.Minor -eq 22) { return @{ File = $last; Name = "the release's"; Problem = $null } }
    $game = "$($GameVersion.Major).$($GameVersion.Minor)"
    foreach ($f in (Join-Path $Dir 'earthtest.vcdbs'), $last) {
        if (-not (Test-Path -LiteralPath $f)) { return @{ File = $null; Name = $null; Problem = "no $f, which only the release makes, on game 1.22" } }
    }
    for ($n = 1; Test-Path -LiteralPath (Join-Path $Dir "ring-$game-$n-r$Ring.txt"); $n++) {
        $file = Join-Path $Dir "ring-$game-$n-r$Ring.txt"
        $proof = @(Get-Content -LiteralPath (Join-Path $Dir "ring-$game-$n-r$Ring.proof.txt") -ErrorAction SilentlyContinue)
        foreach ($l in "from $(Split-Path -Leaf $last) $(Sha $last)", "to $(Split-Path -Leaf $file) $(Sha $file)") {
            if ($proof -cnotcontains $l) { return @{ File = $last; Name = $null; Problem = "$file has no proof beside it that says '$l'" } }
        }
        $last = $file
    }
    if ($n -eq 1) { return @{ File = $last; Name = $null; Problem = "no reference ring for game $game (ring-$game-1-r$Ring.txt in $Dir): make it with EarthRuler.dll saved-rings from this run's outputs (tests\Ruler\README.md)" } }
    return @{ File = $last; Name = "the $game reference's ($(Split-Path -Leaf $last))"; Problem = $null }
}
# The columns two rings differ in (their lines but the first, which names the spawn).
function Compare-SavedRing([string]$Reference, [string]$Got) {
    Compare-Object @(Get-Content -LiteralPath $Reference | Select-Object -Skip 1) @(Get-Content -LiteralPath $Got | Select-Object -Skip 1)
}
function GitOut([string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = & git -C $Repo @a 2>$null; $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code -ne 0) { throw "git $($a -join ' ') failed" }; return $o
}
# (SU-0013 P-D, target.md 17.7 and 18.12 item 7) the data files P-D adds, pinned: P's three tables and L's stone lists, each
# with the SHA-256 of the file as P-D-Data (9717c78c) commits it. The first signed ruler commit after P-D's merge records
# them in a baseline and takes this out (plan 13.10 point 3).
function Get-PinnedDataFiles {
    return @(
        @{ File = 'known-summits-1.tsv'; Sha256 = '7AC39C7ACF3D397723CBAE8ED7D8FFABCB7CD63152278B726A8B0327EE065F8A' },
        @{ File = 'spawn-regions-1.tsv'; Sha256 = '1774D7D1E5A417A4915DD1067AAEEFDCD9EE3846FDFA9C345F764FE4FD208264' },
        @{ File = 'spawn-anchors-1.tsv'; Sha256 = 'C4D10C22F7376DA3F0147B13BBDA833E573A55145975E84BF9F545AFBC6E9512' },
        @{ File = 'stone-recolour-1.tsv'; Sha256 = '88CC5E1FCEC45130FEAA3424C79129D12C1FD2E552B400E9ED4EFBB437A91353' }
    )
}
# (SU-0013 K3, data-plan.md K3-Ep) K3's three data files, pinned to their committed bytes at K3-D (d6b9fe1d).
# The first signed ruler commit after batch 4's merge records them in a baseline and takes this out.
function Get-PinnedK3Files {
    return @(
        @{ File = 'water-catalogue-1.tsv'; Sha256 = '2462B7AED396DD2BD9DCF893A49BD6FD929BF6F2C4B769489CB07EB886BAA939' },
        @{ File = 'river-deltas-1.tsv'; Sha256 = '6B9AD73FE6A20008940AB60509F3AB769A8B8F316D58588BC88026B3F121A900' },
        @{ File = 'lake-area-depths-1.tsv'; Sha256 = '85F6416087FFBBF2A643E4A9AFB1E0A71682DE49457B0EFE5339E7707FD73F5B' }
    )
}
# (SU-0013 V-R-Resources, target.md 20.4) V's five vegetation tables, pinned to their committed bytes at V-Data (f5ad9cd0).
# The first signed ruler commit after batch 5's merge records them in a baseline and takes this out.
function Get-PinnedVFiles {
    return @(
        @{ File = 'tree-eive-regions-1.tsv'; Sha256 = '3E80D8393D9ECEF3C4777DD3EA19CD3877E8483333842AB13B76AE9D5A044DE6' },
        @{ File = 'tree-legacy-groups-1.tsv'; Sha256 = 'F92CE43D70D2A3726AFF88BBB54799DC983480D239841FD8E9101A64D99B137D' },
        @{ File = 'tree-forest-mixes-1.tsv'; Sha256 = '6A813A430A53664F4A421353B6D6DB357721635FC61086AC747FBB6D4E1645BC' },
        @{ File = 'tree-desert-taxa-1.tsv'; Sha256 = '3437865AB426328851A3AC7B12125BA9C8C9A261DCD577C9DC64B9E63DB50D2F' },
        @{ File = 'site-soil-lists-1.tsv'; Sha256 = 'D42B58AFC7901F2CA901F640B6B445491A87FEC74D4EC74E352845E01551E152' }
    )
}
# A candidate's EarthMap.csproj may lack any of the whole groups (P-D's four, K3's three, V's five), each line added once, whole
# (with its four leading spaces), in any order. Only an added group's files must all be absent at the candidate.
function Test-ResourceAllowance([string]$Repo, [string]$Candidate, [string]$Ruler, [ref]$AllowedGroups) {
    if ($AllowedGroups) { $AllowedGroups.Value = $null }
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $diff = @(& git -C $Repo diff --unified=0 $Candidate $Ruler -- EarthMap.csproj 2>$null)
    $diffCode = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($diffCode -ne 0) { return $false }
    $added = [System.Collections.Generic.List[string]]::new(); $removed = 0; $inHunk = $false
    foreach ($line in $diff) {
        if ($line.StartsWith('@@')) { $inHunk = $true; continue }
        if (-not $inHunk) { continue }
        if ($line.StartsWith('+')) { $added.Add(($line.Substring(1) -replace "`r$", '')) }
        elseif ($line.StartsWith('-')) { $removed++ }
    }
    if ($removed -ne 0 -or $added.Count -eq 0) { return $false }
    $groups = @(
        @{ Name = "P-D's four"; Files = @(Get-PinnedDataFiles) },
        @{ Name = "K3's three"; Files = @(Get-PinnedK3Files) },
        @{ Name = "V's five"; Files = @(Get-PinnedVFiles) }
    )
    $allowed = [System.Collections.Generic.List[string]]::new(); $pinned = @()
    foreach ($group in $groups) {
        $lines = @($group.Files | ForEach-Object { '    <EmbeddedResource Include="data\' + $_.File + '" LogicalName="EarthMap.' + $_.File + '" />' })
        if (-not ($added | Where-Object { $lines -ccontains $_ })) { continue }
        foreach ($line in $lines) {
            $at = $added.IndexOf($line)
            if ($at -lt 0) { return $false }
            $added.RemoveAt($at)
        }
        $allowed.Add($group.Name); $pinned += $group.Files
    }
    if ($added.Count -ne 0) { return $false }
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $present = $false
    foreach ($p in $pinned) {
        & git -C $Repo cat-file -e "${Candidate}:data/$($p.File)" 2>$null
        if ($LASTEXITCODE -eq 0) { $present = $true }
    }
    $ErrorActionPreference = $prev
    if ($present) { return $false }
    if ($AllowedGroups) { $AllowedGroups.Value = $allowed -join ' and ' }
    return $true
}
# Vo's two data files, as Vo (su-0013-9) embeds them. Every base since su-0013-9 embeds them, so only a level A pin needs
# them: level A's baseline su-0013-1 was recorded before Vo.
function Get-PinnedVoFiles {
    return @(
        @{ File = 'holocene-cones-1.tsv'; Sha256 = 'D43C27311C0132D679C74D2C55FEBD3C6EBDA03F12E6C10A61D3B41C145D17B4' },
        @{ File = 'lava-lakes-1.tsv'; Sha256 = 'EB00A414639DA8CD130D48278F85EBACA4FF5458D48551943C87048F53849570' }
    )
}
# A level A row's .pin must add Vo's two and P-D's four where the baseline holds none of that group. K3's three and V's five
# may each all be added or all absent where the baseline holds none of that group. Each added line occurs once, whole; every other line, including a
# group's lines already held by the baseline, must stay the same and in the same order.
function Test-PinAllowance([string[]]$Baseline, [string[]]$Candidate) {
    $baselineLines = @($Baseline | ForEach-Object { $_ -replace "`r$", '' })
    $groups = @(
        @{ Files = @(Get-PinnedVoFiles); Optional = $false },
        @{ Files = @(Get-PinnedDataFiles); Optional = $false },
        @{ Files = @(Get-PinnedK3Files); Optional = $true },
        @{ Files = @(Get-PinnedVFiles); Optional = $true }
    )
    $remaining = [System.Collections.Generic.List[string]]::new()
    foreach ($line in @($Candidate | ForEach-Object { $_ -replace "`r$", '' })) { $remaining.Add($line) }
    foreach ($group in $groups) {
        $lines = @($group.Files | ForEach-Object { "resource EarthMap.$($_.File) $($_.Sha256)" })
        if ($baselineLines | Where-Object { $lines -ccontains $_ }) { continue }
        if ($group.Optional -and -not ($remaining | Where-Object { $lines -ccontains $_ })) { continue }
        foreach ($line in $lines) {
            $at = $remaining.IndexOf($line)
            if ($at -lt 0) { return $false }
            $remaining.RemoveAt($at)
        }
    }
    if ($remaining.Count -ne $baselineLines.Count) { return $false }
    for ($i = 0; $i -lt $baselineLines.Count; $i++) {
        if ($remaining[$i] -cne $baselineLines[$i]) { return $false }
    }
    return $true
}
# (EA-0275) What a baseline lacks to be compared with: level Saved needs saved\SHA256SUMS and each measured release's
# saved-<version>.messages.txt, the bytes it names; level Live needs live-<style>.levela.txt in its SHA256SUMS. $null when
# it can be compared (a missing record read as empty failed every message, or made the live row NEW).
function Get-SavedBaselineProblem([string]$Baseline, [string[]]$Versions) {
    $sums = Join-Path $Baseline 'saved\SHA256SUMS'
    if (-not (Test-Path -LiteralPath $sums)) { return "cannot compare: the baseline $Baseline has no saved record (saved\SHA256SUMS); run level Saved without -Baseline, or record one with -Record" }
    $want = @{}
    foreach ($l in Get-Content -LiteralPath $sums) { $parts = $l -split '  ', 2; if ($parts.Count -eq 2) { $want[$parts[1]] = $parts[0] } }
    foreach ($v in $Versions) {
        $name = "saved-$v.messages.txt"
        if (-not $want.ContainsKey($name)) { return "cannot compare: the baseline's saved record has no $name (a record from before every release's messages file was written, empty or not, lacks one: record it again with -Record)" }
        $file = Join-Path $Baseline "saved\$name"
        if (-not (Test-Path -LiteralPath $file) -or (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash -ne $want[$name]) { return "the baseline's saved\$name is not the bytes its SHA256SUMS names" }
    }
    return $null
}
function Get-LiveBaselineProblem([string]$Baseline, [string]$Style) {
    $row = "live-$Style.levela.txt"
    $sums = Join-Path $Baseline 'SHA256SUMS'
    if (-not (Test-Path -LiteralPath $sums) -or -not @(Get-Content -LiteralPath $sums | Where-Object { ($_ -split '  ', 2)[1] -ceq $row }).Count) {
        return "cannot compare: the baseline $Baseline has no live record ($row in its SHA256SUMS); run level Live without -Baseline, or record one with -Record"
    }
    return $null
}
# (level B 18, EA-0325) Why a level B record is not the ruler's version ($LevelBSource: the ruler's tests\Ruler\LevelB.cs), or
# $null: its levelb.txt must begin "levelb <Version> record", or (level B 20, port P0) name a version from the source's
# OldestReplayable up to Version.
function Get-LevelBRecordProblem([string]$RecordDir, [string]$LevelBSource) {
    $m = Select-String -LiteralPath $LevelBSource -Pattern '^\s*public const int Version = (\d+);' | Select-Object -First 1
    if (-not $m) { return "the ruler's $LevelBSource has no 'public const int Version'" }
    $top = [int]$m.Matches[0].Groups[1].Value
    $o = Select-String -LiteralPath $LevelBSource -Pattern '^\s*public const int OldestReplayable = (\d+);' | Select-Object -First 1
    $oldest = if ($o) { [int]$o.Matches[0].Groups[1].Value } else { $top }
    $report = Join-Path $RecordDir 'levelb.txt'
    $head = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -TotalCount 1 } else { '(no levelb.txt)' }
    foreach ($v in $oldest..$top) { if ($head -ceq "levelb $v record") { return $null } }
    return "the level B record is '$head'; this ruler replays 'levelb $top record'$(if ($oldest -lt $top) { " (or levels B $oldest to $($top - 1))" }) only: record it again with this ruler"
}
# One headless server run (tools/run_selftest.sh in Git Bash, a data folder of its own under -Out): the given Earth zip,
# the settled companions (Get-Companions: Cylinder World and Hydrology), the ruler as a mod, the given EARTH_RULER_ variables; -SaveIn: a
# saved world to load instead of making a new one; -SaveOut: where the world is copied after the server stopped. Returns
# the server log's path ($Out\<name>-server-main.log). Downloads are off (a missing file fails the run).
function RunServer([string]$name, [string]$earthZip, [hashtable]$vars, [string]$saveIn, [string]$saveOut) {
    $bash = @('C:\Program Files\Git\bin\bash.exe', (Get-Command bash -ErrorAction SilentlyContinue).Source) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    $server = Join-Path $Out "server-$name"
    $keys = @('TESTSERVER', 'EARTH_ZIP', 'CW_ZIP', 'HYDRO_ZIP', 'EXTRA_MODS', 'SELFTEST', 'PORT', 'EARTH_DATA', 'EARTH_RULER_OUT', 'EARTH_RULER_MOD', 'EARTH_RULER_RUN_ID',
        'EARTH_RULER_LIVE', 'EARTH_RULER_LEVELB', 'EARTH_RULER_LEVELB_DIR', 'EARTH_RULER_LEVELB_WORLD', 'EARTH_RULER_LEVELB_OLDLAND', 'EARTH_RULER_CREATE', 'EARTH_RULER_RING', 'EARTH_CONFIG', 'NO_MODEL_CACHE')
    $saved = @{}
    foreach ($k in $keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k) }
    $log = Join-Path $Out "$name-server-main.log"
    try {
        function Fwd([string]$p) { $p.Replace('\', '/') }
        foreach ($k in $keys) { [Environment]::SetEnvironmentVariable($k, $null) }
        $env:EARTH_RULER_LEVELB_WORLD = $World.ToLowerInvariant()
        $env:TESTSERVER = Fwd $server; $env:EARTH_ZIP = Fwd $earthZip; $env:CW_ZIP = Fwd $script:cw; $env:HYDRO_ZIP = Fwd $script:hy
        $env:EXTRA_MODS = Fwd $script:rulerZip; $env:SELFTEST = '{"Enabled": false}'; $env:PORT = "$(Get-Random -Minimum 42100 -Maximum 42900)"
        $env:EARTH_DATA = Fwd $Store
        # (gate 1 round 3, Codex 6) no model cache: not copied into the server's data, and switched off in its earth.json
        $env:NO_MODEL_CACHE = '1'; $env:EARTH_CONFIG = '{"ModelCache": false}'
        # (SU-0013 O2) the world of ground columns and ores: the experimental switches on, the Earth tab's rocks below
        $earthArg = ''
        if ($World -in @('ground', 'volcanic')) {
            $env:EARTH_CONFIG = '{"ModelCache": false, "ExperimentalGroundColumns": true, "ExperimentalOreMaps": true}'
            $earthArg = ' --earth "earthRocks=groundcolumns"'
            # Hydrate or Diedrate (the suite's fork's release): Earth writes its aquifer data (EarthWaterTable, contract row 13)
            $env:EXTRA_MODS = (Fwd $script:rulerZip) + ';' + (Fwd $HodZip)
        }
        elseif ($World -eq 'regional') {
            # (SU-0013 O2) regional rock without ground columns, vanilla's deposits with real bauxite (the tab's defaults):
            # the bauxite pass and the cover pass run only in such a world
            $earthArg = ' --earth "earthRocks=regional"'
        }
        elseif ($World -eq 'springs') {
            # (SU-0013 K3) otherwise the default world: decoration and the default water-table rules stay on
            # single quotes: Windows PowerShell drops the inner double quotes passing this to bash, and the ';' then ends the command
            $earthArg = " --earth 'earthMountainSprings=streams;earthSurfacePonds=wetlands'"
        }
        foreach ($k in $vars.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$vars[$k]) }
        $keepArg = ''
        if ($saveIn) {
            New-Item -ItemType Directory -Force (Join-Path $server 'Saves') | Out-Null
            Copy-Item $saveIn (Join-Path $server 'Saves\earthtest.vcdbs')
            $keepArg = ' --keep'
        }
        $runStyle = if ($World -eq 'volcanic') { 'earth-25' } elseif ($World -eq 'springs') { 'earth' } else { $Style }
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & $bash -lc ("cd '{0}' && tools/run_selftest.sh --style {1}{2}{3}" -f (Fwd $script:trees.ruler), $runStyle, $keepArg, $earthArg) *> (Join-Path $Out "$name-server-run.log")
        $ErrorActionPreference = $prev
    }
    finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
        Copy-Item (Join-Path $server 'Logs\server-main.log') $log -ErrorAction SilentlyContinue
        if ($saveOut -and (Test-Path (Join-Path $server 'Saves\earthtest.vcdbs'))) {
            New-Item -ItemType Directory -Force (Split-Path $saveOut) | Out-Null
            Copy-Item (Join-Path $server 'Saves\earthtest.vcdbs') $saveOut
        }
        $junction = Join-Path $server 'ModData\earth\glo90'
        if (Test-Path $junction) { cmd /c rmdir "$junction" | Out-Null }
        if (-not $Keep -and -not (Test-Path $junction)) { Remove-Item -Recurse -Force $server -ErrorAction SilentlyContinue }
    }
    return $log
}

# The Earth warning and error lines of a server log, without their time stamps (for comparing two loads of one save).
function EarthMessages([string]$log) {
    if (-not (Test-Path $log)) { return @('no log') }
    @(Get-Content $log | Where-Object { $_ -match '\[(Warning|Error)\]' -and $_ -match '\[earth\]|Earth' } | ForEach-Object { $_ -replace '^\S+ \S+ ', '' })
}
# (fix window) A messages file, written even when there are none: an empty pipeline into Set-Content writes no file, so a
# record of message-less worlds lacked theirs and was refused as incomplete.
function Write-Messages([string[]]$Lines, [string]$Path) {
    if (@($Lines).Count) { $Lines | Set-Content -LiteralPath $Path -Encoding utf8 }
    else { New-Item -ItemType File -Force -Path $Path | Out-Null }
}
$rulerSha = (GitOut @('rev-parse', '--verify', "$Ruler^{commit}")) | Select-Object -First 1
$candSha = (GitOut @('rev-parse', '--verify', "$Candidate^{commit}")) | Select-Object -First 1
Say "ruler run $Out"
if ($World -in @('ground', 'volcanic')) { Say "world     $World (the ruler's $World world: levels B and Live); hydrate or diedrate $HodSha $HodZip" }
elseif ($World -eq 'regional') { Say "world     $World (the ruler's regional-rock world: levels B and Live)" }
elseif ($World -eq 'springs') { Say "world     springs (the ruler's default 1:100 world with earthMountainSprings=streams and earthSurfacePonds=wetlands: levels B and Live)" }
if ($World -eq 'volcanic') { Say "world     volcanic runs tools/run_selftest.sh --style earth-25 (1:25), whatever -Style says ($Style)" }
if ($World -eq 'springs') { Say "world     springs runs tools/run_selftest.sh --style earth (1:100), whatever -Style says ($Style); the candidate package carries the ruler's worldconfig.json" }
Say "ruler     $rulerSha ($Ruler)"
Say "candidate $candSha ($Candidate)"
$trees = @{ ruler = Join-Path $Out 'ruler-tree'; candidate = Join-Path $Out 'candidate-tree' }
$failed = 0; $missing = 0
try {
    $games = Get-BuildGames $VintageStoryPath $RulerGame
    Say "game      ruler side built against $($games.ruler): VintagestoryAPI $(Get-GameApiVersion $games.ruler)"
    Say "game      candidate side built against, and every run on, $($games.candidate): VintagestoryAPI $(Get-GameApiVersion $games.candidate)$(if ($games.Split) { ' (two games: -RulerGame)' } else { '' })"
    # (port P3a) every server level's companions, settled before anything is built: refused on another game than 1.22.x
    # without both zips
    if ($Level -in @('Live', 'B', 'Saved')) {
        $companions = Get-Companions (Get-GameAssemblyVersion $games.candidate) $CylinderWorldZip $HydrologyZip (Join-Path $env:APPDATA 'VintagestoryData\Mods')
        $script:cw = $companions.cw; $script:hy = $companions.hy
    }
    Run git @('-C', $Repo, 'worktree', 'add', '--detach', $trees.ruler, $rulerSha) (Join-Path $Out 'worktree-ruler.log')
    if ($candSha -eq $rulerSha -and -not $games.Split) { $trees.candidate = $trees.ruler }
    else { Run git @('-C', $Repo, 'worktree', 'add', '--detach', $trees.candidate, $candSha) (Join-Path $Out 'worktree-candidate.log') }
    # the script that runs is the ruler's own (another commit's copy would measure with its own rules): fail closed
    $own = Join-Path $trees.ruler 'tools\Invoke-Ruler.ps1'
    Say "script $selfPath sha256 $(Sha $selfPath)"
    if ((Sha $selfPath) -ne (Sha $own)) { throw "this Invoke-Ruler.ps1 is not the ruler $rulerSha's own (its copy: $(Sha $own)); run the ruler commit's tools\Invoke-Ruler.ps1" }
    Say "script: the ruler's own tools\Invoke-Ruler.ps1"
    # (gate 1 round 3, Codex) files MSBuild, the SDK or the compiler read on their own at any folder level: none may be in the
    # candidate's tree unless the ruler's tree has the very same file (none is in either today)
    $implicit = '(?i)(^|/)([^/]+\.csproj\.user|directory\.build\.[^/]+|directory\.packages\.props|directory\.solution\.[^/]+|global\.json|nuget\.config|[^/]+\.rsp|\.editorconfig|\.globalconfig)$'
    $implicitCand = @(GitOut @('ls-tree', '-r', '--name-only', $candSha) | Where-Object { $_ -match $implicit })
    foreach ($f in $implicitCand) {
        $inRuler = @(GitOut @('ls-tree', '--name-only', $rulerSha, '--', $f)).Count -gt 0
        if (-not $inRuler -or (GitOut @('rev-parse', "$candSha`:$f")) -ne (GitOut @('rev-parse', "$rulerSha`:$f"))) { throw "the candidate holds $f, a file the build reads on its own, which the ruler's tree does not have as it is" }
    }
    Say "implicit build files in the candidate: $(if ($implicitCand.Count) { $implicitCand -join ', ' } else { 'none' })"

    # 2. the ruler's own protected paths on the candidate's commits
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & git -C $Repo merge-base --is-ancestor $rulerSha $candSha 2>$null
    $descends = $LASTEXITCODE -eq 0; $ErrorActionPreference = $prev
    # the protected patterns of the ruler's list, as git pathspecs
    $protected = @(Get-Content (Join-Path $trees.ruler 'tests\Ruler\protected-paths.txt') | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') } | ForEach-Object { ":(glob)$_" })
    if ($protected.Count -eq 0) { throw "the ruler $rulerSha has no protected-paths list" }
    if ($candSha -eq $rulerSha) { Say "protected paths: the candidate is the ruler" }
    elseif ($descends) {
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & powershell -NoProfile -File (Join-Path $trees.ruler 'tools\Test-ProtectedPaths.ps1') -Base $rulerSha -Tip $candSha -Repo $Repo *> (Join-Path $Out 'protected-paths.txt')
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        Say "protected paths: exit $code (protected-paths.txt)"
        Get-Content (Join-Path $Out 'protected-paths.txt') | Where-Object { $_ -like 'ok   * ruler change, signed:*' } | ForEach-Object { Say "  $($_.Trim())" }
        if ($code -eq 1) { throw 'the candidate changes the ruler outside a signed commit of its own' }
        if ($code -ne 0) { throw "the protected paths could not be checked (Test-ProtectedPaths exit $code)" }
    }
    else {
        # not a descendant: only a candidate whose protected paths are the very ruler's is measured
        $diff = @(GitOut (@('diff', '--name-only', $rulerSha, $candSha, '--') + $protected))
        # (SU-0013 weather pilot) except an ancestor of the ruler (a reference recorded from main with a ruler made after it):
        # its protected paths are older states of the ruler's own, and only its EarthMap.dll is used, so those its build
        # reads (the probe's sources, the project, the packer) must be the ruler's; the ruler's measuring code differs, as it
        # is the ruler's own change since the candidate (each such commit is listed below, with its signature)
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & git -C $Repo merge-base --is-ancestor $candSha $rulerSha 2>$null
        $ancestor = $LASTEXITCODE -eq 0; $ErrorActionPreference = $prev
        # (G4, Codex) the files the build compiles or runs, not the probe's page: src/Probing/README.md is not built
        $buildPaths = '^(src/Probing/.*\.cs$|src/Root/EarthModelBuilder\.cs$|EarthMap\.csproj$|tools/package-earth\.py$)'
        $buildDiff = @($diff | Where-Object { $_ -match $buildPaths })
        # (G4 round 2, Codex) every strict ancestor is audited, also when the protected files are the same at both ends: a
        # protected edit that a later commit reverted must not pass unseen
        # (SU-0013 P-D and K3-Ep) only whole pinned groups; taken out when recorded after batch 4's merge.
        $allowedResources = $null
        if ($ancestor -and $buildDiff.Count -eq 1 -and $buildDiff[0] -eq 'EarthMap.csproj' -and (Test-ResourceAllowance $Repo $candSha $rulerSha ([ref]$allowedResources))) {
            $buildDiff = @()
            Say "protected paths: the ancestor's EarthMap.csproj lacks only $allowedResources data-file resources (whole pinned groups; taken out after batch 4's merge)"
        }
        if ($ancestor -and $buildDiff.Count -gt 0) { throw "the candidate is an ancestor of the ruler, but protected paths its build reads differ ($(@($buildDiff | Select-Object -First 5) -join ', '))" }
        if ($ancestor) {
            Say "protected paths: the candidate is an ancestor of the ruler; the protected paths its build reads are the ruler's, the ruler's own changes since: $(if ($diff.Count) { $diff -join ', ' } else { 'none left at the ruler' })"
            # (G4, Fable 6) the ruler's changes since the candidate must each be alone in its commit and signed, as on a
            # descendant: Test-ProtectedPaths of the ruler side over Candidate..Ruler, its signatures in the manifest
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            & powershell -NoProfile -File (Join-Path $trees.ruler 'tools\Test-ProtectedPaths.ps1') -Base $candSha -Tip $rulerSha -Repo $Repo *> (Join-Path $Out 'protected-paths-ancestor.txt')
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            Say "protected paths over candidate..ruler: exit $code (protected-paths-ancestor.txt)"
            Get-Content (Join-Path $Out 'protected-paths-ancestor.txt') | Where-Object { $_ -like 'ok   * ruler change, signed:*' } | ForEach-Object { Say "  $($_.Trim())" }
            if ($code -eq 1) { throw 'the ruler changes protected paths since the candidate outside a signed commit of their own' }
            if ($code -ne 0) { throw "the protected paths since the candidate could not be checked (Test-ProtectedPaths exit $code)" }
            GitOut @('log', '--format=  %h %s', "$candSha..$rulerSha", '--') | ForEach-Object { Say $_ }
        }
        elseif ($diff.Count -gt 0) { throw "the candidate does not descend from the ruler and its protected paths differ ($(@($diff | Select-Object -First 5) -join ', '))" }
        else { Say "protected paths: the candidate does not descend from the ruler; every protected path is the same in both" }
    }
    $probeDiff = @(GitOut @('diff', '--name-only', $rulerSha, $candSha, '--', 'src/Probing', 'src/Root/EarthModelBuilder.cs', 'EarthMap.csproj'))
    Say $(if ($probeDiff.Count -eq 0) { "probe sources: the same in ruler and candidate (src/Probing, src/Root/EarthModelBuilder.cs, EarthMap.csproj)" } else { "probe sources DIFFER between ruler and candidate: $($probeDiff -join ', ')" })

    # 3. both Earths, the ruler against its own
    # (gate 1 round 3, Codex 2) no packer runs (SkipPackage): a candidate's tools/package-earth.py could put another DLL
    # in the mod folder after the compiler; the mod folder's EarthMap.dll must be the compiler's output, and the zip a
    # server run loads is the mod folder as it is, zipped here
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($side in 'ruler', 'candidate') {
        if ($side -eq 'candidate' -and $trees.candidate -eq $trees.ruler) { continue }
        # (and with MSBuild's implicit imports off and no response file, belt and braces beside the check above)
        Run dotnet @('build', (Join-Path $trees[$side] 'EarthMap.csproj'), '-c', 'Release', '-nologo', '-v', 'q', '-noautorsp', '-p:SkipPackage=true', "-p:VintageStoryPath=$($games[$side])",
            '-p:ImportDirectoryBuildProps=false', '-p:ImportDirectoryBuildTargets=false', '-p:ImportDirectoryPackagesProps=false',
            '-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonProps=false', '-p:ImportUserLocationsByWildcardAfterMicrosoftCommonProps=false',
            '-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonTargets=false', '-p:ImportUserLocationsByWildcardAfterMicrosoftCommonTargets=false') (Join-Path $Out "build-earth-$side.log")
        $built = Join-Path $trees[$side] 'bin\Release\mod\EarthMap.dll'; $compiled = Join-Path $trees[$side] 'obj\Release\EarthMap.dll'
        if (-not (Test-Path $compiled) -or (Sha $built) -ne (Sha $compiled)) { throw "the $side's mod folder EarthMap.dll is not the compiler's output ($compiled)" }
        $zipDir = Join-Path $Out "release-$side"
        New-Item -ItemType Directory -Force $zipDir | Out-Null
        $version = (Get-Content (Join-Path $trees[$side] 'bin\Release\mod\modinfo.json') -Raw | ConvertFrom-Json).version
        # (entry by entry, names with '/': Windows PowerShell's CreateFromDirectory writes '\', and Earth's reader asks for
        # earthdata/earth.json)
        $modDir = (Resolve-Path (Join-Path $trees[$side] 'bin\Release\mod')).Path
        if ($World -eq 'springs' -and $side -eq 'candidate') {
            # K3: the play style's defaults are the ruler's settings, not worldconfig.json supplied by the candidate
            Copy-Item (Join-Path $trees.ruler 'worldconfig.json') (Join-Path $modDir 'worldconfig.json') -Force
        }
        $zip = [System.IO.Compression.ZipFile]::Open((Join-Path $zipDir "earth-$version.zip"), 'Create')
        try {
            foreach ($file in Get-ChildItem $modDir -Recurse -File | Sort-Object FullName) {
                $entry = $file.FullName.Substring($modDir.Length).TrimStart('\').Replace('\', '/')
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal)
            }
        }
        finally { $zip.Dispose() }
    }
    $rulerEarth = Join-Path $trees.ruler 'bin\Release\mod\EarthMap.dll'
    $candMod = Join-Path $trees.candidate 'bin\Release\mod'
    $candZip = @(Get-ChildItem (Join-Path $Out $(if ($trees.candidate -eq $trees.ruler) { 'release-ruler' } else { 'release-candidate' })) -Filter 'earth-*.zip')[0].FullName
    $rulerBin = Join-Path $Out 'ruler-bin'
    Run dotnet @('build', (Join-Path $trees.ruler 'tests\Ruler\EarthRuler.csproj'), '-c', 'Release', '-nologo', '-v', 'q', "-p:EarthDll=$rulerEarth", "-p:VintageStoryPath=$($games.ruler)", '-o', $rulerBin) (Join-Path $Out 'build-ruler.log')
    Copy-Item (Join-Path $candMod 'EarthMap.dll') $rulerBin -Force
    Say "ruler's Earth     $(Sha $rulerEarth)"
    Say "candidate's Earth $(Sha (Join-Path $rulerBin 'EarthMap.dll')) (the only file of the candidate the ruler loads; the compiler's output, no packer run)"
    Say "candidate zip     $(Sha $candZip) $candZip"
    Say "ruler dll         $(Sha (Join-Path $rulerBin 'EarthRuler.dll'))"

    # 5. the environment pin
    $env:VINTAGE_STORY = $VintageStoryPath
    if ($Workers -gt 0) { $env:DOTNET_PROCESSOR_COUNT = "$Workers" } else { Remove-Item Env:DOTNET_PROCESSOR_COUNT -ErrorAction SilentlyContinue }
    $identity = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') identity
    Say "loaded: $identity"
    Say ("runtime: {0}; {1}; processors {2} (DOTNET_PROCESSOR_COUNT {3})" -f (& dotnet --list-runtimes | Where-Object { $_ -like 'Microsoft.NETCore.App 10.*' } | Select-Object -Last 1),
        [Environment]::OSVersion.VersionString, [Environment]::ProcessorCount, $(if ($env:DOTNET_PROCESSOR_COUNT) { $env:DOTNET_PROCESSOR_COUNT } else { 'unset' }))
    Get-ChildItem Env: | Where-Object { $_.Name -like 'DOTNET_*' -or $_.Name -like 'COMPlus_*' } | ForEach-Object { Say "env $($_.Name)=$($_.Value)" }
    if ($Level -notin @('Climate', 'Vegetation')) {
        $storeManifest = & (Join-Path $trees.ruler 'tools\Ruler-StoreManifest.ps1') -Store $Store
        Say "store $Store manifest $storeManifest"
    }
    if ($Level -eq 'K3') { Say "K3: M2 plans/traces and M5 factory/settling; independent B capture; models uncached" }
    if ($Level -eq 'K2') { Say "model cache: controlled temporary sea-channel parts in the K2 harness; model builds uncached" }
    else { Say "model cache: none (the probes build every step; server runs get no cache/ and ModelCache false)" }

    $outputs = Join-Path $Out 'outputs'
    New-Item -ItemType Directory -Force $outputs | Out-Null
    # the ruler as a server mod, and the companions a server run loads beside Earth
    $script:rulerZip = Join-Path $Out 'earthruler.zip'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [System.IO.Compression.ZipFile]::Open($script:rulerZip, 'Create')
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $trees.ruler 'tests\Ruler\modinfo.json'), 'modinfo.json')
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $rulerBin 'EarthRuler.dll'), 'EarthRuler.dll')
    $z.Dispose()
    $script:trees = $trees
    if ($Level -in @('Live', 'B', 'Saved')) {
        Say "cylinder world $(Sha $cw) $cw"; Say "hydrology      $(Sha $hy) $hy"
        Say "companions     from $($companions.Source)"
    }
    if ($Level -eq 'A') {
        $list = @()
        foreach ($p in $Params) {
            $name = [IO.Path]::GetFileNameWithoutExtension($p) -replace '\.params$', ''
            $path = (Resolve-Path $p).Path
            $same = @($list | Where-Object { $_.Name -eq $name })
            if ($same.Count -gt 0 -and $same[0].File -ne $path) { throw "two -Params files make the row $name ($($same[0].File), $path): rename one" }
            if ($same.Count -eq 0) { $list += [pscustomobject]@{ Name = $name; File = $path } }
        }
        if ($Rows.Count -gt 0) {
            $rowDir = Join-Path $Out 'rows'
            Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($Rows -join ',')) (Join-Path $Out 'rows.log')
            foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) { $list += [pscustomobject]@{ Name = $f.Name -replace '\.params\.txt$', ''; File = $f.FullName } }
        }
        if ($list.Count -eq 0) { throw 'no rows: give -Rows or -Params' }
        # (gate 1 round 3, Codex 5) one name, one row, after -Params and -Rows are put together: two would write one output
        $dupNames = @($list | Group-Object Name | Where-Object { $_.Count -gt 1 } | ForEach-Object { $_.Name })
        if ($dupNames.Count -gt 0) { throw "two rows of one name ($($dupNames -join ', ')): a -Params file named like a matrix row, or a row asked for twice; rename the file" }
        # the matrix rows expected to refuse (the mark "refuses" in matrix.txt's fourth column)
        $refuses = @{}
        foreach ($l in Get-Content (Join-Path $trees.ruler 'tests\Ruler\matrix\matrix.txt')) {
            $c = @($l -split '\|' | ForEach-Object { $_.Trim() })
            if ($l.Trim().StartsWith('#') -or $c.Count -lt 4) { continue }
            if (@($c[3] -split ' ') -contains 'refuses') { $refuses[$c[0]] = $true }
        }
        # a row whose params are the very bytes of an earlier row's measures the same model: its output is that row's
        $first = @{}; $unique = New-Object System.Collections.Generic.List[object]; $copies = New-Object System.Collections.Generic.List[object]
        foreach ($r in $list) {
            $ph = Sha $r.File
            if ($first.ContainsKey($ph)) { $copies.Add([pscustomobject]@{ Row = $r; Of = $first[$ph] }) }
            else { $first[$ph] = $r; $unique.Add($r) }
        }
        # each row in a process of its own; -Parallel of them at once (the rows are independent; a process reads on one thread)
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $dll = Join-Path $rulerBin 'EarthRuler.dll'
        function Quote([string]$a) { '"' + $a + '"' }
        $jobs = New-Object System.Collections.Generic.List[object]
        $queue = New-Object System.Collections.Generic.Queue[object]
        foreach ($r in $unique) {
            $queue.Enqueue([pscustomobject]@{ Row = $r; Kind = 'levela'; Out = (Join-Path $outputs "$($r.Name).levela.txt"); Log = (Join-Path $Out "levela-$($r.Name).log") })
            if ($Variants) { $queue.Enqueue([pscustomobject]@{ Row = $r; Kind = 'variants'; Out = (Join-Path $Out "variants-$($r.Name).txt"); Log = (Join-Path $Out "variants-$($r.Name).log") }) }
        }
        $done = New-Object System.Collections.Generic.List[object]
        while ($queue.Count -gt 0 -or $jobs.Count -gt 0) {
            while ($queue.Count -gt 0 -and $jobs.Count -lt [Math]::Max(1, $Parallel)) {
                $j = $queue.Dequeue()
                # (the full path: Process.Start on its own found another dotnet, which a coverage run's profiler could not start in)
                $psi = New-Object Diagnostics.ProcessStartInfo (Get-Command dotnet).Source
                $psi.Arguments = ((Quote $dll), $j.Kind, (Quote $candMod), (Quote $Store), (Quote $j.Row.File), (Quote $j.Out)) -join ' '
                $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
                $proc = [Diagnostics.Process]::Start($psi)
                $j | Add-Member -NotePropertyName Proc -NotePropertyValue $proc
                $j | Add-Member -NotePropertyName StdOut -NotePropertyValue $proc.StandardOutput.ReadToEndAsync()
                $j | Add-Member -NotePropertyName StdErr -NotePropertyValue $proc.StandardError.ReadToEndAsync()
                $jobs.Add($j)
            }
            Start-Sleep -Milliseconds 200
            foreach ($j in @($jobs | Where-Object { $_.Proc.HasExited })) {
                $j.Proc.WaitForExit()
                ($j.StdOut.Result + $j.StdErr.Result) | Set-Content $j.Log -Encoding utf8
                $j | Add-Member -NotePropertyName Code -NotePropertyValue $j.Proc.ExitCode
                [void]$jobs.Remove($j); $done.Add($j)
            }
        }
        # the results in the rows' order
        foreach ($j in ($done | Sort-Object { $_.Row.Name }, Kind)) {
            $line = @(Get-Content $j.Log | Where-Object { $_ }) | Select-Object -Last 1
            if ($j.Kind -eq 'variants') {
                Get-Content $j.Log | Where-Object { $_ } | ForEach-Object { Say "  variant $($j.Row.Name): $_" }
                if ($j.Code -ne 0) { $failed++ }
            }
            elseif ($j.Code -eq 2) { Say "MISSING $($j.Row.Name): $line"; $missing++ }
            elseif ($j.Code -eq 3 -and $refuses[$j.Row.Name]) { Say "ERROR-ROW $($j.Row.Name) (expected: its matrix row refuses): $line" }
            elseif ($j.Code -eq 3) { Say "FAIL ERROR-ROW $($j.Row.Name): Earth refused or failed on the world with its data all there, and the matrix row is not marked refuses: $line"; $failed++ }
            elseif ($j.Code -ne 0) { Say "FAIL $($j.Row.Name): exit $($j.Code), $line"; $failed++ }
            else { Say "row $($j.Row.Name): $line" }
        }
        foreach ($c in $copies) {
            $from = Join-Path $outputs "$($c.Of.Name).levela.txt"
            # (with its .sources and .pin: the same params read the same files; Codex round 3, 8)
            if (Test-Path $from) {
                foreach ($ext in '', '.sources', '.pin') { if (Test-Path "$from$ext") { Copy-Item "$from$ext" (Join-Path $outputs "$($c.Row.Name).levela.txt$ext") } }
                Say "row $($c.Row.Name): the same params as $($c.Of.Name), its output"
            }
        }
        $byParams = $unique
        Say ("level A: {0} rows in {1:0} s ({2} measured, {3} with the params of an earlier row; {4} at once)" -f $list.Count, $sw.Elapsed.TotalSeconds, $byParams.Count, ($list.Count - $byParams.Count), [Math]::Max(1, $Parallel))
    }
    elseif ($Level -eq 'Missing') {
        $names = if ($Rows.Count -gt 0) { $Rows } else { @('new-earth', 'release-2.2.0') }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        foreach ($n in $names) {
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            & dotnet (Join-Path $rulerBin 'EarthRuler.dll') missing $candMod $Store (Join-Path $rowDir "$n.params.txt") (Join-Path $outputs "missing-$n.txt") *> (Join-Path $Out "missing-$n.log")
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $lines = @(Get-Content (Join-Path $outputs "missing-$n.txt") -ErrorAction SilentlyContinue)
            $notOk = @($lines | Where-Object { $_ -match '^(NOT DETECTED|WRONG FILE|OTHER ERROR)' })
            if ($code -eq 0 -and $lines.Count -gt 0) { Say ("missing-file test {0}: {1} ({2:0} s)" -f $n, $lines[-1], $sw.Elapsed.TotalSeconds) }
            else { Say "FAIL missing-file test $n`: exit $code, $($notOk.Count) not detected (missing-$n.txt)"; $notOk | Select-Object -First 10 | ForEach-Object { Say "   $_" }; $failed++ }
        }
    }
    elseif ($Level -eq 'Climate') {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') climate $candMod (Join-Path $outputs 'climate.txt') 2>&1
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        $o | Set-Content (Join-Path $Out 'climate.log') -Encoding utf8
        $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
        if ($code -ne 0) { Say "FAIL climate: exit $code, $line"; $failed++ }
        elseif (-not (Test-Path (Join-Path $outputs 'climate.txt'))) { Say 'FAIL climate: no output'; $failed++ }
        else { Say "climate: $line" }
        Say ("climate: one candidate in {0:0} s" -f $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Vegetation') {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') vegetation $candMod (Join-Path $outputs 'vegetation.txt') 2>&1
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        $o | Set-Content (Join-Path $Out 'vegetation.log') -Encoding utf8
        $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
        if ($code -ne 0) { Say "FAIL vegetation: exit $code, $line"; $failed++ }
        elseif (-not (Test-Path (Join-Path $outputs 'vegetation.txt'))) { Say 'FAIL vegetation: no output'; $failed++ }
        else { Say "vegetation: $line" }
        Say ("vegetation: one candidate in {0:0} s" -f $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Weather') {
        # (SU-0013 weather pilot, Fable W5) the weather ruler: the candidate DLL's weather code over fixed places and times,
        # per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $WeatherRows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') weather $candMod $Store $f.FullName (Join-Path $outputs "$row.weather.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "weather-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL weather: no row measured'; $failed++ }
        Say ("weather: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Roads') {
        # (SU-0013 step R) the roads ruler: the candidate DLL's road code over fixed places, per row; one process per row, one
        # after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $RoadsRows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') roads $candMod $Store $f.FullName (Join-Path $outputs "$row.roads.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "roads-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL roads: no row measured'; $failed++ }
        Say ("roads: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Placement') {
        # (SU-0013 step P, target.md 18.12) the placement ruler: the works reader and the footprint guards, per row
        $names = if ($Rows.Count -gt 0) { $Rows } else { $PlacementRows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') placement $candMod $Store $f.FullName (Join-Path $outputs "$row.placement.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "placement-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL placement: no row measured'; $failed++ }
        Say ("placement: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Volcano') {
        # (SU-0013 step Vo, target.md 16.6) the volcano ruler: the candidate DLL's volcano code and catalogues, per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $VolcanoRows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') volcano $candMod $Store $f.FullName (Join-Path $outputs "$row.volcano.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "volcano-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL volcano: no row measured'; $failed++ }
        Say ("volcano: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'K1') {
        # (SU-0013 step K1) the k1 ruler: constants, channels, coast memo, fans, straits and scale fallback, per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $K1Rows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') k1 $candMod $Store $f.FullName (Join-Path $outputs "$row.k1.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "k1-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            elseif (-not (Test-Path -LiteralPath (Join-Path $outputs "$row.k1.txt") -PathType Leaf) -or
                -not (Test-Path -LiteralPath (Join-Path $outputs "$row.k1.txt.sources") -PathType Leaf)) { Say "FAIL $row`: exit 0 but no output"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL k1: no row measured'; $failed++ }
        Say ("k1: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'K2') {
        # (SU-0013 step K2) the k2 ruler: store exactness, threads, counters, cache round-trips and identity, per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $K2Rows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') k2 $candMod $Store $f.FullName (Join-Path $outputs "$row.k2.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "k2-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            elseif (-not (Test-Path -LiteralPath (Join-Path $outputs "$row.k2.txt") -PathType Leaf) -or
                -not (Test-Path -LiteralPath (Join-Path $outputs "$row.k2.txt.sources") -PathType Leaf)) { Say "FAIL $row`: exit 0 but no output"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL k2: no row measured'; $failed++ }
        Say ("k2: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'K3') {
        # (SU-0013 step K3) the k3 ruler: springs plans/traces, outline factory and settling, per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $K3Rows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') k3 $candMod $Store $f.FullName (Join-Path $outputs "$row.k3.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "k3-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            elseif (-not (Test-Path -LiteralPath (Join-Path $outputs "$row.k3.txt") -PathType Leaf) -or
                -not (Test-Path -LiteralPath (Join-Path $outputs "$row.k3.txt.sources") -PathType Leaf)) { Say "FAIL $row`: exit 0 but no output"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL k3: no row measured'; $failed++ }
        Say ("k3: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Ground') {
        # (SU-0013 step O1) the ground ruler: the candidate DLL's ground columns, ore layers, deposits and bauxite over fixed
        # places, per row; one process per row, one after another
        $names = if ($Rows.Count -gt 0) { $Rows } else { $GroundRows }
        $rowDir = Join-Path $Out 'rows'
        Run dotnet @((Join-Path $rulerBin 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.ruler 'tests\Ruler\matrix'), $rowDir, ($names -join ',')) (Join-Path $Out 'rows.log')
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $n = 0
        foreach ($f in Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name) {
            $row = $f.Name -replace '\.params\.txt$', ''
            $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $o = & dotnet (Join-Path $rulerBin 'EarthRuler.dll') ground $candMod $Store $f.FullName (Join-Path $outputs "$row.ground.txt") 2>&1
            $code = $LASTEXITCODE; $ErrorActionPreference = $prev
            $o | Set-Content (Join-Path $Out "ground-$row.log") -Encoding utf8
            $line = @($o | Where-Object { $_ }) | Select-Object -Last 1
            if ($code -eq 2) { Say "MISSING $row`: $line"; $missing++ }
            elseif ($code -ne 0) { Say "FAIL $row`: exit $code, $line"; $failed++ }
            else { Say "row $row`: $line"; $n++ }
        }
        if ($n -eq 0 -and $failed -eq 0 -and $missing -eq 0) { Say 'FAIL ground: no row measured'; $failed++ }
        Say ("ground: {0} rows in {1:0} s" -f $n, $sw.Elapsed.TotalSeconds)
    }
    elseif ($Level -eq 'Saved') {
        # a small saved world per published 2.x release (made once by that release), loaded by the candidate and by the
        # release, each generating the same ring of new columns beside the old; the Terrain pass compared column by column
        # (EA-0355: on another game than 1.22 with that game's reference ring)
        $fixtures = 'C:\VS mods\work\su-0013\saved-worlds'
        # (not $releases: PowerShell's names ignore case, and that is the -Releases parameter)
        $zips = @(Get-ChildItem $ReleaseDir -Filter 'earth-2.*.zip' | Where-Object { $_.Name -match '^earth-(2\.\d+\.\d+)\.zip$' } | Sort-Object Name)
        if ($Releases.Count -gt 0) { $zips = @($zips | Where-Object { $Releases -contains ($_.Name -replace '^earth-|\.zip$', '') }) }
        Say "saved worlds: $($zips.Count) releases from $ReleaseDir; fixtures in $fixtures (made once by each release)"
        if ($zips.Count -eq 0) { Say 'FAIL saved worlds: no release to check'; $failed++ }
        # (EA-0275) a baseline compared with must hold the saved record of every release measured, the bytes its SHA256SUMS
        # names: a missing one is no comparison (read as empty it failed every message the candidate's load gave)
        if ($Baseline) {
            $problem = Get-SavedBaselineProblem $Baseline @($zips | ForEach-Object { $_.Name -replace '^earth-|\.zip$', '' })
            if ($problem) { throw $problem }
            Say "baseline saved record: SHA256SUMS $(Sha (Join-Path $Baseline 'saved\SHA256SUMS'))"
        }
        $ring = 7
        $gameVersion = Get-GameAssemblyVersion $games.candidate
        foreach ($rel in $zips) {
            $v = $rel.Name -replace '^earth-|\.zip$', ''
            $dir = Join-Path $fixtures $v
            $reference = Get-SavedReference $gameVersion $dir $ring
            if ($reference.Problem) { Say "FAIL $v`: $($reference.Problem)"; $failed++; if (-not $reference.File) { continue } }
            New-Item -ItemType Directory -Force $dir | Out-Null
            $save = Join-Path $dir 'earthtest.vcdbs'
            if (-not (Test-Path $save)) {
                $log = RunServer "create-$v" $rel.FullName @{ EARTH_RULER_OUT = (Join-Path $Out "create-$v"); EARTH_RULER_LIVE = '0'; EARTH_RULER_CREATE = '2' } $null $save
                if (-not (Test-Path $save)) { Say "FAIL $v`: the release made no saved world (see $log)"; $failed++; continue }
                Copy-Item $log (Join-Path $dir 'create-server-main.log')
                "release $(Sha $rel.FullName) $($rel.Name)", "save $(Sha $save)" | Set-Content (Join-Path $dir 'fixture.txt') -Encoding ascii
                Say "fixture $v made by the release: $(Sha $save)"
            }
            $ringRelease = Join-Path $dir "ring-release-r$ring.txt"
            if (-not (Test-Path $ringRelease)) {
                $log = RunServer "release-$v" $rel.FullName @{ EARTH_RULER_OUT = (Join-Path $Out "release-$v"); EARTH_RULER_LIVE = '0'; EARTH_RULER_RING = "$ring" } $save $null
                $got = Join-Path $Out "release-$v\ring.txt"
                if (-not (Test-Path $got)) { Say "FAIL $v`: the release's own load made no ring (see $log)"; $failed++; continue }
                Copy-Item $got $ringRelease
                Write-Messages @(EarthMessages $log) (Join-Path $dir "messages-release-r$ring.txt")
            }
            $log = RunServer "candidate-$v" $candZip @{ EARTH_RULER_OUT = (Join-Path $Out "candidate-$v"); EARTH_RULER_LIVE = '0'; EARTH_RULER_RING = "$ring" } $save $null
            $got = Join-Path $Out "candidate-$v\ring.txt"
            if (-not (Test-Path $got)) { Say "FAIL $v`: the candidate's load made no ring (see $log)"; $failed++; continue }
            Copy-Item $got (Join-Path $outputs "saved-$v.ring.txt")
            $b = @(Get-Content $got | Select-Object -Skip 1)
            # the Earth warnings and errors of the candidate's load: stored with the outputs (a baseline keeps them); a message
            # the baseline's own load did not give fails, one the release's load did not give is said (a newer Earth tells an
            # older world what it keeps, e.g. its ground rules)
            $msgs = @(EarthMessages $log)
            Write-Messages $msgs (Join-Path $outputs "saved-$v.messages.txt")
            if ($reference.Problem) { Say "  $v`: the ring is in the outputs, compared with nothing"; continue }
            $diff = @(Compare-SavedRing $reference.File $got)
            $msgsRelease = @(Get-Content (Join-Path $dir "messages-release-r$ring.txt") -ErrorAction SilentlyContinue)
            $notInRelease = @($msgs | Where-Object { $msgsRelease -notcontains $_ })
            $newMsgs = @()
            if ($Baseline) {
                $msgsBase = @(Get-Content (Join-Path $Baseline "saved\saved-$v.messages.txt"))
                $newMsgs = @($msgs | Where-Object { $msgsBase -notcontains $_ })
            }
            $generated = @($b | Where-Object { $_ -notmatch 'NOT-GENERATED' }).Count
            if ($diff.Count -eq 0 -and $newMsgs.Count -eq 0 -and $generated -gt 0) { Say "same $v`: $generated ring columns equal $($reference.Name)$(if ($Baseline) { ', no Earth warning or error the baseline''s load lacks' } else { ' (messages recorded, no baseline to compare them with)' })" }
            else {
                $failed++
                Say "DIFFERENT $v`: $([int]($diff.Count / 2)) ring columns differ from $($reference.Name) ($generated generated); $($newMsgs.Count) Earth messages the baseline's load lacks"
                $diff | Select-Object -First 10 | ForEach-Object { Say ("   {0} {1}" -f $(if ($_.SideIndicator -eq '<=') { $(if ($reference.File -eq $ringRelease) { 'release  ' } else { 'reference' }) } else { 'candidate' }), $_.InputObject) }
                $newMsgs | Select-Object -First 10 | ForEach-Object { Say "   message: $_" }
            }
            $notInRelease | Select-Object -First 5 | ForEach-Object { Say "   (not in the release's own load: $_)" }
        }
    }
    else {
        # the live check: the server's model against the one model builder's offline model of the same saved params
        $live = Join-Path $Out 'live'
        $zip = $script:rulerZip
        # level B: record into this run (-Record keeps it as a baseline), or replay a baseline's record
        $levelB = $null; $levelBMode = $null; $oldSave = $null
        if ($Level -eq 'Live' -and $Baseline) {
            # (EA-0275) the baseline must hold this play style's live row: without it the run is no comparison, not a NEW row
            $problem = Get-LiveBaselineProblem $Baseline $Style
            if ($problem) { throw $problem }
        }
        if ($Level -eq 'B') {
            if ($Baseline) {
                $levelB = Join-Path $Baseline 'levelb'
                $levelBMode = 'replay'
                foreach ($l in Get-Content (Join-Path $levelB 'SHA256SUMS')) {
                    $parts = $l -split '  ', 2
                    if ((Sha (Join-Path $levelB $parts[1])) -ne $parts[0]) { throw "the baseline's level B record $($parts[1]) is not the bytes its SHA256SUMS names" }
                }
                Say "level B: replaying $levelB ($(@(Get-Content (Join-Path $levelB 'SHA256SUMS')).Count) files checked against its SHA256SUMS)"
                # (gate 1 part 2, M3) the record's data store: a replay on another store is no comparison
                $recStore = Join-Path $levelB 'store.txt'
                if (-not (Test-Path $recStore)) { throw "the level B record has no store.txt (recorded before gate 1 part 2): record it again" }
                $recManifest = (Get-Content $recStore | Select-Object -First 1)
                if ($recManifest -ne $storeManifest) { throw "the level B record was made on another data store (manifest $recManifest; this store $storeManifest)" }
                # (level B 18, EA-0325) a record of another level B version has other columns and files: refused before the server
                $problem = Get-LevelBRecordProblem $levelB (Join-Path $trees.ruler 'tests\Ruler\LevelB.cs')
                if ($problem) { throw $problem }
                # (port P3a) the record's Cylinder World and Hydrology: other ones are no comparison unless
                # -AllowOtherCompanions says so (the bridge: a 1.22 record replayed on 1.23 with 1.23 companions)
                $problem = Get-CompanionProblem $levelB (Sha $script:cw) (Sha $script:hy)
                if ($problem -and -not $AllowOtherCompanions) { throw "$problem; -AllowOtherCompanions replays it anyway" }
                Say "level B companions: $(if ($problem) { "ALLOWED (-AllowOtherCompanions): $problem" } else { 'the record''s' })"
                if ($WorldFrom) {
                    # (EA-0469) the world is made by the record's own build; checked before that build runs
                    if ($WorldFrom -eq 'record') { $build = Get-RecordBuild $levelB; if (-not $build) { throw "the record's manifest-levelb.txt names no candidate zip" }; $WorldFrom = $build.Path }
                    $problem = Get-RecordBuildProblem $levelB $WorldFrom
                    if ($problem) { throw "-WorldFrom: $problem" }
                    Say "world from: the record's own build, SHA-256 $(Sha $WorldFrom) as in its manifest, EarthMap.dll as in its levelb.txt: $WorldFrom"
                    $oldOut = Join-Path $Out 'old-world'; $oldSave = Join-Path $oldOut 'earthtest.vcdbs'
                    RunServer 'old-world' $WorldFrom @{ EARTH_RULER_OUT = $oldOut; EARTH_RULER_LIVE = '0'; EARTH_RULER_CREATE = '1' } $null $oldSave | Out-Null
                    if (-not (Test-Path $oldSave)) { throw '-WorldFrom: the old build made no world (see old-world-server-main.log)' }
                    $oldLand = Join-Path $oldOut 'made.txt'
                    $problem = Get-OldWorldProblem $oldLand (Join-Path $levelB 'columns.txt')
                    if ($problem) { throw "-WorldFrom: $problem" }
                    Say "world from: that build made the world, $(Get-Content (Join-Path $oldOut 'created.txt') -TotalCount 1), $(@(Get-Content $oldLand).Count) columns (made.txt); save SHA-256 $(Sha $oldSave); the candidate loads it"
                }
            }
            else { $levelB = Join-Path $Out 'levelb-record'; $levelBMode = 'record'; Say "level B: recording into $levelB" }
        }
        $runId = [guid]::NewGuid().ToString()
        $vars = @{ EARTH_RULER_OUT = $live; EARTH_RULER_MOD = $candMod; EARTH_RULER_RUN_ID = $runId }
        if ($levelB) { $vars.EARTH_RULER_LIVE = '0'; $vars.EARTH_RULER_LEVELB = $levelBMode; $vars.EARTH_RULER_LEVELB_DIR = $levelB }
        if ($oldSave) { $vars.EARTH_RULER_LEVELB_OLDLAND = $oldLand }
        $sw = [Diagnostics.Stopwatch]::StartNew()
        RunServer 'run' $candZip $vars $oldSave $null | Out-Null
        Copy-Item (Join-Path $Out 'run-server-main.log') (Join-Path $Out 'server-main.log') -ErrorAction SilentlyContinue
        Say ("server run: {0:0} s" -f $sw.Elapsed.TotalSeconds)
        if ($Level -eq 'Live') {
            $verdict = Join-Path $live 'verdict.txt'
            $logLine = (Test-Path (Join-Path $Out 'server-main.log')) -and [bool](Select-String -Path (Join-Path $Out 'server-main.log') -SimpleMatch "EARTHRULER run $runId" -Quiet)
            if (-not (Test-Path $verdict) -or -not $logLine) { Say "FAIL live: no verdict of this run (see server-main.log)"; $failed++ }
            else {
                $v = Get-Content $verdict
                $v | ForEach-Object { Say "live: $_" }
                if ($v[0] -ne "run $runId") { Say 'FAIL live: the verdict is not this run''s'; $failed++ }
                elseif ($v[-1] -ne 'same') { Say 'FAIL live: the server''s model and the one model builder''s differ'; $failed++ }
                Copy-Item (Join-Path $live 'live.levela.txt') (Join-Path $outputs "live-$Style.levela.txt")
                Copy-Item (Join-Path $live 'params.bin') (Join-Path $outputs "live-$Style.params.bin")
                Copy-Item (Join-Path $live 'params.txt') (Join-Path $outputs "live-$Style.params.txt")
            }
        }
        else {
            $report = if ($levelBMode -eq 'record') { Join-Path $levelB 'levelb.txt' } else { Join-Path $live 'levelb.txt' }
            if (-not (Test-Path $report)) { Say "FAIL level B: no report (see server-main.log)"; $failed++ }
            else {
                $r = Get-Content $report
                $r | Where-Object { $_ -notlike 'same *' } | ForEach-Object { Say "level B: $_" }
                Say "level B: $(@($r | Where-Object { $_ -like 'same *' }).Count) handler calls the same (levelb.txt lists each)"
                if ($oldSave) {
                    # (EA-0469) the old world's rules held, every one, and every recorded call was made in new land
                    $p = Compare-OldParams (Join-Path $levelB 'params.txt') (Join-Path $live 'params.txt')
                    foreach ($w in $p.Wrong) { Say "FAIL world from: $w" }
                    $idle = @($r | Where-Object { $_ -like 'NOTREPLAYED *' })
                    if ($idle.Count) { Say "FAIL world from: $($idle.Count) recorded handler calls were not made (a column of the old build's land, or a handler that is never called)" }
                    if ($p.Wrong.Count -or $idle.Count -or -not $p.Held) { $failed++ }
                    else { Say "world from: the old build's world was replayed with its own rules: all $($p.Held) params of the record hold, $($p.Newer.Count) newer ones are off$(if ($p.Newer.Count) { ' (' + ($p.Newer -join ', ') + ')' }), every recorded call was made" }
                }
                # the server's Earth warnings and errors: kept with a record, and a replay may give none the record lacks
                $msgs = @(EarthMessages (Join-Path $Out 'server-main.log'))
                if ($levelBMode -eq 'replay') {
                    Copy-Item $report (Join-Path $Out 'levelb.txt')
                    Copy-Item (Join-Path $live 'decisions.txt') (Join-Path $Out 'decisions-replay.txt') -ErrorAction SilentlyContinue
                    if ($r[-1] -ne 'RESULT same') { $failed++ }
                    $recMsgs = @(Get-Content (Join-Path $levelB 'messages.txt') -ErrorAction SilentlyContinue)
                    $newMsgs = @($msgs | Where-Object { $recMsgs -notcontains $_ })
                    foreach ($m in $newMsgs) { Say "FAIL level B: an Earth message the record's server did not give: $m" }
                    if ($newMsgs.Count -gt 0) { $failed++ }
                }
                elseif ($r[-1] -notlike 'recorded *' -or $r[-1] -like 'recorded 0 *') { Say 'FAIL level B: nothing recorded'; $failed++ }
                else {
                    $storeManifest | Set-Content (Join-Path $levelB 'store.txt') -Encoding ascii
                    Write-Messages $msgs (Join-Path $levelB 'messages.txt')
                    # (port P3a) the companions the record was made with, which a replay must match
                    "cylinderworld $(Sha $script:cw) $(Split-Path -Leaf $script:cw)", "hydrology $(Sha $script:hy) $(Split-Path -Leaf $script:hy)" | Set-Content (Join-Path $levelB 'companions.txt') -Encoding ascii
                    Say "level B record: store $storeManifest, $($msgs.Count) Earth warnings or errors kept (messages.txt)"
                    Get-ChildItem $levelB -File | Sort-Object Name | ForEach-Object { "{0}  {1}" -f (Sha $_.FullName), $_.Name } | Set-Content (Join-Path $levelB 'SHA256SUMS') -Encoding ascii
                    Say "level B record: $(@(Get-ChildItem $levelB -File).Count) files, SHA256SUMS $(Sha (Join-Path $levelB 'SHA256SUMS'))"
                }
            }
        }
    }
    # SHA256SUMS
    $sums = Join-Path $Out 'SHA256SUMS'
    Get-ChildItem $outputs -File | Sort-Object Name | ForEach-Object { "{0}  {1}" -f (Sha $_.FullName), $_.Name } | Set-Content $sums -Encoding ascii
    # 6. against a stored baseline
    if ($Baseline -and $Level -in @('A', 'Live', 'Weather', 'Roads', 'Ground', 'Volcano', 'Climate', 'Vegetation', 'Placement', 'K1', 'K2', 'K3')) {
        # the files a level's rows write (level A and the live check: *.levela.txt; the weather ruler: *.weather.txt;
        # the roads ruler: *.roads.txt; the ground ruler: *.ground.txt; the volcano ruler: *.volcano.txt; the climate ruler: climate.txt;
        # K1/K2/K3: *.k1.txt/*.k2.txt/*.k3.txt)
        $rowFiles = if ($Level -eq 'Vegetation') { 'vegetation.txt' } elseif ($Level -eq 'Climate') { 'climate.txt' } elseif ($Level -eq 'Weather') { '*.weather.txt' } elseif ($Level -eq 'Roads') { '*.roads.txt' } elseif ($Level -eq 'Ground') { '*.ground.txt' } elseif ($Level -eq 'Volcano') { '*.volcano.txt' } elseif ($Level -eq 'Placement') { '*.placement.txt' } elseif ($Level -eq 'K1') { '*.k1.txt' } elseif ($Level -eq 'K2') { '*.k2.txt' } elseif ($Level -eq 'K3') { '*.k3.txt' } else { '*.levela.txt' }
        $want = @{}
        Say "baseline $Baseline SHA256SUMS $(Sha (Join-Path $Baseline 'SHA256SUMS'))"
        foreach ($l in Get-Content (Join-Path $Baseline 'SHA256SUMS')) { $parts = $l -split '  ', 2; $want[$parts[1]] = $parts[0] }
        # with -Rows all, every row of the baseline must have been measured
        if (($Level -eq 'A' -and $Rows -contains 'all') -or ($Level -in @('Weather', 'Roads', 'Ground', 'Volcano', 'Climate', 'Vegetation', 'Placement', 'K1', 'K2', 'K3') -and ($Rows.Count -eq 0 -or $Rows -contains 'all'))) {
            foreach ($k in @($want.Keys | Where-Object { $_ -like $rowFiles } | Sort-Object)) {
                if (-not (Test-Path (Join-Path $outputs $k))) { Say "MISSING ROW $k`: in the baseline, not in this run"; $failed++ }
            }
        }
        # each level A row's .sources (the files read, the GLO-90 layers) and .pin (params, the DLL's embedded data): both must
        # be in the run and in the baseline, and the same (gate 1 round 3, Codex 4). A baseline's sidecar may be in its
        # sidecars\ folder (su-0013-1's pins, made from its recording build after it was recorded, with their own SHA256SUMS)
        $side = @{}
        foreach ($k in $want.Keys) { $side[$k] = @{ Hash = $want[$k]; Path = Join-Path $Baseline $k } }
        $sidecarSums = Join-Path $Baseline 'sidecars\SHA256SUMS'
        if (Test-Path $sidecarSums) {
            Say "baseline sidecars SHA256SUMS $(Sha $sidecarSums)"
            foreach ($l in Get-Content $sidecarSums) { $parts = $l -split '  ', 2; if (-not $side.ContainsKey($parts[1])) { $side[$parts[1]] = @{ Hash = $parts[0]; Path = Join-Path $Baseline "sidecars\$($parts[1])" } } }
        }
        if ($Level -in @('A', 'Weather', 'Roads', 'Ground', 'Volcano', 'Placement', 'K1', 'K2', 'K3')) {
            # (the weather, roads, volcano, placement, K1, K2, K3 and ground rulers write no .pin, and their lines hold the row's params; the weather and roads
            # rulers read no embedded resource, the ground ruler's geology model does, and it writes each one's SHA-256 into its
            # .sources with every file that model read, SU-0013 O2, Codex's design review R1)
            $exts = if ($Level -eq 'A') { @('.sources', '.pin') } else { @('.sources') }
            foreach ($f in Get-ChildItem $outputs -Filter $rowFiles | Sort-Object Name) {
                foreach ($ext in $exts) {
                    $name = $f.Name + $ext; $got = Join-Path $outputs $name
                    if (-not (Test-Path $got)) { Say "MISSING $name`: the run made none"; $failed++; continue }
                    if (-not $side.ContainsKey($name)) { Say "MISSING $name`: not in the baseline"; $failed++; continue }
                    if ((Sha $side[$name].Path) -ne $side[$name].Hash) { Say "FAIL the baseline's $name is not the bytes its SHA256SUMS names"; $failed++; continue }
                    if ((Sha $got) -ne $side[$name].Hash) {
                        # (SU-0013 P-D and K3-Ep, level A's pin) whole pinned groups where the baseline predates them.
                        if ($ext -eq '.pin' -and (Test-PinAllowance (Get-Content $side[$name].Path) (Get-Content $got))) {
                            Say "same $name except permitted whole groups of P-D's four, Vo's two and K3's three data-file resources where the baseline predates each group (pinned)"
                        }
                        else {
                            Say "DIFFERENT $name $(if ($ext -eq '.pin') { '(params or embedded data)' } else { '(the files read)' })"; $failed++
                            Compare-Object (Get-Content $side[$name].Path) (Get-Content $got) | Select-Object -First 20 | ForEach-Object { Say ("   {0} {1}" -f $(if ($_.SideIndicator -eq '<=') { 'baseline ' } else { 'candidate' }), $_.InputObject) }
                        }
                    }
                }
            }
        }
        foreach ($f in Get-ChildItem $outputs -Filter $rowFiles | Sort-Object Name) {
            if (-not $want.ContainsKey($f.Name)) { Say "NEW  $($f.Name): not in the baseline"; $failed++; continue }
            $stored = Join-Path $Baseline $f.Name
            if ((Sha $stored) -ne $want[$f.Name]) { Say "FAIL the baseline's $($f.Name) is not the bytes its SHA256SUMS names"; $failed++; continue }
            $equal = (Sha $f.FullName) -eq $want[$f.Name]
            if ($Level -in @('Climate', 'Vegetation')) {
                $a = Get-Content $stored; $b = Get-Content $f.FullName
                if (@($a | Where-Object { $_ -clike 'earth *' }).Count -ne 1 -or @($b | Where-Object { $_ -clike 'earth *' }).Count -ne 1) {
                    Say ("FAIL $($Level.ToLowerInvariant()): missing or repeated DLL identity"); $failed++; continue
                }
                # The identity records which DLL was measured; its bytes necessarily differ between builds.
                $a = @($a | Where-Object { $_ -cnotlike 'earth *' }); $b = @($b | Where-Object { $_ -cnotlike 'earth *' })
                $equal = ($a -join "`n") -ceq ($b -join "`n")
            }
            if ($equal) { Say "same $($f.Name)" }
            else {
                Say "DIFFERENT $($f.Name)"; $failed++
                if ($Level -eq 'K3') {
                    # Complete columns and callback traces are large; compare in order without loading both files.
                    $a = [IO.File]::OpenText($stored); $b = [IO.File]::OpenText($f.FullName)
                    try {
                        $line = 0; $shown = 0
                        do {
                            $x = $a.ReadLine(); $y = $b.ReadLine(); $line++
                            if ($x -cne $y) { Say "   line $line baseline $x"; Say "   line $line candidate $y"; $shown++ }
                        } while (($null -ne $x -or $null -ne $y) -and $shown -lt 40)
                    } finally { $a.Dispose(); $b.Dispose() }
                } else {
                    if ($Level -notin @('Climate', 'Vegetation')) { $a = Get-Content $stored; $b = Get-Content $f.FullName }
                    Compare-Object $a $b | Select-Object -First 40 | ForEach-Object { Say ("   {0} {1}" -f $(if ($_.SideIndicator -eq '<=') { 'baseline ' } else { 'candidate' }), $_.InputObject) }
                }
            }
        }
    }
    if ($Record) {
        if ($Level -eq 'Missing') { throw 'the missing-file test is a check, not a baseline: -Record is for levels A, B, Saved, Weather, Roads, Ground, Volcano, Climate, Vegetation, Placement, K1, K2 and K3' }
        $dest = Join-Path $BaselineRoot $Record
        # a baseline grows by level (level A's files, then levelb\, then saved\), never overwritten
        $sub = @{ B = 'levelb'; Saved = 'saved' }[$Level]
        if ((Test-Path $dest) -and (-not $sub -or (Test-Path (Join-Path $dest $sub)))) { throw "baseline $dest exists: a baseline is never overwritten" }
        if ($failed -gt 0 -or $missing -gt 0) { throw 'not recorded: the run failed or lacked data' }
        New-Item -ItemType Directory -Force $dest | Out-Null
        if ($Level -eq 'B') {
            Copy-Item -Recurse (Join-Path $Out 'levelb-record') (Join-Path $dest 'levelb')
            Copy-Item $manifest (Join-Path $dest 'manifest-levelb.txt')
        }
        elseif ($Level -eq 'Saved') {
            New-Item -ItemType Directory -Force (Join-Path $dest 'saved') | Out-Null
            Copy-Item (Join-Path $outputs '*') (Join-Path $dest 'saved')
            Copy-Item $sums (Join-Path $dest 'saved\SHA256SUMS'); Copy-Item $manifest (Join-Path $dest 'manifest-saved.txt')
        }
        else {
            Copy-Item (Join-Path $outputs '*') $dest
            Copy-Item $sums $dest; Copy-Item $manifest (Join-Path $dest 'manifest.txt')
        }
        $sumsFile = if ($Level -eq 'B') { Join-Path $dest 'levelb\SHA256SUMS' } elseif ($Level -eq 'Saved') { Join-Path $dest 'saved\SHA256SUMS' } else { Join-Path $dest 'SHA256SUMS' }
        Say "recorded baseline $dest ($Level); SHA256SUMS $(Sha $sumsFile)"
    }
}
catch { Say "ERROR $_"; $failed++ }
finally {
    if (-not $Keep) {
        foreach ($t in @($trees.candidate, $trees.ruler) | Select-Object -Unique) { if (Test-Path $t) { git -C $Repo worktree remove --force $t 2>&1 | Out-Null } }
    }
}
$result = if ($failed -gt 0) { "RESULT FAILED ($failed)" } elseif ($missing -gt 0) { "RESULT MISSING DATA ($missing rows): not a pass" } else { 'RESULT ok' }
Say $result
exit $(if ($failed -gt 0) { 1 } elseif ($missing -gt 0) { 2 } else { 0 })
