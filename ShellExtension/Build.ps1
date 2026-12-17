param(
    [Parameter(Mandatory)]
    [string]$OutputDirectory,
    [string]$ToolsRoot = $env:VCToolsInstallDir,
    [string]$SymbolsDirectory
)

$ErrorActionPreference = 'Stop'

$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$objects = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'obj')).FullName
$localTools = Join-Path $PSScriptRoot '..\bin\VCToolsInstallDir.txt'

if (!$ToolsRoot) {
    $locator = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'

    if (Test-Path -LiteralPath $locator) {
        $vs = & $locator -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath

        if ($vs) {
            $ToolsRoot = Get-ChildItem -LiteralPath (Join-Path $vs 'VC\Tools\MSVC') -Directory |
                Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
        }
    }
}

if (!$ToolsRoot -and (Test-Path -LiteralPath $localTools)) {
    $ToolsRoot = (Get-Content -LiteralPath $localTools -Raw).Trim()
}

if (!$ToolsRoot -or !(Test-Path -LiteralPath "$ToolsRoot\bin\Hostx64\x64\cl.exe")) {
    throw 'Install the Visual Studio 2022 x64 C++ build tools or set VCToolsInstallDir to the MSVC version directory.'
}

$sdk = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$version = Get-ChildItem -LiteralPath "$sdk\Include" -Directory |
    Where-Object { Test-Path -LiteralPath "$sdk\Lib\$($_.Name)\um\x64\shell32.lib" } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name

if (!$version) {
    throw 'Install the Windows 10 or 11 SDK with the desktop C++ libraries.'
}

$includes = @("/I$ToolsRoot\include")

foreach ($part in 'ucrt', 'shared', 'um', 'winrt') {
    $includes += "/I$sdk\Include\$version\$part"
}

$compileFlags = @()
$linkFlags = @()

if ($SymbolsDirectory) {
    $symbols = [IO.Directory]::CreateDirectory($SymbolsDirectory).FullName
    $compileFlags = @('/Z7', '/guard:cf')
    $linkFlags = @(
        '/GUARD:CF', '/DEBUG:FULL', '/INCREMENTAL:NO', '/OPT:REF', '/OPT:ICF'
        "/PDB:$symbols\ExplorerUtils.Shell.pdb", '/PDBALTPATH:%_PDB%'
    )
}

$arguments = @(
    '/nologo', '/utf-8', '/std:c++17', '/EHsc', '/W4', '/WX', '/O2', '/MT', '/LD', '/DUNICODE', '/D_UNICODE'
    "/Fo$objects\ExplorerCommand.obj", "$PSScriptRoot\ExplorerCommand.cpp"
    '/link', "/DEF:$PSScriptRoot\ExplorerUtils.Shell.def", "/OUT:$output\ExplorerUtils.Shell.dll"
    "/IMPLIB:$objects\ExplorerUtils.Shell.lib", '/DYNAMICBASE', '/NXCOMPAT'
    "/LIBPATH:$ToolsRoot\lib\x64", "/LIBPATH:$sdk\Lib\$version\ucrt\x64", "/LIBPATH:$sdk\Lib\$version\um\x64"
    'ole32.lib', 'shell32.lib', 'shlwapi.lib', 'user32.lib', 'uuid.lib', 'runtimeobject.lib'
)

& "$ToolsRoot\bin\Hostx64\x64\cl.exe" @includes @compileFlags @arguments @linkFlags

if ($LASTEXITCODE) {
    throw "Shell extension compilation failed ($LASTEXITCODE)."
}
