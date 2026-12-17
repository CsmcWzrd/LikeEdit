using System.Globalization;
using System.Text;

namespace LikeEdit.Core.Comparison;

/// <summary>Read-only, cancellable byte comparison with bounded decoded-text previews.</summary>
public static partial class ComparisonService
{
    public static FileComparisonResult CompareFiles(string left, string right, CancellationToken cancellationToken = default) =>
        CompareFiles(left, right, ComparisonLimits.Default, cancellationToken);

    public static FileComparisonResult CompareFiles(string left, string right, ComparisonLimits limits,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        string leftPath = left ?? "", rightPath = right ?? "";
        try
        {
            leftPath = NormalizePath(left);
            rightPath = NormalizePath(right);
            string? linked = LinkedComponent(leftPath) ?? LinkedComponent(rightPath);
            if (linked is not null)
                return Unavailable(leftPath, rightPath, ComparisonStatus.Skipped, "Symbolic links and reparse points are not followed: " + linked);
            string? special = SpecialEntryReason(leftPath) ?? SpecialEntryReason(rightPath);
            if (special is not null)
                return Unavailable(leftPath, rightPath, ComparisonStatus.Skipped, special);
            EnsureFile(leftPath);
            EnsureFile(rightPath);
            PairBytes pair = ReadPair(leftPath, rightPath, limits.MaximumPreviewBytes, cancellationToken);
            ComparisonStatus status = pair.Equal ? ComparisonStatus.Equal : ComparisonStatus.Different;
            string byteSummary = pair.Equal
                ? $"Files are identical ({pair.LeftLength.ToString("N0", CultureInfo.InvariantCulture)} bytes)."
                : "File bytes differ.";
            if (pair.LeftBytes is null || pair.RightBytes is null)
                return new()
                {
                    LeftPath = leftPath, RightPath = rightPath, Status = status, Summary = byteSummary,
                    PreviewUnavailableReason = $"Text preview is limited to {limits.MaximumPreviewBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes per file; byte comparison completed."
                };
            if (!TryDecode(pair.LeftBytes, out string leftText, out string? leftEncoding) ||
                !TryDecode(pair.RightBytes, out string rightText, out string? rightEncoding))
                return new()
                {
                    LeftPath = leftPath, RightPath = rightPath, Status = status, Summary = byteSummary,
                    PreviewUnavailableReason = "Binary or unsupported/malformed text encoding; byte comparison completed. UTF-16/32 text needs a BOM for automatic comparison."
                };

            var a = LineDiffer.Split(leftText, limits.MaximumPreviewLines, cancellationToken);
            var b = LineDiffer.Split(rightText, limits.MaximumPreviewLines, cancellationToken);
            if (a is null || b is null)
                return new()
                {
                    LeftPath = leftPath, RightPath = rightPath, Status = status,
                    LeftEncoding = leftEncoding, RightEncoding = rightEncoding, Summary = byteSummary,
                    PreviewUnavailableReason = $"Text preview is limited to {limits.MaximumPreviewLines.ToString("N0", CultureInfo.InvariantCulture)} lines per file; byte comparison completed."
                };
            var aligned = LineDiffer.Align(a, b, limits, cancellationToken);
            bool representation = !pair.Equal && aligned.Added == 0 && aligned.Removed == 0;
            string summary = pair.Equal ? byteSummary : representation
                ? "File bytes differ; decoded text is equal (encoding, BOM or line-ending differences)."
                : $"{aligned.Removed:N0} removed, {aligned.Added:N0} added; {aligned.ChangeStarts.Count:N0} changed block(s).";
            if (aligned.Coarse) summary += " Alignment work limit reached; the changed region is shown without a minimal edit guarantee.";
            return new()
            {
                LeftPath = leftPath, RightPath = rightPath, Status = status, IsText = true,
                LeftEncoding = leftEncoding, RightEncoding = rightEncoding,
                Lines = aligned.Lines.AsReadOnly(), ChangeStarts = aligned.ChangeStarts.AsReadOnly(),
                AddedLines = aligned.Added, RemovedLines = aligned.Removed,
                RepresentationDifferent = representation, AlignmentWasCoarse = aligned.Coarse, Summary = summary
            };
        }
        catch (Exception ex) when (ComparisonError(ex))
        {
            return Unavailable(leftPath, rightPath, ComparisonStatus.Error, "Comparison failed: " + ex.Message);
        }
    }

