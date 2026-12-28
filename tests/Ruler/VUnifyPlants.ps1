<#
SU-0013 V-Unify (target.md 20.5, 20.7 "Unification probes"). One fault per git-archive copy of -Ref in a unified body or
at a unified call; the copy's EarthMap.dll is measured by this checkout's ruler (built once into Scratch\ruler) with the
vegetation level or level A on new-earth-200, and compared with the unplanted copy measured the same way first. A plant
is CAUGHT only when the copy builds and either the ruler runs and a differing measure line matches its Expect (the
measure the unification's probe adds) or the ruler fails with the plant's named Fail line (a probe that checks against
its own reference expression); a build failure, timeout, crash, equal output or another difference is MISSED. No game,
bench or network is run. Scratch must be empty; the caller deletes it.
#>
param(
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\vunify-plants',
    [string]$Ref = 'HEAD',
    [string]$Store = (Join-Path $env:APPDATA 'VintagestoryData\ModData\earth'),
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [int]$TimeoutSeconds = 1200
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ((Test-Path -LiteralPath $Scratch) -and @(Get-ChildItem -LiteralPath $Scratch -Force).Count) { throw 'plant folder must be empty' }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$archive = Join-Path $Scratch 'tree.tar'
& git -C $repo archive --format=tar --output=$archive $Ref
if ($LASTEXITCODE) { throw 'git archive failed' }
$params = Join-Path $repo 'tests\Ruler\matrix\params\new-earth-200.params.txt'

function Edit-File([string]$Path, [string]$Pattern, [string]$Replacement) {
    $text = [IO.File]::ReadAllText($Path)
    $count = [regex]::Matches($text, $Pattern).Count
    if ($count -ne 1) { throw "plant pattern matches $count times in ${Path}: $Pattern" }
    [IO.File]::WriteAllText($Path, [regex]::Replace($text, $Pattern, $Replacement), [Text.UTF8Encoding]::new($false))
}
function Invoke-Bounded([string]$Exe, [string[]]$Arguments, [string]$Log) {
    $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $p = Start-Process $Exe -ArgumentList $quoted -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Log.out" -RedirectStandardError "$Log.err"
    $null = $p.Handle
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) { & taskkill /T /F /PID $p.Id | Out-Null; $code = -1 } else { $code = $p.ExitCode }
    Get-Content -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue | Add-Content -LiteralPath $Log
    Remove-Item -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue
    return $code
}
# the ruler, from this checkout, beside which each copy's EarthMap.dll is put in turn
$ruler = Join-Path $Scratch 'ruler'
if ((Invoke-Bounded 'dotnet' @('build', (Join-Path $repo 'tests\Ruler\EarthRuler.csproj'), '-c', 'Release', '-o', $ruler,
        "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') (Join-Path $Scratch 'ruler.log')) -ne 0) { throw 'ruler build failed' }

function Measure-Copy([string]$Dir, [string]$Kind, [string]$Out, [string]$Log) {
    $mod = Join-Path $Dir 'bin\Release\mod'
    foreach ($f in 'EarthMap.dll', 'EarthMap.pdb') { Copy-Item -LiteralPath (Join-Path $mod $f) -Destination $ruler -Force }
    $arguments = if ($Kind -eq 'vegetation') { @((Join-Path $ruler 'EarthRuler.dll'), 'vegetation', $mod, $Out) }
        else { @((Join-Path $ruler 'EarthRuler.dll'), 'levela', $mod, $Store, $params, $Out) }
    $env:EARTH_DATA = $Store
    return Invoke-Bounded 'dotnet' $arguments $Log
}
# the measure lines alone (the vegetation level's second line names the DLL measured)
function Measures([string]$File) { @(Get-Content -LiteralPath $File | Where-Object { $_ -notmatch '^earth ' }) }

function New-Copy([string]$Dir, [string]$Log, [hashtable]$Plant) {
    New-Item -ItemType Directory $Dir | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $Dir
    if ($LASTEXITCODE) { throw "extract $Dir failed" }
    # git archive leaves out restored package metadata: reuse this checkout's restore; never restore here
    $into = Join-Path $Dir 'obj'
    New-Item -ItemType Directory -Force $into | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'obj') -File | Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name -like '*.nuget.g.*' }) {
        Copy-Item -LiteralPath $file.FullName -Destination $into -Force
    }
    if ($Plant) { Edit-File (Join-Path $Dir $Plant.File) $Plant.Pattern $Plant.Replacement }
    return (Invoke-Bounded 'dotnet' @('build', '--no-restore', (Join-Path $Dir 'EarthMap.csproj'), '-c', 'Release', '-p:UseSharedCompilation=false',
        '-p:SkipPackage=true', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $Log) -eq 0
}

$plants = @(
    @{ Name = 'temperature distance promoted to double'; Kind = 'vegetation'; File = 'src\Trees\Core\RegionalTreeCatalog.cs'
       Pattern = 'dT = Math\.Abs\(s\.Temp - \(min \+ max\) / 2\) / \(\(max - min\) / 2\);'
       Replacement = 'dT = (float)(Math.Abs(s.Temp - (min + max) / 2.0) / ((max - min) / 2.0));'; Expect = '^measure (EvalGroup|EvalVanilla) '
       Fail = 'changed literal row510\.RegionalTreePicker\.Eval(Group|Vanilla)\.' },
    @{ Name = 'temperature distance subtracted in double (literals kept)'; Kind = 'vegetation'; File = 'src\Trees\Core\RegionalTreeCatalog.cs'
       Pattern = 'dT = Math\.Abs\(s\.Temp - \(min \+ max\) / 2\) / \(\(max - min\) / 2\);'
       Replacement = 'dT = (float)(Math.Abs((double)s.Temp - (min + max) / 2) / ((max - min) / 2));'; Expect = '^measure (EvalGroup|EvalVanilla) ' },
    @{ Name = 'temperature envelope end made inclusive'; Kind = 'vegetation'; File = 'src\Trees\Core\RegionalTreeCatalog.cs'
       Pattern = '(static bool TemperatureDistance[\s\S]*?)if \(s\.Temp < min \|\| s\.Temp > max\) return false;'
       Replacement = '${1}if (s.Temp <= min || s.Temp > max) return false;'; Expect = '^measure (EvalGroup|EvalVanilla) ' },
    @{ Name = 'noise smoothing regrouped'; Kind = 'vegetation'; File = 'src\Kernel\Core\StableHash.cs'
       Pattern = 'static double Smooth\(double t\) => t \* t \* \(3 - 2 \* t\);'; Replacement = 'static double Smooth(double t) => t * (t * (3 - 2 * t));'
       Expect = '^measure ValueNoise ' },
    @{ Name = 'meadow range clamped at its default'; Kind = 'vegetation'; File = 'src\OpenLand\Core\OpenLandRules.cs'
       Pattern = 'ReadSetting\(stored, RangeDefault, null\)'; Replacement = 'ReadSetting(stored, RangeDefault, RangeDefault)'; Expect = '^measure RangeSetting' },
    @{ Name = 'snow line rain range shifted'; Kind = 'vegetation'; File = 'src\Surface\Core\AlpineSurfaceFacts.cs'
       Pattern = 'Geo\.SmoothStep\(\(rain - SnowLineRainMinimum\) / SnowLineRainRange\)'
       Replacement = 'Geo.SmoothStep((rain - SnowLineRainMinimum - 1) / SnowLineRainRange)'; Expect = '^measure SnowLine\.candidate '; Fail = 'SnowLine differs at' },
    @{ Name = "the chunk's snow line reads other rain"; Kind = 'vegetation'; File = 'src\Surface\AlpineSurfacePass.cs'
       Pattern = 'AlpineSurfaceFacts\.SnowLine\(Climate\.Rain\)'; Replacement = 'AlpineSurfaceFacts.SnowLine(Climate.Rain + 200)'
       Expect = '^measure SnowLine call '; Fail = 'SnowLine call in EarthMap\.AlpineSurfacePass\+SurfaceChunk\.\.ctor changed' },
    @{ Name = "the column's snow line reads the chunk's rain"; Kind = 'vegetation'; File = 'src\Surface\AlpineSurfacePass.cs'
       Pattern = 'AlpineSurfaceFacts\.SnowLine\(localRain\)'; Replacement = 'AlpineSurfaceFacts.SnowLine(s.Climate.Rain)'
       Expect = '^measure SnowLine call '; Fail = 'SnowLine call in EarthMap\.AlpineSurfacePass\.Column changed' },
    @{ Name = "generation's fire fuel lapse halved"; Kind = 'levela'; File = 'src\OpenLand\Core\OpenLandField.cs'
       Pattern = '(NaturalFire\.Fuel FireFuel\(int cx, int cz\)[\s\S]*?)double dryness = SummerDrynessAt\(geo\.Lat, geo\.Lon, lapse\);'
       Replacement = '${1}double dryness = SummerDrynessAt(geo.Lat, geo.Lon, 0.5 * lapse);'; Expect = '^measure ecology\.(treekeep|openland) ' },
    @{ Name = "the expected keep's dryness without its lapse"; Kind = 'levela'; File = 'src\OpenLand\Core\OpenLandField.cs'
       Pattern = '(public double ExpectedTreeKeep[\s\S]*?)double dryness = SummerDrynessAt\(geo\.Lat, geo\.Lon, lapse\);'
       Replacement = '${1}double dryness = SummerDrynessAt(geo.Lat, geo.Lon, 0);'; Expect = '^measure ecology\.expectedkeep ' },
    @{ Name = "the diagnostic text's lapse changed"; Kind = 'levela'; File = 'src\OpenLand\Core\OpenLandField.cs'
       Pattern = 'SummerDrynessAt\(geo\.Lat, geo\.Lon, ClimateSampler\.LapsePerMetre \* Math\.Max\(0, t\.Hand\[s\]\)\)'
       Replacement = 'SummerDrynessAt(geo.Lat, geo.Lon, ClimateSampler.LapsePerMetre * Math.Max(0, t.Hand[s] + 100))'; Expect = '^measure ecology\.forestdescribe ' }
)

# the unplanted copy, measured both ways
$base = Join-Path $Scratch 'base'
if (-not (New-Copy $base (Join-Path $Scratch 'base.log') $null)) { throw 'the unplanted copy does not build' }
$reference = @{}
foreach ($kind in 'vegetation', 'levela') {
    $out = Join-Path $Scratch "base.$kind.txt"
    if ((Measure-Copy $base $kind $out (Join-Path $Scratch 'base.log')) -ne 0) { throw "the unplanted copy's $kind run failed" }
    $reference[$kind] = Measures $out
}
Remove-Item -LiteralPath $base -Recurse -Force

$results = @(); $i = 0
foreach ($p in $plants) {
    $i++; $dir = Join-Path $Scratch "$i"; $log = Join-Path $Scratch "$i.log"; $out = Join-Path $Scratch "$i.txt"
    $built = New-Copy $dir $log $p
    $code = $null; $differ = @(); $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
    if ($built) {
        $code = Measure-Copy $dir $p.Kind $out $log
        if ($code -eq 0) { $differ = @(Compare-Object $reference[$p.Kind] (Measures $out) | ForEach-Object { $_.InputObject }) }
    }
    $hit = @($differ | Where-Object { $_ -match $p.Expect })
    if ($built -and $code -gt 0 -and $p.Fail) { $hit = @(Get-Content -LiteralPath $log | Select-Object -Skip $before | Where-Object { $_ -match $p.Fail }) }
    $caught = $built -and $hit.Count -gt 0 -and ($code -eq 0 -or ($code -gt 0 -and $p.Fail))
    $results += [pscustomobject]@{ Plant = $p.Name; Status = $(if ($caught) { 'CAUGHT' } else { 'MISSED' }); Built = $built; Exit = $code
        Differ = $differ.Count; Line = $(if ($hit.Count) { $hit[0].Substring(0, [Math]::Min(100, $hit[0].Length)) } else { '' }) }
    Remove-Item -LiteralPath $dir -Recurse -Force
}
$results | Format-Table -AutoSize -Wrap | Out-String -Width 260 | Write-Host
if (@($results | Where-Object { $_.Status -eq 'MISSED' }).Count) { Write-Host 'FAIL a V unify plant was not caught'; exit 1 }
Write-Host "PASS $($results.Count) V unify plants caught"
