using System.ComponentModel;

namespace LikeEdit.WinForms;

internal sealed class FindReplaceWindow : Form
{
    private readonly LikeEditControl _editor;
    private readonly TextBox _search = new() { Dock = DockStyle.Fill };
    private readonly TextBox _replacement = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _matchCase = new() { Text = "Match case", AutoSize = true };
    private readonly Label _result = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Button _replace = new() { Text = "Replace", AutoSize = true };
    private readonly Button _replaceAll = new() { Text = "Replace all", AutoSize = true };

    public FindReplaceWindow(LikeEditControl editor)
    {
        _editor = editor;
        _editor.VisibleChanged += EditorVisibleChanged;
        _editor.EditorStateChanged += EditorStateChanged;
        UpdateTargetTitle();
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(570, 184);
        MinimumSize = new Size(490, 220);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 5 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = "Find:", AutoSize = true, Margin = new Padding(3, 7, 12, 3) }, 0, 0);
        grid.Controls.Add(_search, 1, 0);
        grid.Controls.Add(new Label { Text = "Replace:", AutoSize = true, Margin = new Padding(3, 7, 12, 3) }, 0, 1);
        grid.Controls.Add(_replacement, 1, 1);
        grid.Controls.Add(_matchCase, 1, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        var previous = new Button { Text = "Previous", AutoSize = true };
        var next = new Button { Text = "Next", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        previous.Click += (_, _) => FindNext(true);
        next.Click += (_, _) => FindNext(false);
        _replace.Click += (_, _) => ReplaceOne();
        _replaceAll.Click += (_, _) => ReplaceEverywhere();
        close.Click += (_, _) => Close();
        buttons.Controls.AddRange(new Control[] { previous, next, _replace, _replaceAll, close });
        grid.Controls.Add(buttons, 0, 3);
        grid.SetColumnSpan(buttons, 2);
        grid.Controls.Add(_result, 0, 4);
        grid.SetColumnSpan(_result, 2);
        Controls.Add(grid);
        AcceptButton = next;
        CancelButton = close;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string SearchText { get => _search.Text; set => _search.Text = value; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AllowReplace
    {
        set { _replacement.Enabled = _replace.Enabled = _replaceAll.Enabled = value; }
    }
    public void FocusSearch() { _search.Focus(); _search.SelectAll(); }

    public void FindNext(bool backwards)
    {
        if (_editor.IsDisposed || !_editor.Visible || _search.Text.Length == 0) { _result.Text = "Enter text to find."; return; }
        try
        {
            bool found = _editor.Session.FindNext(_search.Text, _matchCase.Checked, backwards);
            _editor.EnsureCaretVisible();
            _result.Text = found ? "Match selected; search wraps at the end of the document." : "No match found.";
        }
        catch (ArgumentException ex) { _result.Text = ex.Message; }
    }

    private void ReplaceOne()
    {
        if (_editor.IsDisposed || !_editor.Visible || _editor.ReadOnly || _search.Text.Length == 0) return;
        try
        {
            var comparison = _matchCase.Checked ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (_editor.Session.HasSelection && string.Equals(_editor.Session.SelectedText, _search.Text, comparison))
                _editor.Session.ReplaceSelection(_replacement.Text);
            FindNext(false);
        }
        catch (ArgumentException ex) { _result.Text = ex.Message; }
    }

    private void ReplaceEverywhere()
    {
        if (_editor.IsDisposed || !_editor.Visible || _editor.ReadOnly || _search.Text.Length == 0) return;
        try
        {
            int count = _editor.Session.ReplaceAll(_search.Text, _replacement.Text, _matchCase.Checked);
            _result.Text = _editor.Session.StatusMessage;
            _editor.EnsureCaretVisible();
        }
        catch (ArgumentException ex) { _result.Text = ex.Message; }
    }
    private void EditorVisibleChanged(object? sender, EventArgs e)
    {
        if (!_editor.Visible && Visible) Hide();
    }

    private void EditorStateChanged(object? sender, EventArgs e) => UpdateTargetTitle();
    private void UpdateTargetTitle() => Text = "LikeEdit — Find / Replace — " +
        ((_editor.Parent as TabPage)?.Text ?? _editor.Document.DisplayName);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _editor.VisibleChanged -= EditorVisibleChanged;
            _editor.EditorStateChanged -= EditorStateChanged;
        }
        base.Dispose(disposing);
    }

}
