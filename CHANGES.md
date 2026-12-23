# Changelog

## Unreleased

### Fixed

- Let the next Explorer command start while a completed progress window, zero-duplicate result, or Recycle Bin summary is still open. If a batch is active or awaiting a duplicate removal decision, the next command waits and can be cancelled before it starts.

## [1.0.2.0] - Draft

### Added

- Access Explorer Utils from the Windows 11 context menu for files, folders, and empty space inside a folder.
- Rename selected files or entire folder trees by creation or modification time. Use the timestamp alone or prefix it with the first word of the filename or the parent folder name. These six commands preserve file extensions and timestamps.
- Choose **Normalize file extensions** on selected files or a folder tree to lowercase the final extension. The command maps `.jpg`, `.jpeg`, `.jpe`, `.jfif`, `.jif`, `.jfi`, and `.jiff` to `.jpg` regardless of case. It preserves file contents and timestamps, numbers conflicting names, and lets you undo the whole batch with the original spelling and capitalization.
- Find exact duplicates in a single folder, even when filenames or extensions differ. Keep the oldest or newest copy by creation or modification time. If times match, the first filename alphabetically wins.
- Review the duplicate count before sending extra copies to the Recycle Bin. Hover over **Delete** to see the total size and the rule for keeping a copy. Cancel the scan or decline removal to leave files unchanged.
- Move files from nested folders into the current folder and remove empty subdirectories separately. Renames and moves add numbered suffixes to avoid overwriting files.
- Dismiss the progress window while a rename, move, cleanup, or undo continues. Duplicate scans show live counts and keep the results in the same window for review.
- Undo up to ten batches across folders, including empty-folder cleanup and duplicate removal. File Explorer also supports **Ctrl+Z** for the latest rename, move, or recycling operation.

### Improved

- Extend the dividers between command groups across the full text area of the Windows 11 menu.
- Keep completed changes available to undo after an interrupted batch. Retry skipped entries after resolving conflicts, and continue to earlier batches if a recycled copy is no longer available.
- Check the entire undo record before restoring files. If a record is incomplete or contains a relative path, Undo identifies it and stops before making changes.

### Fixed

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
- Add a privacy policy, Store submission guide, and listing artwork. Release builds validate and copy five screenshots, the app tile, and the hero image.
- Add console tests for timestamp formats, extension normalization, case-only renames, filename collisions, folder traversal, duplicate detection, cancellation, and undo recovery. An optional integration check recycles and restores disposable files.
