namespace LikeEdit.Notepad;

/// <summary>Searchable, most-recent-first file history. Opening is delegated to the owning editor.</summary>
public sealed class HistoryDialog : Form
{
    private string[] _paths;
    private string[] _visiblePaths = [];
    private readonly Action<string> _openFile;
    private readonly Action? _clearHistory;
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Search by file name or folder", AccessibleName = "Search file history" };
    private readonly ListView _files = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, ShowItemToolTips = true, Activation = ItemActivation.Standard, VirtualMode = true,
        AccessibleName = "File history", AccessibleDescription = "Most recent first. Select a file, then press Enter or double-click to open it."
    };
    private readonly Label _count = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 4, 0, 3) };
    private readonly TextBox _error = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None,
        BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText, TabStop = false,
        AccessibleName = "History error", ScrollBars = ScrollBars.Vertical
    };
    private readonly Button _open = new() { Text = "&Open", AutoSize = true, Enabled = false };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Button _clear = new() { Text = "Clear", AutoSize = true, AccessibleName = "Clear file history" };
    private bool _opening;

    public HistoryDialog(IEnumerable<string> paths, Action<string> openFile, Action? clearHistory = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(openFile);
        _paths = paths.Take(RecentFilesStore.MaximumHistoryCount).ToArray();
        _openFile = openFile;
        _clearHistory = clearHistory;
        Text = "History — LikeEdit Notepad";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(800, 490);
        MinimumSize = new Size(580, 330);
        Font = SystemFonts.MessageBoxFont;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        var searchPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        searchPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        searchPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        searchPanel.Controls.Add(new Label { Text = "Search file or path", AutoSize = true }, 0, 0);
        searchPanel.Controls.Add(_search, 0, 1);
        layout.Controls.Add(searchPanel, 0, 0);
        _files.Columns.Add("File", 230);
        _files.Columns.Add("Full path", 520);
        layout.Controls.Add(_files, 0, 1);
        layout.Controls.Add(_count, 0, 2);
        layout.Controls.Add(_error, 0, 3);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.Add(_cancel); actions.Controls.Add(_open); actions.Controls.Add(_clear);
        layout.Controls.Add(actions, 0, 4);
        Controls.Add(layout);
        AcceptButton = _open; CancelButton = _cancel;
        _search.TextChanged += (_, _) => RebuildList();
        _files.SelectedIndexChanged += (_, _) => { _open.Enabled = SelectedPath is not null && !_opening; _error.Clear(); };
        _files.RetrieveVirtualItem += (_, e) =>
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= _visiblePaths.Length) { e.Item = new ListViewItem(""); return; }
            string path = _visiblePaths[e.ItemIndex];
            var item = new ListViewItem(Path.GetFileName(path)) { ToolTipText = path };
            item.SubItems.Add(path); e.Item = item;
        };
        _files.ItemActivate += (_, _) => TryOpenSelectedFile();
        _open.Click += (_, _) => TryOpenSelectedFile();
        _clear.Enabled = clearHistory is not null;
        _clear.Click += (_, _) => TryClearHistory();
        Shown += (_, _) => _search.Focus();
        RebuildList();
    }

    public string? SelectedPath => _files.SelectedIndices.Count == 1 && _files.SelectedIndices[0] < _visiblePaths.Length ? _visiblePaths[_files.SelectedIndices[0]] : null;
    public int VisibleFileCount => _visiblePaths.Length;
    public string ErrorText => _error.Text;
    public TextBox SearchBox => _search;
    public ListView FileList => _files;
    public bool OpenEnabled => _open.Enabled;
    public IReadOnlyList<string> VisiblePaths => _visiblePaths.ToArray();

    public void SetFilter(string query) => _search.Text = query ?? "";

    public bool SelectPath(string path)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int index = Array.FindIndex(_visiblePaths, candidate => string.Equals(candidate, path, comparison));
        if (index < 0) return false;
        _files.SelectedIndices.Clear(); _files.SelectedIndices.Add(index);
        _files.FocusedItem = _files.Items[index]; _files.EnsureVisible(index);
        _open.Enabled = !_opening; return true;
    }

    public bool TryClearHistory()
    {
        if (_opening || _clearHistory is null) return false;
        _opening = true; _open.Enabled = false; _clear.Enabled = false; _error.Clear();
        try
        {
            _clearHistory();
            _paths = []; RebuildList();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException or System.Security.SecurityException)
        {
            _error.Text = "Could not clear saved history. " + ex.Message;
            return false;
        }
        finally
        {
            _opening = false;
            _open.Enabled = SelectedPath is not null;
            _clear.Enabled = true;
        }
    }

    public bool TryOpenSelectedFile()
    {
        if (_opening || SelectedPath is not string path) return false;
        _opening = true; _open.Enabled = false; _error.Clear();
        try
        {
            _openFile(path);
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException or System.Security.SecurityException)
        {
            _error.Text = "Could not open the selected file. " + ex.Message;
            return false;
        }
        finally
        {
            _opening = false;
            if (!IsDisposed) _open.Enabled = SelectedPath is not null;
        }
    }

    private void RebuildList()
    {
        string? selected = SelectedPath;
        string query = _search.Text.Trim();
        _files.BeginUpdate();
        try
        {
            _files.SelectedIndices.Clear();
            _visiblePaths = _paths.Where(path => query.Length == 0 || path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            _files.VirtualListSize = _visiblePaths.Length;
            _files.Invalidate();
        }
        finally { _files.EndUpdate(); }
        if (selected is null || !SelectPath(selected))
            if (_visiblePaths.Length > 0) { _files.SelectedIndices.Add(0); _files.FocusedItem = _files.Items[0]; }
        _open.Enabled = _visiblePaths.Length > 0 && !_opening;
        _count.Text = _paths.Length == 0 ? "No files in history yet. Open or save a file to add it." :
            _visiblePaths.Length == 0 ? "No matching files." : $"{_visiblePaths.Length:N0} of {_paths.Length:N0} files — most recent first";
        _error.Clear();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        if (keyData == Keys.Enter && (_search.ContainsFocus || _files.ContainsFocus)) { TryOpenSelectedFile(); return true; }
        if (keyData == Keys.Down && _search.ContainsFocus && _visiblePaths.Length > 0) { _files.Focus(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
