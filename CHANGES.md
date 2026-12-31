# Changelog

## Unreleased

### Technical Changes

- Clarify Git permissions, track [handoff status](handoffs/README.md) and add [continuous integration](.github/workflows/ci.yml) for Windows builds and offline console tests.
- Align README navigation and privacy formatting. Add [agent instructions](AGENTS.md#start-here) for Explorer commands, file operations and cleanup checks.

## [1.2.1.0] - Draft

### Added

- Use **Free up space** to preview files across selected folders and subfolders. Filter by extension, size, creation date and modification date, then sort the tree and check individual files or whole branches.
- See how much space the checked files occupy before sending them to the Recycle Bin. Exclusions survive filtering, sorting and collapsing folders. Undo restores the files to their original locations.
- Use the checkbox beside **Name** in **Free up space** to clear or select all matching files across folders. It includes collapsed branches and preserves the selection of files hidden by filters.
- Double-click a folder in the **Free up space** preview to open it in File Explorer or a file to open it with its default Windows app. The preview checks the item again, preserves the selection and shows any errors in the same window.

### Improved

- Search all selected folders and their subfolders together for exact duplicates. Count each file once when selected folder trees overlap.
- Show live folder and file counts in **Finding duplicates** and **Free up space**, then show the percentage of files checked once the total is known. Show the size of verified duplicates beside the count and track the size actually sent to the Recycle Bin.
- Rule out unique sizes without opening those files. Compare same-size pairs directly and use SHA-256 to narrow larger groups before byte comparison. Recheck each pair before recycling.
- Update the selection and parent totals in **Free up space** without rebuilding or sorting the tree for every checkbox. Resolve names and local dates as needed for display and sorting.
- Skip file enumeration during empty-folder cleanup and skip files already at the destination when moving nested files.
- Place the **Free up space** progress bar beside the file counts above the list during scanning and recycling. Remove the subtitle and the **Preview** label.
- Use larger rounded checkboxes, white text on highlighted rows and a blue check on white for highlighted selections in **Free up space**.

### Fixed

- Show all four duplicate commands when several folders are selected. Review cross-folder matches once and undo the batch together.
- Break ties between matching timestamps and filenames by full path. Ignore repeated paths to the same file and reject mixed folder and archive selections for duplicate removal.
- Keep **Free up space** interactive after each Delete. Remove only files successfully recycled from the original scan, update file type counts and preserve filters, sorting, collapsed folders and unchecked items. Each batch has its own Undo entry.
- Reject direct selections inside the installation and Undo history folders, including mixed selections. Keep similarly named folders available.
- Check that the local package contains all required files before replacing a development registration.

### Removed

- Retire the completed Free up space handoff, its prototype screenshot and the duplicate removal patch.

### Technical Changes

- Share directory traversal and file identity checks between both scans. Recheck each reviewed file’s identity, attributes, size and timestamps before recycling and reject permanent deletion.
- Share progress, cancellation, error display and cleanup between operation windows. Reuse path validation, installation checks and Undo record naming.
- Cache the Explorer executable path for each loaded extension and reset the command enumerator safely if allocation fails.
- Isolate console checks by file tree and history. Cover direct pair comparison, nested checkbox updates, protected paths and damaged Undo records.
- Refresh the README, privacy policy, Store listing and all five screenshots. Verify the exported listing files against their sources during packaging.

## [1.1.0.0] - Draft

### Added

- Access Explorer Utils from the Windows 11 context menu for files, folders, and empty space inside a folder.
- Rename selected files or entire folder trees by creation or modification time. Use the timestamp alone or prefix it with the first word of the filename or the parent folder name. These six commands preserve file extensions and timestamps.
- Choose **Normalize file extensions** on selected files or a folder tree to lowercase the final extension. The command maps `.jpg`, `.jpeg`, `.jpe`, `.jfif`, `.jif`, `.jfi`, and `.jiff` to `.jpg` regardless of case. It preserves file contents and timestamps, numbers conflicting names, and lets you undo the whole batch with the original spelling and capitalization.
- Find exact duplicates in a single folder, even when filenames or extensions differ. Keep the oldest or newest copy by creation or modification time. If times match, the first filename alphabetically wins.
- Review the duplicate count, total size, and which copy to keep in the scan window before sending extra copies to the Recycle Bin. Cancel the scan or decline removal to leave files unchanged.
- Move files from nested folders into the current folder and remove empty subdirectories separately. Renames and moves add numbered suffixes to avoid overwriting files.
- Dismiss the progress window while a rename, move, cleanup, recycling operation, or undo continues in the background. Dismissed commands finish without opening another window.
- Undo the last ten completed batches across folders, starting with the most recently finished. This includes empty-folder cleanup and duplicate removal. File Explorer also supports **Ctrl+Z** for the latest rename, move, or recycling operation.

### Improved

- Run commands independently, even while another batch is running or waiting for a duplicate removal decision. Closing one progress window leaves other commands alone.
- Review and copy all file errors in a scrollable list in the operation window. Startup instructions, selection errors, and duplicate reviews stay in the app. Shell operations and Recycle Bin restores run without separate prompts.
- Extend the dividers between command groups across the full text area of the Windows 11 menu.
- Keep completed changes available to undo after an interrupted batch. Retry skipped entries after resolving conflicts, and continue to earlier batches if a recycled copy is no longer available.
- Check the entire undo record before restoring files. If a record is incomplete or contains a relative path, Undo identifies it and stops before making changes.

### Fixed

- Identify the correct missing path when a file is renamed during a duplicate scan or before recycling. Show scan errors before the user decides whether to recycle the verified matches.
- Keep separate undo records for active batches and skip records already being restored. A pending review or a slow batch no longer blocks another command or its undo.
- Treat ZIP archives as files so Explorer hides folder-only commands for them.
- Show the Start menu entry in Microsoft Store and preview packages. Launching without arguments shows how to find the Explorer commands and exits successfully.

### Removed

- Remove the two commands that appended a random suffix to the creation or modification date.

### Security

- Skip hidden and system items, symbolic links, junctions, and other reparse points. Protect the installation and undo history folders from file operations.
- Compare duplicate candidates locally by size, SHA-256 hash, and finally byte for byte. Skip empty files, hard links, and offline files. Recheck each pair before recycling and stop if a file changes or Windows signals permanent deletion.

### Breaking Changes

- Choose files and folders outside the current user's Local and Roaming AppData folders. Explorer Utils excludes these locations from file operations and undo because Windows can redirect new items to private storage.
- All six rename commands now use `yyMMddHHmmssfff`, with a two-digit year and three digits for milliseconds. Update scripts that parse filenames from earlier source builds to expect 15 timestamp digits.

### Technical Changes

- Assign stable IDs to Explorer commands so reordering the menu preserves command identities.
- Add per-user installation and removal scripts for Windows 11 x64. To update a source installation, wait for active operations to finish and rerun `Install.ps1`.
- Rename the solution and projects to `windows-explorer-utils`. Keep local builds on .NET 9 and bundle the .NET 10 Windows Desktop runtime in Store packages.
- Automate MSIX preview and submission builds, package validation, symbol generation, and checksums. Enable Control Flow Guard for the native Store extension.
- Remove the denied `unvirtualizedResources` capability and restore default MSIX file virtualization. Verify that the packaged manifest requests only `runFullTrust`. Windows normally removes private undo records when the Store app is uninstalled.
- Add a privacy policy, Store submission guide, and listing artwork. Refresh the screenshots to show the duplicate review in both themes and the final recycling results. Release builds validate and copy five screenshots, the app tile, and the hero image.
- Add console tests for timestamp formats, extension normalization, case-only renames, filename collisions, folder traversal, duplicate detection, cancellation, concurrent operations, mid-scan renames, error reporting, and undo recovery. An optional integration check recycles and restores disposable files.
