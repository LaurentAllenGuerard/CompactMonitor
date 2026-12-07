# Lays out publish\web: what the studio kit deploys to fxms.net/compactperf/ (its product "compactperf", whose
# folder this is). It holds one release's installer, zip and SHA256SUMS.txt beside a small index.html that
# sends a visitor who opens the folder's address to the tools page, where the download buttons are.
#   .\scripts\web.ps1                 # the version in CompactPerf.csproj (scripts\release.ps1 runs it at the end)
#   .\scripts\web.ps1 -Version 1.0.0
# Then deploy it with the kit: python kit\studio.py deploy compactperf, from the server project. The tools page
# (Serveur2026\landing\tools\index.html) names the files with their version: update it for a new version.
param([string]$Version)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
if (-not $Version) {
    $Version = (Select-Xml -Path (Join-Path $root "src\CompactPerf\CompactPerf.csproj") -XPath "//Version").Node.InnerText
}
$rel = Join-Path $root "publish\release\$Version"
$name = "CompactPerf-$Version-win-x64"
$files = "$name-setup.exe", "$name.zip", "SHA256SUMS.txt" | ForEach-Object { Join-Path $rel $_ }
foreach ($f in $files) { if (-not (Test-Path $f)) { throw "$f not found: run scripts\release.ps1 first" } }

$web = Join-Path $root "publish\web"
if (Test-Path $web) { Remove-Item $web -Recurse -Force }
New-Item -ItemType Directory $web | Out-Null
Copy-Item $files $web
Set-Content (Join-Path $web "index.html") -Encoding UTF8 -Value @"
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>CompactPerf $Version downloads</title>
<meta name="robots" content="noindex">
<meta http-equiv="refresh" content="0; url=https://fxms.net/tools/#compactperf">
<link rel="canonical" href="https://fxms.net/tools/">
</head>
<body>
<p>The CompactPerf downloads are on <a href="https://fxms.net/tools/#compactperf">fxms.net/tools</a>.</p>
</body>
</html>
"@
Get-ChildItem $web | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
"web folder: $web"
