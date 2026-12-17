using System.Security.Cryptography;
using System.Text.Json;
using LikeEdit.Core;

namespace LikeEdit.Tests;

public static class EncodingSampleTests
{
    public static void Register(Action<string, Action> test)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "EncodingSamples");
        using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "catalog.json")));
        foreach (JsonElement entry in catalog.RootElement.EnumerateArray())
        {
            string name = entry.GetProperty("fileName").GetString()!;
            var encoding = Enum.Parse<TextFileEncoding>(entry.GetProperty("encoding").GetString()!);
            bool bom = entry.GetProperty("bom").GetBoolean();
            bool explicitOpen = entry.GetProperty("explicitOpenRequired").GetBoolean();
            string expectedText = entry.GetProperty("expectedText").GetString()!;
            string expectedHash = entry.GetProperty("sha256").GetString()!;
            test("Independent encoding fixture: " + name, () =>
            {
                string path = Path.Combine(folder, name);
                byte[] input = File.ReadAllBytes(path);
                Check(Convert.ToHexString(SHA256.HashData(input)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase), "Fixture bytes changed.");
                var requested = new TextFileFormat(encoding, bom);
                var document = TextDocument.Load(path, explicitOpen ? requested : null);
                Check(document.Text == expectedText, "Decoded text differs from the independent fixture.");
                Check(document.NewLine == "\r\n", "CRLF was not retained.");
                Check(document.FileFormat.EmitByteOrderMark == bom, "BOM state changed.");
                Check(document.FileFormat.Encoding == (encoding == TextFileEncoding.Ascii ? TextFileEncoding.Utf8 : encoding), "Wrong detected format.");
                Check(!document.IsDirty, "Opening a file made it dirty.");
                string output = Path.Combine(Path.GetTempPath(), "likeedit-encoding-sample-" + Guid.NewGuid().ToString("N") + ".txt");
                try
                {
                    document.Save(output);
                    Check(File.ReadAllBytes(output).AsSpan().SequenceEqual(input), "Unchanged Save did not preserve exact bytes.");
                    Check(!document.IsDirty, "Saved document remained dirty.");
                }
                finally { File.Delete(output); }
            });
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
