param(
    [string]$ClangFormat = 'clang-format.exe',
    [string]$Prettier = 'prettier.cmd'
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (!(Get-Command $ClangFormat -ErrorAction SilentlyContinue)) {
        $locator = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
        $ClangFormat = & $locator -latest -products '*' -find 'VC\Tools\Llvm\x64\bin\clang-format.exe' |
            Select-Object -First 1
    }
    if (!$ClangFormat) {
        throw 'Install clang-format or provide -ClangFormat.'
    }
    & $ClangFormat --dry-run --Werror ShellExtension/ExplorerCommand.cpp
    if ($LASTEXITCODE) {
        throw 'clang-format check failed.'
    }
    if (Get-Command $Prettier -ErrorAction SilentlyContinue) {
        & $Prettier --check .
    } else {
        npx.cmd --yes prettier@3.10.1 --check .
    }
    if ($LASTEXITCODE) {
        throw 'Prettier check failed.'
    }
    dotnet format ExplorerUtils.sln --verify-no-changes
    if ($LASTEXITCODE) {
        throw 'dotnet format check failed.'
    }
    dotnet build ExplorerUtils.sln -c Release --no-restore -warnaserror
    if ($LASTEXITCODE) {
        throw 'Build or analyzer check failed.'
    }
} finally {
    Pop-Location
}
