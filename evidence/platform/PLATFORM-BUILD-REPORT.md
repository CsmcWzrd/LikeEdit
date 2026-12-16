# LikeEdit 1.4.0 platform build and runtime evidence

Task date: 15 December 2026. All supplied executable files are x86_64 / x64.

## Artifacts

| Target | Executable | Size | SHA-256 |
|---|---|---:|---|
| windows10-x64 | `platform/binaries/windows10-x64/likeedit.exe` | 375296 | `f8ece374fad3cce60a3224114216e56ebf0e732ace9700f81ebd58aab4058af0` |
| fedora22-x86_64 | `platform/binaries/fedora22-x86_64/likeedit` | 460232 | `129ff98fb2d5502c68ad47d1b78dbb8183739bdf1b9b400c3573caf837e3ddac` |
| ubuntu22.04-x86_64 | `platform/binaries/ubuntu22.04-x86_64/likeedit` | 452312 | `0f29e81e937a078bc4dfb5801e6309bb39e6ee07db42da35b36909a286241c26` |

Each target directory also contains all four C test executables under `tests/`, `likeedit_history.py`, and full build/import/symbol audit logs. The POSIX helper is byte-identical to the current Python 3.4-compatible source. Windows history is native Win32 and does not require Python.

## Compilers and binary properties

- Compiler: Zig 0.17.1 / Clang, baseline x86_64 CPU, C11, optimization O2, strict warnings including Werror.
- Fedora 22 target: `x86_64-linux-gnu.2.17`. Maximum required imported GLIBC version: **2.17**. Only dynamic dependency: `libc.so.6`.
- Ubuntu 22.04 target: `x86_64-linux-gnu.2.35`. Maximum required imported GLIBC version: **2.34**. Only dynamic dependency: `libc.so.6`.
- Both Linux executables are PIE with full RELRO and immediate binding. Their Linux release backend is the existing POSIX terminal backend; optional ncurses/LikeConio source builds are retained.
- Windows: `x86_64-windows-gnu`, PE32+ x64 console application, ASLR and NX enabled; only Windows system DLLs and the Universal CRT API sets. No libgcc or libwinpthread runtime DLL is required.
- The Windows PE resource tree RT_MANIFEST (24), ID 1, language 1033 contains the exact current 1.4.0 manifest. It specifies Common Controls v6, long-path awareness, asInvoker, and the Windows 10 supportedOS entry.

## Executed qualification

| Environment | Result |
|---|---|
| Current Linux host, Fedora-target binary | Four C suites, 23 CLI groups, picker/save/quit smoke, 8 diff PTY groups, 9 history PTY groups passed |
| Current Linux host, Ubuntu-target binary | Same complete suite passed |
| Official Fedora 22 glibc 2.21 runtime and loader, current host kernel | Same complete suite passed; live process memory map verifies Fedora libc actually loaded |
| Official Ubuntu 22.04 glibc 2.35 runtime and loader, current host kernel | Same complete suite passed; live process memory map verifies Ubuntu libc actually loaded |
| CMake Fedora/Ubuntu cross toolchains | Configure/build and executable version probes passed |
| Windows 10/11 | Application and all four tests cross-compiled, linked, import/resource audited; no Windows runtime or desktop available |

The four C suites report 79 editor checks, 1,036,791 diff assertions (including 6,000 randomized LCS oracle cases), 850 directory checks, and 17,990 history checks. Assertion counts include repeated loop assertions; they are not counts of distinct features.

## Scope of the legacy-runtime evidence

The runtime qualification launches the **exact delivered executable bytes** with a private distribution dynamic loader and `--library-path`. No system libraries or release executables were replaced or patched. The test harness itself uses host Python; the C application uses the selected distribution libc. Its graphical helper path is explicitly provided because an explicit loader invocation changes `/proc/self/exe` to the loader. GUI bridge tests use deterministic helpers, not a desktop screenshot.

This establishes execution with the old distribution C runtimes on the current Linux kernel. It is not a native Fedora 22 or Ubuntu 22.04 kernel/desktop test, not native Windows execution, and not a macOS/BSD test.

## Official runtime origins

- Fedora: https://archives.fedoraproject.org/pub/archive/fedora/linux/releases/22/Workstation/x86_64/os/Packages/g/glibc-2.21-5.fc22.x86_64.rpm
- Ubuntu: https://archive.ubuntu.com/ubuntu/pool/main/g/glibc/libc6_2.35-0ubuntu3_amd64.deb
- Fedora release baseline reference: https://fedoraproject.org/wiki/Changes/GLIBC221
- Ubuntu package reference: https://packages.ubuntu.com/jammy/libc6

The original package SHA-256 values and byte counts are in `platform/sysroots/downloads/downloads.json`; these runtime packages are test inputs and are not part of the application distribution.

## Files to include in release evidence

- `platform/binaries/*/build-audit.json` and `build-audit.log`.
- `platform/binaries/windows10-x64/manifest-resource-validation.json`.
- `platform/runtime-fedora22/runtime-tests.json`, `runtime-tests.log`, `live-process-maps.txt`.
- `platform/runtime-ubuntu2204/runtime-tests.json`, `runtime-tests.log`, `live-process-maps.txt`.
- `platform/cmake-cross-toolchains.log`.
- `platform/sysroots/downloads/downloads.json`.

Reproducible scripts are `packaging/build_binaries.py`, `packaging/test_distro_runtime.py`, and the CMake files under `cmake/toolchains/`. Their compiler/runtime paths are configurable.
