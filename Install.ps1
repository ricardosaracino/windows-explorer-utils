param([switch]$SkipBuild)

$ErrorActionPreference = 'Stop'

if (!$SkipBuild) {
    & "$PSScriptRoot\Build.ps1"
}

$package = Join-Path $PSScriptRoot 'bin\Package'
$registration = & "$PSScriptRoot\Get-LocalRegistration.ps1"
$location = $registration.Location

# Fail before removing a working registration when a previous build was interrupted.
$required = @(
    'AppxManifest.xml', 'ExplorerUtils.exe', 'ExplorerUtils.dll', 'ExplorerUtils.Shell.dll'
    'ExplorerUtils.deps.json', 'ExplorerUtils.runtimeconfig.json'
    'Assets\Square44x44Logo.png', 'Assets\Square150x150Logo.png', 'Assets\StoreLogo.png'
)

foreach ($file in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $package $file) -PathType Leaf)) {
        throw "Package is missing $file. Rebuild with Build.ps1."
    }
}

if ($registration.Package) {
    # Windows rejects an in-place registration of the same development package version.
    Remove-AppxPackage -Package $registration.Package.PackageFullName -PreserveApplicationData
}

[IO.Directory]::CreateDirectory($location) | Out-Null
Copy-Item -Path "$package\*" -Destination $location -Recurse -Force
Add-AppxPackage -Register "$location\AppxManifest.xml"

Write-Host "Registered Explorer Utils for this user at $location"
Write-Host 'Open a new Explorer window and right-click a file, folder or folder background.'
