using System;

namespace ComparisonDemo;

internal static class Program
{
    private static void Main()
    {
        const string title = "LikeEdit Notepad";
        const int retryCount = 5;
        const bool showSummary = true;

        Console.WriteLine(title);
        Console.WriteLine("Ready to compare");

        for (int attempt = 1; attempt <= retryCount; attempt++)
        {
            Console.WriteLine($"Attempt {attempt}");
        }

        if (showSummary)
        {
            Console.WriteLine("Comparison complete.");
        }
    }
}
