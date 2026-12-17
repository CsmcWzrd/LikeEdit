using LikeEdit.Core;
using LikeEdit.Core.Comparison;

namespace LikeEdit.Tests;

public static class ComparisonCommandTests
{
    public static void Register(Action<string, Action> add)
    {
        add("Comparison arguments: no paths preserves normal editor startup", () =>
        {
            var parsed = LaunchArguments.Parse([]);
            AssertEx.Equal(LaunchMode.Edit, parsed.Mode);
            AssertEx.Equal(0, parsed.Paths.Count);
        });
        add("Comparison arguments: two space-containing operands remain intact", () =>
        {
            string[] input = ["-d", "left path/file.cs", "right path/file.cs"];
            var parsed = LaunchArguments.Parse(input);
            input[1] = "changed";
            AssertEx.Equal(LaunchMode.Compare, parsed.Mode);
            AssertEx.Equal("left path/file.cs", parsed.Paths[0]);
            AssertEx.Equal("right path/file.cs", parsed.Paths[1]);
        });
        add("Comparison arguments: optional delimiter permits hyphen paths", () =>
        {
            var parsed = LaunchArguments.Parse(["-d", "--", "-left", "-right"]);
            AssertEx.Equal(LaunchMode.Compare, parsed.Mode);
            AssertEx.Equal("-left", parsed.Paths[0]);
        });
        add("Comparison arguments: delimiter makes option-like editor filenames literal", () =>
        {
            var parsed = LaunchArguments.Parse(["notes.txt", "--", "-d", "--help", "--"]);
            AssertEx.Equal(LaunchMode.Edit, parsed.Mode);
            AssertEx.Equal(4, parsed.Paths.Count);
            AssertEx.Equal("--", parsed.Paths[3]);
        });
        add("Comparison arguments: help and version do not consume document paths", () =>
        {
            AssertEx.Equal(LaunchMode.Help, LaunchArguments.Parse(["--help"]).Mode);
            AssertEx.Equal(LaunchMode.Help, LaunchArguments.Parse(["-h"]).Mode);
            AssertEx.Equal(LaunchMode.Version, LaunchArguments.Parse(["--version"]).Mode);
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(["--help", "a.txt"]));
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(["--version", "a.txt"]));
        });
        add("Comparison arguments: invalid arity cannot silently open documents", () =>
        {
            foreach (string[] args in new[] { new[] { "-d" }, new[] { "-d", "a" }, new[] { "-d", "a", "b", "c" }, new[] { "-d", "--", "a" } })
                AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(args));
        });
        add("Comparison arguments: unknown switches and empty operands are rejected", () =>
        {
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(["--diff", "a", "b"]));
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(["file", "-d", "other"]));
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse(["-d", "", "right"]));
            AssertEx.Throws<ArgumentException>(() => LaunchArguments.Parse([" "]));
        });
        add("Comparison arguments: existing roots are classified and mixed kinds rejected", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "LikeEditArguments-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string file = Path.Combine(root, "text"); File.WriteAllText(file, "text");
                AssertEx.Equal(ComparisonInputKind.Files, LaunchArguments.GetComparisonKind(file, file));
                AssertEx.Equal(ComparisonInputKind.Directories, LaunchArguments.GetComparisonKind(root, root));
                AssertEx.Throws<ArgumentException>(() => LaunchArguments.GetComparisonKind(file, root));
                AssertEx.Throws<FileNotFoundException>(() => LaunchArguments.GetComparisonKind(file, Path.Combine(root, "absent")));
            }
            finally { Directory.Delete(root, true); }
        });
        add("Comparison report: unified context includes correct coordinates and replacement order", () =>
        {
            var result = Result([
                new(1,1,"header","header",DiffLineKind.Equal),
                new(2,2,"old","new",DiffLineKind.Changed),
                new(3,null,"removed","",DiffLineKind.Removed),
                new(4,3,"tail","tail",DiffLineKind.Equal)]);
            string report = Render(result, 1);
            AssertEx.True(report.Contains("@@ -1,4 +1,3 @@"));
            AssertEx.True(report.Contains("-old\n-removed\n+new\n"));
            AssertEx.True(report.Contains(" header\n") && report.Contains(" tail\n"));
        });
        add("Comparison report: addition to empty input uses zero left range", () =>
        {
            string report = Render(Result([new(null,1,"","hello",DiffLineKind.Added, false, false)]),0);
            AssertEx.True(report.Contains("@@ -0,0 +1,1 @@"));
            AssertEx.True(report.Contains("+hello\n\\ No newline at end of file"));
        });
        add("Comparison report: distant changes produce separate hunks", () =>
        {
            var lines = Enumerable.Range(1, 15).Select(i => new DiffLine(i,i,"line"+i,"line"+i,DiffLineKind.Equal)).ToArray();
            lines[1] = lines[1] with { RightText = "changed2", Kind = DiffLineKind.Changed };
            lines[13] = lines[13] with { RightText = "changed14", Kind = DiffLineKind.Changed };
            string report = Render(Result(lines),1);
            AssertEx.Equal(2, report.Split('\n').Count(s => s.StartsWith("@@", StringComparison.Ordinal)));
            AssertEx.True(report.Contains("@@ -1,3 +1,3 @@") && report.Contains("@@ -13,3 +13,3 @@"));
        });
        add("Comparison report: representation-only differences cannot look identical", () =>
        {
            string report = Render(Result([new(1,1,"a","a",DiffLineKind.Equal)]) with { RepresentationDifferent = true });
            AssertEx.True(report.Contains("Byte representation differs"));
            AssertEx.False(report.Contains("byte-identical"));
        });
        add("Comparison report: control codes and path newlines are escaped", () =>
        {
            string report = Render(Result([new(1,1,"\u001b[31mold","new\tvalue",DiffLineKind.Changed)]) with { LeftPath = "file\nspoof" });
            AssertEx.True(report.Contains("file\\u000Aspoof") && report.Contains("\\u001B[31mold"));
            AssertEx.False(report.Contains('\u001b'));
            AssertEx.True(report.Contains("new\tvalue"));
        });
        add("Comparison report: binary and unavailable previews retain explicit status", () =>
        {
            var result = new FileComparisonResult { LeftPath="a.bin",RightPath="b.bin",Status=ComparisonStatus.Different,IsText=false,Summary="Files differ.",PreviewUnavailableReason="Binary contents; no text preview." };
            string report = Render(result);
            AssertEx.True(report.Contains("Files differ.") && report.Contains("Binary contents"));
            AssertEx.False(report.Contains("@@"));
        });
        add("Comparison report: incomplete directory reports are explicit", () =>
        {
            var result = new DirectoryComparisonResult { LeftPath="left",RightPath="right",IsComplete=false,Entries=[new("locked",null,null,ComparisonStatus.Error,null,null,false,"Access denied")],Summary="One error" };
            using var output = new StringWriter();
            ComparisonReportWriter.WriteDirectory(output, result);
            AssertEx.True(output.ToString().Contains("Error\tlocked\t-\t-"));
            AssertEx.True(output.ToString().Contains("Comparison is incomplete"));
        });
    }

    private static FileComparisonResult Result(IReadOnlyList<DiffLine> lines) => new()
        { LeftPath="left.txt",RightPath="right.txt",Status=ComparisonStatus.Different,IsText=true,Lines=lines,Summary="Files differ." };

    private static string Render(FileComparisonResult result, int context=3)
    {
        using var output = new StringWriter { NewLine = "\n" };
        ComparisonReportWriter.WriteFile(output, result, context);
        return output.ToString();
    }
}
