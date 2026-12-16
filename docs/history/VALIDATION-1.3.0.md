# LikeEdit Diff 1.3.0 — Validation

Date: **14 December 2026** (Asia/Kolkata task date).

## Result

The Linux Release and AddressSanitizer/UndefinedBehaviorSanitizer builds each passed **9 executable CTest suites**, with **1 live-GUI suite explicitly skipped** because the environment has no desktop display. No executed suite failed. The hand-written GNU Make and generated GNU Autotools build/check paths also passed. The Windows x64 application and all four C test executables cross-compiled successfully with warnings treated as errors; native Windows execution remains pending.

This release implements the history request on the actual delivered LikeEdit Diff 1.2.0 source, retaining the original Unix-port lineage. It adds a graphical history window, persistent history, independent new-tab reopening, visible tabs, and terminal fallback.

## Platform and build matrix

| Target / path | Evidence | Status |
| --- | --- | --- |
| Linux x86_64, GCC 14.2, CMake Release | Build with `-Werror`; 9 suites passed, 1 GUI suite skipped | Passed |
| Linux x86_64, GCC 14.2, ASan + UBSan | 9 suites passed, 1 GUI suite skipped | Passed |
| Linux, hand-written GNU Make | Application/four C tests built with strict warnings; complete check target | Passed |
| Linux, generated GNU Autotools | Out-of-source configure/build/check with `-Werror`; Python check-local tests included | Passed |
| Linux, installed layout | Executable/helper install; actual helper discovery; headless fallback and new-tab open | Passed |
| Tk snapshot/model/helper | 21 headless test groups | Passed |
| Tk live GUI | Seven interaction tests supplied, including double-click and 8,192 rows | Unexecuted: no display |
| Windows x64, Zig/MinGW | Application plus four C tests; strict warnings; embedded manifest/import checks | Cross-compiled |
| Native Windows GUI / console | Cross-compilation and source review | Native execution pending |
| Visual Studio 2022 solution | Project XML and referenced sources supplied/checked | Native MSVC build pending |
| macOS / BSD / other Unix | Platform source and build definitions supplied | Native execution pending |
| Optional ncurses / external LikeConio | Interfaces retained, mouse support added to bundled ncurses backend | Native/backend validation pending |

The supplied CI workflow includes native Linux/macOS/Windows builds and an Xvfb-backed Linux Tk test. It was not uploaded or executed in this session. Supplying CI is not evidence that its jobs passed.

## New history coverage

### Persistent history core — 17,990 checks

Tests cover an 8,192-entry list and insertion 8,193 evicting the oldest; MRU reordering without duplicate entries; normalized absolute paths; relative and symlink normalization; Unicode, spaces, and control-character filenames; persistence; missing-file handling; size/count/path bounds; duplicate and invalid UTF-8 records; checksum and truncation rejection; and explicit clear recovery.

Eight-process writer tests exercise merged updates under process locking. Concurrent clear tests verify that previously cleared entries are not restored by an update based on an old snapshot. Explicit clear also resets corrupt, oversized, or broadened-permission stores owned by the user. Normal load/record reject corrupt data rather than replacing it silently.

### Editor/new-tab core — 79 checks total

The existing editor checks still cover Unicode cursor/editing behavior, multiple buffers, dirty-buffer protection, BOM/CRLF load/save, Save As, binary rejection, and lexer behavior. New checks reopen the same file as a fresh independent tab while preserving the original dirty buffer. They also verify that a missing history file cannot create a blank tab.

### History terminal integration — 9 test groups

These use real Linux pseudo-terminals and the built application:

1. New-tab reopening preserves an existing unsaved tab and loads the disk version independently.
2. A terminal double-click opens the correct full path when two directories contain the same basename; mouse tab switching edits the intended buffer.
3. History survives process restarts; reopening moves an entry to the front without duplication.
4. `:History clear` immediately persists an empty list, retains editor tabs and their unsaved state, and quitting does not repopulate the list.
5. A missing remembered file produces an error and does not create an empty file or tab.
6. A valid GUI-helper index response opens the original snapshot entry in a new tab.
7. An invalid GUI response falls back to the terminal picker safely.
8. The command clears a corrupt store and restores a valid empty list.
9. Direct two-file diffs record their text inputs; a recursive directory scan does not add every file.

