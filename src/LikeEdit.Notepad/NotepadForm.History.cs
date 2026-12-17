using System.Security.Cryptography;
using LikeEdit.Core;

namespace LikeEdit.Notepad;

public sealed partial class NotepadForm
{
    /// <summary>A snapshot of the bounded, most-recent-first file history.</summary>
    public IReadOnlyList<string> HistoryFiles => _recentFiles.ToArray();

    /// <summary>Creates the searchable history window associated with this editor host.</summary>
    public HistoryDialog CreateHistoryDialog() => new(_recentFiles, OpenHistoryDocument, ClearFileHistory);

    public void ShowHistoryDialog()
    {
        using var dialog = CreateHistoryDialog();
        if (dialog.ShowDialog(this) == DialogResult.OK) _workspace.ActiveEditor?.Focus();
    }

    private void OpenHistoryDocument(string path)
    {
        var existing = _workspace.Editors.FirstOrDefault(editor => SamePath(editor.Document.FilePath, path));
        if (existing is not null)
        {
            OpenDocument(path);
            RememberRecent(path, captureFormat: false);
            return;
        }
        TextFileFormat? format = null;
        FileStream? guard = null;
        try
        {
            if (_historyFormats.TryGetValue(path, out var remembered) && _historyHashes.TryGetValue(path, out string? expected))
            {
                // Keep the Windows share guard open through OpenDocument, so checking the
                // remembered decoder and reading the document refer to unchanged file bytes.
                guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
                if (guard.Length > TextDocument.MaximumFileBytes) throw new IOException("LikeEdit accepts text files up to 128 MiB.");
                string current = Convert.ToHexString(SHA256.HashData(guard));
                if (string.Equals(expected, current, StringComparison.OrdinalIgnoreCase)) format = remembered;
            }
            var editor = OpenDocument(path, format);
            // Record the successful activation without replacing the saved format metadata.
            if (editor.Document.FilePath is string absolute) RememberRecent(absolute, captureFormat: false);
        }
        finally { guard?.Dispose(); }
    }

    private void ClearFileHistory()
    {
        // Persist first. A failed atomic replacement must retain the visible history.
        RecentFilesStore.SaveEntries(RecentPath, []);
        _recentFiles.Clear(); _historyFormats.Clear(); _historyHashes.Clear();
        _recentPending = false; _canWriteRecent = true;
        SetNotice("File history cleared. Open documents are unchanged.");
    }
}
