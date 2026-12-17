using System.ComponentModel;
using System.Diagnostics;
using LikeEdit.Core.Comparison;

namespace LikeEdit.Notepad;

/// <summary>A host can handle opening source files in its own editor workspace.</summary>
public sealed class ComparisonOpenFileEventArgs(string path) : EventArgs
{
    public string Path { get; } = path;
    public bool Handled { get; set; }
}

/// <summary>
/// Read-only file/directory comparison with independently disposable result tabs.
/// Unhandled OpenFileRequested events launch the adjacent Notepad application in a separate
/// process, so closing a standalone comparison cannot end an editor's unsaved-document lifetime.
/// </summary>
public sealed class ComparisonForm : Form
{
    private readonly MenuStrip _menu = new();
    private readonly ToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 3, 4, 3) };
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, SizeMode = TabSizeMode.Fixed, ItemSize = new Size(220, 28), ShowToolTips = true, AccessibleName = "Comparison tabs" };
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly ToolStripButton _previous, _next, _refresh, _cancel, _openLeft, _openRight;
    private readonly ToolStripMenuItem _showEqual;
    private Icon? _appIcon;
    private int _escapeCount;
    private string _displayStatus = "";

    private sealed class ComparisonPage(string left, string right) : TabPage
    {
        public string LeftPath { get; } = left;
        public string RightPath { get; } = right;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ComparisonResultView? View { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public CancellationTokenSource? Request { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Task? Work { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Generation { get; set; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string StateText { get; set; } = "Ready";
        public TableLayoutPanel BodyLayout { get; } = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
        public Label Message { get; } = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 2, 8, 2), BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText, UseMnemonic = false, Margin = Padding.Empty };
        public void SetMessage(string value)
        {
            StateText = value;
            Message.Text = value;
            BodyLayout.RowStyles[0].Height = string.IsNullOrEmpty(value) ? 0 : 34;
        }
    }

    public ComparisonForm(string leftPath, string rightPath, bool compareOnShown = true)
    {
        ArgumentNullException.ThrowIfNull(leftPath); ArgumentNullException.ThrowIfNull(rightPath);
        Text = "Compare — LikeEdit Notepad";
        StartPosition = FormStartPosition.CenterScreen; Size = new Size(1240, 790); MinimumSize = new Size(800, 480);
        Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Dpi;
        using (var stream = typeof(NotepadForm).Assembly.GetManifestResourceStream("LikeEdit.Notepad.AppIcon.ico"))
        {
            if (stream is not null) { using var icon = new Icon(stream); _appIcon = (Icon)icon.Clone(); Icon = _appIcon; }
        }
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("Compare two &files…", null, (_, _) => ChooseFiles());
        file.DropDownItems.Add("Compare two &directories…", null, (_, _) => ChooseDirectories());
        file.DropDownItems.Add(new ToolStripSeparator());
        var close = new ToolStripMenuItem("&Close comparison", null, (_, _) => CloseActiveComparison()) { ShortcutKeys = Keys.Control | Keys.W };
        file.DropDownItems.Add(close); file.DropDownItems.Add("E&xit", null, (_, _) => Close());
        var view = new ToolStripMenuItem("&View");
        _showEqual = new ToolStripMenuItem("Show &equal entries") { Checked = true, CheckOnClick = true };
        _showEqual.Click += (_, _) => { if (ActiveComparisonView is ComparisonDirectoryView directory) directory.ShowEqualEntries = _showEqual.Checked; };
        view.DropDownItems.Add(_showEqual);
        view.DropDownItems.Add("&Appearance toolbar", null, (_, _) => ActiveComparisonView?.FocusAppearanceToolbar());
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("Comparison &help", null, (_, _) => SetActiveMessage("Read-only comparison. F7 / Shift+F7: change navigation; F5: refresh; Ctrl+W: close tab; Alt+F10: appearance. Double-click directory files to inspect them. Four Escape presses return focus to the menu."));
        _menu.Items.AddRange([file, view, help]); MainMenuStrip = _menu;
        _previous = AddTool("Previous change", "Previous change (Shift+F7)", () => MoveChange(true));
        _next = AddTool("Next change", "Next change (F7)", () => MoveChange(false));
        _tools.Items.Add(new ToolStripSeparator());
        _refresh = AddTool("Refresh", "Refresh comparison (F5)", () => _ = RefreshActiveComparisonAsync());
        _cancel = AddTool("Cancel", "Cancel active comparison", CancelActiveComparison);
        _tools.Items.Add(new ToolStripSeparator());
        _openLeft = AddTool("Open left", "Open the left source in an ordinary editor", () => OpenSelectedSource(true));
        _openRight = AddTool("Open right", "Open the right source in an ordinary editor", () => OpenSelectedSource(false));
        _status.Items.Add(_statusText);
        _tabs.DrawItem += DrawTab;
        _tabs.MouseDown += TabMouseDown;
        _tabs.SelectedIndexChanged += (_, _) => { ResetEscapeGesture(); UpdateChrome(); };
        _tabMenu.Items.Add("Close comparison", null, (_, _) => CloseActiveComparison());
        _tabs.ContextMenuStrip = _tabMenu;
        Controls.Add(_tabs); Controls.Add(_tools); Controls.Add(_menu); Controls.Add(_status);
        _tools.Dock = DockStyle.Top; _menu.Dock = DockStyle.Top;
        if (compareOnShown)
        {
            ComparisonPage initial = AddPage(leftPath, rightPath);
            Shown += (_, _) => { if (_tabs.TabPages.Contains(initial)) initial.Work = RefreshPageAsync(initial); };
        }
        UpdateChrome();
    }

    public TabControl Results => _tabs;
    public int ComparisonCount => _tabs.TabPages.Count;
    public ComparisonResultView? ActiveComparisonView => ActivePage?.View;
    public bool IsBusy => ActivePage?.Request is not null;
    public string StatusText => _displayStatus;
    public Task? ActiveComparisonTask => ActivePage?.Work;
    public event EventHandler<ComparisonOpenFileEventArgs>? OpenFileRequested;
    private ComparisonPage? ActivePage => _tabs.SelectedTab as ComparisonPage;

    private ToolStripButton AddTool(string text, string tip, Action action)
    {
        var button = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, AutoToolTip = false };
        button.Click += (_, _) => { ResetEscapeGesture(); action(); }; _tools.Items.Add(button); return button;
    }

    private ComparisonPage AddPage(string left, string right)
    {
        left = NormalizePath(left); right = NormalizePath(right);
        var page = new ComparisonPage(left, right) { Text = DisplayName(left) + " ↔ " + DisplayName(right), ToolTipText = left + Environment.NewLine + right, Padding = Padding.Empty };
        page.BodyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.BodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); page.BodyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.BodyLayout.Controls.Add(page.Message, 0, 0);
        page.Controls.Add(page.BodyLayout); page.SetMessage("Ready to compare.");
        _tabs.TabPages.Add(page); _tabs.SelectedTab = page; return page;
    }

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return path; } // Invalid input is reported by the asynchronous comparison inside its tab.
    }

    private static string DisplayName(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    public ComparisonFileView ShowFileResult(FileComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var page = AddPage(result.LeftPath, result.RightPath); var view = new ComparisonFileView(result);
        InstallView(page, view); return view;
    }

    public ComparisonDirectoryView ShowDirectoryResult(DirectoryComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var page = AddPage(result.LeftPath, result.RightPath); var view = new ComparisonDirectoryView(result);
        InstallView(page, view); return view;
    }

    private void InstallView(ComparisonPage page, ComparisonResultView view)
    {
        ComparisonResultView? previous = page.View;
        if (previous is not null)
        {
            view.ThemeName = previous.ThemeName; view.SetCodeFont(previous.FontFamilyName, previous.FontSizeInPoints);
            if (view is ComparisonDirectoryView next && previous is ComparisonDirectoryView old) next.ShowEqualEntries = old.ShowEqualEntries;
            page.BodyLayout.Controls.Remove(previous); previous.Dispose();
        }
        page.View = view; page.BodyLayout.Controls.Add(view, 0, 1);
        if (view is ComparisonFileView file) file.PositionChanged += (_, _) => { if (!IsDisposed && ActivePage == page) UpdateChrome(); };
        if (view is ComparisonDirectoryView directory)
        {
            directory.EntryActivated += (_, e) => InspectEntry(page, e.Entry);
            directory.SelectionChanged += (_, _) => { if (!IsDisposed && ActivePage == page) UpdateChrome(); };
        }
        page.SetMessage(""); UpdateChrome();
    }

    public Task RefreshActiveComparisonAsync()
    {
        if (ActivePage is not { } page || IsDisposed) return Task.CompletedTask;
        return page.Work = RefreshPageAsync(page);
    }

    private async Task RefreshPageAsync(ComparisonPage page)
    {
        page.Request?.Cancel();
        int generation = ++page.Generation;
        using var request = new CancellationTokenSource(); page.Request = request;
        page.SetMessage("Comparing…  The existing result stays available until refresh completes."); UpdateChrome();
        try
        {
            object result = await Task.Run<object>(() =>
            {
                request.Token.ThrowIfCancellationRequested();
                FileAttributes left = File.GetAttributes(page.LeftPath), right = File.GetAttributes(page.RightPath);
                bool leftDirectory = (left & FileAttributes.Directory) != 0, rightDirectory = (right & FileAttributes.Directory) != 0;
                if (leftDirectory != rightDirectory) throw new IOException("Choose two files or two directories. A file cannot be compared with a directory.");
                return leftDirectory ? ComparisonService.CompareDirectories(page.LeftPath, page.RightPath, request.Token)
                    : ComparisonService.CompareFiles(page.LeftPath, page.RightPath, request.Token);
            }, request.Token);
            if (!IsCurrent(page, generation)) return;
            request.Token.ThrowIfCancellationRequested();
            ComparisonResultView view = result switch
            {
                FileComparisonResult file => new ComparisonFileView(file),
                DirectoryComparisonResult directory => new ComparisonDirectoryView(directory),
                _ => throw new InvalidOperationException("Unknown comparison result.")
            };
            InstallView(page, view);
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent(page, generation)) page.SetMessage("Comparison cancelled. Refresh to try again; any previous result is retained.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or System.Security.SecurityException)
        {
            if (IsCurrent(page, generation)) page.SetMessage("Unable to compare: " + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(page.Request, request)) page.Request = null;
            if (IsCurrent(page, generation)) UpdateChrome();
        }
    }

    private bool IsCurrent(ComparisonPage page, int generation) => !IsDisposed && !Disposing && !page.IsDisposed && _tabs.TabPages.Contains(page) && page.Generation == generation;

    public void CancelActiveComparison()
    {
        if (ActivePage is not { Request: { } request } page) return;
        request.Cancel(); page.SetMessage("Cancelling comparison…"); UpdateChrome();
    }

    public bool CloseActiveComparison()
    {
        if (ActivePage is not { } page) return false;
        page.Generation++; page.Request?.Cancel();
        _tabs.TabPages.Remove(page); page.Dispose(); UpdateChrome(); return true;
    }

    private void MoveChange(bool backwards)
    {
        if (ActiveComparisonView is ComparisonFileView file) file.MoveToChange(backwards);
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        if (IsDisposed || Disposing) return;
        var page = ActivePage;
        bool busy = page?.Request is not null;
        _refresh.Enabled = page is not null; _cancel.Enabled = busy;
        bool changes = page?.View is ComparisonFileView file && file.Result.ChangeStarts.Count > 0;
        _previous.Enabled = _next.Enabled = changes;
        _openLeft.Enabled = SourcePath(page, true) is not null; _openRight.Enabled = SourcePath(page, false) is not null;
        _showEqual.Enabled = page?.View is ComparisonDirectoryView;
        _showEqual.Checked = page?.View is not ComparisonDirectoryView directory || directory.ShowEqualEntries;
        string result = page?.View switch
        {
            ComparisonFileView f => f.Result.Summary + (f.CurrentChangeIndex >= 0 ? $"  Change {f.CurrentChangeIndex + 1} of {f.Result.ChangeStarts.Count}." : ""),
            ComparisonDirectoryView d => d.Result.Summary + (!d.Result.IsComplete ? "  INCOMPLETE" : ""),
            _ => "Use File to compare two files or directories."
        };
        _displayStatus = !string.IsNullOrEmpty(page?.StateText) ? page.StateText : result;
        _statusText.Text = _displayStatus.Replace("&", "&&", StringComparison.Ordinal);
        Text = page is null ? "Compare — LikeEdit Notepad" : DisplayName(page.LeftPath) + " ↔ " + DisplayName(page.RightPath) + " — Compare — LikeEdit Notepad";
    }

    private static string? SourcePath(ComparisonPage? page, bool left) => page?.View switch
    {
        ComparisonFileView => left ? page.LeftPath : page.RightPath,
        ComparisonDirectoryView directory when directory.SelectedEntry is { IsDirectory: false } entry && entry.Status is not (ComparisonStatus.Skipped or ComparisonStatus.Error or ComparisonStatus.TypeConflict)
            => left ? entry.LeftPath : entry.RightPath,
        _ => null
    };

    public bool OpenSelectedSource(bool left)
    {
        var page = ActivePage; string? path = SourcePath(page, left);
        if (path is null) { SetActiveMessage("Select a regular file on this side to open it."); return false; }
        string? root = page?.View is ComparisonDirectoryView ? (left ? page.LeftPath : page.RightPath) : null;
        return OpenSource(path, root);
    }

    private bool OpenSource(string path, string? root)
    {
        try
        {
            EnsureRegularFile(path, root);
            var args = new ComparisonOpenFileEventArgs(path); OpenFileRequested?.Invoke(this, args);
            if (args.Handled) return true;
            string assembly = typeof(NotepadForm).Assembly.Location;
            string executable = Path.Combine(Path.GetDirectoryName(assembly)!, "LikeEdit.Notepad.exe");
            var start = new ProcessStartInfo { UseShellExecute = false };
            if (File.Exists(executable)) start.FileName = executable;
            else
            {
                start.FileName = Environment.ProcessPath is string process && string.Equals(Path.GetFileNameWithoutExtension(process), "dotnet", StringComparison.OrdinalIgnoreCase) ? process : "dotnet";
                start.ArgumentList.Add(assembly);
            }
            start.ArgumentList.Add("--"); start.ArgumentList.Add(path);
            using var launched = Process.Start(start);
            if (launched is null) throw new IOException("The editor process could not be started.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or Win32Exception or System.Security.SecurityException)
        { SetActiveMessage("Unable to open source: " + ex.Message); return false; }
    }

    private void InspectEntry(ComparisonPage page, DirectoryEntryResult entry)
    {
        if (entry.Status is ComparisonStatus.Error or ComparisonStatus.Skipped or ComparisonStatus.TypeConflict || entry.IsDirectory)
        { SetActiveMessage(entry.Message ?? "This row is a directory, skipped entry or type conflict. Inspect the listed status; only regular files can be opened here."); return; }
        try
        {
            if (entry.LeftPath is not null) EnsureRegularFile(entry.LeftPath, page.LeftPath);
            if (entry.RightPath is not null) EnsureRegularFile(entry.RightPath, page.RightPath);
            if (entry.LeftPath is not null && entry.RightPath is not null)
            {
                var existing = _tabs.TabPages.Cast<ComparisonPage>().FirstOrDefault(p => SamePath(p.LeftPath, entry.LeftPath) && SamePath(p.RightPath, entry.RightPath));
                if (existing is not null) { _tabs.SelectedTab = existing; return; }
                var next = AddPage(entry.LeftPath, entry.RightPath); next.Work = RefreshPageAsync(next);
            }
            else if (entry.LeftPath is not null) OpenSource(entry.LeftPath, page.LeftPath);
            else if (entry.RightPath is not null) OpenSource(entry.RightPath, page.RightPath);
            else SetActiveMessage("No regular file is available for this entry.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { SetActiveMessage("Unable to inspect entry: " + ex.Message); }
    }

    private static bool SamePath(string first, string second) => string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static void EnsureRegularFile(string path, string? root)
    {
        string full = Path.GetFullPath(path);
        FileAttributes attributes = File.GetAttributes(full);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) throw new IOException("The source is not a regular file; directories, device files and symbolic links are not opened from comparison results.");
        if (root is not null)
        {
            string boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            string relative = Path.GetRelativePath(boundary, full);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IOException("The source no longer belongs to the compared directory.");
        }
        // Recheck every ancestor, including ancestors above a directory root, after the scan.
        for (string? current = full; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current)))
        {
            if ((File.GetAttributes(current) & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new IOException("Symbolic links and device paths are not followed.");
        }
    }

    private void SetActiveMessage(string message) { ActivePage?.SetMessage(message); UpdateChrome(); }

    private void ChooseFiles()
    {
        using var dialog = new OpenFileDialog { Title = "Compare — choose the left file", Filter = "All files (*.*)|*.*", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string left = dialog.FileName; dialog.Title = "Compare — choose the right file"; dialog.FileName = "";
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var page = AddPage(left, dialog.FileName); page.Work = RefreshPageAsync(page);
    }

    private void ChooseDirectories()
    {
        using var dialog = new FolderBrowserDialog { Description = "Compare — choose the left directory", UseDescriptionForTitle = true, ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string left = dialog.SelectedPath; dialog.Description = "Compare — choose the right directory"; dialog.SelectedPath = "";
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var page = AddPage(left, dialog.SelectedPath); page.Work = RefreshPageAsync(page);
    }

    private void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabCount) return;
        Rectangle bounds = _tabs.GetTabRect(e.Index);
        using (var brush = new SolidBrush(e.Index == _tabs.SelectedIndex ? SystemColors.Window : SystemColors.Control)) e.Graphics.FillRectangle(brush, bounds);
        TextRenderer.DrawText(e.Graphics, _tabs.TabPages[e.Index].Text, Font, new Rectangle(bounds.X + 7, bounds.Y + 5, bounds.Width - 32, bounds.Height - 7), SystemColors.ControlText, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        Rectangle close = CloseBounds(bounds);
        using var pen = new Pen(SystemColors.ControlText, 1.4F);
        e.Graphics.DrawLine(pen, close.Left + 3, close.Top + 3, close.Right - 3, close.Bottom - 3);
        e.Graphics.DrawLine(pen, close.Left + 3, close.Bottom - 3, close.Right - 3, close.Top + 3);
    }

    private static Rectangle CloseBounds(Rectangle tab) => new(tab.Right - 22, tab.Top + (tab.Height - 14) / 2, 14, 14);
    private void TabMouseDown(object? sender, MouseEventArgs e)
    {
        ResetEscapeGesture();
        for (int i = 0; i < _tabs.TabCount; i++)
        {
            Rectangle bounds = _tabs.GetTabRect(i); if (!bounds.Contains(e.Location)) continue;
            _tabs.SelectedIndex = i;
            if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left && CloseBounds(bounds).Contains(e.Location)) CloseActiveComparison();
            break;
        }
    }

    internal void ResetEscapeGesture() => _escapeCount = 0;
    internal bool ProcessComparisonKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if ((message.LParam.ToInt64() & (1L << 30)) != 0) return true;
            if (++_escapeCount >= 4)
            {
                ResetEscapeGesture(); _menu.Focus(); if (_menu.Items.Count > 0) _menu.Items[0].Select();
            }
            return true;
        }
        ResetEscapeGesture();
        if (keyData == Keys.F7 || keyData == (Keys.Shift | Keys.F7)) { MoveChange((keyData & Keys.Shift) != 0); return true; }
        if (keyData == Keys.F5) { _ = RefreshActiveComparisonAsync(); return true; }
        if (keyData == (Keys.Control | Keys.W)) { CloseActiveComparison(); return true; }
        if (keyData == (Keys.Alt | Keys.F10)) { ActiveComparisonView?.FocusAppearanceToolbar(); return true; }
        if (keyData is (Keys.Control | Keys.Oemplus) or (Keys.Control | Keys.Add)) { ActiveComparisonView?.ZoomFont(1); return true; }
        if (keyData is (Keys.Control | Keys.OemMinus) or (Keys.Control | Keys.Subtract)) { ActiveComparisonView?.ZoomFont(-1); return true; }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => ProcessComparisonKey(ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);
    protected override void OnDeactivate(EventArgs e) { ResetEscapeGesture(); base.OnDeactivate(e); }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (ComparisonPage page in _tabs.TabPages) { page.Generation++; page.Request?.Cancel(); }
            _tabMenu.Dispose(); _appIcon?.Dispose(); _appIcon = null;
        }
        base.Dispose(disposing);
    }
}