Successful exits verify restoration of terminal settings and disabling of mouse reporting. The GUI bridge tests use deterministic child helpers; they validate the application integration and response protocol, not the visual behavior of a desktop window.

### Graphical history model and helper — 21 test groups

Headless tests validate empty and full 8,192-record snapshots, exact MRU order, Unicode/control-character identity, missing paths, checksum/version/length/count/path bounds, duplicates, special-file refusal, case-insensitive filtering, correct original record IDs after filtering, invalid selection IDs, and subprocess error behavior when display support is missing.

Seven real Tk tests are included for populated and empty windows, filtering and original-ID selection, double-click, Enter, missing-file behavior, and full-capacity rendering/selection. They were explicitly skipped here. The Windows implementation is a native Win32 ListView; Tk model tests do not establish that the native Win32 GUI has been run.

A separate C launcher harness passed **7 protocol cases**: valid selection, cancel, out-of-range index, short output, extra output, large stderr, and nonzero child exit. It verified private snapshot modes and cleanup, including paths with spaces/control characters. The harness exercised the real launcher with deterministic helpers; it did not display a GUI.

## Existing diff regression coverage

The diff core passed **1,036,791 assertions**, including 6,000 randomized comparisons against an independent LCS oracle, exact alignment reconstruction, line-ending/BOM/final-newline cases, ignore options, unified hunks, a 100,000-line sparse-change case, and bounded coarse fallback.

The recursive directory suite passed **850 checks**, including hidden/Unicode names, nested changes, empty and one-sided directories, type/binary distinctions, symlinks, special files, unreadable paths, and traversal limits.

The CLI suite passed **23 test groups**, including **120 randomized unified-patch round trips** through GNU patch. The existing editor selector/save/quit smoke and **8 diff PTY groups** passed, covering navigation, read-only inputs, refresh, directory drilldown/return, resize, Unicode, and terminal restoration.

Assertion counts include repeated checks within randomized cases; they are not counts of distinct user scenarios.

## Sanitizers and runtime limits

AddressSanitizer and UndefinedBehaviorSanitizer ran with halt-on-error enabled. LeakSanitizer was disabled (`detect_leaks=0`) because the execution host uses tracing that prevents LeakSanitizer from running. No separate leak-check claim is made.

The Linux binary is an x86_64 ELF Release build, executed on glibc 2.41. Its imported symbols require at most **GLIBC_2.34**, and its only dynamic NEEDED library is libc. The ordinary editor, diff viewer, and terminal history do not require ncurses or Python. The graphical history window on POSIX/macOS requires Python 3 with Tk and an available display. Rebuild for other architectures or older/non-glibc systems.

Native Windows, MSVC, macOS, BSD, and live GUI interaction remain unverified in this environment. The package is not represented as having passed those native runtime gates.

The supplied Windows executable is an unsigned PE32+ x64 console cross-build. Its actual PE manifest resource matches the current 1.3.0 manifest, including Common Controls v6, long-path support, and as-invoker privileges. Imports include KERNEL32, SHELL32, ADVAPI32, COMCTL32, USER32, GDI32, and Windows Universal CRT libraries. The native history GUI needs no Python runtime. The four compiled C test executables are included for execution on Windows.

## Evidence

- `evidence/cmake-release.log` and `cmake-release-tests.log`: Release build and exact suite results.
- `evidence/asan-ubsan.log` and `asan-ubsan-tests.log`: sanitizer build and test results.
- `evidence/autotools-build.log`: generated configure/build/check commands and results.
- `evidence/install.log`: installed helper lookup and actual headless fallback check.
- `evidence/windows-crossbuild.log`: compiler/resource commands, executable hashes, and imports.
- `evidence/history-gui-bridge.log`: separate GUI-helper protocol checks and limitations.
- `evidence/build-info.json`: environment, build matrix, and Linux binary identity.
- `SOURCE-MANIFEST.json`: hashes of the current source/build inputs.
- `docs/history/` and `evidence/history-1.2.0/`: clearly separated earlier-version documentation/evidence.

The separate delivered Archive-Validation.json and SHA256SUMS.txt describe the final archive contents, safe paths, executable modes, source ZIP/tar parity, manifest checks, and fresh extraction/build verification.
