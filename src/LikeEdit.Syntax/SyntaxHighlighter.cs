namespace LikeEdit.Syntax;

public static class SyntaxHighlighter
{
    public static ISyntaxHighlighter Create(SyntaxLanguage language) =>
        Enum.IsDefined(language) ? new BuiltInHighlighter(language) : throw new ArgumentOutOfRangeException(nameof(language));
}

internal sealed class BuiltInHighlighter : ISyntaxHighlighter
{
    private readonly SyntaxLanguage _language;
    private readonly HashSet<string> _keywords;
    private readonly HashSet<string> _types;

    public BuiltInHighlighter(SyntaxLanguage language)
    {
        _language = language;
        StringComparer comparer = language is SyntaxLanguage.Sql or SyntaxLanguage.PowerShell or SyntaxLanguage.Css
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        _keywords = new HashSet<string>(Words.Keywords(language).Split(' ', StringSplitOptions.RemoveEmptyEntries), comparer);
        _types = new HashSet<string>(Words.Types(language).Split(' ', StringSplitOptions.RemoveEmptyEntries), comparer);
    }

    public string Name => SyntaxLanguages.DisplayName(_language);

    public HighlightResult HighlightLine(string text, LexicalState state)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_language == SyntaxLanguage.PlainText)
            return new HighlightResult(text.Length == 0 ? Array.Empty<SyntaxToken>() : new[] { new SyntaxToken(0, text.Length, SyntaxKind.Plain) }, default);
        if (_language is SyntaxLanguage.Html or SyntaxLanguage.Xml) return HighlightMarkup(text, state);
        if (_language == SyntaxLanguage.Markdown) return HighlightMarkdown(text, state);

        var tokens = new TokenBuilder();
        int i = 0;
        LexicalState? deferred = null;
        if (state.Mode == LexicalMode.HereDocument)
        {
            string candidate = (state.Options & StringOptions.StripLeadingTabs) != 0 ? text.TrimStart('\t') : text;
            bool closes = _language == SyntaxLanguage.PowerShell ? candidate.StartsWith(state.Delimiter!, StringComparison.Ordinal)
                : candidate == state.Delimiter;
            tokens.Add(0, text.Length, SyntaxKind.String);
            return new HighlightResult(tokens.Finish(), closes ? default : state);
        }
        if (state.Mode == LexicalMode.IndentedBlock)
        {
            int indent = CountIndent(text);
            if (string.IsNullOrWhiteSpace(text) || indent > state.Depth)
            {
                tokens.Add(0, text.Length, SyntaxKind.String);
                return new HighlightResult(tokens.Finish(), state);
            }
            state = default;
        }

        while (i < text.Length)
        {
            int start = i;
            if (state.Mode == LexicalMode.BlockComment)
            {
                ScanBlockComment(text, ref i, ref state);
                tokens.Add(start, i, SyntaxKind.Comment);
                continue;
            }
            if (state.Mode is LexicalMode.String or LexicalMode.RawString)
            {
                ScanString(text, ref i, ref state);
                tokens.Add(start, i, SyntaxKind.String);
                continue;
            }
            char ch = text[i];
            if (char.IsWhiteSpace(ch))
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                tokens.Add(start, i, SyntaxKind.Plain);
                continue;
            }

            if (IsLineComment(text, i))
            {
                tokens.Add(i, text.Length, SyntaxKind.Comment);
                i = text.Length;
                break;
            }
            string? blockOpen = null, blockClose = null;
            if (HasSlashComments && Starts(text, i, "/*")) { blockOpen = "/*"; blockClose = "*/"; }
            else if (_language == SyntaxLanguage.PowerShell && Starts(text, i, "<#")) { blockOpen = "<#"; blockClose = "#>"; }
            if (blockOpen is not null)
            {
                state = new LexicalState(LexicalMode.BlockComment, blockClose, 1, OpeningDelimiter: blockOpen);
                i += blockOpen.Length;
                ScanBlockComment(text, ref i, ref state);
                tokens.Add(start, i, SyntaxKind.Comment);
                continue;
            }

            if ((_language is SyntaxLanguage.C or SyntaxLanguage.Cpp or SyntaxLanguage.CSharp) && ch == '#' && IsFirstNonspace(text, i))
            {
                tokens.Add(i, text.Length, SyntaxKind.Directive);
                i = text.Length;
                break;
            }
            if (_language == SyntaxLanguage.Ini && ch == '[' && IsFirstNonspace(text, i))
            {
                int close = text.IndexOf(']', i + 1);
                i = close < 0 ? text.Length : close + 1;
                tokens.Add(start, i, SyntaxKind.Directive);
                continue;
            }

            if (_language == SyntaxLanguage.Shell && TryHereDocument(text, i, out int end, out LexicalState here))
            {
                i = end;
                deferred = here;
                tokens.Add(start, i, SyntaxKind.Directive);
                continue;
            }
            if (_language == SyntaxLanguage.PowerShell && ch == '@' && i + 1 < text.Length && text[i + 1] is '\'' or '"' && string.IsNullOrWhiteSpace(text[(i + 2)..]))
            {
                deferred = new LexicalState(LexicalMode.HereDocument, $"{text[i + 1]}@");
                tokens.Add(i, text.Length, SyntaxKind.String);
                i = text.Length;
                break;
            }

            if (TryStartString(text, i, out int contentStart, out LexicalState nextState))
            {
                i = contentStart;
                state = nextState;
                ScanString(text, ref i, ref state);
                SyntaxKind kind = _language == SyntaxLanguage.Json && state.Mode == LexicalMode.Normal && NextNonspace(text, i) == ':'
                    ? SyntaxKind.Attribute : SyntaxKind.String;
                tokens.Add(start, i, kind);
                continue;
            }
            if ((_language is SyntaxLanguage.JavaScript or SyntaxLanguage.TypeScript) && ch == '/' && CanStartRegex(text, i) && TryRegex(text, i, out end))
            {
                i = end;
                tokens.Add(start, i, SyntaxKind.String);
                continue;
            }
            if (_language == SyntaxLanguage.Sql && ch == '[')
            {
                i++;
                while (i < text.Length)
                {
                    if (text[i++] != ']') continue;
                    if (i < text.Length && text[i] == ']') { i++; continue; }
                    break;
                }
                tokens.Add(start, i, SyntaxKind.Identifier);
                continue;
            }

            if (_language == SyntaxLanguage.Yaml && (ch is '|' or '>') && (IsFirstNonspace(text, i) || PreviousNonspace(text, i) == ':'))
            {
                i++;
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] is '+' or '-')) i++;
                deferred = new LexicalState(LexicalMode.IndentedBlock, Depth: CountIndent(text));
                tokens.Add(start, i, SyntaxKind.Directive);
                continue;
            }
            if ((_language == SyntaxLanguage.Css && ch is '#' or '.') || (_language == SyntaxLanguage.Yaml && ch is '&' or '*'))
            {
                i++;
                while (i < text.Length && (IsName(text[i]) || text[i] == '-')) i++;
                bool hex = ch == '#' && i - start is 4 or 5 or 7 or 9 && text.AsSpan(start + 1, i - start - 1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
                tokens.Add(start, i, hex ? SyntaxKind.Number : SyntaxKind.Directive);
                continue;
            }
            if ((_language is SyntaxLanguage.Python or SyntaxLanguage.Css) && ch == '@')
            {
                i++;
                while (i < text.Length && (IsName(text[i]) || text[i] is '.' or '-')) i++;
                tokens.Add(start, i, SyntaxKind.Directive);
                continue;
            }
            if ((_language is SyntaxLanguage.Shell or SyntaxLanguage.PowerShell) && ch == '$')
            {
                i++;
                if (i < text.Length && text[i] == '{')
                {
                    i++;
                    while (i < text.Length && text[i] != '}') i++;
                    if (i < text.Length) i++;
                }
                else if (i < text.Length && "?@*#$!-_0123456789".Contains(text[i])) i++;
                else while (i < text.Length && (IsName(text[i]) || text[i] == ':')) i++;
                tokens.Add(start, i, SyntaxKind.Identifier);
                continue;
            }
            if (char.IsDigit(ch) || ch == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1]))
            {
                i = ScanNumber(text, i);
                tokens.Add(start, i, SyntaxKind.Number);
                continue;
            }
            bool escapedIdentifier = _language == SyntaxLanguage.CSharp && ch == '@' && i + 1 < text.Length && IsNameStart(text[i + 1]);
            bool lifetime = _language == SyntaxLanguage.Rust && ch == '\'' && i + 1 < text.Length && IsNameStart(text[i + 1]);
            if (IsNameStart(ch) || escapedIdentifier || lifetime)
            {
                i++;
                while (i < text.Length && (IsName(text[i]) || (_language is SyntaxLanguage.Css or SyntaxLanguage.Yaml or SyntaxLanguage.Ini or SyntaxLanguage.PowerShell) && text[i] == '-')) i++;
                string word = text[start..i];
                SyntaxKind kind = _types.Contains(word) ? SyntaxKind.Type : _keywords.Contains(word) ? SyntaxKind.Keyword : SyntaxKind.Identifier;
                if (escapedIdentifier) kind = SyntaxKind.Identifier;
                if (_language is SyntaxLanguage.Yaml or SyntaxLanguage.Css && NextNonspace(text, i) == ':') kind = SyntaxKind.Attribute;
                if (_language == SyntaxLanguage.Ini && NextNonspace(text, i) == '=') kind = SyntaxKind.Attribute;
                tokens.Add(start, i, kind);
                continue;
            }
            i++;
            tokens.Add(start, i, "=+-*/%&|!<>^~?:".Contains(ch) ? SyntaxKind.Operator
                : "()[]{};,".Contains(ch) ? SyntaxKind.Punctuation : SyntaxKind.Plain);
        }
        // A blank line still ends an ordinary unterminated, non-continuing string.
        if (text.Length == 0 && state.Mode == LexicalMode.String && (state.Options & StringOptions.Multiline) == 0)
            state = default;
        return new HighlightResult(tokens.Finish(), deferred ?? state);
    }

    private bool HasSlashComments => _language is SyntaxLanguage.C or SyntaxLanguage.Cpp or SyntaxLanguage.CSharp or
        SyntaxLanguage.JavaScript or SyntaxLanguage.TypeScript or SyntaxLanguage.Json or SyntaxLanguage.Css or
        SyntaxLanguage.Rust or SyntaxLanguage.Go or SyntaxLanguage.Java or SyntaxLanguage.Sql;

    private bool IsLineComment(string text, int i)
    {
        if (HasSlashComments && _language != SyntaxLanguage.Sql && Starts(text, i, "//")) return true;
        if (_language == SyntaxLanguage.Sql && Starts(text, i, "--")) return true;
        if (_language == SyntaxLanguage.Ini && text[i] is ';' or '#') return true;
        if (_language is SyntaxLanguage.Python or SyntaxLanguage.PowerShell && text[i] == '#') return true;
        return _language is SyntaxLanguage.Shell or SyntaxLanguage.Yaml && text[i] == '#'
            && (i == 0 || char.IsWhiteSpace(text[i - 1]) || ";|&({".Contains(text[i - 1]));
    }

    private void ScanBlockComment(string text, ref int i, ref LexicalState state)
    {
        string close = state.Delimiter ?? "*/";
        string open = state.OpeningDelimiter ?? "/*";
        int depth = Math.Max(1, state.Depth);
        bool nested = _language is SyntaxLanguage.Rust or SyntaxLanguage.Sql or SyntaxLanguage.PowerShell;
        while (i < text.Length)
        {
            if (Starts(text, i, close))
            {
                i += close.Length;
                if (--depth == 0) { state = default; return; }
            }
            else if (nested && Starts(text, i, open)) { depth++; i += open.Length; }
            else i++;
        }
        state = state with { Depth = depth };
    }

    private static void ScanString(string text, ref int i, ref LexicalState state)
    {
        string delimiter = state.Delimiter ?? "\"";
        if (delimiter.Length == 0) { state = default; return; }
        if (state.Mode == LexicalMode.RawString)
        {
            int close = text.IndexOf(delimiter, i, StringComparison.Ordinal);
            if (close < 0) { i = text.Length; return; }
            i = close + delimiter.Length;
            state = state.InMarkupTag ? new LexicalState(LexicalMode.MarkupTag) : default;
            return;
        }
        StringOptions options = state.Options;
        int interpolation = state.InterpolationDepth;
        while (i < text.Length)
        {
            bool escape = (options & StringOptions.BackslashEscapes) != 0 && text[i] == '\\'
                || (options & StringOptions.BacktickEscapes) != 0 && text[i] == '`';
            if (escape) { i += i + 1 < text.Length ? 2 : 1; continue; }
            if ((options & StringOptions.Interpolated) != 0)
            {
                if (interpolation > 0)
                {
                    if (text[i] is '\'' or '"' or '`') { SkipInnerString(text, ref i); continue; }
                    if (text[i] == '{') interpolation++;
                    if (text[i] == '}') interpolation--;
                    i++;
                    continue;
                }
                bool dollar = (options & StringOptions.DollarInterpolation) != 0;
                if (dollar && Starts(text, i, "${")) { i += 2; interpolation = 1; continue; }
                if (!dollar && text[i] == '{')
                {
                    if (i + 1 < text.Length && text[i + 1] == '{') { i += 2; continue; }
                    i++; interpolation = 1; continue;
                }
            }
            if (Starts(text, i, delimiter))
            {
                i += delimiter.Length;
                if ((options & StringOptions.DoubledDelimiter) != 0 && Starts(text, i, delimiter)) { i += delimiter.Length; continue; }
                state = state.InMarkupTag ? new LexicalState(LexicalMode.MarkupTag) : default;
                return;
            }
            i++;
        }
        bool continuation = (options & StringOptions.ContinueWithBackslash) != 0 && HasOddTrailingBackslashes(text);
        state = (options & StringOptions.Multiline) != 0 || continuation
            ? state with { InterpolationDepth = interpolation }
            : state.InMarkupTag ? new LexicalState(LexicalMode.MarkupTag) : default;
    }

    private bool TryStartString(string text, int start, out int contentStart, out LexicalState state)
    {
        contentStart = start;
        state = default;
        int i = start;
        StringOptions options = StringOptions.BackslashEscapes;
        if (_language == SyntaxLanguage.Sql && text[i] == '$')
        {
            int end = i + 1;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
            if (end < text.Length && text[end] == '$')
            {
                string delimiter = text[i..(end + 1)];
                state = new LexicalState(LexicalMode.RawString, delimiter);
                contentStart = end + 1;
                return true;
            }
        }
        if (_language == SyntaxLanguage.CSharp)
        {
            bool verbatim = false, interpolated = false;
            if (text[i] == '@')
            {
                verbatim = true; i++;
                if (i < text.Length && text[i] == '$') { interpolated = true; i++; }
            }
            else if (text[i] == '$')
            {
                interpolated = true;
                while (i < text.Length && text[i] == '$') i++;
                if (i < text.Length && text[i] == '@') { verbatim = true; i++; }
            }
            if (i >= text.Length || text[i] is not ('"' or '\'')) return false;
            if (i > start && text[i] != '"') return false;
            int quotes = CountRun(text, i, '"');
            if (!verbatim && quotes >= 3)
            {
                state = new LexicalState(LexicalMode.RawString, new string('"', quotes));
                contentStart = i + quotes;
                return true;
            }
            options = verbatim ? StringOptions.DoubledDelimiter | StringOptions.Multiline : StringOptions.BackslashEscapes;
            if (interpolated) options |= StringOptions.Interpolated;
        }
        else if (_language == SyntaxLanguage.Python)
        {
            if (IsNameStart(text[i]))
            {
                int end = i;
                while (end < text.Length && end - i < 2 && "rRbBuUfF".Contains(text[end])) end++;
                if (end == i || end >= text.Length || text[end] is not ('\'' or '"')) return false;
                if (text.AsSpan(i, end - i).IndexOfAny('f', 'F') >= 0) options |= StringOptions.Interpolated;
                i = end;
            }
            if (text[i] is not ('\'' or '"')) return false;
            int run = CountRun(text, i, text[i]);
            if (run >= 3)
            {
                state = new LexicalState(LexicalMode.String, new string(text[i], 3), Options: options | StringOptions.Multiline);
                contentStart = i + 3;
                return true;
            }
            options |= StringOptions.ContinueWithBackslash;
        }
        else if (_language == SyntaxLanguage.Cpp && TryCppRaw(text, start, out contentStart, out state)) return true;
        else if (_language == SyntaxLanguage.Rust)
        {
            int raw = i;
            if (text[raw] == 'b' && raw + 1 < text.Length) raw++;
            if (text[raw] == 'r')
            {
                raw++;
                int hashes = 0;
                while (raw < text.Length && text[raw] == '#') { raw++; hashes++; }
                if (raw < text.Length && text[raw] == '"')
                {
                    state = new LexicalState(LexicalMode.RawString, "\"" + new string('#', hashes));
                    contentStart = raw + 1;
                    return true;
                }
            }
            if (text[i] == 'b' && i + 1 < text.Length && text[i + 1] is '\'' or '"') i++;
            if (text[i] == '\'' && !IsRustCharLiteral(text, i)) return false;
            options |= StringOptions.Multiline;
        }

        if (_language is SyntaxLanguage.C or SyntaxLanguage.Cpp)
        {
            if (Starts(text, i, "u8") && i + 2 < text.Length && text[i + 2] is '\'' or '"') i += 2;
            else if (text[i] is 'u' or 'U' or 'L' && i + 1 < text.Length && text[i + 1] is '\'' or '"') i++;
            options |= StringOptions.ContinueWithBackslash;
        }
        if (i >= text.Length) return false;
        char quote = text[i];
        bool backtick = quote == '`' && _language is SyntaxLanguage.JavaScript or SyntaxLanguage.TypeScript or SyntaxLanguage.Go or SyntaxLanguage.Shell or SyntaxLanguage.Sql;
        if (quote is not ('\'' or '"') && !backtick) return false;
        if (_language == SyntaxLanguage.Json && quote != '"') return false;
        if (_language == SyntaxLanguage.Java && quote == '"' && CountRun(text, i, quote) >= 3)
        {
            state = new LexicalState(LexicalMode.String, "\"\"\"", Options: StringOptions.BackslashEscapes | StringOptions.Multiline);
            contentStart = i + 3;
            return true;
        }
        if (_language == SyntaxLanguage.Go && quote == '`')
        {
            state = new LexicalState(LexicalMode.RawString, "`");
            contentStart = i + 1;
            return true;
        }
        if (_language is SyntaxLanguage.JavaScript or SyntaxLanguage.TypeScript)
        {
            options |= StringOptions.ContinueWithBackslash;
            if (quote == '`') options |= StringOptions.Multiline | StringOptions.Interpolated | StringOptions.DollarInterpolation;
        }
        if (_language == SyntaxLanguage.Sql) options = StringOptions.DoubledDelimiter | StringOptions.Multiline;
        if (_language == SyntaxLanguage.Shell) options = StringOptions.Multiline | (quote == '\'' ? StringOptions.None : StringOptions.BackslashEscapes);
        if (_language == SyntaxLanguage.PowerShell) options = StringOptions.Multiline | StringOptions.DoubledDelimiter | (quote == '"' ? StringOptions.BacktickEscapes : StringOptions.None);
        if (_language == SyntaxLanguage.Yaml) options = StringOptions.Multiline | (quote == '\'' ? StringOptions.DoubledDelimiter : StringOptions.BackslashEscapes);
        state = new LexicalState(LexicalMode.String, quote.ToString(), Options: options);
        contentStart = i + 1;
        return true;
    }

    private static bool TryCppRaw(string text, int start, out int contentStart, out LexicalState state)
    {
        contentStart = start;
        state = default;
        int i = start;
        if (Starts(text, i, "u8R\"")) i += 2;
        else if (i + 2 < text.Length && text[i] is 'u' or 'U' or 'L' && Starts(text, i + 1, "R\"")) i++;
        if (!Starts(text, i, "R\"")) return false;
        i += 2;
        int delimiterStart = i;
        while (i < text.Length && i - delimiterStart <= 16 && text[i] != '(')
        {
            if (char.IsWhiteSpace(text[i]) || text[i] is ')' or '\\') return false;
            i++;
        }
        if (i >= text.Length || i - delimiterStart > 16 || text[i] != '(') return false;
        state = new LexicalState(LexicalMode.RawString, ")" + text[delimiterStart..i] + "\"");
        contentStart = i + 1;
        return true;
    }

    private static bool IsRustCharLiteral(string text, int start)
    {
        int i = start + 1;
        if (i >= text.Length) return false;
        if (text[i] == '\\')
        {
            i++;
            if (i >= text.Length) return false;
            if (text[i] == 'u' && i + 1 < text.Length && text[i + 1] == '{')
            {
                i += 2;
                while (i < text.Length && text[i] != '}') i++;
                if (i < text.Length) i++;
            }
            else if (text[i] == 'x') i = Math.Min(text.Length, i + 3);
            else i++;
        }
        else i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
        return i < text.Length && text[i] == '\'';
    }

    private static void SkipInnerString(string text, ref int i)
    {
        char quote = text[i++];
        while (i < text.Length)
        {
            if (text[i] == '\\') { i += i + 1 < text.Length ? 2 : 1; continue; }
            if (text[i++] == quote) return;
        }
    }

    private static bool TryHereDocument(string text, int start, out int end, out LexicalState state)
    {
        end = start;
        state = default;
        if (!Starts(text, start, "<<") || Starts(text, start, "<<<")) return false;
        int i = start + 2;
        bool tabs = i < text.Length && text[i] == '-';
        if (tabs) i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length) return false;
        char quote = text[i] is '\'' or '"' ? text[i++] : '\0';
        int begin = i;
        if (quote != '\0') { while (i < text.Length && text[i] != quote) i++; }
        else { while (i < text.Length && IsName(text[i])) i++; }
        if (i == begin || quote != '\0' && (i == text.Length || text[i] != quote)) return false;
        string delimiter = text[begin..i];
        if (quote != '\0') i++;
        state = new LexicalState(LexicalMode.HereDocument, delimiter, Options: tabs ? StringOptions.StripLeadingTabs : StringOptions.None);
        end = i;
        return true;
    }

    private static int ScanNumber(string text, int i)
    {
        int start = i;
        if (i + 1 < text.Length && text[i] == '0' && text[i + 1] is 'x' or 'X' or 'b' or 'B' or 'o' or 'O')
        {
            i += 2;
            while (i < text.Length && (char.IsAsciiHexDigit(text[i]) || text[i] == '_')) i++;
        }
        else
        {
            while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '_')) i++;
            if (i < text.Length && text[i] == '.' && (i + 1 == text.Length || text[i + 1] != '.'))
            {
                i++;
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '_')) i++;
            }
            if (i < text.Length && text[i] is 'e' or 'E')
            {
                int exponent = i + 1;
                if (exponent < text.Length && text[exponent] is '+' or '-') exponent++;
                if (exponent < text.Length && char.IsDigit(text[exponent]))
                {
                    i = exponent + 1;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '_')) i++;
                }
            }
        }
        while (i < text.Length && "uUlLfFdDmMnN".Contains(text[i])) i++;
        return Math.Max(start + 1, i);
    }

    private static bool CanStartRegex(string text, int index)
    {
        char previous = PreviousNonspace(text, index);
        if (previous == '\0' || "=([{,:;!&|?".Contains(previous)) return true;
        int end = index;
        while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
        int start = end;
        while (start > 0 && IsName(text[start - 1])) start--;
        return text[start..end] is "return" or "throw" or "case" or "yield";
    }

    private static bool TryRegex(string text, int start, out int end)
    {
        end = start;
        int i = start + 1;
        bool characterClass = false;
        while (i < text.Length)
        {
            char c = text[i++];
            if (c == '\\') { if (i < text.Length) i++; continue; }
            if (c == '[') characterClass = true;
            else if (c == ']') characterClass = false;
            else if (c == '/' && !characterClass)
            {
                while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
                end = i;
                return true;
            }
        }
        return false;
    }

    private static bool Starts(string text, int index, string value) => text.AsSpan(index).StartsWith(value, StringComparison.Ordinal);
    private static bool IsNameStart(char c) => char.IsLetter(c) || c is '_' or '$' || char.IsSurrogate(c);
    private static bool IsName(char c) => IsNameStart(c) || char.IsDigit(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;
    private static bool IsFirstNonspace(string text, int index) { for (int j = 0; j < index; j++) if (!char.IsWhiteSpace(text[j])) return false; return true; }
    private static char NextNonspace(string text, int i) { while (i < text.Length && char.IsWhiteSpace(text[i])) i++; return i < text.Length ? text[i] : '\0'; }
    private static char PreviousNonspace(string text, int i) { while (--i >= 0) if (!char.IsWhiteSpace(text[i])) return text[i]; return '\0'; }
    private static int CountRun(string text, int i, char value) { int start = i; while (i < text.Length && text[i] == value) i++; return i - start; }
    private static int CountIndent(string text) { int i = 0; while (i < text.Length && text[i] is ' ' or '\t') i++; return i; }
    private static bool HasOddTrailingBackslashes(string text) { int i = text.Length; while (i > 0 && text[i - 1] == '\\') i--; return (text.Length - i) % 2 == 1; }

    private static HighlightResult HighlightMarkup(string text, LexicalState state)
    {
        var tokens = new TokenBuilder();
        int i = 0;
        while (i < text.Length)
        {
            int start = i;
            if (state.Mode is LexicalMode.MarkupComment or LexicalMode.CData)
            {
                string end = state.Mode == LexicalMode.MarkupComment ? "-->" : "]]>";
                int found = text.IndexOf(end, i, StringComparison.Ordinal);
                SyntaxKind kind = state.Mode == LexicalMode.MarkupComment ? SyntaxKind.Comment : SyntaxKind.String;
                i = found < 0 ? text.Length : found + end.Length;
                tokens.Add(start, i, kind);
                if (found >= 0) state = default;
                continue;
            }
            if (state.Mode == LexicalMode.String)
            {
                ScanString(text, ref i, ref state);
                tokens.Add(start, i, SyntaxKind.String);
                continue;
            }
            if (state.Mode == LexicalMode.MarkupTag)
            {
                if (text[i] == '>' || Starts(text, i, "/>") || Starts(text, i, "?>"))
                {
                    i += text[i] == '>' ? 1 : 2;
                    tokens.Add(start, i, SyntaxKind.Punctuation);
                    state = default;
                }
                else if (text[i] is '\'' or '"')
                {
                    state = new LexicalState(LexicalMode.String, text[i++].ToString(), Options: StringOptions.Multiline, InMarkupTag: true);
                    ScanString(text, ref i, ref state);
                    tokens.Add(start, i, SyntaxKind.String);
                }
                else if (char.IsWhiteSpace(text[i]))
                {
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    tokens.Add(start, i, SyntaxKind.Plain);
                }
                else if (text[i] == '=') { i++; tokens.Add(start, i, SyntaxKind.Operator); }
                else
                {
                    i++;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && !"=/>?'\"".Contains(text[i])) i++;
                    tokens.Add(start, i, SyntaxKind.Attribute);
                }
                continue;
            }
            if (Starts(text, i, "<!--"))
            {
                state = new LexicalState(LexicalMode.MarkupComment);
                i += 4;
                int close = text.IndexOf("-->", i, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 3;
                tokens.Add(start, i, SyntaxKind.Comment);
                if (close >= 0) state = default;
            }
            else if (Starts(text, i, "<![CDATA["))
            {
                state = new LexicalState(LexicalMode.CData);
                i += 9;
                int close = text.IndexOf("]]>", i, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 3;
                tokens.Add(start, i, SyntaxKind.String);
                if (close >= 0) state = default;
            }
            else if (text[i] == '<' && i + 1 < text.Length && (IsNameStart(text[i + 1]) || "/!?".Contains(text[i + 1])))
            {
                i++;
                if (i < text.Length && "/!?".Contains(text[i])) i++;
                tokens.Add(start, i, SyntaxKind.Punctuation);
                start = i;
                while (i < text.Length && (IsName(text[i]) || text[i] is ':' or '-' or '.')) i++;
                tokens.Add(start, i, SyntaxKind.Tag);
                state = new LexicalState(LexicalMode.MarkupTag);
            }
            else if (text[i] == '&')
            {
                int end = text.IndexOf(';', i + 1);
                if (end >= 0 && end - i <= 32 && !text.AsSpan(i, end - i).Contains(' '))
                { i = end + 1; tokens.Add(start, i, SyntaxKind.Directive); }
                else { i++; tokens.Add(start, i, SyntaxKind.Plain); }
            }
            else { i++; tokens.Add(start, i, SyntaxKind.Plain); }
        }
        return new HighlightResult(tokens.Finish(), state);
    }

    private static HighlightResult HighlightMarkdown(string text, LexicalState state)
    {
        var tokens = new TokenBuilder();
        int indent = CountIndent(text);
        if (state.Mode == LexicalMode.MarkdownFence)
        {
            char fence = state.Delimiter is { Length: > 0 } ? state.Delimiter[0] : '`';
            int run = CountRun(text, indent, fence);
            bool closes = indent <= 3 && run >= state.Depth && string.IsNullOrWhiteSpace(text[(indent + run)..]);
            tokens.Add(0, text.Length, closes ? SyntaxKind.Directive : SyntaxKind.String);
            return new HighlightResult(tokens.Finish(), closes ? default : state);
        }
        if (indent <= 3 && indent < text.Length && text[indent] is '`' or '~')
        {
            int run = CountRun(text, indent, text[indent]);
            if (run >= 3)
            {
                tokens.Add(0, text.Length, SyntaxKind.Directive);
                return new HighlightResult(tokens.Finish(), new LexicalState(LexicalMode.MarkdownFence, text[indent].ToString(), run));
            }
        }
        if (indent <= 3 && indent < text.Length && text[indent] == '#' && CountRun(text, indent, '#') <= 6)
        {
            int end = indent + CountRun(text, indent, '#');
            if (end == text.Length || char.IsWhiteSpace(text[end]))
            {
                tokens.Add(0, text.Length, SyntaxKind.Tag);
                return new HighlightResult(tokens.Finish(), default);
            }
        }
        for (int i = 0; i < text.Length;)
        {
            int start = i;
            if (text[i] == '\\' && i + 1 < text.Length) { i += 2; tokens.Add(start, i, SyntaxKind.Plain); }
            else if (text[i] == '`')
            {
                int count = CountRun(text, i, '`');
                string delimiter = new('`', count);
                i += count;
                int close = text.IndexOf(delimiter, i, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + count;
                tokens.Add(start, i, SyntaxKind.String);
            }
            else if ("*_>![]()".Contains(text[i])) { i++; tokens.Add(start, i, SyntaxKind.Operator); }
            else { i++; tokens.Add(start, i, SyntaxKind.Plain); }
        }
        return new HighlightResult(tokens.Finish(), default);
    }
}
