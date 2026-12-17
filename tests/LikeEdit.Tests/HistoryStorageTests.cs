using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using LikeEdit.Core;
using LikeEdit.Notepad;

namespace LikeEdit.Tests;

public static class HistoryStorageTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Notepad history: legacy version-one paths load without encoding metadata", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json");
            string[] files = Enumerable.Range(0, 30).Select(i => Path.Combine(root, $"file-{i}.txt")).ToArray();
            File.WriteAllText(path, JsonSerializer.Serialize(new { Version = 1, Files = files }));
            var entries = RecentFilesStore.LoadEntries(path);
            AssertEx.True(entries.Select(e => e.Path).SequenceEqual(files));
            AssertEx.True(entries.All(e => e.ReopenFormat is null));
            AssertEx.True(RecentFilesStore.Load(path).SequenceEqual(files.Take(20)));
        }));
        test("Notepad history: 8192-entry boundary retains long Unicode paths and encoding metadata", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json");
            string[] files = Enumerable.Range(0, 8193).Select(i => Path.Combine(root, new string('x', 100), $"café-資料-{i}.txt")).ToArray();
            var entries = files.Select(file => new RecentFilesStore.Entry(file, TextFileFormat.Utf16LeNoBom, Hash(file))).ToArray();
            RecentFilesStore.SaveEntries(path, entries);
            AssertEx.True(RecentFilesStore.LoadEntries(path).SequenceEqual(entries.Take(8192)));
            AssertEx.True(new FileInfo(path).Length > 1024 * 1024, "Boundary fixture did not exercise the larger history store");
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.Load(path));
            AssertEx.Equal(0, Directory.GetFiles(root, ".recent-*.tmp").Length);
        }));
        test("Notepad history: all four BOMless wide formats survive metadata roundtrip", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json");
            TextFileFormat[] formats = [TextFileFormat.Utf16LeNoBom, TextFileFormat.Utf16BeNoBom, TextFileFormat.Utf32LeNoBom, TextFileFormat.Utf32BeNoBom];
            var entries = formats.Select((format, i) => new RecentFilesStore.Entry(Path.Combine(root, $"unicode-{i}.txt"), format, Hash(i.ToString()))).ToArray();
            RecentFilesStore.SaveEntries(path, entries);
            var loaded = RecentFilesStore.LoadEntries(path);
            AssertEx.True(loaded.SequenceEqual(entries));
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            AssertEx.Equal(1, document.RootElement.GetProperty("Version").GetInt32());
            AssertEx.Equal(4, document.RootElement.GetProperty("Files").GetArrayLength());
            AssertEx.True(RecentFilesStore.Load(path).SequenceEqual(entries.Select(e => e.Path)));
        }));
        test("Notepad history: an updated automatic format clears obsolete metadata", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "file.txt");
            RecentFilesStore.SaveEntries(path, [new(file, TextFileFormat.Utf16LeNoBom, Hash(file))]);
            RecentFilesStore.SaveEntries(path, [new(file)]);
            AssertEx.Equal<TextFileFormat?>(null, RecentFilesStore.LoadEntries(path).Single().ReopenFormat);
        }));
        test("Notepad history: invalid stored encoding metadata is rejected and preserved", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "file.txt");
            string content = JsonSerializer.Serialize(new
            {
                Version = 1, Files = new[] { file },
                Formats = new Dictionary<string, object?> { [file] = new { Encoding = 999, EmitByteOrderMark = false } }
            });
            File.WriteAllText(path, content);
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.LoadEntries(path));
            AssertEx.Equal(content, File.ReadAllText(path));
            File.WriteAllText(path, JsonSerializer.Serialize(new { Version = 1, Files = new[] { file }, Formats = new Dictionary<string, object?> { [file] = null } }));
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.LoadEntries(path));
        }));
        test("Notepad history: invalid replacement metadata leaves the previous file intact", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "keep.txt");
            RecentFilesStore.SaveEntries(path, [new(file)]);
            byte[] before = File.ReadAllBytes(path);
            AssertEx.Throws<ArgumentException>(() => RecentFilesStore.SaveEntries(path, [new(file, new TextFileFormat(TextFileEncoding.Ascii, true))]));
            AssertEx.True(before.SequenceEqual(File.ReadAllBytes(path)));
            AssertEx.Equal(0, Directory.GetFiles(root, ".recent-*.tmp").Length);
        }));
        test("Notepad history: requested limits cannot exceed the bounded history size", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json");
            foreach (int limit in new[] { 0, -1, 8193 })
            {
                AssertEx.Throws<ArgumentOutOfRangeException>(() => RecentFilesStore.Load(path, limit));
                AssertEx.Throws<ArgumentOutOfRangeException>(() => RecentFilesStore.Save(path, [], limit));
            }
            AssertEx.False(File.Exists(path));
        }));
        test("Notepad history: persisted Clear removes paths and metadata on the next load", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "source.txt");
            File.WriteAllText(file, "untouched"); byte[] before = File.ReadAllBytes(file);
            RecentFilesStore.SaveEntries(path, [new(file, TextFileFormat.Utf16LeNoBom, Hash(file))]);
            RecentFilesStore.SaveEntries(path, []);
            AssertEx.Equal(0, RecentFilesStore.LoadEntries(path).Count);
            AssertEx.Equal(0, RecentFilesStore.Load(path).Count);
            AssertEx.True(before.SequenceEqual(File.ReadAllBytes(file)));
        }));
        test("Notepad history: extended store retains a sixteen-MiB input bound", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json");
            using (var stream = File.Create(path)) stream.SetLength(16L * 1024 * 1024 + 1);
            AssertEx.Throws<InvalidDataException>(() => RecentFilesStore.LoadEntries(path));
            AssertEx.Equal(16L * 1024 * 1024 + 1, new FileInfo(path).Length);
        }));
        test("Notepad history: unbound older encoding metadata cannot force a stale decoder", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "file.txt");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                Version = 1, Files = new[] { file },
                Formats = new Dictionary<string, object> { [file] = new { Encoding = TextFileEncoding.Utf16LittleEndian, EmitByteOrderMark = false } }
            }));
            var entry = RecentFilesStore.LoadEntries(path).Single();
            AssertEx.Equal(file, entry.Path); AssertEx.Equal<TextFileFormat?>(null, entry.ReopenFormat);
        }));
        test("Notepad history: content fingerprints are strict and case-normalized", () => Folder(root =>
        {
            string path = Path.Combine(root, "recent-files.json"), file = Path.Combine(root, "file.txt");
            string hash = Hash("original");
            RecentFilesStore.SaveEntries(path, [new(file, TextFileFormat.Utf32BeNoBom, hash.ToLowerInvariant())]);
            AssertEx.Equal(hash, RecentFilesStore.LoadEntries(path).Single().ContentHash);
            byte[] before = File.ReadAllBytes(path);
            AssertEx.Throws<ArgumentException>(() => RecentFilesStore.SaveEntries(path, [new(file, TextFileFormat.Utf32BeNoBom, "not-a-hash")]));
            AssertEx.True(before.SequenceEqual(File.ReadAllBytes(path)));
        }));
    }

    private static void Folder(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "LikeEdit-history-storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { body(root); } finally { Directory.Delete(root, true); }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
