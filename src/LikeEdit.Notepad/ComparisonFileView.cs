using System.Globalization;
using System.Text;
using LikeEdit.Core;
using LikeEdit.Core.Comparison;
using LikeEdit.Syntax;

namespace LikeEdit.Notepad;

/// <summary>Two read-only virtual panes with aligned rows and synchronized vertical scrolling.</summary>
public sealed class ComparisonFileView : ComparisonResultView
{
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Size = new Size(900, 500), Orientation = Orientation.Vertical, SplitterWidth = 5, SplitterDistance = 450 };
    private readonly ComparisonGrid _left = new() { ScrollBars = ScrollBars.Horizontal, AccessibleName = "Left comparison text" };
    private readonly ComparisonGrid _right = new() { ScrollBars = ScrollBars.Both, AccessibleName = "Right comparison text" };
    private readonly TextBox _leftHeader = Header(), _rightHeader = Header();
    private readonly Label _notice = new() { Dock = DockStyle.Bottom, AutoEllipsis = true, Height = 42, Padding = new Padding(8, 5, 54, 2), BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText, UseMnemonic = false };
    private SyntaxCache? _leftSyntax, _rightSyntax;
    private bool _synchronizing;
    private int _change = -1;
    private int _leftLongest, _rightLongest;
    private string _baseNotice = "";
    private FileComparisonResult _result = new();

    public ComparisonFileView(FileComparisonResult result)
    {
        _split.Panel1MinSize = 120; _split.Panel2MinSize = 120;
        _split.Panel1.Controls.Add(_left); _split.Panel1.Controls.Add(_leftHeader);
        _split.Panel2.Controls.Add(_right); _split.Panel2.Controls.Add(_rightHeader);
        Controls.Add(_split); Controls.Add(_notice);
        foreach (var grid in new[] { _left, _right })
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Line", HeaderText = "Line", Width = 64, Frozen = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Text", HeaderText = "Text — read only", Width = 560, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns[0].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.CellValueNeeded += CellValueNeeded;
            grid.CellFormatting += CellFormatting;
            grid.CellPainting += PaintTextCell;
            grid.CellToolTipTextNeeded += CellToolTip;
            grid.Scroll += SyncScroll;
            grid.SelectionChanged += SyncSelection;
            grid.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.F7) { MoveToChange(e.Shift); e.Handled = true; e.SuppressKeyPress = true; }
            };
        }
        _left.WheelRows = ScrollRows;
        _split.Resize += (_, _) => FitMinimumWidths();
        SetResult(result);
        ApplyAppearance();
        RevealAppearanceBar();
    }

    private static TextBox Header()
    {
        var header = new TextBox { Dock = DockStyle.Top, ReadOnly = true, Multiline = true, Height = 46, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText, TabStop = false, WordWrap = false };
        header.Enter += (_, _) => (header.FindForm() as ComparisonForm)?.ResetEscapeGesture();
        header.MouseDown += (_, _) => (header.FindForm() as ComparisonForm)?.ResetEscapeGesture();
        return header;
    }
    protected override Control PrimaryInput => _right;
    public FileComparisonResult Result => _result;
    public DataGridView LeftGrid => _left;
    public DataGridView RightGrid => _right;
    public int SelectedAlignedRow => _right.CurrentCell?.RowIndex ?? -1;
    public int CurrentChangeIndex => _change;
    public string Notice => _notice.Text;
    public string LeftHeaderText => _leftHeader.Text;
    public string RightHeaderText => _rightHeader.Text;
    public event EventHandler? PositionChanged;

    public void SetResult(FileComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _leftSyntax?.Dispose(); _rightSyntax?.Dispose();
        _leftSyntax = _rightSyntax = null;
        _result = result; _change = -1;
        _leftHeader.Text = "LEFT  " + result.LeftPath + Environment.NewLine + (result.LeftEncoding ?? "Byte comparison");
        _rightHeader.Text = "RIGHT  " + result.RightPath + Environment.NewLine + (result.RightEncoding ?? "Byte comparison");
        _baseNotice = result.Summary + (string.IsNullOrEmpty(result.PreviewUnavailableReason) ? "" : "  " + result.PreviewUnavailableReason);
        if (result.RepresentationDifferent) _baseNotice += "  Encoding, BOM or line-ending bytes differ; decoded text is equal.";
        if (result.AlignmentWasCoarse) _baseNotice += "  Alignment uses a bounded coarse fallback.";
        _leftLongest = result.Lines.Count == 0 ? 0 : result.Lines.Max(l => DisplayLength(l.LeftText));
        _rightLongest = result.Lines.Count == 0 ? 0 : result.Lines.Max(l => DisplayLength(l.RightText));
        if (result.IsText && result.Lines.Count > 0)
        {
            _leftSyntax = CreateSyntax(result.Lines.Where(l => l.LeftLineNumber.HasValue).Select(l => l.LeftText), result.LeftPath);
            _rightSyntax = CreateSyntax(result.Lines.Where(l => l.RightLineNumber.HasValue).Select(l => l.RightText), result.RightPath);
        }
        _synchronizing = true;
        try { _left.RowCount = _right.RowCount = result.Lines.Count; _left.ClearSelection(); _right.ClearSelection(); }
        finally { _synchronizing = false; }
        FitMinimumWidths();
        _left.Invalidate(); _right.Invalidate();
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private static int DisplayLength(string text) => Math.Min(8192, text.Length + Math.Min(8192, text.Count(c => c == '\t') * 3));
    private static SyntaxCache CreateSyntax(IEnumerable<string> lines, string path) => new(new TextDocument(string.Join('\n', lines)), SyntaxHighlighter.Create(SyntaxLanguages.Detect(path)));

    private void CellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _result.Lines.Count) return;
        bool left = ReferenceEquals(sender, _left);
        DiffLine row = _result.Lines[e.RowIndex];
        int? number = left ? row.LeftLineNumber : row.RightLineNumber;
        e.Value = e.ColumnIndex == 0 ? number?.ToString(CultureInfo.InvariantCulture) ?? "" : left ? row.LeftText : row.RightText;
    }

    private Color Background(DiffLine row, bool left)
    {
        if (ThemeName is "System" or "HighContrast") return Palette.Background;
        if ((left ? row.LeftLineNumber : row.RightLineNumber) is null) return Palette.Gutter;
        if (row.Kind == DiffLineKind.Equal) return Palette.Background;
        if (ThemeName == "Dark") return left ? Color.FromArgb(67, 42, 48) : Color.FromArgb(35, 56, 81);
        return left ? Color.FromArgb(255, 233, 234) : Color.FromArgb(229, 240, 255);
    }

    private void CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.CellStyle is null) return;
        if (e.RowIndex < 0 || e.RowIndex >= _result.Lines.Count) return;
        bool left = ReferenceEquals(sender, _left);
        var row = _result.Lines[e.RowIndex];
        e.CellStyle.BackColor = Background(row, left);
        e.CellStyle.ForeColor = e.ColumnIndex == 0 ? Palette.LineNumber : Palette.Foreground;
        e.CellStyle.SelectionBackColor = e.CellStyle.BackColor;
        e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
        if (e.ColumnIndex == 0 && (left ? row.LeftLineNumber : row.RightLineNumber) is int number && row.Kind != DiffLineKind.Equal)
        {
            e.Value = (left ? "− " : "+ ") + number.ToString(CultureInfo.InvariantCulture);
            e.FormattingApplied = true;
        }
    }

    private void CellToolTip(object? sender, DataGridViewCellToolTipTextNeededEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _result.Lines.Count) return;
        bool left = ReferenceEquals(sender, _left); var row = _result.Lines[e.RowIndex];
        int? line = left ? row.LeftLineNumber : row.RightLineNumber;
        e.ToolTipText = line is null ? "No corresponding line on this side." : (left ? row.LeftText : row.RightText) +
            (!(left ? row.LeftHasNewline : row.RightHasNewline) ? Environment.NewLine + "[No newline at end of file]" : "");
    }

    private void PaintTextCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _result.Lines.Count || e.ColumnIndex != 1 || e.Graphics is not Graphics graphics) return;
        bool left = ReferenceEquals(sender, _left);
        var row = _result.Lines[e.RowIndex];
        using (var brush = new SolidBrush(Background(row, left))) graphics.FillRectangle(brush, e.CellBounds);
        e.Paint(e.CellBounds, DataGridViewPaintParts.Border);
        var clip = Rectangle.Intersect(e.ClipBounds, new Rectangle(e.CellBounds.X + 4, e.CellBounds.Y + 1, Math.Max(0, e.CellBounds.Width - 8), Math.Max(0, e.CellBounds.Height - 2)));
        var saved = graphics.Save();
        try
        {
            graphics.SetClip(clip);
            string original = left ? row.LeftText : row.RightText;
            string text = original.Length <= 8192 ? original : original[..TextNavigation.ClampToBoundary(original, 8192)];
            int? line = left ? row.LeftLineNumber : row.RightLineNumber;
            var cache = left ? _leftSyntax : _rightSyntax;
            IReadOnlyList<SyntaxToken> tokens = line is int n && cache is not null ? cache.GetLineTokens(n - 1) : Array.Empty<SyntaxToken>();
            int offset = 0, column = 0, x = e.CellBounds.X + 5;
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
            void Draw(int start, int length, Color color)
            {
                if (length <= 0 || start >= text.Length) return;
                length = Math.Min(length, text.Length - start);
                var expanded = new StringBuilder(length);
                foreach (char character in text.AsSpan(start, length))
                {
                    if (character == '\t') { int spaces = 4 - column % 4; expanded.Append(' ', spaces); column += spaces; }
                    else { expanded.Append(char.IsControl(character) ? '·' : character); column++; }
                }
                string part = expanded.ToString();
                int width = TextRenderer.MeasureText(graphics, part, CodeFont, Size.Empty, flags).Width;
                if (x + width >= clip.Left && x < clip.Right)
                    TextRenderer.DrawText(graphics, part, CodeFont, new Point(x, e.CellBounds.Y + 3), color, flags);
                x += width;
            }
            foreach (var token in tokens)
            {
                if (token.Start >= text.Length || x >= clip.Right) break;
                if (token.Start > offset) Draw(offset, token.Start - offset, Palette.Foreground);
                Draw(token.Start, token.Length, Palette.For(token.Kind));
                offset = Math.Min(text.Length, token.Start + token.Length);
            }
            if (offset < text.Length && x < clip.Right) Draw(offset, text.Length - offset, Palette.Foreground);
        }
        finally { graphics.Restore(saved); }
        if ((e.State & DataGridViewElementStates.Selected) != 0)
        {
            using var pen = new Pen(Palette.Caret);
            graphics.DrawRectangle(pen, e.CellBounds.X + 1, e.CellBounds.Y + 1, Math.Max(0, e.CellBounds.Width - 3), Math.Max(0, e.CellBounds.Height - 3));
        }
        e.Handled = true;
    }

    private void SyncScroll(object? sender, ScrollEventArgs e)
    {
        if (_synchronizing || e.ScrollOrientation != ScrollOrientation.VerticalScroll) return;
        var source = (DataGridView)sender!; var target = ReferenceEquals(source, _left) ? _right : _left;
        int row = source.FirstDisplayedScrollingRowIndex;
        if (row >= 0 && row < target.RowCount)
        {
            _synchronizing = true;
            try { target.FirstDisplayedScrollingRowIndex = row; }
            finally { _synchronizing = false; }
        }
    }

    private void SyncSelection(object? sender, EventArgs e)
    {
        if (_synchronizing) return;
        var source = (DataGridView)sender!; var target = ReferenceEquals(source, _left) ? _right : _left;
        if (source.CurrentCell is not { } cell || cell.RowIndex < 0 || cell.RowIndex >= target.RowCount) return;
        _synchronizing = true;
        try
        {
            target.CurrentCell = target.Rows[cell.RowIndex].Cells[1];
            if (source.FirstDisplayedScrollingRowIndex >= 0)
                target.FirstDisplayedScrollingRowIndex = source.FirstDisplayedScrollingRowIndex;
        }
        finally { _synchronizing = false; }
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ScrollRows(int amount)
    {
        if (_right.RowCount == 0) return;
        int first = Math.Max(0, _right.FirstDisplayedScrollingRowIndex);
        _right.FirstDisplayedScrollingRowIndex = Math.Clamp(first + amount, 0, _right.RowCount - 1);
    }

    public bool MoveToChange(bool backwards = false)
    {
        if (_result.ChangeStarts.Count == 0) return false;
        _change = _change < 0 ? (backwards ? _result.ChangeStarts.Count - 1 : 0) :
            (_change + (backwards ? -1 : 1) + _result.ChangeStarts.Count) % _result.ChangeStarts.Count;
        int row = _result.ChangeStarts[_change];
        if (row < 0 || row >= _right.RowCount) return false;
        _right.CurrentCell = _right.Rows[row].Cells[1];
        _right.FirstDisplayedScrollingRowIndex = row;
        _right.Focus(); PositionChanged?.Invoke(this, EventArgs.Empty); return true;
    }

    protected override void ApplyAppearance()
    {
        foreach (var grid in new[] { _left, _right })
        {
            grid.BackgroundColor = Palette.Background;
            grid.GridColor = Palette.Gutter;
            grid.Font = CodeFont; grid.DefaultCellStyle.Font = CodeFont;
            grid.DefaultCellStyle.BackColor = Palette.Background; grid.DefaultCellStyle.ForeColor = Palette.Foreground;
            _synchronizing = true;
            try { grid.SetUniformRowHeight(Math.Max(18, (int)Math.Ceiling(CodeFont.GetHeight()) + 6)); }
            finally { _synchronizing = false; }
            grid.Invalidate();
        }
        FitMinimumWidths(); RevealAppearanceBar();
    }

    private void FitMinimumWidths()
    {
        if (_left.Columns.Count < 2 || _right.Columns.Count < 2) return;
        float cell = Math.Max(3, TextRenderer.MeasureText("M", CodeFont, Size.Empty, TextFormatFlags.NoPadding).Width);
        int gutter = Math.Clamp((int)Math.Ceiling(cell * (Math.Max(1, _result.Lines.Count).ToString(CultureInfo.InvariantCulture).Length + 3)) + 10, 52, 300);
        _left.Columns[0].Width = _right.Columns[0].Width = gutter;
        _left.Columns[1].Width = Math.Max(Math.Max(200, _left.ClientSize.Width - gutter - 2), Math.Min(32000, (int)Math.Ceiling(_leftLongest * cell + 12)));
        _right.Columns[1].Width = Math.Max(Math.Max(200, _right.ClientSize.Width - gutter - 20), Math.Min(32000, (int)Math.Ceiling(_rightLongest * cell + 12)));
        bool displayLimited = Math.Max(_leftLongest, _rightLongest) * cell + 12 > 32000 || _result.Lines.Any(l => l.LeftText.Length > 8192 || l.RightText.Length > 8192);
        _notice.Text = _baseNotice + (displayLimited ? "  Long lines are display-limited (8,192 UTF-16 units / 32,000 px); Ctrl+C copies the full selected row. Open left/right to inspect the source." : "");
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_split.Width > 260) _split.SplitterDistance = _split.Width / 2;
        RevealAppearanceBar();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { _leftSyntax?.Dispose(); _rightSyntax?.Dispose(); _leftSyntax = _rightSyntax = null; }
        base.Dispose(disposing);
    }
}
