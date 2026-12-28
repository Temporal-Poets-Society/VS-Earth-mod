<#
SU-0013 V-Readers (target.md 20.4 "Resources on every target", 20.7 items 6-7). One fault per git-archive copy of -Ref; the
copy is built and measured with this checkout's DataTablesTests (reflection only, no reference to Earth's code), on the
copy's root. Only a built, bounded run whose named check fails (the line in Expect) is CAUGHT; a build failure, timeout,
pass or another failure is MISSED. The allowance-level faults (an unexpected resource line, a changed existing line) are
tools/Invoke-Ruler.Tests.ps1's. No game, bench or network is run. Scratch must be empty; the caller deletes it.
#>
param(
    [string]$Scratch = 'C:\VS mods\work\su-0013\v\vdata-plants',
    [string]$Ref = 'HEAD',
    [string]$VintageStoryPath = (Join-Path $env:APPDATA 'Vintagestory'),
    [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tables = Join-Path $repo 'tests\DataTablesTests\bin\Release\net8.0\DataTablesTests.dll'
if (-not (Test-Path -LiteralPath $tables)) { throw "build tests\DataTablesTests first ($tables)" }
if ((Test-Path -LiteralPath $Scratch) -and @(Get-ChildItem -LiteralPath $Scratch -Force).Count) { throw 'plant folder must be empty' }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$archive = Join-Path $Scratch 'tree.tar'
& git -C $repo archive --format=tar --output=$archive $Ref
if ($LASTEXITCODE) { throw 'git archive failed' }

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
function Build([string]$Dir, [string]$Project, [string[]]$Extra, [string]$Log) {
    Invoke-Bounded 'dotnet' (@('build', '--no-restore', (Join-Path $Dir $Project), '-c', 'Release', '-p:UseSharedCompilation=false',
        "-p:VintageStoryPath=$VintageStoryPath", '-nologo', '-v:q') + $Extra) $Log
}

# Kind: oracle (build EarthMap, DataTablesTests <root>), targets (also Glo90Convert and the zip, then --targets), stale
# (pack the zip, plant, rebuild the DLL only, then --targets).
$plants = @(
    @{ Name = 'a forest weight one float step higher'; Kind = 'oracle'; File = 'data\tree-forest-mixes-1.tsv'
       Pattern = '(?m)^(boreal\t1\t3\t)0\.8\t'; Replacement = ('${1}0.8000001' + "`t"); Expect = 'error tree.mix.boreal|tree.mix.boreal 9 ' },
    @{ Name = 'two legacy groups rows swapped'; Kind = 'oracle'; File = 'data\tree-legacy-groups-1.tsv'
       Pattern = '(?m)^(game:scotspine\tpine)\n(game:mountainpine\tpine)\n(game:larch\tlarch)$'; Replacement = '${1}
${3}
${2}'; Expect = 'tree.legacy 23 ' },
    @{ Name = 'a soil list name dropped'; Kind = 'oracle'; File = 'data\site-soil-lists-1.tsv'
       Pattern = '(?m)^poor-groups\tPlinthosols\n'; Replacement = ''; Expect = 'soil.poor-groups 4 ' },
    @{ Name = 'a malformed soil row (three fields)'; Kind = 'oracle'; File = 'data\site-soil-lists-1.tsv'
       Pattern = '(?m)^(clay-groups\tVertisols)$'; Replacement = ('${1}' + "`t" + 'x'); Expect = 'error soil.' },
    @{ Name = 'an EIVE code twice'; Kind = 'oracle'; File = 'data\tree-eive-regions-1.tsv'
       Pattern = '(?m)^(FIN)$'; Replacement = '${1}
FIN'; Expect = 'error tree.eive' },
    @{ Name = 'a desert genus without its space'; Kind = 'oracle'; File = 'src\Trees\Core\RegionalTreeCatalog.cs'
       Pattern = '"genus" => \(name \+ " ", \(string\)null\)'; Replacement = '"genus" => (name, (string)null)'; Expect = 'error tree.desert|tree.desert 6 ' },
    @{ Name = 'Classify reads another list'; Kind = 'oracle'; File = 'src\OpenLand\Core\SiteDrivers.cs'
       Pattern = 'if \(s\.Is\(PoorGroups\)\) r\.Richness = 0;'; Replacement = 'if (s.Is(SandyGroups)) r.Richness = 0;'; Expect = 'FAIL SiteSoil.Classify' },
    @{ Name = 'the desert table missing from EarthMap.csproj'; Kind = 'oracle'; File = 'EarthMap.csproj'
       Pattern = '(?m)^    <EmbeddedResource Include="data\\tree-desert-taxa-1\.tsv" LogicalName="EarthMap\.tree-desert-taxa-1\.tsv" />\r?\n'; Replacement = ''; Expect = 'error tree.desert FileNotFoundException' },
    @{ Name = 'legacy groups published before filled'; Kind = 'oracle'; File = 'src\Trees\Core\RegionalTreeCatalog.cs'
       Pattern = '(?s)static readonly Dictionary<string, int> legacyGroups = ReadLegacyGroups\(\);(.*?)var groups = new Dictionary<string, int>\(StringComparer\.Ordinal\);'
       Replacement = 'static Dictionary<string, int> legacyGroups = ReadLegacyGroups(); internal static System.Action PublicationHook;${1}var groups = new Dictionary<string, int>(StringComparer.Ordinal); if (legacyGroups != null) { legacyGroups = groups; PublicationHook?.Invoke(); }'
       Expect = 'FAIL publication of tree.legacy' },
    @{ Name = 'a wrong LogicalName in Glo90Convert'; Kind = 'targets'; File = 'tools\Glo90Convert\Glo90Convert.csproj'
       Pattern = 'LogicalName="EarthMap\.tree-forest-mixes-1\.tsv"'; Replacement = 'LogicalName="EarthMap.tree-forest-mixes.tsv"'; Expect = 'FAIL .*Glo90Convert.dll' },
    @{ Name = 'a stale packed DLL'; Kind = 'stale'; File = 'src\OpenLand\Core\SiteDrivers.cs'
       Pattern = 'appears twice in the \{list\} list'; Replacement = 'appears twice in list {list}'; Expect = "FAIL the zip's EarthMap.dll is the measured build" }
)
$results = @(); $i = 0
foreach ($p in $plants) {
    $i++; $dir = Join-Path $Scratch "$i"; $log = Join-Path $Scratch "$i.log"
    New-Item -ItemType Directory $dir | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $dir
    if ($LASTEXITCODE) { throw "extract plant $i failed" }
    # git archive leaves out restored package metadata: reuse this checkout's restore; never restore here
    foreach ($project in '', 'tools\Glo90Convert') {
        $into = Join-Path (Join-Path $dir $project) 'obj'
        New-Item -ItemType Directory -Force $into | Out-Null
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path (Join-Path $repo $project) 'obj') -File | Where-Object { $_.Name -eq 'project.assets.json' -or $_.Name -like '*.nuget.g.*' }) {
            Copy-Item -LiteralPath $file.FullName -Destination $into -Force
        }
    }
    $release = Join-Path $dir 'release-out'
    $built = $true
    if ($p.Kind -eq 'stale') {
        $built = (Build $dir 'EarthMap.csproj' @("-p:ReleaseDir=$release") $log) -eq 0
    }
    Edit-File (Join-Path $dir $p.File) $p.Pattern $p.Replacement
    if ($built) {
        $extra = if ($p.Kind -eq 'targets') { @("-p:ReleaseDir=$release") } else { @('-p:SkipPackage=true') }
        $built = (Build $dir 'EarthMap.csproj' $extra $log) -eq 0
    }
    if ($built -and $p.Kind -eq 'targets') { $built = (Build $dir 'tools\Glo90Convert' @() $log) -eq 0 }
    $before = if (Test-Path -LiteralPath $log) { @(Get-Content -LiteralPath $log).Count } else { 0 }
    $code = $null
    if ($built) {
        $dll = Join-Path $dir 'bin\Release\mod\EarthMap.dll'
        $arguments = if ($p.Kind -eq 'oracle') { @($tables, $dir) } else {
            $zip = @(Get-ChildItem -LiteralPath $release -Filter '*.zip')[0].FullName
            @($tables, '--targets', '--zip', $zip, '--dll', $dll, (Join-Path $dir 'tools\Glo90Convert\bin\Release\net8.0\Glo90Convert.dll'))
        }
        $code = Invoke-Bounded 'dotnet' $arguments $log
    }
    $output = @(Get-Content -LiteralPath $log | Select-Object -Skip $before) -join "`n"
    $caught = $built -and $code -gt 0 -and $output -match $p.Expect
    $line = @($output -split "`n" | Where-Object { $_ -match $p.Expect } | Select-Object -First 1) -join ''
    $results += [pscustomobject]@{ Plant = $p.Name; Status = $(if ($caught) { 'CAUGHT' } else { 'MISSED' }); Built = $built; Exit = $code
        Line = $(if ($line.Length -gt 140) { $line.Substring(0, 140) } else { $line }) }
    Remove-Item -LiteralPath $dir -Recurse -Force
}
$results | Format-Table -AutoSize -Wrap | Out-String -Width 260 | Write-Host
if (@($results | Where-Object { $_.Status -eq 'MISSED' }).Count) { Write-Host 'FAIL a V data plant was not caught'; exit 1 }
Write-Host "PASS $($results.Count) V data plants caught"
