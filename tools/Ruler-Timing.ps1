<#
.SYNOPSIS
(SU-0013 plan 7.2 performance, 8.2 step 8) Performance of a branch against main, interleaved in one sitting: at least five
pairs, medians, and the noise the comparison must stay inside.

.DESCRIPTION
1. Refuses a non-empty -Out. Fresh worktrees of -Base and -Tip, each Earth built once and the ruler (from -Base, as always)
   built against the base's Earth; the tip's EarthMap.dll is put into a second copy of the ruler's folder.
2. -Pairs times (5 at least): the base's run, then the tip's (the order alternates each pair, so a warming machine does
   not favour one side), each the ruler's level A over -Rows in fresh processes; per row the model's build and the
   measures' milliseconds, from the ruler's own lines.
3. The machine's load is sampled before every run (processor use and the other dotnet and Vintage Story processes of this
   machine: other sessions share it): a run under load is flagged in the table, never dropped.
4. timing.tsv (every run), summary.txt: per row and side the median of the pairs, the tip's median over the base's, and the
   noise: the spread of base/tip ratios across the pairs (the largest and smallest pair ratio of the totals). A change is
   inside the noise when its median ratio lies within that spread; the coordinator compares a branch against this.
Exit 0 when every run measured; the verdict on speed is the summary's, not the exit code.

