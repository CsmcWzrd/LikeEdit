using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace LikeEdit.Testing;

internal sealed record TestCaseEvidence(string Name, bool Passed, double ElapsedMilliseconds, string? Error);

internal static class TestEvidence
{
    public static void Write(string path, string suite, IReadOnlyList<TestCaseEvidence> results, params Assembly[] assemblies)
    {
        string absolute = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        File.WriteAllText(absolute, SerializeReport(suite, results, assemblies));
    }

    public static void WriteBuildInfo(string suite, params Assembly[] assemblies) =>
        Console.WriteLine(SerializeReport(suite, Array.Empty<TestCaseEvidence>(), assemblies));

    private static string SerializeReport(string suite, IReadOnlyList<TestCaseEvidence> results, Assembly[] assemblies)
    {
        Assembly entry = Assembly.GetEntryAssembly() ?? assemblies[0];
        string fingerprint = Fingerprint(entry);
        var fingerprints = assemblies.Append(entry).Distinct().ToDictionary(a => a.GetName().Name ?? "unknown", Fingerprint);
        bool matches = fingerprint.Length == 64 && fingerprint.All(c => char.IsAsciiHexDigit(c)) && fingerprints.Values.All(x => x == fingerprint);
        string target = entry.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName ?? "unknown";
        string framework = target.Contains("Version=v", StringComparison.Ordinal) ? "net" + target.Split("Version=v", StringSplitOptions.None)[1].Split(',')[0] : "unknown";
        var report = new
        {
            schemaVersion = 1, suite, sourceFingerprint = fingerprint,
            assemblyFingerprintsMatch = matches, assemblyFingerprints = fingerprints,
            framework, timestampUtc = DateTimeOffset.UtcNow,
            environment = new
            {
                osPlatform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux",
                osDescription = RuntimeInformation.OSDescription, frameworkDescription = RuntimeInformation.FrameworkDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(), userInteractive = Environment.UserInteractive,
                compatibilityLayerDetected = DetectCompatibilityLayer()
            },
            total = results.Count, passed = results.Count(x => x.Passed), failed = results.Count(x => !x.Passed), skipped = 0, results
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    private static bool DetectCompatibilityLayer()
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (!NativeLibrary.TryLoad("ntdll.dll", out nint module)) return true;
        try { return NativeLibrary.TryGetExport(module, "wine_get_version", out _); }
        finally { NativeLibrary.Free(module); }
    }

    internal static string Fingerprint(Assembly assembly) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == "LikeEditSourceFingerprint")?.Value ?? "unversioned";
}
