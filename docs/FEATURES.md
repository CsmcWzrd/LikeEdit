# LikeEdit 1.4.0 — feature and target mapping

## Recovered requirements and source lineage

The latest saved **LikeEdit-Diff-1.3.0 User Guide and source** are the authoritative
recovered requirements for the requested “Create cross platform diff tool”
integration. The saved validation report supplies the earlier execution evidence.
The raw chat transcript was unavailable, so this document maps the recoverable
features without claiming that every original message was retrieved.

This release extends that delivered source, which already descends from the
**LikeEdit-Unix-v1.1.0** archive in this chat. It preserves the editor, comparison,
history and tab features while adding the requested platform packages and
Python 3.4 compatibility. See [PROVENANCE.md](PROVENANCE.md) for archive origins
and [VALIDATION.md](VALIDATION.md) for executed tests.

## Implemented feature map

Paths below are relative to the source root. “Implemented” describes source
behavior; platform execution is qualified separately below.

| Recovered feature | Implemented behavior | Main source |
| --- | --- | --- |
| Ordinary editor | Vi-inspired COMMAND/EDIT modes, multiple files, syntax coloring and UTF-8 editing remain available without `-d`. | `src/main.c`, `src/editor.c`, `src/syntax.c` |
| File selector | Bottom-half buffer picker; selecting a file enters EDIT mode. Ctrl+T, `:buffers` and `:ls` open it in COMMAND mode. | `src/main.c` |
| File and directory comparison | `likeedit -d LEFT RIGHT` and `--diff` accept two regular files or two directories. | `src/main.c`, `src/diff_ui.c` |
| Side-by-side display | Aligned panes, individual line numbers, red/blue changed rows, shared vertical scrolling and separate horizontal positions. | `src/diff_ui.c` |
| Change navigation | `n`/`p` and `]c`/`[c` move between change blocks; file reload and help are available. | `src/diff_ui.c` |
| Recursive directory browser | Hidden entries, nested and empty directories; differences-only filter, rescan and Enter to open a file pair. | `src/diff_dir.c`, `src/diff_ui.c` |
| Directory statuses | Equal, changed, one-sided, binary, type-mismatch, link and error entries; one-sided text opens against an empty pane. | `include/diff_dir.h`, `src/diff_dir.c` |
| Text distinctions and options | UTF-8 BOM, LF/CRLF and final-newline differences; optional ignoring of ASCII case, ASCII spaces/tabs, or LF/CRLF. | `src/diff.c`, `include/diff.h` |
| Command-line reports | Unified output, configurable context, brief status, redirected-output support; exit codes 0 equal, 1 different, 2 error. | `src/diff.c`, `src/diff_ui.c` |
| Persistent file history | Up to 8,192 unique paths, newest first; reopening moves an entry to the front, and capacity overflow evicts the oldest. | `include/history.h`, `src/history.c` |
| History commands | `:history`, `:history clear` and `:history text`; ASCII command capitalization is accepted. Clear persists immediately. | `src/main.c` |
| Searchable history window | File-name/full-path columns, scrolling, case-insensitive search, double-click, Enter and Open in New Tab. Filtering preserves the original full-path identity. | `src/history_window.c`, `ui/history_window.py` |
| Independent reopening | A history selection loads a fresh tab and enters EDIT mode, preserving an existing dirty tab for the same pathname. | `src/main.c`, `src/editor.c` |
| Visible tabs | Modified marker, mouse selection and F6/F7 next/previous navigation; `:bn` and `:bp` remain available. | `src/main.c` |
| Windows history GUI | Native Unicode Win32 controls; no Python runtime dependency. | `src/history_window.c` |
| POSIX/macOS history GUI | Python 3.4 or later with Tk; automatic terminal fallback when a desktop window is unavailable. | `src/history_window.c`, `ui/history_window.py` |
| Mouse input | Selection, scrolling and applicable double-click actions in the bundled ANSI, ncurses and Windows backends. External LikeConio retains keyboard navigation. | `src/compat_conio.c`, `src/compat_ncurses.c`, `src/compat_win32.c` |
| Build systems and original Conio integration | GNU Make, CMake, generated Autotools files and Visual Studio 2022 project; optional ncurses and the recovered `conio-ncurses` library. | Root build files, `windows/`, `cmake/`, `third_party/conio-ncurses/` |

