# LikeEdit Notepad

**Version 1.1.0-rc.1 — December 14, 2026**  
Tabbed Windows text editor using the **LikeEdit C# 1.3.0-rc.1** libraries.

LikeEdit Notepad provides a familiar menu, white editing area, document tabs, status bar and a tiny floating settings toolbar on the right. It opens ordinary text and source-code files, preserves their selected ASCII/Unicode encoding, and uses normal typing by default. Each tab retains its own document, undo history, selection, search state, language and appearance.

**Start:** open `LikeEdit.Notepad.sln`, select `LikeEdit.Notepad` as the startup project, and build Release. The default .NET 8 target supports Visual Studio 2022. Use the .NET 10 target for deployment; .NET 8 is retained as a compatibility build. See [Microsoft's support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) and [Windows SDK/IDE requirements](https://learn.microsoft.com/dotnet/core/install/windows).

**Release status:** the available builds and automated results are recorded in [docs/VALIDATION.md](docs/VALIDATION.md). The Windows executable is cross-compiled. Native Windows GUI, DPI, IME, clipboard and printing acceptance remain outstanding, so this is a release candidate rather than a completed production qualification.

## Application features

| Area | Implemented behavior |
|---|---|
| Documents | New, Open, multiple-file Open, Open with encoding, Save, Save As, Save All, Close, Close All |
| Tabs | Close buttons, middle-click close, next/previous navigation, bottom-half document picker, cancellable unsaved-change prompts |
| Editing | Ordinary insert typing, undo/redo, selection, clipboard, delete, literal find/replace, F3/Shift+F3, Go To Line, Time/Date |
| Files | Any text-based filename/extension; `.txt`, source files, logs and configuration files; drag-and-drop and command-line paths |
| Comparison | `-d` compares two files side by side or recursively compares two directories; Compare menu available from the normal editor |
| Encoding | Strict ASCII, UTF-8, UTF-16 LE/BE and UTF-32 LE/BE, with configurable BOM where applicable |
| Appearance | Light default, additional themes, monospaced font/size, zoom, optional line numbers, whitespace marks and per-tab settings |
| Toolbar | Small floating strip on the right; settings, theme, font size, collapse and vertical drag; keyboard access with Alt+F10 |
| Persistence | Recent files, saved per-file appearance, optional crash-recovery drafts in the application's own profile |
| History | File → History… stores up to 8,192 paths; search, double-click/Enter to open, and Clear to empty saved history |
| Printing | Page Setup, Print Preview and Print for document/selection snapshots, with pagination and error handling |
| Hosting | The Core/Syntax/WinForms projects remain reusable independently of this application |

The application's File/Compare/Edit/Format/View/Help menus use native Windows Forms controls. A new tab starts as clean UTF-8 without BOM and uses Windows CRLF output. The inherited vi-inspired command mode remains available to library/console hosts; the Notepad application disables it.

Four **distinct consecutive Esc presses** return focus to the application menu. They do not close a tab. In this application's standard editing mode, the first three presses leave ordinary insertion enabled. Other keys, mouse/focus changes and tab switches reset the sequence; Windows key autorepeat does not count as additional presses.

## Text and programming-file support

The editor accepts textual contents regardless of extension, including extensionless files. Files without a registered highlighter open as plain text. Syntax highlighting has **20 selections including plain text**: C, C++, C#, Python, JavaScript, TypeScript, JSON/JSONC, shell, HTML, XML, CSS, Rust, Go, Java, SQL, Markdown, PowerShell, YAML, INI and plain text.

Highlighting is lexical. The control does not provide a compiler, language server, IntelliSense or semantic diagnostics. [docs/SYNTAX.md](docs/SYNTAX.md) describes the implemented grammar scope and custom-highlighter interface.

| File format | Normal Open | Explicit Open with encoding | Save |
|---|---|---|---|
| 7-bit ASCII | Accepted as valid UTF-8; bytes preserved | Choose ASCII to enforce its range | Rejects non-ASCII characters when ASCII is selected |
| UTF-8, with/without BOM | Automatically recognized and strictly decoded | Supported | Preserves or explicitly changes BOM |
| UTF-16 LE/BE with BOM | Automatically recognized | Supported if selection agrees with BOM | Preserves byte order and BOM |
| UTF-16 LE/BE without BOM | No heuristic detection | Choose the known byte order | Supported with or without BOM |
| UTF-32 LE/BE with BOM | Automatically recognized | Supported if selection agrees with BOM | Preserves byte order and BOM |
| UTF-32 LE/BE without BOM | No heuristic detection | Choose the known byte order | Supported with or without BOM |

Save preserves the current format. Save As includes a separate encoding choice after the filename dialog. Invalid input and unrepresentable ASCII output produce an error rather than replacement characters. Cancellation or a failed conversion leaves the source and document identity intact. Plain ASCII is a strict 7-bit format; legacy Windows ANSI/code pages are not implemented.

LF, CRLF and CR line endings are supported. Existing mixed endings normalize to the detected predominant style; final-newline presence is preserved. Binary/NUL-containing or malformed text is rejected. File I/O has a **128 MiB encoded-byte limit**, which is a safety bound rather than a large-file performance promise. Read [docs/TEXT-ENCODINGS.md](docs/TEXT-ENCODINGS.md) and try the eleven independent files under `samples/encodings/`.

## Run the Windows package

1. Extract the Windows x64 ZIP completely.
2. Install the **.NET 10 Windows Desktop Runtime for x64** if it is not already available.
3. Run `gui/LikeEdit.Notepad.exe`.

Keep the executable and its adjacent DLL/JSON files together. The package is framework-dependent, not a self-contained installer. It does not register file associations or change the system's default editor. Windows support follows the selected .NET runtime's supported editions and versions.

Open files at startup:

```powershell
.\gui\LikeEdit.Notepad.exe "C:\Work\notes.txt" "C:\Work\Program.cs"
```

The optional `console/LikeEdit.Console.exe` remains the terminal frontend. It is a separate program with its vi-inspired key model and now supports noninteractive comparison reports.

## Compare two files or directories

Use the same `-d` option for either kind of input. Both operands must exist and must both be files or both be directories. Quote paths containing spaces.

```powershell
# Side-by-side file comparison
.\gui\LikeEdit.Notepad.exe -d "C:\Work\before\Program.cs" "C:\Work\after\Program.cs"

# Recursive directory comparison
.\gui\LikeEdit.Notepad.exe -d "C:\Work\before" "C:\Work\after"

# Text report suitable for redirection or scripting
.\console\LikeEdit.Console.exe -d "C:\Work\before" "C:\Work\after" > comparison.txt
```

From the normal editor choose **Compare → Two files…** or **Compare → Two directories…**. File comparisons show aligned line numbers, changed blocks, syntax colors, and pale red/blue change backgrounds. Previous/Next change, Refresh, Cancel, Open left/right and a small appearance toolbar are available. Directory comparisons recurse through subdirectories and list equal, different, one-sided, type-conflict, skipped and error results; paired files open in comparison tabs.

Comparison reads disk contents. Existing unsaved editor changes are not part of a comparison until saved. Comparison never merges or writes either input. Byte equality remains exact even when only BOM, encoding or line endings differ, or when a binary/large file has no text preview. Links and reparse points are skipped and make a directory result incomplete. Text previews are bounded to 16 MiB and 100,000 lines per file; difficult alignments have an explicitly labeled coarse fallback.

The **console frontend** returns `0` for identical inputs, `1` for differences, `2` for invalid/incomplete/failed comparisons, and `130` for cancellation. The GUI opens a comparison window; it does not return the console report's difference status. Use `-d -- left right` for operand names beginning with a hyphen, or `-- file...` for normal editor paths beginning with a hyphen. See [docs/COMPARISON.md](docs/COMPARISON.md) and the ten-file sample under `samples/comparison/`.

## File History

Choose **File → History…** or press **Ctrl+Shift+H**. The searchable dialog retains the newest **8,192 unique file paths** across restarts. Its File and Full path columns distinguish files with the same basename. Double-click, Enter or Open opens the selected file in a tab; an already-open file activates its existing tab and retains unsaved text and undo history.

**Clear** empties the entire saved history, including entries hidden by the current filter. It leaves open tabs and source files intact. The saved history is replaced before the visible list is cleared; a storage failure keeps the entries and displays an inline error. The Recent files submenu displays the newest 20 entries from the same history. The virtual list handles the full capacity without creating a native row object for every entry on each search.

Remembered BOMless UTF-16/32 decoding is bound to the saved file's byte fingerprint. Externally changed files use automatic detection again; when an explicit encoding is needed, use File → Open with encoding…. History storage is bounded to 16 MiB and contains paths/format metadata, not document contents. See [the user guide](docs/USER-GUIDE.md#reopen-files-from-history).

## Build from source

Install Visual Studio's **.NET desktop development** workload. For Visual Studio 2022 use the default .NET 8 target; for .NET 10 use its supported SDK/IDE. Python 3 is required by the verification scripts, not by the editor application.

```powershell
# Visual Studio 2022 compatibility build
dotnet build LikeEdit.Notepad.sln -c Release -m:1 -nr:false
dotnet run --project src/LikeEdit.Notepad -c Release --no-build

# Deployment target, using the .NET 10 SDK
.\scripts\build.ps1 -Framework net10.0 -Publish -Runtime win-x64
```

To run the application directly from a .NET 10 build:

```powershell
dotnet run --project src/LikeEdit.Notepad -c Release -p:LikeEditTargetFramework=net10.0 --no-build
```

On Linux, the solution can be cross-built and the portable/terminal suites executed:

```sh
bash scripts/build.sh --framework net10.0 --console-tests --publish
```

Native Windows tests require an actual interactive Windows desktop:

```powershell
.\scripts\build.ps1 -Framework net10.0 -RunGuiTests
```

There are no third-party editor libraries or `PackageReference` dependencies. Microsoft's framework/reference/apphost packs may be restored by the SDK. The supplied workflow has not been uploaded or executed on your GitHub account.

## Solution projects

| Project | Purpose |
|---|---|
| `LikeEdit.Notepad` | The standalone tabbed Windows application |
| `LikeEdit.Core` | Unicode document, encoding, editing, undo/redo, literal search, settings, recovery and reusable comparison services |
| `LikeEdit.Syntax` | Language detection, lexical highlighting and independent document caches |
| `LikeEdit.WinForms` | Reusable editor, tabbed workspace and floating toolbar |
| `LikeEdit.Console` | Optional terminal editor using the same core |
| `LikeEdit.Tests` | Portable regression executable |
| `LikeEdit.WinForms.Tests` | Native Windows control and application regression executable |

The application is version 1.1.0-rc.1; the extended reusable library is version 1.3.0-rc.1. The verified 1.0.0-rc.1 application baseline and earlier library evidence are identified under `docs/application-history/` and `docs/library-history/`; historical reports do not qualify this revision.

## Embed the same control

```csharp
using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

var editor = new LikeEditControl
{
    Dock = DockStyle.Fill,
    UseCommandMode = false,          // Normal Notepad-style typing
    ShowStatusBar = false,           // Let the host provide its own status bar
    Language = SyntaxLanguage.CSharp,
    ExitFocusTarget = hostButton
};
editor.SetDocument(new TextDocument("class Example { }\n"));
Controls.Add(editor);
```

For a tabbed host, use `LikeEditTabControl`, enable `ShowTabCloseButtons`, and set each added editor's `UseCommandMode = false`. The defaults remain compatible with existing vi-inspired hosts. See [docs/EMBEDDING.md](docs/EMBEDDING.md) for events, ownership, save/close handling and WPF interop.

## Local state and practical limits

The application uses `%LOCALAPPDATA%\LikeEditNotepad` for settings, history and optional recovery. Recovery is a best-effort two-second checkpoint, limited to **16 MiB UTF-8 per draft**. A recovered draft is unnamed and modified, requiring Save As; it never automatically overwrites its original file. Invalid/newer settings and recovery formats are preserved. History remembers a successful BOMless wide-encoding choice for unchanged file bytes.

Soft word wrap, rectangular selection, code folding, regex search and a full UI Automation text provider are not implemented. The editor scrolls horizontally. Unicode file round-tripping is tested independently of display; complex-script shaping, font coverage and IME behavior require native Windows acceptance. Printing is implemented but has not been executed against a Windows printer in this environment.

## Documentation

- [User guide](docs/USER-GUIDE.md)
- [File and directory comparison](docs/COMPARISON.md)
- [Encoding and file handling](docs/TEXT-ENCODINGS.md)
- [Floating toolbar](docs/FloatingToolbar.md)
- [Settings and recovery](docs/PERSISTENCE.md)
- [Build scripts and CI](docs/BUILD-SCRIPTS.md)
- [Validation results](docs/VALIDATION.md)
- [Windows qualification procedure](docs/WINDOWS_QA.md)
- [Release notes](docs/RELEASE-NOTES.md)

See `NOTICE.md` for source/dependency information. No new open-source license is chosen on the owner's behalf.
