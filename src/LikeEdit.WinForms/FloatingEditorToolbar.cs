using System.Drawing.Drawing2D;
using LikeEdit.Syntax;

namespace LikeEdit.WinForms;

/// <summary>Owned child UI, never a separate top-level window or process-wide input hook.</summary>
internal sealed class FloatingEditorToolbar : Control
{
    internal const int LogicalWidth = 36;
    internal const int LogicalExpandedHeight = 160;
    internal const int LogicalCollapsedHeight = 36;
    private readonly LikeEditControl _editor;
    private readonly ToolTip _tips = new();
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false };
    private readonly Font _toolbarFont = new("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Button _settings, _theme, _increase, _decrease, _collapse;
    private readonly ToolbarGrip _grip;
    private bool _disposed;

    public FloatingEditorToolbar(LikeEditControl editor)
    {
        _editor = editor;
        Name = "LikeEditFloatingToolbar";
        AccessibleName = "Editor appearance toolbar";
        AccessibleDescription = "Settings for this editor only. Use the buttons or press Escape to return to editing.";
        AccessibleRole = AccessibleRole.ToolBar;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        TabStop = false;
        Font = _toolbarFont;
        _settings = AddButton("⚙", "Editor settings", "Settings for this editor (Alt+F10)", ShowSettings);
        _theme = AddButton("◐", "Toggle editor theme", "Switch dark / light appearance", () =>
            Execute(() => _editor.ThemeName = _editor.ThemeName == "Light" ? "Dark" : "Light"));
        _increase = AddButton("A+", "Increase editor font size", "Increase font size (Ctrl++)", () => Execute(() => _editor.ZoomFont(1)));
        _decrease = AddButton("A−", "Decrease editor font size", "Decrease font size (Ctrl+−)", () => Execute(() => _editor.ZoomFont(-1)));
        _collapse = AddButton("›", "Collapse editor toolbar", "Collapse toolbar to the settings button", () => Execute(() => _editor.ToolbarCollapsed = true));
        _grip = new ToolbarGrip(editor) { AccessibleName = "Move editor toolbar", AccessibleRole = AccessibleRole.Grip };
        Controls.Add(_grip);
        _tips.SetToolTip(_grip, "Drag vertically along the editor's right edge");
        _menu.Opening += (_, _) => { _editor.NotifyToolbarInteraction(); BuildMenu(); };
        _menu.Closed += (_, e) =>
        {
            // Clicking another host control must keep the user's chosen focus destination.
            if (e.CloseReason is ToolStripDropDownCloseReason.Keyboard or ToolStripDropDownCloseReason.ItemClicked)
                ReturnFocusDeferred();
        };
        RefreshAppearance();
    }

    private Button AddButton(string text, string accessibleName, string tip, Action action)
    {
        var button = new Button
        {
            Text = text, AccessibleName = accessibleName, AccessibleDescription = tip,
            AccessibleRole = AccessibleRole.PushButton, FlatStyle = FlatStyle.Flat,
            TabStop = true, UseVisualStyleBackColor = false, Cursor = Cursors.Hand,
            Font = _toolbarFont, Margin = Padding.Empty, Padding = Padding.Empty
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => action();
        button.MouseDown += (_, _) => _editor.NotifyToolbarInteraction();
        button.Enter += (_, _) => _editor.NotifyToolbarInteraction();
        Controls.Add(button);
        _tips.SetToolTip(button, tip);
        return button;
    }

    public void Arrange(bool compact)
    {
        int padding = Scale(3), buttonHeight = Scale(28), gap = Scale(1);
        int y = compact ? padding : Scale(12);
        _grip.Visible = !compact;
        _grip.SetBounds(padding, Scale(2), Math.Max(0, Width - padding * 2), Scale(8));
        _settings.SetBounds(padding, y, Math.Max(0, Width - padding * 2), buttonHeight);
        foreach (Button button in new[] { _theme, _increase, _decrease, _collapse })
        {
            button.Visible = !compact;
            y += buttonHeight + gap;
            button.SetBounds(padding, y, Math.Max(0, Width - padding * 2), buttonHeight);
        }
        Invalidate();
    }

    public void RefreshAppearance()
    {
        var palette = _editor.Palette;
        BackColor = palette.Background;
        ForeColor = palette.StatusForeground;
        foreach (Control control in Controls)
        {
            control.BackColor = palette.StatusBackground;
            control.ForeColor = palette.StatusForeground;
            if (control is Button button)
            {
                button.FlatAppearance.MouseOverBackColor = palette.Selection;
                button.FlatAppearance.MouseDownBackColor = palette.CurrentLine;
            }
        }
        _menu.BackColor = palette.StatusBackground;
        _menu.ForeColor = palette.StatusForeground;
        _menu.RenderMode = ToolStripRenderMode.System;
        _tips.SetToolTip(_theme, $"Current theme: {_editor.ThemeName}. Switch dark / light appearance.");
        _increase.Enabled = _editor.Font.SizeInPoints < 40F;
        _decrease.Enabled = _editor.Font.SizeInPoints > 6F;
        Invalidate();
    }

    public void FocusSettings()
    {
        _editor.NotifyToolbarInteraction();
        if (Visible) _settings.Focus();
        else ShowSettings();
    }

    public void ShowSettings()
    {
        if (_disposed || _editor.IsDisposed) return;
        _editor.NotifyToolbarInteraction();
        if (Visible)
            _menu.Show(_settings, new Point(_settings.Width, _settings.Height), ToolStripDropDownDirection.BelowLeft);
        else
            _menu.Show(_editor, new Point(Math.Max(0, _editor.ClientSize.Width - 8), Math.Min(24, _editor.ClientSize.Height)), ToolStripDropDownDirection.BelowLeft);
    }

    private void BuildMenu()
    {
        ToolStripItem[] previous = _menu.Items.Cast<ToolStripItem>().ToArray();
        _menu.Items.Clear();
        foreach (ToolStripItem item in previous) item.Dispose();
        var heading = new ToolStripMenuItem("This editor's appearance") { Enabled = false };
        _menu.Items.Add(heading);
        var themes = new ToolStripMenuItem("Theme");
        foreach (string name in new[] { "Dark", "Light", "System", "HighContrast" })
        {
            string choice = name;
            Add(themes.DropDownItems, name == "HighContrast" ? "High contrast" : name,
                () => _editor.ThemeName = choice, _editor.ThemeName == choice);
        }
        _menu.Items.Add(themes);
        var font = new ToolStripMenuItem($"Font — {_editor.Font.Name}, {_editor.Font.SizeInPoints:0.#} pt");
        Add(font.DropDownItems, "Choose font…", ChooseFont);
        var sizes = new ToolStripMenuItem("Size");
        foreach (float size in new float[] { 6, 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 40 })
        {
            float choice = size;
            Add(sizes.DropDownItems, size + " pt", () => _editor.SetEditorFont(_editor.Font.Name, choice), Math.Abs(_editor.Font.SizeInPoints - size) < 0.1F);
        }
        font.DropDownItems.Add(sizes);
        Add(font.DropDownItems, "Reset font", () => _editor.SetEditorFont("Consolas", 11F));
        _menu.Items.Add(font);
        _menu.Items.Add(new ToolStripSeparator());
        Add(_menu.Items, "Line numbers", () => _editor.ShowLineNumbers = !_editor.ShowLineNumbers, _editor.ShowLineNumbers);
        Add(_menu.Items, "Highlight current line", () => _editor.HighlightCurrentLine = !_editor.HighlightCurrentLine, _editor.HighlightCurrentLine);
        Add(_menu.Items, "Show spaces and tabs", () => _editor.ShowWhitespace = !_editor.ShowWhitespace, _editor.ShowWhitespace);
        var indentation = new ToolStripMenuItem("Indentation");
        foreach (int width in new[] { 2, 4, 8 })
        {
            int choice = width;
            Add(indentation.DropDownItems, $"Tab size: {width}", () => _editor.TabSize = choice, _editor.TabSize == width);
        }
        indentation.DropDownItems.Add(new ToolStripSeparator());
        Add(indentation.DropDownItems, "Insert spaces for Tab", () => _editor.InsertSpacesForTab = !_editor.InsertSpacesForTab, _editor.InsertSpacesForTab);
        Add(indentation.DropDownItems, "Automatic indentation", () => _editor.AutoIndent = !_editor.AutoIndent, _editor.AutoIndent);
        _menu.Items.Add(indentation);
        Add(_menu.Items, "Read-only", () => _editor.ReadOnly = !_editor.ReadOnly, _editor.ReadOnly);
        var languages = new ToolStripMenuItem("Syntax language");
        Add(languages.DropDownItems, "Detect from filename", () => _editor.AutoDetectLanguage = true, _editor.AutoDetectLanguage);
        languages.DropDownItems.Add(new ToolStripSeparator());
        foreach (SyntaxLanguage language in Enum.GetValues<SyntaxLanguage>())
        {
            SyntaxLanguage choice = language;
            Add(languages.DropDownItems, SyntaxLanguages.DisplayName(choice), () => _editor.Language = choice,
                !_editor.AutoDetectLanguage && !_editor.UsesCustomHighlighter && _editor.Language == choice);
        }
        _menu.Items.Add(languages);
        _menu.Items.Add(new ToolStripSeparator());
        Add(_menu.Items, _editor.ToolbarCollapsed ? "Expand toolbar" : "Collapse toolbar",
            () => _editor.ToolbarCollapsed = !_editor.ToolbarCollapsed);
        Add(_menu.Items, "Reset toolbar position", () => _editor.ToolbarVerticalOffset = 8);
        Add(_menu.Items, _editor.ShowFloatingToolbar ? "Hide toolbar" : "Show toolbar",
            () => _editor.ShowFloatingToolbar = !_editor.ShowFloatingToolbar);
        _menu.Items.Add(new ToolStripSeparator());
        Add(_menu.Items, "Return to editor", () => { });
    }

    private static void Add(ToolStripItemCollection items, string text, Action action, bool isChecked = false)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked, AccessibleName = text };
        item.Click += (_, _) => action();
        items.Add(item);
    }

    private void ChooseFont()
    {
        using var dialog = new FontDialog
        {
            Font = _editor.Font, FontMustExist = true, FixedPitchOnly = true,
            MinSize = 6, MaxSize = 40, ShowEffects = false, ShowColor = false,
            AllowScriptChange = false
        };
        if (dialog.ShowDialog(_editor.FindForm()) == DialogResult.OK)
            _editor.SetEditorFont(dialog.Font.Name, dialog.Font.SizeInPoints);
    }

    private void Execute(Action action)
    {
        _editor.NotifyToolbarInteraction();
        action();
        _editor.ReturnFocusFromToolbar();
    }

    private void ReturnFocusDeferred()
    {
        if (_editor.IsDisposed || !_editor.IsHandleCreated) return;
        try
        {
            _editor.BeginInvoke((Action)(() =>
            {
                if (!_editor.IsDisposed && _editor.Visible && _editor.Enabled)
                    _editor.ReturnFocusFromToolbar();
            }));
        }
        catch (InvalidOperationException) when (_editor.Disposing || _editor.IsDisposed || !_editor.IsHandleCreated) { }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _editor.NotifyToolbarInteraction();
        base.OnMouseDown(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.F10))
        {
            _editor.ReturnFocusFromToolbar();
            return true;
        }
        Keys code = keyData & Keys.KeyCode;
        bool controlOrAlt = (keyData & (Keys.Control | Keys.Alt)) != 0;
        if (!controlOrAlt && (code == Keys.Tab || code is Keys.Down or Keys.Up or Keys.Left or Keys.Right))
        {
            bool forward = code == Keys.Tab ? (keyData & Keys.Shift) == 0 : code is Keys.Down or Keys.Right;
            SelectNextControl(ActiveChild(), forward, true, false, true);
            return true;
        }
        if (code is Keys.Enter or Keys.Space)
        {
            if (!controlOrAlt && ActiveChild() is Button button) button.PerformClick();
            return true;
        }
        if (code is Keys.Back or Keys.Delete) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private Control? ActiveChild() => Controls.Cast<Control>().FirstOrDefault(c => c.Focused);
    private int Scale(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96.0));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var rect = new RectangleF(0.5F, 0.5F, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
        if (rect.Width <= 0 || rect.Height <= 0) return;
        using var path = RoundedRectangle(rect, Math.Min(Scale(8), Width / 2F));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var background = new SolidBrush(_editor.Palette.StatusBackground);
        using var border = new Pen(_editor.Palette.LineNumber);
        e.Graphics.FillPath(background, path);
        e.Graphics.DrawPath(border, path);
    }

    private static GraphicsPath RoundedRectangle(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Max(1, radius * 2);
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _menu.Dispose();
            _tips.Dispose();
            _toolbarFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ToolbarGrip(LikeEditControl editor) : Control
    {
        private int _dragStartY, _startOffset;

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            Cursor = Cursors.SizeNS;
            TabStop = false;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            editor.NotifyToolbarInteraction();
            _dragStartY = MousePosition.Y;
            _startOffset = editor.ToolbarVerticalOffset;
            Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Capture || e.Button != MouseButtons.Left) return;
            int delta = (int)Math.Round((MousePosition.Y - _dragStartY) * 96.0 / Math.Max(1, DeviceDpi));
            editor.ToolbarVerticalOffset = _startOffset + delta;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            Capture = false;
            base.OnMouseUp(e);
            editor.ReturnFocusFromToolbar();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(editor.Palette.LineNumber);
            float scale = DeviceDpi / 96F;
            float start = (Width - 12 * scale) / 2;
            e.Graphics.DrawLine(pen, start, Height / 2F - 1, start + 12 * scale, Height / 2F - 1);
            e.Graphics.DrawLine(pen, start, Height / 2F + 2, start + 12 * scale, Height / 2F + 2);
        }
    }
}
