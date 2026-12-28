<#
.SYNOPSIS
(SU-0013 plan 7.2, coverage) Levels A and B under Microsoft's code coverage collector on one commit's build (main by
default): every source line of Earth the probes executed, per file, where the audit can read it.

.DESCRIPTION
1. Refuses a non-empty -Out. A fresh worktree of -Commit; the coverage project tests/Ruler/Coverage built there from DLLs
   of the local NuGet cache (nothing is restored or downloaded).
2. dotnet test with the "Code Coverage" collector (Microsoft.CodeCoverage 17.12 from the same cache, cobertura,
   EarthMap.dll only): level A over -Rows in the test process (-Parallel rows at once on threads of their own), each row's
   output compared with -Baseline's, so coverage is taken only from runs that measured what the baseline holds. With
   -Baseline, level B's replay of its record runs too, as a child process (tools/Invoke-Ruler.ps1 -Level B): it must pass,
   but its coverage does not reach the collector's file in this set-up (child processes' data did not arrive; the
   dotnet-coverage tool, which would, is a download and so the author's call). Level B's handlers are covered by level
   A only where they share code with the model (TerrainModel and the rest of Core).
   -GroundRows (SU-0013 O2): the ground ruler (tests/Ruler/Ground.cs) over those matrix rows in the test process too, one
   after another, each compared with -GroundBaseline's output (required with it): a row that differs fails the run. -Rows
   none leaves level A out (a ground-only run). -VolcanoRows with -VolcanoBaseline (SU-0013 Vo): the volcano ruler
   (tests/Ruler/Volcano.cs) the same way, each row's .volcano.txt byte for byte the baseline's.
