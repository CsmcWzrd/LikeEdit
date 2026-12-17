using System.ComponentModel;
using LikeEdit.WinForms;

namespace LikeEdit.Notepad;

/// <summary>Appearance belongs to each read-only comparison result, independently of editor tabs.</summary>
public abstract class ComparisonResultView : UserControl
{
    private readonly ComparisonAppearanceBar _appearance;
    private Font _codeFont = new("Consolas", 10F, FontStyle.Regular, GraphicsUnit.Point);
    private string _themeName = "Light";

    protected ComparisonResultView()
    {
        Size = new Size(900, 500); Dock = DockStyle.Fill;
        Palette = EditorPalette.Light;
        _appearance = new ComparisonAppearanceBar(this);
        Controls.Add(_appearance);
    }

    protected EditorPalette Palette { get; private set; }
    protected Font CodeFont => _codeFont;
    protected abstract Control PrimaryInput { get; }
    [DefaultValue("Light")]
    public string ThemeName
    {
        get => _themeName;
        set
        {
            Palette = value switch
            {
                "Light" => EditorPalette.Light, "Dark" => EditorPalette.Dark,
                "System" => EditorPalette.System, "HighContrast" => EditorPalette.HighContrast,
                _ => throw new ArgumentException("Unknown comparison theme.", nameof(value))
            };
            _themeName = value;
            ApplyAppearance();
        }
    }
    public float FontSizeInPoints => _codeFont.SizeInPoints;
    public string FontFamilyName => _codeFont.FontFamily.Name;
    public void ZoomFont(int amount) => SetCodeFont(_codeFont.FontFamily.Name, Math.Clamp(_codeFont.SizeInPoints + amount, 6F, 32F));
    public void SetCodeFont(string family, float size)
    {
        if (!float.IsFinite(size) || size < 6 || size > 32) throw new ArgumentOutOfRangeException(nameof(size));
        var next = new Font(family, size, FontStyle.Regular, GraphicsUnit.Point);
        Font previous = _codeFont;
        _codeFont = next;
        ApplyAppearance();
        previous.Dispose();
    }

