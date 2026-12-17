using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using LikeEdit.Core;
using LikeEdit.Syntax;

namespace LikeEdit.WinForms;

/// <summary>A reusable, owner-drawn console-style editor. All document, input, and rendering state belongs to this instance.</summary>
[DefaultEvent(nameof(ExitRequested))]
public partial class LikeEditControl : Control
{
    private readonly VScrollBar _vertical = new() { TabStop = false };
    private readonly HScrollBar _horizontal = new() { TabStop = false };
    private readonly System.Windows.Forms.Timer _caretTimer = new() { Interval = 500 };
    private readonly Font _initialFont = new("Consolas", 11F, FontStyle.Regular, GraphicsUnit.Point);
    private EditorSession _session;
    private SyntaxCache _syntax;
    private SyntaxLanguage _language;
    private EditorPalette _palette = EditorPalette.Dark;
    private int _cellWidth = 9, _cellHeight = 20, _gutterWidth = 52, _topLine, _leftColumn, _maxLineLength;
    private bool _caretVisible = true, _dragging, _showLineNumbers = true, _showStatusBar = true;
    private char? _pendingHighSurrogate;
    private FindReplaceWindow? _findWindow;
    private int _wheelRemainder;
    private bool _disposed;
    private bool _ownsSession;
    private bool _autoDetectLanguage = true;
    private ContextMenuStrip? _ownedContextMenu;
    private Font? _zoomFont;

    public LikeEditControl() : this(new EditorSession()) { _ownsSession = true; }

    public LikeEditControl(EditorSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _language = SyntaxLanguages.Detect(_session.Document.FilePath);
        _syntax = new SyntaxCache(_session.Document, SyntaxHighlighter.Create(_language));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.Selectable, true);
        TabStop = true;
        Size = new Size(720, 440);
        Font = _initialFont;
        BackColor = _palette.Background;
        ForeColor = _palette.Foreground;
        AccessibleRole = AccessibleRole.Text;
        AccessibleName = "LikeEdit source editor";
        UpdateInputDescription();
        ImeMode = ImeMode.On;
        Controls.Add(_vertical);
        Controls.Add(_horizontal);
        _vertical.ValueChanged += (_, _) => { _topLine = _vertical.Value; Invalidate(); };
        _horizontal.ValueChanged += (_, _) => { _leftColumn = _horizontal.Value; Invalidate(); };
        _vertical.MouseDown += (_, _) => _session.ResetEscapeSequence();
        _horizontal.MouseDown += (_, _) => _session.ResetEscapeSequence();
        _caretTimer.Tick += (_, _) => { _caretVisible = !_caretVisible; Invalidate(); };
        AttachSession();
        RecalculateExtent();
        RecalculateMetrics();
        CreateContextMenu();
        InitializeFloatingToolbar();
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorSession Session => _session;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TextDocument Document => _session.Document;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorPalette Palette
    {
        get => _palette;
        set { _palette = value ?? throw new ArgumentNullException(nameof(value)); BackColor = value.Background; ForeColor = value.Foreground; PaletteAssignedByHost(value); }
    }

