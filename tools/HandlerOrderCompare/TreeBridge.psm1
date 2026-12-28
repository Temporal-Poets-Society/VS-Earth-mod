# SU-0013 V-R-Trees. Only this patch identity may move. Raw records remain as observed.
$oldTreeBridge = 'EarthMap.EarthTrees.LoadedTreesPostfix'
$newTreeBridge = 'EarthMap.PatchVanilla.LoadedTreesPostfix'
$treeBridgeTarget = 'Vintagestory.ServerMods.WgenTreeSupplier.LoadTrees()'

function Get-TreeBridgeProblems($record) {
    $problems = New-Object System.Collections.Generic.List[string]
    foreach ($row in $record.harmony) {
        foreach ($kind in 'prefixes', 'postfixes', 'transpilers', 'finalizers') {
            foreach ($patch in $row.$kind) {
                if ($patch.method -cne $oldTreeBridge -and $patch.method -cne $newTreeBridge) { continue }
                if ($row.target -cne $treeBridgeTarget -or $kind -cne 'postfixes' -or $patch.owner -cne 'earth' -or
                    $null -eq $patch.priority -or $patch.priority -ne 400 -or $null -eq $patch.index -or $patch.index -ne 0) {
                    $problems.Add('tree coverage bridge must keep target LoadTrees(), owner earth, postfix, priority 400 and insertion slot 0')
                }
            }
        }
    }
    return , $problems
}

function ConvertTo-TreeBridgeLine([string]$line) {
    # Exact target/kind and owner/method token. No type-wide or substring name substitution.
    $prefix = "patch $treeBridgeTarget postfixes: "
    if ($line.StartsWith($prefix, [StringComparison]::Ordinal)) {
        $parts = @($line.Substring($prefix.Length) -split ' > ')
        for ($i = 0; $i -lt $parts.Count; $i++) {
            if ($parts[$i] -ceq "earth $oldTreeBridge") { $parts[$i] = "earth $newTreeBridge" }
        }
        return $prefix + ($parts -join ' > ')
    }
    return $line
}

Export-ModuleMember -Function Get-TreeBridgeProblems, ConvertTo-TreeBridgeLine
