# LikeEdit C# — console editor and embeddable Windows control

Version **1.1.0-rc.1** • Release candidate • December 11, 2026

**Qualification status:** portable and terminal verification is recorded in `docs/VALIDATION.md`. Native Windows GUI and manual desktop acceptance remain required before this version can be designated production-ready. The release gate intentionally rejects missing evidence.

A Visual C# port of your LikeEdit editor. The same managed editing engine drives a real terminal application and a reusable Windows Forms control with a console-style, monospace surface. The included Windows application hosts multiple independent editors in tabs.

**Start here:** open `LikeEdit.CSharp.sln`, set `LikeEdit.Demo.WinForms` as the startup project, and build Release. The solution defaults to .NET 8 for Visual Studio 2022 compatibility. The .NET 10 production target is selected through `LikeEditTargetFramework`. .NET 8 is retained only for VS 2022 compatibility: its Microsoft support ended November 10, 2026. Use .NET 10 for deployment and production qualification. See [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).

## Projects

| Project | Purpose |
|---|---|
| `LikeEdit.Core` | Unicode document, selection, caret, command/insert modes, undo/redo, search/replace, file I/O, four-Escape sequence |
| `LikeEdit.Syntax` | Stateful lexical highlighting, extension detection, per-document syntax cache, custom-highlighter interface |
| `LikeEdit.WinForms` | `LikeEditControl`, `LikeEditTabControl`, palettes, mouse/keyboard handling, clipboard, modeless find/replace |
| `LikeEdit.Demo.WinForms` | Complete Windows GUI application with menus, tab management, save/open dialogs, unsaved-change prompts, appearance persistence and recovery drafts |
| `LikeEdit.Console` | Full-screen terminal editor with multiple buffers and the original bottom-half picker |
| `LikeEdit.Tests` | Portable regression executable; no external test framework required |
| `LikeEdit.WinForms.Tests` | Native Windows control and host regression executable |

There are **no third-party editor controls, native C libraries, or NuGet package dependencies** in the application. The .NET Windows Desktop framework is required for the GUI. Framework targeting packs may be downloaded during restore.

## Build and run

### Visual Studio

Install Visual Studio with the **.NET desktop development** workload.

- **Visual Studio 2022:** use the default .NET 8 target. Microsoft requires at least VS 17.8 to target .NET 8; use an updated VS 2022 release with its matching SDK.
- **Visual Studio 2026:** use .NET 10 by changing the default `LikeEditTargetFramework` value in `Directory.Build.props` to `net10.0`, or pass the property on the command line.
- Solution platforms use **Any CPU**. The provided Windows executable package is **x64**.
- Select `LikeEdit.Demo.WinForms` as startup for the tabbed GUI, or `LikeEdit.Console` for the terminal application. Run terminal input in a real console, not the Visual Studio Output pane.

Microsoft's target/version table: https://learn.microsoft.com/dotnet/core/install/windows

### Command line — default .NET 8

```powershell
dotnet build LikeEdit.CSharp.sln -c Release -m:1 -nr:false
dotnet run --project tests/LikeEdit.Tests -c Release --no-build
dotnet run --project src/LikeEdit.Demo.WinForms -c Release --no-build
```

### Command line — .NET 10

```powershell
dotnet build LikeEdit.CSharp.sln -c Release -p:LikeEditTargetFramework=net10.0 -m:1 -nr:false
dotnet run --project tests/LikeEdit.Tests -c Release -p:LikeEditTargetFramework=net10.0 --no-build
dotnet run --project src/LikeEdit.Demo.WinForms -c Release -p:LikeEditTargetFramework=net10.0 --no-build
```

The GUI runs on Windows. Core, syntax and terminal projects also build/run on Linux. The Windows projects set `EnableWindowsTargeting` so a non-Windows host can cross-compile them; cross-compilation does not execute the GUI.

The terminal can open several files:

```powershell
dotnet run --project src/LikeEdit.Console -- main.cs config.json notes.md
```

See `scripts/build.ps1`, `scripts/build.sh`, and `docs/CONSOLE.md` for automation and terminal behavior.

## Embed one editor

Add project references to `LikeEdit.WinForms` and its transitive Core/Syntax dependencies. Your host must be a Windows Forms application targeting the same .NET version or a compatible newer version, and its entry point must use `[STAThread]`.

```csharp
using LikeEdit.Core;
using LikeEdit.Syntax;
using LikeEdit.WinForms;

var editor = new LikeEditControl
{
    Dock = DockStyle.Fill,
    Language = SyntaxLanguage.CSharp,
    ExitFocusTarget = hostButton
};
editor.SetDocument(new TextDocument("using System;\nConsole.WriteLine(\"Hello\");\n"));
editor.Session.EnterInsertMode();
Controls.Add(editor);

editor.ExitRequested += (_, e) =>
{
    hostButton.Focus();
    e.Handled = true;
};
```

