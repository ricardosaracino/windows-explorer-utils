# Explorer Utils privacy policy

Effective December 17, 2026

Explorer Utils runs on your Windows PC. It requires no account and has no advertising, analytics, or built-in crash reporting. It does not send your files, filenames, or usage data to Snap Copy.

## Files you select

When you choose a command in File Explorer, the app uses the selected paths, folder entries, file attributes, sizes, and timestamps to plan and perform the operation. A folder operation can include its subfolders. The progress window and error messages may show filenames and paths.

Explorer Utils uses Windows to carry out file operations. If you work in a shared or cloud-synced folder, Windows and your storage provider may transfer the files or sync changes according to your settings. Windows and the Microsoft Store also have their own diagnostics and privacy settings.

## Undo history

Explorer Utils keeps a local record of up to ten recent batches of changes in `%LOCALAPPDATA%\ExplorerUtils\History`. These records include original and new paths, file sizes, and modification times. They contain no copies of your file contents. Successful undo operations remove the restored entries.

History can remain after uninstalling. To clear it, wait for all operations to finish, open the history folder in File Explorer, and delete its `Batch-*.jsonl` files. This removes the app’s ability to undo those changes. Windows maintains its own separate undo history.

## Contact

For privacy questions, contact Ricardo Saracino through the [Explorer Utils issue tracker](https://github.com/ricardosaracino/windows-explorer-utils/issues). Issues are public. Leave out personal details, file paths, and undo logs.
