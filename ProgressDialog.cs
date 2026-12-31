using System.Diagnostics;

namespace ExplorerUtils;

internal sealed class ProgressDialog : OperationDialog {

    // Label.AutoEllipsis also opens a tooltip. Keep long names inside the window.
    private sealed class ProgressLabel : Label {

        protected override void OnPaint(PaintEventArgs e) {

            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }
    }

    private readonly Label heading = new();
    private readonly Label percentage = new();
    private readonly ProgressLabel details = new();
    private readonly ProgressLabel count = new();
    private const string DismissHint = "Work continues if you dismiss this window.";
    private readonly Label hint = new() { AutoSize = true };
    private readonly Button recycle = new() { Text = "&Delete", Visible = false };

    private readonly Button dismiss = new() { Text = "&Dismiss", DialogResult = DialogResult.Cancel };
    private readonly Stopwatch elapsed = new();
    private readonly string noun = "files";
    private bool scanning;
    private bool recycling;

    private ProgressDialog() {

        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(490, 222);
        CancelButton = dismiss;

        percentage.TextAlign = ContentAlignment.MiddleRight;
        Load += (_, _) => ScaleFonts();
        DpiChanged += (_, _) => ScaleFonts();

        heading.SetBounds(19, 16, 370, 32);
        percentage.SetBounds(390, 16, 80, 32);
        details.SetBounds(20, 56, 450, 22);
        hint.Location = new Point(20, 84);
        ProgressBar.SetBounds(22, 114, 446, 12);
        count.SetBounds(20, 136, 450, 22);
        recycle.SetBounds(208, 172, 152, 32);
        dismiss.SetBounds(370, 172, 98, 32);

        dismiss.Click += (_, _) => Close();
        Controls.AddRange(heading, percentage, details, hint, ProgressBar, count, ErrorList, recycle, dismiss);
    }

    private void ScaleFonts() {

        // Explicit fonts don't inherit the form's scaling when it moves between monitors.
        heading.Font = new Font("Segoe UI Semibold", LogicalToDeviceUnits(19), GraphicsUnit.Pixel);
        percentage.Font = new Font("Segoe UI Semibold", LogicalToDeviceUnits(16), GraphicsUnit.Pixel);
        details.Font = new Font("Segoe UI", LogicalToDeviceUnits(13), GraphicsUnit.Pixel);
    }

    public ProgressDialog(string title, string message) : this() {

        ClientSize = new Size(490, 166);
        heading.Text = title;
        details.Height = 52;
        details.Text = message;
        ProgressBar.Visible = false;
        dismiss.Top = 116;
        dismiss.Text = "&Close";
    }

    public ProgressDialog(FileAction action) : this() {

        scanning = DuplicateRule.For(action) is not null;
        noun = action switch {
            FileAction.Clean => "folders",
            FileAction.Undo => "items",
            _ => "files"
        };
        heading.Text = action switch {
            FileAction.Move => "Moving files",
            FileAction.Clean => "Removing empty folders",
            FileAction.NormalizeExtensions => "Normalizing file extensions",
            FileAction.Undo => "Undoing last operation",
            _ when scanning => "Finding duplicates",
            _ => "Renaming files"
        };
        details.Text = action == FileAction.Undo ? "Reading undo history…" : "Checking the selection…";
        hint.Text = scanning ? "Checking selected folders and their subfolders." : DismissHint;
        dismiss.Text = scanning ? "&Cancel" : "&Dismiss";

        FormClosing += (_, e) => {

            // Cancel, Escape and the title-bar close button all decline a pending review.
            Status.Decision.TrySetResult(false);

            if (!scanning || Status.Finished) {
                return;
            }

            e.Cancel = true;
            ScanSource.Cancel();
            dismiss.Enabled = false;
            hint.Text = "Cancelling the scan…";
        };

        Shown += (_, _) => {

            elapsed.Start();
            StatusTimer.Start();
        };
    }

    private void EnableScanActions(DuplicateSummary summary) {

        StatusTimer.Stop();
        scanning = false;
        dismiss.Focus();

        if (summary.Errors.Count > 0) {
            ShowErrors(summary.Errors, count.Bottom);
        }

        if (summary.Copies == 0) {
            details.Text = "No duplicates found in the files checked.";
            hint.Text = "No files were changed.";
            dismiss.Text = "&Close";

            return;
        }

        details.Text = summary.Rule.Description;
        hint.Text = summary.FolderCount > 1
            ? $"{summary.FolderCount:N0} selected folders · Ties use filename, then path."
            : "If times match, compare filenames, then full paths.";
        recycle.AccessibleDescription = $"{FileSize.Format(summary.Bytes)} to recycle. {details.Text} {hint.Text}";
        recycle.Click += (_, _) => BeginRecycling(summary.Copies);
        recycle.Visible = true;
    }

