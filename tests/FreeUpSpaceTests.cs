using System.Globalization;
using System.Windows.Forms;

namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static void SpaceFilters()
    {
        Check(FileSize.TryBound("", true, out var open) && open == null, "An open limit is valid.");
        Check(FileSize.TryBound("500 mb", true, out var size) && size == 500L << 20, "Wrong size unit.");
        Check(FileSize.TryBound("1.2KB", true, out var min) && min == 1229 &&
              FileSize.TryBound("1.2KB", false, out var max) && max == 1228, "Wrong fractional rounding.");
        foreach (var invalid in new[] { "-1", "KB", "1.2.3", "9 EB", "2 XB" })
        {
            Check(!FileSize.TryBound(invalid, true, out _), "Invalid bound accepted: " + invalid);
        }

        Check(new SpaceFilter(Minimum: 20, Maximum: 19).Error != null, "Reversed size limits accepted.");
        var leap = new DateOnly(2024, 2, 29);
        var today = new DateOnly(2025, 2, 28);
        Check(DateRange.For(Age.Year, today, default, default).End == new DateOnly(2024, 2, 28) &&
              DateRange.For(Age.Months6, new DateOnly(2024, 8, 31), default, default).End == leap &&
              DateRange.For(Age.Months3, new DateOnly(2024, 5, 31), default, default).End == leap &&
              DateRange.For(Age.Days30, today, default, default).End == today.AddDays(-30) &&
              DateRange.For(Age.Years2, leap, default, default).End == new DateOnly(2022, 2, 28),
            "Relative filters must use calendar offsets.");
        var range = DateRange.For(Age.Custom, today, leap, leap);
        var relative = DateRange.For(Age.Months6, new DateOnly(2024, 8, 31), default, default);
        Check(!relative.Includes(leap) && relative.Includes(leap.AddDays(-1)),
            "Older than must exclude the cutoff date.");
        Check(new SpaceFilter(Modified: new DateRange(today, leap)).Error != null, "Reversed dates accepted.");
        var start = leap.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().Ticks;
        var end = leap.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Local).ToUniversalTime().Ticks;
        var file = new ScannedFile("image.JPG", 101, start, end, 1, 1, FileAttributes.Normal);
        var filter = new SpaceFilter(new HashSet<string>(FilePlan.PathComparer) { ".jpg" }, 101, 101, range, range);
        Check(filter.Matches(file) && !filter.Matches(file with { Modified = end + 1 }) &&
              !filter.Matches(file with { Created = start - 1 }) && !filter.Matches(file with { Length = 102 }) &&
              !filter.Matches(file with { Length = 100 }) && !filter.Matches(file with { Path = "image.png" }),
            "Size, extension and local date bounds must apply together and include both ends.");
        Console.WriteLine("PASS  File type, size bounds, calendar offsets and inclusive local dates");
    }

    private static void SpaceTree()
    {
        string installers = Path.Combine(Input, "Installers"), videos = Path.Combine(Input, "Videos");
        var time = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var scan = new FolderScan(
            [new(installers, time.Ticks, time.AddDays(2).Ticks), new(videos, time.AddDays(1).Ticks, time.Ticks)],
            []);

        void Add(string folder, string name, double gb)
        {
            var number = scan.Files.Count;
            scan.Files.Add(new ScannedFile(Path.Combine(folder, name), (long)(gb * (1L << 30)),
                time.AddDays(number).Ticks, time.AddDays(-number).Ticks, 1, (ulong)number, FileAttributes.Normal));
        }

        Add(installers, "Tools.iso", 1.2);
        Add(videos, "Family.mov", 1.6);
        Add(videos, "Lake trip.mp4", 2.4);
        Add(videos, "Screen capture.mp4", 2.2);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        var all = new SpaceFilter();
        var initial = SpacePreview.Build(scan, all, excluded);
        Check(initial.Roots[0].Path == videos && initial.Roots[0].Children![0].Name == "Lake trip.mp4",
            "Expected the largest folder and file first.");
        var family = initial.Roots[0].Children!.Single(row => row.Name == "Family.mov");
        initial.Toggle(family, excluded, scan.Files);
        Check(initial.State == CheckState.Indeterminate && family.Checked == 0 && initial.Roots[0].Checked == 2 &&
              initial.Selected.Count == 3 && initial.Bytes == scan.Files.Sum(f => f.Length) - scan.Files[1].Length,
            "Toggling a file must update the existing preview and its ancestors.");
        var view = SpacePreview.Build(scan, all, excluded, SpaceColumn.Name, false);
        var video = view.Roots[1];
        Check(
            video.IsFolder && video.Path == videos &&
            video.Children!.Single(row => row.Name == "Family.mov").File == scan.Files[1],
            "Folders and unchecked files must keep their own opening targets after sorting.");
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Check(video.State == CheckState.Indeterminate && view.State == CheckState.Indeterminate &&
              FileSize.Format(video.Bytes) == $"6{separator}2 GB" &&
              view.Summary == $"3 of 4 files selected · 5{separator}8 GB to recycle",
            "Unchecked files must contribute only to matching size. " + view.Summary);
        var collapsed = new HashSet<string>(FilePlan.PathComparer) { videos };
        Check(view.Visible(collapsed).Count == 3 && view.Count == 4 && view.Selected.Count == 3,
            "Collapsed rows affected the selection.");
        view.ToggleAll(excluded);
        Check(view.State == CheckState.Unchecked && view.Selected.Count == 0 && view.Bytes == 0 &&
              view.Roots.All(row => row.State == CheckState.Unchecked) && excluded.Count == 4,
            "Clearing a mixed selection must include every matching file across folders.");
        view.ToggleAll(excluded);
        Check(view.State == CheckState.Checked && view.Bytes == scan.Files.Sum(f => f.Length) &&
              excluded.Count == 0 && video.Checked == 3, "Select all missed files from a collapsed branch.");
        view.Toggle(video.Children!.Single(row => row.Name == "Family.mov"), excluded, scan.Files);
        foreach (var column in Enum.GetValues<SpaceColumn>())
        {
            var ascending = SpacePreview.Build(scan, all, excluded, column, false);
            var descending = SpacePreview.Build(scan, all, excluded, column);
            Check(ascending.Roots[0].Path == descending.Roots[^1].Path &&
                  ascending.Roots.Single(x => x.Path == videos).Children!.First().Path ==
                  descending.Roots.Single(x => x.Path == videos).Children!.Last().Path &&
                  ascending.Selected.SetEquals(view.Selected) && descending.Selected.SetEquals(view.Selected),
                "Sorting lost hierarchy or selections: " + column);
        }

        var onlyMovies = new SpaceFilter(new HashSet<string>(FilePlan.PathComparer) { ".mp4" });
        var filtered = SpacePreview.Build(scan, onlyMovies, excluded);
        Check(filtered.Count == 2 && filtered.Selected.Count == 2 &&
              filtered.Selected.All(p => p.EndsWith(".mp4")), "Hidden files remained eligible.");
        filtered.ToggleAll(excluded);
        Check(filtered.Selected.Count == 0 &&
              SpacePreview.Build(scan, all, excluded).Selected.SetEquals([scan.Files[0].Path]),
            "Clearing the header affected filtered-out files.");
        filtered.ToggleAll(excluded);
        Check(SpacePreview.Build(scan, all, excluded).Selected.SetEquals(view.Selected),
            "Checking all matches reset an individual exclusion outside the filter.");
        excluded.Clear();
        filtered.Toggle(filtered.Roots.Single(), excluded, scan.Files);
        view = SpacePreview.Build(scan, all, excluded);
        Check(view.Summary == $"1 of 4 files selected · 1{separator}2 GB to recycle",
            "Clearing the filtered folder did not exclude newly visible descendants.");
        view.Toggle(view.Roots.Single(row => row.Path == videos), excluded, scan.Files);
        Check(view.Selected.Count == 4 && view.Bytes == scan.Files.Sum(f => f.Length), "Stale checked folder total.");
        Check(SpacePreview.Build(scan, all, excluded).Summary ==
              $"4 of 4 files selected · 7{separator}4 GB to recycle", "Rechecking a folder lost files.");
        Check(SpacePreview.Build(scan, new SpaceFilter(Minimum: long.MaxValue), excluded).Summary ==
              "0 of 0 files selected · 0 bytes to recycle", "Wrong empty preview.");
        Add(installers, "tools.iso", 0.1);
        var exact = SpacePreview.Build(scan, new SpaceFilter(Minimum: 1L << 30), excluded);
        Check(!exact.Selected.Contains(scan.Files[^1].Path), "A filtered-out case variant was eligible for deletion.");
        Console.WriteLine("PASS  Recursive totals, mixed selection, sort directions, hidden exclusions and collapse");
    }

    private static void SpaceGuards()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Input, "Review guards"));
        var sub = folder.CreateSubdirectory("deep");
        var original = Path.Combine(sub.FullName, "no extension");
        File.WriteAllText(original, "keep");
        var scan = FolderScan.Collect([sub.FullName, folder.FullName, folder.FullName + "\\"], History,
            (_, ex) => throw ex, CancellationToken.None);
        var file = scan.Files.Single();
        var change = Change.ForReview(file);
        var preview = SpacePreview.Build(scan, new SpaceFilter(new HashSet<string> { "" }), new HashSet<string>());
        var folderRow = preview.Roots.Single().Children!.Single();
        var fileRow = folderRow.Children!.Single();
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        preview.Toggle(fileRow, excluded, scan.Files);
        Check(preview.Roots.Single().Checked == 0 && folderRow.Checked == 0 && preview.Bytes == 0,
            "Nested file toggle left stale parent totals.");
        preview.Toggle(folderRow, excluded, scan.Files);
        Check(preview.Roots.Single().Checked == 1 && fileRow.Checked == 1 && preview.Bytes == file.Length,
            "Rechecking a nested folder did not update the existing rows.");
        var folderRequest = FreeUpSpaceDialog.OpenRequest(folderRow);
        Check(folderRequest.FileName == sub.FullName && folderRequest.Arguments.Length == 0 &&
              folderRequest.UseShellExecute && folderRequest.Verb == "explore" && !folderRequest.ErrorDialog,
            "A folder must open directly in Explorer.");
        var request = FreeUpSpaceDialog.OpenRequest(fileRow);
        Check(request.FileName == original && request.Arguments.Length == 0 && request.UseShellExecute &&
              request.Verb == "open" && !request.ErrorDialog, "Expected a direct Windows open request for the file.");
        Check(change.Description.Contains("Recycle Bin") && scan.Folders.Count == 2 &&
              scan.Folders.Select(f => f.Path).SequenceEqual([folder.FullName, sub.FullName]) &&
              preview.Selected.SetEquals([original]), "Overlapping directories or extensionless files failed.");
        var skipped = new List<string>();
        using (File.Open(original, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = FolderScan.Collect([folder.FullName], History, (path, _) => skipped.Add(path), default);
            Check(skipped.Single() == original && locked.Files.Count == 0, "Unavailable files must be reported.");
        }

        const uint recycle = ShellInterop.DeleteRecycleIfPossible;

        void Rejected(Change candidate, uint flags = recycle)
        {
            var failures = new List<string>();
            using var sink = new ShellBatch.ItemProgress(candidate, _ => { }, _ => throw new Exception(),
                (path, _) => failures.Add(path));
            try
            {
                sink.PreDeleteItem(flags, 0);
                throw new InvalidOperationException("An unverified file was accepted.");
            }
            catch (IOException)
            {
                Check(failures.Single() == original, "Missing file recheck error.");
            }
        }

        Rejected(change, 0);
        Rejected(new Change(original, null));
        Rejected(Change.ForReview(file with { Attributes = FileAttributes.ReadOnly }));
        Rejected(Change.ForReview(file with { Volume = file.Volume + 1 }));
        Rejected(Change.ForReview(file with { Length = 100 }));
        Rejected(Change.ForReview(file with { Modified = file.Modified + 1 }));
        Rejected(Change.ForReview(file with { Created = file.Created + 1 }));
        File.Move(original, original + ".old");
        File.WriteAllText(original, "same");
        File.SetCreationTimeUtc(original, new DateTime(file.Created, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(original, new DateTime(file.Modified, DateTimeKind.Utc));
        Rejected(change);
        try
        {
            FreeUpSpaceDialog.OpenRequest(fileRow);
            throw new InvalidOperationException("Opening a replacement file was allowed.");
        }
        catch (IOException)
        {
            Check(File.ReadAllText(original) == "same", "Checking the file changed its contents.");
        }

        Console.WriteLine("PASS  Preview file and folder opening, Windows association and replacement guard");
        using var cancel = new CancellationTokenSource();
        var reviews = 0;

        FileOperations Operation() => new(History, Updates.Add, shellUndo: false)
        {
            ScanCancellation = cancel.Token,
            ReviewFiles = (_, _) =>
            {
                reviews++;
                cancel.Cancel();
                return new HashSet<string> { original };
            }
        };

        Check(Operation().Run(FileAction.FreeUpSpace, [folder.FullName, original]).Count > 0 && reviews == 0,
            "A mixed selection reached review.");
        Check(Operation().Run(FileAction.FreeUpSpace, [folder.FullName]).Count == 0 && reviews == 1 &&
              File.Exists(original) && Directory.GetFiles(History).Length == 0, "Cancellation changed files.");
        Check(Execute(FileAction.FreeUpSpace, folder.FullName).Count == 0 && File.Exists(original),
            "Missing confirmation changed files.");
        Directory.Move(sub.FullName, sub.FullName + ".old");
        File.WriteAllText(sub.FullName, "a file replaced the folder");
        try
        {
            FreeUpSpaceDialog.OpenRequest(folderRow);
            throw new InvalidOperationException("A folder replaced by a file was allowed to open.");
        }
        catch (IOException)
        {
            Check(File.Exists(sub.FullName), "Checking a replaced folder modified its replacement.");
        }

        Console.WriteLine(
            "PASS  Review cancellation, unavailable paths, identity, metadata and permanent-delete guards");
    }

    private static void RecycleReviewedFiles()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Recycle reviewed"));
        var folders = new[] { "A", "B" }.Select(name => root.CreateSubdirectory(Path.Combine(name, "same"))).ToArray();
        var paths = folders.Select(folder => Path.Combine(folder.FullName, "file.txt")).ToArray();
        var untouched = Path.Combine(folders[0].FullName, "untouched.txt");
        var hidden = Path.Combine(folders[1].FullName, "filtered.png");
        var later = Path.Combine(folders[0].FullName, "new.png");
        foreach (var path in paths.Append(untouched).Append(hidden))
        {
            File.WriteAllText(path, path);
        }

        var pass = 0;
        var excluded = new HashSet<string> { untouched };
        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ReviewFiles = (scan, _) =>
            {
                pass++;
                if (pass == 1)
                {
                    File.WriteAllText(later, "must stay outside this review");
                    var selected = SpacePreview.Build(scan, new SpaceFilter(new HashSet<string> { ".txt" }), excluded);
                    Check(selected.Roots.Count == 2 && selected.Selected.SetEquals(paths), "Wrong reviewed files.");
                    return selected.Selected;
                }

                if (pass == 2)
                {
                    var selected = SpacePreview.Build(scan, new SpaceFilter(new HashSet<string> { ".png" }), excluded);
                    Check(scan.Files.Count == 2 && selected.Selected.SetEquals([hidden]),
                        "A second filter must use the remaining original files without rescanning.");
                    return selected.Selected;
                }

                Check(scan.Files.Single().Path == untouched &&
                      SpacePreview.Build(scan, new SpaceFilter(), excluded).Selected.Count == 0,
                    "A previous exclusion was lost after deleting a second batch.");
                return null;
            }
        };
        var errors = operation.Run(FileAction.FreeUpSpace, folders.Select(folder => folder.FullName).ToArray());
        Check(errors.Count == 0 && pass == 3 && paths.All(p => !File.Exists(p)) && File.Exists(untouched) &&
              File.Exists(later) && !File.Exists(hidden) && Directory.GetFiles(History).Length == 2,
            "Reviewed recycle failed. " + string.Join(" ", errors));
        Run(FileAction.Undo);
        Check(File.ReadAllText(hidden) == hidden && paths.All(p => !File.Exists(p)),
            "Undo must restore only the most recent Delete.");
        var batch = Directory.GetFiles(History).Single();
        var saved = ReadBatch(batch);
        Check(saved.Length == 2 && saved.All(c => c.Recycled && File.Exists(c.NewPath)) &&
              folders.All(folder => Directory.Exists(folder.FullName)), "Expected two bin paths and both folders.");
        File.WriteAllText(paths[0], "occupied");
        Check(Execute(FileAction.Undo).Count == 1 && File.ReadAllText(paths[0]) == "occupied" &&
              File.ReadAllText(paths[1]) == paths[1] && File.ReadAllLines(batch).Length == 1,
            "A partial undo overwrote a file or lost the remaining entry.");
        File.Delete(paths[0]);
        Run(FileAction.Undo);
        Check(paths.All(path => File.ReadAllText(path) == path) && Directory.GetFiles(History).Length == 0,
            "Failed to retry a reviewed file restore.");
        Console.WriteLine(
            "PASS  Free up space, same-named roots, repeat filtering without rescanning and separate undo batches");
    }

    private static void RecyclePartialReview()
    {
        var root = Directory.CreateDirectory(Path.Combine(Input, "Partial review"));
        var original = Path.Combine(root.FullName, "original.txt");
        var renamed = Path.Combine(root.FullName, "renamed.txt");
        var other = Path.Combine(root.FullName, "other.txt");
        File.WriteAllText(original, "keep");
        File.WriteAllText(other, "recycle");
        var pass = 0;
        var operation = new FileOperations(History, Updates.Add, shellUndo: false)
        {
            ReviewFiles = (scan, errors) =>
            {
                if (++pass == 1)
                {
                    File.Move(original, renamed);
                    return new HashSet<string> { original, other };
                }

                Check(errors.Any(error => error.Contains(original)) && scan.Files.Single().Path == original,
                    "The preview must retain a failed item and remove only the recycled file.");
                return null;
            }
        };
        var errors = operation.Run(FileAction.FreeUpSpace, [root.FullName]);
        Check(
            pass == 2 && errors.Count == 1 && errors[0].Contains(original) && File.Exists(renamed) &&
            !File.Exists(other),
            "A failed item prevented further review or changed another file. " + string.Join(" ", errors));
        Run(FileAction.Undo);
        Check(File.ReadAllText(renamed) == "keep" && !File.Exists(original) && File.ReadAllText(other) == "recycle",
            "A partial batch must restore only successful changes.");
        Console.WriteLine("PASS  Free up space keeps failed items in the preview and removes only recycled files");
    }
}
