<#
.SYNOPSIS
(SU-0013 B1, R2) Checks tools/Test-SameProcessReload.ps1 on planted record sets (made up here in probe 5's session format):
equal sets pass; the lapse table on in the vanilla world, thunder with 3 users, one climate reading's last bit flipped and
session 3 differing from session 1 fail; a missing session 3 and a record of another EarthMap.dll are PARTIAL; a field
only the candidate records (rootId) passes and is reported; an assertion the base fails too is reported as a finding and
compared base to candidate; a missing reference record cannot run. After Codex's G4 review: null-only, error-only and short
climate readings, a missing run order, a run-order error, no Earth patch, a candidate without roots, an empty state block, an
empty worldGen, a record of the wrong session and missing log lines fail in the candidate (exit 1) and cannot run in the
reference (exit 2); an empty record is PARTIAL; -NoRoot passes a candidate without roots. After Fable's: one log line that
differs fails; a one-line log is not measured (exit 1 in the candidate, 2 in both); two runs of different probes cannot run;
a candidate manifest without the probe fails. After R2g: a session the probe marked as paused fails the candidate (exit 1,
also when every record is there) and stops the reference (exit 2). (SU-0013 O2, R-C) The ground, rock and ore adapters' state: a
geology session left in V, A again holding A's layers, the ores' static session not the current one, a stale geology
instance, the deposit depths or the provinces' scale left on in V, and an O2 field the
candidate does not measure, each fail (exit 1); a store count that differs from the base's passes and is reported.
(EA-0316) A again's server identities shifted by one (the client numbered first) pass; A again holding A's geology
adapter fails.
Ground records with zero ore-session or layers identities, or inactive ore sessions, fail; default records with inactive
Earth sessions and zero ore-session identities pass.
Exit 0 when every case gives its expected code, else 1.
#>
$ErrorActionPreference = 'Stop'
$checker = Join-Path $PSScriptRoot 'Test-SameProcessReload.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('reload-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$dll = 'cand0001'

# Fresh per-session models and stores let the planted cases expose stale reload identities and Fine bindings.
function New-Record([string]$side, [int]$n, [string]$dllHash, [bool]$withRoot) {
    $earth = $n -ne 2
    $state = [ordered]@{
        climateLapseActive = $earth; climateLapseRealRain = $false
        thunderUsers = $(if ($earth) { if ($side -eq 'client') { 2 } else { 1 } } else { 0 }); thunderPatched = $earth; thunderOn = $earth
        snowLightPatched = $true; snowLightOn = ($earth -and $side -eq 'server')
        weatherRainPatched = $earth; weatherActive = $(if ($earth) { @('rain cloudness', 'wind') } else { @() }); weatherModel = $earth
        paramsReadyHandlers = $(if ($side -eq 'server') { 5 } else { 4 })
        climate = @(@(@(0, 0), @(64, 0), @(-64, 0), @(0, 64), @(0, -64), @(256, 256), @(-256, 256), @(0, 512)) | ForEach-Object {
                @{ dx = $_[0]; dz = $_[1]; reading = @{ temperature = $(if ($earth) { '41200000' } else { '41a00000' }); rainfall = '3f000000' } } })
    }
    if (-not $earth) { $state.Remove('thunderOn'); $state.Remove('weatherModel') }   # V: no side instance, so the probe has none
    if ($side -eq 'server') { $state.worldGenInstanceIsThisSession = $true; $state.worldGenContextPublished = $earth; $state.weatherSeasonsReportBound = $(if ($earth) { $true } else { $null }); $state.seasonsReport = $(if ($earth) { 'Seasons rules 1 (the monthly layer): the year''s mean 6.1 C at sea level' } else { 'Seasons rules 0 (the season shape from the place''s coldest and warmest month).' }) }
    if ($withRoot) { $state.rootId = 10 * $n + $(if ($side -eq 'server') { 1 } else { 2 }) }
    # (SU-0013 O2, R-C) the ground, rock and ore adapters' state of a sound sequence: each session its own objects, none of
    # Earth's world in V
    if ($side -eq 'server') {
        $state.geologyId = 100 * $n + 1; $state.oresId = 100 * $n + 2; $state.vanillaStrataId = 100 * $n + 3
        $state.geologyInstanceIsThisSession = $true; $state.oresInstanceIsThisSession = $true; $state.vanillaStrataInstanceIsThisSession = $true
        $state.geologySessionId = $(if ($earth) { 100 * $n + 4 } else { 0 }); $state.layersId = $(if ($earth) { 100 * $n + 5 } else { 0 })
        $state.storeTables = 0; $state.storeRebuilt = $(if ($earth) { 3 } else { 0 })
        $state.oresSessionId = $(if ($earth) { 100 * $n + 6 } else { 0 }); $state.oresSessionState = $(if ($earth) { 'current' } else { 'inactive' })
        $state.terrainModelId = $(if ($earth) { 100 * $n + 7 } else { 0 }); $state.columnStoreId = $(if ($earth) { 100 * $n + 8 } else { 0 })
        $state.columnStoreHasFineIsThisModel = $(if ($earth) { $true } else { $null })
        $state.columnStoreHasFineOwnerIsThisModel = $(if ($earth) { $true } else { $null })
        $state.depositDepthActive = $earth
        $state.sealevelHooked = $true; $state.provincesScale = $(if ($earth) { '1.5' } else { '0' })
    }
    $rec = [ordered]@{
        probe = 'tests/HandlerOrderProbe 5'; side = $side; session = $n; earthDllSha256 = $dllHash
        mods = @(@{ id = 'earth'; version = '2.2.0' }, @{ id = 'earthhandlerorderprobe'; version = '0.0.5' })
        modSystems = @(@{ order = 0.05; type = 'EarthMap.EarthMapSystem' }, @{ order = 0.06; type = 'EarthMap.EarthWeather' })
        harmony = @(@{ target = 'WeatherSystemBase.GetRainCloudness()'; prefixes = @(@{ owner = 'earth.weather' }); prefixesRunOrder = @('earth.weather') })
        state = $state
    }
    if ($side -eq 'server') {
        $rec.worldGen = @{ standard = @{ init = @(@{ method = 'EarthMap.EarthWorldGen.InitWorldGen'; assembly = 'EarthMap'; target = 'EarthMap.EarthWorldGen' })
                mapRegion = @(); mapChunk = @(); chunkColumn = @{ Terrain = @(@{ method = 'Vintagestory.ServerMods.GenTerra.OnChunkColumnGen'; assembly = 'VSEssentials'; target = 'x' }) } } }
    }
    return $rec
}
function Write-Set([string]$name, [string]$dllHash, [bool]$withRoot, [scriptblock]$change, [bool]$log = $true, [string[]]$logLines = $null, [string]$probe = 'probe0001', [int]$reports = 2, [string]$weatherNow = 'dry, clouds 10%, 1013 hPa', [string]$fixture = '') {
    $dir = Join-Path $tmp $name
    New-Item -ItemType Directory -Path $dir | Out-Null
    foreach ($n in 1, 2, 3) {
        foreach ($side in 'server', 'client') {
            $r = New-Record $side $n $dllHash $withRoot
            if ($change) { & $change $r $side $n }
            if ($r.Contains('skip')) { continue }
            $file = if ($side -eq 'server') { "handler-order-$n.json" } else { "handler-order-client-$n.json" }
            $json = if ($r.Contains('raw')) { $r.raw } else { $r | ConvertTo-Json -Depth 30 }
            [IO.File]::WriteAllText((Join-Path $dir $file), $json, (New-Object Text.UTF8Encoding $false))
        }
    }
    if ($log) {
        if (-not $logLines) { $logLines = @("client-main.log`tHANDLERORDER session 1 done; leaving to open V", "server-main.log`tEarth weather: model on (12 ms)",
                "client-main.log`tHANDLERORDER session 2 done; leaving to open A") }
        [IO.File]::WriteAllLines((Join-Path $dir 'log-lines.txt'), [string[]]$logLines, (New-Object Text.UTF8Encoding $false))
    }
    if ($probe) { [IO.File]::WriteAllLines((Join-Path $dir 'manifest.txt'), [string[]]@("reload bench run x", "probe zip sha256 $probe"), (New-Object Text.UTF8Encoding $false)) }
    else { [IO.File]::WriteAllLines((Join-Path $dir 'manifest.txt'), [string[]]@("reload bench run x"), (New-Object Text.UTF8Encoding $false)) }
    if ($fixture) { [IO.File]::AppendAllText((Join-Path $dir 'manifest.txt'), "fixture $fixture (A.vcdbs)`r`n", (New-Object Text.UTF8Encoding $false)) }
    # the chat: one /earthweather reply per Earth session, its moment's weather in it (not compared verbatim)
    if ($reports -ge 0) {
        $chatLines = @(1..$reports | ForEach-Object { "Now: $weatherNow."; "Hail: none. The weather makes it 1.2 C warmer than the season and the hour alone."; "Weather rules v8 (this build v8). Wind: Earth's" })
        [IO.File]::WriteAllLines((Join-Path $dir 'chat-lines.txt'), [string[]]$chatLines, (New-Object Text.UTF8Encoding $false))
    }
    return $dir
}
function Run([string]$ref, [string]$cand, [string[]]$extra = @()) {
    $out = & powershell -NoProfile -File $checker -Reference $ref -Candidate $cand -CandidateDll $dll @extra 2>&1
    return @{ Code = $LASTEXITCODE; Out = ($out -join "`n") }
}
$cases = New-Object System.Collections.Generic.List[object]
function Case([string]$name, [int]$expect, $result, [string]$mustSay) {
    $ok = $result.Code -eq $expect -and (-not $mustSay -or $result.Out -like "*$mustSay*")
    $cases.Add($ok)
    Write-Host ("{0} {1}: exit {2} (expected {3}{4})" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $name, $result.Code, $expect, $(if ($mustSay) { ", saying '$mustSay'" } else { '' }))
    if (-not $ok) { Write-Host $result.Out }
}

try {
    $base = Write-Set 'base' 'base0001' $false $null
    Case 'equal sets (the candidate has a root: reported, not compared)' 0 (Run $base (Write-Set 'same' $dll $true $null)) 'candidate-only'
    Case 'the lapse table on in the vanilla world' 1 (Run $base (Write-Set 'lapse' $dll $true { param($r, $side, $n) if ($n -eq 2) { $r.state.climateLapseActive = $true } })) 'climateLapseActive'
    Case 'thunder with 3 users' 1 (Run $base (Write-Set 'thunder' $dll $true { param($r, $side, $n) if ($n -eq 1 -and $side -eq 'client') { $r.state.thunderUsers = 3 } })) 'thunderUsers'
    Case "one climate reading's last bit flipped" 1 (Run $base (Write-Set 'climate' $dll $true { param($r, $side, $n) if ($n -eq 3 -and $side -eq 'server') { $r.state.climate[0].reading.temperature = '41200001' } })) 'climate(0,0)'
    Case 'a patch order that differs' 1 (Run $base (Write-Set 'order' $dll $true { param($r, $side, $n) if ($n -eq 1) { $r.harmony[0].prefixesRunOrder = @('earth.weather', 'other') } })) 'order'
    Case 'roots shared between sessions' 1 (Run $base (Write-Set 'roots' $dll $true { param($r, $side, $n) if ($n -eq 3) { $r.state.rootId = 10 + $(if ($side -eq 'server') { 1 } else { 2 }) } })) 'rootId'
    Case 'session 3 missing' 3 (Run $base (Write-Set 'missing' $dll $true { param($r, $side, $n) if ($n -eq 3 -and $side -eq 'client') { $r['skip'] = $true } })) 'PARTIAL'
    Case 'a record of another EarthMap.dll' 3 (Run $base (Write-Set 'otherdll' 'zzzz' $true $null)) 'PARTIAL'
    # the base keeps its lapse table on in V too: a finding of the base, then compared base to candidate (equal: passes)
    $baseBad = Write-Set 'basebad' 'base0001' $false { param($r, $side, $n) if ($n -eq 2) { $r.state.climateLapseActive = $true } }
    Case 'an assertion the base fails too' 0 (Run $baseBad (Write-Set 'candbad' $dll $true { param($r, $side, $n) if ($n -eq 2) { $r.state.climateLapseActive = $true } })) 'FINDING of the base'
    Case 'no reference record' 2 (Run (Join-Path $tmp 'nothing') (Write-Set 'same2' $dll $true $null))

    # (Codex, G4 of B1) what is not measured never compares equal: the candidate's gaps fail, the reference's cannot run
    $nullClimate = { param($r, $side, $n) foreach ($c in $r.state.climate) { $c.reading = $null } }
    $errorClimate = { param($r, $side, $n) foreach ($c in $r.state.climate) { $c.reading = 'error: NullReferenceException' } }
    Case 'null-only climate in the candidate' 1 (Run $base (Write-Set 'nullclimate' $dll $true $nullClimate)) 'not measured'
    Case 'error-only climate in the candidate' 1 (Run $base (Write-Set 'errclimate' $dll $true $errorClimate)) 'not measured'
    Case 'null-only climate in both builds' 2 (Run (Write-Set 'nullclimate-base' 'base0001' $false $nullClimate) (Write-Set 'nullclimate2' $dll $true $nullClimate)) 'cannot run'
    Case 'one climate reading missing' 1 (Run $base (Write-Set 'sevenclimate' $dll $true { param($r, $side, $n) if ($n -eq 1) { $r.state.climate = @($r.state.climate | Select-Object -First 7) } })) 'not the probe''s eight'
    Case 'a run order missing' 1 (Run $base (Write-Set 'norunorder' $dll $true { param($r, $side, $n) $r.harmony[0].Remove('prefixesRunOrder') })) 'no run order'
    Case 'a run-order error' 1 (Run $base (Write-Set 'runordererror' $dll $true { param($r, $side, $n) $r.harmony[0].Remove('prefixesRunOrder'); $r.harmony[0].prefixesRunOrderError = 'sorter not found' })) 'run order not read'
    Case 'no Earth patch in an Earth session' 1 (Run $base (Write-Set 'noharmony' $dll $true { param($r, $side, $n) $r.harmony = @() })) 'no Harmony row'
    Case 'the candidate without roots' 1 (Run $base (Write-Set 'noroots' $dll $false $null)) 'rootId'
    Case 'a candidate without roots, -NoRoot' 0 (Run $base (Write-Set 'noroots2' $dll $false $null) @('-NoRoot'))
    Case 'an asserted field not measured in both builds' 2 (Run (Write-Set 'nolapse-base' 'base0001' $false { param($r, $side, $n) $r.state.Remove('climateLapseActive') }) (Write-Set 'nolapse' $dll $true { param($r, $side, $n) $r.state.Remove('climateLapseActive') })) 'climateLapseActive'
    Case 'an empty state block' 1 (Run $base (Write-Set 'emptystate' $dll $true { param($r, $side, $n) if ($n -eq 2) { $r.state = @{} } })) 'no state block'
    Case 'an empty record' 3 (Run $base (Write-Set 'emptyrecord' $dll $true { param($r, $side, $n) if ($n -eq 3 -and $side -eq 'server') { $r['raw'] = '{}' } })) 'PARTIAL'
    Case 'an empty worldGen' 1 (Run $base (Write-Set 'emptyworldgen' $dll $true { param($r, $side, $n) if ($side -eq 'server') { $r.worldGen = @{} } })) 'worldGen'
    Case 'a record of the wrong session' 1 (Run $base (Write-Set 'wrongsession' $dll $true { param($r, $side, $n) if ($n -eq 3) { $r.session = 1 } })) 'not 3'
    Case "the candidate's log lines missing" 1 (Run $base (Write-Set 'nolog' $dll $true $null $false)) 'log-lines.txt'
    Case "the reference's log lines missing" 2 (Run (Write-Set 'nolog-base' 'base0001' $false $null $false) (Write-Set 'withlog' $dll $true $null)) 'log-lines.txt'
    # (Fable, G4 of B1, must 2) one log line that differs ('on' against 'off') fails; a one-line log is not a measured log
    $off = @("client-main.log`tHANDLERORDER session 1 done; leaving to open V", "server-main.log`tEarth weather: model off (12 ms)", "client-main.log`tHANDLERORDER session 2 done; leaving to open A")
    Case "one log line differs ('on' against 'off')" 1 (Run $base (Write-Set 'logoff' $dll $true $null $true $off)) 'log line'
    Case 'a one-line log in the candidate' 1 (Run $base (Write-Set 'logone' $dll $true $null $true @("server-main.log`tEarth weather: model on (12 ms)"))) 'log-lines.txt'
    Case 'a one-line log in both builds' 2 (Run (Write-Set 'logone-base' 'base0001' $false $null $true @("server-main.log`tEarth weather: model on")) (Write-Set 'logone2' $dll $true $null $true @("server-main.log`tEarth weather: model off"))) 'log-lines.txt'
    # (Fable, 14) both runs from one probe
    Case 'the two runs used different probes' 2 (Run $base (Write-Set 'otherprobe' $dll $true $null $true $null 'probe0002')) 'different probes'
    Case "the candidate's manifest names no probe" 1 (Run $base (Write-Set 'noprobe' $dll $true $null $true $null '')) 'no probe hash'
    # (R2d, Codex's second G4 review) like with like across the sequence; the probe's eight places; the chat by count
    $grow = { param($r, $side, $n) if ($n -ge 2) { $r.harmony = @($r.harmony) + @(@{ target = 'BlockLayerConfig.Grass()'; postfixes = @(@{ owner = 'earth.seasontint' }); postfixesRunOrder = @('earth.seasontint') }) } }
    Case 'patches that grow from A to A again the same way in both builds' 0 (Run (Write-Set 'grow-base' 'base0001' $false $grow) (Write-Set 'grow' $dll $true $grow)) "the base's A again"
    Case 'patches that grow from A to A again in the candidate only' 1 (Run $base (Write-Set 'growcand' $dll $true $grow)) 'A again differs from A'
    Case 'eight copies of one climate place' 1 (Run $base (Write-Set 'dupclimate' $dll $true { param($r, $side, $n) foreach ($c in $r.state.climate) { $c.dx = 0; $c.dz = 0 } })) 'climate offsets'
    Case 'the seasons line not measured in an Earth session' 1 (Run $base (Write-Set 'noseasons' $dll $true { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 3) { $r.state.seasonsReport = 'error: TargetInvocationException' } })) 'seasonsReport'
    Case 'a seasons line that differs' 1 (Run $base (Write-Set 'otherseasons' $dll $true { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 1) { $r.state.seasonsReport = 'Seasons rules 1 (the monthly layer): the year''s mean 6.2 C at sea level' } })) 'seasonsReport'
    Case 'the chat replies at their own moment: other weather, other hail (not compared verbatim)' 0 (Run $base (Write-Set 'chatmoment' $dll $true $null $true $null 'probe0001' 2 'heavy rain with thunder, clouds 95%, 998 hPa')) ''
    # (R2e) the seasons line through the weather's own path, bound to the session's EarthMapSystem in both builds
    Case 'the weather''s seasons path not bound in the candidate' 1 (Run $base (Write-Set 'unbound' $dll $true { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 3) { $r.state.weatherSeasonsReportBound = $false } })) 'weatherSeasonsReportBound'
    Case 'the weather''s seasons path not bound in either build' 2 (Run (Write-Set 'unbound-base' 'base0001' $false { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 1) { $r.state.weatherSeasonsReportBound = $false } }) (Write-Set 'unbound2' $dll $true { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 1) { $r.state.weatherSeasonsReportBound = $false } })) 'weatherSeasonsReportBound'
    Case 'the weather''s seasons path not measured in the candidate' 1 (Run $base (Write-Set 'unbound3' $dll $true { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 1) { $r.state.Remove('weatherSeasonsReportBound') } })) 'weatherSeasonsReportBound'
    Case 'one /earthweather report fewer in the candidate' 1 (Run $base (Write-Set 'chatfewer' $dll $true $null $true $null 'probe0001' 1)) 'earthweather report'
    Case "the reference's chat missing" 2 (Run (Write-Set 'nochat-base' 'base0001' $false $null $true $null 'probe0001' -1) (Write-Set 'chat2' $dll $true $null)) 'chat-lines.txt'
    Case "a reference manifest without the probe line" 2 (Run (Write-Set 'noprobe-base' 'base0001' $false $null $true $null '') (Write-Set 'probe3' $dll $true $null)) 'no probe hash'
    # (R2g) a session the probe marked as paused fails the run whatever else is there; the probe heals nothing
    # (SU-0013 O2, R-C) the ground, rock and ore adapters: planted failures of the new assertions and measures
    $o2 = { param($field, $value, $session) { param($r, $side, $n) if ($side -eq 'server' -and $n -eq $session) { $r.state[$field] = $value } }.GetNewClosure() }
    Case 'a geology session left in the vanilla world' 1 (Run $base (Write-Set 'o2geo' $dll $true (& $o2 'geologySessionId' 104 2))) 'geologySessionId'
    Case "A again holds A's ore layers" 1 (Run $base (Write-Set 'o2layers' $dll $true (& $o2 'layersId' 105 3))) 'layersId'
    # (EA-0316) identity numbers come from one counter the client's root shares: the client taking a number first in A again
    # shifts the server's numbers by one and must pass; A again keeping A's geology adapter must fail
    $shift = { param($r, $side, $n) if ($side -eq 'server' -and $n -eq 3) { foreach ($f in 'geologyId', 'oresId', 'vanillaStrataId', 'geologySessionId', 'layersId', 'oresSessionId', 'terrainModelId', 'columnStoreId') { if ($r.state[$f]) { $r.state[$f] = $r.state[$f] + 1 } } } }
    Case 'the client numbered first in A again: the server identities shift by one' 0 (Run $base (Write-Set 'idshift' $dll $true $shift)) 'RESULT same'
    Case "A again holds A's geology adapter" 1 (Run $base (Write-Set 'o2geokept' $dll $true (& $o2 'geologyId' 101 3))) 'geologyId'
    Case "the ores' static session not the instance's current" 1 (Run $base (Write-Set 'o2ores' $dll $true (& $o2 'oresSessionState' 'stale' 1))) 'oresSessionState'
    Case "a stale geology instance in A again" 1 (Run $base (Write-Set 'o2inst' $dll $true (& $o2 'geologyInstanceIsThisSession' $false 3))) 'geologyInstanceIsThisSession'
    Case 'the deposit depths still on in the vanilla world' 1 (Run $base (Write-Set 'o2depth' $dll $true (& $o2 'depositDepthActive' $true 2))) 'depositDepthActive'
    Case "vanilla's provinces still scaled in the vanilla world" 1 (Run $base (Write-Set 'o2prov' $dll $true (& $o2 'provincesScale' '1.5' 2))) 'provincesScale'
    Case "the store's rebuilt count differs from the base's: reported, not compared" 0 (Run $base (Write-Set 'o2store' $dll $true (& $o2 'storeRebuilt' 4 3))) 'reported (schedule-dependent, not compared): session 3 server storeTables *storeRebuilt'
    Case "an O2 field not measured in the candidate" 1 (Run $base (Write-Set 'o2gap' $dll $true { param($r, $side, $n) if ($side -eq 'server') { $r.state.Remove('storeTables') } })) 'not measured'
    # K2: the same-process sequence must own fresh stores and consult its current model's Fine state.
    Case 'fresh terrain models and column stores across A, V, A' 0 (Run $base (Write-Set 'k2fresh' $dll $true $null)) 'RESULT same'
    Case "A again holds A's column store" 1 (Run $base (Write-Set 'k2kept' $dll $true (& $o2 'columnStoreId' 108 3))) "A again holds A's object (columnStoreId"
    Case 'a column store in V' 1 (Run $base (Write-Set 'k2vanilla' $dll $true (& $o2 'columnStoreId' 208 2))) 'a column store in the vanilla world'
    Case 'a stale column store Fine binding in A' 1 (Run $base (Write-Set 'k2fine' $dll $true (& $o2 'columnStoreHasFineIsThisModel' $false 1))) 'columnStoreHasFineIsThisModel'
    Case "A again's hasFine closure holds A's model despite equal Fine answers" 1 (Run $base (Write-Set 'k2fineowner' $dll $true (& $o2 'columnStoreHasFineOwnerIsThisModel' $false 3))) 'columnStoreHasFineOwnerIsThisModel'
    Case "A again holds A's terrain model" 1 (Run $base (Write-Set 'k2modelkept' $dll $true (& $o2 'terrainModelId' 107 3))) "A again holds A's object (terrainModelId"
    Case 'an Earth terrain model in V' 1 (Run $base (Write-Set 'k2modelvanilla' $dll $true (& $o2 'terrainModelId' 207 2))) 'an Earth terrain model in the vanilla world'
    Case 'no column store in A' 1 (Run $base (Write-Set 'k2nostore' $dll $true (& $o2 'columnStoreId' 0 1))) 'the Earth world has no columnStoreId'
    Case 'no terrain model in A again' 1 (Run $base (Write-Set 'k2nomodel' $dll $true (& $o2 'terrainModelId' 0 3))) 'the Earth world has no terrainModelId'
    $preColumns = { param($r, $side, $n) foreach ($f in 'terrainModelId', 'columnStoreId', 'columnStoreHasFineIsThisModel', 'columnStoreHasFineOwnerIsThisModel') { $r.state.Remove($f) } }
    $oldColumnsBase = Write-Set 'k2old-base' 'base0001' $false $preColumns
    Case 'an older base without column fields compares with current records' 0 (Run $oldColumnsBase (Write-Set 'k2current' $dll $true $null)) 'candidate-only: session 1 server columnStoreId'
    Case 'an older base still rejects a reused candidate column store' 1 (Run $oldColumnsBase (Write-Set 'k2old-kept' $dll $true (& $o2 'columnStoreId' 108 3))) "A again holds A's object (columnStoreId"
    Case 'an older base still requires the candidate store measurement in V' 1 (Run $oldColumnsBase (Write-Set 'k2old-null' $dll $true (& $o2 'columnStoreId' $null 2))) 'a column store in the vanilla world'
    $noFine = { param($r, $side, $n) if ($side -eq 'server') { $r.state.columnStoreHasFineIsThisModel = $null; $r.state.columnStoreHasFineOwnerIsThisModel = $null } }
    $noFineBase = Write-Set 'k2nofine-base' 'base0001' $false $noFine
    Case 'a build before hasFine still passes' 0 (Run $noFineBase (Write-Set 'k2nofine' $dll $true $noFine)) 'RESULT same'
    Case 'a build without hasFine records a null closure owner' 0 (Run $noFineBase (Write-Set 'k2noowner' $dll $true $noFine)) 'RESULT same'
    Case 'a base before hasFine compares with live candidate bindings' 0 (Run $noFineBase (Write-Set 'k2livefine' $dll $true $null)) 'candidate-only: session 1 server columnStoreHasFineIsThisModel'
    # (SU-0013 O2, L1 revision 3.1) the ground fixture requires live sessions; default permits inactive ones explicitly
    $ground = Write-Set 'ground-base' 'base0001' $false $null -fixture 'ground'
    Case 'ground: no ore session in A' 1 (Run $ground (Write-Set 'ground-noores' $dll $true (& $o2 'oresSessionId' 0 1) -fixture 'ground')) 'oresSessionId'
    Case 'ground: no layers in A again' 1 (Run $ground (Write-Set 'ground-nolayers' $dll $true (& $o2 'layersId' 0 3) -fixture 'ground')) 'layersId'
    $inactive = { param($r, $side, $n) if ($side -eq 'server' -and $n -ne 2) { $r.state.oresSessionState = 'inactive'; $r.state.oresSessionId = 0 } }
    Case 'ground: inactive ore sessions' 1 (Run $ground (Write-Set 'ground-inactive' $dll $true $inactive -fixture 'ground')) 'oresSessionState'
    Case 'default: inactive Earth sessions without ore sessions' 0 (Run (Write-Set 'inactive-base' 'base0001' $false $inactive -fixture 'default') (Write-Set 'inactive' $dll $true $inactive -fixture 'default'))
    # Old probe records keep the boolean and identity rules, including two null sessions comparing current.
    $legacy = { param($r, $side, $n) if ($side -eq 'server') { $r.state.oresSessionIsCurrent = $r.state.oresSessionState -ne 'stale'; $r.state.Remove('oresSessionState') } }
    Case 'an older base probe still compares with the current probe' 0 (Run (Write-Set 'legacy-base' 'base0001' $false $legacy) (Write-Set 'legacy-current' $dll $true $null)) 'old rule'
    $legacyInactive = { param($r, $side, $n) if ($side -eq 'server') { $r.state.oresSessionId = 0; $r.state.oresSessionIsCurrent = $true; $r.state.Remove('oresSessionState') } }
    Case 'an older ground record keeps its zero-identity rule' 0 (Run (Write-Set 'legacy-ground-base' 'base0001' $false $legacyInactive -fixture 'ground') (Write-Set 'legacy-ground' $dll $true $legacyInactive -fixture 'ground')) 'old rule'
    Case 'an older base with no ore session compares with inactive sessions' 0 (Run (Write-Set 'legacy-inactive-base' 'base0001' $false $legacyInactive) (Write-Set 'legacy-inactive' $dll $true $inactive)) 'old rule'
    $legacyStale = { param($r, $side, $n) if ($side -eq 'server') { $r.state.oresSessionIsCurrent = $n -ne 1; $r.state.Remove('oresSessionState') } }
    Case 'an older probe still rejects a non-current ore session' 1 (Run $base (Write-Set 'legacy-stale' $dll $true $legacyStale)) 'oresSessionIsCurrent'
    Case 'a non-current ore session shared with an older base is a finding' 0 (Run (Write-Set 'legacy-stale-base' 'base0001' $false $legacyStale) (Write-Set 'legacy-stale-current' $dll $true (& $o2 'oresSessionState' 'stale' 1))) 'FINDING of the base'
    $pc = Write-Set 'pausedcand' $dll $true { param($r, $side, $n) if ($n -eq 3 -and $side -eq 'client') { $r['skip'] = $true } }
    Set-Content -LiteralPath (Join-Path $pc 'handler-order-client-3.json.paused') -Value 'session 3: the game was paused for 3 s before the record; dialogs open: Vintagestory.GameContent.GuiDialogCreateCharacter'
    Case 'a session paused in the candidate (its record missing): FAIL, not PARTIAL' 1 (Run $base $pc) 'paused'
    $pc2 = Write-Set 'pausedcand2' $dll $true $null
    Set-Content -LiteralPath (Join-Path $pc2 'handler-order-client-2.json.paused') -Value 'session 2: the game was paused for 4 s before the record; dialogs open: none'
    Case 'a pause marked in the candidate though every record is there' 1 (Run $base $pc2) 'paused'
    $pr = Write-Set 'pausedref' 'base0001' $false $null
    Set-Content -LiteralPath (Join-Path $pr 'handler-order-client-1.json.paused') -Value 'session 1: the game was paused for 3 s before the record; dialogs open: none'
    Case 'a session paused in the reference' 2 (Run $pr (Write-Set 'afterpausedref' $dll $true $null)) 'reference paused'
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

$bad = @($cases | Where-Object { -not $_ })
Write-Host "$($cases.Count - $bad.Count) of $($cases.Count) cases as expected"
if ($bad.Count -gt 0) { exit 1 }
exit 0
