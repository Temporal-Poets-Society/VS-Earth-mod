<#
.SYNOPSIS
Earth's game surface on two game versions side by side (SU-0013 phase 0, plan 5.4 and 8.2 step 7): the port's break list.

.DESCRIPTION
Copies tools/VsApiCheck's sources into -Out and builds them there once per game (it compiles against the game it checks),
so nothing is written into the repository, not even obj (review 8). Each build first runs its own self-tests (exact
binding of lookups, review 6; the JSON patch replay, review 11) and stops the run if one fails. Then it runs on the base
game (the one Earth is built for) and on the target: it verifies in the game's IL the vanilla handlers the tables replace
(review 7), binds every PatchVanilla table as Earth does (all lines, not only the first as tests/PatchVanillaTests),
patches the patches outside the tables, replays every lookup Earth makes by name, replays Earth's JSON asset patches on
the game's assets and compiles src against the game. The base run should show nothing; what the target run shows is the
break list. Writes vsapi-<version>.json and .md for both into -Out. Nothing is installed or downloaded.

.EXAMPLE
powershell -File tools\Check-VsApi.ps1 -Target "$env:APPDATA\Vintagestory-1.23.0-pre.1"
#>
param(
    [Parameter(Mandatory)][string]$Target,
    [string]$Base = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [string]$EarthRoot,
    [string]$EarthDll,
    [string]$Out = $(Join-Path 'C:\VS mods\work' ('vsapi-' + (Get-Date -Format 'yyyyMMdd-HHmmss')))
)
$ErrorActionPreference = 'Stop'
if (-not $EarthRoot) { $EarthRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
if (-not $EarthDll) { $EarthDll = Join-Path $EarthRoot 'bin\Release\mod\EarthMap.dll' }
if (-not (Test-Path $EarthDll)) { throw "No $EarthDll : build EarthMap.csproj -c Release first (against the base game)" }
if ((Test-Path $Out) -and @(Get-ChildItem $Out -Force).Count -gt 0) { throw "$Out is not empty: give each run a folder of its own" }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
Write-Host ("Earth {0}`n  EarthMap.dll SHA-256 {1}" -f $EarthDll, (Get-FileHash $EarthDll -Algorithm SHA256).Hash.ToLowerInvariant())

# the checker's sources, copied (no bin, no obj) so the builds write only under -Out
$src = Join-Path $Out 'src\VsApiCheck'
New-Item -ItemType Directory -Force $src | Out-Null
Get-ChildItem (Join-Path $EarthRoot 'tools\VsApiCheck') -File | Copy-Item -Destination $src
$failed = $false
foreach ($game in @($Base, $Target)) {
    $name = Split-Path $game -Leaf
    $bin = Join-Path $Out "bin-$name"
    $obj = (Join-Path $Out "obj-$name") + "/"
    $api = Join-Path $game 'VintagestoryAPI.dll'
    Write-Host ("{0}`n  VintagestoryAPI.dll SHA-256 {1}" -f $game, (Get-FileHash $api -Algorithm SHA256).Hash.ToLowerInvariant())
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & dotnet build (Join-Path $src 'VsApiCheck.csproj') -c Release "-p:VintageStoryPath=$game" "-p:BaseIntermediateOutputPath=$obj" -o $bin -v q -nologo 2>&1 | Out-File (Join-Path $Out "build-$name.txt") -Encoding utf8
    $built = $LASTEXITCODE -eq 0
    $ErrorActionPreference = $prev
    if (-not $built) { Write-Host "  the checker did not build against $game (see build-$name.txt)"; $failed = $true; continue }
    $env:DOTNET_ROLL_FORWARD = 'LatestMajor'
    $common = @('--earth-root', $EarthRoot, '--earth-dll', $EarthDll, '--base-game', $Base, '--game', $game, '--out', $Out)
    foreach ($test in '--self-test', '--asset-self-test') {
        & dotnet (Join-Path $bin 'VsApiCheck.dll') @common $test 2>&1 | Tee-Object -FilePath (Join-Path $Out "selftest-$name$test.txt") | Select-Object -Last 1 | ForEach-Object { Write-Host "  $_" }
        if ($LASTEXITCODE -ne 0) { Write-Host "  the checker's own test failed ($test): its answers on this game are not to be trusted"; $failed = $true }
    }
    if ($failed) { continue }
    & dotnet (Join-Path $bin 'VsApiCheck.dll') @common 2>&1 |
        Tee-Object -FilePath (Join-Path $Out "run-$name.txt") | ForEach-Object { Write-Host "  $_" }
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}
Write-Host "reports in $Out"
exit $(if ($failed) { 1 } else { 0 })
