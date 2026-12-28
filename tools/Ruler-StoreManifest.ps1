<#
.SYNOPSIS
(SU-0013 plan 7.1, the environment pin) The data store's identity: one line per file of data\, glo90\ and ground\ (its path
relative to the store with /, its size and SHA-256, ordinal order), and the SHA-256 of that text, which it prints.

.DESCRIPTION
The model cache (cache\) is left out: the probes never read it. Hashing the whole store (about 9 GB) takes minutes, so each
file's SHA-256 is kept in C:\VS mods\work\su-0013\store-hash-cache.tsv by path, size and last write time, and hashed again
only when one of them changed. The full list is written beside the cache as store-manifest-<hash>.txt, so two runs'
stores can be compared file by file.

.EXAMPLE
powershell -File tools\Ruler-StoreManifest.ps1 -Store "$env:APPDATA\VintagestoryData\ModData\earth"
#>
param(
    [Parameter(Mandatory)][string]$Store,
    [string]$Cache = 'C:\VS mods\work\su-0013\store-hash-cache.tsv'
)
$ErrorActionPreference = 'Stop'
$Store = (Resolve-Path $Store).Path.TrimEnd('\')
$known = @{}
if (Test-Path $Cache) { foreach ($l in @(try { Get-Content $Cache -ErrorAction Stop } catch { @() })) { $p = $l -split "`t"; if ($p.Count -eq 4) { $known[$p[0]] = $p } } }
$lines = New-Object System.Collections.Generic.List[string]
$cacheOut = New-Object System.Collections.Generic.List[string]
foreach ($sub in 'data', 'glo90', 'ground') {
    $dir = Join-Path $Store $sub
    if (-not (Test-Path $dir)) { continue }
    foreach ($f in Get-ChildItem $dir -Recurse -File -Force) {
        $rel = $f.FullName.Substring($Store.Length + 1).Replace('\', '/')
        $stamp = $f.LastWriteTimeUtc.Ticks.ToString()
        $k = $known[$f.FullName]
        $sha = if ($k -and $k[1] -eq "$($f.Length)" -and $k[2] -eq $stamp) { $k[3] } else { (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash }
        $cacheOut.Add("$($f.FullName)`t$($f.Length)`t$stamp`t$sha")
        $lines.Add("$rel`t$($f.Length)`t$sha")
    }
}
$sorted = $lines.ToArray(); [Array]::Sort($sorted, [StringComparer]::Ordinal)
$text = ($sorted -join "`n") + "`n"
$hash = ([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($text))) -replace '-', '')
New-Item -ItemType Directory -Force (Split-Path $Cache) | Out-Null
# (two runs at once: each writes its own file and moves it over the cache; the cache only saves time, so a run that
# loses the race goes on without writing it)
$mine = "$Cache.$PID.tmp"
$cacheOut | Set-Content $mine -Encoding utf8
try { Move-Item -Force $mine $Cache -ErrorAction Stop } catch { Remove-Item $mine -ErrorAction SilentlyContinue }
$list = Join-Path (Split-Path $Cache) "store-manifest-$hash.txt"
if (-not (Test-Path $list)) { try { [IO.File]::WriteAllText("$list.$PID.tmp", $text); Move-Item -Force "$list.$PID.tmp" $list -ErrorAction Stop } catch { } }
"$hash ($($sorted.Length) files)"
