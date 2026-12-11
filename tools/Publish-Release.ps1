<#
.SYNOPSIS
  Builds the Ronin Vitals release package: a self-contained single-file RoninVitals.exe, zipped, with its SHA-256 checksum.

.DESCRIPTION
  The version comes from <Version> in RoninVitals\RoninVitals.csproj. The app's updater looks for exactly these two files on the
  GitHub release, so keep their names as they are:
    RoninVitals-<version>-win-x64.zip          (holds RoninVitals.exe)
    RoninVitals-<version>-win-x64.zip.sha256   ("<hash>  <zip name>")
  Output goes to publish\<version>\ (ignored by git). Upload with:
    gh release create v<version> publish\<version>\* --title "Ronin Vitals <version>" --notes-file <notes.md>
#>
param(
    [string]$ArtifactsPath
)

$ErrorActionPreference = 'Stop'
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

$packageName = "RoninVitals-$version-win-x64.zip"
$packagePath = Join-Path $outputFolder $packageName
Compress-Archive -Path $program -DestinationPath $packagePath -CompressionLevel Optimal

$hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $packageName" | Set-Content -Path "$packagePath.sha256" -Encoding ascii -NoNewline

Remove-Item $stagingFolder -Recurse -Force
"{0}  ({1:N1} MB)" -f $packagePath, ((Get-Item $packagePath).Length / 1MB)
"SHA-256: $hash"
