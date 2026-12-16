# LikeEdit 1.4.0 — validation and platform coverage

Release date: **15 December 2026**. This report describes the final 1.4.0 sources
and binaries. Older reports under `docs/history/` and `evidence/history-*` are
historical and are not evidence for the current executable identities.

## Outcome

The C11 editor, file/directory diff interface, persistent file history and new
platform packaging are implemented in the existing LikeEdit source lineage.
Windows 10/11 x64, Fedora 22 x86_64 and Ubuntu 22.04 x86_64 executables were
compiled from the same final sources. Both Linux executables passed the C,
command-line and terminal integration suites using the respective distribution's
actual C library and dynamic loader. Windows was cross-compiled and inspected;
no native Windows runtime was available.

The genuine original Conio library was recovered, included unmodified, built
against real ncurses headers/libraries, and exercised in a terminal. A frontend
rendering fix prevents its scrolling mode from moving the tab bar and diff
headings. The bundled ncurses backend was also built and exercised.

## Environment and build systems

The execution host is Debian 13 on x86_64, Linux kernel 6.18.64, glibc 2.41,
GCC 14.2.0 and Python 3.12.16. Release target cross-builds use Zig 0.17.1 with
C11, `-O2`, strict warnings including `-Werror`, and baseline x86_64 CPU selection.
No existing operating-system libraries were replaced.

| Build path | Executed result |
| --- | --- |
| CMake Release, default POSIX backend, GCC, warnings treated as errors | Built; CTest **10 passed, 1 skipped, 0 failed** |
| Hand-written GNU Make, C11 and strict warnings treated as errors | Built; four C tests and all applicable Python/terminal suites passed |
| Autoconf/Automake, generated configure, out-of-source build | Regenerated; configured, built and `make check` passed |
| Fedora and Ubuntu CMake cross-toolchain files | Both configured and built; version probes passed |
| Original Conio source integration | Built using actual ncurses development files; focused terminal checks and selected CTest suites passed |
| Bundled ncurses backend | Built using actual ncurses development files; focused terminal checks and selected CTest suites passed |
| Visual Studio 2022 solution and macOS Xcode generator | Supplied; not executed in this Linux environment |

The skipped default CTest is `history_gui_interaction`: no permitted desktop
was available. The old-Python compatibility suite also reports its own desktop
case as skipped. A passing headless model suite is not a desktop interaction
result. The optional original-Conio compilation emits inherited
`_XOPEN_SOURCE` redefinition warnings when combined with ncurses pkg-config
flags; it was not claimed as a warning-free `-Werror` build.

Evidence: `evidence/cmake-build-final.log`, `evidence/ctest-release-final.log`,
`evidence/make-check-final.log`, `evidence/autotools-check-final.log`,
`evidence/autotools-regenerate.log`, and `evidence/platform/cmake-cross-toolchains.log`.

## Supplied executables

| Package target | Final application bytes | Required runtime and executed evidence |
| --- | ---: | --- |
| Windows 10/11 x64 | 375,296 | PE32+ x64; native Win32 console/history; Windows system DLLs and Universal CRT API sets. Cross-build/import/resource inspection passed; native execution pending. |
| Fedora 22 x86_64 | 460,232 | Maximum imported GLIBC version **2.17**, libc only. Passed host tests and tests using Fedora 22's actual glibc **2.21** loader/runtime. |
| Ubuntu 22.04 x86_64 | 452,312 | Maximum imported GLIBC version **2.34**, libc only. Passed host tests and tests using Ubuntu 22.04's actual glibc **2.35** loader/runtime. |

All packages include the corresponding four compiled C test programs. Linux
binaries use `/lib64/ld-linux-x86-64.so.2` and depend only on `libc.so.6`; their
editor, diff and terminal history do not require ncurses or Python. Their GUI
history helper is supplied separately and uses Python 3.4+ with Tk. Windows
history is native and does not require Python.

