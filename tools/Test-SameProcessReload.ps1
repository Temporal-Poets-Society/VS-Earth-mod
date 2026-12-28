<#
.SYNOPSIS
(SU-0013 B1, ruler change R2: Earth docs/architecture/target.md 14.13) Checks the records of the bench's same-process reload
sequence: one client process opens Earth world A, then a vanilla world V, then A again (tests/HandlerOrderProbe in session
mode, HANDLER_ORDER_SESSIONS=1 and HANDLER_ORDER_RELOAD; tools/Start-ReloadBench.ps1). The candidate's six records
(server and client of sessions 1, 2, 3) are compared with a reference's six, taken the same way from the base build.

.DESCRIPTION
The verdict is the exit code; the proof takes it, not a reading of the output.
  3  PARTIAL: one of the candidate's six records is missing, or one names another EarthMap.dll than -CandidateDll. Never a pass.
  2  it cannot run: a reference record missing or unreadable, or one that does not measure what is compared (below), or the
     reference's log-lines.txt missing or without the probe's session lines, or its chat-lines.txt missing or with fewer than
     two /earthweather reports, or the two runs' manifests (manifest.txt) naming different probe zips (run both from one
     tree) or the reference's naming none.
  (R2g) A session the probe marked as paused before its record (handler-order-client-<n>.json.paused) fails the run
  whatever else is there: in the reference exit 2, in the candidate exit 1. The probe closes and unpauses nothing.
  1  FAIL, on any of:
     - a candidate record that does not measure what is compared (below), the candidate's log-lines.txt missing or
       without the probe's session lines, its chat-lines.txt missing, or its manifest naming no probe;
     - a session's mod systems, Earth's Harmony patches in run order, or (server) its world-generation handler lists differ
       from the reference's same session and side (HandlerOrderCompare's rules);
     - a state field both builds record differs (the climate readings bit for bit);
     - the candidate's session 3 differs from its session 1 in anything but object identities (rootId) that the reference's
       session 3 does not differ from its session 1 in the same way (R2d, Codex's second G4 review: a process-wide patch a
       session leaves behind shows in both builds, so what changes from A to A again is compared, build against build; a
       change the reference shows too is reported as the base's);
     - the chat replies (chat-lines.txt: /earthweather's report, which describes the moment the command ran) not given in
       the same sessions: compared by count, not verbatim;
     - an assertion fails (below).
  0  none of these.
Assertions, on each build's records:
  V (session 2), both sides: the climate lapse table off and no real-rain scale; Earth's thunder with no users and not
    patched; snow light off (its patch may stay: it is process-wide by design); no Earth weather model.
  A (sessions 1 and 3), both sides: the lapse table on (the test world has climate rules 2 or more); Earth's rain patch in;
    in the client record, thunder's users equal the sides whose thunder is on (the server's from its record). Server: the
    world generation's instance is the session's own and its context is published.
  K2, server side: V has no terrain model or column store; A has both, fresh in A again, with the store's live Fine answer
    matching this model when the build has hasFine. Older base records without these fields are reported, not compared.
  (SU-0013 O2, R-C) The ground, rock and ore adapters, server side:
    - in V: no geology session, no ore layers and no ore session; the deposit depths off; vanilla's provinces unscaled;
    - in A: the geology, ores and vanilla strata adapters' static instances this session's; the ground fixture's ore session current and its geology session, layers and ore session nonzero;
      the default fixture's ore session current or inactive, with zero identities allowed only when inactive;
    - A again: none of A's objects (each nonzero identity of the adapters, the session, the layers and the ore session
      differs). Older records with only oresSessionIsCurrent use the old rule.
  The store's tables and rebuilt count are reported, not compared, because they depend on the schedule.
  (EA-0316) The identity numbers (geologyId, oresId, vanillaStrataId, geologySessionId, layersId, oresSessionId) come from
  one process-wide counter the client's root shares, so which side takes the next number depends on timing. Each is
  compared as where the build first saw that number (session, side, field), in both comparisons; never by value.
  The process-wide patches (sea-level deposits) and the provinces' scale are compared build against build.
  Candidate (SU-0013 B1; -NoRoot for a candidate without a root): every record of every session names a root it has not
  seen in another session (rootId), and none lacks it.
