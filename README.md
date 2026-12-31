# Explorer Utils

Right-click files, folders, or empty space in Windows 11 File Explorer and choose **Explorer Utils**. Rename files by date, normalize extensions, find exact duplicates, or review large files before recycling them.

**[Get Explorer Utils from the Microsoft Store](https://apps.microsoft.com/detail/9nf62kgmrwg2)** · [Commands](#choose-what-to-change) · [Free up space](#free-up-space) · [Duplicates](#remove-duplicates) · [Undo](#undo) · [Install from source](#install-from-source) · [Development](#development) · [Store build](#microsoft-store-build)

[Privacy policy](PRIVACY.md) · [MIT license](LICENSE) · [Agent guide](AGENTS.md) · [Changelog](CHANGES.md)

![Explorer Utils folder commands beside the Free up space preview with 3 of 4 matching files selected for recycling](docs/store/01-folder-commands.png)

## Choose what to change

**Duplicate removal and Free up space wait for you to choose Delete.** [Renaming](#rename-formats), [normalizing extensions](#normalize-file-extensions), [moving files, removing empty folders](#organize-a-folder) and [Undo](#undo) start immediately. Try them on a folder of sample files first.

| Where you right-click               | Date renames and extension normalization    | Duplicates and Free up space     | Move and cleanup |
| ----------------------------------- | ------------------------------------------- | -------------------------------- | ---------------- |
| Files or a mix of files and folders | Selected files and folder trees             | Hidden                           | Hidden           |
| One folder                          | Files in that folder and its subfolders     | Include subfolders               | Available        |
| Multiple folders                    | Files throughout each selected folder tree  | One scan across all folder trees | Hidden           |
| Empty space inside a folder         | Files in the open folder and its subfolders | Include subfolders               | Available        |

Renaming leaves folder names unchanged. ZIP archives count as files, even when Explorer can open them like folders. Explorer Utils skips hidden and system items, symbolic links, junctions, other reparse points, and its own installation and undo history folders. If a selection exceeds the Windows command-line limit, select fewer items at a time.

Choose files and folders outside `%LOCALAPPDATA%` and `%APPDATA%`. Windows can redirect new items there to private app storage. A direct selection in AppData, the installation folder or the Undo history folder stops the entire command. Folder scans skip those locations.

### Rename formats

All six commands use `yyMMddHHmmssfff` for the local **creation time** or **last modified time**. The 15-digit timestamp starts with a two-digit year and ends with three millisecond digits, including leading zeros. A time ending in `.007` produces `007`, and `.1239` produces `123`. Renaming preserves the file’s extension and timestamps.

For example, take `Pictures\Summer Vacation.jpg` with a timestamp of December 10, 2026 at 05:13:00.123.

| Format                    | Example result                 |
| ------------------------- | ------------------------------ |
| First word + timestamp    | `Summer 261210051300123.jpg`   |
| Parent folder + timestamp | `Pictures 261210051300123.jpg` |
| Timestamp                 | `261210051300123.jpg`          |

The first word ends at the first space. The parent folder is the file’s immediate containing folder. If the prefix is empty, as with a parent folder at the root of a drive, the name starts with the timestamp. If a name is taken, Explorer Utils adds a number before the extension, such as `Summer 261210051300123 (1).jpg`.

![File commands and a batch rename changing Beach 0206.jpg to Beach 261215174549123.jpg](docs/store/02-batch-rename.png)

### Normalize file extensions

Choose **Normalize file extensions** to lowercase the final extension on selected files or throughout a folder tree. For example, `Notes.PDF` becomes `Notes.pdf`, and `Backup.TAR.GZ` becomes `Backup.TAR.gz`. Files without an extension and names like `.ENV` stay as they are.

To keep JPEG photos together in Explorer, the command uses `.jpg` for `.jpg`, `.jpeg`, `.jpe`, `.jfif`, `.jif`, `.jfi`, and `.jiff` in any mix of uppercase and lowercase. It uses the filename alone and leaves the file contents and timestamps unchanged. If `Photo.jpg` already exists, `Photo.JPEG` becomes `Photo (1).jpg`. **Undo last operation** restores the original names, including capitalization.

### Remove duplicates

Select one or more folders, or right-click empty space in an open folder. Explorer Utils searches **all selected folders and their subfolders together**. A copy in one folder can match a file in another, even if the names or extensions differ. Selecting both a folder and its subfolder counts each file once. You review one combined result and can undo the whole batch.

| Command                                  | Copy kept in each group    |
| ---------------------------------------- | -------------------------- |
| Remove · Old duplicates by creation time | Latest creation time       |
| Remove · New duplicates by creation time | Earliest creation time     |
| Remove · Old duplicates by modified time | Latest modification time   |
| Remove · New duplicates by modified time | Earliest modification time |

For example, if three photos have identical contents, **Remove · Old duplicates by creation time** keeps the most recently created photo and counts the other two as duplicates. If timestamps tie, the first filename alphabetically wins. If names also match, the first full path alphabetically wins regardless of selection order.

File contents must match exactly. Two photos can look alike but have different compression or metadata. Explorer Utils rules out unique sizes without opening those files. It compares same-size pairs directly. For three or more files of the same size, it calculates SHA-256 hashes locally, then compares matching files byte for byte. Empty, offline and hard-linked files are ineligible for recycling.

**Finding duplicates** first counts folders and files. Once the total is known, the progress bar shows the percentage checked. The line below shows the number of files checked, the number of duplicates found and their combined size. Choose **Cancel**, press **Esc** or close the window to leave the files alone.

![Duplicate scan with 206 of 700 files checked and 12 duplicates totaling 18.0 MB](docs/store/03-duplicate-scan.png)

At 100%, review which copy will stay and any errors. If a file moved during the scan, its path appears in the same window. With no matches, choose **Close**. When there are matches, **Cancel** has focus by default.

![Duplicate review in dark and light modes showing 45.0 MB to recycle and the rule to keep the oldest copy by modified time](docs/store/04-review-duplicates.png)

Choose **Cancel** to leave the files alone or **Delete** to send the extra copies to the Windows Recycle Bin. Explorer Utils verifies each pair again and protects the retained file from changes while Windows recycles its duplicate. If a file has changed or Windows signals permanent deletion, the operation stops. You can [undo](#undo) copies already recycled.

### Free up space

Choose **Explorer Utils → Free up space** on one or more folders or the background of an open folder. The progress bar and counts appear above the file list. The scan includes subfolders and skips empty, offline and hard-linked files. **All matching files start checked, including files with no duplicate.**

- **File type** lists each extension and its file count. Clear **All file types** to pick just a few types. Files without an extension appear under **No extension**.
- **File size** accepts a minimum, a maximum or both. Enter a size such as `500 MB` or `1.5 GB`. Both limits are inclusive. A number without a unit means bytes.
- **Date created** and **Date modified** work independently. Choose an age or a **Custom range**. Custom dates include both endpoints in local time.

The filters work together on one scan. Files start in order of size, largest first. Click a column heading to sort within each folder. A folder’s size includes all matches inside it. The total above the list counts only checked files. In the [example above](#explorer-utils), leaving `Family.mov` unchecked brings the selection down to 5.8 GB.

| Action                                             | Result                                                                                                                                            |
| -------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------- |
| Click the checkbox beside **Name**                 | Clear all matching files, including collapsed branches. Click the empty box to select all matches. Files hidden by filters keep their selections. |
| Click a row’s checkbox or press **Space**          | Toggle the file or folder. A minus means some files are checked. Clearing a folder also excludes files that later filters reveal.                 |
| Click a folder arrow or use **Left** and **Right** | Collapse or expand the folder without changing the selection.                                                                                     |
| Double-click a file or folder name                 | Open the file in its default app or the folder in File Explorer.                                                                                  |

**Delete** rechecks the selected files and sends only checked matches to the Recycle Bin. Folders stay in place. The preview removes successful items and keeps failed items available for review. Keep filtering and delete another batch without rescanning. Reopen **Free up space** to see newly added files. Use [Undo](#undo) once per batch, starting with the most recent.

### Organize a folder

**Move files to current folder** brings files from all subfolders into the selected or open folder. Files already at the top level stay in place. Moves use the same numbering for duplicate names, such as `Photo (1).jpg` or `Photo (2).jpg`.

**Remove empty subdirectories** checks the deepest folders first. It preserves the starting folder and any folder that still contains something, including hidden files. You can run this after a move to remove the empty folder structure.

### Progress

**Dismiss** lets a batch finish in the background without reopening the window or showing a separate alert. You can start another command while a batch runs or while you review duplicates. Changes to the same files can cause a command to skip them or report a conflict.

Successful renames, moves, cleanup and Undo close automatically. Duplicate removal shows the number and size of the copies Windows recycled. Free up space returns to the remaining files. You can scroll through errors and copy their details in the same window.

![Recycling complete with all 30 duplicates totaling 45.0 MB sent to the Recycle Bin](docs/store/05-recycle-bin.png)

## Undo

- **Explorer Utils → Undo last operation** reverses the most recently completed batch across all folders, including Free up space, duplicate removal and empty-folder cleanup. Undo skips batches still running or already being restored. After a move followed by cleanup, use it twice to restore the folders first and then move the files back.
- **Ctrl+Z in File Explorer** reverses a rename, move or recycling batch if it is the latest action on Windows’ undo stack.
- **Recycle Bin → Restore** brings back individual copies. If Windows has removed a copy from the bin, Explorer Utils reports the missing item and drops that entry so you can undo earlier batches.

Explorer Utils keeps its own [local history](PRIVACY.md#undo-history) of up to ten completed, nonempty batches. Each running batch records its changes separately. It records paths, file sizes, and modification times. It stores no copies of file contents. If an operation stops midway, the changes that were recorded are still available to undo.

Before restoring anything, Explorer Utils reads the whole batch. If an entry is incomplete or contains a relative path, Undo stops and identifies the affected record. To reach an older batch, wait for the app to close and move the affected record out of the history folder. Keep it for reference.

Undo works in reverse order and recreates missing folders with inherited permissions. It skips files whose size or modification time changed and refuses to overwrite occupied paths. Resolve the conflict and run **Undo last operation** again to retry skipped entries. If Explorer already restored a file, Explorer Utils recognizes it when the path and metadata match.

## Install from source

Use **Windows 11 x64** with Developer Mode enabled for local package registration. Install the .NET 9 SDK with the Windows Desktop runtime, the Visual Studio 2022 MSVC x64 build tools, and a Windows 10 or 11 SDK.

From the repository root, run this command in Windows PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

Open a new File Explorer window, right-click a file or folder, and choose **Explorer Utils**. The menu also appears when you right-click empty space inside a folder.

The installer builds into `bin\Package`, copies the app to `%LOCALAPPDATA%\Programs\ExplorerUtils`, and registers it for the current user. Run it again to update. Wait for any active operation to finish before updating or uninstalling.

The installer verifies the required files before replacing the development registration. Keep the Store and development installations separate because they register the same Explorer command.

### Uninstall a source build

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

This removes the menu registration and preserves the installed files and undo history.

## Development

Open [windows-explorer-utils.sln](windows-explorer-utils.sln) in Rider or Visual Studio. The [C++ shell extension](ShellExtension/ExplorerCommand.cpp) implements [IExplorerCommand](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/integrate-packaged-app-with-file-explorer) and passes selected paths to the C# Windows Forms app. Explorer supports [one level of subcommands](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-iexplorercommand-enumsubcommands), so dividers group the commands in a single flyout.

The app queues rename, move and recycling batches through [IFileOperation](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags). The shell extension assigns each command a stable ID so inserting or moving menu items preserves existing command identities. The package runs as the current user, declares only `runFullTrust` and uses [default MSIX virtualization](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization).

To build without installing, run `Build.ps1`. To register an existing build, run `Install.ps1 -SkipBuild`. For a custom compiler location, set `VCToolsInstallDir` or put the MSVC version directory containing `bin\Hostx64\x64\cl.exe` in `bin\VCToolsInstallDir.txt`.

### Checks

Run these commands from the repository root in Windows PowerShell. See [AGENTS.md](AGENTS.md) for formatting, Rider inspections and the full verification checklist.

```powershell
dotnet build .\windows-explorer-utils.sln -c Debug -warnaserror
dotnet build .\windows-explorer-utils.sln -c Release -warnaserror
dotnet run --project .\tests\windows-explorer-utils.Tests.csproj -c Release --no-build
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

The [console runner](tests/Program.cs) gives every check a disposable folder and its own Undo history. It exercises real Windows Shell commands with Explorer undo recording disabled. The default checks cover file commands, scan rules, preview selection, cancellation, concurrent operations and Undo recovery.

On a drive with recycling enabled, run the integration checks to send disposable files to the Windows Recycle Bin, restore them and retry conflicts.

```powershell
dotnet run --project .\tests\windows-explorer-utils.Tests.csproj -c Release --no-build -- --recycle-bin
```

## Microsoft Store build

The [Store packaging tool](Packaging/Program.cs) bundles the .NET 10 Windows Desktop runtime for Windows 11 x64. It uses the same Explorer commands and artwork as the source install. The tool builds separately so the local app and tests still work with the .NET 9 SDK. Building the package leaves the local Explorer registration unchanged.

With the .NET 10 SDK and Windows SDK packaging tools installed, test the Store target and create a preview without a reservation. The preview uses a test identity and writes to `bin\Store\Preview`.

```powershell
$sdk = if (Test-Path .\bin\Toolchain\dotnet\dotnet.exe) { '.\bin\Toolchain\dotnet\dotnet.exe' } else { 'dotnet' }
& $sdk format .\Packaging\Store.csproj --verify-no-changes
& $sdk run --project .\tests\windows-explorer-utils.Tests.csproj -c Release -p:StoreBuild=true
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Store.ps1 -Preview
```

The [listing copy and images](docs/store/LISTING.md) in `docs\store` are the originals. The packaging tool copies and verifies them in the build’s `Listing` folder. Edit the originals to keep the README and future builds in sync.

For a release, follow the [submission guide](docs/store/SUBMISSION.md) to configure the reserved identity, build a verified `.msixupload` in `bin\Store\Submission`, and review the [Store change notes](CHANGES_STORE.md).

<a id="credits-and-license"></a>

## License

[MIT License](LICENSE) · Copyright © 2026 Ricardo Saracino

Explorer Utils adapts `windows-file-utils` for the Windows 11 context menu. The original PowerShell utility keeps its own installation and undo history. The EditorConfig, Prettier, and clang-format settings come from [snap-copy-windows](https://github.com/ricardosaracino/snap-copy-windows).
