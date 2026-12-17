using System.Text.Json;

namespace LikeEdit.Core;

/// <summary>Serializable settings for one editor; contains no document text or executable commands.</summary>
public sealed record EditorPreferences
{
    public string Theme { get; init; } = "Dark";
    public string FontFamily { get; init; } = "Consolas";
    public float FontSize { get; init; } = 11;
    public bool ShowLineNumbers { get; init; } = true;
    public bool HighlightCurrentLine { get; init; } = true;
    public bool ShowWhitespace { get; init; }
    public int TabSize { get; init; } = 4;
    public bool ReadOnly { get; init; }
    public bool AutoIndent { get; init; }
    public bool InsertSpacesForTab { get; init; }
    public bool ToolbarVisible { get; init; } = true;
    public bool ToolbarCollapsed { get; init; }
    public int ToolbarVerticalOffset { get; init; } = 8;
    public bool AutoDetectLanguage { get; init; } = true;
    public string Language { get; init; } = "PlainText";

    /// <summary>Bounds persisted values before applying them to native resources.</summary>
    public EditorPreferences Normalize() => this with
    {
        Theme = Theme?.ToUpperInvariant() switch
        {
            "DARK" => "Dark", "LIGHT" => "Light", "SYSTEM" => "System",
            "HIGHCONTRAST" => "HighContrast", "CUSTOM" => "Custom", _ => "Dark"
        },
        FontFamily = CleanName(FontFamily, 128, "Consolas"),
        FontSize = float.IsFinite(FontSize) ? Math.Clamp(FontSize, 6, 40) : 11,
        TabSize = Math.Clamp(TabSize, 1, 32),
        ToolbarVerticalOffset = Math.Clamp(ToolbarVerticalOffset, 0, 65536),
        Language = CleanName(Language, 64, "PlainText")
    };

    private static string CleanName(string? value, int maximum, string fallback) =>
        string.IsNullOrWhiteSpace(value) || value.Length > maximum || value.Any(char.IsControl) ? fallback : value.Trim();
}

public sealed record EditorPreferenceSet
{
    public const int CurrentFormatVersion = 1;
    public int FormatVersion { get; init; } = CurrentFormatVersion;
    public EditorPreferences Defaults { get; init; } = new();
    public bool RecoveryEnabled { get; init; } = true;
    public Dictionary<string, EditorPreferences> Documents { get; init; } = new();

    public EditorPreferenceSet Normalize()
    {
        var documents = new Dictionary<string, EditorPreferences>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (Documents is not null)
            foreach (var entry in Documents.TakeLast(200))
                if (!string.IsNullOrWhiteSpace(entry.Key) && entry.Key.Length <= 32768 && entry.Value is not null)
                    documents[entry.Key] = entry.Value.Normalize();
        return this with { Defaults = (Defaults ?? new EditorPreferences()).Normalize(), Documents = documents };
    }

    public EditorPreferences ForDocument(string? filePath)
    {
        if (filePath is not null && Documents.TryGetValue(Path.GetFullPath(filePath), out var settings)) return settings;
        return Defaults;
    }
}

public sealed record PreferencesLoadResult(EditorPreferenceSet Settings, string? Warning, bool CanWrite);

/// <summary>Bounded, atomic settings persistence. Unknown/corrupt formats are preserved until explicit reset.</summary>
public static class EditorPreferencesStore
{
    public const int MaximumFileBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, MaxDepth = 16 };

    public static PreferencesLoadResult Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path)) return new(new(), null, true);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaximumFileBytes) throw new InvalidDataException("The settings file exceeds its 1 MiB limit.");
            var settings = JsonSerializer.Deserialize<EditorPreferenceSet>(stream, JsonOptions) ?? throw new InvalidDataException("The settings file is empty.");
            if (settings.FormatVersion != EditorPreferenceSet.CurrentFormatVersion)
                return new(new(), "Settings belong to an unsupported format; the file has been preserved.", false);
            return new(settings.Normalize(), null, true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return new(new(), "Settings were not loaded; the existing file was preserved. " + ex.Message, false);
        }
    }

    public static void Save(string path, EditorPreferenceSet settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.FormatVersion != EditorPreferenceSet.CurrentFormatVersion) throw new ArgumentException("Unsupported settings format.", nameof(settings));
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(settings.Normalize(), JsonOptions);
        if (bytes.Length > MaximumFileBytes) throw new IOException("The settings file exceeds its 1 MiB limit.");
        AtomicLocalFile.Write(path, bytes);
    }
}

internal static class AtomicLocalFile
{
    internal static void Write(string path, ReadOnlySpan<byte> bytes)
    {
        string destination = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        if (new FileInfo(destination).LinkTarget is not null) throw new IOException("Atomic data files cannot be saved through symbolic links.");
        string temporary = Path.Combine(directory, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temporary, options)) { stream.Write(bytes); stream.Flush(true); }
            if (File.Exists(destination))
            {
                try { File.Replace(temporary, destination, null); }
                catch (PlatformNotSupportedException) { File.Move(temporary, destination, true); }
            }
            else File.Move(temporary, destination);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
