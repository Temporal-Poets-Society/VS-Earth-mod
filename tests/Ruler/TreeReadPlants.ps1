<#
SU-0013 V-R-Trees (target.md 20.4 step 11, 20.7 items 1-3). One fault per git-archive copy; the working
CompositionTests sources are overlaid so the signed tests can be exercised before committing. Find-Source follows moves.
Only a built, bounded run failing its named tree witness is CAUGHT. Compile errors/timeouts/unrelated failures are MISSED.
No game or network is run.
#>
param(
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\tree-plants',
    [string]$Ref = 'HEAD',
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [int]$TimeoutSeconds = 900,
    [string]$SourceTree
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ((Test-Path -LiteralPath $Scratch) -and @(Get-ChildItem -LiteralPath $Scratch -Force).Count) { throw 'plant folder must be empty' }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$archive = Join-Path $Scratch 'tree.tar'
& git -C $repo archive --format=tar --output=$archive $Ref
if ($LASTEXITCODE) { throw 'git archive failed' }
function Find-Source([string]$Root, [string]$Name) {
    $found = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Recurse -File -Filter $Name)
    if ($found.Count -ne 1) { throw "$($found.Count) source files named $Name" }
    $found[0].FullName
}
function Edit-Source([string]$Path, [string]$Pattern, [string]$Replacement) {
    $source = [IO.File]::ReadAllText($Path)
    $count = [regex]::Matches($source, $Pattern).Count
    if ($count -ne 1) { throw "plant pattern matches $count times in ${Path}: $Pattern" }
    [IO.File]::WriteAllText($Path, [regex]::Replace($source, $Pattern, $Replacement), [Text.UTF8Encoding]::new($false))
}
function Invoke-Bounded([string[]]$Arguments, [string]$Log) {
    $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $p = Start-Process dotnet -ArgumentList $quoted -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Log.out" -RedirectStandardError "$Log.err"
    $null = $p.Handle
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) { & taskkill /T /F /PID $p.Id | Out-Null; $code = -1 } else { $code = $p.ExitCode }
    Get-Content -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue | Add-Content -LiteralPath $Log
    Remove-Item -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue
    return $code
}
$plants = @(
    @{ Name = 'Pick reads context model'; Kind = 'model'; Expect = 'tree registrar model:' },
    @{ Name = 'catalogues captured at publication'; Kind = 'catalogue'; Expect = 'tree live catalogue:' },
    @{ Name = 'context fetches water eagerly'; Kind = 'water'; Expect = 'tree live reads' },
    @{ Name = 'PickPrefix returns held old registrar'; Kind = 'held'; Expect = 'tree current snapshot:' },
    @{ Name = 'coverage bridge tests Active'; Kind = 'coverage'; Expect = 'tree coverage: reports before context' },
    # (Kimi's review of V-R-Trees, P2) the exact witnesses
    @{ Name = 'coverage reported twice'; Kind = 'coverage-twice'; Expect = 'tree coverage: reports before context' },
    @{ Name = 'coverage warnings reordered'; Kind = 'coverage-order'; Expect = 'tree coverage report: notification' },
    @{ Name = 'coverage catch text changed'; Kind = 'coverage-catch'; Expect = 'tree coverage report: a failure' },
    @{ Name = 'site failure text changed'; Kind = 'site-text'; Expect = 'tree site failure: the first failure' },
    @{ Name = 'IColumnSites.SiteGrid returns false'; Kind = 'site-forwarder'; Expect = 'tree site forwarder' },
    @{ Name = 'pick failure text changed'; Kind = 'pick-text'; Mode = 'full'; Expect = 'vegetation lifecycle' },
    @{ Name = 'the pinned allowance restored'; Kind = 'allowance'; Mode = 'depgraph'; Expect = "Trees' src/Root entry fails when unused" }
)
$results = @(); $i = 0
foreach ($p in $plants) {
    $i++; $dir = Join-Path $Scratch "$i"
    New-Item -ItemType Directory $dir | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $dir
    if ($LASTEXITCODE) { throw "extract plant $i failed" }
    if ($SourceTree) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $SourceTree 'src') -Recurse -File -Filter '*.cs') {
            $relative = $file.FullName.Substring([IO.Path]::GetFullPath($SourceTree).TrimEnd('\').Length + 1)
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $dir $relative) -Force
        }
    }
    # git archive excludes restored package metadata. Reuse this worktree's existing restore; never restore here.
    foreach ($project in '', 'tests\CompositionTests') {
        $from = Join-Path (Join-Path $repo $project) 'obj'
        $into = Join-Path (Join-Path $dir $project) 'obj'
        New-Item -ItemType Directory -Force $into | Out-Null
        foreach ($file in Get-ChildItem -LiteralPath $from -File | Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name -like '*.nuget.g.props' -or $_.Name -like '*.nuget.g.targets' }) {
            Copy-Item -LiteralPath $file.FullName -Destination $into -Force
        }
    }
    Get-ChildItem -LiteralPath (Join-Path $repo 'tests\CompositionTests') -File -Filter '*.cs' | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $dir 'tests\CompositionTests') -Force
    }
    $trees = Find-Source $dir 'EarthTrees.cs'; $gen = Find-Source $dir 'EarthWorldGen.cs'; $context = Find-Source $dir 'WorldGenerationContext.cs'
    switch ($p.Kind) {
        'model' { Edit-Source $trees 'var\s+model\s*=\s*gen\.Model\s*;' 'var model = WorldGenerationContext.Current?.Model ?? gen.Model;' }
        'catalogue' {
            Edit-Source $context '(public\s+WorldGenerationContext\s*\()' 'internal readonly RegionalTreeCatalog TreePlantRegional, TreePlantDesert; $1'
            Edit-Source $context '(Passes\s*=\s*passes\s*;)' '$1 var treePlantGen = passes as EarthWorldGen; TreePlantRegional = treePlantGen?.RegionalTrees; TreePlantDesert = treePlantGen?.DesertTreeRanges;'
            Edit-Source $gen '(RegionalTreeCatalog\s+IPassState\.ICurrent\.RegionalTrees\s*=>)\s*RegionalTrees\s*;' '$1 WorldGenerationContext.Current?.TreePlantRegional;'
            Edit-Source $gen '(RegionalTreeCatalog\s+IPassState\.ICurrent\.DesertTreeRanges\s*=>)\s*DesertTreeRanges\s*;' '$1 WorldGenerationContext.Current?.TreePlantDesert;'
        }
        'water' { Edit-Source $context '(Passes\s*=\s*passes\s*;)' '$1 _ = (passes as EarthWorldGen)?.WaterTable;' }
        'held' {
            Edit-Source $trees '(var\s+gen\s*=\s*)(EarthWorldGen\.Instance|WorldGenerationContext\.Current\?\.Passes\.Current)(\s*;\s*if\s*\(\s*!ctxSet)' '$1TreePlantHeld($2)$3'
            Edit-Source $trees '(static\s+int\s+failureLogged\s*;)' '$1 static object treePlantHeld; static T TreePlantHeld<T>(T current) where T : class => (T)(treePlantHeld ??= current);'
        }
        'coverage-twice' {
            Edit-Source (Find-Source $dir 'PatchVanilla.cs') '(EarthTrees\.ReportCoverage\(([^;]*)\);)' '$1 EarthTrees.ReportCoverage($2);'
        }
        'coverage-order' {
            Edit-Source $trees '(?s)(if \(missing\.Length > 0\)[^\n]*\n)(\s*if \(unknown\.Length > 0\)[^\n]*\n)' '$2$1'
        }
        'coverage-catch' { Edit-Source $trees 'coverage could not be checked: \{0\}' 'coverage could not be checked - {0}' }
        'site-text' { Edit-Source $trees 'the column site failed; trees use the soil grid\.' 'the column site failed, trees use the soil grid.' }
        'site-forwarder' {
            Edit-Source (Find-Source $dir 'EarthWaterTable.cs') '(bool\s+IColumnSites\.SiteGrid\([^)]*\)\s*=>)\s*SiteGrid\([^)]*\)\s*;' '$1 false;'
        }
        'pick-text' { Edit-Source $trees 'Earth tree pick failed; vanilla' 'Earth tree pick failed: vanilla' }
        'allowance' {
            Edit-Source (Join-Path $dir 'tools\DepGraph\Layers.cs') 'foreach \(string f in fu\.May\.Where\(f => !fu\.Seen\.Contains\(f\)\)\)' 'foreach (string f in fu.May.Where(f => !fu.Seen.Contains(f) && !(fu.Folder == "src/Trees" && (f == "src/Root" || f == "src/WorldGen"))))'
        }
        'coverage' {
            Edit-Source (Find-Source $dir 'PatchVanilla.cs') '(?s)(\bvoid\s+LoadedTreesPostfix\s*\([^)]*\)\s*\{.*?var\s+gen\s*=\s*EarthWorldGen\.Instance\s*;)' '$1 if (gen?.Active != true) return;'
        }
    }
    $log = Join-Path $Scratch "$i.log"
    if ($p.Mode -eq 'depgraph') {
        foreach ($project in 'tests\DepGraphTests', 'tools\DepGraph') {
            $from = Join-Path (Join-Path $repo $project) 'obj'; $into = Join-Path (Join-Path $dir $project) 'obj'
            New-Item -ItemType Directory -Force $into | Out-Null
            Get-ChildItem -LiteralPath $from -File | Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name -like '*.nuget.g.*' } | Copy-Item -Destination $into -Force
        }
        $code = Invoke-Bounded @('build', '--no-restore', (Join-Path $dir 'tests\DepGraphTests'), '-c', 'Release', '-p:UseSharedCompilation=false', '-nologo', '-v:q') $log
        $built = -not $code
        $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
        if ($built) { $code = Invoke-Bounded @('run', '-c', 'Release', '--no-build', '--no-restore', '--project', (Join-Path $dir 'tests\DepGraphTests'), '--', $dir) $log }
        $failed = @(Get-Content -LiteralPath $log | Select-Object -Skip $before | Where-Object { "$_" -like '*FAIL*' -and "$_" -like "*$($p.Expect)*" }) | Select-Object -First 1
        $caught = $built -and $code -gt 0 -and $failed
        $results += [pscustomobject]@{ Plant = $p.Name; Status = $(if ($caught) { 'CAUGHT' } else { 'MISSED' }); Built = $built; Exit = $code; Line = "$failed" }
        Remove-Item -LiteralPath $dir -Recurse -Force
        continue
    }
    $code = Invoke-Bounded @('build', '--no-restore', (Join-Path $dir 'EarthMap.csproj'), '-c', 'Release', '-p:UseSharedCompilation=false', '-p:SkipPackage=true', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log
    if (-not $code) { $code = Invoke-Bounded @('build', '--no-restore', (Join-Path $dir 'tests\CompositionTests'), '-c', 'Release', '-p:UseSharedCompilation=false', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log }
    $built = -not $code
    $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
    $mode = if ($p.Mode -eq 'full') { @() } else { @('--tree-reads') }
    if ($built) { $code = Invoke-Bounded (@('run', '-c', 'Release', '--no-build', '--no-restore', '--project', (Join-Path $dir 'tests\CompositionTests'), '--') + $mode) $log }
    $failed = @(Get-Content -LiteralPath $log | Select-Object -Skip $before | Where-Object { "$_" -like 'FAILED:*' }) | Select-Object -First 1
    $caught = $built -and $code -gt 0 -and "$failed" -like "*$($p.Expect)*"
    $results += [pscustomobject]@{ Plant = $p.Name; Status = $(if ($caught) { 'CAUGHT' } else { 'MISSED' }); Built = $built; Exit = $code; Line = "$failed" }
    Remove-Item -LiteralPath $dir -Recurse -Force
}
$results | Format-Table -AutoSize -Wrap | Out-String -Width 220 | Write-Host
if (@($results | Where-Object { $_.Status -eq 'MISSED' }).Count) { Write-Host 'FAIL a tree plant was not caught'; exit 1 }
Write-Host "PASS $(@($results | Where-Object { $_.Status -eq 'CAUGHT' }).Count) tree plants caught"
