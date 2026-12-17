using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

namespace LikeEdit.Demo.WinForms;

public sealed partial class EditorForm : Form
{
    private readonly LikeEditTabControl _workspace = new() { Dock = DockStyle.Fill };
    private readonly Button _hostButton = new() { Text = "Host application", AutoSize = true, TabIndex = 0, FlatStyle = FlatStyle.Flat };
    private readonly Label _hostStatus = new() { AutoSize = true, Margin = new Padding(14, 9, 3, 3), Text = "Editor focused • four consecutive Esc presses return here" };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _counts = new();
    private bool _forceCloseRequested;
    private int _untitled = 1;

    public EditorForm(string[] paths)
    {
        Text = "LikeEdit C# — Console-style Editor";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1240, 790);
        MinimumSize = new Size(760, 460);
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.FromArgb(25, 29, 38);
        AllowDrop = true;
        InitializePersistence();
        var menu = BuildMenu();
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12, 8, 12, 8), BackColor = Color.FromArgb(228, 235, 246) };
        header.Controls.Add(_hostButton);
        header.Controls.Add(_hostStatus);
        _hostButton.BackColor = Color.White;
        _hostButton.Click += (_, _) =>
        {
            _hostStatus.Text = "Host owns focus. Click the editor or press Return to editor.";
        };
        var returnButton = new Button { Text = "Return to editor", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.White };
        returnButton.Click += (_, _) => _workspace.ActiveEditor?.Focus();
        header.Controls.Add(returnButton);
        var status = new StatusStrip();
        status.Items.Add(_status);
        status.Items.Add(_recoveryStatus);
        status.Items.Add(_counts);
        Controls.Add(_workspace);
        Controls.Add(header);
        Controls.Add(status);
        Controls.Add(menu);
        MainMenuStrip = menu;
        _workspace.ExitFocusTarget = _hostButton;
        _workspace.HostCommandRequested += HostCommand;
        _workspace.DocumentClosing += DocumentClosing;
        _workspace.ExitRequested += (_, e) =>
        {
            _hostButton.Focus();
            e.Handled = true;
            _hostStatus.Text = $"Focus returned from {e.Editor.Document.DisplayName}; tab remains open.";
        };
        _workspace.WorkspaceChanged += (_, _) => UpdateStatus();
        _workspace.ActiveEditorChanged += (_, _) => UpdateStatus();
        FormClosing += ConfirmFormClosing;
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) foreach (string file in files) OpenFile(file); };
        if (paths.Length == 0) NewDocument(); else foreach (string path in paths) OpenFile(path);
        if (_workspace.Editors.Count == 0) NewDocument();
        Shown += (_, _) => { RestoreRecoveryDrafts(); _workspace.ActiveEditor?.Focus(); };
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        Add(file, "&New", Keys.Control | Keys.N, NewDocument);
        Add(file, "&Open…", Keys.Control | Keys.O, OpenDialog);
        Add(file, "&Save", Keys.Control | Keys.S, () => SaveActive());
        Add(file, "Save &as…", Keys.Control | Keys.Shift | Keys.S, () => SaveActive(true));
        file.DropDownItems.Add(new ToolStripSeparator());
        Add(file, "Close &tab", Keys.Control | Keys.W, () => _workspace.CloseActiveDocument());
        Add(file, "E&xit", Keys.Control | Keys.Q, Close);
        var edit = new ToolStripMenuItem("&Edit");
        Add(edit, "&Undo", Keys.Control | Keys.Z, () => _workspace.ActiveEditor?.Undo());
        Add(edit, "&Redo", Keys.Control | Keys.Y, () => _workspace.ActiveEditor?.Redo());
        edit.DropDownItems.Add(new ToolStripSeparator());
        Add(edit, "Cu&t", Keys.Control | Keys.X, () => _workspace.ActiveEditor?.Cut());
        Add(edit, "&Copy", Keys.Control | Keys.C, () => _workspace.ActiveEditor?.Copy());
        Add(edit, "&Paste", Keys.Control | Keys.V, () => _workspace.ActiveEditor?.Paste());
        Add(edit, "Select &all", Keys.Control | Keys.A, () => _workspace.ActiveEditor?.SelectAll());
        edit.DropDownItems.Add(new ToolStripSeparator());
        Add(edit, "&Find…", Keys.Control | Keys.F, () => _workspace.ActiveEditor?.ShowFind());
        Add(edit, "Rep&lace…", Keys.Control | Keys.H, () => _workspace.ActiveEditor?.ShowFind(true));
        var view = new ToolStripMenuItem("&View");
        Add(view, "Open-file &picker", Keys.Control | Keys.T, _workspace.ShowBufferPicker);
        Add(view, "&Next tab", Keys.Control | Keys.Tab, () => _workspace.NextTab());
        Add(view, "&Previous tab", Keys.Control | Keys.Shift | Keys.Tab, () => _workspace.NextTab(true));
        var numbers = new ToolStripMenuItem("Line &numbers") { CheckOnClick = true, Checked = true };
        numbers.CheckedChanged += (_, _) => { if (_workspace.ActiveEditor is { } editor) editor.ShowLineNumbers = numbers.Checked; };
        view.DropDownItems.Add(numbers);
        view.DropDownItems.Add(new ToolStripSeparator());
        Add(view, "&Dark theme", Keys.None, () => { if (_workspace.ActiveEditor is { } editor) editor.ThemeName = "Dark"; });
        Add(view, "&Light theme", Keys.None, () => { if (_workspace.ActiveEditor is { } editor) editor.ThemeName = "Light"; });
        Add(view, "Editor &settings…", Keys.None, () => _workspace.ActiveEditor?.ShowEditorSettings());
        Add(view, "Show floating toolbar", Keys.None, () => { if (_workspace.ActiveEditor is { } editor) { editor.ShowFloatingToolbar = true; editor.FocusFloatingToolbar(); } });
        Add(view, "Use active appearance for new documents", Keys.None, SaveActiveDefaults);
        var recovery = new ToolStripMenuItem("Automatic draft recovery") { Checked = _preferences.RecoveryEnabled, CheckOnClick = true };
        recovery.CheckedChanged += (_, _) => SetRecoveryEnabled(recovery.Checked);
        view.DropDownItems.Add(recovery);
        Add(view, "Recover unfinished drafts", Keys.None, RestoreRecoveryDrafts);
        var mode = new ToolStripMenuItem("&Mode");
        Add(mode, "&Insert", Keys.None, () => { _workspace.ActiveEditor?.Session.EnterInsertMode(); _workspace.ActiveEditor?.Focus(); });
        Add(mode, "&Command", Keys.None, () => { _workspace.ActiveEditor?.Session.HandleKey(EditorKey.Escape); _workspace.ActiveEditor?.Session.ResetEscapeSequence(); _workspace.ActiveEditor?.Focus(); });
        var language = new ToolStripMenuItem("&Language");
        foreach (SyntaxLanguage value in Enum.GetValues<SyntaxLanguage>())
        {
            SyntaxLanguage choice = value;
            var item = new ToolStripMenuItem(SyntaxLanguages.DisplayName(choice));
            item.Click += (_, _) => { if (_workspace.ActiveEditor is { } editor) editor.Language = choice; };
            language.DropDownItems.Add(item);
        }
        var help = new ToolStripMenuItem("&Help");
        Add(help, "&Keyboard reference", Keys.F1, ShowHelp);
        Add(help, "Open sample tabs", Keys.None, OpenExamples);
        menu.Items.AddRange(new ToolStripItem[] { file, edit, view, mode, language, help });
        return menu;
    }

    private static void Add(ToolStripMenuItem parent, string text, Keys shortcut, Action action)
    {
        var item = new ToolStripMenuItem(text) { ShortcutKeys = shortcut };
        item.Click += (_, _) => action();
        parent.DropDownItems.Add(item);
    }

    private void NewDocument() => _workspace.NewDocument(title: $"Untitled {_untitled++}");

    private void OpenDialog()
    {
        using var dialog = new OpenFileDialog { Title = "Open in LikeEdit", Multiselect = true, Filter = "Text / source files|*.cs;*.c;*.h;*.cpp;*.py;*.js;*.ts;*.json;*.xml;*.html;*.css;*.sql;*.md;*.txt|All files|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK) foreach (string path in dialog.FileNames) OpenFile(path);
    }

    private void OpenFile(string path)
    {
        try { _workspace.OpenFile(path); }
        catch (Exception ex) when (IsFileError(ex)) { ShowFileError("Open", ex); }
    }

    private bool SaveActive(bool saveAs = false) => _workspace.ActiveEditor is { } editor && SaveEditor(editor, saveAs);

    private bool SaveEditor(LikeEditControl editor, bool saveAs = false, string? suppliedPath = null)
    {
        string? path = suppliedPath;
        if (path is null && (saveAs || editor.Document.FilePath is null))
        {
            using var dialog = new SaveFileDialog { Title = "Save LikeEdit document", FileName = editor.Document.FilePath ?? "Untitled.txt", Filter = "All files|*.*", AddExtension = false, OverwritePrompt = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            path = dialog.FileName;
        }
        try
        {
            string destination = Path.GetFullPath(path ?? editor.Document.FilePath ?? throw new InvalidOperationException("Choose a filename."));
            if (_workspace.Editors.Any(other => other != editor && string.Equals(other.Document.FilePath, destination, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "That file is already open in another tab. Switch to that tab or choose a different filename.", "Save as", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
        }
        catch (Exception ex) when (IsFileError(ex)) { ShowFileError("Save", ex); return false; }
        // A typed :w filename still receives an overwrite confirmation for unrelated existing files.
        if (suppliedPath is not null && File.Exists(suppliedPath) && !string.Equals(Path.GetFullPath(suppliedPath), editor.Document.FilePath, StringComparison.OrdinalIgnoreCase))
            if (MessageBox.Show(this, $"Replace {Path.GetFullPath(suppliedPath)}?", "Save as", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
        try { editor.SaveFile(path); RememberAppearance(editor); QueueRecovery(editor); return true; }
        catch (Exception ex) when (IsFileError(ex)) { ShowFileError("Save", ex); return false; }
    }

    private void HostCommand(object? sender, EditorHostCommandEventArgs e)
    {
        switch (e.Request.Command)
        {
            case Core.HostCommand.Save: SaveEditor(e.Editor, suppliedPath: e.Request.Argument); break;
            case Core.HostCommand.SaveAs: SaveEditor(e.Editor, true, e.Request.Argument); break;
            case Core.HostCommand.Open: if (string.IsNullOrWhiteSpace(e.Request.Argument)) OpenDialog(); else OpenFile(e.Request.Argument); break;
            case Core.HostCommand.New: NewDocument(); break;
            case Core.HostCommand.Quit:
                _forceCloseRequested = e.Request.Force;
                Close(); break;
            case Core.HostCommand.SaveAndQuit:
                if (SaveEditor(e.Editor, suppliedPath: e.Request.Argument)) Close();
                break;
            case Core.HostCommand.Help: ShowHelp(); break;
            default: return; // Workspace handles picker, tab navigation, and tab closure.
        }
        e.Handled = true;
    }

    private void DocumentClosing(object? sender, DocumentClosingEventArgs e)
    {
        if (e.Force || !e.Editor.Document.IsDirty) { e.Cancel = false; return; }
        e.Cancel = !ConfirmSave(e.Editor);
    }

    private bool ConfirmSave(LikeEditControl editor)
    {
        var answer = MessageBox.Show(this, $"Save changes to {editor.Document.DisplayName}?", "Unsaved changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer == DialogResult.No || answer == DialogResult.Yes && SaveEditor(editor);
    }

    private void ConfirmFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_forceCloseRequested) return;
        FlushRecovery();
        foreach (var editor in _workspace.Editors)
            if (editor.Document.IsDirty && !ConfirmSave(editor)) { e.Cancel = true; return; }
    }

    private void UpdateStatus()
    {
        var editor = _workspace.ActiveEditor;
        _status.Text = editor is null ? "Ready — File → New or Open" : $"{editor.Document.FilePath ?? editor.Document.DisplayName}  •  {editor.Session.Mode}  •  UTF-8{(editor.Document.HasUtf8Bom ? " BOM" : "")}  •  {(editor.Document.NewLine == "\r\n" ? "CRLF" : "LF")}";
        _counts.Text = $"{_workspace.Editors.Count} tab(s)  |  {_workspace.Editors.Count(x => x.Document.IsDirty)} unsaved";
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException;
    private void ShowFileError(string action, Exception ex) => MessageBox.Show(this, ex.Message, action + " failed", MessageBoxButtons.OK, MessageBoxIcon.Error);

    private void ShowHelp() => MessageBox.Show(this,
        "LIKEEDIT C#\n\n" +
        "i / a / I / A: insert • Esc: command mode\nh j k l / arrows: move • w/b: words • gg/G: first/last line\nx / dd: delete • yy / p: yank / paste • o/O: new line\nu / Ctrl+Z: undo • Ctrl+R / Ctrl+Y: redo\n\n" +
        "Four consecutive Esc presses: return focus to the host.\nThe tab remains open. Held-key repeats do not count.\n\n" +
        "Ctrl+T / Ctrl+Shift+T: bottom-half file picker\nCtrl+Tab / Ctrl+Shift+Tab: switch tabs\nCtrl+S / Ctrl+Shift+S: save / save as\nCtrl+O / Ctrl+N / Ctrl+W: open / new / close tab\nCtrl+F / Ctrl+H: find / replace\nShift+arrows or mouse drag: select • Ctrl+C/X/V: clipboard\nCtrl+wheel: font size • Alt+F10: floating toolbar\n\n" +
        ":w [path]  :q[!]  :wq  :e path  :new  :bn  :bp\n:bd[!]  :buffers  :set number  :set nonumber\n\n" +
        "This is LikeEdit's vi-inspired command set; full Vim compatibility is not provided.",
        "LikeEdit keyboard reference", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private void OpenExamples()
    {
        var cs = _workspace.NewDocument("// LikeEdit C# — every tab has an independent editor session.\nusing System;\n\nnamespace Demo;\n\npublic sealed class Greeting\n{\n    public string Message { get; } = \"Welcome to LikeEdit\";\n\n    public void Run()\n    {\n        // Press Escape four times to return focus to the host button.\n        Console.WriteLine(Message);\n    }\n}\n", "Welcome.cs");
        cs.Language = SyntaxLanguage.CSharp;
        var py = _workspace.NewDocument("\"\"\"A second editor with its own highlighting and undo history.\"\"\"\n\ndef greet(name: str) -> str:\n    return f\"Hello, {name}!\"\n\nfor index in range(4):\n    print(greet(\"LikeEdit\"))\n", "Example.py");
        py.Language = SyntaxLanguage.Python;
        var json = _workspace.NewDocument("{\n  \"editor\": \"LikeEdit\",\n  \"escapePressesToExit\": 4,\n  \"independentTabs\": true,\n  \"features\": [\"syntax highlighting\", \"undo\", \"search\"]\n}\n", "Settings.json");
        json.Language = SyntaxLanguage.Json;
        _workspace.ActivateEditor(cs);
    }
}
