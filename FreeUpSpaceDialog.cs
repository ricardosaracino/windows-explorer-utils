using System.Diagnostics;

namespace ExplorerUtils;

internal sealed class FreeUpSpaceDialog : OperationDialog {

    private sealed record Review(FolderScan Scan, IReadOnlyList<string> Errors, Dictionary<string, int> Types);

    private sealed class DateFilter {

        public Label Label { get; }
        public ComboBox Choice { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        public DateTimePicker Start { get; } = Picker(DateTime.Today.AddYears(-1));
        public DateTimePicker End { get; } = Picker(DateTime.Today);
        public Label To { get; } = Caption("to");
        public bool Custom => Choice.SelectedIndex == (int)Age.Custom;

        public DateFilter(bool modified) {

            var name = modified ? "Date modified" : "Date created";
            Label = Caption(name);
            Choice.AccessibleName = name;
            Start.AccessibleName = name + " from";
            End.AccessibleName = name + " to";
            Choice.Items.Add("Any date");

            foreach (var age in new[] { "30 days", "3 months", "6 months", "1 year", "2 years" }) {
                Choice.Items.Add((modified ? "Not modified in " : "Older than ") + age);
            }

            Choice.Items.Add("Custom range");
            Choice.SelectedIndex = 0;
        }

        public DateRange Range(DateOnly today) => DateRange.For((Age)Choice.SelectedIndex, today,
            DateOnly.FromDateTime(Start.Value), DateOnly.FromDateTime(End.Value));

        private static DateTimePicker Picker(DateTime date) => new() {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd",
            Value = date
        };
    }

    private readonly Label heading = Caption("Free up space");
    private readonly Label typeLabel = Caption("File type");
    private readonly FileTypePicker types = new();
    private readonly Label sizeLabel = Caption("File size");

    private readonly TextBox minimum = new()
        { AccessibleName = "Minimum file size", PlaceholderText = "No minimum (e.g. 500 MB)" };

    private readonly TextBox maximum = new() { AccessibleName = "Maximum file size", PlaceholderText = "No limit" };
    private readonly Label to = Caption("to");
    private readonly DateFilter created = new(false);
    private readonly DateFilter modified = new(true);
    private readonly Label summary = Caption("");
    private readonly Label lastBatch = Caption("");
    private readonly SpaceGrid grid = new();
    private readonly Button delete = new() { Text = "&Delete", Enabled = false };
    private readonly Button cancel = new() { Text = "&Cancel" };

    private TaskCompletionSource<IReadOnlySet<string>?> decision =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly HashSet<string> excluded = new(StringComparer.Ordinal);
    private readonly Control[] filters;
    private volatile Review? review;
    private CancellationTokenSource? filtering;
    private SpacePreview? preview;
    private bool recycling;
    private readonly bool ready;

    public FreeUpSpaceDialog() {

        ErrorList.ScrollBars = ScrollBars.Vertical;
        Font = new Font("Segoe UI", 10);
        summary.TextAlign = ContentAlignment.MiddleRight;
        lastBatch.Visible = false;
        types.Padding = new Padding(6, 0, 24, 0);
        to.TextAlign = created.To.TextAlign = modified.To.TextAlign = ContentAlignment.MiddleCenter;

        filters = [
            types, minimum, maximum, created.Choice, created.Start, created.End,
            modified.Choice, modified.Start, modified.End
        ];
        Controls.AddRange(heading, typeLabel, sizeLabel, to, created.Label, created.To, modified.Label,
            modified.To, summary, grid, ErrorList, lastBatch, ProgressBar, delete, cancel);
        Controls.AddRange(filters);

        for (var i = 0; i < filters.Length; i++) {
            filters[i].TabIndex = i;
            filters[i].Enabled = false;
        }

        grid.TabIndex = filters.Length;
        delete.TabIndex = grid.TabIndex + 1;
        cancel.TabIndex = delete.TabIndex + 1;
        grid.Enabled = false;
        CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        delete.Click += (_, _) => Recycle();
        types.SelectionChanged += UpdatePreview;
        minimum.TextChanged += (_, _) => UpdatePreview();
        maximum.TextChanged += (_, _) => UpdatePreview();

        foreach (var date in new[] { created, modified }) {
            date.Choice.SelectedIndexChanged += (_, _) => {
                PerformLayout();
                UpdatePreview();
            };
            date.Start.ValueChanged += (_, _) => UpdatePreview();
            date.End.ValueChanged += (_, _) => UpdatePreview();
        }

        grid.SortChanged += UpdatePreview;
        grid.OpenItem += OpenItem;
        grid.ToggleAll += () => {
            if (preview is not { Count: > 0 } || recycling) {
                return;
            }

            preview.ToggleAll(excluded);
            ShowSelection();
        };
        grid.ToggleItem += item => {

            if (review is not { } current || preview is null || recycling) {
                return;
            }

            preview.Toggle(item, excluded, current.Scan.Files);
            ShowSelection();
        };
        Shown += (_, _) => {
            cancel.Focus();
            StatusTimer.Start();
        };

        FormClosing += (_, _) => {
            filtering?.Cancel();
            decision.TrySetResult(null);

            if (!recycling) {
                ScanSource.Cancel();
            }
        };

        MinimumSize = new Size(700, 480);
        ClientSize = new Size(892, 554);
        ready = true;
        PerformLayout();
    }

