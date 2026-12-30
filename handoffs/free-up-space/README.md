# Free up space and recursive duplicate removal

Select one or more folders in Explorer and scan their subfolders together. **Free up space** lets the user review matching files before recycling them. The four existing duplicate commands keep one verified copy across the entire selection.

![Free up space with two selected folders, four matches and three checked files totalling 5.8 GB](free-up-space.png)

**Implementation status** The [review patch](recursive-dedup.patch) targets the existing duplicate commands, menu, tests and documentation at [a6af830](https://github.com/ricardosaracino/windows-explorer-utils/tree/a6af83080c77623d41e19af5c16b0d85eec582b4). It has not been applied to the application. The [Free up space window](#3-build-free-up-space-in-one-window) is a design specification for a new command.

## 1. Correct selection handling

The original menu hides four duplicate commands and their dividers when two folders are selected. In `ShellExtension/ExplorerCommand.cpp`, `GetState` requires exactly one item for every folder command. In `DuplicateFinder.cs`, `Scan` separately rejects more than one path and enumerates only direct files. Fixing either check alone leaves the feature broken.

| Explorer selection               | All four duplicate commands   | Free up space                  | Move / remove empty subdirectories |
| -------------------------------- | ----------------------------- | ------------------------------ | ---------------------------------- |
| One regular folder               | Recursive                     | Recursive                      | Existing behavior                  |
| Two or more regular folders      | One combined recursive scan   | One combined recursive preview | Hidden                             |
| Background of an open folder     | Recursive from current folder | Recursive from current folder  | Existing behavior                  |
| Files, ZIPs, or mixed selections | Hidden                        | Hidden                         | Hidden                             |

Use the patch’s `Scope::Folders` for the duplicate commands, their dividers and the future Free up space command. Keep `Scope::SingleFolder` for Move and Clean. Preserve rename, extension normalization and Undo. Keep command IDs stable. A ZIP can look like a folder to Explorer. Require filesystem folders for **every** item and reject a stream in **any** item.

Keep `addSelection` and the existing argument transport. They already pass all selected paths and resolve an empty selection from the current Explorer tab. Never launch one process per folder or proceed with a truncated selection.

## 2. Compare all selected trees together

1. Validate every explicit root before making a plan. Reject a missing, unsupported or protected root. Normalize absolute paths, handle trailing separators and deduplicate using the project’s path comparer.
2. Walk all selected trees with a shared set of visited directories. If a parent and child are selected, visit the child once. Check for cancellation during traversal, hashing and comparison. Skip hidden, system, offline and reparse entries, including junctions and symlinks. Preserve AppData, installation and history exclusions. Report inaccessible child paths at review.
3. Combine files from every root before grouping by length. Keep the existing exclusions for empty files and hard links. Reject repeated physical identities using volume and file ID. Keep the local SHA-256 comparison and final byte check. Equal names or sizes alone never qualify.
4. Retain **one copy per identical group across the entire selection**. Apply the chosen rule below. Resolve equal timestamps by filename and then full path, in ascending order, regardless of selection order.
5. Show one review with the selected rule, combined counts, skipped-path errors and size of extra copies. Cancel, Esc and closing during review leave files untouched. Recheck every pair and protect the retained file until recycling finishes. Reject permanent deletion. Record only successful changes in one undo batch, preserving every original path.

| Existing command                         | Keep                     |
| ---------------------------------------- | ------------------------ |
| Remove · Old duplicates by creation time | Newest creation time     |
| Remove · New duplicates by creation time | Oldest creation time     |
| Remove · Old duplicates by modified time | Newest modification time |
| Remove · New duplicates by modified time | Oldest modification time |

**Example** If `A\Photos\lake.jpg` and `B\Archive\2022\copy.jpg` are the only two byte-identical files, selecting A and B must produce one group, one retained file and one candidate for recycling. The same rule applies across sibling subfolders of a single selected folder.

## 3. Build Free up space in one window

Follow the [window mockup](free-up-space.png). Add **Free up space** below **Normalize file extensions**, before the final separator. Assign an unused stable ID (20 at the recorded revision). Add `FileAction.FreeUpSpace` and route it from `Program.cs` to a dedicated WinForms dialog. Keep the existing duplicate commands and their review workflow independent.

Use the app’s native Segoe UI fonts, system light/dark mode, DPI scaling, spacing, focus outlines and button styling. Keep the filters above a permanently visible preview. Show “Downloads and all subfolders” for one folder or “2 selected folders and their subfolders” for two. Substitute the actual folder name or selection count. No separate file window, visibility toggle, folder exclusion field or duplicate footer summary.

### Filters

- **File type** opens a multi-select checklist of discovered extensions with counts. Include an All file types checkbox, a partial state and an extensionless option when applicable. Keep the list open while ticking items. Start with all types. Re-enabling a type must preserve individual exclusions.
- **File size** uses optional inclusive minimum and maximum bounds, with units. Allow an open end. Flag invalid or reversed bounds inline.
- **Date created** and **Date modified** are independent dropdowns. Offer Any date, 30 days, 3 months, 6 months, 1 year, 2 years and Custom range. Use “Older than 1 year” and “Not modified in 6 months” wording. Show start and end pickers inline only for Custom range. Use `YYYY-MM-DD` throughout (in .NET, `yyyy-MM-dd`). Use calendar offsets and inclusive local dates for custom bounds.
- Apply active filters together to files. Update the preview in place. A background scan supplies metadata once. Filtering and sorting use the cached scan results. Keep one row per unique file across all overlapping roots. Keep the UI responsive and prevent deletion while the scan or filters are incomplete.

### Preview and selection

Show **X of Y files selected · {size} to recycle** right-aligned on the **Preview** heading row. Replace the old matches count. Leave only **Delete** and **Cancel** in the footer.

> **3 of 4 files selected · 5.8 GB to recycle**

- **X** counts checked matching files. **Y** counts all unique files matching the current filters. Exclude directory rows from both numbers. Collapsing a branch never changes either count. Calculate size from the checked files’ raw bytes before formatting.
- Extract and reuse the size formatter in `ProgressDialog.FormatSize`. With no matches show “0 of 0 files selected · 0 bytes to recycle”. Disable Delete whenever X is zero.
- Show a tree with **Name**, **Size**, **Date created** and **Date modified**. Use bold folder rows with their own timestamps and the recursive size of matching files, including unchecked matches. Use full paths to distinguish same-named roots in tooltips. Preserve paths and file identity across reordering.
- Each folder checkbox toggles its subtree. Maintain exclusions independently of the current filter. Use a minus for a partially checked folder. Unchecking a file protects it even after sorting, collapsing or changing filters. Only checked files that still match are eligible for deletion. Changing filters must never recycle hidden matches. Unchecking a folder must also keep its newly revealed descendants unchecked until the user opts back in.
- Every column toggles ascending and descending. Start with largest first. The mockup shows the result after selecting Name ascending. Sort sibling folders and their child files at each level. Preserve tree structure, expanded state and selections. Show the active direction and use stable path tie-breaks.

**Reference check** Installers contains Tools.iso (1.2 GB). Videos contains Family.mov (1.6 GB), Lake trip.mp4 (2.4 GB) and Screen capture.mp4 (2.2 GB). With Family.mov unchecked, Videos still shows 6.2 GB. The summary shows 3 of 4 and 5.8 GB. Uncheck Videos to get 1 of 4 and 1.2 GB. Check both folders to get 4 of 4 and 7.4 GB.

### Safe integration

Extract reusable directory traversal from `DuplicateFinder` for both workflows. Keep hashing and keeper selection specific to deduplication. Share the existing batch, progress, history and restore infrastructure. A checked folder represents files only. Never submit a folder for recursive deletion.

**Important implementation detail** `ShellBatch.Execute`, `ItemProgress.PreDeleteItem` and `After` currently infer recycling from `Change.Duplicate`. `Change.Description` treats a null destination without a duplicate pair as empty-folder cleanup. Add an explicit operation type for reviewed file recycling. Preserve duplicate-pair verification and require separate file identity, attributes, size and timestamp revalidation for Free up space. Reject any permanent-delete fallback. Capture the actual bin destination for Undo. Keep Cancel focused for the destructive action.

## 4. Apply and verify

Review the patch against the current checkout before using it. From the repository root, preserve local changes and check that the patch still applies. If the implementation has moved on, port the relevant changes manually.

```powershell
git status --short
git apply --check handoffs/free-up-space/recursive-dedup.patch
if ($LASTEXITCODE -ne 0) { throw "Review patch conflicts before applying." }
git apply handoffs/free-up-space/recursive-dedup.patch
if ($LASTEXITCODE -ne 0) { throw "Could not apply the duplicate changes." }
git diff --check
```

**Patch validation** Verified the source files against their GitHub blob IDs, checked patch application and reversal, ran the Markdown formatter and checked whitespace. Compiled the extracted menu selection logic against simulated shell selections and ran 340 assertions for each of the original and revised policies. This covers the command table and menu logic only.

**Pending on Windows** Follow the [repository instructions](../../AGENTS.md) for formatting and builds. Use the .NET 9 developer configuration, Windows Desktop runtime, MSVC and Windows SDK. Run the optional recycling check on a disposable local test volume with recycling available.

```powershell
clang-format --dry-run --Werror ShellExtension/ExplorerCommand.cpp
dotnet format windows-explorer-utils.sln --verify-no-changes
dotnet build windows-explorer-utils.sln -c Debug -warnaserror
dotnet build windows-explorer-utils.sln -c Release -warnaserror
dotnet run --project ./tests/windows-explorer-utils.Tests.csproj -c Release --no-build
dotnet run --project ./tests/windows-explorer-utils.Tests.csproj -c Release --no-build -- --recycle-bin
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

- Check that selecting two folders exposes the same four duplicate commands as selecting one folder in Windows 11. Exercise each row of the selection table. Check stable command order, separators and the background of an open folder.
- Verify all four keeper rules across nested paths, repeated roots, both orders of a parent/child pair and equal timestamps with identical names. Test cancellation, protected folders, unavailable paths, links and a changed retained file.
- Verify one Undo restores multiple recycled files to their respective subfolders without overwriting occupied paths. Verify partial failures stay retryable.
- After implementing Free up space, test filter changes, date boundaries, same-named folders, sorting and the reference totals at different DPI settings in light and dark modes. Check the summary never overlaps Preview.
- Keep the two changelogs current. Leave versioning, packaging for release and publishing separate. Refresh the existing scan and review screenshots before the next Store build because their folder guidance has changed.

### Suggested commit for the duplicate patch

```text
Enable recursive duplicate removal across selected folders

- Show all four duplicate commands for folder-only selections
- Compare nested files together and ignore overlapping paths
- Verify cross-folder retention, cancellation and grouped undo
- Update scan guidance, documentation and release notes
```
