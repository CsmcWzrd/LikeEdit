using System.Globalization;
using System.Text;

namespace LikeEdit.Core;

/// <summary>One editor's mode, selection, caret, command register, escape sequence and undo journal.
/// Call on the owning UI thread. Hosts own dialogs, clipboard, tabs and shutdown decisions.</summary>
public sealed class EditorSession : IDisposable
{
    private sealed record Edit(TextPosition Start, string Removed, string Inserted,
        TextPosition BeforeCaret, TextPosition? BeforeAnchor, TextPosition AfterCaret, TextPosition? AfterAnchor,
        long BeforeState, long AfterState);
    private readonly LinkedList<Edit> _undo = new();
    private readonly LinkedList<Edit> _redo = new();
    private long _historyBytes;
    private long _undoMemoryLimitBytes = 64L * 1024 * 1024;
    private int _maximumUndoEntries = 10000;
    private bool _insideEdit;
    private bool _disposed;
    private long _observedRevision;
    private int _desiredColumn;
    private char _pending;
    private int _count;
    private string _commandText = "";
    private string _lastSearch = "";
    private bool _lastSearchMatchCase;
    private string _yank = "";
    private bool _lineYank;
    private int _tabSize = 4;
    private int _pageSize = 20;
    private bool _useCommandMode = true;

    public EditorSession(TextDocument? document = null)
    {
        Document = document ?? new TextDocument();
        _observedRevision = Document.Revision;
        Document.Changed += DocumentChanged;
    }

    public TextDocument Document { get; }
    public TextPosition Caret { get; private set; }
    public TextPosition? Anchor { get; private set; }
    public TextRange Selection => new TextRange(Anchor ?? Caret, Caret).Normalized;
    public bool HasSelection => Anchor is not null && Anchor.Value != Caret;
    public string SelectedText => HasSelection ? Document.GetText(Selection) : "";
    public EditorMode Mode { get; private set; } = EditorMode.Command;
    public string Prompt => Mode == EditorMode.CommandLine ? ":" + _commandText : Mode == EditorMode.Search ? "/" + _commandText : "";
    public string StatusMessage { get; private set; } = "COMMAND — i: insert, :help: commands, Esc ×4: return to host";
    public int TabSize { get => _tabSize; set => _tabSize = Math.Clamp(value, 1, 32); }
    public int PageSize { get => _pageSize; set => _pageSize = Math.Max(1, value); }
    public bool ReadOnly { get; set; }
    /// <summary>Keyboard Tab inserts spaces to the next logical tab stop; pasted text is preserved.</summary>
    public bool InsertSpacesForTab { get; set; }
    /// <summary>Keyboard Enter and o/O copy leading indentation. Pasted newlines are not rewritten.</summary>
    public bool AutoIndent { get; set; }
    /// <summary>Keep the original vi-inspired command mode by default. When false, text input
    /// always inserts and Escape cancels selection while retaining Insert mode; four distinct
    /// Escape presses still request focus return to the host.</summary>
    public bool UseCommandMode
    {
        get => _useCommandMode;
        set
        {
            ThrowIfDisposed();
            if (_useCommandMode == value) return;
            _useCommandMode = value;
            ResetEscapeSequence();
            CancelPending();
            _commandText = "";
            // Enabling command support does not interrupt an ongoing insertion.
            // The next Escape enters Command mode in the normal way.
            Mode = EditorMode.Insert;
            StatusMessage = ReadOnly ? "READ ONLY" : "INSERT";
            Notify();
        }
    }
    /// <summary>Estimated UTF-16 payload and record budget shared by undo and redo. Zero disables history.</summary>
    public long UndoMemoryLimitBytes
    {
        get => _undoMemoryLimitBytes;
        set { ThrowIfDisposed(); ArgumentOutOfRangeException.ThrowIfNegative(value); _undoMemoryLimitBytes = value; TrimHistory(); Notify(); }
    }
    /// <summary>Maximum retained undo and redo operations combined. Zero disables history.</summary>
    public int MaximumUndoEntries
    {
        get => _maximumUndoEntries;
        set { ThrowIfDisposed(); ArgumentOutOfRangeException.ThrowIfNegative(value); _maximumUndoEntries = value; TrimHistory(); Notify(); }
    }
    public long HistoryBytes => _historyBytes;
    public int UndoEntryCount => _undo.Count;
    public int RedoEntryCount => _redo.Count;
    public int EscapeCount { get; private set; }
    public bool CanUndo => _undo.Count != 0;
    public bool CanRedo => _redo.Count != 0;
    /// <summary>Whether this session has a previous nonempty literal search to repeat.</summary>
    public bool HasSearchHistory => _lastSearch.Length != 0;
    public event EventHandler? Changed;
    public event EventHandler? ExitRequested;
    public event EventHandler<HostCommandEventArgs>? HostCommandRequested;

