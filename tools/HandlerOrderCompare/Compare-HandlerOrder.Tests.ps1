<#
.SYNOPSIS
(SU-0013 B1, R1) Checks Compare-HandlerOrder.ps1 on records planted from the recorded reference
(tests/HandlerOrderProbe/reference): the same record passes, a renumbered closure passes, and a swapped pair, a renamed
method, a missing vanilla row, a guard name alone that differs, a record of another EarthMap.dll, a missing file, an empty
worldGen, a world type with empty lists, every chunk pass emptied and a run without -CandidateDll each fail with their exit
code.
Exit 0 when every case gives its expected code, else 1.
#>
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path -Parent (Split-Path -Parent $here)
$refPath = Join-Path $repo 'tests\HandlerOrderProbe\reference\handler-order-earth-2.2.0-game-1.22.7.json'
$compare = Join-Path $here 'Compare-HandlerOrder.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('handler-order-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$dll = 'abc123'

function Load { [IO.File]::ReadAllText($refPath, [Text.Encoding]::UTF8) | ConvertFrom-Json }
function Save($record, [string]$name) {
    $record | Add-Member -NotePropertyName earthDllSha256 -NotePropertyValue $dll -Force
    $p = Join-Path $tmp "$name.json"
    [IO.File]::WriteAllText($p, ($record | ConvertTo-Json -Depth 40), (New-Object Text.UTF8Encoding $false))
    return $p
}
function Run([string]$candidate, [string]$expectDll = $dll) {
    $out = & powershell -NoProfile -File $compare -Reference $refPath -Candidate $candidate -CandidateDll $expectDll 2>&1
    return @{ Code = $LASTEXITCODE; Out = ($out -join "`n") }
}

$cases = New-Object System.Collections.Generic.List[object]
function Case([string]$name, [int]$expect, $result) {
    $ok = $result.Code -eq $expect
    $cases.Add([pscustomobject]@{ Name = $name; Expect = $expect; Got = $result.Code; Ok = $ok })
    Write-Host ("{0} {1}: exit {2} (expected {3})" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $name, $result.Code, $expect)
    if (-not $ok) { Write-Host $result.Out }
}

try {
    Case 'the same record' 0 (Run (Save (Load) 'same'))
    foreach ($fault in 'bridge', 'owner', 'target', 'priority', 'slot', 'unrelated') {
        $r = Load
        $tree = @($r.harmony | Where-Object { $_.target -ceq 'Vintagestory.ServerMods.WgenTreeSupplier.LoadTrees()' })[0]
        $tree.postfixes[0].method = 'EarthMap.PatchVanilla.LoadedTreesPostfix'
        switch ($fault) {
            owner { $tree.postfixes[0].owner = 'earth.other' }
            target { $tree.target = 'Vintagestory.ServerMods.WgenTreeSupplier.Other()' }
            priority { $tree.postfixes[0].priority = 399 }
            slot { $tree.postfixes[0].index = 1 }
            unrelated { $tree.postfixes[0].method = 'EarthMap.PatchVanilla.FruitTreePrefix' }
        }
        $expected = if ($fault -eq 'bridge') { 0 } elseif ($fault -eq 'unrelated') { 1 } else { 2 }
        Case "tree $fault" $expected (Run (Save $r "tree-$fault"))
    }

    $r = Load
    $t = @($r.worldGen.standard.chunkColumn.Terrain)
    $t[5], $t[6] = $t[6], $t[5]
    $r.worldGen.standard.chunkColumn.Terrain = $t
    Case 'a swapped pair (Terrain 5 and 6)' 1 (Run (Save $r 'swapped'))

    $r = Load
    $r.worldGen.standard.chunkColumn.Terrain[7].wraps[0].method = 'EarthMap.EarthWorldGen.KnownHotSpringsRenamed'
    Case 'a renamed method' 1 (Run (Save $r 'renamed'))

    $r = Load
    $v = @($r.worldGen.standard.chunkColumn.Vegetation)
    $r.worldGen.standard.chunkColumn.Vegetation = @($v | Where-Object { $_.method -notlike '*GenRivulets*' })
    Case 'a missing vanilla row (GenRivulets)' 1 (Run (Save $r 'missing'))

    $r = Load
    $json = $r | ConvertTo-Json -Depth 40
    $json = $json -replace 'DisplayClass98_0', 'DisplayClass101_0' -replace '<Guarded>b__0', '<Guarded>b__3'
    $r = $json | ConvertFrom-Json
    Case 'a renumbered closure' 0 (Run (Save $r 'renumbered'))

    Case 'a record of another EarthMap.dll' 2 (Run (Save (Load) 'otherdll') 'def456')
    Case 'a missing candidate file' 2 (Run (Join-Path $tmp 'none.json'))

    # (Codex, G4 of B1) a guard name that differs fails; a record that is empty or unpopulated, or no -CandidateDll, cannot run
    $r = Load
    $labelled = @($r.worldGen.standard.chunkColumn.PSObject.Properties | ForEach-Object { @($_.Value) } | Where-Object { $_.label })
    if ($labelled.Count -eq 0) { throw 'the reference has no labelled handler to plant a change on' }
    $labelled[0].label = $labelled[0].label + ' renamed'
    Case 'only a guard name differs' 1 (Run (Save $r 'label'))

    $r = Load
    $r.worldGen = [pscustomobject]@{}
    Case 'an empty worldGen' 2 (Run (Save $r 'emptyworldgen'))

    $r = Load
    $r.worldGen.standard.init = @()
    $r.worldGen.standard.chunkColumn = [pscustomobject]@{}
    Case 'a world type with empty lists' 2 (Run (Save $r 'emptylists'))

    $r = Load
    foreach ($pass in @($r.worldGen.standard.chunkColumn.PSObject.Properties.Name)) { $r.worldGen.standard.chunkColumn.$pass = @() }
    Case 'every chunk pass emptied' 2 (Run (Save $r 'emptypasses'))

    $p = Save (Load) 'nodll'
    $out = & powershell -NoProfile -File $compare -Reference $refPath -Candidate $p 2>&1
    Case 'no -CandidateDll' 2 @{ Code = $LASTEXITCODE; Out = ($out -join "`n") }
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

$bad = @($cases | Where-Object { -not $_.Ok })
Write-Host "$($cases.Count - $bad.Count) of $($cases.Count) cases as expected"
if ($bad.Count -gt 0) { exit 1 }
exit 0
