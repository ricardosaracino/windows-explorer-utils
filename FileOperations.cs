namespace ExplorerUtils;

internal sealed record OperationProgress(string Description, int Completed, int Total) {
    public int DuplicatesFound { get; init; }
}

internal sealed class FileOperations(string historyFolder, Action<OperationProgress> report, bool shellUndo = true) {

    public Func<DuplicateSummary, bool>? ConfirmDuplicates { get; init; }
    public CancellationToken ScanCancellation { get; init; }

    private readonly HashSet<string> refresh = new(FilePlan.Paths);
    private readonly List<string> errors = [];
    private int completed;
    private int total;
    private string description = "Preparing files…";

    public IReadOnlyList<string> Run(FileAction action, string[] paths) {

        var history = new UndoHistory(historyFolder);
        var rule = DuplicateRule.For(action);

        try {

            // Check the full selection before starting a batch, including mixed selections.
            foreach (var path in paths) {
                FilePlan.CheckUserPath(path);
            }

            if (action == FileAction.Undo) {
                if (!history.UndoBatch(Restore)) {
                    description = "There are no operations to undo.";
                }
            } else if (rule is not null) {
                var finder = new DuplicateFinder(historyFolder, report, Error, ScanCancellation);
                var scan = finder.Scan(rule, paths);
                ScanCancellation.ThrowIfCancellationRequested();
                // Review scan failures before deciding whether to recycle the verified matches.
                var confirmed = ConfirmDuplicates?.Invoke(scan.Summary with { Errors = [.. errors] }) == true;

                if (confirmed && scan.Changes.Count > 0 && !ScanCancellation.IsCancellationRequested) {
                    ApplyBatch(action, scan.Changes, history);
                } else {
                    description = scan.Changes.Count == 0 ? "No duplicate files found." : "No files were changed.";
                }
            } else {
                var changes = new FilePlan(action, historyFolder, Error).Build(paths);
                ApplyBatch(action, changes, history);
            }

        } catch (OperationCanceledException) when (ScanCancellation.IsCancellationRequested) {

            description = "Scan cancelled. No files were changed.";

        } catch (Exception ex) when (rule is not null && total == 0 && paths.Length == 1 &&
                                     ex is FileNotFoundException or DirectoryNotFoundException) {

            Error(paths[0], ex);

        } catch (Exception ex) {

            errors.Add(ex.Message);

        } finally {

            if (total > 0 && rule is not null) {
                description = total == 1 && completed == 1
                    ? "Sent 1 duplicate file to the Recycle Bin."
                    : $"Sent {completed:N0} of {total:N0} duplicates to the Recycle Bin.";
            }

            report(new OperationProgress(description, completed, total));

            foreach (var folder in refresh.Where(Directory.Exists)) {
                ShellInterop.Refresh(folder);
            }
        }

        return errors;
    }

    private void ApplyBatch(FileAction action, List<Change> changes, UndoHistory history) {

        total = changes.Count;

        if (total == 0) {
            description = "No changes needed.";

            return;
        }

        history.RecordBatch(record => {

            if (action == FileAction.Clean) {
                Clean(changes, record);

                return;
            }

            ShellBatch.Execute(action, changes, shellUndo, Start, change => {

                record(change);
                Changed(change);
                completed++;
            }, Error);
        });
    }

    private void Error(string path, Exception ex) {

        // The Shell may return a COM error for the same missing file or directory.
        var reason = ex is FileNotFoundException or DirectoryNotFoundException ||
                     (uint)ex.HResult is 0x80070002 or 0x80070003
            ? "Item not found. It may have been renamed, moved or deleted."
            : ex.Message;
        errors.Add($"{path}{Environment.NewLine}{reason}");
    }

    private void Start(Change change) {

        description = change.Description;
        report(new OperationProgress(description, completed, total));
    }

    private void Changed(Change change) {

        refresh.Add(Path.GetDirectoryName(change.OriginalPath)!);

        if (change.NewPath is not null) {
            refresh.Add(Path.GetDirectoryName(change.NewPath)!);
        }
    }

    private void Clean(List<Change> folders, Action<Change> record) {

        var removed = 0;

        foreach (var change in folders) {
            var folder = change.OriginalPath;

            try {

                description = $"Check folder “{Path.GetFileName(folder)}”";
                report(new OperationProgress(description, completed, total));

                FilePlan.CheckParents(folder);

                if ((File.GetAttributes(folder) & FilePlan.Excluded) != 0 ||
                    Directory.EnumerateFileSystemEntries(folder).Any()) {
                    continue;
                }

                Start(change);

                // The OS must reject a folder that gains children between enumeration and removal.
                Directory.Delete(folder, recursive: false);

            } catch (Exception ex) {

                Error(folder, ex);

                continue;

            } finally {

                completed++;
            }

            // A history write failure must stop cleanup before more folders are removed.
            record(change);
            Changed(change);
            removed++;
        }

        description = removed switch {
            0 => "No empty folders found.",
            1 => "Removed 1 empty folder.",
            _ => $"Removed {removed:N0} empty folders."
        };
    }

    private bool Restore(Change change, int index, int count) {

        total = count;
        var original = change.OriginalPath;
        var name = Path.GetFileName(original);
        var folder = Path.GetFileName(Path.GetDirectoryName(original))!;

        description = change.Recycled ? $"Restore “{name}” from the Recycle Bin" :
            change.NewPath is null ? $"Restore folder “{name}”" :
            $"Restore file “{Path.GetFileName(change.NewPath)}” to “{Path.Combine(folder, name)}”";
        report(new OperationProgress(description, index, total));

        try {

            FilePlan.CheckUserPath(original);
            FilePlan.CheckParents(original);

            if (change.NewPath is null) {
                Directory.CreateDirectory(original);
            } else {
                FilePlan.CheckUserPath(change.NewPath);
                FilePlan.CheckParents(change.NewPath);

                // Explorer Ctrl+Z may have already reverted this entry.
                if (!change.Exists(change.NewPath) && change.Matches(original)) {
                    return true;
                }

                if (!change.Matches(change.NewPath)) {
                    // Only a confirmed missing bin entry can be dropped. Other failures stay retryable.
                    try {
                        if (change.Recycled) {
                            File.GetAttributes(change.NewPath);
                        }
                    } catch (FileNotFoundException) {
                        Error(original, new IOException("This copy is no longer in the Recycle Bin."));

                        return true;
                    }

                    throw new IOException("The file has changed or is missing.");
                }

                if (change.Exists(original)) {
                    throw new IOException($"The original path is occupied. {original}");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(original)!);

                if (change.Recycled) {
                    ShellInterop.RestoreRecycled(change);
                } else {
                    File.Move(change.NewPath, original, overwrite: false);
                }
            }

            Changed(change);

            return true;

        } catch (Exception ex) {

            Error(change.NewPath ?? original, ex);

            return false;

        } finally {

            completed++;
        }
    }
}
