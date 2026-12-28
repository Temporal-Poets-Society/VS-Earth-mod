<#
.SYNOPSIS
Builds two Earth commits and runs the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).

.DESCRIPTION
The output folder must be empty or new. Both commits are detached worktrees under it, built with the ruler's
SkipPackage and MSBuild import-suppression flags plus -getItem:Compile. The explicit -t:Build is the default build
target: on the .NET 8 SDK, -getItem alone evaluates without building. No game, server or tools/Invoke-Ruler.ps1 runs.
The comparer is built only from git archive of -Ruler (default HEAD); the script refuses a dirty
tests/Ruler/CompiledCompare or a running copy of itself that differs from the ruler commit's (reviewer finding 1).
-ComparerOnly builds and records the comparer without building Earth or running the comparison.
Exit 0: identical or explained; 1: unexplained; 2: could not run.
#>
param(
    [Parameter(Mandatory=$true)][string]$Base,
    [Parameter(Mandatory=$true)][string]$Candidate,
    [Parameter(Mandatory=$true)][string]$Out,
    [string]$Ruler = 'HEAD',
    [string]$Repo,
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [switch]$ComparerOnly
)
$ErrorActionPreference = 'Stop'
$selfPath = $MyInvocation.MyCommand.Path
$selfDir = Split-Path -Parent $selfPath
if (-not $Repo) { $Repo = [IO.Path]::GetFullPath((Join-Path $selfDir '..\..\..')) }
if (-not [IO.Path]::IsPathRooted($Out)) { $Out = Join-Path (Get-Location).Path $Out }
$Out = [IO.Path]::GetFullPath($Out)
if ((Test-Path -LiteralPath $Out) -and @(Get-ChildItem -LiteralPath $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty"; exit 2 }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path
$Repo = (Resolve-Path -LiteralPath $Repo).Path
$manifest = Join-Path $Out 'manifest.txt'
$baseSha = ''
$candidateSha = ''
$rulerSha = ''
$comparerDllSha = ''
$baseDllSha = ''
$basePdbSha = ''
$candidateDllSha = ''
$candidatePdbSha = ''
$compareCommand = '(not run)'
$exitCode = 2
$failure = ''
$addedTrees = @()
$isolationArguments = @(
    '-noautorsp',
    '-p:ImportDirectoryBuildProps=false', '-p:ImportDirectoryBuildTargets=false', '-p:ImportDirectoryPackagesProps=false',
    '-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonProps=false', '-p:ImportUserLocationsByWildcardAfterMicrosoftCommonProps=false',
    '-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonTargets=false', '-p:ImportUserLocationsByWildcardAfterMicrosoftCommonTargets=false'
)

function GitOut([string]$Root, [string[]]$Arguments) {
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $output = & git -C $Root @Arguments 2>&1
    $code = $LASTEXITCODE; $ErrorActionPreference = $previous
    if ($code -ne 0) { throw "git $($Arguments -join ' ') failed: $($output -join ' ')" }
    return @($output | ForEach-Object { $_.ToString() })
}
function Run-Logged([string]$Exe, [string[]]$Arguments, [string]$Log) {
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & $Exe @Arguments *> $Log
    $code = $LASTEXITCODE; $ErrorActionPreference = $previous
    if ($code -ne 0) { Get-Content -LiteralPath $Log -Tail 20 | Write-Host; throw "$Exe $($Arguments -join ' ') failed ($code); log $Log" }
}
function Sha([string]$Path) { (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash }
function GitShowBytes([string]$Root, [string]$Object) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = 'git'
    $start.WorkingDirectory = $Root
    $start.Arguments = "show $Object"
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $start
    try {
        if (-not $process.Start()) { throw "git show $Object could not start" }
        $memory = New-Object IO.MemoryStream
        try {
            $copy = $process.StandardOutput.BaseStream.CopyToAsync($memory)
            $errors = $process.StandardError.ReadToEndAsync()
            $process.WaitForExit()
            $copy.Wait()
            if ($process.ExitCode -ne 0) { throw "git show $Object failed: $($errors.Result.Trim())" }
            return ,$memory.ToArray()
        }
        finally { $memory.Dispose() }
    }
    finally { $process.Dispose() }
}
function NormalizedScriptKey([byte[]]$Bytes) {
    $memory = New-Object IO.MemoryStream
    try {
        for ($i = 0; $i -lt $Bytes.Length; $i++) {
            if ($Bytes[$i] -eq 13 -and $i + 1 -lt $Bytes.Length -and $Bytes[$i + 1] -eq 10) {
                $memory.WriteByte(10)
                $i++
            }
            else { $memory.WriteByte($Bytes[$i]) }
        }
        return [Convert]::ToBase64String($memory.ToArray())
    }
    finally { $memory.Dispose() }
}

try {
    $rulerRepo = @(GitOut $selfDir @('rev-parse', '--show-toplevel'))[0].Trim()
    $rulerSha = @(GitOut $rulerRepo @('rev-parse', '--verify', ($Ruler + '^{commit}')))[0].Trim()
    $dirty = @(GitOut $rulerRepo @('status', '--porcelain', '--untracked-files=all', '--', 'tests/Ruler/CompiledCompare') | Where-Object { $_ })
    if ($dirty.Count -ne 0) { throw "refused: uncommitted comparer files: $($dirty -join '; ')" }
    $scriptObject = $rulerSha + ':tests/Ruler/CompiledCompare/Invoke-CompiledCompare.ps1'
    $committedScript = GitShowBytes $rulerRepo $scriptObject
    if ((NormalizedScriptKey ([IO.File]::ReadAllBytes($selfPath))) -ne (NormalizedScriptKey $committedScript)) {
        throw "refused: running script $selfPath differs from $scriptObject"
    }
    $baseSha = @(GitOut $Repo @('rev-parse', '--verify', ($Base + '^{commit}')))[0].Trim()
    $candidateSha = @(GitOut $Repo @('rev-parse', '--verify', ($Candidate + '^{commit}')))[0].Trim()
    $rulerSrc = Join-Path $Out 'ruler-src'
    $rulerBin = Join-Path $Out 'ruler-bin'
    $archive = Join-Path $Out 'ruler-src.zip'
    Run-Logged 'git' @('-C', $rulerRepo, 'archive', '--format=zip', "--output=$archive", $rulerSha, '--', 'tests/Ruler/CompiledCompare') (Join-Path $Out 'archive-comparer.log')
    Expand-Archive -LiteralPath $archive -DestinationPath $rulerSrc
    Remove-Item -LiteralPath $archive
    $comparerProject = Join-Path $rulerSrc 'tests\Ruler\CompiledCompare\CompiledCompare.csproj'
    Run-Logged 'dotnet' (@('build', $comparerProject, '-c', 'Release', '-nologo', '-o', $rulerBin) + $isolationArguments) (Join-Path $Out 'build-comparer.log')
    $comparerDll = Join-Path $rulerBin 'CompiledCompare.dll'
    if (-not (Test-Path -LiteralPath $comparerDll)) { throw "comparer build did not produce $comparerDll" }
    $comparerDllSha = Sha $comparerDll
    if ($ComparerOnly) {
        $exitCode = 0
    }
    else {
        $sides = @(@{ Name = 'base'; Sha = $baseSha }, @{ Name = 'candidate'; Sha = $candidateSha })
        foreach ($side in $sides) {
            $name = $side.Name
            $sideOut = Join-Path $Out $name
            $tree = Join-Path $Out "trees\$name"
            New-Item -ItemType Directory -Force $sideOut | Out-Null
            Run-Logged 'git' @('-C', $Repo, 'worktree', 'add', '--detach', $tree, $side.Sha) (Join-Path $Out "worktree-add-$name.log")
            $addedTrees += $tree
            $buildArguments = @('build', (Join-Path $tree 'EarthMap.csproj'), '-c', 'Release', '-nologo', '-v', 'q',
                '-p:SkipPackage=true', "-p:VintageStoryPath=$VintageStoryPath",
                '-t:Build', '-getItem:Compile') + $isolationArguments
            $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            $compileJson = & dotnet @buildArguments 2> (Join-Path $Out "build-earth-$name.stderr.log")
            $buildCode = $LASTEXITCODE; $ErrorActionPreference = $previous
            if ($null -eq $compileJson) { $compileJson = @() }
            [IO.File]::WriteAllLines((Join-Path $sideOut 'compile-items.json'), [string[]]$compileJson, (New-Object Text.UTF8Encoding($false)))
            if ($buildCode -ne 0) { throw "Earth $name build failed ($buildCode); stderr log $Out\build-earth-$name.stderr.log" }
            $built = Join-Path $tree 'bin\Release\mod\EarthMap.dll'
            $builtPdb = Join-Path $tree 'bin\Release\mod\EarthMap.pdb'
            $compiled = Join-Path $tree 'obj\Release\EarthMap.dll'
            if (-not (Test-Path -LiteralPath $built) -or -not (Test-Path -LiteralPath $builtPdb) -or -not (Test-Path -LiteralPath $compiled)) {
                throw "Earth $name build did not produce the ruler's DLL and PDB outputs"
            }
            if ((Sha $built) -ne (Sha $compiled)) { throw "the $name mod folder EarthMap.dll is not the compiler's output ($compiled)" }
            Copy-Item -LiteralPath $built -Destination $sideOut
            Copy-Item -LiteralPath $builtPdb -Destination $sideOut
            if ($name -eq 'base') { $baseDllSha = Sha $built; $basePdbSha = Sha $builtPdb }
            else { $candidateDllSha = Sha $built; $candidatePdbSha = Sha $builtPdb }
            [IO.File]::WriteAllText((Join-Path $sideOut 'tree.txt'), $tree, (New-Object Text.UTF8Encoding($false)))
        }
        $compareCommand = "dotnet `"$comparerDll`" compare --base `"$Out\base`" --candidate `"$Out\candidate`" --out `"$Out\report.txt`""
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $comparison = & dotnet $comparerDll 'compare' '--base' (Join-Path $Out 'base') '--candidate' (Join-Path $Out 'candidate') '--out' (Join-Path $Out 'report.txt') 2>&1
        $exitCode = $LASTEXITCODE; $ErrorActionPreference = $previous
        $comparison | ForEach-Object { $_.ToString() } | Tee-Object -FilePath (Join-Path $Out 'compare.log') | Write-Host
    }
}
catch {
    $failure = $_.Exception.Message
    Write-Host "cannot run: $failure"
    $exitCode = 2
}
finally {
    for ($i = $addedTrees.Count - 1; $i -ge 0; $i--) {
        $tree = $addedTrees[$i]
        $name = if ($i -eq 0) { 'base' } else { 'candidate' }
        $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & git -C $Repo worktree remove --force $tree *> (Join-Path $Out "worktree-remove-$name.log")
        $removeCode = $LASTEXITCODE; $ErrorActionPreference = $previous
        if ($removeCode -ne 0) { $failure += " worktree remove failed for $tree ($removeCode)."; $exitCode = 2 }
    }
    $manifestLines = @(
        "base commit: $baseSha",
        "candidate commit: $candidateSha",
        "ruler commit: $rulerSha (the comparer is built from git archive of this commit, never from a working folder)",
        "comparer dll sha256: $comparerDllSha",
        "base EarthMap.dll sha256: $baseDllSha",
        "base EarthMap.pdb sha256: $basePdbSha",
        "candidate EarthMap.dll sha256: $candidateDllSha",
        "candidate EarthMap.pdb sha256: $candidatePdbSha",
        "command: $compareCommand",
        "exit code: $exitCode"
    )
    if ($failure) { $manifestLines += "error:$failure" }
    [IO.File]::WriteAllLines($manifest, $manifestLines, (New-Object Text.UTF8Encoding($false)))
    $sumsPath = Join-Path $Out 'SHA256SUMS'
    $sumLines = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $Out -Recurse -File | Sort-Object FullName)) {
        $relative = $file.FullName.Substring($Out.Length).TrimStart('\').Replace('\', '/')
        if ($relative -eq 'SHA256SUMS' -or $relative.StartsWith('trees/', [StringComparison]::OrdinalIgnoreCase) -or $relative.StartsWith('ruler-src/', [StringComparison]::OrdinalIgnoreCase)) { continue }
        $sumLines += ((Sha $file.FullName).ToLowerInvariant() + '  ' + $relative)
    }
    [IO.File]::WriteAllLines($sumsPath, $sumLines, (New-Object Text.UTF8Encoding($false)))
}
exit $exitCode