What a record must measure before anything is compared (Codex, G4 of B1): its side and session; the EarthMap.dll; Earth among
its mods and at least one mod system; a state block with every asserted field present (not null): the lapse table and its
real-rain scale, thunder's users and patch, snow light's patch and switch, the rain patch, the weather's Active list, the
params-ready handler count, and in the Earth sessions thunder's switch and the weather model, on the server the world
generation's instance and context, and in the Earth sessions on the server the seasons line taken through the weather's
own path at the spawn, sea level, day 100.5 (seasonsReport, starting "Seasons rules", compared in full but for its live
temperature clause, which the probe cuts) with that path reaching the session's EarthMapSystem (weatherSeasonsReportBound
true, in both builds); the eight climate readings at exactly the eight offsets the probe uses ((0,0),
(64,0), (-64,0), (0,64), (0,-64), (256,256), (-256,256), (0,512), in that order, none twice), each a temperature and rainfall
(8 hex digits), none null and none an error; for every Harmony row with an Earth owner, each kind's run order (non-empty) and no run-order error, and in
the Earth sessions at least one such row; on the server, world-generation lists that are populated (HandlerOrder.psm1).
An assertion the reference fails too, on values both builds measured, is reported as a finding of the base (file it as an
EA item) and that field is then compared base to candidate instead; it is never dropped. A field only the candidate records
is reported, not compared.

.EXAMPLE
powershell -File tools\Test-SameProcessReload.ps1 -Reference "C:\VS mods\work\su-0013\baselines\reload-base" -Candidate "C:\VS mods\work\su-0013\b1\reload-tip" -CandidateDll <sha256>
#>
param(
    [Parameter(Mandatory)][string]$Reference,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$CandidateDll,
    [switch]$NoRoot
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'HandlerOrderCompare\HandlerOrder.psm1') -Force
$CandidateDll = $CandidateDll.ToLowerInvariant()
$sessions = 1, 2, 3
$names = @{ 1 = 'A'; 2 = 'V'; 3 = 'A again' }
$kinds = @('prefixes', 'postfixes', 'transpilers', 'finalizers')

