# Porting LikeEdit to C#

The original managed library was built after extracting and inspecting the supplied LikeEdit Windows 1.0.0 and Unix 1.1.0 source archives. `SOURCE-PROVENANCE.json` records their exact SHA-256 values. The Windows behavior is the primary reference; the Unix port was used to cross-check the shared interaction and file semantics.

## Mapping

| Original C area | C# replacement |
|---|---|
| `EdBuffer` / document functions | `TextDocument`, UTF-16 strings, strict ASCII and UTF-8/16/32 file service |
| Per-buffer row/column/mode/scroll state | `EditorSession` and each frontend's viewport |
| `EdWorkspace` and active buffer | `LikeEditTabControl` in GUI; buffer collection in Console |
| `ed_syntax_line` and block-comment flag | `ISyntaxHighlighter`, immutable `LexicalState`, `SyntaxCache` |
| `ReadConsoleInputW` / conio screen rendering | Windows control input + owner drawing; ANSI terminal frontend |
| Command/edit modes and Ex commands | Shared `EditorSession` with delegated host commands |
| Bottom-half open-file selector | GUI bottom panel and terminal picker |

The C# Windows control is an ordinary managed child control. It does not create, attach or reparent a process-wide console window. That lets several editors coexist safely within one GUI application. An external host may use `LikeEditControl` directly or the packaged tabbed workspace.

## Preserved behavior

Command/insert modes, core vi-like movement/editing, multi-file state, original picker shortcuts, Enter-to-select-and-edit, the documented colon command family, lexical language colors, UTF-8 validation, newline/BOM handling, and dirty-buffer checks are retained. The new control exit gesture consists of four consecutive Esc presses.

## Added behavior

Undo/redo and savepoints, mouse/keyboard selection, GUI clipboard commands, literal search/replace, customizable palettes, multiline lexical-state caching, custom highlighters, modern .NET build targets, atomic save replacement, external-file-change checks and Unicode grapheme operations are supplied in managed code.

## Deliberate limits

This is a source port of LikeEdit's interaction model, not a byte-for-byte translation of native C or Vim. Runtime graphical validation on Windows, full UI Automation text-provider support, semantic compiler services, soft wrapping, regex search, very-large-file optimization and unusual terminal/font/IME combinations remain outside the completed validation. The documented 128 MiB file cap is not a throughput or latency promise.

The LikeEdit Notepad application is a later host built from the verified managed baseline. Its new application and encoding changes are described in RELEASE-NOTES.md; the C mapping above is historical background.
