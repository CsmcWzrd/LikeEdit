using System.Security.Cryptography;
using System.Text;
using LikeEdit.Core;

namespace LikeEdit.Tests;

public static class DocumentFingerprintTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Document fingerprint: identity includes original BOM and mixed line endings", () => Folder(root =>
        {
            string markedPath = Path.Combine(root, "marked.txt"), plainPath = Path.Combine(root, "plain.txt");
            byte[] marked = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("alpha\r\nbeta\n")).ToArray();
            byte[] plain = Encoding.UTF8.GetBytes("alpha\nbeta\n");
            File.WriteAllBytes(markedPath, marked); File.WriteAllBytes(plainPath, plain);
            var first = TextDocument.Load(markedPath); var second = TextDocument.Load(plainPath);
            AssertEx.Equal(first.Text, second.Text);
            AssertEx.Equal(Convert.ToHexString(SHA256.HashData(marked)), first.SavedFileFingerprint);
            AssertEx.Equal(Convert.ToHexString(SHA256.HashData(plain)), second.SavedFileFingerprint);
            AssertEx.False(first.SavedFileFingerprint == second.SavedFileFingerprint);
        }));
        test("Document fingerprint: edits retain disk identity and successful save replaces it", () => Folder(root =>
        {
            var fresh = new TextDocument("draft"); fresh.MarkSaved();
            AssertEx.Equal<string?>(null, fresh.SavedFileFingerprint);
            string path = Path.Combine(root, "document.txt");
            File.WriteAllText(path, "original\n", new UTF8Encoding(false));
            var document = TextDocument.Load(path);
            string? original = document.SavedFileFingerprint;
            document.SetText("edited\n"); document.NewLine = "\r\n"; document.FileFormat = TextFileFormat.Utf16Be;
            document.MarkSaved();
            AssertEx.Equal(original, document.SavedFileFingerprint, "A logical save point must not invent a disk identity");
            document.Save();
            AssertEx.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), document.SavedFileFingerprint);
            AssertEx.False(original == document.SavedFileFingerprint);
            string? saved = document.SavedFileFingerprint;
            File.Delete(path);
            AssertEx.Equal(saved, document.SavedFileFingerprint, "Reading the identity must not access the filesystem");
        }));
        test("Document fingerprint: failed saves preserve the previously associated disk version", () => Folder(root =>
        {
            string path = Path.Combine(root, "document.txt"), rejected = Path.Combine(root, "ascii.txt");
            File.WriteAllText(path, "original\n", new UTF8Encoding(false));
            var document = TextDocument.Load(path);
            string? original = document.SavedFileFingerprint;
            document.SetText("changed 😀\n");
            File.WriteAllText(path, "external change\n", new UTF8Encoding(false));
            AssertEx.Throws<IOException>(() => document.Save());
            AssertEx.Equal(original, document.SavedFileFingerprint);
            AssertEx.Equal("external change\n", File.ReadAllText(path));
            document.FileFormat = TextFileFormat.Ascii;
            AssertEx.Throws<EncoderFallbackException>(() => document.Save(rejected));
            AssertEx.Equal(original, document.SavedFileFingerprint);
            AssertEx.Equal(path, document.FilePath);
            AssertEx.False(File.Exists(rejected));
        }));
    }

    private static void Folder(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "likeedit-fingerprint-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { body(root); }
        finally { Directory.Delete(root, true); }
    }
}
