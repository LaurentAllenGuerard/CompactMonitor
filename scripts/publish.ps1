# Publishes a ReadyToRun build to publish\<rid>.
#   .\scripts\publish.ps1                              # win-x64, framework-dependent single file (needs the .NET 10 desktop runtime)
#   .\scripts\publish.ps1 -Rid linux-x64 -SelfContained  # Linux build that needs no runtime on the target
#   .\scripts\publish.ps1 -Rid osx-arm64 -SelfContained
#   .\scripts\publish.ps1 -OutDir <folder>                 # somewhere else (scripts\release.ps1 does this)
param(
    [string]$Rid = "win-x64",
    [string]$Configuration = "Release",
    [switch]$SelfContained,
    [string]$OutDir
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = if ($OutDir) { $OutDir } else { Join-Path $root "publish\$Rid" }
$sc = if ($SelfContained) { "true" } else { "false" }
$single = if ($SelfContained) { "false" } else { "true" }   # a self-contained single file self-extracts; keep it plain
dotnet publish (Join-Path $root "src\CompactPerf") -c $Configuration -r $Rid --self-contained $sc `
    -p:PublishReadyToRun=true -p:PublishSingleFile=$single -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# the license and the notices for the bundled components travel with the binary
Copy-Item (Join-Path $root "LICENSE") (Join-Path $out "LICENSE.txt")
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $out
Copy-Item (Join-Path $root "third-party\SkiaSharp-THIRD-PARTY-NOTICES.txt") $out
if ($SelfContained) {
    # a self-contained build ships the .NET runtime, whose runtime pack carries notices of its own
    $packs = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.netcore.app.runtime.$Rid"
    $pack = Get-ChildItem $packs -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $tpn = if ($pack) { Join-Path $pack.FullName "THIRD-PARTY-NOTICES.TXT" } else { $null }
    if ($tpn -and (Test-Path $tpn)) { Copy-Item $tpn (Join-Path $out "dotnet-THIRD-PARTY-NOTICES.txt") }
    else { Write-Warning "runtime pack notices not found under $packs; copy THIRD-PARTY-NOTICES.TXT from the .NET runtime pack next to the binary" }
}
Get-ChildItem $out | Measure-Object Length -Sum | ForEach-Object { "{0} files, {1:N1} MB" -f $_.Count, ($_.Sum / 1MB) }
Get-ChildItem $out -Filter "CompactPerf*" | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 2) } } | Format-Table -AutoSize
"published to $out"
