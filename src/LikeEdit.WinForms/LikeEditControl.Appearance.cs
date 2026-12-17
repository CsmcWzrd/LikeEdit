using System.ComponentModel;
using LikeEdit.Core;
using LikeEdit.Syntax;

namespace LikeEdit.WinForms;

public partial class LikeEditControl
{
    private FloatingEditorToolbar? _floatingToolbar;
    private bool _showFloatingToolbar = true;
    private bool _toolbarCollapsed;
    private int _toolbarVerticalOffset = 8;
    private bool _highlightCurrentLine = true;
    private bool _showWhitespace;
    private string _themeName = "Dark";
    private bool _usesCustomHighlighter;
    private int _appearanceUpdateDepth;

    /// <summary>Raised when this editor's appearance or user editing preferences change.</summary>
    public event EventHandler? AppearanceChanged;

    [DefaultValue(true)]
    public bool ShowFloatingToolbar
    {
        get => _showFloatingToolbar;
        set
        {
            if (_showFloatingToolbar == value) return;
            _showFloatingToolbar = value;
            PositionFloatingToolbar();
            NotifyAppearanceChanged();
        }
    }

    [DefaultValue(false)]
    public bool ToolbarCollapsed
    {
        get => _toolbarCollapsed;
        set
        {
            if (_toolbarCollapsed == value) return;
            _toolbarCollapsed = value;
            PositionFloatingToolbar();
            NotifyAppearanceChanged();
        }
    }

    /// <summary>Preferred vertical position in 96-DPI logical pixels. The displayed toolbar is clamped to the visible editor.</summary>
    [DefaultValue(8)]
    public int ToolbarVerticalOffset
    {
        get => _toolbarVerticalOffset;
        set
        {
            value = Math.Clamp(value, 0, 100_000);
            if (_toolbarVerticalOffset == value) return;
            _toolbarVerticalOffset = value;
            PositionFloatingToolbar();
            NotifyAppearanceChanged();
        }
    }

    [DefaultValue(true)]
    public bool HighlightCurrentLine
    {
        get => _highlightCurrentLine;
        set { if (_highlightCurrentLine == value) return; _highlightCurrentLine = value; NotifyAppearanceChanged(); }
    }

    [DefaultValue(false)]
    public bool ShowWhitespace
    {
        get => _showWhitespace;
        set { if (_showWhitespace == value) return; _showWhitespace = value; NotifyAppearanceChanged(); }
    }

    [DefaultValue(4)]
    public int TabSize
    {
        get => _session.TabSize;
        set
        {
            int previous = _session.TabSize;
            _session.TabSize = value;
            if (_session.TabSize != previous) { UpdateScrollBars(); NotifyAppearanceChanged(); }
        }
    }

    [DefaultValue(false)]
    public bool InsertSpacesForTab
    {
        get => _session.InsertSpacesForTab;
        set { if (_session.InsertSpacesForTab == value) return; _session.InsertSpacesForTab = value; NotifyAppearanceChanged(); }
    }

    [DefaultValue(false)]
    public bool AutoIndent
    {
        get => _session.AutoIndent;
        set { if (_session.AutoIndent == value) return; _session.AutoIndent = value; NotifyAppearanceChanged(); }
    }