Both Linux applications are PIE with full RELRO and immediate binding. The
Windows PE has ASLR and NX enabled. Its manifest was parsed from the PE resource
tree and exactly matched the current source manifest, including version 1.4.0.0,
Common Controls v6, long-path awareness and the Windows 10 supported-OS entry.
The executable is unsigned. No third-party libgcc or libwinpthread DLL is needed.

Final application SHA-256 values:

```text
Windows 10/11 x64
f8ece374fad3cce60a3224114216e56ebf0e732ace9700f81ebd58aab4058af0

Fedora 22 x86_64
129ff98fb2d5502c68ad47d1b78dbb8183739bdf1b9b400c3573caf837e3ddac

Ubuntu 22.04 x86_64
0f29e81e937a078bc4dfb5801e6309bb39e6ee07db42da35b36909a286241c26
```

`evidence/platform/final-build-verification.json` connects these executable
hashes to final source/header hashes and runtime results. Each target's
`build-audit.json` and `build-audit.log` include compiler commands, binary imports,
helper hashes, compiled test identities and results. The files in the binary
packages retain those exact executable bytes.

## What the distribution-runtime tests establish

The test runner launched each final Linux executable with the distribution's
own dynamic loader and `--library-path`, using privately extracted official
packages. The executable was not patched, and live `/proc` memory maps confirmed
that the intended distribution libc was actually loaded. Both old-runtime test
runs used the **host kernel**, not an original Fedora or Ubuntu installation.
The Python test harness ran on the host; the C application loaded the named
runtime. GUI-bridge checks used deterministic helper processes and did not open
a native desktop window.

| Official runtime input | Package SHA-256 |
| --- | --- |
| Fedora `glibc-2.21-5.fc22.x86_64.rpm` | `9f7c5ed24bf7676d55b6c2c9cee482b948b7328398b135444215f440092dd340` |
| Ubuntu `libc6_2.35-0ubuntu3_amd64.deb` | `ea9a27e0ebdd0cfc9c750d94f8074f3a35d1f97dcc77ae04c370fb498a6b6db2` |

Official download sources:

