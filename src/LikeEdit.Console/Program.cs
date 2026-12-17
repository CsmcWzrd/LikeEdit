using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Reflection;
using System.Text.Json;
using LikeEdit.Core;
using LikeEdit.Syntax;

namespace LikeEdit.Terminal;

internal static class Program
{
    private static string Version => typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion.Split('+')[0] ?? typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown";
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--build-info")
        {
            var assemblies = new[] { typeof(Program).Assembly, typeof(TextDocument).Assembly, typeof(SyntaxToken).Assembly };
            var fingerprints = assemblies.ToDictionary(a => a.GetName().Name!, a =>
                a.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(m => m.Key == "LikeEditSourceFingerprint")?.Value ?? "");
            string[] values = fingerprints.Values.Distinct(StringComparer.Ordinal).ToArray();
            bool matching = values.Length == 1 && values[0].Length == 64;
            System.Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                sourceFingerprint = matching ? values[0] : "",
                assemblyFingerprints = fingerprints,
                assemblyFingerprintsMatch = matching,
                framework = AppContext.TargetFrameworkName?.Contains("Version=v10.0", StringComparison.Ordinal) == true ? "net10.0" : "net8.0",
                environment = new
                {
                    osPlatform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux",
                    osDescription = RuntimeInformation.OSDescription,
                    frameworkDescription = RuntimeInformation.FrameworkDescription,
                    architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    userInteractive = Environment.UserInteractive
                }
            }));
            return 0;
        }
        LaunchArguments launch;
        try { launch = LaunchArguments.Parse(args); }
        catch (ArgumentException ex)
        {
            System.Console.Error.WriteLine("LikeEdit: " + SafeDisplay.Text(ex.Message));
            System.Console.Error.WriteLine(LaunchArguments.Usage("LikeEdit.Console"));
            return 2;
        }
        if (launch.Mode == LaunchMode.Help)
        {
            System.Console.WriteLine(LaunchArguments.Usage("LikeEdit.Console"));
            System.Console.WriteLine($"""
                LikeEdit C# console editor {Version}

                Comparison mode (-d) also works with redirected input/output.
                Exit codes: 0 identical, 1 different, 2 error/incomplete, 130 cancelled.

                i / a / I / A     Enter insert mode     Esc       Command mode
                h j k l / arrows  Move                  u / Ctrl+Z Undo
                dd / x / o / O    Delete / open lines   Ctrl+Y    Redo
                :w [path]        Save                  :q / :q!  Quit / force quit
                :e path / Ctrl+O Open                  Ctrl+N    New buffer
                Ctrl+T           Bottom-half picker   Ctrl+S    Save
                :bn / :bp        Next/previous buffer  /pattern  Find
                Four consecutive Esc presses exit when all buffers are saved.

                Ordinary editing requires an interactive full-screen terminal. GUI hosts
                should embed LikeEdit.WinForms.LikeEditControl instead.
                """);
            return 0;
        }
        if (launch.Mode == LaunchMode.Version)
        {
            System.Console.WriteLine($"LikeEdit C# {Version}");
            return 0;
        }
        if (launch.Mode == LaunchMode.Compare)
            return ComparisonCommand.Run(launch.Paths[0], launch.Paths[1]);
        if (System.Console.IsInputRedirected || System.Console.IsOutputRedirected)
        {
            System.Console.Error.WriteLine("LikeEdit requires an interactive terminal for input and output. Use --help for command-line help.");
            return 2;
        }
        try
        {
            return new ConsoleEditor(launch.Paths).Run();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            System.Console.Error.WriteLine("LikeEdit: " + SafeDisplay.Text(ex.Message));
            return 1;
        }
    }
}

internal sealed class ConsoleEditor
{
    private readonly List<Buffer> _buffers = [];
    private int _active;
    private bool _quit;
    private bool _redraw = true;
    private bool _picker;
    private int _pick;
    private bool _numbers = true;
    private string? _hostPrompt;
    private string _hostInput = "";
    private Action<string>? _hostSubmit;
    private int _width = 100;
    private int _height = 30;
    private DateTime _nextSizeCheck;
    private char? _pendingHighSurrogate;
    private Buffer Active => _buffers[_active];
    private EditorSession Session => Active.Session;

