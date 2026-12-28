# (SU-0013 B1, ruler change R1: Earth docs/architecture/target.md 14.13) The handler-order compare's rules, shared by
# Compare-HandlerOrder.ps1 and tools/Test-SameProcessReload.ps1. A record is tests/HandlerOrderProbe's server JSON.
#
# Canonical lines of a record, in order:
#   system <ExecuteOrder, round trip> <type>                  every mod system but the probe's own
#   <world type> init|mapRegion|mapChunk <index> <handler>     each list as the game holds it
#   <world type> chunk <pass> <index> <handler>                every pass of chunkColumn, vanilla's and every mod's rows
# <handler> is method@assembly on target, its guard name where it has one (label '<name>'), then what it wraps through its
# delegate fields ([field: <handler>], ...).
# Two normalisations: names the compiler numbers (<>c__DisplayClass<n>_<m>, <Name>b__<n>[_<m>] and a local function's
# |<n>_<m> lose their numbers), and V's one exact tree-bridge identity (TreeBridge.psm1: EarthTrees.LoadedTreesPostfix ->
# PatchVanilla.LoadedTreesPostfix). Every other character is compared, and a line's index is part of it, so a moved,
# missing or extra row fails.

Import-Module (Join-Path $PSScriptRoot 'TreeBridge.psm1') -Force

function ConvertTo-NormalName([string]$s) {
    if (-not $s) { return $s }
    $s = [regex]::Replace($s, '<>c__DisplayClass\d+_\d+', '<>c__DisplayClass#')
    $s = [regex]::Replace($s, '<([^<>]*)>b__\d+(_\d+)?', '<$1>b__#')
    $s = [regex]::Replace($s, '\|\d+_\d+', '|#')
    return $s
}

function Format-Handler($h) {
    if ($h -is [string]) { return "?$h" }
    $text = "$(ConvertTo-NormalName $h.method)@$($h.assembly) on $(ConvertTo-NormalName $h.target)"
    # a guard's name (the probe's "label": Earth's Guarded and its kin keep it in their closure), compared verbatim
    # (target.md 14.13: a guard name that differs fails; Codex, G4 of B1)
    if ($null -ne $h.label) { $text += " label '$($h.label)'" }
    $inner = @($h.wraps | Where-Object { $_ })
    if ($inner.Count -gt 0) {
        $text += ' [' + (($inner | ForEach-Object { "$(ConvertTo-NormalName $_.field): $(Format-Handler $_)" }) -join ', ') + ']'
    }
    return $text
}

function Get-HandlerOrderLines($record) {
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($m in $record.modSystems) {
        if ($m.type -like 'EarthHandlerOrderProbe.*') { continue }
        $lines.Add("system $(([double]$m.order).ToString('R', [Globalization.CultureInfo]::InvariantCulture)) $($m.type)")
    }
    foreach ($type in @($record.worldGen.PSObject.Properties.Name)) {
        $wg = $record.worldGen.$type
        foreach ($list in 'init', 'mapRegion', 'mapChunk') {
            $i = 0
            foreach ($h in @($wg.$list)) { $lines.Add("$type $list $i $(Format-Handler $h)"); $i++ }
        }
        foreach ($pass in @($wg.chunkColumn.PSObject.Properties.Name)) {
            $i = 0
            foreach ($h in @($wg.chunkColumn.$pass)) { $lines.Add("$type chunk $pass $i $(Format-Handler $h)"); $i++ }
        }
    }
    # V-R-Trees: the recorded reference keeps the old observation; compare the exact bridge pair only.
    foreach ($row in $record.harmony) {
        foreach ($patch in $row.postfixes) {
            if ($patch.method -cnotin @('EarthMap.EarthTrees.LoadedTreesPostfix', 'EarthMap.PatchVanilla.LoadedTreesPostfix')) { continue }
            $lines.Add((ConvertTo-TreeBridgeLine "patch $($row.target) postfixes: $($patch.owner) $($patch.method)") + " priority $($patch.priority) slot $($patch.index)")
        }
    }
    return , $lines
}

# What a server record must hold before it is compared (Codex, G4 of B1: an empty worldGen passed): at least one mod system
# besides the probe's; a worldGen with at least one world type; in each, a populated init list and at least one chunk-column
# pass with a handler; every handler a described delegate (not a string the probe wrote for want of one).
# A list of what it lacks, empty when complete.
function Get-HandlerOrderRecordProblems($record) {
    $p = New-Object System.Collections.Generic.List[string]
    foreach ($problem in (Get-TreeBridgeProblems $record)) { $p.Add($problem) }
    if (-not ($record.modSystems | Where-Object { $_.type -and $_.type -notlike 'EarthHandlerOrderProbe.*' })) { $p.Add('no mod systems') }
    $types = @($record.worldGen.PSObject.Properties.Name | Where-Object { $_ })
    if ($null -eq $record.worldGen -or $types.Count -eq 0) { $p.Add('no world types in worldGen'); return , $p }
    foreach ($type in $types) {
        $wg = $record.worldGen.$type
        if (@($wg.init | Where-Object { $_ }).Count -eq 0) { $p.Add("$type`: no init handlers") }
        # (a pass may be empty: superflat has none in TerrainFeatures and PreDone)
        $passes = @($wg.chunkColumn.PSObject.Properties.Name | Where-Object { $_ })
        $filled = @($passes | Where-Object { @($wg.chunkColumn.$_ | Where-Object { $_ }).Count -gt 0 })
        if ($filled.Count -eq 0) { $p.Add("$type`: no chunk-column pass with a handler") }
        foreach ($list in 'init', 'mapRegion', 'mapChunk') { foreach ($h in @($wg.$list)) { if ($h -is [string] -or -not $h.method) { $p.Add("$type $list`: a handler not described ($h)") } } }
        foreach ($pass in $passes) { foreach ($h in @($wg.chunkColumn.$pass)) { if ($h -is [string] -or -not $h.method) { $p.Add("$type chunk $pass`: a handler not described ($h)") } } }
    }
    return , $p
}

# The differences between two line lists, position by position (an index is in each line, so a shift shows on every line
# after it): '-' lines only the reference has, '+' lines only the candidate has.
function Compare-HandlerOrderLines($reference, $candidate) {
    $diff = New-Object System.Collections.Generic.List[string]
    $n = [Math]::Max($reference.Count, $candidate.Count)
    for ($k = 0; $k -lt $n; $k++) {
        $a = if ($k -lt $reference.Count) { $reference[$k] } else { $null }
        $b = if ($k -lt $candidate.Count) { $candidate[$k] } else { $null }
        if ($a -ceq $b) { continue }
        if ($null -ne $a) { $diff.Add("- $a") }
        if ($null -ne $b) { $diff.Add("+ $b") }
    }
    return , $diff
}

Export-ModuleMember -Function ConvertTo-NormalName, Format-Handler, Get-HandlerOrderLines, Get-HandlerOrderRecordProblems, Compare-HandlerOrderLines
