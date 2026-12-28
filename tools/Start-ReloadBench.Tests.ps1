<#
.SYNOPSIS
(SU-0013 B1, R2, after Codex's G4 review) Runs tools/Start-ReloadBench.ps1 against a stand-in AgentBridge (a client.ps1 with
the real one's parameters, a bench.ps1 naming a temporary data folder): no game starts. Cases:
  - the client gets the four mods as one [string[]] -Mods (the call that -File flattened) and the six records it writes
    end the run with exit 0;
  - a client that throws (the world did not open) ends the run with exit 2 at once, without waiting for records, and the
    client is told to stop;
  - no -AuthorsWord: refused, exit 2;
  - (R2e) the logs' lines go to log-lines.txt without their time stamps, and the chat (the /earthweather replies, a
    seasons line among them) to chat-lines.txt only;
  - (R2e) a second run from the same tree, after the probe DLL's file time changed, names the same probe zip hash;
  - (R2g) -PrepareWorlds starts each world with the probe in prepare mode (four mods, HANDLER_ORDER_PREPARE=1) and keeps it
    only with the server's line that it holds the player's character, in PREPARED.txt, every client start with
    AGENT_BRIDGE_KEEP_DIALOGS=1 (R2h); a world the server holds no character for (the client's line alone), or a -Worlds folder without
    PREPARED.txt, is refused (exit 2); a session the probe marked as paused ends the run at once (exit 1);
  - (R2i) a reused folder is checked like a fresh one: a marker without the server's evidence for each save's own hash
    (prepared before R2h, or a save changed since) is refused, and so is a bench whose pauseGameOnLostFocus is not false.
  - (SU-0013 O2, R-C) -Fixture ground: the run opens G with the pinned Hydrate or Diedrate as a fifth mod and the bench's
    earth.json holding ExperimentalGroundColumns and ExperimentalOreMaps beside its own settings while the client runs,
    put back as it was afterwards, also when the client fails; -PrepareWorlds makes G with the ground world maker
    (--earth earthRocks=groundcolumns, the two settings in EARTH_CONFIG, Hydrate or Diedrate in EXTRA_MODS) and completes
    it with the client; a maker that makes no world, a Hydrate or Diedrate that is not the pinned file, and a ground run
    without G.vcdbs are refused (exit 2).
Exit 0 when every case gives its expected result, else 1. It builds tests/HandlerOrderProbe once (the bench script does),
against -VintageStoryPath (else VINTAGE_STORY, else %APPDATA%\Vintagestory), as Run-All passes it.
#>
param([string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }))
$ErrorActionPreference = 'Stop'
$bench = Join-Path $PSScriptRoot 'Start-ReloadBench.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('reload-bench-tests-' + [Guid]::NewGuid().ToString('N'))
$ab = Join-Path $tmp 'agentbridge'
New-Item -ItemType Directory -Force -Path (Join-Path $ab 'tools'), (Join-Path $tmp 'data\Saves'), (Join-Path $tmp 'worlds'), (Join-Path $tmp 'mods') | Out-Null
foreach ($f in 'earth.zip', 'cw.zip', 'hydro.zip') { Set-Content -LiteralPath (Join-Path $tmp "mods\$f") -Value 'x' }
foreach ($f in 'A.vcdbs', 'V.vcdbs') { Set-Content -LiteralPath (Join-Path $tmp "worlds\$f") -Value 'x' }
# (R2i) a prepared folder as -PrepareWorlds leaves it: each save's hash beside the server's evidence
function Write-Prepared([string]$dir, [string]$first = 'A.vcdbs') {
    @($first, 'V.vcdbs' | ForEach-Object { "$_ sha256 $((Get-FileHash -LiteralPath (Join-Path $dir $_) -Algorithm SHA256).Hash): server: HANDLERORDER prepare: the server holds the character of bench (createCharacter true); client: HANDLERORDER prepare: the character dialog confirmed" }) | Set-Content -LiteralPath (Join-Path $dir 'PREPARED.txt') -Encoding utf8
}
Write-Prepared (Join-Path $tmp 'worlds')

