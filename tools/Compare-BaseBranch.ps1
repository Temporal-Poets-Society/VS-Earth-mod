<#
.SYNOPSIS
(EA-0119, Codex's review of c14ca61b, P) The real-world test fixtures' values from base 5125026b and from a branch tip, each
built on its own from a fresh worktree, both fed the same params bytes; exit 1 on any difference.

.DESCRIPTION
1. Fresh detached worktrees of -Base and -Tip in C:\VS mods\work\su-0013\compare-<time>\base and \tip.
2. tools\FixtureCompare (the tip's) copied twice, built against each worktree into its own output (probe-base\bin,
   probe-tip\bin): EarthRoot's src with the tip's tests\RealWorlds (the fixtures and FixtureValues).
3. Each fixture's params made once, by the tip's build (params\), and once by the base build (params-base\) to show the
   two builders make the same bytes.
4. Both builds compute every fixture's values from the bytes in params\ (values-base\, values-tip\), each reading its own
   worktree's earthdata, worldconfig.json and geology rules, whose SHA-256 are compared too.
5. Per fixture: the SHA-256 of both values files, same or different; and each side against the tip's
   tests\RealWorlds\base-values.json (the tests' expected values). summary.txt holds it all.
-WriteBaseValues <file> writes the base build's values as that file (to commit as tests\RealWorlds\base-values.json).
The worktrees are removed at the end unless -Keep; the outputs stay in the compare folder.

.EXAMPLE
powershell -File tools\Compare-BaseBranch.ps1
#>
param(
    [string]$Base = '5125026b',
    [string]$Tip = 'HEAD',
    [string]$Repo = (Split-Path -Parent $PSScriptRoot),
    [string]$OutRoot = 'C:\VS mods\work\su-0013',
    [string]$WriteBaseValues,
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
$baseSha = (git -C $Repo rev-parse --verify "$Base^{commit}").Trim()
$tipSha = (git -C $Repo rev-parse --verify "$Tip^{commit}").Trim()
$dir = Join-Path $OutRoot ('compare-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $dir | Out-Null
$summary = Join-Path $dir 'summary.txt'
function Say([string]$line) { Write-Host $line; Add-Content -Path $summary -Value $line -Encoding UTF8 }
function Run([string]$exe, [string[]]$arguments, [string]$log) {
    # (Windows PowerShell 5.1 turns a native command's stderr lines into errors, which Stop would throw on: git writes its
    # progress there)
    $ErrorActionPreference = 'Continue'
    & $exe @arguments *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content $log -Tail 30 | Write-Host; throw "$exe $($arguments -join ' ') failed ($LASTEXITCODE), log $log" }
}
function Sha([string]$file) { (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash }

Say "compare $dir"
Say "base $baseSha"
Say "tip  $tipSha"
$failed = 0
$trees = @{ base = Join-Path $dir 'base'; tip = Join-Path $dir 'tip' }
try {
    foreach ($side in 'base', 'tip') {
        $sha = if ($side -eq 'base') { $baseSha } else { $tipSha }
        Run git @('-C', $Repo, 'worktree', 'add', '--detach', $trees[$side], $sha) (Join-Path $dir "worktree-$side.log")
    }
    # the probe: the tip's source, one copy per side, each built against its own worktree into its own output
    $bins = @{}
    foreach ($side in 'base', 'tip') {
        $probe = Join-Path $dir "probe-$side"
        Copy-Item -Recurse (Join-Path $trees.tip 'tools\FixtureCompare') $probe
        Run dotnet @('build', (Join-Path $probe 'FixtureCompare.csproj'), '-c', 'Release', '-nologo', '-v', 'q',
            "-p:EarthRoot=$($trees[$side])", "-p:FixtureSource=$($trees.tip)", '-o', (Join-Path $probe 'bin')) (Join-Path $dir "build-$side.log")
        $bins[$side] = Join-Path $probe 'bin\FixtureCompare.dll'
        Say "built $side probe $(Sha $bins[$side])"
    }
    # the inputs each side reads besides the params: the same files on both sides?
    $inputs = @('worldconfig.json', 'assets\earth\config\geology-grids-v1.json') + (2..5 | ForEach-Object { "assets\earth\config\geology-rules-v$_.json" }) +
        (Get-ChildItem (Join-Path $trees.tip 'earthdata') -File | ForEach-Object { "earthdata\$($_.Name)" })
    $inputsDiffer = @($inputs | Where-Object { -not (Test-Path (Join-Path $trees.base $_)) -or (Sha (Join-Path $trees.base $_)) -ne (Sha (Join-Path $trees.tip $_)) })
    Say ("inputs: {0} files read by both sides, {1}" -f $inputs.Count, $(if ($inputsDiffer.Count -eq 0) { 'all the same' } else { 'DIFFERENT: ' + ($inputsDiffer -join ', ') }))
    if ($inputsDiffer.Count -gt 0) { $failed++ }
    # the params, made once by the tip's builder (and by base's, to compare)
    $params = Join-Path $dir 'params'; $paramsBase = Join-Path $dir 'params-base'
    Run dotnet @($bins.tip, 'make', $trees.tip, $params) (Join-Path $dir 'make-tip.log')
    Run dotnet @($bins.base, 'make', $trees.base, $paramsBase) (Join-Path $dir 'make-base.log')
    foreach ($f in Get-ChildItem $params -Filter '*.params.bin' | Sort-Object Name) {
        $a = Sha $f.FullName; $b = Sha (Join-Path $paramsBase $f.Name)
        Say ("params {0} {1} (base's builder: {2})" -f ($f.Name -replace '\.params\.bin$', ''), $a, $(if ($a -eq $b) { 'the same bytes' } else { "DIFFERENT $b" }))
        if ($a -ne $b) { $failed++ }
    }
    # every fixture's values by both builds from the same bytes
    foreach ($side in 'base', 'tip') {
        Run dotnet @($bins[$side], 'values', $trees[$side], $params, (Join-Path $dir "values-$side")) (Join-Path $dir "values-$side.log")
        Get-Content (Join-Path $dir "values-$side.log") | ForEach-Object { Say "  $side $_" }
    }
    foreach ($f in Get-ChildItem (Join-Path $dir 'values-base') -Filter '*.json' | Sort-Object Name) {
        $a = Sha $f.FullName; $b = Sha (Join-Path (Join-Path $dir 'values-tip') $f.Name)
        Say ("values {0}: base {1}, tip {2}: {3}" -f $f.BaseName, $a, $b, $(if ($a -eq $b) { 'same' } else { 'DIFFERENT' }))
        if ($a -ne $b) { $failed++ }
    }
    # against the tests' expected values
    $expected = Join-Path $trees.tip 'tests\RealWorlds\base-values.json'
    if (Test-Path $expected) {
        Say "tests\RealWorlds\base-values.json $(Sha $expected)"
        foreach ($side in 'base', 'tip') {
            $ErrorActionPreference = 'Continue'
            & dotnet $bins[$side] check (Join-Path $dir "values-$side") $expected *> (Join-Path $dir "check-$side.log")
            $code = $LASTEXITCODE
            Get-Content (Join-Path $dir "check-$side.log") | ForEach-Object { Say "  $side against base-values.json: $_" }
            if ($code -ne 0) { $failed++ }
        }
    }
    else { Say 'tests\RealWorlds\base-values.json: not in the tip'; $failed++ }
    if ($WriteBaseValues) {
        Run dotnet @($bins.base, 'merge', (Join-Path $dir 'values-base'), $WriteBaseValues) (Join-Path $dir 'merge.log')
        Say "base values written to $WriteBaseValues $(Sha $WriteBaseValues)"
    }
}
catch { Say "ERROR $_"; $failed++ }
finally {
    if (-not $Keep) {
        foreach ($t in $trees.Values) { if (Test-Path $t) { git -C $Repo worktree remove --force $t 2>&1 | Out-Null } }
    }
}
Say $(if ($failed -eq 0) { 'RESULT same: every fixture''s values are equal on base and tip' } else { "RESULT DIFFERENT or failed: $failed" })
exit $(if ($failed -eq 0) { 0 } else { 1 })
