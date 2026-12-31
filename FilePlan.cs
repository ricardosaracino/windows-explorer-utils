using System.Globalization;
using System.Text.Json.Serialization;

namespace ExplorerUtils;

internal enum FileAction {
    CreatedFirst,
    CreatedParent,
    CreatedFull,
    ModifiedFirst,
    ModifiedParent,
    ModifiedFull,
    Move,
    Clean,
    Undo,
    RemoveOldCreated,
    RemoveNewCreated,
    RemoveOldModified,
    RemoveNewModified,
    NormalizeExtensions,
    FreeUpSpace
}

internal enum RecycleKind {
    None,
    Duplicate,
    ReviewedFile
}

// A recycled file gets its destination from Windows after the shell operation.
// A null destination in the saved history records a removed empty directory.
internal sealed record Change(
    string OriginalPath,
    [property: JsonRequired] string? NewPath,
    long Length = 0,
    long Modified = 0) {

    [JsonIgnore] public RecycleKind Recycle { get; private init; }
    [JsonIgnore] public DuplicatePair? Duplicate { get; private init; }
    [JsonIgnore] public ScannedFile? ReviewedFile { get; private init; }

    public static Change ForDuplicate(DuplicatePair pair) =>
        new(pair.Copy.Path, null, pair.Copy.Length, pair.Copy.Modified) {
            Recycle = RecycleKind.Duplicate,
            Duplicate = pair
        };

    public static Change ForReview(ScannedFile file) =>
        new(file.Path, null, file.Length, file.Modified) {
            Recycle = RecycleKind.ReviewedFile,
            ReviewedFile = file
        };

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Recycled { get; init; }

    [JsonIgnore]
    public bool IsRename =>
        FilePlan.PathComparer.Equals(Path.GetDirectoryName(OriginalPath), Path.GetDirectoryName(NewPath));

    private bool IsCaseOnlyRename => OriginalPath != NewPath && FilePlan.PathComparer.Equals(OriginalPath, NewPath);

    [JsonIgnore]
    public string Description {
        get {

            var name = Path.GetFileName(OriginalPath);

            if (Recycle != RecycleKind.None) {
                return $"Send “{name}” to the Recycle Bin";
            }

            if (NewPath is null) {
                return $"Remove empty folder “{name}”";
            }

            var newName = Path.GetFileName(NewPath);

            if (IsRename) {
                return $"Rename file “{name}” to “{newName}”";
            }

            var folder = Path.GetDirectoryName(NewPath)!;
            var label = Path.GetFileName(folder);
            var move = $"Move file “{name}” to “{(label.Length == 0 ? folder : label)}”";

            return name == newName ? move : $"{move} as “{newName}”";
        }
    }

    // Windows normally resolves both spellings of a case-only rename to the same file.
    // Ask the directory for the stored name when checking for collisions or an external undo.
    public bool Exists(string path) => IsCaseOnlyRename
        ? Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!, Path.GetFileName(path))
            .Contains(path, StringComparer.Ordinal)
        : Path.Exists(path);

    public bool Matches(string path, FileAttributes excluded = FileAttributes.ReparsePoint) {

        var file = new FileInfo(path);

        return file.Exists && (file.Attributes & excluded) == 0 &&
               file.Length == Length && file.LastWriteTimeUtc.Ticks == Modified &&
               (!IsCaseOnlyRename || Exists(path));
    }
}

internal sealed class FilePlan(FileAction action, string historyFolder, Action<string, Exception> error) {

    internal static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    internal const FileAttributes
        Excluded = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    private static readonly string InstallFolder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    private static readonly string[] AppDataRoots = [
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
    ];

    private readonly HashSet<string> visited = new(PathComparer);
    private readonly HashSet<string> reserved = new(PathComparer);
    private readonly Dictionary<string, int> suffixes = new(PathComparer);
    private readonly List<Change> changes = [];
    private string? moveTarget;

    public List<Change> Build(string[] paths) {

        if (action == FileAction.FreeUpSpace || DuplicateRule.For(action) is not null) {
            throw new ArgumentException("Recycling files requires a confirmed scan.");
        }

        var folderOnly = action is FileAction.Move or FileAction.Clean;

        if (paths.Length == 0 || folderOnly && paths.Length != 1) {
            throw new ArgumentException("Choose one folder for this command.");
        }

        // Check the entire selection before preparing any changes, including mixed selections.
        var targets = Array.ConvertAll(paths, path => CheckUserPath(path, historyFolder));

        foreach (var fullPath in targets) {
            try {

                var attributes = File.GetAttributes(fullPath);

                if ((attributes & Excluded) != 0) {
                    continue;
                }

                CheckParents(fullPath);

                if (attributes.HasFlag(FileAttributes.Directory)) {
                    moveTarget = action == FileAction.Move ? fullPath : null;
                    Visit(new DirectoryInfo(fullPath), true);
                } else if (folderOnly) {
                    throw new ArgumentException("This command requires a folder.");
                } else {
                    AddFile(new FileInfo(fullPath));
                }

            } catch (Exception ex) {

                error(fullPath, ex);
            }
        }

        return changes;
    }