    public void SetStatus(string text) { ThrowIfDisposed(); StatusMessage = text ?? ""; Notify(); }
    public void ResetEscapeSequence() { ThrowIfDisposed(); EscapeCount = 0; }
    public void EnterInsertMode()
    {
        ResetEscapeSequence();
        CancelPending();
        Mode = EditorMode.Insert;
        StatusMessage = ReadOnly ? "READ ONLY" : "INSERT";
        Notify();
    }

    public bool HandleKey(EditorKey key, EditorModifiers modifiers = EditorModifiers.None, bool isRepeat = false)
    {
        ThrowIfDisposed();
        if (key == EditorKey.Escape)
        {
            if (modifiers != EditorModifiers.None) { ResetEscapeSequence(); return false; }
            if (isRepeat) return true;
            EscapeCount++;
            Mode = UseCommandMode ? EditorMode.Command : EditorMode.Insert;
            _commandText = "";
            Anchor = null;
            CancelPending();
            if (EscapeCount == 4)
            {
                EscapeCount = 0;
                StatusMessage = "Focus returned to host";
                Notify();
                ExitRequested?.Invoke(this, EventArgs.Empty);
            }
            else { StatusMessage = $"{(UseCommandMode ? "COMMAND" : "INSERT")} — Esc {EscapeCount}/4"; Notify(); }
            return true;
        }
        ResetEscapeSequence();
        bool shift = modifiers.HasFlag(EditorModifiers.Shift);
        bool control = modifiers.HasFlag(EditorModifiers.Control);
        if (modifiers.HasFlag(EditorModifiers.Alt)) return false;
        if (Mode is EditorMode.CommandLine or EditorMode.Search)
        {
            switch (key)
            {
                case EditorKey.Enter:
                    string prompt = _commandText;
                    bool search = Mode == EditorMode.Search;
                    Mode = EditorMode.Command;
                    _commandText = "";
                    if (search) FindNext(prompt.Length == 0 ? _lastSearch : prompt);
                    else ExecuteCommand(prompt);
                    Notify();
                    return true;
                case EditorKey.Backspace:
                    if (_commandText.Length != 0) _commandText = _commandText[..TextNavigation.Previous(_commandText, _commandText.Length)];
                    else Mode = EditorMode.Command;
                    Notify();
                    return true;
                case EditorKey.Delete:
                    return true;
                case EditorKey.Tab:
                    return true;
                default:
                    return key != EditorKey.None;
            }
        }
        CancelPending();
        switch (key)
        {
            case EditorKey.Left:
                if (control) MoveWord(-1, shift); else MoveHorizontal(-1, shift);
                return true;
            case EditorKey.Right:
                if (control) MoveWord(1, shift); else MoveHorizontal(1, shift);
                return true;
            case EditorKey.Up: MoveVertical(-1, shift); return true;
            case EditorKey.Down: MoveVertical(1, shift); return true;
            case EditorKey.PageUp: MoveVertical(-PageSize, shift); return true;
            case EditorKey.PageDown: MoveVertical(PageSize, shift); return true;
            case EditorKey.Home: MoveCaret(control ? new(0, 0) : new(Caret.Line, 0), shift); return true;
            case EditorKey.End: MoveCaret(control ? Document.End : new(Caret.Line, Line.Length), shift); return true;
            case EditorKey.Enter:
                if (Mode == EditorMode.Insert) InsertNewLine();
                else MoveCaret(new(Math.Min(Caret.Line + 1, Document.LineCount - 1), 0), shift);
                return true;
            case EditorKey.Tab:
                if (Mode == EditorMode.Insert) InsertTab();
                return true;
            case EditorKey.Backspace:
                if (Mode == EditorMode.Insert) Backspace(); else MoveHorizontal(-1, shift);
                return true;
            case EditorKey.Delete: DeleteForward(); return true;
            default: return false;
        }
    }