function Read-Record([string]$dir, [string]$side, [int]$n) {
    $file = if ($side -eq 'server') { "handler-order-$n.json" } else { "handler-order-client-$n.json" }
    $path = Join-Path $dir $file
    if (-not [IO.File]::Exists($path)) { return $null }
    try { $r = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch { return [pscustomobject]@{ unreadable = $_.Exception.Message } }
    if ($null -eq $r) { return [pscustomobject]@{ unreadable = 'empty file' } }
    return $r
}

# Start-ReloadBench.ps1 writes "fixture default|ground (...)"; runs made before that line use the default fixture.
function Read-Fixture([string]$dir) {
    $path = Join-Path $dir 'manifest.txt'
    if (Test-Path -LiteralPath $path) {
        $hit = Select-String -LiteralPath $path -Pattern '^fixture (default|ground)(\s|$)' | Select-Object -First 1
        if ($null -ne $hit) { return $hit.Matches[0].Groups[1].Value }
    }
    return 'default'
}

function Test-LegacyOresState($s) {
    return ($null -eq $s.PSObject.Properties['oresSessionState']) -and ($null -ne $s.PSObject.Properties['oresSessionIsCurrent'])
}

# What a record must measure before it is compared (see the help above): a list of what it lacks, empty when complete.
function Get-RecordProblems($r, [string]$side, [int]$n, [bool]$candidate) {
    $p = New-Object System.Collections.Generic.List[string]
    if ($r.unreadable) { $p.Add("unreadable: $($r.unreadable)"); return , $p }
    $earthWorld = $n -ne 2
    if ($r.side -ne $side) { $p.Add("side '$($r.side)', not $side") }
    if ([string]$r.session -ne [string]$n) { $p.Add("session '$($r.session)', not $n") }
    if (-not $r.earthDllSha256) { $p.Add('no earthDllSha256') }
    if (-not ($r.mods | Where-Object { $_.id -eq 'earth' })) { $p.Add('Earth is not among its mods') }
    if (-not ($r.modSystems | Where-Object { $_.type -and $_.type -notlike 'EarthHandlerOrderProbe.*' })) { $p.Add('no mod systems') }
    $s = $r.state
    if ($null -eq $s -or -not ($s -is [pscustomobject]) -or @($s.PSObject.Properties).Count -eq 0) { $p.Add('no state block (a record of probe 5 in session mode)'); return , $p }
    $need = @('climateLapseActive', 'climateLapseRealRain', 'thunderUsers', 'thunderPatched', 'snowLightPatched', 'snowLightOn', 'weatherRainPatched', 'weatherActive', 'paramsReadyHandlers')
    if ($earthWorld) { $need += 'thunderOn', 'weatherModel' }
    if ($side -eq 'server') { $need += 'worldGenInstanceIsThisSession', 'worldGenContextPublished' }
    # (SU-0013 O2, R-C) the ground, rock and ore adapters' state (the probe's O2State), in every session of the server
    if ($side -eq 'server') {
        $need += 'geologyId', 'geologyInstanceIsThisSession', 'oresId', 'oresInstanceIsThisSession', 'vanillaStrataId',
            'vanillaStrataInstanceIsThisSession', 'geologySessionId', 'layersId', 'storeTables', 'storeRebuilt', 'oresSessionId',
            'oresSessionState', 'depositDepthActive', 'sealevelHooked', 'provincesScale'
        if (Test-LegacyOresState $s) { $need = @($need | Where-Object { $_ -ne 'oresSessionState' }) + 'oresSessionIsCurrent' }
    }
    if ($candidate -and -not $NoRoot) { $need += 'rootId' }
    foreach ($f in $need) { if ($null -eq $s.$f) { $p.Add("state $f not measured (null or missing)") } }
    if ($side -eq 'server' -and $earthWorld) {
        # (R2e) the seasons line through the weather's own path, which must reach this session's EarthMapSystem, in both builds
        if ($s.weatherSeasonsReportBound -ne $true) { $p.Add("state weatherSeasonsReportBound is '$($s.weatherSeasonsReportBound)', not true: the weather's seasons line does not reach this session's EarthMapSystem") }
        if (-not ([string]$s.seasonsReport).StartsWith('Seasons rules', [StringComparison]::Ordinal)) { $p.Add("state seasonsReport not measured ('$($s.seasonsReport)')") }
    }
    $climate = @($s.climate)
    # (R2d, Codex's second G4 review) the probe's eight offsets exactly, in its order (Sessions.cs Climate): eight copies of
    # one place would otherwise pass, and a repeated place would overwrite another in the compare
    $offsets = @($climate | ForEach-Object { "$($_.dx),$($_.dz)" }) -join ' '
    if ($offsets -ne '0,0 64,0 -64,0 0,64 0,-64 256,256 -256,256 0,512') { $p.Add("climate offsets '$offsets', not the probe's eight") }
    foreach ($c in $climate) {
        $v = $c.reading
        if ($null -eq $v) { $p.Add("climate($($c.dx),$($c.dz)) is null") }
        elseif ($v -is [string]) { $p.Add("climate($($c.dx),$($c.dz)) is '$v'") }
        elseif ([string]$v.temperature -notmatch '^[0-9a-f]{8}$' -or [string]$v.rainfall -notmatch '^[0-9a-f]{8}$') { $p.Add("climate($($c.dx),$($c.dz)) has no temperature and rainfall bits") }
    }
    $earthRows = 0
    foreach ($row in @($r.harmony)) {
        $owners = @($kinds | ForEach-Object { $row.$_ } | Where-Object { $_ } | ForEach-Object { $_.owner })
        if (-not ($owners | Where-Object { $_ -like 'earth*' })) { continue }
        $earthRows++
        foreach ($kind in $kinds) {
            if ($row.("${kind}RunOrderError")) { $p.Add("patch $($row.target) $kind`: run order not read ($($row.("${kind}RunOrderError")))") }
            elseif ($row.$kind -and @($row.("${kind}RunOrder") | Where-Object { $_ }).Count -eq 0) { $p.Add("patch $($row.target) $kind`: no run order") }
        }
    }
    if ($earthWorld -and $earthRows -eq 0) { $p.Add('no Harmony row with an Earth owner') }
    if ($side -eq 'server') { foreach ($q in (Get-HandlerOrderRecordProblems $r)) { $p.Add($q) } }
    return , $p
}

# the kept log lines (tools/Start-ReloadBench.ps1's log-lines.txt); null when missing or without the probe's session lines
function Read-LogLines([string]$dir) {
    $path = Join-Path $dir 'log-lines.txt'
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    $lines = @(Get-Content -LiteralPath $path -Encoding utf8 | ForEach-Object { $_ -replace '\d+ ms', '# ms' })
    if (@($lines | Where-Object { $_ -match 'HANDLERORDER session' }).Count -lt 2) { return $null }
    return , $lines
}

# (R2d) the chat replies kept apart (chat-lines.txt): /earthweather's report describes the moment the command ran (the
# weather now, the wind, the hail, the season's place in the day), which differs run to run with load time; the seasons
# line is compared at a fixed date in the state (seasonsReport). Here only how many reports each run got: -1 when missing.
function Get-ReportCount([string]$dir) {
    $path = Join-Path $dir 'chat-lines.txt'
    if (-not (Test-Path -LiteralPath $path)) { return -1 }
    return @(Get-Content -LiteralPath $path -Encoding utf8 | Where-Object { $_ -match 'Weather rules v\d' }).Count
}

# The record's lines other than its state: the mod systems, Earth's patches in Harmony's run order (as tools/Test-PatchOrder.ps1
# summarises them) and, for a server, the handler lists (HandlerOrder.psm1).
function Get-OrderLines($r) {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('mods ' + (($r.mods | Where-Object { $_.id -ne 'earthhandlerorderprobe' } | ForEach-Object { "$($_.id)@$($_.version)" }) -join ' '))
    foreach ($row in $r.harmony) {
        $owners = @($kinds | ForEach-Object { $row.$_ } | Where-Object { $_ } | ForEach-Object { $_.owner })
        if (-not ($owners | Where-Object { $_ -like 'earth*' })) { continue }
        foreach ($kind in $kinds) { if ($row.$kind) { $lines.Add("patch $($row.target) $kind`: " + (@($row.("${kind}RunOrder")) -join ' > ')) } }
    }
    if ($r.worldGen) { foreach ($l in (Get-HandlerOrderLines $r)) { $lines.Add($l) } }
    else { foreach ($m in $r.modSystems) { if ($m.type -notlike 'EarthHandlerOrderProbe.*') { $lines.Add("system $(([double]$m.order).ToString('R', [Globalization.CultureInfo]::InvariantCulture)) $($m.type)") } } }
    return , $lines
}

# (EA-0316) The probe numbers every object it sees from one process-wide counter, which the client's root and the server's
# objects share; which side takes the next number depends on timing. A number is therefore compared by where it was first
# seen in the build's own six records (session 1 to 3, server before client, the fields in this order), never by value.
$identityFields = 'geologyId', 'oresId', 'vanillaStrataId', 'geologySessionId', 'layersId', 'oresSessionId', 'terrainModelId', 'columnStoreId'
function Get-IdentityLabels($recs) {
    $first = @{}; $labels = @{}
    foreach ($n in 1, 2, 3) {
        foreach ($side in 'server', 'client') {
            $r = $recs["$side-$n"]
            if (-not $r -or -not $r.state) { continue }
            foreach ($name in $identityFields) {
                $v = $r.state.$name
                if ($null -eq $v -or "$v" -eq '0') { continue }
                if (-not $first.ContainsKey("$v")) { $first["$v"] = "first seen in session $n $side $name" }
                $labels["$side-$n|$name"] = $first["$v"]
            }
        }
    }
    return $labels
}

function Get-StateFields($r, [bool]$legacyOres = $false, $labels = $null, [string]$key = '') {
    $f = [ordered]@{}
    foreach ($p in $r.state.PSObject.Properties) {
        # The store's counts depend on the schedule: required and reported, but excluded from both comparisons.
        if ($p.Name -in 'storeTables', 'storeRebuilt') { continue }
        # (EA-0316) an identity number as where the build first saw it
        if ($labels -and $p.Name -in $identityFields -and $labels.ContainsKey("$key|$($p.Name)")) { $f[$p.Name] = $labels["$key|$($p.Name)"]; continue }
        # The old boolean also called two null sessions current. Compare that same measure when either run used it.
        if ($legacyOres -and $p.Name -eq 'oresSessionState') { $f['oresSessionIsCurrent'] = @('current', 'inactive') -contains $p.Value }
        elseif ($p.Name -eq 'climate') {
            foreach ($c in @($p.Value)) {
                $v = if ($null -eq $c.reading) { 'null' } elseif ($c.reading -is [string]) { $c.reading } else { "t=$($c.reading.temperature) r=$($c.reading.rainfall)" }
                $f["climate($($c.dx),$($c.dz))"] = $v
            }
        }
        elseif ($p.Value -is [array]) { $f[$p.Name] = ($p.Value -join ',') }
        else { $f[$p.Name] = $p.Value }
    }
    return $f
}

# the assertions of one build's six records: a list of (session, side, field, why) that fail; (K2) fresh models and
# column stores and a live Fine binding catch stale reload state
function Get-AssertionFailures($recs, [bool]$candidate, [string]$fixture) {
    $fails = New-Object System.Collections.Generic.List[object]
    function Need($n, $side, $field, $ok, $why) { if (-not $ok) { $fails.Add([pscustomobject]@{ Session = $n; Side = $side; Field = $field; Why = $why }) } }
    foreach ($n in $sessions) {
        foreach ($side in 'server', 'client') {
            $s = $recs["$side-$n"].state
            if ($n -eq 2) {
                Need $n $side 'climateLapseActive' ($s.climateLapseActive -eq $false) 'the lapse table is still on in the vanilla world'
                Need $n $side 'climateLapseRealRain' ($s.climateLapseRealRain -ne $true) 'a real-rain scale is still set in the vanilla world'
                Need $n $side 'thunderUsers' ($s.thunderUsers -eq 0) 'Earth thunder still has users in the vanilla world'
                Need $n $side 'thunderPatched' ($s.thunderPatched -ne $true) 'Earth thunder is still patched in the vanilla world'
                Need $n $side 'snowLightOn' ($s.snowLightOn -ne $true) 'snow light is still on in the vanilla world'
                Need $n $side 'weatherModel' ($s.weatherModel -ne $true) 'an Earth weather model in the vanilla world'
            }
            else {
                Need $n $side 'climateLapseActive' ($s.climateLapseActive -eq $true) 'the lapse table is off in the Earth world'
                Need $n $side 'weatherRainPatched' ($s.weatherRainPatched -eq $true) "Earth's rain patch is not in"
                if ($side -eq 'client') {
                    $on = @($recs["server-$n"].state.thunderOn, $s.thunderOn | Where-Object { $_ -eq $true }).Count
                    Need $n $side 'thunderUsers' ($s.thunderUsers -eq $on) "thunder has $($s.thunderUsers) users, $on sides have it on"
                }
                else {
                    Need $n $side 'worldGenInstanceIsThisSession' ($s.worldGenInstanceIsThisSession -eq $true) "the world generation's instance is not this session's"
                    Need $n $side 'worldGenContextPublished' ($s.worldGenContextPublished -eq $true) 'the world generation context is not published'
                }
            }
        }
    }
    # (SU-0013 O2, R-C) the ground, rock and ore adapters, server side: in V nothing of Earth's world is left (no geology
    # session, no ore layers, no ore session, the deposit depths off, vanilla's provinces unscaled);
    # in A each adapter's static instance is this session's. The ground
    # fixture requires current, live sessions; default permits inactive ones. A again holds none of A's objects.
    foreach ($n in $sessions) {
        $s = $recs["server-$n"].state
        if ($n -eq 2) {
            # Null is only unmeasured when the build's Earth records lack the member too.
            $noModel = $null -eq $s.terrainModelId -and $null -eq $recs['server-1'].state.terrainModelId -and $null -eq $recs['server-3'].state.terrainModelId
            $noStore = $null -eq $s.columnStoreId -and $null -eq $recs['server-1'].state.columnStoreId -and $null -eq $recs['server-3'].state.columnStoreId
            Need $n 'server' 'terrainModelId' ($noModel -or ($s.terrainModelId -eq 0)) 'an Earth terrain model in the vanilla world'
            Need $n 'server' 'columnStoreId' ($noStore -or ($s.columnStoreId -eq 0)) 'a column store in the vanilla world'
            Need $n 'server' 'geologySessionId' ($s.geologySessionId -eq 0) 'a geology session in the vanilla world'
            Need $n 'server' 'layersId' ($s.layersId -eq 0) 'ore layers in the vanilla world'
            Need $n 'server' 'oresSessionId' ($s.oresSessionId -eq 0) 'an ore session in the vanilla world'
            Need $n 'server' 'depositDepthActive' ($s.depositDepthActive -eq $false) 'the deposit depths are on in the vanilla world'
            Need $n 'server' 'provincesScale' (@('0', 'no provinces') -contains [string]$s.provincesScale) "vanilla's provinces are scaled ($($s.provincesScale)) in the vanilla world"
        }
        else {
            foreach ($f in 'terrainModelId', 'columnStoreId') {
                # Older base records lack these identities; the candidate must measure them in each Earth session.
                if ($candidate -or $null -ne $s.$f) {
                    Need $n 'server' $f (($null -ne $s.$f) -and ($s.$f -ne 0)) "the Earth world has no $f"
                }
            }
            Need $n 'server' 'columnStoreHasFineIsThisModel' (($null -eq $s.columnStoreHasFineIsThisModel) -or ($s.columnStoreHasFineIsThisModel -eq $true)) "the column store's live Fine answer is not this model's"
            Need $n 'server' 'columnStoreHasFineOwnerIsThisModel' (($null -eq $s.columnStoreHasFineOwnerIsThisModel) -or ($s.columnStoreHasFineOwnerIsThisModel -eq $true)) "the column store's hasFine closure holds another model"
            foreach ($f in 'geologyInstanceIsThisSession', 'oresInstanceIsThisSession', 'vanillaStrataInstanceIsThisSession') {
                Need $n 'server' $f ($s.$f -eq $true) "the adapter's static instance is not this session's"
            }
            if (Test-LegacyOresState $s) {
                Need $n 'server' 'oresSessionIsCurrent' ($s.oresSessionIsCurrent -eq $true) "the ores' static session is not the instance's current one"
            }
            else {
                $inactive = $fixture -eq 'default' -and $s.oresSessionState -eq 'inactive'
                Need $n 'server' 'oresSessionState' (($s.oresSessionState -eq 'current') -or $inactive) "the $fixture fixture's ore session is '$($s.oresSessionState)'"
                foreach ($f in 'geologySessionId', 'layersId', 'oresSessionId') {
                    Need $n 'server' $f (($s.$f -ne 0) -or $inactive) "the $fixture fixture has no $f with ore session '$($s.oresSessionState)'"
                }
            }
        }
    }
    foreach ($f in 'geologyId', 'oresId', 'vanillaStrataId', 'geologySessionId', 'layersId', 'oresSessionId', 'terrainModelId', 'columnStoreId') {
        $one = $recs['server-1'].state.$f; $three = $recs['server-3'].state.$f
        Need 3 'server' $f (($null -eq $one) -or ($null -eq $three) -or ($one -eq 0) -or ($three -eq 0) -or ($one -ne $three)) "A again holds A's object ($f $one)"
    }
    if ($candidate -and -not $NoRoot) {
        foreach ($side in 'server', 'client') {
            $ids = @($sessions | ForEach-Object { $recs["$side-$_"].state.rootId })
            Need 0 $side 'rootId' ((@($ids | Select-Object -Unique).Count -eq 3) -and -not ($ids | Where-Object { $null -eq $_ })) "the sessions do not each have their own root ($($ids -join ', '))"
        }
    }
    return , $fails
}

# (R2g) a session the probe marked as paused before its record (handler-order-client-<n>.json.paused): the game stopped
# where it must run, which the probe never heals; checked before anything else
$refPaused = @(Get-ChildItem -LiteralPath $Reference -Filter '*.paused' -ErrorAction SilentlyContinue)
$candPaused = @(Get-ChildItem -LiteralPath $Candidate -Filter '*.paused' -ErrorAction SilentlyContinue)
if ($refPaused.Count -gt 0) { $refPaused | ForEach-Object { Write-Host "cannot run: the reference paused: $((Get-Content -LiteralPath $_.FullName -Raw).Trim())" }; Write-Host 'RESULT cannot run (the reference game paused)'; exit 2 }
if ($candPaused.Count -gt 0) { $candPaused | ForEach-Object { Write-Host "FAIL paused: $((Get-Content -LiteralPath $_.FullName -Raw).Trim())" }; Write-Host "RESULT FAIL (the candidate's game paused in $($candPaused.Count) session(s))"; exit 1 }

# read both builds' records
$ref = @{}; $cand = @{}; $partial = New-Object System.Collections.Generic.List[string]
foreach ($n in $sessions) {
    foreach ($side in 'server', 'client') {
        $r = Read-Record $Reference $side $n
        if (-not $r) { Write-Host "cannot run: the reference has no $side record of session $n ($($names[$n])) in $Reference"; exit 2 }
        $ref["$side-$n"] = $r
        $c = Read-Record $Candidate $side $n
        if (-not $c) { $partial.Add("no $side record of session $n ($($names[$n]))"); continue }
        if ([string]$c.earthDllSha256 -ne $CandidateDll) { $partial.Add("the $side record of session $n ran EarthMap.dll '$($c.earthDllSha256)', not $CandidateDll"); continue }
        $cand["$side-$n"] = $c
    }
}
if ($partial.Count -gt 0) { $partial | ForEach-Object { Write-Host "PARTIAL $_" }; Write-Host 'RESULT PARTIAL'; exit 3 }

# what each record measures, before anything is compared: the reference's gaps stop the check (exit 2), the candidate's fail
$refGaps = New-Object System.Collections.Generic.List[string]; $candGaps = New-Object System.Collections.Generic.List[string]
foreach ($n in $sessions) {
    foreach ($side in 'server', 'client') {
        foreach ($q in (Get-RecordProblems $ref["$side-$n"] $side $n $false)) { $refGaps.Add("session $n ($($names[$n])) $side`: $q") }
        foreach ($q in (Get-RecordProblems $cand["$side-$n"] $side $n $true)) { $candGaps.Add("session $n ($($names[$n])) $side`: $q") }
    }
}
$refLog = Read-LogLines $Reference; $candLog = Read-LogLines $Candidate
if ($null -eq $refLog) { $refGaps.Add("log-lines.txt missing in $Reference or without the probe's session lines") }
if ($null -eq $candLog) { $candGaps.Add("log-lines.txt missing in $Candidate or without the probe's session lines") }
# (Fable's G4 review, 14) both runs must have used the same probe: tools/Start-ReloadBench.ps1's manifest names its zip's hash
$probeOf = {
    param($dir)
    $m = Join-Path $dir 'manifest.txt'
    if (-not (Test-Path -LiteralPath $m)) { return $null }
    $hit = Select-String -LiteralPath $m -Pattern '^probe zip sha256 (\S+)' | Select-Object -First 1
    if ($null -eq $hit) { return $null }   # (Codex's second G4 review: a manifest without the line threw here)
    return $hit.Matches[0].Groups[1].Value
}
$refProbe = & $probeOf $Reference; $candProbe = & $probeOf $Candidate
if (-not $refProbe) { $refGaps.Add("no probe hash in $Reference\manifest.txt") }
elseif (-not $candProbe) { $candGaps.Add("no probe hash in $Candidate\manifest.txt") }
elseif ($refProbe -ne $candProbe) { $refGaps.Add("the two runs used different probes (reference $refProbe, candidate $candProbe): run both from one tree") }
$refReports = Get-ReportCount $Reference; $candReports = Get-ReportCount $Candidate
if ($refReports -lt 2) { $refGaps.Add("chat-lines.txt in $Reference missing or with fewer than two /earthweather reports ($refReports), one per Earth session") }
if ($candReports -lt 0) { $candGaps.Add("chat-lines.txt missing in $Candidate") }
if ($refGaps.Count -gt 0) { $refGaps | ForEach-Object { Write-Host "cannot run: the reference $_" }; Write-Host "RESULT cannot run (the reference does not measure $($refGaps.Count) thing(s))"; exit 2 }
if ($candGaps.Count -gt 0) { $candGaps | ForEach-Object { Write-Host "FAIL not measured: $_" }; Write-Host "RESULT FAIL ($($candGaps.Count) not measured)"; exit 1 }

$failures = New-Object System.Collections.Generic.List[string]
$reported = New-Object System.Collections.Generic.List[string]
$refFixture = Read-Fixture $Reference; $candFixture = Read-Fixture $Candidate
$legacyOresComparison = $false
foreach ($r in @($ref.Values) + @($cand.Values)) {
    if (Test-LegacyOresState $r.state) { $legacyOresComparison = $true; break }
}
if ($legacyOresComparison) { $reported.Add('NOTE older probe records with only oresSessionIsCurrent are measured and compared by the old rule.') }

# assertions; one the reference fails too becomes a finding and its field is compared instead
$refFails = Get-AssertionFailures $ref $false $refFixture
$candFails = Get-AssertionFailures $cand $true $candFixture
$baseFinding = @{}
foreach ($f in $refFails) {
    # A failure shared with an older base keeps the same field name as the boolean used for comparison.
    if ($legacyOresComparison -and $f.Field -eq 'oresSessionState') { $f.Field = 'oresSessionIsCurrent' }
    $reported.Add("FINDING of the base (file an EA item): session $($f.Session) $($f.Side) $($f.Field): $($f.Why)")
    $baseFinding["$($f.Session)|$($f.Side)|$($f.Field)"] = $true
}
foreach ($f in $candFails) {
    if ($legacyOresComparison -and $f.Field -eq 'oresSessionState') { $f.Field = 'oresSessionIsCurrent' }
    if ($baseFinding["$($f.Session)|$($f.Side)|$($f.Field)"]) { continue }
    $failures.Add("assertion: session $($f.Session) $($f.Side) $($f.Field): $($f.Why)")
}

# (EA-0316) each build's identity numbers as where it first saw them
$refLabels = Get-IdentityLabels $ref; $candLabels = Get-IdentityLabels $cand
foreach ($n in $sessions) {
    foreach ($side in 'server', 'client') {
        $key = "$side-$n"
        $refState = $ref[$key].state; $candState = $cand[$key].state
        if ($null -ne $refState.storeTables -or $null -ne $candState.storeTables -or $null -ne $refState.storeRebuilt -or $null -ne $candState.storeRebuilt) {
            $reported.Add("reported (schedule-dependent, not compared): session $n $side storeTables $($refState.storeTables) / $($candState.storeTables), storeRebuilt $($refState.storeRebuilt) / $($candState.storeRebuilt)")
        }
        $diff = Compare-HandlerOrderLines (Get-OrderLines $ref[$key]) (Get-OrderLines $cand[$key])
        foreach ($d in $diff) { $failures.Add("session $n ($($names[$n])) $side order: $d") }
        $a = Get-StateFields $ref[$key] $legacyOresComparison $refLabels $key; $b = Get-StateFields $cand[$key] $legacyOresComparison $candLabels $key
        foreach ($name in $b.Keys) {
            if ((-not $a.Contains($name)) -or (($null -eq $a[$name]) -and ($null -ne $b[$name]))) { $reported.Add("candidate-only: session $n $side $name = $($b[$name])"); continue }
            if ($name -eq 'rootId') { continue }
            if ([string]$a[$name] -cne [string]$b[$name]) { $failures.Add("session $n ($($names[$n])) $side state $name`: reference '$($a[$name])', candidate '$($b[$name])'") }
        }
        foreach ($name in $a.Keys) { if (-not $b.Contains($name)) { $failures.Add("session $n $side state $name`: the candidate does not record it") } }
    }
}
# session 3 against session 1, each side: what changes from A to A again (full lists and every compared state field but rootId), in
# the candidate against the same in the reference (R2d: like with like; a process-wide patch a session leaves behind changes
# both builds' A again the same way). Candidate-only column measures are asserted and reported, without inventing base drift.
function Get-ReloadDrift($recs, [string]$side, [bool]$legacyOres, $otherRecs) {
    $labels = Get-IdentityLabels $recs
    $drift = New-Object System.Collections.Generic.List[string]
    $one = $recs["$side-1"]; $three = $recs["$side-3"]
    foreach ($d in (Compare-HandlerOrderLines (Get-OrderLines $one) (Get-OrderLines $three))) { $drift.Add("order: $d") }
    $a = Get-StateFields $one $legacyOres $labels "$side-1"; $b = Get-StateFields $three $legacyOres $labels "$side-3"
    foreach ($name in @($a.Keys) + @($b.Keys | Where-Object { -not $a.Contains($_) })) {
        if ($name -eq 'rootId') { continue }
        if ($name -in 'terrainModelId', 'columnStoreId', 'columnStoreHasFineIsThisModel', 'columnStoreHasFineOwnerIsThisModel') {
            if ($null -eq $one.state.$name -or $null -eq $three.state.$name -or
                $null -eq $otherRecs["$side-1"].state.$name -or $null -eq $otherRecs["$side-3"].state.$name) { continue }
        }
        if ([string]$a[$name] -cne [string]$b[$name]) { $drift.Add("state $name`: '$($a[$name])' then '$($b[$name])'") }
    }
    return , $drift
}
foreach ($side in 'server', 'client') {
    $refDrift = Get-ReloadDrift $ref $side $legacyOresComparison $cand; $candDrift = Get-ReloadDrift $cand $side $legacyOresComparison $ref
    foreach ($d in $refDrift) { $reported.Add("the base's A again differs from its A too, $side $d") }
    foreach ($d in $candDrift) { if ($refDrift -notcontains $d) { $failures.Add("A again differs from A, $side $d (the reference's does not)") } }
    foreach ($d in $refDrift) { if ($candDrift -notcontains $d) { $failures.Add("the reference's A again differs from its A, $side $d, the candidate's does not") } }
}

# /earthweather's reports (chat-lines.txt), by count: the same sessions answered in both runs
if ($refReports -ne $candReports) { $failures.Add("chat: the reference got $refReports /earthweather report(s), the candidate $candReports") }

# the kept log lines (tools/Start-ReloadBench.ps1's log-lines.txt: Earth's weather, thunder, climate hook and seasons lines
# and the probe's session lines, without time stamps), with durations in ms numberless; equal as lists, else FAIL (both
# were required above)
foreach ($d in (Compare-HandlerOrderLines $refLog $candLog)) { $failures.Add("log line: $d") }

$reported | ForEach-Object { Write-Host $_ }
$failures | ForEach-Object { Write-Host "FAIL $_" }
if ($failures.Count -gt 0) { Write-Host "RESULT FAIL ($($failures.Count))"; exit 1 }
Write-Host 'RESULT same (six records of the candidate, A, V, A, equal to the reference and every assertion met)'
exit 0
