using System.Globalization;
using System.Text;
using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

namespace LikeEdit.Notepad;

/// <summary>The application host: each tab is an independent LikeEdit editor.</summary>
public sealed partial class NotepadForm : Form
{
    private readonly LikeEditTabControl _workspace = new() { Dock = DockStyle.Fill, Palette = EditorPalette.Light, ShowTabCloseButtons = true };
    private readonly MenuStrip _menu = new() { TabStop = true, RenderMode = ToolStripRenderMode.System, AccessibleName = "Notepad menu" };
    private readonly StatusStrip _status = new() { SizingGrip = true, ShowItemToolTips = true, RenderMode = ToolStripRenderMode.System };
    private readonly ToolStripStatusLabel _message = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready" };
    private readonly ToolStripStatusLabel _position = new();
    private readonly ToolStripStatusLabel _encoding = new();
    private readonly ToolStripStatusLabel _newLine = new();
    private readonly ToolStripStatusLabel _language = new();
    private readonly ToolStripStatusLabel _zoom = new();
    private readonly ToolStripMenuItem _recent = new("Recent &files");
    private readonly Dictionary<LikeEditControl, string> _untitledNames = new();
    private readonly string _profileDirectory;
    private readonly bool _restoreAtStartup;
    private bool _closingAll, _closingWindow, _forceCloseRequested;
    private int _untitled = 1;
    private Icon? _applicationIcon;

