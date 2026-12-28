<#
SU-0013 V-R-Wire, target.md 20.7 items 4-5. One regex edit per git-archive copy of HEAD; the working WireChecks.cs
and Program.cs are overlaid so this also runs before the ruler commit. Find-Source follows V's file moves.
The two premature-publication plants stop the actual builder until a background hook reader has observed the state.
The old-shape catalogue plant moves today's lookup to StartServerSide. The exact capture-at-Wire and eager factory
plants need the new Wire members: they are explicitly SKIPPED until those members exist, then must be caught.
Builds/runs are sequential, bounded, and count only a named FAILED line from WireChecks as a catch. A compile error,
timeout, unrelated failure or successful run is not a catch. Scratch must be empty; the caller deletes it afterwards.
#>
param(
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\wire-plants',
    [string]$Ref = 'HEAD',
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [int]$TimeoutSeconds = 180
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
    return $found[0].FullName
}
function Edit-Source([string]$Path, [string]$Pattern, [string]$Replacement) {
    $text = [IO.File]::ReadAllText($Path)
    $n = [regex]::Matches($text, $Pattern).Count
    if ($n -ne 1) { throw "plant pattern matches $n times in ${Path}: $Pattern" }
    [IO.File]::WriteAllText($Path, [regex]::Replace($text, $Pattern, $Replacement), [Text.UTF8Encoding]::new($false))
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
    @{ Name = 'plants state published before gates fill'; File = 'EarthPlants.cs'; Kind = 'plant-state'; Expect = 'wire gate interleave: every published plant/fauna state is complete or null' },
    @{ Name = 'fauna state published before mappings fill'; File = 'EarthFauna.cs'; Kind = 'fauna-state'; Expect = 'wire gate interleave: every published plant/fauna state is complete or null' },
    @{ Name = 'old shape catalogue captured at server start'; File = 'EarthPlants.cs'; Kind = 'old-placement'; Expect = 'wire late catalogue:' },
    @{ Name = 'placement catalogue captured at wiring'; File = 'EarthPlants.cs'; Kind = 'wire-placement'; Expect = 'wire oracle (new Wire): EarthPlants invokes no factory' },
    @{ Name = 'fauna factory invoked during wiring'; File = 'EarthFauna.cs'; Kind = 'wire-factory'; Expect = 'wire oracle (new Wire): EarthFaunaSystem invokes no factory' }
)
$results = @()
$i = 0
foreach ($p in $plants) {
    $i++
    $dir = Join-Path $Scratch "$i"
    New-Item -ItemType Directory $dir | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $dir
    if ($LASTEXITCODE) { throw "extract plant $i failed" }
    foreach ($f in 'tests\CompositionTests\WireChecks.cs', 'tests\CompositionTests\Program.cs') {
        Copy-Item -LiteralPath (Join-Path $repo $f) -Destination (Join-Path $dir $f) -Force
    }
    $file = Find-Source $dir $p.File
    $source = [IO.File]::ReadAllText($file)
    $hasWire = $source -match '\binternal\s+void\s+Wire\s*\('
    $skip = if ($p.Kind -like 'wire-*' -and -not $hasWire) { 'needs new Wire member' }
        elseif ($p.Kind -eq 'old-placement' -and $hasWire) { 'old lookup replaced by Wire (exact capture plant runs instead)' } else { $null }
    if ($skip) {
        $results += [pscustomobject]@{ Plant = $p.Name; Status = 'SKIPPED'; Built = $false; Exit = $null; Line = $skip }
        continue
    }
    switch ($p.Kind) {
        'plant-state' {
            $model = [regex]::Match($source, 'new\s+State\(placement\?\.Geography\s*\?\?\s*catalog\.Geography,\s*(?<model>\w+\.Model),\s*gates,').Groups['model'].Value
            if (-not $model) { throw 'plant-state: no model expression in State construction' }
            $pattern = '(?s)(?<head>void\s+BuildGates\(BlockPatchConfig\s+bpc\)\s*\{.*?var\s+gates\s*=\s*new\s+Dictionary<BlockPatch,\s*PlantGate>\(ReferenceEqualityComparer.Instance\);\s*var\s+limitsReplaced\s*=\s*new\s+HashSet<BlockPatch>\(ReferenceEqualityComparer.Instance\);)'
            $replacement = 'static System.Action WirePlantPublished; ${head} state = new State(placement?.Geography ?? catalog.Geography, ' + $model + ', gates, limitsReplaced, 0, 0, 0, 0, 0); WirePlantPublished?.Invoke();'
        }
        'fauna-state' {
            $model = [regex]::Match($source, 'state\s*=\s*new\s+State\s*\{\s*Catalog=catalog,\s*Model=(?<model>\w+\.Model),').Groups['model'].Value
            if (-not $model) { throw 'fauna-state: no model expression in State publication' }
            $pattern = '(?s)(?<head>void\s+InitializeOrDisable\(\)\s*\{.*?var\s+byCode\s*=\s*new\s+Dictionary<AssetLocation,\s*Mapping>\(\);)'
            $replacement = 'static System.Action WirePlantPublished; ${head} state = new State { Catalog=catalog, Model=' + $model + ', ByCode=byCode, Controlled=controlled, Epoch=1 }; WirePlantPublished?.Invoke();'
        }
        'old-placement' {
            $pattern = '(?s)(?<head>public\s+override\s+void\s+StartServerSide\(ICoreServerAPI\s+sapi\)\s*\{\s*api\s*=\s*sapi;)(?<middle>.*?)placement\s*=\s*api\.ModLoader\.GetModSystem<EarthPlacement>\(\)\?\.Catalogue;'
            $replacement = '${head} placement = api.ModLoader.GetModSystem<EarthPlacement>()?.Catalogue; ${middle} /* captured before WorldReady */'
        }
        'wire-placement' {
            $pattern = '(?s)(?<head>internal\s+void\s+Wire\s*\(\s*EarthRoot\s+\w+\s*,.*?(?:System\.)?Func<PlacementCatalogue>\s+(?<catalogue>\w+)\s*\))\s*(?:\{(?<body>.*?)\}|=>\s*(?<expression>.*?);)'
            $replacement = '${head} { var wireCapturedCatalogue = ${catalogue}(); ${catalogue} = () => wireCapturedCatalogue; ${body} ${expression}; }'
        }
        'wire-factory' {
            $pattern = '(?s)(?<head>internal\s+void\s+Wire\s*\(\s*EarthRoot\s+\w+\s*,\s*(?:System\.)?Func<Harmony,\s*IBoundTable>\s+(?<bind>\w+)\s*\))\s*(?:\{(?<body>.*?)\}|=>\s*(?<expression>.*?);)'
            $replacement = '${head} { _ = ${bind}(new Harmony("earth.regionalfauna")); ${body} ${expression}; }'
        }
    }
    Edit-Source $file $pattern $replacement
    $log = Join-Path $Scratch "$i.log"
    $code = Invoke-Bounded @('build', (Join-Path $dir 'EarthMap.csproj'), '-c', 'Release', '-p:UseSharedCompilation=false', '-p:SkipPackage=true', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log
    if (-not $code) { $code = Invoke-Bounded @('build', (Join-Path $dir 'tests\CompositionTests'), '-c', 'Release', '-p:UseSharedCompilation=false', "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') $log }
    $built = -not $code
    $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
    if ($built) { $code = Invoke-Bounded @('run', '-c', 'Release', '--no-build', '--project', (Join-Path $dir 'tests\CompositionTests'), '--', $dir) $log }
    $out = @(Get-Content -LiteralPath $log | Select-Object -Skip $before)
    $failLine = @($out | Where-Object { "$_" -like 'FAILED:*' }) | Select-Object -First 1
    $caught = $built -and $code -gt 0 -and "$failLine" -like "*$($p.Expect)*"
    $results += [pscustomobject]@{ Plant = $p.Name; Status = $(if ($caught) { 'CAUGHT' } else { 'MISSED' }); Built = $built; Exit = $code; Line = "$failLine" }
}
$results | Format-Table -AutoSize -Wrap | Out-String -Width 220 | Write-Host
$runnable = @($results | Where-Object { $_.Status -ne 'SKIPPED' })
$skipped = @($results | Where-Object { $_.Status -eq 'SKIPPED' })
if (@($runnable | Where-Object { $_.Status -ne 'CAUGHT' }).Count) { Write-Host 'FAIL a wire plant was not caught'; exit 1 }
Write-Host "PASS all $($runnable.Count) of $($runnable.Count) runnable wire plants caught; skipped $($skipped.Count)"
