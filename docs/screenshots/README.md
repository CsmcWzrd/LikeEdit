# LikeEdit 1.4.0 application captures

These four pictures show output from the built LikeEdit 1.4.0 application running
in real Linux pseudo-terminals. They are faithful rendered terminal captures,
not desktop screenshots or UI mockups. All displayed text, tabs, panes, colors,
selection states, and help text come from the application. Terminal font choice
and ANSI palette are properties of the capture renderer.

| Picture | Actual application state |
| --- | --- |
| `LikeEdit-1.4.0-Editor.png` | Four tabs, C syntax highlighting, line numbers, unsaved edit, edit mode |
| `LikeEdit-1.4.0-File-Diff.png` | Aligned read-only file comparison with three change blocks and missing-line padding |
| `LikeEdit-1.4.0-Directory-Diff.png` | Recursive comparison: 26 entries, eight differences, binary difference, left/right-only entries, and a type mismatch |
| `LikeEdit-1.4.0-File-History.png` | Actual terminal File History window with 16 remembered paths, newest first, and a selected entry |

Each PNG is 1560 by 832 pixels, representing a 130-column by 32-row terminal.
Each picture is accompanied by the raw captured `.ansi` stream and a `.txt` file
with the exact final character cells. `capture-report.json` records the binary
SHA-256, version, commands, sent keystrokes, capture hashes, and process cleanup.
Every captured application session exited successfully and restored its terminal
settings. The sample projects and history records are isolated from user files.

The File History picture uses `:history text`. A native graphical history
screenshot could not be captured in this executor because Xorg was not permitted
to create display sockets. No graphical window was simulated.

## Reproduce

Run on Linux with Python 3.8 or later, Pillow, the DejaVu Sans Mono regular and
bold fonts, and the built LikeEdit 1.4.0 executable:

```sh
python3 capture_likeedit.py /absolute/path/to/likeedit --output ./captures
```

The script creates its own small `before`/`after` example projects, an isolated
history store, four live PTY sessions, and the PNG/ANSI/text/report outputs. It
checks the executable's version and expected frame contents and fails on unknown
ANSI controls. The renderer implements the subset emitted by LikeEdit's POSIX
backend; it is not a general-purpose terminal emulator. Edit `FONT_PATH` in the
script if the system installs DejaVu Sans Mono at a different path.

These Linux captures illustrate the shared application interface. They do not
constitute screenshots or runtime validation on Windows, Fedora 22, Ubuntu 22.04,
or macOS. Native runtime validation is documented separately with the release.
