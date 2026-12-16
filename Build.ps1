param([string]$ToolsRoot = $env:VCToolsInstallDir)

$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot 'bin\Package'
$assets = Join-Path $package 'Assets'
[IO.Directory]::CreateDirectory($assets) | Out-Null

dotnet publish "$PSScriptRoot\ExplorerUtils.csproj" -c Release -r win-x64 --self-contained false -o $package -p:DebugType=None
if ($LASTEXITCODE) {
    throw "Publishing Explorer Utils failed ($LASTEXITCODE)."
}

& "$PSScriptRoot\ShellExtension\Build.ps1" -OutputDirectory $package -ToolsRoot $ToolsRoot
Copy-Item -LiteralPath "$PSScriptRoot\Package.appxmanifest" -Destination "$package\AppxManifest.xml" -Force
foreach ($file in 'Square44x44Logo.png', 'Square150x150Logo.png', 'StoreLogo.png') {
    Copy-Item -LiteralPath "$PSScriptRoot\Assets\$file" -Destination $assets -Force
}
Write-Host "Built Explorer Utils in $package"
