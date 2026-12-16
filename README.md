# Explorer Utils

Rename files by date, move files out of nested folders, and remove empty subdirectories from the main Windows 11 context menu. Explorer Utils runs on demand and shows progress in a native Windows dialog.

[Install from source](#install-from-source) · [Rename formats](#rename-formats) · [Undo](#undo) · [MIT license](LICENSE)

| Right-click a file                                       | Right-click a folder and open Explorer Utils                                                            |
| -------------------------------------------------------- | ------------------------------------------------------------------------------------------------------- |
| ![Explorer Utils above Show more options](docs/menu.png) | ![Folder commands grouped by creation time, modified time, folder actions, and undo](docs/commands.png) |

## Install from source

Use **Windows 11 x64** with Developer Mode enabled for local package registration. Install the .NET 9 SDK with the Windows Desktop runtime, the Visual Studio 2022 MSVC x64 build tools, and a Windows 10 or 11 SDK.

From the repository root, run this command in Windows PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

Open a new File Explorer window, right-click a file or folder, and choose **Explorer Utils**. The menu also appears when you right-click empty space inside a folder.

The installer builds into `bin\Package`, copies the app to `%LOCALAPPDATA%\Programs\ExplorerUtils`, and registers it for the current user. Run it again to update. Wait for any active operation to finish before updating or uninstalling.

## Choose what to change

**Commands start immediately.** Try them on a folder of sample files first.

| Where you right-click       | What a rename affects                       | Move and cleanup |
| --------------------------- | ------------------------------------------- | ---------------- |
| One or more files           | Only the selected files                     | Hidden           |
| One folder                  | Files in that folder and its subfolders     | Available        |
| Multiple folders            | Files throughout each selected folder tree  | Hidden           |
| Empty space inside a folder | Files in the open folder and its subfolders | Available        |

Renaming leaves folder names unchanged. Explorer Utils skips hidden and system items, symbolic links, junctions, and other reparse points. If a selection exceeds the Windows command-line limit, select fewer items at a time.

### Rename formats

The first four rename commands use **creation time**. The next four use **last modified time**. Both groups use local time and preserve file extensions.

For example, take `Pictures\Summer Vacation.jpg` with a timestamp of December 10, 2026 at 05:13:00.1234.

| Format                    | Example result              |
| ------------------------- | --------------------------- |
| First word + timestamp    | `Summer 261210051300.jpg`   |
| Parent folder + timestamp | `Pictures 261210051300.jpg` |
| Full timestamp            | `202612100513001234.jpg`    |
| Date + random             | `20261210-a8b2c91f.jpg`     |

The first word ends at the first space. The parent folder is the file’s immediate containing folder. Random suffixes use eight hexadecimal characters from a new GUID.

### Organize a folder

**Move files to current folder** brings files from all subfolders into the selected or open folder. Files already at the top level stay in place. If a name is taken, moves and renames add a number before the extension, such as `Photo (1).jpg` or `Photo (2).jpg`.

**Remove empty subdirectories** checks the deepest folders first. It preserves the starting folder and any folder that still contains something, including hidden files. You can run this after a move to remove the empty folder structure.

### Progress

![Progress dialog showing the original and new filenames, a progress bar, and a Dismiss button](docs/progress.png)

The dialog shows the current action, percentage, and item count. **Dismiss**, **Esc**, and the close button hide the window while the operation continues. It closes automatically when the work finishes and it has been visible for at least two seconds. Errors appear separately, even if you dismissed the window. Only one batch runs at a time per user session.

## Undo

- **Ctrl+Z in File Explorer** reverses a rename or move if it is the latest action on Windows’ undo stack. Check for **Undo Rename** or **Undo Move** in the folder background menu.
- **Explorer Utils → Undo last operation** reverses the most recent Explorer Utils batch across all folders. This also works for empty-folder cleanup. After a move followed by cleanup, use this command twice to restore the folders first and then move the files back.

Explorer Utils keeps its own history of up to ten nonempty batches in `%LOCALAPPDATA%\ExplorerUtils\History`. It records paths, file sizes, and modification times. It stores no copies of file contents.

Undo works in reverse order and recreates missing folders with inherited permissions. It skips files whose size or modification time changed and refuses to overwrite occupied paths. Resolve the conflict and run **Undo last operation** again to retry skipped entries. If Explorer already restored a file, Explorer Utils recognizes it when the path and metadata match.

## Uninstall

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

This removes the menu registration and preserves the installed files and undo history.

## Development

Open [ExplorerUtils.sln](ExplorerUtils.sln) in Rider or Visual Studio. The [C++ shell extension](ShellExtension/ExplorerCommand.cpp) implements [IExplorerCommand](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/integrate-packaged-app-with-file-explorer) and passes selected paths to the C# Windows Forms app. Explorer supports [one level of subcommands](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-iexplorercommand-enumsubcommands), so dividers group the commands in a single flyout.

The app queues each rename or move batch through [IFileOperation](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags). The package runs as the current user with file-system write virtualization disabled so the app and Explorer see the same AppData paths.

To build without installing, run `Build.ps1`. To register an existing build, run `Install.ps1 -SkipBuild`. For a custom compiler location, set `VCToolsInstallDir` or put the MSVC version directory containing `bin\Hostx64\x64\cl.exe` in `bin\VCToolsInstallDir.txt`.

### Checks

Linting requires clang-format and either Prettier or Node.js with npm. The lint script also runs `dotnet format` and builds the solution with warnings treated as errors.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Lint.ps1
dotnet run --project .\tests\ExplorerUtils.Tests.csproj -c Release
```

The tests run real shell operations in disposable folders with isolated history and Explorer undo recording disabled. They cover all eight rename commands, collisions, selection scope, traversal, moves, cleanup, and undo retries.

## Credits and license

Explorer Utils adapts [windows-file-utils](https://github.com/ricardosaracino/windows-file-utils) for the Windows 11 context menu. The original PowerShell utility keeps its own installation and undo history. The EditorConfig, Prettier, and clang-format settings come from [snapcopy-explorer](https://github.com/ricardosaracino/snapcopy-explorer).

Copyright © 2026 Ricardo Saracino. Licensed under the [MIT License](LICENSE).
