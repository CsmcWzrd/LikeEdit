using System.Text;
using LikeEdit.Core;

namespace LikeEdit.Tests;

public static class CoreTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Document: empty document has one line", () =>
        {
            var d = new TextDocument();
            AssertEx.Equal(1, d.LineCount); AssertEx.Equal("", d.Text); AssertEx.False(d.IsDirty);
        });
        test("Document: mixed endings normalize and preserve final newline", () =>
        {
            var d = new TextDocument("a\r\nb\r\nc\nd\r");
            AssertEx.Equal("a\nb\nc\nd\n", d.Text); AssertEx.Equal("\r\n", d.NewLine); AssertEx.Equal(5, d.LineCount);
        });
        test("Document: invalid UTF-16 and NUL rejected", () =>
        {
            AssertEx.Throws<EncoderFallbackException>(() => new TextDocument("\ud800"));
            AssertEx.Throws<ArgumentException>(() => new TextDocument("a\0b"));
        });
        test("Document: position order and range normalization", () =>
        {
            var range = new TextRange(new(2, 0), new(1, 9)).Normalized;
            AssertEx.Equal(new TextPosition(1, 9), range.Start); AssertEx.True(new TextPosition(1, 99) < new TextPosition(2, 0));
        });
        test("Document: offsets roundtrip across newline", () =>
        {
            var d = new TextDocument("ab\ncd\n");
            for (int i = 0; i <= d.Text.Length; i++) AssertEx.Equal(i, d.ToOffset(d.FromOffset(i)));
            AssertEx.Equal(new TextPosition(2, 0), d.End);
        });
        test("Document: multiline selected text", () =>
        {
            var d = new TextDocument("first\nsecond\nthird");
            AssertEx.Equal("rst\nsecond\nth", d.GetText(new(new(0, 2), new(2, 2))));
        });
        test("Editing: insert split and join", () =>
        {
            using var s = new EditorSession(new("abc")); s.EnterInsertMode(); s.MoveCaret(new(0, 1));
            s.HandleKey(EditorKey.Enter); AssertEx.Equal("a\nbc", s.Document.Text);
            s.HandleKey(EditorKey.Backspace); AssertEx.Equal("abc", s.Document.Text); AssertEx.Equal(new TextPosition(0, 1), s.Caret);
        });
        test("Editing: delete forward joins lines", () =>
        {
            using var s = new EditorSession(new("a\nb")); s.MoveCaret(new(0, 1)); s.HandleKey(EditorKey.Delete);
            AssertEx.Equal("ab", s.Document.Text); s.Undo(); AssertEx.Equal("a\nb", s.Document.Text);
        });
        test("Editing: multiline paste one undo unit", () =>
        {
            using var s = new EditorSession(new("ab")); s.MoveCaret(new(0, 1)); s.InsertText("X\r\nY");
            AssertEx.Equal("aX\nYb", s.Document.Text); AssertEx.Equal(new TextPosition(1, 1), s.Caret);
            s.Undo(); AssertEx.Equal("ab", s.Document.Text); AssertEx.False(s.Document.IsDirty);
            s.Redo(); AssertEx.Equal("aX\nYb", s.Document.Text);
        });
        test("Editing: reversed selection replacement", () =>
        {
            using var s = new EditorSession(new("abcdef")); s.MoveCaret(new(0, 5)); s.MoveCaret(new(0, 1), true);
            AssertEx.Equal("bcde", s.SelectedText); s.ReplaceSelection("!"); AssertEx.Equal("a!f", s.Document.Text);
            s.Undo(); AssertEx.Equal("abcdef", s.Document.Text); AssertEx.Equal("bcde", s.SelectedText);
        });
        test("Editing: select all delete leaves one empty line", () =>
        {
            using var s = new EditorSession(new("a\nb\n")); s.SelectAll(); s.DeleteSelection();
            AssertEx.Equal(1, s.Document.LineCount); AssertEx.Equal("", s.Document.Text); s.Undo(); AssertEx.Equal("a\nb\n", s.Document.Text);
        });
        test("Editing: empty operations do not create undo entries", () =>
        {
            using var s = new EditorSession(); s.InsertText(""); s.DeleteSelection(); s.HandleKey(EditorKey.Delete);
            AssertEx.False(s.CanUndo); AssertEx.False(s.Document.IsDirty);
        });
        test("Editing: invalid insertion leaves document and journal intact", () =>
        {
            using var s = new EditorSession(new("ok")); AssertEx.Throws<ArgumentException>(() => s.InsertText("\0"));
            AssertEx.Equal("ok", s.Document.Text); AssertEx.False(s.CanUndo);
        });
        test("Undo: savepoint survives undo and redo", () =>
        {
            using var s = new EditorSession(); s.InsertText("a"); s.Document.MarkSaved(); s.InsertText("b");
            AssertEx.True(s.Document.IsDirty); s.Undo(); AssertEx.False(s.Document.IsDirty); s.Undo(); AssertEx.True(s.Document.IsDirty);
            s.Redo(); AssertEx.False(s.Document.IsDirty); s.Redo(); AssertEx.Equal("ab", s.Document.Text);
        });
        test("Undo: branch invalidates redo without reusing savepoint", () =>
        {
            using var s = new EditorSession(); s.InsertText("a"); s.Document.MarkSaved(); s.Undo(); s.InsertText("b");
            AssertEx.False(s.CanRedo); AssertEx.True(s.Document.IsDirty); AssertEx.Equal("b", s.Document.Text);
        });
        test("Undo: direct document edit invalidates stale session journal", () =>
        {
            using var s = new EditorSession(); s.InsertText("abc"); s.Document.SetText("replacement");
            AssertEx.False(s.CanUndo); AssertEx.False(s.CanRedo); AssertEx.Equal("replacement", s.Document.Text);
        });
        test("Undo: saving does not erase undo history", () =>
        {
            using var s = new EditorSession(); s.InsertText("abc"); s.Document.MarkSaved();
            AssertEx.True(s.CanUndo); s.Undo(); AssertEx.Equal("", s.Document.Text); AssertEx.True(s.Document.IsDirty);
        });
        test("Read only: insertion deletion undo redo replace cannot modify", () =>
        {
            using var s = new EditorSession(new("abc")); s.InsertText("x"); string before = s.Document.Text; s.ReadOnly = true;
            s.SelectAll(); s.InsertText("no"); s.DeleteSelection(); s.HandleKey(EditorKey.Delete); s.Undo(); s.Redo(); s.ReplaceAll("a", "b");
            AssertEx.Equal(before, s.Document.Text);
        });
        test("Unicode: surrogate pair navigates and deletes as one unit", () =>
        {
            using var s = new EditorSession(new("a😀b")); s.MoveCaret(new(0, 1)); s.HandleKey(EditorKey.Right);
            AssertEx.Equal(3, s.Caret.Column); s.EnterInsertMode(); s.HandleKey(EditorKey.Backspace); AssertEx.Equal("ab", s.Document.Text);
            s.Undo(); AssertEx.Equal("a😀b", s.Document.Text);
        });
        test("Unicode: combining sequence navigates and deletes together", () =>
        {
            using var s = new EditorSession(new("a\u0301b")); s.MoveCaret(new(0, 1)); AssertEx.Equal(0, s.Caret.Column);
            s.HandleKey(EditorKey.Right); AssertEx.Equal(2, s.Caret.Column); s.EnterInsertMode(); s.HandleKey(EditorKey.Backspace);
            AssertEx.Equal("b", s.Document.Text); s.Undo(); AssertEx.Equal("a\u0301b", s.Document.Text);
        });
        test("Unicode: adding combining mark is exactly reversible", () =>
        {
            using var s = new EditorSession(new("a")); s.MoveCaret(new(0, 1)); s.InsertText("\u0301");
            AssertEx.Equal("a\u0301", s.Document.Text); s.Undo(); AssertEx.Equal("a", s.Document.Text); s.Redo(); AssertEx.Equal("a\u0301", s.Document.Text);
        });
        test("Unicode: insertion before combining mark places caret after resulting grapheme", () =>
        {
            using var s = new EditorSession(new("\u0301b")); s.InsertText("a");
            AssertEx.Equal("a\u0301b", s.Document.Text); AssertEx.Equal(2, s.Caret.Column);
            s.Undo(); AssertEx.Equal("\u0301b", s.Document.Text); s.Redo(); AssertEx.Equal(2, s.Caret.Column);
        });
        test("Unicode: line join with combining mark keeps caret at valid following boundary", () =>
        {
            using var s = new EditorSession(new("a\n\u0301b")); s.MoveCaret(new(1, 0)); s.EnterInsertMode(); s.HandleKey(EditorKey.Backspace);
            AssertEx.Equal("a\u0301b", s.Document.Text); AssertEx.Equal(2, s.Caret.Column); s.Undo(); AssertEx.Equal("a\n\u0301b", s.Document.Text);
        });
        test("Unicode: emoji family is one text element", () =>
        {
            const string family = "👨‍👩‍👧‍👦";
            using var s = new EditorSession(new(family + "!")); s.HandleKey(EditorKey.Right);
            AssertEx.Equal(family.Length, s.Caret.Column); s.EnterInsertMode(); s.HandleKey(EditorKey.Backspace); AssertEx.Equal("!", s.Document.Text);
        });
        test("Navigation: vertical desired column preserved through short line", () =>
        {
            using var s = new EditorSession(new("abcdef\nx\nabcdef")); s.MoveCaret(new(0, 5)); s.HandleKey(EditorKey.Down);
            AssertEx.Equal(1, s.Caret.Column); s.HandleKey(EditorKey.Down); AssertEx.Equal(5, s.Caret.Column);
        });
        test("Navigation: shift arrows select and ordinary arrow collapses", () =>
        {
            using var s = new EditorSession(new("abcd")); s.MoveCaret(new(0, 1)); s.HandleKey(EditorKey.Right, EditorModifiers.Shift);
            s.HandleKey(EditorKey.Right, EditorModifiers.Shift); AssertEx.Equal("bc", s.SelectedText);
            s.HandleKey(EditorKey.Left); AssertEx.Equal(1, s.Caret.Column); AssertEx.False(s.HasSelection);
        });
        test("Navigation: document home/end and page clamps", () =>
        {
            using var s = new EditorSession(new("a\nb\nc")); s.HandleKey(EditorKey.End, EditorModifiers.Control);
            AssertEx.Equal(new TextPosition(2, 1), s.Caret); s.HandleKey(EditorKey.PageUp); AssertEx.Equal(0, s.Caret.Line);
            s.HandleKey(EditorKey.Home, EditorModifiers.Control); AssertEx.Equal(new TextPosition(0, 0), s.Caret);
        });
        test("Escape: four presses emit once and preserve document", () =>
        {
            using var s = new EditorSession(new("keep")); int exits = 0; s.ExitRequested += (_, _) => exits++;
            s.EnterInsertMode(); for (int i = 1; i <= 3; i++) { s.HandleKey(EditorKey.Escape); AssertEx.Equal(i, s.EscapeCount); AssertEx.Equal(0, exits); }
            AssertEx.Equal(EditorMode.Command, s.Mode); s.HandleKey(EditorKey.Escape); AssertEx.Equal(1, exits); AssertEx.Equal(0, s.EscapeCount);
            AssertEx.Equal("keep", s.Document.Text); s.HandleKey(EditorKey.Escape); AssertEx.Equal(1, exits);
        });
        test("Escape: held-key repeats do not count", () =>
        {
            using var s = new EditorSession(); int exits = 0; s.ExitRequested += (_, _) => exits++;
            s.HandleKey(EditorKey.Escape); for (int i = 0; i < 30; i++) s.HandleKey(EditorKey.Escape, isRepeat: true);
            AssertEx.Equal(1, s.EscapeCount); AssertEx.Equal(0, exits);
        });
        test("Escape: intervening ignored key and text reset sequence", () =>
        {
            using var s = new EditorSession(); s.HandleKey(EditorKey.Escape); s.HandleKey(EditorKey.Escape); s.HandleKey(EditorKey.None);
            AssertEx.Equal(0, s.EscapeCount); s.HandleKey(EditorKey.Escape); s.HandleText("?"); AssertEx.Equal(0, s.EscapeCount);
        });
        test("Escape: independent editors cannot combine counters", () =>
        {
            using var a = new EditorSession(); using var b = new EditorSession(); int exitsA = 0, exitsB = 0;
            a.ExitRequested += (_, _) => exitsA++; b.ExitRequested += (_, _) => exitsB++;
            for (int i = 0; i < 3; i++) a.HandleKey(EditorKey.Escape); b.HandleKey(EditorKey.Escape);
            AssertEx.Equal(0, exitsA); AssertEx.Equal(0, exitsB); AssertEx.Equal(3, a.EscapeCount); AssertEx.Equal(1, b.EscapeCount);
            a.ResetEscapeSequence(); a.HandleKey(EditorKey.Escape); AssertEx.Equal(0, exitsA);
        });
        test("Escape: prompt cancels on first press and still counts", () =>
        {
            using var s = new EditorSession(); s.HandleText(":w discard"); AssertEx.Equal(":w discard", s.Prompt);
            s.HandleKey(EditorKey.Escape); AssertEx.Equal("", s.Prompt); AssertEx.Equal(EditorMode.Command, s.Mode); AssertEx.Equal(1, s.EscapeCount);
        });
        test("Vi: insert append home end", () =>
        {
            using var s = new EditorSession(new("abc")); s.HandleText("A"); s.HandleText("!"); AssertEx.Equal("abc!", s.Document.Text);
            s.HandleKey(EditorKey.Escape); s.HandleText("I"); s.HandleText("?"); AssertEx.Equal("?abc!", s.Document.Text);
        });
        test("Vi: text chunk switching into Insert preserves surrogate pairs", () =>
        {
            using var s = new EditorSession(); s.HandleText("i😀"); AssertEx.Equal("😀", s.Document.Text);
        });
        test("Vi: counted moves and gg G", () =>
        {
            using var s = new EditorSession(new("a\nb\nc\nd")); s.HandleText("2j"); AssertEx.Equal(2, s.Caret.Line);
            s.HandleText("gg"); AssertEx.Equal(0, s.Caret.Line); s.HandleText("G"); AssertEx.Equal(3, s.Caret.Line); s.HandleText("1G"); AssertEx.Equal(0, s.Caret.Line);
        });
        test("Vi: dd at beginning middle and final line", () =>
        {
            using var s = new EditorSession(new("a\nb\nc")); s.HandleText("dd"); AssertEx.Equal("b\nc", s.Document.Text); s.Undo();
            s.MoveCaret(new(1, 0)); s.HandleText("dd"); AssertEx.Equal("a\nc", s.Document.Text); s.Undo();
            s.MoveCaret(new(2, 0)); s.HandleText("dd"); AssertEx.Equal("a\nb", s.Document.Text); s.Undo(); AssertEx.Equal("a\nb\nc", s.Document.Text);
        });
        test("Vi: counted dd one undo unit", () =>
        {
            using var s = new EditorSession(new("a\nb\nc\nd")); s.HandleText("2dd"); AssertEx.Equal("c\nd", s.Document.Text);
            s.Undo(); AssertEx.Equal("a\nb\nc\nd", s.Document.Text);
        });
        test("Vi: yy p register isolated between instances", () =>
        {
            using var a = new EditorSession(new("a\nb")); using var b = new EditorSession(new("x"));
            a.HandleText("yyp"); AssertEx.Equal("a\na\nb", a.Document.Text); b.HandleText("p"); AssertEx.Equal("x", b.Document.Text);
        });
        test("Vi: open line above and below", () =>
        {
            using var s = new EditorSession(new("a\nb")); s.HandleText("o"); AssertEx.Equal("a\n\nb", s.Document.Text); AssertEx.Equal(new TextPosition(1, 0), s.Caret);
            s.Undo(); s.MoveCaret(new(0, 0)); s.HandleKey(EditorKey.Escape); s.HandleText("O"); AssertEx.Equal("\na\nb", s.Document.Text); AssertEx.Equal(new TextPosition(0, 0), s.Caret);
        });
        test("Vi: word movement crosses punctuation and lines", () =>
        {
            using var s = new EditorSession(new("one two\nthree")); s.HandleText("w"); AssertEx.Equal(new TextPosition(0, 4), s.Caret);
            s.HandleText("w"); AssertEx.Equal(new TextPosition(1, 0), s.Caret); s.HandleText("b"); AssertEx.Equal(new TextPosition(0, 4), s.Caret);
        });
        test("Navigation: word motions cannot stall inside joined emoji", () =>
        {
            const string family = "👨‍👩‍👧‍👦";
            using var s = new EditorSession(new(family + " next"));
            s.HandleText("w"); AssertEx.Equal(family.Length + 1, s.Caret.Column);
            s.HandleText("b"); AssertEx.Equal(0, s.Caret.Column);
            s.HandleKey(EditorKey.Right, EditorModifiers.Control | EditorModifiers.Shift);
            AssertEx.Equal(family + " ", s.SelectedText);
        });
        test("Navigation: backward words skip blank lines and retain combining text", () =>
        {
            using var s = new EditorSession(new("one e\u0301\n  \n next"));
            s.MoveCaret(new(2, 1)); s.HandleText("b"); AssertEx.Equal(new TextPosition(0, 4), s.Caret);
            s.HandleText("b"); AssertEx.Equal(new TextPosition(0, 0), s.Caret);
        });
        test("Ex: commands delegate exact arguments and force flags", () =>
        {
            using var s = new EditorSession(); var calls = new List<HostCommandEventArgs>(); s.HostCommandRequested += (_, e) => calls.Add(e);
            s.ExecuteCommand(":w C:\\some folder\\test.cs"); s.ExecuteCommand(":bd!"); s.ExecuteCommand(":wq"); s.ExecuteCommand(":set nonumber");
            AssertEx.Equal(HostCommand.Save, calls[0].Command); AssertEx.Equal("C:\\some folder\\test.cs", calls[0].Argument);
            AssertEx.True(calls[1].Force); AssertEx.Equal(HostCommand.Close, calls[1].Command); AssertEx.Equal(HostCommand.SaveAndQuit, calls[2].Command);
            AssertEx.Equal("nonumber", calls[3].Argument);
        });
        test("Ex: Enter dispatches prompt once", () =>
        {
            using var s = new EditorSession(); int calls = 0; s.HostCommandRequested += (_, _) => calls++;
            s.HandleText(":new"); s.HandleKey(EditorKey.Enter); AssertEx.Equal(1, calls); AssertEx.Equal(EditorMode.Command, s.Mode);
        });
        test("Ex: prompt backspace handles grapheme and exits empty prompt", () =>
        {
            using var s = new EditorSession(); s.HandleText(":😀"); s.HandleKey(EditorKey.Backspace); AssertEx.Equal(":", s.Prompt);
            s.HandleKey(EditorKey.Backspace); AssertEx.Equal(EditorMode.Command, s.Mode);
        });
        test("Search: forward wraps and backward finds previous", () =>
        {
            using var s = new EditorSession(new("foo bar foo")); AssertEx.True(s.FindNext("foo")); AssertEx.Equal(3, s.Caret.Column);
            AssertEx.True(s.FindNext("foo")); AssertEx.Equal(11, s.Caret.Column); AssertEx.True(s.FindNext("foo")); AssertEx.Equal(3, s.Caret.Column);
            AssertEx.True(s.FindNext("foo", backwards: true)); AssertEx.Equal(11, s.Caret.Column);
        });
        test("Search: case setting and multiline match", () =>
        {
            using var s = new EditorSession(new("Abc\ndef")); AssertEx.False(s.FindNext("abc", true)); AssertEx.True(s.FindNext("abc\ndef"));
            AssertEx.Equal("Abc\ndef", s.SelectedText);
        });
        test("Search: command prompt and n repeat", () =>
        {
            using var s = new EditorSession(new("x x")); s.HandleText("/x"); s.HandleKey(EditorKey.Enter); AssertEx.Equal(1, s.Caret.Column);
            s.HandleText("n"); AssertEx.Equal(3, s.Caret.Column);
        });
        test("Replace all: nonoverlapping literal replacement and atomic undo", () =>
        {
            using var s = new EditorSession(new("Aa aa aaaa")); AssertEx.Equal(4, s.ReplaceAll("aa", "aa!"));
            AssertEx.Equal("aa! aa! aa!aa!", s.Document.Text); s.Undo(); AssertEx.Equal("Aa aa aaaa", s.Document.Text);
        });
        test("Replace all: empty pattern is a no-op", () =>
        {
            using var s = new EditorSession(new("abc")); AssertEx.Equal(0, s.ReplaceAll("", "z")); AssertEx.False(s.CanUndo);
        });
        test("Events: first changed line tracks mutation and undo", () =>
        {
            using var s = new EditorSession(new("a\nb\nc")); var first = new List<int>(); s.Document.Changed += (_, e) => first.Add(e.FirstChangedLine);
            s.MoveCaret(new(1, 1)); s.InsertText("!"); s.Undo(); AssertEx.Equal(2, first.Count); AssertEx.True(first.All(x => x == 1));
        });
        test("Independent editors: document undo modes and selections isolated", () =>
        {
            using var a = new EditorSession(new("a")); using var b = new EditorSession(new("b")); a.EnterInsertMode(); a.SelectAll(); a.InsertText("A");
            AssertEx.Equal("b", b.Document.Text); AssertEx.Equal(EditorMode.Command, b.Mode); AssertEx.False(b.CanUndo); a.Undo(); AssertEx.Equal("a", a.Document.Text);
        });
        test("Disposal: unsubscribes and rejects further interaction", () =>
        {
            var d = new TextDocument(); var s = new EditorSession(d); int changes = 0; s.Changed += (_, _) => changes++;
            s.Dispose(); d.SetText("after"); AssertEx.Equal(0, changes); AssertEx.Throws<ObjectDisposedException>(() => s.HandleKey(EditorKey.Right));
        });
        test("Files: BOM CRLF Unicode and final newline roundtrip", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "नमस्ते.cs"); byte[] original = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("😀\r\nend\r\n")).ToArray();
            File.WriteAllBytes(path, original); var d = TextDocument.Load(path); AssertEx.True(d.HasUtf8Bom); AssertEx.Equal("\r\n", d.NewLine); d.Save();
            AssertEx.True(original.SequenceEqual(File.ReadAllBytes(path))); AssertEx.False(d.IsDirty);
        }));
        test("Files: no BOM and no trailing newline preserved", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "file.txt"); File.WriteAllText(path, "abc\ndef", new UTF8Encoding(false));
            var d = TextDocument.Load(path); d.Save(); AssertEx.Equal("abc\ndef", File.ReadAllText(path)); AssertEx.False(d.HasUtf8Bom);
        }));
        test("Files: new save creates path and clean savepoint", () => WithDirectory(dir =>
        {
            using var s = new EditorSession(); s.InsertText("new"); string path = Path.Combine(dir, "new.txt"); s.Document.Save(path);
            AssertEx.Equal(Path.GetFullPath(path), s.Document.FilePath); AssertEx.False(s.Document.IsDirty); s.Undo(); AssertEx.True(s.Document.IsDirty);
        }));
        test("Files: invalid UTF-8 rejected", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "bad.txt"); File.WriteAllBytes(path, [0xc3, 0x28]);
            AssertEx.Throws<DecoderFallbackException>(() => TextDocument.Load(path));
        }));
        test("Files: binary NUL rejected", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "bad.txt"); File.WriteAllBytes(path, [0x61, 0, 0x62]);
            AssertEx.Throws<ArgumentException>(() => TextDocument.Load(path));
        }));
        test("Files: oversized sparse file rejected before reading", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "large.txt"); using (var f = File.Create(path)) f.SetLength(TextDocument.MaximumFileBytes + 1);
            AssertEx.Throws<IOException>(() => TextDocument.Load(path));
        }));
        test("Files: external modifications protected", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "file.txt"); File.WriteAllText(path, "original"); var d = TextDocument.Load(path); d.SetText("mine");
            File.WriteAllText(path, "external"); AssertEx.Throws<IOException>(() => d.Save()); AssertEx.Equal("external", File.ReadAllText(path)); AssertEx.True(d.IsDirty);
        }));
        test("Files: failed save preserves buffer and leaves no temp file", () => WithDirectory(dir =>
        {
            var d = new TextDocument("original"); d.SetText("new"); AssertEx.Throws<DirectoryNotFoundException>(() => d.Save(Path.Combine(dir, "missing", "x.txt")));
            AssertEx.True(d.IsDirty); AssertEx.Equal("new", d.Text); AssertEx.Equal(0, Directory.GetFiles(dir).Length);
        }));
        test("Files: atomic replacement leaves no temporary files", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "file.txt"); File.WriteAllText(path, "old"); var d = TextDocument.Load(path); d.SetText("new"); d.Save();
            AssertEx.Equal("new", File.ReadAllText(path)); AssertEx.Equal(1, Directory.GetFiles(dir).Length);
        }));
        test("Files: save through symbolic link is rejected safely", () =>
        {
            if (OperatingSystem.IsWindows()) return; // Creating symlinks on Windows can require a privilege not available to CI.
            WithDirectory(dir =>
            {
                string target = Path.Combine(dir, "target.txt"), link = Path.Combine(dir, "link.txt"); File.WriteAllText(target, "target"); File.CreateSymbolicLink(link, target);
                var d = TextDocument.Load(link); d.SetText("changed"); AssertEx.Throws<IOException>(() => d.Save()); AssertEx.Equal("target", File.ReadAllText(target));
            });
        });
        test("Properties: newline and BOM changes mark document dirty", () =>
        {
            var d = new TextDocument("x"); d.HasUtf8Bom = true; AssertEx.True(d.IsDirty); d.MarkSaved();
            d.NewLine = d.NewLine == "\n" ? "\r\n" : "\n"; AssertEx.True(d.IsDirty); AssertEx.Throws<ArgumentException>(() => d.NewLine = "bad");
        });
        test("Formatting: reverted BOM and newline return to the saved state", () =>
        {
            var d = new TextDocument("text\n");
            d.HasUtf8Bom = true; AssertEx.True(d.IsDirty);
            d.HasUtf8Bom = false; AssertEx.False(d.IsDirty);
            d.NewLine = "\r\n"; AssertEx.True(d.IsDirty);
            d.NewLine = "\n"; AssertEx.False(d.IsDirty);
        });
        test("Formatting: file format changes preserve text undo and redo", () =>
        {
            using var s = new EditorSession(new("a\n"));
            s.InsertText("b"); long revision = s.Document.Revision;
            s.Document.HasUtf8Bom = true; s.Document.NewLine = "\r\n";
            AssertEx.Equal(revision, s.Document.Revision); AssertEx.True(s.CanUndo);
            s.Undo(); AssertEx.Equal("a\n", s.Document.Text); AssertEx.True(s.Document.IsDirty);
            s.Document.HasUtf8Bom = false; s.Document.NewLine = "\n";
            AssertEx.False(s.Document.IsDirty); AssertEx.True(s.CanRedo);
            s.Redo(); AssertEx.Equal("ba\n", s.Document.Text);
        });
        test("Formatting: changed events distinguish content format and savepoint", () =>
        {
            var d = new TextDocument(); var events = new List<DocumentChangeKind>();
            d.Changed += (_, e) => events.Add(e.Kind);
            d.SetText("a"); d.HasUtf8Bom = true; d.MarkSaved();
            AssertEx.Equal(DocumentChangeKind.Content, events[0]);
            AssertEx.Equal(DocumentChangeKind.Format, events[1]);
            AssertEx.Equal(DocumentChangeKind.SavePoint, events[2]);
        });
        test("Recovery marker: empty draft stays dirty until explicitly saved", () =>
        {
            using var s = new EditorSession(); s.Document.MarkModified();
            AssertEx.True(s.Document.IsDirty); AssertEx.Equal("", s.Document.Text);
            s.InsertText("x"); s.Undo(); AssertEx.True(s.Document.IsDirty);
            s.Document.MarkSaved(); AssertEx.False(s.Document.IsDirty);
        });
        test("Search: literal partial graphemes never select unrelated characters", () =>
        {
            using var s = new EditorSession(new("e\u0301 e"));
            AssertEx.True(s.FindNext("e")); AssertEx.Equal("e", s.SelectedText); AssertEx.Equal(4, s.Caret.Column);
            AssertEx.False(s.FindNext("\u0301"));
            AssertEx.True(s.FindNext("e\u0301")); AssertEx.Equal("e\u0301", s.SelectedText);
        });
        test("Replace all: partial graphemes are preserved", () =>
        {
            using var s = new EditorSession(new("e\u0301 e e\u0301"));
            AssertEx.Equal(1, s.ReplaceAll("e", "a")); AssertEx.Equal("e\u0301 a e\u0301", s.Document.Text);
            s.Undo(); AssertEx.Equal("e\u0301 e e\u0301", s.Document.Text);
            AssertEx.Equal(0, s.ReplaceAll("\u0301", ""));
            AssertEx.Equal(2, s.ReplaceAll("e\u0301", "z")); AssertEx.Equal("z e z", s.Document.Text);
        });
        test("Search: emoji subcomponents are not individual matches", () =>
        {
            using var s = new EditorSession(new("👨‍👩‍👧‍👦 👩"));
            AssertEx.True(s.FindNext("👩")); AssertEx.Equal("👩", s.SelectedText); AssertEx.Equal(s.Document.End, s.Caret);
            AssertEx.Equal(1, s.ReplaceAll("👩", "person")); AssertEx.Equal("👨‍👩‍👧‍👦 person", s.Document.Text);
        });
        test("Search: invalid UTF16 query and replacement do not mutate text", () =>
        {
            using var s = new EditorSession(new("😀 valid"));
            AssertEx.Throws<EncoderFallbackException>(() => s.FindNext("\ud83d"));
            AssertEx.Throws<EncoderFallbackException>(() => s.ReplaceAll("valid", "\udc00"));
            AssertEx.Equal("😀 valid", s.Document.Text); AssertEx.False(s.CanUndo);
        });
        test("Search: backward search handles overlapping boundary matches", () =>
        {
            using var s = new EditorSession(new("aaaa")); s.MoveCaret(new(0, 3));
            AssertEx.True(s.FindNext("aa", backwards: true)); AssertEx.Equal(new TextPosition(0, 1), s.Selection.Start);
            AssertEx.Equal(new TextPosition(0, 3), s.Selection.End);
            AssertEx.True(s.FindNext("aa", backwards: true)); AssertEx.Equal(new TextPosition(0, 2), s.Selection.Start);
        });
        test("Search: command repeats preserve case sensitivity", () =>
        {
            using var s = new EditorSession(new("A a A")); AssertEx.True(s.FindNext("A", true));
            s.HandleText("n"); AssertEx.Equal(5, s.Caret.Column);
            s.HandleText("N"); AssertEx.Equal(1, s.Caret.Column);
        });
        test("Escape: modified Escape resets and does not count", () =>
        {
            using var s = new EditorSession(); s.HandleKey(EditorKey.Escape); s.HandleKey(EditorKey.Escape);
            AssertEx.False(s.HandleKey(EditorKey.Escape, EditorModifiers.Control)); AssertEx.Equal(0, s.EscapeCount);
            AssertEx.False(s.HandleKey(EditorKey.Escape, EditorModifiers.Shift)); AssertEx.Equal(0, s.EscapeCount);
        });
        test("Prompt: batched input cannot embed line breaks in command text", () =>
        {
            using var s = new EditorSession(); s.HandleText(":new\r\n"); AssertEx.Equal(":new", s.Prompt);
        });
        test("Editing settings: tabs default literal and optional spaces align stops", () =>
        {
            using var s = new EditorSession(new("a")); s.MoveCaret(s.Document.End); s.EnterInsertMode();
            s.HandleKey(EditorKey.Tab); AssertEx.Equal("a\t", s.Document.Text);
            s.InsertSpacesForTab = true; s.HandleKey(EditorKey.Tab); AssertEx.Equal("a\t    ", s.Document.Text);
            s.Undo(); AssertEx.Equal("a\t", s.Document.Text);
            s.MoveCaret(new(0, 1)); s.HandleKey(EditorKey.Tab); AssertEx.Equal("a   \t", s.Document.Text);
        });
        test("Editing settings: autoindent Enter is one reversible operation", () =>
        {
            using var s = new EditorSession(new("\t  hello")) { AutoIndent = true };
            s.MoveCaret(s.Document.End); s.EnterInsertMode(); s.HandleKey(EditorKey.Enter);
            AssertEx.Equal("\t  hello\n\t  ", s.Document.Text); AssertEx.Equal(new TextPosition(1, 3), s.Caret);
            s.Undo(); AssertEx.Equal("\t  hello", s.Document.Text); s.Redo(); AssertEx.Equal("\t  hello\n\t  ", s.Document.Text);
        });
        test("Editing settings: autoindent preserves selection prefix and pasted newlines", () =>
        {
            using var s = new EditorSession(new("    hello")) { AutoIndent = true };
            s.MoveCaret(new(0, 2)); s.MoveCaret(new(0, 4), true); s.EnterInsertMode(); s.HandleKey(EditorKey.Enter);
            AssertEx.Equal("  \n  hello", s.Document.Text);
            s.MoveCaret(s.Document.End); s.InsertText("\nplain"); AssertEx.True(s.Document.Text.EndsWith("\nplain", StringComparison.Ordinal));
        });
        test("Editing settings: o and O copy indentation only when enabled", () =>
        {
            using var s = new EditorSession(new("  hello")) { AutoIndent = true };
            s.HandleText("o"); AssertEx.Equal("  hello\n  ", s.Document.Text); AssertEx.Equal(new TextPosition(1, 2), s.Caret);
            s.Undo(); s.MoveCaret(new(0, 0)); s.HandleKey(EditorKey.Escape); s.HandleText("O");
            AssertEx.Equal("  \n  hello", s.Document.Text); AssertEx.Equal(new TextPosition(0, 2), s.Caret);
        });
        test("Editing settings: each session retains independent options", () =>
        {
            using var a = new EditorSession { AutoIndent = true, InsertSpacesForTab = true };
            using var b = new EditorSession(); AssertEx.False(b.AutoIndent); AssertEx.False(b.InsertSpacesForTab);
        });
        test("Vi: uppercase P pastes yanked lines before the caret line", () =>
        {
            using var s = new EditorSession(new("a\nb")); s.HandleText("yyjP");
            AssertEx.Equal("a\na\nb", s.Document.Text); AssertEx.Equal(new TextPosition(1, 0), s.Caret);
            s.Undo(); AssertEx.Equal("a\nb", s.Document.Text);
        });
        test("Undo budget: oldest edits are evicted without changing current text", () =>
        {
            using var s = new EditorSession { MaximumUndoEntries = 2 };
            s.InsertText("a"); s.InsertText("b"); s.InsertText("c");
            AssertEx.Equal("abc", s.Document.Text); AssertEx.Equal(2, s.UndoEntryCount);
            s.Undo(); s.Undo(); AssertEx.Equal("a", s.Document.Text); AssertEx.False(s.CanUndo);
            AssertEx.True(s.Document.IsDirty); s.Redo(); s.Redo(); AssertEx.Equal("abc", s.Document.Text);
        });
        test("Undo budget: reducing history keeps reachable redo order", () =>
        {
            using var s = new EditorSession(); s.InsertText("a"); s.InsertText("b"); s.InsertText("c");
            s.Undo(); s.Undo(); s.Undo(); s.MaximumUndoEntries = 2;
            s.Redo(); s.Redo(); AssertEx.Equal("ab", s.Document.Text); AssertEx.False(s.CanRedo);
        });
        test("Undo budget: oversized edits clear incompatible history but retain data", () =>
        {
            using var s = new EditorSession { UndoMemoryLimitBytes = 160 };
            s.InsertText("a"); AssertEx.True(s.CanUndo);
            s.InsertText(new string('b', 100)); AssertEx.Equal(101, s.Document.Text.Length);
            AssertEx.False(s.CanUndo); AssertEx.False(s.CanRedo); AssertEx.Equal(0L, s.HistoryBytes);
            AssertEx.True(s.StatusMessage.Contains("undo budget", StringComparison.Ordinal));
            s.InsertText("c"); AssertEx.True(s.CanUndo); s.Undo(); AssertEx.Equal(101, s.Document.Text.Length);
        });
        test("Undo budget: redo branching updates retained byte count", () =>
        {
            using var s = new EditorSession(); s.InsertText("one"); s.InsertText("two");
            long both = s.HistoryBytes; s.Undo(); AssertEx.Equal(both, s.HistoryBytes);
            s.InsertText("x"); AssertEx.True(s.HistoryBytes < both); AssertEx.False(s.CanRedo);
            s.MaximumUndoEntries = 0; AssertEx.Equal(0L, s.HistoryBytes); AssertEx.False(s.CanUndo);
            AssertEx.Throws<ArgumentOutOfRangeException>(() => s.UndoMemoryLimitBytes = -1);
        });
        test("Files: deleted original is an external conflict and is not recreated", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "file.txt"); File.WriteAllText(path, "original");
            var d = TextDocument.Load(path); d.SetText("mine"); File.Delete(path);
            AssertEx.Throws<IOException>(() => d.Save()); AssertEx.False(File.Exists(path)); AssertEx.True(d.IsDirty);
            string alternate = Path.Combine(dir, "recovered.txt"); d.Save(alternate); AssertEx.Equal("mine", File.ReadAllText(alternate));
        }));
        test("Files: changed output after save is detected on the next save", () => WithDirectory(dir =>
        {
            string path = Path.Combine(dir, "file.txt"); var d = new TextDocument("saved");
            d.Save(path); File.WriteAllText(path, "external"); d.SetText("mine");
            AssertEx.Throws<IOException>(() => d.Save()); AssertEx.Equal("external", File.ReadAllText(path));
        }));
        test("Randomized edit journal: 400 mixed edits undo and redo exactly", () =>
        {
            using var s = new EditorSession(new("seed\nline")); var random = new Random(713);
            var history = new List<string> { s.Document.Text };
            for (int i = 0; i < 400; i++)
            {
                string before = s.Document.Text;
                int a = random.Next(before.Length + 1), b = random.Next(before.Length + 1);
                s.MoveCaret(s.Document.FromOffset(a)); s.MoveCaret(s.Document.FromOffset(b), true);
                string insert = i % 7 == 0 ? "\n" : ((char)('a' + random.Next(26))).ToString();
                int start = Math.Min(a, b), end = Math.Max(a, b);
                string expected = before[..start] + insert + before[end..];
                s.InsertText(insert); AssertEx.Equal(expected, s.Document.Text, $"iteration {i}");
                if (expected != before) history.Add(expected);
            }
            for (int i = history.Count - 2; i >= 0; i--) { s.Undo(); AssertEx.Equal(history[i], s.Document.Text, $"undo {i}"); }
            AssertEx.False(s.Document.IsDirty);
            for (int i = 1; i < history.Count; i++) { s.Redo(); AssertEx.Equal(history[i], s.Document.Text, $"redo {i}"); }
        });
    }
    private static void WithDirectory(Action<string> action)
    {
        string directory = Path.Combine(Path.GetTempPath(), "LikeEdit-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { action(directory); }
        finally { Directory.Delete(directory, true); }
    }
}
