using System.Text.Json;

namespace ExplorerUtils;

internal sealed class UndoHistory(string folder) {

    private const int KeepBatches = 10;

    private IEnumerable<string> Batches() =>
        Directory.EnumerateFiles(folder, "Batch-*.jsonl").OrderDescending(StringComparer.Ordinal);

    public void RecordBatch(Action<Action<Change>> run) {

        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"Batch-{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.jsonl");

        // Check writability before touching files. Append successes as they happen, including partial batches.
        try {

            using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
            writer.AutoFlush = true;
            run(change => writer.WriteLine(JsonSerializer.Serialize(change)));

        } finally {

            var file = new FileInfo(path);

            if (file.Exists && file.Length == 0) {
                file.Delete();
            }
        }

        foreach (string expired in Batches().Skip(KeepBatches)) {
            File.Delete(expired);
        }
    }

    public bool UndoBatch(Func<Change, int, int, bool> restore) {

        if (!Directory.Exists(folder)) {
            return false;
        }

        string? path = Batches().FirstOrDefault(file => new FileInfo(file).Length > 0);

        if (path is null) {
            return false;
        }

        var entries = File.ReadAllLines(path);
        var failed = new List<string>();

        for (int i = entries.Length - 1; i >= 0; i--) {
            var change = JsonSerializer.Deserialize<Change>(entries[i]) ?? throw new InvalidDataException(path);

            if (!restore(change, entries.Length - i - 1, entries.Length)) {
                failed.Add(entries[i]);
            }
        }

        if (failed.Count == 0) {
            File.Delete(path);
        } else {
            failed.Reverse();
            string temp = Path.Combine(folder, Path.GetRandomFileName());
            File.WriteAllLines(temp, failed);
            File.Move(temp, path, overwrite: true);
        }

        return true;
    }
}
