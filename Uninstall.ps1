$ErrorActionPreference = 'Stop'

$registration = & "$PSScriptRoot\Get-LocalRegistration.ps1"

if ($registration.Package) {
    Remove-AppxPackage -Package $registration.Package.PackageFullName -PreserveApplicationData
}

Write-Host 'Explorer Utils is unregistered. The local build and undo history were preserved.'
