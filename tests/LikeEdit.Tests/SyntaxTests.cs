using LikeEdit.Core;
using LikeEdit.Syntax;

namespace LikeEdit.Tests;

public static class SyntaxTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Syntax / extension mapping", () =>
        {
            var files = new Dictionary<string, SyntaxLanguage>
            {
                ["a.c"] = SyntaxLanguage.C, ["a.h"] = SyntaxLanguage.C, ["a.hpp"] = SyntaxLanguage.Cpp,
                ["a.CS"] = SyntaxLanguage.CSharp, ["a.py"] = SyntaxLanguage.Python, ["a.mjs"] = SyntaxLanguage.JavaScript,
                ["a.tsx"] = SyntaxLanguage.TypeScript, ["a.jsonc"] = SyntaxLanguage.Json, ["a.sh"] = SyntaxLanguage.Shell,
                ["a.htm"] = SyntaxLanguage.Html, ["a.csproj"] = SyntaxLanguage.Xml, ["a.css"] = SyntaxLanguage.Css,
                ["a.rs"] = SyntaxLanguage.Rust, ["a.go"] = SyntaxLanguage.Go, ["a.java"] = SyntaxLanguage.Java,
                ["a.sql"] = SyntaxLanguage.Sql, ["a.md"] = SyntaxLanguage.Markdown, ["a.ps1"] = SyntaxLanguage.PowerShell,
                ["a.yml"] = SyntaxLanguage.Yaml, ["a.ini"] = SyntaxLanguage.Ini, ["C:\\work\\.bashrc"] = SyntaxLanguage.Shell,
                ["a.unknown"] = SyntaxLanguage.PlainText, ["untitled"] = SyntaxLanguage.PlainText
            };
            foreach (var pair in files) AssertEx.Equal(pair.Value, SyntaxLanguages.Detect(pair.Key), pair.Key);
            AssertEx.Equal(SyntaxLanguage.PlainText, SyntaxLanguages.Detect(null));
            AssertEx.Equal(SyntaxLanguage.PlainText, SyntaxLanguages.Detect(""));
        });
        var keywords = new Dictionary<SyntaxLanguage, string>
        {
            [SyntaxLanguage.C] = "return", [SyntaxLanguage.Cpp] = "constexpr", [SyntaxLanguage.CSharp] = "namespace",
            [SyntaxLanguage.Python] = "def", [SyntaxLanguage.JavaScript] = "const", [SyntaxLanguage.TypeScript] = "interface",
            [SyntaxLanguage.Json] = "true", [SyntaxLanguage.Shell] = "then", [SyntaxLanguage.Css] = "inherit",
            [SyntaxLanguage.Rust] = "fn", [SyntaxLanguage.Go] = "func", [SyntaxLanguage.Java] = "class",
            [SyntaxLanguage.Sql] = "SELECT", [SyntaxLanguage.PowerShell] = "function", [SyntaxLanguage.Yaml] = "false",
            [SyntaxLanguage.Ini] = "true"
        };
        foreach (var pair in keywords)
            test($"Syntax / {pair.Key} keyword", () => AssertEx.Equal(SyntaxKind.Keyword, KindAt(Lex(pair.Key, pair.Value), 0)));

        test("Syntax / C++ includes inherited C keywords", () => AssertEx.Equal(SyntaxKind.Keyword, KindAt(Lex(SyntaxLanguage.Cpp, "return"), 0)));
        test("Syntax / plain text stays plain", () => AssertEx.Equal(SyntaxKind.Plain, KindAt(Lex(SyntaxLanguage.PlainText, "/* \" class # <tag>"), 0)));
        test("Syntax / identifiers are not substring keywords", () => AssertEx.Equal(SyntaxKind.Identifier, KindAt(Lex(SyntaxLanguage.CSharp, "classroom"), 0)));
        test("Syntax / escaped C# keyword identifier", () => AssertEx.Equal(SyntaxKind.Identifier, KindAt(Lex(SyntaxLanguage.CSharp, "@class"), 1)));
        test("Syntax / C# built-in types", () => AssertEx.Equal(SyntaxKind.Type, KindAt(Lex(SyntaxLanguage.CSharp, "string"), 0)));
        test("Syntax / normal string escaped quotes", () =>
        {
            const string line = "\"a\\\"b\" + 3";
            HighlightResult result = Lex(SyntaxLanguage.CSharp, line);
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 4));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(result, 7));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / multiline block comment closes before code", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.CSharp);
            HighlightResult a = lexer.HighlightLine("/* begin", default);
            AssertEx.Equal(LexicalMode.BlockComment, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine("still comment */ int n = 3;", a.EndState);
            AssertEx.Equal(SyntaxKind.Comment, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Type, KindAt(b, 17));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / comment markers inside strings", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.CSharp, "\"/* still text */\" // comment");
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 1));
            AssertEx.Equal(SyntaxKind.Comment, KindAt(result, 19));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / nested Rust comments", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Rust);
            HighlightResult a = lexer.HighlightLine("/* outer /* nested", default);
            AssertEx.Equal(2, a.EndState.Depth);
            HighlightResult b = lexer.HighlightLine("*/ outer */ fn", a.EndState);
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(b, 12));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / C comments do not nest", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.C, "/* outer /* nested */ int");
            AssertEx.Equal(SyntaxKind.Type, KindAt(result, 22));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / C# multiline verbatim strings and doubled quotes", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.CSharp);
            HighlightResult a = lexer.HighlightLine("var s = @\"a\"\"b", default);
            AssertEx.Equal(LexicalMode.String, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine("continued\"; int", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Type, KindAt(b, 12));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / C# interpolated inner expression quotes", () =>
        {
            const string line = "$\"name={Get(\"x\")}\" + 3";
            HighlightResult result = Lex(SyntaxLanguage.CSharp, line);
            AssertEx.Equal(SyntaxKind.String, KindAt(result, line.IndexOf("x", StringComparison.Ordinal)));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(result, line.IndexOf('+')));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / C# raw delimiter width", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.CSharp);
            HighlightResult a = lexer.HighlightLine("var x = \"\"\"\"", default);
            AssertEx.Equal("\"\"\"\"", a.EndState.Delimiter);
            HighlightResult b = lexer.HighlightLine("triple \"\"\" is content", a.EndState);
            AssertEx.Equal(LexicalMode.RawString, b.EndState.Mode);
            HighlightResult c = lexer.HighlightLine("\"\"\"\"; int value;", b.EndState);
            AssertEx.Equal(SyntaxKind.Type, KindAt(c, 6));
            AssertEx.Equal(default(LexicalState), c.EndState);
        });
        test("Syntax / C# multiple-dollar raw string prefix", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.CSharp, "$$\"\"\"hello {{name}}\"\"\";");
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 0));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / C# broken normal string recovers next line", () => AssertEx.Equal(default(LexicalState), Lex(SyntaxLanguage.CSharp, "\"unterminated").EndState));
        test("Syntax / Python triple quotes", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Python);
            HighlightResult a = lexer.HighlightLine("r'''a", default);
            AssertEx.Equal(LexicalMode.String, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine("# not a comment''' + 1", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(b, 19));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / Python decorators", () => AssertEx.Equal(SyntaxKind.Directive, KindAt(Lex(SyntaxLanguage.Python, "@abc.decorator"), 2)));
        test("Syntax / C++ custom raw delimiter", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Cpp);
            HighlightResult a = lexer.HighlightLine("u8R\"tag(a", default);
            AssertEx.Equal(")tag\"", a.EndState.Delimiter);
            HighlightResult b = lexer.HighlightLine("b)tag\"; return;", a.EndState);
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(b, 8));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / Rust raw strings and lifetimes", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.Rust, "r##\"a\"#b\"## 'life 'x'");
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 7));
            AssertEx.Equal(SyntaxKind.Identifier, KindAt(result, 13));
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 19));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / Java text blocks", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Java);
            HighlightResult a = lexer.HighlightLine("\"\"\"", default);
            AssertEx.Equal(LexicalMode.String, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine("content\"\"\"; return;", a.EndState);
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(b, 12));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / Go raw string", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Go);
            HighlightResult a = lexer.HighlightLine("`raw " + '\\', default);
            HighlightResult b = lexer.HighlightLine("text` + 1", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(b, 6));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / JavaScript template literal multiline", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.JavaScript);
            HighlightResult a = lexer.HighlightLine("`hello ${get(\"name\")} ", default);
            HighlightResult b = lexer.HighlightLine("continued` + 1", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(b, 11));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / JavaScript regex character class and division", () =>
        {
            const string line = "const r = /[a/b]+/gi; x / 2;";
            HighlightResult result = Lex(SyntaxLanguage.JavaScript, line);
            AssertEx.Equal(SyntaxKind.String, KindAt(result, line.IndexOf("[", StringComparison.Ordinal)));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(result, line.LastIndexOf('/')));
        });
        test("Syntax / JSON property names and literals", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.Json, "{\"name\": \"value\", \"enabled\": true}");
            AssertEx.Equal(SyntaxKind.Attribute, KindAt(result, 2));
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 11));
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(result, 29));
        });
        test("Syntax / SQL escaped quotes and dollar strings", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.Sql, "'a''b' $tag$a ' b$tag$ SELECT");
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 3));
            AssertEx.Equal(SyntaxKind.String, KindAt(result, 14));
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(result, 23));
            AssertEx.Equal(default(LexicalState), result.EndState);
        });
        test("Syntax / HTML multiline comments", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Html);
            HighlightResult a = lexer.HighlightLine("<!-- hello", default);
            HighlightResult b = lexer.HighlightLine("--> <div class=\"x\">text</div>", a.EndState);
            AssertEx.Equal(SyntaxKind.Comment, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Tag, KindAt(b, 5));
            AssertEx.Equal(SyntaxKind.Attribute, KindAt(b, 10));
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 16));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / XML multiline tag attribute", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Xml);
            HighlightResult a = lexer.HighlightLine("<Node", default);
            AssertEx.Equal(LexicalMode.MarkupTag, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine(" Value=\"hello", a.EndState);
            AssertEx.Equal(SyntaxKind.Attribute, KindAt(b, 1));
            HighlightResult c = lexer.HighlightLine("world\" />", b.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(c, 0));
            AssertEx.Equal(default(LexicalState), c.EndState);
        });
        test("Syntax / XML CDATA excludes tags", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Xml);
            HighlightResult a = lexer.HighlightLine("<![CDATA[<not-a-tag>", default);
            HighlightResult b = lexer.HighlightLine("]]><real/>", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            AssertEx.Equal(SyntaxKind.Tag, KindAt(b, 4));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / shell quoted hash and heredoc", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Shell);
            HighlightResult a = lexer.HighlightLine("cat <<-'EOF'", default);
            AssertEx.Equal(LexicalMode.HereDocument, a.EndState.Mode);
            HighlightResult b = lexer.HighlightLine("# still string", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 0));
            HighlightResult c = lexer.HighlightLine("\tEOF", b.EndState);
            AssertEx.Equal(default(LexicalState), c.EndState);
            AssertEx.Equal(SyntaxKind.Identifier, KindAt(lexer.HighlightLine("foo#bar", default), 0));
        });
        test("Syntax / PowerShell here string and block comment", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.PowerShell);
            HighlightResult a = lexer.HighlightLine("@\"", default);
            HighlightResult b = lexer.HighlightLine("\"@", a.EndState);
            AssertEx.Equal(default(LexicalState), b.EndState);
            a = lexer.HighlightLine("<# begin", default);
            b = lexer.HighlightLine("#> function", a.EndState);
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(b, 3));
            AssertEx.Equal(default(LexicalState), b.EndState);
        });
        test("Syntax / YAML block scalar dedent", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Yaml);
            HighlightResult a = lexer.HighlightLine("message: |", default);
            HighlightResult b = lexer.HighlightLine("  # string content", a.EndState);
            AssertEx.Equal(SyntaxKind.String, KindAt(b, 2));
            HighlightResult c = lexer.HighlightLine("enabled: true", b.EndState);
            AssertEx.Equal(SyntaxKind.Attribute, KindAt(c, 0));
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(c, 9));
        });
        test("Syntax / Markdown fences require matching marker width", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.Markdown);
            HighlightResult a = lexer.HighlightLine("````csharp", default);
            HighlightResult b = lexer.HighlightLine("```", a.EndState);
            AssertEx.Equal(LexicalMode.MarkdownFence, b.EndState.Mode);
            HighlightResult c = lexer.HighlightLine("````", b.EndState);
            AssertEx.Equal(default(LexicalState), c.EndState);
            AssertEx.Equal(SyntaxKind.Tag, KindAt(lexer.HighlightLine("# Heading", default), 0));
        });
        test("Syntax / numeric exponents and operators remain separate", () =>
        {
            HighlightResult result = Lex(SyntaxLanguage.CSharp, "1e-3 + 10-2");
            AssertEx.Equal(SyntaxKind.Number, KindAt(result, 2));
            AssertEx.Equal(SyntaxKind.Operator, KindAt(result, 9));
        });
        test("Syntax / preprocessor begins after whitespace only", () =>
        {
            AssertEx.Equal(SyntaxKind.Directive, KindAt(Lex(SyntaxLanguage.CSharp, "  #if DEBUG"), 2));
            AssertEx.False(KindAt(Lex(SyntaxLanguage.CSharp, "x #if DEBUG"), 2) == SyntaxKind.Directive);
        });
        test("Syntax / cache reuses unedited lines and invalidates multiline state", () =>
        {
            var document = new TextDocument("/* begin\nint n;\n*/ int x;");
            var highlighter = new CountingHighlighter(SyntaxHighlighter.Create(SyntaxLanguage.CSharp));
            using var cache = new SyntaxCache(document, highlighter);
            AssertEx.Equal(SyntaxKind.Comment, KindAt(cache.GetLineTokens(1), 0));
            AssertEx.Equal(2, highlighter.Calls);
            cache.GetLineTokens(1);
            AssertEx.Equal(2, highlighter.Calls);
            var session = new EditorSession(document);
            session.MoveCaret(new TextPosition(0, 0));
            session.MoveCaret(new TextPosition(0, 2), true);
            session.ReplaceSelection("//");
            AssertEx.Equal(SyntaxKind.Type, KindAt(cache.GetLineTokens(1), 0));
            AssertEx.Equal(4, highlighter.Calls);
        });
        test("Syntax / cache preserves prefix on later-line change", () =>
        {
            var document = new TextDocument("int a;\nint b;\nint c;");
            var highlighter = new CountingHighlighter(SyntaxHighlighter.Create(SyntaxLanguage.CSharp));
            using var cache = new SyntaxCache(document, highlighter);
            cache.GetLineTokens(2);
            AssertEx.Equal(3, highlighter.Calls);
            var session = new EditorSession(document);
            session.MoveCaret(new TextPosition(2, 0));
            session.InsertText("/*");
            AssertEx.Equal(SyntaxKind.Comment, KindAt(cache.GetLineTokens(2), 0));
            AssertEx.Equal(4, highlighter.Calls);
        });
        test("Syntax / independent cache and highlighter replacement", () =>
        {
            var first = new TextDocument("/* comment\nclass A");
            var second = new TextDocument("class B");
            using var a = new SyntaxCache(first, SyntaxHighlighter.Create(SyntaxLanguage.CSharp));
            using var b = new SyntaxCache(second, SyntaxHighlighter.Create(SyntaxLanguage.CSharp));
            AssertEx.Equal(SyntaxKind.Comment, KindAt(a.GetLineTokens(1), 0));
            AssertEx.Equal(SyntaxKind.Keyword, KindAt(b.GetLineTokens(0), 0));
            b.Highlighter = SyntaxHighlighter.Create(SyntaxLanguage.PlainText);
            AssertEx.Equal(SyntaxKind.Plain, KindAt(b.GetLineTokens(0), 0));
        });
        test("Syntax / empty lines carry multiline comment state", () =>
        {
            ISyntaxHighlighter lexer = SyntaxHighlighter.Create(SyntaxLanguage.CSharp);
            HighlightResult a = lexer.HighlightLine("/*", default);
            HighlightResult b = lexer.HighlightLine("", a.EndState);
            AssertEx.Equal(a.EndState, b.EndState);
            AssertEx.Equal(0, b.Tokens.Count);
        });
        test("Syntax / disposed cache detaches and rejects reads", () =>
        {
            var document = new TextDocument("int a;");
            var cache = new SyntaxCache(document, SyntaxHighlighter.Create(SyntaxLanguage.CSharp));
            cache.Dispose();
            cache.Dispose();
            document.SetText("int b;");
            AssertEx.Throws<ObjectDisposedException>(() => cache.GetLineTokens(0));
        });
        test("Syntax / invalid custom token offsets rejected", () =>
        {
            using var cache = new SyntaxCache(new TextDocument("abc"), new InvalidHighlighter());
            AssertEx.Throws<InvalidOperationException>(() => cache.GetLineTokens(0));
        });
        test("Syntax / randomized coverage and state progress", () =>
        {
            var random = new Random(20261210);
            const string alphabet = "abcXYZ019_ /\\*\"'`#$@<>{}[]()\t:+-=!?;.,~\u03bb\u4e2d\ud83d\ude42";
            foreach (SyntaxLanguage language in Enum.GetValues<SyntaxLanguage>())
            {
                ISyntaxHighlighter lexer = SyntaxHighlighter.Create(language);
                LexicalState state = default;
                for (int n = 0; n < 400; n++)
                {
                    char[] chars = new char[random.Next(0, 180)];
                    for (int j = 0; j < chars.Length; j++) chars[j] = alphabet[random.Next(alphabet.Length)];
                    string text = new(chars);
                    HighlightResult result = lexer.HighlightLine(text, state);
                    int end = 0;
                    foreach (SyntaxToken token in result.Tokens)
                    {
                        AssertEx.True(token.Length > 0, $"{language}: empty token");
                        AssertEx.Equal(end, token.Start, $"{language}: gap or overlap");
                        end = checked(token.Start + token.Length);
                        AssertEx.True(end <= text.Length, $"{language}: token beyond line");
                    }
                    AssertEx.Equal(text.Length, end, $"{language}: incomplete coverage");
                    state = n % 11 == 0 ? default : result.EndState;
                }
            }
        });
    }

    private static HighlightResult Lex(SyntaxLanguage language, string line) => SyntaxHighlighter.Create(language).HighlightLine(line, default);
    private static SyntaxKind KindAt(HighlightResult result, int offset) => KindAt(result.Tokens, offset);
    private static SyntaxKind KindAt(IReadOnlyList<SyntaxToken> tokens, int offset) => tokens.First(t => t.Start <= offset && offset < t.Start + t.Length).Kind;

    private sealed class CountingHighlighter(ISyntaxHighlighter inner) : ISyntaxHighlighter
    {
        public int Calls { get; private set; }
        public string Name => inner.Name;
        public HighlightResult HighlightLine(string text, LexicalState state) { Calls++; return inner.HighlightLine(text, state); }
    }

    private sealed class InvalidHighlighter : ISyntaxHighlighter
    {
        public string Name => "Invalid test highlighter";
        public HighlightResult HighlightLine(string text, LexicalState state) => new(new[] { new SyntaxToken(0, 4, SyntaxKind.Keyword) }, default);
    }
}
