$ErrorActionPreference = 'Stop'

# Both scripts may replace only this user's development registration.
$location = Join-Path $env:LOCALAPPDATA 'Programs\ExplorerUtils'
$current = Get-AppxPackage -Name 'RicardoSaracino.ExplorerUtils'

if ($current -and (!$current.IsDevelopmentMode -or $current.InstallLocation -ne $location)) {
    throw "Explorer Utils is already registered at $($current.InstallLocation). Only the development registration at $location can be changed."
}

if (Get-Process -Name ExplorerUtils -ErrorAction SilentlyContinue) {
    throw 'Wait for the active Explorer Utils operation to finish and close its window before updating or uninstalling.'
}

[pscustomobject]@{
    Location = $location
    Package = $current
}
