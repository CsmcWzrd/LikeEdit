# LikeEdit Diff 1.2.0 — Validation

Date: **12 December 2026** (Asia/Kolkata task date).

## Result

The default Linux build passed all six CTest suites in both Release and AddressSanitizer/UndefinedBehaviorSanitizer builds. GNU Make and GNU Autotools builds passed their checks. The Windows x64 application and all three C test programs cross-compiled successfully with warnings treated as errors. Native Windows, MSVC, macOS, and BSD execution was not available in this session.

## Platform and build matrix

| Target / path | Evidence | Status |
| --- | --- | --- |
| Linux x86_64, GCC 14.2, CMake Release | Configure, compile with `-Werror`, six CTest suites | Passed |
| Linux x86_64, GCC 14.2, CMake ASan + UBSan | Six CTest suites, halt on sanitizer errors | Passed |
| Linux, hand-written GNU Make | App/test builds and `make check` | Passed |
| Linux, generated GNU Autotools | Out-of-source configure, app build, three C suites | Passed |
| Windows x64, Zig 0.17.1 / MinGW target | App + three C test executables, `-Werror` | Cross-compiled |
| Visual Studio 2022 solution | XML and referenced files inspected | Native MSVC build pending |
| Windows console behavior | Source review and cross-compilation | Native execution pending |
| macOS / BSD | Portable POSIX sources and build definitions supplied | Native execution pending |
| Optional ncurses / external LikeConio | Existing interfaces retained | Backend execution pending |

The GitHub Actions workflow is supplied for future native verification. It was not uploaded or executed during this task.

## Executed test coverage

### Editor core — 69 checks

UTF-8 validation, Unicode cursor positions, insertion/deletion/splitting, multiple buffers, dirty-buffer handling, UTF-8 BOM and CRLF load/save, final-newline behavior, Save As, invalid/binary rejection, and inherited lexer behavior.

### Diff core — 1,036,791 assertions

The count includes **6,000 randomized comparisons** against an independent dynamic-programming longest-common-subsequence oracle. It checks alignment reconstruction, ordered line indices, equal/changed classifications, and expected edit distance for bounded small cases. Other cases cover:

- Empty files, insertions, deletions, replacements, and repeated lines.
- UTF-8, BOM, LF/CRLF, and absent final newlines.
- ASCII whitespace/case and EOL ignore options.
- Exact unified output, context ranges, and hunk joining/separation.
- A 100,000-line sparse-change case.
- A 5,000-line total replacement exercising the bounded coarse fallback.

An assertion count is not a claim of that many separate user scenarios.

### Directory core — 850 checks on Linux

Recursive relative paths, sorted results, hidden/Unicode/space-containing names, nested changes, empty directories, one-sided files, type mismatch, binary content, ignore rules, final newline, symlinks and cycles, FIFO refusal, missing roots, oversized inputs, unreadable subtrees, and traversal depth bounds.

Windows-specific checks are compiled into the cross-built test executable, including drive-relative joins and extended drive roots. Those checks have not been executed on Windows.

### Command line — 23 test groups

Argument validation, help/version, exact output, exit statuses, binary classification, Unicode names/content, line endings, BOM, ignore flags, option termination, missing/mixed inputs, oversize rejection, nonblocking FIFO refusal, unreadable files, directory status reports, link policy, output errors, and broken pipes.

This suite includes **120 deterministic randomized unified-patch round trips**. GNU `patch --binary` successfully applies each differing-file patch to reproduce the exact target bytes. Inputs mix CRLF/LF, Unicode, BOMs, and missing final newlines. The suite skips patch application only if a compatible `patch` executable is unavailable; it was present and the checks ran here.

### Interactive terminal — editor smoke plus 8 diff groups

The inherited editor test selects one of two files, edits it, saves it, and quits. The eight diff test groups cover:

1. File navigation, change-block cycling, pane switching, read-only input protection, help, and terminal restoration.
2. Refreshing differing files into equal files and returning exit status 0.
3. Directory drilldown/return, filtering, help, and rescan.
4. Refreshing a nested file pair and updating the directory status/exit result.
5. Refusing to render an unscanned side under an unreadable subtree as an empty file.
6. Terminal resize, Unicode, horizontal scrolling, and source control-character sanitization.
7. Empty and binary comparison screens.
8. External termination and terminal-setting restoration.

These are real Linux pseudo-terminal sessions, not mocked terminal calls.

## Sanitizers

All six CTest suites passed under AddressSanitizer and UndefinedBehaviorSanitizer with `halt_on_error=1`. LeakSanitizer was disabled (`detect_leaks=0`) because the execution host uses tracing that prevents LeakSanitizer from running. No separate leak-check claim is made.

## Supplied binary details

The Linux executable is a Release x86_64 ELF build, tested on glibc 2.41. Its imported GLIBC symbols require at most **GLIBC_2.34**; it links to libc and the ELF loader, with no ncurses dependency. Rebuild from source for other architectures, non-glibc systems, or older glibc versions.

The Windows executable is a PE32+ x64 console cross-build with the supplied application manifest. Imports are KERNEL32.dll, SHELL32.dll, and the Windows Universal CRT API libraries. It is unsigned and has not been launched on Windows in this session. Native Windows C test executables are included in the Windows package so the supplied checks can be run there.

## Logs in the source package

- `evidence/cmake-final.log`: final Release CTest result.
- `evidence/cmake-final-tests.log`: individual CTest output and exact counts.
- `evidence/asan-ubsan.log` and `evidence/asan-ubsan-tests.log`: sanitizer build/test results.
- `evidence/make-check.log`: GNU Make build and checks.
- `evidence/autotools-build.log`: configure/build/three-suite results.
- `evidence/windows-crossbuild.log`: Windows compiler commands, executable hashes, and import information.
- `evidence/build-info.json`: environment and Linux executable details.
- `SOURCE-MANIFEST.json`: hashes of source/build inputs corresponding to this package.

Archive validation is recorded separately in the delivered Archive-Validation.json and SHA256SUMS.txt files. They cover package entry safety, expected members, executable permissions, payload hashes, and source ZIP/tar parity.
