namespace ExplorerUtils;

internal enum Age {
    Any,
    Days30,
    Months3,
    Months6,
    Year,
    Years2,
    Custom
}

internal readonly record struct DateRange(DateOnly? Start, DateOnly? End, bool ExclusiveEnd = false) {

    public static DateRange For(Age age, DateOnly today, DateOnly start, DateOnly end) => age switch {
        Age.Any => default,
        Age.Custom => new DateRange(start, end),
        Age.Days30 => new DateRange(null, today.AddDays(-30), true),
        Age.Months3 => new DateRange(null, today.AddMonths(-3), true),
        Age.Months6 => new DateRange(null, today.AddMonths(-6), true),
        Age.Year => new DateRange(null, today.AddYears(-1), true),
        Age.Years2 => new DateRange(null, today.AddYears(-2), true),
        _ => throw new ArgumentOutOfRangeException(nameof(age))
    };

    public bool Includes(DateOnly date) => !(date < Start || date > End || ExclusiveEnd && date == End);
}

internal sealed record SpaceFilter(
    IReadOnlySet<string>? Types = null,
    long? Minimum = null,
    long? Maximum = null,
    DateRange Created = default,
    DateRange Modified = default) {

    public string? Error => Minimum > Maximum ? "Minimum size cannot exceed maximum size." :
        Created.Start > Created.End ? "Date created must start on or before the end date." :
        Modified.Start > Modified.End ? "Date modified must start on or before the end date." : null;

    public bool Matches(ScannedFile file) =>
        !(file.Length < Minimum || file.Length > Maximum) &&
        (Types is null || Types.Contains(Path.GetExtension(file.Path))) &&
        (Created == default || Created.Includes(LocalDate(file.Created))) &&
        (Modified == default || Modified.Includes(LocalDate(file.Modified)));

    public static DateOnly LocalDate(long ticks) =>
        DateOnly.FromDateTime(new DateTime(ticks, DateTimeKind.Utc).ToLocalTime());
}

internal enum SpaceColumn {
    Name,
    Size,
    Created,
    Modified
}

internal sealed class PreviewItem(
    string path,
    long created,
    long modified,
    PreviewItem? parent,
    ScannedFile? file = null) {

    // Most rows are off screen. Resolve display values only when painting or sorting by that column.
    private string? name;
    private DateOnly? createdDate;
    private DateOnly? modifiedDate;

    public string Path { get; } = path;
    public ScannedFile? File { get; } = file;
    public string Name => name ??= System.IO.Path.GetFileName(Path) is { Length: > 0 } text ? text : Path;
    public DateOnly Created => createdDate ??= SpaceFilter.LocalDate(created);
    public DateOnly Modified => modifiedDate ??= SpaceFilter.LocalDate(modified);
    public PreviewItem? Parent { get; } = parent;
    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;
    public List<PreviewItem>? Children { get; } = file is null ? [] : null;
    public bool IsFolder => File is null;
    public long Bytes { get; set; }
    public int Count { get; set; }
    public int Checked { get; set; }
    public CheckState State => SpacePreview.SelectionState(Checked, Count);

    // Include filtered-out descendants so clearing a folder protects them when filters change.
}

internal sealed class SpacePreview(List<PreviewItem> roots, HashSet<string> selected, int count, long bytes) {

    public IReadOnlyList<PreviewItem> Roots { get; } = roots;
    public IReadOnlySet<string> Selected => selected;
    public int Count { get; } = count;
    public long Bytes { get; private set; } = bytes;

    public CheckState State => SelectionState(Selected.Count, Count);

    public string Summary => $"{Selected.Count:N0} of {Count:N0} {(Count == 1 ? "file" : "files")} selected · " +
                             $"{FileSize.Format(Bytes)} to recycle";

    internal static CheckState SelectionState(int selected, int total) => selected == 0 ? CheckState.Unchecked :
        selected == total ? CheckState.Checked : CheckState.Indeterminate;

    public void Toggle(PreviewItem item, HashSet<string> excluded, IReadOnlyList<ScannedFile> files) {

        var include = item.Checked == 0;
        var delta = include ? item.Count : -item.Checked;

        for (var parent = item.Parent; parent is not null; parent = parent.Parent) {
            parent.Checked += delta;
        }

        if (item.Children is { } children) {
            // A folder also covers descendants hidden by the current filters.
            if (Count < files.Count) {
                var prefix = Path.EndsInDirectorySeparator(item.Path)
                    ? item.Path
                    : item.Path + Path.DirectorySeparatorChar;

                foreach (var file in files) {
                    if (file.Path.StartsWith(prefix, StringComparison.Ordinal)) {
                        SetMembership(excluded, file.Path, !include);
                    }
                }
            }

            foreach (var child in Rows(children)) {
                SetChecked(child, include, excluded);
            }
        }

        SetChecked(item, include, excluded);
    }

