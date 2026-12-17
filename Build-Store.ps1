param(
    [string]$ConfigPath = "$PSScriptRoot\Packaging\StoreConfig.json",
    [string]$DotNet,
    [switch]$Preview
)

$ErrorActionPreference = 'Stop'

if (!$DotNet) {
    $localSdk = "$PSScriptRoot\bin\Toolchain\dotnet\dotnet.exe"

    $DotNet = if (Test-Path -LiteralPath $localSdk) {
        $localSdk
    } else {
        'dotnet'
    }
}

$hostPath = (Get-Command $DotNet -CommandType Application).Source
$config = if ($Preview) {
    '--preview'
} else {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ConfigPath)
}

& $hostPath run --project "$PSScriptRoot\Packaging" -c Release -- $hostPath $config

if ($LASTEXITCODE) {
    throw 'Store build failed. Check the errors above and use the .NET 10 SDK.'
}
