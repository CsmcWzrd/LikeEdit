using LikeEdit.Core;
using LikeEdit.Core.Comparison;

namespace LikeEdit.Terminal;

internal static class ComparisonCommand
{
    public static int Run(string left, string right)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        System.Console.CancelKeyPress += handler;
        try
        {
            if (LaunchArguments.GetComparisonKind(left, right) == ComparisonInputKind.Files)
            {
                FileComparisonResult result = ComparisonService.CompareFiles(left, right, cancellation.Token);
                ComparisonReportWriter.WriteFile(System.Console.Out, result);
                return result.Status switch { ComparisonStatus.Equal => 0, ComparisonStatus.Different => 1, _ => 2 };
            }
            DirectoryComparisonResult directory = ComparisonService.CompareDirectories(left, right, cancellation.Token);
            ComparisonReportWriter.WriteDirectory(System.Console.Out, directory);
            return !directory.IsComplete || directory.ErrorCount != 0 || directory.SkippedCount != 0 ? 2 : directory.HasDifferences ? 1 : 0;
        }
        catch (OperationCanceledException)
        {
            System.Console.Error.WriteLine("LikeEdit comparison cancelled.");
            return 130;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or System.Security.SecurityException)
        {
            System.Console.Error.WriteLine("LikeEdit comparison: " + ComparisonReportWriter.Escape(ex.Message));
            return 2;
        }
        finally { System.Console.CancelKeyPress -= handler; }
    }
}
