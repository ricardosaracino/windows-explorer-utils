# Explorer Utils

Rename files by date, normalize file extensions, send duplicates to the Recycle Bin, move files out of nested folders, and remove empty subdirectories from the main Windows 11 context menu. Explorer Utils runs on demand and shows progress in a native Windows dialog.

**[Get Explorer Utils from the Microsoft Store](https://apps.microsoft.com/detail/9nf62kgmrwg2)**

[Install from source](#install-from-source) · [Rename formats](#rename-formats) · [File extensions](#normalize-file-extensions) · [Duplicates](#remove-duplicates) · [Undo](#undo) · [Store build](#microsoft-store-build) · [Privacy](PRIVACY.md) · [MIT license](LICENSE)

![Explorer Utils folder menu with Normalize file extensions, a batch rename in progress, and 30 duplicates ready for review](docs/store/01-folder-commands.png)

## Install from source

Use **Windows 11 x64** with Developer Mode enabled for local package registration. Install the .NET 9 SDK with the Windows Desktop runtime, the Visual Studio 2022 MSVC x64 build tools, and a Windows 10 or 11 SDK.

From the repository root, run this command in Windows PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

Open a new File Explorer window, right-click a file or folder, and choose **Explorer Utils**. The menu also appears when you right-click empty space inside a folder.

The installer builds into `bin\Package`, copies the app to `%LOCALAPPDATA%\Programs\ExplorerUtils`, and registers it for the current user. Run it again to update. Wait for any active operation to finish before updating or uninstalling.

## Choose what to change

**Duplicate removal asks for confirmation.** Renaming, moving, cleanup and undo start immediately. Try them on a folder of sample files first.

| Where you right-click       | Date renames and extension normalization    | Duplicates, move and cleanup |
|-----------------------------|---------------------------------------------|------------------------------|
| One or more files           | Only the selected files                     | Hidden                       |
| One folder                  | Files in that folder and its subfolders     | Available                    |
| Multiple folders            | Files throughout each selected folder tree  | Hidden                       |
| Empty space inside a folder | Files in the open folder and its subfolders | Available                    |

Renaming leaves folder names unchanged. ZIP archives count as files, even when Explorer can open them like folders. Explorer Utils skips hidden and system items, symbolic links, junctions, other reparse points, and its own installation and undo history folders. If a selection exceeds the Windows command-line limit, select fewer items at a time.

Choose files and folders outside `%LOCALAPPDATA%` and `%APPDATA%`. Windows can redirect new items there to private app storage. Explorer Utils excludes these locations so that changes and undo remain visible in File Explorer.

### Rename formats

All six commands use `yyMMddHHmmssfff` for the local **creation time** or **last modified time**. The 15-digit timestamp starts with a two-digit year and ends with three millisecond digits, including leading zeros. A time ending in `.007` produces `007`, and `.1239` produces `123`. Renaming preserves the file’s extension and timestamps.

For example, take `Pictures\Summer Vacation.jpg` with a timestamp of December 10, 2026 at 05:13:00.123.

| Format                    | Example result                 |
|---------------------------|--------------------------------|
| First word + timestamp    | `Summer 261210051300123.jpg`   |
| Parent folder + timestamp | `Pictures 261210051300123.jpg` |
| Timestamp                 | `261210051300123.jpg`          |

The first word ends at the first space. The parent folder is the file’s immediate containing folder. If the prefix is empty, as with a parent folder at the root of a drive, the name starts with the timestamp. If a name is taken, Explorer Utils adds a number before the extension, such as `Summer 261210051300123 (1).jpg`.

![Explorer Utils in the file context menu beside a batch rename showing Beach 0206.txt becoming Beach 261215174549123.txt](docs/store/02-batch-rename.png)

### Normalize file extensions

Choose **Normalize file extensions** to lowercase the final extension on selected files or throughout a folder tree. For example, `Notes.PDF` becomes `Notes.pdf`, and `Backup.TAR.GZ` becomes `Backup.TAR.gz`. Files without an extension and names like `.ENV` stay as they are.

To keep JPEG photos together in Explorer, the command uses `.jpg` for `.jpg`, `.jpeg`, `.jpe`, `.jfif`, `.jif`, `.jfi`, and `.jiff` in any mix of uppercase and lowercase. It uses the filename alone and leaves the file contents and timestamps unchanged. If `Photo.jpg` already exists, `Photo.JPEG` becomes `Photo (1).jpg`. **Undo last operation** restores the original names, including capitalization.

### Remove duplicates

Right-click a folder or empty space inside it. Explorer Utils checks **only the files directly in that folder**. Files with different names or extensions can match. The command tells you which copies to remove.

| Command                                  | Copy kept in each group    |
|------------------------------------------|----------------------------|
| Remove · Old duplicates by creation time | Latest creation time       |
| Remove · New duplicates by creation time | Earliest creation time     |
| Remove · Old duplicates by modified time | Latest modification time   |
| Remove · New duplicates by modified time | Earliest modification time |

For example, if three photos have identical contents, **Remove · Old duplicates by creation time** keeps the most recently created photo and counts the other two as duplicates. If timestamps tie, the first filename alphabetically wins.

**Why do two identical-looking photos stay in the folder?** Explorer Utils checks the bytes in each file. Different file sizes rule out a match immediately. Two JPEGs can look alike and still differ because of compression or embedded metadata. For files of the same size, Explorer Utils computes SHA-256 hashes locally and compares matching files byte for byte. The scan excludes empty files, hard links and offline files.

**Finding duplicates** shows the current filename above the progress bar and the running counts below it. **Cancel**, **Esc** or closing the window stops the scan without changing files.

![Duplicate scan in progress with 206 of 700 files checked and 12 duplicates found](docs/store/03-duplicate-scan.png)

At 100%, the counts stay in the same window. With zero duplicates, choose **Close**. When there are matches, **Cancel** has focus in both light and dark modes. The window shows how much data will move to the Recycle Bin and which copy stays. If a file was renamed or moved during the scan, check the list of skipped paths before deciding whether to continue.

![Duplicate review in dark and light modes showing 45.0 MB to recycle and the rule to keep the oldest copy by modified time](docs/store/04-review-duplicates.png)

Choose **Cancel** to leave the files alone or **Delete** to send the extra copies to the Windows Recycle Bin. Explorer Utils verifies each pair again and protects the retained file from changes while Windows recycles its duplicate. If a file has changed or Windows signals permanent deletion, the operation stops. You can [undo](#undo) copies already recycled.

### Organize a folder

**Move files to current folder** brings files from all subfolders into the selected or open folder. Files already at the top level stay in place. Moves use the same numbering for duplicate names, such as `Photo (1).jpg` or `Photo (2).jpg`.

**Remove empty subdirectories** checks the deepest folders first. It preserves the starting folder and any folder that still contains something, including hidden files. You can run this after a move to remove the empty folder structure.

### Progress

**Dismiss** lets a batch finish in the background without reopening the window or showing a separate alert. You can start another command while a batch runs or while you review duplicates. Changes to the same files can cause a command to skip them or report a conflict.

Successful renames, moves, cleanup and undo close automatically. After you choose **Delete**, the final Recycle Bin count stays visible until you close the window. If something goes wrong, the same window stays open so you can scroll through the errors and copy the details.

![Explorer Utils confirms that all 30 duplicates went to the Recycle Bin and can be restored](docs/store/05-recycle-bin.png)

## Undo

- **Explorer Utils → Undo last operation** reverses the most recently completed batch across all folders, including duplicate removal and empty-folder cleanup. Undo skips batches still running or already being restored. After a move followed by cleanup, use it twice to restore the folders first and then move the files back.
- **Ctrl+Z in File Explorer** reverses a rename, move or duplicate removal if it is the latest action on Windows’ undo stack.
- **Recycle Bin → Restore** brings back individual copies. If Windows has removed a copy from the bin, Explorer Utils reports the missing item and drops that entry so you can undo earlier batches.

Explorer Utils keeps its own [local history](PRIVACY.md#undo-history) of up to ten completed, nonempty batches. Each running batch records its changes separately. It records paths, file sizes, and modification times. It stores no copies of file contents. If an operation stops midway, the changes that were recorded are still available to undo.

Before restoring anything, Explorer Utils reads the whole batch. If an entry is incomplete or contains a relative path, Undo stops and identifies the affected record. To reach an older batch, wait for the app to close and move the affected record out of the history folder. Keep it for reference.

Undo works in reverse order and recreates missing folders with inherited permissions. It skips files whose size or modification time changed and refuses to overwrite occupied paths. Resolve the conflict and run **Undo last operation** again to retry skipped entries. If Explorer already restored a file, Explorer Utils recognizes it when the path and metadata match.

## Uninstall a source build

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

This removes the menu registration and preserves the installed files and undo history.

## Development

Open [windows-explorer-utils.sln](windows-explorer-utils.sln) in Rider or Visual Studio. The [C++ shell extension](ShellExtension/ExplorerCommand.cpp) implements [IExplorerCommand](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/integrate-packaged-app-with-file-explorer) and passes selected paths to the C# Windows Forms app. Explorer supports [one level of subcommands](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-iexplorercommand-enumsubcommands), so dividers group the commands in a single flyout.

The app queues rename, move and recycling batches through [IFileOperation](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags). The shell extension assigns each command a stable ID so inserting or moving menu items preserves existing command identities. The package runs as the current user, declares only `runFullTrust` and uses [default MSIX virtualization](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization).

To build without installing, run `Build.ps1`. To register an existing build, run `Install.ps1 -SkipBuild`. For a custom compiler location, set `VCToolsInstallDir` or put the MSVC version directory containing `bin\Hostx64\x64\cl.exe` in `bin\VCToolsInstallDir.txt`.

### Checks

Run these checks from the repository root in PowerShell. If clang-format is missing from your path, look under `VC\Tools\Llvm\x64\bin` in your Visual Studio installation. The Prettier command uses Node.js and npm.

```powershell
clang-format --dry-run --Werror ShellExtension/ExplorerCommand.cpp
npx.cmd --yes prettier@3.10.1 --check .
dotnet restore windows-explorer-utils.sln -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet format windows-explorer-utils.sln --verify-no-changes --no-restore
dotnet build windows-explorer-utils.sln -c Release --no-restore -warnaserror
dotnet run --project .\tests\windows-explorer-utils.Tests.csproj -c Release --no-build
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

The console tests run real shell operations in disposable folders with isolated history and Explorer undo recording disabled. They cover the six timestamp formats, extension normalization, four duplicate rules, confirmation, cancellation, collisions, selection scope, moves, cleanup and undo retries. They also check that changed files and permanent deletion are rejected. Run the console project directly to execute these checks. `Build.ps1` compiles the native extension and publishes the development package to `bin\Package` without registering it.

On a local drive with recycling enabled, use the optional integration check to recycle two disposable files, verify that an occupied path blocks a restore, and retry the undo.

```powershell
dotnet run --project .\tests\windows-explorer-utils.Tests.csproj -c Release -- --recycle-bin
```

## Microsoft Store build

The [Store packaging tool](Packaging/Program.cs) bundles the .NET 10 Windows Desktop runtime for Windows 11 x64. It uses the same Explorer commands and artwork as the source install. The tool builds separately so the local app and tests still work with the .NET 9 SDK. Building the package leaves the local Explorer registration unchanged.

With the .NET 10 SDK and Windows SDK packaging tools installed, run the tests against the Store target and build a preview without a Store reservation. The commands use the same SDK lookup as `Build-Store.ps1`.

```powershell
$sdk = if (Test-Path .\bin\Toolchain\dotnet\dotnet.exe) { '.\bin\Toolchain\dotnet\dotnet.exe' } else { 'dotnet' }
& $sdk format .\Packaging\Store.csproj --verify-no-changes
& $sdk run --project .\tests\windows-explorer-utils.Tests.csproj -c Release -p:StoreBuild=true
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Store.ps1 -Preview
```

For a release, follow the [submission guide](docs/store/SUBMISSION.md) to configure the reserved identity and build a verified `.msixupload`. The guide includes the [listing copy and images](docs/store/LISTING.md), along with certification steps.

## Credits and license

Explorer Utils adapts [windows-file-utils](https://github.com/ricardosaracino/windows-file-utils) for the Windows 11 context menu. The original PowerShell utility keeps its own installation and undo history. The EditorConfig, Prettier, and clang-format settings come from [snap-copy-windows](https://github.com/ricardosaracino/snap-copy-windows).

Copyright © 2026 Ricardo Saracino. Licensed under the [MIT License](LICENSE).