    // MSIX can redirect newly created items, including folders recreated during undo.
    // This restriction applies to user targets only. UndoHistory writes its own app data.
    internal static string CheckUserPath(string path, string historyFolder) {

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

        if (AppDataRoots.Any(root => Inside(fullPath, root))) {
            throw new IOException(
                "Choose a location outside Local or Roaming AppData. Windows can redirect changes there.");
        }

        if (Inside(fullPath, InstallFolder) || Inside(fullPath, historyFolder)) {
            throw new IOException($"Choose a location outside the app and its history. {fullPath}");
        }

        return fullPath;

        static bool Inside(string target, string root) =>
            root.Length > 0 && target.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
            (target.Length == root.Length || Path.EndsInDirectorySeparator(root) ||
             target[root.Length] == Path.DirectorySeparatorChar);
    }

    internal static void CheckParents(string path) {

        for (var parent = Directory.GetParent(path); parent is not null; parent = parent.Parent) {
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) {
                throw new IOException($"A parent folder is a link. {parent.FullName}");
            }
        }
    }

    internal static bool IsProtected(string folder, string historyFolder) =>
        PathComparer.Equals(folder, historyFolder) ||
        AppDataRoots.Contains(folder, PathComparer) ||
        PathComparer.Equals(folder, InstallFolder);

    private void Visit(DirectoryInfo directory, bool root) {

        if (!visited.Add(directory.FullName) || IsProtected(directory.FullName, historyFolder)) {
            return;
        }

        // Cleanup only needs directories. Moves also ignore files already at the destination.
        var entries = action == FileAction.Clean || root && action == FileAction.Move
            ? directory.EnumerateDirectories()
            : directory.EnumerateFileSystemInfos();

        if (action != FileAction.Clean) {
            // Number conflicting names in a consistent order.
            entries = entries.OrderBy(entry => entry.Name, PathComparer);
        }

        foreach (var entry in entries) {
            try {

                if ((entry.Attributes & Excluded) != 0) {
                    continue;
                }

                if (entry is DirectoryInfo child) {
                    Visit(child, false);
                } else {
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

        var folder = moveTarget ?? file.DirectoryName!;
        var stem = action is FileAction.Move or FileAction.NormalizeExtensions
            ? Path.GetFileNameWithoutExtension(file.Name)
            : RenameStem(file);
        var extension = file.Extension;

        if (action == FileAction.NormalizeExtensions) {
            var lower = extension.ToLowerInvariant();
            extension = lower is ".jpeg" or ".jpe" or ".jfif" or ".jif" or ".jfi" or ".jiff" ? ".jpg" : lower;

            if (stem.Length == 0 || extension == file.Extension) {
                return;
            }
        }

        var desired = Path.Combine(folder, stem + extension);
        var destination = desired;
        var suffix = suffixes.GetValueOrDefault(desired);

        // The whole batch is queued before the shell runs. Account for both existing and planned names.
        // Recheck the numeric suffix of an already formatted input so a new file cannot displace it.
        if (suffix > 0 && file.Name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) &&
            PathComparer.Equals(folder, file.DirectoryName)) {
            suffix = 0;
        }

        while (reserved.Contains(destination) || Path.Exists(destination)) {
            if (PathComparer.Equals(file.FullName, destination)) {
                if (action == FileAction.NormalizeExtensions) {
                    break;
                }

                return;
            }

            destination = Path.Combine(folder, $"{stem} ({++suffix}){extension}");
        }

        suffixes[desired] = suffix;
        reserved.Add(destination);
        changes.Add(new Change(file.FullName, destination, file.Length, file.LastWriteTimeUtc.Ticks));
    }

    private string RenameStem(FileInfo file) {

        var date = action is FileAction.CreatedFirst or FileAction.CreatedParent or FileAction.CreatedFull
            ? file.CreationTime
            : file.LastWriteTime;
        var timestamp = date.ToString("yyMMddHHmmssfff", CultureInfo.InvariantCulture);

        var prefix = action switch {
            FileAction.CreatedFirst or FileAction.ModifiedFirst =>
                FirstWord(Path.GetFileNameWithoutExtension(file.Name)),
            FileAction.CreatedParent or FileAction.ModifiedParent => Path.GetFileName(file.DirectoryName),
            FileAction.CreatedFull or FileAction.ModifiedFull => null,
            _ => throw new ArgumentException("Unknown rename format.")
        };

        return string.IsNullOrEmpty(prefix) ? timestamp : $"{prefix} {timestamp}";

        static string FirstWord(string name) {

            var end = name.IndexOf(' ');

            return end < 0 ? name : name[..end];
        }
    }
}
