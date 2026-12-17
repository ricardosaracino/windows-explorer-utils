param([string]$ToolsRoot = $env:VCToolsInstallDir)

$ErrorActionPreference = 'Stop'

$package = Join-Path $PSScriptRoot 'bin\Package'

dotnet publish "$PSScriptRoot\windows-explorer-utils.csproj" -c Release -r win-x64 --self-contained false -o $package -p:DebugType=None

if ($LASTEXITCODE) {
    throw "Publishing Explorer Utils failed ($LASTEXITCODE)."
}

& "$PSScriptRoot\ShellExtension\Build.ps1" -OutputDirectory $package -ToolsRoot $ToolsRoot

Write-Host "Built Explorer Utils in $package"