The event is optional when `ExitFocusTarget` is supplied; it shows how to override the default focus transfer. The reusable control does not close your form or discard documents. Hosts handle file dialogs and application-wide actions through `HostCommandRequested`. The complete demo implements these handlers.

## Embed a tabbed workspace

```csharp
var editors = new LikeEditTabControl
{
    Dock = DockStyle.Fill,
    ExitFocusTarget = hostButton
};
Controls.Add(editors);

var first = editors.NewDocument("class Example { }\n", "Example.cs");
first.Language = SyntaxLanguage.CSharp;
var second = editors.NewDocument("print('second editor')\n", "Example.py");
second.Language = SyntaxLanguage.Python;
```

Each control has its own document, caret, selection, scroll position, editor mode, undo/redo journal, search/yank state, syntax cache and Escape counter. Switching tabs preserves editing state and resets the in-progress Escape sequence. There are no process-wide keyboard hooks, console handles, active-document singletons, or reparented terminal windows in the Windows control.

`docs/EMBEDDING.md` explains ownership, host command routing, close cancellation, WPF hosting, theme customization, and the custom-highlighter API.

## Tiny floating toolbar

Every Windows editor has its own **36 logical pixel wide** toolbar on the right, inside the text viewport. Its small buttons open settings, toggle light/dark appearance, adjust font size and collapse the strip. Drag the grip vertically; the control clamps it inside the editor. `Alt+F10` focuses the toolbar or opens its settings if hidden, and Esc returns focus to the editor. Settings are also available from the editor context menu.

The settings menu includes Dark, Light, System and High Contrast themes; font family and size; line numbers; current-line highlighting; whitespace marks; tab size; tabs/spaces; auto-indent; read-only mode; and language selection. A hidden toolbar can be restored from the same settings menu. Toolbar geometry, settings and events belong to the individual editor, so changing one tab does not change another. In a host too small to display the strip, it is automatically compacted or hidden while keyboard/menu access remains available.

The demo remembers named-file settings in `%LOCALAPPDATA%\LikeEdit\settings.json` and provides **View > Use active appearance for new documents** to change defaults. The reusable control exposes `CapturePreferences`, `ApplyPreferences` and `AppearanceChanged`; it does not choose or write an application settings location for its host. See `docs/FloatingToolbar.md` and `docs/EMBEDDING.md`.

## Four consecutive Escape presses

The requested behavior is interpreted as **exit the editor control and return focus to the host**.

1. The first Esc cancels a prompt/selection or leaves Insert mode and enters Command mode.
2. The second and third consecutive presses advance the status counter.
3. The fourth emits `ExitRequested` once and resets the counter.
4. The control transfers focus to `ExitFocusTarget`, unless your event handler sets `Handled = true` or `ReleaseFocusOnExit = false`.

The tab, text and undo history remain available. Any intervening non-Escape key, mouse action, focus change or tab switch resets the sequence. There is no time limit. Modified Esc combinations are not counted. Windows key autorepeat is ignored using the native key message's previous-key-state bit, so holding Esc does not become four distinct presses.

A host can handle the event without closing anything, or perform its own approved close/save workflow. Do not set a global form Escape handler that bypasses the control's input processing. The terminal frontend applies its own all-buffers-saved guard before quitting; terminal input cannot reliably distinguish held-key repeats from separate physical Esc presses.

## Editing and keyboard reference

LikeEdit retains its vi-inspired command mode; this is a documented subset, not Vim compatibility. The reusable session starts in Command mode. The GUI demo opens new/example files in Insert mode for immediate typing.

| Key | Action |
|---|---|
| `i`, `a`, `I`, `A` in Command mode | Insert here, after caret, at start, at end |
| Esc | Cancel prompt/selection and return to Command mode |
| Esc four times | Return focus to host; keep tab open |
| Arrows, Home/End, Page Up/Down | Navigate |
| Ctrl+Left/Right, Ctrl+Home/End | Word/document navigation |
| Shift+navigation or mouse drag | Select text |
| `h`, `j`, `k`, `l`, `0`, `$`, `gg`, `G`, `w`, `b` | Vi-like movement; common movement counts supported |
| `x`, `dd`, `o`, `O` | Delete character/line; open line below/above |
| `yy`, `p`, `P` | Yank/paste using this editor's internal register |
| `u`, Ctrl+Z; Ctrl+Y/Ctrl+R | Undo; redo |
| Ctrl+C/X/V; Ctrl+A | Clipboard copy/cut/paste; select all in GUI |
| Ctrl+S / Ctrl+Shift+S | Save / Save As |
| Ctrl+O / Ctrl+N / Ctrl+W | Open / New / Close tab |
| Ctrl+T / Ctrl+Shift+T | Bottom-half open-file picker |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab |
| Picker Up/Down or `j`/`k`, Enter | Select a document and enter Insert mode |
| Ctrl+F / Ctrl+H; F3/Shift+F3 | Modeless find / replace; next/previous match |
| `/pattern`, Enter; `n` / `N` | Literal search; repeat forward/backward |
| Ctrl+wheel or Ctrl++/− | Font size in GUI |
| Alt+F10; Esc while toolbar focused | Focus floating toolbar/settings; return to editor |
| F1 or `:help` | Command reference |

