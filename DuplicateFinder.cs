using System.Security.Cryptography;

namespace ExplorerUtils;

internal sealed record DuplicateRule(bool CreationTime, bool KeepOldest) {

    public static DuplicateRule? For(FileAction action) => action switch {
        FileAction.RemoveOldCreated => new DuplicateRule(CreationTime: true, KeepOldest: false),
        FileAction.RemoveNewCreated => new DuplicateRule(CreationTime: true, KeepOldest: true),
        FileAction.RemoveOldModified => new DuplicateRule(CreationTime: false, KeepOldest: false),
        FileAction.RemoveNewModified => new DuplicateRule(CreationTime: false, KeepOldest: true),
        _ => null
    };

    public string Description =>
        $"Keep the {(KeepOldest ? "oldest" : "newest")} copy by {(CreationTime ? "creation" : "modified")} time.";

    public long SortKey(FileInfo file) {

        var ticks = (CreationTime ? file.CreationTimeUtc : file.LastWriteTimeUtc).Ticks;

        return KeepOldest ? ticks : -ticks;
    }
}

internal sealed record DuplicateSummary(
    int FolderCount,
    DuplicateRule Rule,
    int Scanned,
    int Skipped,
    int Groups,
    int Copies,
    long Bytes) {
    public IReadOnlyList<string> Errors { get; init; } = [];
}

internal sealed record DuplicatePair(ScannedFile Keep, ScannedFile Copy) {

    // Repeat the comparison after confirmation. Either path may have changed while the dialog was open.
    public void Verify(FileStream retained, FileStream copy) {

        if (!Matches(retained, copy, CancellationToken.None)) {
            throw new IOException("The files have different contents.");
        }
    }

    public bool Matches(FileStream retained, FileStream copy, CancellationToken cancellation) {

        if (Keep != ScannedFile.Inspect(retained) || Copy != ScannedFile.Inspect(copy) ||
            Keep.Length != Copy.Length) {
            throw new IOException("A duplicate or its retained copy changed during the scan.");
        }

        // The candidate may already have been read for hashing.
        retained.Position = 0;
        copy.Position = 0;
        Span<byte> left = stackalloc byte[16384];
        Span<byte> right = stackalloc byte[left.Length];
        int read;

        while ((read = retained.Read(left)) != 0) {
            cancellation.ThrowIfCancellationRequested();
            copy.ReadExactly(right[..read]);

            if (!left[..read].SequenceEqual(right[..read])) {
                return false;
            }
        }

        return true;
    }
}

internal sealed class DuplicateFinder(
    string historyFolder,
    Action<OperationProgress> report,
    Action<string, Exception> error,
    CancellationToken cancellation) {

    public (DuplicateSummary Summary, List<Change> Changes) Scan(DuplicateRule rule, string[] paths) {

        // Enumeration already supplies sizes and times. Only open files with a possible size match.
        var (rootCount, files, skipped) =
            FolderScan.Walk(paths, historyFolder, error, report, folders: null, cancellation);
        var seen = new HashSet<(uint Volume, ulong Id)>();
        var changes = new List<Change>();
        var keepers = new HashSet<string>(FilePlan.PathComparer);
        var scanned = 0;
        var completed = 0;
        long bytes = 0;
        byte[]? buffer = null;
        var description = "No files to check.";

        foreach (var size in files.GroupBy(file => file.Length)) {
            cancellation.ThrowIfCancellationRequested();

            if (size.Count() == 1) {
                Checking(size.First());
                scanned++;

                continue;
            }

            // A pair only needs a direct comparison. Hash larger groups to avoid comparing every pair.
            var hashes = size.Count() > 2 ? new Dictionary<string, ScannedFile>() : null;
            ScannedFile? first = null;

            // Resolve identical timestamps and filenames by full path, independent of selection order.
            var ordered = size.OrderBy(rule.SortKey).ThenBy(file => file.Name, FilePlan.PathComparer)
                .ThenBy(file => file.FullName, FilePlan.PathComparer)
                .ThenBy(file => file.FullName, StringComparer.Ordinal);

            foreach (var file in ordered) {
                Checking(file);
                cancellation.ThrowIfCancellationRequested();
                var checking = file.FullName;

                try {

                    using var stream = ScannedFile.OpenRead(file.FullName);
                    var candidate = ScannedFile.Inspect(stream);

                    if (candidate is null || !seen.Add((candidate.Volume, candidate.Id))) {
                        skipped++;

                        continue;
                    }

                    if (candidate.Length != file.Length || candidate.Created != file.CreationTimeUtc.Ticks ||
                        candidate.Modified != file.LastWriteTimeUtc.Ticks || candidate.Attributes != file.Attributes) {
                        throw new IOException("The file changed during the scan.");
                    }

                    var keep = first;

                    if (hashes is not null) {
                        var digest = Hash(stream);

                        if (!hashes.TryGetValue(digest, out keep)) {
                            hashes.Add(digest, candidate);
                        }
                    } else {
                        first = candidate;
                    }

                    if (keep is not null) {
                        // Another operation may have renamed the keeper since it was checked.
                        checking = keep.Path;
                        using var retained = ScannedFile.OpenRead(keep.Path);
                        checking = candidate.Path;
                        var pair = new DuplicatePair(keep, candidate);

                        if (pair.Matches(retained, stream, cancellation)) {
                            changes.Add(Change.ForDuplicate(pair));
                            keepers.Add(keep.Path);
                            bytes += candidate.Length;
                        }
                    }

                    scanned++;

                } catch (Exception ex) when (FolderScan.IsFileError(ex)) {

                    skipped++;
                    error(checking, ex);
                }
            }
        }

        cancellation.ThrowIfCancellationRequested();
        ReportProgress();

        var summary = new DuplicateSummary(rootCount, rule, scanned, skipped, keepers.Count, changes.Count, bytes);

        return (summary, changes);

        string Hash(FileStream stream) {

            // Stay on the scan worker and allow cancellation between blocks.
            buffer ??= new byte[64 * 1024];
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int read;

            while ((read = stream.Read(buffer)) != 0) {
                cancellation.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }

        void Checking(FileInfo file) {

            description = $"Checking file “{file.Name}”";
            ReportProgress();
            completed++;
        }

        void ReportProgress() => report(new OperationProgress(description, completed, files.Count) {
            DuplicatesFound = changes.Count,
            DuplicateBytes = bytes
        });
    }
}
