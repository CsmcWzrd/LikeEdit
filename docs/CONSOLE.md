# LikeEdit C# terminal frontend

The solution includes a real interactive terminal executable in addition to the embeddable Windows Forms control. Both use the same `EditorSession`, `TextDocument`, and syntax engine. The terminal frontend runs on .NET and uses ANSI virtual-terminal rendering. On Windows it enables virtual-terminal processing for the current console handle and restores that setting on exit.

## Run

```powershell
dotnet run --project src/LikeEdit.Console -- file1.cs file2.py
```

After building Release, run `LikeEdit.Console.exe` on Windows, or `dotnet LikeEdit.Console.dll` from the console output directory. Use `--help` for help without opening the editor. Editing requires interactive standard input and output; redirected editing exits with code 2 and an explanatory message. Comparison reports support redirection.

## Compare two files or directories

```powershell
LikeEdit.Console.exe -d "C:\Work\before\Program.cs" "C:\Work\after\Program.cs"
LikeEdit.Console.exe -d "C:\Work\before" "C:\Work\after" > comparison.txt
```

`-d` requires exactly two existing files or two existing directories. Directory comparison is recursive. The comparison reads the inputs without changing them and checks actual bytes, including equal-size binary files. Text within the preview limits is decoded as strict UTF-8, or UTF-8/16/32 when a supported BOM identifies the encoding. ASCII is valid UTF-8. Encoding, BOM and line-ending changes remain significant even when the displayed text agrees.

File reports contain `---` and `+++` path headings, unified-style `@@` change groups, removed and added lines, and a marker for a missing final newline. Binary files and unavailable previews receive an explicit explanation. Directory reports contain a status, relative path and byte sizes, separated by tabs. The output is human-readable and escapes terminal controls; it is not guaranteed to be an applicable patch, and there is no `--json` report mode.

| Exit code | Comparison result |
|---|---|
| 0 | Byte-identical files, or complete matching directory trees |
| 1 | Differences found |
| 2 | Invalid arguments, missing paths, incompatible root types, an error, or an incomplete/skipped result |
| 130 | Canceled comparison |

Quote paths containing spaces. `-d -- -left.txt -right.txt` accepts literal operand names beginning with hyphens. Normal editing accepts `--` before such filenames. Unknown command-line options are rejected with usage information.

Use Ctrl+C to cancel a running console comparison. Links and reparse points are skipped rather than followed; any skipped or failed directory entry prevents a success result. See [COMPARISON.md](COMPARISON.md) for statuses, resource limits, the library API, and reproducible sample trees.

## Keyboard and commands

The editor starts in Command mode. `i`, `a`, `I`, or `A` enter Insert mode. A single Esc returns to Command mode. Arrows, Home, End, Page Up and Page Down navigate. Command mode provides `h`, `j`, `k`, `l`, `0`, `$`, `gg`, `G`, `x`, `dd`, `o`, and `O`; refer to the main keyboard reference for the shared core's additional commands. `u` or Ctrl+Z undoes; Ctrl+Y redoes. `/pattern`, Enter searches; `n` repeats the search.

| Shortcut / command | Behavior |
|---|---|
| Ctrl+S, `:w`, `:w path` | Save; unnamed documents get an in-screen filename prompt |
| Ctrl+O, `:e path` | Open another file; an absent file starts an unsaved buffer for that path |
| Ctrl+N, `:new` | Create a new document in Insert mode |
| Ctrl+T, Ctrl+Shift+T, `:buffers`, `:ls` | Open the bottom-half file picker |
| Picker Up/Down or `j`/`k`, Enter | Select a buffer and enter Insert mode |
| Picker Esc | Dismiss the picker and enter Command mode |
| `:bn`, `:bp` | Next / previous buffer |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous buffer, if the terminal forwards these keys |
| `:bd`, `:bd!` | Close current buffer, with a dirty guard or explicit discard |
| `:set number`, `:set nonumber` | Show / hide line numbers |
| Ctrl+Q, `:q`, four consecutive Esc presses | Quit only if all buffers are saved |
| `:q!` | Explicitly discard all unsaved changes and quit |
| `:wq`, `:x` | Save the current document, then quit if all buffers are saved |

The tab row shows every buffer's name and dirty marker. Each buffer retains its document, caret, mode, undo/redo, scrolling and syntax cache. For many buffers the tab row can be clipped; the scrollable bottom-half picker remains available.

A non-Escape input resets the escape sequence. A picker or filename prompt consumes the first Escape to dismiss itself while still recording that Escape with the editor session. Terminal protocols generally do not expose physical key-up events, so the terminal frontend cannot distinguish auto-repeat from repeated physical Escape presses. The WinForms control has access to native key-repeat information and implements physical-press handling. Neither frontend closes the process or discards data merely because the reusable editor session emits its exit request.

Some terminal keyboard mappings intercept Ctrl+Shift+T or Ctrl+Tab. Ctrl+T and the colon commands provide alternatives. The terminal application does not read or write the system clipboard; use terminal selection/copy/paste facilities. Paste text while in Insert mode. IME behavior and key mappings are provided by the terminal host.

## File and display behavior

The shared core validates UTF-8, preserves UTF-8 BOM and detected newline style, guards changed files, and saves through a temporary file in the destination directory. A failed save leaves the running buffer available. `:wq` only attempts to quit after a successful save. The console catches ordinary file access, encoding, path and permission failures and shows the error in its status row.

The renderer colors tokens in visible lines and keeps a per-buffer syntax cache. It expands tabs to visual tab stops and approximates common East Asian and emoji characters as two cells. Combined emoji and unusual fonts can have terminal-specific width differences; this does not change saved text. Supplementary UTF-16 input characters are paired before they enter the document.

Source text, filenames and error messages are sanitized when drawn. Escape, C0/C1 control, format and line-separator characters cannot inject terminal control sequences through file content. Sanitization affects display only. On exit, the frontend resets colors, restores wrapping and cursor visibility, leaves the alternate screen, and restores the original console input/output encoding and Windows output mode.

## Verification

Build Release, then on Linux/macOS run:

```sh
python3 tests/console_pty_smoke.py --dotnet dotnet
```

The standard-library-only script uses a pseudo-terminal to drive real keyboard input and verifies resulting files. It covers redirected help, rejected redirected editing, insert/save/exit, rendered keyword colors, dirty quit protection, independent buffers and the picker, UTF-8 input, source escape-sequence sanitization, and failed save-and-quit handling. It is a terminal test, not a Windows Forms interaction test.

The comparison frontend has a separate black-box suite that requires no interactive terminal and can run on Windows, Linux or macOS after a build with source metadata:

```sh
python3 tests/comparison_cli_smoke.py --dotnet dotnet --framework net10.0 --report artifacts/tests/net10.0/comparison-cli.json
```

It exercises real file and directory reports, equality, binary data, Unicode, final-newline and BOM-only differences, argument errors, path quoting, terminal-control escaping, and unchanged source bytes. Its JSON evidence records the source fingerprint read from the compiled executable. Neither console suite establishes native Windows Forms execution.