Colon commands include `:w [path]`, `:saveas [path]`, `:q`, `:q!`, `:wq`, `:x`, `:e path`, `:new`, `:bn`, `:bp`, `:bd`, `:bd!`, `:buffers`, `:ls`, `:set number`, and `:set nonumber`. The GUI host prompts before discarding unsaved documents except for explicitly forced commands. Search is literal, case-sensitive or case-insensitive; regular-expression search is not implemented.

## Syntax highlighting

There are **20 language selections including plain text**:

C, C++, C#, Python, JavaScript, TypeScript, JSON/JSONC, shell, HTML, XML, CSS, Rust, Go, Java, SQL, Markdown, PowerShell, YAML, INI, and plain text.

Coloring includes keywords, built-in types, strings, comments, numbers, directives, operators, tags and attributes. State carries across lines for multiline comments/strings and other supported lexical constructs. Editing an opener or terminator invalidates the affected downstream syntax cache. File extensions choose the initial lexer; the GUI Language menu overrides it per tab. A custom `ISyntaxHighlighter` can be assigned to an editor.

Highlighting is **lexical**. It does not supply semantic type resolution, compiler diagnostics, IntelliSense, full embedded-language parsing or a language server. `docs/SYNTAX.md` states each grammar's scope and limits, including interpolated and embedded-language regions.

## Text, files and lifecycle

- Text is Unicode; caret movement and deletion use grapheme boundaries. Model positions use zero-based line numbers and UTF-16 columns.
- Load/save strictly validates UTF-8, preserves BOM and detected predominant newline style, and retains a final newline when present. Mixed line endings are normalized. Invalid UTF-8, NUL-containing files and files above 128 MiB are rejected.
- Saves use a temporary file in the same directory, flush it and replace the destination. A changed or externally deleted original file is detected before saving. The fingerprint is checked again immediately before replacement; this is optimistic conflict detection, not an OS-wide compare-and-swap lock. Saving through a symbolic-link path is rejected; choose the actual target explicitly.
- Undo/redo tracks edit deltas and saved/dirty state. History defaults to an estimated 64 MiB and 10,000 entries per session, configurable through `UndoMemoryLimitBytes` and `MaximumUndoEntries`. Oldest history is pruned; an oversized edit still applies and the status reports when it cannot be undone. BOM/newline changes preserve text undo history. Replacing text directly on `TextDocument` invalidates existing session undo history; use `Session.InsertText` or selection replacement for undoable user edits.
- The core and controls are intended for their owning UI thread. Marshal changes using `Control.Invoke` when an external worker produces text.
- This is a monospace console-style control with basic IME positioning. Complex-script shaping, emoji widths and assistive-technology behavior require native platform/font checks. The control supplies an accessible name/role but does not implement the full UI Automation text-provider pattern.
- No soft wrap, rectangular selection, folding, completion, regex search or Vim plugin support is claimed. The 128 MiB I/O cap is a safeguard, not a large-file performance guarantee.

## Local recovery in the demo

Dirty documents are checkpointed on a two-second UI timer under `%LOCALAPPDATA%\LikeEdit\Recovery`. Each running application has a separate journal and a held lock. Recovery scanning ignores live instances. After an interrupted run, abandoned checkpoints reopen as **unnamed, modified tabs**, even when the text is empty. A recovered tab requires Save As; the journal never overwrites its original source file automatically.

Recovery data is local JSON containing document text, not encrypted storage. A draft is limited to 16 MiB of UTF-8 text. One scan restores at most 32 drafts and 64 MiB combined text; remaining drafts and invalid checkpoints are retained. Failed/oversized writes preserve the previous checkpoint and display a status notice. Saving or explicitly discarding a tab removes its checkpoint; cancelling a close preserves it. Turning recovery off stops new checkpoints while retaining existing unfinished work until save/discard.

The recovery timer is a best-effort checkpoint: work after the most recent successful checkpoint can be lost in a crash. The reusable library does not automatically enable recovery for a host; `RecoveryJournal` is an explicit optional service. Details and limits are in `docs/PERSISTENCE.md`.

## Verification

Read `docs/VALIDATION.md` for exact completed builds, portable tests, real terminal tests, and the native Windows checks that remain outstanding. The native GUI test runner is included and cross-compiled; it must be run on a Windows desktop to validate native focus, keyboard routing, painting and clipboard/IME interaction.

The build workflow under `.github/workflows` is supplied for your repository. It has not been uploaded or run on your GitHub account.
