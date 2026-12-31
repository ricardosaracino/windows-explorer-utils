namespace ExplorerUtils;

// The worker may outlive a dismissed window. It publishes progress without accessing controls.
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

internal sealed class OperationProgressBar : ProgressBar {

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

internal abstract class OperationDialog : Form {

    private readonly Icon? appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

    protected readonly OperationProgressBar ProgressBar = new()
        { Style = ProgressBarStyle.Marquee, AccessibleName = "Progress" };

    protected readonly TextBox ErrorList = new() {
        AccessibleName = "Errors",
        Multiline = true,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        Visible = false
    };

    protected readonly System.Windows.Forms.Timer StatusTimer = new() { Interval = 60 };
    protected readonly CancellationTokenSource ScanSource = new();
    public OperationStatus Status { get; } = new();
    public CancellationToken ScanCancellation { get; }

    protected OperationDialog() {

        ScanCancellation = ScanSource.Token;
        base.Text = Program.AppName;
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StatusTimer.Tick += (_, _) => RefreshStatus();
    }

    protected abstract void RefreshStatus();

    protected void SetErrors(IReadOnlyList<string> errors) {

        ErrorList.BackColor = BackColor;
        ErrorList.ForeColor = ForeColor;
        ErrorList.Text = string.Join(Environment.NewLine + Environment.NewLine, errors);
        ErrorList.Visible = errors.Count != 0;
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            StatusTimer.Dispose();
            ScanSource.Dispose();
            appIcon?.Dispose();
        }

        base.Dispose(disposing);
    }
}