- [Fedora archive package](https://archives.fedoraproject.org/pub/archive/fedora/linux/releases/22/Workstation/x86_64/os/Packages/g/glibc-2.21-5.fc22.x86_64.rpm)
- [Ubuntu archive package](https://archive.ubuntu.com/ubuntu/pool/main/g/glibc/libc6_2.35-0ubuntu3_amd64.deb)
- [Fedora 22 GLIBC baseline](https://fedoraproject.org/wiki/Changes/GLIBC221)
- [Ubuntu Jammy libc package](https://packages.ubuntu.com/jammy/libc6)

The runtime packages/sysroots were validation inputs and are **not distributed**
with LikeEdit. Runtime logs, JSON results and live memory maps are under
`evidence/platform/runtime-fedora22/` and `evidence/platform/runtime-ubuntu2204/`.

## Executed functional tests

The following passed for the default GCC build and for each final Linux release
binary on the host and under its distribution loader/runtime:

| Suite | Result and purpose |
| --- | --- |
| Editor core | **79 checks**: editing, movement, text loading/saving and inherited buffer behavior |
| Diff core | **1,036,791 assertions**, including **6,000 randomized LCS oracle cases**: alignment, exact changes and bounded fallback |
| Directory comparison | **850 checks**: recursive status, one-sided paths, binaries, types, links and errors |
| History store | **17,990 checks**: persistence, capacity/eviction, deduplication, corrupt input, clear and concurrent operations |
| CLI | **23 test groups**, including **120 patch round-trips**: options, output, exit codes and error handling |
| Editor PTY | File picker, selecting/editing/saving a buffer, quitting and terminal restoration |
| Diff PTY | **8 groups**: file and directory navigation, refresh, read-only behavior, errors, Unicode and resize |
| History PTY | **9 groups**: clear/persistence, missing entries, independent dirty tabs, mouse selection and checked GUI selection protocol |

Assertion counts include repeated checks inside loops; they are not counts of
separate product features. Exit status **1** is a successful comparison that
found differences. It is not treated as an application crash by the tests.

## Python 3.4 and graphical history

The helper was tested on an actual locally built **CPython 3.4.10**, using the
real Tcl **8.6.16** interpreter for variable notifications. Python 3.4 lacks
`StringVar.trace_add`; the successful test therefore exercised the legacy
`trace("w")` branch rather than only checking syntax with a modern interpreter.

| Test | Result |
| --- | --- |
| Actual Python 3.4.10, common test driver | Exit 0: **8 compatibility checks passed**, 1 desktop check skipped; newer integration suites explicitly skipped |
| Python 3.12.16 compatibility suite | **8 passed**, 1 desktop check skipped |
| Existing Python 3.12 helper/model suite, headless | **21 passed** |

Checks include all 8,192 history records, Unicode names/case folding, pathlib and
byte filenames, immutable records, snapshot corruption, duplicate-name filtering
identity, selection IDs and process protocol failures. The validation interpreter
needed a private old-CPython `sinpi` helper rename to build against the modern
host glibc; this is not a LikeEdit source change or shipped dependency. Its
provenance and logs are under `evidence/python34/`. This is not a claim that
Fedora's original Python/Tk desktop was run here.

## Optional original-Conio and ncurses backends

Both actual backends passed **25 rendered-screen/input assertions** each,
plus **8 selected existing CTest suites** each. Each skipped the GUI interaction
suite because no display was available. The original library's own PTY smoke
also passed. The library remains byte-identical to the authenticated original;
its own license and per-file hashes are included under `third_party/`.

The checks verify the fixed first-row tabs and diff headings, Ctrl+T selection,
exact Unicode insertion/save, independent history-tab opening, next/previous
change navigation, pane/arrow navigation, directory filtering and Enter
navigation, input preservation, exit codes and terminal restoration. They do
not cover mouse input or a graphical history desktop for these optional builds.
The two ANSI-specific larger PTY suites were replaced by the focused rendered
screen checks for these backends, not reported as passing unmodified.

The optional runner is `tests/test_ncurses_backends.py`; it needs `pyte` in the
validation environment and is deliberately separate from default CTest.
`evidence/optional-conio/VALIDATION.md` explains the real dependency setup,
initial staging correction, rendering defect and final results in detail.

## Pictures

`docs/screenshots/` contains four pictures captured from the running final-source
application on Linux: editor, file diff, recursive directory diff and terminal
file history. Raw PTY output was decoded into terminal cells and rendered to PNG;
all UI text, colors and positions come from the application. These are **rendered
terminal captures**, not native desktop screenshots or generated UI mockups.

The history picture is the actual `:history text` fallback. A graphical history
window could not be captured because the executor could not create display
sockets. The capture report identifies the local GCC executable hash and exact
inputs; it does not misidentify that executable as one of the cross-built
release binaries. All four sessions exited and restored terminal settings.

## Packaging and remaining limits

The release includes clean source ZIP/tar archives, three platform binary
packages, the guide, this report, pictures and SHA-256 checksums. Source file
hashes are recorded in `SOURCE-MANIFEST.json`. The separate
`LikeEdit-1.4.0-Archive-Validation.json` records final archive structure, checksums,
permissions, source ZIP/tar parity, exact staged binary/helper identities and a
fresh source-extraction build. Generated build caches, sysroots, compiler tools,
personal history and test fixture stores are excluded.

**Not executed:** native Windows 10/11, complete Fedora 22/Ubuntu 22.04 kernel
and desktop installations, macOS or other Unix/BSD systems, a native graphical
history window, and current-release sanitizer runs. No result is inferred from
the supplied future CI workflow. Source support and successful cross-compilation
are distinguished from native execution.

The diff interface is read-only; this release does not add merge editing.
History stores paths/times, not file revisions or unsaved recovery. The inherited
editor remains vi-inspired rather than a full Vim implementation. Capacity,
encoding, link handling, metadata and complex-Unicode display limits are listed
in the User Guide and `docs/PORTING.md`.