# the stand-in: client.ps1 with the real one's parameters; what it was given goes to calls.txt
Set-Content -LiteralPath (Join-Path $ab 'tools\bench.ps1') -Encoding utf8 -Value '$BenchData = $env:RELOAD_STUB_DATA'
Set-Content -LiteralPath (Join-Path $ab 'tools\client.ps1') -Encoding utf8 -Value @'
param([string]$World = 'bench', [string[]]$Mods = @(), [switch]$PlayerMods, [string]$PlayStyle = 'agentbridge-test',
    [int]$Sound = 0, [int]$MaxFps = 60, [switch]$NoBuild, [switch]$Stop)
$log = Join-Path $env:RELOAD_STUB_DATA 'calls.txt'
if ($Stop) { Add-Content -LiteralPath $log -Value 'stop'; 'Client stopped'; return }
Add-Content -LiteralPath $log -Value ("open {0} mods {1}: {2}" -f $World, $Mods.Count, ($Mods -join ' | '))
Add-Content -LiteralPath $log -Value "keepdialogs=$env:AGENT_BRIDGE_KEEP_DIALOGS"
if ($env:RELOAD_STUB_MODE -eq 'fail') { throw 'No world within 180 s; read the log' }
if ($Mods.Count -lt 4 -or $Mods.Count -gt 5) { throw "Mods bound as $($Mods.Count) value(s)" }
# (R-C) the bench's earth.json as the client finds it
$cfg = Join-Path $env:RELOAD_STUB_DATA 'ModConfig\earth.json'
Add-Content -LiteralPath $log -Value ("earthjson " + $(if (Test-Path -LiteralPath $cfg) { (Get-Content -LiteralPath $cfg -Raw) -replace '\s', '' } else { 'none' }))
$logs = Join-Path $env:RELOAD_STUB_DATA 'Logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
# (R2g) preparing a world: the probe in prepare mode confirms the character dialog and says so in the client log
if ($env:HANDLER_ORDER_PREPARE -eq '1') {
    Add-Content -LiteralPath $log -Value "prepare $World"
    Set-Content -LiteralPath (Join-Path $env:RELOAD_STUB_DATA "Saves\$World.vcdbs") -Value 'world'
    Set-Content -LiteralPath (Join-Path $logs 'client-main.log') -Encoding utf8 -Value '30.11.2026 23:00:01 [Notification] HANDLERORDER prepare: the character dialog confirmed'
    # (R2h) the server's own evidence, unless the stand-in plays a confirmation the server never kept
    if ($env:RELOAD_STUB_MODE -ne 'prepnoline') { Set-Content -LiteralPath (Join-Path $logs 'server-main.log') -Encoding utf8 -Value '30.11.2026 23:00:02 [Notification] HANDLERORDER prepare: the server holds the character of bench (createCharacter true)' }
    else { Set-Content -LiteralPath (Join-Path $logs 'server-main.log') -Encoding utf8 -Value '30.11.2026 23:00:02 [Notification] HANDLERORDER prepare: the server holds no character after 120 s' }
    'World loaded and the server answers'; return
}
$dir = Split-Path -Parent $env:HANDLER_ORDER_OUT
# (R2g) a game paused in session 2: session 1's records, then the probe's marker
if ($env:RELOAD_STUB_MODE -eq 'paused') {
    foreach ($f in 'handler-order-1.json', 'handler-order-client-1.json') { Set-Content -LiteralPath (Join-Path $dir $f) -Value '{}' }
    Set-Content -LiteralPath (Join-Path $dir 'handler-order-client-2.json.paused') -Value 'session 2: the game was paused for 3 s before the record; dialogs open: Vintagestory.GameContent.GuiDialogCreateCharacter'
    'World loaded and the server answers'; return
}
foreach ($n in 1, 2, 3) { foreach ($f in "handler-order-$n.json", "handler-order-client-$n.json") { Set-Content -LiteralPath (Join-Path $dir $f) -Value '{}' } }
# the game's logs as the bench keeps them: the session lines in client-main.log, a seasons line in server-main.log, and the
# chat with an /earthweather reply whose hail line names "the season" (which the log pattern would catch)
Set-Content -LiteralPath (Join-Path $logs 'client-main.log') -Encoding utf8 -Value @('30.11.2026 18:00:01 [Notification] HANDLERORDER session 1 done; leaving to open V', '30.11.2026 18:00:41 [Notification] HANDLERORDER session 2 done; leaving to open A')
Set-Content -LiteralPath (Join-Path $logs 'server-main.log') -Encoding utf8 -Value @('30.11.2026 18:00:00 [Notification] Earth seasons: rules 1, the monthly layer loaded in 12 ms')
Set-Content -LiteralPath (Join-Path $logs 'client-chat.log') -Encoding utf8 -Value @('30.11.2026 18:00:02 [Chat] Now: heavy rain, clouds 90%, 998 hPa.', '30.11.2026 18:00:02 [Chat] Hail: none. The weather makes it 1.2 C warmer than the season and the hour alone.', '30.11.2026 18:00:02 [Chat] Weather rules v8 (this build v8).')
'World loaded and the server answers'
'@

