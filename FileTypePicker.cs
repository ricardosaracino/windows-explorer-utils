namespace ExplorerUtils;

internal sealed class FileTypePicker : Button {

    private const string All = "All file types";

    private readonly CheckedListBox list = new() {
        AccessibleName = "File types",
        CheckOnClick = true,
        BorderStyle = BorderStyle.None,
        IntegralHeight = false
    };

    private readonly ToolStripDropDown menu = new() { Padding = Padding.Empty };
    private readonly ToolStripControlHost host;
    private string[] extensions = [];
    private bool updating;

    public event Action? SelectionChanged;
    public HashSet<string>? Selected { get; private set; }

    public FileTypePicker() {

        Text = All;
        TextAlign = ContentAlignment.MiddleLeft;
        AccessibleName = "File type";
        UseMnemonic = false;
        host = new ToolStripControlHost(list) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
        menu.Items.Add(host);
        list.ItemCheck += CheckType;
        list.KeyDown += (_, e) => {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) {
                return;
            }

            e.SuppressKeyPress = true;
            menu.Close();
        };
    }

    public void Populate(IReadOnlyDictionary<string, int> counts) {

        updating = true;
        list.BeginUpdate();

        try {

            // Keep exhausted types at zero so a filtered batch never broadens the selection.
            if (extensions.Length == 0) {
                extensions = [.. counts.Keys.Order(FilePlan.PathComparer)];
            }

            list.Items.Clear();
            list.Items.Add(All, Selected is null ? CheckState.Checked :
                Selected.Count == 0 ? CheckState.Unchecked : CheckState.Indeterminate);

            foreach (var type in extensions) {
                list.Items.Add($"{Label(type)} ({counts.GetValueOrDefault(type):N0})",
                    Selected?.Contains(type) ?? true);
            }

        } finally {

            list.EndUpdate();
            updating = false;
        }
    }

    private static string Label(string extension) => extension.Length == 0 ? "No extension" : extension;

    private void CheckType(object? sender, ItemCheckEventArgs e) {

        if (updating) {
            return;
        }

        updating = true;
        var selected = new HashSet<string>(FilePlan.PathComparer);

        if (e is { Index: 0, CurrentValue: CheckState.Indeterminate }) {
            e.NewValue = CheckState.Checked;
        }

        for (var i = 1; i <= extensions.Length; i++) {
            if (e.Index == 0) {
                list.SetItemCheckState(i, e.NewValue);
            }

            // The current item is committed by WinForms only after this event returns.
            if (e.Index == i ? e.NewValue == CheckState.Checked : list.GetItemChecked(i)) {
                selected.Add(extensions[i - 1]);
            }
        }

        Selected = selected.Count == extensions.Length ? null : selected;
        var state = SpacePreview.SelectionState(selected.Count, extensions.Length);

        if (e.Index != 0) {
            list.SetItemCheckState(0, state);
        }

        updating = false;
        Text = state switch {
            CheckState.Checked => All,
            CheckState.Unchecked => "No file types",
            _ when selected.Count > 6 => $"{selected.Count:N0} file types",
            _ => string.Join(", ", selected.Select(Label))
        };
        SelectionChanged?.Invoke();
    }

    protected override void OnClick(EventArgs e) {

        base.OnClick(e);
        list.Font = Font;
        list.BackColor = Parent!.BackColor;
        list.ForeColor = Parent.ForeColor;
        host.Size = new Size(Width, Math.Min(LogicalToDeviceUnits(260), list.ItemHeight * list.Items.Count + 4));
        menu.Show(this, new Point(0, Height));
        list.Focus();
    }

    protected override void OnPaint(PaintEventArgs e) {

        base.OnPaint(e);
        var x = Width - LogicalToDeviceUnits(16);
        var y = Height / 2;
        var d = LogicalToDeviceUnits(4);
        using var pen = new Pen(Enabled ? Parent?.ForeColor ?? ForeColor : SystemColors.GrayText,
            LogicalToDeviceUnits(2));
        ReadOnlySpan<Point> arrow = [new(x - d, y - d / 2), new(x, y + d / 2), new(x + d, y - d / 2)];
        e.Graphics.DrawLines(pen, arrow);
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            menu.Dispose();
        }

        base.Dispose(disposing);
    }
}
