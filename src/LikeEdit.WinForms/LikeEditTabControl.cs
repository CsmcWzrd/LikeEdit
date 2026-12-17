using System.ComponentModel;
using LikeEdit.Core;

namespace LikeEdit.WinForms;

/// <summary>Embeddable tabbed workspace. File prompts and shutdown decisions are delegated to its host.</summary>
[DefaultEvent(nameof(HostCommandRequested))]
public class LikeEditTabControl : UserControl
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Multiline = false, HotTrack = true };
    private readonly Panel _pickerPanel = new() { Dock = DockStyle.Bottom, Visible = false, Height = 200, Padding = new Padding(1) };
    private readonly ListBox _picker = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Label _pickerHeading = new() { Dock = DockStyle.Top, Height = 28, Text = "  Open files — ↑/↓ or j/k, Enter to edit, Esc to cancel", TextAlign = ContentAlignment.MiddleLeft };
    private readonly List<LikeEditControl> _editors = new();
    private readonly Dictionary<LikeEditControl, string?> _titles = new();
    private EditorPalette _palette = EditorPalette.Dark;
    private Control? _exitFocusTarget;
    private LikeEditControl? _previousActive;
    private bool _changingTabs;
    private readonly HashSet<LikeEditControl> _closingEditors = new();
    private bool _showTabCloseButtons;
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly ToolStripMenuItem _closeTabMenuItem = new("Close tab") { ShortcutKeyDisplayString = "Ctrl+W" };
    private LikeEditControl? _tabMenuEditor;

    public LikeEditTabControl()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        Controls.Add(_tabs);
        Controls.Add(_pickerPanel);
        _pickerPanel.Controls.Add(_picker);
        _pickerPanel.Controls.Add(_pickerHeading);
        _tabs.SelectedIndexChanged += (_, _) => ActivateSelected();
        _tabs.MouseDown += TabsMouseDown;
        _tabs.DrawItem += DrawTab;
        _tabs.AccessibleName = "Open documents";
        _tabs.AccessibleDescription = "Document tabs. Press Ctrl+Tab to change documents or Ctrl+W to request closing the active document.";
        _tabMenu.Items.Add(_closeTabMenuItem);
        _closeTabMenuItem.Click += (_, _) =>
        {
            if (_tabMenuEditor is { IsDisposed: false } editor && _editors.Contains(editor)) CloseEditor(editor);
        };
        _picker.KeyDown += PickerKeyDown;
        _picker.DoubleClick += (_, _) => AcceptPicker();
        _pickerPanel.Resize += (_, _) => _picker.Invalidate();
        Palette = EditorPalette.Dark;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<LikeEditControl> Editors => _editors.AsReadOnly();
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LikeEditControl? ActiveEditor => _tabs.SelectedTab?.Tag as LikeEditControl;
    [Browsable(false)]
    public bool HasUnsavedChanges => _editors.Any(x => x.Document.IsDirty);
    [Browsable(false)]
    public bool IsBufferPickerVisible => _pickerPanel.Visible;

    /// <summary>Draw close buttons on tab headers. Every request still passes through DocumentClosing.</summary>
    [DefaultValue(false)]
    public bool ShowTabCloseButtons
    {
        get => _showTabCloseButtons;
        set
        {
            if (_showTabCloseButtons == value) return;
            _showTabCloseButtons = value;
            ApplyTabAppearance();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorPalette Palette
    {
        get => _palette;
        set
        {
            _palette = value ?? throw new ArgumentNullException(nameof(value));
            BackColor = _pickerPanel.BackColor = _pickerHeading.BackColor = value.StatusBackground;
            _pickerHeading.ForeColor = value.StatusForeground;
            _picker.BackColor = value.Background;
            _picker.ForeColor = value.Foreground;
            foreach (var editor in _editors) editor.Palette = value;
        }
    }

    [DefaultValue(null)]
    public Control? ExitFocusTarget
    {
        get => _exitFocusTarget;
        set { _exitFocusTarget = value; foreach (var editor in _editors) editor.ExitFocusTarget = value; }
    }

    public event EventHandler<EditorHostCommandEventArgs>? HostCommandRequested;
    public event EventHandler<EditorExitRequestedEventArgs>? ExitRequested;
    public event EventHandler<EditorEventArgs>? ActiveEditorChanged;
    public event EventHandler<DocumentClosingEventArgs>? DocumentClosing;
    public event EventHandler? WorkspaceChanged;
    public event EventHandler<EditorEventArgs>? EditorAdded;
    public event EventHandler<EditorEventArgs>? EditorRemoved;

    public LikeEditControl AddDocument(TextDocument document, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var editor = new LikeEditControl { Dock = DockStyle.Fill, Palette = Palette, ExitFocusTarget = ExitFocusTarget };
        editor.SetDocument(document);
        AddEditor(editor, title);
        return editor;
    }

    public LikeEditControl NewDocument(string text = "", string? title = null)
    {
        var editor = AddDocument(new TextDocument(text), title);
        editor.Session.EnterInsertMode();
        return editor;
    }

    public LikeEditControl OpenFile(string path)
    {
        string absolute = Path.GetFullPath(path);
        var existing = _editors.FirstOrDefault(x => string.Equals(x.Document.FilePath, absolute, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { ActivateEditor(existing); return existing; }
        var editor = AddDocument(TextDocument.Load(absolute));
        editor.Session.EnterInsertMode();
        return editor;
    }

    /// <summary>Transfers ownership of an unparented control to this workspace.</summary>
    public void AddEditor(LikeEditControl editor, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (editor.Parent is not null || _editors.Contains(editor)) throw new ArgumentException("The editor already has a host.", nameof(editor));
        editor.Dock = DockStyle.Fill;
        editor.ExitFocusTarget ??= ExitFocusTarget;
        var tab = new TabPage { Tag = editor, Padding = Padding.Empty };
        tab.Controls.Add(editor);
        _editors.Add(editor);
        _titles[editor] = title;
        editor.EditorStateChanged += EditorStateChanged;
        editor.HostCommandRequested += EditorHostCommand;
        editor.ExitRequested += EditorExit;
        RefreshTitle(editor);
        _tabs.TabPages.Add(tab);
        _tabs.SelectedTab = tab;
        editor.Focus();
        EditorAdded?.Invoke(this, new EditorEventArgs(editor));
        WorkspaceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ActivateEditor(LikeEditControl editor)
    {
        int index = _editors.IndexOf(editor);
        if (index < 0) throw new ArgumentException("The editor does not belong to this workspace.", nameof(editor));
        _tabs.SelectedIndex = index;
        editor.Session.ResetEscapeSequence();
        editor.Focus();
    }

    /// <summary>Requests close. A dirty document is retained unless the host saves it, explicitly cancels=false, or force=true is supplied.</summary>
    public bool CloseEditor(LikeEditControl editor, bool force = false)
    {
        if (!_editors.Contains(editor) || !_closingEditors.Add(editor)) return false;
        try
        {
            var args = new DocumentClosingEventArgs(editor, force) { Cancel = editor.Document.IsDirty && !force };
            DocumentClosing?.Invoke(this, args);
            if (args.Cancel) return false;
            // A host's callback may add/close another tab; never reuse its pre-callback index.
            int index = _editors.IndexOf(editor);
            if (index < 0) return true;
            HideBufferPicker(false);
            var page = _tabs.TabPages[index];
            editor.EditorStateChanged -= EditorStateChanged;
            editor.HostCommandRequested -= EditorHostCommand;
            editor.ExitRequested -= EditorExit;
            _editors.RemoveAt(index);
            _titles.Remove(editor);
            if (_tabMenuEditor == editor) _tabMenuEditor = null;
            _tabs.TabPages.Remove(page);
            try { EditorRemoved?.Invoke(this, new EditorEventArgs(editor)); }
            finally { page.Dispose(); }
            WorkspaceChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        finally { _closingEditors.Remove(editor); }
    }

    public bool CloseActiveDocument(bool force = false) => ActiveEditor is { } editor && CloseEditor(editor, force);

    public void NextTab(bool backwards = false)
    {
        if (_tabs.TabCount == 0) return;
        _tabs.SelectedIndex = (_tabs.SelectedIndex + (backwards ? -1 : 1) + _tabs.TabCount) % _tabs.TabCount;
        ActiveEditor?.Session.ResetEscapeSequence();
        ActiveEditor?.Focus();
    }

    public void ShowBufferPicker()
    {
        if (_editors.Count == 0) return;
        ActiveEditor?.Session.ResetEscapeSequence();
        _picker.BeginUpdate();
        _picker.Items.Clear();
        foreach (var editor in _editors) _picker.Items.Add($"{(editor.Document.IsDirty ? "* " : "  ")}{TabTitle(editor)}   {editor.Document.FilePath ?? "(unsaved)"}");
        _picker.SelectedIndex = Math.Max(0, _tabs.SelectedIndex);
        _picker.EndUpdate();
        _pickerPanel.Height = Math.Max(90, Height / 2);
        _pickerPanel.Visible = true;
        _picker.Focus();
    }

    public void HideBufferPicker(bool focusEditor = true)
    {
        _pickerPanel.Visible = false;
        ActiveEditor?.Session.ResetEscapeSequence();
        if (focusEditor) ActiveEditor?.Focus();
    }

    private void AcceptPicker()
    {
        int index = _picker.SelectedIndex;
        if (index < 0 || index >= _tabs.TabCount) return;
        _tabs.SelectedIndex = index;
        HideBufferPicker();
        ActiveEditor?.Session.EnterInsertMode();
    }

    private void PickerKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Escape: HideBufferPicker(); break;
            case Keys.Enter: AcceptPicker(); break;
            case Keys.J: if (_picker.SelectedIndex < _picker.Items.Count - 1) _picker.SelectedIndex++; break;
            case Keys.K: if (_picker.SelectedIndex > 0) _picker.SelectedIndex--; break;
            default: return;
        }
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void ActivateSelected()
    {
        if (_changingTabs) return;
        _previousActive?.Session.ResetEscapeSequence();
        _previousActive = ActiveEditor;
        if (ActiveEditor is { } editor)
        {
            editor.Session.ResetEscapeSequence();
            if (!_pickerPanel.Visible) editor.Focus();
            ActiveEditorChanged?.Invoke(this, new EditorEventArgs(editor));
        }
    }

    private void EditorStateChanged(object? sender, EventArgs e)
    {
        if (sender is LikeEditControl editor) RefreshTitle(editor);
        WorkspaceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EditorExit(object? sender, EditorExitRequestedEventArgs e) => ExitRequested?.Invoke(this, e);

    private void EditorHostCommand(object? sender, HostCommandEventArgs e)
    {
        if (sender is not LikeEditControl editor) return;
        var routed = new EditorHostCommandEventArgs(editor, e);
        HostCommandRequested?.Invoke(this, routed);
        if (routed.Handled) return;
        switch (e.Command)
        {
            case HostCommand.New: NewDocument(); break;
            case HostCommand.NextBuffer: NextTab(); break;
            case HostCommand.PreviousBuffer: NextTab(true); break;
            case HostCommand.Buffers: ShowBufferPicker(); break;
            case HostCommand.Close: CloseEditor(editor, e.Force); break;
        }
    }

    private string TabTitle(LikeEditControl editor) =>
        editor.Document.FilePath is not null ? Path.GetFileName(editor.Document.FilePath) : _titles.GetValueOrDefault(editor) ?? editor.Document.DisplayName;

    private void RefreshTitle(LikeEditControl editor)
    {
        // The page may not yet be inserted during construction.
        var page = editor.Parent as TabPage;
        if (page is null) return;
        page.Text = TabTitle(editor) + (editor.Document.IsDirty ? " *" : "");
        page.ToolTipText = editor.Document.FilePath ?? "Unsaved document";
        page.AccessibleName = page.Text;
        page.AccessibleDescription = page.ToolTipText + ". Right-click the tab for Close tab, or use Ctrl+W.";
        _tabs.ShowToolTips = true;
        if (ShowTabCloseButtons) _tabs.Invalidate();
    }

    private void TabsMouseDown(object? sender, MouseEventArgs e)
    {
        ActiveEditor?.Session.ResetEscapeSequence();
        for (int i = 0; i < _tabs.TabCount; i++)
        {
            Rectangle bounds = _tabs.GetTabRect(i);
            if (!bounds.Contains(e.Location) || _tabs.TabPages[i].Tag is not LikeEditControl editor) continue;
            if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left && ShowTabCloseButtons && TabCloseBounds(bounds).Contains(e.Location))
                CloseEditor(editor);
            else if (e.Button == MouseButtons.Right) ShowTabMenu(editor, e.Location);
            return;
        }
    }

    private void ShowTabMenu(LikeEditControl editor, Point location)
    {
        if (_changingTabs || editor.IsDisposed || !_editors.Contains(editor)) return;
        _tabMenuEditor = editor;
        _closeTabMenuItem.Enabled = true;
        _tabMenu.Show(_tabs, location);
    }

    private int ScaleTab(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96.0));

    private void ApplyTabAppearance()
    {
        if (_tabs is null || _changingTabs || IsDisposed) return;
        _tabs.DrawMode = ShowTabCloseButtons ? TabDrawMode.OwnerDrawFixed : TabDrawMode.Normal;
        _tabs.Padding = ShowTabCloseButtons ? new Point(ScaleTab(20), ScaleTab(5)) : new Point(ScaleTab(6), ScaleTab(3));
        _tabs.Invalidate();
    }

    private Rectangle TabCloseBounds(Rectangle tab)
    {
        int size = Math.Min(ScaleTab(18), Math.Max(1, tab.Height - ScaleTab(4)));
        return new Rectangle(tab.Right - size - ScaleTab(5), tab.Top + (tab.Height - size) / 2, size, size);
    }

    private void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (!ShowTabCloseButtons || _changingTabs || e.Index < 0 || e.Index >= _tabs.TabCount) return;
        bool selected = e.Index == _tabs.SelectedIndex;
        Color background = selected ? SystemColors.Window : SystemColors.Control;
        Color foreground = selected ? SystemColors.WindowText : SystemColors.ControlText;
        using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
        Rectangle close = TabCloseBounds(e.Bounds);
        var text = new Rectangle(e.Bounds.Left + ScaleTab(7), e.Bounds.Top,
            Math.Max(0, close.Left - e.Bounds.Left - ScaleTab(10)), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, _tabs.TabPages[e.Index].Text, _tabs.Font, text, foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        Rectangle glyph = Rectangle.Inflate(close, -ScaleTab(5), -ScaleTab(5));
        using (var pen = new Pen(foreground, Math.Max(1F, DeviceDpi / 96F)))
        {
            e.Graphics.DrawLine(pen, glyph.Left, glyph.Top, glyph.Right, glyph.Bottom);
            e.Graphics.DrawLine(pen, glyph.Left, glyph.Bottom, glyph.Right, glyph.Top);
        }
        if (selected && _tabs.Focused) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -2, -2));
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyTabAppearance();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Tab)) { NextTab(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.Tab)) { NextTab(true); return true; }
        if (_tabs.Focused && keyData == (Keys.Control | Keys.W)) { CloseActiveDocument(); return true; }
        if (_tabs.Focused && (keyData == Keys.Apps || keyData == (Keys.Shift | Keys.F10)) && ActiveEditor is { } editor)
        {
            Rectangle tab = _tabs.GetTabRect(_tabs.SelectedIndex);
            ShowTabMenu(editor, new Point(tab.Left, tab.Bottom));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _changingTabs = true;
            foreach (var editor in _editors)
            {
                editor.EditorStateChanged -= EditorStateChanged;
                editor.HostCommandRequested -= EditorHostCommand;
                editor.ExitRequested -= EditorExit;
            }
            _editors.Clear();
            _titles.Clear();
            _tabMenuEditor = null;
            _tabMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
