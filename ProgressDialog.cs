using System.Diagnostics;

namespace ExplorerUtils;

// The worker can outlive a dismissed window. It only publishes data and never holds a form.
internal sealed class OperationStatus {

    private volatile OperationProgress? progress;
    private volatile DuplicateSummary? review;
    private volatile IReadOnlyList<string>? result;

    public OperationProgress? Progress => progress;
    public DuplicateSummary? Review => review;
    public bool Finished => result is not null;
    public IReadOnlyList<string> Errors => result ?? [];
    public bool Failed => Errors.Count != 0;
    public TaskCompletionSource<bool> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Report(OperationProgress current) {

        // Keep the final scan counts when the worker reports that no files were changed.
        if (review is not { Copies: 0 }) {
            progress = current;
        }
    }

    public bool ConfirmDuplicates(DuplicateSummary summary) {

        review = summary;

        return summary.Copies > 0 && Decision.Task.GetAwaiter().GetResult();
    }

    public void Finish(IReadOnlyList<string> errors) {

        result = errors;
    }
}

internal sealed class ProgressDialog : Form {

    // Label.AutoEllipsis also opens a tooltip. Keep long names inside the window.
    private sealed class ProgressLabel : Label {

        protected override void OnPaint(PaintEventArgs e) {

            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }
    }

    private sealed class OperationProgressBar : ProgressBar {

        public void ShowPercent(int percent) {

            if (Style == ProgressBarStyle.Marquee) {
                Style = ProgressBarStyle.Continuous;

                // The .NET 10 dark theme animates a white bar behind the displayed percentage.
                // Keep the native marquee, accessibility information and high-contrast rendering.
                if (!SystemInformation.HighContrast && BackColor.GetBrightness() < 0.5f) {
                    SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                }
            }

            if (Value == percent) {
                return;
            }

            Value = percent;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e) {

            var fill = Rectangle.Inflate(ClientRectangle, -1, -1);
            fill.Width = (int)Math.Round((double)fill.Width * Value / Maximum);
            e.Graphics.FillRectangle(SystemBrushes.Highlight, fill);
        }
    }

    private readonly Label heading = new();
    private readonly Label percentage = new();
    private readonly ProgressLabel details = new();
    private readonly ProgressLabel count = new();
    private const string DismissHint = "Work continues if you dismiss this window.";
    private readonly Label hint = new() { AutoSize = true };
    private readonly OperationProgressBar bar = new() { Style = ProgressBarStyle.Marquee, AccessibleName = "Progress" };
    private readonly Button recycle = new() { Text = "&Delete", Visible = false };

    private readonly TextBox errorList = new() {
        AccessibleName = "Errors",
        Multiline = true,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        Visible = false
    };

