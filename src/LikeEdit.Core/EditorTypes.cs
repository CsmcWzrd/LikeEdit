using System.Globalization;

namespace LikeEdit.Core;

/// <summary>A zero-based line and UTF-16 column. Interactive caret positions are grapheme boundaries.</summary>
public readonly record struct TextPosition(int Line, int Column) : IComparable<TextPosition>
{
    public int CompareTo(TextPosition other) => Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);
    public static bool operator <(TextPosition a, TextPosition b) => a.CompareTo(b) < 0;
    public static bool operator >(TextPosition a, TextPosition b) => a.CompareTo(b) > 0;
    public static bool operator <=(TextPosition a, TextPosition b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TextPosition a, TextPosition b) => a.CompareTo(b) >= 0;
}

public readonly record struct TextRange(TextPosition Start, TextPosition End)
{
    public bool IsEmpty => Start == End;
    public TextRange Normalized => Start <= End ? this : new(End, Start);
}

public enum DocumentChangeKind { Content, Format, SavePoint }

public sealed class DocumentChangedEventArgs(int firstChangedLine, DocumentChangeKind kind = DocumentChangeKind.Content) : EventArgs
{
    public int FirstChangedLine { get; } = firstChangedLine;
    /// <summary>Only Content changes invalidate lexical and text-layout caches.</summary>
    public DocumentChangeKind Kind { get; } = kind;
}

public enum EditorMode { Command, Insert, CommandLine, Search }
public enum EditorKey { None, Left, Right, Up, Down, Home, End, PageUp, PageDown, Enter, Backspace, Delete, Tab, Escape }
[Flags]
public enum EditorModifiers { None = 0, Shift = 1, Control = 2, Alt = 4 }
public enum HostCommand { Save, SaveAs, Open, New, Close, Quit, NextBuffer, PreviousBuffer, Buffers, Help, ToggleLineNumbers, SaveAndQuit }
public sealed class HostCommandEventArgs(HostCommand command, string? argument = null, bool force = false) : EventArgs
{
    public HostCommand Command { get; } = command;
    public string? Argument { get; } = argument;
    public bool Force { get; } = force;
}

/// <summary>UTF-16 offsets at Unicode text-element boundaries; no process-wide state.</summary>
public static class TextNavigation
{
    public static int Previous(string text, int column)
    {
        column = Math.Clamp(column, 0, text.Length);
        if (column == 0) return 0;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int index = Array.BinarySearch(starts, column);
        return index >= 0 ? starts[Math.Max(0, index - 1)] : starts[Math.Max(0, ~index - 1)];
    }

    public static int Next(string text, int column)
    {
        column = Math.Clamp(column, 0, text.Length);
        if (column == text.Length) return column;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int index = Array.BinarySearch(starts, column);
        index = index >= 0 ? index + 1 : ~index;
        return index < starts.Length ? starts[index] : text.Length;
    }

    public static int ClampToBoundary(string text, int column)
    {
        column = Math.Clamp(column, 0, text.Length);
        if (column == 0 || column == text.Length) return column;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int index = Array.BinarySearch(starts, column);
        return index >= 0 ? column : starts[Math.Max(0, ~index - 1)];
    }
}
