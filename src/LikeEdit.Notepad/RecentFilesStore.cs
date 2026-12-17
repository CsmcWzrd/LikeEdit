using System.Text.Json;
using LikeEdit.Core;

namespace LikeEdit.Notepad;

internal static class RecentFilesStore
{
    internal const int MaximumHistoryCount = 8192;
    internal sealed record Entry(string Path, TextFileFormat? ReopenFormat = null, string? ContentHash = null);
    private sealed record StoredFormat(TextFileEncoding Encoding, bool EmitByteOrderMark, string? ContentHash = null);
    // Files and Version remain compatible with the original Version 1 recent-file document.
    // Formats is additive metadata; older documents omit it and older readers ignore it.
    private sealed record RecentDocument(int Version, string[] Files, Dictionary<string, StoredFormat?>? Formats = null);

    internal static IReadOnlyList<string> Load(string path, int maxCount = 20) =>
        LoadEntriesCore(path, maxCount, 1024 * 1024).Select(entry => entry.Path).ToArray();

    internal static IReadOnlyList<Entry> LoadEntries(string path, int maxCount = MaximumHistoryCount) =>
        LoadEntriesCore(path, maxCount, 16 * 1024 * 1024);

    private static IReadOnlyList<Entry> LoadEntriesCore(string path, int maxCount, int maximumBytes)
    {
        ValidateCount(maxCount);
        if (!File.Exists(path)) return Array.Empty<Entry>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > maximumBytes) throw new InvalidDataException($"The history file exceeds {maximumBytes / (1024 * 1024)} MiB.");
        var document = JsonSerializer.Deserialize<RecentDocument>(stream) ?? throw new InvalidDataException("Empty history.");
        if (document.Version != 1 || document.Files is null) throw new InvalidDataException("Unsupported history format.");
        StringComparer comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var formats = new Dictionary<string, (TextFileFormat Format, string Hash)>(comparer);
        if (document.Formats is not null)
        {
            foreach (var (name, stored) in document.Formats)
            {
                if (!ValidPath(name) || stored is null) throw new InvalidDataException("Invalid history encoding metadata.");
                var format = new TextFileFormat(stored.Encoding, stored.EmitByteOrderMark);
                try { format.Validate(); }
                catch (ArgumentException ex) { throw new InvalidDataException("Invalid history encoding metadata.", ex); }
                if (stored.ContentHash is not null && !ValidHash(stored.ContentHash))
                    throw new InvalidDataException("Invalid history content fingerprint.");
                // Older metadata without a content identity cannot safely force a decoder.
                if (stored.ContentHash is not null)
                    formats[Path.GetFullPath(name)] = (format, stored.ContentHash.ToUpperInvariant());
            }
        }
        return document.Files.Where(ValidPath).Select(Path.GetFullPath).Distinct(comparer).Take(maxCount)
            .Select(name => formats.TryGetValue(name, out var saved) ? new Entry(name, saved.Format, saved.Hash) : new Entry(name)).ToArray();
    }

    internal static void Save(string path, IEnumerable<string> files, int maxCount = 20)
    {
        ArgumentNullException.ThrowIfNull(files);
        ValidateCount(maxCount);
        SaveDocument(path, new RecentDocument(1, files.Take(maxCount).ToArray()), 1024 * 1024);
    }

    internal static void SaveEntries(string path, IEnumerable<Entry> entries, int maxCount = MaximumHistoryCount)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ValidateCount(maxCount);
        Entry[] selected = entries.Take(maxCount).ToArray();
        var formats = new Dictionary<string, StoredFormat?>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var entry in selected)
        {
            if (entry.ReopenFormat is not { } format) continue;
            format.Validate();
            if (entry.ContentHash is null || !ValidHash(entry.ContentHash))
                throw new ArgumentException("Remembered encodings require a valid content fingerprint.", nameof(entries));
            formats[entry.Path] = new(format.Encoding, format.EmitByteOrderMark, entry.ContentHash.ToUpperInvariant());
        }
        SaveDocument(path, new RecentDocument(1, selected.Select(entry => entry.Path).ToArray(), formats.Count == 0 ? null : formats), 16 * 1024 * 1024);
    }

    private static bool ValidPath(string? path) => !string.IsNullOrWhiteSpace(path) && path.Length <= 32768 && !path.Any(char.IsControl);
    private static bool ValidHash(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);

    private static void ValidateCount(int count)
    {
        if (count is < 1 or > MaximumHistoryCount) throw new ArgumentOutOfRangeException(nameof(count), "History limit must be between 1 and 8,192.");
    }

    private static void SaveDocument(string path, RecentDocument document, int maximumBytes)
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("History cannot be saved through a symbolic link.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(document);
        if (bytes.Length > maximumBytes) throw new IOException($"The history exceeds {maximumBytes / (1024 * 1024)} MiB.");
        string temporary = Path.Combine(directory, ".recent-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes); stream.Flush(true); }
            if (File.Exists(path))
            {
                try { File.Replace(temporary, path, null); }
                catch (PlatformNotSupportedException) { File.Move(temporary, path, true); }
            }
            else File.Move(temporary, path);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
