<#
.SYNOPSIS
(SU-0013 B1, ruler change R2: Earth docs/architecture/target.md 14.13) The bench's same-process reload sequence: one bench
client (devtools\AgentBridge) opens Earth world A, then a vanilla world V, then A again, with tests/HandlerOrderProbe in
session mode writing a server and a client record of each session. tools/Test-SameProcessReload.ps1 then compares two such
runs (the base's, the candidate's).

.DESCRIPTION
The bench takes over the author's screen: it runs only on the author's word, given as -AuthorsWord (who said it and when;
it goes into the manifest). It refuses to start without it.
1. -Worlds: a folder holding the two saves as files A.vcdbs and V.vcdbs. The same folder serves the base's run and the
   candidate's, and is never written: each run copies the saves into the bench's Saves folder under their own names. With
   -PrepareWorlds it makes them first, A as a 1:100 Earth world (play style preset-earth) and V with AgentBridge's
   vanilla test style, each in its own bench start with -EarthMod and the probe in prepare mode (HANDLER_ORDER_PREPARE=1:
   it completes the player's character, so no observed session meets vanilla's character dialog, and records nothing),
   and keeps a world only when the server's probe logs that the server holds the player's character (createCharacter
   true); then copies them into -Worlds (refused if they exist) with PREPARED.txt naming that line and each save's SHA-256.
   Every run, fresh or reused, checks both saves against PREPARED.txt and refuses a save without the server's evidence
   for its own hash (a folder prepared before R2h, a changed save). Prepare once and run the base and the candidate on the
   same -Worlds.
   The whole run sets AGENT_BRIDGE_KEEP_DIALOGS=1: AgentBridge's wait then closes no dialog, in preparation or in a
   measured session.
2. Builds the probe (Release) and zips its modinfo.json and DLL into -Out. Run the base's and the candidate's sequence from
   one tree (only -EarthMod differs), so both use the same probe: the manifest names the probe zip's hash, and
   tools/Test-SameProcessReload.ps1 refuses two runs of different probes.
3. Starts the bench client on A with -EarthMod, Cylinder World, Hydrology and the probe, and the probe's session variables:
   HANDLER_ORDER_SESSIONS=1, HANDLER_ORDER_RELOAD (V, then A), HANDLER_ORDER_STOP=0, the record paths in -Out.
4. Waits until the six records are there (-TimeoutMinutes), or until the probe marks a session as paused before its record
   (handler-order-client-<n>.json.paused: the run fails, nothing is unpaused), then stops the client (AgentBridge saves and
   leaves).
5. Keeps the client's and the server's logs, and log-lines.txt: the lines of Earth's weather, thunder, climate hook and
   seasons and the probe's session lines from client-main.log and server-main.log, without their time stamps, which
   tools/Test-SameProcessReload.ps1 compares; and chat-lines.txt, the chat (the /earthweather replies), which it counts.
6. (SU-0013 O2, R-C) -Fixture ground: the sequence opens G (G.vcdbs in -Worlds) instead of A: the ruler's ground world, as
   level B's (tools/Invoke-Ruler.ps1 -World ground): the Earth tab's rocks "groundcolumns", earth.json's
   ExperimentalGroundColumns and ExperimentalOreMaps on, and the pinned Hydrate or Diedrate (-HodZip, its SHA-256 checked)
   among the mods. The bench's own ModConfig\earth.json gets the two settings for the run and is put back as it was after
   it (also when the run stops early). With -PrepareWorlds, G is made by a headless server (-GroundWorldMaker, default
   tools/run_selftest.sh, in -Out\ground-server with the server templates of -ServerTemplate) and then completed by the
   bench client in prepare mode like A; V as for the default fixture.
Exit 0 when the six records were written, 1 when not (timeout: the records there are kept), 2 when it cannot start (also
when the bench client does not open the world: no wait for records then). tools/Start-ReloadBench.Tests.ps1 runs it against
a stand-in AgentBridge.

