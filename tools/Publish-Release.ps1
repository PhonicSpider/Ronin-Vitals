<#
.SYNOPSIS
  Builds the Ronin Vitals release package: a self-contained single-file RoninVitals.exe, zipped, with its SHA-256 checksum.

.DESCRIPTION
  The version comes from <Version> in RoninVitals\RoninVitals.csproj. The app's updater looks for exactly these files on the
  GitHub release (one pair per platform, win-x64 and win-x86), so keep their names as they are:
    RoninVitals-<version>-<platform>.zip          (holds RoninVitals.exe)
    RoninVitals-<version>-<platform>.zip.sha256   ("<hash>  <zip name>")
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
    # Where to put the packages instead of publish\<version>, which is emptied first.
    [string]$OutputPath,
    [switch]$Sign,
    [switch]$Folder,
    [switch]$Installer,
    [switch]$DownloadSigningClientOnly,
    [string[]]$Platforms = @('win-x64', 'win-x86')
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

# Everything SignTool needs before the file to sign.
function Get-SigningArguments {
    $settingsPath = Join-Path $PSScriptRoot 'signing.local.json'
    if (-not (Test-Path $settingsPath)) { throw "Missing $settingsPath. Copy signing.local.example.json and fill it in." }
    if (-not (Get-Command az -ErrorAction SilentlyContinue)) { throw 'The Azure CLI (az) is needed for signing. Install it, then run: az login' }
    az account show --only-show-errors -o none 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Not logged in to Azure. Run: az login' }

    $signTool = Find-SignTool
    $dlib = Join-Path (Get-SigningClientFolder) 'bin\x64\Azure.CodeSigning.Dlib.dll'
    $metadataPath = Join-Path $PSScriptRoot '.signing\metadata.json'
    Copy-Item $settingsPath $metadataPath -Force

    @{ SignTool = $signTool; Dlib = $dlib; Metadata = $metadataPath }
}

function Sign-Executable([string]$Path) {
    $signing = Get-SigningArguments
    & $signing.SignTool sign /v /fd SHA256 /tr $timestampServer /td SHA256 /dlib $signing.Dlib /dmdf $signing.Metadata $Path
    if ($LASTEXITCODE -ne 0) { throw "SignTool failed to sign $Path" }
    Confirm-Signature $signing.SignTool $Path
}

# Before signing, as it changes the file. See Limit-LibrarySearch.ps1.
function Limit-LibrarySearch([string]$Path) { & (Join-Path $PSScriptRoot 'Limit-LibrarySearch.ps1') -Path $Path }

