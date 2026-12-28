<#
(SU-0013 step V, target.md 20.7 items 3 and 8) Planted faults the vegetation lifecycle checks
(tests\CompositionTests\VegetationLifecycleChecks.cs) must catch. Each plant is a source copy of this tree (git archive
of -Ref, plus the working copy's two lifecycle files), one edit, a build of EarthMap and CompositionTests, and a run that
must fail with the plant's message. No worktree file is changed.
The edits are regular expressions over the hooks' statements, written to match both the registrar read of today
(EarthWorldGen.Instance) and the context read V-Narrow-Coral and V-Narrow-Trees put in its place
(WorldGenerationContext.Current?.Passes.Current), so the same plants run on both sides of the change.
Not planted here: a catalogue captured before loading (20.7 item 3). The offline pick fails before it reads the
catalogue, and the live catalogue read through the narrow interface does not exist before V-Narrow-Trees: V-R-Trees
plants it against that member.
#>
param(
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\lifecycle-plants',
    [string]$Ref = 'HEAD',
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ((Test-Path -LiteralPath $Scratch) -and @(Get-ChildItem -LiteralPath $Scratch -Force).Count) { throw 'plant folder must be empty' }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$archive = Join-Path $Scratch 'tree.tar'
& git -C $repo archive --format=tar --output=$archive $Ref
if ($LASTEXITCODE) { throw 'git archive failed' }

function Edit-Source([string]$Path, [string]$Pattern, [string]$Replacement) {
    $text = [IO.File]::ReadAllText($Path)
    $n = [regex]::Matches($text, $Pattern).Count
    if ($n -ne 1) { throw "plant pattern matches $n times in ${Path}: $Pattern" }
    [IO.File]::WriteAllText($Path, [regex]::Replace($text, $Pattern, $Replacement), [Text.UTF8Encoding]::new($false))
}

# The one source file of this name under the copy's src (V-Move puts the vegetation files in their mechanics' folders).
function Find-Source([string]$Root, [string]$Name) {
    $found = @(Get-ChildItem -LiteralPath (Join-Path $Root 'src') -Recurse -File -Filter $Name)
    if ($found.Count -ne 1) { throw "$($found.Count) source files named $Name" }
    return $found[0].FullName
}

# Runs dotnet with its output in $Log; a run past the timeout is killed with its child processes and counts as exit -1.
function Invoke-Bounded([string[]]$Arguments, [string]$Log) {
    $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $p = Start-Process dotnet -ArgumentList $quoted -NoNewWindow -PassThru -RedirectStandardOutput "$Log.out" -RedirectStandardError "$Log.err"
    $null = $p.Handle
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) { & taskkill /T /F /PID $p.Id | Out-Null; $code = -1 } else { $code = $p.ExitCode }
    Get-Content -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue | Add-Content -LiteralPath $Log
    Remove-Item -LiteralPath "$Log.out", "$Log.err" -ErrorAction SilentlyContinue
    return $code
}

$gen = '(?:EarthWorldGen\.Instance|WorldGenerationContext\.Current\?\.Passes\.Current)'
$coralGuard = 'if\s*\(\s*gen\?\.Active\s*!=\s*true\s*\|\|\s*gen\.Model\s*==\s*null\s*\)\s*return\s+true;'
$plants = @(
    @{ Name = 'coral guard without Active'; File = 'EarthCorals.cs'
       Edits = @(, @($coralGuard, 'if(gen==null || gen.Model==null) return true;'))
       Expect = 'the coral hook reached' },
    @{ Name = 'coral guard on the published context instead of Active'; File = 'EarthCorals.cs'
       Edits = @(, @($coralGuard, 'if(WorldGenerationContext.Current==null || gen==null || gen.Model==null) return true;'))
       Expect = 'the coral hook reached' },
    @{ Name = 'coral holds the first generator'; File = 'EarthCorals.cs'
       Edits = @(@("var\s+gen\s*=\s*($gen)\s*;", 'var gen=Held($1);'),
                 @('\[System\.ThreadStatic\]\s*static\s+bool\s+cacheActive;', 'static object held; static T Held<T>(T v) where T : class => (T)(held ??= v); [System.ThreadStatic] static bool cacheActive;'))
       Expect = 'the coral hook reached' },
    @{ Name = "coral reads the context's model, not the registrar's"; File = 'EarthCorals.cs'
       Edits = @(, @('var\s+model\s*=\s*gen\.Model\s*;', 'var model=WorldGenerationContext.Current?.Model ?? gen.Model;'))
       Expect = 'the coral hook reached' },
    @{ Name = 'tree pick fetches the water table eagerly'; File = 'EarthTrees.cs'
       Edits = @(, @("(var\s+gen\s*=\s*$gen\s*;)(\s*)(if\s*\(\s*!ctxSet)", '$1$2_ = gen?.WaterTable;$2$3'))
       Expect = 'API' },
    @{ Name = 'tree pick reads the generator once per chunk scope'; File = 'EarthTrees.cs'
       Edits = @(@("var\s+gen\s*=\s*($gen)\s*;(\s*if\s*\(\s*!ctxSet)", 'var gen = ScopeHeld($1);$2'),
                 @('ctxOwner=__instance;', 'ctxOwner=__instance; scopeHeld=null;'),
                 @('static\s+int\s+failureLogged;', 'static int failureLogged; [ThreadStatic] static object scopeHeld; static T ScopeHeld<T>(T v) where T : class => (T)(scopeHeld ??= v);'))
       Expect = 'one chunk scope' },
    @{ Name = 'site grid looks up the water table before its cache check'; File = 'EarthTrees.cs'
       Edits = @(, @('(\s*)(long\s+key\s*=\s*\(\(long\)\(x\s*>>\s*5\))', '$1_ = gen.WaterTable;$1$2'))
       Expect = 'site grid' },
    @{ Name = 'disposing the old world withdraws the newer context'; File = 'EarthWorldGen.cs'
       Edits = @(, @('WorldGenerationContext\.Withdraw\(context\);(\s*// \(C-R2\))', 'WorldGenerationContext.Publish(null);$1'))
       Expect = 'the published context' },
    @{ Name = 'coral attempt keeps the cache an earlier attempt left'; File = 'EarthCorals.cs'
       Edits = @(, @('if\s*\(\s*!cacheActive\s*\)\s*cache\?\.Clear\(\);', ''))
       Expect = 'coral scope' },
    @{ Name = 'tree chunk finalizer keeps the inner owner'; File = 'EarthTrees.cs'
       Edits = @(, @('ctxOwner=__state\.Owner;\s*', ''))
       Expect = 'tree scope' },
    @{ Name = 'tree chunk finalizer keeps the inner chunk'; File = 'EarthTrees.cs'
       Edits = @(, @('ctxX=__state\.X;\s*ctxZ=__state\.Z;\s*', ''))
       Expect = 'tree scope' }
)
$results = @()
$i = 0
foreach ($p in $plants) {
    $i++
    $dir = Join-Path $Scratch "$i"
    New-Item -ItemType Directory $dir | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $dir
    if ($LASTEXITCODE) { throw "extract plant $i failed" }
    foreach ($f in 'tests\CompositionTests\VegetationLifecycleChecks.cs', 'tests\CompositionTests\Program.cs') { Copy-Item -LiteralPath (Join-Path $repo $f) -Destination (Join-Path $dir $f) -Force }
    $file = Find-Source $dir $p.File
    foreach ($e in $p.Edits) { Edit-Source $file $e[0] $e[1] }
    $log = Join-Path $Scratch "$i.log"
    $code = Invoke-Bounded @('build', (Join-Path $dir 'EarthMap.csproj'), '-c', 'Release', '-p:UseSharedCompilation=false', '-p:SkipPackage=true', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log
    if (-not $code) { $code = Invoke-Bounded @('build', (Join-Path $dir 'tests\CompositionTests'), '-c', 'Release', '-p:UseSharedCompilation=false', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log }
    $built = -not $code
    $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
    if ($built) { $code = Invoke-Bounded @('run', '-c', 'Release', '--no-build', '--project', (Join-Path $dir 'tests\CompositionTests'), '--', $dir) $log }
    $out = @(Get-Content -LiteralPath $log | Select-Object -Skip $before)
    $failLine = @($out | Where-Object { "$_" -like 'FAILED:*' }) | Select-Object -First 1
    $caught = $built -and $code -gt 0 -and "$failLine" -like "*$($p.Expect)*"
    $results += [pscustomobject]@{ Plant = $p.Name; Built = $built; Exit = $code; Caught = $caught; Line = "$failLine" }
}
$results | Format-List | Out-String | Write-Host
if (@($results | Where-Object { -not $_.Caught }).Count) { Write-Host 'FAIL a plant was not caught'; exit 1 }
Write-Host "PASS all $($results.Count) lifecycle plants caught"
