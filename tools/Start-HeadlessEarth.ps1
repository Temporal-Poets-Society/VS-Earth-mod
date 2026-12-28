<#
.SYNOPSIS
Starts a headless server once with a given Earth beside Cylinder World, Hydrology, any other mods and the handler order
probe (tests/HandlerOrderProbe), creates a new Earth world, records the live world generation handlers and Harmony patches,
and stops (SU-0013 phase 0, plan 5.4 and section 6).

.DESCRIPTION
-Out must be a new or empty folder: the script refuses anything else before it does anything (review 1), so a record of an
earlier run can never stand for this one. Everything it builds and writes is under -Out (review 8): the probe's sources are
copied there and built there, and the server's data folder is -Out\server.
The probe writes the run's ID (-RunId, a new GUID by default), the SHA-256 of the EarthMap.dll the server loaded and of
the whole Earth package it loaded (a manifest of every file: code, assets, modinfo, worldconfig) into its record and the
server log; the script accepts the record only when all three are this run's (-EarthMod), and exits 0 only then.
Uses tools/run_selftest.sh in Git Bash with Earth's self-test off, downloads off (a missing data file fails the world), and
the probe stopping the server -StopAfter seconds after the game runs. Earth's data store is copied from -EarthData (glo90
linked as a junction, removed again afterwards with cmd's rmdir, never by a recursive delete). Writes into -Out:
  handler-order.json   the probe's record (world generation handlers per pass, mod systems, Harmony patches)
  server-main.log      the server's log
  mods.txt             the packages it ran with, with their SHA-256
  verdict.txt          the run ID, the DLL hash and what was accepted
