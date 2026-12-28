<#
.SYNOPSIS
Planted checks for Invoke-Ruler.ps1's pinned allowances for P-D's four, K3's three and V's five data files, and Vo's two in a pin whose
baseline predates Vo (target.md 17.7, 18.12 item 7, 20.4; data-plan.md K3-Ep), offline in a temporary git repository.
Exit 0 when every allowance and rejection is the expected one.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'Invoke-Ruler.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('invoke-ruler-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
$checks = 0; $failures = 0
function Check([bool]$ok, [string]$what) { $script:checks++; if (-not $ok) { $script:failures++; Write-Host "FAIL $what" } }

try {
    $tokens = $null; $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($script, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw "Invoke-Ruler.ps1 does not parse: $($parseErrors[0].Message)" }
    . (Join-Path $PSScriptRoot '..\tests\Ruler\VegetationRunnerChecks.ps1')
    Test-VegetationRunner $ast $work
    $names = 'Get-PinnedDataFiles', 'Get-PinnedVoFiles', 'Get-PinnedK3Files', 'Get-PinnedVFiles', 'Test-ResourceAllowance', 'Test-PinAllowance'
    $definitions = $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $names -contains $node.Name }, $true)
    foreach ($name in $names) {
        $found = @($definitions | Where-Object { $_.Name -eq $name })
        if ($found.Count -ne 1) { throw "expected one $name function, found $($found.Count)" }
        Invoke-Expression ($found[0].Extent.Text)
    }
    # the pinned hashes must be the committed files' bytes (the data folder beside this script's checkout)
    $data = Join-Path (Split-Path -Parent $PSScriptRoot) 'data'
    foreach ($p in @(Get-PinnedDataFiles) + @(Get-PinnedVoFiles) + @(Get-PinnedK3Files) + @(Get-PinnedVFiles)) {
        $file = Join-Path $data $p.File
        Check ((Test-Path -LiteralPath $file) -and (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash -ceq $p.Sha256) "the pinned hash of $($p.File) is the committed file's"
    }

    $script:repo = Join-Path $work 'repo'
    New-Item -ItemType Directory -Force $script:repo | Out-Null
    function Run-Git([string[]]$Arguments) {
        $result = & git -C $script:repo @Arguments 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $($result -join "`n")" }
        return $result
    }
    function Write-Lines([string]$Path, [string[]]$Lines) {
        [IO.File]::WriteAllText($Path, (($Lines -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
    }
    function New-Ruler([string[]]$Lines) {
        Write-Lines (Join-Path $script:repo 'EarthMap.csproj') $Lines
        Run-Git @('add', '--', 'EarthMap.csproj') | Out-Null
        Run-Git @('commit', '--quiet', '--allow-empty', '-m', 'ruler') | Out-Null
        return ([string](Run-Git @('rev-parse', 'HEAD'))).Trim()
    }
    function Reset-Candidate { Run-Git @('reset', '--hard', '--quiet', $script:candidate) | Out-Null }
    function Check-Resource([string[]]$Lines, [bool]$Expected, [string]$What) {
        $ruler = New-Ruler $Lines
        Check ((Test-ResourceAllowance $script:repo $script:candidate $ruler) -eq $Expected) $What
        Reset-Candidate
    }
    function With([string[]]$Added) { return @($baseLines[0..1] + $Added + $baseLines[2..($baseLines.Count - 1)]) }

    Run-Git @('init', '--quiet') | Out-Null
    Run-Git @('config', 'user.name', 'Invoke-Ruler Tests') | Out-Null
    Run-Git @('config', 'user.email', 'invoke-ruler-tests@example.invalid') | Out-Null
    Run-Git @('config', 'core.autocrlf', 'false') | Out-Null
    $geothermal = '    <EmbeddedResource Include="data\geothermal-sites.bin" LogicalName="EarthMap.geothermal-sites.bin" />'
    $osm = '    <EmbeddedResource Include="data\geothermal-osm.bin" LogicalName="EarthMap.geothermal-osm.bin" />'
    $resource = @(Get-PinnedDataFiles | ForEach-Object { '    <EmbeddedResource Include="data\' + $_.File + '" LogicalName="EarthMap.' + $_.File + '" />' })
    $k3Resource = @(Get-PinnedK3Files | ForEach-Object { '    <EmbeddedResource Include="data\' + $_.File + '" LogicalName="EarthMap.' + $_.File + '" />' })
    $vResource = @(Get-PinnedVFiles | ForEach-Object { '    <EmbeddedResource Include="data\' + $_.File + '" LogicalName="EarthMap.' + $_.File + '" />' })
    $baseLines = @(
        '<Project Sdk="Microsoft.NET.Sdk">',
        '  <ItemGroup>',
        $geothermal,
        $osm,
        '  </ItemGroup>',
        '</Project>'
    )
    Write-Lines (Join-Path $script:repo 'EarthMap.csproj') $baseLines
    Run-Git @('add', '--', 'EarthMap.csproj') | Out-Null
    Run-Git @('commit', '--quiet', '-m', 'candidate') | Out-Null
    $script:candidate = ([string](Run-Git @('rev-parse', 'HEAD'))).Trim()

    Check-Resource (With $resource) $true 'the four exact resource lines pass'
    Check-Resource (With @($resource[3], $resource[1], $resource[0], $resource[2])) $true 'the four exact resource lines in another order pass'
    Check-Resource (With ($resource + '    <Compile Include="x.cs" />')) $false 'an added Compile line fails'
    Check-Resource (With ($resource + '    <EmbeddedResource Include="data\other-1.tsv" LogicalName="EarthMap.other-1.tsv" />')) $false 'a fifth resource line fails'
    Check-Resource (With $resource[0..2]) $false 'one of the four lines missing fails'
    Check-Resource (With @($resource[0], $resource[1], $resource[2], $resource[2])) $false 'a line twice and another missing fails'
    Check-Resource (With @($resource[0..2] + $resource[3].Substring(1))) $false 'a line with three leading spaces fails'
    Check-Resource (With @($resource[0..2] + $resource[3].Replace('LogicalName="EarthMap.', 'LogicalName="Earth.'))) $false 'another LogicalName fails'
    Check-Resource (@(With $resource) | ForEach-Object { $_ -replace 'EarthMap\.geothermal-sites\.bin', 'EarthMap.changed.bin' }) $false 'a changed existing line fails'
    Check-Resource (@(With $resource) | Where-Object { $_ -cne $osm }) $false 'a removed existing line fails'
    Check-Resource $baseLines $false 'no added line fails (nothing to allow: the files are the same)'

    Check-Resource (With $k3Resource) $true 'K3''s three exact resource lines alone pass'
    Check-Resource (With @($k3Resource[2], $k3Resource[0], $k3Resource[1])) $true 'K3''s three resource lines in another order pass'
    Check-Resource (With ($resource + $k3Resource)) $true 'all seven resource lines pass'
    Check-Resource (With @($k3Resource[2], $resource[1], $k3Resource[0], $resource[3], $resource[0], $k3Resource[1], $resource[2])) $true 'all seven resource lines in a mixed order pass'
    Check-Resource (With $k3Resource[0..1]) $false 'two of K3''s three resource lines fail'
    Check-Resource (With ($k3Resource + $resource[0..2])) $false 'K3''s three plus three of P-D''s four resource lines fail'
    Check-Resource (With ($k3Resource + $k3Resource[1])) $false 'a K3 resource line twice fails'
    Check-Resource (With @($k3Resource[0..1] + $k3Resource[2].Replace('LogicalName="EarthMap.', 'LogicalName="Earth.'))) $false 'a K3 resource line with a changed LogicalName fails'

    Check-Resource (With $vResource) $true 'V''s five exact resource lines alone pass'
    Check-Resource (With @($vResource[4], $vResource[2], $vResource[0], $vResource[3], $vResource[1])) $true 'V''s five resource lines in another order pass'
    Check-Resource (With ($resource + $k3Resource + $vResource)) $true 'all twelve resource lines pass'
    Check-Resource (With $vResource[0..3]) $false 'four of V''s five resource lines fail'
    Check-Resource (With ($vResource + $k3Resource[0..1])) $false 'V''s five plus two of K3''s three resource lines fail'
    Check-Resource (With ($vResource + $vResource[2])) $false 'a V resource line twice fails'
    Check-Resource (With @($vResource[0..3] + $vResource[4].Replace('LogicalName="EarthMap.', 'LogicalName="Earth.'))) $false 'a V resource line with a changed LogicalName fails'
    Check-Resource (With @($vResource[0..3] + $vResource[4].Replace('data\', 'data\other\'))) $false 'a V resource line with another path fails'

    New-Item -ItemType Directory -Force (Join-Path $script:repo 'data') | Out-Null
    Write-Lines (Join-Path $script:repo 'data\spawn-anchors-1.tsv') @('present at the candidate')
    Run-Git @('add', '--', 'data/spawn-anchors-1.tsv') | Out-Null
    Run-Git @('commit', '--quiet', '-m', 'candidate with a data file') | Out-Null
    $candidateWithData = ([string](Run-Git @('rev-parse', 'HEAD'))).Trim()
    $rulerWithData = New-Ruler (With $resource)
    Check (-not (Test-ResourceAllowance $script:repo $candidateWithData $rulerWithData)) 'a data file present at the candidate fails'

    Reset-Candidate
    New-Item -ItemType Directory -Force (Join-Path $script:repo 'data') | Out-Null
    Write-Lines (Join-Path $script:repo 'data\water-catalogue-1.tsv') @('present at the candidate')
    Run-Git @('add', '--', 'data/water-catalogue-1.tsv') | Out-Null
    Run-Git @('commit', '--quiet', '-m', 'candidate with a K3 data file') | Out-Null
    $candidateWithK3Data = ([string](Run-Git @('rev-parse', 'HEAD'))).Trim()
    $rulerWithK3Data = New-Ruler (With $k3Resource)
    Check (-not (Test-ResourceAllowance $script:repo $candidateWithK3Data $rulerWithK3Data)) 'a K3 data file present at the candidate fails when K3''s lines are added'

    Reset-Candidate
    New-Item -ItemType Directory -Force (Join-Path $script:repo 'data') | Out-Null
    Write-Lines (Join-Path $script:repo 'data\tree-forest-mixes-1.tsv') @('present at the candidate')
    Run-Git @('add', '--', 'data/tree-forest-mixes-1.tsv') | Out-Null
    Run-Git @('commit', '--quiet', '-m', 'candidate with a V data file') | Out-Null
    $candidateWithVData = ([string](Run-Git @('rev-parse', 'HEAD'))).Trim()
    $rulerWithVData = New-Ruler (With $vResource)
    Check (-not (Test-ResourceAllowance $script:repo $candidateWithVData $rulerWithVData)) 'a V data file present at the candidate fails when V''s lines are added'
    $rulerWithVDataK3 = New-Ruler (With $k3Resource)
    Check (Test-ResourceAllowance $script:repo $candidateWithVData $rulerWithVDataK3) 'a V data file present does not block K3''s lines alone'

    $pin = @(Get-PinnedDataFiles | ForEach-Object { "resource EarthMap.$($_.File) $($_.Sha256)" })
    $vo = @(Get-PinnedVoFiles | ForEach-Object { "resource EarthMap.$($_.File) $($_.Sha256)" })
    $k3 = @(Get-PinnedK3Files | ForEach-Object { "resource EarthMap.$($_.File) $($_.Sha256)" })
    $pinBaseline = @(
        'pin 1',
        'params 0123456789ABCDEF',
        'resource EarthMap.geothermal-sites.bin 0123456789ABCDEF',
        'resource EarthMap.geothermal-osm.bin FEDCBA9876543210',
        $vo[0],
        $vo[1]
    )
    Check (Test-PinAllowance $pinBaseline ($pinBaseline + $pin)) 'the baseline plus the four exact pin lines passes'
    Check (Test-PinAllowance $pinBaseline (@($pin[2]) + $pinBaseline[0..1] + @($pin[0], $pin[3]) + $pinBaseline[2..5] + @($pin[1]))) 'the four pin lines anywhere pass'
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + $pin + 'resource EarthMap.other-1.tsv 0000'))) 'a fifth resource pin line fails'
    $changedHash = $pin[1].Substring(0, $pin[1].Length - 1) + $(if ($pin[1].EndsWith('0')) { '1' } else { '0' })
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + @($pin[0], $changedHash, $pin[2], $pin[3])))) 'a pin hash changed by one hex digit fails'
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + $pin[0..2]))) 'one of the four pin lines missing fails'
    Check (-not (Test-PinAllowance $pinBaseline (@($pinBaseline[0], 'params FEDCBA9876543210') + $pinBaseline[2..5] + $pin))) 'a changed params line fails'
    Check (-not (Test-PinAllowance $pinBaseline (@($pinBaseline | Select-Object -Skip 1) + $pin))) 'the four pin lines with a baseline line missing fail'
    Check (-not (Test-PinAllowance $pinBaseline $pinBaseline)) 'a pin without the four lines fails'
    # a baseline recorded before Vo (su-0013-1) lacks Vo's two lines as well: then the pin must add both, once each
    $preVo = @($pinBaseline | Where-Object { $vo -cnotcontains $_ })
    Check ($preVo.Count -eq $pinBaseline.Count - 2) 'the test baseline holds Vo''s two lines'
    Check (Test-PinAllowance $preVo ($preVo + @($pin[1], $vo[1], $pin[3], $pin[0], $vo[0], $pin[2]))) 'a pre-Vo baseline plus the four and Vo''s two, anywhere, passes'
    Check (-not (Test-PinAllowance $preVo ($preVo + $pin))) 'a pre-Vo baseline plus the four without Vo''s two fails'
    Check (-not (Test-PinAllowance $preVo ($preVo + $pin + $vo[0]))) 'a pre-Vo baseline plus the four and one of Vo''s lines fails'
    Check (-not (Test-PinAllowance $preVo ($preVo + $pin + $vo + $vo[1]))) 'a pre-Vo baseline plus Vo''s line twice fails'
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + $pin + $vo))) 'Vo''s two lines again over a baseline that holds them fail'
    $voChanged = $vo[0].Substring(0, $vo[0].Length - 1) + $(if ($vo[0].EndsWith('0')) { '1' } else { '0' })
    Check (-not (Test-PinAllowance $preVo ($preVo + $pin + @($voChanged, $vo[1])))) 'a Vo hash changed by one hex digit fails'

    $postPd = $pinBaseline + $pin
    Check (Test-PinAllowance $postPd ($postPd + $k3)) 'a baseline holding P-D''s four plus K3''s three pin lines passes'
    Check (Test-PinAllowance $postPd (@($k3[2]) + $postPd[0..1] + @($k3[0]) + $postPd[2..($postPd.Count - 1)] + @($k3[1]))) 'K3''s three pin lines anywhere pass'
    Check (-not (Test-PinAllowance $postPd ($postPd + $k3[0..1]))) 'two of K3''s three pin lines fail'
    $k3Changed = $k3[1].Substring(0, $k3[1].Length - 1) + $(if ($k3[1].EndsWith('0')) { '1' } else { '0' })
    Check (-not (Test-PinAllowance $postPd ($postPd + @($k3[0], $k3Changed, $k3[2])))) 'a K3 pin hash changed by one hex digit fails'
    Check (-not (Test-PinAllowance $postPd ($postPd + $k3 + $k3))) 'K3''s three pin lines twice fail'
    Check (-not (Test-PinAllowance $postPd ($postPd + $pin))) 'a baseline holding P-D''s four with P-D''s four again fails'
    Check (Test-PinAllowance $pinBaseline ($pinBaseline + $pin + $k3)) 'a pre-P-D baseline plus P-D''s four and K3''s three pin lines passes'
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + $k3))) 'a pre-P-D baseline plus K3''s three pin lines only fails'
    $postK3 = $postPd + $k3
    Check (-not (Test-PinAllowance $postK3 ($postK3 + $k3))) 'a baseline holding K3''s three with K3''s three again fails'

    $v = @(Get-PinnedVFiles | ForEach-Object { "resource EarthMap.$($_.File) $($_.Sha256)" })
    Check (Test-PinAllowance $postK3 ($postK3 + $v)) 'a baseline holding K3''s three plus V''s five pin lines passes'
    Check (Test-PinAllowance $postK3 (@($v[3]) + $postK3[0..1] + @($v[0], $v[4]) + $postK3[2..($postK3.Count - 1)] + @($v[2], $v[1]))) 'V''s five pin lines anywhere pass'
    Check (Test-PinAllowance $postPd ($postPd + $k3 + $v)) 'a baseline holding P-D''s four plus K3''s three and V''s five passes'
    Check (Test-PinAllowance $postPd ($postPd + $v)) 'a baseline holding P-D''s four plus V''s five without K3''s three passes (each optional group alone)'
    Check (-not (Test-PinAllowance $postK3 ($postK3 + $v[0..3]))) 'four of V''s five pin lines fail'
    $vChanged = $v[2].Substring(0, $v[2].Length - 1) + $(if ($v[2].EndsWith('0')) { '1' } else { '0' })
    Check (-not (Test-PinAllowance $postK3 ($postK3 + @($v[0], $v[1], $vChanged, $v[3], $v[4])))) 'a V pin hash changed by one hex digit fails'
    Check (-not (Test-PinAllowance $postK3 ($postK3 + $v + $v[0]))) 'a V pin line twice fails'
    $postV = $postK3 + $v
    Check (-not (Test-PinAllowance $postV ($postV + $v))) 'a baseline holding V''s five with V''s five again fails'
    Check (-not (Test-PinAllowance $pinBaseline ($pinBaseline + $v))) 'a pre-P-D baseline plus V''s five only fails'

    # (EA-0275) a baseline without the record a level compares with is no comparison; (EA-0325) a level B record of another version
    foreach ($name in 'Get-SavedBaselineProblem', 'Get-LiveBaselineProblem', 'Get-LevelBRecordProblem', 'Write-Messages') {
        $found = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true))
        if ($found.Count -ne 1) { throw "expected one $name function, found $($found.Count)" }
        Invoke-Expression ($found[0].Extent.Text)
    }
    $base = Join-Path $work 'baseline'
    New-Item -ItemType Directory -Force $base | Out-Null
    'abc  live-earth.levela.txt' | Set-Content (Join-Path $base 'SHA256SUMS') -Encoding ascii
    Check ($null -eq (Get-LiveBaselineProblem $base 'earth')) 'a baseline with the style''s live row is compared'
    Check ($null -ne (Get-LiveBaselineProblem $base 'earth-25')) 'PLANT a baseline without the style''s live row is refused (it was a NEW row)'
    Check ($null -ne (Get-SavedBaselineProblem $base @('2.0.0'))) 'PLANT a baseline with no saved\ is refused (it was read as empty)'
    New-Item -ItemType Directory -Force (Join-Path $base 'saved') | Out-Null
    $msg = Join-Path $base 'saved\saved-2.0.0.messages.txt'
    'this world was saved with ground rules v2; this build has v3' | Set-Content $msg -Encoding utf8
    "$((Get-FileHash -Algorithm SHA256 -LiteralPath $msg).Hash)  saved-2.0.0.messages.txt" | Set-Content (Join-Path $base 'saved\SHA256SUMS') -Encoding ascii
    Check ($null -eq (Get-SavedBaselineProblem $base @('2.0.0'))) 'a baseline with the release''s saved messages is compared'
    Check ($null -ne (Get-SavedBaselineProblem $base @('2.0.0', '2.1.0'))) 'PLANT a baseline lacking one release''s saved messages is refused'
    'tampered' | Add-Content $msg
    Check ($null -ne (Get-SavedBaselineProblem $base @('2.0.0'))) 'PLANT a baseline''s saved messages not the bytes its SHA256SUMS names is refused'
    # (fix window) a record writes every release's messages file, empty when its load gave none, and lists it in SHA256SUMS
    $fresh = Join-Path $work 'fresh'
    New-Item -ItemType Directory -Force (Join-Path $fresh 'saved') | Out-Null
    Write-Messages @('this world was saved with ground rules v2; this build has v3') (Join-Path $fresh 'saved\saved-2.0.0.messages.txt')
    Write-Messages @() (Join-Path $fresh 'saved\saved-2.0.1.messages.txt')
    Write-Messages $null (Join-Path $fresh 'saved\saved-2.1.0.messages.txt')
    function Write-FreshSums { Get-ChildItem (Join-Path $fresh 'saved') -File -Filter '*.messages.txt' | Sort-Object Name | ForEach-Object { "{0}  {1}" -f (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash, $_.Name } | Set-Content (Join-Path $fresh 'saved\SHA256SUMS') -Encoding ascii }
    Write-FreshSums
    Check ((Get-Item (Join-Path $fresh 'saved\saved-2.0.1.messages.txt')).Length -eq 0) 'a load without messages writes an empty messages file'
    Check ($null -eq (Get-SavedBaselineProblem $fresh @('2.0.0', '2.0.1', '2.1.0'))) 'a fresh record with message-less releases is compared'
    Remove-Item (Join-Path $fresh 'saved\saved-2.0.1.messages.txt')
    Write-FreshSums
    $p = Get-SavedBaselineProblem $fresh @('2.0.0', '2.0.1', '2.1.0')
    Check ($null -ne $p -and $p -match 'record it again') 'PLANT a record with one messages file deleted (or one from before the fix) is refused, to be recorded again'
    $rec = Join-Path $work 'levelb'
    New-Item -ItemType Directory -Force $rec | Out-Null
    $src = Join-Path $work 'LevelB.cs'
    '    public const int Version = 18;' | Set-Content $src -Encoding ascii
    Check ($null -ne (Get-LevelBRecordProblem $rec $src)) 'PLANT a level B record without levelb.txt is refused'
    "levelb 18 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -eq (Get-LevelBRecordProblem $rec $src)) 'a level B record of the ruler''s version is replayed'
    "levelb 17 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -ne (Get-LevelBRecordProblem $rec $src)) 'PLANT a level B record of the version before is refused'
    # (level B 20) a ruler that still replays the version before names it
    @('    public const int Version = 20;', '    public const int OldestReplayable = 19;') | Set-Content $src -Encoding ascii
    "levelb 19 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -eq (Get-LevelBRecordProblem $rec $src)) 'a level B record of the oldest replayable version is replayed'
    "levelb 20 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -eq (Get-LevelBRecordProblem $rec $src)) 'a level B record of the ruler''s version is replayed (20)'
    "levelb 18 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -ne (Get-LevelBRecordProblem $rec $src)) 'PLANT a level B record older than the oldest replayable is refused'
    "levelb 20 replay`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($null -ne (Get-LevelBRecordProblem $rec $src)) 'PLANT a replay''s report given as the record is refused'
    # the real ruler: its LevelB.cs's versions
    $real = Join-Path $PSScriptRoot '..\tests\Ruler\LevelB.cs'
    "levelb 20 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    $ok20 = $null -eq (Get-LevelBRecordProblem $rec $real)
    "levelb 19 record`nx" | Set-Content (Join-Path $rec 'levelb.txt') -Encoding ascii
    Check ($ok20 -and $null -eq (Get-LevelBRecordProblem $rec $real)) 'the ruler''s own LevelB.cs replays records of 19 and 20'

    # (port P0) -RulerGame: each side builds against its own game, every build line takes its side's game
    $found = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-BuildGames' }, $true))
    if ($found.Count -ne 1) { throw "expected one Get-BuildGames function, found $($found.Count)" }
    Invoke-Expression ($found[0].Extent.Text)
    $g = Get-BuildGames 'C:\Games\vs-1.23' ''
    Check (-not $g.Split -and $g.ruler -eq 'C:\Games\vs-1.23' -and $g.candidate -eq 'C:\Games\vs-1.23') 'no -RulerGame: one game for both sides, one tree'
    $g = Get-BuildGames 'C:\Games\vs-1.23' 'C:\games\VS-1.23\'
    Check (-not $g.Split) 'the same game folder in another case or with a trailing slash is one game'
    $g = Get-BuildGames 'C:\Games\vs-1.23' 'C:\Games\vs-1.22.7'
    Check ($g.Split -and $g.ruler -eq 'C:\Games\vs-1.22.7' -and $g.candidate -eq 'C:\Games\vs-1.23') '-RulerGame: the ruler side on its game, the candidate side on -VintageStoryPath, two trees'
    # the default path (no -RulerGame, no VINTAGE_STORY): -VintageStoryPath's own default, then each side's game as the build
    # lines read it ($games[$side], $games.ruler); b22a870f's PSCustomObject gave '' for $games['ruler'] and every run failed
    $vsParam = @($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'VintageStoryPath' })[0]
    $savedVs = $env:VINTAGE_STORY
    try {
        Remove-Item Env:VINTAGE_STORY -ErrorAction SilentlyContinue
        $defaultVs = Invoke-Expression $vsParam.DefaultValue.Extent.Text
        $g = Get-BuildGames $defaultVs $null
        $want = Join-Path $env:APPDATA 'Vintagestory'
        Check ($defaultVs -eq $want) 'no VINTAGE_STORY: -VintageStoryPath defaults to %APPDATA%\Vintagestory'
        $sides = @(foreach ($side in 'ruler', 'candidate') { "-p:VintageStoryPath=$($g[$side])" }) + "-p:VintageStoryPath=$($g.ruler)"
        Check (@($sides | Where-Object { $_ -ne "-p:VintageStoryPath=$want" }).Count -eq 0) 'PLANT no -RulerGame, no VINTAGE_STORY: every build line (Earth on each side, the ruler) gets %APPDATA%\Vintagestory, never an empty path'
        $g = Get-BuildGames 'C:\Games\vs-1.23' 'C:\Games\vs-1.22.7'
        Check ("$($g['ruler'])|$($g['candidate'])|$($g.ruler)" -eq 'C:\Games\vs-1.22.7|C:\Games\vs-1.23|C:\Games\vs-1.22.7') '-RulerGame: the sides'' games as the build lines index them'
    }
    finally { if ($null -ne $savedVs) { $env:VINTAGE_STORY = $savedVs } }
    # (port P3a) the companions of a server run, and a level B replay's against its record's
    foreach ($name in 'Get-Companions', 'Get-CompanionProblem') {
        $found = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true))
        if ($found.Count -ne 1) { throw "expected one $name function, found $($found.Count)" }
        Invoke-Expression ($found[0].Extent.Text)
    }
    $mods = Join-Path $work 'player-mods'; New-Item -ItemType Directory -Force $mods | Out-Null
    foreach ($f in 'cylinderworld-1.1.0.zip', 'cylinderworld-1.1.2.zip', 'hydrology-0.6.2.zip') { Set-Content (Join-Path $mods $f) $f -Encoding ascii }
    $given = Join-Path $work 'given'; New-Item -ItemType Directory -Force $given | Out-Null
    $gcw = Join-Path $given 'cylinderworld-1.2.0-dev.zip'; $ghy = Join-Path $given 'hydrology-0.7.0-dev.zip'
    Set-Content $gcw 'cw123' -Encoding ascii; Set-Content $ghy 'hy123' -Encoding ascii
    function Refused([scriptblock]$b) { try { & $b | Out-Null; return $false } catch { return $true } }
    $c = Get-Companions ([Version]'1.22.7.0') '' '' $mods
    Check ($c.cw -eq (Join-Path $mods 'cylinderworld-1.1.2.zip') -and $c.hy -eq (Join-Path $mods 'hydrology-0.6.2.zip')) 'game 1.22.x without zips: the newest of each in the player''s Mods'
    $c = Get-Companions ([Version]'1.23.0.0') $gcw $ghy $mods
    Check ($c.cw -eq $gcw -and $c.hy -eq $ghy -and $c.Source -eq 'given') 'game 1.23 with both zips: the given ones'
    $c = Get-Companions ([Version]'1.22.7.0') $gcw $ghy $mods
    Check ($c.cw -eq $gcw -and $c.hy -eq $ghy) 'game 1.22.x with both zips: the given ones, not the player''s'
    Check (Refused { Get-Companions ([Version]'1.23.0.0') '' '' $mods }) 'PLANT game 1.23 without zips: refused, never the player''s 1.22 Mods'
    Check (Refused { Get-Companions ([Version]'1.23.0.0') $gcw '' $mods }) 'PLANT game 1.23 with only -CylinderWorldZip: refused'
    Check (Refused { Get-Companions ([Version]'1.23.0.0') '' $ghy $mods }) 'PLANT game 1.23 with only -HydrologyZip: refused'
    Check (Refused { Get-Companions ([Version]'1.23.0.0') (Join-Path $given 'none.zip') $ghy $mods }) 'PLANT a given zip that does not exist: refused'
    $text = $ast.Extent.Text
    Check ($text.Contains('$env:CW_ZIP = Fwd $script:cw; $env:HYDRO_ZIP = Fwd $script:hy') -and $text.Contains('$script:cw = $companions.cw; $script:hy = $companions.hy') -and
        -not $text.Contains("-Filter 'cylinderworld-*.zip' | Sort-Object Name -Descending)[0]")) 'every server run takes the settled companions; no other read of the player''s Mods'
    $shaCw = 'A' * 64; $shaHy = 'B' * 64; $other = 'C' * 64
    $base = Join-Path $work 'baseline'; $lb = Join-Path $base 'levelb'; New-Item -ItemType Directory -Force $lb | Out-Null
    "cylinderworld $shaCw cylinderworld-1.2.0-dev.zip", "hydrology $shaHy hydrology-0.7.0-dev.zip" | Set-Content (Join-Path $lb 'companions.txt') -Encoding ascii
    Check ($null -eq (Get-CompanionProblem $lb $shaCw $shaHy)) 'a replay with the record''s companions (companions.txt) goes on'
    Check ($null -ne (Get-CompanionProblem $lb $other $shaHy)) 'PLANT another Cylinder World than the record''s: refused without the flag'
    Check ($null -ne (Get-CompanionProblem $lb $shaCw $other)) 'PLANT another Hydrology than the record''s: refused without the flag'
    Remove-Item (Join-Path $lb 'companions.txt')
    "ruler run x", "cylinder world $shaCw C:\x\cylinderworld-1.1.2.zip", "hydrology      $shaHy C:\x\hydrology-0.6.2.zip" | Set-Content (Join-Path $base 'manifest-levelb.txt') -Encoding ascii
    Check ($null -eq (Get-CompanionProblem $lb $shaCw $shaHy)) 'an older record: its companions read from the baseline''s manifest-levelb.txt'
    Check ($null -ne (Get-CompanionProblem $lb $other $other)) 'PLANT an older record replayed with other companions (the bridge on 1.23): refused without the flag'
    Remove-Item (Join-Path $base 'manifest-levelb.txt')
    Check ($null -ne (Get-CompanionProblem $lb $shaCw $shaHy)) 'PLANT a record that names no companions: refused without the flag'
    Check ($text.Contains('if ($problem -and -not $AllowOtherCompanions) { throw') -and $text.Contains("Join-Path `$levelB 'companions.txt'")) 'the replay refuses other companions unless -AllowOtherCompanions; the record writes companions.txt'
    Check (-not $text.Contains('-p:VintageStoryPath=$VintageStoryPath')) 'PLANT no build line takes -VintageStoryPath for both sides'
    Check ($text.Contains('"-p:VintageStoryPath=$($games[$side])"') -and $text.Contains('"-p:VintageStoryPath=$($games.ruler)"')) 'Earth''s builds take their side''s game, the ruler''s build the ruler''s game'
    Check ($text.Contains('$candSha -eq $rulerSha -and -not $games.Split') -and $text.Contains('$env:VINTAGE_STORY = $VintageStoryPath')) 'one commit shares a tree only on one game; every run uses the candidate''s game'

    # (EA-0469) -WorldFrom: the record's own build by hash, the start's land away from the recorded columns, the params held
    foreach ($name in 'Get-RecordBuild', 'Get-RecordBuildProblem', 'Get-OldWorldProblem', 'Compare-OldParams') {
        $found = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true))
        if ($found.Count -ne 1) { throw "expected one $name function, found $($found.Count)" }
        Invoke-Expression ($found[0].Extent.Text)
    }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    function New-Build([string]$Name, [string]$Dll, [string]$Other) {
        $dir = Join-Path $work "build-$Name"; New-Item -ItemType Directory -Force $dir | Out-Null
        if ($Dll) { Set-Content (Join-Path $dir 'EarthMap.dll') $Dll -Encoding ascii }; Set-Content (Join-Path $dir 'other.txt') $Other -Encoding ascii
        $zip = Join-Path $work "$Name.zip"; [IO.Compression.ZipFile]::CreateFromDirectory($dir, $zip); return $zip
    }
    $old = Join-Path $work 'old-record'; $olb = Join-Path $old 'levelb'; New-Item -ItemType Directory -Force $olb | Out-Null
    $right = New-Build 'right' 'the old build' 'a'; $repacked = New-Build 'repacked' 'the old build' 'b'; $another = New-Build 'another' 'a newer build' 'a'; $empty = New-Build 'empty' '' 'a'
    $dllSha = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $work 'build-right\EarthMap.dll')).Hash
    function Set-Record([string]$Zip, [string]$DllSha) {
        "ruler run x", "candidate zip     $((Get-FileHash -Algorithm SHA256 -LiteralPath $Zip).Hash) $Zip" | Set-Content (Join-Path $old 'manifest-levelb.txt') -Encoding ascii
        'levelb 21 record', "earth C:\x\EarthMap.dll sha256 $DllSha mvid 1" | Set-Content (Join-Path $olb 'levelb.txt') -Encoding ascii
    }
    Set-Record $right $dllSha
    Check ((Get-RecordBuild $olb).Path -eq $right -and $null -eq (Get-RecordBuildProblem $olb $right)) '-WorldFrom: the record''s own build, by its manifest and its EarthMap.dll'
    Check ($null -ne (Get-RecordBuildProblem $olb $repacked)) 'PLANT the same EarthMap.dll in another zip: refused by the manifest''s hash'
    Check ($null -ne (Get-RecordBuildProblem $olb $another) -and $null -ne (Get-RecordBuildProblem $olb (Join-Path $work 'none.zip'))) 'PLANT another build, or no file: refused'
    Set-Record $another $dllSha
    Check ((Get-RecordBuildProblem $olb $another) -like '*EarthMap.dll*') 'PLANT a manifest changed to another build: refused by the EarthMap.dll of levelb.txt'
    Set-Record $empty $dllSha
    Check ((Get-RecordBuildProblem $olb $empty) -like '*holds no EarthMap.dll*') 'PLANT a zip without EarthMap.dll: refused'
    Remove-Item (Join-Path $old 'manifest-levelb.txt')
    Check ($null -eq (Get-RecordBuild $olb) -and $null -ne (Get-RecordBuildProblem $olb $right)) 'PLANT a record without a manifest: refused'
    $made = Join-Path $work 'made.txt'; $cols = Join-Path $work 'columns.txt'
    '6536 1323 Rotterdam', '7231 1149 Riga' | Set-Content $cols -Encoding ascii
    '6761 3121', '6541 1323' | Set-Content $made -Encoding ascii
    Check ($null -eq (Get-OldWorldProblem $made $cols)) 'old land 5 chunks from a recorded column and farther goes on'
    '6761 3121', '6540 1327' | Set-Content $made -Encoding ascii
    Check ((Get-OldWorldProblem $made $cols) -like '*Rotterdam*6540 1327*') 'PLANT old land 4 chunks from a recorded column: refused by name'
    'nothing' | Set-Content $made -Encoding ascii
    Check ($null -ne (Get-OldWorldProblem $made $cols) -and $null -ne (Get-OldWorldProblem (Join-Path $work 'none.txt') $cols)) 'PLANT a list that names no column, or no list: refused'
    $was = Join-Path $work 'was.txt'; $is = Join-Path $work 'is.txt'
    'FloodGreenRules=i:3', 'NoiseSeed=l:12345', 'ZoneRules=i:2' | Set-Content $was -Encoding ascii
    function Params([string[]]$Lines) { $Lines | Set-Content $is -Encoding ascii; Compare-OldParams $was $is }
    $p = Params @('FloodGreenRules=i:3', 'NoiseSeed=l:12345', 'SoilEdgeRules=i:0', 'ZoneRules=i:2')
    Check ($p.Held -eq 3 -and $p.Wrong.Count -eq 0 -and "$($p.Newer)" -eq 'SoilEdgeRules') 'the old params hold, a newer rule is off'
    Check ((Params @('FloodGreenRules=i:3', 'NoiseSeed=l:12345', 'SoilEdgeRules=i:1', 'ZoneRules=i:2')).Wrong.Count -eq 1) 'PLANT a newer rule that is on in the old world fails'
    Check ((Params @('FloodGreenRules=i:4', 'NoiseSeed=l:12345', 'ZoneRules=i:2')).Wrong.Count -eq 1) 'PLANT an old rule raised in the old world fails'
    Check ((Params @('FloodGreenRules=i:3', 'ZoneRules=i:2')).Wrong.Count -eq 1) 'PLANT a param of the record missing from the run fails'
    'NoiseSeed=l:12345', 'Zones=z:lazaret|1', 'Zones=z:village|2' | Set-Content $was -Encoding ascii
    $p = Params @('NoiseSeed=l:12345', 'Zones=z:lazaret|1', 'Zones=z:village|2')
    Check ($p.Held -eq 2 -and $p.Wrong.Count -eq 0) 'a param with several values holds with all of them'
    Check ((Params @('NoiseSeed=l:12345', 'Zones=z:lazaret|1', 'Zones=z:village|3')).Wrong.Count -eq 1 -and (Params @('NoiseSeed=l:12345', 'Zones=z:lazaret|1')).Wrong.Count -eq 1) 'PLANT one of its values changed or gone fails'
    Check ($text.Contains('RunServer ''run'' $candZip $vars $oldSave $null') -and $text.IndexOf('$problem = Get-RecordBuildProblem $levelB $WorldFrom') -lt $text.IndexOf('RunServer ''old-world'' $WorldFrom')) 'the build is checked before it runs, and the candidate loads its save'

    # (EA-0355) the saved worlds' reference ring by game: the script's own level Saved run here, with a server that writes the
    # ring it is told and a fixture folder of its own
    foreach ($name in 'Sha', 'Get-SavedReference', 'Compare-SavedRing', 'EarthMessages') {
        $found = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true))
        if ($found.Count -ne 1) { throw "expected one $name function, found $($found.Count)" }
        Invoke-Expression ($found[0].Extent.Text)
    }
    $clause = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.IfStatementAst] }, $true) | ForEach-Object { $_.Clauses } | Where-Object { $_.Item1.Extent.Text -eq '$Level -eq ''Saved''' -and $_.Item2.Extent.Text.Contains('$fixtures = ') })
    if ($clause.Count -ne 1) { throw "expected one level Saved, found $($clause.Count)" }
    $fixtures = Join-Path $work 'saved-worlds'; $literal = "'C:\VS mods\work\su-0013\saved-worlds'"
    $savedLevel = $clause[0].Item2.Extent.Text
    if (-not $savedLevel.Contains($literal)) { throw 'level Saved names no fixture folder' }
    $savedLevel = $savedLevel.Trim('{', '}').Replace($literal, "'$fixtures'")
    $ReleaseDir = Join-Path $work 'release'; New-Item -ItemType Directory -Force $ReleaseDir | Out-Null; Set-Content (Join-Path $ReleaseDir 'earth-2.0.0.zip') 'zip' -Encoding ascii
    $world = Join-Path $fixtures '2.0.0'
    $ringOf = { param([hashtable]$Change) 'saved ring 7 spawn 100 100'; foreach ($i in 1..56) { "$i 5 $(if ($Change -and $Change.ContainsKey($i)) { $Change[$i] } else { 'A' * 64 })" } }
    function Get-GameAssemblyVersion([string]$Game) { [Version]$Game }
    function Say([string]$l) { $script:said += $l }
    function RunServer([string]$name, [string]$earthZip, [hashtable]$vars, [string]$saveIn, [string]$saveOut) {
        $script:servers += $name
        if ($saveOut) { Set-Content $saveOut 'save' -Encoding ascii }
        New-Item -ItemType Directory -Force $vars.EARTH_RULER_OUT | Out-Null
        $lines = if ($name -like 'candidate-*') { $script:candidateRing } else { $script:releaseRing }
        Set-Content (Join-Path $vars.EARTH_RULER_OUT 'ring.txt') $lines -Encoding ascii
        $log = Join-Path $Out "$name.log"; Set-Content $log 'x' -Encoding ascii
        return $log
    }
    function Run-Saved([string]$Game, [string[]]$Candidate) {
        $script:said = @(); $script:servers = @(); $script:candidateRing = $Candidate; $script:releaseRing = @(& $ringOf)
        $Out = Join-Path $work ([guid]::NewGuid().ToString('N')); $outputs = Join-Path $Out 'outputs'; New-Item -ItemType Directory -Force $outputs | Out-Null
        $games = @{ candidate = $Game }; $Releases = @(); $Baseline = $null; $candZip = 'candidate.zip'; $failed = 0
        Invoke-Expression $savedLevel
        return $failed
    }
    function Add-Reference([int]$N, [string[]]$Lines, [string]$From) {
        $to = Join-Path $world "ring-1.23-$N-r7.txt"; Set-Content $to $Lines -Encoding ascii
        "from $From $(Sha (Join-Path $world $From))", "to $(Split-Path -Leaf $to) $(Sha $to)", 'why a test' | Set-Content (Join-Path $world "ring-1.23-$N-r7.proof.txt") -Encoding ascii
    }
    $plain = @(& $ringOf); $cave = @(& $ringOf @{ 3 = 'B' * 64 }); $colder = @(& $ringOf @{ 3 = 'B' * 64; 9 = 'C' * 64 })
    Check ((Run-Saved '1.23.0.0' $plain) -eq 1 -and $servers.Count -eq 0 -and -not (Test-Path (Join-Path $world 'earthtest.vcdbs'))) 'PLANT game 1.23 without the fixture: failed, and no server makes one'
    Check ((Run-Saved '1.22.8.0' $plain) -eq 0 -and ($servers -join ',') -eq 'create-2.0.0,release-2.0.0,candidate-2.0.0' -and $said[-1] -eq "same 2.0.0: 56 ring columns equal the release's (messages recorded, no baseline to compare them with)") 'game 1.22: the fixture and its ring made by the release, the candidate equal, in the words as before'
    Check ((Run-Saved '1.22.8.0' $cave) -eq 1 -and @($said -like "DIFFERENT 2.0.0: 1 ring columns differ from the release's (56 generated)*").Count -eq 1) 'PLANT game 1.22: one differing column fails'
    Check ((Run-Saved '1.23.0.0' $plain) -eq 1 -and @($said -like 'FAIL 2.0.0: no reference ring for game 1.23*').Count -eq 1 -and @($said -like 'same *').Count -eq 0 -and ($servers -join ',') -eq 'candidate-2.0.0') 'PLANT game 1.23 without its reference: failed, also for a ring equal to the release''s'
    Add-Reference 1 $cave 'ring-release-r7.txt'
    Check ((Run-Saved '1.23.0.0' $cave) -eq 0 -and @($said -like "same 2.0.0: 56 ring columns equal the 1.23 reference's (ring-1.23-1-r7.txt)*").Count -eq 1) 'game 1.23: compared with the 1.23 reference'
    Check ((Run-Saved '1.23.0.0' $colder) -eq 1 -and @($said -like 'DIFFERENT 2.0.0: 1 ring columns differ from the 1.23 reference*').Count -eq 1) 'PLANT game 1.23: one more differing column fails'
    Check ((Run-Saved '1.23.0.0' $plain) -eq 1) 'PLANT game 1.23: the 1.22 ring fails'
    Check ((Run-Saved '1.23.0.0' @($cave | Select-Object -SkipLast 1)) -eq 1) 'PLANT game 1.23: a column missing from the candidate''s ring fails'
    Check ((Run-Saved '1.22.8.0' $plain) -eq 0 -and (Run-Saved '1.22.8.0' $cave) -eq 1) 'game 1.22 beside a 1.23 reference: still the release''s ring'
    Check ((Run-Saved '1.24.0.0' $cave) -eq 1) 'PLANT game 1.24: the 1.23 reference does not serve it'
    Add-Reference 2 $colder 'ring-1.23-1-r7.txt'
    Check ((Run-Saved '1.23.0.0' $colder) -eq 0 -and (Run-Saved '1.23.0.0' $cave) -eq 1) 'a second link: the last one is the reference'
    Set-Content (Join-Path $world 'ring-1.23-2-r7.txt') $plain -Encoding ascii
    Check ((Run-Saved '1.23.0.0' $plain) -eq 1 -and @($said -like 'FAIL 2.0.0: *has no proof beside it*').Count -eq 1) 'PLANT a reference that is not the one its proof names is refused'
    Remove-Item (Join-Path $world 'ring-1.23-2-r7.proof.txt')
    Check ((Run-Saved '1.23.0.0' $plain) -eq 1) 'PLANT a reference put there without a proof is refused'
}
catch {
    $failures++
    Write-Host "FAIL $($_.Exception.Message)"
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
if ($failures) { Write-Host "FAIL $failures of $checks Invoke-Ruler allowance checks"; exit 1 }
Write-Host "PASS $checks Invoke-Ruler allowance checks"
exit 0
