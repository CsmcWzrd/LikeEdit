using LikeEdit.WinForms;

namespace LikeEdit.Tests;

public static class LayoutTests
{
    public static void Register(Action<string, Action> test)
    {
        test("layout.tab-columns-and-hit-test", () =>
        {
            var cells = CellLayout.Enumerate("a\tb", 4).ToArray();
            AssertEx.Equal(3, cells.Length);
            AssertEx.Equal(3, cells[1].Width);
            AssertEx.Equal(4, cells[2].Column);
            AssertEx.Equal(4, CellLayout.VisualColumn("a\tb", 2, 4));
            AssertEx.Equal(1, CellLayout.TextColumn("a\tb", 1, 4));
            AssertEx.Equal(2, CellLayout.TextColumn("a\tb", 3, 4));
        });
        test("layout.unicode-graphemes-and-wide-cells", () =>
        {
            string text = "A\u0301中😀z";
            var cells = CellLayout.Enumerate(text, 4).ToArray();
            AssertEx.Equal(4, cells.Length);
            AssertEx.Equal(2, cells[0].Length);
            AssertEx.Equal(2, cells[1].Width);
            AssertEx.Equal(2, cells[2].Width);
            AssertEx.Equal(5, cells[3].Column);
            AssertEx.Equal(5, CellLayout.TextColumn(text, 5, 4));
        });
        test("layout.flag-keycap-and-emoji-presentation-width", () =>
        {
            foreach (string emoji in new[] { "🇮🇳", "1️⃣", "☀️" })
            {
                var cells = CellLayout.Enumerate(emoji + "x", 4).ToArray();
                AssertEx.Equal(2, cells.Length);
                AssertEx.Equal(2, cells[0].Width);
                AssertEx.Equal(2, cells[1].Column);
                AssertEx.Equal(emoji.Length, CellLayout.TextColumn(emoji + "x", 2, 4));
            }
        });
        test("layout.control-characters-displayed-safely", () =>
        {
            var cells = CellLayout.Enumerate("\u001b\u0085\u202e", 4).ToArray();
            AssertEx.True(cells.All(c => c.Text == "·"));
            AssertEx.Equal(3, cells.Length);
        });
        test("layout.empty-and-clamped-columns", () =>
        {
            AssertEx.Equal(0, CellLayout.VisualColumn("", 0, 4));
            AssertEx.Equal(0, CellLayout.TextColumn("", 999, 4));
            AssertEx.Equal(3, CellLayout.TextColumn("abc", 999, 4));
        });
    }
}
