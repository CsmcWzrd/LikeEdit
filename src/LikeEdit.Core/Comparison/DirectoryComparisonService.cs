namespace LikeEdit.Core.Comparison;

public static partial class ComparisonService
{
    public static DirectoryComparisonResult CompareDirectories(string left, string right, CancellationToken cancellationToken = default) =>
        CompareDirectories(left, right, ComparisonLimits.Default, cancellationToken);

    public static DirectoryComparisonResult CompareDirectories(string left, string right, ComparisonLimits limits,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        string leftPath = left ?? "", rightPath = right ?? "";
        var entries = new List<DirectoryEntryResult>();
        bool complete = true;
        bool knownDifferences = false;
        int visited = 0;
        StringComparer names = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entryIndices = new Dictionary<string, int>(names);
        try
        {
            leftPath = NormalizePath(left);
            rightPath = NormalizePath(right);
            string? linked = LinkedComponent(leftPath) ?? LinkedComponent(rightPath);
            if (linked is not null)
            {
                Add(new(".", leftPath, rightPath, ComparisonStatus.Skipped, null, null, true,
                    "Symbolic links and reparse points are not followed: " + linked));
                return Finish();
            }
            EnsureDirectory(leftPath);
            EnsureDirectory(rightPath);
            var pending = new Stack<DirectoryPair>();
            pending.Push(new(leftPath, rightPath, "", 0));
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DirectoryPair current = pending.Pop();
                Dictionary<string, string> a, b;
                try
                {
                    // A second check detects a directory that became a link after enumeration.
                    linked = current.Left is null ? null : LinkedComponent(current.Left);
                    linked ??= current.Right is null ? null : LinkedComponent(current.Right);
                    if (linked is not null)
                    {
                        Add(new(DisplayRelative(current.Relative), current.Left, current.Right, ComparisonStatus.Skipped,
                            null, null, true, "Directory became a symbolic link/reparse point; subtree skipped."));
                        continue;
                    }
                    int available = limits.MaximumDirectoryEntries - visited;
                    a = Children(current.Left, names, available, cancellationToken);
                    b = Children(current.Right, names, available, cancellationToken);
                }
                catch (ScanLimitException)
                {
                    AddLimit(current.Relative);
                    break;
                }
                catch (Exception ex) when (ComparisonError(ex))
                {
                    Add(new(DisplayRelative(current.Relative), current.Left, current.Right, ComparisonStatus.Error,
                        null, null, true, "Cannot enumerate this subtree: " + ex.Message));
                    continue;
                }

                if (a.Count == 0 && b.Count == 0 && current.Left is not null && current.Right is not null && current.Relative.Length > 0)
                    Add(new(current.Relative, current.Left, current.Right, ComparisonStatus.Equal, null, null, true, "Both directories are empty."));
                var union = a.Keys.Concat(b.Keys).Distinct(names).OrderBy(s => s, names).ThenBy(s => s, StringComparer.Ordinal);
                foreach (string name in union)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++visited > limits.MaximumDirectoryEntries)
                    {
                        AddLimit(current.Relative);
                        pending.Clear();
                        break;
                    }
                    a.TryGetValue(name, out string? leftItem);
                    b.TryGetValue(name, out string? rightItem);
                    string relative = current.Relative.Length == 0 ? name : current.Relative + "/" + name;
                    try
                    {
                        FileAttributes leftAttributes = leftItem is null ? 0 : File.GetAttributes(leftItem);
                        FileAttributes rightAttributes = rightItem is null ? 0 : File.GetAttributes(rightItem);
                        bool leftDirectory = leftItem is not null && (leftAttributes & FileAttributes.Directory) != 0;
                        bool rightDirectory = rightItem is not null && (rightAttributes & FileAttributes.Directory) != 0;
                        if (((leftAttributes | rightAttributes) & FileAttributes.ReparsePoint) != 0)
                        {
                            Add(new(relative, leftItem, rightItem, ComparisonStatus.Skipped, null, null,
                                leftDirectory || rightDirectory, "Symbolic link/reparse point; neither target is followed."));
                            continue;
                        }
                        string? special = leftItem is null || leftDirectory ? null : SpecialEntryReason(leftItem);
                        special ??= rightItem is null || rightDirectory ? null : SpecialEntryReason(rightItem);
                        if (special is not null)
                        {
                            Add(new(relative, leftItem, rightItem, ComparisonStatus.Skipped, null, null, false, special));
                            continue;
                        }
                        long? leftSize = leftItem is null || leftDirectory ? null : Stamp(leftItem).Length;
                        long? rightSize = rightItem is null || rightDirectory ? null : Stamp(rightItem).Length;
                        if (leftItem is not null && rightItem is not null && leftDirectory != rightDirectory)
                        {
                            Add(new(relative, leftItem, rightItem, ComparisonStatus.TypeConflict,
                                leftSize, rightSize, true, "A file on one side is a directory on the other; conflicting subtree is not descended."));
                            continue;
                        }
                        if (leftDirectory || rightDirectory)
                        {
                            if (leftItem is null || rightItem is null)
                                Add(new(relative, leftItem, rightItem,
                                    leftItem is null ? ComparisonStatus.RightOnly : ComparisonStatus.LeftOnly,
                                    null, null, true, "Directory exists on one side only."));
                            if (current.Depth >= limits.MaximumDirectoryDepth)
                                Add(new(relative, leftItem, rightItem, ComparisonStatus.Skipped, null, null, true,
                                    $"Directory depth limit ({limits.MaximumDirectoryDepth}) reached; subtree not examined."));
                            else pending.Push(new(leftItem, rightItem, relative, current.Depth + 1));
                            continue;
                        }
                        if (leftItem is null || rightItem is null)
                        {
                            Add(new(relative, leftItem, rightItem,
                                leftItem is null ? ComparisonStatus.RightOnly : ComparisonStatus.LeftOnly,
                                leftSize, rightSize, false));
                            continue;
                        }
                        linked = LinkedComponent(leftItem) ?? LinkedComponent(rightItem);
                        if (linked is not null)
                        {
                            Add(new(relative, leftItem, rightItem, ComparisonStatus.Skipped, leftSize, rightSize,
                                false, "A path component became a symbolic link/reparse point; file skipped."));
                            continue;
                        }
                        PairBytes pair = ReadPair(leftItem, rightItem, 0, cancellationToken);
                        Add(new(relative, leftItem, rightItem, pair.Equal ? ComparisonStatus.Equal : ComparisonStatus.Different,
                            pair.LeftLength, pair.RightLength, false));
                    }
                    catch (Exception ex) when (ComparisonError(ex))
                    {
                        Add(new(relative, leftItem, rightItem, ComparisonStatus.Error, null, null, false, ex.Message));
                    }
                }
            }
        }
        catch (Exception ex) when (ComparisonError(ex))
        {
            Add(new(".", leftPath, rightPath, ComparisonStatus.Error, null, null, true, ex.Message));
        }
        return Finish();

        void AddLimit(string relative)
        {
            complete = false;
            Add(new(DisplayRelative(relative), null, null, ComparisonStatus.Skipped, null, null, true,
                $"Directory entry limit ({limits.MaximumDirectoryEntries:N0}) reached; remaining paths were not examined."));
        }

        void Add(DirectoryEntryResult entry)
        {
            // A directory can first be observed on one side and later fail enumeration or
            // hit a traversal limit. Keep one row per path, including that earlier finding.
            if (entryIndices.TryGetValue(entry.RelativePath, out int index))
            {
                DirectoryEntryResult previous = entries[index];
                knownDifferences |= previous.Status is ComparisonStatus.Different or ComparisonStatus.LeftOnly or
                    ComparisonStatus.RightOnly or ComparisonStatus.TypeConflict;
                entries[index] = entry with
                {
                    LeftPath = entry.LeftPath ?? previous.LeftPath,
                    RightPath = entry.RightPath ?? previous.RightPath,
                    Message = string.IsNullOrEmpty(previous.Message) ? entry.Message : previous.Message + " " + entry.Message
                };
            }
            else
            {
                entryIndices.Add(entry.RelativePath, entries.Count);
                entries.Add(entry);
            }
        }

        DirectoryComparisonResult Finish()
        {
            entries.Sort((a, b) =>
            {
                int order = names.Compare(a.RelativePath, b.RelativePath);
                return order != 0 ? order : StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath);
            });
            int errors = entries.Count(e => e.Status == ComparisonStatus.Error);
            int skipped = entries.Count(e => e.Status == ComparisonStatus.Skipped);
            bool differences = knownDifferences || entries.Any(e => e.Status is ComparisonStatus.Different or ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly or ComparisonStatus.TypeConflict);
            bool finished = complete && errors == 0 && skipped == 0;
            int different = entries.Count(e => e.Status == ComparisonStatus.Different);
            int leftOnly = entries.Count(e => e.Status == ComparisonStatus.LeftOnly);
            int rightOnly = entries.Count(e => e.Status == ComparisonStatus.RightOnly);
            int conflicts = entries.Count(e => e.Status == ComparisonStatus.TypeConflict);
            int equal = entries.Count(e => e.Status == ComparisonStatus.Equal);
            string summary = $"{different:N0} different; {leftOnly:N0} left only; {rightOnly:N0} right only; {conflicts:N0} type conflict(s); {equal:N0} equal; {errors:N0} error(s); {skipped:N0} skipped.";
            if (!finished) summary += " Comparison is incomplete.";
            else if (!differences) summary += " Directories match.";
            return new()
            {
                LeftPath = leftPath, RightPath = rightPath, Entries = entries.AsReadOnly(),
                IsComplete = finished, HasDifferences = differences, ErrorCount = errors, SkippedCount = skipped, Summary = summary
            };
        }
    }

    private readonly record struct DirectoryPair(string? Left, string? Right, string Relative, int Depth);
    private sealed class ScanLimitException : Exception { }
    private static string DisplayRelative(string relative) => relative.Length == 0 ? "." : relative;

    private static Dictionary<string, string> Children(string? path, StringComparer comparer, int limit, CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, string>(comparer);
        if (path is null) return entries;
        EnsureDirectory(path);
        foreach (string child in Directory.EnumerateFileSystemEntries(path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= limit) throw new ScanLimitException();
            string name = Path.GetFileName(child);
            if (!entries.TryAdd(name, child))
                throw new IOException("Names collide under this platform's path comparison rules: " + name);
        }
        return entries;
    }

    private static void EnsureDirectory(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.Directory) == 0)
            throw new IOException("Expected a directory, but this path is a file: " + path);
    }
}
