# LikeEdit C# 1.0.0 — verification report

Validation date: **December 10, 2026**. Build/test host: Linux x64.

## Results actually completed

| Check | .NET 8 | .NET 10 |
|---|---|---|
| Complete seven-project Release solution | Passed; zero warnings/errors | Passed; zero warnings/errors |
| Portable document/session/syntax/layout regressions | **126/126 passed** | **126/126 passed** |
| Real interactive terminal scenarios through a PTY | **8/8 passed** | **8/8 passed** |
| Windows Forms library/demo/native-test compilation | Passed by cross-compilation | Passed by cross-compilation |
| Windows x64 framework-dependent publication | Not packaged | GUI, console and native-test EXEs produced |
| Published EXE headers | Not applicable | All three verified as Windows PE x64 |
| Native Windows GUI execution | **Not run** | **Not run** |

Toolchains used: SDK **8.0.408** with runtime/reference packs **8.0.15**, and SDK **10.0.405** with runtime/reference packs **10.0.16**. The .NET 10 SDK archive was checked against the SHA-512 in Microsoft's official release metadata.

## What the portable suite exercises

The 126 test cases cover document splitting/joining, selection and replacement, saved/dirty state, undo/redo and redo branching, read-only restrictions, independent editor sessions, four-Esc event counts and reset conditions, key-repeat inputs, command prompts and delegation, literal search/replace, strict UTF-8, BOM/newline/final-newline round trips, external modifications, atomic saves, file-size rejection and symbolic-link save handling.

Unicode cases include surrogate pairs, combining marks, family emoji, edit boundaries that form new graphemes, and display-cell mappings for wide characters, flags, keycaps and emoji presentation. The randomized editing test executes 400 edits and replays complete undo/redo.

Syntax cases cover each built-in language, multiline strings/comments, raw/verbatim/interpolated strings, markup/CDATA, nested comments, here documents, numeric boundaries, per-document cache invalidation, custom-token validation and 8,000 deterministic random line/state combinations.

## Terminal suite

Eight black-box scenarios launch the actual console editor with real pseudo-terminal input, observe screen output and inspect resulting files: redirected help, rejected redirected editing, insert/save/four-Esc exit and terminal restoration, dirty quit guards, multiple-buffer selection and isolation, Unicode input, safe rendering of source control characters, and failed save-and-quit recovery.

The Windows control uses native message-repeat information. The terminal input protocol cannot reliably distinguish physical repeated Esc presses from autorepeat; this difference is documented in CONSOLE.md.

## Windows checks supplied but not executed

The 13-case `LikeEdit.WinForms.Tests` program cross-compiles for both framework versions. It opens actual WinForms hosts when run on Windows and checks focus transfer, repeat handling, tab state, independent undo/caret histories, Save As dispatch, dirty-close cancellation, picker opening, Unicode text input, read-only behavior, painting, external-session ownership, retained explicit highlighters and host-owned context menus.

This environment does not provide a Windows desktop runtime, so no claim is made that those native GUI tests, clipboard behavior, IME, DPI, assistive technology or the WPF integration example were executed. See WINDOWS_QA.md for the native command and manual acceptance checks.

## Build automation

The Bash build script was executed successfully for the final .NET 8 solution and all portable tests. Bash syntax/help and the CI YAML structure were checked. The PowerShell script and supplied GitHub Actions workflow have not been executed on Windows or on your GitHub account.

## Evidence

`docs/validation/portable-net8.json`, `portable-net10.json`, `console-pty-net8.json`, `console-pty-net10.json`, and `SUMMARY.json` contain the recorded results. Windows publication logs are also included. Build paths in logs identify the temporary build host only; no build process depends on them.
