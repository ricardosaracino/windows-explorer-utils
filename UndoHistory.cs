using System.Security.Principal;
using System.Text.Json;

namespace ExplorerUtils;

internal sealed class UndoHistory(string folder) {

    private const int KeepBatches = 10;

    // Only coordinate changes to the list of records. File operations, review and
    // restoration run outside this lock and each hold only their own record open.
    private sealed class HistoryLock : IDisposable {

        private readonly Mutex mutex;

        public HistoryLock() {

            using var identity = WindowsIdentity.GetCurrent();
            mutex = new Mutex(false, $@"Global\ExplorerUtils-History-{identity.User!.Value}");

            try {
                mutex.WaitOne();
            } catch (AbandonedMutexException) {
                // Windows transferred ownership after another process exited.
            }
        }

        public void Dispose() {

            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private sealed class BatchWriter(string path) : IDisposable {

        private readonly StreamWriter writer =
            new(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                AutoFlush = true
            };

        public void Append(Change change) => writer.WriteLine(JsonSerializer.Serialize(change));

        public void Dispose() => writer.Dispose();
    }

    private IEnumerable<string> Batches() =>
        new DirectoryInfo(folder).EnumerateFiles("Batch-*.jsonl")
            .Where(file => file.Length > 0 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(file => file.FullName)
            .OrderDescending(StringComparer.Ordinal);

    private static FileStream? TryClaim(string path) {

        try {

            return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);

        } catch (IOException ex) when (ex.HResult == unchecked((int)0x80070020)) {

            // A writer or another Undo owns this record. A crash releases the handle.
            return null;
        }
    }

    private FileStream? ClaimLatest() {

        using var historyLock = new HistoryLock();

        foreach (var path in Batches()) {
            FilePlan.CheckParents(path);

            if (TryClaim(path) is { } record) {
                return record;
            }
        }

        return null;
    }

    private void Trim() {

        var completed = 0;

        foreach (var path in Batches()) {
            using (var record = TryClaim(path)) {
                if (record is null || ++completed <= KeepBatches) {
                    continue;
                }
            }

            File.Delete(path);
        }
    }

    private string CompletedPath() {

        var ticks = DateTime.UtcNow.Ticks;
        var newest = Path.GetFileName(Batches().FirstOrDefault());

        // Preserve completion order even if two batches finish in the same clock tick.
        if (newest is { Length: >= 26 } && long.TryParse(newest.AsSpan(6, 19), out var previous)) {
            ticks = Math.Max(ticks, previous + 1);
        }

        return Path.Combine(folder, $"Batch-{ticks:D19}-{Guid.NewGuid():N}.jsonl");
    }

    public void RecordBatch(Action<Action<Change>> run) {

        var path = Path.Combine(folder, $"Batch-{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.jsonl");
        FilePlan.CheckParents(path);
        Directory.CreateDirectory(folder);

        // Flush each success to a unique, recoverable record while this batch is running.
        var writer = new BatchWriter(path);

        try {

            run(writer.Append);

        } finally {

            using var historyLock = new HistoryLock();
            writer.Dispose();
            var file = new FileInfo(path);

            if (file.Length == 0) {
                file.Delete();
            } else {
                file.MoveTo(CompletedPath());
                Trim();
            }
        }
    }

    public bool UndoBatch(Func<Change, int, int, bool> restore) {

        if (!Directory.Exists(folder)) {
            return false;
        }

        var record = ClaimLatest();

        if (record is null) {
            return false;
        }

        var path = record.Name;
        string? retry = null;
        var completed = false;

        try {

            retry = RestoreEntries(record, restore);
            completed = true;

        } finally {

            using var historyLock = new HistoryLock();
            record.Dispose();

            if (retry is not null) {
                File.Move(retry, path, overwrite: true);
                Trim();
            } else if (completed) {
                File.Delete(path);
            }
        }

        return true;
    }

    private string? RestoreEntries(FileStream record, Func<Change, int, int, bool> restore) {

        // A truncated line must not leave a partially restored batch that still lists every file.
        var entries = new List<Change>();

        try {

            using var reader = new StreamReader(record, leaveOpen: true);

            while (reader.ReadLine() is { } line) {
                var change = JsonSerializer.Deserialize<Change>(line);

                if (change?.OriginalPath is null || !Path.IsPathFullyQualified(change.OriginalPath) ||
                    (change.NewPath is null ? change.Recycled : !Path.IsPathFullyQualified(change.NewPath))) {
                    throw new JsonException();
                }

                entries.Add(change);
            }

        } catch (JsonException ex) {

            throw new InvalidDataException(
                $"The undo record is incomplete. No files were changed.{Environment.NewLine}{record.Name}", ex);
        }

        var failed = new List<string>();

        for (var i = entries.Count - 1; i >= 0; i--) {
            if (!restore(entries[i], entries.Count - i - 1, entries.Count)) {
                failed.Add(JsonSerializer.Serialize(entries[i]));
            }
        }

        if (failed.Count == 0) {
            return null;
        }

        // Write the retry before releasing the claim, outside the shared lock.
        failed.Reverse();
        var temp = Path.Combine(folder, Path.GetRandomFileName());
        File.WriteAllLines(temp, failed);

        return temp;
    }
}
