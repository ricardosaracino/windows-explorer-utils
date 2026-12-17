param([switch]$SkipBuild)

$ErrorActionPreference = 'Stop'

if (!$SkipBuild) {
    & "$PSScriptRoot\Build.ps1"
}

$package = Join-Path $PSScriptRoot 'bin\Package'
$name = 'RicardoSaracino.ExplorerUtils'
$location = Join-Path $env:LOCALAPPDATA 'Programs\ExplorerUtils'
$current = Get-AppxPackage -Name $name

if ($current -and (!$current.IsDevelopmentMode -or $current.InstallLocation -ne $location)) {
    throw "Explorer Utils is already registered at $($current.InstallLocation)."
}

if (Get-Process -Name ExplorerUtils -ErrorAction SilentlyContinue) {
    throw 'Wait for the active Explorer Utils operation to finish and run Install.ps1 again.'
}

if (!(Test-Path -LiteralPath "$package\AppxManifest.xml")) {
    throw 'Build the app first with Build.ps1.'
}

if ($current) {
    # Windows rejects an in-place registration of the same development package version.
    Remove-AppxPackage -Package $current.PackageFullName -PreserveApplicationData
}

[IO.Directory]::CreateDirectory($location) | Out-Null
Copy-Item -Path "$package\*" -Destination $location -Recurse -Force
Add-AppxPackage -Register "$location\AppxManifest.xml"

Write-Host "Registered Explorer Utils for this user at $location"
Write-Host 'Open a new Explorer window and right-click a file, folder or folder background.'