    private static Label Caption(string text) => new() {
        Text = text,
        TextAlign = ContentAlignment.MiddleLeft,
        UseMnemonic = false
    };

    // The shell worker waits only for its own decision. It never reads a control on the UI thread.
    public IReadOnlySet<string>? ReviewFiles(FolderScan result, IReadOnlyList<string> skipped) {

        var choice = decision;

        if (choice.Task.IsCompleted) {
            return null;
        }

        var counts = new Dictionary<string, int>(FilePlan.PathComparer);

        foreach (var file in result.Files) {
            ScanCancellation.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(file.Path).ToLowerInvariant();
            counts[extension] = counts.GetValueOrDefault(extension) + 1;
        }

        review = new Review(result, skipped, counts);

        return choice.Task.GetAwaiter().GetResult();
    }

    protected override void OnLoad(EventArgs e) {

        base.OnLoad(e);
        ConfigureDisplay();
        var screen = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
        CenterToScreen();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) {

        base.OnDpiChanged(e);
        ConfigureDisplay();
        PerformLayout();
    }

    private void ConfigureDisplay() {

        heading.Font = new Font("Segoe UI Semibold", LogicalToDeviceUnits(22), GraphicsUnit.Pixel);
        grid.Configure(BackColor, ForeColor);
    }

    protected override void OnLayout(LayoutEventArgs e) {

        base.OnLayout(e);

        if (!ready) {
            return;
        }

        var left = U(24);
        var right = ClientSize.Width - left;
        var width = right - left;
        var input = left + U(170);
        var gap = U(50);
        var half = (right - input - gap) / 2;
        var height = U(30);
        heading.SetBounds(left, U(12), width, U(34));
        typeLabel.SetBounds(left, U(56), input - left, height);
        types.SetBounds(input, U(56), right - input, height);
        sizeLabel.SetBounds(left, U(92), input - left, height);
        minimum.SetBounds(input, U(95), half, height);
        to.SetBounds(input + half, U(92), gap, height);
        maximum.SetBounds(input + half + gap, U(95), half, height);
        PlaceDate(created, U(128));
        PlaceDate(modified, U(164));
        var statusTop = U(202);
        var barHeight = U(10);
        var summaryLeft = ProgressBar.Visible ? right - U(300) : left;
        summary.SetBounds(summaryLeft, statusTop, right - summaryLeft, height);
        ProgressBar.SetBounds(left, statusTop + (height - barHeight) / 2, Math.Max(0, summaryLeft - left - U(16)),
            barHeight);
        var footer = ClientSize.Height - U(52);
        var buttonWidth = U(126);
        cancel.SetBounds(right - buttonWidth, footer, buttonWidth, U(33));
        delete.SetBounds(cancel.Left - U(12) - buttonWidth, footer, buttonWidth, U(33));
        var bottom = footer - U(14);
        ErrorList.SetBounds(left, bottom - U(54), width, U(54));
        grid.SetBounds(left, U(238), width, (ErrorList.Visible ? ErrorList.Top - U(8) : bottom) - U(238));
        lastBatch.SetBounds(left, footer, delete.Left - left - U(16), U(33));

        return;

        int U(int value) => LogicalToDeviceUnits(value);

        void PlaceDate(DateFilter date, int y) {

            date.Label.SetBounds(left, y, input - left, height);
            date.Start.Visible = date.End.Visible = date.To.Visible = date.Custom;
            var picker = U(126);
            var first = right - 2 * picker - gap;
            date.Choice.SetBounds(input, y + U(2), (date.Custom ? first - U(10) : right) - input, height);
            date.Start.SetBounds(first, y + U(2), picker, height);
            date.To.SetBounds(first + picker, y, gap, height);
            date.End.SetBounds(right - picker, y + U(2), picker, height);
        }
    }

    protected override void RefreshStatus() {

        if (Status.Finished) {
            StatusTimer.Stop();
            ShowErrors(Status.Errors);
            ProgressBar.Visible = false;
            summary.Text = recycling ? Status.Progress?.Description : "Scan could not finish.";
            cancel.Text = "&Close";
            cancel.Focus();

            return;
        }

        if (review is not { } pending) {
            if (Status.Progress is not { } current) {
                return;
            }

            if (current.ScanCounts is { } counts) {
                summary.Text = counts;
            } else if (current.Total > 0) {
                ProgressBar.ShowPercent(current.Percent);
                var files = current.FileCount();
                summary.Text = recycling ? $"Recycling {files}…" : $"{files} checked · {ProgressBar.Value}%";
            }

            return;
        }

        StatusTimer.Stop();
        ProgressBar.Visible = false;

        if (recycling) {
            recycling = false;
            lastBatch.Text = Status.Progress?.Description;
            lastBatch.Visible = true;
            cancel.Text = "&Close";
            delete.Visible = true;
        }

        types.Populate(pending.Types);
        ShowErrors(pending.Errors);

        foreach (var control in filters) {
            control.Enabled = true;
        }

        UpdatePreview();
    }

