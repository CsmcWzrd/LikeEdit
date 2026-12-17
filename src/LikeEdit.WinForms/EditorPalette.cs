using LikeEdit.Syntax;

namespace LikeEdit.WinForms;

/// <summary>Colors used by one editor. Replace the palette to change a control's theme.</summary>
public sealed record EditorPalette
{
    public Color Background { get; init; } = Color.FromArgb(25, 29, 38);
    public Color Foreground { get; init; } = Color.FromArgb(224, 229, 239);
    public Color Gutter { get; init; } = Color.FromArgb(21, 25, 33);
    public Color LineNumber { get; init; } = Color.FromArgb(112, 128, 149);
    public Color CurrentLine { get; init; } = Color.FromArgb(33, 40, 52);
    public Color Selection { get; init; } = Color.FromArgb(57, 76, 111);
    public Color SelectionForeground { get; init; } = Color.White;
    public Color StatusBackground { get; init; } = Color.FromArgb(34, 44, 60);
    public Color StatusForeground { get; init; } = Color.FromArgb(223, 231, 244);
    public Color Caret { get; init; } = Color.FromArgb(124, 193, 239);
    public Color Keyword { get; init; } = Color.FromArgb(197, 160, 242);
    public Color Type { get; init; } = Color.FromArgb(104, 199, 205);
    public Color String { get; init; } = Color.FromArgb(235, 191, 128);
    public Color Number { get; init; } = Color.FromArgb(143, 201, 223);
    public Color Comment { get; init; } = Color.FromArgb(123, 151, 172);
    public Color Directive { get; init; } = Color.FromArgb(227, 153, 184);
    public Color Operator { get; init; } = Color.FromArgb(191, 207, 228);
    public Color Tag { get; init; } = Color.FromArgb(133, 184, 236);
    public Color Attribute { get; init; } = Color.FromArgb(203, 184, 238);

    public Color For(SyntaxKind kind) => kind switch
    {
        SyntaxKind.Keyword => Keyword, SyntaxKind.Type => Type,
        SyntaxKind.String => String, SyntaxKind.Number => Number,
        SyntaxKind.Comment => Comment, SyntaxKind.Directive => Directive,
        SyntaxKind.Operator or SyntaxKind.Punctuation => Operator,
        SyntaxKind.Tag => Tag, SyntaxKind.Attribute => Attribute,
        _ => Foreground
    };

    public static EditorPalette Dark => new();
    public static EditorPalette Light => new()
    {
        Background = Color.FromArgb(250, 251, 254), Foreground = Color.FromArgb(31, 42, 58),
        Gutter = Color.FromArgb(239, 242, 247), LineNumber = Color.FromArgb(113, 126, 143),
        CurrentLine = Color.FromArgb(238, 244, 253), Selection = Color.FromArgb(202, 222, 248),
        SelectionForeground = Color.FromArgb(31, 42, 58),
        StatusBackground = Color.FromArgb(225, 234, 246), StatusForeground = Color.FromArgb(35, 51, 73),
        Caret = Color.FromArgb(29, 94, 164), Keyword = Color.FromArgb(113, 55, 159),
        Type = Color.FromArgb(0, 116, 122), String = Color.FromArgb(142, 81, 27),
        Number = Color.FromArgb(35, 99, 149), Comment = Color.FromArgb(99, 122, 145),
        Directive = Color.FromArgb(159, 61, 106), Operator = Color.FromArgb(64, 83, 113),
        Tag = Color.FromArgb(27, 101, 173), Attribute = Color.FromArgb(115, 71, 160)
    };

    /// <summary>Uses current Windows colors, including active system high-contrast settings.</summary>
    public static EditorPalette System => new()
    {
        Background = SystemColors.Window, Foreground = SystemColors.WindowText,
        Gutter = SystemColors.Control, LineNumber = SystemColors.ControlText,
        CurrentLine = SystemColors.ControlLight, Selection = SystemColors.Highlight, SelectionForeground = SystemColors.HighlightText,
        StatusBackground = SystemColors.Control, StatusForeground = SystemColors.ControlText,
        Caret = SystemColors.WindowText, Keyword = SystemColors.WindowText,
        Type = SystemColors.WindowText, String = SystemColors.WindowText,
        Number = SystemColors.WindowText, Comment = SystemColors.GrayText,
        Directive = SystemColors.WindowText, Operator = SystemColors.WindowText,
        Tag = SystemColors.WindowText, Attribute = SystemColors.WindowText
    };

    public static EditorPalette HighContrast => SystemInformation.HighContrast ? System : new()
    {
        Background = Color.Black, Foreground = Color.White, Gutter = Color.Black,
        LineNumber = Color.White, CurrentLine = Color.FromArgb(32, 32, 32),
        Selection = Color.FromArgb(0, 64, 160), StatusBackground = Color.Black,
        StatusForeground = Color.White, Caret = Color.Yellow, Keyword = Color.Yellow,
        Type = Color.Cyan, String = Color.White, Number = Color.Cyan,
        Comment = Color.Silver, Directive = Color.Yellow, Operator = Color.White,
        Tag = Color.Yellow, Attribute = Color.Cyan
    };

}
