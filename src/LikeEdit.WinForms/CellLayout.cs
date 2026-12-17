using System.Globalization;
using System.Text;

namespace LikeEdit.WinForms;

// The model uses UTF-16 offsets; this adapter maps grapheme clusters to display cells.
internal static class CellLayout
{
    internal readonly record struct Cell(int Start, int Length, int Column, int Width, string Text);

    public static IEnumerable<Cell> Enumerate(string line, int tabSize)
    {
        int column = 0;
        var elements = StringInfo.GetTextElementEnumerator(line);
        while (elements.MoveNext())
        {
            int start = elements.ElementIndex;
            string text = elements.GetTextElement();
            int width;
            if (text == "\t") { width = tabSize - column % tabSize; text = ""; }
            else
            {
                Rune first = Rune.GetRuneAt(text, 0);
                int n = first.Value;
                var category = Rune.GetUnicodeCategory(first);
                if (category is UnicodeCategory.Control or UnicodeCategory.Format)
                { text = "·"; width = 1; }
                else { width = IsWide(n) || IsEmojiCluster(text) ? 2 : 1; }
            }
            yield return new Cell(start, elements.GetTextElement().Length, column, width, text);
            column += width;
        }
    }

    public static int VisualColumn(string line, int utf16Column, int tabSize)
    {
        int end = 0;
        foreach (var cell in Enumerate(line, tabSize))
        {
            if (cell.Start >= utf16Column) return cell.Column;
            end = cell.Column + cell.Width;
        }
        return end;
    }

    public static int TextColumn(string line, int visualColumn, int tabSize)
    {
        foreach (var cell in Enumerate(line, tabSize))
            if (visualColumn < cell.Column + cell.Width)
                return visualColumn - cell.Column < cell.Width / 2.0 ? cell.Start : cell.Start + cell.Length;
        return line.Length;
    }

    private static bool IsEmojiCluster(string cluster)
    {
        int regionalIndicators = 0;
        foreach (Rune rune in cluster.EnumerateRunes())
        {
            if (rune.Value is 0xfe0f or 0x20e3) return true;
            if (rune.Value is >= 0x1f1e6 and <= 0x1f1ff) regionalIndicators++;
        }
        return regionalIndicators >= 2;
    }

    private static bool IsWide(int c) => c >= 0x1100 &&
        (c <= 0x115f || c == 0x2329 || c == 0x232a ||
         (c >= 0x2e80 && c <= 0xa4cf && c != 0x303f) ||
         (c >= 0xac00 && c <= 0xd7a3) || (c >= 0xf900 && c <= 0xfaff) ||
         (c >= 0xfe10 && c <= 0xfe19) || (c >= 0xfe30 && c <= 0xfe6f) ||
         (c >= 0xff00 && c <= 0xff60) || (c >= 0xffe0 && c <= 0xffe6) ||
         (c >= 0x1f300 && c <= 0x1faff) || (c >= 0x20000 && c <= 0x3fffd));
}
