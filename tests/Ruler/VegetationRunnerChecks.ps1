function Test-VegetationRunner($Ast, [string]$Work) {
    $nodes = $Ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.IfStatementAst] }, $true)
    function Block([string]$Prefix) {
        $found = @($nodes | Where-Object { $_.Extent.Text.StartsWith($Prefix, [StringComparison]::Ordinal) })
        if ($found.Count -ne 1) { throw "expected one runner block $Prefix, found $($found.Count)" }
        return [scriptblock]::Create($found[0].Extent.Text)
    }
    $compare = Block 'if ($Baseline -and $Level -in '
    $recordBlock = Block 'if ($Record) {'
    $arguments = Block 'if ($Level -in @(''Climate'', ''Vegetation'') -and '
    foreach ($name in 'Sha') {
        $definition = $Ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
        Invoke-Expression $definition[0].Extent.Text
    }
    function Say([string]$Line) { $script:vegetationMessages += $Line }
    $Level = 'Vegetation'; $Rows = @(); $Params = @()
    foreach ($argument in 'Rows', 'Params') {
        Set-Variable -Name $argument -Value @('unexpected')
        $threw = $false
        try { . $arguments } catch { $threw = $_.Exception.Message -ceq 'Vegetation takes no rows or params' }
        Check $threw "Vegetation rejects $argument before creating output or worktrees"
        Set-Variable -Name $argument -Value @()
    }
    . $arguments
    Check ($Ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Level' } | ForEach-Object { $_.Extent.Text.Contains("'Vegetation'") }) 'Vegetation is an accepted runner level'
    $clauses = @($nodes | ForEach-Object { $_.Clauses } | Where-Object { $_.Item1.Extent.Text -ceq '$Level -eq ''Vegetation''' -and $_.Item2.Extent.Text.Contains('& dotnet') })
    if ($clauses.Count -ne 1) { throw "expected one Vegetation command branch" }
    $body = $clauses[0].Item2.Extent.Text
    $branch = [scriptblock]::Create($body.Substring(1, $body.Length - 2))
    Check ($branch.ToString().Contains("vegetation `$candMod (Join-Path `$outputs 'vegetation.txt')")) 'Vegetation invokes the offline command with no params or store'
    Check ($branch.ToString().Contains('if ($code -ne 0)')) 'Vegetation propagates command failure'

    $Out = Join-Path $Work 'vegetation-run'
    $outputs = Join-Path $Out 'outputs'
    $Baseline = Join-Path $Work 'vegetation-baseline'
    $BaselineRoot = Join-Path $Work 'vegetation-records'
    New-Item -ItemType Directory -Force $outputs, $Baseline | Out-Null
    $reference = @('vegetation-ruler 1', 'earth reference sha256 AAA', 'table mix[0]=f32:3F800000', 'table mix[1]=f32:40000000')
    $candidate = @('vegetation-ruler 1', 'earth candidate sha256 BBB', 'table mix[0]=f32:3F800000', 'table mix[1]=f32:40000000')
    function Write-OutputLines([string]$Path, [string[]]$Lines) {
        [IO.File]::WriteAllText($Path, (($Lines -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
    }
    function Compare-Lines([string[]]$BaseLines, [string[]]$GotLines, [bool]$Expected, [string]$What, [switch]$Corrupt, [switch]$MissingOutput) {
        $baseFile = Join-Path $Baseline 'vegetation.txt'
        $gotFile = Join-Path $outputs 'vegetation.txt'
        Write-OutputLines $baseFile $BaseLines
        Write-OutputLines (Join-Path $Baseline 'SHA256SUMS') @("$(Sha $baseFile)  vegetation.txt")
        if ($Corrupt) { Add-Content -LiteralPath $baseFile -Value 'corrupt' }
        if ($MissingOutput) { Remove-Item -LiteralPath $gotFile -Force -ErrorAction SilentlyContinue }
        else { Write-OutputLines $gotFile $GotLines }
        $failed = 0; $script:vegetationMessages = @()
        . $compare
        Check (($failed -eq 0) -eq $Expected) $What
    }
    Compare-Lines $reference $candidate $true 'Vegetation baseline excludes only DLL identity'
    Compare-Lines $reference @($candidate[0..2] + 'table mix[1]=f32:40000001') $false 'Vegetation baseline rejects one changed bit'
    Compare-Lines $reference @($candidate[0..1] + $candidate[3] + $candidate[2]) $false 'Vegetation baseline preserves order'
    Compare-Lines $reference $candidate $false 'Vegetation verifies stored SHA256SUMS' -Corrupt
    Compare-Lines $reference $candidate $false 'Vegetation requires its output row' -MissingOutput
    Compare-Lines $reference @($candidate | Where-Object { $_ -cnotlike 'earth *' }) $false 'Vegetation rejects missing candidate identity'
    Compare-Lines $reference @($candidate + 'earth second') $false 'Vegetation rejects duplicate candidate identity'
    Compare-Lines @($reference | Where-Object { $_ -cnotlike 'earth *' }) $candidate $false 'Vegetation rejects missing baseline identity'
    Compare-Lines @($reference + 'earth second') $candidate $false 'Vegetation rejects duplicate baseline identity'

    Write-OutputLines (Join-Path $outputs 'vegetation.txt') $candidate
    $sums = Join-Path $Out 'SHA256SUMS'
    Write-OutputLines $sums @("$(Sha (Join-Path $outputs 'vegetation.txt'))  vegetation.txt")
    $manifest = Join-Path $Out 'manifest.txt'
    Write-OutputLines $manifest @('test manifest')
    $Record = 'vegetation'; $failed = 0; $missing = 0
    . $recordBlock
    $saved = Join-Path $BaselineRoot 'vegetation'
    Check ((Test-Path (Join-Path $saved 'vegetation.txt')) -and (Test-Path (Join-Path $saved 'SHA256SUMS')) -and (Test-Path (Join-Path $saved 'manifest.txt'))) 'Vegetation records output, SHA256SUMS and manifest'
    Check ((Sha (Join-Path $saved 'vegetation.txt')) -ceq (Sha (Join-Path $outputs 'vegetation.txt'))) 'Vegetation records exact output bytes'
    $threw = $false
    try { . $recordBlock } catch { $threw = $_.Exception.Message -like '*never overwritten*' }
    Check $threw 'Vegetation refuses to overwrite a record'
    $Record = 'failed'; $failed = 1; $threw = $false
    try { . $recordBlock } catch { $threw = $_.Exception.Message -ceq 'not recorded: the run failed or lacked data' }
    Check $threw 'Vegetation refuses to record a failed level'
}