$cases = New-Object System.Collections.Generic.List[object]
function Case([string]$name, [bool]$ok, [string]$detail) {
    $cases.Add($ok)
    Write-Host ("{0} {1} ({2})" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $name, $detail)
}
function Run([string]$mode, [string]$out, [string]$word = 'the planted tests', [string]$worlds = (Join-Path $tmp 'worlds'), [switch]$prepare, [string]$pauseOnFocus = 'false', [string[]]$fixture = @(), [string]$config) {
    $env:RELOAD_STUB_DATA = Join-Path $tmp ('data-' + (Split-Path -Leaf $out))
    New-Item -ItemType Directory -Force -Path (Join-Path $env:RELOAD_STUB_DATA 'Saves') | Out-Null
    Set-Content -LiteralPath (Join-Path $env:RELOAD_STUB_DATA 'clientsettings.json') -Value "{ ""boolSettings"": { ""pauseGameOnLostFocus"": $pauseOnFocus } }"
    $env:RELOAD_STUB_MODE = $mode
    $extra = @(if ($prepare) { '-PrepareWorlds' }) + $fixture
    $cfgPath = Join-Path $env:RELOAD_STUB_DATA 'ModConfig\earth.json'
    if ($config) { New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cfgPath) | Out-Null; [IO.File]::WriteAllText($cfgPath, $config) }
    $t0 = Get-Date
    $ErrorActionPreference = 'Continue'   # the child's error lines are output to judge, not a stop of this script
    $o = & powershell -NoProfile -File $bench -EarthMod (Join-Path $tmp 'mods\earth.zip') -CwZip (Join-Path $tmp 'mods\cw.zip') -HydroZip (Join-Path $tmp 'mods\hydro.zip') -Worlds $worlds -Out $out -AuthorsWord $word -AgentBridge $ab -TimeoutMinutes 2 -VintageStoryPath $VintageStoryPath @extra 2>&1
    $calls = Join-Path $env:RELOAD_STUB_DATA 'calls.txt'
    return @{ Code = $LASTEXITCODE; Out = ($o -join "`n"); Seconds = ((Get-Date) - $t0).TotalSeconds; Calls = $(if (Test-Path -LiteralPath $calls) { @(Get-Content -LiteralPath $calls) } else { @() }) }
}