.EXAMPLE
powershell -File tools\Ruler-Timing.ps1 -Base main -Tip claude/weather-pilot -Pairs 5 -Rows quick
#>
param(
    [string]$Base = 'main',
    [string]$Tip = 'HEAD',
    [int]$Pairs = 5,
    [string]$Rows = 'quick',
    [string]$Out,
    [string]$Store = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [string]$Repo,
    [string]$VintageStoryPath = $(if ($env:VINTAGE_STORY) { $env:VINTAGE_STORY } else { Join-Path $env:APPDATA 'Vintagestory' }),
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
if (-not $Repo) { $Repo = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path) }
if ($Pairs -lt 5) { Write-Host "refused: at least five pairs (plan 7.2)"; exit 1 }
if (-not $Out) { $Out = Join-Path 'C:\VS mods\work\su-0013\timing' (Get-Date -Format 'yyyyMMdd-HHmmss') }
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
function Median([double[]]$v) { $s = @($v | Sort-Object); if ($s.Count -eq 0) { return [double]::NaN }; if ($s.Count % 2) { $s[[int][Math]::Floor($s.Count / 2)] } else { ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2 } }
# the machine's load now: processor use (two samples a second apart) and the other heavy processes (this script's own
# children are started after the sample)
function Load {
    $cpu = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
    $others = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -match '^(dotnet|VintagestoryServer|Vintagestory|python|powershell|pwsh|cl|link|MSBuild)$' -and $_.Id -ne $PID })
    [pscustomobject]@{ Cpu = $cpu; Others = $others.Count; Busy = ($cpu -ge 30) }
}
$baseSha = (& git -C $Repo rev-parse --verify "$Base^{commit}").Trim()
$tipSha = (& git -C $Repo rev-parse --verify "$Tip^{commit}").Trim()
Say "timing: base $baseSha ($Base), tip $tipSha ($Tip), $Pairs pairs, rows $Rows"
$trees = @{ base = Join-Path $Out 'base'; tip = Join-Path $Out 'tip' }
$bins = @{}
try {
    foreach ($side in 'base', 'tip') {
        $sha = if ($side -eq 'base') { $baseSha } else { $tipSha }
        Run git @('-C', $Repo, 'worktree', 'add', '--detach', $trees[$side], $sha) (Join-Path $Out "worktree-$side.log")
        Run dotnet @('build', (Join-Path $trees[$side] 'EarthMap.csproj'), '-c', 'Release', '-nologo', '-v', 'q', "-p:ReleaseDir=$(Join-Path $Out "release-$side")", "-p:VintageStoryPath=$VintageStoryPath") (Join-Path $Out "build-$side.log")
    }
    # the ruler from the base, against the base's Earth; a copy of it with the tip's EarthMap.dll
    $bins.base = Join-Path $Out 'ruler-base'
    Run dotnet @('build', (Join-Path $trees.base 'tests\Ruler\EarthRuler.csproj'), '-c', 'Release', '-nologo', '-v', 'q', "-p:EarthDll=$(Join-Path $trees.base 'bin\Release\mod\EarthMap.dll')", "-p:VintageStoryPath=$VintageStoryPath", '-o', $bins.base) (Join-Path $Out 'build-ruler.log')
    Copy-Item (Join-Path $trees.base 'bin\Release\mod\EarthMap.dll') $bins.base -Force
    $bins.tip = Join-Path $Out 'ruler-tip'
    Copy-Item -Recurse $bins.base $bins.tip
    Copy-Item (Join-Path $trees.tip 'bin\Release\mod\EarthMap.dll') $bins.tip -Force
    $env:VINTAGE_STORY = $VintageStoryPath
    $rowDir = Join-Path $Out 'rows'
    Run dotnet @((Join-Path $bins.base 'EarthRuler.dll'), 'matrix', 'rows', (Join-Path $trees.base 'tests\Ruler\matrix'), $rowDir, $Rows) (Join-Path $Out 'rows.log')
    $rowFiles = @(Get-ChildItem $rowDir -Filter '*.params.txt' | Sort-Object Name)
    $tsv = Join-Path $Out 'timing.tsv'
    "pair`tside`trow`tmodel_ms`tmeasure_ms`tcpu_before`tother_processes`tbusy" | Set-Content $tsv -Encoding utf8
    $records = New-Object System.Collections.Generic.List[object]
    for ($i = 1; $i -le $Pairs; $i++) {
        $order = if ($i % 2) { @('base', 'tip') } else { @('tip', 'base') }
        foreach ($side in $order) {
            $mod = Join-Path $trees[$side] 'bin\Release\mod'
            foreach ($r in $rowFiles) {
                $name = $r.Name -replace '\.params\.txt$', ''
                $load = Load
                $log = Join-Path $Out "run-$i-$side-$name.log"
                $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
                & dotnet (Join-Path $bins[$side] 'EarthRuler.dll') levela $mod $Store $r.FullName (Join-Path $Out "out-$i-$side-$name.txt") *> $log
                $code = $LASTEXITCODE; $ErrorActionPreference = $prev
                $line = Get-Content $log | Select-Object -Last 1
                $m = [regex]::Match($line, 'model (\d+) ms, measures (\d+) ms')
                if ($code -ne 0 -or -not $m.Success) { Say "FAIL pair $i $side $name`: $line"; throw "a run did not measure" }
                $rec = [pscustomobject]@{ Pair = $i; Side = $side; Row = $name; Model = [double]$m.Groups[1].Value; Measure = [double]$m.Groups[2].Value; Cpu = $load.Cpu; Others = $load.Others; Busy = $load.Busy }
                $records.Add($rec)
                "{0}`t{1}`t{2}`t{3}`t{4}`t{5}`t{6}`t{7}" -f $i, $side, $name, $rec.Model, $rec.Measure, $rec.Cpu, $rec.Others, $rec.Busy | Add-Content $tsv -Encoding utf8
                Remove-Item (Join-Path $Out "out-$i-$side-$name.txt*") -ErrorAction SilentlyContinue
            }
        }
    }
    Say "row`tbase model ms`ttip model ms`tbase measures ms`ttip measures ms`ttip/base (total)"
    foreach ($name in @($records | ForEach-Object Row | Select-Object -Unique)) {
        $b = @($records | Where-Object { $_.Row -eq $name -and $_.Side -eq 'base' }); $t = @($records | Where-Object { $_.Row -eq $name -and $_.Side -eq 'tip' })
        $bm = Median ($b | ForEach-Object Model); $tm = Median ($t | ForEach-Object Model)
        $bs = Median ($b | ForEach-Object Measure); $ts = Median ($t | ForEach-Object Measure)
        Say ("{0}`t{1:0}`t{2:0}`t{3:0}`t{4:0}`t{5:0.000}" -f $name, $bm, $tm, $bs, $ts, (($tm + $ts) / ($bm + $bs)))
    }
    # per pair: the tip's total over the base's; the noise is their spread
    $ratios = for ($i = 1; $i -le $Pairs; $i++) {
        $b = ($records | Where-Object { $_.Pair -eq $i -and $_.Side -eq 'base' } | ForEach-Object { $_.Model + $_.Measure } | Measure-Object -Sum).Sum
        $t = ($records | Where-Object { $_.Pair -eq $i -and $_.Side -eq 'tip' } | ForEach-Object { $_.Model + $_.Measure } | Measure-Object -Sum).Sum
        $t / $b
    }
    $busy = @($records | Where-Object Busy).Count
    Say ("pairs' tip/base totals: {0}" -f (($ratios | ForEach-Object { $_.ToString('0.000') }) -join ', '))
    Say ("median tip/base {0:0.000}; noise (pair spread) {1:0.000} .. {2:0.000}" -f (Median $ratios), ($ratios | Measure-Object -Minimum).Minimum, ($ratios | Measure-Object -Maximum).Maximum)
    Say ("load: {0} of {1} runs started with the processors at 30 % or more (other sessions share this machine); see timing.tsv" -f $busy, $records.Count)
}
catch { Say "ERROR $_"; exit 1 }
finally {
    if (-not $Keep) { foreach ($t in $trees.Values) { if (Test-Path $t) { git -C $Repo worktree remove --force $t 2>&1 | Out-Null } } }
}
exit 0
