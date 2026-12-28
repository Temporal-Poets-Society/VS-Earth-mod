<#
.SYNOPSIS
Writes a readable summary (Markdown) of a handler-order.json the probe recorded: every world generation pass's handlers in
order with what Earth's wrappers wrap, the init and map region handlers, the mod systems of Earth and its companions with
their execute order, and every Harmony patch on a method Earth patches, with owner, priority, index and after lists.
.EXAMPLE
powershell -File tests\HandlerOrderProbe\Write-HandlerOrderSummary.ps1 -Record tests\HandlerOrderProbe\reference\handler-order-earth-2.2.0-game-1.22.7.json
#>
param([Parameter(Mandatory)][string]$Record, [string]$Out)
$ErrorActionPreference = 'Stop'
if (-not $Out) { $Out = [IO.Path]::ChangeExtension($Record, '.md') }
$d = Get-Content $Record -Raw -Encoding utf8 | ConvertFrom-Json
$s = New-Object System.Text.StringBuilder
function Add-Line([string]$t = '') { [void]$s.AppendLine($t) }
function Format-Handler($h) {
    $w = @($h.wraps | ForEach-Object { $_.method })
    $label = if ($h.label) { " ``$($h.label)``" } else { '' }
    $wraps = if ($w.Count) { ' wraps ' + (($w | ForEach-Object { "``$_``" }) -join ', ') } else { '' }
    "{0}. ``{1}``{2}{3}" -f ($h.index + 1), $h.method, $label, $wraps
}
Add-Line "# Live world generation and patch order ($([IO.Path]::GetFileName($Record)))"
Add-Line
Add-Line "Recorded by tests/HandlerOrderProbe on a headless server once the game ran: game $($d.game), world type $($d.worldType), play style $($d.playStyle)."
Add-Line ("Mods: " + (($d.mods | ForEach-Object { "$($_.id) $($_.version)" }) -join ', ') + '.')
Add-Line 'Generated from the JSON beside it; do not edit. Server side only: client patches (grass seasons, tints, rain streaks, ...) are not in it.'
Add-Line
Add-Line 'Known gaps (Codex review of claude/phase0-tools): only the standard and superflat world types; not OnMapRegionNeighborsLoaded, nor the server''s SpecialHooks; a wrapper''s inner delegates are followed through its fields to depth four, a multicast delegate''s invocation list is not expanded; Harmony patches are listed by their index (insertion order) with their priority, before and after lists, not in the order Harmony resolves them to run; one world''s settings (the default 1:100 Earth world), so a feature a world option leaves off is not in it.'
Add-Line
$std = $d.worldGen.standard
Add-Line '## Chunk column passes (standard world type)'
foreach ($p in $std.chunkColumn.PSObject.Properties) {
    Add-Line; Add-Line "### $($p.Name)"; Add-Line
    foreach ($h in $p.Value) { Add-Line (Format-Handler $h) }
}
Add-Line; Add-Line '## Map region handlers'; Add-Line
foreach ($h in $std.mapRegion) { Add-Line (Format-Handler $h) }
Add-Line; Add-Line '## Map chunk handlers'; Add-Line
foreach ($h in $std.mapChunk) { Add-Line (Format-Handler $h) }
Add-Line; Add-Line '## World generator init handlers (InitWorldGenerator)'; Add-Line
foreach ($h in $std.init) { Add-Line (Format-Handler $h) }
Add-Line; Add-Line '## Mod systems of Earth and its companions, in start order'; Add-Line
Add-Line '| Order | System | Mod |'; Add-Line '| --- | --- | --- |'
foreach ($m in $d.modSystems | Where-Object { $_.mod -notin @('game', 'survival', 'creative') }) { Add-Line "| $($m.order) | ``$($m.type)`` | $($m.mod) |" }
Add-Line; Add-Line '## Harmony patches on every method Earth patches'; Add-Line
Add-Line '| Target | Kind | Owner | Priority | Index | After | Patch method |'; Add-Line '| --- | --- | --- | --- | --- | --- | --- |'
$earthTargets = 0; $earthPatches = 0
foreach ($r in $d.harmony) {
    $all = @()
    foreach ($k in 'prefixes', 'postfixes', 'transpilers', 'finalizers') { foreach ($p in @($r.$k)) { if ($p) { $all += , @($k, $p) } } }
    if (-not ($all | Where-Object { $_[1].owner -like 'earth*' })) { continue }
    $earthTargets++
    foreach ($e in $all) {
        $p = $e[1]
        if ($p.owner -like 'earth*') { $earthPatches++ }
        Add-Line ("| ``{0}`` | {1} | {2} | {3} | {4} | {5} | ``{6}`` |" -f $r.target, $e[0].TrimEnd('s'), $p.owner, $p.priority, $p.index, (@($p.after) -join ' '), $p.method)
    }
}
Add-Line
Add-Line "Earth patches $earthPatches times on $earthTargets methods on this server (all owners on those methods listed); $(@($d.harmony).Count) methods are patched in all."
Set-Content -Path $Out -Value $s.ToString() -Encoding utf8
Write-Host "written $Out"
