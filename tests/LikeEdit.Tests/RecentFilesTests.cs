using System.Text.Json;
using LikeEdit.Notepad;

namespace LikeEdit.Tests;

public static class RecentFilesTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Notepad recent files: absent history is empty without creating a file", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json");
            AssertEx.Equal(0, RecentFilesStore.Load(path).Count);
            AssertEx.False(File.Exists(path));
        }));
        test("Notepad recent files: atomic Unicode roundtrip preserves order and twenty-entry limit", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json");
            string[] original = Enumerable.Range(0, 25).Select(i => Path.Combine(root, $"café-資料-{i}.cs")).ToArray();
            RecentFilesStore.Save(path, original);
            AssertEx.True(RecentFilesStore.Load(path).SequenceEqual(original.Take(20)), "History order/limit/Unicode did not roundtrip");
            RecentFilesStore.Save(path, original.Skip(22));
            AssertEx.True(RecentFilesStore.Load(path).SequenceEqual(original.Skip(22)), "Atomic replacement retained stale entries");
            AssertEx.Equal(0, Directory.GetFiles(root, ".recent-*.tmp").Length);
        }));
        test("Notepad recent files: loader normalizes and deduplicates paths", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json");
            string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.py");
            File.WriteAllText(path, JsonSerializer.Serialize(new { Version = 1, Files = new[] { a, Path.Combine(root, ".", "a.txt"), "", "bad\nname", b } }));
            AssertEx.True(RecentFilesStore.Load(path).SequenceEqual(new[] { a, b }), "Duplicate/invalid path entries leaked through");
        }));
        test("Notepad recent files: corrupt JSON is preserved", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json"); File.WriteAllText(path, "{broken");
            AssertEx.Throws<JsonException>(() => RecentFilesStore.Load(path));
            AssertEx.Equal("{broken", File.ReadAllText(path));
        }));
        test("Notepad recent files: unsupported format is preserved", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json"), content = "{\"Version\":99,\"Files\":[]}";
            File.WriteAllText(path, content);
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.Load(path));
            AssertEx.Equal(content, File.ReadAllText(path));
        }));
        test("Notepad recent files: oversized history is rejected before parsing", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json");
            using (var stream = File.Create(path)) stream.SetLength(1024 * 1024 + 1L);
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.Load(path));
            AssertEx.Equal(1024 * 1024 + 1L, new FileInfo(path).Length);
        }));
        test("Notepad recent files: oversized replacement preserves the previous valid history", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json");
            RecentFilesStore.Save(path, [Path.Combine(root, "keep.txt")]);
            byte[] before = File.ReadAllBytes(path);
            AssertEx.Throws<IOException>(() => RecentFilesStore.Save(path, Enumerable.Repeat(new string('a', 60000), 20)));
            AssertEx.True(File.ReadAllBytes(path).SequenceEqual(before), "Rejected replacement damaged the existing history");
            AssertEx.Equal(0, Directory.GetFiles(root, ".recent-*.tmp").Length);
        }));
        test("Notepad recent files: commit failure preserves destination directory and removes temporary file", () => WithDirectory(root =>
        {
            string destination = Path.Combine(root, "blocked.json"); Directory.CreateDirectory(destination);
            string marker = Path.Combine(destination, "keep.txt"); File.WriteAllText(marker, "untouched");
            bool rejected = false;
            try { RecentFilesStore.Save(destination, [Path.Combine(root, "file.txt")]); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rejected = true; }
            AssertEx.True(rejected, "A directory destination was accepted");
            AssertEx.Equal("untouched", File.ReadAllText(marker));
            AssertEx.Equal(0, Directory.GetFiles(root, ".recent-*.tmp").Length);
        }));
        test("Notepad recent files: missing file array is rejected without rewriting", () => WithDirectory(root =>
        {
            string path = Path.Combine(root, "recent.json"), content = "{\"Version\":1,\"Files\":null}";
            File.WriteAllText(path, content);
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.Load(path));
            AssertEx.Equal(content, File.ReadAllText(path));
        }));
    }

    private static void WithDirectory(Action<string> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "LikeEdit-recent-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); }
        finally { Directory.Delete(root, true); }
    }
}
