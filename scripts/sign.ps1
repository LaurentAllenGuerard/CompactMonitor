# Signs Windows binaries with Azure Artifact Signing: the Windows SDK signtool, Microsoft's signing dlib and a
# timestamp (the certificates live three days; the timestamp keeps a signature valid long after that).
#   .\scripts\sign.ps1 publish\release\1.0.0\CompactPerf-1.0.0-win-x64   # every .exe and .dll in it not signed yet
#   .\scripts\sign.ps1 a.exe b.dll -Force                              # these files, even when already signed
#   .\scripts\sign.ps1 -InnoCommand                                    # the command Inno Setup's SignTool runs
# Once per machine:
#   winget install -e --id Microsoft.Azure.ArtifactSigningClientTools
#   winget install -e --id Microsoft.AzureCLI
#   az login      (an account holding "Artifact Signing Certificate Profile Signer" on the signing account)
#   copy scripts\signing.sample.json to scripts\signing.json (git ignores it) and fill in the endpoint, account
#   and certificate profile from the Artifact Signing account's Overview page.
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Path,
    [string]$Metadata = (Join-Path $PSScriptRoot "signing.json"),
    [switch]$Force,
    [switch]$InnoCommand
)
$ErrorActionPreference = "Stop"
$timestamp = "http://timestamp.acs.microsoft.com"

$kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
$signtool = Get-ChildItem $kits -Directory -Filter "10.*" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName "x64\signtool.exe" } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $signtool) { throw "signtool.exe not found under $kits; install the Windows SDK" }

$dlib = @($env:ARTIFACT_SIGNING_DLIB,
          "$env:LOCALAPPDATA\Microsoft\MicrosoftArtifactSigningClientTools\Azure.CodeSigning.Dlib.dll",
          "$env:LOCALAPPDATA\Microsoft\MicrosoftTrustedSigningClientTools\Azure.CodeSigning.Dlib.dll") |
    Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $dlib) { throw "Azure.CodeSigning.Dlib.dll not found: winget install -e --id Microsoft.Azure.ArtifactSigningClientTools, or set ARTIFACT_SIGNING_DLIB" }

if (-not (Test-Path $Metadata)) { throw "$Metadata not found: copy scripts\signing.sample.json there and fill it in" }
$Metadata = (Resolve-Path $Metadata).Path

# the dlib signs in through the Azure CLI, which it looks for on PATH (missing there in a shell opened before
# the CLI was installed); signtool, and Inno Setup's compiler, inherit this process's PATH
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    $cli = @("$env:ProgramFiles\Microsoft SDKs\Azure\CLI2\wbin", "${env:ProgramFiles(x86)}\Microsoft SDKs\Azure\CLI2\wbin") |
        Where-Object { Test-Path (Join-Path $_ "az.cmd") } | Select-Object -First 1
    if (-not $cli) { throw "the Azure CLI is not installed: winget install -e --id Microsoft.AzureCLI, then az login" }
    $env:Path = "$cli;$env:Path"
}

if ($InnoCommand) {
    # Inno Setup replaces $q with a quote and $f with the quoted file to sign
    return '$q' + $signtool + '$q sign /fd SHA256 /tr ' + $timestamp + ' /td SHA256 /dlib $q' + $dlib + '$q /dmdf $q' + $Metadata + '$q $f'
}

if (-not $Path) { throw "nothing to sign: pass files or folders" }
$files = foreach ($p in $Path) {
    if (Test-Path $p -PathType Container) { Get-ChildItem $p -Recurse -File -Include *.exe, *.dll }
    else { Get-Item $p }
}
$todo = @($files | Where-Object { $Force -or (Get-AuthenticodeSignature $_.FullName).Status -ne "Valid" } |
    ForEach-Object { $_.FullName })
if ($todo.Count -eq 0) { "nothing to sign: every file already carries a valid signature"; return }

"signing $($todo.Count) file(s) with $signtool"
& $signtool sign /fd SHA256 /tr $timestamp /td SHA256 /dlib $dlib /dmdf $Metadata @todo
if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE" }

$bad = foreach ($f in $todo) {
    $s = Get-AuthenticodeSignature $f
    if ($s.Status -ne "Valid" -or -not $s.TimeStamperCertificate) { "{0}: {1} {2}" -f $f, $s.Status, $s.StatusMessage }
}
if ($bad) { throw "not signed and timestamped:`n" + ($bad -join "`n") }
$signer = (Get-AuthenticodeSignature $todo[0]).SignerCertificate.GetNameInfo("SimpleName", $false)
"signed and timestamped $($todo.Count) file(s) as $signer"
