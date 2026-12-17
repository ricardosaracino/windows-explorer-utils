using System.Diagnostics;

namespace ExplorerUtils;

internal sealed class ProgressDialog : Form {

    private readonly Label heading = new();
    private readonly Label percentage = new();
    private readonly Label details = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly Label count = new();
    private readonly Label hint = new() { Text = "Work continues if you dismiss this window." };
    private readonly ProgressBar bar = new() { Style = ProgressBarStyle.Marquee, AccessibleName = "Progress" };
    private readonly Button dismiss = new() { Text = "&Dismiss", DialogResult = DialogResult.Cancel };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60 };
    private readonly Stopwatch elapsed = new();
    private readonly string noun;
    private volatile OperationProgress? progress;
    private volatile bool finished;
    private bool failed;

    public ProgressDialog(FileAction action) {

        Text = Program.AppName;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(490, 222);
        CancelButton = dismiss;

        noun = action == FileAction.Clean ? "folders" : action == FileAction.Undo ? "items" : "files";
        heading.Text = action switch {
            FileAction.Move => "Moving files",
            FileAction.Clean => "Removing empty folders",
            FileAction.Undo => "Undoing last operation",
            _ => "Renaming files"
        };
        details.Text = action == FileAction.Undo ? "Reading undo history…" : "Checking the selection…";

        heading.Font = new Font("Segoe UI Semibold", 14);
        percentage.Font = new Font("Segoe UI Semibold", 12);
        percentage.TextAlign = ContentAlignment.MiddleRight;
        details.Font = new Font("Segoe UI", 10);

        heading.SetBounds(19, 16, 370, 32);
        percentage.SetBounds(390, 16, 80, 32);
        details.SetBounds(20, 56, 450, 44);
        bar.SetBounds(22, 108, 446, 12);
        count.SetBounds(20, 129, 450, 22);
        hint.SetBounds(20, 179, 336, 25);
        dismiss.SetBounds(370, 172, 98, 32);

        dismiss.Click += (_, _) => Close();
        Controls.AddRange([heading, percentage, details, bar, count, hint, dismiss]);

        // Coalesce worker updates, so thousands of quick renames cannot swamp the UI message queue.
        timer.Tick += (_, _) => RefreshStatus();

        Shown += (_, _) => {

            elapsed.Start();
            timer.Start();
        };
    }

    public void Report(OperationProgress current) => progress = current;

    public void Finish(bool hadErrors) {

        failed = hadErrors;
        finished = true;
    }

    private void RefreshStatus() {

        bool done = finished;

        if (progress is { } current) {
            details.Text = current.Description;

            if (current.Total > 0 || done) {
                int percent = current.Total > 0 ? (int)(100L * current.Completed / current.Total) : 100;
                bar.Style = ProgressBarStyle.Continuous;
                bar.Value = percent;
                percentage.Text = $"{percent}%";
                count.Text = current.Total switch {
                    0 => "",
                    1 => $"1 {noun[..^1]}",
                    _ => $"{current.Completed:N0} of {current.Total:N0} {noun}"
                };
            }
        }

        if (done) {
            hint.Text = failed ? "Some items could not be processed." : "";
            dismiss.Text = "&Close";

            if (elapsed.ElapsedMilliseconds >= 2000) {
                Close();
            }
        }
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            timer.Dispose();
        }

        base.Dispose(disposing);
    }
}
