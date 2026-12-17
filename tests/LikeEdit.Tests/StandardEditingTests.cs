using LikeEdit.Core;

namespace LikeEdit.Tests;

public static class StandardEditingTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Standard editing: vi prefixes are ordinary text", () =>
        {
            using var session = new EditorSession { UseCommandMode = false };
            int commands = 0;
            session.HostCommandRequested += (_, _) => commands++;
            const string text = "dd:q! /pattern 3gg iA";
            session.HandleText(text);
            AssertEx.Equal(text, session.Document.Text);
            AssertEx.Equal(EditorMode.Insert, session.Mode);
            AssertEx.Equal(0, commands);
            AssertEx.Equal("", session.Prompt);
        });
        test("Standard editing: one to three Escape presses retain insertion", () =>
        {
            for (int count = 1; count <= 3; count++)
            {
                using var session = new EditorSession(new TextDocument("first")) { UseCommandMode = false };
                session.MoveCaret(session.Document.End);
                for (int i = 0; i < count; i++) session.HandleKey(EditorKey.Escape);
                AssertEx.Equal(count, session.EscapeCount);
                session.HandleText("x");
                AssertEx.Equal("firstx", session.Document.Text);
                AssertEx.Equal(EditorMode.Insert, session.Mode);
                AssertEx.Equal(0, session.EscapeCount);
            }
        });
        test("Standard editing: fourth Escape emits once and preserves text", () =>
        {
            using var session = new EditorSession(new TextDocument("retained")) { UseCommandMode = false };
            int exits = 0;
            session.ExitRequested += (_, _) => exits++;
            for (int i = 0; i < 8; i++)
            {
                session.HandleKey(EditorKey.Escape);
                AssertEx.Equal((i + 1) / 4, exits);
            }
            AssertEx.Equal("retained", session.Document.Text);
            AssertEx.False(session.Document.IsDirty);
            AssertEx.Equal(EditorMode.Insert, session.Mode);
            AssertEx.Equal(0, session.EscapeCount);
        });
        test("Standard editing: repeats and modified Escape cannot complete a gesture", () =>
        {
            using var session = new EditorSession { UseCommandMode = false };
            int exits = 0;
            session.ExitRequested += (_, _) => exits++;
            session.HandleKey(EditorKey.Escape);
            for (int i = 0; i < 20; i++) session.HandleKey(EditorKey.Escape, isRepeat: true);
            AssertEx.Equal(1, session.EscapeCount);
            AssertEx.Equal(0, exits);
            AssertEx.False(session.HandleKey(EditorKey.Escape, EditorModifiers.Control));
            AssertEx.Equal(0, session.EscapeCount);
            for (int i = 0; i < 3; i++) session.HandleKey(EditorKey.Escape);
            AssertEx.Equal(0, exits);
            session.HandleKey(EditorKey.Escape);
            AssertEx.Equal(1, exits);
        });
        test("Standard editing: opting out cancels an unfinished vi prompt", () =>
        {
            using var session = new EditorSession();
            AssertEx.True(session.UseCommandMode);
            AssertEx.Equal(EditorMode.Command, session.Mode);
            int commands = 0;
            session.HostCommandRequested += (_, _) => commands++;
            session.HandleText(":q!");
            AssertEx.Equal(EditorMode.CommandLine, session.Mode);
            session.UseCommandMode = false;
            AssertEx.Equal("", session.Prompt);
            session.HandleText("sample");
            AssertEx.Equal("sample", session.Document.Text);
            AssertEx.Equal(0, commands);
            session.UseCommandMode = true;
            AssertEx.Equal(EditorMode.Insert, session.Mode);
            session.HandleText(" more");
            session.HandleKey(EditorKey.Escape);
            AssertEx.Equal(EditorMode.Command, session.Mode);
            session.UseCommandMode = false;
            session.HandleText("dd");
            AssertEx.Equal("sample moredd", session.Document.Text);
        });
        test("Standard editing: navigation selection deletion and undo remain ordinary editing", () =>
        {
            using var session = new EditorSession(new TextDocument("alpha\nbeta")) { UseCommandMode = false };
            session.MoveCaret(new(1, 2));
            session.HandleKey(EditorKey.Escape);
            session.HandleKey(EditorKey.Home);
            AssertEx.Equal(new TextPosition(1, 0), session.Caret);
            session.HandleKey(EditorKey.End, EditorModifiers.Shift);
            AssertEx.Equal("beta", session.SelectedText);
            session.HandleKey(EditorKey.Backspace);
            AssertEx.Equal("alpha\n", session.Document.Text);
            session.Undo();
            AssertEx.Equal("alpha\nbeta", session.Document.Text);
            session.Redo();
            AssertEx.Equal("alpha\n", session.Document.Text);
            AssertEx.Equal(EditorMode.Insert, session.Mode);
        });
        test("Standard editing: Enter and Tab insert after Escape", () =>
        {
            using var session = new EditorSession(new TextDocument("ab")) { UseCommandMode = false };
            session.MoveCaret(session.Document.End);
            session.HandleKey(EditorKey.Escape);
            session.HandleKey(EditorKey.Enter);
            session.HandleKey(EditorKey.Tab);
            AssertEx.Equal("ab\n\t", session.Document.Text);
            session.Undo();
            session.Undo();
            AssertEx.Equal("ab", session.Document.Text);
            AssertEx.Equal(EditorMode.Insert, session.Mode);
        });
        test("Standard editing: explicit host command leaves insertion active", () =>
        {
            using var session = new EditorSession { UseCommandMode = false };
            var commands = new List<HostCommand>();
            session.HostCommandRequested += (_, e) => commands.Add(e.Command);
            session.ExecuteCommand("w");
            AssertEx.Equal(1, commands.Count);
            AssertEx.Equal(HostCommand.Save, commands[0]);
            session.HandleText("q!");
            AssertEx.Equal("q!", session.Document.Text);
            AssertEx.Equal(EditorMode.Insert, session.Mode);
            AssertEx.Equal(1, commands.Count);
        });
        test("Standard editing: command-mode policy remains isolated per session", () =>
        {
            using var standard = new EditorSession { UseCommandMode = false };
            using var modal = new EditorSession(new TextDocument("one\ntwo"));
            standard.HandleText("j");
            modal.HandleText("j");
            AssertEx.Equal("j", standard.Document.Text);
            AssertEx.Equal("one\ntwo", modal.Document.Text);
            AssertEx.Equal(new TextPosition(1, 0), modal.Caret);
            standard.HandleKey(EditorKey.Escape);
            AssertEx.Equal(EditorMode.Insert, standard.Mode);
            AssertEx.Equal(EditorMode.Command, modal.Mode);
            AssertEx.Equal(0, modal.EscapeCount);
        });
        test("Standard editing: read-only still permits navigation and four-Escape return", () =>
        {
            using var session = new EditorSession(new TextDocument("safe")) { ReadOnly = true, UseCommandMode = false };
            int exits = 0;
            session.ExitRequested += (_, _) => exits++;
            session.HandleText("q!");
            session.HandleKey(EditorKey.Enter);
            session.HandleKey(EditorKey.Delete);
            AssertEx.Equal("safe", session.Document.Text);
            session.HandleKey(EditorKey.Right);
            AssertEx.Equal(new TextPosition(0, 1), session.Caret);
            for (int i = 0; i < 4; i++) session.HandleKey(EditorKey.Escape);
            AssertEx.Equal(1, exits);
            AssertEx.Equal("safe", session.Document.Text);
        });
        test("Standard editing: repeat search retains query and case mode without a dialog", () =>
        {
            using var session = new EditorSession(new TextDocument("Alpha alpha Alpha alpha")) { UseCommandMode = false };
            AssertEx.False(session.HasSearchHistory);
            AssertEx.False(session.RepeatLastSearch());
            AssertEx.True(session.FindNext("Alpha", matchCase: true));
            AssertEx.True(session.HasSearchHistory);
            AssertEx.Equal(new TextPosition(0, 0), session.Selection.Start);
            AssertEx.True(session.RepeatLastSearch());
            AssertEx.Equal(new TextPosition(0, 12), session.Selection.Start);
            AssertEx.Equal("Alpha", session.SelectedText);
            AssertEx.True(session.RepeatLastSearch(backwards: true));
            AssertEx.Equal(new TextPosition(0, 0), session.Selection.Start);
            session.MoveCaret(new(0, 0));
            AssertEx.True(session.FindNext("alpha", matchCase: false));
            AssertEx.True(session.RepeatLastSearch());
            AssertEx.Equal(new TextPosition(0, 6), session.Selection.Start);
            AssertEx.Equal("alpha", session.SelectedText);
        });
    }
}
