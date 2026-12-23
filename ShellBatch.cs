using System.Runtime.InteropServices;
using static ExplorerUtils.ShellInterop;

namespace ExplorerUtils;

internal static class ShellBatch {

    // Queue the entire batch on the same STA and call PerformOperations once for Explorer's undo stack.
    public static void Execute(FileAction action, List<Change> changes, bool shellUndo, Action<Change> starting,
        Action<Change> success, Action<string, Exception> failed) {

        var operation = new IFileOperation();
        var pending = new List<ItemProgress>();
        IShellItem? target = null;

        try {

            // Do not let the shell implicitly move or rename a web page's companion folder.
            var flags = NoUi | NoConnectedElements;
            flags |= action switch {
                // With PreserveFileExtensions the shell silently keeps the old extension.
                FileAction.NormalizeExtensions => RenameOnCollision,
                // The app reviews duplicates. PreDeleteItem refuses permanent deletion.
                _ when changes.Any(change => change.Duplicate is not null) => RecycleOnDelete | NoRecursion,
                _ => RenameOnCollision | PreserveFileExtensions
            };
            operation.SetOperationFlags(shellUndo ? flags | AllowUndo | AddUndoRecord : flags);

            foreach (var change in changes) {
                var sink = new ItemProgress(change, starting, success, failed);

                try {

                    var source = Item(change.OriginalPath);

                    try {

                        if (change.Duplicate is not null) {
                            operation.DeleteItem(source, sink);
                        } else if (change.IsRename) {
                            operation.RenameItem(source, Path.GetFileName(change.NewPath!), sink);
                        } else {
                            // Move always flattens to a single directory.
                            target ??= Item(Path.GetDirectoryName(change.NewPath!)!);
                            operation.MoveItem(source, target, Path.GetFileName(change.NewPath!), sink);
                        }

                        pending.Add(sink);

                    } finally {

                        Marshal.ReleaseComObject(source);
                    }

                } catch (Exception ex) {

                    failed(change.OriginalPath, ex);
                }
            }

            if (pending.Count == 0) {
                return;
            }

            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);

            if (aborted || pending.Any(item => !item.Finished)) {
                throw new IOException("Windows did not finish all file operations.");
            }

        } finally {

            // An aborted shell operation may omit PostDeleteItem.
            foreach (var sink in pending) {
                sink.Dispose();
            }

            if (target is not null) {
                Marshal.ReleaseComObject(target);
            }

            Marshal.ReleaseComObject(operation);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class ItemProgress(
        Change change,
        Action<Change> starting,
        Action<Change> success,
        Action<string, Exception> failed) : IFileOperationProgressSink, IDisposable {

        private FileStream? retained;

        public bool Finished { get; private set; }

        public void Dispose() {

            retained?.Dispose();
            retained = null;
        }

        private void Before() {

            starting(change);

            FilePlan.CheckParents(change.OriginalPath);

            if (!change.Matches(change.OriginalPath) ||
                (File.GetAttributes(change.OriginalPath) & FilePlan.Excluded) != 0 ||
                change.Exists(change.NewPath!)) {
                throw new IOException($"The file or destination changed during the operation. {change.OriginalPath}");
            }
        }

        private void After(int result, nint created) {

            if (result < 0 || created == 0) {
                failed(change.OriginalPath,
                    Marshal.GetExceptionForHR(result) ?? new IOException("Windows skipped this file."));
                Finished = true;

                return;
            }

            // The shell may have assigned a different name if another program created a file concurrently.
            var item = (IShellItem)Marshal.GetObjectForIUnknown(created);

            try {

                const uint fileSystemPath = 0x80058000; // SIGDN_FILESYSPATH
                item.GetDisplayName(fileSystemPath, out var path);
                success(change with { NewPath = path, Recycled = change.Duplicate is not null });
                Finished = true;

            } finally {

                Marshal.ReleaseComObject(item);
            }
        }

        public void PreRenameItem(uint flags, nint item, nint name) => Before();
        public void PreMoveItem(uint flags, nint item, nint folder, nint name) => Before();

        public void PostRenameItem(uint flags, nint item, nint name, int result, nint created) =>
            After(result, created);

        public void PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created) =>
            After(result, created);

        public void PreCopyItem(uint flags, nint item, nint folder, nint name) {
        }

        public void PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created) {
        }

        public void PreDeleteItem(uint flags, nint item) {

            var checking = change.OriginalPath;

            try {

                // Reject the shell's permanent-delete path, even if the drive has no Recycle Bin.
                if ((flags & DeleteRecycleIfPossible) == 0 || change.Duplicate is not { } duplicate) {
                    throw new IOException("Windows cannot send this file to the Recycle Bin.");
                }

                starting(change);

                // Hold the verified keeper open against writes and deletion until Windows finishes.
                checking = duplicate.Keep.Path;
                retained = DuplicateFile.OpenRead(duplicate.Keep.Path);
                checking = change.OriginalPath;
                using var stream = DuplicateFile.OpenRead(change.OriginalPath);
                duplicate.Verify(retained, stream);

            } catch (Exception ex) {

                Dispose();
                failed(checking, ex);

                throw; // A failed HRESULT cancels the pending shell operation.
            }
        }

        public void PostDeleteItem(uint flags, nint item, int result, nint created) {

            Dispose();
            After(result, created);
        }

        public void PreNewItem(uint flags, nint folder, nint name) {
        }

        public void PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result,
            nint created) {
        }

        public void StartOperations() {
        }

        public void FinishOperations(int result) {
        }

        public void UpdateProgress(uint total, uint completed) {
        }

        public void ResetTimer() {
        }

        public void PauseTimer() {
        }

        public void ResumeTimer() {
        }
    }
}