3. The cobertura file, and per-file.tsv: each src file (merged over the builds by its path from src/) with its
   coverable and executed lines and the share (the audit's input), and per-folder.tsv. -Out defaults to
   C:\VS mods\work\su-0013\coverage\<commit>-<time>.

.EXAMPLE
powershell -File tools\Ruler-Coverage.ps1 -Commit main -Rows all -Baseline "C:\VS mods\work\su-0013\baselines\su-0013-1"
#>
param(
    [string]$Commit = 'main',
    [string]$Rows = 'all',
    [int]$Parallel = 6,
    [string]$Baseline,
    [string]$GroundRows = '',
    [string]$GroundBaseline,
    [string]$VolcanoRows = '',
    [string]$VolcanoBaseline,
    [string]$Out,
    [string]$Store = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [string]$Repo,
    [string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
if (-not $Repo) { $Repo = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path) }
$sha = (& git -C $Repo rev-parse --verify "$Commit^{commit}").Trim()
if (-not $Out) { $Out = Join-Path 'C:\VS mods\work\su-0013\coverage' ($sha.Substring(0, 8) + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
if ((Test-Path $Out) -and @(Get-ChildItem $Out -Force).Count -gt 0) { Write-Host "refused: $Out is not empty"; exit 1 }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$summary = Join-Path $Out 'summary.txt'
function Say([string]$l) { Write-Host $l; Add-Content -Path $summary -Value $l -Encoding UTF8 }
function Run([string]$exe, [string[]]$arguments, [string]$log) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & $exe @arguments *> $log
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code -ne 0) { Get-Content $log -Tail 20 | Write-Host; throw "$exe $($arguments -join ' ') failed ($code), log $log" }
}
# (Codex's O2 design review, R2) -GroundRows given but naming no row (",", blanks) is refused, not run as an empty pass
if ($PSBoundParameters.ContainsKey('GroundRows') -and @($GroundRows -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }).Count -eq 0) { Write-Host "refused: -GroundRows '$GroundRows' names no matrix row"; exit 1 }
# (SU-0013 Vo, target.md 16.6) the volcano ruler's rows, refused the same way
if ($PSBoundParameters.ContainsKey('VolcanoRows') -and @($VolcanoRows -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }).Count -eq 0) { Write-Host "refused: -VolcanoRows '$VolcanoRows' names no matrix row"; exit 1 }
if ($VolcanoRows -and -not $VolcanoBaseline) { Write-Host 'refused: -VolcanoRows needs -VolcanoBaseline (coverage is taken only from runs that measured what a baseline holds)'; exit 1 }
if ($GroundRows -and -not $GroundBaseline) { Write-Host 'refused: -GroundRows needs -GroundBaseline (coverage is taken only from runs that measured what a baseline holds)'; exit 1 }
$tree = Join-Path $Out 'tree'
$failed = 0
try {
    Say "coverage of $sha ($Commit), rows $Rows, ground rows $(if ($GroundRows) { $GroundRows + ' against ' + $GroundBaseline } else { 'none' }), volcano rows $(if ($VolcanoRows) { $VolcanoRows + ' against ' + $VolcanoBaseline } else { 'none' }), level B $(if ($Baseline) { $Baseline } else { 'not run (no -Baseline)' })"
    Run git @('-C', $Repo, 'worktree', 'add', '--detach', $tree, $sha) (Join-Path $Out 'worktree.log')
    Run dotnet @('build', (Join-Path $tree 'EarthMap.csproj'), '-c', 'Release', '-nologo', '-v', 'q', "-p:ReleaseDir=$(Join-Path $Out 'release')", "-p:VintageStoryPath=$VintageStoryPath") (Join-Path $Out 'build-earth.log')
    $mod = Join-Path $tree 'bin\Release\mod'
    $rulerBin = Join-Path $tree 'tests\Ruler\bin'
    Run dotnet @('build', (Join-Path $tree 'tests\Ruler\EarthRuler.csproj'), '-c', 'Release', '-nologo', '-v', 'q', "-p:EarthDll=$(Join-Path $mod 'EarthMap.dll')", "-p:VintageStoryPath=$VintageStoryPath", '-o', $rulerBin) (Join-Path $Out 'build-ruler.log')
    Say "EarthMap.dll $((Get-FileHash (Join-Path $mod 'EarthMap.dll') -Algorithm SHA256).Hash)"
    $proj = Join-Path $tree 'tests\Ruler\Coverage\RulerCoverage.csproj'
    $cache = Join-Path $env:USERPROFILE '.nuget\packages'
    # the collector from the local NuGet cache (Microsoft.CodeCoverage 17.12); the project restores no package
    $collector = Join-Path $cache 'microsoft.codecoverage\17.12.0\build\netstandard2.0'
    if (-not (Test-Path (Join-Path $collector 'Microsoft.VisualStudio.TraceDataCollector.dll'))) { throw "the coverage collector is not in $collector" }
    $testBin = Join-Path $Out 'coverage-bin'
    Run dotnet @('build', $proj, '-c', 'Release', '-nologo', '-v', 'q', "-p:RulerBin=$rulerBin", "-p:EarthDll=$(Join-Path $mod 'EarthMap.dll')", "-p:VintageStoryPath=$VintageStoryPath", '-o', $testBin) (Join-Path $Out 'build-coverage.log')
    $settings = Join-Path $Out 'coverage.runsettings'
    @'
<?xml version="1.0" encoding="utf-8"?>
<RunSettings>
  <RunConfiguration><TestSessionTimeout>21600000</TestSessionTimeout><TestAdaptersPaths>COLLECTOR;TESTBIN</TestAdaptersPaths></RunConfiguration>
  <DataCollectionRunSettings><DataCollectors>
    <DataCollector friendlyName="Code Coverage">
      <Configuration>
        <Format>cobertura</Format>
        <CollectFromChildProcesses>True</CollectFromChildProcesses>
        <CodeCoverage>
          <ModulePaths><Include><ModulePath>.*EarthMap\.dll$</ModulePath></Include></ModulePaths>
          <UseVerifiableInstrumentation>False</UseVerifiableInstrumentation>
        </CodeCoverage>
      </Configuration>
    </DataCollector>
  </DataCollectors></DataCollectionRunSettings>
</RunSettings>
'@ -creplace 'COLLECTOR', $collector -creplace 'TESTBIN', $testBin | Set-Content $settings -Encoding utf8
    $env:VINTAGE_STORY = $VintageStoryPath
    # level A in the test process (rows on -Parallel threads, each compared with -Baseline's output where it has one)
    $env:RULER_COVERAGE_MATRIX = Join-Path $tree 'tests\Ruler\matrix'
    $env:RULER_COVERAGE_MOD = $mod
    $env:RULER_COVERAGE_STORE = $Store
    $env:RULER_COVERAGE_ROWS = $Rows
    $env:RULER_COVERAGE_PARALLEL = "$Parallel"
    $env:RULER_COVERAGE_BASELINE = $Baseline
    $env:RULER_COVERAGE_OUT = Join-Path $Out 'runs'
    # (SU-0013 O2) the ground ruler in the test process, its rows one after another, each against the ground baseline
    $env:RULER_COVERAGE_GROUND_ROWS = $GroundRows
    $env:RULER_COVERAGE_GROUND_BASELINE = $GroundBaseline
    $env:RULER_COVERAGE_VOLCANO_ROWS = $VolcanoRows
    $env:RULER_COVERAGE_VOLCANO_BASELINE = $VolcanoBaseline
    # level B as a child process: checked, but its coverage does not reach the collector's file in this set-up (child
    # processes of the test host's child are not collected here; a dotnet-coverage tool would be a download)
    $invoke = '"' + (Join-Path $tree 'tools\Invoke-Ruler.ps1') + '" -Ruler ' + $sha + ' -Candidate ' + $sha + ' -Store "' + $Store + '"'
    $env:RULER_COVERAGE_LEVELB = if ($Baseline) { $invoke + ' -Level B -Baseline "' + $Baseline + '" -Out "' + (Join-Path $Out 'levelb') + '"' } else { '' }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & dotnet test (Join-Path $testBin 'RulerCoverage.dll') --settings $settings --collect 'Code Coverage;Format=cobertura' --results-directory (Join-Path $Out 'raw') --logger 'console;verbosity=normal' *> (Join-Path $Out 'test.log')
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    Say ("dotnet test: exit {0} in {1:0} s (test.log)" -f $code, $sw.Elapsed.TotalSeconds)
    if ($code -ne 0) { $failed++ }
    $xml = @(Get-ChildItem (Join-Path $Out 'raw') -Recurse -Filter '*.cobertura.xml')
    if ($xml.Count -eq 0) { throw 'no coverage file was written' }
    Say "cobertura: $($xml.FullName -join ', ')"
    # per file: every line the module's classes name, covered when any hit counted (a line in several methods counts once)
    $byFile = @{}
    foreach ($x in $xml) {
        [xml]$doc = Get-Content $x.FullName -Raw
        foreach ($cls in $doc.SelectNodes('//class')) {
            # merged over the runs' worktrees by the path from src/
            $file = ($cls.filename -replace '\\', '/') -replace '^.*?/src/', 'src/'
            if (-not $byFile.ContainsKey($file)) { $byFile[$file] = @{} }
            foreach ($line in $cls.SelectNodes('.//line')) {
                $n = [int]$line.number; $hits = [long]$line.hits
                $byFile[$file][$n] = [Math]::Max([long]($byFile[$file][$n]), $hits)
            }
        }
    }
    $root = ($tree -replace '\\', '/').TrimEnd('/') + '/'
    $rowsOut = foreach ($f in $byFile.Keys) {
        $lines = $byFile[$f]
        $covered = @($lines.Values | Where-Object { $_ -gt 0 }).Count
        # (each run builds Earth in a worktree of its own: the file's path from its src/ is what is merged)
        $rel = $f
        [pscustomobject]@{ File = $rel; Lines = $lines.Count; Covered = $covered; Share = if ($lines.Count) { [Math]::Round($covered / $lines.Count, 4) } else { 0 } }
    }
    $rowsOut = @($rowsOut | Sort-Object File)
    $tsv = Join-Path $Out 'per-file.tsv'
    "file`tlines`tcovered`tshare" | Set-Content $tsv -Encoding utf8
    $rowsOut | ForEach-Object { "{0}`t{1}`t{2}`t{3}" -f $_.File, $_.Lines, $_.Covered, $_.Share } | Add-Content $tsv -Encoding utf8
    $folders = $rowsOut | Group-Object { ($_.File -split '/')[0..([Math]::Max(0, ($_.File -split '/').Count - 2))] -join '/' } | ForEach-Object {
        $l = ($_.Group | Measure-Object Lines -Sum).Sum; $c = ($_.Group | Measure-Object Covered -Sum).Sum
        "{0}`t{1}`t{2}`t{3}" -f $_.Name, $l, $c, $(if ($l) { [Math]::Round($c / $l, 4) } else { 0 })
    }
    "folder`tlines`tcovered`tshare" | Set-Content (Join-Path $Out 'per-folder.tsv') -Encoding utf8
    $folders | Sort-Object | Add-Content (Join-Path $Out 'per-folder.tsv') -Encoding utf8
    $all = ($rowsOut | Measure-Object Lines -Sum).Sum; $cov = ($rowsOut | Measure-Object Covered -Sum).Sum
    Say ("{0} files, {1} of {2} coverable lines executed ({3:P1}); per-file.tsv, per-folder.tsv" -f $rowsOut.Count, $cov, $all, $(if ($all) { $cov / $all } else { 0 }))
}
catch { Say "ERROR $_ ($($_.InvocationInfo.PositionMessage -replace "`r?`n", " "))"; $failed++ }
finally {
    if (-not $Keep -and (Test-Path $tree)) { git -C $Repo worktree remove --force $tree 2>&1 | Out-Null }
}
Say $(if ($failed -eq 0) { 'RESULT ok' } else { "RESULT FAILED ($failed)" })
exit $(if ($failed -eq 0) { 0 } else { 1 })
