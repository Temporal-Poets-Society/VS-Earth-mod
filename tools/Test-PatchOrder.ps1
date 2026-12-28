<#
.SYNOPSIS
(SU-0013, docs/architecture/target.md sections 6 and 11) The patch-order test: the run order of every Harmony patch on a
method Earth patches, and the mod systems' start order, on the four starts of gate G2 condition 5 (three headless server
starts and one client start), recorded as a reference or compared with one. Required before the weather pilot moves a
file that binds a patch, and before B1.

.DESCRIPTION
What it proves: the patches and their run order as registered once the server reaches EnumServerRunPhase.RunGame (the
probe records then, before any chunk is generated), and on the client once its level is ready; and the mod systems'
start order. It does not see a patch bound later (after RunGame, or only while chunks generate) nor what a patch does at
generation time: that order's effect on generated chunks is measured by the ruler's level B (each Earth handler's
recorded inputs replayed, outputs bit for bit) and the live check (docs/architecture/target.md section 6, plan 7.2).

The four starts, all required:
  default   a headless server, the default 1:100 Earth world
  ores      the same with earth.json's ExperimentalOreMaps on (Earth's ore maps: a third owner on GenDeposits.reloadWorldGen)
  fauna     the same with a supported animal mod (-FaunaMod, default the newest FotSA-Caninae zip of the player's Mods):
            Earth's regional fauna patches on the spawn checks
  client    a client needs the graphical game (the AgentBridge bench, which takes over the author's screen and runs only
            on the author's word), so it is not started here: on the bench, put the probe zip a server start built
            (<Out>\default\earthhandlerorderprobe.zip) beside Earth, Cylinder World and Hydrology and start an Earth world;
            the probe writes <data path>\handler-order-client.json once the level is ready. Pass it as -ClientRecord.
Each server start goes through tools/Start-HeadlessEarth.ps1, which builds tests/HandlerOrderProbe and accepts only a
record carrying its own run ID, EarthMap.dll and package. Each start must show what it is for (default: Cylinder World's
and Earth's patches on WeatherSystemBase.GetRainCloudness; ores: earth.regionalores on GenDeposits.reloadWorldGen; fauna:
earth.regionalfauna on GenCreatures.CanSpawnAtPosition; client: an Earth patch on ShaderRegistry.LoadShaderProgram),
else the run fails: a start that silently left its feature off would compare equal and prove nothing.

Every record must carry, for every patch kind on every method with an Earth owner, its run order as Harmony resolves it
(the probe's <kind>RunOrder, from Harmony's own sorter with each patch's owner; probe 3 or later): a record without one, or
with the probe's <kind>RunOrderError, is rejected. There is no fallback to registration order.

From each record, <Out>\patch-order-<start>.txt: the mods, every mod system in start order (its order as a round-trip
double), then each patch kind's run order. Lines starting with # (run ID, DLL and package hashes) are not compared.

A run that leaves a start out (-Starts narrowed, no -ClientRecord) ends with RESULT PARTIAL and exit 3, never with
success, whatever it compared or recorded. A start that failed (its server, its record, its purpose or a difference)
ends the run with RESULT FAIL and exit 1, which wins over PARTIAL.

Provenance: every record, a fresh server start's as much as one taken in with -Existing or -ClientRecord, must name the
SHA-256 of the EarthMap.dll it ran (earthDllSha256; the client record from probe 4 on), and it must be the candidate's
(-EarthMod's EarthMap.dll), else that start fails: a record of another build cannot stand in for the candidate's. The
reference is never the run's own output: -Reference must be a recorded baseline, a SHA256SUMS that verifies and covers
all four starts (an empty or partial folder is refused), and -Out may not be -Reference or the -Record baseline, nor
inside it, nor hold it, judged on the physical folders (junctions and links resolved), not on how the paths are spelled.
Paths are taken literally: a path argument with a wildcard character ([, ], *, ?) is refused. All of these exit 2,
before anything is written.

-Existing <folder>: no server is started; the records already in <folder>\<start>\handler-order.json (an earlier run's
-Out; for the client, -ClientRecord or <folder>\client\handler-order-client.json) are summarized and checked again.
-Reference <folder>: a baseline -Record wrote; compares each start's file with <folder>\patch-order-<start>.txt; any
line other, missing or extra fails (exit 1) and the differences are listed. -Record <name>: writes the files into the
baseline <BaselineRoot>\patch-order-<name> with SHA256SUMS over every file there; a file already there is never
replaced (refused), so the client record may be added to the server starts' baseline later. The reference comes from the
base commit's build, the comparison from the candidate's, both with the same companion mods and game.

It refuses to start a server while another headless server or a ruler run is working (a VintagestoryServer process, or a
PowerShell, dotnet or EarthRuler process whose command line names EarthRuler or Invoke-Ruler), since the PC is shared:
exit 2. -BesideRuler starts anyway and lists what runs beside it (the coordinator's call; both only run slower). It
stops nothing it did not start. Exit 0 only when all four starts are there, each showed its feature, and (with
-Reference) each compared equal; 1 on a difference or a failure; 2 when it could not run; 3 PARTIAL.
tools/Test-PatchOrder.Tests.ps1 checks these rules on records made up from the probe's format (no server).

.EXAMPLE
powershell -File tools\Test-PatchOrder.ps1 -EarthMod bin\Release\mod -Out "C:\VS mods\work\su-0013\patch-order-base" -Record <name>
powershell -File tools\Test-PatchOrder.ps1 -EarthMod <candidate mod> -Out <empty folder> -ClientRecord <bench record> -Reference "C:\VS mods\work\su-0013\baselines\patch-order-su-0013-1-probe4"
#>
param(
    [Parameter(Mandatory)][string]$EarthMod,
    [Parameter(Mandatory)][string]$Out,
    [string]$Reference,
    [string]$Record,
    [string[]]$Starts = @('default', 'ores', 'fauna'),
    [string]$FaunaMod,
    [string]$ClientRecord,
    [string]$GamePath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [string]$EarthData = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [string]$CwZip,
    [string]$HydroZip,
    [string]$Existing,
    [string]$BaselineRoot = 'C:\VS mods\work\su-0013\baselines',
    [switch]$BesideRuler,
    [string]$DeclaredOrders
)
$ErrorActionPreference = 'Stop'
$all = @('default', 'ores', 'fauna', 'client')
$Starts = @($Starts | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($s in $Starts) { if ($s -notin 'default', 'ores', 'fauna') { Write-Host "unknown start '$s' (default, ores, fauna; the client start comes as -ClientRecord)"; exit 2 } }
if ($Reference -and $Record) { Write-Host 'either -Reference or -Record'; exit 2 }
# Paths are taken literally (-LiteralPath and .NET calls throughout): a path argument with a wildcard character is refused
# (Codex's third review: "C:\VS mod[s]" named the same folder in another spelling).
$pathArgs = [ordered]@{ EarthMod = $EarthMod; Out = $Out; Reference = $Reference; FaunaMod = $FaunaMod; ClientRecord = $ClientRecord
    GamePath = $GamePath; EarthData = $EarthData; CwZip = $CwZip; HydroZip = $HydroZip; Existing = $Existing; BaselineRoot = $BaselineRoot; Record = $Record
    DeclaredOrders = $DeclaredOrders }
foreach ($k in $pathArgs.Keys) {
    if ($pathArgs[$k] -and [Management.Automation.WildcardPattern]::ContainsWildcardCharacters($pathArgs[$k])) { Write-Host "refused: -$k '$($pathArgs[$k])' has a wildcard character (paths are taken literally)"; exit 2 }
}
if ($Record -and $Record -match '[\\/:]') { Write-Host "refused: -Record '$Record' is a name, not a path"; exit 2 }

# (Codex's second and third reviews, bypass 1) the reference is never this run's own output. 1. -Reference must be a
# recorded baseline: a SHA256SUMS that verifies and covers all four starts, so an empty or partial folder (a fresh -Out,
# or a link to one) is refused. 2. -Out and -Reference (and -Out and the -Record baseline) may not be the same physical
# folder or one inside the other, judged on each folder's final path (through junctions and symbolic links), not on its
# spelling. Both before anything is written.
if (-not ('PatchOrderPaths' -as [type])) {
    Add-Type -TypeDefinition @'
using System; using System.IO; using System.Runtime.InteropServices; using System.Text; using Microsoft.Win32.SafeHandles;
public static class PatchOrderPaths {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);
    // the final path of an existing folder, every junction and symbolic link on the way resolved (FILE_READ_ATTRIBUTES,
    // FILE_FLAG_BACKUP_SEMANTICS to open a folder)
    public static string Final(string folder) {
        using (var h = CreateFileW(folder, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) {
            if (h.IsInvalid) throw new IOException("cannot open " + folder + " (" + Marshal.GetLastWin32Error() + ")");
            var path = new StringBuilder(32768);
            uint n = GetFinalPathNameByHandleW(h, path, (uint)path.Capacity, 0);
            if (n == 0 || n >= path.Capacity) throw new IOException("no final path for " + folder);
            return path.ToString();
        }
    }
}
'@
}
# the physical form of a folder that may not exist yet: its nearest existing ancestor's final path, then the rest
function Physical([string]$p) {
    $full = [IO.Path]::GetFullPath($p).TrimEnd('\', '/')
    $rest = @()
    while (-not [IO.Directory]::Exists($full)) {
        $parent = [IO.Path]::GetDirectoryName($full)
        if (-not $parent) { break }
        $rest = @([IO.Path]::GetFileName($full)) + $rest
        $full = $parent
    }
    $base = if ([IO.Directory]::Exists($full)) { [PatchOrderPaths]::Final($full) } else { $full }
    return ((@($base.TrimEnd('\')) + $rest) -join '\') + '\'
}
function Overlap([string]$a, [string]$b) {
    $pa = Physical $a; $pb = Physical $b
    $pa.StartsWith($pb, [StringComparison]::OrdinalIgnoreCase) -or $pb.StartsWith($pa, [StringComparison]::OrdinalIgnoreCase)
}
# what is wrong with a reference folder, or nothing: SHA256SUMS lists each start's file once and every listed hash holds
function Test-Reference([string]$dir) {
    $sumsFile = Join-Path $dir 'SHA256SUMS'
    if (-not [IO.File]::Exists($sumsFile)) { return 'it has no SHA256SUMS (only a recorded baseline is a reference)' }
    $listed = @{}
    foreach ($line in [IO.File]::ReadAllLines($sumsFile)) {
        if (-not $line) { continue }
        if ($line -cnotmatch '^([0-9a-f]{64})  (patch-order-[a-z]+\.txt)$' -or $listed.ContainsKey($Matches[2])) { return "SHA256SUMS has a line it should not: $line" }
        $listed[$Matches[2]] = $Matches[1]
    }
    $missing = @($all | Where-Object { -not $listed.ContainsKey("patch-order-$_.txt") })
    if ($missing.Count -gt 0) { return "SHA256SUMS does not cover $($missing -join ', ') (a reference holds all four starts)" }
    foreach ($name in @($listed.Keys)) {
        $f = Join-Path $dir $name
        if (-not [IO.File]::Exists($f)) { return "it lacks $name, which SHA256SUMS lists" }
        if ((Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant() -cne $listed[$name]) { return "$name does not match SHA256SUMS" }
    }
    return $null
}
if ($Reference) {
    if (-not [IO.Directory]::Exists($Reference)) { Write-Host "no reference folder $Reference"; exit 2 }
    $why = Test-Reference $Reference
    if ($why) { Write-Host "refused: -Reference $Reference is not a recorded baseline: $why"; exit 2 }
    if (Overlap $Out $Reference) { Write-Host "refused: -Out $Out and -Reference $Reference are the same folder or one holds the other (a run never compares with its own output)"; exit 2 }
}
if ($Record -and (Overlap $Out (Join-Path $BaselineRoot "patch-order-$Record"))) { Write-Host "refused: -Out $Out and the baseline patch-order-$Record are the same folder or one holds the other"; exit 2 }
if ([IO.File]::Exists($Out)) { Write-Host "refused: $Out is a file"; exit 2 }
if ([IO.Directory]::Exists($Out) -and @(Get-ChildItem -LiteralPath $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty"; exit 2 }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$EarthMod = (Resolve-Path -LiteralPath $EarthMod).Path
if ($Existing) { $Existing = (Resolve-Path -LiteralPath $Existing).Path }

# (Codex's second review, bypass 2) the candidate: the SHA-256 of its EarthMap.dll, which every record taken in must name
function Get-EarthDllSha([string]$mod) {
    if (Test-Path -LiteralPath $mod -PathType Container) {
        $dll = Join-Path $mod 'EarthMap.dll'
        if (-not (Test-Path -LiteralPath $dll)) { return $null }
        return (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [System.IO.Compression.ZipFile]::OpenRead($mod)
    try {
        $e = $z.GetEntry('EarthMap.dll'); if (-not $e) { return $null }
        $s = $e.Open(); try { $sha = [Security.Cryptography.SHA256]::Create(); return ([BitConverter]::ToString($sha.ComputeHash($s)) -replace '-', '').ToLowerInvariant() } finally { $s.Dispose() }
    }
    finally { $z.Dispose() }
}
$candidateDll = Get-EarthDllSha $EarthMod
if (-not $candidateDll) { Write-Host "no EarthMap.dll in $EarthMod"; exit 2 }

# the PC is shared: no server start while another server or a ruler run is working. Only real runs count (the ruler's
# PowerShell or EarthRuler process, a server), not a shell whose command text merely names them. -BesideRuler starts
# anyway (the coordinator's call when a reviewer's ruler rows may run at the same time: it only slows both down).
if ($Starts.Count -gt 0 -and -not $Existing) {
    $busy = @(Get-CimInstance Win32_Process | Where-Object {
            $_.Name -like 'VintagestoryServer*' -or
            ($_.Name -match '^(powershell|pwsh|dotnet|EarthRuler)(\.exe)?$' -and $_.CommandLine -and $_.CommandLine -match 'EarthRuler|Invoke-Ruler') })
    if ($busy.Count -gt 0) {
        Write-Host $(if ($BesideRuler) { 'beside other work on this PC (-BesideRuler; stopped nothing):' } else { 'refused: other work is running on this PC (stopped nothing; -BesideRuler to start anyway):' })
        $busy | ForEach-Object { Write-Host "  pid $($_.ProcessId) $($_.Name) $(([string]$_.CommandLine).Substring(0, [Math]::Min(120, ([string]$_.CommandLine).Length)))" }
        if (-not $BesideRuler) { exit 2 }
    }
}
if (-not $FaunaMod -and 'fauna' -in $Starts -and -not $Existing) {
    $FaunaMod = @(Get-ChildItem -LiteralPath (Join-Path $env:APPDATA 'VintagestoryData\Mods') -Filter 'FotSA-Caninae-*.zip' -ErrorAction SilentlyContinue | Sort-Object Name -Descending)[0].FullName
    if (-not $FaunaMod) { Write-Host 'the fauna start needs a supported animal mod (-FaunaMod); none found'; exit 2 }
}

# what each start is for, as a target (substring of the probe's target name) and owners its patches must include
$purpose = @{
    default = @{ Target = 'WeatherSystemBase.GetRainCloudness('; Owners = @('earth.weather', 'cylinderworld.rain') }
    ores    = @{ Target = 'GenDeposits.reloadWorldGen('; Owners = @('earth.regionalores') }
    fauna   = @{ Target = 'GenCreatures.CanSpawnAtPosition('; Owners = @('earth.regionalfauna') }
    client  = @{ Target = 'ShaderRegistry.LoadShaderProgram('; Owners = @('earth.') }
}
$kinds = @('prefixes', 'postfixes', 'transpilers', 'finalizers')
Import-Module (Join-Path $PSScriptRoot 'HandlerOrderCompare\TreeBridge.psm1') -Force

function Show-Double($v) { ([double]$v).ToString('R', [Globalization.CultureInfo]::InvariantCulture) }

# -DeclaredOrders (SU-0013 B2, target.md 19): lines "type old new" (invariant doubles; # a comment). Each declared system's
# line in each reference start is rewritten to its new double before the comparison, so only those doubles may differ
# and every system keeps its place. A start that does not load a declared system (a client-only one on a server) skips
# it; a declared system no compared start holds, one held twice, or one held at another double, fails. A line "type old
# moved" (B2-Probe) declares a system that left Earth for a test mod: its reference line is dropped, and so is a
# start's line of it at the old double (an Earth before the move, or a run that loads the test mod).
$declared = @()
$declaredSeen = @{}
if ($DeclaredOrders) {
    if ($Record -or -not $Reference) { Write-Host 'refused: -DeclaredOrders needs a -Reference to compare with; a baseline is recorded as it ran'; exit 2 }
    $inv = [Globalization.CultureInfo]::InvariantCulture
    foreach ($raw in Get-Content -LiteralPath $DeclaredOrders -Encoding utf8) {
        $line = $raw.Trim()
        if (-not $line -or $line.StartsWith('#')) { continue }
        $f = @($line -split '\s+')
        $old = 0.0; $new = 0.0
        if ($f.Count -eq 3 -and $f[2] -ceq 'moved' -and [double]::TryParse($f[1], [Globalization.NumberStyles]::Float, $inv, [ref]$old) -and -not [double]::IsNaN($old) -and -not [double]::IsInfinity($old)) {
            if (@($declared | Where-Object { $_.Type -ceq $f[0] }).Count -gt 0) { Write-Host "refused: ${DeclaredOrders}: $($f[0]) is declared twice"; exit 2 }
            $declared += [pscustomobject]@{ Type = $f[0]; Old = $old; New = $null }
            continue
        }
        if ($f.Count -ne 3 -or -not [double]::TryParse($f[1], [Globalization.NumberStyles]::Float, $inv, [ref]$old) -or -not [double]::TryParse($f[2], [Globalization.NumberStyles]::Float, $inv, [ref]$new)) {
            Write-Host "refused: ${DeclaredOrders}: not 'type old new': $raw"; exit 2
        }
        if ([double]::IsNaN($old) -or [double]::IsInfinity($old) -or [double]::IsNaN($new) -or [double]::IsInfinity($new) -or $old -eq $new) {
            Write-Host "refused: ${DeclaredOrders}: the doubles must be finite and differ: $raw"; exit 2
        }
        if (@($declared | Where-Object { $_.Type -ceq $f[0] }).Count -gt 0) { Write-Host "refused: ${DeclaredOrders}: $($f[0]) is declared twice"; exit 2 }
        $declared += [pscustomobject]@{ Type = $f[0]; Old = $old; New = $new }
    }
    Write-Host "declared order changes: $($declared.Count) from $DeclaredOrders"
}
function Apply-Declared([string[]]$lines, [string]$start) {
    $out = [string[]]$lines.Clone()
    $bad = @()
    foreach ($d in $declared) {
        $at = @(for ($i = 0; $i -lt $out.Count; $i++) { if ($out[$i] -match '^system (\S+) (\S+)$' -and $Matches[2] -ceq $d.Type) { $i } })
        if ($at.Count -eq 0) { continue }
        if ($at.Count -ne 1) { $bad += "declared $($d.Type): $($at.Count) such systems in the reference of $start, not one"; continue }
        $null = $out[$at[0]] -match '^system (\S+) '
        if ([BitConverter]::DoubleToInt64Bits([double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture)) -ne [BitConverter]::DoubleToInt64Bits($d.Old)) {
            $bad += "declared $($d.Type): the reference of $start has $($Matches[1]), not $(Show-Double $d.Old)"; continue
        }
        if ($null -eq $d.New) { $out[$at[0]] = $null } else { $out[$at[0]] = "system $(Show-Double $d.New) $($d.Type)" }
        $script:declaredSeen[$d.Type] = $true
    }
    return [pscustomobject]@{ Lines = @($out | Where-Object { $_ }); Bad = $bad }
}

# the canonical text of one record (header lines # are not compared), what it lacks, and whether its start did its job
function Summarize([string]$recordPath, [string]$start) {
    $r = Get-Content -LiteralPath $recordPath -Raw -Encoding utf8 | ConvertFrom-Json
    $lines = New-Object System.Collections.Generic.List[string]
    $errors = New-Object System.Collections.Generic.List[string]
    foreach ($problem in (Get-TreeBridgeProblems $r)) { $errors.Add($problem) }
    # every record, a fresh start's or one taken in (-Existing, -ClientRecord), must have run the candidate's EarthMap.dll
    $dll = [string]$r.earthDllSha256
    if (-not $dll) { $errors.Add("the record names no EarthMap.dll (earthDllSha256; probe 4 or later), so it is not shown to be the candidate's ($candidateDll)") }
    elseif ($dll -ne $candidateDll) { $errors.Add("the record ran EarthMap.dll $dll, not the candidate's $candidateDll") }
    $lines.Add("# start $start, side $($r.side), probe $($r.probe), game $($r.game)")
    $lines.Add("# run $($r.runId), earth dll $($r.earthDllSha256), package $($r.earthPackageSha256), config $($r.earthConfigSha256)")
    # the probe is the measuring tool, not what is measured: its own version is a header line, not compared
    $probeMod = @($r.mods | Where-Object { $_.id -eq 'earthhandlerorderprobe' } | ForEach-Object { $_.version })
    $lines.Add("# probe mod $($probeMod -join ' ')")
    $lines.Add('mods ' + (($r.mods | Where-Object { $_.id -ne 'earthhandlerorderprobe' } | ForEach-Object { "$($_.id)@$($_.version)" }) -join ' '))
    foreach ($m in $r.modSystems) { $lines.Add("system $(Show-Double $m.order) $($m.type)") }
    foreach ($row in $r.harmony) {
        $owners = @($kinds | ForEach-Object { $row.$_ } | Where-Object { $_ } | ForEach-Object { $_.owner })
        if (-not ($owners | Where-Object { $_ -like 'earth*' })) { continue }
        foreach ($kind in $kinds) {
            if (-not $row.$kind) { continue }
            $run = @($row.("${kind}RunOrder"))
            $err = $row.("${kind}RunOrderError")
            if ($err) { $errors.Add("$($row.target) $kind`: the probe could not read Harmony's run order: $err"); continue }
            if (-not $row.("${kind}RunOrder") -or $run.Count -ne @($row.$kind).Count) {
                $errors.Add("$($row.target) $kind`: no run order for its $(@($row.$kind).Count) patches (a record of probe 3 or later is needed; there is no fallback to registration order)")
                continue
            }
            $lines.Add("patch $($row.target) $kind`: " + ($run -join ' > '))
        }
    }
    $p = $purpose[$start]
    $targets = @($r.harmony | Where-Object { $_.target -like "*$($p.Target)*" })
    $have = @($targets | ForEach-Object { $row = $_; $kinds | ForEach-Object { $row.$_ } } | Where-Object { $_ } | ForEach-Object { $_.owner })
    $missing = @($p.Owners | Where-Object { $o = $_; -not ($have | Where-Object { $_ -eq $o -or ($o.EndsWith('.') -and $_.StartsWith($o)) }) })
    return [pscustomobject]@{ Lines = $lines; Errors = $errors; Missing = $missing; Target = $p.Target; Have = $have }
}

$failed = $false
$records = [ordered]@{}
foreach ($start in $Starts) {
    $dir = Join-Path $Out $start
    if ($Existing) {
        $found = Join-Path (Join-Path $Existing $start) 'handler-order.json'
        if (-not (Test-Path -LiteralPath $found)) { Write-Host "FAIL start ${start}: no $found"; $failed = $true; continue }
        $records[$start] = $found; continue
    }
    $startArgs = @{ EarthMod = $EarthMod; Out = $dir; GamePath = $GamePath; EarthData = $EarthData }
    if ($CwZip) { $startArgs.CwZip = $CwZip }
    if ($HydroZip) { $startArgs.HydroZip = $HydroZip }
    if ($start -eq 'ores') { $startArgs.EarthConfig = '{"ExperimentalOreMaps": true}' }
    if ($start -eq 'fauna') { $startArgs.ExtraMods = @($FaunaMod) }
    Write-Host "== start $start"
    $t0 = Get-Date
    # in this process: Start-HeadlessEarth restores the environment it sets, and its exit code is its verdict
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & (Join-Path $root 'tools\Start-HeadlessEarth.ps1') @startArgs 2>&1 | ForEach-Object { Write-Host "   $_" }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    Write-Host ("   {0} after {1:0} s" -f $(if ($code -eq 0) { 'accepted' } else { "FAILED (exit $code)" }), ((Get-Date) - $t0).TotalSeconds)
    if ($code -ne 0) { $failed = $true; continue }
    $records[$start] = Join-Path $dir 'handler-order.json'
}
if (-not $ClientRecord -and $Existing -and (Test-Path -LiteralPath (Join-Path $Existing 'client\handler-order-client.json'))) { $ClientRecord = Join-Path $Existing 'client\handler-order-client.json' }
if ($ClientRecord) {
    if (Test-Path -LiteralPath $ClientRecord -PathType Leaf) { $records['client'] = (Resolve-Path -LiteralPath $ClientRecord).Path }
    else { Write-Host "FAIL start client: no $ClientRecord"; $failed = $true }
}

foreach ($start in @($records.Keys)) {
    $s = Summarize $records[$start] $start
    $file = Join-Path $Out "patch-order-$start.txt"
    [IO.File]::WriteAllText($file, (($s.Lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    foreach ($e in $s.Errors) { Write-Host "FAIL start ${start}: $e" }
    if ($s.Errors.Count -gt 0) { $failed = $true }
    if ($s.Missing.Count -gt 0) {
        Write-Host "FAIL start ${start}: $($s.Target) lacks $($s.Missing -join ', ') (owners there: $(@($s.Have | Sort-Object -Unique) -join ', ')): the start did not turn on what it is for"
        $failed = $true
    }
    elseif ($s.Errors.Count -eq 0) { Write-Host "start ${start}: $($s.Target) has $($purpose[$start].Owners -join ', '); $(@($s.Lines | Where-Object { $_ -like 'patch *' }).Count) patch lines, $(@($s.Lines | Where-Object { $_ -like 'system *' }).Count) systems -> $file" }
}

if ($Reference -and -not $failed) {
    foreach ($start in @($records.Keys)) {
        $ref = Join-Path $Reference "patch-order-$start.txt"
        if (-not (Test-Path -LiteralPath $ref)) { Write-Host "FAIL start ${start}: no reference $ref"; $failed = $true; continue }
        $a = @(Get-Content -LiteralPath $ref -Encoding utf8 | Where-Object { $_ -and -not $_.StartsWith('#') })
        if ($declared.Count -gt 0) {
            $applied = Apply-Declared $a $start
            if ($applied.Bad.Count -gt 0) { $applied.Bad | ForEach-Object { Write-Host "FAIL start ${start}: $_" }; $failed = $true; continue }
            $a = @($applied.Lines)
            Write-Host "start ${start}: declared order changes applied to the reference"
        }
        $b = @(Get-Content -LiteralPath (Join-Path $Out "patch-order-$start.txt") -Encoding utf8 | Where-Object { $_ -and -not $_.StartsWith('#') })
        $a = @($a | ForEach-Object { ConvertTo-TreeBridgeLine $_ })
        $b = @($b | ForEach-Object { ConvertTo-TreeBridgeLine $_ })
        foreach ($d in @($declared | Where-Object { $null -eq $_.New })) { $b = @($b | Where-Object { $_ -cne "system $(Show-Double $d.Old) $($d.Type)" }) }
        $same = $a.Count -eq $b.Count
        if ($same) { for ($i = 0; $i -lt $a.Count; $i++) { if ($a[$i] -cne $b[$i]) { $same = $false; break } } }
        if ($same) { Write-Host "start ${start}: same as the reference ($($a.Count) lines)"; continue }
        $failed = $true
        Write-Host "FAIL start ${start}: differs from the reference"
        $diff = @(Compare-Object $a $b -CaseSensitive)
        $diff | ForEach-Object { Write-Host ("   {0} {1}" -f $(if ($_.SideIndicator -eq '<=') { 'reference:' } else { 'candidate:' }), $_.InputObject) }
        if ($diff.Count -eq 0) { Write-Host '   (the same lines, in another order)' }
    }
}

if ($declared.Count -gt 0 -and $Reference -and -not $failed) {
    $unseen = @($declared | Where-Object { -not $declaredSeen.ContainsKey($_.Type) } | ForEach-Object { $_.Type })
    if ($unseen.Count -gt 0) { Write-Host "FAIL declared order changes for $($unseen -join ', '): in no compared start's reference"; $failed = $true }
    else { Write-Host "declared order changes: all $($declared.Count) applied in at least one start" }
}
if ($Record -and -not $failed) {
    $dest = Join-Path $BaselineRoot "patch-order-$Record"
    $clash = @($records.Keys | Where-Object { Test-Path -LiteralPath (Join-Path $dest "patch-order-$_.txt") })
    if ($clash.Count -gt 0) { Write-Host "refused: $dest already holds $($clash -join ', ') (a baseline file is never replaced)"; exit 1 }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    foreach ($start in @($records.Keys)) { Copy-Item -LiteralPath (Join-Path $Out "patch-order-$start.txt") -Destination $dest }
    $sums = Get-ChildItem -LiteralPath $dest -Filter 'patch-order-*.txt' | Sort-Object Name | ForEach-Object { "{0}  {1}" -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
    [IO.File]::WriteAllText((Join-Path $dest 'SHA256SUMS'), (($sums -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
    Write-Host "recorded $(@($records.Keys) -join ', ') in the baseline $dest"
}

$missingStarts = @($all | Where-Object { -not $records.Contains($_) })
if ($failed) { Write-Host 'RESULT FAIL'; exit 1 }
if ($missingStarts.Count -gt 0) { Write-Host "RESULT PARTIAL: not covered $($missingStarts -join ', ') (all four starts are required)"; exit 3 }
Write-Host 'RESULT PASS'
exit 0
