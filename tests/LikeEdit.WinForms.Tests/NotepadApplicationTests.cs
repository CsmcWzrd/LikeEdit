using System.Text;
using LikeEdit.Core;
using LikeEdit.Notepad;
using LikeEdit.Syntax;

namespace LikeEdit.WinForms.Tests;

public static class NotepadApplicationTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Notepad: startup has one standard-editing tab and familiar menus", () => WithForm((form, directory) =>
        {
            Check(form.Workspace.Editors.Count == 1, "Startup did not create one tab");
            var editor = form.Workspace.ActiveEditor!;
            Check(!editor.UseCommandMode && editor.Session.Mode == EditorMode.Insert, "Notepad requires ordinary typing mode");
            Check(!editor.ShowStatusBar && form.Workspace.ShowTabCloseButtons, "Notepad hosting options were not applied");
            Check(editor.ThemeName == "Light" && !editor.ShowLineNumbers, "Classic light default was not applied");
            Check(editor.Document.FileFormat == TextFileFormat.Utf8 && editor.Document.NewLine == "\r\n" && !editor.Document.IsDirty, "New-file format or clean state is incorrect");
            Check(form.MainMenuStrip!.Items.Cast<ToolStripItem>().Select(i => i.Text).SequenceEqual(new[] { "&File", "&Compare", "&Edit", "F&ormat", "&View", "&Help" }), "Menus differ from the Notepad host");
        }));
        test("Notepad: Unicode source files open in independent highlighted tabs", () => WithForm((form, directory) =>
        {
            string cs = Path.Combine(directory, "unicode.cs"), py = Path.Combine(directory, "unicode.py");
            Write(cs, "class Café { }\r\n", TextFileFormat.Utf16Be);
            Write(py, "print('🙂')\n", TextFileFormat.Utf32Le);
            var first = form.OpenDocument(cs); var second = form.OpenDocument(py);
            Check(form.Workspace.Editors.Count == 2, "Opening files did not replace only the initial blank tab");
            Check(first.Language == SyntaxLanguage.CSharp && second.Language == SyntaxLanguage.Python, "Source language detection failed");
            Check(first.Document.FileFormat == TextFileFormat.Utf16Be && second.Document.FileFormat == TextFileFormat.Utf32Le, "Each tab lost its file format");
            first.Session.InsertText("// ");
            Check(first.Document.IsDirty && !second.Document.IsDirty && !second.Document.Text.Contains("//", StringComparison.Ordinal), "Editing state leaked between tabs");
            Check(form.EncodingStatus.Contains("32", StringComparison.Ordinal), "Status does not describe active encoding");
        }));
        test("Notepad: unknown textual extensions remain editable plain text", () => WithForm((form, directory) =>
        {
            string path = Path.Combine(directory, "source.custom-language"); File.WriteAllText(path, "arbitrary textual source", new UTF8Encoding(false, true));
            var editor = form.OpenDocument(path);
            Check(editor.Language == SyntaxLanguage.PlainText && editor.Document.Text == "arbitrary textual source", "An unknown extension was refused or misclassified");
        }));
        test("Notepad: explicit encoding opens BOM-less UTF-16 source", () => WithForm((form, directory) =>
        {
            string path = Path.Combine(directory, "wide.txt"); Write(path, "ASCII and 漢字\r\n", TextFileFormat.Utf16BeNoBom);
            var editor = form.OpenDocument(path, TextFileFormat.Utf16BeNoBom);
            Check(editor.Document.Text == "ASCII and 漢字\n" && editor.Document.FileFormat == TextFileFormat.Utf16BeNoBom, "Explicit decoding failed");
        }));
        test("Notepad: opening an existing path activates and preserves its draft", () => WithForm((form, directory) =>
        {
            string path = Path.Combine(directory, "same.txt"); File.WriteAllText(path, "original", new UTF8Encoding(false));
            var editor = form.OpenDocument(path); editor.Session.InsertText("draft "); form.NewDocument();
            var reopened = form.OpenDocument(path);
            Check(ReferenceEquals(editor, reopened) && ReferenceEquals(editor, form.Workspace.ActiveEditor), "Duplicate path created another document");
            Check(editor.Document.Text == "draft original" && editor.Document.IsDirty && form.Workspace.Editors.Count == 2, "Existing unsaved changes were reloaded or lost");
        }));
        test("Notepad: Save As conversion updates file bytes title and encoding status", () => WithForm((form, directory) =>
        {
            var editor = form.Workspace.ActiveEditor!; editor.Session.InsertText("Café 🙂\nnext");
            string path = Path.Combine(directory, "converted.txt"); form.SaveDocument(editor, path, TextFileFormat.Utf32Be);
            Check(!editor.Document.IsDirty && editor.Document.FilePath == path && editor.Document.FileFormat == TextFileFormat.Utf32Be, "Successful save did not establish the new identity");
            Check(TextDocument.Load(path).Text == "Café 🙂\nnext" && File.ReadAllBytes(path).AsSpan().StartsWith(TextFileFormat.Utf32Be.CreateEncoding().GetPreamble()), "Written encoding or content differs");
            Check(form.Text.StartsWith("converted.txt", StringComparison.Ordinal) && form.EncodingStatus.Contains("32", StringComparison.Ordinal), "Title/status did not refresh");
        }));
        test("Notepad: failed ASCII Save As preserves format path undo and destination", () => WithForm((form, directory) =>
        {
            var editor = form.Workspace.ActiveEditor!; editor.Session.InsertText("Café");
            string original = Path.Combine(directory, "original.txt"); form.SaveDocument(editor, original, TextFileFormat.Utf16Le);
            editor.Session.InsertText("漢"); string text = editor.Document.Text;
            string target = Path.Combine(directory, "ascii.txt"); File.WriteAllText(target, "keep");
            try { form.SaveDocument(editor, target, TextFileFormat.Ascii); throw new InvalidOperationException("Lossy conversion was accepted"); }
            catch (EncoderFallbackException) { }
            Check(editor.Document.FilePath == original && editor.Document.FileFormat == TextFileFormat.Utf16Le && editor.Document.Text == text, "Failed conversion changed the live document");
            Check(editor.Document.IsDirty && editor.Session.CanUndo && File.ReadAllText(target) == "keep", "Failed conversion changed history or destination");
        }));
        test("Notepad: Save As cannot overwrite another open tab", () => WithForm((form, directory) =>
        {
            string a = Path.Combine(directory, "a.txt"), b = Path.Combine(directory, "b.txt");
            File.WriteAllText(a, "alpha"); File.WriteAllText(b, "beta");
            var first = form.OpenDocument(a); form.OpenDocument(b); first.Session.InsertText("changed ");
            try { form.SaveDocument(first, b); throw new InvalidOperationException("Open-tab collision was accepted"); }
            catch (IOException ex) when (ex.Message.Contains("already open", StringComparison.Ordinal)) { }
            Check(File.ReadAllText(b) == "beta" && first.Document.FilePath == a && first.Document.IsDirty, "Collision modified a tab or file");
        }));
        test("Notepad: closing the last tab creates a fresh clean tab", () => WithForm((form, directory) =>
        {
            var original = form.Workspace.ActiveEditor!;
            Check(form.CloseDocument(original, true), "Last tab did not close");
            Check(original.IsDisposed && form.Workspace.Editors.Count == 1 && form.Workspace.ActiveEditor is { } replacement && replacement != original && !replacement.Document.IsDirty && !replacement.UseCommandMode, "Replacement blank tab is incorrect");
        }));
        test("Notepad: host cancellation retains a requested tab", () => WithForm((form, directory) =>
        {
            var editor = form.Workspace.ActiveEditor!; editor.Session.InsertText("unsaved");
            form.Workspace.DocumentClosing += (_, e) => e.Cancel = true;
            Check(!form.CloseDocument(editor, true) && !editor.IsDisposed && editor.Document.Text == "unsaved", "A cancelled close discarded text");
        }));
        test("Notepad: Go To and Time Date operate on only the active document", () => WithForm((form, directory) =>
        {
            var editor = form.NewDocument("first\nsecond\nthird");
            form.GoToLine(2); Check(editor.Session.Caret == new TextPosition(1, 0), "Go To used incorrect coordinates");
            form.InsertTimestamp(new DateTime(2026, 12, 11, 12, 34, 0));
            Check(editor.Document.GetLine(1).EndsWith("second", StringComparison.Ordinal) && editor.Document.GetLine(1).Length > 6, "Timestamp was not inserted at the caret");
            editor.Undo(); Check(editor.Document.Text == "first\nsecond\nthird", "Timestamp insertion is not undoable");
            try { form.GoToLine(0); throw new InvalidOperationException("Invalid line accepted"); } catch (ArgumentOutOfRangeException) { }
        }));
        test("Notepad: recent paths and per-file appearance survive restart", () => WithDirectory(directory =>
        {
            string profile = Path.Combine(directory, "profile"), path = Path.Combine(directory, "remember.cs");
            File.WriteAllText(path, "class Example {}", new UTF8Encoding(false));
            using (var first = new NotepadForm([], profile, false))
            {
                var editor = first.OpenDocument(path); editor.ThemeName = "Dark"; editor.SetEditorFont("Consolas", 14); editor.ShowLineNumbers = true;
            }
            using var second = new NotepadForm([], profile, false);
            Check(second.RecentFiles.Contains(path), "Recent path was not restored");
            var restored = second.OpenDocument(path);
            Check(restored.ThemeName == "Dark" && restored.ShowLineNumbers && Math.Abs(restored.Font.SizeInPoints - 14) < 0.1F, "Per-file appearance was not restored");
            Check(!restored.UseCommandMode && !restored.ShowStatusBar, "Restored appearance overrode Notepad hosting mode");
        }));
        test("Notepad: Delete while the menu owns focus does not edit a document", () => WithForm((form, directory) =>
        {
            var editor = form.Workspace.ActiveEditor!; editor.Session.InsertText("keep this text");
            editor.Session.MoveCaret(new TextPosition(0, 0));
            form.MainMenuStrip!.Focus(); Application.DoEvents();
            var message = Message.Create(form.MainMenuStrip.Handle, 0x100, (nint)Keys.Delete, (nint)1);
            form.MainMenuStrip.PreProcessMessage(ref message);
            Check(editor.Document.Text == "keep this text", "A menu-focused Delete reached document editing");
        }));
        test("Notepad: four native Escape presses return focus to the menu", () => WithForm((form, directory) =>
        {
            var editor = form.Workspace.ActiveEditor!;
            editor.Focus(); Application.DoEvents();
            for (int i = 0; i < 4; i++)
            {
                var message = Message.Create(editor.Handle, 0x100, (nint)Keys.Escape, (nint)1);
                Check(editor.PreProcessMessage(ref message), "Escape was not consumed by the editor");
            }
            Application.DoEvents();
            Check(!editor.Focused && form.MainMenuStrip!.ContainsFocus && !editor.IsDisposed && form.Workspace.Editors.Count == 1, "Four-Escape menu focus return failed");
            Check(editor.Session.Mode == EditorMode.Insert, "Escape left Notepad in command mode");
        }));
    }

    private static void WithForm(Action<NotepadForm, string> action) => WithDirectory(directory =>
    {
        using var form = new NotepadForm([], Path.Combine(directory, "profile"), false) { ShowInTaskbar = false };
        form.Show(); form.Activate(); form.Workspace.ActiveEditor?.Focus(); Application.DoEvents();
        action(form, directory);
        // Dispose deliberately avoids modal save prompts and retains any unfinished recovery draft.
    });

    private static void WithDirectory(Action<string> action)
    {
        string directory = Path.Combine(Path.GetTempPath(), "LikeEdit-Notepad-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { action(directory); }
        finally { Application.DoEvents(); Directory.Delete(directory, true); }
    }

    private static void Write(string path, string text, TextFileFormat format)
    {
        Encoding encoding = format.CreateEncoding();
        File.WriteAllBytes(path, (format.EmitByteOrderMark ? encoding.GetPreamble() : []).Concat(encoding.GetBytes(text)).ToArray());
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
