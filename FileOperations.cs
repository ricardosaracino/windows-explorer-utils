namespace ExplorerUtils;

internal sealed record OperationProgress(string Description, int Completed, int Total);

internal sealed class FileOperations(string historyFolder, Action<OperationProgress> report, bool shellUndo = true) {

    private readonly HashSet<string> refresh = new(FilePlan.Paths);
    private readonly List<string> errors = [];
    private int completed;
    private int total;
    private string description = "Preparing files…";

    public IReadOnlyList<string> Run(FileAction action, string[] paths) {

        var history = new UndoHistory(historyFolder);

        try {

            if (action == FileAction.Undo) {
                if (!history.UndoBatch(Restore)) {
                    description = "There are no operations to undo.";
                }
            } else {
                var changes = new FilePlan(action, historyFolder, Error).Build(paths);
                total = changes.Count;

                if (total == 0) {
                    description = "No changes needed.";
                } else {
                    history.RecordBatch(record => {

                        if (action == FileAction.Clean) {
                            Clean(changes, record);
                        } else {
                            ShellBatch.Execute(changes, shellUndo, Start, change => {

                                record(change);
                                Changed(change);
                                completed++;
                            }, Error);
                        }
                    });
                }
            }

        } catch (Exception ex) {

            errors.Add(ex.Message);

        } finally {

            report(new(description, completed, total));

            foreach (string folder in refresh) {
                if (Directory.Exists(folder)) {
                    ShellInterop.Refresh(folder);
                }
            }
        }

        return errors;
    }

    private void Error(string path, Exception ex) {

        errors.Add($"{path}{Environment.NewLine}{ex.Message}");
    }

    private void Start(Change change) {

        description = change.Description;
        report(new(description, completed, total));
    }

    private void Changed(Change change) {

        refresh.Add(Path.GetDirectoryName(change.OriginalPath)!);

        if (change.NewPath is not null) {
            refresh.Add(Path.GetDirectoryName(change.NewPath)!);
        }
    }

    private void Clean(List<Change> folders, Action<Change> record) {

        int removed = 0;

        foreach (var change in folders) {
            string folder = change.OriginalPath;

            try {

                description = $"Check folder “{Path.GetFileName(folder)}”";
                report(new(description, completed, total));

                if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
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
        string original = change.OriginalPath;
        string name = Path.GetFileName(original);
        string folder = Path.GetFileName(Path.GetDirectoryName(original))!;

        description = change.NewPath is null ? $"Restore folder “{name}”" :
            $"Restore file “{Path.GetFileName(change.NewPath)}” to “{Path.Combine(folder, name)}”";
        report(new(description, index, total));

        try {

            FilePlan.CheckParents(original);

            if (change.NewPath is null) {
                Directory.CreateDirectory(original);
            } else {
                FilePlan.CheckParents(change.NewPath);

                // Explorer Ctrl+Z may have already reverted this entry.
                if (!Path.Exists(change.NewPath) && change.Matches(original)) {
                    return true;
                }

                if (!change.Matches(change.NewPath)) {
                    throw new IOException("The file has changed or is missing.");
                }

                if (Path.Exists(original)) {
                    throw new IOException($"The original path is occupied. {original}");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                File.Move(change.NewPath, original, overwrite: false);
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