    public void ToggleAll(HashSet<string> excluded) {

        // The header includes collapsed branches but only affects files matching the current filters.
        var include = selected.Count == 0;

        foreach (var item in Rows(Roots)) {
            SetChecked(item, include, excluded);
        }
    }

    private void SetChecked(PreviewItem item, bool include, HashSet<string> excluded) {

        var previous = item.Checked;
        item.Checked = include ? item.Count : 0;

        if (item.IsFolder || item.Checked == previous) {
            return;
        }

        SetMembership(excluded, item.Path, !include);
        SetMembership(selected, item.Path, include);
        Bytes += include ? item.Bytes : -item.Bytes;
    }

    private static void SetMembership(HashSet<string> paths, string path, bool include) {

        if (include) {
            paths.Add(path);
        } else {
            paths.Remove(path);
        }
    }

    public List<PreviewItem> Visible(IReadOnlySet<string> collapsed) => [.. Rows(Roots, collapsed)];

    private static IEnumerable<PreviewItem> Rows(IReadOnlyList<PreviewItem> initial,
        IReadOnlySet<string>? collapsed = null) {

        var pending = new Stack<PreviewItem>();
        Push(initial);

        while (pending.TryPop(out var row)) {
            yield return row;

            if (row.Children is { } children && collapsed?.Contains(row.Path) != true) {
                Push(children);
            }
        }

        yield break;

        void Push(IReadOnlyList<PreviewItem> items) {

            for (var i = items.Count - 1; i >= 0; i--) {
                pending.Push(items[i]);
            }
        }
    }

    public static SpacePreview Build(FolderScan scan, SpaceFilter filter, IReadOnlySet<string> excluded,
        SpaceColumn column = SpaceColumn.Size, bool descending = true, CancellationToken cancellation = default) {

        if (filter.Error is { } error) {
            throw new ArgumentException(error);
        }

        var roots = new List<PreviewItem>();
        var folders = new Dictionary<string, PreviewItem>(scan.Folders.Count, FilePlan.PathComparer);
        var lookup = folders.GetAlternateLookup<ReadOnlySpan<char>>();
        // These are exact names from one scan. Case-sensitive directories can contain both A.txt and a.txt.
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        long bytes = 0;

        foreach (var folder in scan.Folders) {
            cancellation.ThrowIfCancellationRequested();
            folders.Add(folder.Path,
                new PreviewItem(folder.Path, folder.Created, folder.Modified, Parent(folder.Path)));
        }

        foreach (var file in scan.Files) {
            cancellation.ThrowIfCancellationRequested();

            if (!filter.Matches(file)) {
                continue;
            }

            var parent = Parent(file.Path)!;
            var include = !excluded.Contains(file.Path);
            var item = new PreviewItem(file.Path, file.Created, file.Modified, parent, file) {
                Bytes = file.Length,
                Count = 1,
                Checked = include ? 1 : 0
            };
            Add(parent, item);
            count++;

            if (!include) {
                continue;
            }

            selected.Add(file.Path);
            bytes += file.Length;
        }

        // Traversal records parents before children. Fold each matching subtree into its parent once.
        for (var i = scan.Folders.Count - 1; i >= 0; i--) {
            cancellation.ThrowIfCancellationRequested();
            var folder = folders[scan.Folders[i].Path];

            if (folder.Count == 0) {
                continue;
            }

            folder.Children!.Sort(Compare);

            if (folder.Parent is { } parent) {
                Add(parent, folder);
            } else {
                roots.Add(folder);
            }
        }

        roots.Sort(Compare);

        return new SpacePreview(roots, selected, count, bytes);

        PreviewItem? Parent(string path) =>
            lookup.TryGetValue(Path.GetDirectoryName(path.AsSpan()), out var parent) ? parent : null;

        static void Add(PreviewItem parent, PreviewItem child) {

            parent.Bytes += child.Bytes;
            parent.Count += child.Count;
            parent.Checked += child.Checked;
            parent.Children!.Add(child);
        }

        int Compare(PreviewItem a, PreviewItem b) {

            if (a.IsFolder != b.IsFolder) {
                return a.IsFolder ? -1 : 1;
            }

            var result = column switch {
                SpaceColumn.Name => FilePlan.PathComparer.Compare(a.Name, b.Name),
                SpaceColumn.Size => a.Bytes.CompareTo(b.Bytes),
                SpaceColumn.Created => a.Created.CompareTo(b.Created),
                _ => a.Modified.CompareTo(b.Modified)
            };

            if (result != 0) {
                return descending ? -result : result;
            }

            var path = FilePlan.PathComparer.Compare(a.Path, b.Path);

            return path == 0 ? string.CompareOrdinal(a.Path, b.Path) : path;
        }
    }
}
