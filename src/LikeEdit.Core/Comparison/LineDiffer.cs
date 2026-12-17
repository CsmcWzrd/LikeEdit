namespace LikeEdit.Core.Comparison;

internal static class LineDiffer
{
    internal readonly record struct Line(string Text, bool HasNewline);
    private enum StepKind { Equal, Remove, Add }
    private readonly record struct Step(StepKind Kind, int Left, int Right);
    internal sealed record Alignment(List<DiffLine> Lines, List<int> ChangeStarts, int Added, int Removed, bool Coarse);

    internal static Line[]? Split(string text, int maximumLines, CancellationToken cancellationToken)
    {
        var lines = new List<Line>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (text[i] is not ('\r' or '\n')) continue;
            if (lines.Count >= maximumLines) return null;
            lines.Add(new(text[start..i], true));
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        if (start < text.Length)
        {
            if (lines.Count >= maximumLines) return null;
            lines.Add(new(text[start..], false));
        }
        return lines.ToArray();
    }

    internal static Alignment Align(Line[] a, Line[] b, ComparisonLimits limits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            if ((prefix & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            prefix++;
        }
        int suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - suffix - 1] == b[b.Length - suffix - 1])
        {
            if ((suffix & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            suffix++;
        }
        int n = a.Length - prefix - suffix, m = b.Length - prefix - suffix;
        var steps = new List<Step>(a.Length + b.Length);
        for (int i = 0; i < prefix; i++) steps.Add(new(StepKind.Equal, i, i));
        bool coarse = false;
        if (n == 0)
            for (int j = 0; j < m; j++) steps.Add(new(StepKind.Add, -1, prefix + j));
        else if (m == 0)
            for (int i = 0; i < n; i++) steps.Add(new(StepKind.Remove, prefix + i, -1));
        else
        {
            List<Step>? middle = Myers(a, b, prefix, n, m, limits, cancellationToken);
            if (middle is null)
            {
                coarse = true;
                for (int i = 0; i < n; i++) steps.Add(new(StepKind.Remove, prefix + i, -1));
                for (int j = 0; j < m; j++) steps.Add(new(StepKind.Add, -1, prefix + j));
            }
            else steps.AddRange(middle);
        }
        for (int i = suffix; i > 0; i--) steps.Add(new(StepKind.Equal, a.Length - i, b.Length - i));

        var rows = new List<DiffLine>();
        var starts = new List<int>();
        int added = 0, removed = 0, position = 0;
        while (position < steps.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Step step = steps[position];
            if (step.Kind == StepKind.Equal)
            {
                rows.Add(new(step.Left + 1, step.Right + 1, a[step.Left].Text, b[step.Right].Text,
                    DiffLineKind.Equal, a[step.Left].HasNewline, b[step.Right].HasNewline));
                position++;
                continue;
            }
            starts.Add(rows.Count);
            var removals = new List<int>();
            var additions = new List<int>();
            while (position < steps.Count && steps[position].Kind != StepKind.Equal)
            {
                step = steps[position++];
                if (step.Kind == StepKind.Remove) removals.Add(step.Left);
                else additions.Add(step.Right);
            }
            added += additions.Count; removed += removals.Count;
            for (int i = 0; i < Math.Max(removals.Count, additions.Count); i++)
            {
                if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                int left = i < removals.Count ? removals[i] : -1;
                int right = i < additions.Count ? additions[i] : -1;
                rows.Add(new(left < 0 ? null : left + 1, right < 0 ? null : right + 1,
                    left < 0 ? "" : a[left].Text, right < 0 ? "" : b[right].Text,
                    left < 0 ? DiffLineKind.Added : right < 0 ? DiffLineKind.Removed : DiffLineKind.Changed,
                    left >= 0 && a[left].HasNewline, right >= 0 && b[right].HasNewline));
            }
        }
        return new(rows, starts, added, removed, coarse);
    }

    private static List<Step>? Myers(Line[] a, Line[] b, int start, int n, int m, ComparisonLimits limits, CancellationToken cancellationToken)
    {
        int maximum = checked(n + m);
        int width = checked(2 * maximum + 3);
        if (width > limits.MaximumMyersTraceCells) return null;
        int offset = maximum + 1;
        var v = new int[width];
        var trace = new List<int[]>();
        long work = 0, traceCells = 0;
        for (int d = 0; d <= maximum; d++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            traceCells += width;
            if (traceCells > limits.MaximumMyersTraceCells) return null;
            trace.Add((int[])v.Clone());
            for (int k = -d; k <= d; k += 2)
            {
                if (++work > limits.MaximumAlignmentWork) return null;
                if ((work & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1] : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[start + x] == b[start + y])
                {
                    if (++work > limits.MaximumAlignmentWork) return null;
                    if ((work & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    x++; y++;
                }
                v[offset + k] = x;
                if (x >= n && y >= m) return Backtrack(trace, d, offset, start, n, m, cancellationToken);
            }
        }
        throw new InvalidOperationException("The bounded diff search did not terminate.");
    }

    private static List<Step> Backtrack(List<int[]> trace, int last, int offset, int start, int x, int y, CancellationToken cancellationToken)
    {
        var reverse = new List<Step>();
        for (int d = last; d >= 0; d--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int[] previous = trace[d];
            int k = x - y;
            int previousK = k == -d || (k != d && previous[offset + k - 1] < previous[offset + k + 1]) ? k + 1 : k - 1;
            int previousX = previous[offset + previousK];
            int previousY = previousX - previousK;
            while (x > previousX && y > previousY)
            {
                reverse.Add(new(StepKind.Equal, start + --x, start + --y));
            }
            if (d == 0) break;
            if (x == previousX) reverse.Add(new(StepKind.Add, -1, start + --y));
            else reverse.Add(new(StepKind.Remove, start + --x, -1));
        }
        reverse.Reverse();
        return reverse;
    }
}
