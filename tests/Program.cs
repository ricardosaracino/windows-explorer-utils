using System.Text.Json;

namespace ExplorerUtils.Tests;

internal static partial class Program
{
    private static readonly string TestDirectory =
        Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;

    private static string Root { get; set; } = "";
    private static string History => Path.Combine(Root, "history");
    private static string Input => Path.Combine(Root, "input");
    private static readonly List<OperationProgress> Updates = [];

    [STAThread]
    private static void Main(string[] args)
    {
        Action[] checks =
        [
            OperationLifetime, OperationErrors, ConcurrentHistory, InvalidHistory,
            RenameFormats, MillisecondPrecision, DuplicateNames, NormalizeExtensions, ExtensionCollisions,
            MoveAndRestore, Cleanup, AvoidLinks, AppDataTargets, ProtectedTargets, AlreadyUndone, MixedHistory,
            LateCollision, DuplicateRules, DuplicateScope, ComparePairs, MultipleDuplicateFolders, ScanProgress,
            DuplicateConfirmation, RecycleGuards, ExpiredRecycleEntry, SpaceFilters, SpaceTree, SpaceGuards
        ];

        foreach (var check in checks)
        {
            RunIsolated(check);
        }

        if (args.Contains("--recycle-bin"))
        {
            RunIsolated(RecycleAndUndo);
            RunIsolated(RecycleAcrossFolders);
            RunIsolated(RecycleReviewedFiles);
            RunIsolated(RecyclePartialReview);
        }

        Console.WriteLine("All Explorer Utils checks passed.");
    }

    private static void RunIsolated(Action check)
    {
        // The installed app protects its own directory, so test in a disposable sibling.
        Root = Path.Combine(TestDirectory, "Test-" + Guid.NewGuid().ToString("N"));
        Updates.Clear();
        Directory.CreateDirectory(Input);
        try
        {
            Directory.CreateDirectory(History);
            check();
        }
        finally
        {
            if (Path.GetDirectoryName(Root) == TestDirectory &&
                Path.GetFileName(Root).StartsWith("Test-", StringComparison.Ordinal) &&
                !File.GetAttributes(Root).HasFlag(FileAttributes.ReparsePoint))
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

    private static DuplicateFinder CreateFinder(string? history = null) =>
        new(history ?? History, Updates.Add, (_, ex) => throw ex, CancellationToken.None);

    private static Change[] ReadBatch(string path) =>
        [.. File.ReadLines(path).Select(line => JsonSerializer.Deserialize<Change>(line)!)];
}
