using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms.VisualStyles;

namespace ExplorerUtils;

// A virtual grid keeps the preview tied to scanned paths even when rows move or disappear.
internal sealed class SpaceGrid : DataGridView {

    private readonly HashSet<string> collapsed = new(FilePlan.PathComparer);
    private const int RootCheckLeft = 30;
    private const int BoxSize = 17;
    private Font folderFont;
    private List<PreviewItem> items = [];
    private SpacePreview? preview;

    public event Action<PreviewItem>? ToggleItem;
    public event Action? ToggleAll;
    public event Action<PreviewItem>? OpenItem;
    public event Action? SortChanged;

    public SpaceColumn SortBy { get; private set; } = SpaceColumn.Size;
    public bool Descending { get; private set; } = true;

    public SpaceGrid() {

        AccessibleName = "Files to review";
        DoubleBuffered = true;
        VirtualMode = true;
        ReadOnly = true;
        MultiSelect = false;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false;
        AutoGenerateColumns = false;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        BorderStyle = BorderStyle.FixedSingle;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        EnableHeadersVisualStyles = false;
        folderFont = new Font(Font, FontStyle.Bold);
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        foreach (var (title, width) in new[]
                     { ("Name", 42), ("Size", 16), ("Date created", 21), ("Date modified", 21) }) {
            Columns.Add(new DataGridViewTextBoxColumn {
                HeaderText = title,
                FillWeight = width,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
        }

        ShowDirection();
        CellValueNeeded += (_, e) => {

            if (e.RowIndex < 0 || e.RowIndex >= items.Count) {
                return;
            }

            var row = items[e.RowIndex];
            e.Value = (SpaceColumn)e.ColumnIndex switch {
                SpaceColumn.Name => row.Name,
                SpaceColumn.Size => FileSize.Format(row.Bytes),
                SpaceColumn.Created => row.Created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => row.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };
        };
        CellToolTipTextNeeded += (_, e) => {

            if (e.RowIndex >= 0 && e.RowIndex < items.Count) {
                e.ToolTipText = items[e.RowIndex].Path;
            }
        };
        ColumnHeaderMouseClick += (_, e) => {

            if (e.Button != MouseButtons.Left || e.ColumnIndex < 0) {
                return;
            }

            if (e.ColumnIndex == 0 && e.X >= LogicalToDeviceUnits(RootCheckLeft - 3) &&
                e.X <= LogicalToDeviceUnits(RootCheckLeft + BoxSize + 3)) {
                if (preview is { Count: > 0 }) {
                    ToggleAll?.Invoke();
                }

                return;
            }

            Descending = (int)SortBy == e.ColumnIndex && !Descending;
            SortBy = (SpaceColumn)e.ColumnIndex;
            ShowDirection();
            SortChanged?.Invoke();
        };
    }

    public void Configure(Color background, Color foreground) {

        var dark = background.GetBrightness() < 0.5f;
        folderFont.Dispose();
        folderFont = new Font(Font, FontStyle.Bold);
        BackgroundColor = DefaultCellStyle.BackColor = background;
        DefaultCellStyle.ForeColor = ColumnHeadersDefaultCellStyle.ForeColor = foreground;
        DefaultCellStyle.SelectionForeColor = SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
        GridColor = SystemColors.ControlDark;
        ColumnHeadersDefaultCellStyle.BackColor = SystemInformation.HighContrast ? SystemColors.Control :
            dark ? Color.FromArgb(50, 50, 50) : Color.FromArgb(243, 243, 243);
        ColumnHeadersDefaultCellStyle.SelectionBackColor = ColumnHeadersDefaultCellStyle.BackColor;
        ColumnHeadersDefaultCellStyle.SelectionForeColor = foreground;
        ColumnHeadersDefaultCellStyle.Font = Font;
        ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        ColumnHeadersDefaultCellStyle.Padding =
            DefaultCellStyle.Padding = new Padding(LogicalToDeviceUnits(7), 0, 0, 0);
        Columns[0].HeaderCell.Style.Padding = new Padding(LogicalToDeviceUnits(RootCheckLeft + BoxSize + 5), 0, 0, 0);
        RowTemplate.Height = Math.Max(LogicalToDeviceUnits(28), folderFont.Height + LogicalToDeviceUnits(8));
        ColumnHeadersHeight = RowTemplate.Height + LogicalToDeviceUnits(4);

        foreach (DataGridViewColumn column in Columns) {
            column.MinimumWidth = LogicalToDeviceUnits(column.Index switch { 0 => 170, 1 => 96, _ => 138 });
        }
    }

    private void ShowDirection() {

        foreach (DataGridViewColumn column in Columns) {
            var caption = column.HeaderText.TrimEnd(' ', '▲', '▼');
            column.HeaderText = column.Index != (int)SortBy ? caption : caption + (Descending ? "  ▼" : "  ▲");
        }
    }

    public void Display(SpacePreview? value) {

        var current = CurrentCell?.RowIndex ?? -1;
        var path = current >= 0 && current < items.Count ? items[current].Path : null;
        var top = FirstDisplayedScrollingRowIndex;
        preview = value;
        items = preview?.Visible(collapsed) ?? [];
        RowCount = items.Count;
        var index = path is null ? -1 : items.FindIndex(row => path == row.Path);

        if (index >= 0) {
            CurrentCell = this[0, index];
        }

        if (top >= 0 && items.Count > 0) {
            FirstDisplayedScrollingRowIndex = Math.Min(top, items.Count - 1);
        }

        ClearSelection();
        Invalidate();
    }

    private int CheckLeft(PreviewItem row) =>
        Math.Min(LogicalToDeviceUnits(RootCheckLeft + row.Depth * 18), Columns[0].Width - LogicalToDeviceUnits(94));

    private int CheckRight(PreviewItem row) => CheckLeft(row) + LogicalToDeviceUnits(BoxSize + 3);

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e) {

        if (e is { RowIndex: -1, ColumnIndex: 0, Graphics: { } header }) {
            e.Paint(e.ClipBounds, e.PaintParts);
            var cell = e.CellBounds;
            DrawCheckBox(header, cell.Left + LogicalToDeviceUnits(RootCheckLeft), cell.Top + cell.Height / 2,
                preview?.State ?? CheckState.Unchecked, false);
            e.Handled = true;

            return;
        }

        if (e.RowIndex < 0 || e.RowIndex >= items.Count || e.ColumnIndex < 0 || e.Graphics is not { } graphics) {
            base.OnCellPainting(e);

            return;
        }

        var row = items[e.RowIndex];
        var folder = row.IsFolder;
        var font = folder ? folderFont : Font;
        var selected = (e.State & DataGridViewElementStates.Selected) != 0;
        var color = selected ? DefaultCellStyle.SelectionForeColor : DefaultCellStyle.ForeColor;
        var bounds = e.CellBounds;
        var inset = LogicalToDeviceUnits(8);
        e.PaintBackground(e.ClipBounds, true);

        if (e.ColumnIndex == 0) {
            var center = bounds.Top + bounds.Height / 2;
            var left = bounds.Left + CheckLeft(row);

            if (folder) {
                var x = left - LogicalToDeviceUnits(14);
                var d = LogicalToDeviceUnits(4);
                using var pen = new Pen(color, LogicalToDeviceUnits(2));
                ReadOnlySpan<Point> arrow = collapsed.Contains(row.Path)
                    ? [new(x - d / 2, center - d), new(x + d / 2, center), new(x - d / 2, center + d)]
                    : [new(x - d, center - d / 2), new(x, center + d / 2), new(x + d, center - d / 2)];
                graphics.DrawLines(pen, arrow);
            }

            DrawCheckBox(graphics, left, center, row.State, selected);
            inset += left - bounds.Left + LogicalToDeviceUnits(BoxSize);
        }

        var rect = bounds with { X = bounds.X + inset, Width = bounds.Width - inset - LogicalToDeviceUnits(3) };
        TextRenderer.DrawText(graphics, e.FormattedValue as string, font, rect, color,
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);

        if (Focused && CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex)) {
            ControlPaint.DrawFocusRectangle(graphics, bounds, color, BackgroundColor);
        }

        e.Handled = true;
    }