.EXAMPLE
powershell -File tools\Start-ReloadBench.ps1 -EarthMod C:\...\earth-2.2.0.zip -Worlds "C:\VS mods\work\su-0013\baselines\reload-worlds-1" -Out "C:\VS mods\work\su-0013\b1\reload-base" -AuthorsWord "the author, 30 Nov 2026 09:00, via the coordinator"
#>
param(
    [Parameter(Mandatory)][string]$EarthMod,
    [Parameter(Mandatory)][string]$Worlds,
    [Parameter(Mandatory)][string]$Out,
    [Parameter(Mandatory)][string]$AuthorsWord,
    [switch]$PrepareWorlds,
    [string]$CwZip = (Join-Path $env:APPDATA 'VintagestoryData\Mods\cylinderworld-1.1.2.zip'),
    [string]$HydroZip = (Join-Path $env:APPDATA 'VintagestoryData\Mods\hydrology-0.6.2.zip'),
    [string]$AgentBridge = 'C:\VS mods\devtools\AgentBridge',
    [int]$TimeoutMinutes = 25,
    # (SU-0013 O2, R-C) the fixture: the default Earth world A, or the ruler's ground world G
    [ValidateSet('default', 'ground')][string]$Fixture = 'default',
    [string]$HodZip = 'C:\VS mods\forks\HydrateOrDiedrate\Releases\hydrateordiedrate_2.5.8.zip',
    [string]$HodSha = 'C99523E96D66FE38DCC87C3C30B4509ED7FCD1C18E1A80BD5DCAEC628CAC6449',
    [string]$GroundWorldMaker,
    [string]$ServerTemplate,
    # (1.23 port) the game the probe builds against, as Run-All and the test projects take it
    [string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' })
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $AuthorsWord.Trim()) { Write-Host 'refused: the bench runs only on the author''s word (-AuthorsWord)'; exit 2 }
foreach ($p in $EarthMod, $CwZip, $HydroZip) { if (-not (Test-Path -LiteralPath $p)) { Write-Host "cannot start: no $p"; exit 2 } }
if ((Test-Path -LiteralPath $Out) -and @(Get-ChildItem -LiteralPath $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty"; exit 2 }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$client = Join-Path $AgentBridge 'tools\client.ps1'
if (-not (Test-Path -LiteralPath $client)) { Write-Host "cannot start: no $client"; exit 2 }
. (Join-Path $AgentBridge 'tools\bench.ps1')   # $BenchData, the bench's data folder
$saves = Join-Path $BenchData 'Saves'
# (R2h, Codex's fifth G4 review) AgentBridge's wait (client.ps1 calls it) closes every open dialog until the server answers,
# the character dialog among them, unconfirmed: it would race the probe's confirmation while the worlds are prepared, and
# hide the dialog in a measured session. AGENT_BRIDGE_KEEP_DIALOGS=1 (AgentBridge dc15ff2) leaves them alone, for this run
# only (the variable lives in this process).
$env:AGENT_BRIDGE_KEEP_DIALOGS = '1'
# (R2i, Codex's sixth G4 review) with no dialog closed for it, nothing may pause the game on its own at start. In vanilla
# 1.22.7 only two dialogs pause a single player game there: the character dialog (CharacterSystem.Event_PlayerJoin; the
# prepared worlds hold the character) and the escape menu opened when the window is not focused (ClientSystemStartup,
# only with pauseGameOnLostFocus, required false here). The first-launch help is a slide-in hint (ClientSystemIntroMenu;
# its dialog opens only on a held key); the remapping and story-generation-failed dialogs open without pausing.
# AgentBridge's /close-dialogs did not log what it closed, so earlier runs cannot name more. Any other pause the probe
# marks and the run fails; nothing is closed or unpaused.
$settingsPath = Join-Path $BenchData 'clientsettings.json'
$pauseOnFocus = try { (Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json).boolSettings.pauseGameOnLostFocus } catch { $null }
if ($pauseOnFocus -ne $false) { Write-Host "cannot start: the bench's $settingsPath must hold pauseGameOnLostFocus false (it holds '$pauseOnFocus')"; exit 2 }
$worldA = 'earth-reload-a'; $worldV = 'earth-reload-v'; $fileA = 'A.vcdbs'
$ground = $Fixture -eq 'ground'
if ($ground) {
    $worldA = 'earth-reload-g'; $fileA = 'G.vcdbs'
    if (-not (Test-Path -LiteralPath $HodZip)) { Write-Host "cannot start: no $HodZip (the ground world's Hydrate or Diedrate)"; exit 2 }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $HodZip).Hash -ne $HodSha) { Write-Host "cannot start: $HodZip is not the pinned file (SHA-256 $HodSha)"; exit 2 }
}
# (R-C) the ground world's two earth.json settings, in the bench's own config for a run, put back after it
$benchConfig = Join-Path $BenchData 'ModConfig\earth.json'
$script:savedConfig = $null; $script:configSet = $false
function Set-GroundConfig {
    if (-not $ground) { return }
    $script:savedConfig = if (Test-Path -LiteralPath $benchConfig) { [IO.File]::ReadAllText($benchConfig) } else { $null }
    $c = if ($script:savedConfig) { $script:savedConfig | ConvertFrom-Json } else { [pscustomobject]@{} }
    foreach ($k in 'ExperimentalGroundColumns', 'ExperimentalOreMaps') { $c | Add-Member -NotePropertyName $k -NotePropertyValue $true -Force }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $benchConfig) | Out-Null
    [IO.File]::WriteAllText($benchConfig, ($c | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
    $script:configSet = $true
}
function Restore-GroundConfig {
    if (-not $script:configSet) { return }
    if ($null -eq $script:savedConfig) { Remove-Item -LiteralPath $benchConfig -ErrorAction SilentlyContinue }
    else { [IO.File]::WriteAllText($benchConfig, $script:savedConfig, (New-Object Text.UTF8Encoding $false)) }
    $script:configSet = $false
}
# (R-C) everything after this point runs inside one try: an exit anywhere puts the bench's earth.json back
try {

# the probe, built from this tree
& dotnet build (Join-Path $repo 'tests\HandlerOrderProbe\HandlerOrderProbe.csproj') -c Release -v quiet -nologo "-p:VintageStoryPath=$VintageStoryPath"
if ($LASTEXITCODE -ne 0) { Write-Host 'cannot start: the probe did not build'; exit 2 }
$probeZip = Join-Path $Out 'earthhandlerorderprobe.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open($probeZip, 'Create')
try {
    # (R2e) each entry's time fixed, so the zip's hash, which the manifest records and the checker requires equal in the
    # base's and the candidate's run, depends on the probe's bytes only, not on when it was last built
    foreach ($e in @(@('tests\HandlerOrderProbe\modinfo.json', 'modinfo.json'), @('tests\HandlerOrderProbe\bin\Release\net8.0\HandlerOrderProbe.dll', 'HandlerOrderProbe.dll'))) {
        $entry = $z.CreateEntry($e[1], [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $bytes = [IO.File]::ReadAllBytes((Join-Path $repo $e[0]))
        $s = $entry.Open()
        try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
    }
}
finally { $z.Dispose() }
$mods = @($EarthMod, $CwZip, $HydroZip, $probeZip)
if ($ground) { $mods += $HodZip }

# The bench client, run in this process (& $client), not through powershell -File: -File passes an array as separate
# words, and client.ps1's [string[]]$Mods would not bind (Codex, G4 of B1). client.ps1 and game.ps1 report a failure by
# throwing; a client that did not open its world stops the run here (exit 2), before any wait for records. A new world may
# outlast game.ps1's 180 s: -WaitMore gives it longer.
function Invoke-BenchClient([hashtable]$a, [string]$what, [int]$WaitMore = 0) {
    try { & $client @a | ForEach-Object { Write-Host "  client: $_" } }
    catch {
        $err = $_.Exception.Message
        if ($WaitMore -gt 0 -and $err -match 'within \d+ s') {
            try { & (Join-Path $AgentBridge 'tools\game.ps1') wait $WaitMore | Out-Null; return }
            catch { $err = $_.Exception.Message }
        }
        Write-Host "cannot start: the bench client did not $what ($err)"
        try { & $client -Stop | Out-Null } catch { }
        exit 2
    }
}

if ($PrepareWorlds) {
    if ((Test-Path -LiteralPath (Join-Path $Worlds $fileA)) -or (Test-Path -LiteralPath (Join-Path $Worlds 'V.vcdbs'))) { Write-Host "refused: $Worlds already holds the worlds (never replaced)"; exit 2 }
    New-Item -ItemType Directory -Force -Path $Worlds | Out-Null
    # (R2g, Codex's fourth G4 review) each world's player completed here, before any observed session: the probe in prepare
    # mode (HANDLER_ORDER_PREPARE=1, records nothing) confirms vanilla's character dialog, the bench saves the world. A
    # world is kept only on the server's line that it holds the player's character (R2h); the client's line is not evidence.
    $env:HANDLER_ORDER_PREPARE = '1'
    $prepared = New-Object System.Collections.Generic.List[string]
    $first = if ($ground) { @{ Name = 'prep-ground'; Style = $null; File = 'G.vcdbs' } } else { @{ Name = 'prep-earth'; Style = 'preset-earth'; File = 'A.vcdbs' } }
    foreach ($w in @($first, @{ Name = 'prep-vanilla'; Style = 'agentbridge-test'; File = 'V.vcdbs' })) {
        Remove-Item -LiteralPath (Join-Path $saves "$($w.Name).vcdbs") -ErrorAction SilentlyContinue
        # the evidence must be this start's: no line of an earlier start may count
        foreach ($log in 'server-main.log', 'client-main.log') { Remove-Item -LiteralPath (Join-Path $BenchData "Logs\$log") -ErrorAction SilentlyContinue }
        $prepMods = @($EarthMod, $CwZip, $HydroZip, $probeZip)
        $open = @{ World = $w.Name; PlayStyle = $w.Style; Mods = $prepMods }
        if ($w.File -eq 'G.vcdbs') {
            # (R-C) the ground world made by a headless server as level B's (run_selftest.sh: the Earth tab's rocks
            # "groundcolumns", the two earth.json settings, Hydrate or Diedrate), then opened by the bench client
            $maker = if ($GroundWorldMaker) { $GroundWorldMaker } else { Join-Path $PSScriptRoot 'run_selftest.sh' }
            $template = if ($ServerTemplate) { $ServerTemplate } else {
                @((Join-Path $repo 'testserver'), (Join-Path (Split-Path -Parent ((& git -C $repo rev-parse --path-format=absolute --git-common-dir) -replace '/', '\')) 'testserver')) |
                    Where-Object { Test-Path -LiteralPath (Join-Path $_ 'serverconfig.json') } | Select-Object -First 1 }
            if (-not $template) { Write-Host 'cannot start: no server template (serverconfig.json) for the ground world'; exit 2 }
            $ts = Join-Path $Out 'ground-server'
            New-Item -ItemType Directory -Force -Path $ts | Out-Null
            Get-ChildItem -LiteralPath $template -Filter '*.json' | Copy-Item -Destination $ts
            $env:TESTSERVER = $ts; $env:EARTH_ZIP = $EarthMod; $env:CW_ZIP = $CwZip; $env:HYDRO_ZIP = $HydroZip; $env:EXTRA_MODS = $HodZip
            $env:EARTH_CONFIG = '{"ExperimentalGroundColumns": true, "ExperimentalOreMaps": true}'
            # Git's bash (the bash on PATH may be WSL's)
            $gitDir = Split-Path -Parent (Get-Command git).Source
            $gitBash = @((Join-Path (Split-Path -Parent $gitDir) 'bin\bash.exe'), (Join-Path (Split-Path -Parent (Split-Path -Parent $gitDir)) 'bin\bash.exe'), (Join-Path $gitDir 'bash.exe')) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
            if (-not $gitBash) { Write-Host "cannot start: no Git bash beside $gitDir"; exit 2 }
            & $gitBash $maker --earth 'earthRocks=groundcolumns' 2>&1 | Set-Content -LiteralPath (Join-Path $Out 'ground-server.log') -Encoding utf8
            foreach ($v in 'TESTSERVER', 'EARTH_ZIP', 'CW_ZIP', 'HYDRO_ZIP', 'EXTRA_MODS', 'EARTH_CONFIG') { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
            # the data store's heights are linked into the server's folder (a junction): unlinked, never deleted through
            $junction = Join-Path $ts 'ModData\earth\glo90'
            if (Test-Path -LiteralPath $junction) { & cmd /c rmdir "$junction" | Out-Null }
            $made = Join-Path $ts 'Saves\earthtest.vcdbs'
            if (-not (Test-Path -LiteralPath $made)) { Write-Host "cannot start: the headless server made no ground world ($made; log ground-server.log)"; exit 2 }
            Copy-Item -LiteralPath $made -Destination (Join-Path $saves "$($w.Name).vcdbs")
            $open = @{ World = $w.Name; Mods = $prepMods + $HodZip }
            Set-GroundConfig
        }
        Invoke-BenchClient $open "make the world $($w.Name)" -WaitMore 420
        # (R2h, Codex's fifth G4 review) the evidence is the server's own: its probe logs when the server holds the player's
        # completed character (createCharacter true, the flag that keeps the dialog shut in later sessions); the client's
        # line says only what the client did
        $line = $null; $none = $null
        for ($i = 0; $i -lt 150 -and -not $line -and -not $none; $i++) {
            Start-Sleep -Seconds 1
            $server = @(Get-Content -LiteralPath (Join-Path $BenchData 'Logs\server-main.log') -Encoding utf8 -ErrorAction SilentlyContinue)
            $line = $server | Where-Object { $_ -match 'HANDLERORDER prepare: the server holds the character of .+ \(createCharacter true\)' } | Select-Object -Last 1
            $none = $server | Where-Object { $_ -match 'HANDLERORDER prepare: the server holds no character' } | Select-Object -Last 1
        }
        $clientLine = Get-Content -LiteralPath (Join-Path $BenchData 'Logs\client-main.log') -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match 'HANDLERORDER prepare: ' } | Select-Object -Last 1
        Invoke-BenchClient @{ Stop = $true } 'stop'
        Restore-GroundConfig
        if (-not $line) { Write-Host "cannot start: the server does not hold $($w.Name)'s character (no 'the server holds the character' line in the server log; client: '$clientLine')"; exit 2 }
        if (-not (Test-Path -LiteralPath (Join-Path $saves "$($w.Name).vcdbs"))) { Write-Host "cannot start: the bench saved no $($w.Name).vcdbs"; exit 2 }
        Copy-Item -LiteralPath (Join-Path $saves "$($w.Name).vcdbs") -Destination (Join-Path $Worlds $w.File)
        # (R2i) the line names the save's own hash, so a reused folder is checked against the saves it holds
        $sha = (Get-FileHash -LiteralPath (Join-Path $Worlds $w.File) -Algorithm SHA256).Hash
        $prepared.Add("$($w.File) sha256 $($sha): server: $($line -replace '^\S+ \S+ \[[^\]]+\] ', ''); client: $($clientLine -replace '^\S+ \S+ \[[^\]]+\] ', '')")
    }
    Remove-Item Env:HANDLER_ORDER_PREPARE -ErrorAction SilentlyContinue
    $prepared | Set-Content -LiteralPath (Join-Path $Worlds 'PREPARED.txt') -Encoding utf8
    Get-ChildItem -LiteralPath $Worlds -Filter *.vcdbs | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $(Split-Path -Leaf $_.Path)" } | Set-Content -LiteralPath (Join-Path $Worlds 'SHA256SUMS') -Encoding ascii
}
foreach ($f in $fileA, 'V.vcdbs') { if (-not (Test-Path -LiteralPath (Join-Path $Worlds $f))) { Write-Host "cannot start: no $f in $Worlds (-PrepareWorlds makes them)"; exit 2 } }
# (R2i, Codex's sixth G4 review) the server's evidence of each save, checked on every run, fresh or reused: PREPARED.txt names
# each save's SHA-256 beside the server's line that it held the player's character. A folder prepared before R2h (the
# client's line only), a save changed since, or a line without the server's evidence is refused: prepare afresh.
$prepFile = Join-Path $Worlds 'PREPARED.txt'
$prepLines = @(if (Test-Path -LiteralPath $prepFile) { Get-Content -LiteralPath $prepFile -Encoding utf8 })
foreach ($f in $fileA, 'V.vcdbs') {
    $sha = (Get-FileHash -LiteralPath (Join-Path $Worlds $f) -Algorithm SHA256).Hash
    $ok = $prepLines | Where-Object { $_ -match ('^' + [regex]::Escape($f) + ' sha256 ' + $sha + ': server: HANDLERORDER prepare: the server holds the character of .+ \(createCharacter true\)') }
    if (-not $ok) { Write-Host "cannot start: $f in $Worlds has no server evidence of its player's character for this save (PREPARED.txt; prepare afresh with -PrepareWorlds into a new folder)"; exit 2 }
}
Copy-Item -LiteralPath (Join-Path $Worlds $fileA) -Destination (Join-Path $saves "$worldA.vcdbs") -Force
Copy-Item -LiteralPath (Join-Path $Worlds 'V.vcdbs') -Destination (Join-Path $saves "$worldV.vcdbs") -Force

$runId = [Guid]::NewGuid().ToString('N')
$env:HANDLER_ORDER_SESSIONS = '1'
$env:HANDLER_ORDER_RELOAD = (Join-Path $saves "$worldV.vcdbs") + ';' + (Join-Path $saves "$worldA.vcdbs")
$env:HANDLER_ORDER_STOP = '0'
$env:HANDLER_ORDER_RUN_ID = $runId
$env:HANDLER_ORDER_OUT = Join-Path $Out 'handler-order.json'
$env:HANDLER_ORDER_CLIENT_OUT = Join-Path $Out 'handler-order-client.json'
@(
    "reload bench run $runId, $(Get-Date -Format s)"
    "author's word: $AuthorsWord"
    "earth mod $EarthMod sha256 $((Get-FileHash -LiteralPath $EarthMod -Algorithm SHA256).Hash)"
    "worlds $Worlds"
    "fixture $Fixture ($fileA)$(if ($ground) { "; hydrate or diedrate $HodSha $HodZip; earth.json ExperimentalGroundColumns, ExperimentalOreMaps" })"
    "probe zip sha256 $((Get-FileHash -LiteralPath $probeZip -Algorithm SHA256).Hash)"
) | Set-Content -LiteralPath (Join-Path $Out 'manifest.txt') -Encoding utf8

Set-GroundConfig
Invoke-BenchClient @{ World = $worldA; Mods = $mods } "open $worldA"
$want = @(1, 2, 3 | ForEach-Object { "handler-order-$_.json"; "handler-order-client-$_.json" })
$deadline = (Get-Date).AddMinutes($TimeoutMinutes)
do {
    Start-Sleep -Seconds 10
    $have = @($want | Where-Object { Test-Path -LiteralPath (Join-Path $Out $_) })
    # (R2g) a session the probe marked as paused writes no record: stop waiting
    $paused = @(Get-ChildItem -LiteralPath $Out -Filter '*.paused' -ErrorAction SilentlyContinue)
} while ($have.Count -lt $want.Count -and $paused.Count -eq 0 -and (Get-Date) -lt $deadline)
try { & $client -Stop | ForEach-Object { Write-Host "  client: $_" } } catch { Write-Host "warning: the bench client did not stop cleanly ($($_.Exception.Message))" }
Restore-GroundConfig

foreach ($log in 'client-main.log', 'server-main.log', 'client-chat.log') {
    $src = Join-Path $BenchData "Logs\$log"
    if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $Out $log) }
}
$pattern = 'Earth weather|Earth thunder|climate hook|EarthClimateHooks|[Ss]eason|HANDLERORDER session'
$keep = { param($log) $p = Join-Path $Out $log; if (Test-Path -LiteralPath $p) { Get-Content -LiteralPath $p -Encoding utf8 | Where-Object { $_ -match $pattern } | ForEach-Object { "$log`t" + ($_ -replace '^\S+ \S+ \[[^\]]+\] ', '') } } }
# the logs' lines, compared verbatim (ms numberless); the chat's apart (R2d, Codex's second G4 review): /earthweather's reply
# describes the weather at the moment the command ran, which moves with how long the world took to load, so the checker
# counts the replies and compares the seasons line at a fixed date in the records' state instead
@(& $keep 'client-main.log'; & $keep 'server-main.log') | Set-Content -LiteralPath (Join-Path $Out 'log-lines.txt') -Encoding utf8
$chat = Join-Path $Out 'client-chat.log'
@(if (Test-Path -LiteralPath $chat) { Get-Content -LiteralPath $chat -Encoding utf8 | ForEach-Object { $_ -replace '^\S+ \S+ \[[^\]]+\] ', '' } }) | Set-Content -LiteralPath (Join-Path $Out 'chat-lines.txt') -Encoding utf8
Write-Host "records: $($have.Count) of 6 in $Out"
if ($paused.Count -gt 0) { $paused | ForEach-Object { Write-Host "paused: $((Get-Content -LiteralPath $_.FullName -Raw).Trim())" }; Write-Host "RESULT incomplete: the game paused before a session's record ($($paused.Name -join ', '))"; exit 1 }
if ($have.Count -lt 6) { Write-Host "RESULT incomplete: missing $(@($want | Where-Object { $_ -notin $have }) -join ', ')"; exit 1 }
Write-Host 'RESULT six records written; compare with tools\Test-SameProcessReload.ps1'
exit 0
}
finally { Restore-GroundConfig }
