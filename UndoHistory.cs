using System.Text.Json;

namespace ExplorerUtils;

internal sealed class UndoHistory(string folder) {

    private const int KeepBatches = 10;

    private sealed class BatchWriter(string path) : IDisposable {

        private readonly StreamWriter writer = new(new FileStream(path, FileMode.CreateNew, FileAccess.Write)) {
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

    public void RecordBatch(Action<Action<Change>> run) {

        var path = Path.Combine(folder, $"Batch-{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.jsonl");
        FilePlan.CheckParents(path);
        Directory.CreateDirectory(folder);

        // Check writability before touching files. Append successes as they happen, including partial batches.
        try {

            using var writer = new BatchWriter(path);
            run(writer.Append);

        } finally {

            var file = new FileInfo(path);

            if (file is { Exists: true, Length: 0 }) {
                file.Delete();
            } else if (file.Exists) {
                // A failed operation can still leave a batch of successful, reversible changes.
                foreach (var expired in Batches().Skip(KeepBatches)) {
                    File.Delete(expired);
                }
            }
        }
    }

    public bool UndoBatch(Func<Change, int, int, bool> restore) {

        if (!Directory.Exists(folder)) {
            return false;
        }

        var path = Batches().FirstOrDefault();

        if (path is null) {
            return false;
        }

        FilePlan.CheckParents(path);

        // A truncated line must not leave a partially restored batch that still lists every file.
        var entries = new List<Change>();

        try {

            foreach (var line in File.ReadLines(path)) {
                var change = JsonSerializer.Deserialize<Change>(line);

                if (change?.OriginalPath is null || !Path.IsPathFullyQualified(change.OriginalPath) ||
                    (change.NewPath is null ? change.Recycled : !Path.IsPathFullyQualified(change.NewPath))) {
                    throw new JsonException();
                }

                entries.Add(change);
            }

        } catch (JsonException ex) {

            throw new InvalidDataException(
                $"The undo record is incomplete. No files were changed.{Environment.NewLine}{path}", ex);
        }

        var failed = new List<string>();

        for (var i = entries.Count - 1; i >= 0; i--) {
            if (!restore(entries[i], entries.Count - i - 1, entries.Count)) {
                failed.Add(JsonSerializer.Serialize(entries[i]));
            }
        }

        if (failed.Count == 0) {
            File.Delete(path);
        } else {
            failed.Reverse();
            var temp = Path.Combine(folder, Path.GetRandomFileName());
            File.WriteAllLines(temp, failed);
            File.Move(temp, path, overwrite: true);
        }

        return true;
    }
}
