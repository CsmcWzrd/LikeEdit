using System.Text.Json;
using LikeEdit.Core;
using LikeEdit.WinForms;

namespace LikeEdit.Notepad;

public sealed partial class NotepadForm
{
    private readonly System.Windows.Forms.Timer _persistenceTimer = new() { Interval = 2000 };
    private readonly Dictionary<LikeEditControl, Guid> _recoveryIds = new();
    private readonly HashSet<LikeEditControl> _pendingRecovery = new();
    private readonly List<string> _recentFiles = new();
    private readonly Dictionary<string, TextFileFormat> _historyFormats = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, string> _historyHashes = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private EditorPreferenceSet _preferences = new()
    {
        Defaults = new EditorPreferences { Theme = "Light", ShowLineNumbers = false, HighlightCurrentLine = false }
    };
    private RecoveryJournal? _recovery;
    private bool _preferencesPending, _recentPending, _canWritePreferences = true, _canWriteRecent = true, _persistenceStopped, _restoring;
    private string SettingsPath => Path.Combine(_profileDirectory, "settings.json");
    private string RecentPath => Path.Combine(_profileDirectory, "recent-files.json");
    private string RecoveryPath => Path.Combine(_profileDirectory, "Recovery");

    private void InitializePersistence()
    {
        if (File.Exists(SettingsPath))
        {
            var loaded = EditorPreferencesStore.Load(SettingsPath);
            _canWritePreferences = loaded.CanWrite;
            if (loaded.Warning is null) _preferences = loaded.Settings;
            else SetNotice(loaded.Warning);
        }
        LoadRecentFiles();
        _workspace.EditorAdded += EditorAdded;
        _workspace.EditorRemoved += EditorRemoved;
        if (_preferences.RecoveryEnabled) StartRecoveryJournal();
        _persistenceTimer.Tick += (_, _) => { SavePreferencesIfPending(); FlushRecovery(); };
        _persistenceTimer.Start();
    }

    private void EditorAdded(object? sender, EditorEventArgs e)
    {
        var editor = e.Editor;
        _recoveryIds[editor] = Guid.NewGuid();
        editor.ApplyPreferences(_preferences.ForDocument(editor.Document.FilePath));
        editor.UseCommandMode = false;
        editor.ShowStatusBar = false;
        editor.AccessibleName = "Notepad text editor";
        editor.AccessibleDescription = "Text editor. Type normally; four consecutive Escape presses return focus to the menu. Alt+F10 opens editor settings.";
        editor.AppearanceChanged += AppearanceChanged;
        editor.DocumentChanged += DocumentChanged;
        QueueRecovery(editor);
    }

    private void EditorRemoved(object? sender, EditorEventArgs e)
    {
        e.Editor.AppearanceChanged -= AppearanceChanged;
        e.Editor.DocumentChanged -= DocumentChanged;
        _pendingRecovery.Remove(e.Editor);
        _untitledNames.Remove(e.Editor);
        if (_recoveryIds.Remove(e.Editor, out Guid id))
            try { _recovery?.Remove(id); }
            catch (Exception ex) when (FileError(ex)) { SetNotice("Closed draft cleanup failed: " + ex.Message); }
    }

    private void AppearanceChanged(object? sender, EventArgs e)
    {
        if (sender is not LikeEditControl editor || _restoring) return;
        RememberAppearance(editor);
        if (editor.Document.IsDirty) QueueRecovery(editor);
        UpdateStatus();
    }

    private void DocumentChanged(object? sender, EventArgs e)
    {
        if (sender is LikeEditControl editor) QueueRecovery(editor);
    }

    private void RememberAppearance(LikeEditControl editor)
    {
        if (editor.Document.FilePath is not string path) return;
        _preferences.Documents.Remove(path);
        _preferences.Documents[path] = editor.CapturePreferences();
        _preferences = _preferences.Normalize();
        _preferencesPending = true;
    }

    private void SaveActiveDefaults()
    {
        if (_workspace.ActiveEditor is not { } editor) return;
        _preferences = _preferences with
        {
            Defaults = editor.CapturePreferences() with { ReadOnly = false, AutoDetectLanguage = true }
        };
        _preferencesPending = true;
        if (!_canWritePreferences) SetNotice("Appearance changed for this session; the existing settings file was preserved.");
        else if (SavePreferencesIfPending()) SetNotice("Appearance saved for new tabs; existing tabs keep their settings.");
    }

