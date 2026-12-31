# Explorer Utils privacy policy

Effective December 18, 2026

Explorer Utils runs on your Windows PC. It requires no account and has no advertising, analytics, or built-in crash reporting. The app does not send your files, filenames, or usage data to the developer.

## Files you select

When you choose a command in File Explorer, the app uses the selected paths, folder entries, file attributes, sizes, and timestamps to plan and perform the operation. A folder operation can include its subfolders. The progress window and error messages may show filenames and paths.

Duplicate scans compare files across the selected folders and their subfolders, or across the open folder and its subfolders. Explorer Utils uses file sizes to identify possible matches. It compares pairs directly. For larger groups of the same size, it computes SHA-256 hashes locally and compares the contents of files with matching hashes. These hashes stay in memory during the scan. If you choose **Delete**, the app compares the files again before asking Windows to send the extra copies to the Recycle Bin. Windows manages how long they remain there.

**Free up space** reads file and folder information locally to build the preview. The app keeps the scan results and your selections in memory while the window is open. If you double-click a folder, it opens in File Explorer. If you double-click a file, Explorer Utils asks Windows to open it in the default app for that file type. Explorer Utils checks each file’s identity, attributes, size and timestamps again before opening or recycling it.

Explorer Utils uses Windows to carry out file operations. If you work in a shared or cloud-synced folder, Windows and your storage provider may transfer the files or sync changes according to your settings. Windows and the Microsoft Store also have their own diagnostics and privacy settings.

## Undo history

Explorer Utils keeps the ten most recent completed, nonempty batches of changes on your PC. Each active operation records its changes separately. These records include original and new paths (including Recycle Bin paths), file sizes, and modification times. They contain no copies of your file contents or hashes. Undo removes restored entries and keeps entries you can retry, such as a file with an occupied destination. If a record is unreadable, it stays on your PC.

The app writes to `%LOCALAPPDATA%\ExplorerUtils\History`. Windows can redirect new records to the app's private storage under `%LOCALAPPDATA%\Packages\<package family name>\LocalCache\Local\ExplorerUtils\History`. Windows normally removes private app data when you uninstall the Store app. Existing records outside the package and data preserved by the source uninstall script can remain.

To clear history, wait for all operations to finish, open the relevant history folder in File Explorer, and delete its `Batch-*.jsonl` files. This removes the app’s ability to undo those changes. Windows maintains its own separate undo history.

## Contact

For privacy questions, contact Ricardo Saracino through the [Explorer Utils issue tracker](https://github.com/ricardosaracino/windows-explorer-utils/issues). Issues are public. Leave out personal details, file paths, and undo logs.
