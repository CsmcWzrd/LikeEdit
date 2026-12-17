namespace LikeEdit.Core.Comparison;

public enum ComparisonStatus { Equal, Different, LeftOnly, RightOnly, TypeConflict, Skipped, Error }
public enum DiffLineKind { Equal, Changed, Removed, Added }

/// <summary>One aligned, read-only display row. Line numbers are one-based; a null number is a gap.</summary>
public sealed record DiffLine(int? LeftLineNumber, int? RightLineNumber, string LeftText, string RightText,
    DiffLineKind Kind, bool LeftHasNewline = true, bool RightHasNewline = true);

public sealed record FileComparisonResult
{
    public string LeftPath { get; init; } = "";
    public string RightPath { get; init; } = "";
    public ComparisonStatus Status { get; init; }
    public bool IsText { get; init; }
    public string? LeftEncoding { get; init; }
    public string? RightEncoding { get; init; }
    public IReadOnlyList<DiffLine> Lines { get; init; } = Array.Empty<DiffLine>();
    public IReadOnlyList<int> ChangeStarts { get; init; } = Array.Empty<int>();
    public int AddedLines { get; init; }
    public int RemovedLines { get; init; }
    public string Summary { get; init; } = "";
    public string? PreviewUnavailableReason { get; init; }
    /// <summary>Bytes differ while decoded lines and final-newline presence agree.</summary>
    public bool RepresentationDifferent { get; init; }
    /// <summary>A bounded alignment fallback was used; all text is retained, but the edit script may not be minimal.</summary>
    public bool AlignmentWasCoarse { get; init; }
}

public sealed record DirectoryEntryResult(string RelativePath, string? LeftPath, string? RightPath,
    ComparisonStatus Status, long? LeftSize, long? RightSize, bool IsDirectory, string? Message = null);

public sealed record DirectoryComparisonResult
{
    public string LeftPath { get; init; } = "";
    public string RightPath { get; init; } = "";
    public IReadOnlyList<DirectoryEntryResult> Entries { get; init; } = Array.Empty<DirectoryEntryResult>();
    public bool IsComplete { get; init; }
    public bool HasDifferences { get; init; }
    public int ErrorCount { get; init; }
    public int SkippedCount { get; init; }
    public string Summary { get; init; } = "";
}

/// <summary>Bounded resource policy. Limits may be reduced by hosts/tests; positive values are required.</summary>
public sealed record ComparisonLimits
{
    public static ComparisonLimits Default { get; } = new();
    public int MaximumPreviewBytes { get; init; } = 16 * 1024 * 1024;
    public int MaximumPreviewLines { get; init; } = 100_000;
    /// <summary>Maximum visited child names; a separate root diagnostic row may also be returned.</summary>
    public int MaximumDirectoryEntries { get; init; } = 100_000;
    public int MaximumDirectoryDepth { get; init; } = 256;
    public long MaximumAlignmentWork { get; init; } = 8_000_000;
    public int MaximumMyersTraceCells { get; init; } = 2_000_000;

    internal void Validate()
    {
        if (MaximumPreviewBytes < 1 || MaximumPreviewLines < 1 || MaximumDirectoryEntries < 1 ||
            MaximumDirectoryDepth < 1 || MaximumAlignmentWork < 1 || MaximumMyersTraceCells < 1)
            throw new ArgumentOutOfRangeException(nameof(ComparisonLimits), "Comparison limits must be positive.");
    }
}