    protected abstract void ApplyAppearance();
    protected void RevealAppearanceBar() { _appearance.BringToFront(); _appearance.ClampPosition(); }
    public void FocusAppearanceToolbar() => _appearance.FocusSettings();
    internal void FocusComparison() => PrimaryInput.Focus();

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Alt | Keys.F10)) { FocusAppearanceToolbar(); return true; }
        if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.Add)) { ZoomFont(1); return true; }
        if (keyData == (Keys.Control | Keys.OemMinus) || keyData == (Keys.Control | Keys.Subtract)) { ZoomFont(-1); return true; }
        if (keyData == Keys.Escape && _appearance.ContainsFocus) { FocusComparison(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); _appearance?.ClampPosition(); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) _codeFont.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class ComparisonAppearanceBar : FlowLayoutPanel
{
    private readonly ComparisonResultView _owner;
    private readonly Button _settings;
    private readonly List<Control> _expanded = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolTip _tips = new();
    private Point? _drag;
    private bool _collapsed;

    internal ComparisonAppearanceBar(ComparisonResultView owner)
    {
        _owner = owner;
        Width = 38; Height = 168;
        FlowDirection = FlowDirection.TopDown; WrapContents = false;
        BorderStyle = BorderStyle.FixedSingle;
        BackColor = SystemColors.Control;
        Padding = new Padding(2);
        AccessibleName = "Comparison appearance toolbar";
        var grip = new Label { Text = "⠿", Width = 30, Height = 16, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.SizeNS, Margin = Padding.Empty };
        Controls.Add(grip); _expanded.Add(grip);
        grip.MouseDown += (_, e) => { (_owner.FindForm() as ComparisonForm)?.ResetEscapeGesture(); if (e.Button == MouseButtons.Left) { _drag = e.Location; grip.Capture = true; } };
        grip.MouseMove += (_, e) => { if (_drag is Point start && grip.Capture) { Top += e.Y - start.Y; ClampPosition(); } };
        grip.MouseUp += (_, _) => { _drag = null; grip.Capture = false; };
        _settings = AddButton("⚙", "Comparison settings", ShowSettings);
        _expanded.Add(AddButton("◐", "Switch light/dark theme", () => owner.ThemeName = owner.ThemeName == "Dark" ? "Light" : "Dark"));
        _expanded.Add(AddButton("A+", "Larger text", () => owner.ZoomFont(1)));
        _expanded.Add(AddButton("A−", "Smaller text", () => owner.ZoomFont(-1)));
        _expanded.Add(AddButton("⌃", "Collapse toolbar", ToggleCollapsed));
        Top = 70;
    }

    private Button AddButton(string text, string name, Action click)
    {
        var button = new Button { Text = text, Width = 30, Height = 27, FlatStyle = FlatStyle.Popup, Margin = Padding.Empty, AccessibleName = name, TabStop = true };
        button.MouseDown += (_, _) => (_owner.FindForm() as ComparisonForm)?.ResetEscapeGesture();
        button.Click += (_, _) => { (_owner.FindForm() as ComparisonForm)?.ResetEscapeGesture(); click(); };
        _tips.SetToolTip(button, name); Controls.Add(button); return button;
    }

    private void ToggleCollapsed()
    {
        _collapsed = !_collapsed;
        foreach (var control in _expanded) control.Visible = !_collapsed;
        Height = _collapsed ? 34 : 168;
        ClampPosition();
    }

    internal void ClampPosition()
    {
        if (Parent is not Control parent) return;
        Left = Math.Max(0, parent.ClientSize.Width - Width - 24);
        Top = Math.Clamp(Top, 0, Math.Max(0, parent.ClientSize.Height - Height - 8));
        Visible = parent.ClientSize.Width >= Width + 48 && parent.ClientSize.Height >= 40;
    }

    internal void FocusSettings() { if (Visible) _settings.Focus(); else ShowSettings(); }

    private void ShowSettings()
    {
        foreach (ToolStripItem item in _menu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
        _menu.Items.Clear();
        foreach (string theme in new[] { "Light", "Dark", "System", "HighContrast" })
        {
            var item = new ToolStripMenuItem(theme == "HighContrast" ? "High contrast" : theme) { Checked = _owner.ThemeName == theme };
            item.Click += (_, _) => _owner.ThemeName = theme; _menu.Items.Add(item);
        }
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Font…", null, (_, _) =>
        {
            using var initial = new Font(_owner.FontFamilyName, _owner.FontSizeInPoints);
            using var dialog = new FontDialog { Font = initial, FixedPitchOnly = true, FontMustExist = true, MinSize = 6, MaxSize = 32, ShowEffects = false };
            if (dialog.ShowDialog(_owner.FindForm()) == DialogResult.OK) _owner.SetCodeFont(dialog.Font.FontFamily.Name, dialog.Font.SizeInPoints);
            if (!ReferenceEquals(dialog.Font, initial)) dialog.Font.Dispose();
        });
        _menu.Items.Add("Larger text", null, (_, _) => _owner.ZoomFont(1));
        _menu.Items.Add("Smaller text", null, (_, _) => _owner.ZoomFont(-1));
        _menu.Items.Add(_collapsed ? "Expand toolbar" : "Collapse toolbar", null, (_, _) => ToggleCollapsed());
        _menu.Items.Add("Reset toolbar position", null, (_, _) => { Top = 70; ClampPosition(); });
        _menu.Show(_owner, new Point(Math.Max(0, Left - 205), Math.Min(Top, Math.Max(0, _owner.Height - 40))));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _menu.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Read-only virtual grid with Escape routing before native grid dialog handling.</summary>
internal sealed class ComparisonGrid : DataGridView
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<int>? WheelRows { get; set; }
    internal ComparisonGrid()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill; ReadOnly = true; VirtualMode = true;
        AllowUserToAddRows = false; AllowUserToDeleteRows = false; AllowUserToOrderColumns = false;
        AllowUserToResizeRows = false; RowHeadersVisible = false; AutoGenerateColumns = false;
        MultiSelect = false; SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        EditMode = DataGridViewEditMode.EditProgrammatically;
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        BorderStyle = BorderStyle.None; CellBorderStyle = DataGridViewCellBorderStyle.SingleVertical;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = 25; RowTemplate.Height = 23;
        ShowCellToolTips = true; ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
    }

    internal void SetUniformRowHeight(int height)
    {
        if (RowTemplate.Height == height) return;
        int count = RowCount, first = FirstDisplayedScrollingRowIndex;
        int selected = CurrentCell?.RowIndex ?? -1, column = CurrentCell?.ColumnIndex ?? 0;
        // Recreate the shared row template; directly changing a shared row's Height is unsupported.
        RowCount = 0;
        RowTemplate.Height = height;
        RowCount = count;
        if (selected >= 0 && selected < count) CurrentCell = Rows[selected].Cells[column];
        if (first >= 0 && first < count) FirstDisplayedScrollingRowIndex = first;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (FindForm() is ComparisonForm form && form.ProcessComparisonKey(ref msg, keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void OnMouseDown(MouseEventArgs e) { (FindForm() as ComparisonForm)?.ResetEscapeGesture(); base.OnMouseDown(e); }
    protected override void OnEnter(EventArgs e) { (FindForm() as ComparisonForm)?.ResetEscapeGesture(); base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { (FindForm() as ComparisonForm)?.ResetEscapeGesture(); base.OnLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (WheelRows is not null && (ModifierKeys & Keys.Control) == 0)
        {
            WheelRows(-Math.Sign(e.Delta) * Math.Max(1, SystemInformation.MouseWheelScrollLines));
            return;
        }
        base.OnMouseWheel(e);
    }
}
