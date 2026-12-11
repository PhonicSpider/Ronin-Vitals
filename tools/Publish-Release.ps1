<#
.SYNOPSIS
  Builds the Ronin Vitals release package: a self-contained single-file RoninVitals.exe, zipped, with its SHA-256 checksum.

.DESCRIPTION
  The version comes from <Version> in RoninVitals\RoninVitals.csproj. The app's updater looks for exactly these two files on the
  GitHub release, so keep their names as they are:
    RoninVitals-<version>-win-x64.zip          (holds RoninVitals.exe)
    RoninVitals-<version>-win-x64.zip.sha256   ("<hash>  <zip name>")
  Output goes to publish\<version>\ (ignored by git).

  With -Sign, RoninVitals.exe is Authenticode-signed with Azure Artifact Signing before it is zipped. That needs:
    - the Azure CLI, logged in (az login) as an account holding the "Artifact Signing Certificate Profile Signer" role
    - tools\signing.local.json (copy signing.local.example.json); it is git-ignored
    - the Windows SDK (SignTool) and the .NET 8 runtime
  The signing client package is downloaded once into tools\.signing\ (git-ignored); -DownloadSigningClientOnly fetches just that.

  Upload with:
    gh release create v<version> publish\<version>\* --title "Ronin Vitals <version>" --notes-file <notes.md>
#>
param(
    [string]$ArtifactsPath,
    [switch]$Sign,
    [switch]$DownloadSigningClientOnly
)

$ErrorActionPreference = 'Stop'

$signingClientPackage = 'Microsoft.ArtifactSigning.Client'
$timestampServer = 'http://timestamp.acs.microsoft.com'

function Find-SignTool {
    $kitRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $newest = Get-ChildItem $kitRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.' -and (Test-Path (Join-Path $_.FullName 'x64\signtool.exe')) } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (-not $newest) { throw 'SignTool not found. Install the Windows 10/11 SDK (Signing Tools for Desktop Apps).' }
    Join-Path $newest.FullName 'x64\signtool.exe'
}

function Get-SigningClientFolder {
    $folder = Join-Path $PSScriptRoot '.signing\client'
    $dlib = Join-Path $folder 'bin\x64\Azure.CodeSigning.Dlib.dll'
    if (Test-Path $dlib) { return $folder }

    $packageId = $signingClientPackage.ToLowerInvariant()
    $versions = (Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$packageId/index.json").versions
    $latest = $versions | Where-Object { $_ -notmatch '-' } | Select-Object -Last 1
    $archive = Join-Path $PSScriptRoot ".signing\$packageId.$latest.zip"
    New-Item -ItemType Directory -Path (Split-Path $archive) -Force | Out-Null
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$packageId/$latest/$packageId.$latest.nupkg" -OutFile $archive
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
    Expand-Archive $archive -DestinationPath $folder
    Remove-Item $archive
    if (-not (Test-Path $dlib)) { throw "The signing client package layout changed: $dlib is missing." }
    $folder
}

function Sign-Executable([string]$Path) {
    $settingsPath = Join-Path $PSScriptRoot 'signing.local.json'
    if (-not (Test-Path $settingsPath)) { throw "Missing $settingsPath. Copy signing.local.example.json and fill it in." }
    if (-not (Get-Command az -ErrorAction SilentlyContinue)) { throw 'The Azure CLI (az) is needed for signing. Install it, then run: az login' }
    az account show --only-show-errors -o none 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Not logged in to Azure. Run: az login' }

    $signTool = Find-SignTool
    $dlib = Join-Path (Get-SigningClientFolder) 'bin\x64\Azure.CodeSigning.Dlib.dll'
    $metadataPath = Join-Path $PSScriptRoot '.signing\metadata.json'
    Copy-Item $settingsPath $metadataPath -Force

    & $signTool sign /v /fd SHA256 /tr $timestampServer /td SHA256 /dlib $dlib /dmdf $metadataPath $Path
    if ($LASTEXITCODE -ne 0) { throw 'SignTool failed to sign RoninVitals.exe' }
    & $signTool verify /pa /v $Path
    if ($LASTEXITCODE -ne 0) { throw 'The signature did not verify' }

    $signature = Get-AuthenticodeSignature $Path
    if ($signature.Status -ne 'Valid') { throw "Signature status: $($signature.Status)" }
    "Signed by: " + $signature.SignerCertificate.Subject
}

if ($DownloadSigningClientOnly) {
    "Signing client ready in: " + (Get-SigningClientFolder)
    return
}

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'RoninVitals\RoninVitals.csproj'

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> found in $project" }

$outputFolder = Join-Path $root "publish\$version"
$stagingFolder = Join-Path $outputFolder 'staging'
if (Test-Path $outputFolder) { Remove-Item $outputFolder -Recurse -Force }
New-Item -ItemType Directory -Path $stagingFolder | Out-Null

$publishArguments = @(
    'publish', $project,
    '-c', 'Release', '-r', 'win-x64', '--self-contained',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=None',
    '-o', $stagingFolder
)
if ($ArtifactsPath) { $publishArguments += @('--artifacts-path', $ArtifactsPath) }
dotnet @publishArguments
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$program = Join-Path $stagingFolder 'RoninVitals.exe'
if (-not (Test-Path $program)) { throw 'The publish did not produce RoninVitals.exe' }

if ($Sign) { Sign-Executable $program }

$packageName = "RoninVitals-$version-win-x64.zip"
$packagePath = Join-Path $outputFolder $packageName
Compress-Archive -Path $program -DestinationPath $packagePath -CompressionLevel Optimal

$hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $packageName" | Set-Content -Path "$packagePath.sha256" -Encoding ascii -NoNewline

Remove-Item $stagingFolder -Recurse -Force
"{0}  ({1:N1} MB)" -f $packagePath, ((Get-Item $packagePath).Length / 1MB)
"SHA-256: $hash"
