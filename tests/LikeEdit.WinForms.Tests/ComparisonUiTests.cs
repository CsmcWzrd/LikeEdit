using System.Diagnostics;
using LikeEdit.Core.Comparison;
using LikeEdit.Notepad;

namespace LikeEdit.WinForms.Tests;

/// <summary>Requires the native interactive Windows runner; no modal dialogs or external editor processes.</summary>
public static class ComparisonUiTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Comparison: source numbers and alignment gaps stay read-only", () => WithForm(form =>
        {
            var view = form.ShowFileResult(FileResult());
            Check(view.LeftGrid.ReadOnly && view.RightGrid.ReadOnly && view.LeftGrid.VirtualMode && view.RightGrid.VirtualMode, "Comparison grids are editable or non-virtual");
            Check(view.LeftGrid.RowCount == 5 && view.RightGrid.RowCount == 5, "Panes do not share aligned row count");
            Check(Value(view.RightGrid, 2, 0) == "" && Value(view.RightGrid, 2, 1) == "", "Removed-line alignment gap invented right-side text");
            Check(Value(view.LeftGrid, 4, 0) == "" && Value(view.RightGrid, 4, 0) == "4", "Added-line numbering does not refer to the source");
            view.RightGrid.CurrentCell = view.RightGrid.Rows[1].Cells[1];
            Check(!view.RightGrid.BeginEdit(false) && view.Result.Lines[1].RightText == "new", "A snapshot entered edit mode");
            Check(view.LeftHeaderText.Contains("UTF-8", StringComparison.Ordinal) && view.RightHeaderText.Contains("right.cs", StringComparison.Ordinal), "Source path/format header is missing");
        }));
        test("Comparison: next and previous change navigate and wrap", () => WithForm(form =>
        {
            var view = form.ShowFileResult(FileResult());
            Check(view.MoveToChange() && view.SelectedAlignedRow == 1, "First change was not selected");
            Check(view.MoveToChange() && view.SelectedAlignedRow == 4, "Second change was not selected");
            Check(view.MoveToChange() && view.SelectedAlignedRow == 1, "Next did not wrap");
            Check(view.MoveToChange(true) && view.SelectedAlignedRow == 4, "Previous did not wrap");
        }));
        test("Comparison: shared vertical scrolling follows either pane", () => WithForm(form =>
        {
            var rows = Enumerable.Range(1, 200).Select(i => new DiffLine(i, i, "line " + i, "line " + i, DiffLineKind.Equal)).ToArray();
            var view = form.ShowFileResult(FileResult() with { Lines = rows, ChangeStarts = [] });
            Application.DoEvents(); view.RightGrid.FirstDisplayedScrollingRowIndex = 60;
            Check(view.LeftGrid.FirstDisplayedScrollingRowIndex == 60, "Right scroll did not align left pane");
            view.LeftGrid.CurrentCell = view.LeftGrid.Rows[130].Cells[1];
            Check(view.RightGrid.CurrentCell?.RowIndex == 130 && view.LeftGrid.FirstDisplayedScrollingRowIndex == view.RightGrid.FirstDisplayedScrollingRowIndex, "Keyboard selection desynchronized panes");
            view.ZoomFont(2);
            Check(view.LeftGrid.Rows[0].Height == view.RightGrid.Rows[0].Height, "Zoom produced inconsistent aligned row heights");
        }));
        test("Comparison: paint supports Unicode source and each appearance palette", () => WithForm(form =>
        {
            var view = form.ShowFileResult(FileResult() with { Lines = [new(1, 1, "var café = \"🙂\"; // 漢字", "var café = \"🙂\"; // 漢字", DiffLineKind.Equal)], ChangeStarts = [] });
            using var bitmap = new Bitmap(view.Width, view.Height);
            foreach (string theme in new[] { "Light", "Dark", "System", "HighContrast" })
            { view.ThemeName = theme; view.DrawToBitmap(bitmap, view.ClientRectangle); }
        }));
        test("Comparison: long-line display limit is explicit and raw copy text is complete", () => WithForm(form =>
        {
            string longLine = new('x', 12000);
            var view = form.ShowFileResult(FileResult() with { Lines = [new(1, 1, longLine, longLine + "changed", DiffLineKind.Changed)], ChangeStarts = [0] });
            Check(view.Notice.Contains("display-limited", StringComparison.Ordinal) && view.Notice.Contains("Ctrl+C", StringComparison.Ordinal), "Long line truncation is hidden");
            Check(Value(view.RightGrid, 0, 1) == longLine + "changed", "Virtual cell/copy data lost the undisplayed suffix");
            view.RightGrid.CurrentCell = view.RightGrid.Rows[0].Cells[1];
#if NET10_0_OR_GREATER
            DataObject? clipboard = view.RightGrid.GetClipboardContent();
            string copied = clipboard is not null && clipboard.TryGetData<string>(DataFormats.UnicodeText, out string? data) ? data ?? "" : "";
#else
            string copied = Convert.ToString(view.RightGrid.GetClipboardContent()?.GetData(DataFormats.UnicodeText)) ?? "";
#endif
            Check(copied.Contains(longLine + "changed", StringComparison.Ordinal), "Clipboard representation lost undisplayed text");
        }));
        test("Comparison: byte-only and representation-only results do not invent changed text", () => WithForm(form =>
        {
            var binary = form.ShowFileResult(new FileComparisonResult { LeftPath = "a.bin", RightPath = "b.bin", Status = ComparisonStatus.Different, Summary = "Files differ.", PreviewUnavailableReason = "Binary input; byte comparison only." });
            Check(binary.RightGrid.RowCount == 0 && binary.Notice.Contains("Binary", StringComparison.Ordinal) && !binary.MoveToChange(), "Binary result pretended to offer text editing/navigation");
            var representation = form.ShowFileResult(FileResult() with { Lines = [new(1, 1, "same", "same", DiffLineKind.Equal)], ChangeStarts = [], RepresentationDifferent = true });
            Check(representation.Notice.Contains("decoded text is equal", StringComparison.Ordinal) && !representation.MoveToChange(), "Byte-only representation difference was hidden or invented a hunk");
        }));
        test("Comparison: tabs keep appearance independent and close disposes only its result", () => WithForm(form =>
        {
            var first = form.ShowFileResult(FileResult()); first.ThemeName = "Dark"; first.ZoomFont(3);
            var second = form.ShowFileResult(FileResult() with { LeftPath = "second-left.txt", RightPath = "second-right.txt" });
            Check(second.ThemeName == "Light" && Math.Abs(second.FontSizeInPoints - 10) < 0.1F, "Appearance leaked into another tab");
            Check(form.CloseActiveComparison() && second.IsDisposed && !first.IsDisposed && form.ComparisonCount == 1, "Tab close disposed a sibling or retained native controls");
            Check(ReferenceEquals(form.ActiveComparisonView, first) && first.ThemeName == "Dark" && Math.Abs(first.FontSizeInPoints - 13) < 0.1F, "Surviving result lost its state");
        }));
        test("Comparison: directory statuses and incomplete warning are never reported as equal", () => WithForm(form =>
        {
            var view = form.ShowDirectoryResult(DirectoryResult());
            string[] labels = ["Equal", "Different", "Left only", "Right only", "Type conflict", "Skipped", "Error"];
            Check(view.VisibleEntryCount == labels.Length && view.Grid.ReadOnly && view.Grid.VirtualMode, "Directory table lost entries or read-only virtualization");
            for (int i = 0; i < labels.Length; i++) Check(Value(view.Grid, i, 0) == labels[i], "Status label mismatch at " + i);
            Check(view.Notice.Contains("INCOMPLETE", StringComparison.Ordinal) && form.StatusText.Contains("INCOMPLETE", StringComparison.Ordinal), "Partial directory result looks complete");
            view.ThemeName = "HighContrast";
            Check(view.Grid.Rows[0].Cells[0].InheritedStyle.Font is not null, "Appearance lost grid font");
        }));
        test("Comparison: hiding equal directory rows preserves activation mapping", () => WithForm(form =>
        {
            var view = form.ShowDirectoryResult(DirectoryResult()); view.ShowEqualEntries = false;
            Check(view.VisibleEntryCount == 6 && Value(view.Grid, 0, 0) == "Different", "Equal row filter returned incorrect order");
            DirectoryEntryResult? activated = null; view.EntryActivated += (_, e) => activated = e.Entry;
            view.Grid.CurrentCell = view.Grid.Rows[1].Cells[1]; view.ActivateSelectedEntry();
            Check(activated?.Status == ComparisonStatus.LeftOnly && view.SelectedEntry == activated, "Filtered activation used the original index");
        }));
        test("Comparison: host can handle source opening without launching an editor process", () => WithDirectory(directory => WithForm(form =>
        {
            string left = Path.Combine(directory, "left.cs"), right = Path.Combine(directory, "right.cs");
            File.WriteAllText(left, "left"); File.WriteAllText(right, "right");
            form.ShowFileResult(FileResult() with { LeftPath = left, RightPath = right });
            string? opened = null; form.OpenFileRequested += (_, e) => { opened = e.Path; e.Handled = true; };
            Check(form.OpenSelectedSource(false) && opened == right, "Source-open host event has the wrong path");
            Check(File.ReadAllText(left) == "left" && File.ReadAllText(right) == "right", "Read-only source opening changed a file");
        })));
        test("Comparison: paired directory files open one reusable comparison tab", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakePair(directory);
            var listing = form.ShowDirectoryResult(new DirectoryComparisonResult { LeftPath = pair.LeftRoot, RightPath = pair.RightRoot, IsComplete = true, Entries = [new("sample.cs", pair.Left, pair.Right, ComparisonStatus.Different, 4, 5, false)], Summary = "1 different." });
            listing.Grid.CurrentCell = listing.Grid.Rows[0].Cells[1]; listing.ActivateSelectedEntry();
            Drain(form.ActiveComparisonTask!);
            Check(form.ComparisonCount == 2 && form.ActiveComparisonView is ComparisonFileView, "Paired files did not open in a comparison tab");
            var compared = form.ActiveComparisonView; form.Results.SelectedIndex = 0; listing.ActivateSelectedEntry();
            Check(form.ComparisonCount == 2 && ReferenceEquals(form.ActiveComparisonView, compared), "Repeated drilldown duplicated the same pair");
        })));
        test("Comparison: source paths remain stable after the host changes its working directory", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakePair(directory); string previousDirectory = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = pair.LeftRoot;
                form.ShowFileResult(FileResult() with { LeftPath = "sample.cs", RightPath = pair.Right });
                Environment.CurrentDirectory = pair.RightRoot;
                string? opened = null; form.OpenFileRequested += (_, e) => { opened = e.Path; e.Handled = true; };
                Check(form.OpenSelectedSource(true) && opened == pair.Left, "Relative source path changed with the host working directory");
            }
            finally { Environment.CurrentDirectory = previousDirectory; }
        })));
        test("Comparison: directory drilldown refuses entries outside its compared root", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakePair(directory); string outside = Path.Combine(directory, "outside.txt"); File.WriteAllText(outside, "outside");
            var listing = form.ShowDirectoryResult(new DirectoryComparisonResult { LeftPath = pair.LeftRoot, RightPath = pair.RightRoot, IsComplete = true,
                Entries = [new("outside.txt", outside, null, ComparisonStatus.LeftOnly, 7, null, false)] });
            int opened = 0; form.OpenFileRequested += (_, e) => { opened++; e.Handled = true; };
            listing.Grid.CurrentCell = listing.Grid.Rows[0].Cells[1]; listing.ActivateSelectedEntry();
            Check(opened == 0 && form.ComparisonCount == 1 && form.StatusText.Contains("no longer belongs", StringComparison.Ordinal), "Out-of-root entry escaped the directory inspection boundary");
        })));
        test("Comparison: one-sided files use host opening and conflicts remain informational", () => WithDirectory(directory => WithForm(form =>
        {
            string path = Path.Combine(directory, "only.txt"); File.WriteAllText(path, "only");
            var listing = form.ShowDirectoryResult(new DirectoryComparisonResult { LeftPath = directory, RightPath = directory, IsComplete = false,
                Entries = [new("only.txt", path, null, ComparisonStatus.LeftOnly, 4, null, false), new("conflict", null, null, ComparisonStatus.TypeConflict, null, null, true, "File/directory conflict.")] });
            int opened = 0; form.OpenFileRequested += (_, e) => { opened++; e.Handled = true; };
            listing.Grid.CurrentCell = listing.Grid.Rows[0].Cells[1]; listing.ActivateSelectedEntry();
            Check(opened == 1 && form.ComparisonCount == 1, "One-sided file opened a fabricated comparison");
            listing.Grid.CurrentCell = listing.Grid.Rows[1].Cells[1]; listing.ActivateSelectedEntry();
            Check(opened == 1 && form.StatusText.Contains("conflict", StringComparison.OrdinalIgnoreCase), "Type conflict attempted source editing");
        })));
        test("Comparison: refresh replaces a snapshot and preserves its appearance", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakePair(directory); File.WriteAllText(pair.Right, "left");
            var previous = form.ShowFileResult(FileResult() with { LeftPath = pair.Left, RightPath = pair.Right }); previous.ThemeName = "Dark"; previous.ZoomFont(2);
            Drain(form.RefreshActiveComparisonAsync());
            Check(previous.IsDisposed && form.ActiveComparisonView is ComparisonFileView next && next.Result.Status == ComparisonStatus.Equal && next.ThemeName == "Dark" && Math.Abs(next.FontSizeInPoints - 12) < 0.1F, "Refresh failed to replace the result or preserve appearance");
            Check(!form.IsBusy, "Completed refresh retained a pending request");
        })));
        test("Comparison: refresh errors remain visible and retain the prior snapshot", () => WithForm(form =>
        {
            string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.txt");
            var previous = form.ShowFileResult(FileResult() with { LeftPath = missing, RightPath = missing + "2" });
            Drain(form.RefreshActiveComparisonAsync());
            Check(ReferenceEquals(previous, form.ActiveComparisonView) && !previous.IsDisposed && !form.IsBusy && form.StatusText.Contains("Unable to compare", StringComparison.Ordinal), "Error discarded the snapshot or failed silently");
        }));
        test("Comparison: cancelled work retains the snapshot and clears busy state", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakeLargePair(directory);
            var previous = form.ShowFileResult(FileResult() with { LeftPath = pair.Left, RightPath = pair.Right });
            Task pending = form.RefreshActiveComparisonAsync(); form.CancelActiveComparison(); Drain(pending);
            Check(ReferenceEquals(previous, form.ActiveComparisonView) && !previous.IsDisposed && !form.IsBusy, "Cancelled refresh replaced a snapshot or stayed busy");
            Check(form.StatusText.Contains("cancelled", StringComparison.OrdinalIgnoreCase), "Cancellation outcome was not shown");
        })));
        test("Comparison: closing a busy tab suppresses late result installation", () => WithDirectory(directory => WithForm(form =>
        {
            var pair = MakeLargePair(directory);
            var previous = form.ShowFileResult(FileResult() with { LeftPath = pair.Left, RightPath = pair.Right });
            Task pending = form.RefreshActiveComparisonAsync(); form.CloseActiveComparison();
            var surviving = form.ShowFileResult(FileResult() with { LeftPath = "surviving.cs" }); Drain(pending);
            Check(previous.IsDisposed && form.ComparisonCount == 1 && ReferenceEquals(form.ActiveComparisonView, surviving), "A closed tab's task changed the current tab");
        })));
        test("Comparison: disposing the form during a scan safely ends pending UI callbacks", () => WithDirectory(directory =>
        {
            var pair = MakeLargePair(directory);
            var form = NewForm();
            form.ShowFileResult(FileResult() with { LeftPath = pair.Left, RightPath = pair.Right });
            Task pending = form.RefreshActiveComparisonAsync(); form.Dispose(); Drain(pending);
            Check(form.IsDisposed && pending.IsCompletedSuccessfully, "Disposed comparison left a faulted task");
        }));
        test("Comparison: four genuine Esc presses return menu focus without closing tabs", () => WithForm(form =>
        {
            var view = form.ShowFileResult(FileResult()); view.RightGrid.Focus(); Application.DoEvents();
            Key(view.RightGrid, Keys.Escape);
            for (int i = 0; i < 20; i++) Key(view.RightGrid, Keys.Escape, true);
            Check(view.RightGrid.ContainsFocus, "Autorepeat completed the escape gesture");
            Key(view.RightGrid, Keys.Escape); Key(view.RightGrid, Keys.Escape);
            Check(view.RightGrid.ContainsFocus, "Focus exited before four genuine presses");
            Key(view.RightGrid, Keys.Escape); Application.DoEvents();
            Check(form.MainMenuStrip!.ContainsFocus && form.ComparisonCount == 1 && !view.IsDisposed, "Four-Escape gesture did not return focus safely");
        }));
    }

    private static FileComparisonResult FileResult() => new()
    {
        LeftPath = "left.cs", RightPath = "right.cs", Status = ComparisonStatus.Different, IsText = true,
        LeftEncoding = "UTF-8", RightEncoding = "UTF-8", Summary = "2 changes; read-only snapshots.",
        Lines = [new(1, 1, "class Example", "class Example", DiffLineKind.Equal), new(2, 2, "old", "new", DiffLineKind.Changed),
            new(3, null, "removed", "", DiffLineKind.Removed), new(4, 3, "same", "same", DiffLineKind.Equal), new(null, 4, "", "added", DiffLineKind.Added)],
        ChangeStarts = [1, 4], AddedLines = 2, RemovedLines = 2
    };

    private static DirectoryComparisonResult DirectoryResult() => new()
    {
        LeftPath = "left", RightPath = "right", IsComplete = false, HasDifferences = true, ErrorCount = 1, SkippedCount = 1,
        Summary = "1 equal, 1 different; errors and skipped entries need attention.",
        Entries = Enum.GetValues<ComparisonStatus>().Select(status => new DirectoryEntryResult(status + ".txt", null, null, status, null, null, false, status.ToString())).ToArray()
    };

    private static string Value(DataGridView grid, int row, int column) => Convert.ToString(grid.Rows[row].Cells[column].Value) ?? "";
    private static ComparisonForm NewForm()
    {
        var form = new ComparisonForm("unused-left", "unused-right", false) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(35, 35) };
        form.Show(); form.Activate(); Application.DoEvents(); return form;
    }
    private static void WithForm(Action<ComparisonForm> action) { using var form = NewForm(); action(form); }
    private static void WithDirectory(Action<string> action)
    {
        string directory = Path.Combine(Path.GetTempPath(), "LikeEdit-comparison-ui-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try { action(directory); } finally { Application.DoEvents(); Directory.Delete(directory, true); }
    }
    private static (string LeftRoot, string RightRoot, string Left, string Right) MakePair(string directory)
    {
        string leftRoot = Path.Combine(directory, "before"), rightRoot = Path.Combine(directory, "after"); Directory.CreateDirectory(leftRoot); Directory.CreateDirectory(rightRoot);
        string left = Path.Combine(leftRoot, "sample.cs"), right = Path.Combine(rightRoot, "sample.cs"); File.WriteAllText(left, "left"); File.WriteAllText(right, "right");
        return (leftRoot, rightRoot, left, right);
    }
    private static (string Left, string Right) MakeLargePair(string directory)
    {
        var pair = MakePair(directory);
        string content = string.Concat(Enumerable.Repeat("// source line for bounded asynchronous cancellation qualification\n", 80000));
        File.WriteAllText(pair.Left, content); File.WriteAllText(pair.Right, content + "// changed\n"); return (pair.Left, pair.Right);
    }
    private static void Drain(Task task)
    {
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(20)) { Application.DoEvents(); Thread.Sleep(1); }
        Check(task.IsCompleted, "Comparison task did not complete within 20 seconds"); task.GetAwaiter().GetResult(); Application.DoEvents();
    }
    private static void Key(Control target, Keys key, bool repeated = false)
    {
        var message = Message.Create(target.Handle, 0x100, (nint)key, (nint)(1L | (repeated ? 1L << 30 : 0)));
        Check(target.PreProcessMessage(ref message), "Comparison key was not consumed");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