    private void DrawCheckBox(Graphics graphics, int x, int center, CheckState state, bool selected) {

        var size = LogicalToDeviceUnits(BoxSize);

        if (SystemInformation.HighContrast) {
            var native = state switch {
                CheckState.Checked => CheckBoxState.CheckedNormal,
                CheckState.Indeterminate => CheckBoxState.MixedNormal,
                _ => CheckBoxState.UncheckedNormal
            };
            var glyph = CheckBoxRenderer.GetGlyphSize(graphics, native);
            CheckBoxRenderer.DrawCheckBox(graphics, new Point(x + (size - glyph.Width) / 2, center - glyph.Height / 2),
                native);

            return;
        }

        var saved = graphics.Save();

        try {

            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TranslateTransform(x, center - size / 2f);
            var scale = size / (float)BoxSize;
            graphics.ScaleTransform(scale, scale);
            var radius = new SizeF(4, 4);

            if (state == CheckState.Unchecked) {
                var outline = selected
                    ? Color.White
                    : BackgroundColor.GetBrightness() < 0.5f
                        ? Color.Silver
                        : Color.DimGray;
                using var border = new Pen(outline, 1.5f);
                graphics.DrawRoundedRectangle(border, new RectangleF(1, 1, BoxSize - 2, BoxSize - 2), radius);

                return;
            }

            var blue = Color.FromArgb(0, 111, 210);
            using var fill = new SolidBrush(selected ? Color.White : blue);
            graphics.FillRoundedRectangle(fill, new RectangleF(0, 0, BoxSize, BoxSize), radius);
            using var mark = new Pen(selected ? blue : Color.White, 2);
            mark.StartCap = mark.EndCap = LineCap.Round;
            mark.LineJoin = LineJoin.Round;

            if (state == CheckState.Indeterminate) {
                graphics.DrawLine(mark, 4, 8.5f, 13, 8.5f);
            } else {
                ReadOnlySpan<PointF> check = [new(4, 8.5f), new(7, 11.5f), new(13, 5.5f)];
                graphics.DrawLines(mark, check);
            }

        } finally {

            graphics.Restore(saved);
        }
    }

