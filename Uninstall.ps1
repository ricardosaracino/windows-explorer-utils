$ErrorActionPreference = 'Stop'

$location = Join-Path $env:LOCALAPPDATA 'Programs\ExplorerUtils'
$current = Get-AppxPackage -Name 'RicardoSaracino.ExplorerUtils'

if ($current) {
    if (!$current.IsDevelopmentMode -or $current.InstallLocation -ne $location) {
        throw "This script only removes the development registration at $location."
    }

    if (Get-Process -Name ExplorerUtils -ErrorAction SilentlyContinue) {
        throw 'Wait for the active Explorer Utils operation to finish before uninstalling.'
    }

    Remove-AppxPackage -Package $current.PackageFullName -PreserveApplicationData
}

Write-Host 'Explorer Utils is unregistered. The local build and undo history were preserved.'
