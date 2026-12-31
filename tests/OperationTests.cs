namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static OperationStatus StartScan(string folder, out Task scan)
    {
        var status = new OperationStatus();
        var operation = new FileOperations(History, status.Report, shellUndo: false)
        {
            ConfirmDuplicates = status.ConfirmDuplicates
        };
        scan = Task.Run(() => status.Finish(operation.Run(FileAction.RemoveOldCreated, [folder])));
        return status;
    }

    private static void OperationLifetime()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "OperationLifetime")).FullName;
        var first = Path.Combine(folder, "one.TXT");
        var second = Path.Combine(folder, "two.TXT");
        File.WriteAllText(first, "unique");

        var empty = StartScan(folder, out var noMatches);
        try
        {
            Check(noMatches.Wait(TimeSpan.FromSeconds(5)), "A scan with no duplicates waited for Close.");
            Check(empty is { Finished: true, Failed: false, Review.Copies: 0 }, "Unexpected scan result.");
            Check(empty.Progress is { Completed: 1, Total: 1, DuplicatesFound: 0 }, "Lost the final scan counts.");
        }
        finally
        {
            empty.Decision.TrySetResult(false);
        }

        File.Copy(first, second);
        var review = StartScan(folder, out var pending);
        try
        {
            Check(SpinWait.SpinUntil(() => review.Review != null, TimeSpan.FromSeconds(5)), "Missing review.");
            Run(FileAction.NormalizeExtensions, first);
            Check(!pending.IsCompleted && review.Review is { Copies: 1 }, "The other command closed the review.");
            Check(Directory.GetFiles(folder).Contains(Path.ChangeExtension(first, "txt")), "Rename did not run.");
            Run(FileAction.Undo);
            Check(Directory.GetFiles(folder).Contains(first), "Could not undo while reviewing duplicates.");
        }
        finally
        {
            review.Decision.TrySetResult(false);
            Check(pending.Wait(TimeSpan.FromSeconds(5)), "Cancelled review did not finish.");
        }

        Check(!review.Failed && Directory.GetFiles(History).Length == 0, "A declined review added undo history.");
        Console.WriteLine("PASS  Rename and undo during duplicate review, zero-result completion and cancellation");
    }

    private static void OperationErrors()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "OperationErrors")).FullName;
        var missing = Enumerable.Range(1, 7).Select(i => Path.Combine(folder, $"missing {i}.zip")).ToArray();
        var status = new OperationStatus();
        Check(status is { Finished: false, Failed: false }, "An operation started with a result.");
        status.Finish(
            new FileOperations(History, status.Report, shellUndo: false).Run(FileAction.CreatedFirst, missing));
        Check(status is { Finished: true, Failed: true, Errors.Count: 7 }, "Lost errors after the first five.");
        Check(missing.All(path => status.Errors.Any(error => error.StartsWith(path + Environment.NewLine))),
            "Missing paths were lost.");

        // Rename a candidate after enumeration, before the scanner has opened it.
        var files = Enumerable.Range(1, 3).Select(i => Path.Combine(folder, $"copy {i}.txt")).ToArray();
        foreach (var file in files)
        {
            File.WriteAllText(file, "same");
        }

        var renamed = false;
        var scan = new OperationStatus();
        var operation = new FileOperations(History, progress =>
        {
            scan.Report(progress);
            if (renamed || progress.Total != files.Length)
            {
                return;
            }

            renamed = true;
            Run(FileAction.CreatedFull, files[0]);
        }, shellUndo: false)
        {
            ConfirmDuplicates = scan.ConfirmDuplicates
        };
        scan.Decision.SetResult(false);
        scan.Finish(operation.Run(FileAction.RemoveNewModified, [folder]));
        Check(renamed && scan.Review is { Copies: 1, Errors.Count: 1 } review &&
              review.Errors.Single().Contains(files[0]) && review.Errors.SequenceEqual(scan.Errors),
            "The duplicate review lost a renamed candidate or a valid match.");
        Check(Directory.GetFiles(folder).Length == 3 && !File.Exists(files[0]), "The scan changed a file.");
        Run(FileAction.Undo);
        Check(files.All(File.Exists), "The scan interfered with undoing the rename.");

        // A stored match can disappear between hashing the keeper and comparing the next file.
        File.Delete(files[2]);
        File.SetLastWriteTimeUtc(files[1], File.GetLastWriteTimeUtc(files[0]));
        var moved = Path.Combine(folder, "moved.txt");
        var noMatches = new OperationStatus();
        var rescan = new FileOperations(History, progress =>
        {
            noMatches.Report(progress);
            if (progress is { Completed: 1, Total: 2 })
            {
                File.Move(files[0], moved);
            }
        }, shellUndo: false)
        {
            ConfirmDuplicates = noMatches.ConfirmDuplicates
        };
        noMatches.Decision.SetResult(false);
        noMatches.Finish(rescan.Run(FileAction.RemoveNewModified, [folder]));
        Check(noMatches.Review is { Copies: 0, Errors.Count: 1 } && noMatches.Errors.Single().StartsWith(files[0]) &&
              File.Exists(moved) && File.Exists(files[1]), "A missing keeper was reported against the other file.");
        Console.WriteLine("PASS  All error paths retained and a mid-scan rename reported during duplicate review");
    }
}
