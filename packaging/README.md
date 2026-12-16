# Platform binaries

The release build script produces x64 Windows 10/11, Fedora 22, and Ubuntu
22.04 executables from the same C sources. A native platform build remains
available through CMake, GNU Make, Autoconf/Automake, and Visual Studio.

## Reproduce the cross-builds

Install Python 3.8 or later, Zig, and GNU binutils on a Linux build host. The
script does not install tools, download packages, or change the host system.

```sh
python3 packaging/build_binaries.py \
    --zig /path/to/zig \
    --out ../likeedit-platform-builds \
    --run-terminal-tests
```

To select one target, add `--targets windows10-x64`, `--targets fedora22-x86_64`,
or `--targets ubuntu22.04-x86_64`. The output directory must be outside the
source tree. The command, compiler version, source hashes, imported libraries,
symbol versions, executable hashes, and test outputs are saved beside each
binary. No Windows executable is run implicitly on a Linux host.

| Target | Compiler target | Console backend |
|---|---|---|
| Windows 10/11 x64 | `x86_64-windows-gnu` | Native Win32 console and native Win32 history window |
| Fedora 22 x86_64 | `x86_64-linux-gnu.2.17` | Built-in POSIX terminal |
| Ubuntu 22.04 x86_64 | `x86_64-linux-gnu.2.35` | Built-in POSIX terminal |

All targets select Zig's baseline x86_64 CPU. The Linux release binaries depend
only on the system C runtime. Their imported GLIBC symbol versions are checked
against the selected baseline; this prevents accidentally delivering a binary
that needs the build host's newer glibc. Optional source builds using ncurses
or your external LikeConio project remain available.

## Run and verify on the target system

Linux:

```sh
chmod +x likeedit tests/LikeEdit*Tests
./likeedit --version
./tests/LikeEditCoreTests
./tests/LikeEditDiffTests
./tests/LikeEditDiffDirTests
./tests/LikeEditHistoryTests
./likeedit example.c
./likeedit --diff old.c new.c
```

Windows PowerShell:

```powershell
.\likeedit.exe --version
.\tests\LikeEditCoreTests.exe
.\tests\LikeEditDiffTests.exe
.\tests\LikeEditDiffDirTests.exe
.\tests\LikeEditHistoryTests.exe
.\likeedit.exe example.c
.\likeedit.exe --diff old.c new.c
```

Run interactive commands in a terminal. Native Windows history uses standard
Windows controls and does not need Python. On Linux/macOS, keep
`likeedit_history.py` beside the executable, or install it using a supported
build system, for the graphical history window. That window uses Python 3
and Tk; the editor, diff viewer, persistent history store, and terminal history
picker operate independently of Python.

## Meaning of test evidence

A cross-build plus ABI inspection establishes what was compiled and linked.
Running on a newer Linux host verifies execution on that host. Using an old
distribution's own dynamic loader and C runtime verifies that userspace
combination on the current kernel. None of those results alone is a native
test of an old distribution's kernel, terminal emulator, desktop, or Windows.
Read the release validation report for the environments actually executed.
