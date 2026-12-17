using System;

namespace ComparisonDemo;

internal static class Program
{
    private static void Main()
    {
        const string title = "LikeEdit Notepad";
        const int retryCount = 3;

        Console.WriteLine(title);
        Console.WriteLine("Ready");

        for (int attempt = 1; attempt <= retryCount; attempt++)
        {
            Console.WriteLine($"Attempt {attempt}");
        }
    }
}