    private void ShowErrors(IReadOnlyList<string> failures) {

        SetErrors(failures);
        PerformLayout();
    }

    internal static ProcessStartInfo OpenRequest(PreviewItem item) {

        FilePlan.CheckParents(item.Path);

        if (item.IsFolder && !FolderScan.IsRegularFolder(File.GetAttributes(item.Path))) {
            throw new IOException("This folder is no longer available. Reopen Free up space to review it.");
        }

        if (item.File is { } file && ScannedFile.ReadMetadata(item.Path) != file) {
            throw new IOException("The file changed after the preview. Reopen Free up space to review it.");
        }

        return new ProcessStartInfo(item.Path) {
            UseShellExecute = true,
            Verb = item.IsFolder ? "explore" : "open",
            ErrorDialog = false
        };
    }

    private void OpenItem(PreviewItem item) {

        if (preview is null || recycling || review is not { } current) {
            return;
        }

        try {

            Process.Start(OpenRequest(item))?.Dispose();
            ShowErrors(current.Errors);

        } catch (Exception ex) when (FolderScan.IsFileError(ex) || ex is InvalidOperationException) {

            ShowErrors([FileOperations.FormatError(item.Path, ex), .. current.Errors]);
        }
    }

    private void UpdatePreview() {

        if (review is not { } current || recycling) {
            return;
        }

        filtering?.Cancel();
        preview = null;
        delete.Enabled = false;
        var today = DateOnly.FromDateTime(DateTime.Today);

        if (!FileSize.TryBound(minimum.Text, true, out var min) ||
            !FileSize.TryBound(maximum.Text, false, out var max)) {
            InvalidFilter("Enter a size in bytes, KB, MB, GB or TB.");

            return;
        }

        var filter = new SpaceFilter(types.Selected, min, max, created.Range(today), modified.Range(today));

        if (filter.Error is { } error) {
            InvalidFilter(error);

            return;
        }

        _ = BuildPreviewAsync(current.Scan, filter);
    }

    private async Task BuildPreviewAsync(FolderScan current, SpaceFilter filter) {

        using var source = new CancellationTokenSource();
        filtering = source;
        var token = source.Token;
        var sort = grid.SortBy;
        var descending = grid.Descending;
        var uncheckedPaths = new HashSet<string>(excluded, excluded.Comparer);
        summary.ForeColor = ForeColor;
        summary.Text = "Updating preview…";

        try {

            var result = await Task.Run(
                () => SpacePreview.Build(current, filter, uncheckedPaths, sort, descending, token), token);

            if (token.IsCancellationRequested || IsDisposed) {
                return;
            }

            preview = result;
            grid.Display(result);
            grid.Enabled = true;
            ShowSelection();

        } catch (OperationCanceledException) when (token.IsCancellationRequested) {

            // A newer filter request owns the visible rows and the Delete button.

        } catch (Exception ex) {

            if (!token.IsCancellationRequested && !IsDisposed) {
                InvalidFilter(ex.Message);
            }

        } finally {

            if (filtering == source) {
                filtering = null;
            }
        }
    }

    private void ShowSelection() {

        if (preview is null) {
            return;
        }

        grid.Invalidate();
        summary.Text = preview.Summary;
        delete.Enabled = preview.Selected.Count > 0;
    }

    private void InvalidFilter(string message) {

        grid.Display(null);
        summary.ForeColor = SystemInformation.HighContrast ? ForeColor :
            BackColor.GetBrightness() < 0.5f ? Color.LightSalmon : Color.Firebrick;
        summary.Text = message;
    }

    private void Recycle() {

        if (preview is not { Selected.Count: > 0 } current || filtering is not null || recycling) {
            return;
        }

        recycling = true;
        delete.Enabled = grid.Enabled = false;
        delete.Visible = lastBatch.Visible = false;

        foreach (var control in filters) {
            control.Enabled = false;
        }

        cancel.Text = "&Dismiss";
        cancel.Focus();
        ProgressBar.ShowPercent(0);
        ProgressBar.Visible = true;
        Status.Report(new OperationProgress("", 0, current.Selected.Count));
        summary.Text = "Rechecking files…";
        // Install the next decision before releasing the worker so Dismiss can end the next review.
        var choice = decision;
        decision = new TaskCompletionSource<IReadOnlySet<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        review = null;
        choice.SetResult(current.Selected);
        StatusTimer.Start();
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            filtering?.Cancel();
            decision.TrySetResult(null);
        }

        base.Dispose(disposing);
    }
}
