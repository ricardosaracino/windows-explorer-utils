using System.Security.Principal;

namespace ExplorerUtils;

// The UI thread owns the mutex. Only active work, including a pending Delete decision,
// needs exclusive access to files and undo history.
internal sealed class OperationRunner(string name, Thread worker) : IDisposable {

    private readonly Mutex mutex = new(false, name);
    private bool running;

    public bool TryStart() {

        try {

            if (!mutex.WaitOne(0)) {
                return false;
            }

        } catch (AbandonedMutexException) {
            // We own the mutex if a previous process exited unexpectedly.
        }

        running = true;
        worker.Start();

        return true;
    }

    public void Complete() {

        if (!running) {
            return;
        }

        // Dismissing progress must not let the next command overtake this worker.
        if (worker.IsAlive) {
            worker.Join();
        }

        running = false;
        mutex.ReleaseMutex();
    }

    public void Dispose() {

        Complete();
        mutex.Dispose();
    }
}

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
            MessageBox.Show(
                "Right-click a file, a folder or the background of an open folder and choose Explorer Utils.",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);

            return args.Length == 0 ? 0 : 1;
        }

        using var identity = WindowsIdentity.GetCurrent();
        var history = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExplorerUtils", "History");
        using var dialog = new ProgressDialog(action);
        var status = dialog.Status;
        var operations = new FileOperations(history, status.Report) {
            ConfirmDuplicates = status.ConfirmDuplicates,
            ScanCancellation = dialog.ScanCancellation
        };
        IReadOnlyList<string> errors = [];
        var worker = new Thread(() => {

            errors = operations.Run(action, args[1..]);
            status.Finish(errors.Count != 0);
        });
        worker.SetApartmentState(ApartmentState.STA);

        using (var runner = new OperationRunner($@"Local\ExplorerUtils-{identity.User!.Value}", worker)) {
            dialog.RunWhenReady(runner);
        }

        if (errors.Count == 0) {
            return 0;
        }

        var message = string.Join("\r\n\r\n", errors.Take(5));

        if (errors.Count > 5) {
            message += $"\r\n\r\n{errors.Count - 5:N0} more errors.";
        }

        MessageBox.Show(message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        return 1;
    }
}
