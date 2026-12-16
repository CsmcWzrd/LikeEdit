# Portability and implementation

## Shared code

The code remains C11. `src/editor.c` and `src/syntax.c` preserve the 1.1.0 editor model and lexer. `src/diff.c` owns line parsing, normalization, bounded Myers alignment, side-by-side rows, change-block indices, and unified output. `src/diff_dir.c` owns recursive path enumeration, entry typing, safe regular-file reads, byte-first file comparison, and directory status aggregation.

`src/diff_ui.c` provides argument handling, plain output, the directory browser, and the read-only two-pane viewer. The normal editor dispatches to this front end only when its first option is `-d` or `--diff`.

## History and GUI

`src/history.c` owns the persistent most-recently-used list. The format is little-endian `LEHIST1`, with a version/count/payload header, UTF-8 path lengths and timestamps, and a CRC32 trailer. It accepts at most 8,192 records, 32,768 bytes per path, and a 64 MiB store. It validates exact lengths, duplicates, UTF-8, and checksums before exposing entries. Paths are canonical absolute paths; Windows comparisons account for the platform's usual case behavior. POSIX locks use `flock`; Windows uses `LockFileEx`. Locks protect the complete read/modify/write sequence, including clear, so a later update starts from the current store.

`src/history_window.c` supplies a native Unicode Win32 ListView on Windows and a shell-free Python/Tk launcher on POSIX. The native GUI uses the Windows SDK libraries user32, gdi32, and comctl32; history's private Windows ACL handling uses advapi32. POSIX GUI launches pass an immutable private snapshot and accept exactly a four-byte index response. Parent-side validation checks index bounds, child status, and protocol length. The editor checks the selected path again and loads an independent new buffer; it refuses to create an empty tab when a history file disappeared.

`ui/history_window.py` is installed beside a portable executable as `likeedit_history.py`, or under `libexec/likeedit/history_window.py` for installed builds. Default lookup uses the executable's location, not an arbitrary current working directory. Tk is optional at runtime; the terminal history picker remains usable without it. The graphical window blocks the calling editor loop until selection or close. Multiple independently launched editors can still share the same persistent store.

The helper supports Python 3.4 and later. Its immutable records use named tuples;
it avoids f-strings, dataclasses and newer path protocols. Tk variable updates
use `trace_add` where available and `trace("w")` on older interpreters. The
compatibility suite runs on Python 3.4; the larger CLI and integration suites
require Python 3.8. Build-system test dispatch reports that distinction instead
of trying to parse newer test syntax on an older interpreter.

History stores file paths and times, not file contents. Clearing it does not erase or close editor buffers. Unsaved untitled tabs are not recorded until saved. Separate tabs for the same pathname maintain independent in-memory contents; the last explicit save determines that file's on-disk contents.

## Terminal backends

The default POSIX backend uses termios, a buffered ANSI output stream, select-based escape-key decoding, and SIGWINCH resize notification. It restores terminal settings and the previous screen on ordinary exit and supported termination signals. Fatal I/O causes an error exit rather than a redraw loop. The original ncurses backend is retained as an optional build.

The bundled ANSI backend enables SGR mouse input and disables it during terminal restoration. It decodes bounded coordinates and recognizes a same-cell double-click within 500 ms. The Windows backend handles native mouse and double-click events, while the optional ncurses backend uses its mouse API. The external LikeConio interface remains keyboard-only for the newly added history view and tabs.

Windows uses a separate console screen buffer, CHAR_INFO rendering, Unicode console input records, resize events, and wide path APIs. It restores the original input mode and active screen buffer. Rendering has the native console's cell-model limits: simple combining sequences are precomposed where Windows provides a composite; complex sequences preserve the base glyph and may not be visually complete. Supplementary code points occupy two cells to retain their UTF-16 surrogate pair. This does not affect diff equality or stored file bytes.

An installed LikeConio backend or LikeConio source tree may be selected explicitly.
The original library is included under `third_party/conio-ncurses`, with its
own license and file-origin manifest. It uses ncurses' scrolling output mode;
the external-Conio frontend therefore leaves the lower-right screen cell blank
to avoid scrolling the whole screen after a complete redraw. The default and
bundled ncurses backends retain their existing cell rendering. The default
backend does not require an external library.

## Filesystem and encoding

Public path strings and file text are UTF-8. Windows command-line arguments are reconstructed from the Unicode process command line and filesystem operations use W APIs or wide CRT calls. Windows path conversion normalizes forward slashes for compatibility with extended paths. `C:relative` drive-relative syntax is preserved by path joins.

Both top-level diff paths must be actual regular files or actual directories. Tree symlinks/reparse points are never intentionally traversed. POSIX links compare stored target bytes; Windows target decoding is outside this version, so paired reparse-point entries report an explicit error. A path below an unreadable subtree is unknown and cannot be opened as if its missing side were empty.

File readers reject special files before reading, and verify the opened file type. POSIX diff reads use nonblocking/no-follow flags where available. This avoids waiting on a FIFO and reduces races during ordinary comparisons. The directory scan is a filesystem snapshot, not an atomic transaction across both trees; use a stable checkout or repeat the scan when files are actively changing.

The original editor saves through a temporary file in the destination directory, flushes it, and replaces the destination. POSIX mode bits are preserved where supported. Windows uses exclusive temporary creation and a replacement move. Filesystem-specific ACL/extended metadata preservation is not a complete feature of the inherited editor. UTF-8 BOM and the editor's predominant LF/CRLF choice remain preserved. Mixed original line endings are normalized to the editor's chosen ending on save; diff mode itself never rewrites files.

## Builds

CMake, GNU Make, and GNU Autotools target POSIX platforms. CMake and the supplied Visual Studio 2022 solution target Windows. The Windows GNU Make path is intended for a MinGW/MSYS environment. Xcode project generation on macOS can be requested with `cmake -S . -B build-xcode -G Xcode`; the target remains a console executable.

CMake presets are convenience wrappers around the explicit build commands. Their schema requires CMake 3.21; the underlying project requires 3.16. The version-specific generator in the Windows preset is Visual Studio 17 2022.

The 1.4.0 binary release supplies three separate x86_64 targets. Windows uses
native Win32 console and history controls. Fedora 22 uses an explicit GLIBC 2.17
build baseline; Ubuntu 22.04 uses a GLIBC 2.35 target and imports symbols through
2.34. Both Linux executables use the dependency-free POSIX console backend and
link only to the system C library. They do not bundle or replace the system
libc. `packaging/build_binaries.py` records compiler commands, source hashes and
binary imports, while `packaging/test_distro_runtime.py` can qualify the exact
executable bytes against privately extracted distribution runtimes. See
`packaging/README.md` and `cmake/toolchains/` for reproducible target settings.

See VALIDATION.md for what was actually compiled and executed in this build environment. Native macOS/BSD/Windows results must come from those platforms; no result is inferred from source compatibility or from an unexecuted CI configuration.
