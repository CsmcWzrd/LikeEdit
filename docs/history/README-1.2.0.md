# LikeEdit Diff 1.2.0

A cross-platform C11 console editor with an interactive, read-only comparison mode:

```sh
likeedit -d old.c new.c
likeedit -d old-project/ new-project/
```

This package extends the actual **LikeEdit Unix 1.1.0 archive** from the “Port LikeEdit To Unix” project. Ordinary `likeedit file.c other.py` retains the existing vi-inspired multi-file editor. The executable is named **`likeedit`** (`likeedit.exe` on Windows).

## What the diff mode does

- Displays two text files in aligned panes with separate line numbers, synchronized vertical scrolling, independently scrollable horizontal positions, and red/blue changed rows.
- Navigates contiguous change blocks with `n` / `p` or `]c` / `[c`.
- Recursively compares two directories and opens a selected file pair with Enter. One-sided text files can be viewed against an empty side.
- Lists identical, changed, left-only, right-only, type-mismatch, binary-different, symlink-different, and error entries, including hidden entries and empty directories.
- Preserves distinctions between UTF-8 BOMs, LF/CRLF line endings, and missing final newlines. Optional rules ignore LF/CRLF, ASCII spaces/tabs, or ASCII case.
- Produces unified output automatically when input or output is redirected; `--unified` forces it on a terminal.
- Returns `0` for equal inputs, `1` for differences, and `2` for an error. Exit code 1 is a successful comparison that found changes.

Diff mode is read-only. To edit a file, start the ordinary editor without `-d`. Normal editing still provides its original syntax coloring and multiple-buffer picker.

## Quick start

### Linux, Unix, and macOS: GNU Make

A C11 compiler and GNU Make are sufficient for the default terminal backend. Python 3 is used for integration tests. Use `gmake` on systems where the default `make` is not GNU Make.

```sh
make -j2
make check
./likeedit -d examples/before/sample.c examples/after/sample.c
./likeedit -d examples/before examples/after
make install PREFIX="$HOME/.local"
```

The default POSIX backend uses ANSI terminal sequences and termios. Run in a UTF-8-capable terminal. A minimum of 36 columns by 7 rows is needed for the diff interface; 100 columns or more is more comfortable. The original ncurses and external LikeConio backends remain optional.

### CMake on Linux, Unix, and macOS

CMake 3.16 or later supports the explicit commands below. The optional presets require CMake 3.21 or later.

```sh
cmake -S . -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build --parallel
ctest --test-dir build --output-on-failure
./build/likeedit -d examples/before examples/after
cmake --install build --prefix "$HOME/.local"
```

### Windows 10/11: Visual Studio 2022

Open `windows/LikeEdit.sln`, select **Release / x64**, and build. The solution uses the C11 compiler and the Windows SDK; install the Desktop development with C++ workload if necessary. The resulting executable is:

```text
build/vs2022/x64/Release/likeedit.exe
```

From a Developer Command Prompt:

```bat
msbuild windows\LikeEdit.sln /p:Configuration=Release /p:Platform=x64
build\vs2022\x64\Release\likeedit.exe -d examples\before examples\after
```

Alternatively use CMake, which also builds the native C test executables:

```bat
cmake -S . -B build-cmake -G "Visual Studio 17 2022" -A x64
cmake --build build-cmake --config Release
ctest --test-dir build-cmake -C Release --output-on-failure
build-cmake\Release\likeedit.exe -d old.c new.c
```

In PowerShell, run a local executable as `.\likeedit.exe -d old.c new.c`. The Windows backend uses the native console and Unicode path APIs; it does not require ncurses or PDCurses. The supplied Windows executable is cross-compiled; native Windows execution remains to be verified.

### GNU Autotools on POSIX systems

The generated `configure` and `Makefile.in` are included. An out-of-source build keeps the hand-written GNU Makefile intact:

```sh
mkdir build-autotools
cd build-autotools
../configure --prefix="$HOME/.local"
make -j2
make check
make install
```

When changing `configure.ac` or `Makefile.am`, run `autoreconf -fi` first. Autotools `make check` runs the three C test programs; CMake/CTest or the hand-written `make check` also runs the Python command-line and terminal tests.

## Common commands

```sh
# Interactive comparison in a terminal
likeedit -d original.cpp revised.cpp

# Recursively compare directories (including hidden files)
likeedit -d ./old-tree ./new-tree

# Print an exact file patch, with five context lines
likeedit -d --unified --context 5 original.cpp revised.cpp > changes.diff

# Print a compact status for files, or a status list for directories
likeedit -d --brief ./old-tree ./new-tree

# Ignore CRLF/LF differences; a missing final newline still matters
likeedit -d --ignore-eol windows-file.c unix-file.c

# Ignore ASCII case and ASCII spaces/tabs
likeedit -d -i -w before.txt after.txt

# Compare filenames beginning with a dash
likeedit -d -- -before.c -after.c

# Retain the original editor mode
likeedit first.c second.py
```

Paths containing spaces should be quoted. Both top-level inputs must exist and must be either two regular files or two real directories. A directory paired with a file, a missing top-level path, or a top-level symlink produces exit code 2.

## Diff keys

| Key | File comparison | Directory comparison |
| --- | --- | --- |
| Up/Down or `j`/`k` | Select an aligned row | Select an entry |
| PgUp / PgDn | Move one page | Move one page |
| `g` / `G`, Home / End | First / last row | First / last entry |
| `n` / `p` | Next / previous change block, wrapping | Next / previous differing or error entry |
| `]c` / `[c` | Next / previous change block | — |
| Left/Right or `h`/`l` | Horizontal scroll in the active pane | Horizontal scroll of relative paths |
| Tab | Switch active pane | — |
| `0` | Reset active pane horizontal offset | Reset path horizontal offset |
| Enter | — | Open selected regular file pair |
| `f` | — | Toggle all entries / differences only |
| `r` | Reload files and recompute | Rescan both directories |
| `?` | Toggle help | Toggle help |
| `q`, Esc, Ctrl+Q | Quit, or return to directory list | Quit |

