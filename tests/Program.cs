using ExplorerUtils;

internal static class Program
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Test-" + Guid.NewGuid().ToString("N"));
    private static readonly string History = Path.Combine(Root, "history");
    private static readonly string Input = Path.Combine(Root, "input");
    private static readonly List<OperationProgress> Updates = [];

    [STAThread]
    private static void Main()
    {
        Directory.CreateDirectory(Input);
        try
        {
            RenameFormats();
            DuplicateNames();
            MoveAndRestore();
            Cleanup();
            AvoidLinks();
            AlreadyUndone();
            MixedHistory();
            LateCollision();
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

    private static void RenameFormats()
    {
        string pictures = Directory.CreateDirectory(Path.Combine(Input, "Pictures")).FullName;
        string original = Path.Combine(pictures, "Summer Vacation & 海.jpg");
        string unrelated = Path.Combine(pictures, "untouched.txt");
        File.WriteAllText(original, "photo");
        File.WriteAllText(unrelated, "other");
        File.SetCreationTime(original, new DateTime(2021, 2, 3, 4, 5, 6, 123).AddTicks(4000));
        File.SetLastWriteTime(original, new DateTime(2025, 6, 7, 8, 9, 10, 567).AddTicks(8000));

        foreach (var (action, expected) in new[] {
            (FileAction.CreatedFirst, "Summer 210203040506"),
            (FileAction.CreatedParent, "Pictures 210203040506"),
            (FileAction.CreatedFull, "202102030405061234"),
            (FileAction.ModifiedFirst, "Summer 250607080910"),
            (FileAction.ModifiedParent, "Pictures 250607080910"),
            (FileAction.ModifiedFull, "202506070809105678")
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
        Console.WriteLine("PASS  All six rename commands, collisions, explicit file scope, progress text, Unicode and undo");
    }

    private static void DuplicateNames()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Input, "Names")).FullName;
        var files = new[] { "a.txt", "b.txt", "c.txt" }.Select(name => Path.Combine(folder, name)).ToArray();
        foreach (var file in files)
        {
            File.WriteAllText(file, Path.GetFileName(file));
            File.SetLastWriteTime(file, new DateTime(2020, 1, 1, 10, 11, 12));
        }
        var existing = Path.Combine(folder, "Names 200101101112.txt");
        File.WriteAllText(existing, "protected");
        Run(FileAction.ModifiedParent, files);
        Check(Updates[^1].Total == 3 && Updates.Any(p => p.Completed == 1), "Missing item progress.");
        Check(File.ReadAllText(existing) == "protected", "Collision overwrote a file.");
        for (int i = 0; i < files.Length; i++)
        {
            string target = Path.Combine(folder, $"Names 200101101112 ({i + 1}).txt");
            Check(File.ReadAllText(target) == Path.GetFileName(files[i]), "Batch suffix allocation failed.");
        }
        Run(FileAction.Undo);
        Check(files.All(File.Exists), "Not all selected files were restored.");
        Console.WriteLine("PASS  Multi-selection, duplicate allocation and grouped undo");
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
        Check(!Directory.Exists(leaf.Parent!.FullName) && Directory.Exists(folder.FullName), "Incorrect cleanup scope.");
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
        string destination = Path.Combine(root, "File 220304050607.bin");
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
}