    private readonly Button dismiss = new() { Text = "&Dismiss", DialogResult = DialogResult.Cancel };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60 };
    private readonly Stopwatch elapsed = new();
    private readonly CancellationTokenSource scanCancellation = new();
    private readonly string noun = "files";
    private bool scanning;
    private bool recycling;

    public OperationStatus Status { get; } = new();
    public CancellationToken ScanCancellation => scanCancellation.Token;

    private ProgressDialog() {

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

        heading.Font = new Font("Segoe UI Semibold", 14);
        percentage.Font = new Font("Segoe UI Semibold", 12);
        percentage.TextAlign = ContentAlignment.MiddleRight;
        details.Font = new Font("Segoe UI", 10);

        heading.SetBounds(19, 16, 370, 32);
        percentage.SetBounds(390, 16, 80, 32);
        details.SetBounds(20, 56, 450, 22);
        hint.Location = new Point(20, 84);
        bar.SetBounds(22, 114, 446, 12);
        count.SetBounds(20, 136, 450, 22);
        recycle.SetBounds(208, 172, 152, 32);
        dismiss.SetBounds(370, 172, 98, 32);

        dismiss.Click += (_, _) => Close();
        Controls.AddRange(heading, percentage, details, hint, bar, count, errorList, recycle, dismiss);
    }

    public ProgressDialog(string title, string message) : this() {

        ClientSize = new Size(490, 166);
        heading.Text = title;
        details.Height = 52;
        details.Text = message;
        bar.Visible = false;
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
        hint.Text = scanning ? "Only files in this folder will be checked." : DismissHint;
        dismiss.Text = scanning ? "&Cancel" : "&Dismiss";

        FormClosing += (_, e) => {

            // Cancel, Escape and the title-bar close button all decline a pending review.
            Status.Decision.TrySetResult(false);

            if (!scanning || Status.Finished) {
                return;
            }

            e.Cancel = true;
            scanCancellation.Cancel();
            dismiss.Enabled = false;
            hint.Text = "Cancelling the scan…";
        };

        // Coalesce worker updates without holding up other Explorer commands.
        timer.Tick += (_, _) => RefreshStatus();

        Shown += (_, _) => {

            elapsed.Start();
            timer.Start();
        };
    }

    private void EnableScanActions(DuplicateSummary summary) {

        timer.Stop();
        scanning = false;
        dismiss.Focus();

        if (summary.Errors.Count > 0) {
            count.Text += $" · {ErrorCount(summary.Errors)}";
            ShowErrors(summary.Errors, count.Bottom);
        }

        if (summary.Copies == 0) {
            details.Text = "No duplicates found in the files checked.";
            hint.Text = "No files were changed.";
            dismiss.Text = "&Close";

            return;
        }

        details.Text = $"{FormatSize(summary.Bytes)} to recycle. {summary.Rule.Description}";
        hint.Text = "If times match, keep the first filename alphabetically.";
        recycle.AccessibleDescription = $"{details.Text} {hint.Text}";
        recycle.Click += (_, _) => BeginRecycling(summary.Copies);
        recycle.Visible = true;
    }

    private static string ErrorCount(IReadOnlyList<string> errors) =>
        errors.Count == 1 ? "1 error" : $"{errors.Count:N0} errors";

    private void ShowErrors(IReadOnlyList<string> errors, int top) {

        var gap = LogicalToDeviceUnits(12);
        const int maxLines = 9;
        errorList.ScrollBars = ScrollBars.None;
        errorList.SetBounds(details.Left, top + gap, details.Width, maxLines * errorList.Font.Height);
        errorList.BackColor = BackColor;
        errorList.ForeColor = ForeColor;
        errorList.Text = string.Join(Environment.NewLine + Environment.NewLine, errors);
        var lines = errorList.GetLineFromCharIndex(errorList.TextLength) + 1;

        if (lines > maxLines) {
            errorList.ScrollBars = ScrollBars.Vertical;
        }

        errorList.Height = Math.Clamp(lines, 4, maxLines) * errorList.Font.Height + LogicalToDeviceUnits(4);
        errorList.Visible = true;
        recycle.Top = dismiss.Top = errorList.Bottom + gap;
        ClientSize = new Size(ClientSize.Width, dismiss.Bottom + LogicalToDeviceUnits(18));

        var workArea = Screen.FromControl(this).WorkingArea;

        if (Bottom > workArea.Bottom) {
            Top = Math.Max(workArea.Top, workArea.Bottom - Height);
        }
    }

    private static string FormatSize(long bytes) {

        if (bytes < 1024) {
            return bytes == 1 ? "1 byte" : $"{bytes:N0} bytes";
        }

        string[] units = ["KB", "MB", "GB", "TB", "PB", "EB"];
        var size = bytes / 1024d;
        var unit = 0;

        while (size >= 1024 && unit < units.Length - 1) {
            size /= 1024;
            unit++;
        }

        return $"{size:N1} {units[unit]}";
    }

    private void BeginRecycling(int copies) {

        recycling = true;
        heading.Text = "Recycling duplicates";
        recycle.Visible = false;
        hint.Text = DismissHint;
        dismiss.Text = "&Dismiss";
        Status.Report(new OperationProgress("Rechecking the files…", 0, copies));
        RefreshStatus();
        timer.Start();
        Status.Decision.SetResult(true);
    }

    private void RefreshStatus() {

        var done = Status.Finished;
        var summary = scanning ? Status.Review : null;

        if (Status.Progress is { } current) {
            details.Text = current.Description;

            if (current.Total > 0 || done || summary is not null) {
                var percent = current.Total > 0 ? (int)(100L * current.Completed / current.Total) : 100;
                bar.ShowPercent(percent);
                percentage.Text = $"{percent}%";
                count.Text = current.Total switch {
                    _ when scanning => $"{summary?.Scanned ?? current.Completed:N0} of {current.Total:N0} " +
                                       $"{(current.Total == 1 ? "file" : "files")} checked · {current.DuplicatesFound:N0} " +
                                       $"{(current.DuplicatesFound == 1 ? "duplicate" : "duplicates")} found",
                    0 => "",
                    1 => $"1 {noun[..^1]}",
                    _ => $"{current.Completed:N0} of {current.Total:N0} {noun}"
                };
            }
        }

        if (summary is not null && (summary.Copies > 0 || done) && !Status.Decision.Task.IsCompleted) {
            EnableScanActions(summary);

            return;
        }

        if (!done) {
            return;
        }

        if (scanning && scanCancellation.IsCancellationRequested) {
            Close();

            return;
        }

        dismiss.Text = "&Close";
        hint.Text = "";

        if (Status.Failed) {
            timer.Stop();
            percentage.Visible = bar.Visible = count.Visible = false;
            details.Text = recycling ? $"{details.Text} · {ErrorCount(Status.Errors)}" : ErrorCount(Status.Errors);
            ShowErrors(Status.Errors, details.Bottom);
        } else if (recycling) {
            timer.Stop();
            hint.Text = "You can restore the files from the Recycle Bin.";
        } else if (scanning || elapsed.ElapsedMilliseconds >= 2000) {
            Close();
        }
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            Status.Decision.TrySetResult(false);
            timer.Dispose();
            scanCancellation.Dispose();
        }

        base.Dispose(disposing);
    }
}
