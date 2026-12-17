using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LikeEdit.Core;

/// <summary>A complete draft checkpoint. OriginalPath is informational; restoration never overwrites that file.</summary>
public sealed record RecoverySnapshot
{
    public const int CurrentFormatVersion = 2;
    // A directly constructed legacy snapshot retains its historical defaults. The writer
    // always emits version 2 so older readers do not discard its richer encoding metadata.
    public int FormatVersion { get; init; } = 1;
    public Guid DocumentId { get; init; }
    public string Title { get; init; } = "Untitled";
    public string? OriginalPath { get; init; }
    public string Text { get; init; } = "";
    public string TextSha256 { get; init; } = "";
    public string NewLine { get; init; } = "\n";
    public bool HasUtf8Bom { get; init; }
    /// <summary>Optional for compatibility with older UTF-8-only snapshots.</summary>
    public TextFileFormat? FileFormat { get; init; }
    public TextPosition Caret { get; init; }
    public DateTimeOffset SavedUtc { get; init; }
    public EditorPreferences Preferences { get; init; } = new();

    public TextDocument RestoreAsDraft()
    {
        if ((FormatVersion != 1 && FormatVersion != CurrentFormatVersion)
            || (FormatVersion == CurrentFormatVersion && FileFormat is null))
            throw new InvalidDataException("Unsupported or incomplete recovery file-format metadata.");
        var document = new TextDocument(Text)
        {
            NewLine = NewLine,
            FileFormat = FileFormat ?? (HasUtf8Bom ? TextFileFormat.Utf8Bom : TextFileFormat.Utf8)
        };
        document.MarkModified();
        return document;
    }
}

public sealed record RecoveryEntry(string SnapshotFile, RecoverySnapshot Snapshot);
public sealed record RecoveryScanResult(IReadOnlyList<RecoveryEntry> Entries, IReadOnlyList<string> Warnings);

