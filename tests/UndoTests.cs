using System.Text.Json;

namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static void Record(string folder, Change change) =>
        new UndoHistory(folder).RecordBatch(append => append(change));

    private static Change? TakeLatest(string folder)
    {
        Change? result = null;
        new UndoHistory(folder).UndoBatch((change, _, _) =>
        {
            result = change;
            return true;
        });
        return result;
    }

    private static void ConcurrentHistory()
    {
        var folder = Path.Combine(Root, "ConcurrentHistory");
        var history = new UndoHistory(folder);
        var first = new Change(Path.Combine(Input, "first"), null);
        var second = new Change(Path.Combine(Input, "second"), null);

        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = Task.Run(() => history.RecordBatch(append =>
        {
            append(first);
            recorded.SetResult();
            Check(finish.Task.Wait(TimeSpan.FromSeconds(10)), "A second action blocked the first batch.");
        }));
        try
        {
            Check(recorded.Task.Wait(TimeSpan.FromSeconds(5)), "First batch never started.");
            Check(TakeLatest(folder) is null, "Undo read a batch that was still running.");
            for (var i = 0; i < 12; i++)
            {
                Record(folder, second with { Length = i });
            }

            Check(Directory.GetFiles(folder).Length == 11, "Trimming discarded an active batch or kept too many.");
            Check(TakeLatest(folder) == second with { Length = 11 }, "Undo skipped the latest completed batch.");
        }
        finally
        {
            finish.TrySetResult();
            slow.GetAwaiter().GetResult();
        }

        Check(TakeLatest(folder) == first, "Undo used start order instead of completion order.");
        for (var i = 10; i >= 2; i--)
        {
            Check(TakeLatest(folder) == second with { Length = i }, "Incorrect retention or undo order.");
        }

        Check(TakeLatest(folder) is null, "More than ten completed batches were retained.");
        Record(folder, first);
        Record(folder, second);
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var undo = Task.Run(() => history.UndoBatch((change, _, _) =>
        {
            Check(change == second, "Wrong record claimed.");
            claimed.SetResult();
            Check(release.Task.Wait(TimeSpan.FromSeconds(10)), "Undo held the history lock during restore.");
            return false;
        }));
        try
        {
            Check(claimed.Task.Wait(TimeSpan.FromSeconds(5)), "Undo never claimed its record.");
            Check(TakeLatest(folder) == first, "Two undos claimed the same record.");
            Record(folder, first);
        }
        finally
        {
            release.TrySetResult();
            Check(undo.GetAwaiter().GetResult(), "Failed undo lost its record.");
        }

        Check(TakeLatest(folder) == first && TakeLatest(folder) == second, "A retry displaced the newer batch.");
        Check(Directory.GetFiles(folder).Length == 0, "Undo left unexpected records.");
        Console.WriteLine("PASS  Concurrent batches, completion order, ten-batch limit, exclusive undo and retries");
    }

    private static void AlreadyUndone()
    {
        var original = Path.Combine(Input, "saved.txt");
        File.WriteAllText(original, "content");
        Run(FileAction.ModifiedFull, original);
        File.Move(Directory.GetFiles(Input, "*.txt").Single(), original);
        Run(FileAction.Undo);
        Check(Directory.GetFiles(History).Length == 0, "Already undone history was retained.");
        Console.WriteLine("PASS  External undo reconciliation");
    }

    private static void MixedHistory()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Roll")).FullName;
        var sub = Directory.CreateDirectory(Path.Combine(root, "Camera")).FullName;
        var original = Path.Combine(sub, "shot.png");
        File.WriteAllText(original, "image");
        Run(FileAction.Move, root);
        Run(FileAction.Clean, root);
        Check(!Directory.Exists(sub), "Cleanup did not remove the emptied folder.");
        Run(FileAction.Undo);
        Check(Directory.Exists(sub) && !File.Exists(original), "Cleanup undo consumed the previous move.");
        Run(FileAction.Undo);
        Check(File.ReadAllText(original) == "image", "Undo did not respect the order of the batches.");
        Console.WriteLine("PASS  Cleanup and move history restore in reverse order");
    }

    private static void ExpiredRecycleEntry()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Expired")).FullName;
        var previous = Path.Combine(folder, "prior.txt");
        File.WriteAllText(previous, "prior");
        Run(FileAction.ModifiedFull, previous);
        // Simulate one expired entry without emptying or editing the Windows Recycle Bin.
        var expired = new Change(Path.Combine(folder, "missing.txt"), Path.Combine(folder, "expired.txt"), 7, 1)
        {
            Recycled = true
        };
        Record(History, expired);
        var errors = Execute(FileAction.Undo);
        Check(errors.Count == 1 && errors[0].Contains("no longer in the Recycle Bin"), "No expired item warning.");
        Check(!File.Exists(previous), "The expired batch also undid an earlier command.");
        Run(FileAction.Undo);
        Check(File.Exists(previous) && Directory.GetFiles(History).Length == 0,
            "Expired entry blocked the earlier undo.");
        Console.WriteLine("PASS  Expired Recycle Bin entries report the missing item and allow the next undo");
    }

    private static void InvalidHistory()
    {
        var batch = Path.Combine(History, "Batch-invalid.jsonl");
        var folder = Path.Combine(Input, "must remain missing");
        var valid = JsonSerializer.Serialize(new Change(folder, null));
        foreach (var invalid in new[]
                 {
                     "{", "{}", JsonSerializer.Serialize(new Change("relative", null)),
                     JsonSerializer.Serialize(new Change(folder, "relative"))
                 })
        {
            File.WriteAllLines(batch, [invalid, valid]);
            var errors = Execute(FileAction.Undo);
            Check(errors.Count == 1 && errors[0].Contains(batch) && !Directory.Exists(folder) &&
                  File.ReadAllLines(batch).SequenceEqual([invalid, valid]),
                "Undo must validate the entire record before restoring or discarding any entry.");
        }

        Console.WriteLine("PASS  Truncated, incomplete and relative undo entries leave the whole batch untouched");
    }
}
