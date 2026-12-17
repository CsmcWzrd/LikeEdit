using System.Security.Cryptography;
using System.Text;

namespace LikeEdit.Core;

/// <summary>Editable, line-oriented Unicode document. Use one session per independently editable document.</summary>
public sealed class TextDocument
{
    public const long MaximumFileBytes = 128L * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly List<string> _lines;
    private string? _cachedText;
    private long _stateId;
    private long _nextStateId;
    private long _savedStateId;
    private byte[]? _savedFingerprint;
    private string _newLine = Environment.NewLine;
    private TextFileFormat _fileFormat = TextFileFormat.Utf8;
    private string _savedNewLine;
    private TextFileFormat _savedFileFormat = TextFileFormat.Utf8;
    private bool _explicitlyModified;

    public TextDocument(string text = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        ValidateText(text);
        _newLine = DetectNewLine(text);
        _savedNewLine = _newLine;
        _cachedText = NormalizeNewLines(text);
        _lines = new(_cachedText.Split('\n'));
    }

    public int LineCount => _lines.Count;
    public string GetLine(int line) => _lines[line];
    public string Text => _cachedText ??= string.Join('\n', _lines);
    public string? FilePath { get; private set; }
    /// <summary>
    /// Uppercase hexadecimal SHA-256 of the raw bytes last loaded or successfully saved,
    /// including their BOM and line endings. Null until a disk version is associated with
    /// this document. Edits and MarkSaved do not change this identity; the getter performs no I/O.
    /// </summary>
    public string? SavedFileFingerprint => _savedFingerprint is null ? null : Convert.ToHexString(_savedFingerprint);
    public string DisplayName => FilePath is null ? "Untitled" : Path.GetFileName(FilePath);
    public bool IsDirty => _explicitlyModified || _stateId != _savedStateId || _newLine != _savedNewLine || _fileFormat != _savedFileFormat;
    public long Revision { get; private set; }
    internal long StateId => _stateId;
    public string NewLine
    {
        get => _newLine;
        set
        {
            if (value != "\n" && value != "\r\n" && value != "\r") throw new ArgumentException("Use LF, CRLF, or CR line endings.", nameof(value));
            if (_newLine == value) return;
            _newLine = value;
            Changed?.Invoke(this, new(0, DocumentChangeKind.Format));
        }
    }
    public TextFileFormat FileFormat
    {
        get => _fileFormat;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (_fileFormat == value) return;
            _fileFormat = value;
            Changed?.Invoke(this, new(0, DocumentChangeKind.Format));
        }
    }
    /// <summary>Compatibility shorthand for a UTF-8 BOM. Setting true selects UTF-8 with BOM;
    /// setting false removes a UTF-8 BOM and leaves other encodings unchanged.</summary>
    public bool HasUtf8Bom
    {
        get => _fileFormat.Encoding == TextFileEncoding.Utf8 && _fileFormat.EmitByteOrderMark;
        set
        {
            if (value) FileFormat = TextFileFormat.Utf8Bom;
            else if (_fileFormat.Encoding == TextFileEncoding.Utf8) FileFormat = TextFileFormat.Utf8;
        }
    }
    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>Opens BOM-marked Unicode automatically, otherwise strict UTF-8.</summary>
    public static TextDocument Load(string path) => Load(path, null);

    /// <summary>An explicit format selects decoding for unmarked files; a matching BOM's actual
    /// presence is preserved. A null format uses automatic BOM detection and strict UTF-8.</summary>
    public static TextDocument Load(string path, TextFileFormat? explicitFormat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Path.GetFullPath(path);
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > MaximumFileBytes) throw new IOException("LikeEdit accepts text files up to 128 MiB.");
            if (stream.Length > int.MaxValue) throw new IOException("The file is too large.");
            bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new IOException("The file changed while being read. Open it again.");
        }
        var (format, preambleLength) = TextFileFormat.Detect(bytes, explicitFormat);
        string content = format.CreateEncoding().GetString(bytes, preambleLength, bytes.Length - preambleLength);
        ValidateText(content);
        return new TextDocument(content)
        {
            FilePath = path,
            _fileFormat = format,
            _savedFileFormat = format,
            _savedFingerprint = SHA256.HashData(bytes)
        };
    }

    /// <summary>Writes a same-directory temporary file, rechecks the original, then atomically replaces it.
    /// External-change checking is optimistic; it is not an OS-wide compare-and-swap against arbitrary writers.</summary>
    public void Save(string? path = null)
    {
        string destination = Path.GetFullPath(path ?? FilePath ?? throw new InvalidOperationException("Choose a filename before saving."));
        RejectSymbolicLink(destination);
        bool samePath = FilePath is not null && string.Equals(destination, FilePath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        bool existed = File.Exists(destination);
        byte[]? expectedFingerprint = null;
        if (samePath && _savedFingerprint is not null)
        {
            if (!existed) throw new IOException("The file was removed outside LikeEdit. Save to a different filename or reopen it.");
            expectedFingerprint = _savedFingerprint;
            VerifyUnchanged(destination, expectedFingerprint);
        }
        else if (existed)
        {
            // Save As may overwrite a host-approved destination, but changes made while preparing
            // the temporary file must not be silently overwritten either.
            using var original = OpenForFingerprint(destination);
            expectedFingerprint = SHA256.HashData(original);
        }
        if (existed && (File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0)
            throw new UnauthorizedAccessException("The destination file is read-only.");
        string output = NewLine == "\n" ? Text : Text.Replace("\n", NewLine, StringComparison.Ordinal);
        var encoding = _fileFormat.CreateEncoding();
        byte[] preamble = encoding.GetPreamble();
        // Strict GetByteCount validates a conversion before a temporary file is created or
        // any destination bytes are changed. ASCII never silently replaces characters.
        long byteCount = (long)encoding.GetByteCount(output) + preamble.Length;
        if (byteCount > MaximumFileBytes) throw new IOException("LikeEdit accepts text files up to 128 MiB.");
        byte[] content = encoding.GetBytes(output);
        string directory = Path.GetDirectoryName(destination) ?? Directory.GetCurrentDirectory();
        string temporary = Path.Combine(directory, "." + Path.GetFileName(destination) + ".likeedit-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            byte[] writtenFingerprint;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                if (preamble.Length != 0)
                {
                    stream.Write(preamble);
                    hash.AppendData(preamble);
                }
                stream.Write(content);
                hash.AppendData(content);
                stream.Flush(true);
                writtenFingerprint = hash.GetHashAndReset();
            }
            // The first comparison protects ordinary external edits. The second narrows the
            // write-preparation race; File.Move without overwrite protects a newly created path.
            RejectSymbolicLink(destination);
            if (existed)
            {
                VerifyUnchanged(destination, expectedFingerprint!);
                if ((File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException("The destination file became read-only.");
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(destination));
                try { File.Replace(temporary, destination, null); }
                catch (PlatformNotSupportedException) { File.Move(temporary, destination, true); }
            }
            else File.Move(temporary, destination);
            FilePath = destination;
            // Use the bytes actually committed, not a reread that might already contain another
            // writer's change. A subsequent save will then still detect that external change.
            _savedFingerprint = writtenFingerprint;
            MarkSaved();
        }
        finally
        {
            // Cleanup must not mask the original save failure; an unremovable temp file is harmless
            // to the source document and can be removed by its owner later.
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void RejectSymbolicLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
            throw new IOException("Saving through a symbolic link is not supported. Choose the actual target file with Save As.");
    }
    private static FileStream OpenForFingerprint(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    private static void VerifyUnchanged(string path, ReadOnlySpan<byte> expected)
    {
        if (!File.Exists(path)) throw new IOException("The file was removed outside LikeEdit. Save to a different filename or reopen it.");
        using var original = OpenForFingerprint(path);
        if (!SHA256.HashData(original).AsSpan().SequenceEqual(expected))
            throw new IOException("The file changed outside LikeEdit. Reopen it or save to a different filename.");
    }

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReplaceInternal(new(new(0, 0), End), text);
    }

    public void MarkSaved()
    {
        _explicitlyModified = false;
        _savedStateId = _stateId;
        _savedNewLine = _newLine;
        _savedFileFormat = _fileFormat;
        Changed?.Invoke(this, new(0, DocumentChangeKind.SavePoint));
    }

    /// <summary>Marks an initialized or recovered draft unsaved without modifying text or its undo journal.
    /// The explicit dirty marker is cleared only by MarkSaved or a successful Save.</summary>
    public void MarkModified()
    {
        if (_explicitlyModified) return;
        _explicitlyModified = true;
        Changed?.Invoke(this, new(0, DocumentChangeKind.SavePoint));
    }

    public TextPosition End => new(LineCount - 1, _lines[^1].Length);
    public TextPosition Clamp(TextPosition position)
    {
        int line = Math.Clamp(position.Line, 0, LineCount - 1);
        return new(line, TextNavigation.ClampToBoundary(_lines[line], position.Column));
    }
    public int ToOffset(TextPosition position)
    {
        position = Clamp(position);
        int result = position.Column;
        for (int row = 0; row < position.Line; row++) result += _lines[row].Length + 1;
        return result;
    }
    public TextPosition FromOffset(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        for (int row = 0; row < LineCount; row++)
        {
            if (offset <= _lines[row].Length) return Clamp(new(row, offset));
            offset -= _lines[row].Length + 1;
        }
        return End;
    }
    public string GetText(TextRange range) => GetTextRaw(new(Clamp(range.Start), Clamp(range.End)));
    private TextPosition ClampRaw(TextPosition position)
    {
        int line = Math.Clamp(position.Line, 0, LineCount - 1);
        return new(line, Math.Clamp(position.Column, 0, _lines[line].Length));
    }
    private string GetTextRaw(TextRange range)
    {
        range = new TextRange(ClampRaw(range.Start), ClampRaw(range.End)).Normalized;
        if (range.Start.Line == range.End.Line)
            return _lines[range.Start.Line][range.Start.Column..range.End.Column];
        var result = new StringBuilder();
        result.Append(_lines[range.Start.Line].AsSpan(range.Start.Column));
        for (int row = range.Start.Line + 1; row < range.End.Line; row++) result.Append('\n').Append(_lines[row]);
        result.Append('\n').Append(_lines[range.End.Line].AsSpan(0, range.End.Column));
        return result.ToString();
    }

    internal TextPosition ReplaceInternal(TextRange range, string inserted, long? restoredState = null)
    {
        ArgumentNullException.ThrowIfNull(inserted);
        ValidateText(inserted);
        inserted = NormalizeNewLines(inserted);
        // Journal ranges can lie inside a newly formed grapheme (for example after inserting a combining mark).
        // Preserve exact UTF-16 offsets here; public interactive positions are still clamped to grapheme boundaries.
        range = new TextRange(ClampRaw(range.Start), ClampRaw(range.End)).Normalized;
        if (GetTextRaw(range) == inserted) return Advance(range.Start, inserted);
        string prefix = _lines[range.Start.Line][..range.Start.Column];
        string suffix = _lines[range.End.Line][range.End.Column..];
        string[] replacement = inserted.Split('\n');
        replacement[0] = prefix + replacement[0];
        replacement[^1] += suffix;
        _lines.RemoveRange(range.Start.Line, range.End.Line - range.Start.Line + 1);
        _lines.InsertRange(range.Start.Line, replacement);
        _cachedText = null;
        RaiseChanged(range.Start.Line, restoredState);
        return Advance(range.Start, inserted);
    }

    internal static TextPosition Advance(TextPosition start, string text)
    {
        int count = 0, last = -1;
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') { count++; last = i; }
        return count == 0 ? new(start.Line, start.Column + text.Length) : new(start.Line + count, text.Length - last - 1);
    }
    internal static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    private void RaiseChanged(int first, long? restoredState = null)
    {
        _stateId = restoredState ?? ++_nextStateId;
        Revision++;
        Changed?.Invoke(this, new(first));
    }
    internal static void ValidateText(string text)
    {
        if (text.IndexOf('\0') >= 0) throw new ArgumentException("NUL-containing data is not supported as text.", nameof(text));
        // Strict encoder rejects lone surrogates before they can reach a file or the undo journal.
        _ = StrictUtf8.GetByteCount(text);
    }
    private static string DetectNewLine(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; } else cr++; }
            else if (text[i] == '\n') lf++;
        }
        if (crlf == 0 && lf == 0 && cr == 0) return Environment.NewLine;
        if (crlf >= lf && crlf >= cr) return "\r\n";
        return lf >= cr ? "\n" : "\r";
    }
}