    public NotepadForm(string[] paths, string? applicationDataDirectory = null, bool restoreRecovery = true)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _profileDirectory = Path.GetFullPath(applicationDataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LikeEditNotepad"));
        _restoreAtStartup = restoreRecovery;
        Text = "Untitled — LikeEdit Notepad";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1100, 720);
        MinimumSize = new Size(560, 360);
        Font = SystemFonts.MessageBoxFont;
        BackColor = SystemColors.Window;
        using (Stream? iconStream = typeof(NotepadForm).Assembly.GetManifestResourceStream("LikeEdit.Notepad.AppIcon.ico"))
            if (iconStream is not null) { using var resourceIcon = new Icon(iconStream); _applicationIcon = (Icon)resourceIcon.Clone(); Icon = _applicationIcon; }
        AllowDrop = true;
        MainMenuStrip = _menu;
        _workspace.ExitFocusTarget = _menu;
        InitializePersistence();
        BuildMenu();
        InitializePrinting();
        _status.Items.AddRange([_message, _position, _encoding, _newLine, _language, _zoom]);
        Controls.Add(_workspace);
        Controls.Add(_status);
        Controls.Add(_menu);
        _workspace.HostCommandRequested += HostCommand;
        _workspace.DocumentClosing += DocumentClosing;
        _workspace.WorkspaceChanged += (_, _) => { EnsureBlankTab(); UpdateStatus(); };
        _workspace.ActiveEditorChanged += (_, _) => { SetNotice(_workspace.ActiveEditor?.Document.FilePath ?? "Ready"); UpdateStatus(); };
        _workspace.ExitRequested += (_, e) =>
        {
            _menu.Focus();
            if (_menu.Items.Count > 0) _menu.Items[0].Select();
            e.Handled = true;
            SetNotice("Menu focused. Click the document to continue editing.");
        };
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
                foreach (string path in files) OpenDocumentFromUi(path);
        };
        foreach (string path in paths) OpenDocumentFromUi(path);
        EnsureBlankTab();
        Shown += (_, _) =>
        {
            if (_restoreAtStartup) RestoreRecoveryDrafts();
            _workspace.ActiveEditor?.Focus();
        };
        UpdateStatus();
    }

    public LikeEditTabControl Workspace => _workspace;
    public string ApplicationDataDirectory => _profileDirectory;
    public IReadOnlyList<string> RecentFiles => _recentFiles.AsReadOnly();
    public string EncodingStatus => _encoding.Text ?? string.Empty;

    public LikeEditControl NewDocument(string text = "")
    {
        var document = new TextDocument(text) { NewLine = "\r\n", FileFormat = TextFileFormat.Utf8 };
        document.MarkSaved();
        if (text.Length > 0) document.MarkModified();
        string title = _untitled == 1 ? "Untitled" : "Untitled " + _untitled.ToString(CultureInfo.InvariantCulture);
        _untitled++;
        var editor = _workspace.AddDocument(document, title);
        _untitledNames[editor] = title;
        editor.Session.EnterInsertMode();
        UpdateStatus();
        return editor;
    }

    /// <summary>Opens any textual file extension. Existing paths activate their existing tab.</summary>
    public LikeEditControl OpenDocument(string path, TextFileFormat? explicitFormat = null)
    {
        string absolute = Path.GetFullPath(path);
        var existing = _workspace.Editors.FirstOrDefault(e => SamePath(e.Document.FilePath, absolute));
        if (existing is not null)
        {
            _workspace.ActivateEditor(existing);
            RememberRecent(absolute, captureFormat: false);
            return existing;
        }
        TextDocument document = TextDocument.Load(absolute, explicitFormat);
        var blank = _workspace.Editors.Count == 1 && _workspace.ActiveEditor is { } active &&
            active.Document.FilePath is null && !active.Document.IsDirty && active.Document.Text.Length == 0 ? active : null;
        var editor = _workspace.AddDocument(document);
        editor.Session.EnterInsertMode();
        try { if ((File.GetAttributes(absolute) & FileAttributes.ReadOnly) != 0) editor.ReadOnly = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetNotice("Opened content; file attributes could not be read: " + ex.Message); }
        if (blank is not null) _workspace.CloseEditor(blank);
        RememberRecent(absolute);
        SetNotice(Path.GetFullPath(path));
        UpdateStatus();
        return editor;
    }

    /// <summary>Saves after the caller has obtained any needed overwrite approval. Failures preserve the former format.</summary>
    public void SaveDocument(LikeEditControl editor, string? path = null, TextFileFormat? format = null)
    {
        if (!_workspace.Editors.Contains(editor)) throw new ArgumentException("This editor does not belong to the application.", nameof(editor));
        string destination = Path.GetFullPath(path ?? editor.Document.FilePath ?? throw new InvalidOperationException("Choose a filename before saving."));
        if (_workspace.Editors.Any(other => other != editor && SamePath(other.Document.FilePath, destination)))
            throw new IOException("That file is already open in another tab. Choose a different filename or switch to that tab.");
        TextFileFormat previous = editor.Document.FileFormat;
        try
        {
            if (format is not null) editor.Document.FileFormat = format;
            editor.SaveFile(destination);
        }
        catch
        {
            editor.Document.FileFormat = previous;
            throw;
        }
        RememberRecent(destination);
        RememberAppearance(editor);
        QueueRecovery(editor);
        SetNotice("Saved " + destination);
        UpdateStatus();
    }

    public bool CloseDocument(LikeEditControl editor, bool discard = false) => _workspace.CloseEditor(editor, discard);

    private static bool SamePath(string? first, string second) => first is not null &&
        string.Equals(first, second, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private void EnsureBlankTab()
    {
        if (!_closingAll && !_closingWindow && !Disposing && !IsDisposed && _workspace.Editors.Count == 0) NewDocument();
    }

    private string TitleOf(LikeEditControl editor) => editor.Document.FilePath is string path ? Path.GetFileName(path) :
        _untitledNames.TryGetValue(editor, out string? title) ? title : "Untitled";

    private void OpenDocumentFromUi(string path, TextFileFormat? format = null)
    {
        try { OpenDocument(path, format); }
        catch (Exception ex) when (FileError(ex)) { ShowError("Open", ex); }
    }

    private void OpenDialog(bool chooseEncoding = false)
    {
        TextFileFormat? format = null;
        if (chooseEncoding)
        {
            format = EncodingDialog.Choose(this, TextFileFormat.Utf8, "Open with encoding", true);
            if (format is null) return;
        }
        using var dialog = new OpenFileDialog
        {
            Title = "Open — LikeEdit Notepad", Multiselect = true, CheckFileExists = true,
            Filter = "All files (*.*)|*.*|Text files (*.txt; *.log; *.md)|*.txt;*.log;*.md|Source and configuration files|*.c;*.h;*.cpp;*.hpp;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.html;*.xml;*.css;*.json;*.yaml;*.yml;*.sql;*.sh;*.ps1;*.ini;*.cfg"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            foreach (string path in dialog.FileNames) OpenDocumentFromUi(path, format);
    }

    private bool SaveFromUi(LikeEditControl editor, bool saveAs = false)
    {
        string? destination = null;
        TextFileFormat? format = null;
        if (saveAs || editor.Document.FilePath is null)
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Save As — LikeEdit Notepad", FileName = editor.Document.FilePath ?? TitleOf(editor) + ".txt",
                Filter = "All files (*.*)|*.*|Text files (*.txt)|*.txt", AddExtension = false, OverwritePrompt = true,
                CheckPathExists = true, RestoreDirectory = true
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            destination = dialog.FileName;
            format = EncodingDialog.Choose(this, editor.Document.FileFormat, "Save As encoding");
            if (format is null) return false;
        }
        try { SaveDocument(editor, destination, format); return true; }
        catch (Exception ex) when (FileError(ex)) { ShowError("Save", ex); return false; }
    }

    private void SaveAll()
    {
        foreach (var editor in _workspace.Editors.ToArray())
            if (editor.Document.IsDirty && !SaveFromUi(editor)) { _workspace.ActivateEditor(editor); return; }
    }

    private bool ConfirmSave(LikeEditControl editor)
    {
        if (!editor.Document.IsDirty) return true;
        var choice = MessageBox.Show(this, "Save changes to " + TitleOf(editor) + "?", "LikeEdit Notepad",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return choice == DialogResult.No || choice == DialogResult.Yes && SaveFromUi(editor);
    }

    private void DocumentClosing(object? sender, DocumentClosingEventArgs e) => e.Cancel = !e.Force && !ConfirmSave(e.Editor);

    private void CloseAll()
    {
        _closingAll = true;
        try { foreach (var editor in _workspace.Editors.ToArray()) if (!_workspace.CloseEditor(editor)) break; }
        finally { _closingAll = false; EnsureBlankTab(); }
    }

    private void HostCommand(object? sender, EditorHostCommandEventArgs e)
    {
        switch (e.Request.Command)
        {
            case Core.HostCommand.New: NewDocument(); break;
            case Core.HostCommand.Open: if (string.IsNullOrWhiteSpace(e.Request.Argument)) OpenDialog(); else OpenDocumentFromUi(e.Request.Argument); break;
            case Core.HostCommand.Save: SaveFromUi(e.Editor); break;
            case Core.HostCommand.SaveAs: SaveFromUi(e.Editor, true); break;
            case Core.HostCommand.Close: _workspace.CloseEditor(e.Editor, e.Request.Force); break;
            case Core.HostCommand.Quit: _forceCloseRequested = e.Request.Force; Close(); break;
            case Core.HostCommand.SaveAndQuit: if (SaveFromUi(e.Editor)) Close(); break;
            case Core.HostCommand.Help: ShowHelp(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void UpdateStatus()
    {
        if (IsDisposed || Disposing) return;
        var editor = _workspace.ActiveEditor;
        if (editor is null) { Text = "LikeEdit Notepad"; return; }
        Text = (editor.Document.IsDirty ? "*" : "") + TitleOf(editor) + " — LikeEdit Notepad";
        _position.Text = $"Ln {editor.Session.Caret.Line + 1}, Col {editor.Session.Caret.Column + 1}";
        _encoding.Text = editor.Document.FileFormat.DisplayName;
        _newLine.Text = editor.Document.NewLine switch { "\r\n" => "Windows (CRLF)", "\r" => "Mac (CR)", _ => "Unix (LF)" };
        _language.Text = SyntaxLanguages.DisplayName(editor.Language);
        _zoom.Text = $"{Math.Round(editor.Font.SizeInPoints / 11F * 100)}%";
        _position.ToolTipText = $"{editor.Document.LineCount:N0} lines · {editor.Document.Text.Length:N0} UTF-16 code units\n{editor.Document.FilePath ?? TitleOf(editor)}";
        if (editor.ReadOnly) _message.Text = "Read only";
        else if (_message.Text == "Read only") _message.Text = "Ready";
    }

    private void SetNotice(string text)
    {
        _message.Text = text.Length > 100 ? text[..97] + "…" : text;
        _message.ToolTipText = text;
    }

    private static bool FileError(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or InvalidOperationException or System.Security.SecurityException;

    private void ShowError(string action, Exception error)
    {
        string message = error is EncoderFallbackException
            ? "The selected encoding cannot represent every character. Choose UTF-8, UTF-16 or UTF-32. The destination was not changed."
            : error is DecoderFallbackException
                ? "This file is not valid in the selected encoding. Use File > Open with encoding for a known BOM-less Unicode file. No replacement characters were inserted."
                : error.Message;
        SetNotice(action + " failed: " + message);
        MessageBox.Show(this, message, action + " — LikeEdit Notepad", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        bool cancelledHere = false;
        try
        {
            FlushRecovery();
            if (!_forceCloseRequested)
                foreach (var editor in _workspace.Editors.ToArray())
                    if (!ConfirmSave(editor)) { cancelledHere = true; break; }
            if (cancelledHere) e.Cancel = true;
            base.OnFormClosing(e);
            if (cancelledHere) e.Cancel = true;
        }
        finally { _forceCloseRequested = false; }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closingWindow = true;
        try { ClearCompletedRecovery(); }
        finally { base.OnFormClosed(e); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closingWindow = true;
            StopPersistence();
            _persistenceTimer.Dispose();
            _printDocument.Dispose();
            _printFont?.Dispose();
            _workspace.EditorAdded -= EditorAdded;
            _workspace.EditorRemoved -= EditorRemoved;
            foreach (var editor in _workspace.Editors)
            {
                editor.AppearanceChanged -= AppearanceChanged;
                editor.DocumentChanged -= DocumentChanged;
            }
        }
        base.Dispose(disposing);
        if (disposing) { _applicationIcon?.Dispose(); _applicationIcon = null; }
    }
}