    /// <summary>Dark, Light, System, HighContrast, or Custom. Custom preserves a palette supplied by the host.</summary>
    [DefaultValue("Dark")]
    public string ThemeName
    {
        get => _themeName;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            string name = value.ToLowerInvariant() switch
            {
                "dark" => "Dark", "light" => "Light", "system" => "System",
                "highcontrast" => "HighContrast", "custom" => "Custom",
                _ => throw new ArgumentException("Choose Dark, Light, System, HighContrast, or Custom.", nameof(value))
            };
            _themeName = name;
            if (name != "Custom")
            {
                _palette = name switch
                {
                    "Light" => EditorPalette.Light,
                    "System" => EditorPalette.System,
                    "HighContrast" => EditorPalette.HighContrast,
                    _ => EditorPalette.Dark
                };
                BackColor = _palette.Background;
                ForeColor = _palette.Foreground;
            }
            _floatingToolbar?.RefreshAppearance();
            NotifyAppearanceChanged();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UsesCustomHighlighter => _usesCustomHighlighter;

    /// <summary>Choose an editor font while retaining ownership of any host-supplied Font.</summary>
    public void SetEditorFont(string family, float pointSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        if (!float.IsFinite(pointSize)) throw new ArgumentOutOfRangeException(nameof(pointSize));
        float size = Math.Clamp(pointSize, 6F, 40F);
        if (string.Equals(Font.Name, family, StringComparison.OrdinalIgnoreCase) && Math.Abs(Font.SizeInPoints - size) < 0.01F) return;
        Font previousFont = Font;
        FontStyle style = previousFont.Style;
        Font replacement;
        try { replacement = new Font(family, size, style, GraphicsUnit.Point); }
        catch (ArgumentException) { replacement = new Font(family, size, FontStyle.Regular, GraphicsUnit.Point); }
        Font? previousOwnedFont = _zoomFont;
        _zoomFont = replacement;
        Font = replacement;
        previousOwnedFont?.Dispose();
    }

    public void ZoomFont(float delta)
    {
        if (!float.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        SetEditorFont(Font.Name, Math.Clamp(Font.SizeInPoints + delta, 6F, 40F));
    }

    /// <summary>Shows settings even when the tiny toolbar is hidden or the host is too small to display it.</summary>
    public void ShowEditorSettings() => _floatingToolbar?.ShowSettings();

    /// <summary>Keyboard entry point also available through Alt+F10.</summary>
    public void FocusFloatingToolbar() => _floatingToolbar?.FocusSettings();

    /// <summary>Captures serializable preferences for this editor. A host-provided palette/highlighter remains host-owned.</summary>
    public EditorPreferences CapturePreferences() => new EditorPreferences
    {
        Theme = ThemeName,
        FontFamily = Font.Name,
        FontSize = Font.SizeInPoints,
        ShowLineNumbers = ShowLineNumbers,
        HighlightCurrentLine = HighlightCurrentLine,
        ShowWhitespace = ShowWhitespace,
        TabSize = TabSize,
        ReadOnly = ReadOnly,
        AutoIndent = AutoIndent,
        InsertSpacesForTab = InsertSpacesForTab,
        ToolbarVisible = ShowFloatingToolbar,
        ToolbarCollapsed = ToolbarCollapsed,
        ToolbarVerticalOffset = ToolbarVerticalOffset,
        AutoDetectLanguage = AutoDetectLanguage,
        Language = Language.ToString()
    }.Normalize();

    /// <summary>Applies normalized settings without changing text, caret, selection or undo history.</summary>
    public void ApplyPreferences(EditorPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        EditorPreferences settings = preferences.Normalize();
        _appearanceUpdateDepth++;
        try
        {
            ThemeName = settings.Theme;
            SetEditorFont(settings.FontFamily, settings.FontSize);
            ShowLineNumbers = settings.ShowLineNumbers;
            HighlightCurrentLine = settings.HighlightCurrentLine;
            ShowWhitespace = settings.ShowWhitespace;
            TabSize = settings.TabSize;
            ReadOnly = settings.ReadOnly;
            AutoIndent = settings.AutoIndent;
            InsertSpacesForTab = settings.InsertSpacesForTab;
            ShowFloatingToolbar = settings.ToolbarVisible;
            ToolbarCollapsed = settings.ToolbarCollapsed;
            ToolbarVerticalOffset = settings.ToolbarVerticalOffset;
            if (settings.AutoDetectLanguage) AutoDetectLanguage = true;
            else if (!UsesCustomHighlighter && Enum.TryParse(settings.Language, true, out SyntaxLanguage language) && Enum.IsDefined(language))
                Language = language;
            else _autoDetectLanguage = false;
        }
        finally
        {
            _appearanceUpdateDepth--;
            PositionFloatingToolbar();
            NotifyAppearanceChanged();
        }
    }

    private void InitializeFloatingToolbar()
    {
        _floatingToolbar = new FloatingEditorToolbar(this);
        Controls.Add(_floatingToolbar);
        PositionFloatingToolbar();
    }

    private void PositionFloatingToolbar()
    {
        if (_floatingToolbar is null || _disposed) return;
        Rectangle view = Viewport;
        int Scale(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96.0));
        int padding = Scale(8), width = Scale(FloatingEditorToolbar.LogicalWidth);
        int collapsedHeight = Scale(FloatingEditorToolbar.LogicalCollapsedHeight);
        int expandedHeight = Scale(FloatingEditorToolbar.LogicalExpandedHeight);
        bool fits = view.Width >= width + padding * 2 && view.Height >= collapsedHeight + padding * 2;
        bool show = _showFloatingToolbar && fits;
        _floatingToolbar.Visible = show;
        if (!show) return;
        bool compact = _toolbarCollapsed || view.Height < expandedHeight + padding * 2 || view.Width < Scale(240);
        int height = compact ? collapsedHeight : expandedHeight;
        int y = Math.Clamp(Scale(_toolbarVerticalOffset), padding, Math.Max(padding, view.Bottom - height - padding));
        int x = view.Right - width - padding;
        _floatingToolbar.SetBounds(x, y, width, height);
        _floatingToolbar.Arrange(compact);
        _floatingToolbar.BringToFront();
    }

    private int ColumnsAvailableForCaret(int line)
    {
        int columns = VisibleColumns;
        if (_floatingToolbar is not { Visible: true }) return columns;
        int y = (line - _topLine) * _cellHeight;
        if (y < _floatingToolbar.Bottom && y + _cellHeight > _floatingToolbar.Top)
            columns = Math.Min(columns, Math.Max(1, (_floatingToolbar.Left - Viewport.Left) / _cellWidth - 1));
        return columns;
    }

    internal void NotifyToolbarInteraction()
    {
        _session.ResetEscapeSequence();
        _pendingHighSurrogate = null;
        Invalidate();
    }

    internal void ReturnFocusFromToolbar()
    {
        if (_disposed || IsDisposed) return;
        NotifyToolbarInteraction();
        Focus();
        EnsureCaretVisible();
    }

    private void NotifyAppearanceChanged()
    {
        if (_session is null || _disposed) return;
        _session.ResetEscapeSequence();
        _floatingToolbar?.RefreshAppearance();
        if (_appearanceUpdateDepth > 0) return;
        EnsureCaretVisible();
        Invalidate();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PaletteAssignedByHost(EditorPalette value)
    {
        _themeName = value == EditorPalette.Dark ? "Dark" : value == EditorPalette.Light ? "Light"
            : value == EditorPalette.System ? "System" : value == EditorPalette.HighContrast ? "HighContrast" : "Custom";
        _floatingToolbar?.RefreshAppearance();
        NotifyAppearanceChanged();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_session is null || _disposed) return;
        PositionFloatingToolbar();
        if (Visible) EnsureCaretVisible();
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        if (_themeName is "System" or "HighContrast") ThemeName = _themeName;
    }
}
