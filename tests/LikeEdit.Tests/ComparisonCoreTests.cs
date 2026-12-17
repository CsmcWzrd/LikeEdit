using System.Text;
using System.Runtime.InteropServices;
using LikeEdit.Core;
using LikeEdit.Core.Comparison;

namespace LikeEdit.Tests;

public static class ComparisonCoreTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Comparison: empty files have no invented display line", () => Pair("", "", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Equal, r.Status); AssertEx.True(r.IsText); AssertEx.Equal(0, r.Lines.Count);
            AssertEx.Equal(0, r.ChangeStarts.Count);
        }));
        test("Comparison: equal text keeps original one-based line numbers", () => Pair("first\nsecond\n", "first\nsecond\n", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Equal, r.Status); AssertEx.Equal(2, r.Lines.Count);
            AssertEx.Equal(2, r.Lines[1].LeftLineNumber); AssertEx.Equal(2, r.Lines[1].RightLineNumber);
            AssertEx.True(r.Lines.All(x => x.Kind == DiffLineKind.Equal));
        }));
        test("Comparison: insertion aligns a gap without losing either side", () => Pair("alpha\nomega\n", "alpha\ninsert\nomega\n", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.Equal(1, r.AddedLines); AssertEx.Equal(0, r.RemovedLines);
            AssertEx.Equal(DiffLineKind.Added, r.Lines[1].Kind); AssertEx.Equal<int?>(null, r.Lines[1].LeftLineNumber);
            AssertEx.Equal(2, r.Lines[1].RightLineNumber); AssertEx.Equal(1, r.ChangeStarts.Single());
            Reconstruct(r, "alpha\nomega\n", "alpha\ninsert\nomega\n");
        }));
        test("Comparison: removal aligns a gap and preserves final text", () => Pair("alpha\nremove\nomega", "alpha\nomega", (r, _, _) =>
        {
            AssertEx.Equal(1, r.RemovedLines); AssertEx.Equal(0, r.AddedLines);
            AssertEx.Equal(DiffLineKind.Removed, r.Lines[1].Kind); AssertEx.Equal<int?>(null, r.Lines[1].RightLineNumber);
            Reconstruct(r, "alpha\nremove\nomega", "alpha\nomega");
        }));
        test("Comparison: replacements pair changed lines", () => Pair("head\nold\ntail\n", "head\nnew\ntail\n", (r, _, _) =>
        {
            AssertEx.Equal(DiffLineKind.Changed, r.Lines[1].Kind); AssertEx.Equal(1, r.AddedLines); AssertEx.Equal(1, r.RemovedLines);
            AssertEx.Equal("old", r.Lines[1].LeftText); AssertEx.Equal("new", r.Lines[1].RightText);
        }));
        test("Comparison: separated changes retain separate navigation blocks", () => Pair("a\nb\nc\nd\ne\n", "A\nb\nc\nD\ne\n", (r, _, _) =>
        {
            AssertEx.Equal(2, r.ChangeStarts.Count); AssertEx.Equal(0, r.ChangeStarts[0]); AssertEx.Equal(3, r.ChangeStarts[1]);
        }));
        test("Comparison: final newline difference is visible and reconstructable", () => Pair("last", "last\n", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.Equal(1, r.Lines.Count);
            AssertEx.Equal(DiffLineKind.Changed, r.Lines[0].Kind); AssertEx.False(r.Lines[0].LeftHasNewline);
            AssertEx.True(r.Lines[0].RightHasNewline); AssertEx.False(r.RepresentationDifferent);
            Reconstruct(r, "last", "last\n");
        }));
        test("Comparison: blank lines and missing final newline survive alignment", () => Pair("\n\na\n\n", "\na\n\nb", (r, _, _) =>
            Reconstruct(r, "\n\na\n\n", "\na\n\nb")));
        test("Comparison: line endings remain byte significant", () => Pair("first\r\nlast\r\n", "first\nlast\n", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.True(r.RepresentationDifferent);
            AssertEx.True(r.Lines.All(x => x.Kind == DiffLineKind.Equal)); AssertEx.Equal(0, r.ChangeStarts.Count);
        }));
        test("Comparison: mixed line ending differences are not normalized away", () => Pair("a\r\nb\nc\r\n", "a\nb\r\nc\r\n", (r, _, _) =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.True(r.RepresentationDifferent);
        }));
        test("Comparison: BOM and encoding changes remain byte significant", () => Folder(root =>
        {
            string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt");
            File.WriteAllText(a, "Café 😀\n", new UTF8Encoding(false));
            File.WriteAllText(b, "Café 😀\n", new UnicodeEncoding(false, true, true));
            var r = ComparisonService.CompareFiles(a, b);
            AssertEx.True(r.IsText); AssertEx.True(r.RepresentationDifferent); AssertEx.Equal(ComparisonStatus.Different, r.Status);
            AssertEx.Equal("UTF-8", r.LeftEncoding); AssertEx.Equal("UTF-16 LE with BOM", r.RightEncoding);
        }));
        test("Comparison: UTF-32 BOM detection precedes UTF-16 prefix", () => Folder(root =>
        {
            string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt");
            File.WriteAllText(a, "A😀\n", new UTF32Encoding(false, true, true));
            File.WriteAllText(b, "A😀\n", new UTF32Encoding(false, true, true));
            var r = ComparisonService.CompareFiles(a, b);
            AssertEx.True(r.IsText); AssertEx.Equal("UTF-32 LE with BOM", r.LeftEncoding); AssertEx.Equal(ComparisonStatus.Equal, r.Status);
            Reconstruct(r, "A😀\n", "A😀\n");
        }));
        test("Comparison: Unicode supplementary and combining text remains exact", () => Pair("日本語 e\u0301 😀\n", "日本語 é 😃\n", (r, _, _) =>
            Reconstruct(r, "日本語 e\u0301 😀\n", "日本語 é 😃\n")));
        test("Comparison: malformed input uses binary byte result without replacement text", () => Bytes([0xc0, 0xaf], [0xc0, 0xae], r =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.False(r.IsText); AssertEx.Equal(0, r.Lines.Count);
            AssertEx.True(r.PreviewUnavailableReason?.Contains("malformed", StringComparison.Ordinal) == true);
        }));
        test("Comparison: identical binary files are accurately equal", () => Bytes([0, 1, 2, 255], [0, 1, 2, 255], r =>
        {
            AssertEx.Equal(ComparisonStatus.Equal, r.Status); AssertEx.False(r.IsText);
        }));
        test("Comparison: same-size binary differences are detected", () => Bytes([0, 1, 2, 255], [0, 1, 3, 255], r =>
        {
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.False(r.IsText);
        }));
        test("Comparison: preview byte limit does not weaken full byte comparison", () => Pair("same prefixX", "same prefixY", (_, a, b) =>
        {
            var r = ComparisonService.CompareFiles(a, b, new ComparisonLimits { MaximumPreviewBytes = 3 });
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.False(r.IsText); AssertEx.Equal(0, r.Lines.Count);
            AssertEx.True(r.PreviewUnavailableReason?.Contains("3 bytes", StringComparison.Ordinal) == true);
        }));
        test("Comparison: preview line limit is explicit", () => Pair("a\nb\nc\n", "a\nb\nC\n", (_, a, b) =>
        {
            var r = ComparisonService.CompareFiles(a, b, new ComparisonLimits { MaximumPreviewLines = 2 });
            AssertEx.Equal(ComparisonStatus.Different, r.Status); AssertEx.False(r.IsText);
            AssertEx.True(r.PreviewUnavailableReason?.Contains("2 lines", StringComparison.Ordinal) == true);
        }));
        test("Comparison: bounded alignment fallback retains every line", () => Pair("head\na\nb\nc\ntail\n", "head\nc\nb\na\ntail\n", (_, a, b) =>
        {
            var r = ComparisonService.CompareFiles(a, b, new ComparisonLimits { MaximumAlignmentWork = 1 });
            AssertEx.True(r.AlignmentWasCoarse); AssertEx.Equal(ComparisonStatus.Different, r.Status);
            Reconstruct(r, "head\na\nb\nc\ntail\n", "head\nc\nb\na\ntail\n");
        }));
        test("Comparison: trace memory bound returns a complete coarse preview", () => Pair("a\nb\nc", "x\ny\nz", (_, a, b) =>
        {
            var r = ComparisonService.CompareFiles(a, b, new ComparisonLimits { MaximumMyersTraceCells = 1 });
            AssertEx.True(r.AlignmentWasCoarse); Reconstruct(r, "a\nb\nc", "x\ny\nz");
        }));
        test("Comparison: randomized edits match reconstruction and a small optimality oracle", () => Folder(root =>
        {
            var random = new Random(694204);
            string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt");
            for (int sample = 0; sample < 300; sample++)
            {
                string left = RandomText(random), right = RandomText(random);
                File.WriteAllText(a, left, new UTF8Encoding(false)); File.WriteAllText(b, right, new UTF8Encoding(false));
                var r = ComparisonService.CompareFiles(a, b);
                AssertEx.True(r.IsText); AssertEx.False(r.AlignmentWasCoarse);
                Reconstruct(r, left, right);
                AssertEx.Equal(OracleDistance(left, right), r.AddedLines + r.RemovedLines, "Random sample " + sample);
                AssertEx.Equal(left == right ? ComparisonStatus.Equal : ComparisonStatus.Different, r.Status);
                AssertEx.True(r.ChangeStarts.All(i => r.Lines[i].Kind != DiffLineKind.Equal));
            }
        }));
        test("Comparison: source bytes and timestamps are never modified", () => Pair("old\n", "new\n", (_, a, b) =>
        {
            byte[] beforeA = File.ReadAllBytes(a), beforeB = File.ReadAllBytes(b);
            DateTime stampA = File.GetLastWriteTimeUtc(a), stampB = File.GetLastWriteTimeUtc(b);
            _ = ComparisonService.CompareFiles(a, b);
            AssertEx.True(beforeA.SequenceEqual(File.ReadAllBytes(a))); AssertEx.True(beforeB.SequenceEqual(File.ReadAllBytes(b)));
            AssertEx.Equal(stampA, File.GetLastWriteTimeUtc(a)); AssertEx.Equal(stampB, File.GetLastWriteTimeUtc(b));
        }));
        test("Comparison: missing paths and directory arguments are explicit errors", () => Folder(root =>
        {
            string file = Path.Combine(root, "a.txt"); File.WriteAllText(file, "a");
            AssertEx.Equal(ComparisonStatus.Error, ComparisonService.CompareFiles(file, Path.Combine(root, "missing")).Status);
            AssertEx.Equal(ComparisonStatus.Error, ComparisonService.CompareFiles(file, root).Status);
            AssertEx.Equal(ComparisonStatus.Error, ComparisonService.CompareFiles("", file).Status);
        }));
        test("Comparison: pre-cancellation propagates rather than returning equality", () => Pair("a", "a", (_, a, b) =>
        {
            using var source = new CancellationTokenSource(); source.Cancel();
            AssertEx.Throws<OperationCanceledException>(() => ComparisonService.CompareFiles(a, b, source.Token));
        }));
        test("Comparison: invalid resource limits are rejected", () => Pair("a", "a", (_, a, b) =>
            AssertEx.Throws<ArgumentOutOfRangeException>(() => ComparisonService.CompareFiles(a, b, new ComparisonLimits { MaximumAlignmentWork = 0 }))));

        test("Directory comparison: empty roots match", () => Directories((a, b) =>
        {
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.IsComplete); AssertEx.False(r.HasDifferences); AssertEx.Equal(0, r.Entries.Count);
        }));
        test("Directory comparison: recursive statuses and stable paths", () => Directories((a, b) =>
        {
            Put(a, "src/one.cs", "old"); Put(b, "src/one.cs", "new");
            Put(a, "same.txt", "same"); Put(b, "same.txt", "same");
            Put(a, "left.txt", "left"); Put(b, "right.txt", "right");
            var r = ComparisonService.CompareDirectories(a, b); var e = r.Entries.ToDictionary(x => x.RelativePath);
            AssertEx.True(r.IsComplete); AssertEx.True(r.HasDifferences); AssertEx.Equal(4, e.Count);
            AssertEx.Equal(ComparisonStatus.Different, e["src/one.cs"].Status); AssertEx.Equal(ComparisonStatus.Equal, e["same.txt"].Status);
            AssertEx.Equal(ComparisonStatus.LeftOnly, e["left.txt"].Status); AssertEx.Equal(ComparisonStatus.RightOnly, e["right.txt"].Status);
            AssertEx.Equal("left.txt", r.Entries[0].RelativePath);
        }));
        test("Directory comparison: content is checked even with equal sizes and timestamps", () => Directories((a, b) =>
        {
            Put(a, "value.bin", "abc"); Put(b, "value.bin", "abd");
            DateTime stamp = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(a, "value.bin"), stamp); File.SetLastWriteTimeUtc(Path.Combine(b, "value.bin"), stamp);
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.Equal(ComparisonStatus.Different, r.Entries.Single().Status);
        }));
        test("Directory comparison: one-sided nested directories retain their children", () => Directories((a, b) =>
        {
            Put(a, "only/sub/file.txt", "left");
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.IsComplete); AssertEx.True(r.HasDifferences);
            AssertEx.True(r.Entries.Any(e => e.RelativePath == "only/sub/file.txt" && e.Status == ComparisonStatus.LeftOnly));
            AssertEx.True(r.Entries.Any(e => e.RelativePath == "only" && e.IsDirectory));
        }));
        test("Directory comparison: empty directory presence matters", () => Directories((a, b) =>
        {
            Directory.CreateDirectory(Path.Combine(a, "empty"));
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.HasDifferences);
            AssertEx.Equal(ComparisonStatus.LeftOnly, r.Entries.Single().Status); AssertEx.True(r.Entries.Single().IsDirectory);
        }));
        test("Directory comparison: matching empty directories are represented", () => Directories((a, b) =>
        {
            Directory.CreateDirectory(Path.Combine(a, "empty")); Directory.CreateDirectory(Path.Combine(b, "empty"));
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.IsComplete); AssertEx.False(r.HasDifferences);
            AssertEx.Equal(ComparisonStatus.Equal, r.Entries.Single().Status); AssertEx.True(r.Entries.Single().IsDirectory);
        }));
        test("Directory comparison: file-directory conflicts are not descended", () => Directories((a, b) =>
        {
            Put(a, "item", "file"); Put(b, "item/child", "data");
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.IsComplete); AssertEx.True(r.HasDifferences);
            AssertEx.Equal(ComparisonStatus.TypeConflict, r.Entries.Single().Status);
        }));
        test("Directory comparison: spaces Unicode and hidden names remain exact", () => Directories((a, b) =>
        {
            Put(a, "日本語/file with spaces.txt", "same"); Put(b, "日本語/file with spaces.txt", "same");
            Put(a, ".settings", "left"); Put(b, ".settings", "right");
            var r = ComparisonService.CompareDirectories(a, b); AssertEx.True(r.IsComplete); AssertEx.Equal(2, r.Entries.Count);
            AssertEx.True(r.Entries.Any(e => e.RelativePath == "日本語/file with spaces.txt" && e.Status == ComparisonStatus.Equal));
        }));
        test("Directory comparison: preview limits do not limit directory byte checks", () => Directories((a, b) =>
        {
            Put(a, "large.txt", new string('a', 4000) + "X"); Put(b, "large.txt", new string('a', 4000) + "Y");
            var r = ComparisonService.CompareDirectories(a, b, new ComparisonLimits { MaximumPreviewBytes = 1 });
            AssertEx.True(r.IsComplete); AssertEx.Equal(ComparisonStatus.Different, r.Entries.Single().Status);
        }));
        test("Directory comparison: entry limit marks the scan incomplete", () => Directories((a, b) =>
        {
            for (int i = 0; i < 4; i++) { Put(a, i + ".txt", "a"); Put(b, i + ".txt", "a"); }
            var r = ComparisonService.CompareDirectories(a, b, new ComparisonLimits { MaximumDirectoryEntries = 2 });
            AssertEx.False(r.IsComplete); AssertEx.True(r.SkippedCount > 0);
            AssertEx.True(r.Entries.Any(e => e.Message?.Contains("entry limit", StringComparison.Ordinal) == true));
            AssertEx.False(r.Summary.Contains("Directories match", StringComparison.Ordinal));
        }));
        test("Directory comparison: depth limit marks unexamined paths", () => Directories((a, b) =>
        {
            Put(a, "one/two/three/file", "a"); Put(b, "one/two/three/file", "a");
            var r = ComparisonService.CompareDirectories(a, b, new ComparisonLimits { MaximumDirectoryDepth = 1 });
            AssertEx.False(r.IsComplete); AssertEx.True(r.SkippedCount > 0);
            AssertEx.True(r.Entries.Any(e => e.Message?.Contains("depth limit", StringComparison.Ordinal) == true));
        }));
        test("Directory comparison: one-sided depth limits retain one row and known differences", () => Directories((a, b) =>
        {
            Put(a, "one/two/three/file", "a");
            var r = ComparisonService.CompareDirectories(a, b, new ComparisonLimits { MaximumDirectoryDepth = 1 });
            AssertEx.False(r.IsComplete); AssertEx.True(r.HasDifferences);
            AssertEx.Equal(r.Entries.Count, r.Entries.Select(e => e.RelativePath).Distinct().Count());
            var limited = r.Entries.Single(e => e.RelativePath == "one/two");
            AssertEx.Equal(ComparisonStatus.Skipped, limited.Status);
            AssertEx.True(limited.Message?.Contains("one side only", StringComparison.Ordinal) == true);
            AssertEx.True(limited.Message?.Contains("depth limit", StringComparison.Ordinal) == true);
        }));
        test("Directory comparison: invalid roots never claim a match", () => Directories((a, b) =>
        {
            Put(a, "file", "a");
            foreach (var r in new[] { ComparisonService.CompareDirectories(a, Path.Combine(b, "missing")), ComparisonService.CompareDirectories(a, Path.Combine(a, "file")) })
            {
                AssertEx.False(r.IsComplete); AssertEx.True(r.ErrorCount > 0); AssertEx.False(r.Summary.Contains("Directories match", StringComparison.Ordinal));
            }
        }));
        test("Directory comparison: cancellation propagates", () => Directories((a, b) =>
        {
            using var source = new CancellationTokenSource(); source.Cancel();
            AssertEx.Throws<OperationCanceledException>(() => ComparisonService.CompareDirectories(a, b, source.Token));
        }));
        // Creating symbolic links on Windows can require privileges or Developer Mode. These
        // platform cases register on Unix where unprivileged link creation is available.
        if (!OperatingSystem.IsWindows())
        {
            test("Comparison Unix: file symlinks and linked ancestors are skipped", () => Folder(root =>
            {
                string actual = Path.Combine(root, "actual"); Directory.CreateDirectory(actual);
                string file = Path.Combine(actual, "file.txt"); File.WriteAllText(file, "data");
                string link = Path.Combine(root, "link.txt"); File.CreateSymbolicLink(link, file);
                AssertEx.Equal(ComparisonStatus.Skipped, ComparisonService.CompareFiles(link, file).Status);
                string directoryLink = Path.Combine(root, "folder-link"); Directory.CreateSymbolicLink(directoryLink, actual);
                AssertEx.Equal(ComparisonStatus.Skipped, ComparisonService.CompareFiles(Path.Combine(directoryLink, "file.txt"), file).Status);
            }));
            test("Directory comparison Unix: symlink cycles and linked roots are skipped", () => Directories((a, b) =>
            {
                Directory.CreateSymbolicLink(Path.Combine(a, "cycle"), a);
                Directory.CreateSymbolicLink(Path.Combine(b, "cycle"), b);
                var r = ComparisonService.CompareDirectories(a, b);
                AssertEx.False(r.IsComplete); AssertEx.Equal(1, r.SkippedCount);
                var roots = ComparisonService.CompareDirectories(Path.Combine(a, "cycle"), b);
                AssertEx.False(roots.IsComplete); AssertEx.Equal(1, roots.SkippedCount);
            }));
        }
        if (OperatingSystem.IsLinux())
        {
            test("Comparison Linux: FIFO entries are skipped without opening streams", () => Directories((a, b) =>
            {
                string pipe = Path.Combine(a, "input.pipe");
                AssertEx.Equal(0, MakeFifo(pipe, 0x180)); // User read/write (0600).
                Put(b, "ordinary.txt", "text");
                string ordinary = Path.Combine(b, "ordinary.txt");
                AssertEx.Equal(ComparisonStatus.Skipped, ComparisonService.CompareFiles(pipe, ordinary).Status);
                var r = ComparisonService.CompareDirectories(a, b);
                AssertEx.False(r.IsComplete); AssertEx.Equal(1, r.SkippedCount);
                AssertEx.Equal(ComparisonStatus.Skipped, r.Entries.Single(e => e.RelativePath == "input.pipe").Status);
            }));
        }
    }

    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    private static extern int MakeFifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);

    private static void Pair(string left, string right, Action<FileComparisonResult, string, string> check) => Folder(root =>
    {
        string a = Path.Combine(root, "left.txt"), b = Path.Combine(root, "right.txt");
        File.WriteAllText(a, left, new UTF8Encoding(false)); File.WriteAllText(b, right, new UTF8Encoding(false));
        check(ComparisonService.CompareFiles(a, b), a, b);
    });

    private static void Bytes(byte[] left, byte[] right, Action<FileComparisonResult> check) => Folder(root =>
    {
        string a = Path.Combine(root, "left.bin"), b = Path.Combine(root, "right.bin");
        File.WriteAllBytes(a, left); File.WriteAllBytes(b, right); check(ComparisonService.CompareFiles(a, b));
    });

    private static void Folder(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "likeedit-comparison-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { body(root); } finally { Directory.Delete(root, true); }
    }

    private static void Directories(Action<string, string> body) => Folder(root =>
    {
        string a = Path.Combine(root, "left"), b = Path.Combine(root, "right");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b); body(a, b);
    });

    private static void Put(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private static void Reconstruct(FileComparisonResult result, string left, string right)
    {
        static string Side(IEnumerable<DiffLine> lines, bool left) => string.Concat(lines.Where(l => left ? l.LeftLineNumber.HasValue : l.RightLineNumber.HasValue)
            .Select(l => (left ? l.LeftText : l.RightText) + ((left ? l.LeftHasNewline : l.RightHasNewline) ? "\n" : "")));
        AssertEx.Equal(left.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), Side(result.Lines, true));
        AssertEx.Equal(right.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), Side(result.Lines, false));
        int[] leftNumbers = result.Lines.Where(l => l.LeftLineNumber.HasValue).Select(l => l.LeftLineNumber!.Value).ToArray();
        int[] rightNumbers = result.Lines.Where(l => l.RightLineNumber.HasValue).Select(l => l.RightLineNumber!.Value).ToArray();
        AssertEx.True(leftNumbers.SequenceEqual(Enumerable.Range(1, leftNumbers.Length)), "Left line order changed");
        AssertEx.True(rightNumbers.SequenceEqual(Enumerable.Range(1, rightNumbers.Length)), "Right line order changed");
    }

    private static string RandomText(Random random)
    {
        int count = random.Next(9);
        if (count == 0) return "";
        return string.Join('\n', Enumerable.Range(0, count).Select(_ => "abcd"[random.Next(4)].ToString())) + (random.Next(2) == 0 ? "" : "\n");
    }

    private static int OracleDistance(string left, string right)
    {
        static (string, bool)[] Lines(string text)
        {
            if (text.Length == 0) return [];
            string[] split = text.Split('\n');
            bool final = text.EndsWith('\n');
            int count = split.Length - (final ? 1 : 0);
            return Enumerable.Range(0, count).Select(i => (split[i], i + 1 < count || final)).ToArray();
        }
        var a = Lines(left); var b = Lines(right);
        int[,] distance = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) distance[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) distance[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                distance[i, j] = a[i - 1] == b[j - 1] ? distance[i - 1, j - 1] : Math.Min(distance[i - 1, j], distance[i, j - 1]) + 1;
        return distance[a.Length, b.Length];
    }
}