    private bool SavePreferencesIfPending()
    {
        bool succeeded = true;
        if (_preferencesPending && _canWritePreferences)
        {
            try { EditorPreferencesStore.Save(SettingsPath, _preferences); }
            catch (Exception ex) when (FileError(ex)) { succeeded = false; SetNotice("Settings were not saved: " + ex.Message); }
            _preferencesPending = false;
        }
        if (_recentPending && _canWriteRecent)
        {
            try { RecentFilesStore.SaveEntries(RecentPath, _recentFiles.Select(path => new RecentFilesStore.Entry(path, _historyFormats.GetValueOrDefault(path), _historyHashes.GetValueOrDefault(path)))); }
            catch (Exception ex) when (FileError(ex)) { succeeded = false; SetNotice("Recent files were not saved: " + ex.Message); }
            _recentPending = false;
        }
        return succeeded;
    }

    private void RememberRecent(string path, bool captureFormat = true)
    {
        _recentFiles.RemoveAll(p => SamePath(p, path));
        _recentFiles.Insert(0, path);
        if (captureFormat)
        {
            var editor = _workspace.Editors.FirstOrDefault(e => SamePath(e.Document.FilePath, path));
            if (editor?.Document.FileFormat is { EmitByteOrderMark: false } format && editor.Document.SavedFileFingerprint is string fingerprint &&
                format.Encoding is TextFileEncoding.Utf16LittleEndian or TextFileEncoding.Utf16BigEndian or TextFileEncoding.Utf32LittleEndian or TextFileEncoding.Utf32BigEndian)
            {
                _historyFormats[path] = format;
                _historyHashes[path] = fingerprint;
            }
            else { _historyFormats.Remove(path); _historyHashes.Remove(path); }
        }
        if (_recentFiles.Count > RecentFilesStore.MaximumHistoryCount)
        {
            foreach (string removed in _recentFiles.Skip(RecentFilesStore.MaximumHistoryCount)) { _historyFormats.Remove(removed); _historyHashes.Remove(removed); }
            _recentFiles.RemoveRange(RecentFilesStore.MaximumHistoryCount, _recentFiles.Count - RecentFilesStore.MaximumHistoryCount);
        }
        _recentPending = true;
    }

    private void LoadRecentFiles()
    {
        try
        {
            foreach (var entry in RecentFilesStore.LoadEntries(RecentPath))
            {
                _recentFiles.Add(entry.Path);
                if (entry.ReopenFormat is not null && entry.ContentHash is not null)
                { _historyFormats[entry.Path] = entry.ReopenFormat; _historyHashes[entry.Path] = entry.ContentHash; }
            }
        }
        catch (Exception ex) when (FileError(ex) || ex is JsonException)
        {
            _canWriteRecent = false;
            SetNotice("Recent-file history was preserved but not loaded: " + ex.Message);
        }
    }

    private void PopulateRecentMenu()
    {
        foreach (ToolStripItem item in _recent.DropDownItems.Cast<ToolStripItem>().ToArray()) item.Dispose();
        _recent.DropDownItems.Clear();
        if (_recentFiles.Count == 0)
        {
            _recent.DropDownItems.Add(new ToolStripMenuItem("No recent files") { Enabled = false });
            return;
        }
        foreach (string path in _recentFiles.Take(20).ToArray())
        {
            var item = new ToolStripMenuItem(path.Replace("&", "&&", StringComparison.Ordinal)) { ToolTipText = path };
            item.Click += (_, _) =>
            {
                try { OpenHistoryDocument(path); }
                catch (Exception ex) when (FileError(ex)) { ShowError("Open", ex); }
            };
            _recent.DropDownItems.Add(item);
        }
        _recent.DropDownItems.Add(new ToolStripSeparator());
        var clear = new ToolStripMenuItem("Clear recent-file history");
        clear.Click += (_, _) =>
        {
            try { ClearFileHistory(); }
            catch (Exception ex) when (FileError(ex)) { ShowError("Clear history", ex); }
        };
        _recent.DropDownItems.Add(clear);
    }

    private void StartRecoveryJournal()
    {
        if (_recovery is not null) return;
        try { _recovery = new RecoveryJournal(RecoveryPath); }
        catch (Exception ex) when (FileError(ex)) { SetNotice("Automatic recovery unavailable: " + ex.Message); }
    }

