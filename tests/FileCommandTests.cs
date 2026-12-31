namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static void RenameFormats()
    {
        var pictures = Directory.CreateDirectory(Path.Combine(Input, "Pictures")).FullName;
        var original = Path.Combine(pictures, "Summer Vacation & 海.jpg");
        var unrelated = Path.Combine(pictures, "untouched.txt");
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
            var target = Directory.GetFiles(pictures, "*.jpg").Single();
            Check(Path.GetFileName(target) == $"{expected}.jpg", $"Unexpected target {target}.");
            Check(Updates[0].Description.Contains(Path.GetFileName(original)) &&
                  Updates[0].Description.Contains(Path.GetFileName(target)), "Missing live rename detail.");
            Check(File.ReadAllText(unrelated) == "other", "A file outside the selection changed.");
            Run(FileAction.Undo);
            Check(File.ReadAllText(original) == "photo", "Undo failed.");

            File.WriteAllText(target, "existing");
            Run(action, original);
            var numbered = Path.Combine(pictures, $"{expected} (1).jpg");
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
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Batch")).FullName;
        var files = Enumerable.Range(0, 10).Select(i => Path.Combine(folder, $"Photo {i}.jpg")).ToArray();
        // Vary only the final millisecond digit. Extra ticks must not round up into the next millisecond.
        var created = new DateTime(2026, 12, 18, 10, 32, 23, 120).AddTicks(9000);
        var modified = new DateTime(2026, 12, 19, 11, 22, 33, 9).AddTicks(9000);
        for (var i = 0; i < files.Length; i++)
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
            for (var i = 0; i < files.Length; i++)
            {
                var milliseconds = useCreation ? 120 + i : 9 - i;
                var target = Path.Combine(folder, $"{prefix}{milliseconds:D3}.jpg");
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
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Names")).FullName;
        var files = new[] { "a.txt", "b.txt", "c.txt" }.Select(name => Path.Combine(folder, name)).ToArray();
        for (var i = 0; i < files.Length; i++)
        {
            File.WriteAllText(files[i], Path.GetFileName(files[i]));
            File.SetLastWriteTime(files[i], new DateTime(2020, 1, 1, 10, 11, 12).AddTicks(i * 1000));
        }

        var existing = Path.Combine(folder, "Names 200101101112000.txt");
        File.WriteAllText(existing, "protected");
        Run(FileAction.ModifiedParent, files);
        Check(Updates[^1].Total == 3 && Updates.Any(p => p.Completed == 1), "Missing item progress.");
        Check(File.ReadAllText(existing) == "protected", "Collision overwrote a file.");
        for (var i = 0; i < files.Length; i++)
        {
            var target = Path.Combine(folder, $"Names 200101101112000 ({i + 1}).txt");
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
        Check(Directory.GetFiles(folder).ToHashSet().SetEquals(files) && Directory.GetFiles(History).Length == 0,
            "External case-only undo was not reconciled.");
        Console.WriteLine("PASS  Existing and planned .jpg collisions and external case-only undo");
    }

    private static void MoveAndRestore()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Flatten")).FullName;
        var child = Directory.CreateDirectory(Path.Combine(folder, "one", "two")).FullName;
        var original = Path.Combine(child, "Data.txt");
        var another = Path.Combine(child, "more");
        var target = Path.Combine(folder, "Data (1).txt");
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
        var original = Path.Combine(sub.FullName, "Rename.txt");
        File.WriteAllText(original, "content");
        var outside = Directory.CreateDirectory(Path.Combine(Root, "outside"));
        var untouched = Path.Combine(outside.FullName, "keep.txt");
        File.WriteAllText(untouched, "keep");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(folder.FullName, "link"), outside.FullName);
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine("SKIP  Symbolic link creation is unavailable on this computer.");
        }

        var finder = CreateFinder();
        var scan = finder.Scan(DuplicateRule.For(FileAction.RemoveOldCreated)!, [folder.FullName]);
        Check(scan.Summary.Scanned == 1, "Duplicate scan went through a symbolic link.");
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
            FilePlan.CheckUserPath(root + "Backup", History);
            var mixed = Execute(FileAction.ModifiedFull, ordinary, path);
            Check(mixed.Count == 1 && mixed[0].Contains(warning) && File.Exists(ordinary),
                "A mixed selection changed files before checking all paths.");
            foreach (var action in new[]
                     {
                         FileAction.CreatedFull, FileAction.NormalizeExtensions, FileAction.Move, FileAction.Clean,
                         FileAction.RemoveOldCreated, FileAction.FreeUpSpace
                     })
            {
                var errors = Execute(action, path);
                Check(errors.Count == 1 && errors[0].Contains(warning), $"{action} accepted an AppData path.");
            }

            Record(History, new Change(path, null));
            var undo = Execute(FileAction.Undo);
            Check(undo.Count == 1 && undo[0].Contains(warning) && !Directory.Exists(path),
                "Undo recreated a potentially redirected folder.");
            File.Delete(Directory.GetFiles(History).Single());
        }

        Console.WriteLine("PASS  AppData selection, recursion, duplicate scan and undo boundaries");
    }

    private static void ProtectedTargets()
    {
        var nested = Directory.CreateDirectory(Path.Combine(History, "Nested"));
        var inside = Path.Combine(nested.FullName, "record.TXT");
        var neighbor = Path.Combine(History + "-backup", "other.TXT");
        Directory.CreateDirectory(Path.GetDirectoryName(neighbor)!);
        File.WriteAllText(inside, "private");
        File.WriteAllText(neighbor, "ordinary");

        foreach (var action in new[] { FileAction.NormalizeExtensions, FileAction.CreatedFull })
        {
            Check(Execute(action, neighbor, inside).Count == 1 &&
                  Directory.GetFiles(nested.FullName).Contains(inside) &&
                  Directory.GetFiles(Path.GetDirectoryName(neighbor)!).Contains(neighbor),
                "A protected descendant allowed a partial batch.");
        }

        foreach (var action in new[]
                     { FileAction.Clean, FileAction.Move, FileAction.FreeUpSpace, FileAction.RemoveOldCreated })
        {
            Check(Execute(action, nested.FullName).Count == 1, $"{action} accepted a protected descendant.");
        }

        Check(Execute(FileAction.ModifiedFull, Path.Combine(AppContext.BaseDirectory, "nested", "sample.txt"))
            .Single().Contains("outside the app"), "A path inside the installation folder reached the filesystem.");
        Run(FileAction.NormalizeExtensions, neighbor);
        Check(Directory.GetFiles(Path.GetDirectoryName(neighbor)!).Contains(Path.ChangeExtension(neighbor, ".txt")),
            "A shared path prefix is not a protected directory.");
        Run(FileAction.Undo);
        Check(File.ReadAllText(inside) == "private", "History file changed.");
        Console.WriteLine("PASS  Explicit protected descendants, mixed selections and path prefix boundaries");
    }

    private static void LateCollision()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Race")).FullName;
        var original = Path.Combine(root, "File.bin");
        var destination = Path.Combine(root, "File 220304050607000.bin");
        File.WriteAllText(original, "original");
        File.SetLastWriteTime(original, new DateTime(2022, 3, 4, 5, 6, 7));
        var created = false;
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
        Check(Directory.GetFiles(History).Length == 0, "An aborted action left an undo entry.");
        Console.WriteLine("PASS  Collision after planning preserves both files");
    }
}
