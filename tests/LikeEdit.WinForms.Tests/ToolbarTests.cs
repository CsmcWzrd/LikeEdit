using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

namespace LikeEdit.WinForms.Tests;

public static class ToolbarTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Toolbar: tiny right-edge overlay stays within the editor", () => WithEditor((host, editor, target) =>
        {
            Control toolbar = FindToolbar(editor);
            Check(toolbar.Visible, "Toolbar is not visible by default");
            Check(toolbar.AccessibleRole == AccessibleRole.ToolBar, "Toolbar accessible role is missing");
            int logicalWidth = (int)Math.Round(toolbar.Width * 96.0 / toolbar.DeviceDpi);
            Check(logicalWidth is >= 34 and <= 38, "Toolbar is not compact");
            Check(toolbar.Right < editor.Width - SystemInformation.VerticalScrollBarWidth, "Toolbar covers the scrollbar");
            editor.ToolbarVerticalOffset = 100_000;
            Check(toolbar.Bottom < editor.ClientSize.Height, "Dragged toolbar was not clamped");
            editor.ToolbarVerticalOffset = 0;
            Check(toolbar.Top >= 0, "Toolbar moved outside the viewport");
        }));
        test("Toolbar: theme button changes only its own editor", () => WithEditor((host, editor, target) =>
        {
            using var other = new LikeEditControl();
            EditorPalette unchanged = other.Palette;
            Button theme = ButtonNamed(editor, "Toggle editor theme");
            editor.Session.HandleKey(EditorKey.Escape);
            theme.PerformClick();
            Check(editor.ThemeName == "Light", "Theme button did not apply light theme");
            Check(other.Palette == unchanged && other.ThemeName == "Dark", "Theme leaked into another editor");
            Check(editor.Session.EscapeCount == 0, "Toolbar action retained escape count");
            Check(editor.Focused, "Theme action did not return focus to editor");
        }));
        test("Toolbar: zoom buttons update editor font without changing text", () => WithEditor((host, editor, target) =>
        {
            string text = editor.Document.Text;
            float before = editor.Font.SizeInPoints;
            ButtonNamed(editor, "Increase editor font size").PerformClick();
            Check(editor.Font.SizeInPoints > before, "Increase button failed");
            ButtonNamed(editor, "Decrease editor font size").PerformClick();
            Check(Math.Abs(editor.Font.SizeInPoints - before) < 0.1F, "Decrease button failed");
            Check(editor.Document.Text == text && !editor.Document.IsDirty, "Zoom changed the document");
        }));
        test("Toolbar: collapse keeps a settings button and preserves editing state", () => WithEditor((host, editor, target) =>
        {
            var caret = editor.Session.Caret;
            Control toolbar = FindToolbar(editor);
            int expandedHeight = toolbar.Height;
            ButtonNamed(editor, "Collapse editor toolbar").PerformClick();
            Check(editor.ToolbarCollapsed && toolbar.Height < expandedHeight, "Toolbar did not collapse");
            Check(ButtonNamed(editor, "Editor settings").Visible, "Collapsed settings button is missing");
            Check(!ButtonNamed(editor, "Increase editor font size").Visible, "Collapsed extra button is still visible");
            Check(editor.Session.Caret == caret, "Collapse moved the caret");
            editor.ToolbarCollapsed = false;
            Check(toolbar.Height == expandedHeight, "Expand did not restore toolbar");
        }));
        test("Toolbar: small editor collapses automatically and tiny editor hides overlay", () => WithEditor((host, editor, target) =>
        {
            Control toolbar = FindToolbar(editor);
            int expanded = toolbar.Height;
            host.ClientSize = new Size(210, 170);
            Application.DoEvents();
            Check(toolbar.Visible && toolbar.Height < expanded, "Small editor did not use compact layout");
            Check(!editor.ToolbarCollapsed, "Automatic compact layout overwrote user preference");
            host.ClientSize = new Size(90, 60);
            Application.DoEvents();
            Check(!toolbar.Visible, "Toolbar cannot fit yet remains visible");
            host.ClientSize = new Size(920, 580);
            Application.DoEvents();
            Check(toolbar.Visible && toolbar.Height == expanded, "Resizing did not restore toolbar");
        }));
        test("Toolbar: keyboard entry and Escape return do not trigger four-Esc exit", () => WithEditor((host, editor, target) =>
        {
            int exits = 0;
            editor.ExitRequested += (_, _) => exits++;
            editor.Focus();
            editor.Key(Keys.Escape); editor.Key(Keys.Escape); editor.Key(Keys.Escape);
            editor.Key(Keys.Alt | Keys.F10);
            Control toolbar = FindToolbar(editor);
            Check(toolbar.ContainsFocus, "Alt+F10 did not focus the toolbar");
            Check(editor.Session.EscapeCount == 0, "Entering toolbar did not reset sequence");
            Control focused = Descendants(toolbar).First(c => c.Focused);
            var message = Message.Create(focused.Handle, 0x100, (nint)Keys.Escape, (nint)1);
            Check(focused.PreProcessMessage(ref message), "Toolbar did not consume Escape");
            Application.DoEvents();
            Check(editor.Focused && exits == 0 && editor.Session.EscapeCount == 0, "Toolbar Escape propagated to editor exit sequence");
        }));
        test("Toolbar: navigation and activation keys never edit the document", () => WithEditor((host, editor, target) =>
        {
            editor.Session.EnterInsertMode();
            editor.Session.InsertText("unsaved ");
            string text = editor.Document.Text;
            Button settings = ButtonNamed(editor, "Editor settings");
            editor.FocusFloatingToolbar();
            Check(RouteKey(settings, Keys.Tab), "Toolbar did not handle Tab");
            Button theme = ButtonNamed(editor, "Toggle editor theme");
            Check(theme.Focused, "Tab did not move to the next toolbar button");
            Check(RouteKey(theme, Keys.Shift | Keys.Tab), "Toolbar did not handle Shift+Tab");
            Check(settings.Focused, "Shift+Tab did not move backwards");
            Check(RouteKey(settings, Keys.Back), "Toolbar did not consume Backspace");
            Check(RouteKey(settings, Keys.Delete), "Toolbar did not consume Delete");
            RouteKey(settings, Keys.Control | Keys.Z);
            Check(editor.Document.Text == text && editor.Session.CanUndo, "Toolbar keyboard input changed the document or undo history");
            Button increase = ButtonNamed(editor, "Increase editor font size");
            float size = editor.Font.SizeInPoints;
            increase.Focus();
            Check(RouteKey(increase, Keys.Enter), "Toolbar did not handle Enter activation");
            Check(editor.Font.SizeInPoints > size, "Enter did not activate toolbar button");
            size = editor.Font.SizeInPoints;
            increase.Focus();
            Check(RouteKey(increase, Keys.Space), "Toolbar did not handle Space activation");
            Check(editor.Font.SizeInPoints > size, "Space did not activate toolbar button");
            Check(editor.Document.Text == text && editor.Session.CanUndo, "Activation keys modified document content");
        }));
        test("Toolbar: preferences apply once and preserve text selection and undo", () => WithEditor((host, editor, target) =>
        {
            editor.Session.InsertText("new ");
            editor.Session.MoveCaret(new TextPosition(0, 1));
            editor.Session.MoveCaret(new TextPosition(0, 3), true);
            string text = editor.Document.Text;
            var selection = editor.Session.Selection;
            int notifications = 0;
            editor.AppearanceChanged += (_, _) => notifications++;
            var settings = editor.CapturePreferences() with
            {
                Theme = "Light", FontSize = 14, TabSize = 8, ShowLineNumbers = false,
                ShowWhitespace = true, HighlightCurrentLine = false,
                AutoIndent = true, InsertSpacesForTab = true, ToolbarCollapsed = true
            };
            editor.ApplyPreferences(settings);
            Check(notifications == 1, $"Apply emitted {notifications} preference notifications");
            Check(editor.CapturePreferences() == settings.Normalize(), "Preferences did not round trip");
            Check(editor.Document.Text == text && editor.Session.Selection == selection && editor.Session.CanUndo,
                "Applying appearance damaged editing state");
        }));
        test("Toolbar: restoring preferences retains a host custom highlighter", () => WithEditor((host, editor, target) =>
        {
            ISyntaxHighlighter custom = SyntaxHighlighter.Create(SyntaxLanguage.Sql);
            editor.Highlighter = custom;
            editor.ApplyPreferences(editor.CapturePreferences() with { Language = "Python", AutoDetectLanguage = false });
            Check(ReferenceEquals(editor.Highlighter, custom), "Preferences replaced host custom highlighter");
            editor.AutoDetectLanguage = true;
            Check(!editor.UsesCustomHighlighter, "Explicit filename detection did not clear custom flag");
        }));
        test("Toolbar: document replacement retains editor preferences", () => WithEditor((host, editor, target) =>
        {
            editor.TabSize = 8; editor.AutoIndent = true; editor.InsertSpacesForTab = true; editor.ReadOnly = true;
            editor.SetDocument(new TextDocument("replacement"));
            Check(editor.TabSize == 8 && editor.AutoIndent && editor.InsertSpacesForTab && editor.ReadOnly,
                "Replacing document reset configured preferences");
        }));
        test("Toolbar: zoom retains host-owned font and selection contrast", () => WithEditor((host, editor, target) =>
        {
            using var font = new Font("Consolas", 10F);
            editor.Font = font;
            editor.ZoomFont(1);
            using var bitmap = new Bitmap(40, 40);
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.DrawString("x", font, Brushes.Black, PointF.Empty);
            editor.ThemeName = "System";
            Check(editor.Palette.SelectionForeground == SystemColors.HighlightText,
                "System selection does not use the corresponding system text color");
        }));
    }

    private static void WithEditor(Action<Form, TestEditor, Button> action)
    {
        using var host = new Form { ClientSize = new Size(920, 580), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
        var target = new Button { Text = "Host", Dock = DockStyle.Top };
        var editor = new TestEditor { Dock = DockStyle.Fill, ExitFocusTarget = target };
        editor.SetDocument(new TextDocument("first line\nsecond line\nthird line"));
        host.Controls.Add(editor);
        host.Controls.Add(target);
        host.Show();
        host.Activate();
        editor.Focus();
        Application.DoEvents();
        try { action(host, editor, target); }
        finally { host.Close(); Application.DoEvents(); }
    }

    private static Control FindToolbar(Control editor) => Descendants(editor).Single(c => c.Name == "LikeEditFloatingToolbar");
    private static Button ButtonNamed(Control editor, string name) => Descendants(editor).OfType<Button>().Single(c => c.AccessibleName == name);
    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child)) yield return descendant;
        }
    }
    // Supply modifier state explicitly to the actual WinForms preprocessing chain without relying on the test operator's physical keyboard.
    private static bool RouteKey(Control control, Keys keyData)
    {
        var message = Message.Create(control.Handle, 0x100, (nint)(keyData & Keys.KeyCode), (nint)1);
        var method = control.GetType().GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Control preprocessing method is unavailable");
        return (bool)(method.Invoke(control, new object[] { message, keyData }) ?? false);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class TestEditor : LikeEditControl
    {
        public bool Key(Keys keys)
        {
            var message = Message.Create(Handle, 0x100, (nint)(keys & Keys.KeyCode), (nint)1);
            return base.ProcessCmdKey(ref message, keys);
        }
    }
}
