using System.Reflection;
using LikeEdit.Core;
using LikeEdit.WinForms;

namespace LikeEdit.WinForms.Tests;

public static class NotepadHostingTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Notepad hosting: standard mode and hidden status survive document replacement", () =>
        {
            using var editor = new LikeEditControl();
            Check(editor.UseCommandMode && editor.ShowStatusBar, "Original host defaults changed");
            editor.UseCommandMode = false;
            editor.ShowStatusBar = false;
            editor.SetDocument(new TextDocument("replacement"));
            Check(!editor.UseCommandMode && !editor.ShowStatusBar && editor.Session.Mode == EditorMode.Insert,
                "Document replacement reset Notepad hosting preferences");
            editor.Session.MoveCaret(editor.Document.End);
            editor.Session.HandleKey(EditorKey.Escape);
            editor.Session.HandleText("q");
            Check(editor.Document.Text == "replacementq", "Text after Escape entered command mode");
            Check(editor.AccessibleDescription?.Contains("Type to insert", StringComparison.Ordinal) == true,
                "Accessible description advertises the wrong input mode");
        });
        test("Notepad hosting: hiding the internal footer expands the editor viewport", () => WithEditor((host, editor, target) =>
        {
            VScrollBar scroll = editor.Controls.OfType<VScrollBar>().Single();
            int originalHeight = scroll.Height;
            string text = editor.Document.Text;
            editor.ShowStatusBar = false;
            Application.DoEvents();
            Check(scroll.Height > originalHeight, "Hiding footer did not reclaim viewport height");
            editor.ShowStatusBar = true;
            Application.DoEvents();
            Check(scroll.Height == originalHeight && editor.Document.Text == text, "Footer toggle changed text or failed to restore geometry");
        }));
        test("Notepad hosting: standard mode retains native four-Escape focus return", () => WithEditor((host, editor, target) =>
        {
            editor.UseCommandMode = false;
            int exits = 0;
            editor.ExitRequested += (_, _) => exits++;
            editor.Key(Keys.Escape);
            editor.Character('q');
            Check(editor.Document.Text.StartsWith('q') && editor.Session.Mode == EditorMode.Insert, "Escape changed ordinary typing into vi commands");
            Check(editor.Session.EscapeCount == 0, "Typing failed to reset Escape gesture");
            for (int i = 0; i < 3; i++) editor.Key(Keys.Escape);
            Check(editor.Focused && exits == 0, "Focus returned before fourth Escape");
            editor.Key(Keys.Escape);
            Application.DoEvents();
            Check(exits == 1 && target.Focused && !editor.IsDisposed, "Fourth Escape did not return focus without closing editor");
        }));
        test("Notepad hosting: Ctrl+T opens a tab in standard mode and preserves modal picker shortcuts", () => WithEditor((host, editor, target) =>
        {
            var commands = new List<HostCommand>();
            editor.HostCommandRequested += (_, e) => commands.Add(e.Command);
            editor.UseCommandMode = false;
            editor.Key(Keys.Control | Keys.T);
            editor.Key(Keys.Control | Keys.Shift | Keys.T);
            editor.UseCommandMode = true;
            editor.Key(Keys.Control | Keys.T);
            Check(commands.SequenceEqual(new[] { HostCommand.New, HostCommand.Buffers, HostCommand.Buffers }),
                "Ctrl+T routing does not respect standard versus modal hosting");
        }));
        test("Notepad hosting: tab close glyph honors dirty cancellation and closes its target", () => WithTabs((host, tabs, nativeTabs) =>
        {
            tabs.ShowTabCloseButtons = true;
            var first = tabs.NewDocument("first", "First.txt");
            var second = tabs.NewDocument("second", "Second.txt");
            second.Session.InsertText("dirty ");
            Application.DoEvents();
            bool cancel = true;
            LikeEditControl? requested = null;
            tabs.DocumentClosing += (_, e) => { requested = e.Editor; e.Cancel = cancel; };
            Rectangle tab = nativeTabs.GetTabRect(1);
            var close = new Point(tab.Right - (int)Math.Round(14 * tabs.DeviceDpi / 96.0), tab.Top + tab.Height / 2);
            Mouse(nativeTabs, MouseButtons.Left, close);
            Check(requested == second && tabs.Editors.Count == 2 && !second.IsDisposed, "Close glyph ignored cancellation or targeted another tab");
            cancel = false;
            Mouse(nativeTabs, MouseButtons.Left, close);
            Check(second.IsDisposed && tabs.Editors.Count == 1 && tabs.Editors[0] == first && !first.IsDisposed,
                "Close glyph did not dispose only the requested editor");
        }));
        test("Notepad hosting: middle-click keeps the same close cancellation contract", () => WithTabs((host, tabs, nativeTabs) =>
        {
            var first = tabs.NewDocument("first", "First.txt");
            tabs.NewDocument("second", "Second.txt");
            first.Session.InsertText("dirty ");
            Application.DoEvents();
            Rectangle tab = nativeTabs.GetTabRect(0);
            Mouse(nativeTabs, MouseButtons.Middle, new Point(tab.Left + tab.Width / 2, tab.Top + tab.Height / 2));
            Check(tabs.Editors.Count == 2 && !first.IsDisposed, "Middle-click bypassed default dirty-close protection");
            tabs.DocumentClosing += (_, e) => e.Cancel = false;
            Mouse(nativeTabs, MouseButtons.Middle, new Point(tab.Left + tab.Width / 2, tab.Top + tab.Height / 2));
            Check(tabs.Editors.Count == 1 && first.IsDisposed, "Middle-click did not close the approved document");
        }));
        test("Notepad hosting: F3 repeats the last case-sensitive search after closing Find", () => WithEditor((host, editor, target) =>
        {
            editor.SetDocument(new TextDocument("Needle needle Needle"));
            editor.UseCommandMode = false;
            editor.ShowFind();
            Application.DoEvents();
            Form find = Application.OpenForms.Cast<Form>().Single(f => f != host && f.Owner == host &&
                f.Text.StartsWith("LikeEdit — Find / Replace", StringComparison.Ordinal));
            Descendants(find).OfType<TextBox>().First().Text = "Needle";
            Descendants(find).OfType<CheckBox>().Single(c => c.Text == "Match case").Checked = true;
            Descendants(find).OfType<Button>().Single(b => b.Text == "Next").PerformClick();
            Check(editor.Session.Selection.Start == new TextPosition(0, 0), "Initial dialog search did not find the first match");
            find.Close();
            Application.DoEvents();
            Check(find.IsDisposed, "The closed modeless Find window is still active");
            editor.Focus();
            editor.Key(Keys.F3);
            Check(editor.Session.Selection.Start == new TextPosition(0, 14) && editor.Session.SelectedText == "Needle",
                "F3 lost the last query/case option after the dialog closed");
            Check(!Application.OpenForms.Cast<Form>().Any(f => f != host && f.Owner == host &&
                f.Text.StartsWith("LikeEdit — Find / Replace", StringComparison.Ordinal)), "F3 opened a replacement empty Find window");
            editor.Key(Keys.Shift | Keys.F3);
            Check(editor.Session.Selection.Start == new TextPosition(0, 0), "Shift+F3 lost case-sensitive backward repetition");
        }));
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void WithEditor(Action<Form, TestEditor, Button> action)
    {
        using var host = new Form { ClientSize = new Size(900, 600), ShowInTaskbar = false };
        var target = new Button { Text = "Host", Dock = DockStyle.Top };
        var editor = new TestEditor { Dock = DockStyle.Fill, ExitFocusTarget = target };
        editor.SetDocument(new TextDocument("content\nsecond line"));
        host.Controls.Add(editor); host.Controls.Add(target);
        host.Show(); host.Activate(); editor.Focus(); Application.DoEvents();
        try { action(host, editor, target); }
        finally { host.Close(); Application.DoEvents(); }
    }

    private static void WithTabs(Action<Form, LikeEditTabControl, TabControl> action)
    {
        using var host = new Form { ClientSize = new Size(900, 600), ShowInTaskbar = false };
        var workspace = new LikeEditTabControl { Dock = DockStyle.Fill };
        host.Controls.Add(workspace); host.Show(); host.Activate(); Application.DoEvents();
        try { action(host, workspace, workspace.Controls.OfType<TabControl>().Single()); }
        finally { host.Close(); Application.DoEvents(); }
    }

    private static void Mouse(Control control, MouseButtons button, Point location)
    {
        MethodInfo method = typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Mouse event entry point unavailable");
        method.Invoke(control, new object[] { new MouseEventArgs(button, 1, location.X, location.Y, 0) });
        Application.DoEvents();
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class TestEditor : LikeEditControl
    {
        public void Key(Keys keys)
        {
            var message = Message.Create(Handle, 0x100, (nint)(keys & Keys.KeyCode), (nint)1);
            Check(ProcessCmdKey(ref message, keys), "Editor did not consume expected key");
        }
        public void Character(char value) => OnKeyPress(new KeyPressEventArgs(value));
    }
}