    private static string ErrorCount(IReadOnlyList<string> errors) =>
        errors.Count == 1 ? "1 error" : $"{errors.Count:N0} errors";

    private void ShowErrors(IReadOnlyList<string> errors, int top) {

        var gap = LogicalToDeviceUnits(12);
        const int maxLines = 9;
        ErrorList.ScrollBars = ScrollBars.None;
        ErrorList.SetBounds(details.Left, top + gap, details.Width, maxLines * ErrorList.Font.Height);
        SetErrors(errors);
        var lines = ErrorList.GetLineFromCharIndex(ErrorList.TextLength) + 1;

        if (lines > maxLines) {
            ErrorList.ScrollBars = ScrollBars.Vertical;
        }

        ErrorList.Height = Math.Clamp(lines, 4, maxLines) * ErrorList.Font.Height + LogicalToDeviceUnits(4);
        recycle.Top = dismiss.Top = ErrorList.Bottom + gap;
        ClientSize = new Size(ClientSize.Width, dismiss.Bottom + LogicalToDeviceUnits(18));

        var workArea = Screen.FromControl(this).WorkingArea;

        if (Bottom > workArea.Bottom) {
            Top = Math.Max(workArea.Top, workArea.Bottom - Height);
        }
    }

    private void BeginRecycling(int copies) {

        recycling = true;
        heading.Text = "Recycling duplicates";
        recycle.Visible = false;
        hint.Text = DismissHint;
        dismiss.Text = "&Dismiss";
        Status.Report(new OperationProgress("Rechecking the files…", 0, copies));
        RefreshStatus();
        StatusTimer.Start();
        Status.Decision.SetResult(true);
    }

    protected override void RefreshStatus() {

        var done = Status.Finished;
        var summary = scanning ? Status.Review : null;

        if (Status.Progress is { } current) {
            details.Text = current.ScanCounts is null ? current.Description : $"Scanning “{current.Description}”";

            if (current.ScanCounts is { } scanCounts) {
                count.Text = scanCounts;
            } else if (current.Total > 0 || done || summary is not null) {
                var percent = current.Percent;
                ProgressBar.ShowPercent(percent);
                percentage.Text = $"{percent}%";
                var counts = current.Total switch {
                    _ when scanning =>
                        $"{current.FileCount(summary?.Scanned)} checked · {current.DuplicatesFound:N0} " +
                        $"{(current.DuplicatesFound == 1 ? "duplicate" : "duplicates")} found",
                    0 => "",
                    1 => $"1 {noun[..^1]}",
                    _ => $"{current.Completed:N0} of {current.Total:N0} {noun}"
                };

                if (summary is { Errors.Count: > 0 }) {
                    counts += $" · {ErrorCount(summary.Errors)}";
                }

                count.Text = scanning || recycling
                    ? $"{counts} · {FileSize.Format(summary?.Bytes ?? current.DuplicateBytes)}"
                    : counts;
            }
        }

        if (summary is not null && (summary.Copies > 0 || done) && !Status.Decision.Task.IsCompleted) {
            EnableScanActions(summary);

            return;
        }

        if (!done) {
            return;
        }

        if (scanning && ScanSource.IsCancellationRequested) {
            Close();

            return;
        }

        dismiss.Text = "&Close";
        hint.Text = "";

        if (Status.Failed) {
            StatusTimer.Stop();
            percentage.Visible = ProgressBar.Visible = count.Visible = false;
            details.Text = recycling ? $"{details.Text} · {ErrorCount(Status.Errors)}" : ErrorCount(Status.Errors);
            ShowErrors(Status.Errors, details.Bottom);
        } else if (recycling) {
            StatusTimer.Stop();
            hint.Text = "You can restore the files from the Recycle Bin.";
        } else if (scanning || elapsed.ElapsedMilliseconds >= 2000) {
            Close();
        }
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            Status.Decision.TrySetResult(false);
        }

        base.Dispose(disposing);
    }
}
