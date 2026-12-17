using LikeEdit.Core;
using LikeEdit.WinForms;

namespace LikeEdit.WinForms.Tests;

public static class IntegrationTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Integration: disposing a focused owned editor leaves the host usable", () =>
        {
            using var host = new Form { ClientSize = new Size(900, 600), ShowInTaskbar = false };
            var target = new TextBox { Dock = DockStyle.Top };
            var editor = new LikeEditControl { Dock = DockStyle.Fill };
            EditorSession ownedSession = editor.Session;
            host.Controls.Add(editor); host.Controls.Add(target);
            host.Show(); host.Activate(); editor.Focus(); Application.DoEvents();
            Check(editor.Focused, "Editor did not receive native focus before disposal");
            editor.Dispose();
            Application.DoEvents();
            Check(editor.IsDisposed && !host.IsDisposed, "Disposing the editor damaged its host");
            try { ownedSession.ResetEscapeSequence(); throw new Exception("Owned session was not disposed"); }
            catch (ObjectDisposedException) { }
            Check(target.Focus() && target.Focused, "Host could not receive focus after editor disposal");
            target.SelectedText = "Host remains usable";
            Check(target.Text == "Host remains usable", "Host input failed after editor disposal");
            host.Close(); Application.DoEvents();
        });
        test("Integration: closing callback cannot shift and dispose the wrong tab", () =>
        {
            using var tabs = new LikeEditTabControl();
            var first = tabs.NewDocument("first", "A");
            var second = tabs.NewDocument("second", "B");
            var third = tabs.NewDocument("third", "C");
            tabs.DocumentClosing += (_, e) => { if (e.Editor == second) tabs.CloseEditor(first); };
            Check(tabs.CloseEditor(second), "Closing B failed");
            Check(tabs.Editors.Count == 1 && tabs.Editors[0] == third && !third.IsDisposed, "Wrong tab was removed");
            Check(first.IsDisposed && second.IsDisposed, "Removed editors were not disposed");
        });
        test("Integration: recursive close of the same editor is rejected", () =>
        {
            using var tabs = new LikeEditTabControl();
            var editor = tabs.NewDocument(); int attempts = 0;
            tabs.DocumentClosing += (_, e) => { attempts++; Check(!tabs.CloseEditor(e.Editor), "Recursive close should be rejected"); };
            Check(tabs.CloseEditor(editor) && attempts == 1 && tabs.Editors.Count == 0, "Recursive close corrupted the workspace");
        });
        test("Integration: throwing removal observer still disposes owned editor", () =>
        {
            using var tabs = new LikeEditTabControl(); var editor = tabs.NewDocument();
            tabs.EditorRemoved += (_, _) => throw new InvalidOperationException("observer failure");
            try { tabs.CloseEditor(editor); throw new Exception("Observer exception was not propagated"); }
            catch (InvalidOperationException ex) when (ex.Message == "observer failure") { }
            Check(editor.IsDisposed && tabs.Editors.Count == 0, "Detached editor leaked after observer failure");
        });
        test("Integration: adding a configured editor preserves host appearance and focus target", () =>
        {
            using var target = new Button(); using var defaultTarget = new Button();
            using var tabs = new LikeEditTabControl { ExitFocusTarget = defaultTarget };
            var editor = new LikeEditControl { ThemeName = "Light", ExitFocusTarget = target };
            tabs.AddEditor(editor);
            Check(editor.ThemeName == "Light", "Workspace overwrote explicit appearance");
            Check(editor.ExitFocusTarget == target, "Workspace overwrote explicit focus target");
        });
        test("Integration: modeless find hides when its document tab becomes hidden", () =>
        {
            using var host = new Form { ClientSize = new Size(900, 600), ShowInTaskbar = false };
            var tabs = new LikeEditTabControl { Dock = DockStyle.Fill }; host.Controls.Add(tabs);
            var first = tabs.NewDocument("first", "First.cs"); var second = tabs.NewDocument("second", "Second.cs");
            host.Show(); tabs.ActivateEditor(first); Application.DoEvents(); first.ShowFind(true); Application.DoEvents();
            Form find = Application.OpenForms.Cast<Form>().Single(f => f != host && f.Text.StartsWith("LikeEdit — Find / Replace", StringComparison.Ordinal));
            Check(find.Visible && find.Text.Contains("First.cs", StringComparison.Ordinal), "Find dialog does not identify its target");
            tabs.ActivateEditor(second); Application.DoEvents();
            Check(!find.Visible && first.Document.Text == "first" && second.Document.Text == "second", "Find dialog remained over the wrong tab");
            host.Close(); Application.DoEvents();
        });
        test("Integration: native message preprocessing consumes four Escape presses", () =>
        {
            using var host = new Form { ClientSize = new Size(900, 600), ShowInTaskbar = false };
            var target = new Button { Dock = DockStyle.Top, Text = "Host" };
            var editor = new LikeEditControl { Dock = DockStyle.Fill, ExitFocusTarget = target };
            host.Controls.Add(editor); host.Controls.Add(target); host.Show(); editor.Focus(); Application.DoEvents();
            int exits = 0; editor.ExitRequested += (_, _) => exits++;
            for (int i = 0; i < 4; i++)
            {
                Message message = Message.Create(editor.Handle, 0x100, (nint)Keys.Escape, (nint)1);
                Check(editor.PreProcessMessage(ref message), "Native key preprocessing did not consume Escape");
            }
            Application.DoEvents();
            Check(exits == 1 && target.Focused && !editor.IsDisposed, "Native preprocessing did not hand focus to host");
            host.Close(); Application.DoEvents();
        });
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
