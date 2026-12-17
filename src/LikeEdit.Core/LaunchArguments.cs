namespace LikeEdit.Core;

public enum LaunchMode { Edit, Compare, Help, Version }
public enum ComparisonInputKind { Files, Directories }

/// <summary>Shared, side-effect-free argument parsing for the GUI and terminal frontends.</summary>
public sealed record LaunchArguments(LaunchMode Mode, IReadOnlyList<string> Paths)
{
    public static LaunchArguments Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Any(a => a is null)) throw new ArgumentException("Arguments cannot be null.", nameof(args));
        if (args.Length == 0) return new(LaunchMode.Edit, Array.Empty<string>());
        if (args[0] is "-h" or "--help" or "-?")
        {
            if (args.Length != 1) throw new ArgumentException("Help takes no file arguments.");
            return new(LaunchMode.Help, Array.Empty<string>());
        }
        if (args[0] == "--version")
        {
            if (args.Length != 1) throw new ArgumentException("Version takes no file arguments.");
            return new(LaunchMode.Version, Array.Empty<string>());
        }
        if (args[0] == "-d")
        {
            int first = args.Length > 1 && args[1] == "--" ? 2 : 1;
            if (args.Length - first != 2) throw new ArgumentException("-d requires exactly two files or two directories.");
            string[] pair = args[first..];
            ValidatePaths(pair);
            return new(LaunchMode.Compare, Array.AsReadOnly(pair));
        }
        var paths = new List<string>();
        bool literal = false;
        foreach (string argument in args)
        {
            if (!literal && argument == "--") { literal = true; continue; }
            if (!literal && argument.StartsWith('-'))
                throw new ArgumentException($"Unknown option '{argument}'. Use -d first for comparison, or -- before a filename starting with '-'.");
            paths.Add(argument);
        }
        ValidatePaths(paths);
        return new(LaunchMode.Edit, paths.AsReadOnly());
    }

    /// <summary>Classifies existing roots. Missing/inaccessible paths propagate their actual I/O errors.</summary>
    public static ComparisonInputKind GetComparisonKind(string left, string right)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(left);
        ArgumentException.ThrowIfNullOrWhiteSpace(right);
        FileAttributes a = File.GetAttributes(Path.GetFullPath(left));
        FileAttributes b = File.GetAttributes(Path.GetFullPath(right));
        bool leftDirectory = (a & FileAttributes.Directory) != 0;
        bool rightDirectory = (b & FileAttributes.Directory) != 0;
        if (leftDirectory != rightDirectory)
            throw new ArgumentException("Compare two files or two directories; a file cannot be compared with a directory.");
        return leftDirectory ? ComparisonInputKind.Directories : ComparisonInputKind.Files;
    }

    public static string Usage(string application) => $"""
        Usage:
          {application} [--] [file ...]
          {application} -d [--] <left-file> <right-file>
          {application} -d [--] <left-directory> <right-directory>
          {application} --help
          {application} --version

        -d compares exactly two existing paths of the same kind.
        Directory comparison is recursive. Comparison never modifies either input.
        Quote paths containing spaces. Use -- before literal filenames starting with '-'.
        """;

    private static void ValidatePaths(IEnumerable<string> paths)
    {
        if (paths.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("File and directory paths cannot be empty.");
    }
}