    private void SetRecoveryEnabled(bool enabled)
    {
        _preferences = _preferences with { RecoveryEnabled = enabled };
        _preferencesPending = true;
        if (enabled)
        {
            StartRecoveryJournal();
            foreach (var editor in _workspace.Editors) if (editor.Document.IsDirty) QueueRecovery(editor);
        }
        else
        {
            // Keep this session's lock/checkpoints until an associated tab is saved/discarded.
            _pendingRecovery.Clear();
            SetNotice("Recovery is off. Existing unfinished checkpoints are retained.");
        }
        SavePreferencesIfPending();
    }

    private void QueueRecovery(LikeEditControl editor)
    {
        if (_persistenceStopped || editor.IsDisposed) return;
        if (_preferences.RecoveryEnabled) _pendingRecovery.Add(editor);
        else if (!editor.Document.IsDirty && _recoveryIds.TryGetValue(editor, out Guid id))
            try { _recovery?.Remove(id); }
            catch (Exception ex) when (FileError(ex)) { SetNotice("Saved draft cleanup failed: " + ex.Message); }
    }

    private void FlushRecovery()
    {
        if (_recovery is null || !_preferences.RecoveryEnabled || _persistenceStopped) return;
        var pending = _pendingRecovery.ToArray();
        _pendingRecovery.Clear();
        foreach (var editor in pending)
        {
            if (editor.IsDisposed || !_recoveryIds.TryGetValue(editor, out Guid id)) continue;
            try
            {
                if (editor.Document.IsDirty)
                    _recovery.Write(id, TitleOf(editor), editor.Document, editor.Session.Caret, editor.CapturePreferences());
                else _recovery.Remove(id);
            }
            catch (Exception ex) when (FileError(ex)) { SetNotice("Draft not checkpointed: " + ex.Message); }
        }
    }

    private void RestoreRecoveryDrafts()
    {
        if (!_preferences.RecoveryEnabled || _restoring) return;
        StartRecoveryJournal();
        if (_recovery is null) return;
        var blank = _workspace.Editors.Count == 1 && _workspace.ActiveEditor is { } active &&
            active.Document.FilePath is null && !active.Document.IsDirty && active.Document.Text.Length == 0 ? active : null;
        _restoring = true;
        try
        {
            var scan = RecoveryJournal.ScanAbandoned(RecoveryPath);
            int restored = 0;
            foreach (var entry in scan.Entries)
            {
                var snapshot = entry.Snapshot;
                string title = "Recovered — " + snapshot.Title;
                var editor = _workspace.AddDocument(snapshot.RestoreAsDraft(), title);
                _untitledNames[editor] = title;
                editor.ApplyPreferences(snapshot.Preferences);
                editor.Session.MoveCaret(snapshot.Caret);
                editor.Session.EnterInsertMode();
                _recovery.Write(_recoveryIds[editor], snapshot.Title, editor.Document, editor.Session.Caret, editor.CapturePreferences());
                RecoveryJournal.Acknowledge(RecoveryPath, entry);
                _pendingRecovery.Remove(editor);
                restored++;
            }
            if (restored > 0)
            {
                if (blank is not null && _workspace.Editors.Contains(blank)) _workspace.CloseEditor(blank);
                SetNotice($"Recovered {restored} draft(s) into unsaved tabs. Use Save As to keep them.");
            }
            if (scan.Warnings.Count > 0) SetNotice(string.Join(Environment.NewLine, scan.Warnings));
        }
        catch (Exception ex) when (FileError(ex)) { SetNotice("Recovery could not complete; existing drafts remain available. " + ex.Message); }
        finally { _restoring = false; UpdateStatus(); }
    }

    private void ClearCompletedRecovery()
    {
        _pendingRecovery.Clear();
        if (_recovery is not null)
            foreach (Guid id in _recoveryIds.Values)
                try { _recovery.Remove(id); }
                catch (Exception ex) when (FileError(ex)) { SetNotice("Recovery cleanup failed: " + ex.Message); }
        StopPersistence();
    }

    private void StopPersistence()
    {
        if (_persistenceStopped) return;
        FlushRecovery();
        SavePreferencesIfPending();
        _persistenceStopped = true;
        _persistenceTimer.Stop();
        _recovery?.Dispose();
        _recovery = null;
    }
}
