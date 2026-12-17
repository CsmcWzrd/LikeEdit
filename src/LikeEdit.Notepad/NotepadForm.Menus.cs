using System.Globalization;
using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

namespace LikeEdit.Notepad;

public sealed partial class NotepadForm
{
    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File") { Name = "FileMenu" };
        Item(file, "&New tab", Keys.Control | Keys.N, () => NewDocument(), "NewTab");
        Item(file, "&Open…", Keys.Control | Keys.O, () => OpenDialog(), "Open");
        Item(file, "Open with &encoding…", Keys.None, () => OpenDialog(true), "OpenEncoding");
        file.DropDownItems.Add(_recent);
        Item(file, "&History…", Keys.Control | Keys.Shift | Keys.H, ShowHistoryDialog, "History");
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "&Save", Keys.Control | Keys.S, () => WithEditor(e => SaveFromUi(e)), "Save");
        Item(file, "Save &As…", Keys.Control | Keys.Shift | Keys.S, () => WithEditor(e => SaveFromUi(e, true)), "SaveAs");
        Item(file, "Save a&ll", Keys.None, SaveAll, "SaveAll");
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "&Close tab", Keys.Control | Keys.W, () => _workspace.CloseActiveDocument(), "CloseTab");
        Item(file, "Close all tabs", Keys.None, CloseAll, "CloseAll");
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "Page Set&up…", Keys.None, PageSetup, "PageSetup");
        Item(file, "Print Pre&view…", Keys.None, PrintPreview, "PrintPreview");
        Item(file, "&Print…", Keys.Control | Keys.P, PrintActive, "Print");
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "E&xit", Keys.Control | Keys.Q, Close, "Exit");
        _recent.DropDownOpening += (_, _) => PopulateRecentMenu();

        var edit = new ToolStripMenuItem("&Edit") { Name = "EditMenu" };
        var undo = Item(edit, "&Undo", Keys.Control | Keys.Z, () => WithEditor(e => e.Undo()), "Undo");
        var redo = Item(edit, "&Redo", Keys.Control | Keys.Y, () => WithEditor(e => e.Redo()), "Redo");
        edit.DropDownItems.Add(new ToolStripSeparator());
        var cut = Item(edit, "Cu&t", Keys.Control | Keys.X, () => WithEditor(e => e.Cut()), "Cut");
        var copy = Item(edit, "&Copy", Keys.Control | Keys.C, () => WithEditor(e => e.Copy()), "Copy");
        var paste = Item(edit, "&Paste", Keys.Control | Keys.V, () => WithEditor(e => e.Paste()), "Paste");
        var delete = Item(edit, "&Delete", Keys.None, () => WithEditor(e => e.Session.HandleKey(EditorKey.Delete)), "Delete");
        delete.ShortcutKeyDisplayString = "Del";
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "&Find…", Keys.Control | Keys.F, () => WithEditor(e => e.ShowFind()), "Find");
        Item(edit, "Find &next", Keys.F3, () => WithEditor(e => e.FindNext()), "FindNext");
        Item(edit, "Find pre&vious", Keys.Shift | Keys.F3, () => WithEditor(e => e.FindNext(true)), "FindPrevious");
        var replace = Item(edit, "Rep&lace…", Keys.Control | Keys.H, () => WithEditor(e => e.ShowFind(true)), "Replace");
        Item(edit, "&Go To…", Keys.Control | Keys.G, ShowGoTo, "GoTo");
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "Select &all", Keys.Control | Keys.A, () => WithEditor(e => e.SelectAll()), "SelectAll");
        var time = Item(edit, "Time/&Date", Keys.F5, () => InsertTimestamp(DateTime.Now), "TimeDate");
        edit.DropDownOpening += (_, _) =>
        {
            var e = _workspace.ActiveEditor;
            undo.Enabled = e is not null && !e.ReadOnly && e.Session.CanUndo;
            redo.Enabled = e is not null && !e.ReadOnly && e.Session.CanRedo;
            copy.Enabled = e?.Session.HasSelection == true;
            cut.Enabled = e is not null && !e.ReadOnly && e.Session.HasSelection;
            paste.Enabled = delete.Enabled = replace.Enabled = time.Enabled = e is not null && !e.ReadOnly;
        };

        var format = new ToolStripMenuItem("F&ormat") { Name = "FormatMenu" };
        Item(format, "&Font…", Keys.None, ChooseFont, "Font");
        var encoding = new ToolStripMenuItem("Text &encoding") { Name = "EncodingMenu" };
        foreach (TextFileFormat choice in TextFileFormat.All)
        {
            var entry = Item(encoding, choice.DisplayName, Keys.None, () => ConvertEncoding(choice));
            entry.Tag = choice;
        }
        encoding.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem entry in encoding.DropDownItems)
            {
                entry.Checked = entry.Tag is TextFileFormat choice && choice == _workspace.ActiveEditor?.Document.FileFormat;
                entry.Enabled = _workspace.ActiveEditor is { ReadOnly: false };
            }
        };
        format.DropDownItems.Add(encoding);
        var endings = new ToolStripMenuItem("&Line endings");
        foreach ((string label, string newline) in new[] { ("Windows (CRLF)", "\r\n"), ("Unix (LF)", "\n"), ("Classic Mac (CR)", "\r") })
        {
            var entry = Item(endings, label, Keys.None, () => WithEditor(e => { if (!e.ReadOnly) e.Document.NewLine = newline; }));
            entry.Tag = newline;
        }
        endings.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem entry in endings.DropDownItems)
            {
                entry.Checked = (string?)entry.Tag == _workspace.ActiveEditor?.Document.NewLine;
                entry.Enabled = _workspace.ActiveEditor is { ReadOnly: false };
            }
        };
        format.DropDownItems.Add(endings);
        Item(format, "Editor &settings…", Keys.None, () => WithEditor(e => e.ShowEditorSettings()), "EditorSettings");
        Item(format, "Use this appearance for new tabs", Keys.None, SaveActiveDefaults, "SaveDefaults");

        var view = new ToolStripMenuItem("&View") { Name = "ViewMenu" };
        var status = new ToolStripMenuItem("&Status bar") { Checked = true, CheckOnClick = true };
        status.CheckedChanged += (_, _) => _status.Visible = status.Checked;
        view.DropDownItems.Add(status);
        var numbers = new ToolStripMenuItem("&Line numbers") { CheckOnClick = true };
        numbers.Click += (_, _) => WithEditor(e => e.ShowLineNumbers = numbers.Checked);
        view.DropDownItems.Add(numbers);
        var toolbar = new ToolStripMenuItem("Floating &toolbar") { CheckOnClick = true, Checked = true };
        toolbar.Click += (_, _) => WithEditor(e => e.ShowFloatingToolbar = toolbar.Checked);
        view.DropDownItems.Add(toolbar);
        var readOnly = new ToolStripMenuItem("&Read only") { CheckOnClick = true };
        readOnly.Click += (_, _) => WithEditor(e => e.ReadOnly = readOnly.Checked);
        view.DropDownItems.Add(readOnly);
        view.DropDownOpening += (_, _) =>
        {
            numbers.Checked = _workspace.ActiveEditor?.ShowLineNumbers == true;
            toolbar.Checked = _workspace.ActiveEditor?.ShowFloatingToolbar == true;
            readOnly.Checked = _workspace.ActiveEditor?.ReadOnly == true;
        };
        var zoom = new ToolStripMenuItem("&Zoom");
        Item(zoom, "Zoom &in", Keys.Control | Keys.Oemplus, () => WithEditor(e => e.ZoomFont(1)));
        Item(zoom, "Zoom &out", Keys.Control | Keys.OemMinus, () => WithEditor(e => e.ZoomFont(-1)));
        Item(zoom, "Restore &default zoom", Keys.Control | Keys.D0, () => WithEditor(e => e.SetEditorFont(e.Font.FontFamily.Name, 11)));
        view.DropDownItems.Add(zoom);
        var theme = new ToolStripMenuItem("&Theme");
        foreach (string name in new[] { "Light", "Dark", "System", "HighContrast" })
            Item(theme, name == "HighContrast" ? "High contrast" : name, Keys.None, () => WithEditor(e => e.ThemeName = name));
        view.DropDownItems.Add(theme);
        var language = new ToolStripMenuItem("Syntax &language") { Name = "LanguageMenu" };
        var automatic = Item(language, "Detect from filename", Keys.None, () => WithEditor(e => e.AutoDetectLanguage = true));
        language.DropDownItems.Add(new ToolStripSeparator());
        foreach (SyntaxLanguage choice in Enum.GetValues<SyntaxLanguage>())
        {
            var entry = Item(language, SyntaxLanguages.DisplayName(choice), Keys.None, () => WithEditor(e => e.Language = choice));
            entry.Tag = choice;
        }
        language.DropDownOpening += (_, _) =>
        {
            automatic.Checked = _workspace.ActiveEditor?.AutoDetectLanguage == true;
            foreach (var item in language.DropDownItems.OfType<ToolStripMenuItem>())
                if (item.Tag is SyntaxLanguage choice) item.Checked = choice == _workspace.ActiveEditor?.Language;
        };
        view.DropDownItems.Add(language);
        view.DropDownItems.Add(new ToolStripSeparator());
        Item(view, "&Next tab", Keys.Control | Keys.Tab, () => _workspace.NextTab());
        Item(view, "&Previous tab", Keys.Control | Keys.Shift | Keys.Tab, () => _workspace.NextTab(true));
        Item(view, "Open-file &picker", Keys.Control | Keys.Shift | Keys.T, _workspace.ShowBufferPicker);
        var recovery = new ToolStripMenuItem("Automatic draft recovery") { CheckOnClick = true, Checked = _preferences.RecoveryEnabled };
        recovery.Click += (_, _) => SetRecoveryEnabled(recovery.Checked);
        view.DropDownItems.Add(recovery);
        Item(view, "Recover unfinished drafts", Keys.None, () => { if (!_preferences.RecoveryEnabled) SetRecoveryEnabled(true); RestoreRecoveryDrafts(); });

        var help = new ToolStripMenuItem("&Help") { Name = "HelpMenu" };
        Item(help, "View &help", Keys.F1, ShowHelp, "Help");
        Item(help, "&About LikeEdit Notepad", Keys.None, ShowAbout, "About");
        _menu.Items.AddRange([file, edit, format, view, help]);
        AddComparisonMenu();
        PopulateRecentMenu();
    }

    private static ToolStripMenuItem Item(ToolStripMenuItem parent, string text, Keys shortcut, Action action, string? name = null)
    {
        var item = new ToolStripMenuItem(text) { ShortcutKeys = shortcut, Name = name ?? "", AccessibleName = text.Replace("&", "", StringComparison.Ordinal) };
        item.Click += (_, _) => action();
        parent.DropDownItems.Add(item);
        return item;
    }

    private void WithEditor(Action<LikeEditControl> action) { if (_workspace.ActiveEditor is { } editor) action(editor); }

    private void ChooseFont()
    {
        if (_workspace.ActiveEditor is not { } editor) return;
        using var dialog = new FontDialog { Font = editor.Font, FixedPitchOnly = true, ShowEffects = false, FontMustExist = true, MinSize = 6, MaxSize = 40 };
        if (dialog.ShowDialog(this) == DialogResult.OK) editor.SetEditorFont(dialog.Font.FontFamily.Name, dialog.Font.SizeInPoints);
    }

    private void ConvertEncoding(TextFileFormat format)
    {
        if (_workspace.ActiveEditor is not { ReadOnly: false } editor) return;
        try
        {
            // Validate before marking the document's format changed. Save validates again.
            _ = format.CreateEncoding().GetByteCount(editor.Document.Text);
            editor.Document.FileFormat = format;
            SetNotice("Encoding selected. Save to write " + format.DisplayName + ".");
        }
        catch (Exception ex) when (FileError(ex)) { ShowError("Encoding", ex); }
    }

    public void GoToLine(int oneBasedLine)
    {
        if (_workspace.ActiveEditor is not { } editor) return;
        if (oneBasedLine < 1 || oneBasedLine > editor.Document.LineCount) throw new ArgumentOutOfRangeException(nameof(oneBasedLine));
        editor.Session.MoveCaret(new TextPosition(oneBasedLine - 1, 0));
        editor.EnsureCaretVisible();
        editor.Focus();
    }

    private void ShowGoTo()
    {
        if (_workspace.ActiveEditor is not { } editor) return;
        int? line = GoToDialog.Choose(this, editor.Session.Caret.Line + 1, editor.Document.LineCount);
        if (line.HasValue) GoToLine(line.Value);
    }

    public void InsertTimestamp(DateTime time)
    {
        if (_workspace.ActiveEditor is not { ReadOnly: false } editor) return;
        editor.Session.InsertText(time.ToString("t", CultureInfo.CurrentCulture) + " " + time.ToString("d", CultureInfo.CurrentCulture));
        editor.Focus();
    }

    private void ShowHelp() => MessageBox.Show(this,
        "LIKEEDIT NOTEPAD\n\n" +
        "Compare > Two files / Two directories opens a read-only diff.\nCommand line: LikeEdit.Notepad.exe -d left right\n\n" +
        "Type normally in any tab. Ctrl+N or Ctrl+T creates a tab.\nCtrl+O opens files; Ctrl+S saves; Ctrl+Shift+S saves under a new name or encoding.\nCtrl+W closes a tab. Ctrl+Tab and Ctrl+Shift+Tab switch tabs.\n\n" +
        "Ctrl+F finds; Ctrl+H replaces; F3 / Shift+F3 repeat a search.\nCtrl+G goes to a line; F5 inserts the current time and date.\nCtrl+mouse wheel changes the editor font size.\nAlt+F10 enters the floating toolbar. Four consecutive Esc presses return focus to the menu.\n\n" +
        "ASCII, UTF-8, UTF-16 LE/BE and UTF-32 LE/BE are supported. BOM-marked Unicode is detected automatically. Use Open with encoding for known BOM-less UTF-16/32.\nAll text-file extensions are allowed; binary and invalidly encoded data are rejected.\n\n" +
        "Highlighting is lexical, with 20 language selections. Unknown extensions open as plain text.\nThe editor uses horizontal scrolling; soft word wrap is not implemented.\nDraft recovery is local plaintext and limited to 16 MiB per draft. Files up to 128 MiB may be opened.",
        "LikeEdit Notepad help", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private void ShowAbout() => MessageBox.Show(this,
        "LikeEdit Notepad 1.1.0-rc.1\n\nTabbed text and source editor built with the LikeEdit C# library.\n\nASCII and Unicode file encodings · per-tab syntax and appearance · local draft recovery\n\nNative Windows qualification status is described in the package's validation report.",
        "About LikeEdit Notepad", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