function Confirm-Signature([string]$SignTool, [string]$Path) {
    & $SignTool verify /pa /v $Path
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

# The app, its launcher and its helper ship as one version, so they must say the same one.
foreach ($other in 'RoninVitals.Launcher\RoninVitals.Launcher.csproj', 'RoninVitals.Admin\RoninVitals.Admin.csproj') {
    $otherVersion = ([xml](Get-Content (Join-Path $root $other))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if ($otherVersion -ne $version) { throw "$other says version $otherVersion, but the app says $version. Make them match." }
}

# A version that has been released, or already built, is never written over. Raise <Version> instead.
if (-not $OutputPath) {
    if (git -C $root tag --list "v$version") { throw "Version $version is already released (tag v$version). Raise <Version> before building." }
}
$outputFolder = if ($OutputPath) { $OutputPath } else { Join-Path $root "publish\$version" }
if ((Test-Path $outputFolder) -and (Get-ChildItem $outputFolder -Force)) {
    throw "$outputFolder already has files in it. Raise <Version>, or move that folder away first."
}
New-Item -ItemType Directory -Path $outputFolder -Force | Out-Null

function Build-Package([string]$platform) {
    $stagingFolder = Join-Path $outputFolder "staging-$platform"
    New-Item -ItemType Directory -Path $stagingFolder | Out-Null

    $publishArguments = @(
        'publish', $project,
        '-c', 'Release', '-r', $platform, '--self-contained',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=None',
        '-o', $stagingFolder
    )
    if ($ArtifactsPath) { $publishArguments += @('--artifacts-path', (Join-Path $ArtifactsPath $platform)) }
    dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $platform" }

    $program = Join-Path $stagingFolder 'RoninVitals.exe'
    if (-not (Test-Path $program)) { throw "The $platform publish did not produce RoninVitals.exe" }

    Limit-LibrarySearch $program
    if ($Sign) { Sign-Executable $program }

    $packageName = "RoninVitals-$version-$platform.zip"
    $packagePath = Join-Path $outputFolder $packageName
    Compress-Archive -Path $program -DestinationPath $packagePath -CompressionLevel Optimal

    $hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $packageName" | Set-Content -Path "$packagePath.sha256" -Encoding ascii -NoNewline

    Remove-Item $stagingFolder -Recurse -Force
    "{0}  ({1:N1} MB)" -f $packagePath, ((Get-Item $packagePath).Length / 1MB)
    "SHA-256: $hash"
}

# The folder layout: RoninVitals.exe (the launcher) on top, the app's files in app\. The launcher carries the list of those files,
# so they are published and signed first and the launcher is built from what is really there. The zip is a portable copy, with
# everything inside a "Ronin Vitals" folder so unzipping at the top of a drive doesn't scatter it.
function Build-FolderPackage([string]$platform) {
    $zipRoot = Join-Path $outputFolder "folder-$platform"
    $stagingFolder = Join-Path $zipRoot 'Ronin Vitals'
    $appFolder = Join-Path $stagingFolder 'app'
    $launcherOutput = Join-Path $outputFolder "launcher-$platform"

    dotnet publish $project -c Release -r $platform --self-contained -p:DebugType=None -o $appFolder
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for the $platform app folder" }
    Limit-LibrarySearch (Join-Path $appFolder 'RoninVitals.exe')
    if ($Sign) { 'RoninVitals.exe', 'RoninVitals.dll' | ForEach-Object { Sign-Executable (Join-Path $appFolder $_) } }

    # The admin helper is one program holding all of its own code, so nothing swapped in the folder ever runs as administrator.
    $helperProject = Join-Path $root 'RoninVitals.Admin\RoninVitals.Admin.csproj'
    $helperOutput = Join-Path $outputFolder "helper-$platform"
    dotnet publish $helperProject -c Release -r $platform --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $helperOutput
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for the $platform admin helper" }
    $helper = Join-Path $appFolder 'RoninVitals.Admin.exe'
    Copy-Item (Join-Path $helperOutput 'RoninVitals.Admin.exe') $helper
    Limit-LibrarySearch $helper
    if ($Sign) { Sign-Executable $helper }
    Remove-Item $helperOutput -Recurse -Force

    $files = Get-ChildItem $appFolder -Recurse -File | ForEach-Object {
        @{
            Path   = $_.FullName.Substring($appFolder.Length + 1).Replace('\', '/')
            Size   = $_.Length
            Sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $listPath = Join-Path $outputFolder "files-$platform.json"
    @{ Version = "$version"; Files = @($files) } | ConvertTo-Json -Depth 4 | Set-Content -Path $listPath -Encoding utf8

    # The launcher is compiled to native code. That uses Visual Studio's C++ tools, found through vswhere.
    $installerFolder = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if (-not (Test-Path (Join-Path $installerFolder 'vswhere.exe'))) { throw "Visual Studio's C++ build tools are needed to build the launcher." }
    if ($env:PATH -notlike "*$installerFolder*") { $env:PATH = "$env:PATH;$installerFolder" }
    $launcherProject = Join-Path $root 'RoninVitals.Launcher\RoninVitals.Launcher.csproj'
    dotnet publish $launcherProject -c Release -r $platform -p:DebugType=None "-p:InstallManifest=$listPath" -o $launcherOutput
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for the $platform launcher" }

    $launcher = Join-Path $stagingFolder 'RoninVitals.exe'
    Copy-Item (Join-Path $launcherOutput 'RoninVitals.Launcher.exe') $launcher
    if ($Sign) { Sign-Executable $launcher }

    $verify = Start-Process -FilePath $launcher -ArgumentList '--verify-only' -PassThru -Wait
    if ($verify.ExitCode -ne 0) { throw "The $platform launcher does not accept the files it was built with" }

    New-Item -ItemType Directory -Path (Join-Path $stagingFolder 'Plugins') | Out-Null
    Set-Content -Path (Join-Path $stagingFolder 'portable.txt') -Value 'This copy keeps its data in the Data folder beside this file.' -Encoding ascii

    $packageName = "RoninVitals-$version-$platform-portable.zip"
    $packagePath = Join-Path $outputFolder $packageName
    Compress-Archive -Path $stagingFolder -DestinationPath $packagePath -CompressionLevel Optimal
    $hash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $packageName" | Set-Content -Path "$packagePath.sha256" -Encoding ascii -NoNewline
    Remove-Item $launcherOutput -Recurse -Force
    Remove-Item $listPath
    "{0}  ({1:N1} MB)" -f $packagePath, ((Get-Item $packagePath).Length / 1MB)
    "SHA-256: $hash"

    if ($Installer) { Build-Installer $platform $stagingFolder }
    Remove-Item $zipRoot -Recurse -Force
}

function Build-Installer([string]$platform, [string]$stagingFolder) {
    $compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $compiler) { throw 'Inno Setup 6 is needed to build the installer. Install it, or leave out -Installer.' }

    $compilerArguments = @("/DAppVersion=$version", "/DPlatform=$platform", "/DSource=$stagingFolder", "/DOutput=$outputFolder")
    if ($Sign) {
        # Inno Setup signs setup and its uninstaller itself. In its command, $q is a quote and $f the file.
        $signing = Get-SigningArguments
        $command = "`$q$($signing.SignTool)`$q sign /fd SHA256 /tr $timestampServer /td SHA256 /dlib `$q$($signing.Dlib)`$q /dmdf `$q$($signing.Metadata)`$q `$f"
        $compilerArguments += @('/DSigned', "/Svitals=$command")
    }
    & $compiler @compilerArguments (Join-Path $PSScriptRoot 'installer.iss')
    if ($LASTEXITCODE -ne 0) { throw "The $platform installer did not build" }

    $setup = Join-Path $outputFolder "RoninVitals-$version-$platform-setup.exe"
    if ($Sign) { Confirm-Signature (Get-SigningArguments).SignTool $setup }
    $hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $setup -Leaf)" | Set-Content -Path "$setup.sha256" -Encoding ascii -NoNewline
    "{0}  ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB)
}

# 64-bit is the normal build; 32-bit is for the few PCs still running 32-bit Windows 10.
foreach ($platform in $Platforms) { Build-Package $platform }
if ($Folder -or $Installer) { foreach ($platform in $Platforms) { Build-FolderPackage $platform } }
