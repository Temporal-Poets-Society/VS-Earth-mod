#requires -Version 5.1
<#
.SYNOPSIS
Checks that a committed comparer's build ignores ancestor Directory.Build imports.
.DESCRIPTION
Run in Windows PowerShell 5.1 with -Ruler <commit> and -Work <empty or new folder>.
Older wrappers without -ComparerOnly run normally; each selected plant fails the comparer build first.
#>
param(
    [Parameter(Mandatory=$true)][string]$Ruler,
    [Parameter(Mandatory=$true)][string]$Work,
    [ValidateSet('both', 'props', 'targets')][string]$Plant = 'both'
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$passed = $false
$worktreeAttempted = $false

try {
    if (-not [IO.Path]::IsPathRooted($Work)) { $Work = Join-Path (Get-Location).Path $Work }
    $Work = [IO.Path]::GetFullPath($Work)
    if (Test-Path -LiteralPath $Work) {
        if (-not (Test-Path -LiteralPath $Work -PathType Container)) { throw "$Work is not a folder" }
        if (@(Get-ChildItem -LiteralPath $Work -Force).Count -gt 0) { throw "$Work is not empty" }
    }
    New-Item -ItemType Directory -Force $Work | Out-Null
    $tree = Join-Path $Work 'tree'
    $worktreeAttempted = $true
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        & git -C $repo worktree add --detach $tree $Ruler
        $addCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    if ($addCode -ne 0) { throw "git worktree add failed ($addCode)" }

    $plants = @($Plant)
    if ($Plant -eq 'both') { $plants = @('props', 'targets') }
    $utf8 = New-Object Text.UTF8Encoding($false)
    $wrapper = Join-Path $tree 'tests\Ruler\CompiledCompare\Invoke-CompiledCompare.ps1'
    $wrapperArguments = @('-Base', $Ruler, '-Candidate', $Ruler)
    if ((Get-Command -Name $wrapper -CommandType ExternalScript).Parameters.ContainsKey('ComparerOnly')) {
        $wrapperArguments += '-ComparerOnly'
    }
    $allPassed = $true
    foreach ($plantKind in $plants) {
        $planted = Join-Path $Work "planted-$plantKind"
        New-Item -ItemType Directory $planted | Out-Null
        if ($plantKind -eq 'props') {
            [IO.File]::WriteAllText((Join-Path $planted 'Directory.Build.props'), '<Project><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)Planted.cs" /></ItemGroup></Project>', $utf8)
            [IO.File]::WriteAllText((Join-Path $planted 'Planted.cs'), '#error PLANTED ancestor Directory.Build.props was imported', $utf8)
        }
        else {
            [IO.File]::WriteAllText((Join-Path $planted 'Directory.Build.targets'), '<Project><Target Name="PlantedImport" BeforeTargets="CoreCompile"><Error Text="PLANTED ancestor Directory.Build.targets was imported" /></Target></Project>', $utf8)
        }
        $out = Join-Path $planted 'out'
        $runArguments = $wrapperArguments + @('-Out', $out)
        $wrapperExitCode = '(not run)'
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $wrapper @runArguments
            $wrapperExitCode = $LASTEXITCODE
        }
        finally { $ErrorActionPreference = $previous }

        $buildLog = Join-Path $out 'build-comparer.log'
        $logExists = Test-Path -LiteralPath $buildLog -PathType Leaf
        $plantedLines = @()
        if ($logExists) {
            $plantedLines = @(Select-String -LiteralPath $buildLog -SimpleMatch -CaseSensitive -Pattern 'PLANTED' | ForEach-Object { $_.Line })
        }
        $manifest = Join-Path $out 'manifest.txt'
        $hasHash = $false
        if (Test-Path -LiteralPath $manifest -PathType Leaf) {
            $hasHash = Select-String -LiteralPath $manifest -Pattern '^comparer dll sha256: [0-9A-Fa-f]{64}$' -Quiet
        }
        $runPassed = $wrapperExitCode -eq 0 -and $logExists -and $plantedLines.Count -eq 0 -and $hasHash
        $allPassed = $allPassed -and $runPassed
        if (-not $logExists) { Write-Host "missing comparer build log: $buildLog" }
        if (-not $hasHash) { Write-Host "missing comparer DLL SHA-256 in: $manifest" }
        if ($runPassed) {
            Write-Host "PASS ($plantKind): wrapper exit 0, no PLANTED line, comparer DLL SHA-256 present."
        }
        else {
            Write-Host "FAIL ($plantKind): wrapper exit code: $wrapperExitCode"
            $plantedLines | ForEach-Object { Write-Host $_ }
        }
    }
    $passed = $allPassed
}
catch {
    Write-Host "cannot run test: $($_.Exception.Message)"
    $passed = $false
}
finally {
    if ($worktreeAttempted) {
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            & git -C $repo worktree remove --force $tree
            $removeCode = $LASTEXITCODE
        }
        finally { $ErrorActionPreference = $previous }
        if ($removeCode -ne 0) {
            Write-Host "git worktree remove failed for $tree ($removeCode)"
            $passed = $false
        }
    }
}
if ($passed) {
    Write-Host 'PASS: comparer build ignored each selected planted ancestor import and recorded its DLL SHA-256.'
    exit 0
}
Write-Host 'FAIL: one or more selected plant runs failed.'
exit 1
