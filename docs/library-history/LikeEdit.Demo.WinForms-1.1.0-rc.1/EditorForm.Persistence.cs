using LikeEdit.Core;
using LikeEdit.WinForms;

namespace LikeEdit.Demo.WinForms;

public sealed partial class EditorForm
{
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LikeEdit", "settings.json");
    private readonly string _recoveryRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LikeEdit", "Recovery");
    private readonly System.Windows.Forms.Timer _persistenceTimer = new() { Interval = 2000 };
    private readonly Dictionary<LikeEditControl, Guid> _recoveryIds = new();
    private readonly HashSet<LikeEditControl> _pendingRecovery = new();
    private readonly ToolStripStatusLabel _recoveryStatus = new() { Text = "Recovery: starting" };
    private EditorPreferenceSet _preferences = new();
    private RecoveryJournal? _recovery;
    private bool _canWritePreferences = true, _preferencesPending, _persistenceStopped, _restoring;

    private void InitializePersistence()
    {
        var loaded = EditorPreferencesStore.Load(_settingsPath);
        _preferences = loaded.Settings;
        _canWritePreferences = loaded.CanWrite;
        if (loaded.Warning is not null) SetPersistenceWarning(loaded.Warning);
        if (_preferences.RecoveryEnabled) StartRecoveryJournal();
        else _recoveryStatus.Text = "Recovery: off";
        _workspace.EditorAdded += EditorAdded;
        _workspace.EditorRemoved += EditorRemoved;
        _persistenceTimer.Tick += (_, _) => { SavePreferencesIfPending(); FlushRecovery(); };
        _persistenceTimer.Start();
    }

    private void EditorAdded(object? sender, EditorEventArgs e)
    {
        var editor = e.Editor;
        _recoveryIds[editor] = Guid.NewGuid();
        editor.ApplyPreferences(_preferences.ForDocument(editor.Document.FilePath));
        editor.AppearanceChanged += AppearanceChanged;
        editor.DocumentChanged += DraftChanged;
        QueueRecovery(editor);
    }

    private void EditorRemoved(object? sender, EditorEventArgs e)
    {
        e.Editor.AppearanceChanged -= AppearanceChanged;
        e.Editor.DocumentChanged -= DraftChanged;
        _pendingRecovery.Remove(e.Editor);
        if (_recoveryIds.Remove(e.Editor, out Guid id))
        {
            try { _recovery?.Remove(id); }
            catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Could not remove closed draft: " + ex.Message); }
        }
    }

    private void AppearanceChanged(object? sender, EventArgs e)
    {
        if (_restoring || sender is not LikeEditControl editor) return;
        RememberAppearance(editor);
        if (editor.Document.IsDirty) QueueRecovery(editor);
    }

