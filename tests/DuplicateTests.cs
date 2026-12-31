using System.Runtime.InteropServices;

namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static void DuplicateRules()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Rules")).FullName;
        string[] names = ["a.jpg", "b.txt", "c", "d.png"];
        int[] created = [2, 0, 3, 1];
        int[] modified = [3, 1, 2, 0];
        var time = new DateTime(2024, 3, 10, 6, 30, 0, DateTimeKind.Utc);
        var bytes = new byte[100_000];
        for (var i = 0; i < names.Length; i++)
        {
            var path = Path.Combine(folder, names[i]);
            File.WriteAllBytes(path, bytes);
            File.SetCreationTimeUtc(path, time.AddHours(created[i]));
            File.SetLastWriteTimeUtc(path, time.AddHours(modified[i]));
        }

        bytes[^1] = 1;
        File.WriteAllBytes(Path.Combine(folder, "different.jpg"), bytes);
        foreach (var name in new[] { "Zulu", "apple" })
        {
            var path = Path.Combine(folder, name);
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
            var finder = CreateFinder();
            var (summary, changes) = finder.Scan(DuplicateRule.For(action)!, [folder]);
            Check(summary is { Scanned: 7, Skipped: 0, Copies: 4, Groups: 2, Bytes: 300003 },
                $"Wrong counts for {action}.");
            Check(Updates[^1] is { Completed: 7, Total: 7, DuplicatesFound: 4, DuplicateBytes: 300003 },
                "Wrong final duplicate count or size.");
            Check(Updates[^1].Description == Updates[^2].Description &&
                  Updates[^1].Description.StartsWith("Checking file “"), "Completion replaced the last filename.");
            Check(Updates.Any(p => p.DuplicatesFound is > 0 and < 4 && p.DuplicateBytes is > 0 and < 300003 &&
                                   p.Completed < p.Total), "Missing live duplicate count or size.");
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
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Scope")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(folder, "nested")).FullName;
        Updates.Clear();
        var finder = CreateFinder();
        finder.Scan(DuplicateRule.For(FileAction.RemoveOldCreated)!, [folder]);
        Check(Updates[^1] is { Description: "No files to check.", Completed: 0, Total: 0, DuplicatesFound: 0 },
            "Wrong final progress for an empty folder.");
        var file = Path.Combine(folder, "file");
        File.WriteAllText(file, "same");
        File.WriteAllText(Path.Combine(folder, "empty"), "");
        File.WriteAllText(Path.Combine(folder, "blank"), "");
        foreach (var attr in new[] { FileAttributes.Hidden, FileAttributes.System })
        {
            var path = Path.Combine(folder, attr.ToString());
            File.WriteAllText(path, "same");
            File.SetAttributes(path, attr);
        }

        var linked = Path.Combine(folder, "linked");
        File.WriteAllText(linked, "same");
        Check(CreateHardLink(Path.Combine(folder, "second-link"), linked, 0), "Unable to make a test hard link.");
        var reviews = 0;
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
        Check(Directory.GetFiles(folder).Length == 7, "Excluded files changed.");

        File.WriteAllText(Path.Combine(nested, "inside"), "same");
        File.WriteAllText(Path.Combine(nested, "copy"), "same");
        var hidden = Directory.CreateDirectory(Path.Combine(folder, "private"));
        hidden.Attributes |= FileAttributes.Hidden;
        File.WriteAllText(Path.Combine(hidden.FullName, "ignore.bin"), "same");
        var rule = DuplicateRule.For(FileAction.RemoveOldCreated)!;
        foreach (var paths in new[] { new[] { folder }, new[] { folder, nested, folder }, new[] { nested, folder } })
        {
            var (summary, changes) = finder.Scan(rule, paths);
            Check(summary is { Scanned: 3, Skipped: 6, Copies: 2, Groups: 1, Bytes: 8 },
                "Recursive scan must visit each eligible file once and skip hidden subtrees.");
            Check(changes.Select(c => c.OriginalPath).Distinct().Count() == 2 &&
                  changes.All(c => c.Duplicate!.Keep.Path != c.OriginalPath), "Invalid overlapping selection.");
        }

        Check(Execute(FileAction.RemoveOldCreated, folder, file).Count != 0, "Mixed selection accepted.");
        Check(Execute(FileAction.RemoveNewModified, file).Count != 0, "Individual file accepted.");
        Check(Execute(FileAction.RemoveOldCreated, History).Count != 0, "Undo history folder accepted.");
        Check(Execute(FileAction.RemoveNewModified, AppContext.BaseDirectory).Count != 0, "App folder accepted.");
        Check(Directory.GetFiles(History).Length == 0, "An empty scan left undo history.");
        File.Delete(Path.Combine(nested, "inside"));
        File.Delete(Path.Combine(nested, "copy"));
        var unique = Path.Combine(folder, "unique.bin");
        File.WriteAllText(unique, "a unique length");
        Run(FileAction.RemoveOldCreated, folder);
        Check(Updates.Any(p => p.Description == "Checking file “unique.bin”" && p.DuplicatesFound == 0),
            "A file with a unique size had no progress update.");
        Console.WriteLine(
            "PASS  Recursive scan, overlapping roots, exclusions, hard links and zero-result confirmation");
    }

    private static void ComparePairs()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Pairs")).FullName;
        var left = Path.Combine(folder, "first.bin");
        var right = Path.Combine(folder, "second.bin");
        var data = new byte[100_000];
        File.WriteAllBytes(left, data);
        var finder = CreateFinder();
        var rule = DuplicateRule.For(FileAction.RemoveOldModified)!;
        foreach (var index in new[] { 0, data.Length - 1 })
        {
            data[index] = 1;
            File.WriteAllBytes(right, data);
            Check(finder.Scan(rule, [folder]).Summary is { Scanned: 2, Copies: 0, Skipped: 0 },
                "Different bytes in a two-file size group must rule out the match without a scan error.");
            data[index] = 0;
        }

        File.WriteAllBytes(right, data);
        Check(finder.Scan(rule, [folder]).Summary is { Scanned: 2, Copies: 1, Bytes: 100_000 },
            "Identical multi-block files were not recognized.");
        Console.WriteLine("PASS  Direct comparison for pairs, including first and last byte differences");
    }

    private static void MultipleDuplicateFolders()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Multiple folders"));
        var left = root.CreateSubdirectory("A folder").FullName;
        var right = root.CreateSubdirectory("B 海").FullName;
        var a = Path.Combine(left, "same.bin");
        var b = Path.Combine(Directory.CreateDirectory(Path.Combine(right, "one", "two")).FullName, "same.bin");
        var time = new DateTime(2024, 3, 10, 6, 30, 0, DateTimeKind.Utc);
        File.WriteAllText(a, "same");
        File.WriteAllText(b, "same");
        File.SetCreationTimeUtc(a, time);
        File.SetCreationTimeUtc(b, time.AddDays(1));
        File.SetLastWriteTimeUtc(a, time.AddDays(3));
        File.SetLastWriteTimeUtc(b, time.AddDays(2));
        var finder = CreateFinder();

        foreach (var (action, keep) in new[]
                 {
                     (FileAction.RemoveNewCreated, a),
                     (FileAction.RemoveOldCreated, b),
                     (FileAction.RemoveNewModified, b),
                     (FileAction.RemoveOldModified, a)
                 })
        {
            var (summary, changes) = finder.Scan(DuplicateRule.For(action)!,
                [right, left, left + Path.DirectorySeparatorChar]);
            Check(summary is { FolderCount: 2, Scanned: 2, Copies: 1, Groups: 1, Bytes: 4 },
                $"Wrong combined scan for {action}.");
            Check(changes.Single().Duplicate!.Keep.Path == keep && changes.Single().OriginalPath == (keep == a ? b : a),
                $"Wrong retained file for {action}.");
            Check(Updates[^1] is { Completed: 2, Total: 2, DuplicatesFound: 1 }, "Expected combined progress.");
        }

        File.SetLastWriteTimeUtc(a, time);
        File.SetLastWriteTimeUtc(b, time);
        var rule = DuplicateRule.For(FileAction.RemoveNewModified)!;
        foreach (var paths in new[] { new[] { left, right }, new[] { right, left } })
        {
            Check(finder.Scan(rule, paths).Changes.Single().Duplicate!.Keep.Path == a,
                "A timestamp and filename tie must use the full path.");
        }

        var reviews = 0;
        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = result =>
            {
                reviews++;
                Check(result is { FolderCount: 2, Copies: 1, Bytes: 4 }, "Review must cover both folders.");
                return false;
            }
        };
        var errors = operation.Run(FileAction.RemoveOldModified, [left, right]);
        Check(errors.Count == 0 && reviews == 1 && File.Exists(a) && File.Exists(b), "Declining changed files.");
        var invalid = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = _ =>
            {
                reviews++;
                return false;
            }
        };
        Check(invalid.Run(FileAction.RemoveOldModified, [left, right, a]).Count > 0 && reviews == 1,
            "An invalid selection must be rejected before review.");
        Check(Execute(FileAction.RemoveOldModified, left, Path.Combine(right, "missing")).Count > 0,
            "A missing root must abort the entire selection.");
        var protectedTree = CreateFinder(right);
        Check(protectedTree.Scan(rule, [root.FullName]).Summary is { Scanned: 1, Copies: 0 },
            "Recursion entered a protected directory.");
        using var cancel = new CancellationTokenSource();
        var cancelled = CancelScan(cancel, p => p.Total == 2);
        Check(cancelled.Run(FileAction.RemoveOldModified, [left, right]).Count == 0 &&
              cancel.IsCancellationRequested && reviews == 1 && File.Exists(a) && File.Exists(b),
            "Cancelled recursive review changed files or asked for confirmation.");
        Check(Execute(FileAction.Move, left, right).Count > 0 && Execute(FileAction.Clean, left, right).Count > 0,
            "Move and empty-folder cleanup must still require a single root.");
        Check(Directory.GetFiles(History).Length == 0, "Declined or invalid selections created undo history.");
        Console.WriteLine("PASS  Cross-folder duplicate rules, aliases, ties, scope and one combined review");
    }

    private static FileOperations CancelScan(CancellationTokenSource cancel, Func<OperationProgress, bool> when) =>
        new(History, progress =>
        {
            if (when(progress))
            {
                cancel.Cancel();
            }
        }, shellUndo: false)
        {
            ScanCancellation = cancel.Token,
            ConfirmDuplicates = _ => throw new InvalidOperationException("A cancelled scan requested approval.")
        };

    private static void ScanProgress()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Scan progress"));
        var left = root.CreateSubdirectory("Left").FullName;
        var right = root.CreateSubdirectory("Right").FullName;
        var unique = Path.Combine(left, "locked.bin");
        File.WriteAllText(unique, "only file this size");
        File.WriteAllText(Path.Combine(left, "one"), "same");
        File.WriteAllText(Path.Combine(right, "two"), "same");
        Updates.Clear();
        using (File.Open(unique, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var finder = CreateFinder();
            var scan = finder.Scan(DuplicateRule.For(FileAction.RemoveOldModified)!, [left, right]);
            Check(scan.Summary is { Scanned: 3, Copies: 1, Skipped: 0 },
                "A unique file size should be ruled out without opening the file.");
        }

        Check(Updates[0] is { Total: 0, ScanCounts: not null } &&
              Updates[^1] is { Completed: 3, Total: 3, DuplicatesFound: 1 },
            "Duplicate discovery must report counts before file comparison progress.");
        Updates.Clear();
        var reviewed = false;
        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ReviewFiles = (scan, _) =>
            {
                reviewed = true;
                Check(scan.Files.Count == 3 && Updates[0] is { Total: 0, ScanCounts: not null } &&
                      Updates.Any(p => p is { Completed: 0, Total: 3 }) &&
                      Updates[^1] is { Completed: 3, Total: 3 }, "Missing Free up space scan progress.");
                return null;
            }
        };
        Check(operation.Run(FileAction.FreeUpSpace, [left, right]).Count == 0 && reviewed,
            "Free up space did not complete the scan.");
        Console.WriteLine(
            "PASS  Live folder counts, file progress and duplicate size filtering without opening unique files");
    }

    private static void DuplicateConfirmation()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Review")).FullName;
        var first = Path.Combine(folder, "a");
        var second = Path.Combine(folder, "b");
        File.WriteAllText(first, "copy");
        File.WriteAllText(second, "copy");
        var time = File.GetLastWriteTimeUtc(first);
        File.SetLastWriteTimeUtc(second, time);
        var reviews = 0;
        var declined = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = result =>
            {
                reviews++;
                Check(result is { Copies: 1, Groups: 1, Bytes: 4 }, "Unexpected review counts.");
                return false;
            }
        };
        Check(declined.Run(FileAction.RemoveNewModified, [folder]).Count == 0 && reviews == 1, "Review not shown.");
        Run(FileAction.RemoveOldModified, folder);
        Check(File.Exists(first) && File.Exists(second), "A file was recycled without approval.");

        using var cancel = new CancellationTokenSource();
        var cancelled = CancelScan(cancel, _ => true);
        Check(cancelled.Run(FileAction.RemoveOldCreated, [folder]).Count == 0, "Cancellation raised an error.");

        foreach (var path in new[] { first, second })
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
            Check(Updates[^1] is { Completed: 0, Total: 1, DuplicateBytes: 0 },
                "A rejected duplicate contributed to the recycled size.");
            File.WriteAllText(path, "copy");
            File.SetLastWriteTimeUtc(path, time);
        }

        Check(Directory.GetFiles(History).Length == 0, "An unconfirmed or failed removal left undo history.");
        Console.WriteLine(
            "PASS  Declined and cancelled scans, missing approval and changed content with unchanged timestamps");
    }

    private static void RecycleGuards()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Guards")).FullName;
        File.WriteAllText(Path.Combine(folder, "first"), "same");
        File.WriteAllText(Path.Combine(folder, "second"), "same");
        var finder = CreateFinder();
        var change = finder.Scan(DuplicateRule.For(FileAction.RemoveNewModified)!, [folder]).Changes.Single();
        var keep = change.Duplicate!.Keep.Path;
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

        var renamed = Path.Combine(folder, "renamed");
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
        foreach (var aborted in new[] { false, true })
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

    private static void RecycleAcrossFolders()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Recycle across folders"));
        var files = new[] { "A", "B", "C" }
            .Select(name => Path.Combine(root.CreateSubdirectory(Path.Combine(name, "nested")).FullName, "copy.txt"))
            .ToArray();
        var time = DateTime.UtcNow.AddMinutes(-5);
        for (var i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], "cross-folder test");
            File.SetLastWriteTimeUtc(files[i], time.AddSeconds(i));
        }

        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ConfirmDuplicates = summary => summary is { FolderCount: 3, Copies: 2, Groups: 1 }
        };
        var folders = root.GetDirectories().Select(directory => directory.FullName).ToArray();
        var errors = operation.Run(FileAction.RemoveNewModified, folders);
        Check(errors.Count == 0 && File.Exists(files[0]) && !File.Exists(files[1]) && !File.Exists(files[2]),
            "Expected one retained copy across three folders. " + string.Join(" ", errors));
        Check(Directory.GetFiles(History).Length == 1, "Expected a single undo batch.");
        Run(FileAction.Undo);
        Check(
            files.All(path => File.ReadAllText(path) == "cross-folder test") && Directory.GetFiles(History).Length == 0,
            "Undo did not restore the original folders in one batch.");
        Console.WriteLine("PASS  Recycle across folders and restore with one undo");
    }

    private static void RecycleAndUndo()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Recycle")).FullName;
        var files = new[] { "a.txt", "b.txt", "c & 海.txt" }.Select(name => Path.Combine(folder, name)).ToArray();
        var time = DateTime.UtcNow.AddMinutes(-5);
        for (var i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], "recycle test");
            File.SetLastWriteTimeUtc(files[i], time.AddSeconds(i));
        }

        Updates.Clear();
        var operation = new FileOperations(History, Updates.Add, shellUndo: false) { ConfirmDuplicates = _ => true };
        var errors = operation.Run(FileAction.RemoveNewModified, [folder]);
        Check(errors.Count == 0, "Recycle failed. " + string.Join(" ", errors));
        Check(Directory.GetFileSystemEntries(folder).SequenceEqual([files[0]]),
            "Extra files or folders after recycling.");
        var history = Directory.GetFiles(History).Single();
        var entries = ReadBatch(history);
        Check(entries.Length == 2 && entries.All(c => c.Recycled && File.Exists(c.NewPath)),
            "Missing Recycle Bin items.");
        var length = new FileInfo(files[0]).Length;
        Check(Updates.Any(p => p is { Completed: 1, Total: 2 } && p.DuplicateBytes == length) &&
              Updates[^1] is { Completed: 2, Total: 2 } && Updates[^1].DuplicateBytes == 2 * length,
            "The recycled size must count only copies that Windows has recycled.");
        File.WriteAllText(files[1], "occupied");
        Check(Execute(FileAction.Undo).Count == 1 && File.ReadAllText(files[1]) == "occupied",
            "Undo overwrote an original.");
        Check(File.Exists(files[2]) && File.ReadAllLines(history).Length == 1,
            "Partial restore did not save only failures.");
        File.Delete(files[1]);
        Run(FileAction.Undo);
        Check(files.All(path => File.ReadAllText(path) == "recycle test"), "Failed to restore an item from the bin.");
        Check(Directory.GetFiles(History).Length == 0 && entries.All(c => !File.Exists(c.NewPath)),
            "Restore did not finish.");
        Console.WriteLine("PASS  Windows Recycle Bin, retained copy, partial undo, name conflict and retry");
    }
}