    public ConsoleEditor(IEnumerable<string> paths)
    {
        var errors = new List<string>();
        foreach (string path in paths)
        {
            try { AddPath(path); }
            catch (Exception ex) when (FileError(ex)) { errors.Add($"{path}: {ex.Message}"); }
        }
        if (_buffers.Count == 0) AddBuffer(new TextDocument());
        _active = 0;
        if (errors.Count != 0) Session.SetStatus(string.Join("; ", errors));
    }

    public int Run()
    {
        Encoding originalOutput = System.Console.OutputEncoding;
        Encoding originalInput = System.Console.InputEncoding;
        bool originalControlC = System.Console.TreatControlCAsInput;
        using var virtualTerminal = new WindowsVirtualTerminal();
        try
        {
            System.Console.OutputEncoding = new UTF8Encoding(false);
            System.Console.InputEncoding = new UTF8Encoding(false);
            System.Console.TreatControlCAsInput = true;
            System.Console.Write("\u001b[?1049h\u001b[?25l\u001b[?7l\u001b[2J");
            while (!_quit)
            {
                if (DateTime.UtcNow >= _nextSizeCheck)
                {
                    int width = Math.Max(10, System.Console.WindowWidth);
                    int height = Math.Max(5, System.Console.WindowHeight);
                    if (width != _width || height != _height) { _width = width; _height = height; _redraw = true; }
                    _nextSizeCheck = DateTime.UtcNow.AddMilliseconds(100);
                }
                if (_redraw) { Render(); _redraw = false; }
                if (System.Console.KeyAvailable) { Handle(System.Console.ReadKey(intercept: true)); _redraw = true; }
                else Thread.Sleep(15);
            }
            return 0;
        }
        finally
        {
            // Always leave the caller's terminal usable, including on failed file I/O.
            try { System.Console.Write("\u001b[0m\u001b[?7h\u001b[?25h\u001b[?1049l"); } catch (IOException) { }
            try { System.Console.TreatControlCAsInput = originalControlC; } catch (IOException) { }
            try { System.Console.OutputEncoding = originalOutput; System.Console.InputEncoding = originalInput; } catch (IOException) { }
            foreach (Buffer buffer in _buffers) buffer.Dispose();
        }
    }

    private void AddBuffer(TextDocument document, string? proposedPath = null)
    {
        var buffer = new Buffer(document, proposedPath);
        buffer.Session.Changed += (_, _) => _redraw = true;
        buffer.Session.ExitRequested += (_, _) => TryQuit(force: false);
        buffer.Session.HostCommandRequested += (_, e) => HandleHostCommand(buffer, e);
        _buffers.Add(buffer);
        _active = _buffers.Count - 1;
        _redraw = true;
    }

