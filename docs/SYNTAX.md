# Syntax highlighting

`LikeEdit.Syntax` supplies the same lexical highlighters to the terminal application
and the Windows Forms editor. Highlighting never modifies source text. Token offsets
and lengths use UTF-16, matching C# string indexing and the editor's document model.

The built-in token categories are plain text, keywords, built-in types, strings,
numbers, comments, directives, operators, identifiers, tags, attributes, and
punctuation. The Windows control's theme maps these categories to display colors.

## Built-in languages

| Language | Detection examples | Supported lexical features |
| --- | --- | --- |
| C | `.c`, `.h` | Keywords, common types, numbers, character/string escapes, line/block comments, preprocessing lines, backslash-continued strings. |
| C++ | `.cpp`, `.cc`, `.hpp`, `.hxx` | C features, C++ keywords/types, prefixed strings, custom-delimiter raw strings. |
| C# | `.cs`, `.csx` | Keywords/types, escaped identifiers, ordinary/verbatim/interpolated strings, multiline raw strings with variable quote counts, comments, preprocessing lines. |
| Python | `.py`, `.pyw`, `.pyi` | Keywords/types, comments, decorators, string prefixes, single/triple quoted strings, interpolation-aware f-string boundaries. |
| JavaScript | `.js`, `.mjs`, `.cjs`, `.jsx` | Keywords/types, comments, strings, multiline template literals, common regular-expression literal contexts. |
| TypeScript | `.ts`, `.tsx`, `.mts`, `.cts` | JavaScript features plus TypeScript keywords and built-in type names. |
| JSON / JSONC | `.json`, `.jsonc`, `.jsonl` | Property names, strings, numbers, literals, line/block comments. The lexer intentionally accepts comments for the whole family. |
| Shell | `.sh`, `.bash`, `.zsh`, `.ksh`, `.bashrc` | Keywords, variables, contextual hash comments, multiline quoted strings and here-documents, including tab-stripped `<<-` terminators. |
| HTML | `.html`, `.htm` | Tag names, attributes, quoted attribute values, entities, multiline comments, CDATA. |
| XML | `.xml`, `.xaml`, `.csproj`, `.props`, `.targets`, `.resx`, `.svg`, `.config` | HTML lexer features, including tag/attribute state across physical lines. |
| CSS | `.css`, `.scss`, `.less` | Comments, strings, declarations, directives, selector markers, common hexadecimal color forms and keywords. |
| Rust | `.rs` | Keywords/types, nested comments, ordinary/raw/byte strings, raw-string hash delimiters, character literals and lifetimes. |
| Go | `.go` | Keywords/types, comments, interpreted strings, multiline backtick raw strings. |
| Java | `.java` | Keywords/types, comments, quoted strings and multiline text blocks. |
| SQL | `.sql` | Case-insensitive keywords/types, line/nested block comments, doubled quotes, bracket identifiers, dollar-quoted strings. |
| Markdown | `.md`, `.markdown` | ATX headings, inline code, common markup punctuation and fenced code regions. |
| PowerShell | `.ps1`, `.psm1`, `.psd1` | Keywords, variables, hash/block comments, backtick escapes, quoted and here strings. |
| YAML | `.yaml`, `.yml` | Keys, common literals, comments, quotes, anchors, aliases and indentation-based block scalar regions. |
| INI | `.ini`, `.cfg`, `.editorconfig` | Sections, property names, comments, quotes, numbers and common Boolean values. |
| Plain text | Unknown extension or explicit selection | Text with no lexical classification. |

Detection is case-insensitive for extensions. A host can override automatic detection
by selecting a language or assigning a custom `ISyntaxHighlighter`.

## State and cache behavior

Each physical line receives an immutable `LexicalState` representing the previous
line's ending state. A multiline comment, raw string, markup attribute, here-document,
or code fence carries state into the following line. Closing a construct allows
normal highlighting to resume later on the same line.

Each editor owns a `SyntaxCache`. The cache subscribes to that document's change
event, retains the valid prefix before the first changed line, and discards the
remaining cached tokens and states. A subsequent render recomputes only as far as
the requested line. Editing an opening or closing delimiter therefore updates all
affected downstream lines without contaminating another editor's state.

The cache is designed for the UI/editor thread. Dispose it when its document is
closed so its event subscription is removed. A highlighter itself contains language
configuration, with document state passed explicitly to `HighlightLine`.

## Custom highlighter

```csharp
using LikeEdit.Syntax;

public sealed class LogHighlighter : ISyntaxHighlighter
{
    public string Name => "Application log";

    public HighlightResult HighlightLine(string text, LexicalState previousState)
    {
        SyntaxKind kind = text.StartsWith("ERROR", StringComparison.Ordinal)
            ? SyntaxKind.Keyword
            : SyntaxKind.Plain;
        IReadOnlyList<SyntaxToken> tokens = text.Length == 0
            ? Array.Empty<SyntaxToken>()
            : new[] { new SyntaxToken(0, text.Length, kind) };
        return new HighlightResult(tokens, default);
    }
}
```

Return sorted, non-overlapping tokens whose positive lengths fit within the input
line. Unclassified gaps are allowed for custom highlighters; the renderer uses the
plain-text color there. Built-in highlighters return complete line coverage. The
cache validates custom token bounds before making tokens available for rendering.

## Scope and limits

This is lexical highlighting. It does not compile source, resolve symbols, offer
IntelliSense, diagnose syntax/type errors, or dim inactive preprocessing branches.
Type coloring covers known built-in/common type names, not semantic type resolution.
Unknown extensions remain editable with plain-text rendering.

Interpolated strings and template literals are colored as string tokens, including
their embedded expressions. Ordinary nested quotes/braces in those expressions are
recognized to preserve the outer boundary. Deeply nested interpolations, multiline
inner strings/comments, and complex raw-string expressions can require a
language-specific parser for exact classification. JavaScript's distinction between
division and a regular-expression literal uses lexical context and is not a complete
JavaScript parser.

HTML/XML do not automatically switch to JavaScript or CSS inside embedded script/style
blocks. JSX/TSX use their JavaScript/TypeScript lexer without an embedded markup
parser. Markdown fenced content is uniformly colored as code/string content, without
dispatching to the fence's named language. SCSS/Less use CSS lexical rules. YAML,
SQL, shell, and configuration languages have dialect differences; these highlighters
cover the constructs listed above, rather than validating every dialect. Shell
here-documents support one pending delimiter per physical command line. INI detection
does not imply TOML grammar support.

After an early edit in a large file, requesting a distant line must recompute the
intervening lexical state. The cache does not currently stop at a state-convergence
boundary. This preserves correctness and simple ownership at the cost of additional
work for unusually large files.

## Regression coverage

The package's portable test executable checks the original language set, additional
highlighters, UTF-16 token bounds and full coverage, multiline-state transitions,
raw quote widths, nested comments, interpolation boundaries, per-document cache
isolation, edits to multiline delimiters, disposal, and invalid custom tokens.
A deterministic randomized test processes 8,000 line/state combinations across
all 20 built-in language choices.