Nothing is installed into the player's game.
-EarthConfig adds settings to the run's ModConfig/earth.json (JSON, run_selftest.sh's EARTH_CONFIG), -EarthOptions sets
Earth tab options of the new world ("key=value;...", run_selftest.sh's --earth): tools/Test-PatchOrder.ps1's starts.

.EXAMPLE
powershell -File tools\Start-HeadlessEarth.ps1 -EarthMod bin\Release\mod -Out "C:\VS mods\work\handler-order-1"
#>
param(
    [Parameter(Mandatory)][string]$EarthMod,
    [Parameter(Mandatory)][string]$Out,
    [string]$RunId = ([guid]::NewGuid().ToString()),
    [string]$CwZip,
    [string]$HydroZip,
    [string[]]$ExtraMods = @(),
    [string]$GamePath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [string]$EarthData = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [int]$StopAfter = 3,
    [int]$Port = 0,
    [string]$Style = 'earth',
    [string]$EarthConfig = '',
    [string]$EarthOptions = '',
    [switch]$KeepServer
)
$ErrorActionPreference = 'Stop'
# (review 1) first of all: a fresh output, so nothing of an earlier run is left to be read as this run's
if ((Test-Path $Out) -and @(Get-ChildItem $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty (each run needs a folder of its own)"; exit 1 }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$player = Join-Path $env:APPDATA 'VintagestoryData'
function Newest([string]$id) {
    @(Get-ChildItem (Join-Path $player 'Mods') -Filter "$id-*.zip" -ErrorAction SilentlyContinue | Sort-Object Name -Descending)[0].FullName
}
if (-not $CwZip) { $CwZip = Newest 'cylinderworld' }
if (-not $HydroZip) { $HydroZip = Newest 'hydrology' }
$EarthMod = (Resolve-Path $EarthMod).Path
$server = Join-Path $Out 'server'
$verdict = Join-Path $Out 'verdict.txt'
"run $RunId" | Set-Content $verdict -Encoding utf8

# the Earth DLL this run must see loaded
function Get-EarthDllSha([string]$mod) {
    if (Test-Path $mod -PathType Container) { return (Get-FileHash (Join-Path $mod 'EarthMap.dll') -Algorithm SHA256).Hash.ToLowerInvariant() }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [System.IO.Compression.ZipFile]::OpenRead($mod)
    try {
        $e = $z.GetEntry('EarthMap.dll'); if (-not $e) { return 'no EarthMap.dll' }
        $s = $e.Open(); try { $sha = [Security.Cryptography.SHA256]::Create(); return ([BitConverter]::ToString($sha.ComputeHash($s)) -replace '-', '').ToLowerInvariant() } finally { $s.Dispose() }
    }
    finally { $z.Dispose() }
}
# (second review, finding 1) the whole Earth package as one hash: one line per file, its path relative to the mod (with /),
# a tab, its SHA-256 and a newline, sorted ordinally, then the SHA-256 of that text in UTF-8. tests/HandlerOrderProbe makes
# the same of the mod the server loaded (PackageManifest).
function Get-PackageManifest([string]$mod) {
    $sha = [Security.Cryptography.SHA256]::Create()
    function Hex([byte[]]$b) { ([BitConverter]::ToString($b) -replace '-', '').ToLowerInvariant() }
    $entries = New-Object System.Collections.Generic.List[string]
    if (Test-Path $mod -PathType Container) {
        $full = (Resolve-Path $mod).Path.TrimEnd('\')
        foreach ($f in Get-ChildItem $full -Recurse -File -Force) {
            $entries.Add($f.FullName.Substring($full.Length + 1).Replace('\', '/') + "`t" + (Hex $sha.ComputeHash([IO.File]::ReadAllBytes($f.FullName))))
        }
    }
    else {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $z = [System.IO.Compression.ZipFile]::OpenRead($mod)
        try {
            foreach ($e in $z.Entries) {
                if ($e.FullName.EndsWith('/')) { continue }
                $s = $e.Open(); try { $entries.Add($e.FullName.Replace('\', '/') + "`t" + (Hex $sha.ComputeHash($s))) } finally { $s.Dispose() }
            }
        }
        finally { $z.Dispose() }
    }
    $sorted = $entries.ToArray()
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    $text = -join ($sorted | ForEach-Object { $_.Substring(0, $_.IndexOf("`t")) + "`t" + $_.Substring($_.IndexOf("`t") + 1) + "`n" })
    return [pscustomobject]@{ Sha = (Hex $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))); Files = $sorted.Length }
}
$expectedDll = Get-EarthDllSha $EarthMod
$expectedPackage = Get-PackageManifest $EarthMod
"earth $expectedDll ($EarthMod), package $($expectedPackage.Sha) ($($expectedPackage.Files) files)" | Add-Content $verdict -Encoding utf8

# the probe, from a copy of its sources under -Out, built there (bin and obj), zipped as a mod
$probeSrc = Join-Path $Out 'probe-src'
New-Item -ItemType Directory -Force $probeSrc | Out-Null
Get-ChildItem (Join-Path $root 'tests\HandlerOrderProbe') -File | Where-Object { $_.Extension -in '.cs', '.csproj', '.json' } | Copy-Item -Destination $probeSrc
$probeBin = Join-Path $Out 'probe-bin'
$prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
& dotnet build (Join-Path $probeSrc 'HandlerOrderProbe.csproj') -c Release "-p:VintageStoryPath=$GamePath" -o $probeBin -v q -nologo 2>&1 | Out-File (Join-Path $Out 'probe-build.txt') -Encoding utf8
$built = $LASTEXITCODE -eq 0
$ErrorActionPreference = $prev
if (-not $built) { Write-Host "the handler order probe did not build (see $(Join-Path $Out 'probe-build.txt'))"; 'probe did not build' | Add-Content $verdict; exit 1 }
$probeZip = Join-Path $Out 'earthhandlerorderprobe.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($probeZip, 'Create')
[void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $probeSrc 'modinfo.json'), 'modinfo.json')
[void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $probeBin 'HandlerOrderProbe.dll'), 'HandlerOrderProbe.dll')
$zip.Dispose()

function Hash([string]$p) {
    if (Test-Path $p -PathType Leaf) { return (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() }
    $dll = Get-ChildItem $p -Filter '*.dll' | Select-Object -First 1
    if ($dll) { return 'dll ' + (Get-FileHash $dll.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    return 'folder'
}
$all = @($EarthMod, $CwZip, $HydroZip) + $ExtraMods + @($probeZip)
foreach ($p in $all) { if (-not $p -or -not (Test-Path $p)) { Write-Host "missing package: '$p'"; "missing package $p" | Add-Content $verdict; exit 1 } }
$all | ForEach-Object { "{0}  {1}" -f (Hash $_), $_ } | Set-Content (Join-Path $Out 'mods.txt') -Encoding utf8
Get-Content (Join-Path $Out 'mods.txt') | ForEach-Object { Write-Host "  $_" }

$bash = @('C:\Program Files\Git\bin\bash.exe', (Get-Command bash -ErrorAction SilentlyContinue).Source) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $bash) { throw 'Git Bash is needed for tools/run_selftest.sh' }
if ($Port -eq 0) { $Port = Get-Random -Minimum 42100 -Maximum 42900 }
$record = Join-Path $Out 'handler-order.json'

$saved = @{}
foreach ($k in 'TESTSERVER', 'EARTH_ZIP', 'CW_ZIP', 'HYDRO_ZIP', 'EXTRA_MODS', 'SELFTEST', 'PORT', 'VINTAGE_STORY', 'EARTH_DATA', 'HANDLER_ORDER_OUT', 'HANDLER_ORDER_STOP', 'HANDLER_ORDER_RUN_ID', 'EARTH_CONFIG') { $saved[$k] = [Environment]::GetEnvironmentVariable($k) }
try {
    # Git Bash takes C:/... paths as they are, and run_selftest.sh's Python turns / into \ for the server's config
    function Fwd([string]$p) { $p.Replace('\', '/') }
    $env:TESTSERVER = Fwd $server
    $env:EARTH_ZIP = Fwd $EarthMod
    $env:CW_ZIP = Fwd $CwZip
    $env:HYDRO_ZIP = Fwd $HydroZip
    $env:EXTRA_MODS = (@($ExtraMods) + @($probeZip) | ForEach-Object { Fwd $_ }) -join ';'
    $env:SELFTEST = '{"Enabled": false}'
    $env:PORT = "$Port"
    $env:VINTAGE_STORY = Fwd $GamePath
    $env:EARTH_DATA = Fwd $EarthData
    $env:HANDLER_ORDER_OUT = $record
    $env:HANDLER_ORDER_STOP = "$StopAfter"
    $env:HANDLER_ORDER_RUN_ID = $RunId
    $env:EARTH_CONFIG = $EarthConfig
    "earth config $(if ($EarthConfig) { $EarthConfig } else { '(defaults)' }); earth options $(if ($EarthOptions) { $EarthOptions } else { '(the style''s)' })" | Add-Content $verdict -Encoding utf8
    # (single quotes inside: Windows PowerShell drops the inner double quotes of a native command's argument)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    # (the options go in single quotes; a value may not hold one)
    if ($EarthOptions.Contains("'")) { throw "-EarthOptions may not hold a single quote" }
    $earthArg = if ($EarthOptions) { " --earth '$EarthOptions'" } else { '' }
    & $bash -lc ("cd '{0}' && tools/run_selftest.sh --style {1}{2}" -f (Fwd $root), $Style, $earthArg) 2>&1 |
        Tee-Object -FilePath (Join-Path $Out 'run.txt') | Select-Object -Last 15 | ForEach-Object { Write-Host "  $_" }
    $ErrorActionPreference = $prev
}
finally {
    foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
    Copy-Item (Join-Path $server 'Logs\server-main.log') (Join-Path $Out 'server-main.log') -ErrorAction SilentlyContinue
    $junction = Join-Path $server 'ModData\earth\glo90'
    if (Test-Path $junction) { cmd /c rmdir "$junction" | Out-Null }
    if (-not $KeepServer -and -not (Test-Path $junction)) { Remove-Item -Recurse -Force $server -ErrorAction SilentlyContinue }
}

# (review 1) the record counts only if it is this run's, from this Earth
if (-not (Test-Path $record)) { Write-Host "the probe wrote no record; see $(Join-Path $Out 'server-main.log')"; 'no record' | Add-Content $verdict; exit 1 }
$r = Get-Content $record -Raw -Encoding utf8 | ConvertFrom-Json
$log = Join-Path $Out 'server-main.log'
$logOk = (Test-Path $log) -and [bool](Select-String -Path $log -SimpleMatch "HANDLERORDER run $RunId earth $expectedDll package $($expectedPackage.Sha)" -Quiet)
if ($r.runId -ne $RunId -or $r.earthDllSha256 -ne $expectedDll -or $r.earthPackageSha256 -ne $expectedPackage.Sha -or -not $logOk) {
    $why = "the record is not this run's: run $($r.runId) (expected $RunId), earth $($r.earthDllSha256) (expected $expectedDll), package $($r.earthPackageSha256) (expected $($expectedPackage.Sha)), log line $(if ($logOk) { 'seen' } else { 'missing' })"
    Write-Host $why; $why | Add-Content $verdict; exit 1
}
'accepted: the record and the log carry this run ID, this EarthMap.dll and this package' | Add-Content $verdict
"config (the run's ModConfig/earth.json) $($r.earthConfigSha256)" | Add-Content $verdict
Write-Host "handler order: $record (run $RunId, EarthMap.dll $expectedDll, package $($expectedPackage.Sha))"
exit 0