### Original “Ctrl+CapsT” selector request

The requested selector behavior is present: open the bottom-half file list,
choose a buffer, and enter EDIT mode. Conventional terminal protocols often
send the same control byte (`0x14`) for Ctrl+T and Ctrl+Shift+T. A terminal may
also reserve Ctrl+Shift+T for opening its own tab and never forward it.

Press **Esc**, then **Ctrl+T**, or enter **`:buffers`** / **`:ls`**, for the
portable selector action. Configure the terminal's shortcut forwarding if the
uppercase-T combination is preferred. The application cannot handle a key
combination that its terminal intercepts.

## Supplied targets and requirements

All supplied binaries target **64-bit x86 (x86_64/x64)**. ARM and 32-bit builds
require compilation from source.

| Target | Supplied artifact and runtime requirements | Qualification |
| --- | --- | --- |
| Windows 10/11 x64 | `likeedit.exe`, native console and history GUI; standard Windows system DLLs and Universal CRT. | Cross-compiled application and four C test executables; imports and manifest audited. Native Windows execution is unverified. |
| Fedora 22 x86_64 | Separate ELF executable; required GLIBC symbols through 2.17, only `libc.so.6` plus the standard ELF loader. | Executed C, CLI and terminal-integration suites with genuine Fedora 22 glibc 2.21 and loader on the current host kernel. |
| Ubuntu 22.04 x86_64 | Separate ELF executable; required GLIBC symbols through 2.34, only `libc.so.6` plus the standard ELF loader. | Executed the corresponding suites with genuine Ubuntu 22.04 glibc 2.35 and loader on the current host kernel. |
| macOS and compatible Unix/BSD systems | Source and Make/CMake/Autotools build definitions; C11 compiler and the selected build tool. Optional ncurses/LikeConio dependencies apply only when selected. | Source support; no native binary or native execution result supplied for these targets. |

The Linux terminal editor, diff viewer and terminal history have no Python or
ncurses dependency. The optional graphical history requires **Python 3.4+ with
Tk and a display**; portable packages keep `likeedit_history.py` beside the
executable. The complete Python integration suite requires Python 3.8+, while
the separate history compatibility suite runs on Python 3.4+.

The Linux runtime results establish compatibility with the named distribution
C libraries on the test host's kernel. They do not establish execution on a full
Fedora 22 or Ubuntu 22.04 installation, its original kernel, or its desktop.
The history helper passed its non-desktop compatibility checks on actual
CPython 3.4.10 with Tcl 8.6.16, including legacy variable tracing. Live desktop
interaction remained unexecuted. Terminal captures show the running terminal
application; they do not demonstrate native Windows or graphical-history
desktop execution. [VALIDATION.md](VALIDATION.md) records the exact evidence
and any skipped tests.

## Limits and distinct capacities

- **Diff mode is read-only.** It compares and reports; two-way or three-way
  merge editing is not implemented. Open files without `-d` to edit them.
- **8,192 history entries and 1,024 open buffers are separate limits.** History
  is a persistent most-recently-used path list. An editor session can have at
  most 1,024 simultaneously open buffers, including independently reopened
  copies of the same file.
- History stores paths and last-open times, not file contents, document
  revisions or unsaved-edit recovery. Clearing history leaves open buffers and
  files intact. A missing history file cannot silently create a blank tab.
- Text diff loading is bounded at 128 MiB and one million lines per file.
  Difficult large alignments may use the documented coarse fallback. Ignore
  options do not provide general Unicode case or whitespace normalization.
- Directory comparison does not compare ownership, permissions, timestamps
  or alternate data streams. Tree links are not traversed; paired Windows
  reparse points report an explicit unsupported-comparison error.
- The inherited editor does not provide undo, search/replace or the complete
  Vim command language. Complex Unicode grapheme display remains approximate.
  Mouse behavior depends on the terminal and selected backend.
