using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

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
    string Folder,
    DuplicateRule Rule,
    int Scanned,
    int Skipped,
    int Groups,
    int Copies,
    long Bytes) {
    public IReadOnlyList<string> Errors { get; init; } = [];
}

internal sealed record DuplicateFile(string Path, long Length, long Created, long Modified, uint Volume, ulong Id) {

    internal const FileAttributes Excluded = FilePlan.Excluded | FileAttributes.Offline;

    // Check link count and identity on the actual handle being read. Hard links are not reparse points.
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation {
        public FileAttributes Attributes;
        public FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

    private static long UtcTicks(FILETIME time) =>
        DateTime.FromFileTimeUtc(((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime).Ticks;

    public static FileStream OpenRead(string path) {

        // Check before opening to avoid fetching a file that went offline after enumeration.
        FilePlan.CheckParents(path);

        return (File.GetAttributes(path) & Excluded) == 0
            ? File.OpenRead(path)
            : throw new IOException("The file is now hidden, offline, a system file or a link.");
    }

    public static DuplicateFile? Inspect(FileStream stream) {

        if (!GetFileInformationByHandle(stream.SafeFileHandle, out var info)) {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (info.Links != 1 || (info.Attributes & Excluded) != 0) {
            return null;
        }

        return new DuplicateFile(stream.Name, ((long)info.SizeHigh << 32) | info.SizeLow, UtcTicks(info.Created),
            UtcTicks(info.Written), info.Volume, ((ulong)info.IndexHigh << 32) | info.IndexLow);
    }
}

internal sealed record DuplicatePair(DuplicateFile Keep, DuplicateFile Copy) {

    // Repeat the comparison after confirmation. Either path may have changed while the dialog was open.
    public void Verify(FileStream retained, FileStream copy, CancellationToken cancellation = default) {

        if (Keep != DuplicateFile.Inspect(retained) || Copy != DuplicateFile.Inspect(copy) ||
            Keep.Length != Copy.Length) {
            throw new IOException("A duplicate or its retained copy changed during the scan.");
        }

        // The scan reuses the handle that was just hashed.
        retained.Position = 0;
        copy.Position = 0;
        Span<byte> left = stackalloc byte[16384];
        Span<byte> right = stackalloc byte[left.Length];
        int read;

        while ((read = retained.Read(left)) != 0) {
            cancellation.ThrowIfCancellationRequested();
            copy.ReadExactly(right[..read]);

            if (!left[..read].SequenceEqual(right[..read])) {
                throw new IOException("The files have different contents.");
            }
        }
    }
}

internal sealed class DuplicateFinder(
    string historyFolder,
    Action<OperationProgress> report,
    Action<string, Exception> error,
    CancellationToken cancellation) {

    public (DuplicateSummary Summary, List<Change> Changes) Scan(DuplicateRule rule, string[] paths) {

        if (paths.Length != 1) {
            throw new ArgumentException("Choose one folder to check for duplicates.");
        }

        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths[0]));
        FilePlan.CheckParents(folder);
        var attributes = File.GetAttributes(folder);

        if ((attributes & (FileAttributes.Directory | FilePlan.Excluded)) != FileAttributes.Directory ||
            FilePlan.IsProtected(folder, historyFolder)) {
            throw new ArgumentException("Choose a regular folder to check for duplicates.");
        }

        var files = new List<FileInfo>();
        var skipped = 0;

        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.TopDirectoryOnly)) {
            cancellation.ThrowIfCancellationRequested();

            if ((file.Attributes & DuplicateFile.Excluded) != 0 || file.Length == 0) {
                skipped++;
            } else {
                files.Add(file);
            }
        }

        var changes = new List<Change>();
        var keepers = new HashSet<string>(FilePlan.Paths);
        var scanned = 0;
        var completed = 0;
        long bytes = 0;
        var description = "No files to check.";

        foreach (var size in files.GroupBy(file => file.Length)) {
            cancellation.ThrowIfCancellationRequested();

            if (size.Count() == 1) {
                Checking(size.First());
                scanned++;

                continue;
            }

            // The first file for a hash is the one to keep, including alphabetical timestamp ties.
            var hashes = new Dictionary<string, DuplicateFile>();

            foreach (var file in size.OrderBy(rule.SortKey).ThenBy(file => file.Name, FilePlan.Paths)) {
                cancellation.ThrowIfCancellationRequested();
                Checking(file);
                var checking = file.FullName;

                try {

                    using var stream = DuplicateFile.OpenRead(file.FullName);
                    var candidate = DuplicateFile.Inspect(stream);

                    if (candidate is null) {
                        skipped++;

                        continue;
                    }

                    if (candidate.Length != file.Length || candidate.Created != file.CreationTimeUtc.Ticks ||
                        candidate.Modified != file.LastWriteTimeUtc.Ticks) {
                        throw new IOException("The file changed during the scan.");
                    }

                    // This worker stays on its STA thread for the following shell operation.
                    var digest = SHA256.HashDataAsync(stream, cancellation).AsTask().GetAwaiter().GetResult();
                    var hash = Convert.ToHexString(digest);

                    if (hashes.TryGetValue(hash, out var keep)) {
                        var pair = new DuplicatePair(keep, candidate);
                        // Another operation may have renamed the keeper since we hashed it.
                        checking = keep.Path;
                        using var retained = DuplicateFile.OpenRead(keep.Path);
                        checking = candidate.Path;
                        pair.Verify(retained, stream, cancellation);
                        changes.Add(new Change(candidate.Path, null, candidate.Length, candidate.Modified)
                            { Duplicate = pair });
                        keepers.Add(keep.Path);
                        bytes += candidate.Length;
                    } else {
                        hashes.Add(hash, candidate);
                    }

                    scanned++;

                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) {

                    skipped++;
                    error(checking, ex);
                }
            }
        }

        cancellation.ThrowIfCancellationRequested();
        report(new OperationProgress(description, completed, files.Count) { DuplicatesFound = changes.Count });

        return (new DuplicateSummary(folder, rule, scanned, skipped, keepers.Count, changes.Count, bytes), changes);

        void Checking(FileInfo file) {

            description = $"Checking file “{file.Name}”";
            report(new OperationProgress(description, completed, files.Count) { DuplicatesFound = changes.Count });
            completed++;
        }
    }
}
