using LikeEdit.Core;

namespace LikeEdit.Notepad;

internal sealed class EncodingDialog : Form
{
    private readonly ComboBox _formats = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, DisplayMember = nameof(TextFileFormat.DisplayName), TabIndex = 0 };

    private EncodingDialog(TextFileFormat selected, string title, bool opening)
    {
        Text = title;
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 185);
        Padding = new Padding(16);
        var help = new Label
        {
            AutoSize = false, Dock = DockStyle.Fill,
            Text = opening
                ? "Choose the file's known encoding. A matching byte-order mark is recognized. For automatic detection, cancel and use Open. An already open path keeps its existing tab."
                : "The selected encoding is used after you confirm. ASCII saves reject characters outside the 7-bit ASCII range; no characters are silently replaced."
        };
        foreach (TextFileFormat format in TextFileFormat.All) _formats.Items.Add(format);
        _formats.SelectedItem = TextFileFormat.All.FirstOrDefault(f => f == selected) ?? TextFileFormat.Utf8;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(0, 6, 0, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        Controls.Add(help); Controls.Add(_formats); Controls.Add(buttons);
        AcceptButton = ok; CancelButton = cancel;
    }

    public static TextFileFormat? Choose(IWin32Window owner, TextFileFormat selected, string title, bool opening = false)
    {
        using var dialog = new EncodingDialog(selected, title, opening);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._formats.SelectedItem as TextFileFormat : null;
    }
}

internal sealed class GoToDialog : Form
{
    private readonly NumericUpDown _line;

    private GoToDialog(int current, int maximum)
    {
        Text = "Go To Line";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
        ClientSize = new Size(320, 135); Padding = new Padding(14);
        _line = new NumericUpDown { Minimum = 1, Maximum = maximum, Value = current, Dock = DockStyle.Top, ThousandsSeparator = true };
        var label = new Label { Text = $"Line number (1–{maximum:N0})", Dock = DockStyle.Top, Height = 24 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 34 };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var ok = new Button { Text = "Go To", AutoSize = true, DialogResult = DialogResult.OK };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        Controls.Add(_line); Controls.Add(label); Controls.Add(buttons);
        AcceptButton = ok; CancelButton = cancel;
        Shown += (_, _) => { _line.Focus(); _line.Select(0, _line.Text.Length); };
    }

    public static int? Choose(IWin32Window owner, int current, int maximum)
    {
        using var dialog = new GoToDialog(current, maximum);
        return dialog.ShowDialog(owner) == DialogResult.OK ? (int)dialog._line.Value : null;
    }
}
