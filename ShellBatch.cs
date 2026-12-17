using System.Runtime.InteropServices;
using static ExplorerUtils.ShellInterop;

namespace ExplorerUtils;

internal static class ShellBatch {

    // Queue the entire batch on the same STA and call PerformOperations once for Explorer's undo stack.
    public static void Execute(List<Change> changes, bool shellUndo, Action<Change> starting,
        Action<Change> success, Action<string, Exception> failed) {

        var operation = (IFileOperation)new FileOperation();
        var pending = new List<ItemProgress>();
        IShellItem? target = null;

        try {

            uint flags = Silent | NoErrorUI | RenameOnCollision | PreserveFileExtensions;
            operation.SetOperationFlags(shellUndo ? flags | AllowUndo | AddUndoRecord : flags);

            foreach (var change in changes) {
                var sink = new ItemProgress(change, starting, success, failed);

                try {

                    var source = Item(change.OriginalPath);

                    try {

                        string name = Path.GetFileName(change.NewPath!);

                        if (change.IsRename) {
                            operation.RenameItem(source, name, sink);
                        } else {
                            // Move always flattens to a single directory.
                            target ??= Item(Path.GetDirectoryName(change.NewPath!)!);
                            operation.MoveItem(source, target, name, sink);
                        }

                        pending.Add(sink);

                    } finally {

                        Marshal.ReleaseComObject(source);
                    }

                } catch (Exception ex) {

                    failed(change.OriginalPath, ex);
                }
            }

            if (pending.Count != 0) {
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out bool aborted);

                if (aborted || pending.Any(item => !item.Finished)) {
                    throw new IOException("Windows did not finish all file operations.");
                }
            }

        } finally {

            if (target is not null) {
                Marshal.ReleaseComObject(target);
            }

            Marshal.ReleaseComObject(operation);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class ItemProgress(Change change, Action<Change> starting, Action<Change> success,
        Action<string, Exception> failed) : IFileOperationProgressSink {

        public bool Finished { get; private set; }

        private void Before() {

            starting(change);

            if (!change.Matches(change.OriginalPath) || Path.Exists(change.NewPath)) {
                throw new IOException($"The file or destination changed during the operation. {change.OriginalPath}");
            }
        }

        private void After(int result, nint created) {

            Finished = true;

            if (result < 0 || created == 0) {
                failed(change.OriginalPath, Marshal.GetExceptionForHR(result) ?? new IOException("Windows skipped this file."));

                return;
            }

            // The shell may have assigned a different name if another program created a file concurrently.
            var item = (IShellItem)Marshal.GetObjectForIUnknown(created);

            try {

                const uint FileSystemPath = 0x80058000;
                item.GetDisplayName(FileSystemPath, out string path);
                success(change with { NewPath = path });

            } finally {

                Marshal.ReleaseComObject(item);
            }
        }

        public void PreRenameItem(uint flags, nint item, nint name) => Before();
        public void PreMoveItem(uint flags, nint item, nint folder, nint name) => Before();
        public void PostRenameItem(uint flags, nint item, nint name, int result, nint created) => After(result, created);
        public void PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created) => After(result, created);

        public void PreCopyItem(uint flags, nint item, nint folder, nint name) { }
        public void PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created) { }
        public void PreDeleteItem(uint flags, nint item) { }
        public void PostDeleteItem(uint flags, nint item, int result, nint created) { }
        public void PreNewItem(uint flags, nint folder, nint name) { }
        public void PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created) { }
        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void UpdateProgress(uint total, uint completed) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}