    private void Expand(PreviewItem row, bool expand) {

        if (expand) {
            collapsed.Remove(row.Path);
        } else {
            collapsed.Add(row.Path);
        }

        Display(preview);
    }

    protected override void OnCellMouseClick(DataGridViewCellMouseEventArgs e) {

        base.OnCellMouseClick(e);

        if (e.Button != MouseButtons.Left || e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= items.Count) {
            return;
        }

        var row = items[e.RowIndex];
        var x = e.X - CheckLeft(row);

        if (x >= -LogicalToDeviceUnits(3) && e.X <= CheckRight(row)) {
            ToggleItem?.Invoke(row);
        } else if (row.IsFolder && x < 0 && x >= -LogicalToDeviceUnits(25)) {
            Expand(row, collapsed.Contains(row.Path));
        }
    }

    protected override void OnCellMouseDoubleClick(DataGridViewCellMouseEventArgs e) {

        base.OnCellMouseDoubleClick(e);

        if (!Enabled || e.Button != MouseButtons.Left || e.ColumnIndex < 0 ||
            e.RowIndex < 0 || e.RowIndex >= items.Count) {
            return;
        }

        var row = items[e.RowIndex];

        if (e.ColumnIndex != 0 || e.X > CheckRight(row)) {
            OpenItem?.Invoke(row);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e) {

        if (CurrentCell is { } cell && cell.RowIndex < items.Count) {
            var row = items[cell.RowIndex];

            if (e.KeyCode == Keys.Space) {
                ToggleItem?.Invoke(row);
                e.Handled = true;

                return;
            }

            if (row.IsFolder && e.KeyCode is Keys.Left or Keys.Right) {
                Expand(row, e.KeyCode == Keys.Right);
                e.Handled = true;

                return;
            }
        }

        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing) {

        if (disposing) {
            folderFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