    private void AddPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        int alreadyOpen = _buffers.FindIndex(b => string.Equals(b.Path, fullPath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        if (alreadyOpen >= 0) { _active = alreadyOpen; return; }
        if (Directory.Exists(fullPath)) throw new IOException("The path is a directory.");
        if (File.Exists(fullPath)) AddBuffer(TextDocument.Load(fullPath));
        else AddBuffer(new TextDocument(), fullPath);
    }

    private void Handle(ConsoleKeyInfo key)
    {
        bool control = (key.Modifiers & ConsoleModifiers.Control) != 0;
        bool shift = (key.Modifiers & ConsoleModifiers.Shift) != 0;
        bool alt = (key.Modifiers & ConsoleModifiers.Alt) != 0;
        if (key.Key != ConsoleKey.Escape) Session.ResetEscapeSequence();
        if (char.IsControl(key.KeyChar) || key.KeyChar == 0) _pendingHighSurrogate = null;
        if (_hostPrompt != null)
        {
            if (key.Key == ConsoleKey.Escape)
            {
                _hostPrompt = null; _hostSubmit = null; _hostInput = "";
                Session.HandleKey(EditorKey.Escape);
            }
            else if (key.Key == ConsoleKey.Enter)
            {
                Action<string>? submit = _hostSubmit;
                string value = _hostInput;
                _hostPrompt = null; _hostSubmit = null; _hostInput = "";
                if (value.Length > 0) submit?.Invoke(value);
            }
            else if (key.Key == ConsoleKey.Backspace)
            {
                if (_hostInput.Length > 0)
                {
                    int[] starts = StringInfo.ParseCombiningCharacters(_hostInput);
                    _hostInput = _hostInput[..starts[^1]];
                }
            }
            else if (!control && !alt && !char.IsControl(key.KeyChar)) _hostInput += InputText(key.KeyChar);
            return;
        }
        if (_picker)
        {
            if (key.Key == ConsoleKey.Escape) { _picker = false; Session.HandleKey(EditorKey.Escape); }
            else if (key.Key == ConsoleKey.Enter) { _active = _pick; _picker = false; Session.ResetEscapeSequence(); Session.EnterInsertMode(); }
            else if (key.Key == ConsoleKey.UpArrow || key.KeyChar == 'k') _pick = Math.Max(0, _pick - 1);
            else if (key.Key == ConsoleKey.DownArrow || key.KeyChar == 'j') _pick = Math.Min(_buffers.Count - 1, _pick + 1);
            return;
        }
        if (control && !alt)
        {
            switch (key.Key)
            {
                case ConsoleKey.S: Save(Active, null); return;
                case ConsoleKey.O: Prompt("Open file: ", path => TryFile(() => { AddPath(path); Session.EnterInsertMode(); })); return;
                case ConsoleKey.N: AddBuffer(new TextDocument()); Session.EnterInsertMode(); return;
                case ConsoleKey.Q: TryQuit(false); return;
                case ConsoleKey.T: OpenPicker(); return;
                case ConsoleKey.Z: Session.Undo(); return;
                case ConsoleKey.Y: Session.Redo(); return;
                case ConsoleKey.A: Session.SelectAll(); return;
                case ConsoleKey.F: Session.ExecuteCommand("help"); Session.SetStatus("Search: press Esc, then /pattern and Enter. n repeats the search."); return;
                case ConsoleKey.Tab: Switch(shift ? -1 : 1); return;
                case ConsoleKey.C: Session.SetStatus("Terminal clipboard is managed by your terminal. Ctrl+Q quits; :q! discards unsaved changes."); return;
            }
        }
        EditorModifiers modifiers = (control ? EditorModifiers.Control : EditorModifiers.None)
            | (shift ? EditorModifiers.Shift : EditorModifiers.None)
            | (alt ? EditorModifiers.Alt : EditorModifiers.None);
        EditorKey editorKey = key.Key switch
        {
            ConsoleKey.LeftArrow => EditorKey.Left, ConsoleKey.RightArrow => EditorKey.Right,
            ConsoleKey.UpArrow => EditorKey.Up, ConsoleKey.DownArrow => EditorKey.Down,
            ConsoleKey.Home => EditorKey.Home, ConsoleKey.End => EditorKey.End,
            ConsoleKey.PageUp => EditorKey.PageUp, ConsoleKey.PageDown => EditorKey.PageDown,
            ConsoleKey.Enter => EditorKey.Enter, ConsoleKey.Backspace => EditorKey.Backspace,
            ConsoleKey.Delete => EditorKey.Delete, ConsoleKey.Tab => EditorKey.Tab,
            ConsoleKey.Escape => EditorKey.Escape, _ => EditorKey.None
        };
        if (editorKey != EditorKey.None) Session.HandleKey(editorKey, modifiers);
        else if (!control && !alt && !char.IsControl(key.KeyChar)) Session.HandleText(InputText(key.KeyChar));
    }

    private string InputText(char character)
    {
        if (char.IsHighSurrogate(character)) { _pendingHighSurrogate = character; return ""; }
        if (char.IsLowSurrogate(character))
        {
            string text = _pendingHighSurrogate is char high ? new string([high, character]) : "\ufffd";
            _pendingHighSurrogate = null;
            return text;
        }
        string prefix = _pendingHighSurrogate != null ? "\ufffd" : "";
        _pendingHighSurrogate = null;
        return prefix + character;
    }

    private void HandleHostCommand(Buffer buffer, HostCommandEventArgs e)
    {
        switch (e.Command)
        {
            case HostCommand.Save: Save(buffer, e.Argument); break;
            case HostCommand.SaveAs: Save(buffer, e.Argument, saveAs: true); break;
            case HostCommand.SaveAndQuit: Save(buffer, e.Argument, afterSave: () => TryQuit(e.Force)); break;
            case HostCommand.Open:
                if (string.IsNullOrWhiteSpace(e.Argument)) Prompt("Open file: ", path => TryFile(() => { AddPath(path); Session.EnterInsertMode(); }));
                else TryFile(() => { AddPath(e.Argument); Session.EnterInsertMode(); });
                break;
            case HostCommand.New: AddBuffer(new TextDocument()); Session.EnterInsertMode(); break;
            case HostCommand.Close: Close(buffer, e.Force); break;
            case HostCommand.Quit: TryQuit(e.Force); break;
            case HostCommand.NextBuffer: Switch(1); break;
            case HostCommand.PreviousBuffer: Switch(-1); break;
            case HostCommand.Buffers: OpenPicker(); break;
            case HostCommand.ToggleLineNumbers:
                _numbers = e.Argument == "number" || (e.Argument != "nonumber" && !_numbers); break;
            case HostCommand.Help:
                Session.SetStatus("i insert | Esc command | 4 Esc exit | :w save | :q! discard/quit | Ctrl+T buffers | /find | u undo | Ctrl+Y redo"); break;
        }
    }

    private void Save(Buffer buffer, string? path, bool saveAs = false, Action? afterSave = null)
    {
        path = string.IsNullOrWhiteSpace(path) ? (saveAs ? null : buffer.Path) : path;
        if (path == null)
        {
            Prompt("Save as: ", supplied => Save(buffer, supplied, afterSave: afterSave));
            return;
        }
        TryFile(() =>
        {
            buffer.Session.Document.Save(path);
            buffer.ProposedPath = null;
            buffer.Cache.Highlighter = SyntaxHighlighter.Create(SyntaxLanguages.Detect(buffer.Path));
            buffer.Session.SetStatus("Saved " + buffer.Session.Document.DisplayName);
            afterSave?.Invoke();
        });
    }

    private void TryFile(Action action)
    {
        try { action(); }
        catch (Exception ex) when (FileError(ex)) { Session.SetStatus("File operation failed: " + ex.Message); }
    }

    private static bool FileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or DecoderFallbackException;

    private void Prompt(string label, Action<string> submit)
    {
        _hostPrompt = label; _hostInput = ""; _hostSubmit = submit;
        Session.ResetEscapeSequence();
    }

    private void TryQuit(bool force)
    {
        if (!force && _buffers.Any(b => b.Session.Document.IsDirty))
        {
            Session.SetStatus("Unsaved changes. Use :w to save, Ctrl+T to select buffers, or :q! to discard all and quit.");
            return;
        }
        _quit = true;
    }

    private void Close(Buffer buffer, bool force)
    {
        if (buffer.Session.Document.IsDirty && !force) { Session.SetStatus("Unsaved changes. Use :w or :bd! to discard this buffer."); return; }
        int index = _buffers.IndexOf(buffer);
        _buffers.Remove(buffer); buffer.Dispose();
        if (_buffers.Count == 0) AddBuffer(new TextDocument());
        _active = Math.Clamp(index, 0, _buffers.Count - 1);
    }

    private void Switch(int direction)
    {
        Session.ResetEscapeSequence();
        _active = (_active + direction + _buffers.Count) % _buffers.Count;
        Session.ResetEscapeSequence();
    }

    private void OpenPicker() { _picker = true; _pick = _active; Session.ResetEscapeSequence(); }

    private void Render()
    {
        var frame = new StringBuilder(Math.Max(1024, _width * _height * 2));
        frame.Append("\u001b[?25l");
        string tabText = string.Join("  ", _buffers.Select((b, i) => $"{(i == _active ? "[" : " ")}{i + 1}: {b.Name}{(b.Session.Document.IsDirty ? " *" : "")}{(i == _active ? "]" : " ")}"));
        AppendRow(frame, 1, tabText, "\u001b[48;2;38;50;67m\u001b[38;2;226;236;247m");
        int editorRows = _height - 3;
        if (_picker) editorRows = Math.Max(1, editorRows / 2);
        Session.PageSize = editorRows;
        Active.TopLine = Math.Clamp(Active.TopLine, 0, Math.Max(0, Session.Document.LineCount - editorRows));
        if (Session.Caret.Line < Active.TopLine) Active.TopLine = Session.Caret.Line;
        if (Session.Caret.Line >= Active.TopLine + editorRows) Active.TopLine = Session.Caret.Line - editorRows + 1;
        int gutter = _numbers ? Session.Document.LineCount.ToString(CultureInfo.InvariantCulture).Length + 2 : 0;
        gutter = Math.Min(gutter, _width / 2);
        int contentWidth = Math.Max(1, _width - gutter);
        int caretCell = SafeDisplay.CellPosition(Session.Document.GetLine(Session.Caret.Line), Session.Caret.Column, Session.TabSize);
        if (caretCell < Active.LeftColumn) Active.LeftColumn = caretCell;
        if (caretCell >= Active.LeftColumn + contentWidth) Active.LeftColumn = caretCell - contentWidth + 1;
        for (int row = 0; row < editorRows; row++)
        {
            int lineNumber = Active.TopLine + row;
            frame.Append($"\u001b[{row + 2};1H\u001b[48;2;19;24;33m\u001b[38;2;204;217;232m");
            if (lineNumber >= Session.Document.LineCount)
            {
                frame.Append('~').Append(' ', _width - 1); continue;
            }
            if (gutter > 0)
            {
                string number = (lineNumber + 1).ToString(CultureInfo.InvariantCulture).PadLeft(gutter - 2) + "  ";
                frame.Append("\u001b[38;2;107;127;151m").Append(number);
            }
            AppendDocumentLine(frame, Session.Document.GetLine(lineNumber), Active.Cache.GetLineTokens(lineNumber), lineNumber, Active.LeftColumn, contentWidth);
        }
        int nextRow = editorRows + 2;
        if (_picker)
        {
            AppendRow(frame, nextRow++, " Open buffers — Up/Down, Enter: switch and insert; Esc: cancel", "\u001b[48;2;38;50;67m\u001b[38;2;226;236;247m");
            int available = _height - 2 - nextRow + 1;
            int first = Math.Max(0, _pick - available + 1);
            for (int i = 0; i < available; i++)
            {
                int index = first + i;
                string text = index < _buffers.Count ? $" {(index == _pick ? ">" : " ")} {index + 1}. {_buffers[index].Name}{(_buffers[index].Session.Document.IsDirty ? " *" : "")}" : "";
                AppendRow(frame, nextRow++, text, index == _pick ? "\u001b[48;2;49;77;111m\u001b[38;2;255;255;255m" : "\u001b[48;2;19;24;33m\u001b[38;2;204;217;232m");
            }
        }
        while (nextRow <= _height - 2) AppendRow(frame, nextRow++, "", "\u001b[48;2;19;24;33m");
        string status = $" {Session.Mode.ToString().ToUpperInvariant()} | {Active.Name}{(Session.Document.IsDirty ? " *" : "")} | Ln {Session.Caret.Line + 1}, Col {Session.Caret.Column + 1} | {SyntaxLanguages.DisplayName(SyntaxLanguages.Detect(Active.Path))} | Esc {Session.EscapeCount}/4";
        AppendRow(frame, _height - 1, status, "\u001b[48;2;38;50;67m\u001b[38;2;226;236;247m");
        string prompt = _hostPrompt != null ? _hostPrompt + _hostInput
            : Session.Mode is EditorMode.CommandLine or EditorMode.Search ? Session.Prompt : Session.StatusMessage;
        AppendRow(frame, _height, prompt, "\u001b[48;2;19;24;33m\u001b[38;2;226;236;247m");
        if (_hostPrompt != null || Session.Mode is EditorMode.CommandLine or EditorMode.Search)
        {
            int column = Math.Min(_width, SafeDisplay.Width(prompt) + 1);
            frame.Append($"\u001b[{_height};{column}H\u001b[?25h");
        }
        else if (!_picker)
        {
            int row = Session.Caret.Line - Active.TopLine + 2;
            int column = Math.Clamp(gutter + caretCell - Active.LeftColumn + 1, 1, _width);
            frame.Append($"\u001b[{row};{column}H\u001b[?25h");
        }
        frame.Append("\u001b[0m");
        System.Console.Write(frame.ToString());
    }

    private void AppendRow(StringBuilder frame, int row, string text, string color)
    {
        frame.Append($"\u001b[{row};1H").Append(color).Append(SafeDisplay.Fit(text, _width));
    }

    private void AppendDocumentLine(StringBuilder frame, string line, IReadOnlyList<SyntaxToken> tokens, int lineNumber, int left, int width)
    {
        int cells = 0, written = 0, tokenIndex = 0;
        SyntaxKind? lastKind = null;
        bool? lastSelected = null;
        TextRange selection = Session.Selection;
        var enumerator = StringInfo.GetTextElementEnumerator(line);
        while (enumerator.MoveNext() && written < width)
        {
            int index = enumerator.ElementIndex;
            string element = enumerator.GetTextElement();
            int cellWidth = element == "\t" ? Session.TabSize - cells % Session.TabSize : SafeDisplay.ElementWidth(element);
            int end = cells + cellWidth;
            if (end > left)
            {
                while (tokenIndex + 1 < tokens.Count && tokens[tokenIndex].Start + tokens[tokenIndex].Length <= index) tokenIndex++;
                SyntaxKind kind = tokenIndex < tokens.Count && index >= tokens[tokenIndex].Start && index < tokens[tokenIndex].Start + tokens[tokenIndex].Length
                    ? tokens[tokenIndex].Kind : SyntaxKind.Plain;
                bool selected = Session.HasSelection && AtOrAfter(lineNumber, index, selection.Start) && !AtOrAfter(lineNumber, index, selection.End);
                if (lastSelected != selected)
                {
                    frame.Append(selected ? "\u001b[48;2;49;77;111m" : "\u001b[48;2;19;24;33m");
                    lastSelected = selected;
                }
                if (lastKind != kind) { frame.Append(Color(kind)); lastKind = kind; }
                int visible = Math.Min(end - Math.Max(cells, left), width - written);
                if (element == "\t" || cells < left || visible < cellWidth) frame.Append(' ', visible);
                else frame.Append(SafeDisplay.Text(element));
                written += visible;
            }
            cells = end;
        }
        frame.Append("\u001b[48;2;19;24;33m\u001b[38;2;204;217;232m").Append(' ', width - written);
    }

    private static bool AtOrAfter(int line, int col, TextPosition pos) => line > pos.Line || (line == pos.Line && col >= pos.Column);
    private static string Color(SyntaxKind kind) => kind switch
    {
        SyntaxKind.Keyword => "\u001b[38;2;198;145;237m", SyntaxKind.Type => "\u001b[38;2;90;203;216m",
        SyntaxKind.String => "\u001b[38;2;233;185;125m", SyntaxKind.Number => "\u001b[38;2;168;212;166m",
        SyntaxKind.Comment => "\u001b[38;2;117;151;123m", SyntaxKind.Directive => "\u001b[38;2;220;163;215m",
        SyntaxKind.Operator => "\u001b[38;2;215;224;235m", SyntaxKind.Tag => "\u001b[38;2;102;178;243m",
        SyntaxKind.Attribute => "\u001b[38;2;163;209;246m", SyntaxKind.Identifier => "\u001b[38;2;218;229;241m",
        _ => "\u001b[38;2;204;217;232m"
    };

    private sealed class Buffer : IDisposable
    {
        public EditorSession Session { get; }
        public SyntaxCache Cache { get; }
        public string? ProposedPath { get; set; }
        public string? Path => Session.Document.FilePath ?? ProposedPath;
        public string Name => Path == null ? Session.Document.DisplayName : System.IO.Path.GetFileName(Path);
        public int TopLine { get; set; }
        public int LeftColumn { get; set; }
        public Buffer(TextDocument document, string? proposedPath)
        {
            Session = new EditorSession(document); ProposedPath = proposedPath;
            Cache = new SyntaxCache(document, SyntaxHighlighter.Create(SyntaxLanguages.Detect(Path)));
        }
        public void Dispose() { Cache.Dispose(); Session.Dispose(); }
    }
}

/// <summary>Turns untrusted source text into display text; never passes source terminal escapes through.</summary>
internal static class SafeDisplay
{
    public static string Text(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            result.Append(category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? "·" : rune.ToString());
        }
        return result.ToString();
    }

