using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32.SafeHandles;

namespace ExplorerUtils;

internal sealed record ScannedFile(
    string Path,
    long Length,
    long Created,
    long Modified,
    uint Volume,
    ulong Id,
    FileAttributes Attributes) {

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

        return (File.GetAttributes(path) & (Excluded | FileAttributes.Directory)) == 0
            ? File.OpenRead(path)
            : throw new IOException("The file is now hidden, offline, a system file or a link.");
    }

    public static ScannedFile? Inspect(FileStream stream) => Inspect(stream.Name, stream.SafeFileHandle);

    public static ScannedFile? ReadMetadata(string path) {

        if ((File.GetAttributes(path) & (Excluded | FileAttributes.Directory)) != 0) {
            return null;
        }

        // Read metadata without loading contents or blocking other commands during the preview.
        using var handle =
            File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return Inspect(path, handle);
    }

    private static ScannedFile? Inspect(string path, SafeFileHandle handle) {

        if (!GetFileInformationByHandle(handle, out var info)) {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (info.Links != 1 || (info.Attributes & (Excluded | FileAttributes.Directory)) != 0) {
            return null;
        }

        return new ScannedFile(path, ((long)info.SizeHigh << 32) | info.SizeLow, UtcTicks(info.Created),
            UtcTicks(info.Written), info.Volume, ((ulong)info.IndexHigh << 32) | info.IndexLow, info.Attributes);
    }
}

internal sealed record ScannedFolder(string Path, long Created, long Modified);

internal sealed record FolderScan(List<ScannedFolder> Folders, List<ScannedFile> Files) {

    public static FolderScan Collect(string[] paths, string historyFolder, Action<string, Exception> error,
        CancellationToken cancellation, Action<OperationProgress>? report = null) {

        var folders = new List<ScannedFolder>();
        var (_, candidates, _) = Walk(paths, historyFolder, error, report, folders, cancellation);
        var files = new List<ScannedFile>(candidates.Count);
        var seen = new HashSet<(uint Volume, ulong Id)>();
        string? checkedFolder = null;
        long nextUpdate = 0;

        // Free up space needs a verified snapshot of every file it offers for recycling.
        for (var i = 0; i < candidates.Count; i++) {
            cancellation.ThrowIfCancellationRequested();
            var file = candidates[i];
            var now = Environment.TickCount64;

            if (report is not null && now >= nextUpdate) {
                report(new OperationProgress(file.Name, i, candidates.Count));
                nextUpdate = now + 100;
            }

            try {

                // A folder could have been replaced with a junction since the directory walk.
                if (!Path.GetDirectoryName(file.FullName.AsSpan()).SequenceEqual(checkedFolder)) {
                    FilePlan.CheckParents(file.FullName);
                    checkedFolder = file.DirectoryName;
                }

                var item = ScannedFile.ReadMetadata(file.FullName);

                if (item is { Length: > 0 } && seen.Add((item.Volume, item.Id))) {
                    files.Add(item);
                }

            } catch (Exception ex) when (IsFileError(ex)) {

                error(file.FullName, ex);
            }
        }

        cancellation.ThrowIfCancellationRequested();

        if (candidates.Count > 0) {
            report?.Invoke(new OperationProgress(candidates[^1].Name, candidates.Count, candidates.Count));
        }

        return new FolderScan(folders, files);
    }

    internal static (int RootCount, List<FileInfo> Files, int Skipped) Walk(string[] paths, string historyFolder,
        Action<string, Exception> error, Action<OperationProgress>? report, List<ScannedFolder>? folders,
        CancellationToken cancellation) {

        if (paths.Length == 0) {
            throw new ArgumentException("Choose one or more folders.");
        }

        var roots = new HashSet<string>(FilePlan.PathComparer);

        // An invalid explicit selection must fail before any files are offered for recycling.
        foreach (var path in paths) {
            cancellation.ThrowIfCancellationRequested();
            var root = FilePlan.CheckUserPath(path, historyFolder);
            FilePlan.CheckParents(root);

            if (!IsRegularFolder(File.GetAttributes(root))) {
                throw new ArgumentException($"Choose a regular folder. {root}");
            }

            roots.Add(root);
        }

        var visited = new HashSet<string>(FilePlan.PathComparer);
        var files = new List<FileInfo>();
        var folderCount = 0;
        var skipped = 0;
        long nextUpdate = 0;

        // Visit parents before selected children so an overlapping selection produces a single tree.
        var pending = new Stack<string>(roots.OrderDescending(FilePlan.PathComparer));

        while (pending.TryPop(out var path)) {
            cancellation.ThrowIfCancellationRequested();

            if (!visited.Add(path)) {
                continue;
            }

            try {

                // Recheck queued paths in case a folder was replaced with a junction.
                FilePlan.CheckParents(path);
                var folder = new DirectoryInfo(path);

                if (!IsRegularFolder(folder.Attributes)) {
                    throw new IOException($"Folder is no longer available for scanning. {path}");
                }

                folders?.Add(new ScannedFolder(path, folder.CreationTimeUtc.Ticks, folder.LastWriteTimeUtc.Ticks));
                folderCount++;
                ShowProgress(folder);

                foreach (var entry in folder.EnumerateFileSystemInfos()) {
                    cancellation.ThrowIfCancellationRequested();

                    switch (entry) {
                        case DirectoryInfo child when IsRegularFolder(child.Attributes) &&
                                                      !FilePlan.IsProtected(child.FullName, historyFolder):
                            pending.Push(child.FullName);

                            break;
                        case FileInfo file:
                            VisitFile(file);

                            break;
                    }

                    ShowProgress(folder);
                }

            } catch (Exception ex) when (!roots.Contains(path) && IsFileError(ex)) {

                error(path, ex);
            }
        }

        cancellation.ThrowIfCancellationRequested();

        return (roots.Count, files, skipped);

        void ShowProgress(DirectoryInfo folder) {

            // Limit reports to ten per second even inside a single large folder.
            var now = Environment.TickCount64;

            if (report is null || now < nextUpdate) {
                return;
            }

            nextUpdate = now + 100;
            report(new OperationProgress(folder.Name, 0, 0) {
                ScanCounts = $"{folderCount:N0} {(folderCount == 1 ? "folder" : "folders")} visited · " +
                             $"{files.Count:N0} {(files.Count == 1 ? "file" : "files")} found"
            });
        }

        void VisitFile(FileInfo file) {

            try {

                if ((file.Attributes & ScannedFile.Excluded) != 0 || file.Length == 0) {
                    skipped++;
                } else {
                    files.Add(file);
                }

            } catch (Exception ex) when (IsFileError(ex)) {

                skipped++;
                error(file.FullName, ex);
            }
        }
    }

    internal static bool IsRegularFolder(FileAttributes attributes) =>
        (attributes & (FileAttributes.Directory | ScannedFile.Excluded)) == FileAttributes.Directory;

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or Win32Exception;
}