    private static FileComparisonResult Unavailable(string left, string right, ComparisonStatus status, string reason) => new()
    {
        LeftPath = left, RightPath = right, Status = status, Summary = reason, PreviewUnavailableReason = reason
    };

    private static string NormalizePath(string? path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.GetFullPath(path);
    }

    private static void EnsureFile(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Directory) != 0)
            throw new IOException("Expected a file, but this path is a directory: " + path);
        if ((attributes & FileAttributes.Device) != 0)
            throw new IOException("Device files cannot be compared: " + path);
        string? special = SpecialEntryReason(path);
        if (special is not null) throw new IOException(special);
    }

    // Reject linked ancestors as well as the final path. This is an optimistic filesystem check,
    // not an atomic no-follow guarantee against concurrent replacement of path components.
    private static string? LinkedComponent(string path)
    {
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return current;
            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    private static bool TryDecode(byte[] bytes, out string text, out string? encoding)
    {
        try
        {
            var (format, preamble) = TextFileFormat.Detect(bytes, null);
            text = format.CreateEncoding().GetString(bytes.AsSpan(preamble));
            if (text.Contains('\0')) { text = ""; encoding = null; return false; }
            encoding = format.DisplayName;
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = ""; encoding = null; return false;
        }
    }

    private readonly record struct FileStamp(long Length, long LastWriteTicks);
    private readonly record struct PairBytes(bool Equal, long LeftLength, long RightLength, byte[]? LeftBytes, byte[]? RightBytes);

    private static FileStamp Stamp(string path)
    {
        var info = new FileInfo(path);
        info.Refresh();
        if (!info.Exists) throw new FileNotFoundException("The file disappeared while comparing.", path);
        return new(info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private static PairBytes ReadPair(string left, string right, int previewLimit, CancellationToken cancellationToken)
    {
        const int blockSize = 128 * 1024;
        cancellationToken.ThrowIfCancellationRequested();
        EnsureFile(left);
        EnsureFile(right);
        FileStamp leftBefore = Stamp(left), rightBefore = Stamp(right);
        bool capture = previewLimit > 0 && leftBefore.Length <= previewLimit && rightBefore.Length <= previewLimit;
        byte[]? leftBytes = capture ? new byte[checked((int)leftBefore.Length)] : null;
        byte[]? rightBytes = capture ? new byte[checked((int)rightBefore.Length)] : null;
        byte[] leftBlock = new byte[blockSize], rightBlock = new byte[blockSize];
        using var a = new FileStream(left, FileMode.Open, FileAccess.Read, FileShare.Read, blockSize, FileOptions.SequentialScan);
        using var b = new FileStream(right, FileMode.Open, FileAccess.Read, FileShare.Read, blockSize, FileOptions.SequentialScan);
        if (a.Length != leftBefore.Length || b.Length != rightBefore.Length)
            throw new IOException("A file changed while the comparison was starting. Refresh the comparison.");
        long leftOffset = 0, rightOffset = 0;
        bool equal = leftBefore.Length == rightBefore.Length;
        while (leftOffset < leftBefore.Length || rightOffset < rightBefore.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int leftCount = (int)Math.Min(blockSize, leftBefore.Length - leftOffset);
            int rightCount = (int)Math.Min(blockSize, rightBefore.Length - rightOffset);
            a.ReadExactly(leftBlock.AsSpan(0, leftCount));
            b.ReadExactly(rightBlock.AsSpan(0, rightCount));
            if (leftCount != rightCount || !leftBlock.AsSpan(0, leftCount).SequenceEqual(rightBlock.AsSpan(0, rightCount))) equal = false;
            if (capture)
            {
                leftBlock.AsSpan(0, leftCount).CopyTo(leftBytes!.AsSpan((int)leftOffset));
                rightBlock.AsSpan(0, rightCount).CopyTo(rightBytes!.AsSpan((int)rightOffset));
            }
            leftOffset += leftCount;
            rightOffset += rightCount;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (a.ReadByte() != -1 || b.ReadByte() != -1 || Stamp(left) != leftBefore || Stamp(right) != rightBefore)
            throw new IOException("A file changed during comparison. Refresh the comparison.");
        return new(equal, leftBefore.Length, rightBefore.Length, leftBytes, rightBytes);
    }

    private static bool ComparisonError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or System.Security.SecurityException;
}
