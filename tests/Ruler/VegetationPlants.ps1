<#
Build six isolated source plants from git archive, then exercise the runner's real Vegetation comparison block.
The ruler must already be built; the unplanted base is built here and must measure as -BaselineFile before any plant
counts. No git worktree or production source is changed.
#>
param(
    [Parameter(Mandatory=$true)][string]$RulerBin,
    [Parameter(Mandatory=$true)][string]$BaselineFile,
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\plants',
    [string]$BaseRef = 'baseline/su-0013-20',
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$RulerBin = (Resolve-Path -LiteralPath $RulerBin).Path
$BaselineFile = (Resolve-Path -LiteralPath $BaselineFile).Path
if ((Test-Path -LiteralPath $Scratch) -and @(Get-ChildItem -LiteralPath $Scratch -Force).Count) { throw 'plant folder must be empty' }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$Scratch = (Resolve-Path -LiteralPath $Scratch).Path
$archive = Join-Path $Scratch 'base.tar'
& git -C $repo archive --format=tar --output=$archive $BaseRef
if ($LASTEXITCODE) { throw 'git archive failed' }
$tokens = $null; $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'tools\Invoke-Ruler.ps1'), [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw 'runner does not parse' }
foreach ($name in 'Sha') {
    $definition = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true)
    Invoke-Expression $definition[0].Extent.Text
}
$comparison = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Extent.Text.StartsWith('if ($Baseline -and $Level -in ') }, $true)
if ($comparison.Count -ne 1) { throw 'expected one baseline comparison block' }
$compare = [scriptblock]::Create($comparison[0].Extent.Text)
function Say([string]$Line) { Add-Content -LiteralPath $comparisonLog -Value $Line }
function Replace-Text([string]$Path, [string]$Old, [string]$New, [int]$Count = 1) {
    $text = [IO.File]::ReadAllText($Path)
    if ([regex]::Matches($text, [regex]::Escape($Old)).Count -ne $Count) { throw "plant match count: $Path" }
    [IO.File]::WriteAllText($Path, $text.Replace($Old, $New), [Text.UTF8Encoding]::new($false))
}
# The one source file of this name under the copy's src (V-Move puts the vegetation files in their mechanics' folders).
function Find-Source([string]$Root, [string]$Name) {
    $found = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Recurse -File -Filter $Name)
    if ($found.Count -ne 1) { throw "$($found.Count) source files named $Name" }
    return $found[0].FullName
}
function Build([string]$Project, [string]$Output, [string]$Log, [string[]]$Extra = @()) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & dotnet build $Project -c Release -p:UseSharedCompilation=false -p:SkipPackage=true "-p:VintageStoryPath=$VintageStoryPath" --configfile $config -o $Output -nologo -v:q @Extra *> $Log
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code) { throw "plant build failed: $Log" }
}
$config = Join-Path $Scratch 'NuGet.Config'
[IO.File]::WriteAllText($config, '<configuration><packageSources><clear /></packageSources></configuration>')
$oldAppData = $env:APPDATA; $oldPackages = $env:NUGET_PACKAGES; $oldGame = $env:VINTAGE_STORY
try {
    $env:APPDATA = Join-Path $Scratch 'appdata'
    $env:NUGET_PACKAGES = Join-Path $Scratch 'packages'
    $env:VINTAGE_STORY = $VintageStoryPath
    # (SU-0013 V-R-Final, review P2) the plants are written against $BaseRef's source, so the unplanted copy of it is built
    # here and measured with this ruler first: it must run and equal -BaselineFile, or no plant can be counted as caught
    # (since V-R-Final the vegetation level refuses that base, so the ruler must be one built from before V-R-Final)
    $base = Join-Path $Scratch '0'
    New-Item -ItemType Directory $base | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $base
    if ($LASTEXITCODE) { throw 'extract the unplanted base failed' }
    $BaseDir = Join-Path $base 'candidate'
    Build (Join-Path $base 'EarthMap.csproj') $BaseDir (Join-Path $base 'build.log')
    $baseBin = Join-Path $base 'run'
    New-Item -ItemType Directory $baseBin | Out-Null
    Copy-Item -Path (Join-Path $RulerBin 'EarthRuler.*') -Destination $baseBin
    Copy-Item -LiteralPath (Join-Path $BaseDir 'EarthMap.dll') -Destination $baseBin
    $Out = Join-Path $base 'result'
    $outputs = Join-Path $Out 'outputs'
    New-Item -ItemType Directory -Force $outputs | Out-Null
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & dotnet (Join-Path $baseBin 'EarthRuler.dll') vegetation $BaseDir (Join-Path $outputs 'vegetation.txt') *> (Join-Path $base 'run.log')
    $code = $LASTEXITCODE; $ErrorActionPreference = $prev
    if ($code) { throw "this ruler cannot measure $BaseRef (exit $code): VegetationPlants needs a ruler built from before V-R-Final" }
    $comparisonLog = Join-Path $base 'comparison.log'
    $Baseline = Join-Path $base 'baseline'
    New-Item -ItemType Directory $Baseline | Out-Null
    Copy-Item -LiteralPath $BaselineFile -Destination (Join-Path $Baseline 'vegetation.txt')
    [IO.File]::WriteAllText((Join-Path $Baseline 'SHA256SUMS'), "$(Sha $BaselineFile)  vegetation.txt`n")
    $failed = 0; $Level = 'Vegetation'; $Rows = @()
    . $compare
    if ($failed -gt 0) { throw "the unplanted $BaseRef does not measure as -BaselineFile ($comparisonLog)" }
    Write-Host "unplanted base measures as the baseline"
    $results = @()
    foreach ($number in 1..6) {
        $plant = Join-Path $Scratch "$number"
        New-Item -ItemType Directory $plant | Out-Null
        & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $plant
        if ($LASTEXITCODE) { throw "extract plant $number failed" }
        $trees = Find-Source $plant 'RegionalTreeCatalog.cs'
        switch ($number) {
            1 { Replace-Text $trees 'static readonly float[] Boreal        = { 1, 3.0f,' 'static readonly float[] Boreal        = { 1, 3.0000002384185791015625f,' }
            2 {
                $text = [IO.File]::ReadAllText($trees)
                $pattern = '(\["game:fir"\] = GroupFir,)(\r?\n            )(\["game:scotspine"\] = GroupPine,)'
                if ([regex]::Matches($text, $pattern).Count -ne 1) { throw 'legacy-order plant match count' }
                [IO.File]::WriteAllText($trees, [regex]::Replace($text, $pattern, '$3$2$1'), [Text.UTF8Encoding]::new($false))
            }
            3 { Replace-Text (Find-Source $plant 'MarineEcology.cs') 'climate.TWarm >= 20' 'climate.TWarm > 20' }
            4 { Replace-Text $trees 't.StartsWith("Vachellia ",StringComparison.Ordinal)' 't.StartsWith("Vachellia",StringComparison.Ordinal)' }
            5 { Replace-Text (Find-Source $plant 'NaturalFire.cs') 'seed, 7471)' 'seed, 7472)' }
            6 {
                foreach ($file in 'Program.cs', 'Vegetation.cs', 'VegetationConstants.cs') {
                    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $plant "tests\Ruler\$file") -Force
                }
                Replace-Text (Join-Path $plant 'tests\Ruler\Vegetation.cs') 'EarthMap.Core.RegionalTreeCatalog.EiveRegions' 'EarthMap.Core.RegionalTreeCatalog.EiveRegionz' 2
            }
        }
        $bin = Join-Path $plant 'run'
        New-Item -ItemType Directory $bin | Out-Null
        Copy-Item -Path (Join-Path $RulerBin 'EarthRuler.*') -Destination $bin
        if ($number -eq 6) {
            Build (Join-Path $plant 'tests\Ruler\EarthRuler.csproj') $bin (Join-Path $plant 'build.log') @("-p:EarthDll=$(Join-Path $BaseDir 'EarthMap.dll')")
            $candidateDir = $BaseDir
        }
        else {
            $candidateDir = Join-Path $plant 'candidate'
            Build (Join-Path $plant 'EarthMap.csproj') $candidateDir (Join-Path $plant 'build.log')
        }
        Copy-Item -LiteralPath (Join-Path $candidateDir 'EarthMap.dll') -Destination $bin
        $Out = Join-Path $plant 'result'
        $outputs = Join-Path $Out 'outputs'
        New-Item -ItemType Directory -Force $outputs | Out-Null
        $output = Join-Path $outputs 'vegetation.txt'
        $runLog = Join-Path $plant 'run.log'
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & dotnet (Join-Path $bin 'EarthRuler.dll') vegetation $candidateDir $output *> $runLog
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        $failed = 0
        $comparisonLog = Join-Path $plant 'comparison.log'
        if ($code -eq 0) {
            $Baseline = Join-Path $plant 'baseline'
            New-Item -ItemType Directory $Baseline | Out-Null
            Copy-Item -LiteralPath $BaselineFile -Destination (Join-Path $Baseline 'vegetation.txt')
            [IO.File]::WriteAllText((Join-Path $Baseline 'SHA256SUMS'), "$(Sha $BaselineFile)  vegetation.txt`n")
            $Level = 'Vegetation'; $Rows = @()
            . $compare
        }
        $detected = $code -ne 0 -or $failed -gt 0
        $line = "plant $number detected=$detected commandExit=$code baselineFailures=$failed elapsedMs=$($sw.ElapsedMilliseconds)"
        Write-Host $line; $results += $line
        [IO.File]::WriteAllText((Join-Path $Scratch 'summary.txt'), (($results -join "`n") + "`n"))
        if (-not $detected) { throw "plant $number was not detected" }
    }
}
finally {
    $env:APPDATA = $oldAppData; $env:NUGET_PACKAGES = $oldPackages; $env:VINTAGE_STORY = $oldGame
}
