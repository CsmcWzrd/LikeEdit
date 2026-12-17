using System.Text;
using System.Text.Json.Nodes;
using LikeEdit.Core;

namespace LikeEdit.Tests;

/// <summary>File-level encoding regressions use independent BCL codecs as byte oracles.</summary>
public static class EncodingTests
{
    public static void Register(Action<string, Action> test)
    {
        foreach (TextFileFormat format in TextFileFormat.All)
        {
            test("Encoding roundtrip: " + format.DisplayName, () => WithFolder(root =>
            {
                string original = format.Encoding == TextFileEncoding.Ascii
                    ? "ASCII source; tab\tvalue\r\nsecond line\r\n"
                    : "Café 漢字 😀e\u0301\tvalue\r\nsecond line\r\n";
                byte[] bytes = ExpectedBytes(original, format);
                string path = Path.Combine(root, "source.unusual-extension");
                File.WriteAllBytes(path, bytes);
                // BOM formats are detected automatically; unmarked wide formats require a choice.
                TextFileFormat? choice = format.EmitByteOrderMark || format.Encoding == TextFileEncoding.Utf8 ? null : format;
                var document = TextDocument.Load(path, choice);
                AssertEx.Equal(original.Replace("\r\n", "\n", StringComparison.Ordinal), document.Text);
                AssertEx.Equal(format, document.FileFormat);
                AssertEx.Equal("\r\n", document.NewLine);
                AssertEx.False(document.IsDirty);
                document.Save();
                BytesEqual(bytes, File.ReadAllBytes(path));
                string copy = Path.Combine(root, "copy.txt");
                document.Save(copy);
                BytesEqual(bytes, File.ReadAllBytes(copy));
                AssertEx.False(document.IsDirty);
            }));
        }

        test("Encoding: unmarked ASCII is safely detected as UTF-8", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "plain");
            byte[] bytes = Encoding.ASCII.GetBytes("ordinary ASCII\n");
            File.WriteAllBytes(path, bytes);
            var document = TextDocument.Load(path);
            AssertEx.Equal(TextFileFormat.Utf8, document.FileFormat);
            document.Save(); BytesEqual(bytes, File.ReadAllBytes(path));
        }));

        test("Encoding: explicit choice preserves actual BOM presence", () => WithFolder(root =>
        {
            foreach (var format in TextFileFormat.All.Where(x => x.EmitByteOrderMark))
            {
                string path = Path.Combine(root, "marked.txt");
                File.WriteAllBytes(path, ExpectedBytes("A😀", format));
                var document = TextDocument.Load(path, format with { EmitByteOrderMark = false });
                AssertEx.Equal(format, document.FileFormat);
                var unmarked = format with { EmitByteOrderMark = false };
                File.WriteAllBytes(path, ExpectedBytes("A😀", unmarked));
                document = TextDocument.Load(path, format);
                AssertEx.Equal(unmarked, document.FileFormat);
                document.Save(); BytesEqual(ExpectedBytes("A😀", unmarked), File.ReadAllBytes(path));
            }
        }));

        test("Encoding: UTF-32 LE BOM takes precedence over UTF-16 LE prefix", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "utf32.txt");
            File.WriteAllBytes(path, new byte[] { 0xff, 0xfe, 0, 0, 0x41, 0, 0, 0 });
            var document = TextDocument.Load(path);
            AssertEx.Equal("A", document.Text); AssertEx.Equal(TextFileFormat.Utf32Le, document.FileFormat);
            AssertEx.Throws<InvalidDataException>(() => TextDocument.Load(path, TextFileFormat.Utf16Le));
        }));

        test("Encoding: conflicting BOM and explicit encoding are rejected", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "unicode.txt");
            byte[] bytes = ExpectedBytes("hello", TextFileFormat.Utf16Be);
            File.WriteAllBytes(path, bytes);
            AssertEx.Throws<InvalidDataException>(() => TextDocument.Load(path, TextFileFormat.Utf8));
            AssertEx.Throws<InvalidDataException>(() => TextDocument.Load(path, TextFileFormat.Ascii));
            BytesEqual(bytes, File.ReadAllBytes(path));
        }));

        test("Encoding: no heuristic guessing of unmarked wide files", () => WithFolder(root =>
        {
            foreach (var format in TextFileFormat.All.Where(x => !x.EmitByteOrderMark && x.Encoding is not TextFileEncoding.Ascii and not TextFileEncoding.Utf8))
            {
                string path = Path.Combine(root, "unmarked.txt");
                File.WriteAllBytes(path, ExpectedBytes("ABC", format));
                AssertEx.Throws<ArgumentException>(() => TextDocument.Load(path));
                AssertEx.Equal("ABC", TextDocument.Load(path, format).Text);
            }
        }));

        foreach (var item in new[]
        {
            (Name: "UTF-8 overlong sequence", Format: TextFileFormat.Utf8Bom, Bytes: new byte[] { 0xef, 0xbb, 0xbf, 0xc0, 0xaf }),
            (Name: "UTF-16 LE lone surrogate", Format: TextFileFormat.Utf16Le, Bytes: new byte[] { 0xff, 0xfe, 0, 0xd8 }),
            (Name: "UTF-16 BE lone surrogate", Format: TextFileFormat.Utf16Be, Bytes: new byte[] { 0xfe, 0xff, 0xd8, 0 }),
            (Name: "UTF-32 LE invalid scalar", Format: TextFileFormat.Utf32Le, Bytes: new byte[] { 0xff, 0xfe, 0, 0, 0, 0, 0x11, 0 }),
            (Name: "UTF-32 BE invalid scalar", Format: TextFileFormat.Utf32Be, Bytes: new byte[] { 0, 0, 0xfe, 0xff, 0, 0x11, 0, 0 })
        })
        {
            test("Encoding rejects malformed " + item.Name, () => WithFolder(root =>
            {
                string path = Path.Combine(root, "broken.txt"); File.WriteAllBytes(path, item.Bytes);
                AssertEx.Throws<DecoderFallbackException>(() => TextDocument.Load(path));
                BytesEqual(item.Bytes, File.ReadAllBytes(path));
            }));
        }

        test("Encoding: incomplete UTF-16 and UTF-32 code units are rejected", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "truncated.txt");
            foreach (var format in new[] { TextFileFormat.Utf16LeNoBom, TextFileFormat.Utf16BeNoBom, TextFileFormat.Utf32LeNoBom, TextFileFormat.Utf32BeNoBom })
            {
                File.WriteAllBytes(path, new byte[] { 0x41 });
                AssertEx.Throws<DecoderFallbackException>(() => TextDocument.Load(path, format));
            }
        }));

        test("Encoding: decoded NUL is rejected for every supported format", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "binary.txt");
            foreach (var format in TextFileFormat.All)
            {
                File.WriteAllBytes(path, ExpectedBytes("A\0B", format));
                AssertEx.Throws<ArgumentException>(() => TextDocument.Load(path, format));
            }
        }));

        test("Encoding: high ASCII bytes and implicit legacy fallback are rejected", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "legacy.txt"); File.WriteAllBytes(path, new byte[] { 0x63, 0x61, 0x66, 0xe9 });
            AssertEx.Throws<DecoderFallbackException>(() => TextDocument.Load(path));
            AssertEx.Throws<DecoderFallbackException>(() => TextDocument.Load(path, TextFileFormat.Ascii));
        }));

        test("Encoding: ASCII conversion cannot overwrite nonrepresentable content", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "existing.txt");
            byte[] original = ExpectedBytes("previous content", TextFileFormat.Utf16Le); File.WriteAllBytes(path, original);
            var document = new TextDocument("café 😀") { FileFormat = TextFileFormat.Ascii };
            AssertEx.Throws<EncoderFallbackException>(() => document.Save(path));
            BytesEqual(original, File.ReadAllBytes(path));
            AssertEx.Equal<string?>(null, document.FilePath);
            AssertEx.True(document.IsDirty);
            AssertEx.Equal(1, Directory.GetFiles(root).Length);
            string missing = Path.Combine(root, "missing.txt");
            AssertEx.Throws<EncoderFallbackException>(() => document.Save(missing));
            AssertEx.False(File.Exists(missing));
        }));

        test("Encoding: failed conversion retains original savepoint and source bytes", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "original.txt"); byte[] bytes = ExpectedBytes("café😀", TextFileFormat.Utf16Be);
            File.WriteAllBytes(path, bytes); var document = TextDocument.Load(path);
            document.FileFormat = TextFileFormat.Ascii;
            AssertEx.Throws<EncoderFallbackException>(() => document.Save());
            AssertEx.Equal(path, document.FilePath); AssertEx.True(document.IsDirty);
            BytesEqual(bytes, File.ReadAllBytes(path));
            document.FileFormat = TextFileFormat.Utf16Be;
            AssertEx.False(document.IsDirty); document.Save(); BytesEqual(bytes, File.ReadAllBytes(path));
        }));

        test("Encoding: changing format preserves text undo and saved-state identity", () =>
        {
            var document = new TextDocument("original"); using var session = new EditorSession(document);
            long revision = document.Revision;
            document.FileFormat = TextFileFormat.Utf32Be;
            AssertEx.True(document.IsDirty); AssertEx.Equal(revision, document.Revision);
            document.FileFormat = TextFileFormat.Utf8; AssertEx.False(document.IsDirty);
            session.InsertText("new "); document.FileFormat = TextFileFormat.Utf16Le;
            AssertEx.True(session.CanUndo); session.Undo();
            AssertEx.Equal("original", document.Text); AssertEx.True(document.IsDirty);
            document.FileFormat = TextFileFormat.Utf8; AssertEx.False(document.IsDirty);
        });

        test("Encoding: real conversion preserves Unicode and CRLF line endings", () => WithFolder(root =>
        {
            const string text = "first😀\r\n第二行\r\n";
            string path = Path.Combine(root, "convert.txt"); File.WriteAllBytes(path, ExpectedBytes(text, TextFileFormat.Utf16Le));
            var document = TextDocument.Load(path); document.FileFormat = TextFileFormat.Utf32Be;
            document.Save(); BytesEqual(ExpectedBytes(text, TextFileFormat.Utf32Be), File.ReadAllBytes(path));
            AssertEx.False(document.IsDirty);
            var reopened = TextDocument.Load(path); AssertEx.Equal(document.Text, reopened.Text);
            AssertEx.Equal(TextFileFormat.Utf32Be, reopened.FileFormat);
        }));

        test("Encoding: Unicode conversion to representable ASCII stays exact", () => WithFolder(root =>
        {
            const string text = "int value = 42;\n"; string path = Path.Combine(root, "code.c");
            File.WriteAllBytes(path, ExpectedBytes(text, TextFileFormat.Utf32Le));
            var document = TextDocument.Load(path); document.FileFormat = TextFileFormat.Ascii; document.Save();
            BytesEqual(Encoding.ASCII.GetBytes(text), File.ReadAllBytes(path));
            AssertEx.False(document.IsDirty);
        }));

        test("Encoding: empty files and BOM-only files preserve their byte format", () => WithFolder(root =>
        {
            foreach (var format in TextFileFormat.All)
            {
                string path = Path.Combine(root, "empty.txt");
                var document = new TextDocument() { FileFormat = format }; document.Save(path);
                byte[] bytes = ExpectedBytes("", format); BytesEqual(bytes, File.ReadAllBytes(path));
                var reopened = TextDocument.Load(path, format); AssertEx.Equal("", reopened.Text);
                AssertEx.Equal(format, reopened.FileFormat); AssertEx.False(reopened.IsDirty);
            }
        }));

        test("Encoding: one leading BOM is consumed and an interior BOM stays text", () => WithFolder(root =>
        {
            foreach (var format in TextFileFormat.All.Where(x => x.EmitByteOrderMark))
            {
                const string text = "\ufeffinside\ufeffcontent";
                string path = Path.Combine(root, "bom.txt"); byte[] bytes = ExpectedBytes(text, format); File.WriteAllBytes(path, bytes);
                var document = TextDocument.Load(path); AssertEx.Equal(text, document.Text);
                document.Save(); BytesEqual(bytes, File.ReadAllBytes(path));
            }
        }));

        test("Encoding: no final newline is invented during wide-encoding save", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "one-line.txt"); byte[] bytes = ExpectedBytes("last😀", TextFileFormat.Utf16Be);
            File.WriteAllBytes(path, bytes); var document = TextDocument.Load(path); document.Save();
            BytesEqual(bytes, File.ReadAllBytes(path)); AssertEx.Equal(1, document.LineCount);
        }));

        test("Encoding: external changes and deletion still protect wide-encoded files", () => WithFolder(root =>
        {
            foreach (var format in new[] { TextFileFormat.Utf16Le, TextFileFormat.Utf32Be })
            {
                string path = Path.Combine(root, "changed.txt"); File.WriteAllBytes(path, ExpectedBytes("original", format));
                var document = TextDocument.Load(path); document.SetText("editor revision");
                byte[] external = ExpectedBytes("external revision", format); File.WriteAllBytes(path, external);
                AssertEx.Throws<IOException>(() => document.Save()); BytesEqual(external, File.ReadAllBytes(path));
                document = TextDocument.Load(path); File.Delete(path);
                AssertEx.Throws<IOException>(() => document.Save()); AssertEx.False(File.Exists(path));
            }
        }));

        test("Encoding: file-size cap uses encoded bytes including BOM", () => WithFolder(root =>
        {
            string path = Path.Combine(root, "too-large.txt");
            var document = new TextDocument(new string('A', (int)(TextDocument.MaximumFileBytes / 4))) { FileFormat = TextFileFormat.Utf32Le };
            AssertEx.Throws<IOException>(() => document.Save(path));
            AssertEx.False(File.Exists(path)); AssertEx.Equal(0, Directory.GetFiles(root).Length);
        }));

        test("Encoding: invalid format metadata cannot change a document", () =>
        {
            var document = new TextDocument("safe");
            AssertEx.Throws<ArgumentException>(() => document.FileFormat = new(TextFileEncoding.Ascii, true));
            AssertEx.Throws<ArgumentOutOfRangeException>(() => document.FileFormat = new((TextFileEncoding)99));
            AssertEx.Throws<ArgumentNullException>(() => document.FileFormat = null!);
            AssertEx.Equal(TextFileFormat.Utf8, document.FileFormat); AssertEx.False(document.IsDirty);
        });

        test("Encoding: legacy UTF-8 BOM shorthand leaves other formats intact when false", () =>
        {
            var document = new TextDocument { FileFormat = TextFileFormat.Utf16Le };
            AssertEx.False(document.HasUtf8Bom); document.HasUtf8Bom = false;
            AssertEx.Equal(TextFileFormat.Utf16Le, document.FileFormat);
            document.HasUtf8Bom = true; AssertEx.Equal(TextFileFormat.Utf8Bom, document.FileFormat);
            document.HasUtf8Bom = false; AssertEx.Equal(TextFileFormat.Utf8, document.FileFormat);
        });

        test("Encoding recovery: every selected format survives a draft checkpoint", () => WithFolder(root =>
        {
            using (var journal = new RecoveryJournal(root))
                foreach (var format in TextFileFormat.All)
                    journal.Write(Guid.NewGuid(), format.DisplayName, new TextDocument("café😀\n") { FileFormat = format, NewLine = "\r\n" }, new(0, 2), new());
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(TextFileFormat.All.Count, scan.Entries.Count); AssertEx.Equal(0, scan.Warnings.Count);
            foreach (var entry in scan.Entries)
            {
                AssertEx.Equal(2, entry.Snapshot.FormatVersion);
                var expected = TextFileFormat.All.Single(x => x.DisplayName == entry.Snapshot.Title);
                var restored = entry.Snapshot.RestoreAsDraft(); AssertEx.Equal(expected, restored.FileFormat);
                AssertEx.Equal("café😀\n", restored.Text); AssertEx.Equal("\r\n", restored.NewLine);
                AssertEx.True(restored.IsDirty); AssertEx.Equal<string?>(null, restored.FilePath);
            }
        }));

        test("Encoding recovery: old UTF-8 snapshots remain readable without format metadata", () => WithFolder(root =>
        {
            string path;
            using (var journal = new RecoveryJournal(root))
            {
                Guid id = Guid.NewGuid(); journal.Write(id, "old", new("old content") { HasUtf8Bom = true }, new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
            }
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            json.Remove("FileFormat"); json["FormatVersion"] = 1; File.WriteAllText(path, json.ToJsonString());
            var snapshot = RecoveryJournal.ScanAbandoned(root).Entries.Single().Snapshot;
            AssertEx.Equal(TextFileFormat.Utf8Bom, snapshot.RestoreAsDraft().FileFormat);
        }));

        test("Encoding recovery: newer snapshots cannot omit their format metadata", () => WithFolder(root =>
        {
            string path;
            using (var journal = new RecoveryJournal(root))
            {
                Guid id = Guid.NewGuid(); journal.Write(id, "wide", new("safe") { FileFormat = TextFileFormat.Utf32Be }, new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
            }
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject(); json.Remove("FileFormat");
            string changed = json.ToJsonString(); File.WriteAllText(path, changed);
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(0, scan.Entries.Count); AssertEx.Equal(1, scan.Warnings.Count);
            AssertEx.Equal(changed, File.ReadAllText(path));
            AssertEx.Throws<InvalidDataException>(() => new RecoverySnapshot { FormatVersion = 2 }.RestoreAsDraft());
        }));

        test("Encoding recovery: unsupported encoding metadata is preserved as unreadable", () => WithFolder(root =>
        {
            string path;
            using (var journal = new RecoveryJournal(root))
            {
                Guid id = Guid.NewGuid(); journal.Write(id, "bad format", new("safe"), new(), new());
                path = Path.Combine(journal.SessionDirectory, id.ToString("N") + ".json");
            }
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject(); json["FileFormat"]!["Encoding"] = 999;
            string changed = json.ToJsonString(); File.WriteAllText(path, changed);
            var scan = RecoveryJournal.ScanAbandoned(root);
            AssertEx.Equal(0, scan.Entries.Count); AssertEx.Equal(1, scan.Warnings.Count);
            AssertEx.Equal(changed, File.ReadAllText(path));
        }));
    }

    private static byte[] ExpectedBytes(string text, TextFileFormat format)
    {
        Encoding codec = format.Encoding switch
        {
            TextFileEncoding.Ascii => Encoding.GetEncoding(20127, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
            TextFileEncoding.Utf8 => new UTF8Encoding(format.EmitByteOrderMark, true),
            TextFileEncoding.Utf16LittleEndian => new UnicodeEncoding(false, format.EmitByteOrderMark, true),
            TextFileEncoding.Utf16BigEndian => new UnicodeEncoding(true, format.EmitByteOrderMark, true),
            TextFileEncoding.Utf32LittleEndian => new UTF32Encoding(false, format.EmitByteOrderMark, true),
            TextFileEncoding.Utf32BigEndian => new UTF32Encoding(true, format.EmitByteOrderMark, true),
            _ => throw new InvalidOperationException("Test oracle has no encoding.")
        };
        return codec.GetPreamble().Concat(codec.GetBytes(text)).ToArray();
    }

    private static void BytesEqual(byte[] expected, byte[] actual) =>
        AssertEx.True(expected.AsSpan().SequenceEqual(actual), "File bytes differ from the independently encoded expected bytes.");

    private static void WithFolder(Action<string> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "LikeEdit-encoding-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); }
        finally { Directory.Delete(root, true); }
    }
}
