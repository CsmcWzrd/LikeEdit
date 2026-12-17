# File and directory comparison samples

These small, deterministic inputs demonstrate the `-d` option. The application must not modify either side while comparing.

From the source solution directory, after building the application:

```powershell
dotnet src/LikeEdit.Notepad/bin/Release/net10.0-windows/LikeEdit.Notepad.dll -d samples/comparison/before/Program.cs samples/comparison/after/Program.cs
dotnet src/LikeEdit.Notepad/bin/Release/net10.0-windows/LikeEdit.Notepad.dll -d samples/comparison/before samples/comparison/after
```

For the published application, substitute the path to `gui/LikeEdit.Notepad.exe` for the `dotnet ...dll` prefix. Both operands must be files or both must be directories.

## Expected results

| Relative path | Result |
|---|---|
| `Program.cs` | Different: retry count and message changed; summary code added |
| `config.json` | Different: font size and timeout changed |
| `data/values.csv` | Different: one value changed and one row added |
| `docs/README.md` | Different: comparison command documented |
| `assets/palette.bin` | Different binary bytes; no text-diff preview |
| `README.md` | Equal |
| `docs/reference.txt` | Equal |
| `notes.txt` | Equal, including Unicode text |
| `legacy.txt` | Left only |
| `release-notes.md` | Right only |

There are ten leaf-file entries: five different, three equal, one left only and one right only. A directory view may additionally show directory rows. `expected-outcomes.json` records exact sizes and SHA-256 values for both sides so a test can verify that comparison leaves the inputs unchanged.

Every textual file is UTF-8 without BOM, with LF line endings. `assets/palette.bin` intentionally contains NUL and nontext bytes. Its before and after variants have the same size but different content, demonstrating why size alone is not an equality test.

The screenshots or generated showcase pictures associated with these samples do not establish native Windows execution. See the package's current validation report for executed checks.
