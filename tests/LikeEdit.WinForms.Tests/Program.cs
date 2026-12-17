using LikeEdit.Core;
using System.Diagnostics;
using LikeEdit.Testing;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

namespace LikeEdit.WinForms.Tests;

internal static class Program
{
    private static int _passed, _failed;
    private static readonly List<TestCaseEvidence> Results = new();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--build-info")
        {
            TestEvidence.WriteBuildInfo("LikeEdit.WinForms.Tests", typeof(TextDocument).Assembly, typeof(SyntaxCache).Assembly, typeof(LikeEditControl).Assembly, typeof(LikeEdit.Notepad.NotepadForm).Assembly);
            return 0;
        }
        if (args.Length != 0 && !(args.Length == 2 && args[0] == "--json"))
        { Console.Error.WriteLine("Usage: LikeEdit.WinForms.Tests [--json report.json | --build-info]"); return 2; }
        if (!Environment.UserInteractive) { Console.Error.WriteLine("Native tests require an interactive Windows desktop."); return 2; }
        ApplicationConfiguration.Initialize();
        Run("four Esc returns focus without closing a tab or invoking the form CancelButton", () => WithHost((host, tabs, first, second, target) =>
        {
            int exits = 0, cancelled = 0;
            using var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            host.Controls.Add(cancel);
            host.CancelButton = cancel;
            cancel.Click += (_, _) => cancelled++;
            first.ExitRequested += (_, _) => exits++;
            tabs.ActivateEditor(first);
            first.Key(Keys.Escape);
            first.Key(Keys.Escape);
            first.Key(Keys.Escape);
            Check(exits == 0, "Exited before four Esc presses");
            first.Key(Keys.Escape);
            Application.DoEvents();
            Check(exits == 1, "Expected exactly one exit event");
            Check(target.Focused, "Focus did not return to host target");
            Check(tabs.Editors.Count == 2, "Exit closed a tab");
            Check(cancelled == 0, "Escape reached CancelButton");
        }));
        Run("autorepeat does not advance the Esc counter", () => WithHost((host, tabs, first, second, target) =>
        {
            tabs.ActivateEditor(first);
            first.Key(Keys.Escape);
            for (int i = 0; i < 20; i++) first.Key(Keys.Escape, true);
            Check(first.Session.EscapeCount == 1, "Repeated WM_KEYDOWN advanced count");
            first.Key(Keys.F12);
            Check(first.Session.EscapeCount == 0, "Ignored key did not reset count");
        }));
        Run("tab and focus changes reset each session's Esc counter", () => WithHost((host, tabs, first, second, target) =>
        {
            tabs.ActivateEditor(first);
            first.Key(Keys.Escape); first.Key(Keys.Escape); first.Key(Keys.Escape);
            tabs.ActivateEditor(second);
            Check(first.Session.EscapeCount == 0, "Old tab retained sequence");
            second.Key(Keys.Escape);
            Check(second.Session.EscapeCount == 1, "Second tab shared counter");
            tabs.ActivateEditor(first);
            Check(second.Session.EscapeCount == 0 && first.Session.EscapeCount == 0, "Tab switch did not reset counters");
        }));
        Run("undo and caret histories remain independent across tabs", () => WithHost((host, tabs, first, second, target) =>
        {
            first.Session.MoveCaret(first.Document.End);
            first.Session.InsertText("AAA");
            second.Session.MoveCaret(second.Document.End);
            second.Session.InsertText("BBB");
            string secondText = second.Document.Text;
            var secondCaret = second.Session.Caret;
            first.Undo();
            Check(second.Document.Text == secondText && second.Session.Caret == secondCaret, "Undo changed another editor");
            Check(!first.Document.Text.EndsWith("AAA", StringComparison.Ordinal), "Undo did not revert edit");
        }));
        Run("Ctrl+Shift+S emits one save-as request", () => WithHost((host, tabs, first, second, target) =>
        {
            int saveAs = 0;
            first.HostCommandRequested += (_, e) => { if (e.Command == HostCommand.SaveAs) saveAs++; };
            tabs.ActivateEditor(first);
            first.Key(Keys.Control | Keys.Shift | Keys.S);
            Check(saveAs == 1, $"Save as emitted {saveAs} requests");
        }));
        Run("dirty tabs cannot close without a host decision", () => WithHost((host, tabs, first, second, target) =>
        {
            first.Session.InsertText("unsaved");
            Check(!tabs.CloseEditor(first), "Dirty tab silently closed");
            Check(tabs.Editors.Count == 2, "Cancelled close removed tab");
            Check(tabs.CloseEditor(first, true), "Explicit forced close failed");
            Check(tabs.Editors.Count == 1, "Forced close did not remove tab");
        }));
        Run("bottom-half picker opens without destroying editors", () => WithHost((host, tabs, first, second, target) =>
        {
            tabs.ActivateEditor(first);
            first.Key(Keys.Control | Keys.Shift | Keys.T);
            Application.DoEvents();
            Check(tabs.IsBufferPickerVisible, "Picker did not open");
            Check(tabs.Editors.Count == 2, "Picker changed workspace");
            tabs.HideBufferPicker();
            Check(!tabs.IsBufferPickerVisible, "Picker did not close");
        }));
        Run("surrogate pair text input is inserted as one character", () => WithHost((host, tabs, first, second, target) =>
        {
            first.SetDocument(new TextDocument());
            first.Session.EnterInsertMode();
            first.Type("😀");
            Check(first.Document.Text == "😀", "Supplementary character was damaged");
            first.Key(Keys.Back);
            Check(first.Document.Text.Length == 0, "Backspace split surrogate pair");
        }));
        Run("read-only editor preserves text during keyboard editing", () => WithHost((host, tabs, first, second, target) =>
        {
            string before = first.Document.Text;
            first.ReadOnly = true;
            first.Session.EnterInsertMode();
            first.Type("new text"); first.Key(Keys.Back); first.Key(Keys.Delete);
            Check(first.Document.Text == before, "Read-only text changed");
        }));
        Run("all built-in syntax modes paint in a real control", () => WithHost((host, tabs, first, second, target) =>
        {
            tabs.ActivateEditor(first);
            first.SetDocument(new TextDocument("/* comment\n  continued */\nvar message = \"text\";\n// 😀 e\u0301 中\n"));
            using var bitmap = new Bitmap(first.Width, first.Height);
            foreach (SyntaxLanguage language in Enum.GetValues<SyntaxLanguage>())
            {
                first.Language = language;
                first.DrawToBitmap(bitmap, first.ClientRectangle);
            }
            first.Palette = EditorPalette.Light;
            first.ShowLineNumbers = false;
            first.DrawToBitmap(bitmap, first.ClientRectangle);
        }));
        Run("externally owned session remains usable after control disposal", () =>
        {
            using var session = new EditorSession(new TextDocument("external"));
            var editor = new LikeEditControl(session);
            editor.Dispose();
            session.InsertText("x");
            Check(session.Document.Text.StartsWith("x", StringComparison.Ordinal), "Control disposed host-owned session");
        });
        Run("explicit language and custom highlighter survive save", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), "likeedit-ui-" + Guid.NewGuid().ToString("N") + ".cs");
            try
            {
                using var editor = new LikeEditControl();
                editor.Language = SyntaxLanguage.Python;
                editor.SetDocument(new TextDocument("text"));
                editor.SaveFile(path);
                Check(editor.Language == SyntaxLanguage.Python, "Save replaced explicit language");
                ISyntaxHighlighter custom = SyntaxHighlighter.Create(SyntaxLanguage.Sql);
                editor.Highlighter = custom;
                editor.SaveFile();
                Check(ReferenceEquals(editor.Highlighter, custom), "Save replaced host highlighter");
                editor.AutoDetectLanguage = true;
                Check(editor.Language == SyntaxLanguage.CSharp, "Automatic language reset did not detect extension");
            }
            finally { File.Delete(path); }
        });
        Run("disposing editor preserves host-owned context menu", () =>
        {
            using var shared = new ContextMenuStrip();
            var editor = new LikeEditControl { ContextMenuStrip = shared };
            editor.Dispose();
            Check(!shared.IsDisposed, "Editor disposed host-owned menu");
        });
        ToolbarTests.Register(Run);
        IntegrationTests.Register(Run);
        NotepadHostingTests.Register(Run);
        NotepadApplicationTests.Register(Run);
        ComparisonUiTests.Register(Run);
        HistoryUiTests.Register(Run);
        Console.WriteLine($"\n{_passed} passed, {_failed} failed. Native Windows WinForms suite.");
        if (args.Length == 2 && args[0] == "--json")
            TestEvidence.Write(args[1], "LikeEdit.WinForms.Tests", Results, typeof(TextDocument).Assembly, typeof(SyntaxCache).Assembly, typeof(LikeEditControl).Assembly, typeof(LikeEdit.Notepad.NotepadForm).Assembly);
        return _failed == 0 ? 0 : 1;
    }

    private static void WithHost(Action<Form, LikeEditTabControl, TestEditor, TestEditor, TextBox> action)
    {
        using var host = new Form { ClientSize = new Size(960, 600), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
        var target = new TextBox { Dock = DockStyle.Top, Text = "Host focus target" };
        var tabs = new LikeEditTabControl { Dock = DockStyle.Fill, ExitFocusTarget = target };
        host.Controls.Add(tabs);
        host.Controls.Add(target);
        var first = new TestEditor();
        first.SetDocument(new TextDocument("first\nline two"));
        first.Language = SyntaxLanguage.CSharp;
        var second = new TestEditor();
        second.SetDocument(new TextDocument("second\nline two"));
        second.Language = SyntaxLanguage.Python;
        tabs.AddEditor(first, "first.cs");
        tabs.AddEditor(second, "second.py");
        host.Show();
        host.Activate();
        Application.DoEvents();
        try { action(host, tabs, first, second, target); }
        finally { host.Close(); Application.DoEvents(); }
    }

    private static void Run(string name, Action body)
    {
        var clock = Stopwatch.StartNew();
        try { body(); Console.WriteLine("PASS " + name); _passed++; Results.Add(new(name, true, clock.Elapsed.TotalMilliseconds, null)); }
        catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); _failed++; Results.Add(new(name, false, clock.Elapsed.TotalMilliseconds, ex.ToString())); }
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class TestEditor : LikeEditControl
    {
        public bool Key(Keys keys, bool repeated = false)
        {
            var message = Message.Create(Handle, 0x100, (nint)(keys & Keys.KeyCode), (nint)(1L | (repeated ? 1L << 30 : 0)));
            return base.ProcessCmdKey(ref message, keys);
        }
        public void Type(string text) { foreach (char c in text) base.OnKeyPress(new KeyPressEventArgs(c)); }
    }
}