    public void HandleText(string text)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(text);
        TextDocument.ValidateText(text);
        if (text.Length == 0) return;
        ResetEscapeSequence();
        if (!UseCommandMode || Mode == EditorMode.Insert) { InsertText(text); return; }
        if (Mode is EditorMode.CommandLine or EditorMode.Search)
        {
            _commandText += text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
            Notify();
            return;
        }
        for (int index = 0; index < text.Length; index++)
        {
            // A host may deliver an entire text input chunk. Do not split supplementary characters
            // when a leading command such as 'i' changes modes in the middle of that chunk.
            if (Mode == EditorMode.Insert) { InsertText(text[index..]); break; }
            if (Mode is EditorMode.CommandLine or EditorMode.Search) { _commandText += text[index..].Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal); break; }
            HandleCommandCharacter(text[index]);
        }
        Notify();
    }

    public void MoveCaret(TextPosition position, bool extendSelection = false)
    {
        ThrowIfDisposed();
        if (extendSelection) Anchor ??= Caret;
        else Anchor = null;
        Caret = Document.Clamp(position);
        _desiredColumn = Caret.Column;
        Notify();
    }
    public void SelectAll()
    {
        ResetEscapeSequence();
        Anchor = new(0, 0);
        Caret = Document.End;
        _desiredColumn = Caret.Column;
        Notify();
    }
    public void ClearSelection() { ThrowIfDisposed(); Anchor = null; Notify(); }
    public void InsertText(string text)
    {
        ResetEscapeSequence();
        if (!CanChange()) return;
        ArgumentNullException.ThrowIfNull(text);
        TextRange range = HasSelection ? Selection : new(Caret, Caret);
        ApplyEdit(range, text);
    }
    public void DeleteSelection()
    {
        ResetEscapeSequence();
        if (CanChange() && HasSelection) ApplyEdit(Selection, "");
    }
    public void ReplaceSelection(string text) => InsertText(text);

    public void Undo()
    {
        ResetEscapeSequence();
        CancelPending();
        if (!CanChange()) return;
        if (!TryPop(_undo, out Edit? edit)) { SetStatus("Nothing to undo"); return; }
        _insideEdit = true;
        try { Document.ReplaceInternal(new(edit.Start, TextDocument.Advance(edit.Start, edit.Inserted)), edit.Removed, edit.BeforeState); }
        finally { _insideEdit = false; }
        Caret = Document.Clamp(edit.BeforeCaret);
        Anchor = edit.BeforeAnchor is { } anchor ? Document.Clamp(anchor) : null;
        _desiredColumn = Caret.Column;
        _redo.AddLast(edit!);
        SetStatus("Undo");
    }
    public void Redo()
    {
        ResetEscapeSequence();
        CancelPending();
        if (!CanChange()) return;
        if (!TryPop(_redo, out Edit? edit)) { SetStatus("Nothing to redo"); return; }
        _insideEdit = true;
        try { Document.ReplaceInternal(new(edit.Start, TextDocument.Advance(edit.Start, edit.Removed)), edit.Inserted, edit.AfterState); }
        finally { _insideEdit = false; }
        Caret = Document.Clamp(edit.AfterCaret);
        Anchor = edit.AfterAnchor is { } anchor ? Document.Clamp(anchor) : null;
        _desiredColumn = Caret.Column;
        _undo.AddLast(edit!);
        SetStatus("Redo");
    }

    /// <summary>Repeat this session's previous literal query and case option, independently of any search UI.</summary>
    public bool RepeatLastSearch(bool backwards = false)
    {
        ThrowIfDisposed();
        if (HasSearchHistory) return FindNext(_lastSearch, _lastSearchMatchCase, backwards);
        ResetEscapeSequence();
        SetStatus("No previous search");
        return false;
    }

    public bool FindNext(string pattern, bool matchCase = false, bool backwards = false)
    {
        ResetEscapeSequence();
        ArgumentNullException.ThrowIfNull(pattern);
        TextDocument.ValidateText(pattern);
        if (pattern.Length == 0) { SetStatus("Enter text to find"); return false; }
        pattern = TextDocument.NormalizeNewLines(pattern);
        _lastSearch = pattern;
        _lastSearchMatchCase = matchCase;
        string text = Document.Text;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int offset = Document.ToOffset(backwards && HasSelection ? Selection.Start : Caret);
        int first = -1, last = -1, previous = -1, next = -1;
        foreach (int match in BoundaryMatches(text, pattern, comparison))
        {
            if (first < 0) first = match;
            last = match;
            if (!backwards && match >= offset) { next = match; break; }
            if (match + pattern.Length <= offset) previous = match;
        }
        int found = backwards ? (previous >= 0 ? previous : last) : (next >= 0 ? next : first);
        if (found < 0) { SetStatus($"Not found: {pattern}"); return false; }
        Anchor = Document.FromOffset(found);
        Caret = Document.FromOffset(found + pattern.Length);
        _desiredColumn = Caret.Column;
        SetStatus($"Found: {pattern}");
        return true;
    }

    public int ReplaceAll(string pattern, string replacement, bool matchCase = false)
    {
        ResetEscapeSequence();
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(replacement);
        TextDocument.ValidateText(pattern);
        TextDocument.ValidateText(replacement);
        if (!CanChange() || pattern.Length == 0) return 0;
        pattern = TextDocument.NormalizeNewLines(pattern);
        replacement = TextDocument.NormalizeNewLines(replacement);
        string text = Document.Text;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var result = new StringBuilder(text.Length);
        int cursor = 0, count = 0;
        foreach (int found in BoundaryMatches(text, pattern, comparison))
        {
            if (found < cursor) continue; // Replace nonoverlapping original matches only.
            result.Append(text.AsSpan(cursor, found - cursor));
            result.Append(replacement);
            cursor = found + pattern.Length;
            count++;
        }
        if (count == 0) { SetStatus($"Not found: {pattern}"); return 0; }
        result.Append(text.AsSpan(cursor));
        ApplyEdit(new(new(0, 0), Document.End), result.ToString(), new(0, 0));
        SetStatus($"Replaced {count} occurrence{(count == 1 ? "" : "s")}" + (CanUndo ? "" : "; undo budget exceeded or disabled"));
        return count;
    }

    // Two streaming cursors permit overlapping matches without allocating a document-sized
    // grapheme index or expanding a literal match to include unmatched Unicode characters.
    private static IEnumerable<int> BoundaryMatches(string text, string pattern, StringComparison comparison)
    {
        int startBoundary = 0, endBoundary = 0, searchFrom = 0;
        while (searchFrom <= text.Length - pattern.Length)
        {
            int found = text.IndexOf(pattern, searchFrom, comparison);
            if (found < 0) yield break;
            int end = found + pattern.Length;
            while (startBoundary < found) startBoundary += StringInfo.GetNextTextElementLength(text, startBoundary);
            while (endBoundary < end) endBoundary += StringInfo.GetNextTextElementLength(text, endBoundary);
            if (startBoundary == found && endBoundary == end) yield return found;
            searchFrom = found + 1;
        }
    }

    public void ExecuteCommand(string command)
    {
        ResetEscapeSequence();
        CancelPending();
        ArgumentNullException.ThrowIfNull(command);
        command = command.Trim();
        if (command.StartsWith(':')) command = command[1..].TrimStart();
        Mode = UseCommandMode ? EditorMode.Command : EditorMode.Insert;
        _commandText = "";
        int separator = command.IndexOfAny([' ', '\t']);
        string verb = separator < 0 ? command : command[..separator];
        string? argument = separator < 0 ? null : command[(separator + 1)..].Trim();
        if (string.IsNullOrEmpty(argument)) argument = null;
        if (argument is { Length: >= 2 } && argument[0] == '"' && argument[^1] == '"') argument = argument[1..^1];
        switch (verb)
        {
            case "": break;
            case "w": case "write": RaiseHost(HostCommand.Save, argument); break;
            case "saveas": RaiseHost(HostCommand.SaveAs, argument); break;
            case "q": RaiseHost(HostCommand.Quit); break;
            case "q!": RaiseHost(HostCommand.Quit, force: true); break;
            case "wq": case "x": RaiseHost(HostCommand.SaveAndQuit, argument); break;
            case "e": case "edit": RaiseHost(HostCommand.Open, argument); break;
            case "new": RaiseHost(HostCommand.New); break;
            case "bn": case "bnext": RaiseHost(HostCommand.NextBuffer); break;
            case "bp": case "bprevious": RaiseHost(HostCommand.PreviousBuffer); break;
            case "bd": RaiseHost(HostCommand.Close); break;
            case "bd!": RaiseHost(HostCommand.Close, force: true); break;
            case "buffers": case "ls": RaiseHost(HostCommand.Buffers); break;
            case "help": RaiseHost(HostCommand.Help); break;
            case "set" when argument is "number" or "nonumber": RaiseHost(HostCommand.ToggleLineNumbers, argument); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            default:
                if (int.TryParse(verb, NumberStyles.None, CultureInfo.InvariantCulture, out int line)) MoveCaret(new(Math.Max(0, line - 1), 0));
                else SetStatus($"Unknown command: {command}");
                break;
        }
        Notify();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Document.Changed -= DocumentChanged;
        ClearHistory();
    }

    private string Line => Document.GetLine(Caret.Line);
    private bool CanChange()
    {
        ThrowIfDisposed();
        if (!ReadOnly) return true;
        SetStatus("READ ONLY — editing is disabled");
        return false;
    }
    private void ApplyEdit(TextRange range, string inserted, TextPosition? afterCaret = null)
    {
        inserted = TextDocument.NormalizeNewLines(inserted);
        range = new TextRange(Document.Clamp(range.Start), Document.Clamp(range.End)).Normalized;
        string removed = Document.GetText(range);
        TextPosition beforeCaret = Caret;
        TextPosition? beforeAnchor = Anchor;
        long beforeState = Document.StateId;
        if (removed == inserted)
        {
            Caret = Document.Clamp(afterCaret ?? TextDocument.Advance(range.Start, inserted));
            Anchor = null;
            Notify();
            return;
        }
        _insideEdit = true;
        try { Caret = Document.ReplaceInternal(range, inserted); }
        finally { _insideEdit = false; }
        Caret = afterCaret is { } requested ? Document.Clamp(requested) : ClampForward(Caret);
        Anchor = null;
        _desiredColumn = Caret.Column;
        var edit = new Edit(range.Start, removed, inserted, beforeCaret, beforeAnchor, Caret, Anchor, beforeState, Document.StateId);
        foreach (Edit future in _redo) _historyBytes -= EstimateBytes(future);
        _redo.Clear();
        _undo.AddLast(edit);
        _historyBytes += EstimateBytes(edit);
        TrimHistory();
        StatusMessage = _undo.Last is { } last && ReferenceEquals(last.Value, edit)
            ? Mode == EditorMode.Insert ? "INSERT" : "COMMAND"
            : "Change applied; undo budget exceeded or disabled";
        Notify();
    }
    private TextPosition ClampForward(TextPosition position)
    {
        // Insertions and joins can merge with an adjacent combining mark. The post-edit caret
        // belongs after that complete text element; it must not jump before the character just typed.
        TextPosition floor = Document.Clamp(position);
        return floor.Line == position.Line && floor.Column < position.Column
            ? new(floor.Line, TextNavigation.Next(Document.GetLine(floor.Line), floor.Column))
            : floor;
    }
    private void InsertNewLine()
    {
        TextPosition start = HasSelection ? Selection.Start : Caret;
        string indentation = AutoIndent ? LeadingIndent(Document.GetLine(start.Line), start.Column) : "";
        InsertText("\n" + indentation);
    }
    private void InsertTab()
    {
        if (!InsertSpacesForTab) { InsertText("\t"); return; }
        TextPosition start = HasSelection ? Selection.Start : Caret;
        string line = Document.GetLine(start.Line);
        int column = 0;
        for (int offset = 0; offset < start.Column;)
        {
            int length = StringInfo.GetNextTextElementLength(line, offset);
            column += line[offset] == '\t' ? TabSize - column % TabSize : 1;
            offset += length;
        }
        InsertText(new string(' ', TabSize - column % TabSize));
    }
    private static string LeadingIndent(string line, int throughColumn)
    {
        int count = 0, limit = Math.Min(line.Length, throughColumn);
        while (count < limit && line[count] is ' ' or '\t') count++;
        return line[..count];
    }
    private static long EstimateBytes(Edit edit) => 128L + 2L * (edit.Removed.Length + edit.Inserted.Length);
    private static bool TryPop(LinkedList<Edit> entries, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Edit? edit)
    {
        if (entries.Last is null) { edit = null; return false; }
        edit = entries.Last.Value;
        entries.RemoveLast();
        return true;
    }
    private void TrimHistory()
    {
        while (_historyBytes > _undoMemoryLimitBytes || _undo.Count + _redo.Count > _maximumUndoEntries)
        {
            LinkedList<Edit> entries = _undo.Count > 0 ? _undo : _redo;
            if (entries.First is null) break;
            _historyBytes -= EstimateBytes(entries.First.Value);
            entries.RemoveFirst();
        }
    }
    private void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _historyBytes = 0;
    }
    private void Backspace()
    {
        if (!CanChange()) return;
        if (HasSelection) { ApplyEdit(Selection, ""); return; }
        TextPosition previous = PreviousPosition(Caret);
        if (previous != Caret) ApplyEdit(new(previous, Caret), "");
    }
    private void DeleteForward()
    {
        if (!CanChange()) return;
        if (HasSelection) { ApplyEdit(Selection, ""); return; }
        TextPosition next = NextPosition(Caret);
        if (next != Caret) ApplyEdit(new(Caret, next), "");
    }
    private TextPosition PreviousPosition(TextPosition position) => position.Column > 0
        ? new(position.Line, TextNavigation.Previous(Document.GetLine(position.Line), position.Column))
        : position.Line > 0 ? new(position.Line - 1, Document.GetLine(position.Line - 1).Length) : position;
    private TextPosition NextPosition(TextPosition position) => position.Column < Document.GetLine(position.Line).Length
        ? new(position.Line, TextNavigation.Next(Document.GetLine(position.Line), position.Column))
        : position.Line + 1 < Document.LineCount ? new(position.Line + 1, 0) : position;
    private void MoveHorizontal(int direction, bool extend = false)
    {
        if (HasSelection && !extend) { MoveCaret(direction < 0 ? Selection.Start : Selection.End); return; }
        MoveCaret(direction < 0 ? PreviousPosition(Caret) : NextPosition(Caret), extend);
    }
    private void MoveVertical(int rows, bool extend = false)
    {
        int desired = _desiredColumn;
        MoveCaret(new(Math.Clamp(Caret.Line + rows, 0, Document.LineCount - 1), desired), extend);
        _desiredColumn = desired;
    }
    private void MoveWord(int direction, bool extend = false)
    {
        if (direction < 0)
        {
            // Scan only the current line's prefix (and preceding blank lines when necessary).
            // Work in complete text elements: splitting a ZWJ emoji made old word motions stall.
            for (int row = Caret.Line; row >= 0; row--)
            {
                string line = Document.GetLine(row);
                int limit = row == Caret.Line ? Caret.Column : line.Length;
                int lastGroup = -1;
                bool previousWhitespace = true, previousWord = false;
                for (int offset = 0; offset < limit; offset += StringInfo.GetNextTextElementLength(line, offset))
                {
                    Rune rune = Rune.GetRuneAt(line, offset);
                    bool whitespace = Rune.IsWhiteSpace(rune), word = IsWord(rune);
                    if (!whitespace && (previousWhitespace || word != previousWord)) lastGroup = offset;
                    previousWhitespace = whitespace;
                    previousWord = word;
                }
                if (lastGroup >= 0) { MoveCaret(new(row, lastGroup), extend); return; }
            }
            MoveCaret(new(0, 0), extend);
            return;
        }
        string text = Document.Text;
        int current = Document.ToOffset(Caret);
        if (current < text.Length)
        {
            Rune rune = Rune.GetRuneAt(text, current);
            bool word = IsWord(rune);
            if (!Rune.IsWhiteSpace(rune))
            {
                do { current += StringInfo.GetNextTextElementLength(text, current); }
                while (current < text.Length && !Rune.IsWhiteSpace(Rune.GetRuneAt(text, current)) && IsWord(Rune.GetRuneAt(text, current)) == word);
            }
            while (current < text.Length && Rune.IsWhiteSpace(Rune.GetRuneAt(text, current)))
                current += StringInfo.GetNextTextElementLength(text, current);
        }
        MoveCaret(Document.FromOffset(current), extend);
    }
    private static bool IsWord(Rune rune) => Rune.IsLetterOrDigit(rune) || rune.Value == '_' ||
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private void HandleCommandCharacter(char c)
    {
        if (char.IsDigit(c) && (c != '0' || _count != 0) && _pending == '\0')
        {
            _count = Math.Min(10000, _count * 10 + c - '0');
            StatusMessage = _count.ToString(CultureInfo.InvariantCulture);
            return;
        }
        bool hasCount = _count != 0;
        int repeat = Math.Max(1, _count);
        if (_pending != '\0')
        {
            char pending = _pending;
            CancelPending();
            if (pending == 'g' && c == 'g') MoveCaret(new(repeat - 1, 0));
            else if (pending == 'd' && c == 'd') DeleteLines(repeat);
            else if (pending == 'y' && c == 'y') YankLines(repeat);
            else SetStatus($"Unsupported command: {pending}{c}");
            return;
        }
        if (c is 'g' or 'd' or 'y') { _pending = c; StatusMessage = c.ToString(); return; }
        _count = 0;
        switch (c)
        {
            case 'i': EnterInsertMode(); break;
            case 'a': MoveCaret(new(Caret.Line, TextNavigation.Next(Line, Caret.Column))); EnterInsertMode(); break;
            case 'I': MoveCaret(new(Caret.Line, 0)); EnterInsertMode(); break;
            case 'A': MoveCaret(new(Caret.Line, Line.Length)); EnterInsertMode(); break;
            case 'h': for (int i = 0; i < repeat; i++) MoveHorizontal(-1); break;
            case 'l': for (int i = 0; i < repeat; i++) MoveHorizontal(1); break;
            case 'j': MoveVertical(repeat); break;
            case 'k': MoveVertical(-repeat); break;
            case '0': MoveCaret(new(Caret.Line, 0)); break;
            case '$': MoveCaret(new(Caret.Line, Line.Length)); break;
            case 'G': MoveCaret(new(hasCount ? repeat - 1 : Document.LineCount - 1, 0)); break;
            case 'w': for (int i = 0; i < repeat; i++) MoveWord(1); break;
            case 'b': for (int i = 0; i < repeat; i++) MoveWord(-1); break;
            case 'x': for (int i = 0; i < repeat; i++) DeleteForward(); break;
            case 'u': for (int i = 0; i < repeat; i++) Undo(); break;
            case 'p': PasteYank(false); break;
            case 'P': PasteYank(true); break;
            case 'o': OpenLine(false); break;
            case 'O': OpenLine(true); break;
            case ':': Mode = EditorMode.CommandLine; _commandText = ""; break;
            case '/': Mode = EditorMode.Search; _commandText = ""; break;
            case 'n': FindNext(_lastSearch, _lastSearchMatchCase); break;
            case 'N': FindNext(_lastSearch, _lastSearchMatchCase, backwards: true); break;
            case '\u0012': Redo(); break;
            default: StatusMessage = "COMMAND — i: insert, :help: commands"; break;
        }
    }
    private void YankLines(int count)
    {
        int end = Math.Min(Document.LineCount - 1, Caret.Line + count - 1);
        _yank = Document.GetText(new(new(Caret.Line, 0), new(end, Document.GetLine(end).Length))) + "\n";
        _lineYank = true;
        SetStatus($"Yanked {end - Caret.Line + 1} line(s)");
    }
    private void DeleteLines(int count)
    {
        if (!CanChange()) return;
        YankLines(count);
        int end = Math.Min(Document.LineCount - 1, Caret.Line + count - 1);
        TextRange range;
        if (end + 1 < Document.LineCount) range = new(new(Caret.Line, 0), new(end + 1, 0));
        else if (Caret.Line > 0) range = new(new(Caret.Line - 1, Document.GetLine(Caret.Line - 1).Length), Document.End);
        else range = new(new(0, 0), Document.End);
        ApplyEdit(range, "", new(Math.Min(Caret.Line, Document.LineCount - (end - Caret.Line + 1) - 1), 0));
    }
    private void PasteYank(bool before)
    {
        if (_yank.Length == 0 || !CanChange()) return;
        if (_lineYank)
        {
            bool last = !before && Caret.Line == Document.LineCount - 1;
            int targetLine = before ? Caret.Line : Caret.Line + 1;
            TextPosition insert = last ? Document.End : new(targetLine, 0);
            string text = last ? "\n" + _yank[..^1] : _yank;
            ApplyEdit(new(insert, insert), text, new(targetLine, 0));
        }
        else InsertText(_yank);
    }
    private void OpenLine(bool before)
    {
        if (!CanChange()) return;
        string indentation = AutoIndent ? LeadingIndent(Line, Line.Length) : "";
        TextPosition position = before ? new(Caret.Line, 0) : new(Caret.Line, Line.Length);
        string inserted = before ? indentation + "\n" : "\n" + indentation;
        ApplyEdit(new(position, position), inserted,
            before ? new(Caret.Line, indentation.Length) : new(Caret.Line + 1, indentation.Length));
        EnterInsertMode();
    }
    private void CancelPending() { _pending = '\0'; _count = 0; }
    private void RaiseHost(HostCommand command, string? argument = null, bool force = false) => HostCommandRequested?.Invoke(this, new(command, argument, force));
    private void DocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        bool textChanged = _observedRevision != Document.Revision;
        _observedRevision = Document.Revision;
        if (_insideEdit) return;
        if (textChanged) ClearHistory();
        Caret = Document.Clamp(Caret);
        Anchor = Anchor is { } anchor ? Document.Clamp(anchor) : null;
        Notify();
    }
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);
}