/// <summary>One process's draft journal, protected by a held file lock. Dispose retains unfinished drafts.</summary>
public sealed class RecoveryJournal : IDisposable
{
    public const int MaximumDraftTextBytes = 16 * 1024 * 1024;
    public const int MaximumSnapshotFileBytes = 100 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 16 };
    private readonly FileStream _lease;
    private bool _disposed;
    public string SessionDirectory { get; }

    public RecoveryJournal(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        string root = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(root);
        SessionDirectory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(SessionDirectory);
        else Directory.CreateDirectory(SessionDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _lease = new FileStream(Path.Combine(SessionDirectory, "session.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
    }

    public void Write(Guid documentId, string title, TextDocument document, TextPosition caret, EditorPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (documentId == Guid.Empty) throw new ArgumentException("A document ID is required.", nameof(documentId));
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(preferences);
        string text = document.Text;
        if (Utf8.GetByteCount(text) > MaximumDraftTextBytes)
            throw new IOException("Automatic recovery is limited to 16 MiB of text per draft; the last checkpoint is retained.");
        var snapshot = new RecoverySnapshot
        {
            FormatVersion = RecoverySnapshot.CurrentFormatVersion,
            DocumentId = documentId, Title = string.IsNullOrWhiteSpace(title) ? "Untitled" : title[..Math.Min(title.Length, 256)],
            OriginalPath = document.FilePath, Text = text, TextSha256 = HashText(text),
            NewLine = document.NewLine, HasUtf8Bom = document.HasUtf8Bom, FileFormat = document.FileFormat, Caret = document.Clamp(caret),
            SavedUtc = DateTimeOffset.UtcNow, Preferences = preferences.Normalize()
        };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        if (bytes.Length > MaximumSnapshotFileBytes) throw new IOException("The recovery snapshot exceeds its storage limit; the previous checkpoint is retained.");
        AtomicLocalFile.Write(Path.Combine(SessionDirectory, documentId.ToString("N") + ".json"), bytes);
    }

    public void Remove(Guid documentId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        File.Delete(Path.Combine(SessionDirectory, documentId.ToString("N") + ".json"));
    }

    public static RecoveryScanResult ScanAbandoned(string rootDirectory, int maximumDrafts = 32, long maximumTotalTextBytes = 64L * 1024 * 1024)
    {
        if (maximumDrafts < 1 || maximumDrafts > 200 || maximumTotalTextBytes < 0) throw new ArgumentOutOfRangeException(nameof(maximumDrafts));
        long totalTextBytes = 0;
        string root = Path.GetFullPath(rootDirectory);
        var entries = new List<RecoveryEntry>();
        var warnings = new List<string>();
        if (!Directory.Exists(root)) return new(entries, warnings);
        string[] directories;
        try { directories = Directory.GetDirectories(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new(entries, new[] { "Could not inspect recovery directory: " + ex.Message }); }
        foreach (string directory in directories)
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _) || new DirectoryInfo(directory).LinkTarget is not null) continue;
            FileStream? lease = null;
            try
            {
                try { lease = new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { continue; } // Another running process retains ownership.
                foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
                {
                    if (entries.Count >= maximumDrafts)
                    {
                        warnings.Add("The recovery tab limit was reached; additional drafts remain on disk.");
                        return new(entries.OrderBy(e => e.Snapshot.SavedUtc).ToArray(), warnings);
                    }
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out Guid id) || new FileInfo(path).LinkTarget is not null) continue;
                    try
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        if (stream.Length > MaximumSnapshotFileBytes) throw new InvalidDataException("Recovery snapshot is too large.");
                        var snapshot = JsonSerializer.Deserialize<RecoverySnapshot>(stream, JsonOptions) ?? throw new InvalidDataException("Empty recovery snapshot.");
                        if ((snapshot.FormatVersion != 1 && snapshot.FormatVersion != RecoverySnapshot.CurrentFormatVersion)
                            || (snapshot.FormatVersion == RecoverySnapshot.CurrentFormatVersion && snapshot.FileFormat is null)
                            || snapshot.DocumentId != id || snapshot.Text is null || snapshot.Preferences is null)
                            throw new InvalidDataException("Unsupported or mismatched recovery metadata.");
                        if (Utf8.GetByteCount(snapshot.Text) > MaximumDraftTextBytes || !string.Equals(snapshot.TextSha256, HashText(snapshot.Text), StringComparison.Ordinal))
                            throw new InvalidDataException("Recovery text checksum does not match.");
                        // Validate Unicode, NUL and newline format before offering content to a host.
                        _ = new TextDocument(snapshot.Text)
                        {
                            NewLine = snapshot.NewLine,
                            FileFormat = snapshot.FileFormat ?? (snapshot.HasUtf8Bom ? TextFileFormat.Utf8Bom : TextFileFormat.Utf8)
                        };
                        if (snapshot.Title is null || snapshot.Title.Length > 256 || snapshot.OriginalPath?.Length > 32768)
                            throw new InvalidDataException("Recovery metadata exceeds its limits.");
                        int textBytes = Utf8.GetByteCount(snapshot.Text);
                        if (totalTextBytes + textBytes > maximumTotalTextBytes)
                        {
                            warnings.Add("The recovery memory limit was reached; additional drafts remain on disk.");
                            return new(entries.OrderBy(e => e.Snapshot.SavedUtc).ToArray(), warnings);
                        }
                        totalTextBytes += textBytes;
                        entries.Add(new(path, snapshot with { Preferences = snapshot.Preferences.Normalize() }));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
                    { warnings.Add($"Preserved unreadable recovery draft {Path.GetFileName(path)}: {ex.Message}"); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warnings.Add($"Could not inspect recovery session {Path.GetFileName(directory)}: {ex.Message}"); }
            finally { lease?.Dispose(); }
        }
        return new(entries.OrderBy(e => e.Snapshot.SavedUtc).ToArray(), warnings);
    }

    /// <summary>Remove an old checkpoint only after successfully transferring it to a new journal.</summary>
    public static void Acknowledge(string rootDirectory, RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string root = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(entry.SnapshotFile);
        if (!path.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || !string.Equals(Path.GetFileName(path), entry.Snapshot.DocumentId.ToString("N") + ".json", StringComparison.Ordinal))
            throw new ArgumentException("The recovery entry does not belong to this directory.", nameof(entry));
        string directory = Path.GetDirectoryName(path)!;
        if (!string.Equals(Path.GetDirectoryName(directory)?.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || !Guid.TryParseExact(Path.GetFileName(directory), "N", out _) || new DirectoryInfo(directory).LinkTarget is not null)
            throw new ArgumentException("The recovery entry is not in an owned session directory.", nameof(entry));
        File.Delete(path);
    }

    private static string HashText(string text) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(text))).ToLowerInvariant();

    public void Dispose()
    {
        if (_disposed) return;
        _lease.Dispose();
        _disposed = true;
        try
        {
            if (!Directory.EnumerateFiles(SessionDirectory, "*.json").Any())
            {
                File.Delete(Path.Combine(SessionDirectory, "session.lock"));
                Directory.Delete(SessionDirectory);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
