<#
.SYNOPSIS
(SU-0013 plan 7.1) Fails a merge whose commits change the ruler unless each such change is alone in its commit and signed.

.DESCRIPTION
The protected paths (the ruler's code and probe mod, the probe interface, the tools that build and compare, the matrix and
tolerances, every reference output, Run-All's project table) are listed in tests/Ruler/protected-paths.txt: the list of
-Base (the ruler side) with the lines -Tip adds to it, never fewer, so a branch cannot narrow what is protected (a line
the tip drops still counts). Every commit in -Base..-Tip
(a merge by what it adds of its own: the files that differ from every parent, its conflict resolutions; what it brings
from one side was checked in that side's commits) is checked:
  - touches no protected path: fine;
  - touches a protected path and anything else: FAIL (the ruler change must be alone in its commit);
  - touches only protected paths: fine when its message has a line "Ruler-change: <who>: <why>", else FAIL (unsigned).
A list of what was found goes to stdout; exit 0 when nothing failed, 1 otherwise, 2 when the list can't be read.

.EXAMPLE
powershell -File tools\Test-ProtectedPaths.ps1 -Base main -Tip claude/weather-pilot
#>
param(
    [Parameter(Mandatory)][string]$Base,
    [string]$Tip = 'HEAD',
    [string]$Repo
)
$ErrorActionPreference = 'Stop'
# (Windows PowerShell 5.1 leaves $PSScriptRoot empty in an advanced script's parameter defaults)
if (-not $Repo) { $Repo = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path) }
function GitOut([string[]]$a) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = & git -C $Repo @a 2>$null
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code -ne 0) { throw "git $($a -join ' ') failed ($code)" }
    return $o
}
$baseSha = (GitOut @('rev-parse', '--verify', "$Base^{commit}")) | Select-Object -First 1
$tipSha = (GitOut @('rev-parse', '--verify', "$Tip^{commit}")) | Select-Object -First 1
try { $list = GitOut @('show', "${baseSha}:tests/Ruler/protected-paths.txt") }
catch { Write-Host "the protected paths list is not in $Base ($baseSha): nothing to check against"; exit 2 }
# the base's list, and the tip's lines added to it: a branch can only widen what is protected, never narrow it (a new
# ruler tool and its line in the list then go together in one signed commit)
$tipList = @(try { GitOut @('show', "${tipSha}:tests/Ruler/protected-paths.txt") } catch { @() })
$patterns = @(@($list) + $tipList | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') } | Select-Object -Unique)
$added = @($tipList | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') -and @($list | ForEach-Object { $_.Trim() }) -notcontains $_ })
# git pathspec globs -> regex: ** any depth, * within a segment
function ToRegex([string]$glob) {
    $r = [Regex]::Escape($glob) -replace '\\\*\\\*', '<<ANY>>' -replace '\\\*', '[^/]*' -replace '<<ANY>>', '.*'
    return '^' + $r + '$'
}
$regexes = @($patterns | ForEach-Object { ToRegex $_ })
function IsProtected([string]$path) { foreach ($r in $regexes) { if ($path -match $r) { return $true } } return $false }

Write-Host "protected paths of $baseSha with the tip's additions ($($patterns.Count) patterns, $($added.Count) added by the tip: $($added -join ', ')); commits $baseSha..$tipSha"
$failed = 0; $signed = 0; $plain = 0
$commits = @(GitOut @('rev-list', '--reverse', "$baseSha..$tipSha"))
foreach ($c in $commits) {
    $parents = @((GitOut @('rev-list', '--parents', '-n', '1', $c)) -split ' ' | Select-Object -Skip 1)
    if ($parents.Count -eq 0) { $parents = @('4b825dc642cb6eb9a060e54bf8d69288fbee4904') }
    $files = $null
    foreach ($p in $parents) {
        $these = New-Object System.Collections.Generic.HashSet[string]
        foreach ($f in @(GitOut @('diff', '--name-only', '--no-renames', $p, $c))) { if ($f) { [void]$these.Add($f) } }
        # (one parent: its changes; a merge: only the files that differ from every parent)
        if ($null -eq $files) { $files = $these } else { $files.IntersectWith($these) }
    }
    $prot = @($files | Where-Object { IsProtected $_ })
    $subject = (GitOut @('log', '-1', '--format=%s', $c)) | Select-Object -First 1
    $short = $c.Substring(0, 8)
    if ($prot.Count -eq 0) { $plain++; continue }
    $other = @($files | Where-Object { -not (IsProtected $_) })
    $body = (GitOut @('log', '-1', '--format=%B', $c)) -join "`n"
    $sign = [regex]::Match($body, '(?m)^Ruler-change:\s*(.+?)\s*$')
    if ($other.Count -gt 0) {
        Write-Host "FAIL $short $subject"
        Write-Host "     changes the ruler ($($prot -join ', ')) together with $($other.Count) other file(s) ($(@($other | Select-Object -First 5) -join ', ')$(if ($other.Count -gt 5) { ', ...' }))"
        $failed++
    }
    elseif (-not $sign.Success) {
        Write-Host "FAIL $short $subject"
        Write-Host "     changes only the ruler ($($prot -join ', ')) but has no 'Ruler-change: <who>: <why>' line"
        $failed++
    }
    else { Write-Host "ok   $short ruler change, signed: $($sign.Groups[1].Value) ($($prot.Count) file(s))"; $signed++ }
}
Write-Host ("{0} commit(s): {1} without ruler changes, {2} signed ruler changes, {3} failed" -f $commits.Count, $plain, $signed, $failed)
exit $(if ($failed -eq 0) { 0 } else { 1 })
