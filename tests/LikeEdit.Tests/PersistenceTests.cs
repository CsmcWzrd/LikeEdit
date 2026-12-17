using System.Text.Json;
using LikeEdit.Core;

namespace LikeEdit.Tests;

public static class PersistenceTests
{
    public static void Register(Action<string, Action> test)
    {
        test("Preferences: bounded normalization and theme names", () =>
        {
            var value = new EditorPreferences { FontSize = float.NaN, TabSize = -3, ToolbarVerticalOffset = int.MaxValue, FontFamily = "bad\nname", Theme = "highcontrast" }.Normalize();
            AssertEx.Equal(11f, value.FontSize); AssertEx.Equal(1, value.TabSize);
            AssertEx.Equal(65536, value.ToolbarVerticalOffset); AssertEx.Equal("Consolas", value.FontFamily);
            AssertEx.Equal("HighContrast", value.Theme);
        });
        test("Preferences: roundtrip defaults and per-document isolation", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "settings.json"), a = Path.Combine(root, "a.cs"), b = Path.Combine(root, "b.py");
            var original = new EditorPreferenceSet { Defaults = new() { Theme = "Light" }, Documents = new() { [a] = new() { FontSize = 18, AutoIndent = true }, [b] = new() { FontSize = 9, ShowWhitespace = true } } };
            EditorPreferencesStore.Save(path, original);
            var loaded = EditorPreferencesStore.Load(path);
            AssertEx.True(loaded.CanWrite); AssertEx.Equal<string?>(null, loaded.Warning);
            AssertEx.Equal(18f, loaded.Settings.ForDocument(a).FontSize);
            AssertEx.Equal(9f, loaded.Settings.ForDocument(b).FontSize);
            AssertEx.Equal("Light", loaded.Settings.ForDocument(null).Theme);
        }));
        test("Preferences: corrupt file preserved without enabling overwrite", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "settings.json"); File.WriteAllText(path, "{broken");
            var result = EditorPreferencesStore.Load(path);
            AssertEx.False(result.CanWrite); AssertEx.True(result.Warning is not null);
            AssertEx.Equal("{broken", File.ReadAllText(path));
        }));
        test("Preferences: newer format preserved", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "settings.json"); File.WriteAllText(path, "{\"FormatVersion\":99}");
            AssertEx.False(EditorPreferencesStore.Load(path).CanWrite);
            AssertEx.Throws<ArgumentException>(() => EditorPreferencesStore.Save(path, new() { FormatVersion = 99 }));
            AssertEx.Equal("{\"FormatVersion\":99}", File.ReadAllText(path));
        }));
        test("Preferences: oversized input rejected before deserialization", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "settings.json");
            using (var file = File.Create(path)) file.SetLength(EditorPreferencesStore.MaximumFileBytes + 1L);
            AssertEx.False(EditorPreferencesStore.Load(path).CanWrite);
        }));
        test("Preferences: document history bounded to most recent 200 entries", () =>
        {
            var original = new EditorPreferenceSet();
            for (int i = 0; i < 240; i++) original.Documents["file" + i] = new();
            var normalized = original.Normalize();
            AssertEx.Equal(200, normalized.Documents.Count);
            AssertEx.False(normalized.Documents.ContainsKey("file0"));
            AssertEx.True(normalized.Documents.ContainsKey("file239"));
        });
        test("Recovery: active session not offered as abandoned", () => WithFolder(root =>
        {
            using var journal = new RecoveryJournal(root);
            journal.Write(Guid.NewGuid(), "live", new("private draft"), new(0, 0), new());
            AssertEx.Equal(0, RecoveryJournal.ScanAbandoned(root).Entries.Count);
        }));
        test("Recovery: complete Unicode draft restores unnamed and dirty", () => WithFolder(root =>
        {
            string text = "😀e\u0301\nsecond\n";
            using (var journal = new RecoveryJournal(root))
                journal.Write(Guid.NewGuid(), "Recovered", new(text) { NewLine = "\r\n", HasUtf8Bom = true }, new(1, 3), new() { Theme = "Light", FontSize = 15 });
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(1, scan.Entries.Count); AssertEx.Equal(0, scan.Warnings.Count);
            var snapshot = scan.Entries[0].Snapshot; var document = snapshot.RestoreAsDraft();
            AssertEx.Equal(text, document.Text); AssertEx.Equal("\r\n", document.NewLine);
            AssertEx.True(document.HasUtf8Bom); AssertEx.True(document.IsDirty);
            AssertEx.Equal<string?>(null, document.FilePath); AssertEx.Equal(new TextPosition(1, 3), snapshot.Caret);
            AssertEx.Equal("Light", snapshot.Preferences.Theme);
        }));
        test("Recovery: empty draft is still unsaved", () => WithFolder(root =>
        {
            using (var journal = new RecoveryJournal(root)) journal.Write(Guid.NewGuid(), "empty", new(), new(0, 0), new());
            var restored = RecoveryJournal.ScanAbandoned(root).Entries.Single().Snapshot.RestoreAsDraft();
            AssertEx.Equal("", restored.Text); AssertEx.True(restored.IsDirty);
        }));
        test("Recovery: restoration cannot silently overwrite original file", () => WithFolder(root =>
        {
            string file = Path.Combine(root, "original.cs"); File.WriteAllText(file, "original");
            var document = TextDocument.Load(file); document.SetText("draft changes");
            using (var journal = new RecoveryJournal(root)) journal.Write(Guid.NewGuid(), "original.cs", document, new(0, 2), new());
            var snapshot = RecoveryJournal.ScanAbandoned(root).Entries.Single().Snapshot;
            AssertEx.Equal(file, snapshot.OriginalPath);
            var restored = snapshot.RestoreAsDraft();
            AssertEx.Throws<InvalidOperationException>(() => restored.Save());
            AssertEx.Equal("original", File.ReadAllText(file));
        }));
        test("Recovery: two processes' journals remain isolated", () => WithFolder(root =>
        {
            using var active = new RecoveryJournal(root);
            active.Write(Guid.NewGuid(), "active", new("active"), new(), new());
            using (var stopped = new RecoveryJournal(root)) stopped.Write(Guid.NewGuid(), "stopped", new("stopped"), new(), new());
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(1, scan.Entries.Count); AssertEx.Equal("stopped", scan.Entries[0].Snapshot.Text);
        }));
        test("Recovery: corrupt and future snapshots retained for inspection", () => WithFolder(root =>
        {
            string path;
            using (var journal = new RecoveryJournal(root))
            {
                Guid id = Guid.NewGuid(); journal.Write(id, "draft", new("safe"), new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
            }
            File.WriteAllText(path, "{broken");
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(0, scan.Entries.Count); AssertEx.Equal(1, scan.Warnings.Count);
            AssertEx.Equal("{broken", File.ReadAllText(path));
        }));
        test("Recovery: checksum corruption detected", () => WithFolder(root =>
        {
            string path;
            using (var journal = new RecoveryJournal(root))
            {
                Guid id = Guid.NewGuid(); journal.Write(id, "draft", new("safe"), new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
            }
            string json = File.ReadAllText(path).Replace("\"Text\":\"safe\"", "\"Text\":\"changed\"", StringComparison.Ordinal);
            File.WriteAllText(path, json);
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(0, scan.Entries.Count); AssertEx.Equal(1, scan.Warnings.Count); AssertEx.True(File.Exists(path));
        }));
        test("Recovery: acknowledge only after transfer and remove saved drafts", () => WithFolder(root =>
        {
            using (var journal = new RecoveryJournal(root)) journal.Write(Guid.NewGuid(), "old", new("draft"), new(), new());
            var entry = RecoveryJournal.ScanAbandoned(root).Entries.Single();
            using var current = new RecoveryJournal(root); Guid id = Guid.NewGuid();
            current.Write(id, "new", entry.Snapshot.RestoreAsDraft(), entry.Snapshot.Caret, entry.Snapshot.Preferences);
            RecoveryJournal.Acknowledge(root, entry);
            AssertEx.False(File.Exists(entry.SnapshotFile));
            current.Remove(id);
            AssertEx.False(Directory.EnumerateFiles(current.SessionDirectory, "*.json").Any());
        }));
        test("Recovery: oversized revision preserves previous checkpoint", () => WithFolder(root =>
        {
            Guid id = Guid.NewGuid(); string path;
            using (var journal = new RecoveryJournal(root))
            {
                journal.Write(id, "draft", new("previous"), new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
                string before = File.ReadAllText(path);
                AssertEx.Throws<IOException>(() => journal.Write(id, "draft", new(new string('x', RecoveryJournal.MaximumDraftTextBytes + 1)), new(), new()));
                AssertEx.Equal(before, File.ReadAllText(path));
            }
            AssertEx.Equal("previous", RecoveryJournal.ScanAbandoned(root).Entries.Single().Snapshot.Text);
        }));
        test("Recovery: scan bounds retained drafts without deleting excess", () => WithFolder(root =>
        {
            using (var journal = new RecoveryJournal(root))
                for (int i = 0; i < 3; i++) journal.Write(Guid.NewGuid(), "draft" + i, new("content"), new(), new());
            var scan = RecoveryJournal.ScanAbandoned(root, maximumDrafts: 1);
            AssertEx.Equal(1, scan.Entries.Count); AssertEx.True(scan.Warnings.Count > 0);
            AssertEx.Equal(3, Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories).Count());
            var byteLimited = RecoveryJournal.ScanAbandoned(root, maximumTotalTextBytes: 0);
            AssertEx.Equal(0, byteLimited.Entries.Count); AssertEx.True(byteLimited.Warnings.Count > 0);
        }));
        test("Syntax cache: formatting and saved state do not invalidate text tokens", () =>
        {
            var document = new TextDocument("class A {}");
            using var cache = new LikeEdit.Syntax.SyntaxCache(document, LikeEdit.Syntax.SyntaxHighlighter.Create(LikeEdit.Syntax.SyntaxLanguage.CSharp));
            var tokens = cache.GetLineTokens(0);
            document.NewLine = "\r\n"; document.HasUtf8Bom = true; document.MarkSaved();
            AssertEx.True(ReferenceEquals(tokens, cache.GetLineTokens(0)));
            document.SetText("/* changed */");
            AssertEx.False(ReferenceEquals(tokens, cache.GetLineTokens(0)));
        });
        test("Recovery: disposed journal refuses further writes", () => WithFolder(root =>
        {
            var journal = new RecoveryJournal(root); journal.Dispose();
            AssertEx.Throws<ObjectDisposedException>(() => journal.Write(Guid.NewGuid(), "x", new(), new(), new()));
        }));
    }

    private static void WithFolder(Action<string> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "LikeEdit-persistence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); }
        finally { Directory.Delete(root, true); }
    }
}
