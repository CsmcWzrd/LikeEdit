using LikeEdit.Core;

namespace LikeEdit.Syntax;

/// <summary>
/// Per-document lazy lexical cache. An edit preserves the valid prefix, discards every
/// subsequent state, and recomputes only as far as the renderer requests. UI-thread use.
/// </summary>
public sealed class SyntaxCache : IDisposable
{
    private readonly TextDocument _document;
    private readonly List<HighlightResult> _lines = new();
    private ISyntaxHighlighter _highlighter;
    private bool _disposed;

    public SyntaxCache(TextDocument document, ISyntaxHighlighter highlighter)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _highlighter = highlighter ?? throw new ArgumentNullException(nameof(highlighter));
        _document.Changed += DocumentChanged;
    }

    public ISyntaxHighlighter Highlighter
    {
        get => _highlighter;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(value);
            _highlighter = value;
            Invalidate();
        }
    }

    public IReadOnlyList<SyntaxToken> GetLineTokens(int line)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (line < 0 || line >= _document.LineCount) throw new ArgumentOutOfRangeException(nameof(line));
        while (_lines.Count <= line)
        {
            string text = _document.GetLine(_lines.Count);
            LexicalState state = _lines.Count == 0 ? default : _lines[^1].EndState;
            HighlightResult result = _highlighter.HighlightLine(text, state);
            ValidateTokens(text, result.Tokens);
            _lines.Add(result);
        }
        return _lines[line].Tokens;
    }

    public void Invalidate(int firstLine = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (firstLine < 0) throw new ArgumentOutOfRangeException(nameof(firstLine));
        if (firstLine < _lines.Count) _lines.RemoveRange(firstLine, _lines.Count - firstLine);
    }

    private void DocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind == DocumentChangeKind.Content) Invalidate(e.FirstChangedLine);
    }

    private static void ValidateTokens(string text, IReadOnlyList<SyntaxToken> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        int end = 0;
        foreach (SyntaxToken token in tokens)
        {
            if (token.Start < end || token.Length <= 0 || token.Start > text.Length || token.Length > text.Length - token.Start)
                throw new InvalidOperationException("A syntax highlighter returned overlapping or out-of-range UTF-16 token offsets.");
            end = token.Start + token.Length;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _document.Changed -= DocumentChanged;
        _lines.Clear();
        _disposed = true;
    }
}
