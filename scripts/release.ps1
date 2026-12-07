# Builds the Windows x64 release in publish\release\<version>: the self-contained app signed, then
#   CompactPerf-<version>-win-x64.zip         the app folder, to unzip anywhere and run
#   CompactPerf-<version>-win-x64-setup.exe   a per-user installer (no admin rights), itself and its uninstaller signed
#   SHA256SUMS.txt
# and lays them out in publish\web for the fxms.net download page (scripts\web.ps1).
#   .\scripts\release.ps1            # signed: needs the one-time setup described in scripts\sign.ps1
#   .\scripts\release.ps1 -NoSign    # unsigned, to try the packaging
# The version comes from src\CompactPerf\CompactPerf.csproj. Needs Inno Setup 6 (winget install -e --id JRSoftware.InnoSetup).
param([switch]$NoSign)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$rid = "win-x64"
$version = (Select-Xml -Path (Join-Path $root "src\CompactPerf\CompactPerf.csproj") -XPath "//Version").Node.InnerText
$name = "CompactPerf-$version-$rid"
$dir = Join-Path $root "publish\release\$version"
$app = Join-Path $dir $name

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
          "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found: winget install -e --id JRSoftware.InnoSetup" }
$sign = Join-Path $PSScriptRoot "sign.ps1"
$innoSign = if ($NoSign) { $null } else { & $sign -InnoCommand }   # checks the signing setup before the build

if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
& (Join-Path $PSScriptRoot "publish.ps1") -Rid $rid -SelfContained -OutDir $app
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
Get-ChildItem $app -Recurse -Filter *.pdb | Remove-Item   # symbols stay out of the download

if (-not $NoSign) { & $sign $app }

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $dir "$name.zip"
# Entry names with forward slashes, as the zip format wants. Windows PowerShell's CreateFromDirectory writes
# backslashes, which unzip on Linux and macOS warns about.
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $app -Recurse -File) {
        $entry = "$name/" + $f.FullName.Substring($app.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry,
            [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }

$isccArgs = @("/Q", "/DAppVersion=$version", "/DAppDir=$app", "/DOutputDir=$dir", "/DOutputBaseFilename=$name-setup")
if (-not $NoSign) { $isccArgs += "/DSign", "/Ssigntool=$innoSign" }
& $iscc @isccArgs (Join-Path $root "installer\CompactPerf.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE" }
$setup = Join-Path $dir "$name-setup.exe"

$sums = foreach ($f in $zip, $setup) { "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLower(), (Split-Path $f -Leaf) }
# LF line endings: `sha256sum -c` (Linux, macOS, Git Bash) reads a CR as part of the file name and fails
[IO.File]::WriteAllText((Join-Path $dir "SHA256SUMS.txt"), (($sums -join "`n") + "`n"), [Text.Encoding]::ASCII)

""
foreach ($f in $zip, $setup) { "{0,-40} {1,8:N1} MB" -f (Split-Path $f -Leaf), ((Get-Item $f).Length / 1MB) }
foreach ($f in (Join-Path $app "CompactPerf.exe"), $setup) {
    $s = Get-AuthenticodeSignature $f
    $by = if ($s.SignerCertificate) { $s.SignerCertificate.GetNameInfo("SimpleName", $false) } else { "-" }
    "{0,-40} {1} {2}" -f (Split-Path $f -Leaf), $s.Status, $by
}
"release in $dir"

# the folder fxms.net/compactperf/ is deployed from (scripts\web.ps1)
& (Join-Path $PSScriptRoot "web.ps1") -Version $version