    public static int ElementWidth(string element)
    {
        if (element.Length == 0) return 0;
        Rune rune = element.EnumerateRunes().First();
        int c = rune.Value;
        // Common East Asian and emoji ranges use two terminal cells. Host/font policy can vary.
        return c >= 0x1100 && (c <= 0x115f || c is >= 0x2329 and <= 0x232a || c is >= 0x2e80 and <= 0xa4cf
            || c is >= 0xac00 and <= 0xd7a3 || c is >= 0xf900 and <= 0xfaff || c is >= 0xfe10 and <= 0xfe19
            || c is >= 0xfe30 and <= 0xfe6f || c is >= 0xff00 and <= 0xff60 || c is >= 0xffe0 and <= 0xffe6
            || c is >= 0x1f300 and <= 0x1faff || c is >= 0x20000 and <= 0x3fffd) ? 2 : 1;
    }

    public static int Width(string text)
    {
        int width = 0;
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) width += ElementWidth(e.GetTextElement());
        return width;
    }

    public static int CellPosition(string line, int utf16Column, int tabSize)
    {
        int cells = 0;
        var e = StringInfo.GetTextElementEnumerator(line);
        while (e.MoveNext() && e.ElementIndex < utf16Column)
        {
            string element = e.GetTextElement();
            cells += element == "\t" ? tabSize - cells % tabSize : ElementWidth(element);
        }
        return cells;
    }

    public static string Fit(string text, int width)
    {
        var result = new StringBuilder();
        int cells = 0;
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            string element = e.GetTextElement();
            int size = ElementWidth(element);
            if (cells + size > width) break;
            result.Append(Text(element)); cells += size;
        }
        result.Append(' ', width - cells);
        return result.ToString();
    }
}

internal sealed class WindowsVirtualTerminal : IDisposable
{
    private readonly IntPtr _handle;
    private readonly uint _original;
    private readonly bool _changed;
    public WindowsVirtualTerminal()
    {
        if (!OperatingSystem.IsWindows()) return;
        _handle = GetStdHandle(-11);
        if (!GetConsoleMode(_handle, out _original) || !SetConsoleMode(_handle, _original | 0x0004))
            throw new IOException("The Windows console does not support virtual terminal rendering. Open LikeEdit in Windows Terminal or a modern console host.");
        _changed = true;
    }
    public void Dispose() { if (_changed) SetConsoleMode(_handle, _original); }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetStdHandle(int value);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetConsoleMode(IntPtr handle, uint mode);
}
