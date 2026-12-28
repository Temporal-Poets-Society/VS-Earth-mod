<#
.SYNOPSIS
(SU-0013 B1, ruler change R1: Earth docs/architecture/target.md 14.13) Compares a candidate's live handler-order record with
a reference record: every world type's init, map-region, map-chunk and per-pass chunk-column handler lists, whole (vanilla's
and every mod's rows, so position is checked), and the mod systems' start order. Rules: HandlerOrder.psm1.

.DESCRIPTION
The verdict is the exit code; the proof takes it, not a reading of the output.
  0  both records read and complete, the candidate's names -CandidateDll, every line equal after the normalisation of
     compiler-numbered names and V's one exact tree-bridge identity (TreeBridge.psm1; guard names compared verbatim).
  1  any difference, each printed (- reference, + candidate) with world type, list or pass and position.
  2  it could not run: no -CandidateDll, a file missing or unreadable, a record that is not complete (no mod systems, no
     world type, an empty init list or chunk pass: HandlerOrder.psm1's Get-HandlerOrderRecordProblems), or a candidate
     record naming another EarthMap.dll than -CandidateDll.
There is no partial pass.

.EXAMPLE
powershell -File tools\HandlerOrderCompare\Compare-HandlerOrder.ps1 -Reference tests\HandlerOrderProbe\reference\handler-order-earth-2.2.0-game-1.22.7.json -Candidate C:\VS mods\work\su-0013\b1\handler-order.json -CandidateDll <sha256>
#>
param(
    [Parameter(Mandatory)][string]$Reference,
    [Parameter(Mandatory)][string]$Candidate,
    # required (checked here rather than by [Parameter(Mandatory)], which would wait for input in a non-interactive run)
    [string]$CandidateDll
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'HandlerOrder.psm1') -Force
if (-not $CandidateDll) { Write-Host 'cannot run: -CandidateDll (the SHA-256 of the candidate''s EarthMap.dll) is required'; exit 2 }

function Read-Record([string]$path, [string]$what) {
    if (-not [IO.File]::Exists($path)) { Write-Host "cannot run: no $what record $path"; exit 2 }
    try { $r = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch { Write-Host "cannot run: the $what record $path is unreadable: $($_.Exception.Message)"; exit 2 }
    if ($null -eq $r) { Write-Host "cannot run: the $what record $path is empty"; exit 2 }
    $gaps = Get-HandlerOrderRecordProblems $r
    if ($gaps.Count -gt 0) { $gaps | ForEach-Object { Write-Host "cannot run: the $what record $path`: $_" }; exit 2 }
    return $r
}
$ref = Read-Record $Reference 'reference'
$cand = Read-Record $Candidate 'candidate'
if ([string]$cand.earthDllSha256 -ne $CandidateDll.ToLowerInvariant()) {
    Write-Host "cannot run: the candidate record ran EarthMap.dll '$($cand.earthDllSha256)', not $CandidateDll"; exit 2
}
$a = Get-HandlerOrderLines $ref
$b = Get-HandlerOrderLines $cand
$diff = Compare-HandlerOrderLines $a $b
Write-Host "reference $Reference ($($a.Count) lines)"
Write-Host "candidate $Candidate ($($b.Count) lines, earth dll $($cand.earthDllSha256))"
if ($diff.Count -eq 0) { Write-Host 'RESULT same handler order'; exit 0 }
$diff | ForEach-Object { Write-Host $_ }
Write-Host "RESULT DIFFERENT handler order ($($diff.Count) lines)"
exit 1
