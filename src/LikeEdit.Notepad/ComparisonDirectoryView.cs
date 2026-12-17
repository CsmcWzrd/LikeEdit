using System.ComponentModel;
using System.Globalization;
using LikeEdit.Core.Comparison;

namespace LikeEdit.Notepad;

public sealed class ComparisonEntryEventArgs(DirectoryEntryResult entry) : EventArgs
{
    public DirectoryEntryResult Entry { get; } = entry;
}

/// <summary>Virtual, read-only recursive directory results. Activating a row requests inspection only.</summary>
public sealed class ComparisonDirectoryView : ComparisonResultView
{
    private readonly ComparisonGrid _grid = new() { AccessibleName = "Directory comparison results" };
    private readonly TextBox _roots = new() { Dock = DockStyle.Top, Height = 46, Multiline = true, ReadOnly = true, WordWrap = false, TabStop = false, BackColor = SystemColors.Control };
    private readonly Label _notice = new() { Dock = DockStyle.Bottom, Height = 46, AutoEllipsis = true, Padding = new Padding(8, 5, 50, 2), UseMnemonic = false };
    private DirectoryComparisonResult _result = new();
    private int[] _visible = [];
    private bool _showEqual = true;

    public ComparisonDirectoryView(DirectoryComparisonResult result)
    {
        _roots.Enter += (_, _) => (FindForm() as ComparisonForm)?.ResetEscapeGesture();
        _roots.MouseDown += (_, _) => (FindForm() as ComparisonForm)?.ResetEscapeGesture();
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RelativePath", HeaderText = "Relative path", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 240 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LeftBytes", HeaderText = "Left bytes", Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RightBytes", HeaderText = "Right bytes", Width = 120 });
        foreach (DataGridViewColumn column in _grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        _grid.Columns[2].DefaultCellStyle.Alignment = _grid.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        _grid.CellValueNeeded += CellValueNeeded;
        _grid.CellFormatting += CellFormatting;
        _grid.CellToolTipTextNeeded += (_, e) =>
        {
            if (EntryAt(e.RowIndex) is { } entry) e.ToolTipText = entry.RelativePath + (entry.Message is null ? "" : Environment.NewLine + entry.Message);
        };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ActivateSelectedEntry(); };
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ActivateSelectedEntry(); e.Handled = true; e.SuppressKeyPress = true; } };
        _grid.SelectionChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
        Controls.Add(_grid); Controls.Add(_roots); Controls.Add(_notice);
        SetResult(result); ApplyAppearance(); RevealAppearanceBar();
    }

    protected override Control PrimaryInput => _grid;
    public DirectoryComparisonResult Result => _result;
    public DataGridView Grid => _grid;
    public DirectoryEntryResult? SelectedEntry => EntryAt(_grid.CurrentCell?.RowIndex ?? -1);
    public int VisibleEntryCount => _visible.Length;
    public string Notice => _notice.Text;
    public string RootsText => _roots.Text;
    public event EventHandler<ComparisonEntryEventArgs>? EntryActivated;
    public event EventHandler? SelectionChanged;
    [DefaultValue(true)]
    public bool ShowEqualEntries
    {
        get => _showEqual;
        set { if (_showEqual == value) return; _showEqual = value; RebuildRows(); }
    }

    public void SetResult(DirectoryComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _result = result;
        _roots.Text = "LEFT  " + result.LeftPath + Environment.NewLine + "RIGHT  " + result.RightPath;
        RebuildRows();
    }

    public static string StatusLabel(ComparisonStatus status) => status switch
    {
        ComparisonStatus.LeftOnly => "Left only", ComparisonStatus.RightOnly => "Right only",
        ComparisonStatus.TypeConflict => "Type conflict", _ => status.ToString()
    };

    private DirectoryEntryResult? EntryAt(int row) => row >= 0 && row < _visible.Length ? _result.Entries[_visible[row]] : null;
    public bool ActivateSelectedEntry()
    {
        if (SelectedEntry is not { } entry) return false;
        EntryActivated?.Invoke(this, new ComparisonEntryEventArgs(entry)); return true;
    }

    private void RebuildRows()
    {
        _visible = Enumerable.Range(0, _result.Entries.Count).Where(i => _showEqual || _result.Entries[i].Status != ComparisonStatus.Equal).ToArray();
        _grid.RowCount = _visible.Length;
        _notice.Text = (_result.IsComplete ? "" : "INCOMPLETE — some entries could not be compared.  ") + _result.Summary +
            (_showEqual ? "" : "  Equal entries are hidden.") + "  Double-click a file to inspect it.";
        _notice.BackColor = _result.IsComplete ? SystemColors.Control : SystemColors.Info;
        _notice.ForeColor = _result.IsComplete ? SystemColors.ControlText : SystemColors.InfoText;
        _grid.Invalidate(); SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (EntryAt(e.RowIndex) is not { } entry) return;
        e.Value = e.ColumnIndex switch
        {
            0 => StatusLabel(entry.Status),
            1 => entry.RelativePath + (entry.IsDirectory ? Path.DirectorySeparatorChar.ToString() : ""),
            2 => entry.LeftSize?.ToString("N0", CultureInfo.CurrentCulture) ?? "—",
            3 => entry.RightSize?.ToString("N0", CultureInfo.CurrentCulture) ?? "—",
            _ => ""
        };
    }

    private void CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.CellStyle is null) return;
        if (EntryAt(e.RowIndex) is not { } entry) return;
        Color background = Palette.Background;
        if (ThemeName is not ("System" or "HighContrast"))
        {
            bool dark = ThemeName == "Dark";
            background = entry.Status switch
            {
                ComparisonStatus.LeftOnly => dark ? Color.FromArgb(67, 42, 48) : Color.FromArgb(255, 233, 234),
                ComparisonStatus.RightOnly => dark ? Color.FromArgb(35, 56, 81) : Color.FromArgb(229, 240, 255),
                ComparisonStatus.Different => dark ? Color.FromArgb(65, 58, 39) : Color.FromArgb(255, 248, 220),
                ComparisonStatus.Error or ComparisonStatus.TypeConflict => dark ? Color.FromArgb(79, 42, 42) : Color.FromArgb(255, 222, 214),
                ComparisonStatus.Skipped => Palette.Gutter,
                _ => background
            };
        }
        e.CellStyle.BackColor = background;
        e.CellStyle.ForeColor = Palette.Foreground;
        e.CellStyle.SelectionBackColor = Palette.Selection;
        e.CellStyle.SelectionForeColor = Palette.SelectionForeground;
    }

    protected override void ApplyAppearance()
    {
        _grid.BackgroundColor = Palette.Background; _grid.GridColor = Palette.Gutter;
        _grid.Font = CodeFont; _grid.DefaultCellStyle.Font = CodeFont;
        _grid.DefaultCellStyle.BackColor = Palette.Background; _grid.DefaultCellStyle.ForeColor = Palette.Foreground;
        _grid.SetUniformRowHeight(Math.Max(20, (int)Math.Ceiling(CodeFont.GetHeight()) + 7));
        _grid.Invalidate(); RevealAppearanceBar();
    }
}
