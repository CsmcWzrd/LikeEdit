using System.Globalization;
using System.Text;

namespace LikeEdit.Core.Comparison;

/// <summary>Human-readable reports. Escapes terminal controls; not a patch-file serializer.</summary>
public static class ComparisonReportWriter
{
    public static void WriteFile(TextWriter writer, FileComparisonResult result, int context = 3)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(result);
        if (context is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(context));
        writer.WriteLine("--- " + Escape(result.LeftPath));
        writer.WriteLine("+++ " + Escape(result.RightPath));
        if (result.Status == ComparisonStatus.Equal)
        {
            writer.WriteLine("Files are byte-identical.");
            return;
        }
        if (!result.IsText || result.Status is ComparisonStatus.Error or ComparisonStatus.Skipped)
        {
            writer.WriteLine(Escape(result.Summary));
            if (!string.IsNullOrEmpty(result.PreviewUnavailableReason)) writer.WriteLine(Escape(result.PreviewUnavailableReason));
            return;
        }
        var lines = result.Lines;
        var leftPrefix = new int[lines.Count + 1];
        var rightPrefix = new int[lines.Count + 1];
        var ranges = new List<(int Start, int End)>();
        for (int i = 0; i < lines.Count; i++)
        {
            leftPrefix[i + 1] = leftPrefix[i] + (lines[i].LeftLineNumber.HasValue ? 1 : 0);
            rightPrefix[i + 1] = rightPrefix[i] + (lines[i].RightLineNumber.HasValue ? 1 : 0);
            if (lines[i].Kind == DiffLineKind.Equal) continue;
            int start = Math.Max(0, i - context), end = Math.Min(lines.Count, i + context + 1);
            if (ranges.Count > 0 && start <= ranges[^1].End)
                ranges[^1] = (ranges[^1].Start, Math.Max(end, ranges[^1].End));
            else ranges.Add((start, end));
        }
        foreach (var (start, end) in ranges)
        {
            int leftCount = leftPrefix[end] - leftPrefix[start], rightCount = rightPrefix[end] - rightPrefix[start];
            int leftStart = leftPrefix[start] + (leftCount == 0 ? 0 : 1);
            int rightStart = rightPrefix[start] + (rightCount == 0 ? 0 : 1);
            writer.WriteLine(FormattableString.Invariant($"@@ -{leftStart},{leftCount} +{rightStart},{rightCount} @@"));
            for (int i = start; i < end; i++)
            {
                DiffLine row = lines[i];
                if (row.Kind == DiffLineKind.Equal)
                {
                    WriteLine(writer, ' ', row.LeftText, row.LeftHasNewline);
                    continue;
                }
                int stop = i + 1;
                while (stop < end && lines[stop].Kind != DiffLineKind.Equal) stop++;
                for (int j = i; j < stop; j++)
                    if (lines[j].LeftLineNumber.HasValue) WriteLine(writer, '-', lines[j].LeftText, lines[j].LeftHasNewline);
                for (int j = i; j < stop; j++)
                    if (lines[j].RightLineNumber.HasValue) WriteLine(writer, '+', lines[j].RightText, lines[j].RightHasNewline);
                i = stop - 1;
            }
        }
        if (result.RepresentationDifferent)
            writer.WriteLine("Byte representation differs (encoding, BOM or line endings); decoded text is otherwise equal.");
        if (result.AlignmentWasCoarse)
            writer.WriteLine("Alignment work limit reached: the displayed changes are complete but may be coarser than a minimal diff.");
        writer.WriteLine(Escape(result.Summary));
    }

    public static void WriteDirectory(TextWriter writer, DirectoryComparisonResult result)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(result);
        writer.WriteLine("Left: " + Escape(result.LeftPath));
        writer.WriteLine("Right: " + Escape(result.RightPath));
        writer.WriteLine("Status\tRelative path\tLeft bytes\tRight bytes");
        foreach (DirectoryEntryResult entry in result.Entries)
        {
            string left = entry.LeftSize?.ToString(CultureInfo.InvariantCulture) ?? "-";
            string right = entry.RightSize?.ToString(CultureInfo.InvariantCulture) ?? "-";
            writer.WriteLine($"{entry.Status}\t{Escape(entry.RelativePath)}\t{left}\t{right}");
            if (!string.IsNullOrEmpty(entry.Message)) writer.WriteLine("  " + Escape(entry.Message));
        }
        writer.WriteLine(Escape(result.Summary));
        if (!result.IsComplete) writer.WriteLine("Comparison is incomplete: review errors, skipped entries and resource limits.");
    }

    public static string Escape(string value, bool keepTabs = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = new StringBuilder(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            if (keepTabs && rune.Value == '\t') { text.Append('\t'); continue; }
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                text.Append(rune.Value <= 0xffff ? $"\\u{rune.Value:X4}" : $"\\U{rune.Value:X8}");
            else text.Append(rune.ToString());
        }
        return text.ToString();
    }

    private static void WriteLine(TextWriter writer, char prefix, string text, bool hasNewline)
    {
        writer.Write(prefix);
        writer.WriteLine(Escape(text, keepTabs: true));
        if (!hasNewline) writer.WriteLine("\\ No newline at end of file");
    }
}