    private void DraftChanged(object? sender, EventArgs e)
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
        _preferences = _preferences with { Defaults = editor.CapturePreferences() with { ReadOnly = false, AutoDetectLanguage = true } };
        _preferencesPending = true;
        SavePreferencesIfPending();
        _hostStatus.Text = _canWritePreferences ? "Appearance saved for new documents. Existing tabs retain their settings." : "New-document appearance changed for this session; the existing settings file was preserved.";
    }

    private void SavePreferencesIfPending()
    {
        if (!_preferencesPending || !_canWritePreferences) return;
        try { EditorPreferencesStore.Save(_settingsPath, _preferences); _preferencesPending = false; }
        catch (Exception ex) when (PersistenceError(ex))
        {
            // Retry on the next explicit setting change, rather than repeatedly blocking the UI on a failing disk.
            _preferencesPending = false;
            SetPersistenceWarning("Settings were not saved: " + ex.Message);
        }
    }

    private void StartRecoveryJournal()
    {
        if (_recovery is not null) return;
        try { _recovery = new RecoveryJournal(_recoveryRoot); _recoveryStatus.Text = "Recovery: on"; }
        catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Draft recovery unavailable: " + ex.Message); }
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
            // Retain already-written snapshots; switching off recovery must not destroy unfinished work.
            // Keep ownership of existing checkpoints so a later save/discard can remove them.
            _pendingRecovery.Clear();
            _recoveryStatus.Text = "Recovery: off (existing drafts retained)";
        }
        SavePreferencesIfPending();
    }

    private void QueueRecovery(LikeEditControl editor)
    {
        if (_persistenceStopped || editor.IsDisposed) return;
        if (_preferences.RecoveryEnabled) _pendingRecovery.Add(editor);
        else if (!editor.Document.IsDirty && _recoveryIds.TryGetValue(editor, out Guid id))
        {
            try { _recovery?.Remove(id); }
            catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Saved draft cleanup failed: " + ex.Message); }
        }
    }

    private void FlushRecovery()
    {
        if (_recovery is null || !_preferences.RecoveryEnabled || _persistenceStopped || _pendingRecovery.Count == 0) return;
        var pending = _pendingRecovery.ToArray();
        _pendingRecovery.Clear();
        foreach (var editor in pending)
        {
            if (editor.IsDisposed || !_recoveryIds.TryGetValue(editor, out Guid id)) continue;
            try
            {
                if (editor.Document.IsDirty)
                    _recovery.Write(id, editor.Document.DisplayName, editor.Document, editor.Session.Caret, editor.CapturePreferences());
                else _recovery.Remove(id);
                _recoveryStatus.Text = "Recovery: up to date";
                _recoveryStatus.ToolTipText = "Draft checkpoints are saved locally every two seconds after changes. They do not overwrite source files.";
            }
            catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Draft not checkpointed: " + ex.Message); }
        }
    }

    private void RestoreRecoveryDrafts()
    {
        if (!_preferences.RecoveryEnabled || _restoring) return;
        StartRecoveryJournal();
        if (_recovery is null) return;
        _restoring = true;
        try
        {
            var scan = RecoveryJournal.ScanAbandoned(_recoveryRoot);
            int restored = 0;
            foreach (var entry in scan.Entries)
            {
                var snapshot = entry.Snapshot;
                var editor = _workspace.AddDocument(snapshot.RestoreAsDraft(), "Recovered — " + snapshot.Title);
                editor.ApplyPreferences(snapshot.Preferences);
                editor.Session.MoveCaret(snapshot.Caret);
                editor.Session.EnterInsertMode();
                editor.Session.SetStatus(snapshot.OriginalPath is null ? "Recovered unsaved draft — use Save As" : "Recovered from " + snapshot.OriginalPath + " — use Save As");
                // Keep the old checkpoint until the new process has durably checkpointed the restored draft.
                _recovery.Write(_recoveryIds[editor], snapshot.Title, editor.Document, editor.Session.Caret, editor.CapturePreferences());
                RecoveryJournal.Acknowledge(_recoveryRoot, entry);
                _pendingRecovery.Remove(editor);
                restored++;
            }
            if (restored > 0) _hostStatus.Text = $"Recovered {restored} unfinished draft(s) as unsaved tabs. Original files are unchanged.";
            if (scan.Warnings.Count > 0) SetPersistenceWarning(string.Join(Environment.NewLine, scan.Warnings));
        }
        catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Recovery could not complete; existing drafts remain available. " + ex.Message); }
        finally { _restoring = false; }
    }

    private void ClearAndStopRecovery()
    {
        // Called only once the host has completed all save/discard decisions.
        _persistenceTimer.Stop();
        if (_recovery is not null)
            foreach (Guid id in _recoveryIds.Values)
                try { _recovery.Remove(id); }
                catch (Exception ex) when (PersistenceError(ex)) { SetPersistenceWarning("Recovery cleanup failed: " + ex.Message); }
        SavePreferencesIfPending();
        StopPersistence();
    }

    private void StopPersistence()
    {
        if (_persistenceStopped) return;
        _persistenceStopped = true;
        _persistenceTimer.Stop();
        _recovery?.Dispose();
        _recovery = null;
    }

    private void SetPersistenceWarning(string message)
    {
        _recoveryStatus.Text = "Settings / recovery notice";
        _recoveryStatus.ToolTipText = message;
        _hostStatus.Text = message.Length > 150 ? message[..147] + "…" : message;
    }

    private static bool PersistenceError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Windows may query closing and then cancel session shutdown elsewhere.
        // Approval and force-close intent never outlive this single close attempt.
        try { base.OnFormClosing(e); }
        finally { _forceCloseRequested = false; }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Only a completed close may delete checkpoints or stop persistence.
        try { ClearAndStopRecovery(); }
        finally { base.OnFormClosed(e); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopPersistence();
            _persistenceTimer.Dispose();
            _workspace.EditorAdded -= EditorAdded;
            _workspace.EditorRemoved -= EditorRemoved;
            foreach (var editor in _workspace.Editors)
            {
                editor.AppearanceChanged -= AppearanceChanged;
                editor.DocumentChanged -= DraftChanged;
            }
        }
        base.Dispose(disposing);
    }
}
