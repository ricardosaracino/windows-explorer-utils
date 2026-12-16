using System.Globalization;

namespace ExplorerUtils;

internal enum FileAction {
    CreatedFirst, CreatedParent, CreatedFull, CreatedRand,
    ModifiedFirst, ModifiedParent, ModifiedFull, ModifiedRand,
    Move, Clean, Undo
}

// A null destination records a removed empty directory.
internal sealed record Change(string OriginalPath, string? NewPath, long Length = 0, long Modified = 0) {
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsRename => FilePlan.Paths.Equals(Path.GetDirectoryName(OriginalPath), Path.GetDirectoryName(NewPath));

    [System.Text.Json.Serialization.JsonIgnore]
    public string Description {
        get {
            string name = Path.GetFileName(OriginalPath);
            if (NewPath is null) {
                return $"Remove empty folder “{name}”";
            }
            string newName = Path.GetFileName(NewPath);
            if (IsRename) {
                return $"Rename file “{name}” to “{newName}”";
            }
            string folder = Path.GetDirectoryName(NewPath)!;
            string label = Path.GetFileName(folder);
            string move = $"Move file “{name}” to “{(label.Length == 0 ? folder : label)}”";

            return name == newName ? move : $"{move} as “{newName}”";
        }
    }

    public bool Matches(string path) {
        var file = new FileInfo(path);

        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            file.Length == Length && file.LastWriteTimeUtc.Ticks == Modified;
    }
}

internal sealed class FilePlan(FileAction action, string historyFolder, Action<string, Exception> error) {
    internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    private readonly HashSet<string> visited = new(Paths);
    private readonly HashSet<string> reserved = new(Paths);
    private readonly Dictionary<string, int> suffixes = new(Paths);
    private readonly List<Change> changes = [];
    private string? moveTarget;

    public List<Change> Build(string[] paths) {
        if (paths.Length == 0 || ((action is FileAction.Move or FileAction.Clean) && paths.Length != 1)) {
            throw new ArgumentException("Choose one folder for this command.");
        }
        foreach (string path in paths) {
            try {
                var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                var attributes = File.GetAttributes(fullPath);
                if ((attributes & Excluded) != 0) {
                    continue;
                }
                CheckParents(fullPath);
                if (attributes.HasFlag(FileAttributes.Directory)) {
                    moveTarget = action == FileAction.Move ? fullPath : null;
                    Visit(new DirectoryInfo(fullPath), true);
                } else if (action is FileAction.Move or FileAction.Clean) {
                    throw new ArgumentException("This command requires a folder.");
                } else {
                    AddFile(new FileInfo(fullPath));
                }
            } catch (Exception ex) {
                error(path, ex);
            }
        }

        return changes;
    }

    internal static void CheckParents(string path) {
        for (var parent = Directory.GetParent(path); parent is not null; parent = parent.Parent) {
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) {
                throw new IOException($"A parent folder is a link. {parent.FullName}");
            }
        }
    }

    private void Visit(DirectoryInfo directory, bool root) {
        if (!visited.Add(directory.FullName) || Paths.Equals(directory.FullName, historyFolder) ||
            Paths.Equals(directory.FullName, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))) {
            return;
        }

        var entries = directory.GetFileSystemInfos();
        Array.Sort(entries, (left, right) => Paths.Compare(left.Name, right.Name));
        foreach (var entry in entries) {
            try {
                if ((entry.Attributes & Excluded) != 0) {
                    continue;
                }
                if (entry is DirectoryInfo child) {
                    Visit(child, false);
                } else if (action != FileAction.Clean && !(root && action == FileAction.Move)) {
                    AddFile((FileInfo)entry);
                }
            } catch (Exception ex) {
                error(entry.FullName, ex);
            }
        }

        if (!root && action == FileAction.Clean) {
            changes.Add(new Change(directory.FullName, null));
        }
    }

    private void AddFile(FileInfo file) {
        if (!visited.Add(file.FullName)) {
            return;
        }
        string folder = moveTarget ?? file.DirectoryName!;
        string stem = action == FileAction.Move ? Path.GetFileNameWithoutExtension(file.Name) : RenameStem(file);
        string extension = file.Extension;
        string desired = Path.Combine(folder, stem + extension);
        string destination = desired;
        int suffix = suffixes.GetValueOrDefault(desired);

        // The whole batch is queued before the shell runs. Account for both existing and planned names.
        // Recheck the numeric suffix of an already formatted input so a new file cannot displace it.
        if (suffix > 0 && file.Name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) &&
            Paths.Equals(folder, file.DirectoryName)) {
            suffix = 0;
        }
        while (reserved.Contains(destination) || Path.Exists(destination)) {
            if (Paths.Equals(file.FullName, destination)) {
                return;
            }
            destination = Path.Combine(folder, $"{stem} ({++suffix}){extension}");
        }
        suffixes[desired] = suffix;
        reserved.Add(destination);
        changes.Add(new Change(file.FullName, destination, file.Length, file.LastWriteTimeUtc.Ticks));
    }

    private string RenameStem(FileInfo file) {
        DateTime date = action is FileAction.CreatedFirst or FileAction.CreatedParent or
            FileAction.CreatedFull or FileAction.CreatedRand ? file.CreationTime : file.LastWriteTime;
        string timestamp = date.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);

        return action switch {
            FileAction.CreatedFirst or FileAction.ModifiedFirst =>
                Path.GetFileNameWithoutExtension(file.Name).Split(' ', 2)[0] + " " + timestamp,
            FileAction.CreatedParent or FileAction.ModifiedParent =>
                Path.GetFileName(file.DirectoryName) + " " + timestamp,
            FileAction.CreatedFull or FileAction.ModifiedFull =>
                date.ToString("yyyyMMddHHmmssffff", CultureInfo.InvariantCulture),
            FileAction.CreatedRand or FileAction.ModifiedRand =>
                date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8],
            _ => throw new ArgumentException("Unknown rename format.")
        };
    }
}