try {
    $r = Run 'ok' (Join-Path $tmp 'out-ok')
    $open = @($r.Calls | Where-Object { $_ -like 'open *' })
    Case 'the client gets the four mods as one -Mods, six records, exit 0' ($r.Code -eq 0 -and $open.Count -eq 1 -and $open[0] -like 'open earth-reload-a mods 4:*' -and $r.Calls[-1] -eq 'stop') "exit $($r.Code); calls: $($r.Calls -join '; ')"
    if ($r.Code -ne 0) { Write-Host $r.Out }
    # (R2e) the extraction: the logs' lines (without time stamps) to log-lines.txt, the chat to chat-lines.txt only
    $logLines = @(Get-Content -LiteralPath (Join-Path $tmp 'out-ok\log-lines.txt') -ErrorAction SilentlyContinue)
    $chatLines = @(Get-Content -LiteralPath (Join-Path $tmp 'out-ok\chat-lines.txt') -ErrorAction SilentlyContinue)
    Case 'the logs to log-lines.txt, the chat (its season line too) to chat-lines.txt only' ($logLines.Count -eq 3 -and $logLines[0] -eq "client-main.log`tHANDLERORDER session 1 done; leaving to open V" -and
        -not ($logLines | Where-Object { $_ -like '*Hail*' -or $_ -like '*Weather rules*' }) -and $chatLines.Count -eq 3 -and $chatLines[2] -eq 'Weather rules v8 (this build v8).') "log-lines: $($logLines -join ' | '); chat-lines: $($chatLines -join ' | ')"

    # (R2e) a second run from the same tree gives the same probe zip (fixed entry times), so the checker's same-probe rule holds
    $probeHash = { param($out) (Select-String -LiteralPath (Join-Path $out 'manifest.txt') -Pattern '^probe zip sha256 (\S+)' | Select-Object -First 1).Matches[0].Groups[1].Value }
    $first = & $probeHash (Join-Path $tmp 'out-ok')
    (Get-Item (Join-Path (Split-Path -Parent $PSScriptRoot) 'tests\HandlerOrderProbe\bin\Release\net8.0\HandlerOrderProbe.dll')).LastWriteTime = Get-Date
    $r2 = Run 'ok' (Join-Path $tmp 'out-ok2')
    $second = & $probeHash (Join-Path $tmp 'out-ok2')
    Case 'two runs from one tree: the same probe zip hash' ($r2.Code -eq 0 -and $first -and $first -eq $second) "first $first, second $second"

    $r = Run 'fail' (Join-Path $tmp 'out-fail')
    Case 'a client that did not open the world: exit 2 at once, the client stopped' ($r.Code -eq 2 -and $r.Out -like '*did not open earth-reload-a*' -and $r.Calls[-1] -eq 'stop' -and $r.Seconds -lt 100) ("exit $($r.Code) after {0:0} s; calls: $($r.Calls -join '; ')" -f $r.Seconds)
    if ($r.Code -ne 2) { Write-Host $r.Out }

    # (R2g) worlds prepared with the probe in prepare mode (the character completed), and a pause that fails the run
    $r = Run 'ok' (Join-Path $tmp 'out-prep') -worlds (Join-Path $tmp 'worlds-prep') -prepare
    $prep = @($r.Calls | Where-Object { $_ -like 'prepare *' -or $_ -like 'open prep-*' })
    $note = @(Get-Content -LiteralPath (Join-Path $tmp 'worlds-prep\PREPARED.txt') -ErrorAction SilentlyContinue)
    Case 'worlds prepared with the probe (four mods, prepare mode), PREPARED.txt, then the run' ($r.Code -eq 0 -and ($prep | Where-Object { $_ -like 'open prep-earth mods 4:*earthhandlerorderprobe.zip' }) -and ($prep -contains 'prepare prep-vanilla') -and $note.Count -eq 2 -and $note[0] -like 'A.vcdbs sha256 *: server: HANDLERORDER prepare: the server holds the character of bench (createCharacter true); client: HANDLERORDER prepare: the character dialog confirmed' -and -not ($r.Calls | Where-Object { $_ -like 'keepdialogs=*' -and $_ -ne 'keepdialogs=1' }) -and @($r.Calls | Where-Object { $_ -eq 'keepdialogs=1' }).Count -eq 3) "exit $($r.Code); $($note -join ' | ')"
    if ($r.Code -ne 0) { Write-Host $r.Out }
    $r = Run 'prepnoline' (Join-Path $tmp 'out-prepnoline') -worlds (Join-Path $tmp 'worlds-noline') -prepare
    Case 'a confirmation the server does not hold (client line only): refused' ($r.Code -eq 2 -and $r.Out -like '*does not hold prep-earth*' -and -not (Test-Path (Join-Path $tmp 'worlds-noline\A.vcdbs'))) "exit $($r.Code)"
    New-Item -ItemType Directory -Force (Join-Path $tmp 'worlds-old') | Out-Null
    foreach ($f in 'A.vcdbs', 'V.vcdbs') { Set-Content -LiteralPath (Join-Path $tmp "worlds-old\$f") -Value 'x' }
    $r = Run 'ok' (Join-Path $tmp 'out-old') -worlds (Join-Path $tmp 'worlds-old')
    Case 'worlds not made by -PrepareWorlds (no PREPARED.txt): refused' ($r.Code -eq 2 -and $r.Out -like '*no server evidence*') "exit $($r.Code)"
    # (R2i) a reused folder is checked as a fresh one: an R2g-era marker (the client's line only) and a save changed since
    # its preparation are refused; so is a bench that pauses when its window loses focus
    New-Item -ItemType Directory -Force (Join-Path $tmp 'worlds-r2g') | Out-Null
    foreach ($f in 'A.vcdbs', 'V.vcdbs') { Set-Content -LiteralPath (Join-Path $tmp "worlds-r2g\$f") -Value 'x' }
    Set-Content -LiteralPath (Join-Path $tmp 'worlds-r2g\PREPARED.txt') -Value @('A.vcdbs: HANDLERORDER prepare: the character dialog confirmed', 'V.vcdbs: HANDLERORDER prepare: no character dialog')
    $r = Run 'ok' (Join-Path $tmp 'out-r2g') -worlds (Join-Path $tmp 'worlds-r2g')
    Case 'a reused folder prepared before R2h (client lines only): refused' ($r.Code -eq 2 -and $r.Out -like '*no server evidence*') "exit $($r.Code)"
    New-Item -ItemType Directory -Force (Join-Path $tmp 'worlds-changed') | Out-Null
    foreach ($f in 'A.vcdbs', 'V.vcdbs') { Set-Content -LiteralPath (Join-Path $tmp "worlds-changed\$f") -Value 'x' }
    Write-Prepared (Join-Path $tmp 'worlds-changed')
    Set-Content -LiteralPath (Join-Path $tmp 'worlds-changed\V.vcdbs') -Value 'another world'
    $r = Run 'ok' (Join-Path $tmp 'out-changed') -worlds (Join-Path $tmp 'worlds-changed')
    Case 'a reused save changed since its preparation: refused' ($r.Code -eq 2 -and $r.Out -like '*V.vcdbs*no server evidence*') "exit $($r.Code)"
    $r = Run 'ok' (Join-Path $tmp 'out-focus') -pauseOnFocus 'true'
    Case 'a bench that pauses when unfocused: refused' ($r.Code -eq 2 -and $r.Out -like '*pauseGameOnLostFocus false*' -and $r.Calls.Count -eq 0) "exit $($r.Code)"

    $r = Run 'paused' (Join-Path $tmp 'out-paused')
    Case 'a session the probe marked as paused: incomplete (exit 1), not waited out' ($r.Code -eq 1 -and $r.Out -like '*the game paused before a session*' -and $r.Seconds -lt 100) ("exit $($r.Code) after {0:0} s" -f $r.Seconds)

    # (SU-0013 O2, R-C) the ground fixture
    $hod = Join-Path $tmp 'mods\hod.zip'; Set-Content -LiteralPath $hod -Value 'hod'
    $hodSha = (Get-FileHash -LiteralPath $hod -Algorithm SHA256).Hash
    $template = Join-Path $tmp 'template'; New-Item -ItemType Directory -Force -Path $template | Out-Null
    Set-Content -LiteralPath (Join-Path $template 'serverconfig.json') -Value '{}'
    $maker = Join-Path $tmp 'maker.sh'
    [IO.File]::WriteAllText($maker, "#!/bin/bash`necho ""args `$* EARTH_CONFIG=`$EARTH_CONFIG EXTRA_MODS=`$EXTRA_MODS"" > ""`$TESTSERVER/maker.txt""`n[ ""`$MAKER_MODE"" = none ] && exit 1`nmkdir -p ""`$TESTSERVER/Saves""; echo world > ""`$TESTSERVER/Saves/earthtest.vcdbs""`n")
    $g = @('-Fixture', 'ground', '-HodZip', $hod, '-HodSha', $hodSha, '-GroundWorldMaker', $maker, '-ServerTemplate', $template)
    New-Item -ItemType Directory -Force (Join-Path $tmp 'worlds-g') | Out-Null
    foreach ($f in 'G.vcdbs', 'V.vcdbs') { Set-Content -LiteralPath (Join-Path $tmp "worlds-g\$f") -Value 'x' }
    Write-Prepared (Join-Path $tmp 'worlds-g') 'G.vcdbs'
    $own = '{"Foo": 1}'
    $r = Run 'ok' (Join-Path $tmp 'out-g') -worlds (Join-Path $tmp 'worlds-g') -fixture $g -config $own
    $open = @($r.Calls | Where-Object { $_ -like 'open *' }); $seen = @($r.Calls | Where-Object { $_ -like 'earthjson *' })
    $after = [IO.File]::ReadAllText((Join-Path $env:RELOAD_STUB_DATA 'ModConfig\earth.json'))
    Case 'the ground fixture: G with Hydrate or Diedrate, the two settings beside the bench''s own while the client runs, its earth.json put back' ($r.Code -eq 0 -and $open.Count -eq 1 -and $open[0] -like 'open earth-reload-g mods 5:*hod.zip' -and
        $seen[0] -like '*"Foo":1*' -and $seen[0] -like '*"ExperimentalGroundColumns":true*' -and $seen[0] -like '*"ExperimentalOreMaps":true*' -and $after -eq $own) "exit $($r.Code); $($open -join ' / '); $($seen -join ' / '); after '$after'"
    if ($r.Code -ne 0) { Write-Host $r.Out }
    $r = Run 'fail' (Join-Path $tmp 'out-gfail') -worlds (Join-Path $tmp 'worlds-g') -fixture $g -config $own
    $after = [IO.File]::ReadAllText((Join-Path $env:RELOAD_STUB_DATA 'ModConfig\earth.json'))
    Case 'the ground fixture, the client failing: exit 2, the bench''s earth.json put back' ($r.Code -eq 2 -and $after -eq $own) "exit $($r.Code); after '$after'"
    $r = Run 'ok' (Join-Path $tmp 'out-gprep') -worlds (Join-Path $tmp 'worlds-gprep') -prepare -fixture $g
    $made = Get-Content -LiteralPath (Join-Path $tmp 'out-gprep\ground-server\maker.txt') -Raw -ErrorAction SilentlyContinue
    $note = @(Get-Content -LiteralPath (Join-Path $tmp 'worlds-gprep\PREPARED.txt') -ErrorAction SilentlyContinue)
    $prep = @($r.Calls | Where-Object { $_ -like 'open prep-ground *' })
    Case 'the ground fixture prepared: the maker with the ground rocks, the two settings and Hydrate or Diedrate; G completed by the client; no earth.json left' ($r.Code -eq 0 -and
        $made -like '*--earth earthRocks=groundcolumns*' -and $made -like '*ExperimentalGroundColumns*true*ExperimentalOreMaps*true*' -and $made -like '*hod.zip*' -and
        $prep.Count -eq 1 -and $prep[0] -like 'open prep-ground mods 5:*' -and ($note | Where-Object { $_ -like 'G.vcdbs sha256 *' }) -and
        -not (Test-Path -LiteralPath (Join-Path $env:RELOAD_STUB_DATA 'ModConfig\earth.json'))) "exit $($r.Code); maker '$made'; $($prep -join ' / ')"
    if ($r.Code -ne 0) { Write-Host $r.Out | Select-Object -Last 30 }
    $env:MAKER_MODE = 'none'
    $r = Run 'ok' (Join-Path $tmp 'out-gnone') -worlds (Join-Path $tmp 'worlds-gnone') -prepare -fixture $g
    Remove-Item Env:MAKER_MODE
    Case 'a ground world maker that makes no world: refused' ($r.Code -eq 2 -and $r.Out -like '*made no ground world*' -and -not (Test-Path (Join-Path $tmp 'worlds-gnone\G.vcdbs'))) "exit $($r.Code)"
    $r = Run 'ok' (Join-Path $tmp 'out-ghod') -worlds (Join-Path $tmp 'worlds-g') -fixture (@($g | Select-Object -First 4) + @('-HodSha', 'NOTTHEPIN') + @($g | Select-Object -Skip 6))
    Case 'a Hydrate or Diedrate that is not the pinned file: refused' ($r.Code -eq 2 -and $r.Out -like '*not the pinned file*' -and $r.Calls.Count -eq 0) "exit $($r.Code)"
    $r = Run 'ok' (Join-Path $tmp 'out-gnog') -fixture $g
    Case 'a ground run without G.vcdbs: refused' ($r.Code -eq 2 -and $r.Out -like '*no G.vcdbs*') "exit $($r.Code)"

    $r = Run 'ok' (Join-Path $tmp 'out-noword') ' '
    Case "no author's word: refused" ($r.Code -eq 2 -and $r.Out -like '*refused*' -and $r.Calls.Count -eq 0) "exit $($r.Code)"
}
finally {
    Remove-Item Env:RELOAD_STUB_DATA, Env:RELOAD_STUB_MODE -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

$bad = @($cases | Where-Object { -not $_ })
Write-Host "$($cases.Count - $bad.Count) of $($cases.Count) cases as expected"
if ($bad.Count -gt 0) { exit 1 }
exit 0
