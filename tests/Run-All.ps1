<#
.SYNOPSIS
Runs Earth's offline tests (EA-0088, code review 14 November 2026): every tests\*Tests project from one table, one log
each in a folder under C:\VS mods\work (or -Out), and a summary of pass, fail or skip with the time each took.

.DESCRIPTION
Builds EarthMap.csproj once first (RequiredModsTests links its DLL), packing the zip into the run's own folder (never
over release\; EarthWorldOptionsTests checks that zip through EARTH_RELEASE_DIR). Each project gets the arguments it takes (most the
repo root; EarthMapTests the root and 384; RiverIndexTests a report path; ElevationTests GLO-90 sample tiles from
rawdata). A project whose needs are missing on this machine is skipped and said so, not failed: the game (for its DLLs),
the raw data (rawdata or EARTH_RAW), the ore research outputs (EARTH_RESEARCH or C:\VS mods\data\earth-research).
ElevationTests also gets the GLO-90 store where this PC has one (EARTH_STORE's glo90, else the player's or the AgentBridge
bench's ModData\earth\glo90; read only): its release-file fetch and "download all" stream with resume (FetchFile,
StreamPart) run only with it. That row runs on the game's .NET 10 (DOTNET_ROLL_FORWARD=LatestMajor), where the tiles'
checks differ from .NET 8's if anything does (Fable's re-review, 14 November 2026; EA-0088, EA-0106).
-Quick leaves out the slow ones (over two minutes each); -Only runs the named projects; -Python adds the ore Python
checks (the repo's .venv). Each project's SKIPPED <n>: <what> log lines are counted in the table and summary;
exit 3 requires at least one such line; otherwise it fails. An otherwise passing row with a SKIPPED line is a partial
pass, separate from a whole project omitted by -Quick or missing prerequisites.
-Strict makes every whole-project skip and partial skip fail (exit 1 for the run). Without -Strict partial passes
keep the run's exit 0 unless another row fails. A project not in the table fails the run, so a new one gets a line here.
The last row is the folder check (C:\VS mods\tools\Check-Folders.ps1 against AGENTS.md's folder map; -Only Check-Folders
runs it alone, without the build; a missing script fails the row).
The whole run takes about 35 minutes on this PC; -Quick about 4.

.EXAMPLE
pwsh tests\Run-All.ps1 -Quick
powershell -File tests\Run-All.ps1 -Only EarthWorldOptionsTests,VolcanoTests
powershell -NoProfile -File tests\Run-All.ps1 -Quick -Strict
#>
param(
    [switch]$Quick,
    [switch]$Strict,
    [string[]]$Only,
    [switch]$Python,
    [switch]$NoBuild,
    [string]$Out,
    [string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' })
)
$ErrorActionPreference = 'Stop'
# (-Only A,B through powershell -File arrives as one string)
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
# (EA-0311) the suite's folders from suite.json (the nearest one above this checkout, also from a worktree): Earth's raw
# data in data\earth-raw (a worktree has no rawdata link), the AstraTerra fork SkyLongitudeTests reads
$suite = $root; while ($suite -and -not (Test-Path (Join-Path $suite 'suite.json'))) { $suite = Split-Path -Parent $suite }
$suiteJson = if ($suite) { Get-Content (Join-Path $suite 'suite.json') -Raw | ConvertFrom-Json }
$astra = if ($suiteJson) { Join-Path $suite (@($suiteJson.other) + @($suiteJson.mods) | Where-Object { $_.id -eq 'astraterra' } | Select-Object -First 1).folder } else { Join-Path $root '..\forks\AstraTerra' }
$raw = if ($env:EARTH_RAW) { $env:EARTH_RAW } elseif (Test-Path (Join-Path $root 'rawdata')) { Join-Path $root 'rawdata' } elseif ($suite) { Join-Path $suite 'data\earth-raw' } else { Join-Path $root 'rawdata' }
$research = if ($env:EARTH_RESEARCH) { $env:EARTH_RESEARCH } else { 'C:\VS mods\data\earth-research' }
# the GLO-90 store ElevationTests reads with --store (41 tiles or more), or none
$glo90 = @($(if ($env:EARTH_STORE) { Join-Path $env:EARTH_STORE 'glo90' }),
    (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth\glo90'),
    (Join-Path $env:APPDATA 'VintagestoryData-agentbridge\ModData\earth\glo90')) |
    Where-Object { $_ -and (Test-Path $_) -and @(Get-ChildItem $_ -Filter '*.egl' -ErrorAction SilentlyContinue | Select-Object -First 41).Count -ge 41 } |
    Select-Object -First 1
if (-not $Out) { $Out = Join-Path 'C:\VS mods\work' ('earth-tests-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
New-Item -ItemType Directory -Force $Out | Out-Null

# Project, arguments ({root}, {out}, {raw}), needs (game, raw), minutes on this PC (14 November 2026), slow (left out by -Quick);
# Store: --store={the GLO-90 store} added where there is one; Game: run on the game's .NET (DOTNET_ROLL_FORWARD=LatestMajor)
$table = @(
    @{ P = 'ClimateDataTests';        A = @('{root}');                 N = @();        M = 0.3 }
    @{ P = 'SeasonTests';             A = @('{root}');                         N = @();        M = 0.1 }
    @{ P = 'ColumnStoreTests';        A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'CompositionTests';        A = @('{root}');                 N = @('game');  M = 0.1 }
    @{ P = 'DataReadersTests';        A = @('{root}');                 N = @();        M = 0.3 }
    @{ P = 'DataTablesTests';         A = @('{root}');                 N = @('game');  M = 0.3 }
    @{ P = 'DepGraphTests';           A = @('{root}', '{out}\depgraph'); N = @('game'); M = 0.5 }
    @{ P = 'EarthMapTests';           A = @('{root}', '384');          N = @('game');  M = 3.5; Slow = $true }
    @{ P = 'EarthWorldOptionsTests';  A = @('{root}');                 N = @('game');  M = 0.2 }
    @{ P = 'ElevationTests';          A = @('{raw}\copernicus-glo90-sample', '{root}\data\glo90-tiles.bin', '{out}\elevation-work', '{raw}\copernicus-glo90'); N = @('raw'); M = 1.1; Store = $true; Game = $true }
    @{ P = 'FloodplainTests';         A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'HandlerOrderProbeTests';  A = @();                         N = @('game');  M = 0.1 }
    @{ P = 'GridLakesTests';          A = @('{root}');                 N = @('game');  M = 0.3 }
    @{ P = 'GroundColumnsTests';      A = @('{root}');                 N = @();        M = 1.6 }
    @{ P = 'GroundDownloadTests';     A = @();                         N = @();        M = 1 }
    @{ P = 'ModelCacheTests';         A = @('{root}');                 N = @('game');  M = 2 }
    @{ P = 'ModSystemOrderTests';     A = @();                         N = @();        M = 0.2 }
    @{ P = 'OreDepositsTests';        A = @();                         N = @();        M = 0.1 }
    @{ P = 'OpenLandTests';           A = @('{root}');                 N = @();        M = 0.5 }
    @{ P = 'OreLayersTests';          A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'PatchVanillaTests';       A = @('{root}');                 N = @('game');  M = 0.1 }
    @{ P = 'PlacementTests';          A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'PlaytestIssuesTests';     A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'PlaytestReviewTests';     A = @('{root}');                 N = @('game');  M = 0.3 }
    @{ P = 'LowReliefTests';          A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'DesertGroundTests';       A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'RangesTests';             A = @('{root}');                 N = @();        M = 0.3 }
    @{ P = 'RealOresTests';           A = @('{root}');                 N = @('game');  M = 2.0 }
    @{ P = 'ReflectionContractTests'; A = @('{root}');                 N = @('game');  M = 0.1 }
    @{ P = 'RegionalFaunaTests';      A = @('{root}');                 N = @();        M = 0.4 }
    @{ P = 'RegionalGeologyTests';    A = @('{root}');                 N = @('game');  M = 4.8; Slow = $true }
    @{ P = 'RegionalOresTests';       A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'RegionalPlantsTests';     A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'RegionalTreesTests';      A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'RequiredModsTests';       A = @('{root}');                 N = @('game');  M = 0.1 }
    @{ P = 'RiverIndexTests';         A = @('{out}\riverindex-report.txt'); N = @();   M = 0.2 }
    @{ P = 'RiverWaterTests';         A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'RoadsTests';              A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'SavedWorldDigestTests';   A = @('{root}');                 N = @('game');  M = 1.0 }
    @{ P = 'SeasonDataTests';         A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'SweepMemoryTests';        A = @('{root}');                 N = @('game');  M = 3.5; Slow = $true }
    @{ P = 'ServerToolsTests';        A = @();                         N = @();        M = 0.2 }
    @{ P = 'SiteDriversTests';        A = @();                         N = @();        M = 0.1 }
    @{ P = 'SelfTestPlacesTests';     A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'SkyLongitudeTests';       A = @('{root}', '{astra}\src\AstraTerra\bin\Release\net10.0\AstraTerra.dll', '{astra}\dist\AstraTerra-0.15.0.zip'); N = @('game');  M = 0.1 }
    @{ P = 'SoilTests';               A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'SpawnDistributionTests';  A = @('{root}');                 N = @();        M = 12.5; Slow = $true }
    @{ P = 'StreamsTests';            A = @('{root}');                 N = @('game');  M = 0.1 }
    @{ P = 'TerrainExpansionTests';   A = @('{root}');                 N = @('game');  M = 0.7 }
    @{ P = 'TerrainRulesTests';       A = @();                         N = @();        M = 0.1 }
    @{ P = 'VerticalProfileTests';    A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'VolcanoTests';            A = @('{root}');                 N = @();        M = 0.5 }
    @{ P = 'WaterTableTests';         A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'WeatherContractTests';    A = @('{root}');                 N = @();        M = 0.2 }
    @{ P = 'WeatherTests';            A = @('{root}');                 N = @();        M = 7.5; Slow = $true }
    @{ P = 'WetlandTests';            A = @('{root}');                 N = @();        M = 0.1 }
    @{ P = 'ZoneTests';               A = @('{root}');                 N = @();        M = 0.2 }
)
# folders under tests\ that are not test projects of their own (DataReleaseCheck asks the data releases over the network,
# EA-0191: run by hand before a release, Earth's AGENTS.md)
# (SU-0013 phase 0: HandlerOrderProbe is a server mod for tools/Start-HeadlessEarth.ps1, not a test of its own)
# (SU-0013 B2-Probe: SelfTestProbe is Earth's self-test, a server mod tools/run_selftest.sh builds and loads)
$notProjects = @('fixtures', 'out', 'RawElevationSurvey', 'RequiredModsServerProbe', 'TerrainHandlerProbe', 'HandlerOrderProbe', 'SelfTestProbe', 'Earth.Core.Tests.Common', 'DataReleaseCheck')

$listed = $table | ForEach-Object { $_.P }
$folders = Get-ChildItem (Join-Path $root 'tests') -Directory | Where-Object { Test-Path (Join-Path $_.FullName "$($_.Name).csproj") } | ForEach-Object Name
$unlisted = $folders | Where-Object { $_ -notin $listed -and $_ -notin $notProjects }
$gone = $listed | Where-Object { $_ -notin $folders }

function Has([string]$need) {
    switch ($need) {
        'game' { return Test-Path (Join-Path $VintageStoryPath 'VintagestoryAPI.dll') }
        'raw' { return Test-Path (Join-Path $raw 'copernicus-glo90-sample') }
        default { return $false }
    }
}

function Read-Result([int]$Code, [string]$Log) {
    $lines = @(Select-String -LiteralPath $Log -CaseSensitive -Pattern '^SKIPPED (\d+): (.+)$')
    $count = 0L
    foreach ($line in $lines) { $count += [long]$line.Matches[0].Groups[1].Value }
    $result = if ($Code -eq 3 -and $lines.Count -eq 0) { 'FAIL (exit 3 without a SKIPPED line)' }
        elseif ($Code -ne 0 -and $Code -ne 3) { "FAIL ($Code)" }
        elseif ($Strict -and $lines.Count -gt 0) { 'FAIL (skipped under -Strict)' }
        elseif ($lines.Count -gt 0) { 'pass, part skipped' }
        elseif ($Code -eq 0) { 'pass' } else { "FAIL ($Code)" }
    return [pscustomobject]@{ Result = $result; Skipped = $count }
}

$results = New-Object System.Collections.Generic.List[object]
# (Windows PowerShell 5.1 makes a native command's stderr lines errors; under Stop they would end the run)
$ErrorActionPreference = 'Continue'
# (-Only Check-Folders alone needs no build)
$foldersOnly = $Only -and @($Only | Where-Object { $_ -ne 'Check-Folders' }).Count -eq 0
if (-not $NoBuild -and -not $foldersOnly) {
    $t0 = Get-Date
    $log = Join-Path $Out 'EarthMap-build.txt'
    # (FP-19) packed into this run's own folder, never over release\ (whose zip of this version may be the published one)
    $releaseDir = Join-Path $Out 'release'
    & dotnet build (Join-Path $root 'EarthMap.csproj') -c Release "-p:ReleaseDir=$releaseDir" "-p:VintageStoryPath=$VintageStoryPath" 2>&1 | Out-File -FilePath $log -Encoding utf8
    $env:EARTH_RELEASE_DIR = $releaseDir
    $ok = $LASTEXITCODE -eq 0
    $results.Add([pscustomobject]@{ Test = 'EarthMap build'; Result = $(if ($ok) { 'pass' } else { 'FAIL' }); Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $log })
    if (-not $ok) { Write-Host "The build failed: $log"; $results | Format-Table -AutoSize; exit 1 }
}

foreach ($t in $table) {
    if ($Only -and $t.P -notin $Only) { continue }
    if ($Quick -and $t.Slow) { $results.Add([pscustomobject]@{ Test = $t.P; Result = 'skip'; Seconds = 0; Note = "-Quick (about $($t.M) min)" }); continue }
    $missing = @($t.N | Where-Object { -not (Has $_) })
    if ($missing.Count -gt 0) { $results.Add([pscustomobject]@{ Test = $t.P; Result = 'skip'; Seconds = 0; Note = 'needs ' + ($missing -join ', ') }); continue }
    $arguments = @($t.A | ForEach-Object { $_.Replace('{root}', $root).Replace('{out}', $Out).Replace('{raw}', $raw).Replace('{astra}', $astra) })
    if ($t.Store -and $glo90) { $arguments += "--store=$glo90" }
    $log = Join-Path $Out "$($t.P).txt"
    $t0 = Get-Date
    Write-Host ("{0,-24} ..." -f $t.P) -NoNewline
    $rollForward = $env:DOTNET_ROLL_FORWARD
    if ($t.Game) { $env:DOTNET_ROLL_FORWARD = 'LatestMajor' }
    & dotnet run -c Release --project (Join-Path $root "tests\$($t.P)") "-p:VintageStoryPath=$VintageStoryPath" -- @arguments 2>&1 | Out-File -FilePath $log -Encoding utf8
    $code = $LASTEXITCODE
    $env:DOTNET_ROLL_FORWARD = $rollForward
    $s = [int]((Get-Date) - $t0).TotalSeconds
    $last = (Get-Content $log -Tail 1 -ErrorAction SilentlyContinue)
    # Read the whole log: an exit-0 project can also report skipped checks.
    $reported = Read-Result $code $log
    $result = $reported.Result
    Write-Host (" {0} ({1} s)" -f $result, $s)
    if ($t.Store) { $last = $(if ($glo90) { '(with the store) ' } else { '(no GLO-90 store here: FetchFile and StreamPart untested) ' }) + $last }
    $results.Add([pscustomobject]@{ Test = $t.P; Result = $result; Skipped = $reported.Skipped; Seconds = $s; Note = $(if ($code -eq 0 -or $code -eq 3) { $last } else { $log }) })
}

if ($Python -and -not $Only) {
    $py = Join-Path $root '.venv\Scripts\python.exe'
    foreach ($script in Get-ChildItem (Join-Path $root 'tests\RegionalOresTests') -Filter 'test_*.py') {
        $name = 'py ' + $script.Name
        if (-not (Test-Path $py)) { $results.Add([pscustomobject]@{ Test = $name; Result = 'skip'; Seconds = 0; Note = 'needs .venv' }); continue }
        $log = Join-Path $Out ($script.BaseName + '.txt')
        $t0 = Get-Date
        $env:EARTH_RESEARCH = $research
        & $py -I $script.FullName 2>&1 | Out-File -FilePath $log -Encoding utf8
        $code = $LASTEXITCODE
        $reported = Read-Result $code $log
        $results.Add([pscustomobject]@{ Test = $name; Result = $reported.Result; Skipped = $reported.Skipped; Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $log })
    }
}

# (SU-0013 B2-Probe) the self-test's test mod, in -Quick too: built from a copy of its sources against this checkout's
# EarthMap.dll, as tools/run_selftest.sh builds it (its references and Earth's InternalsVisibleTo), then its mod systems
# read from the DLL: exactly EarthMap.SelfTest at 1.5, the order Earth's own start-order rulers no longer see
if (-not $foldersOnly -and (-not $Only -or 'SelfTestProbe' -in $Only)) {
    $t0 = Get-Date
    $log = Join-Path $Out 'SelfTestProbe.txt'
    $probe = Join-Path $Out 'selftest-probe'
    New-Item -ItemType Directory -Force (Join-Path $probe 'src') | Out-Null
    Copy-Item (Join-Path $root 'tests\SelfTestProbe\*') (Join-Path $probe 'src') -Include '*.cs', '*.csproj', 'modinfo.json', 'places.txt'
    $earthDll = Join-Path $root 'bin\Release\mod\EarthMap.dll'
    & dotnet build (Join-Path $probe 'src\SelfTestProbe.csproj') -c Release -nologo "-p:EarthDll=$earthDll" "-p:VintageStoryPath=$VintageStoryPath" -o (Join-Path $probe 'bin') 2>&1 | Out-File -FilePath $log -Encoding utf8
    $note = "build failed: $log"
    $ok = $LASTEXITCODE -eq 0
    if ($ok) {
        $listing = @(& dotnet run -c Release --project (Join-Path $root 'tools\ModSystemOrder') -- (Join-Path $probe 'bin\EarthSelfTest.dll') --game $VintageStoryPath 2>&1 | ForEach-Object { "$_" })
        $listing | Out-File -FilePath $log -Append -Encoding utf8
        $systems = @($listing | Where-Object { $_ -match '^\S+\s+\S+$' -and $_ -notmatch ' mod systems$' } | ForEach-Object { ($_ -split '\s+') -join ' ' })
        $ok = $LASTEXITCODE -eq 0 -and $systems.Count -eq 1 -and $systems[0] -ceq '1.5 EarthMap.SelfTest'
        $note = if ($ok) { 'builds against EarthMap.dll; one mod system, EarthMap.SelfTest at 1.5' } else { "mod systems: $($systems -join '; '); $log" }
    }
    $results.Add([pscustomobject]@{ Test = 'SelfTestProbe'; Result = $(if ($ok) { 'pass' } else { 'FAIL' }); Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $note })
}

# Folder map (SU-0013 plan 5.7): the hub's tools\Check-Folders.ps1 on this checkout against its AGENTS.md, in -Quick too
# (a gate, not an option: a missing hub script fails the row; SUITE_FOLDER_CHECK names another copy of the script)
if (-not $Only -or 'Check-Folders' -in $Only) {
    $checker = if ($env:SUITE_FOLDER_CHECK) { $env:SUITE_FOLDER_CHECK } else { 'C:\VS mods\tools\Check-Folders.ps1' }
    if (-not (Test-Path $checker)) { $results.Add([pscustomobject]@{ Test = 'Check-Folders'; Result = 'FAIL'; Seconds = 0; Note = "no $checker (the hub's folder check)" }) }
    else {
        $log = Join-Path $Out 'Check-Folders.txt'
        $t0 = Get-Date
        & powershell -NoProfile -File $checker -Repo $root 2>&1 | Out-File -FilePath $log -Encoding utf8
        $code = $LASTEXITCODE
        $last = (Get-Content $log -Tail 1 -ErrorAction SilentlyContinue)
        $reported = Read-Result $code $log
        $results.Add([pscustomobject]@{ Test = 'Check-Folders'; Result = $reported.Result; Skipped = $reported.Skipped; Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $(if ($code -eq 0) { $last } else { "$last; $log" }) })
    }
}

# (SU-0013 B1, R3) the ruler tools' own planted tests, in -Quick too: the handler-order compare (R1) and the same-process
# reload checker (R2), and the bench sequence against a stand-in AgentBridge (R2, after Codex's G4 review); -Only
# HandlerOrderCompare, SameProcessReload or ReloadBench runs one alone
foreach ($tool in @(@{ Name = 'HandlerOrderCompare'; Script = 'tools\HandlerOrderCompare\Compare-HandlerOrder.Tests.ps1' }, @{ Name = 'SameProcessReload'; Script = 'tools\Test-SameProcessReload.Tests.ps1' }, @{ Name = 'ReloadBench'; Script = 'tools\Start-ReloadBench.Tests.ps1'; Args = @('-VintageStoryPath', $VintageStoryPath) }, @{ Name = 'InvokeRulerAllowances'; Script = 'tools\Invoke-Ruler.Tests.ps1' })) {
    if ($Only -and $tool.Name -notin $Only) { continue }
    $log = Join-Path $Out "$($tool.Name).txt"
    $t0 = Get-Date
    $toolArgs = @(if ($tool.Args) { $tool.Args })
    & powershell -NoProfile -File (Join-Path $root $tool.Script) @toolArgs 2>&1 | Out-File -FilePath $log -Encoding utf8
    $code = $LASTEXITCODE
    $last = (Get-Content $log -Tail 1 -ErrorAction SilentlyContinue)
    $reported = Read-Result $code $log
    $results.Add([pscustomobject]@{ Test = $tool.Name; Result = $reported.Result; Skipped = $reported.Skipped; Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $(if ($code -eq 0) { $last } else { "$last; $log" }) })
}

# (fix window T1, T2) the ruler's offline planted tests (level B 18's record version, replay-only soils, road places; the
# probe's refusals and health; the saved-world fixtures' keys), in -Quick too: the ruler built from this checkout against its
# EarthMap.dll, as Invoke-Ruler builds it; -Only RulerSelfTest
if (-not $foldersOnly -and (-not $Only -or 'RulerSelfTest' -in $Only)) {
    $t0 = Get-Date
    $log = Join-Path $Out 'RulerSelfTest.txt'
    $rulerBin = Join-Path $Out 'ruler-bin'
    & dotnet build (Join-Path $root 'tests\Ruler\EarthRuler.csproj') -c Release -nologo "-p:EarthDll=$(Join-Path $root 'bin\Release\mod\EarthMap.dll')" "-p:VintageStoryPath=$VintageStoryPath" -o $rulerBin 2>&1 | Out-File -FilePath $log -Encoding utf8
    $code = $LASTEXITCODE
    if ($code -eq 0) {
        # (the ruler loads EarthMap.dll from beside itself, as Invoke-Ruler puts the candidate's there)
        Copy-Item (Join-Path $root 'bin\Release\mod\EarthMap.dll') $rulerBin -Force
        & dotnet (Join-Path $rulerBin 'EarthRuler.dll') levelb-selftest (Join-Path $Out 'ruler-selftest') 2>&1 | Out-File -FilePath $log -Append -Encoding utf8
        $code = $LASTEXITCODE
        # (EA-0355) the saved worlds' reference rings: only an explained difference makes one
        & dotnet (Join-Path $rulerBin 'EarthRuler.dll') saved-rings-selftest (Join-Path $Out 'saved-rings-selftest') 2>&1 | Out-File -FilePath $log -Append -Encoding utf8
        if ($LASTEXITCODE -ne 0) { $code = $LASTEXITCODE }
        # (T2, EA-0284) the probe's refusals and health checks; the model's need the data store (the GLO-90 store's parent)
        $probeStore = if ($glo90) { Split-Path -Parent $glo90 } else { '-' }
        & dotnet (Join-Path $rulerBin 'EarthRuler.dll') probe-selftest (Join-Path $root 'bin\Release\mod') $probeStore (Join-Path $root 'tests\Ruler\matrix') 2>&1 | Out-File -FilePath $log -Append -Encoding utf8
        if ($LASTEXITCODE -ne 0) { $code = $LASTEXITCODE }
        # (T2, EA-0306) the saved-world fixtures against their pinned keys, and planted damage to one
        & dotnet run -c Release --project (Join-Path $root 'tests\SavedWorldDigestTests') "-p:VintageStoryPath=$VintageStoryPath" -- $root --selftest 2>&1 | Out-File -FilePath $log -Append -Encoding utf8
        if ($LASTEXITCODE -ne 0) { $code = $LASTEXITCODE }
    }
    $last = (Get-Content $log -Tail 1 -ErrorAction SilentlyContinue)
    $reported = Read-Result $code $log
    $results.Add([pscustomobject]@{ Test = 'RulerSelfTest'; Result = $reported.Result; Skipped = $reported.Skipped; Seconds = [int]((Get-Date) - $t0).TotalSeconds; Note = $(if ($code -eq 0) { $last } else { "$last; $log" }) })
}

foreach ($u in $unlisted) { $results.Add([pscustomobject]@{ Test = $u; Result = 'FAIL'; Seconds = 0; Note = 'a test project not in tests\Run-All.ps1''s table: add its line' }) }
foreach ($g in $gone) { if (-not $Only) { $results.Add([pscustomobject]@{ Test = $g; Result = 'FAIL'; Seconds = 0; Note = 'in the table but not under tests\' }) } }

foreach ($row in $results) {
    if ($Strict -and $row.Result -eq 'skip') { $row.Result = 'FAIL (skipped under -Strict)' }
    if (-not $row.PSObject.Properties['Skipped']) { $row | Add-Member -NotePropertyName Skipped -NotePropertyValue ([long]0) }
}
$results | Select-Object Test, Result, Skipped, Seconds, Note | Format-Table -AutoSize -Wrap | Out-String -Width 200 | Tee-Object -FilePath (Join-Path $Out 'summary.txt') | Write-Host
$failed = @($results | Where-Object { $_.Result -like 'FAIL*' }).Count
$partial = @($results | Where-Object { $_.Result -eq 'pass, part skipped' }).Count
$checksSkipped = ($results | Measure-Object -Property Skipped -Sum).Sum
Write-Host ("{0} run, {1} failed, {2} skipped (whole), {3} passed with part skipped ({4} checks skipped); logs in {5}" -f @($results | Where-Object { $_.Result -ne 'skip' }).Count, $failed, @($results | Where-Object { $_.Result -eq 'skip' }).Count, $partial, $checksSkipped, $Out)
exit $(if ($failed -gt 0) { 1 } else { 0 })
