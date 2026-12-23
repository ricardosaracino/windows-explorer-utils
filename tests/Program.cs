using ExplorerUtils;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class Program
{
    private static readonly string
        Root = Path.Combine(AppContext.BaseDirectory, "Test-" + Guid.NewGuid().ToString("N"));

    private static readonly string History = Path.Combine(Root, "history");
    private static readonly string Input = Path.Combine(Root, "input");
    private static readonly List<OperationProgress> Updates = [];

    [STAThread]
    private static void Main()
    {
        Directory.CreateDirectory(Input);
        try
        {
            OperationLifetime();
            OperationErrors();
            ConcurrentHistory();
            RenameFormats();
            MillisecondPrecision();
            DuplicateNames();
            NormalizeExtensions();
            ExtensionCollisions();
            MoveAndRestore();
            Cleanup();
            AvoidLinks();
            AppDataTargets();
            AlreadyUndone();
            MixedHistory();
            LateCollision();
            DuplicateRules();
            DuplicateScope();
            DuplicateConfirmation();
            RecycleGuards();
            ExpiredRecycleEntry();
            if (Environment.GetCommandLineArgs().Contains("--recycle-bin"))
            {
                RecycleAndUndo();
            }

            Console.WriteLine("All Explorer Utils checks passed.");
        }
        finally
        {
            if (Path.GetDirectoryName(Root) == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) &&
                Path.GetFileName(Root).StartsWith("Test-", StringComparison.Ordinal))
            {
                Directory.Delete(Root, true);
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Run(FileAction action, params string[] paths)
    {
        var errors = Execute(action, paths);
        Check(errors.Count == 0, $"{action} failed. {string.Join(Environment.NewLine, errors)}");
        Check(Updates.Count != 0 && Updates[^1].Completed == Updates[^1].Total, "Progress was incomplete.");
    }

    private static IReadOnlyList<string> Execute(FileAction action, params string[] paths)
    {
        Updates.Clear();
        // Run the actual shell batch without pushing test files onto the user's undo stack.
        return new FileOperations(History, Updates.Add, shellUndo: false).Run(action, paths);
    }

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

    private static void RenameFormats()
    {
        string pictures = Directory.CreateDirectory(Path.Combine(Input, "Pictures")).FullName;
        string original = Path.Combine(pictures, "Summer Vacation & 海.jpg");
        string unrelated = Path.Combine(pictures, "untouched.txt");
        File.WriteAllText(original, "photo");
        File.WriteAllText(unrelated, "other");
        File.SetCreationTime(original, new DateTime(1999, 2, 3, 4, 5, 6, 123).AddTicks(4000));
        File.SetLastWriteTime(original, new DateTime(2005, 6, 7, 8, 9, 10, 567).AddTicks(8000));

        foreach (var (action, expected) in new[]
                 {
                     (FileAction.CreatedFirst, "Summer 990203040506123"),
                     (FileAction.CreatedParent, "Pictures 990203040506123"),
                     (FileAction.CreatedFull, "990203040506123"),
                     (FileAction.ModifiedFirst, "Summer 050607080910567"),
                     (FileAction.ModifiedParent, "Pictures 050607080910567"),
                     (FileAction.ModifiedFull, "050607080910567")
                 })
        {
            Run(action, original);
            string target = Directory.GetFiles(pictures, "*.jpg").Single();
            Check(Path.GetFileName(target) == $"{expected}.jpg", $"Unexpected target {target}.");
            Check(Updates[0].Description.Contains(Path.GetFileName(original)) &&
                  Updates[0].Description.Contains(Path.GetFileName(target)), "Missing live rename detail.");
            Check(File.ReadAllText(unrelated) == "other", "A file outside the selection changed.");
            Run(FileAction.Undo);
            Check(File.ReadAllText(original) == "photo", "Undo failed.");

            File.WriteAllText(target, "existing");
            Run(action, original);
            string numbered = Path.Combine(pictures, $"{expected} (1).jpg");
            Check(File.ReadAllText(numbered) == "photo" && File.ReadAllText(target) == "existing",
                $"{action} did not preserve both files on collision.");
            Run(FileAction.Undo);
            File.Delete(target);
        }

        Console.WriteLine(
            "PASS  Two-digit years in all six rename commands, collisions, selection, progress, Unicode and undo");
    }

    private static void MillisecondPrecision()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Batch")).FullName;
        var files = Enumerable.Range(0, 10).Select(i => Path.Combine(folder, $"Photo {i}.jpg")).ToArray();
        // Vary only the final millisecond digit. Extra ticks must not round up into the next millisecond.
        var created = new DateTime(2026, 12, 18, 10, 32, 23, 120).AddTicks(9000);
        var modified = new DateTime(2026, 12, 19, 11, 22, 33, 9).AddTicks(9000);
        for (int i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], Path.GetFileName(files[i]));
            File.SetCreationTime(files[i], created.AddMilliseconds(i));
            File.SetLastWriteTime(files[i], modified.AddMilliseconds(-i));
        }

        foreach (var (action, prefix, useCreation) in new[]
                 {
                     (FileAction.CreatedFirst, "Photo 261218103223", true),
                     (FileAction.CreatedParent, "Batch 261218103223", true),
                     (FileAction.CreatedFull, "261218103223", true),
                     (FileAction.ModifiedFirst, "Photo 261219112233", false),
                     (FileAction.ModifiedParent, "Batch 261219112233", false),
                     (FileAction.ModifiedFull, "261219112233", false)
                 })
        {
            Run(action, files);
            for (int i = 0; i < files.Length; i++)
            {
                int milliseconds = useCreation ? 120 + i : 9 - i;
                string target = Path.Combine(folder, $"{prefix}{milliseconds:D3}.jpg");
                Check(File.Exists(target) && File.ReadAllText(target) == Path.GetFileName(files[i]),
                    $"{action} lost millisecond precision. Expected {target}.");
                Check(File.GetCreationTime(target) == created.AddMilliseconds(i) &&
                      File.GetLastWriteTime(target) == modified.AddMilliseconds(-i), $"{action} changed a timestamp.");
            }

            Run(FileAction.Undo);
        }

        Console.WriteLine(
            "PASS  All six formats preserve every final digit, creation 120-129 ms and modified 009-000 ms");
    }

    private static void DuplicateNames()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Names")).FullName;
        var files = new[] { "a.txt", "b.txt", "c.txt" }.Select(name => Path.Combine(folder, name)).ToArray();
        for (int i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], Path.GetFileName(files[i]));
            File.SetLastWriteTime(files[i], new DateTime(2020, 1, 1, 10, 11, 12).AddTicks(i * 1000));
        }

        var existing = Path.Combine(folder, "Names 200101101112000.txt");
        File.WriteAllText(existing, "protected");
        Run(FileAction.ModifiedParent, files);
        Check(Updates[^1].Total == 3 && Updates.Any(p => p.Completed == 1), "Missing item progress.");
        Check(File.ReadAllText(existing) == "protected", "Collision overwrote a file.");
        for (int i = 0; i < files.Length; i++)
        {
            string target = Path.Combine(folder, $"Names 200101101112000 ({i + 1}).txt");
            Check(File.ReadAllText(target) == Path.GetFileName(files[i]), "Batch suffix allocation failed.");
        }

        Run(FileAction.Undo);
        Check(files.All(File.Exists), "Not all selected files were restored.");
        Console.WriteLine("PASS  Multi-selection, duplicate allocation and grouped undo");
    }

    private static void NormalizeExtensions()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Extensions")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(folder, "Do.Not.Rename")).FullName;
        string[] extensions = ["JPG", "JpEg", "jpe", "JfIf", "JIF", "jFi", "JIFF"];
        var photos = extensions.Select(ext => Path.Combine(folder, $"Photo 海.{ext}.{ext}")).ToArray();
        foreach (var photo in photos)
        {
            File.WriteAllText(photo, photo);
        }

        var created = File.GetCreationTimeUtc(photos[0]);
        var modified = File.GetLastWriteTimeUtc(photos[0]);
        string[] other = ["Backup.TAR.GZ", "Scan.JP2", "Image.GIF", "ReadMe", ".ENV", "keep.jpg", "skip.JPEG"];
        foreach (var name in other)
        {
            File.WriteAllText(Path.Combine(nested, name), name);
        }

        File.SetAttributes(Path.Combine(nested, "skip.JPEG"), FileAttributes.Hidden);
        Run(FileAction.NormalizeExtensions, photos);
        Check(Updates[^1].Total == photos.Length && Directory.GetFiles(nested).Contains(Path.Combine(nested, other[0])),
            "Normalization went outside the selection.");
        // File.Exists alone accepts either casing on Windows.
        var renamed = Directory.GetFiles(folder);
        foreach (var photo in photos)
        {
            var target = Path.ChangeExtension(photo, ".jpg");
            Check(renamed.Contains(target) && File.ReadAllText(target) == photo, $"Incorrect JPEG rename for {photo}.");
        }

        var first = Path.ChangeExtension(photos[0], ".jpg");
        Check(File.GetCreationTimeUtc(first) == created && File.GetLastWriteTimeUtc(first) == modified,
            "Timestamps changed.");
        Run(FileAction.NormalizeExtensions, folder, Path.Combine(nested, other[0]));
        string[] expected = ["Backup.TAR.gz", "Scan.jp2", "Image.gif", "ReadMe", ".ENV", "keep.jpg", "skip.JPEG"];
        Check(Updates[^1].Total == 3 &&
              Directory.GetFiles(nested).Select(Path.GetFileName).ToHashSet().SetEquals(expected),
            "Only the last extension of each eligible file should change.");
        Run(FileAction.NormalizeExtensions, folder);
        Check(Updates[^1].Total == 0 && Directory.GetFiles(History).Length == 2, "A no-op added an undo batch.");
        Run(FileAction.Undo);
        Check(Directory.GetFiles(nested).Select(Path.GetFileName).ToHashSet().SetEquals(other),
            "Undo did not restore exact extension casing.");

        var changed = Path.ChangeExtension(first, ".JpG");
        File.Move(first, changed);
        Check(Execute(FileAction.Undo).Count == 1 && Directory.GetFiles(folder).Contains(changed),
            "Undo changed a file that had been renamed again.");
        File.Move(changed, first);
        Run(FileAction.Undo);
        Check(Directory.GetFiles(folder).ToHashSet().SetEquals(photos), "Undo lost the original JPEG names.");
        Console.WriteLine(
            "PASS  JPEG variants, lowercase final extensions, selection, recursion, no-op and exact undo");
    }

    private static void ExtensionCollisions()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Extension collisions")).FullName;
        string[] names = ["Photo.JPEG", "Photo.jif", "Photo.JPG", "Photo (1).jpg"];
        var files = names.Select(name => Path.Combine(folder, name)).ToArray();
        foreach (var file in files)
        {
            File.WriteAllText(file, Path.GetFileName(file));
        }

        Run(FileAction.NormalizeExtensions, files);
        string[] expected = ["Photo (2).jpg", "Photo (3).jpg", "Photo.jpg", "Photo (1).jpg"];
        var renamed = Directory.GetFiles(folder);
        for (var i = 0; i < names.Length; i++)
        {
            var path = Path.Combine(folder, expected[i]);
            Check(renamed.Contains(path) && File.ReadAllText(path) == names[i], "JPEG collision lost a name or file.");
        }

        File.Move(Path.Combine(folder, "Photo.jpg"), files[2]);
        Run(FileAction.Undo);
        Check(Directory.GetFiles(folder).ToHashSet().SetEquals(files) && !Directory.GetFiles(History).Any(),
            "External case-only undo was not reconciled.");
        Console.WriteLine("PASS  Existing and planned .jpg collisions and external case-only undo");
    }

    private static void MoveAndRestore()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Flatten")).FullName;
        string child = Directory.CreateDirectory(Path.Combine(folder, "one", "two")).FullName;
        string original = Path.Combine(child, "Data.txt");
        string another = Path.Combine(child, "more");
        string target = Path.Combine(folder, "Data (1).txt");
        File.WriteAllText(original, "move me");
        File.WriteAllText(another, "no extension");
        File.WriteAllText(Path.Combine(folder, "data.txt"), "keep me");
        Run(FileAction.Move, folder);
        Check(File.ReadAllText(target) == "move me" && File.Exists(Path.Combine(folder, "more")), "Move failed.");
        Run(FileAction.Move, folder);
        File.WriteAllText(original, "occupied");
        Check(Execute(FileAction.Undo).Count == 1, "Undo should refuse to overwrite.");
        Check(File.ReadAllText(original) == "occupied" && File.Exists(another), "Partial restore failed.");
        File.Delete(original);
        File.Delete(another);
        Directory.Delete(child);
        var modified = File.GetLastWriteTimeUtc(target);
        File.SetLastWriteTimeUtc(target, modified.AddHours(1));
        Check(Execute(FileAction.Undo).Count == 1 && File.Exists(target), "Changed file was restored.");
        File.SetLastWriteTimeUtc(target, modified);
        Run(FileAction.Undo);
        Check(File.ReadAllText(original) == "move me", "Retry did not restore the missing parent.");
        Console.WriteLine("PASS  Flatten, no-op, partial undo, changed-file guard, missing parents and retry");
    }

    private static void Cleanup()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Clean"));
        var leaf = folder.CreateSubdirectory(@"a\b");
        var hidden = folder.CreateSubdirectory("hidden");
        hidden.Attributes |= FileAttributes.Hidden;
        var other = folder.CreateSubdirectory("other");
        var file = Path.Combine(other.FullName, "hidden.dat");
        File.WriteAllText(file, "secret");
        File.SetAttributes(file, FileAttributes.Hidden);
        Run(FileAction.Clean, folder.FullName);
        Check(!Directory.Exists(leaf.Parent!.FullName) && Directory.Exists(folder.FullName),
            "Incorrect cleanup scope.");
        Check(File.Exists(file) && Directory.Exists(hidden.FullName), "Ignored hidden content.");
        Run(FileAction.Undo);
        Check(Directory.Exists(leaf.FullName), "Undo did not restore the empty directory hierarchy.");
        Console.WriteLine("PASS  Bottom-up cleanup, hidden content, root preservation and cleanup undo");
    }

    private static void AvoidLinks()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Tree"));
        var sub = folder.CreateSubdirectory("sub");
        string original = Path.Combine(sub.FullName, "Rename.txt");
        File.WriteAllText(original, "content");
        var outside = Directory.CreateDirectory(Path.Combine(Root, "outside"));
        string untouched = Path.Combine(outside.FullName, "keep.txt");
        File.WriteAllText(untouched, "keep");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(folder.FullName, "link"), outside.FullName);
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine("SKIP  Symbolic link creation is unavailable on this computer.");
        }

        Run(FileAction.ModifiedFull, folder.FullName, original);
        Check(File.Exists(untouched) && !File.Exists(original) && Updates[^1].Total == 1, "Incorrect recursion.");
        Run(FileAction.Undo);
        Console.WriteLine("PASS  Recursive rename, overlapping selections and traversal boundaries");
    }

    private static void AppDataTargets()
    {
        const string warning = "Windows can redirect changes";
        var ordinary = Path.Combine(Root, "selection.txt");
        File.WriteAllText(ordinary, "unchanged");
        foreach (var special in new[]
                 {
                     Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData
                 })
        {
            var root = Environment.GetFolderPath(special);
            var path = Path.Combine(root, Path.GetRandomFileName());
            Check(FilePlan.IsProtected(root, History), "Recursion can enter AppData.");
            FilePlan.CheckUserPath(root + "Backup");
            var mixed = Execute(FileAction.ModifiedFull, ordinary, path);
            Check(mixed.Count == 1 && mixed[0].Contains(warning) && File.Exists(ordinary),
                "A mixed selection changed files before checking all paths.");
            foreach (var action in new[]
                     {
                         FileAction.CreatedFull, FileAction.NormalizeExtensions, FileAction.Move, FileAction.Clean,
                         FileAction.RemoveOldCreated
                     })
            {
                var errors = Execute(action, path);
                Check(errors.Count == 1 && errors[0].Contains(warning), $"{action} accepted an AppData path.");
            }

            new UndoHistory(History).RecordBatch(record => record(new Change(path, null)));
            var undo = Execute(FileAction.Undo);
            Check(undo.Count == 1 && undo[0].Contains(warning) && !Directory.Exists(path),
                "Undo recreated a potentially redirected folder.");
            File.Delete(Directory.GetFiles(History).Single());
        }

        Console.WriteLine("PASS  AppData selection, recursion, duplicate scan and undo boundaries");
    }

    private static void AlreadyUndone()
    {
        string original = Path.Combine(Input, "saved.txt");
        File.WriteAllText(original, "content");
        Run(FileAction.ModifiedFull, original);
        File.Move(Directory.GetFiles(Input, "*.txt").Single(), original);
        Run(FileAction.Undo);
        Check(!Directory.GetFiles(History).Any(), "Already undone history was retained.");
        Console.WriteLine("PASS  External undo reconciliation");
    }

    private static void MixedHistory()
    {
        string root = Directory.CreateDirectory(Path.Combine(Input, "Roll")).FullName;
        string sub = Directory.CreateDirectory(Path.Combine(root, "Camera")).FullName;
        string original = Path.Combine(sub, "shot.png");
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

    private static void LateCollision()
    {
        string root = Directory.CreateDirectory(Path.Combine(Input, "Race")).FullName;
        string original = Path.Combine(root, "File.bin");
        string destination = Path.Combine(root, "File 220304050607000.bin");
        File.WriteAllText(original, "original");
        File.SetLastWriteTime(original, new DateTime(2022, 3, 4, 5, 6, 7));
        bool created = false;
        var operation = new FileOperations(History, _ =>
        {
            if (!created)
            {
                File.WriteAllText(destination, "other app");
                created = true;
            }
        }, shellUndo: false);
        var errors = operation.Run(FileAction.ModifiedFirst, [original]);
        Check(errors.Count > 0 && File.ReadAllText(original) == "original", "A late collision moved the input.");
        Check(File.ReadAllText(destination) == "other app", "A late collision overwrote the destination.");
        Check(!Directory.GetFiles(History).Any(), "An aborted action left an undo entry.");
        Console.WriteLine("PASS  Collision after planning preserves both files");
    }

    private static void DuplicateRules()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Rules")).FullName;
        string[] names = ["a.jpg", "b.txt", "c", "d.png"];
        int[] created = [2, 0, 3, 1];
        int[] modified = [3, 1, 2, 0];
        var time = new DateTime(2024, 3, 10, 6, 30, 0, DateTimeKind.Utc);
        byte[] bytes = new byte[100_000];
        for (int i = 0; i < names.Length; i++)
        {
            string path = Path.Combine(folder, names[i]);
            File.WriteAllBytes(path, bytes);
            File.SetCreationTimeUtc(path, time.AddHours(created[i]));
            File.SetLastWriteTimeUtc(path, time.AddHours(modified[i]));
        }

        bytes[^1] = 1;
        File.WriteAllBytes(Path.Combine(folder, "different.jpg"), bytes);
        foreach (string name in new[] { "Zulu", "apple" })
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, "tie");
            File.SetCreationTimeUtc(path, time);
            File.SetLastWriteTimeUtc(path, time);
        }

        foreach (var (action, keep) in new[]
                 {
                     (FileAction.RemoveNewCreated, "b.txt"),
                     (FileAction.RemoveOldCreated, "c"),
                     (FileAction.RemoveNewModified, "d.png"),
                     (FileAction.RemoveOldModified, "a.jpg")
                 })
        {
            Updates.Clear();
            var finder = new DuplicateFinder(History, Updates.Add, (_, ex) => throw ex, default);
            var (summary, changes) = finder.Scan(DuplicateRule.For(action)!, [folder]);
            Check(summary is { Scanned: 7, Skipped: 0, Copies: 4, Groups: 2, Bytes: 300003 },
                $"Wrong counts for {action}.");
            Check(Updates[^1] is { Completed: 7, Total: 7, DuplicatesFound: 4 }, "Wrong final scan counts.");
            Check(Updates[^1].Description == Updates[^2].Description &&
                  Updates[^1].Description.StartsWith("Checking file “"), "Completion replaced the last filename.");
            Check(Updates.Any(p => p.DuplicatesFound > 0 && p.DuplicatesFound < 4 && p.Completed < p.Total),
                "Missing live duplicate count.");
            Check(Updates.Any(p => p.Description == "Checking file “a.jpg”"), "Missing current filename.");
            var remove = changes.Select(c => Path.GetFileName(c.OriginalPath)).ToHashSet();
            Check(remove.SetEquals(names.Except([keep]).Append("Zulu")), $"Incorrect files for {action}.");
            Check(Directory.GetFiles(folder).Length == 7, "Planning changed the folder.");
        }

        Console.WriteLine(
            "PASS  Four duplicate rules, timestamp ties, equal sizes, different names and multi-block files");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newPath, string existingPath, nint security);

    private static void DuplicateScope()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Scope")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(folder, "nested")).FullName;
        Updates.Clear();
        var finder = new DuplicateFinder(History, Updates.Add, (_, ex) => throw ex, default);
        finder.Scan(DuplicateRule.For(FileAction.RemoveOldCreated)!, [folder]);
        Check(Updates[^1] is { Description: "No files to check.", Completed: 0, Total: 0, DuplicatesFound: 0 },
            "Wrong final progress for an empty folder.");
        string file = Path.Combine(folder, "file");
        File.WriteAllText(file, "same");
        File.WriteAllText(Path.Combine(nested, "inside"), "same");
        File.WriteAllText(Path.Combine(nested, "copy"), "same");
        File.WriteAllText(Path.Combine(folder, "empty"), "");
        File.WriteAllText(Path.Combine(folder, "blank"), "");
        foreach (var attr in new[] { FileAttributes.Hidden, FileAttributes.System })
        {
            string path = Path.Combine(folder, attr.ToString());
            File.WriteAllText(path, "same");
            File.SetAttributes(path, attr);
        }

        string linked = Path.Combine(folder, "linked");
        File.WriteAllText(linked, "same");
        Check(CreateHardLink(Path.Combine(folder, "second-link"), linked, 0), "Unable to make a test hard link.");
        int reviews = 0;
        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = result =>
            {
                reviews++;
                Check(result is { Scanned: 1, Skipped: 6, Copies: 0, Groups: 0, Bytes: 0 }, "Wrong no-match summary.");
                return true;
            }
        };
        var errors = operation.Run(FileAction.RemoveNewModified, [folder]);
        Check(errors.Count == 0 && reviews == 1, "Zero results must be shown once. " + string.Join(" ", errors));
        Check(Directory.GetFiles(nested).Length == 2 && Directory.GetFiles(folder).Length == 7,
            "Excluded files changed.");
        Check(Execute(FileAction.RemoveOldCreated, folder, nested).Count != 0, "Multiple folders accepted.");
        Check(Execute(FileAction.RemoveNewModified, file).Count != 0, "Individual file accepted.");
        Check(Execute(FileAction.RemoveOldCreated, History).Count != 0, "Undo history folder accepted.");
        Check(Execute(FileAction.RemoveNewModified, AppContext.BaseDirectory).Count != 0, "App folder accepted.");
        Check(!Directory.GetFiles(History).Any(), "An empty scan left undo history.");
        string unique = Path.Combine(folder, "unique.bin");
        File.WriteAllText(unique, "a unique length");
        Run(FileAction.RemoveOldCreated, folder);
        Check(Updates.Any(p => p.Description == "Checking file “unique.bin”" && p.DuplicatesFound == 0),
            "A file with a unique size had no progress update.");
        Console.WriteLine("PASS  Non-recursive folder scan, exclusions, hard links and zero-result confirmation");
    }

    private static void DuplicateConfirmation()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Review")).FullName;
        string first = Path.Combine(folder, "a");
        string second = Path.Combine(folder, "b");
        File.WriteAllText(first, "copy");
        File.WriteAllText(second, "copy");
        var time = File.GetLastWriteTimeUtc(first);
        File.SetLastWriteTimeUtc(second, time);
        int reviews = 0;
        var declined = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = result =>
            {
                reviews++;
                Check(result.Copies == 1 && result.Groups == 1 && result.Bytes == 4, "Unexpected review counts.");
                return false;
            }
        };
        Check(declined.Run(FileAction.RemoveNewModified, [folder]).Count == 0 && reviews == 1, "Review not shown.");
        Run(FileAction.RemoveOldModified, folder);
        Check(File.Exists(first) && File.Exists(second), "A file was recycled without approval.");

        using var cancel = new CancellationTokenSource();
        var cancelled = new FileOperations(History, _ => cancel.Cancel(), shellUndo: false)
        {
            ScanCancellation = cancel.Token,
            ConfirmDuplicates = _ => throw new Exception("A cancelled scan requested approval.")
        };
        Check(cancelled.Run(FileAction.RemoveOldCreated, [folder]).Count == 0, "Cancellation raised an error.");

        foreach (string path in new[] { first, second })
        {
            var changed = new FileOperations(History, Updates.Add, shellUndo: false)
            {
                ConfirmDuplicates = _ =>
                {
                    File.WriteAllText(path, "edit");
                    File.SetLastWriteTimeUtc(path, time);
                    return true;
                }
            };
            var errors = changed.Run(FileAction.RemoveNewModified, [folder]);
            Check(errors.Any(e => e.Contains("different contents")) && File.Exists(first) && File.Exists(second),
                "The final byte comparison did not reject a changed pair. " + string.Join(" ", errors));
            File.WriteAllText(path, "copy");
            File.SetLastWriteTimeUtc(path, time);
        }

        Check(!Directory.GetFiles(History).Any(), "An unconfirmed or failed removal left undo history.");
        Console.WriteLine(
            "PASS  Declined and cancelled scans, missing approval and changed content with unchanged timestamps");
    }

    private static void RecycleGuards()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Guards")).FullName;
        File.WriteAllText(Path.Combine(folder, "first"), "same");
        File.WriteAllText(Path.Combine(folder, "second"), "same");
        var finder = new DuplicateFinder(History, Updates.Add, (_, ex) => throw ex, default);
        var change = finder.Scan(DuplicateRule.For(FileAction.RemoveNewModified)!, [folder]).Changes.Single();
        string keep = change.Duplicate!.Keep.Path;
        const uint recycle = ShellInterop.DeleteRecycleIfPossible;
        var failures = new List<Exception>();

        // Drive the callbacks directly so a regression can never permanently delete a test file.
        ShellBatch.ItemProgress CreateSink() => new(change, _ => { }, _ => throw new Exception("Unexpected deletion."),
            (_, ex) => failures.Add(ex));

        using (var sink = CreateSink())
        {
            try
            {
                sink.PreDeleteItem(0, 0);
                throw new InvalidOperationException("Permanent deletion was allowed.");
            }
            catch (IOException)
            {
                Check(failures.Single().Message.Contains("Recycle Bin"), "Missing permanent deletion warning.");
            }
        }

        string renamed = Path.Combine(folder, "renamed");
        File.Move(keep, renamed);
        var failurePath = "";
        using (var sink = new ShellBatch.ItemProgress(change, _ => { },
                   _ => throw new Exception("Unexpected deletion."),
                   (path, _) => failurePath = path))
        {
            try
            {
                sink.PreDeleteItem(recycle, 0);
                throw new InvalidOperationException("A renamed keeper allowed recycling.");
            }
            catch (FileNotFoundException)
            {
                Check(failurePath == keep, "The failed recheck reported the wrong path.");
            }
        }

        File.Move(renamed, keep);
        foreach (bool aborted in new[] { false, true })
        {
            using (var sink = CreateSink())
            {
                sink.PreDeleteItem(recycle, 0);
                try
                {
                    using var writer = File.OpenWrite(keep);
                    throw new InvalidOperationException("The retained copy was writable during recycling.");
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) == 32)
                {
                } // ERROR_SHARING_VIOLATION

                if (!aborted)
                {
                    sink.PostDeleteItem(recycle, 0, 0, 0);
                    using var released = File.OpenWrite(keep);
                }
            }

            using var writable = File.OpenWrite(keep);
        }

        File.SetAttributes(change.OriginalPath, FileAttributes.Offline);
        try
        {
            using var sink = CreateSink();
            sink.PreDeleteItem(recycle, 0);
            throw new InvalidOperationException("A file that went offline after review was accepted.");
        }
        catch (IOException ex) when (ex.Message.Contains("offline"))
        {
        }
        finally
        {
            File.SetAttributes(change.OriginalPath, FileAttributes.Normal);
        }

        Check(File.ReadAllText(keep) == "same" && File.ReadAllText(change.OriginalPath) == "same", "Pair changed.");
        Console.WriteLine(
            "PASS  Permanent deletion refused, retained copy locked and released, offline change rejected");
    }

    private static void ExpiredRecycleEntry()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Expired")).FullName;
        string previous = Path.Combine(folder, "prior.txt");
        File.WriteAllText(previous, "prior");
        Run(FileAction.ModifiedFull, previous);
        // Simulate one expired entry without emptying or editing the Windows Recycle Bin.
        var expired = new Change(Path.Combine(folder, "missing.txt"), Path.Combine(folder, "expired.txt"), 7, 1)
        {
            Recycled = true
        };
        new UndoHistory(History).RecordBatch(record => record(expired));
        var errors = Execute(FileAction.Undo);
        Check(errors.Count == 1 && errors[0].Contains("no longer in the Recycle Bin"), "No expired item warning.");
        Check(!File.Exists(previous), "The expired batch also undid an earlier command.");
        Run(FileAction.Undo);
        Check(File.Exists(previous) && !Directory.GetFiles(History).Any(), "Expired entry blocked the earlier undo.");
        Console.WriteLine("PASS  Expired Recycle Bin entries report the missing item and allow the next undo");
    }

    private static void RecycleAndUndo()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Recycle")).FullName;
        string[] files = new[] { "a.txt", "b.txt", "c & 海.txt" }.Select(name => Path.Combine(folder, name)).ToArray();
        var time = DateTime.UtcNow.AddMinutes(-5);
        for (int i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], "recycle test");
            File.SetLastWriteTimeUtc(files[i], time.AddSeconds(i));
        }

        var operation = new FileOperations(History, Updates.Add, shellUndo: false) { ConfirmDuplicates = _ => true };
        var errors = operation.Run(FileAction.RemoveNewModified, [folder]);
        Check(errors.Count == 0, "Recycle failed. " + string.Join(" ", errors));
        Check(Directory.GetFileSystemEntries(folder).SequenceEqual([files[0]]),
            "Extra files or folders after recycling.");
        var history = Directory.GetFiles(History).Single();
        var entries = File.ReadAllLines(history).Select(line => JsonSerializer.Deserialize<Change>(line)!).ToArray();
        Check(entries.Length == 2 && entries.All(c => c.Recycled && File.Exists(c.NewPath)),
            "Missing Recycle Bin items.");
        Check(Updates[^1] is { Completed: 2, Total: 2 }, "Wrong Recycle Bin result.");
        File.WriteAllText(files[1], "occupied");
        Check(Execute(FileAction.Undo).Count == 1 && File.ReadAllText(files[1]) == "occupied",
            "Undo overwrote an original.");
        Check(File.Exists(files[2]) && File.ReadAllLines(history).Length == 1,
            "Partial restore did not save only failures.");
        File.Delete(files[1]);
        Run(FileAction.Undo);
        Check(files.All(path => File.ReadAllText(path) == "recycle test"), "Failed to restore an item from the bin.");
        Check(!Directory.GetFiles(History).Any() && entries.All(c => !File.Exists(c.NewPath)),
            "Restore did not finish.");
        Console.WriteLine("PASS  Windows Recycle Bin, retained copy, partial undo, name conflict and retry");
    }
}
