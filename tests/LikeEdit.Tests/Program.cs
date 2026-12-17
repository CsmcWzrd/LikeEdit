using System.Diagnostics;
using LikeEdit.Testing;
using LikeEdit.Core;
using LikeEdit.Syntax;

namespace LikeEdit.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        var tests = new List<(string Name, Action Body)>();
        void Add(string name, Action body) => tests.Add((name, body));
        CoreTests.Register(Add);
        SyntaxTests.Register(Add);
        LayoutTests.Register(Add);
        PersistenceTests.Register(Add);
        EncodingTests.Register(Add);
        EncodingSampleTests.Register(Add);
        StandardEditingTests.Register(Add);
        RecentFilesTests.Register(Add);
        HistoryStorageTests.Register(Add);
        DocumentFingerprintTests.Register(Add);
        ComparisonCoreTests.Register(Add);
        ComparisonCommandTests.Register(Add);
        var results = new List<TestCaseEvidence>();
        int failures = 0;
        var total = Stopwatch.StartNew();
        foreach (var (name, body) in tests)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                body();
                Console.WriteLine($"PASS {name}");
                results.Add(new(name, true, timer.Elapsed.TotalMilliseconds, null));
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"FAIL {name}: {ex}");
                results.Add(new(name, false, timer.Elapsed.TotalMilliseconds, ex.ToString()));
            }
        }
        Console.WriteLine($"\n{tests.Count - failures}/{tests.Count} passed; {failures} failed; {total.Elapsed.TotalSeconds:F3}s");
        if (args.Length == 2 && args[0] == "--json")
        {
            TestEvidence.Write(args[1], "LikeEdit.Tests", results, typeof(TextDocument).Assembly, typeof(SyntaxCache).Assembly);
        }
        return failures == 0 ? 0 : 1;
    }
}
