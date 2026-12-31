namespace ExplorerUtils;

internal static class Program {

    internal const string AppName = "Explorer Utils";

    [STAThread]
    private static int Main(string[] args) {

        ApplicationConfiguration.Initialize();

#pragma warning disable WFO5001 // Windows Forms system color mode is experimental in .NET 9.
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001

        if (args.Length == 0 || !Enum.TryParse<FileAction>(args[0], out var action) ||
            action.ToString() != args[0] || !Enum.IsDefined(action) ||
            (action == FileAction.Undo ? args.Length != 1 : args.Length < 2)) {
            var (title, message) = args switch {
                ["--selection-too-large"] => ("Too many items selected",
                    "Select fewer files or choose a folder instead."),
                ["--selection-unavailable"] => ("Selection unavailable",
                    "Choose a file or folder in File Explorer and try again."),
                _ => ("Using Explorer Utils",
                    "Right-click a file, a folder or the background of an open folder and choose Explorer Utils.")
            };
            using var instructions = new ProgressDialog(title, message);
            Application.Run(instructions);

            return args.Length == 0 ? 0 : 1;
        }

        var history = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExplorerUtils", "History");

        using OperationDialog window = action == FileAction.FreeUpSpace
            ? new FreeUpSpaceDialog()
            : new ProgressDialog(action);
        var status = window.Status;
        var operations = new FileOperations(history, status.Report) {
            ConfirmDuplicates = status.ConfirmDuplicates,
            ReviewFiles = window is FreeUpSpaceDialog space ? space.ReviewFiles : null,
            ScanCancellation = window.ScanCancellation
        };

        var worker = new Thread(() => status.Finish(operations.Run(action, args[1..])));
        worker.SetApartmentState(ApartmentState.STA);
        window.Shown += (_, _) => worker.Start();
        Application.Run(window);

        // Dismiss hides this window while its own batch continues in the background.
        worker.Join();

        return status.Failed ? 1 : 0;
    }
}