The file view starts at the first changed block. `[LF]`, `[CRLF]`, and `[no LF]` annotations appear on changed lines when there is space. A BOM also receives an annotation when visible. Binary or invalid UTF-8 input is compared exactly and shown as a status message.

Directory rows describe the presence/type of that directory; child entries describe its changed contents. Scans are snapshots. Press `r` in the directory view to see changes elsewhere in the tree. Refreshing a displayed file pair updates that entry when returning to the list.

## Original editor keys

| Mode | Key | Action |
| --- | --- | --- |
| COMMAND | `i`, `a`, `I`, `A` | Enter EDIT at cursor, after cursor, line start, or line end |
| EDIT | Esc | Return to COMMAND |
| COMMAND | Ctrl+T, `:buffers`, `:ls` | Bottom-half file selector |
| Selector | Up/Down or `j`/`k`, Enter, Esc | Select a buffer, enter EDIT, or cancel |
| Either | Arrows, Home, End, PgUp, PgDn | Move |
| COMMAND | `h`, `j`, `k`, `l`, `0`, `$`, `gg`, `G` | Vi-inspired movement |
| COMMAND | `x`, `dd`, `o`, `O` | Delete codepoint/line; open below/above |
| Either | Ctrl+S / Ctrl+O / Ctrl+N / Ctrl+Q | Save / open / new / quit if clean |

Ex commands: `:w [path]`, `:q`, `:q!`, `:wq`, `:x`, `:e path`, `:new`, `:bn`, `:bp`, `:bd`, `:bd!`, `:buffers`, `:ls`, `:set number`, `:set nonumber`, `:help`.

Many terminals intercept Ctrl+Shift+T. Ctrl+T or `:buffers` remains the portable file-selector shortcut. This remains a small vi-inspired editor; the inherited editor does not have undo, search/replace, or Vim's complete operator language.

## Comparison rules and practical limits

Text is UTF-8, with an optional UTF-8 BOM. NUL or invalid UTF-8 content is classified as binary; UTF-16 files receive binary status. Exact comparisons include line endings and a final newline. `--ignore-case` folds ASCII A–Z only, and `--ignore-space` removes ASCII spaces and tabs from comparison keys. Neither option changes input files.

Text loading is limited to 128 MiB per file and 1,000,000 lines per file. The Myers search has a 32 MiB history budget and a 40 million step budget. If the search reaches its budget, it emits a valid coarser replacement alignment and labels it as such. This preserves all source lines and exact patch reconstruction, although the alignment may not be minimal.

Directory scans are bounded to 200,000 combined entries, 128 directory levels, 32,768 bytes per joined path, and 64 MiB of stored names per tree. Exact comparisons can stream files larger than the text-loading limit; opening such a file for detailed text comparison may fail with an explicit size error.

Directory comparison covers names, contents, entry types, and supported link targets. Metadata-only changes such as timestamps, ownership, permissions, extended attributes, and Windows alternate streams are outside its scope. Matching uses case-sensitive relative path names on every platform. POSIX symlinks are compared by stored target and are not traversed. Windows reparse points are not traversed; paired reparse points return an explicit unsupported-target error. FIFOs, devices, sockets, and unreadable entries produce errors.

For two files, default unified output is a byte-preserving patch. With ignore options, output describes the requested semantic comparison and should not be used as a byte-exact patch. Directory reports combine unified patches for changed paired text files with status records for one-sided, binary, and other entries; the complete directory report is not one apply-all patch. Source bytes are emitted verbatim in unified content; full-screen rendering sanitizes terminal control characters.

Unicode display width depends on the terminal and font. The native Windows console performs best-effort combining-mark composition and uses two cells for supplementary code points; complex grapheme clusters remain approximate. Comparison and saving preserve the underlying UTF-8 data.

## Optional terminal backends

```sh
# Original ncursesw backend: requires official ncurses development headers/libs
cmake -S . -B build-ncurses -DLIKEEDIT_USE_NCURSES=ON
cmake --build build-ncurses --parallel

# Existing LikeConio source tree
cmake -S . -B build-conio -DLIKEEDIT_CONIO_SOURCE_DIR=../LikeConio
cmake --build build-conio --parallel

# Installed LikeConio
cmake -S . -B build-conio -DLIKEEDIT_REQUIRE_SYSTEM_CONIO=ON
```

GNU Make equivalents are `make BACKEND=ncurses` and `make USE_SYSTEM_CONIO=1 SYSTEM_CONIO_CFLAGS='-I/path/include' SYSTEM_CONIO_LIBS='-L/path/lib -lconio'`. Run `make clean` before switching backends. Autotools accepts `--with-ncurses` or `--with-system-conio`.

## Package guide

- `src/`, `include/`: editor, diff engine, directory scanner, platform helpers, terminal front end/backends.
- `tests/`: C correctness tests, black-box CLI tests, and POSIX pseudo-terminal tests.
- `windows/`: Visual Studio 2022 solution/project and Windows manifest.
- `examples/before/`, `examples/after/`: sample file and directory comparisons.
- `docs/VALIDATION.md`: exact build/test evidence and platform coverage.
- `docs/PORTING.md`: portability details and limitations.
- `docs/PROVENANCE.md`: original archive identity and changes.
- `.github/workflows/build.yml`: future native Linux/macOS/Windows CI runs.

The validation report distinguishes executed Linux tests, Windows cross-compilation, and native platforms still awaiting execution. A supplied CI workflow is not evidence that CI has already run.
