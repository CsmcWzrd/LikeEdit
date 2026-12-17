using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LikeEdit.Core;
using LikeEdit.Notepad;

namespace LikeEdit.WinForms.Tests;

public static class HistoryUiTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Notepad history: File menu exposes the searchable history shortcut", () => WithForm((form, _) =>
        {
            var item = form.MainMenuStrip!.Items.Find("History", true).Single() as ToolStripMenuItem;
            Check(item is not null && item.ShortcutKeys == (Keys.Control | Keys.Shift | Keys.H), "File History command or shortcut missing");
        }));
        test("Notepad history: filtering matches full paths and keeps most-recent order", () => WithForm((form, root) =>
        {
            string folder = Path.Combine(root, "Folder With Spaces"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder, "café.txt"), second = Path.Combine(root, "café.txt"), third = Path.Combine(folder, "code.cs");
            foreach (string path in new[] { first, second, third }) { File.WriteAllText(path, "text", new UTF8Encoding(false)); form.OpenDocument(path); }
            using var dialog = Show(form);
            Check(dialog.VisiblePaths.SequenceEqual(new[] { third, second, first }), "History is not most recent first");
            dialog.SetFilter("folder with spaces");
            Check(dialog.VisiblePaths.SequenceEqual(new[] { third, first }), "Path search lost ordering or matched the wrong folder");
            dialog.SetFilter("CAFÉ.TXT");
            Check(dialog.VisiblePaths.SequenceEqual(new[] { second, first }), "Filename search is not case insensitive");
            dialog.SetFilter("no-such-match");
            Check(dialog.VisibleFileCount == 0 && !dialog.OpenEnabled, "Empty filter left Open enabled");
        }));
        test("Notepad history: native double-click opens the selected full path in a tab", () => WithForm((form, root) =>
        {
            string leftFolder = Path.Combine(root, "left"), rightFolder = Path.Combine(root, "right");
            Directory.CreateDirectory(leftFolder); Directory.CreateDirectory(rightFolder);
            string first = Path.Combine(leftFolder, "same.txt"), second = Path.Combine(rightFolder, "same.txt");
            File.WriteAllText(first, "first"); File.WriteAllText(second, "second");
            var original = form.OpenDocument(first); form.OpenDocument(second); form.CloseDocument(original, true);
            using var dialog = Show(form);
            Check(dialog.SelectPath(first), "Target path missing");
            Rectangle bounds = dialog.FileList.GetItemRect(dialog.FileList.SelectedIndices[0]);
            nint location = (nint)(((bounds.Top + bounds.Height / 2) << 16) | ((bounds.Left + 20) & 0xffff));
            nint handle = dialog.FileList.Handle;
            _ = SendMessage(handle, 0x0201, (nint)1, location);
            _ = SendMessage(handle, 0x0202, 0, location);
            _ = SendMessage(handle, 0x0203, (nint)1, location);
            Application.DoEvents();
            Check(dialog.DialogResult == DialogResult.OK && !dialog.Visible, "Double-click did not finish the dialog");
            Check(form.Workspace.ActiveEditor?.Document.FilePath == first && form.Workspace.ActiveEditor.Document.Text == "first", "Double-click used a filename instead of the selected full path");
            Check(form.Workspace.Editors.Count == 2, "Opening history did not create the expected independent tab");
        }));
        test("Notepad history: Enter from search opens the filtered selection", () => WithForm((form, root) =>
        {
            string path = Path.Combine(root, "chosen.txt"); File.WriteAllText(path, "chosen");
            var original = form.OpenDocument(path); form.CloseDocument(original, true);
            using var dialog = Show(form); dialog.SetFilter("chosen"); dialog.SearchBox.Focus(); Application.DoEvents();
            var key = Message.Create(dialog.SearchBox.Handle, 0x0100, (nint)Keys.Enter, (nint)1);
            Check(dialog.SearchBox.PreProcessMessage(ref key), "Enter was not consumed");
            Check(dialog.DialogResult == DialogResult.OK && form.Workspace.ActiveEditor?.Document.FilePath == path, "Enter did not open selected history file");
        }));
        test("Notepad history: existing dirty tabs retain text caret undo and source bytes", () => WithForm((form, root) =>
        {
            string first = Path.Combine(root, "first.txt"), second = Path.Combine(root, "second.txt");
            File.WriteAllText(first, "saved"); File.WriteAllText(second, "other");
            var editor = form.OpenDocument(first); editor.Session.InsertText("unsaved ");
            string text = editor.Document.Text; var caret = editor.Session.Caret;
            form.OpenDocument(second); int count = form.Workspace.Editors.Count;
            using var dialog = Show(form); Check(dialog.SelectPath(first) && dialog.TryOpenSelectedFile(), "History activation failed");
            Check(ReferenceEquals(editor, form.Workspace.ActiveEditor) && form.Workspace.Editors.Count == count, "History reloaded or duplicated an existing tab");
            Check(editor.Document.Text == text && editor.Document.IsDirty && editor.Session.Caret == caret && editor.Session.CanUndo, "Unsaved editor state changed");
            Check(File.ReadAllText(first) == "saved", "Opening history changed source bytes");
            Check(form.HistoryFiles[0] == first, "Activation did not update recency");
        }));
        test("Notepad history: missing files retain the dialog and allow a retry", () => WithForm((form, root) =>
        {
            string path = Path.Combine(root, "missing.txt"); File.WriteAllText(path, "before");
            var editor = form.OpenDocument(path); form.CloseDocument(editor, true); File.Delete(path);
            using var dialog = Show(form); Check(dialog.SelectPath(path), "Missing file was silently removed from history");
            Check(!dialog.TryOpenSelectedFile() && dialog.Visible && dialog.DialogResult == DialogResult.None, "Missing input closed the dialog");
            Check(dialog.ErrorText.Contains("Could not open", StringComparison.Ordinal) && dialog.OpenEnabled, "Inline open error was not retained");
            Check(!File.Exists(path), "History invented a missing source file");
            File.WriteAllText(path, "restored");
            Check(dialog.TryOpenSelectedFile() && form.Workspace.ActiveEditor?.Document.Text == "restored", "Retry after restoring the file failed");
        }));
        test("Notepad history: empty history is disabled and Escape cancels", () => WithForm((form, _) =>
        {
            using var dialog = Show(form);
            Check(dialog.VisibleFileCount == 0 && !dialog.OpenEnabled && !dialog.TryOpenSelectedFile(), "Empty history offered an open action");
            var key = Message.Create(dialog.Handle, 0x0100, (nint)Keys.Escape, (nint)1);
            Check(dialog.PreProcessMessage(ref key) && dialog.DialogResult == DialogResult.Cancel, "Escape failed to cancel history");
            Check(form.Workspace.Editors.Count == 1 && form.Workspace.ActiveEditor?.Document.FilePath is null, "Cancel changed the workspace");
        }));
        test("Notepad history: canceling a populated dialog does not open its selection", () => WithForm((form, root) =>
        {
            string path = Path.Combine(root, "file.txt"); File.WriteAllText(path, "source");
            var editor = form.OpenDocument(path); form.CloseDocument(editor, true);
            using var dialog = Show(form); Check(dialog.SelectPath(path), "History missing selected path");
            var key = Message.Create(dialog.Handle, 0x0100, (nint)Keys.Escape, (nint)1);
            _ = dialog.PreProcessMessage(ref key);
            Check(dialog.DialogResult == DialogResult.Cancel && form.Workspace.ActiveEditor?.Document.FilePath is null, "Cancel opened a selected file");
        }));
        test("Notepad history: 8192 entries load while Recent submenu stays at twenty", () => Folder(root =>
        {
            string profile = Path.Combine(root, "profile"); Directory.CreateDirectory(profile);
            string[] files = Enumerable.Range(0, 8193).Select(i => Path.Combine(root, $"file-{i}.txt")).ToArray();
            File.WriteAllText(Path.Combine(profile, "recent-files.json"), JsonSerializer.Serialize(new { Version = 1, Files = files }));
            using var form = new NotepadForm([], profile, false) { ShowInTaskbar = false }; form.Show(); Application.DoEvents();
            Check(form.HistoryFiles.Count == 8192 && form.HistoryFiles[8191] == files[8191], "History was not bounded at 8192");
            var fileMenu = (ToolStripMenuItem)form.MainMenuStrip!.Items.Find("FileMenu", false).Single();
            var recent = fileMenu.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Recent &files");
            recent.ShowDropDown(); Application.DoEvents();
            Check(recent.DropDownItems.OfType<ToolStripMenuItem>().Count(item => !string.IsNullOrEmpty(item.ToolTipText)) == 20, "Recent menu exposed more than twenty files");
            recent.HideDropDown();
            using var dialog = Show(form); Check(dialog.VisibleFileCount == 8192 && dialog.FileList.VirtualMode, "History dialog truncated the extended history or materialized all native rows");
        }));
        test("Notepad history: explicit BOMless UTF-16 and UTF-32 reopen after restart", () => Folder(root =>
        {
            string profile = Path.Combine(root, "profile"), text = "café नमस्ते 😀\n";
            TextFileFormat[] formats = [TextFileFormat.Utf16LeNoBom, TextFileFormat.Utf16BeNoBom, TextFileFormat.Utf32LeNoBom, TextFileFormat.Utf32BeNoBom];
            string[] paths = formats.Select((_, i) => Path.Combine(root, $"wide-{i}.txt")).ToArray();
            using (var first = new NotepadForm([], profile, false))
                for (int i = 0; i < formats.Length; i++) { File.WriteAllBytes(paths[i], formats[i].CreateEncoding().GetBytes(text)); first.OpenDocument(paths[i], formats[i]); }
            using var second = new NotepadForm([], profile, false) { ShowInTaskbar = false }; second.Show(); Application.DoEvents();
            for (int i = 0; i < formats.Length; i++)
            {
                byte[] before = File.ReadAllBytes(paths[i]);
                using var dialog = Show(second); Check(dialog.SelectPath(paths[i]) && dialog.TryOpenSelectedFile(), "Remembered wide encoding did not reopen");
                Check(second.Workspace.ActiveEditor?.Document.Text == text && second.Workspace.ActiveEditor.Document.FileFormat == formats[i], "History used the wrong decoder");
                Check(before.SequenceEqual(File.ReadAllBytes(paths[i])), "History rewrote a source file");
            }
        }));
        test("Notepad history: activation does not persist an unsaved encoding change", () => Folder(root =>
        {
            string profile = Path.Combine(root, "profile"), path = Path.Combine(root, "utf8.txt");
            File.WriteAllText(path, "saved café\n", new UTF8Encoding(false));
            using (var first = new NotepadForm([], profile, false) { ShowInTaskbar = false })
            {
                first.Show(); var editor = first.OpenDocument(path); editor.Document.FileFormat = TextFileFormat.Utf16LeNoBom;
                using var dialog = Show(first); Check(dialog.SelectPath(path) && dialog.TryOpenSelectedFile(), "Dirty tab activation failed");
            }
            using var second = new NotepadForm([], profile, false) { ShowInTaskbar = false }; second.Show(); Application.DoEvents();
            using var reopened = Show(second); Check(reopened.SelectPath(path) && reopened.TryOpenSelectedFile(), "History saved the unsaved format instead of disk format");
            Check(second.Workspace.ActiveEditor?.Document.Text == "saved café\n" && second.Workspace.ActiveEditor.Document.FileFormat == TextFileFormat.Utf8, "On-disk UTF-8 format was lost");
        }));
        test("Notepad history: external same-size replacement invalidates remembered encoding", () => Folder(root =>
        {
            string profile = Path.Combine(root, "profile"), path = Path.Combine(root, "changed.txt");
            File.WriteAllBytes(path, TextFileFormat.Utf16LeNoBom.CreateEncoding().GetBytes("A"));
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            using (var first = new NotepadForm([], profile, false)) first.OpenDocument(path, TextFileFormat.Utf16LeNoBom);
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes("AB")); File.SetLastWriteTimeUtc(path, stamp);
            using var second = new NotepadForm([], profile, false) { ShowInTaskbar = false }; second.Show(); Application.DoEvents();
            using var dialog = Show(second); Check(dialog.SelectPath(path) && dialog.TryOpenSelectedFile(), "Changed source could not reopen automatically");
            Check(second.Workspace.ActiveEditor?.Document.Text == "AB" && second.Workspace.ActiveEditor.Document.FileFormat == TextFileFormat.Utf8, "Stale remembered decoder silently reinterpreted replaced bytes");
        }));
        test("Notepad history: Clear persists immediately without closing tabs or changing files", () => Folder(root =>
        {
            string profile = Path.Combine(root, "profile"), path = Path.Combine(root, "open.txt"); File.WriteAllText(path, "saved");
            using (var form = new NotepadForm([], profile, false) { ShowInTaskbar = false })
            {
                form.Show(); var editor = form.OpenDocument(path); editor.Session.InsertText("unsaved ");
                string text = editor.Document.Text;
                using var dialog = Show(form);
                Check(dialog.TryClearHistory() && dialog.Visible && dialog.DialogResult == DialogResult.None, "Clear closed the dialog or failed");
                Check(dialog.VisibleFileCount == 0 && !dialog.OpenEnabled && form.HistoryFiles.Count == 0, "Clear left visible or host history entries");
                Check(form.Workspace.Editors.Contains(editor) && editor.Document.IsDirty && editor.Document.Text == text && File.ReadAllText(path) == "saved", "Clear modified an open buffer or source file");
                using var persisted = JsonDocument.Parse(File.ReadAllText(Path.Combine(profile, "recent-files.json")));
                Check(persisted.RootElement.GetProperty("Files").GetArrayLength() == 0, "Clear did not persist immediately");
            }
            using var reopened = new NotepadForm([], profile, false);
            Check(reopened.HistoryFiles.Count == 0 && File.Exists(path), "Cleared history reappeared or source was deleted");
        }));
        test("Notepad history: failed Clear keeps entries visible and reports the storage error", () => WithForm((form, root) =>
        {
            string path = Path.Combine(root, "keep.txt"); File.WriteAllText(path, "keep"); form.OpenDocument(path);
            string historyPath = Path.Combine(form.ApplicationDataDirectory, "recent-files.json");
            if (File.Exists(historyPath)) File.Delete(historyPath);
            Directory.CreateDirectory(historyPath);
            using var dialog = Show(form);
            Check(!dialog.TryClearHistory() && dialog.Visible, "Failed persistence falsely reported Clear success");
            Check(dialog.VisibleFileCount == 1 && form.HistoryFiles.Contains(path) && dialog.ErrorText.Contains("Could not clear saved history", StringComparison.Ordinal), "Failed Clear hid entries or its error");
            Check(form.Workspace.ActiveEditor?.Document.FilePath == path && File.ReadAllText(path) == "keep", "Failed Clear changed the workspace or file");
        }));
    }

    private static HistoryDialog Show(NotepadForm form)
    {
        var dialog = form.CreateHistoryDialog(); dialog.Show(form); dialog.Activate(); Application.DoEvents(); return dialog;
    }

    private static void WithForm(Action<NotepadForm, string> body) => Folder(root =>
    {
        using var form = new NotepadForm([], Path.Combine(root, "profile"), false) { ShowInTaskbar = false };
        form.Show(); form.Activate(); Application.DoEvents(); body(form, root);
    });

    private static void Folder(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "LikeEdit-history-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { body(root); } finally { Application.DoEvents(); Directory.Delete(root, true); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
