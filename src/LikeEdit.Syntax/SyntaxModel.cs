namespace LikeEdit.Syntax;

/// <summary>A lexical category. Positions and lengths are UTF-16 offsets in the source line.</summary>
public enum SyntaxKind { Plain, Keyword, Type, String, Number, Comment, Directive, Operator, Identifier, Tag, Attribute, Punctuation }

public readonly record struct SyntaxToken(int Start, int Length, SyntaxKind Kind);

public enum SyntaxLanguage
{
    PlainText, C, Cpp, CSharp, Python, JavaScript, TypeScript, Json, Shell,
    Html, Xml, Css, Rust, Go, Java, Sql, Markdown, PowerShell, Yaml, Ini
}

public enum LexicalMode { Normal, BlockComment, String, RawString, MarkupComment, CData, MarkupTag, MarkdownFence, HereDocument, IndentedBlock }

[Flags]
public enum StringOptions
{
    None = 0, BackslashEscapes = 1, DoubledDelimiter = 2, Multiline = 4,
    BacktickEscapes = 8, ContinueWithBackslash = 16, Interpolated = 32,
    DollarInterpolation = 64, StripLeadingTabs = 128
}

/// <summary>
/// Immutable state carried between physical lines. Built-in lexers keep no document state;
/// a host may provide its own ISyntaxHighlighter and use these fields for its grammar.
/// </summary>
public readonly record struct LexicalState(
    LexicalMode Mode = LexicalMode.Normal,
    string? Delimiter = null,
    int Depth = 0,
    StringOptions Options = StringOptions.None,
    bool InMarkupTag = false,
    int InterpolationDepth = 0,
    string? OpeningDelimiter = null);

public sealed record HighlightResult(IReadOnlyList<SyntaxToken> Tokens, LexicalState EndState);

public interface ISyntaxHighlighter
{
    string Name { get; }
    HighlightResult HighlightLine(string text, LexicalState state);
}

public static class SyntaxLanguages
{
    public static SyntaxLanguage Detect(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return SyntaxLanguage.PlainText;
        // Both separators are accepted even when a Windows path is inspected on Unix.
        string name = fileName.Replace('\\', '/').Split('/')[^1];
        if (name is ".bashrc" or ".bash_profile" or ".zshrc" or ".profile") return SyntaxLanguage.Shell;
        if (name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase)) return SyntaxLanguage.Shell;
        return Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".c" or ".h" => SyntaxLanguage.C,
            ".cpp" or ".cc" or ".cxx" or ".c++" or ".hpp" or ".hh" or ".hxx" or ".inl" => SyntaxLanguage.Cpp,
            ".cs" or ".csx" => SyntaxLanguage.CSharp,
            ".py" or ".pyw" or ".pyi" => SyntaxLanguage.Python,
            ".js" or ".jsx" or ".mjs" or ".cjs" => SyntaxLanguage.JavaScript,
            ".ts" or ".tsx" or ".mts" or ".cts" => SyntaxLanguage.TypeScript,
            ".json" or ".jsonc" or ".jsonl" => SyntaxLanguage.Json,
            ".sh" or ".bash" or ".zsh" or ".ksh" => SyntaxLanguage.Shell,
            ".html" or ".htm" => SyntaxLanguage.Html,
            ".xml" or ".xaml" or ".csproj" or ".props" or ".targets" or ".resx" or ".svg" or ".config" => SyntaxLanguage.Xml,
            ".css" or ".scss" or ".less" => SyntaxLanguage.Css,
            ".rs" => SyntaxLanguage.Rust,
            ".go" => SyntaxLanguage.Go,
            ".java" => SyntaxLanguage.Java,
            ".sql" => SyntaxLanguage.Sql,
            ".md" or ".markdown" => SyntaxLanguage.Markdown,
            ".ps1" or ".psm1" or ".psd1" => SyntaxLanguage.PowerShell,
            ".yaml" or ".yml" => SyntaxLanguage.Yaml,
            ".ini" or ".cfg" or ".editorconfig" => SyntaxLanguage.Ini,
            _ => SyntaxLanguage.PlainText
        };
    }

    public static string DisplayName(SyntaxLanguage language) => language switch
    {
        SyntaxLanguage.PlainText => "Plain text", SyntaxLanguage.Cpp => "C++",
        SyntaxLanguage.CSharp => "C#", SyntaxLanguage.JavaScript => "JavaScript",
        SyntaxLanguage.TypeScript => "TypeScript", SyntaxLanguage.Json => "JSON / JSONC",
        SyntaxLanguage.Html => "HTML", SyntaxLanguage.Xml => "XML", SyntaxLanguage.Css => "CSS",
        SyntaxLanguage.Sql => "SQL", SyntaxLanguage.PowerShell => "PowerShell",
        SyntaxLanguage.Yaml => "YAML", SyntaxLanguage.Ini => "INI", _ => language.ToString()
    };
}

internal sealed class TokenBuilder
{
    private readonly List<SyntaxToken> _tokens = new();
    public void Add(int start, int end, SyntaxKind kind)
    {
        if (end <= start) return;
        if (_tokens.Count > 0 && _tokens[^1].Kind == kind && _tokens[^1].Start + _tokens[^1].Length == start)
        {
            SyntaxToken previous = _tokens[^1];
            _tokens[^1] = previous with { Length = end - previous.Start };
        }
        else _tokens.Add(new SyntaxToken(start, end - start, kind));
    }
    public IReadOnlyList<SyntaxToken> Finish() => _tokens.AsReadOnly();
}