    [DefaultValue(true)]
    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set { if (_showLineNumbers == value) return; _showLineNumbers = value; RecalculateMetrics(); NotifyAppearanceChanged(); }
    }

    /// <summary>Show the control's internal status footer. A host with its own status bar may hide it.</summary>
    [DefaultValue(true)]
    public bool ShowStatusBar
    {
        get => _showStatusBar;
        set
        {
            if (_showStatusBar == value) return;
            _showStatusBar = value;
            if (_session is not null && !_disposed) EnsureCaretVisible();
            Invalidate();
        }
    }

    /// <summary>False enables ordinary Notepad-style insertion while retaining the four-Escape focus gesture.</summary>
    [DefaultValue(true)]
    public bool UseCommandMode
    {
        get => _session.UseCommandMode;
        set
        {
            _session.UseCommandMode = value;
            UpdateInputDescription();
        }
    }

    private void UpdateInputDescription() => AccessibleDescription = _session.UseCommandMode
        ? "Console-style editor. Press i to insert, Escape for command mode, or Escape four consecutive times to return to the host."
        : "Text editor. Type to insert text. Press Escape four consecutive times to return focus to the host.";

    [DefaultValue(false)]
    public bool ReadOnly { get => _session.ReadOnly; set { if (_session.ReadOnly == value) return; _session.ReadOnly = value; NotifyAppearanceChanged(); } }

    [DefaultValue(true)]
    public bool ReleaseFocusOnExit { get; set; } = true;

    /// <summary>Optional host button, textbox, or other focusable control to receive focus after four Esc presses.</summary>
    [DefaultValue(null)]
    public Control? ExitFocusTarget { get; set; }

    [DefaultValue(SyntaxLanguage.PlainText)]
    public SyntaxLanguage Language
    {
        get => _language;
        set { if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value)); _autoDetectLanguage = false; _usesCustomHighlighter = false; _language = value; _syntax.Highlighter = SyntaxHighlighter.Create(value); NotifyAppearanceChanged(); }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ISyntaxHighlighter Highlighter
    {
        get => _syntax.Highlighter;
        set { ArgumentNullException.ThrowIfNull(value); _autoDetectLanguage = false; _usesCustomHighlighter = true; _syntax.Highlighter = value; NotifyAppearanceChanged(); }
    }

    /// <summary>Automatic filename detection; assigning Language or Highlighter switches this off.</summary>
    [DefaultValue(true)]
    public bool AutoDetectLanguage
    {
        get => _autoDetectLanguage;
        set { _autoDetectLanguage = value; if (value) DetectLanguage(); NotifyAppearanceChanged(); }
    }

    private void DetectLanguage()
    {
        _usesCustomHighlighter = false;
        _language = SyntaxLanguages.Detect(Document.FilePath);
        _syntax.Highlighter = SyntaxHighlighter.Create(_language);
        Invalidate();
    }

    [Browsable(false)]
    public int FirstVisibleLine => _topLine;
    [Browsable(false)]
    public int FirstVisibleColumn => _leftColumn;

    public event EventHandler<EditorExitRequestedEventArgs>? ExitRequested;
    public event EventHandler<HostCommandEventArgs>? HostCommandRequested;
    public event EventHandler? EditorStateChanged;
    public event EventHandler? DocumentChanged;

    public void SetDocument(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ISyntaxHighlighter previousHighlighter = _syntax.Highlighter;
        int tabSize = _session.TabSize;
        bool readOnly = _session.ReadOnly, autoIndent = _session.AutoIndent, spacesForTab = _session.InsertSpacesForTab,
            useCommandMode = _session.UseCommandMode;
        DetachSession();
        _syntax.Dispose();
        if (_ownsSession) _session.Dispose();
        _session = new EditorSession(document)
        {
            TabSize = tabSize, ReadOnly = readOnly,
            AutoIndent = autoIndent, InsertSpacesForTab = spacesForTab, UseCommandMode = useCommandMode
        };
        _ownsSession = true;
        if (_autoDetectLanguage) _language = SyntaxLanguages.Detect(document.FilePath);
        _syntax = new SyntaxCache(document, _autoDetectLanguage ? SyntaxHighlighter.Create(_language) : previousHighlighter);
        _topLine = _leftColumn = 0;
        _pendingHighSurrogate = null;
        AttachSession();
        RecalculateExtent();
        UpdateScrollBars();
        Invalidate();
        EditorStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void LoadFile(string path) => SetDocument(TextDocument.Load(path));
    public void SaveFile(string? path = null)
    {
        _session.Document.Save(path);
        if (_autoDetectLanguage) DetectLanguage();
        EditorStateChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public string GetText() => Document.Text;
    public void SetText(string text) => Document.SetText(text);
    public void SelectAll() { _session.SelectAll(); Focus(); }
    public void Undo() => _session.Undo();
    public void Redo() => _session.Redo();

    public void Copy()
    {
        if (!_session.HasSelection) return;
        try { Clipboard.SetText(_session.SelectedText); }
        catch (ExternalException) { ShowClipboardError(); }
    }

    public void Cut()
    {
        if (ReadOnly || !_session.HasSelection) return;
        try { Clipboard.SetText(_session.SelectedText); _session.DeleteSelection(); }
        catch (ExternalException) { ShowClipboardError(); }
    }

    public void Paste()
    {
        if (ReadOnly) return;
        try { if (Clipboard.ContainsText()) { _session.InsertText(Clipboard.GetText()); _session.EnterInsertMode(); } }
        catch (ExternalException) { ShowClipboardError(); }
        catch (ArgumentException ex) { MessageBox.Show(FindForm(), ex.Message, "Paste", MessageBoxButtons.OK, MessageBoxIcon.Information); }
    }

    public void ShowFind(bool replace = false)
    {
        _session.ResetEscapeSequence();
        if (_findWindow is null || _findWindow.IsDisposed) _findWindow = new FindReplaceWindow(this);
        _findWindow.AllowReplace = replace && !ReadOnly;
        if (_session.HasSelection && !_session.SelectedText.Contains('\n')) _findWindow.SearchText = _session.SelectedText;
        if (!_findWindow.Visible)
        {
            if (FindForm() is Form owner) _findWindow.Show(owner); else _findWindow.Show();
        }
        _findWindow.Activate();
        _findWindow.FocusSearch();
    }

    /// <summary>Use the existing find window, or repeat the session's last query after it closes.
    /// Opens Find only when neither a window nor a previous search is available.</summary>
    public void FindNext(bool backwards = false)
    {
        if (_findWindow is { IsDisposed: false }) _findWindow.FindNext(backwards);
        else if (_session.HasSearchHistory) _session.RepeatLastSearch(backwards);
        else ShowFind();
    }

    public void EnsureCaretVisible()
    {
        int rows = VisibleRows;
        _session.PageSize = rows;
        int line = Math.Clamp(_session.Caret.Line, 0, Document.LineCount - 1);
        int cell = CellLayout.VisualColumn(Document.GetLine(line), _session.Caret.Column, Math.Max(1, _session.TabSize));
        if (line < _topLine) _topLine = line;
        else if (line >= _topLine + rows) _topLine = line - rows + 1;
        int columns = ColumnsAvailableForCaret(line);
        if (cell < _leftColumn) _leftColumn = cell;
        else if (cell >= _leftColumn + columns) _leftColumn = cell - columns + 1;
        UpdateScrollBars();
        UpdateImePosition();
        Invalidate();
    }

    private void AttachSession()
    {
        _session.Changed += SessionChanged;
        _session.ExitRequested += SessionExitRequested;
        _session.HostCommandRequested += SessionHostCommandRequested;
        _session.Document.Changed += OnDocumentChanged;
    }

    private void DetachSession()
    {
        _session.Changed -= SessionChanged;
        _session.ExitRequested -= SessionExitRequested;
        _session.HostCommandRequested -= SessionHostCommandRequested;
        _session.Document.Changed -= OnDocumentChanged;
    }

    private void SessionChanged(object? sender, EventArgs e)
    {
        UpdateInputDescription();
        _caretVisible = true;
        EnsureCaretVisible();
        EditorStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind == DocumentChangeKind.Content)
        {
            RecalculateExtent();
            RecalculateMetrics();
        }
        DocumentChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private void SessionHostCommandRequested(object? sender, HostCommandEventArgs e)
    {
        if (e.Command == HostCommand.ToggleLineNumbers)
            ShowLineNumbers = e.Argument is "number" or "on" or "true" || (e.Argument is not "nonumber" and not "off" and not "false" && !ShowLineNumbers);
        else HostCommandRequested?.Invoke(this, e);
    }

    private void SessionExitRequested(object? sender, EventArgs e)
    {
        var args = new EditorExitRequestedEventArgs(this);
        ExitRequested?.Invoke(this, args);
        if (args.Handled || !ReleaseFocusOnExit || IsDisposed) return;
        if (ExitFocusTarget is { IsDisposed: false, CanFocus: true } target && target != this && !Contains(target))
        { target.Focus(); return; }
        for (Control? scope = Parent; scope is not null && ContainsFocus; scope = scope.Parent)
            scope.SelectNextControl(this, true, true, true, false);
        if (ContainsFocus && FindForm() is Form form) form.ActiveControl = null;
    }

    private void RecalculateExtent()
    {
        _maxLineLength = 0;
        for (int i = 0; i < Document.LineCount; i++) _maxLineLength = Math.Max(_maxLineLength, Document.GetLine(i).Length);
    }

    private int VisibleRows => Math.Max(1, Viewport.Height / Math.Max(1, _cellHeight));
    private int VisibleColumns => Math.Max(1, Viewport.Width / Math.Max(1, _cellWidth));
    private int StatusHeight => ShowStatusBar ? Math.Max(24, _cellHeight + 6) : 0;
    private Rectangle Viewport => new(_gutterWidth, 0,
        Math.Max(0, ClientSize.Width - _gutterWidth - SystemInformation.VerticalScrollBarWidth),
        Math.Max(0, ClientSize.Height - StatusHeight - SystemInformation.HorizontalScrollBarHeight));

    private void RecalculateMetrics()
    {
        if (_session is null) return;
        var size = TextRenderer.MeasureText("M", Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
        _cellWidth = Math.Max(1, size.Width);
        _cellHeight = Math.Max(1, size.Height + 2);
        _gutterWidth = ShowLineNumbers ? Math.Max(4, Document.LineCount.ToString(CultureInfo.InvariantCulture).Length) * _cellWidth + 16 : 8;
        UpdateScrollBars();
    }

    private void UpdateScrollBars()
    {
        if (_session is null || _vertical is null) return;
        var view = Viewport;
        _vertical.SetBounds(ClientSize.Width - SystemInformation.VerticalScrollBarWidth, 0,
            SystemInformation.VerticalScrollBarWidth, Math.Max(0, view.Height));
        _horizontal.SetBounds(_gutterWidth, view.Bottom, Math.Max(0, view.Width), SystemInformation.HorizontalScrollBarHeight);
        int rows = VisibleRows, cols = VisibleColumns;
        _topLine = Math.Clamp(_topLine, 0, Math.Max(0, Document.LineCount - rows));
        // UTF-16 lengths give a safe upper bound, including tabs and wide glyphs.
        long extent = (long)_maxLineLength * Math.Max(2, _session.TabSize) + 1;
        int maxCells = (int)Math.Min(int.MaxValue - cols - 1L, Math.Max(cols, extent));
        _leftColumn = Math.Clamp(_leftColumn, 0, Math.Max(0, maxCells - cols));
        SetScrollBar(_vertical, Document.LineCount, rows, _topLine);
        SetScrollBar(_horizontal, maxCells, cols, _leftColumn);
        _session.PageSize = rows;
        PositionFloatingToolbar();
    }

    private static void SetScrollBar(ScrollBar bar, int count, int page, int value)
    {
        bar.Minimum = 0;
        bar.Maximum = Math.Max(0, count - 1);
        bar.LargeChange = Math.Max(1, page);
        bar.SmallChange = 1;
        bar.Value = Math.Clamp(value, 0, Math.Max(0, bar.Maximum - bar.LargeChange + 1));
        bar.Enabled = count > page;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (_disposed) return;
        RecalculateMetrics();
        NotifyAppearanceChanged();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_disposed) return;
        UpdateScrollBars();
        if (_session is not null) EnsureCaretVisible();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        if (_disposed) return;
        RecalculateMetrics();
        EnsureCaretVisible();
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_disposed) return;
        _session.ResetEscapeSequence();
        _caretVisible = true;
        _caretTimer.Start();
        UpdateImePosition();
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        // Native handle teardown can deliver focus loss after our owned resources
        // have been disposed. Keep the host's event contract without using them.
        if (!_disposed)
        {
            _session.ResetEscapeSequence();
            _pendingHighSurrogate = null;
            _dragging = false;
            Capture = false;
            _caretTimer.Stop();
            _caretVisible = false;
        }
        base.OnLostFocus(e);
        if (!_disposed) Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or
        Keys.PageUp or Keys.PageDown or Keys.Enter or Keys.Escape or Keys.Tab or Keys.Delete or Keys.Back
        || base.IsInputKey(keyData);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_floatingToolbar is { ContainsFocus: true }) return base.ProcessCmdKey(ref msg, keyData);
        bool repeated = (msg.LParam.ToInt64() & (1L << 30)) != 0;
        if (DispatchKey(keyData, repeated)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // ProcessCmdKey consumes supported input before this point. This fallback also supports hosts that dispatch KeyDown directly.
        if (DispatchKey(e.KeyData, false)) { e.Handled = true; e.SuppressKeyPress = true; }
        base.OnKeyDown(e);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (!char.IsControl(e.KeyChar))
        {
            if (char.IsHighSurrogate(e.KeyChar)) _pendingHighSurrogate = e.KeyChar;
            else if (char.IsLowSurrogate(e.KeyChar))
            {
                if (_pendingHighSurrogate is char high) _session.HandleText(new string(new[] { high, e.KeyChar }));
                _pendingHighSurrogate = null;
            }
            else { _pendingHighSurrogate = null; _session.HandleText(e.KeyChar.ToString()); }
            e.Handled = true;
        }
        base.OnKeyPress(e);
    }

    private bool DispatchKey(Keys keyData, bool repeated)
    {
        Keys code = keyData & Keys.KeyCode;
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        if (code != Keys.Escape) _session.ResetEscapeSequence();
        if (alt && !ctrl && !shift && code == Keys.F10) { FocusFloatingToolbar(); return true; }
        if (alt) return false; // Other Alt menus and AltGr text continue through the host/WM_CHAR path.
        if (code == Keys.Escape)
        {
            if (ctrl || shift) { _session.ResetEscapeSequence(); return false; }
            _pendingHighSurrogate = null;
            _session.HandleKey(EditorKey.Escape, EditorModifiers.None, repeated);
            return true;
        }
        if (ctrl)
        {
            switch (code)
            {
                case Keys.S: RaiseHost(shift ? HostCommand.SaveAs : HostCommand.Save); return true;
                case Keys.O: RaiseHost(HostCommand.Open); return true;
                case Keys.N: RaiseHost(HostCommand.New); return true;
                case Keys.Q: RaiseHost(HostCommand.Quit); return true;
                case Keys.W: RaiseHost(HostCommand.Close); return true;
                case Keys.T: RaiseHost(!UseCommandMode && !shift ? HostCommand.New : HostCommand.Buffers); return true;
                case Keys.Tab: RaiseHost(shift ? HostCommand.PreviousBuffer : HostCommand.NextBuffer); return true;
                case Keys.PageDown: RaiseHost(HostCommand.NextBuffer); return true;
                case Keys.PageUp: RaiseHost(HostCommand.PreviousBuffer); return true;
                case Keys.A: SelectAll(); return true;
                case Keys.C: Copy(); return true;
                case Keys.X: Cut(); return true;
                case Keys.V: Paste(); return true;
                case Keys.Z: if (shift) Redo(); else Undo(); return true;
                case Keys.Y or Keys.R: Redo(); return true;
                case Keys.F: ShowFind(); return true;
                case Keys.H: ShowFind(true); return true;
                case Keys.Add or Keys.Oemplus: ChangeFontSize(1); return true;
                case Keys.Subtract or Keys.OemMinus: ChangeFontSize(-1); return true;
            }
        }
        if (code == Keys.F3) { FindNext(shift); return true; }
        if (code == Keys.F1) { RaiseHost(HostCommand.Help); return true; }
        EditorKey mapped = code switch
        {
            Keys.Left => EditorKey.Left, Keys.Right => EditorKey.Right,
            Keys.Up => EditorKey.Up, Keys.Down => EditorKey.Down,
            Keys.Home => EditorKey.Home, Keys.End => EditorKey.End,
            Keys.PageUp => EditorKey.PageUp, Keys.PageDown => EditorKey.PageDown,
            Keys.Enter => EditorKey.Enter, Keys.Back => EditorKey.Backspace,
            Keys.Delete => EditorKey.Delete, Keys.Tab => EditorKey.Tab,
            _ => EditorKey.None
        };
        if (mapped == EditorKey.None) return false;
        return _session.HandleKey(mapped, (shift ? EditorModifiers.Shift : EditorModifiers.None) |
            (ctrl ? EditorModifiers.Control : EditorModifiers.None), repeated);
    }

    private void RaiseHost(HostCommand command) => HostCommandRequested?.Invoke(this, new HostCommandEventArgs(command));

    private void ChangeFontSize(float amount) => ZoomFont(amount);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _session.ResetEscapeSequence();
        Focus();
        if (e.Button == MouseButtons.Left && Viewport.Contains(e.Location))
        {
            _session.MoveCaret(HitTest(e.Location), (ModifierKeys & Keys.Shift) != 0);
            _dragging = true;
            Capture = true;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging && e.Button == MouseButtons.Left)
        {
            if (e.Y < 0) _topLine = Math.Max(0, _topLine - 1);
            else if (e.Y >= Viewport.Bottom) _topLine = Math.Min(Document.LineCount - 1, _topLine + 1);
            _session.MoveCaret(HitTest(e.Location), true);
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { _dragging = false; Capture = false; base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) _dragging = false; base.OnMouseCaptureChanged(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        _session.ResetEscapeSequence();
        if ((ModifierKeys & Keys.Control) != 0) { ChangeFontSize(Math.Sign(e.Delta)); return; }
        _wheelRemainder += e.Delta;
        int steps = _wheelRemainder / SystemInformation.MouseWheelScrollDelta;
        _wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
        int rows = SystemInformation.MouseWheelScrollLines < 0 ? VisibleRows : Math.Max(1, SystemInformation.MouseWheelScrollLines);
        _topLine = Math.Clamp(_topLine - steps * rows, 0, Math.Max(0, Document.LineCount - VisibleRows));
        UpdateScrollBars();
        Invalidate();
        base.OnMouseWheel(e);
    }

    private TextPosition HitTest(Point point)
    {
        int row = Math.Clamp(_topLine + Math.Max(0, point.Y) / _cellHeight, 0, Document.LineCount - 1);
        int visual = Math.Max(0, _leftColumn + (point.X - _gutterWidth) / _cellWidth);
        return new TextPosition(row, CellLayout.TextColumn(Document.GetLine(row), visual, Math.Max(1, _session.TabSize)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_disposed) return;
        Graphics g = e.Graphics;
        g.Clear(_palette.Background);
        var view = Viewport;
        using var gutter = new SolidBrush(_palette.Gutter);
        using var current = new SolidBrush(_palette.CurrentLine);
        using var selection = new SolidBrush(_palette.Selection);
        g.FillRectangle(gutter, new Rectangle(0, 0, _gutterWidth, view.Height));
        var range = _session.Selection;
        bool hasSelection = _session.HasSelection;
        for (int screenRow = 0; screenRow <= VisibleRows; screenRow++)
        {
            int row = _topLine + screenRow;
            if (row >= Document.LineCount) break;
            int y = screenRow * _cellHeight;
            if (HighlightCurrentLine && row == _session.Caret.Line) g.FillRectangle(current, new Rectangle(_gutterWidth, y, view.Width, _cellHeight));
            if (ShowLineNumbers)
                TextRenderer.DrawText(g, (row + 1).ToString(CultureInfo.InvariantCulture), Font,
                    new Rectangle(0, y, _gutterWidth - 9, _cellHeight), _palette.LineNumber,
                    TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var saved = g.Save();
            g.SetClip(view);
            string line = Document.GetLine(row);
            var tokens = _syntax.GetLineTokens(row);
            int tokenIndex = 0, endColumn = 0;
            foreach (var cell in CellLayout.Enumerate(line, Math.Max(1, _session.TabSize)))
            {
                endColumn = cell.Column + cell.Width;
                if (endColumn <= _leftColumn) continue;
                if (cell.Column > _leftColumn + VisibleColumns) break;
                int x = _gutterWidth + (cell.Column - _leftColumn) * _cellWidth;
                var bounds = new Rectangle(x, y, cell.Width * _cellWidth, _cellHeight);
                bool selected = hasSelection && PositionInRange(row, cell.Start, range);
                if (selected) g.FillRectangle(selection, bounds);
                while (tokenIndex < tokens.Count && tokens[tokenIndex].Start + tokens[tokenIndex].Length <= cell.Start) tokenIndex++;
                SyntaxKind kind = tokenIndex < tokens.Count && tokens[tokenIndex].Start <= cell.Start ? tokens[tokenIndex].Kind : SyntaxKind.Plain;
                string display = ShowWhitespace && line[cell.Start] == '\t' ? "→" : ShowWhitespace && cell.Text == " " ? "·" : cell.Text;
                Color foreground = ShowWhitespace && (line[cell.Start] == '\t' || cell.Text == " ") ? _palette.Comment : _palette.For(kind);
                if (selected) foreground = _palette.SelectionForeground;
                if (display.Length != 0)
                    TextRenderer.DrawText(g, display, Font, bounds, foreground,
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
            }
            if (hasSelection && row >= range.Start.Line && row < range.End.Line)
            {
                int col = CellLayout.VisualColumn(line, line.Length, Math.Max(1, _session.TabSize));
                g.FillRectangle(selection, _gutterWidth + (col - _leftColumn) * _cellWidth, y, _cellWidth, _cellHeight);
            }
            g.Restore(saved);
        }
        DrawCaret(g, view);
        if (ShowStatusBar) DrawStatus(g);
        if (Focused) { using var pen = new Pen(_palette.Caret); g.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1)); }
    }

    private static bool PositionInRange(int line, int col, TextRange range) =>
        (line > range.Start.Line || line == range.Start.Line && col >= range.Start.Column) &&
        (line < range.End.Line || line == range.End.Line && col < range.End.Column);

    private void DrawCaret(Graphics g, Rectangle view)
    {
        if (!Focused || !_caretVisible) return;
        if (_session.Mode is EditorMode.CommandLine or EditorMode.Search) return;
        int line = _session.Caret.Line;
        if (line < 0 || line >= Document.LineCount) return;
        int col = CellLayout.VisualColumn(Document.GetLine(line), _session.Caret.Column, Math.Max(1, _session.TabSize));
        int x = _gutterWidth + (col - _leftColumn) * _cellWidth;
        int y = (line - _topLine) * _cellHeight;
        if (!view.IntersectsWith(new Rectangle(x, y, _cellWidth, _cellHeight))) return;
        var saved = g.Save();
        g.SetClip(view);
        using var brush = new SolidBrush(_session.Mode == EditorMode.Insert ? _palette.Caret : Color.FromArgb(100, _palette.Caret));
        g.FillRectangle(brush, x, y + 1, _session.Mode == EditorMode.Insert ? Math.Max(2, DeviceDpi / 96) : _cellWidth, _cellHeight - 2);
        g.Restore(saved);
    }

    private void DrawStatus(Graphics g)
    {
        var bounds = new Rectangle(0, Math.Max(0, Height - StatusHeight), Width, StatusHeight);
        using var brush = new SolidBrush(_palette.StatusBackground);
        g.FillRectangle(brush, bounds);
        bool prompt = _session.Mode is EditorMode.CommandLine or EditorMode.Search;
        string left = prompt ? _session.Prompt : $"{(_session.Mode == EditorMode.Insert ? "INSERT" : "COMMAND")}  {Document.DisplayName}{(Document.IsDirty ? " *" : "")}";
        if (!prompt && !string.IsNullOrEmpty(_session.StatusMessage)) left += "  |  " + _session.StatusMessage;
        string right = $"{_syntax.Highlighter.Name}  Ln {_session.Caret.Line + 1}, Col {_session.Caret.Column + 1}  {(ReadOnly ? "READ ONLY  " : "")}Esc {_session.EscapeCount}/4";
        int rightWidth = TextRenderer.MeasureText(right, Font).Width + 12;
        TextRenderer.DrawText(g, left, Font, new Rectangle(9, bounds.Y + 3, Math.Max(0, Width - rightWidth - 18), StatusHeight - 4),
            _palette.StatusForeground, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (Width > 450) TextRenderer.DrawText(g, right, Font, new Rectangle(Math.Max(0, Width - rightWidth), bounds.Y + 3, rightWidth - 5, StatusHeight - 4),
            _palette.StatusForeground, TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private void CreateContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Undo", null, (_, _) => Undo());
        menu.Items.Add("Redo", null, (_, _) => Redo());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Cut", null, (_, _) => Cut());
        menu.Items.Add("Copy", null, (_, _) => Copy());
        menu.Items.Add("Paste", null, (_, _) => Paste());
        menu.Items.Add("Select all", null, (_, _) => SelectAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Find / replace…", null, (_, _) => ShowFind(true));
        menu.Items.Add("Editor settings… (Alt+F10)", null, (_, _) => ShowEditorSettings());
        menu.Opening += (_, _) => _session.ResetEscapeSequence();
        _ownedContextMenu = menu;
        ContextMenuStrip = menu;
    }

    private void ShowClipboardError() => MessageBox.Show(FindForm(), "The clipboard is busy. Please try again.", "Clipboard", MessageBoxButtons.OK, MessageBoxIcon.Information);

    // Position the Windows IME composition window at the logical caret. WM_IME_CHAR/WM_CHAR deliver committed text.
    private void UpdateImePosition()
    {
        if (!IsHandleCreated || !Focused) return;
        nint context = ImmGetContext(Handle);
        if (context == 0) return;
        try
        {
            int line = Math.Clamp(_session.Caret.Line, 0, Document.LineCount - 1);
            int col = CellLayout.VisualColumn(Document.GetLine(line), _session.Caret.Column, Math.Max(1, _session.TabSize));
            var form = new CompositionForm { Style = 2, Position = new NativePoint { X = _gutterWidth + (col - _leftColumn) * _cellWidth, Y = (line - _topLine) * _cellHeight } };
            ImmSetCompositionWindow(context, ref form);
        }
        finally { ImmReleaseContext(Handle, context); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionForm { public int Style; public NativePoint Position; public NativeRect Area; }
    [DllImport("imm32.dll")] private static extern nint ImmGetContext(nint hwnd);
    [DllImport("imm32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ImmReleaseContext(nint hwnd, nint context);
    [DllImport("imm32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ImmSetCompositionWindow(nint context, ref CompositionForm form);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            DetachSession();
            _syntax.Dispose();
            if (_ownsSession) _session.Dispose();
            _caretTimer.Dispose();
            _findWindow?.Dispose();
            ContextMenuStrip = null;
            _ownedContextMenu?.Dispose();
            _initialFont.Dispose();
            _zoomFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
