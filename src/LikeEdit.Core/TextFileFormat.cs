using System.Text;

namespace LikeEdit.Core;

/// <summary>Supported on-disk text encodings. The in-memory editor always uses Unicode strings.</summary>
public enum TextFileEncoding
{
    Ascii,
    Utf8,
    Utf16LittleEndian,
    Utf16BigEndian,
    Utf32LittleEndian,
    Utf32BigEndian
}

/// <summary>A strict encoding and its independently preserved byte-order-mark preference.</summary>
public sealed record TextFileFormat(TextFileEncoding Encoding, bool EmitByteOrderMark = false)
{
    public static TextFileFormat Ascii { get; } = new(TextFileEncoding.Ascii);
    public static TextFileFormat Utf8 { get; } = new(TextFileEncoding.Utf8);
    public static TextFileFormat Utf8Bom { get; } = new(TextFileEncoding.Utf8, true);
    public static TextFileFormat Utf16Le { get; } = new(TextFileEncoding.Utf16LittleEndian, true);
    public static TextFileFormat Utf16LeNoBom { get; } = new(TextFileEncoding.Utf16LittleEndian);
    public static TextFileFormat Utf16Be { get; } = new(TextFileEncoding.Utf16BigEndian, true);
    public static TextFileFormat Utf16BeNoBom { get; } = new(TextFileEncoding.Utf16BigEndian);
    public static TextFileFormat Utf32Le { get; } = new(TextFileEncoding.Utf32LittleEndian, true);
    public static TextFileFormat Utf32LeNoBom { get; } = new(TextFileEncoding.Utf32LittleEndian);
    public static TextFileFormat Utf32Be { get; } = new(TextFileEncoding.Utf32BigEndian, true);
    public static TextFileFormat Utf32BeNoBom { get; } = new(TextFileEncoding.Utf32BigEndian);

    /// <summary>Formats exposed by the application's encoding menus. The list is read-only.</summary>
    public static IReadOnlyList<TextFileFormat> All { get; } = Array.AsReadOnly(new[]
    {
        Ascii, Utf8, Utf8Bom, Utf16Le, Utf16LeNoBom, Utf16Be, Utf16BeNoBom,
        Utf32Le, Utf32LeNoBom, Utf32Be, Utf32BeNoBom
    });

    public string DisplayName => Encoding switch
    {
        TextFileEncoding.Ascii => "ASCII",
        TextFileEncoding.Utf8 => EmitByteOrderMark ? "UTF-8 with BOM" : "UTF-8",
        TextFileEncoding.Utf16LittleEndian => "UTF-16 LE" + (EmitByteOrderMark ? " with BOM" : " without BOM"),
        TextFileEncoding.Utf16BigEndian => "UTF-16 BE" + (EmitByteOrderMark ? " with BOM" : " without BOM"),
        TextFileEncoding.Utf32LittleEndian => "UTF-32 LE" + (EmitByteOrderMark ? " with BOM" : " without BOM"),
        TextFileEncoding.Utf32BigEndian => "UTF-32 BE" + (EmitByteOrderMark ? " with BOM" : " without BOM"),
        _ => throw new ArgumentOutOfRangeException(nameof(Encoding), "Unsupported text encoding.")
    };

    public void Validate()
    {
        if (!Enum.IsDefined(Encoding)) throw new ArgumentOutOfRangeException(nameof(Encoding), "Unsupported text encoding.");
        if (Encoding == TextFileEncoding.Ascii && EmitByteOrderMark)
            throw new ArgumentException("ASCII does not have a byte-order mark.", nameof(EmitByteOrderMark));
    }

    /// <summary>Returns a strict codec: malformed bytes and unrepresentable characters throw instead of being replaced.</summary>
    public System.Text.Encoding CreateEncoding()
    {
        Validate();
        return Encoding switch
        {
            TextFileEncoding.Ascii => System.Text.Encoding.GetEncoding(20127, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
            TextFileEncoding.Utf8 => new UTF8Encoding(EmitByteOrderMark, true),
            TextFileEncoding.Utf16LittleEndian => new UnicodeEncoding(false, EmitByteOrderMark, true),
            TextFileEncoding.Utf16BigEndian => new UnicodeEncoding(true, EmitByteOrderMark, true),
            TextFileEncoding.Utf32LittleEndian => new UTF32Encoding(false, EmitByteOrderMark, true),
            TextFileEncoding.Utf32BigEndian => new UTF32Encoding(true, EmitByteOrderMark, true),
            _ => throw new ArgumentOutOfRangeException(nameof(Encoding))
        };
    }

    public override string ToString() => DisplayName;

    internal static (TextFileFormat Format, int PreambleLength) Detect(ReadOnlySpan<byte> bytes, TextFileFormat? explicitFormat)
    {
        explicitFormat?.Validate();
        // UTF-32 LE shares the UTF-16 LE prefix; test four-byte signatures first.
        TextFileFormat? detected = null;
        int preambleLength = 0;
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe, 0x00, 0x00 })) { detected = Utf32Le; preambleLength = 4; }
        else if (bytes.StartsWith(new byte[] { 0x00, 0x00, 0xfe, 0xff })) { detected = Utf32Be; preambleLength = 4; }
        else if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) { detected = Utf8Bom; preambleLength = 3; }
        else if (bytes.StartsWith(new byte[] { 0xff, 0xfe })) { detected = Utf16Le; preambleLength = 2; }
        else if (bytes.StartsWith(new byte[] { 0xfe, 0xff })) { detected = Utf16Be; preambleLength = 2; }

        if (detected is not null)
        {
            if (explicitFormat is not null && explicitFormat.Encoding != detected.Encoding)
                throw new InvalidDataException($"The file's byte-order mark identifies {detected.DisplayName}, which conflicts with the selected {explicitFormat.DisplayName} encoding.");
            return (detected, preambleLength);
        }
        // ASCII bytes are also valid UTF-8. With no signature, do not guess a legacy code page
        // or infer UTF-16/32 from zero bytes; the caller can explicitly choose those formats.
        return (explicitFormat is null ? Utf8 : explicitFormat with { EmitByteOrderMark = false }, 0);
    }
}
