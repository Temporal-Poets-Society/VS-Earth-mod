<#
.SYNOPSIS
Checks tools/Test-PatchOrder.ps1's rules on records made up here in the probe's format (tests/HandlerOrderProbe 4), with
-Existing: no server, no game. Exit 0 when every case gives the expected exit code and message.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'Test-PatchOrder.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('patch-order-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
$checks = 0; $failures = 0
$links = @()
# a made-up candidate: a mod folder whose EarthMap.dll is some bytes; the records name its SHA-256 unless told otherwise
$mod = Join-Path $work 'mod'
New-Item -ItemType Directory -Force $mod | Out-Null
[IO.File]::WriteAllBytes((Join-Path $mod 'EarthMap.dll'), [byte[]](1..64))
$modSha = (Get-FileHash (Join-Path $mod 'EarthMap.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
function Check([bool]$ok, [string]$what) { $script:checks++; if (-not $ok) { $script:failures++; Write-Host "FAIL $what" } }

# a record: the purpose targets of each start, with run orders unless told otherwise
function New-Record([string]$side, [string[]]$extraOwners, [switch]$NoRunOrder, [switch]$RunOrderError, [switch]$Swapped, [string]$Dll = $script:modSha, [string]$ProbeVersion = '0.0.3') {
    function Row([string]$target, [object[]]$prefixes) {
        $row = [ordered]@{ target = $target; prefixes = @($prefixes | ForEach-Object { [ordered]@{ owner = $_[0]; priority = 400; index = $_[2]; method = $_[1] } }) }
        $order = @($prefixes | Sort-Object { $_[2] } | ForEach-Object { "$($_[0]) $($_[1])" })
        if ($Swapped -and $order.Count -gt 1) { $order = @($order[1], $order[0]) + @($order | Select-Object -Skip 2) }
        if ($RunOrderError) { $row.prefixesRunOrderError = 'Harmony has no HarmonyLib.PatchSorter' }
        elseif (-not $NoRunOrder) { $row.prefixesRunOrder = $order }
        return $row
    }
    $rows = @(
        (Row 'Vintagestory.GameContent.WeatherSystemBase.GetRainCloudness(ClimateCondition, Double, Double, Double)' @(@('cylinderworld.rain', 'CylinderWorld.SeamRainPatch.Fold', 0), @('earth.weather', 'EarthMap.EarthWeather.RainCloudnessSkipPrefix', 1)))
    )
    $rows += [ordered]@{ target = 'Vintagestory.ServerMods.WgenTreeSupplier.LoadTrees()';
        postfixes = @([ordered]@{ owner = 'earth'; priority = 400; index = 0; method = 'EarthMap.EarthTrees.LoadedTreesPostfix' });
        postfixesRunOrder = @('earth EarthMap.EarthTrees.LoadedTreesPostfix') }
    foreach ($o in $extraOwners) {
        switch ($o) {
            'earth.regionalores' { $rows += Row 'Vintagestory.ServerMods.GenDeposits.reloadWorldGen()' @(@('earth.regionalgeology', 'EarthMap.EarthGeology.AfterDepositReload', 0), @('earth.regionalores', 'EarthMap.EarthOres.AfterReload', 1)) }
            'earth.regionalfauna' { $rows += Row 'Vintagestory.ServerMods.GenCreatures.CanSpawnAtPosition(IBlockAccessor, EntityProperties, BlockPos, BaseSpawnConditions)' @(@('earth', 'EarthMap.EarthPlacement.CanSpawnPrefix', 0), @('earth.regionalfauna', 'EarthMap.EarthFaunaSystem.CanSpawnPrefix', 1)) }
            'earth.seasontint' { $rows += Row 'Vintagestory.Client.NoObf.ShaderRegistry.LoadShaderProgram(ShaderProgram, Boolean)' @(,@('earth.seasontint', 'EarthMap.SeasonTintAltitude.Loaded', 0)) }
        }
    }
    [ordered]@{
        probe = 'tests/HandlerOrderProbe 4'; side = $side; runId = 'made-up'; game = '1.22.7'; earthDllSha256 = $Dll
        mods = @([ordered]@{ id = 'earth'; version = '2.2.0' }, [ordered]@{ id = 'cylinderworld'; version = '1.1.2' }, [ordered]@{ id = 'earthhandlerorderprobe'; version = $ProbeVersion })
        modSystems = @([ordered]@{ order = 0.05; type = 'EarthMap.EarthMapSystem' }, [ordered]@{ order = 0.06; type = 'EarthMap.EarthWeather' })
        harmony = $rows
    }
}
function Save($record, [string]$path) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [IO.File]::WriteAllText($path, ($record | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
}
function New-Set([string]$name, [hashtable]$opt = @{}) {
    $dir = Join-Path $work $name
    $o = @{ NoRunOrder = [bool]$opt.NoRunOrder; RunOrderError = [bool]$opt.RunOrderError; Swapped = [bool]$opt.Swapped }
    $dll = if ($opt.ContainsKey('Dll')) { $opt.Dll } else { $modSha }
    Save (New-Record 'server' @() @o -Dll $dll) (Join-Path $dir 'default\handler-order.json')
    $oresOwners = if ($opt.NoOres) { @() } else { @('earth.regionalores') }
    Save (New-Record 'server' $oresOwners) (Join-Path $dir 'ores\handler-order.json')
    Save (New-Record 'server' @('earth.regionalfauna')) (Join-Path $dir 'fauna\handler-order.json')
    if (-not $opt.NoClient) { Save (New-Record 'client' @('earth.seasontint')) (Join-Path $dir 'client\handler-order-client.json') }
    return $dir
}
function Run([string]$name, [string[]]$more, [string]$out = (Join-Path $work ("out-" + $name))) {
    $text = & powershell -NoProfile -ExecutionPolicy Bypass -File $script -EarthMod $mod -Out $out @more 2>&1 | Out-String
    return [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text; Out = $out }
}

try {
    $baselines = Join-Path $work 'baselines'
    $full = New-Set 'full'
    # 1. the full set records a baseline and passes
    $r = Run 'record' @('-Existing', $full, '-Record', 'fx', '-BaselineRoot', $baselines)
    Check ($r.Code -eq 0 -and $r.Text -match 'RESULT PASS') "the full set records and passes (exit $($r.Code)): $($r.Text)"
    $dest = Join-Path $baselines 'patch-order-fx'
    Check (@(Get-ChildItem $dest -Filter 'patch-order-*.txt').Count -eq 4 -and (Test-Path (Join-Path $dest 'SHA256SUMS'))) 'the baseline holds four files and SHA256SUMS'
    # 2. the same set compares equal
    $r = Run 'same' @('-Existing', $full, '-Reference', $dest)
    Check ($r.Code -eq 0 -and $r.Text -match 'same as the reference') "the same records compare equal (exit $($r.Code))"
    # V-R-Trees: exact bridge pair; owner, target, kind, priority and slot stay pinned.
    foreach ($fault in 'bridge', 'owner', 'target', 'kind', 'priority', 'slot', 'unrelated') {
        $changed = New-Set "tree-$fault"
        $file = Join-Path $changed 'default\handler-order.json'
        $rec = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
        $tree = @($rec.harmony | Where-Object { $_.target -ceq 'Vintagestory.ServerMods.WgenTreeSupplier.LoadTrees()' })[0]
        $tree.postfixes[0].method = 'EarthMap.PatchVanilla.LoadedTreesPostfix'
        $tree.postfixesRunOrder[0] = 'earth EarthMap.PatchVanilla.LoadedTreesPostfix'
        switch ($fault) {
            owner { $tree.postfixes[0].owner = 'earth.other'; $tree.postfixesRunOrder[0] = 'earth.other EarthMap.PatchVanilla.LoadedTreesPostfix' }
            target { $tree.target = 'Vintagestory.ServerMods.WgenTreeSupplier.Other()' }
            kind { $tree | Add-Member prefixes $tree.postfixes; $tree | Add-Member prefixesRunOrder $tree.postfixesRunOrder; $tree.postfixes = @(); $tree.postfixesRunOrder = @() }
            priority { $tree.postfixes[0].priority = 399 }
            slot { $tree.postfixes[0].index = 1 }
            unrelated { $tree.postfixes[0].method = 'EarthMap.PatchVanilla.FruitTreePrefix'; $tree.postfixesRunOrder[0] = 'earth EarthMap.PatchVanilla.FruitTreePrefix' }
        }
        Save $rec $file
        $r = Run "tree-$fault" @('-Existing', $changed, '-Reference', $dest)
        $expected = if ($fault -eq 'bridge') { 0 } else { 1 }
        Check ($r.Code -eq $expected) "tree bridge $fault`: exit $($r.Code), expected $expected $($r.Text)"
    }
    # 2b. the probe's own version is not compared (it measures, it is not measured); another mod's version is
    $probeNew = Join-Path $work 'probenew\handler-order-client.json'
    Save (New-Record 'client' @('earth.seasontint') -ProbeVersion '0.0.9') $probeNew
    $r = Run 'probenew' @('-Existing', $full, '-ClientRecord', $probeNew, '-Reference', $dest)
    Check ($r.Code -eq 0 -and $r.Text -match 'start client: same as the reference') "another probe version compares equal (exit $($r.Code)): $($r.Text)"
    # 3. a partial run is never a success: no client record
    $noClient = New-Set 'noclient' @{ NoClient = $true }
    $r = Run 'partial' @('-Existing', $noClient, '-Reference', $dest)
    Check ($r.Code -eq 3 -and $r.Text -match 'RESULT PARTIAL: not covered client') "no client record: PARTIAL, exit 3 (exit $($r.Code)): $($r.Text)"
    # 3b. narrowed starts: PARTIAL too
    $r = Run 'narrow' @('-Existing', $full, '-Starts', 'default', '-Reference', $dest)
    Check ($r.Code -eq 3 -and $r.Text -match 'not covered ores, fauna') "only the default start: PARTIAL, exit 3 (exit $($r.Code))"
    # 3c. the server starts recorded first, the client added later; a file is never replaced
    $later = Join-Path $baselines 'patch-order-later'
    $r = Run 'record-servers' @('-Existing', $noClient, '-Record', 'later', '-BaselineRoot', $baselines)
    Check ($r.Code -eq 3 -and @(Get-ChildItem $later -Filter 'patch-order-*.txt').Count -eq 3) "the server starts recorded alone: three files, PARTIAL (exit $($r.Code))"
    $r = Run 'record-client' @('-Existing', $full, '-Starts', ' ', '-ClientRecord', (Join-Path $full 'client\handler-order-client.json'), '-Record', 'later', '-BaselineRoot', $baselines)
    Check (@(Get-ChildItem $later -Filter 'patch-order-*.txt').Count -eq 4 -and (Get-Content (Join-Path $later 'SHA256SUMS')).Count -eq 4) "the client added later: four files, four sums (exit $($r.Code)): $($r.Text)"
    $r = Run 'record-again' @('-Existing', $full, '-Record', 'later', '-BaselineRoot', $baselines)
    Check ($r.Code -eq 1 -and $r.Text -match 'never replaced') "recording over a baseline's files is refused (exit $($r.Code))"
    # 4. a record without run orders is rejected, no fallback
    $old = New-Set 'norunorder' @{ NoRunOrder = $true }
    $r = Run 'norunorder' @('-Existing', $old)
    Check ($r.Code -eq 1 -and $r.Text -match 'no run order') "a record without run orders fails (exit $($r.Code)): $($r.Text)"
    # 5. a record whose probe could not read the run order is rejected
    $err = New-Set 'runordererror' @{ RunOrderError = $true }
    $r = Run 'runordererror' @('-Existing', $err)
    Check ($r.Code -eq 1 -and $r.Text -match 'could not read') "a run order error fails (exit $($r.Code))"
    # 6. a start that did not turn its feature on fails
    $noOres = New-Set 'noores' @{ NoOres = $true }
    $r = Run 'noores' @('-Existing', $noOres)
    Check ($r.Code -eq 1 -and $r.Text -match 'did not turn on') "the ores start without earth.regionalores fails (exit $($r.Code))"
    # 7. another run order fails the comparison and shows both lines
    $swapped = New-Set 'swapped' @{ Swapped = $true }
    $r = Run 'swapped' @('-Existing', $swapped, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'differs from the reference' -and $r.Text -match 'reference: patch' -and $r.Text -match 'candidate: patch') "a swapped run order fails with both lines (exit $($r.Code))"
    # 7b. (SU-0013 B2, target.md 19) declared order changes: only the declared doubles may differ, the order may not
    function Set-Systems([string]$dir, [object[]]$systems) {
        foreach ($f in Get-ChildItem -LiteralPath $dir -Recurse -Filter 'handler-order*.json') {
            $j = Get-Content -LiteralPath $f.FullName -Raw -Encoding utf8 | ConvertFrom-Json
            $j.modSystems = @($systems | ForEach-Object { [ordered]@{ order = $_[0]; type = $_[1] } })
            Save $j $f.FullName
        }
    }
    $declaredFile = Join-Path $work 'declared.txt'
    [IO.File]::WriteAllText($declaredFile, "# made up`nEarthMap.EarthWeather 0.06 0.060001`n")
    $moved = New-Set 'declared-good'; Set-Systems $moved @(@(0.05, 'EarthMap.EarthMapSystem'), @(0.060001, 'EarthMap.EarthWeather'))
    $r = Run 'declared-good' @('-Existing', $moved, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 0 -and $r.Text -match 'all 1 applied in at least one start' -and $r.Text -match 'RESULT PASS') "the declared change made: passes (exit $($r.Code)): $($r.Text)"
    $r = Run 'declared-without' @('-Existing', $moved, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'candidate: system 0.060001 EarthMap.EarthWeather') "plant: the changed double without its declaration fails (exit $($r.Code))"
    $r = Run 'declared-notmade' @('-Existing', $full, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'candidate: system 0.06 EarthMap.EarthWeather') "plant: the declared change not made fails (exit $($r.Code))"
    $other = New-Set 'declared-other'; Set-Systems $other @(@(0.05, 'EarthMap.EarthMapSystem'), @(0.060002, 'EarthMap.EarthWeather'))
    $r = Run 'declared-other' @('-Existing', $other, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'candidate: system 0.060002') "plant: another double than the declared one fails (exit $($r.Code))"
    $swappedSystems = New-Set 'declared-swapped'; Set-Systems $swappedSystems @(@(0.060001, 'EarthMap.EarthWeather'), @(0.05, 'EarthMap.EarthMapSystem'))
    $r = Run 'declared-swapped' @('-Existing', $swappedSystems, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'differs from the reference') "plant: the declared double with the systems swapped fails (exit $($r.Code))"
    [IO.File]::WriteAllText($declaredFile, "EarthMap.EarthWeather 0.07 0.070001`nEarthMap.Nope 0.1 0.100001`n")
    $r = Run 'declared-wrongold' @('-Existing', $moved, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'EarthMap.EarthWeather: the reference of default has 0.06, not 0.07' -and $r.Text -notmatch 'RESULT PASS') "plant: a declared old double or system the reference lacks fails (exit $($r.Code)): $($r.Text)"
    [IO.File]::WriteAllText($declaredFile, "EarthMap.EarthWeather 0.06 0.060001`nEarthMap.Nope 0.1 0.100001`n")
    $r = Run 'declared-unseen' @('-Existing', $moved, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'declared order changes for EarthMap.Nope: in no compared start') "plant: a declared system no start holds fails (exit $($r.Code)): $($r.Text)"
    [IO.File]::WriteAllText($declaredFile, "EarthMap.EarthWeather 0.06`n")
    $r = Run 'declared-bad' @('-Existing', $moved, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 2 -and $r.Text -match "not 'type old new'") "plant: a declared line without its new double is refused (exit $($r.Code))"
    $r = Run 'declared-record' @('-Existing', $moved, '-Record', 'declared', '-BaselineRoot', $baselines, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 2 -and $r.Text -match 'refused: -DeclaredOrders needs a -Reference') "declared orders with -Record are refused (exit $($r.Code))"
    # (Gemini's review of B2-R0) without a -Reference nothing would be compared: refused; and non-finite, no-op, twice-declared lines
    $r = Run 'declared-noref' @('-Existing', $moved, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 2 -and $r.Text -match 'refused: -DeclaredOrders needs a -Reference') "declared orders without -Reference are refused (exit $($r.Code))"
    foreach ($bad in @("EarthMap.EarthWeather 0.06 NaN", "EarthMap.EarthWeather 0.06 Infinity", "EarthMap.EarthWeather 0.06 0.06", "EarthMap.EarthWeather 0.06 0.060001`nEarthMap.EarthWeather 0.060001 0.06")) {
        [IO.File]::WriteAllText($declaredFile, "$bad`n")
        $r = Run 'declared-badline' @('-Existing', $moved, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
        Check ($r.Code -eq 2 -and $r.Text -match 'finite and differ|declared twice') "plant: '$($bad -replace "`n", ' / ')' is refused (exit $($r.Code))"
    }
    # 7c. (SU-0013 B2-Probe) a system declared "moved" left Earth for a test mod: gone or still there at its old double passes
    [IO.File]::WriteAllText($declaredFile, "EarthMap.EarthWeather 0.06 moved`n")
    $gone = New-Set 'moved-gone'; Set-Systems $gone @(,@(0.05, 'EarthMap.EarthMapSystem'))
    $r = Run 'moved-gone' @('-Existing', $gone, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 0 -and $r.Text -match 'all 1 applied in at least one start') "a moved system gone: passes (exit $($r.Code)): $($r.Text)"
    $r = Run 'moved-kept' @('-Existing', $full, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 0) "a moved system still there at its old double: passes (exit $($r.Code)): $($r.Text)"
    $r = Run 'moved-undeclared' @('-Existing', $gone, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'reference: system 0.06 EarthMap.EarthWeather') "plant: a system gone without its declaration fails (exit $($r.Code))"
    $r = Run 'moved-other' @('-Existing', $other, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'candidate: system 0.060002') "plant: a moved system still there at another double fails (exit $($r.Code))"
    [IO.File]::WriteAllText($declaredFile, "EarthMap.EarthWeather 0.07 moved`n")
    $r = Run 'moved-wrongold' @('-Existing', $gone, '-Reference', $dest, '-DeclaredOrders', $declaredFile)
    Check ($r.Code -eq 1 -and $r.Text -match 'the reference of default has 0.06, not 0.07') "plant: a moved system at another old double fails (exit $($r.Code))"
    # 9. (Codex's second and third reviews, bypass 1) the reference is never the run's own output; each refused (exit 2)
    # before anything is written. An empty folder is no reference, also as -Out itself:
    $selfRef = Join-Path $work 'self'
    New-Item -ItemType Directory -Force $selfRef | Out-Null
    $r = Run 'self' @('-Existing', $full, '-Reference', $selfRef) $selfRef
    Check ($r.Code -eq 2 -and $r.Text -match 'not a recorded baseline: it has no SHA256SUMS' -and @(Get-ChildItem -LiteralPath $selfRef -Force).Count -eq 0) "-Out = -Reference is refused and writes nothing (exit $($r.Code)): $($r.Text)"
    # a junction to an empty -Out as the reference (another spelling of the same folder)
    $emptyOut = Join-Path $work 'empty-out'
    New-Item -ItemType Directory -Force $emptyOut | Out-Null
    $junction = Join-Path $work 'link-to-out'
    cmd /c mklink /J "$junction" "$emptyOut" | Out-Null
    $script:links += $junction
    $r = Run 'junction-empty' @('-Existing', $full, '-Reference', $junction) $emptyOut
    Check ($r.Code -eq 2 -and $r.Text -match 'not a recorded baseline' -and @(Get-ChildItem -LiteralPath $emptyOut -Force).Count -eq 0) "a junction to the empty -Out as -Reference is refused and writes nothing (exit $($r.Code)): $($r.Text)"
    # -Out inside a real reference, spelled plainly and through a junction to it (physical identity, not spelling)
    $inside = Join-Path $dest 'run'
    $r = Run 'inside' @('-Existing', $full, '-Reference', $dest) $inside
    Check ($r.Code -eq 2 -and $r.Text -match 'one holds the other' -and -not (Test-Path -LiteralPath $inside)) "-Out inside the reference is refused and writes nothing (exit $($r.Code))"
    $refLink = Join-Path $work 'link-to-ref'
    cmd /c mklink /J "$refLink" "$dest" | Out-Null
    $script:links += $refLink
    $r = Run 'inside-link' @('-Existing', $full, '-Reference', $dest) (Join-Path $refLink 'run')
    Check ($r.Code -eq 2 -and $r.Text -match 'one holds the other' -and -not (Test-Path -LiteralPath $inside)) "-Out inside the reference through a junction is refused and writes nothing (exit $($r.Code)): $($r.Text)"
    $r = Run 'ref-link' @('-Existing', $full, '-Reference', $refLink)
    Check ($r.Code -eq 0 -and $r.Text -match 'start fauna: same as the reference') "a junction to a real baseline still works as -Reference (exit $($r.Code))"
    $baseOut = Join-Path $baselines 'patch-order-own'
    $r = Run 'own' @('-Existing', $full, '-Record', 'own', '-BaselineRoot', $baselines) $baseOut
    Check ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $baseOut)) "-Out as the -Record baseline is refused (exit $($r.Code))"
    # wildcard spellings: a reference and an -Out with [ ] are refused, whatever they would match
    $wildRef = $dest.Substring(0, $dest.Length - 1) + '[x]'
    $r = Run 'wild-ref' @('-Existing', $full, '-Reference', $wildRef)
    Check ($r.Code -eq 2 -and $r.Text -match '-Reference .* has a wildcard character') "a wildcard -Reference is refused (exit $($r.Code)): $($r.Text)"
    $wildOut = Join-Path $work 'out-wild[1]'
    $r = Run 'wild-out' @('-Existing', $full, '-Reference', $dest) $wildOut
    Check ($r.Code -eq 2 -and $r.Text -match '-Out .* has a wildcard character' -and -not (Test-Path -LiteralPath $wildOut)) "a wildcard -Out is refused and writes nothing (exit $($r.Code))"
    # a partial reference: SHA256SUMS short of a start
    $partial = Join-Path $work 'partial-ref'
    New-Item -ItemType Directory -Force $partial | Out-Null
    foreach ($f in 'default', 'ores', 'fauna') { Copy-Item -LiteralPath (Join-Path $dest "patch-order-$f.txt") -Destination $partial }
    Get-Content -LiteralPath (Join-Path $dest 'SHA256SUMS') | Where-Object { $_ -notmatch 'client' } | Set-Content -LiteralPath (Join-Path $partial 'SHA256SUMS') -Encoding ascii
    $r = Run 'partial-ref' @('-Existing', $full, '-Reference', $partial)
    Check ($r.Code -eq 2 -and $r.Text -match 'does not cover client') "a reference whose SHA256SUMS lacks the client is refused (exit $($r.Code)): $($r.Text)"
    # 10. (bypass 2) records taken in must have run the candidate's EarthMap.dll: another build's, or none named, fail
    $stale = New-Set 'stale' @{ Dll = ('ab' * 32) }
    $r = Run 'stale' @('-Existing', $stale, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'start default: the record ran EarthMap.dll abab' -and $r.Text -notmatch 'RESULT PASS') "an -Existing record of another build fails (exit $($r.Code)): $($r.Text)"
    $noDllClient = Join-Path $work 'nodll\handler-order-client.json'
    Save (New-Record 'client' @('earth.seasontint') -Dll '') $noDllClient
    $r = Run 'nodllclient' @('-Existing', $noClient, '-ClientRecord', $noDllClient, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'start client: the record names no EarthMap.dll') "a -ClientRecord naming no EarthMap.dll fails (exit $($r.Code)): $($r.Text)"
    $otherClient = Join-Path $work 'otherdll\handler-order-client.json'
    Save (New-Record 'client' @('earth.seasontint') -Dll ('cd' * 32)) $otherClient
    $r = Run 'otherclient' @('-Existing', $noClient, '-ClientRecord', $otherClient, '-Reference', $dest)
    Check ($r.Code -eq 1 -and $r.Text -match 'start client: the record ran EarthMap.dll cdcd') "a -ClientRecord of another build fails (exit $($r.Code))"
    # 8. a reference file altered or missing after it was recorded: refused (exit 2)
    Add-Content -LiteralPath (Join-Path $dest 'patch-order-ores.txt') 'system 0.5 Made.Up'
    $r = Run 'altered' @('-Existing', $full, '-Reference', $dest)
    Check ($r.Code -eq 2 -and $r.Text -match 'patch-order-ores.txt does not match SHA256SUMS') "an altered reference file is refused (exit $($r.Code)): $($r.Text)"
    Remove-Item -LiteralPath (Join-Path $dest 'patch-order-fauna.txt')
    $r = Run 'noref' @('-Existing', $full, '-Reference', $dest)
    Check ($r.Code -eq 2 -and $r.Text -match 'lacks patch-order-fauna.txt') "a missing reference file is refused (exit $($r.Code)): $($r.Text)"
}
finally {
    # junctions first, without following them (cmd's rmdir removes the link only)
    foreach ($l in $script:links) { if (Test-Path -LiteralPath $l) { cmd /c rmdir "$l" | Out-Null } }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host $(if ($failures -eq 0) { "PASS $checks patch-order test checks" } else { "FAIL $failures of $checks patch-order test checks" })
exit $(if ($failures -eq 0) { 0 } else { 1 })
